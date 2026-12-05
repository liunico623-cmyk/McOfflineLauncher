using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using McOfflineLauncher.Models;
using McOfflineLauncher.Services;
using Microsoft.Win32;

namespace McOfflineLauncher.Views;

public partial class MainWindow : Window
{
    private const int MaxLogLines = 2000;

    private readonly ConfigService _configService = new();
    private readonly VersionScanner _versionScanner = new();
    private readonly JavaScanner _javaScanner = new();
    private readonly LaunchArgumentBuilder _launchBuilder = new();
    private readonly GameProcessRunner _processRunner = new();

    private readonly ObservableCollection<VersionSummary> _versions = [];
    private readonly ObservableCollection<JavaInfo> _javas = [];
    private readonly ConcurrentQueue<string> _pendingLogs = new();
    private readonly Queue<string> _logRingBuffer = new();
    private readonly DispatcherTimer _logFlushTimer;

    private LauncherConfig _config = new();
    private bool _isInitializing = true;
    private bool _isLaunching;

    public MainWindow()
    {
        InitializeComponent();

        VersionComboBox.ItemsSource = _versions;
        JavaComboBox.ItemsSource = _javas;
        MemoryOptComboBox.ItemsSource = MemoryOptimizationProvider.GetUiOptions();

        _processRunner.LogReceived += EnqueueLog;
        _processRunner.ProcessExited += OnGameProcessExited;

        _logFlushTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _logFlushTimer.Tick += LogFlushTimer_Tick;
        _logFlushTimer.Start();

        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _isInitializing = true;

        int totalRamMb = SystemMemoryHelper.GetTotalPhysicalMemoryMb();
        int sliderMaxMb = SystemMemoryHelper.GetMemorySliderMaxMb();
        MemorySlider.Maximum = sliderMaxMb;
        TotalRamHintText.Text = $"物理内存：{totalRamMb} MB（上限 {sliderMaxMb} MB，步进 512 MB）";

        _config = _configService.Load();

        McDirTextBox.Text = _config.MinecraftDirectory;
        PlayerNameTextBox.Text = _config.PlayerName;
        int clampedMem = Math.Clamp((_config.MemoryMb / 512) * 512, 512, sliderMaxMb);
        MemorySlider.Value = clampedMem;
        MemoryValueText.Text = $"{clampedMem} MB";
        var optOptions = MemoryOptimizationProvider.GetUiOptions();
        MemoryOptComboBox.SelectedItem = optOptions.FirstOrDefault(o => o.Mode == _config.MemoryOptimization) ?? optOptions[0];
        IsolationCheckBox.IsChecked = _config.VersionIsolation;
        UseJavawRadio.IsChecked = _config.UseJavaw;
        UseJavaRadio.IsChecked = !_config.UseJavaw;

        UpdateUuidPreview();
        UpdateMemoryOptimizationHint();
        RefreshVersions(_config.SelectedVersion);

        _isInitializing = false;

        await ScanJavasAsync(_config.SelectedJavaPath);
        UpdateJavaCompatibilityWarning();
        UpdateMemoryOptimizationHint();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _logFlushTimer.Stop();
        SaveCurrentConfig();
    }

    private void RefreshVersions(string? preferredVersionName = null)
    {
        string mcDir = McDirTextBox.Text.Trim();
        string? previous = preferredVersionName ?? (VersionComboBox.SelectedItem as VersionSummary)?.Name;

        _versions.Clear();
        if (Directory.Exists(mcDir))
        {
            foreach (var v in _versionScanner.Scan(mcDir))
            {
                _versions.Add(v);
            }
        }

        if (_versions.Count > 0)
        {
            var match = !string.IsNullOrWhiteSpace(previous)
                ? _versions.FirstOrDefault(v => string.Equals(v.Name, previous, StringComparison.OrdinalIgnoreCase))
                : null;
            VersionComboBox.SelectedItem = match ?? _versions[0];
            BottomStatusText.Text = $"已扫描到 {_versions.Count} 个本地版本。";
        }
        else
        {
            VersionComboBox.SelectedItem = null;
            BottomStatusText.Text = Directory.Exists(mcDir)
                ? "当前目录下未扫描到有效的 versions/<版本>/<版本>.json。"
                : "指定的 .minecraft 目录不存在。";
        }

        UpdateJavaCompatibilityWarning();
    }

