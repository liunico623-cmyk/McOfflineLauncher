using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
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
    private readonly ContentManagerService _contentManager = new();

    private readonly ObservableCollection<VersionSummary> _versions = [];
    private readonly ObservableCollection<JavaInfo> _javas = [];
    private readonly ObservableCollection<string> _recentPlayers = [];
    private readonly ObservableCollection<ContentItem> _filteredContentItems = [];
    private readonly ConcurrentQueue<string> _pendingLogs = new();
    private readonly Queue<string> _logRingBuffer = new();
    private readonly DispatcherTimer _logFlushTimer;

    private List<ContentItem> _currentCategoryItems = [];
    private ContentCategory _activeCategory = ContentCategory.Mods;
    private LauncherConfig _config = new();
    private string _lastGameDirectory = string.Empty;
    private bool _isInitializing = true;
    private bool _isProgrammaticJavaChange;
    private bool _isUpdatingPlayerList;
    private bool _isLaunching;

    public MainWindow()
    {
        InitializeComponent();

        VersionComboBox.ItemsSource = _versions;
        JavaComboBox.ItemsSource = _javas;
        PlayerNameComboBox.ItemsSource = _recentPlayers;
        MemoryOptComboBox.ItemsSource = MemoryOptimizationProvider.GetUiOptions();
        ContentItemsControl.ItemsSource = _filteredContentItems;
        SetActiveNav(showContent: false);
        UpdateCategoryButtonStyles();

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
        SyncPlayerHistoryUi(_config.PlayerName);
        int clampedMem = Math.Clamp((_config.MemoryMb / 512) * 512, 512, sliderMaxMb);
        MemorySlider.Value = clampedMem;
        MemoryValueText.Text = $"{clampedMem} MB";
        var optOptions = MemoryOptimizationProvider.GetUiOptions();
        MemoryOptComboBox.SelectedItem = optOptions.FirstOrDefault(o => o.Mode == _config.MemoryOptimization) ?? optOptions[0];
        AutoSelectJavaCheckBox.IsChecked = _config.AutoSelectJava;
        CustomJvmArgsTextBox.Text = _config.CustomJvmArguments;
        CustomResolutionCheckBox.IsChecked = _config.UseCustomResolution;
        WindowWidthTextBox.Text = _config.WindowWidth.ToString();
        WindowHeightTextBox.Text = _config.WindowHeight.ToString();
        MinimizeOnLaunchCheckBox.IsChecked = _config.MinimizeOnLaunch;
        PreferHighPerfGpuCheckBox.IsChecked = _config.PreferHighPerformanceGpu;
        PreLaunchMemOptCheckBox.IsChecked = _config.OptimizeMemoryBeforeLaunch;
        IsolationCheckBox.IsChecked = _config.VersionIsolation;
        UseJavawRadio.IsChecked = _config.UseJavaw;
        UseJavaRadio.IsChecked = !_config.UseJavaw;

        UpdateUuidPreview();
        UpdateMemoryOptimizationHint();
        UpdateAdvancedSummary();
        RefreshVersions(_config.SelectedVersion);

        _isInitializing = false;

        await ScanJavasAsync(_config.SelectedJavaPath);
        UpdateJavaCompatibilityWarning();
        UpdateMemoryOptimizationHint();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _logFlushTimer.Stop();
        CommitPlayerNameToHistory(PlayerNameComboBox.Text, saveImmediately: false);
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

        ApplyAutoJavaSelectionIfEnabled();
        UpdateJavaCompatibilityWarning();
        UpdateMemoryOptimizationHint();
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

            _isProgrammaticJavaChange = true;
            try
            {
                _javas.Clear();
                foreach (var j in scanned)
                {
                    _javas.Add(j);
                }

                if (_javas.Count > 0)
                {
                    JavaInfo? selected = null;
                    if (AutoSelectJavaCheckBox.IsChecked == true &&
                        VersionComboBox.SelectedItem is VersionSummary selectedVersion)
                    {
                        selected = JavaSelector.SelectBest(_javas, selectedVersion.RequiredJavaMajor);
                    }

                    selected ??= !string.IsNullOrWhiteSpace(previous)
                        ? _javas.FirstOrDefault(j => string.Equals(j.JavaExePath, previous, StringComparison.OrdinalIgnoreCase))
                        : null;

                    if (selected is null && VersionComboBox.SelectedItem is VersionSummary ver)
                    {
                        selected = JavaSelector.SelectBest(_javas, ver.RequiredJavaMajor);
                    }

                    JavaComboBox.SelectedItem = selected ?? _javas[0];
                    BottomStatusText.Text = $"已扫描到 {_javas.Count} 个 Java 环境。";
                }
                else
                {
                    JavaComboBox.SelectedItem = null;
                    BottomStatusText.Text = "未自动发现 Java，请点击“手动浏览”指定 java.exe。";
                }
            }
            finally
            {
                _isProgrammaticJavaChange = false;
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
            UpdateMemoryOptimizationHint();
        }
    }

    private void ApplyAutoJavaSelectionIfEnabled()
    {
        if (AutoSelectJavaCheckBox?.IsChecked != true || _javas.Count == 0)
        {
            return;
        }

        int requiredMajor = (VersionComboBox.SelectedItem as VersionSummary)?.RequiredJavaMajor ?? 8;
        var best = JavaSelector.SelectBest(_javas, requiredMajor);
        if (best is null || ReferenceEquals(JavaComboBox.SelectedItem, best))
        {
            return;
        }

        _isProgrammaticJavaChange = true;
        try
        {
            JavaComboBox.SelectedItem = best;
        }
        finally
        {
            _isProgrammaticJavaChange = false;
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

    private void UpdateUuidPreview(string? overrideName = null)
    {
        if (UuidPreviewText is null)
        {
            return;
        }

        string name = (overrideName ?? PlayerNameComboBox?.Text ?? string.Empty).Trim();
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

    private void SyncPlayerHistoryUi(string currentText)
    {
        _isUpdatingPlayerList = true;
        try
        {
            _recentPlayers.Clear();
            foreach (string name in _config.RecentPlayerNames)
            {
                _recentPlayers.Add(name);
            }

            PlayerNameComboBox.Text = currentText;
        }
        finally
        {
            _isUpdatingPlayerList = false;
        }
    }

    private void CommitPlayerNameToHistory(string? rawName, bool saveImmediately = true)
    {
        string trimmed = (rawName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return;
        }

        var updated = PlayerHistoryHelper.Record(_config.RecentPlayerNames, trimmed);
        bool listChanged = !updated.SequenceEqual(_config.RecentPlayerNames, StringComparer.Ordinal);

        _config.PlayerName = trimmed;
        _config.RecentPlayerNames = updated;

        if (listChanged)
        {
            SyncPlayerHistoryUi(trimmed);
        }

        if (saveImmediately)
        {
            SaveCurrentConfig();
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
        _config.AutoSelectJava = AutoSelectJavaCheckBox.IsChecked == true;
        _config.PlayerName = (PlayerNameComboBox.Text ?? string.Empty).Trim();
        _config.MemoryMb = (int)MemorySlider.Value;
        _config.MemoryOptimization = GetSelectedMemoryOptimizationMode();
        _config.CustomJvmArguments = (CustomJvmArgsTextBox?.Text ?? string.Empty).Trim();
        _config.UseCustomResolution = CustomResolutionCheckBox?.IsChecked == true;
        _config.WindowWidth = ParsePositiveInt(WindowWidthTextBox?.Text, 1280);
        _config.WindowHeight = ParsePositiveInt(WindowHeightTextBox?.Text, 720);
        _config.MinimizeOnLaunch = MinimizeOnLaunchCheckBox?.IsChecked == true;
        _config.PreferHighPerformanceGpu = PreferHighPerfGpuCheckBox?.IsChecked == true;
        _config.OptimizeMemoryBeforeLaunch = PreLaunchMemOptCheckBox?.IsChecked == true;
        _config.VersionIsolation = IsolationCheckBox.IsChecked == true;
        _config.UseJavaw = UseJavawRadio.IsChecked == true;

        _configService.Save(_config);
    }

    private static int ParsePositiveInt(string? raw, int fallback) =>
        int.TryParse(raw?.Trim(), out int val) && val > 0 ? val : fallback;

    private void UpdateAdvancedSummary()
    {
        if (AdvancedSummaryText is null || WindowWidthTextBox is null || WindowHeightTextBox is null)
        {
            return;
        }

        bool useRes = CustomResolutionCheckBox?.IsChecked == true;
        WindowWidthTextBox.IsEnabled = useRes;
        WindowHeightTextBox.IsEnabled = useRes;

        var tags = new List<string>();
        if (!string.IsNullOrWhiteSpace(CustomJvmArgsTextBox?.Text))
        {
            tags.Add("自定义 JVM");
        }
        if (useRes)
        {
            tags.Add($"{ParsePositiveInt(WindowWidthTextBox.Text, 1280)}×{ParsePositiveInt(WindowHeightTextBox.Text, 720)}");
        }
        if (MinimizeOnLaunchCheckBox?.IsChecked == true)
        {
            tags.Add("启动最小化");
        }
        if (PreferHighPerfGpuCheckBox?.IsChecked == true)
        {
            tags.Add("高性能显卡");
        }
        if (PreLaunchMemOptCheckBox?.IsChecked == true)
        {
            tags.Add("启动前内存优化");
        }

        AdvancedSummaryText.Text = tags.Count > 0 ? $"（{string.Join(" · ", tags)}）" : string.Empty;
    }

    private void AdvancedSetting_Changed(object sender, RoutedEventArgs e)
    {
        UpdateAdvancedSummary();
        SaveCurrentConfig();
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
            _isProgrammaticJavaChange = true;
            try
            {
                AutoSelectJavaCheckBox.IsChecked = false;
                if (existing is null)
                {
                    _javas.Insert(0, info);
                    JavaComboBox.SelectedItem = info;
                }
                else
                {
                    JavaComboBox.SelectedItem = existing;
                }
            }
            finally
            {
                _isProgrammaticJavaChange = false;
            }

            UpdateJavaCompatibilityWarning();
            UpdateMemoryOptimizationHint();
            SaveCurrentConfig();
        }
    }

    private void VersionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        ApplyAutoJavaSelectionIfEnabled();
        UpdateJavaCompatibilityWarning();
        UpdateMemoryOptimizationHint();
        SaveCurrentConfig();
    }

    private void JavaComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (!_isProgrammaticJavaChange && AutoSelectJavaCheckBox.IsChecked == true)
        {
            AutoSelectJavaCheckBox.IsChecked = false;
        }

        UpdateJavaCompatibilityWarning();
        UpdateMemoryOptimizationHint();
        SaveCurrentConfig();
    }

    private void AutoSelectJavaCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (AutoSelectJavaCheckBox.IsChecked == true)
        {
            ApplyAutoJavaSelectionIfEnabled();
            UpdateJavaCompatibilityWarning();
            UpdateMemoryOptimizationHint();
            if (JavaComboBox.SelectedItem is JavaInfo chosen)
            {
                BottomStatusText.Text = $"已自动匹配 Java {chosen.MajorVersion}（{chosen.VersionString}）。";
            }
        }

        SaveCurrentConfig();
    }

    private void MemoryOptComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateMemoryOptimizationHint();
        SaveCurrentConfig();
    }

    private void PlayerNameComboBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingPlayerList)
        {
            return;
        }

        UpdateUuidPreview();
        SaveCurrentConfig();
    }

    private void PlayerNameComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _isUpdatingPlayerList)
        {
            return;
        }

        if (PlayerNameComboBox.SelectedItem is string chosen && !string.IsNullOrWhiteSpace(chosen))
        {
            UpdateUuidPreview(chosen);
            CommitPlayerNameToHistory(chosen);
        }
    }

    private void PlayerNameComboBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _isUpdatingPlayerList)
        {
            return;
        }

        CommitPlayerNameToHistory(PlayerNameComboBox.Text);
    }

    private void PlayerNameComboBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitPlayerNameToHistory(PlayerNameComboBox.Text);
        }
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
        string playerName = (PlayerNameComboBox.Text ?? string.Empty).Trim();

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

        CommitPlayerNameToHistory(playerName, saveImmediately: false);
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
            CustomJvmArguments = (CustomJvmArgsTextBox.Text ?? string.Empty).Trim(),
            UseCustomResolution = CustomResolutionCheckBox.IsChecked == true,
            WindowWidth = ParsePositiveInt(WindowWidthTextBox.Text, 1280),
            WindowHeight = ParsePositiveInt(WindowHeightTextBox.Text, 720),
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

            bool preferHighPerfGpu = PreferHighPerfGpuCheckBox.IsChecked == true;
            bool optimizeMemBeforeLaunch = PreLaunchMemOptCheckBox.IsChecked == true;

            if (preferHighPerfGpu)
            {
                var (ok, configuredPaths, gpuErr) = await Task.Run(() =>
                    SystemOptimizationService.ApplyHighPerformanceGpuPreference(plan.ExecutablePath));
                if (ok)
                {
                    EnqueueLog($"[启动器] 已启用高性能显卡偏好（为 {configuredPaths.Count} 个 Java 可执行文件设置独显优先）。");
                }
                else
                {
                    EnqueueLog($"[警告] 设置高性能显卡偏好失败（不影响启动）：{gpuErr}");
                }
            }

            if (optimizeMemBeforeLaunch)
            {
                BottomStatusText.Text = "正在执行启动前内存优化，释放后台闲置内存...";
                var trimReport = await Task.Run(SystemOptimizationService.TrimMemoryBeforeLaunch);
                EnqueueLog(
                    $"[启动器] 启动前内存优化完成：可用内存 {trimReport.BeforeAvailableMb} MB → {trimReport.AfterAvailableMb} MB（净释放约 {trimReport.ReleasedMb} MB，整理 {trimReport.TrimmedProcessCount} 个后台进程）。");
            }

            _lastGameDirectory = plan.GameDirectory;
            _processRunner.Start(plan, request.UseJavaw, preferHighPerformanceGpu: preferHighPerfGpu);

            int? pid = _processRunner.CurrentProcessId;
            EnqueueLog($"[启动器] 进程已启动（PID: {pid}）。");
            UpdateRunningUiState(
                isRunning: true,
                badgeText: $"运行中 (PID {pid})",
                statusText: $"游戏正在运行（{request.VersionName}，PID {pid}）...");

            if (MinimizeOnLaunchCheckBox.IsChecked == true)
            {
                WindowState = WindowState.Minimized;
            }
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

        string? recentCrashPath = null;
        if (exitCode != 0 && !string.IsNullOrWhiteSpace(_lastGameDirectory))
        {
            recentCrashPath = FindNewestCrashReport(_lastGameDirectory, TimeSpan.FromMinutes(3));
            if (!string.IsNullOrEmpty(recentCrashPath))
            {
                EnqueueLog($"[启动器] 检测到最新崩溃报告：{recentCrashPath}");
            }
        }

        Dispatcher.BeginInvoke(() =>
        {
            string badge = exitCode == 0 ? "已退出 (0)" : $"异常退出 ({exitCode})";
            string status = exitCode == 0
                ? "游戏已正常退出（退出码 0）。"
                : !string.IsNullOrEmpty(recentCrashPath)
                    ? $"游戏异常退出（退出码 {exitCode}），已生成崩溃报告：{Path.GetFileName(recentCrashPath)}"
                    : $"游戏已退出，退出码：{exitCode}（可展开日志或点“打开最新日志”查看详情）。";

            UpdateRunningUiState(isRunning: false, badgeText: badge, statusText: status, isErrorBadge: exitCode != 0);

            if (exitCode != 0)
            {
                LogExpander.IsExpanded = true;
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }
            }
        });
    }

    private string GetEffectiveGameDirectoryForLogs()
    {
        if (!string.IsNullOrWhiteSpace(_lastGameDirectory) && Directory.Exists(_lastGameDirectory))
        {
            return _lastGameDirectory;
        }

        string mcDir = McDirTextBox.Text.Trim();
        string? versionName = (VersionComboBox.SelectedItem as VersionSummary)?.Name;
        bool isolation = IsolationCheckBox.IsChecked == true;
        return ContentManagerService.GetGameDirectory(mcDir, versionName, isolation);
    }

    private static string? FindNewestCrashReport(string gameDirectory, TimeSpan? maxAge = null)
    {
        string crashDir = Path.Combine(gameDirectory, "crash-reports");
        if (!Directory.Exists(crashDir))
        {
            return null;
        }

        try
        {
            var newest = new DirectoryInfo(crashDir)
                .EnumerateFiles("*.txt")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();

            if (newest is null)
            {
                return null;
            }

            if (maxAge.HasValue && DateTime.UtcNow - newest.LastWriteTimeUtc > maxAge.Value)
            {
                return null;
            }

            return newest.FullName;
        }
        catch
        {
            return null;
        }
    }

    private void OpenLatestLogButton_Click(object sender, RoutedEventArgs e)
    {
        string gameDir = GetEffectiveGameDirectoryForLogs();
        if (string.IsNullOrWhiteSpace(gameDir))
        {
            MessageBox.Show(this, "请先选择有效的 .minecraft 目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string latestLog = Path.Combine(gameDir, "logs", "latest.log");
        string logsDir = Path.Combine(gameDir, "logs");

        try
        {
            if (File.Exists(latestLog))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = latestLog,
                    UseShellExecute = true
                });
            }
            else if (Directory.Exists(logsDir))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{logsDir}\"",
                    UseShellExecute = true
                });
            }
            else
            {
                MessageBox.Show(this, $"尚未找到日志文件：\n{latestLog}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"无法打开日志：{ex.Message}", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenCrashReportsButton_Click(object sender, RoutedEventArgs e)
    {
        string gameDir = GetEffectiveGameDirectoryForLogs();
        if (string.IsNullOrWhiteSpace(gameDir))
        {
            MessageBox.Show(this, "请先选择有效的 .minecraft 目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string crashDir = Path.Combine(gameDir, "crash-reports");
        string? newestCrash = FindNewestCrashReport(gameDir);

        try
        {
            if (!string.IsNullOrEmpty(newestCrash))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{newestCrash}\"",
                    UseShellExecute = true
                });
            }
            else if (Directory.Exists(crashDir))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{crashDir}\"",
                    UseShellExecute = true
                });
            }
            else
            {
                MessageBox.Show(this, $"当前游戏目录下暂无崩溃报告文件夹：\n{crashDir}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"无法打开崩溃报告目录：{ex.Message}", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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

    #region Content Manager (Mods / Resource Packs / Shader Packs)

    private void SetActiveNav(bool showContent)
    {
        LaunchViewPanel.Visibility = showContent ? Visibility.Collapsed : Visibility.Visible;
        ContentViewPanel.Visibility = showContent ? Visibility.Visible : Visibility.Collapsed;

        var activeBg = new SolidColorBrush(Color.FromRgb(22, 163, 74));
        var inactiveBg = Brushes.Transparent;
        var activeFg = Brushes.White;
        var inactiveFg = new SolidColorBrush(Color.FromRgb(156, 163, 175));

        NavLaunchButton.Background = showContent ? inactiveBg : activeBg;
        NavLaunchButton.Foreground = showContent ? inactiveFg : activeFg;
        NavContentButton.Background = showContent ? activeBg : inactiveBg;
        NavContentButton.Foreground = showContent ? activeFg : inactiveFg;
    }

    private void UpdateCategoryButtonStyles()
    {
        var activeBg = new SolidColorBrush(Color.FromRgb(22, 163, 74));
        var activeBorder = new SolidColorBrush(Color.FromRgb(22, 163, 74));
        var inactiveBg = new SolidColorBrush(Color.FromRgb(37, 42, 52));
        var inactiveBorder = new SolidColorBrush(Color.FromRgb(52, 59, 72));

        void StyleBtn(Button btn, bool active)
        {
            btn.Background = active ? activeBg : inactiveBg;
            btn.BorderBrush = active ? activeBorder : inactiveBorder;
            btn.Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(243, 244, 246));
        }

        StyleBtn(CatModsButton, _activeCategory == ContentCategory.Mods);
        StyleBtn(CatResourcePacksButton, _activeCategory == ContentCategory.ResourcePacks);
        StyleBtn(CatShaderPacksButton, _activeCategory == ContentCategory.ShaderPacks);
    }

    private async void NavLaunchButton_Click(object sender, RoutedEventArgs e)
    {
        SetActiveNav(showContent: false);
        await Task.CompletedTask;
    }

    private async void NavContentButton_Click(object sender, RoutedEventArgs e)
    {
        SetActiveNav(showContent: true);
        await RefreshContentAsync();
    }

    private async void CatModsButton_Click(object sender, RoutedEventArgs e)
    {
        _activeCategory = ContentCategory.Mods;
        UpdateCategoryButtonStyles();
        await RefreshContentAsync();
    }

    private async void CatResourcePacksButton_Click(object sender, RoutedEventArgs e)
    {
        _activeCategory = ContentCategory.ResourcePacks;
        UpdateCategoryButtonStyles();
        await RefreshContentAsync();
    }

    private async void CatShaderPacksButton_Click(object sender, RoutedEventArgs e)
    {
        _activeCategory = ContentCategory.ShaderPacks;
        UpdateCategoryButtonStyles();
        await RefreshContentAsync();
    }

    private async void RefreshContentButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshContentAsync();
    }

    private void ContentSearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyContentFilter();
    }

    private (string McDir, string? VersionName, bool Isolation, string CategoryDir) GetCurrentContentContext()
    {
        string mcDir = McDirTextBox.Text.Trim();
        string? versionName = (VersionComboBox.SelectedItem as VersionSummary)?.Name;
        bool isolation = IsolationCheckBox.IsChecked == true;
        string categoryDir = ContentManagerService.GetCategoryDirectory(mcDir, versionName, isolation, _activeCategory);
        return (mcDir, versionName, isolation, categoryDir);
    }

    private async Task RefreshContentAsync()
    {
        var (mcDir, versionName, isolation, categoryDir) = GetCurrentContentContext();

        string scopeLabel = isolation && !string.IsNullOrWhiteSpace(versionName)
            ? $"版本“{versionName}”（独立隔离目录）"
            : "共享目录（未开启版本隔离）";
        string catLabel = _activeCategory switch
        {
            ContentCategory.Mods => "Mod",
            ContentCategory.ResourcePacks => "资源包",
            ContentCategory.ShaderPacks => "光影包",
            _ => "内容"
        };

        ContentTargetTitleText.Text = $"{catLabel}管理 · {scopeLabel}";
        ContentTargetPathText.Text = string.IsNullOrWhiteSpace(categoryDir)
            ? "请先在“启动游戏”页选择有效的 .minecraft 目录"
            : categoryDir;

        if (string.IsNullOrWhiteSpace(mcDir) || !Directory.Exists(mcDir))
        {
            _currentCategoryItems = [];
            CatModsButton.Content = "Mod (0)";
            CatResourcePacksButton.Content = "资源包 (0)";
            CatShaderPacksButton.Content = "光影包 (0)";
            ApplyContentFilter();
            return;
        }

        ContentStatsText.Text = "正在扫描目录...";

        string modsDir = ContentManagerService.GetCategoryDirectory(mcDir, versionName, isolation, ContentCategory.Mods);
        string rpDir = ContentManagerService.GetCategoryDirectory(mcDir, versionName, isolation, ContentCategory.ResourcePacks);
        string spDir = ContentManagerService.GetCategoryDirectory(mcDir, versionName, isolation, ContentCategory.ShaderPacks);
        var activeCat = _activeCategory;

        var scanResult = await Task.Run(() =>
        {
            var mods = _contentManager.Scan(modsDir, ContentCategory.Mods);
            var rps = _contentManager.Scan(rpDir, ContentCategory.ResourcePacks);
            var sps = _contentManager.Scan(spDir, ContentCategory.ShaderPacks);
            var activeList = activeCat switch
            {
                ContentCategory.Mods => mods,
                ContentCategory.ResourcePacks => rps,
                ContentCategory.ShaderPacks => sps,
                _ => mods
            };
            return (mods.Count, rps.Count, sps.Count, activeList);
        });

        CatModsButton.Content = $"Mod ({scanResult.Item1})";
        CatResourcePacksButton.Content = $"资源包 ({scanResult.Item2})";
        CatShaderPacksButton.Content = $"光影包 ({scanResult.Item3})";
        _currentCategoryItems = scanResult.activeList;
        ApplyContentFilter();
    }

    private void ApplyContentFilter()
    {
        string keyword = ContentSearchTextBox?.Text?.Trim() ?? string.Empty;
        _filteredContentItems.Clear();

        IEnumerable<ContentItem> filtered = _currentCategoryItems;
        if (!string.IsNullOrEmpty(keyword))
        {
            filtered = filtered.Where(item =>
                item.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                item.FileName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                item.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var item in filtered)
        {
            _filteredContentItems.Add(item);
        }

        int total = _currentCategoryItems.Count;
        int enabledCount = _currentCategoryItems.Count(i => i.IsEnabled);
        string extHint = ContentManagerService.GetExpectedExtension(_activeCategory);

        ContentStatsText.Text = string.IsNullOrEmpty(keyword)
            ? $"共 {total} 项（已启用 {enabledCount} / 已禁用 {total - enabledCount}）· 支持直接拖入 {extHint} 文件添加"
            : $"筛选结果：{_filteredContentItems.Count} / {total} 项";

        ContentEmptyText.Visibility = _filteredContentItems.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void ContentItemToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.DataContext is not ContentItem item)
        {
            return;
        }

        bool desired = !item.IsEnabled;
        try
        {
            _contentManager.SetEnabled(item, desired);
            BottomStatusText.Text = desired
                ? $"已启用：{item.DisplayName}"
                : $"已禁用：{item.DisplayName}";
            await RefreshContentAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "操作失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            await RefreshContentAsync();
        }
    }

    private async void ContentItemDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.DataContext is not ContentItem item)
        {
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"确定永久删除以下文件吗？\n\n{item.DisplayName}\n（{item.FileName}）",
            "确认删除",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _contentManager.Delete(item);
            BottomStatusText.Text = $"已删除：{item.FileName}";
            await RefreshContentAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "删除失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void AddContentFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var (_, _, _, categoryDir) = GetCurrentContentContext();
        if (string.IsNullOrWhiteSpace(categoryDir))
        {
            MessageBox.Show(this, "请先选择有效的 .minecraft 目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string ext = ContentManagerService.GetExpectedExtension(_activeCategory);
        string title = _activeCategory switch
        {
            ContentCategory.Mods => "选择要添加的 Mod (.jar)",
            ContentCategory.ResourcePacks => "选择要添加的资源包 (.zip)",
            ContentCategory.ShaderPacks => "选择要添加的光影包 (.zip)",
            _ => "选择文件"
        };

        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = $"支持的文件 (*{ext};*{ext}.disabled)|*{ext};*{ext}.disabled|所有文件 (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
        {
            await ImportContentFilesAsync(dialog.FileNames, categoryDir);
        }
    }

    private void ContentList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void ContentList_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return;
        }

        var (_, _, _, categoryDir) = GetCurrentContentContext();
        if (string.IsNullOrWhiteSpace(categoryDir))
        {
            MessageBox.Show(this, "请先选择有效的 .minecraft 目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await ImportContentFilesAsync(files, categoryDir);
    }

    private async Task ImportContentFilesAsync(IEnumerable<string> files, string categoryDir)
    {
        try
        {
            var res = await Task.Run(() => _contentManager.ImportFiles(files, categoryDir, _activeCategory));
            BottomStatusText.Text = res.SkippedMessages.Count == 0
                ? $"已添加 {res.ImportedCount} 个文件。"
                : $"已添加 {res.ImportedCount} 个文件，跳过 {res.SkippedMessages.Count} 个。";

            if (res.SkippedMessages.Count > 0)
            {
                MessageBox.Show(
                    this,
                    $"成功添加 {res.ImportedCount} 个文件。\n\n以下文件已跳过：\n" + string.Join(Environment.NewLine, res.SkippedMessages.Take(10)),
                    "导入提示",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            await RefreshContentAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "导入失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenContentFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var (_, _, _, categoryDir) = GetCurrentContentContext();
        if (string.IsNullOrWhiteSpace(categoryDir))
        {
            MessageBox.Show(this, "请先选择有效的 .minecraft 目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Directory.CreateDirectory(categoryDir);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{categoryDir}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"无法打开文件夹：{ex.Message}", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    #endregion
}
