using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using McOfflineLauncher.Models;

namespace McOfflineLauncher.Services;

public sealed class GameProcessRunner
{
    private readonly object _syncRoot = new();
    private Process? _currentProcess;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const uint CpAcp = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int MultiByteToWideChar(
        uint codePage,
        uint dwFlags,
        byte[] lpMultiByteStr,
        int cbMultiByte,
        [Out] char[]? lpWideCharStr,
        int cchWideChar);

    public bool IsRunning
    {
        get
        {
            lock (_syncRoot)
            {
                return _currentProcess is not null && !_currentProcess.HasExited;
            }
        }
    }

    public int? CurrentProcessId
    {
        get
        {
            lock (_syncRoot)
            {
                try
                {
                    return _currentProcess is not null && !_currentProcess.HasExited
                        ? _currentProcess.Id
                        : null;
                }
                catch
                {
                    return null;
                }
            }
        }
    }

    public event Action<string>? LogReceived;
    public event Action<int>? ProcessExited;

    public void Start(LaunchPlan plan, bool useJavaw, bool preferHighPerformanceGpu = false)
    {
        lock (_syncRoot)
        {
            if (_currentProcess is not null && !_currentProcess.HasExited)
            {
                throw new InvalidOperationException("游戏正在运行中，请勿重复启动。");
            }
        }

        Directory.CreateDirectory(plan.WorkingDirectory);

        var psi = new ProcessStartInfo
        {
            FileName = plan.ExecutablePath,
            WorkingDirectory = plan.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = useJavaw
        };

        if (preferHighPerformanceGpu)
        {
            // Hint Windows hybrid graphics / GPU drivers to prefer the high-performance GPU
            psi.Environment["SHIM_MCCOMPAT"] = "0x800000001";
        }

        foreach (string arg in plan.Arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        var process = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };

        lock (_syncRoot)
        {
            if (_currentProcess is not null && !_currentProcess.HasExited)
            {
                process.Dispose();
                throw new InvalidOperationException("游戏正在运行中，请勿重复启动。");
            }

            if (!process.Start())
            {
                process.Dispose();
                throw new InvalidOperationException($"无法启动 Java 进程：{plan.ExecutablePath}");
            }

            _currentProcess = process;
        }

        var stdoutTask = Task.Run(() => ReadStreamLinesAsync(process.StandardOutput.BaseStream, isError: false));
        var stderrTask = Task.Run(() => ReadStreamLinesAsync(process.StandardError.BaseStream, isError: true));

        _ = Task.Run(async () =>
        {
            int exitCode = -1;
            try
            {
                await process.WaitForExitAsync();
                exitCode = process.ExitCode;
                await Task.WhenAll(stdoutTask, stderrTask);
            }
            catch (Exception ex)
            {
                LogReceived?.Invoke($"[启动器] 监听进程异常：{ex.Message}");
            }
            finally
            {
                lock (_syncRoot)
                {
                    if (ReferenceEquals(_currentProcess, process))
                    {
                        _currentProcess = null;
                    }
                }

                process.Dispose();
                ProcessExited?.Invoke(exitCode);
            }
        });
    }

    public bool TryKill()
    {
        Process? proc;
        lock (_syncRoot)
        {
            proc = _currentProcess;
        }

        if (proc is null)
        {
            return false;
        }

        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                return true;
            }
        }
        catch
        {
            // Ignore race if process already exited
        }

        return false;
    }

    private async Task ReadStreamLinesAsync(Stream stream, bool isError)
    {
        var buffer = new byte[4096];
        using var lineBuffer = new MemoryStream(256);

        try
        {
            int bytesRead;
            while ((bytesRead = await stream.ReadAsync(buffer)) > 0)
            {
                for (int i = 0; i < bytesRead; i++)
                {
                    byte b = buffer[i];
                    if (b == (byte)'\n')
                    {
                        EmitLine(lineBuffer, isError);
                    }
                    else if (b != (byte)'\r')
                    {
                        lineBuffer.WriteByte(b);
                    }
                }
            }

            if (lineBuffer.Length > 0)
            {
                EmitLine(lineBuffer, isError);
            }
        }
        catch
        {
            // Stream closed when process exits
        }
    }

    private void EmitLine(MemoryStream lineBuffer, bool isError)
    {
        byte[] raw = lineBuffer.ToArray();
        lineBuffer.SetLength(0);

        string text = DecodeLineSmart(raw);
        if (isError && !text.StartsWith('['))
        {
            text = $"[STDERR] {text}";
        }

        LogReceived?.Invoke(text);
    }

    /// <summary>
    /// Decodes raw console line bytes as strict UTF-8 first, falling back to Windows system ANSI code page
    /// (e.g. GBK / CP936 on Chinese Windows) for legacy Java outputs to prevent garbled Chinese characters.
    /// </summary>
    internal static string DecodeLineSmart(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return DecodeWithSystemAnsi(bytes);
        }
    }

    private static string DecodeWithSystemAnsi(byte[] bytes)
    {
        int charCount = MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, null, 0);
        if (charCount <= 0)
        {
            return Encoding.UTF8.GetString(bytes);
        }

        var chars = new char[charCount];
        int written = MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, chars, charCount);
        return written > 0 ? new string(chars, 0, written) : Encoding.UTF8.GetString(bytes);
    }
}