    private async Task ScanJavasAsync(string? preferredJavaPath = null)
    {
        ScanJavaButton.IsEnabled = false;
        BottomStatusText.Text = "正在扫描本机 Java 环境...";

        try
        {
            string mcDir = McDirTextBox.Text.Trim();
            string? previous = preferredJavaPath ?? (JavaComboBox.SelectedItem as JavaInfo)?.JavaExePath;

            var scanned = await _javaScanner.ScanAsync(mcDir, _config.CustomJavaPaths);

            _javas.Clear();
            foreach (var j in scanned)
            {
                _javas.Add(j);
            }

            if (_javas.Count > 0)
            {
                var match = !string.IsNullOrWhiteSpace(previous)
                    ? _javas.FirstOrDefault(j => string.Equals(j.JavaExePath, previous, StringComparison.OrdinalIgnoreCase))
                    : null;

                if (match is null && VersionComboBox.SelectedItem is VersionSummary selectedVersion)
                {
                    match = _javas.FirstOrDefault(j => j.Is64Bit && j.MajorVersion == selectedVersion.RequiredJavaMajor);
                }

                JavaComboBox.SelectedItem = match ?? _javas[0];
                BottomStatusText.Text = $"已扫描到 {_javas.Count} 个 Java 环境。";
            }
            else
            {
                JavaComboBox.SelectedItem = null;
                BottomStatusText.Text = "未自动发现 Java，请点击“手动浏览”指定 java.exe。";
            }
        }
        catch (Exception ex)
        {
            BottomStatusText.Text = $"扫描 Java 失败：{ex.Message}";
            EnqueueLog($"[启动器] 扫描 Java 失败：{ex.Message}");
        }
        finally
        {
            ScanJavaButton.IsEnabled = true;
            UpdateJavaCompatibilityWarning();
        }
    }

    private void UpdateJavaCompatibilityWarning()
    {
        if (JavaWarningBanner is null)
        {
            return;
        }

        var warnings = new List<string>();
        var version = VersionComboBox.SelectedItem as VersionSummary;
        var java = JavaComboBox.SelectedItem as JavaInfo;

        if (version is not null && !string.IsNullOrWhiteSpace(version.ParseWarning))
        {
            warnings.Add($"版本配置警告：{version.ParseWarning}");
        }

        if (version is not null && java is not null)
        {
            if (java.MajorVersion > 0 && java.MajorVersion != version.RequiredJavaMajor)
            {
                string defaultHint = version.IsJavaMajorDefaulted ? "（JSON 未声明，默认按 Java 8 处理）" : string.Empty;
                warnings.Add(
                    $"Java 版本不匹配：版本“{version.Name}”需要 Java {version.RequiredJavaMajor}{defaultHint}，当前所选为 Java {java.MajorVersion}（{java.VersionString}）。");
            }

            if (!java.Is64Bit && java.Architecture != "未知")
            {
                warnings.Add($"架构提示：本启动器原生库仅支持 64 位 Windows（x64），当前所选 Java 为 {java.Architecture}，可能无法加载 natives。");
            }
        }

        if (warnings.Count > 0)
        {
            JavaWarningText.Text = string.Join(Environment.NewLine, warnings);
            JavaWarningBanner.Visibility = Visibility.Visible;
        }
        else
        {
            JavaWarningBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateUuidPreview()
    {
        if (UuidPreviewText is null)
        {
            return;
        }

        string name = PlayerNameTextBox.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            UuidPreviewText.Text = "离线 UUID：请输入昵称";
            return;
        }

        try
        {
            UuidPreviewText.Text = $"离线 UUID：{OfflineUuidGenerator.Generate(name)}";
        }
        catch
        {
            UuidPreviewText.Text = string.Empty;
        }
    }

    private void SaveCurrentConfig()
    {
        if (_isInitializing)
        {
            return;
        }

        _config.MinecraftDirectory = McDirTextBox.Text.Trim();
        _config.SelectedVersion = (VersionComboBox.SelectedItem as VersionSummary)?.Name ?? _config.SelectedVersion;
        _config.SelectedJavaPath = (JavaComboBox.SelectedItem as JavaInfo)?.JavaExePath ?? _config.SelectedJavaPath;
        _config.PlayerName = PlayerNameTextBox.Text.Trim();
        _config.MemoryMb = (int)MemorySlider.Value;
        _config.MemoryOptimization = GetSelectedMemoryOptimizationMode();
        _config.VersionIsolation = IsolationCheckBox.IsChecked == true;
        _config.UseJavaw = UseJavawRadio.IsChecked == true;

        _configService.Save(_config);
    }

    private MemoryOptimizationMode GetSelectedMemoryOptimizationMode() =>
        (MemoryOptComboBox?.SelectedItem as MemoryOptimizationOption)?.Mode ?? MemoryOptimizationMode.Auto;

    private void UpdateMemoryOptimizationHint()
    {
        if (MemoryOptHintText is null || MemorySlider is null)
        {
            return;
        }

        var mode = GetSelectedMemoryOptimizationMode();
        int memMb = (int)MemorySlider.Value;
        int javaMajor = (JavaComboBox?.SelectedItem as JavaInfo)?.MajorVersion ?? 0;

        var res = MemoryOptimizationProvider.Build(mode, memMb, javaMajor);
        string text = $"当前生效：{res.EffectiveSummary}";
        if (!string.IsNullOrWhiteSpace(res.Warning))
        {
            text += $"（提示：{res.Warning}）";
        }
        else if (res.Arguments.Count > 0)
        {
            text += $"  [{string.Join(' ', res.Arguments)}]";
        }

        MemoryOptHintText.Text = text;
    }

    private async void BrowseMcDirButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择 .minecraft 目录",
            Multiselect = false
        };

        if (Directory.Exists(McDirTextBox.Text.Trim()))
        {
            dialog.InitialDirectory = McDirTextBox.Text.Trim();
        }

        if (dialog.ShowDialog(this) == true)
        {
            McDirTextBox.Text = dialog.FolderName;
            RefreshVersions();
            await ScanJavasAsync();
            SaveCurrentConfig();
        }
    }

    private void McDirTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshVersions();
        SaveCurrentConfig();
    }

    private void McDirTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            RefreshVersions();
            SaveCurrentConfig();
        }
    }

    private void RefreshVersionsButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshVersions();
        SaveCurrentConfig();
    }

    private async void ScanJavaButton_Click(object sender, RoutedEventArgs e)
    {
        await ScanJavasAsync();
        SaveCurrentConfig();
    }

    private async void BrowseJavaButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 java.exe 或 javaw.exe",
            Filter = "Java 可执行文件 (java.exe;javaw.exe)|java.exe;javaw.exe|可执行文件 (*.exe)|*.exe",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            var info = await _javaScanner.ProbeJavaAsync(dialog.FileName);
            if (info is null)
            {
                MessageBox.Show(this, "无法读取所选 Java 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!_config.CustomJavaPaths.Contains(info.JavaExePath, StringComparer.OrdinalIgnoreCase))
            {
                _config.CustomJavaPaths.Add(info.JavaExePath);
            }

            var existing = _javas.FirstOrDefault(j =>
                string.Equals(j.JavaExePath, info.JavaExePath, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                _javas.Insert(0, info);
                JavaComboBox.SelectedItem = info;
            }
            else
            {
                JavaComboBox.SelectedItem = existing;
            }

            UpdateJavaCompatibilityWarning();
            SaveCurrentConfig();
        }
    }

    private void VersionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdateJavaCompatibilityWarning();
        SaveCurrentConfig();
    }

    private void JavaComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdateJavaCompatibilityWarning();
        UpdateMemoryOptimizationHint();
        SaveCurrentConfig();
    }

    private void MemoryOptComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateMemoryOptimizationHint();
        SaveCurrentConfig();
    }

    private void PlayerNameTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateUuidPreview();
        SaveCurrentConfig();
    }

    private void MemorySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (MemoryValueText is not null)
        {
            MemoryValueText.Text = $"{(int)e.NewValue} MB";
        }

        UpdateMemoryOptimizationHint();
        SaveCurrentConfig();
    }

    private void SettingControl_Changed(object sender, RoutedEventArgs e)
    {
        SaveCurrentConfig();
    }

    private async void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isLaunching || _processRunner.IsRunning)
        {
            return;
        }

        string mcDir = McDirTextBox.Text.Trim();
        var version = VersionComboBox.SelectedItem as VersionSummary;
        var java = JavaComboBox.SelectedItem as JavaInfo;
        string playerName = PlayerNameTextBox.Text.Trim();

        if (!Directory.Exists(mcDir))
        {
            MessageBox.Show(this, "请选择存在的 .minecraft 目录。", "无法启动", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (version is null)
        {
            MessageBox.Show(this, "请先选择要启动的游戏版本。", "无法启动", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (java is null)
        {
            MessageBox.Show(this, "请先选择有效的 Java 运行环境。", "无法启动", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(playerName))
        {
            MessageBox.Show(this, "请输入离线昵称。", "无法启动", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (java.MajorVersion > 0 && java.MajorVersion != version.RequiredJavaMajor)
        {
            var confirm = MessageBox.Show(
                this,
                $"版本“{version.Name}”需要 Java {version.RequiredJavaMajor}，当前所选为 Java {java.MajorVersion}（{java.VersionString}），可能无法正常启动。\n\n确定仍要继续吗？",
                "Java 版本不匹配提示",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }
        }

        SaveCurrentConfig();

        _isLaunching = true;
        UpdateRunningUiState(isRunning: true, badgeText: "正在准备启动...", statusText: "正在解析版本配置、校验文件并解压原生库...");

        var request = new LaunchRequest
        {
            MinecraftDirectory = mcDir,
            VersionName = version.Name,
            Java = java,
            UseJavaw = UseJavawRadio.IsChecked == true,
            PlayerName = playerName,
            MemoryMb = (int)MemorySlider.Value,
            MemoryOptimization = GetSelectedMemoryOptimizationMode(),
            VersionIsolation = IsolationCheckBox.IsChecked == true
        };

        try
        {
            var memOptPreview = MemoryOptimizationProvider.Build(request.MemoryOptimization, request.MemoryMb, request.Java.MajorVersion);
            EnqueueLog($"========== 准备启动：{request.VersionName} ==========");
            EnqueueLog($"[启动器] 玩家：{request.PlayerName} | 内存：{request.MemoryMb} MB | 内存优化：{memOptPreview.EffectiveSummary} | 版本隔离：{(request.VersionIsolation ? "开启" : "关闭")}");
            EnqueueLog($"[启动器] Java：{request.Java.GetExecutablePath(request.UseJavaw)} (Java {request.Java.MajorVersion}, {request.Java.Architecture})");

            LaunchPlan plan = await Task.Run(() => _launchBuilder.Build(request));

            foreach (string warn in plan.Warnings)
            {
                EnqueueLog($"[警告] {warn}");
            }

            if (plan.MissingFiles.Count > 0)
            {
                EnqueueLog($"[错误] 缺少 {plan.MissingFiles.Count} 个必需文件，已中止启动：");
                foreach (string missing in plan.MissingFiles)
                {
                    EnqueueLog($"  - {missing}");
                }

                LogExpander.IsExpanded = true;
                UpdateRunningUiState(isRunning: false, badgeText: "缺少文件", statusText: $"启动中止：缺少 {plan.MissingFiles.Count} 个必需文件。");

                string preview = string.Join(Environment.NewLine, plan.MissingFiles.Take(15));
                if (plan.MissingFiles.Count > 15)
                {
                    preview += $"{Environment.NewLine}... 其余 {plan.MissingFiles.Count - 15} 个文件请查看日志框。";
                }

                MessageBox.Show(
                    this,
                    $"本地缺少以下必需文件（本启动器为纯离线模式，不自动下载）：\n\n{preview}",
                    "缺少必需文件，已中止启动",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            EnqueueLog($"[启动器] 主类：{plan.MainClass}");
            EnqueueLog($"[启动器] 游戏目录：{plan.GameDirectory}");
            EnqueueLog($"[启动器] 正在解压原生库（{plan.NativeJars.Count} 个）到：{plan.NativesDirectory}");

            var nativeWarnings = await Task.Run(() =>
            {
                var warns = NativesExtractor.ExtractAll(plan.NativeJars, plan.NativesDirectory);
                if (!string.Equals(plan.NativeRuntimeDirectory, plan.NativesDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    warns.Add($"检测到当前系统 ANSI 代码页无法直接编码原生库路径，已同步镜像至兼容目录：{plan.NativeRuntimeDirectory}");
                    warns.AddRange(NativesExtractor.ExtractAll(plan.NativeJars, plan.NativeRuntimeDirectory));
                }
                return warns;
            });
            foreach (string warn in nativeWarnings)
            {
                EnqueueLog($"[原生库警告] {warn}");
            }

            _processRunner.Start(plan, request.UseJavaw);

            int? pid = _processRunner.CurrentProcessId;
            EnqueueLog($"[启动器] 进程已启动（PID: {pid}）。");
            UpdateRunningUiState(
                isRunning: true,
                badgeText: $"运行中 (PID {pid})",
                statusText: $"游戏正在运行（{request.VersionName}，PID {pid}）...");
        }
        catch (Exception ex)
        {
            EnqueueLog($"[错误] 启动失败：{ex.Message}");
            LogExpander.IsExpanded = true;
            UpdateRunningUiState(isRunning: false, badgeText: "启动失败", statusText: $"启动失败：{ex.Message}");
            MessageBox.Show(this, ex.Message, "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isLaunching = false;
            if (!_processRunner.IsRunning)
            {
                LaunchButton.IsEnabled = true;
                KillButton.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void KillButton_Click(object sender, RoutedEventArgs e)
    {
        if (_processRunner.TryKill())
        {
            EnqueueLog("[启动器] 已请求强制终止游戏进程。");
        }
    }

    private void OnGameProcessExited(int exitCode)
    {
        EnqueueLog($"[启动器] 游戏进程已退出，退出码：{exitCode}");

        Dispatcher.BeginInvoke(() =>
        {
            string badge = exitCode == 0 ? "已退出 (0)" : $"异常退出 ({exitCode})";
            string status = exitCode == 0
                ? "游戏已正常退出（退出码 0）。"
                : $"游戏已退出，退出码：{exitCode}（可展开日志查看详情）。";

            UpdateRunningUiState(isRunning: false, badgeText: badge, statusText: status, isErrorBadge: exitCode != 0);
        });
    }

    private void UpdateRunningUiState(bool isRunning, string badgeText, string statusText, bool isErrorBadge = false)
    {
        LaunchButton.IsEnabled = !isRunning;
        LaunchButton.Content = isRunning ? "游戏运行中..." : "启动游戏";
        KillButton.Visibility = isRunning ? Visibility.Visible : Visibility.Collapsed;

        StatusBadgeText.Text = badgeText;
        BottomStatusText.Text = statusText;

        if (isRunning)
        {
            StatusBadge.Background = new SolidColorBrush(Color.FromRgb(20, 48, 32));
            StatusBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(22, 163, 74));
            StatusBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(134, 239, 172));
        }
        else if (isErrorBadge)
        {
            StatusBadge.Background = new SolidColorBrush(Color.FromRgb(56, 20, 24));
            StatusBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38));
            StatusBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(252, 165, 165));
        }
        else
        {
            StatusBadge.Background = new SolidColorBrush(Color.FromRgb(31, 36, 46));
            StatusBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(44, 49, 60));
            StatusBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(209, 213, 219));
        }
    }

    private void EnqueueLog(string line)
    {
        _pendingLogs.Enqueue(line);
    }

    private void LogFlushTimer_Tick(object? sender, EventArgs e)
    {
        if (_pendingLogs.IsEmpty)
        {
            return;
        }

        int dequeued = 0;
        while (dequeued < 500 && _pendingLogs.TryDequeue(out string? line))
        {
            _logRingBuffer.Enqueue(line);
            while (_logRingBuffer.Count > MaxLogLines)
            {
                _logRingBuffer.Dequeue();
            }
            dequeued++;
        }

        if (dequeued > 0)
        {
            var sb = new StringBuilder(_logRingBuffer.Count * 64);
            foreach (string item in _logRingBuffer)
            {
                sb.AppendLine(item);
            }

            LogTextBox.Text = sb.ToString();
            LogTextBox.ScrollToEnd();
            LogCountText.Text = $"（{_logRingBuffer.Count} 行）";
        }
    }

    private void ClearLogButton_Click(object sender, RoutedEventArgs e)
    {
        while (_pendingLogs.TryDequeue(out _)) { }
        _logRingBuffer.Clear();
        LogTextBox.Clear();
        LogCountText.Text = "（0 行）";
    }

    private void CopyLogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(LogTextBox.Text))
            {
                Clipboard.SetText(LogTextBox.Text);
                BottomStatusText.Text = "已复制日志到剪贴板。";
            }
        }
        catch
        {
            // Ignore clipboard lock
        }
    }
}
