using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PulseBoost.Models;
using PulseBoost.Services;

namespace PulseBoost;

public partial class MainWindow : Window
{
    private readonly AppController _controller;
    private readonly DispatcherTimer _procTimer;
    private List<ProcessItem> _cachedProcesses = [];
    private List<StartupAppEntry> _cachedStartupEntries = [];
    private List<LargeFileItem> _cachedLargeFiles = [];
    private CancellationTokenSource? _largeScanCts;
    private bool _isInitializing = true;
    private bool _trayHintShown;

    private static readonly (string Label, long Bytes)[] MinSizeOptions =
    [
        ("100 MB", 100L * 1024 * 1024),
        ("250 MB", 250L * 1024 * 1024),
        ("500 MB", 500L * 1024 * 1024),
        ("1 GB", 1024L * 1024 * 1024)
    ];

    private static readonly (string Label, int Mb)[] RamGuardThresholds =
    [
        ("1024 MB (1 GB)", 1024),
        ("2048 MB (2 GB)", 2048),
        ("3072 MB (3 GB)", 3072),
        ("4096 MB (4 GB)", 4096)
    ];

    public MainWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;

        ActivityLogList.ItemsSource = _controller.ActivityLogs;
        CleanCategoriesList.ItemsSource = _controller.CleanCategories;
        PauseServicesList.ItemsSource = _controller.PauseableServices;

        foreach (var cat in _controller.CleanCategories)
        {
            cat.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(DiskCleanCategory.IsSelected) or nameof(DiskCleanCategory.SizeBytes))
                    Dispatcher.Invoke(UpdateCleanerSelectedTotal);
            };
        }

        _procTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _procTimer.Tick += (_, _) =>
        {
            if (IsVisible && ViewProcesses.Visibility == Visibility.Visible)
                RefreshProcesses();
        };
        _procTimer.Start();

        _controller.SnapshotUpdated += snap => Dispatcher.Invoke(() => UpdateSnapshotUi(snap));
        _controller.BoostStateChanged += () => Dispatcher.Invoke(UpdateBoostStateUi);
        Loc.LanguageChanged += () => Dispatcher.Invoke(() =>
        {
            ApplyLanguage();
            UpdateBoostStateUi();
            UpdateSnapshotUi(_controller.LatestSnapshot);
            RefreshGameAndBlacklistUi();
            foreach (var s in _cachedStartupEntries)
                s.RefreshLocalization();
            UpdateStartupSummary();
            if (ViewProcesses.Visibility == Visibility.Visible)
                RefreshProcesses();
            if (ViewNetworkTweaks.Visibility == Visibility.Visible)
                RefreshNetworkAndTweaks();
        });

        Loaded += (_, _) =>
        {
            InitializeCombos();
            ApplyLanguage();
            LoadSettingsIntoUi();
            UpdateBoostStateUi();
            UpdateSnapshotUi(_controller.LatestSnapshot);
            _isInitializing = false;
        };
    }

    private void InitializeCombos()
    {
        LargeDriveCombo.ItemsSource = LargeFileHunterService.GetAvailableDrives();
        if (LargeDriveCombo.Items.Count > 0)
            LargeDriveCombo.SelectedIndex = 0;

        LargeMinSizeCombo.ItemsSource = MinSizeOptions.Select(o => o.Label).ToList();
        LargeMinSizeCombo.SelectedIndex = 1; // 250 MB

        RamGuardThresholdCombo.ItemsSource = RamGuardThresholds.Select(t => t.Label).ToList();
        int savedMb = _controller.SettingsService.Settings.AutoRamGuardMinFreeMb;
        int matchIdx = Array.FindIndex(RamGuardThresholds, t => t.Mb == savedMb);
        RamGuardThresholdCombo.SelectedIndex = matchIdx >= 0 ? matchIdx : 1;
    }

    private void ApplyLanguage()
    {
        Title = Loc.Get("AppTitle");
        AdminBadgeText.Text = _controller.IsAdmin ? Loc.Get("AdminMode") : Loc.Get("StandardMode");
        QuickLangBtn.Content = Loc.IsTurkish ? "🌐 TR ⇄ EN" : "🌐 EN ⇄ TR";
        GadgetModeBtn.Content = Loc.Get("DesktopGadgetBtn");
        MinimizeBtn.ToolTip = Loc.Get("MinimizeTip");
        CloseToTrayBtn.ToolTip = Loc.Get("CloseToTrayTip");
        FullExitBtn.Content = Loc.Get("ExitAppBtn");

        // Navigation
        NavOverview.Content = Loc.Get("NavOverview");
        NavProcesses.Content = Loc.Get("NavProcesses");
        NavCleaner.Content = Loc.Get("NavCleaner");
        NavNetworkTweaks.Content = Loc.Get("NavNetworkTweaks");
        NavGameMode.Content = Loc.Get("NavGameMode");
        NavStartupApps.Content = Loc.Get("NavStartupApps");
        NavSettings.Content = Loc.Get("NavSettings");
        SidebarSystemStatusHeader.Text = Loc.Get("SidebarSystemStatus");

        // Overview
        HeroSubtitleText.Text = Loc.Get("HeroSubtitle");
        QuickRamBtn.Content = Loc.Get("QuickRamBtn");
        QuickTempBtn.Content = Loc.Get("QuickTempBtn");
        RestoreModeBtn.Content = Loc.Get("RestoreModeBtn");
        CardCpuTitleText.Text = Loc.Get("CardCpuTitle");
        CardRamTitleText.Text = Loc.Get("CardRamTitle");
        CardGpuTitleText.Text = Loc.Get("CardGpuTitle");
        CardDiskTitleText.Text = Loc.Get("CardDiskTitle");
        LiveGraphTitleText.Text = Loc.Get("LiveGraphTitle");
        ActivityLogTitleText.Text = Loc.Get("ActivityLogTitle");

        // Processes
        ProcTitleText.Text = Loc.Get("ProcTitle");
        ProcSubtitleText.Text = Loc.Get("ProcSubtitle");
        ProcSearchBox.ToolTip = Loc.Get("ProcSearchTip");
        RefreshProcBtn.Content = Loc.Get("RefreshBtn");
        ColProcName.Header = Loc.Get("ColProcessName");
        ColProcPid.Header = Loc.Get("ColPid");
        ColProcCpu.Header = Loc.Get("ColCpu");
        ColProcRam.Header = Loc.Get("ColRam");
        ColProcPrio.Header = Loc.Get("ColPriority");
        ProcThrottleBtn.Content = Loc.Get("ProcThrottleBtn");
        ProcBoostBtn.Content = Loc.Get("ProcBoostBtn");
        ProcAddGameBtn.Content = Loc.Get("ProcAddGameBtn");
        ProcAddBlacklistBtn.Content = Loc.Get("ProcAddBlacklistBtn");
        ProcKillBtn.Content = Loc.Get("ProcKillBtn");

        // Cleaner & Large File Hunter
        SubTabJunkBtn.Content = Loc.Get("SubTabJunkCleaner");
        SubTabLargeBtn.Content = Loc.Get("SubTabLargeFiles");
        CleanerTitleText.Text = Loc.Get("CleanerTitle");
        CleanerSubtitleText.Text = Loc.Get("CleanerSubtitle");
        ScanDiskBtn.Content = Loc.Get("ScanDiskBtn");
        CleanDiskBtn.Content = Loc.Get("CleanDiskBtn");
        CleanerStatusText.Text = Loc.Get("CleanerInitialStatus");
        UpdateCleanerSelectedTotal();

        LargeDriveLabelText.Text = Loc.Get("LargeDriveLabel");
        LargeMinSizeLabelText.Text = Loc.Get("LargeMinSizeLabel");
        LargeScanBtn.Content = Loc.Get("LargeScanBtn");
        LargeCancelBtn.Content = Loc.Get("LargeCancelBtn");
        ColLargeName.Header = Loc.Get("ColFileName");
        ColLargeSize.Header = Loc.Get("ColFileSize");
        ColLargeDate.Header = Loc.Get("ColFileDate");
        ColLargeFolder.Header = Loc.Get("ColFileFolder");
        LargeOpenFolderBtn.Content = Loc.Get("LargeOpenFolderBtn");
        LargeRecycleBtn.Content = Loc.Get("LargeRecycleBtn");
        if (_cachedLargeFiles.Count == 0)
            LargeStatusText.Text = Loc.Get("LargeInitialStatus");

        // Network & Tweaks
        NetTweaksTitleText.Text = Loc.Get("NetTweaksTitle");
        NetTweaksSubtitleText.Text = Loc.Get("NetTweaksSubtitle");
        NetSectionTitleText.Text = Loc.Get("NetSectionTitle");
        NetFlushDnsBtn.Content = Loc.Get("NetFlushDnsBtn");
        NetDnsCloudflareBtn.Content = Loc.Get("NetDnsCloudflare");
        NetDnsGoogleBtn.Content = Loc.Get("NetDnsGoogle");
        NetDnsQuad9Btn.Content = Loc.Get("NetDnsQuad9");
        NetDnsAutoBtn.Content = Loc.Get("NetDnsAutoBtn");
        TweaksSectionTitleText.Text = Loc.Get("TweaksSectionTitle");
        TweakGameModeToggle.Content = Loc.Get("TweakGameModeToggle");
        TweakDvrToggle.Content = Loc.Get("TweakDvrToggle");
        TweakMouseAccelToggle.Content = Loc.Get("TweakMouseAccelToggle");
        TweakHagsToggle.Content = Loc.Get("TweakHagsToggle");
        TweakNetThrottleToggle.Content = Loc.Get("TweakNetThrottleToggle");
        SvcSectionTitleText.Text = Loc.Get("SvcSectionTitle");
        SvcSectionNoteText.Text = Loc.Get("SvcSectionNote");

        // Game Mode & Blacklist
        GameModeTitleText.Text = Loc.Get("GameModeTitle");
        GameModeSubtitleText.Text = Loc.Get("GameModeSubtitle");
        AutoGameToggle.Content = Loc.Get("AutoGameToggle");
        WatchedGamesHeaderText.Text = Loc.Get("WatchedGamesHeader");
        NewGameTextBox.ToolTip = Loc.Get("AddGameTip");
        AddGameBtn.Content = Loc.Get("AddBtn");
        RemoveGameBtn.Content = Loc.Get("RemoveGameBtn");
        BlacklistHeaderText.Text = Loc.Get("BlacklistHeader");
        NewBlacklistTextBox.ToolTip = Loc.Get("AddBlacklistTip");
        AddBlacklistBtn.Content = Loc.Get("AddBlacklistBtn");

        // Startup Apps
        StartupTabTitleText.Text = Loc.Get("StartupTabTitle");
        StartupTabSubtitleText.Text = Loc.Get("StartupTabSubtitle");
        StartupSearchBox.ToolTip = Loc.Get("StartupSearchTip");
        StartupAddAppBtn.Content = Loc.Get("StartupAddAppBtn");
        StartupRefreshBtn.Content = Loc.Get("RefreshBtn");
        UpdateStartupSummary();

        // Settings
        SettingsTitleText.Text = Loc.Get("SettingsTitle");
        SettingsLangSectionText.Text = Loc.Get("SettingsLangSection");
        SettingsLangLabelText.Text = Loc.Get("SettingsLangLabel");
        LangEnBtn.Style = (Style)FindResource(Loc.IsTurkish ? "SecondaryButton" : "PrimaryButton");
        LangTrBtn.Style = (Style)FindResource(Loc.IsTurkish ? "PrimaryButton" : "SecondaryButton");

        SettingsRamGuardSectionText.Text = Loc.Get("SettingsRamGuardSection");
        SetAutoRamGuardToggle.Content = Loc.Get("SetAutoRamGuardToggle");
        RamGuardThresholdLabelText.Text = Loc.Get("RamGuardThresholdLabel");
        SetHotkeysToggle.Content = Loc.Get("SetHotkeysToggle");

        SettingsStartupSectionText.Text = Loc.Get("SettingsStartupSection");
        SetStartupToggle.Content = Loc.Get("SetStartupToggle");
        SetStartGadgetToggle.Content = Loc.Get("SetStartGadgetToggle");

        SettingsGadgetSectionText.Text = Loc.Get("SettingsGadgetSection");
        ToggleGadgetBtn.Content = Loc.Get("ToggleGadgetBtn");
        SetGadgetTopmostToggle.Content = Loc.Get("SetGadgetTopmostToggle");
        GadgetOpacityTitleText.Text = Loc.Get("GadgetOpacityLabel");

        SettingsEngineSectionText.Text = Loc.Get("SettingsEngineSection");
        SetPowerPlanToggle.Content = Loc.Get("SetPowerPlanToggle");
        SetStandbyRamToggle.Content = Loc.Get("SetStandbyRamToggle");
        SetTimerResToggle.Content = Loc.Get("SetTimerResToggle");
        SetThrottleToggle.Content = Loc.Get("SetThrottleToggle");
        SetPauseServicesToggle.Content = Loc.Get("SetPauseServicesToggle");
        SetCloseBlacklistToggle.Content = Loc.Get("SetCloseBlacklistToggle");
    }

    private void LoadSettingsIntoUi()
    {
        var s = _controller.SettingsService.Settings;

        AutoGameToggle.IsChecked = s.AutoGameDetection;

        SetAutoRamGuardToggle.IsChecked = s.AutoRamGuardEnabled;
        SetHotkeysToggle.IsChecked = s.GlobalHotkeysEnabled;

        SetStartupToggle.IsChecked = s.StartWithWindows;
        SetStartGadgetToggle.IsChecked = s.StartInGadgetMode;
        SetGadgetTopmostToggle.IsChecked = s.GadgetAlwaysOnTop;
        GadgetOpacitySlider.Value = Math.Clamp(s.GadgetOpacity, 0.45, 1.0);
        GadgetOpacityLabel.Text = $"{GadgetOpacitySlider.Value * 100:F0}%";

        SetPowerPlanToggle.IsChecked = s.BoostSwitchPowerPlan;
        SetStandbyRamToggle.IsChecked = s.BoostPurgeStandbyRam;
        SetTimerResToggle.IsChecked = s.BoostTimerResolution;
        SetThrottleToggle.IsChecked = s.BoostThrottleBackground;
        SetPauseServicesToggle.IsChecked = s.BoostPauseServices;
        SetCloseBlacklistToggle.IsChecked = s.BoostCloseBlacklist;

        RefreshGameAndBlacklistUi();
        UpdateCleanerSelectedTotal();
    }

    private void RefreshGameAndBlacklistUi()
    {
        var s = _controller.SettingsService.Settings;
        GameListBox.ItemsSource = null;
        GameListBox.ItemsSource = s.GameList.OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();

        BlacklistItemsControl.ItemsSource = null;
        BlacklistItemsControl.ItemsSource = new ObservableCollection<BlacklistEntry>(s.Blacklist);
    }

    private void UpdateSnapshotUi(SystemSnapshot snap)
    {
        DashCpuVal.Text = $"{snap.CpuPercent:F0}%";
        DashCpuBar.Value = snap.CpuPercent;
        DashCpuBar.Foreground = GetMetricBrush(snap.CpuPercent);
        DashCpuSub.Text = Loc.Format("CardCpuSub", snap.ProcessCount, snap.ActivePowerPlanName);

        DashRamVal.Text = $"{snap.RamPercent:F0}%";
        DashRamBar.Value = snap.RamPercent;
        DashRamBar.Foreground = GetMetricBrush(snap.RamPercent);
        DashRamSub.Text = Loc.Format("CardRamSub", snap.RamUsedGb, snap.RamTotalGb, snap.RamAvailableGb);

        if (snap.GpuAvailable)
        {
            DashGpuVal.Text = $"{snap.GpuPercent:F0}%";
            DashGpuBar.Value = snap.GpuPercent;
            DashGpuBar.Foreground = snap.GpuTempC >= 82
                ? (Brush)FindResource("AccentRedBrush")
                : snap.GpuTempC >= 72
                    ? (Brush)FindResource("AccentAmberBrush")
                    : (Brush)FindResource("AccentGreenBrush");
            DashGpuVal.Foreground = DashGpuBar.Foreground;
            DashGpuSub.Text = Loc.Format("CardGpuSub", snap.GpuTempC, snap.GpuVramUsedGb, snap.GpuVramTotalGb);
            DashGpuSub.ToolTip = snap.GpuName;
        }
        else
        {
            DashGpuVal.Text = "N/A";
            DashGpuBar.Value = 0;
            DashGpuSub.Text = Loc.Get("CardGpuUnavailable");
        }

        DashDiskVal.Text = $"{snap.DiskPercent:F0}%";
        DashDiskBar.Value = snap.DiskPercent;
        DashDiskBar.Foreground = snap.DiskPercent >= 90
            ? (Brush)FindResource("AccentRedBrush")
            : (Brush)FindResource("AccentCyanBrush");
        DashDiskSub.Text = Loc.Format("CardDiskSub", snap.DiskFreeGb, snap.DiskTotalGb);

        TimerPillText.Text = Loc.Format("TimerPillFormat", snap.TimerResolutionMs);
        TimerPillText.Foreground = snap.TimerResolutionMs <= 1.2
            ? (Brush)FindResource("AccentGreenBrush")
            : (Brush)FindResource("TextSecondaryBrush");

        if (snap.PingMs >= 0)
        {
            PingPillText.Text = Loc.Format("PingOnlineFormat", snap.PingMs);
            var pingBrush = snap.PingMs <= 45
                ? (Brush)FindResource("AccentGreenBrush")
                : snap.PingMs <= 95
                    ? (Brush)FindResource("AccentAmberBrush")
                    : (Brush)FindResource("AccentRedBrush");
            PingPillText.Foreground = pingBrush;
            NetLivePingBigText.Text = $"{snap.PingMs} ms";
            NetLivePingBigText.Foreground = pingBrush;
            SidebarPingTimerText.Text = $"🌐 {snap.PingMs} ms • ⏱ {snap.TimerResolutionMs:F2} ms";
        }
        else
        {
            PingPillText.Text = Loc.Get("PingOffline");
            PingPillText.Foreground = (Brush)FindResource("TextMutedBrush");
            NetLivePingBigText.Text = "-- ms";
            SidebarPingTimerText.Text = $"🌐 -- ms • ⏱ {snap.TimerResolutionMs:F2} ms";
        }

        SidebarBottleneckText.Text = snap.BottleneckStatus;
        SidebarBottleneckText.Foreground = snap.BottleneckSeverity switch
        {
            "Critical" => (Brush)FindResource("AccentRedBrush"),
            "Warning" => (Brush)FindResource("AccentAmberBrush"),
            _ => (Brush)FindResource("AccentGreenBrush")
        };
        SidebarPowerPlanText.Text = Loc.Format("SidebarPower", snap.ActivePowerPlanName);
        SidebarAutoGameText.Text = _controller.SettingsService.Settings.AutoGameDetection
            ? Loc.Get("SidebarAutoGameOn")
            : Loc.Get("SidebarAutoGameOff");

        DrawDashSparkline(DashCpuLine, _controller.CpuHistory);
        DrawDashSparkline(DashRamLine, _controller.RamHistory);
    }

    private void DrawDashSparkline(System.Windows.Shapes.Polyline line, List<double> values)
    {
        double w = DashGraphCanvas.ActualWidth > 20 ? DashGraphCanvas.ActualWidth : 380;
        double h = DashGraphCanvas.ActualHeight > 20 ? DashGraphCanvas.ActualHeight : 162;
        if (values.Count < 2) return;

        var pts = new PointCollection(values.Count);
        double step = w / (values.Count - 1);
        for (int i = 0; i < values.Count; i++)
        {
            double x = i * step;
            double y = h - (Math.Clamp(values[i], 0, 100) / 100.0 * (h - 6)) - 3;
            pts.Add(new Point(x, y));
        }
        line.Points = pts;
    }

    private void UpdateBoostStateUi()
    {
        bool busy = _controller.IsBusy;
        bool boosted = _controller.OptimizerService.IsBoostActive;
        string? game = _controller.GameDetectorService.ActiveGame;

        HeroBoostBtn.IsEnabled = !busy;
        QuickRamBtn.IsEnabled = !busy;
        QuickTempBtn.IsEnabled = !busy;
        RestoreModeBtn.IsEnabled = !busy && boosted;

        LastBoostSummaryText.Text = _controller.LastBoostSummary;

        if (!string.IsNullOrWhiteSpace(game))
        {
            DetectedGameBanner.Visibility = Visibility.Visible;
            DetectedGameBannerText.Text = Loc.Format("GameActiveBadge", game);
        }
        else
        {
            DetectedGameBanner.Visibility = Visibility.Collapsed;
        }

        if (busy)
        {
            HeroBoostIcon.Text = "⏳";
            HeroBoostLabel.Text = Loc.Get("HeroBtnBusy");
            HeroBoostSub.Text = Loc.Get("HeroBtnBusySub");
            return;
        }

        if (boosted)
        {
            BoostStatePillText.Text = Loc.Get("StateTurboActive");
            BoostStatePillText.Foreground = (Brush)FindResource("AccentGreenBrush");
            HeroHeadlineText.Text = game is not null
                ? Loc.Format("HeroHeadlineGame", game)
                : Loc.Get("HeroHeadlineBoosted");
            HeroBoostIcon.Text = "⚡";
            HeroBoostLabel.Text = Loc.Get("HeroBtnReboost");
            HeroBoostSub.Text = Loc.Get("HeroBtnReboostSub");
        }
        else
        {
            BoostStatePillText.Text = Loc.Get("StateReady");
            BoostStatePillText.Foreground = (Brush)FindResource("AccentCyanBrush");
            HeroHeadlineText.Text = Loc.Get("HeroHeadlineReady");
            HeroBoostIcon.Text = "⚡";
            HeroBoostLabel.Text = Loc.Get("HeroBtnBoost");
            HeroBoostSub.Text = Loc.Get("HeroBtnBoostSub");
        }

        AutoGameToggle.IsChecked = _controller.SettingsService.Settings.AutoGameDetection;
    }

    private Brush GetMetricBrush(double pct)
    {
        if (pct >= 84) return (Brush)FindResource("AccentRedBrush");
        if (pct >= 68) return (Brush)FindResource("AccentAmberBrush");
        return (Brush)FindResource("AccentCyanBrush");
    }

    // --- Language Switching ---
    private void QuickLangToggle_Click(object sender, RoutedEventArgs e) =>
        _controller.SetLanguage(Loc.IsTurkish ? "en" : "tr");

    private void LangEnBtn_Click(object sender, RoutedEventArgs e) => _controller.SetLanguage("en");
    private void LangTrBtn_Click(object sender, RoutedEventArgs e) => _controller.SetLanguage("tr");

    // --- Navigation ---
    private void NavTab_Checked(object sender, RoutedEventArgs e)
    {
        if (ViewOverview is null) return;
        ViewOverview.Visibility = NavOverview.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewProcesses.Visibility = NavProcesses.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewCleaner.Visibility = NavCleaner.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewNetworkTweaks.Visibility = NavNetworkTweaks.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewGameMode.Visibility = NavGameMode.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewStartupApps.Visibility = NavStartupApps.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavProcesses.IsChecked == true)
            RefreshProcesses();
        if (NavCleaner.IsChecked == true)
            UpdateCleanerSelectedTotal();
        if (NavNetworkTweaks.IsChecked == true)
            RefreshNetworkAndTweaks();
        if (NavStartupApps.IsChecked == true)
            RefreshStartupApps();
    }

    // --- Title Bar & Window Controls ---
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void SwitchToGadget_Click(object sender, RoutedEventArgs e) => _controller.SwitchToGadgetMode();
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseToTray_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            _controller.TrayService.ShowBalloon(Loc.Get("TrayBgTitle"), Loc.Get("TrayBgMsg"));
        }
    }

    private void FullExit_Click(object sender, RoutedEventArgs e) => _controller.ShutdownApp();

    // --- Overview Actions ---
    private async void HeroBoost_Click(object sender, RoutedEventArgs e) => await _controller.ExecuteTurboBoostAsync();
    private async void QuickRam_Click(object sender, RoutedEventArgs e) => await _controller.ExecuteRamCleanOnlyAsync();
    private async void QuickTemp_Click(object sender, RoutedEventArgs e) => await _controller.ExecuteQuickTempCleanAsync();
    private void RestoreNormal_Click(object sender, RoutedEventArgs e) => _controller.ExecuteRestoreNormal();

    // --- Process Bottleneck Actions ---
    private void RefreshProcesses()
    {
        _cachedProcesses = _controller.MonitorService.GetTopProcesses(35);
        ApplyProcessFilter();
    }

    private void ApplyProcessFilter()
    {
        var query = ProcSearchBox.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(query)
            ? _cachedProcesses
            : _cachedProcesses.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        ProcessGrid.ItemsSource = filtered;
    }

    private void RefreshProcesses_Click(object sender, RoutedEventArgs e) => RefreshProcesses();
    private void ProcSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyProcessFilter();

    private void ProcThrottle_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessGrid.SelectedItem is not ProcessItem item) return;
        var (_, msg) = _controller.OptimizerService.SetProcessPriority(item.Pid, ProcessPriorityClass.BelowNormal);
        _controller.AddLog($"📉 {msg}");
        RefreshProcesses();
    }

    private void ProcBoostPriority_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessGrid.SelectedItem is not ProcessItem item) return;
        var (_, msg) = _controller.OptimizerService.SetProcessPriority(item.Pid, ProcessPriorityClass.High);
        _controller.AddLog($"⚡ {msg}");
        RefreshProcesses();
    }

    private void ProcKill_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessGrid.SelectedItem is not ProcessItem item) return;
        var (_, msg) = _controller.OptimizerService.TerminateProcess(item.Pid);
        _controller.AddLog($"🛑 {msg}");
        RefreshProcesses();
    }

    private void ProcAddGame_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessGrid.SelectedItem is not ProcessItem item) return;
        AddGameInternal(item.Name);
    }

    private void ProcAddBlacklist_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessGrid.SelectedItem is not ProcessItem item) return;
        if (item.IsProtected)
        {
            _controller.AddLog(Loc.Format("LogProtectedBlacklist", item.Name));
            return;
        }
        AddBlacklistInternal(item.Name, Loc.Get("NoteAddedFromProc"));
    }

    // --- Disk Cleaner & Large File Hunter Sub-tabs ---
    private void SubTabJunk_Click(object sender, RoutedEventArgs e)
    {
        SubViewJunkCleaner.Visibility = Visibility.Visible;
        SubViewLargeFiles.Visibility = Visibility.Collapsed;
        SubTabJunkBtn.Style = (Style)FindResource("PrimaryButton");
        SubTabLargeBtn.Style = (Style)FindResource("SecondaryButton");
    }

    private void SubTabLarge_Click(object sender, RoutedEventArgs e)
    {
        SubViewJunkCleaner.Visibility = Visibility.Collapsed;
        SubViewLargeFiles.Visibility = Visibility.Visible;
        SubTabJunkBtn.Style = (Style)FindResource("SecondaryButton");
        SubTabLargeBtn.Style = (Style)FindResource("PrimaryButton");
    }

    private void UpdateCleanerSelectedTotal()
    {
        long total = _controller.CleanCategories.Where(c => c.IsSelected).Sum(c => c.SizeBytes);
        CleanerTotalText.Text = Loc.Format("CleanerSelectedTotal", DiskCleanCategory.FormatBytes(total));
    }

    private async void ScanDisk_Click(object sender, RoutedEventArgs e)
    {
        ScanDiskBtn.IsEnabled = false;
        CleanDiskBtn.IsEnabled = false;
        try
        {
            var prog = new Progress<string>(msg => CleanerStatusText.Text = msg);
            await _controller.DiskCleanerService.ScanCategoriesAsync(_controller.CleanCategories, prog);
            long totalFound = _controller.CleanCategories.Sum(c => c.SizeBytes);
            CleanerStatusText.Text = Loc.Format("CleanerScanDone", DiskCleanCategory.FormatBytes(totalFound));
            UpdateCleanerSelectedTotal();
            _controller.AddLog(Loc.Format("LogScanSummary", DiskCleanCategory.FormatBytes(totalFound)));
        }
        finally
        {
            ScanDiskBtn.IsEnabled = true;
            CleanDiskBtn.IsEnabled = true;
        }
    }

    private async void CleanDisk_Click(object sender, RoutedEventArgs e)
    {
        ScanDiskBtn.IsEnabled = false;
        CleanDiskBtn.IsEnabled = false;
        try
        {
            var prog = new Progress<string>(msg => CleanerStatusText.Text = msg);
            var res = await _controller.DiskCleanerService.CleanSelectedAsync(_controller.CleanCategories, prog);
            foreach (var log in res.Logs)
                _controller.AddLog(log);

            CleanerStatusText.Text = res.FreedBytes > 0
                ? Loc.Format("CleanerCleanDone", DiskCleanCategory.FormatBytes(res.FreedBytes), res.DeletedFiles)
                : Loc.Get("CleanerAlreadyClean");
            UpdateCleanerSelectedTotal();
        }
        finally
        {
            ScanDiskBtn.IsEnabled = true;
            CleanDiskBtn.IsEnabled = true;
        }
    }

    private async void LargeScan_Click(object sender, RoutedEventArgs e)
    {
        var drive = LargeDriveCombo.SelectedItem?.ToString() ?? @"C:\";
        int idx = Math.Clamp(LargeMinSizeCombo.SelectedIndex, 0, MinSizeOptions.Length - 1);
        long minBytes = MinSizeOptions[idx].Bytes;

        _largeScanCts?.Cancel();
        _largeScanCts = new CancellationTokenSource();

        LargeScanBtn.IsEnabled = false;
        LargeCancelBtn.Visibility = Visibility.Visible;
        try
        {
            var prog = new Progress<string>(msg => LargeStatusText.Text = msg);
            _cachedLargeFiles = await _controller.LargeFileHunterService.ScanDriveAsync(drive, minBytes, 60, prog, _largeScanCts.Token);
            LargeFilesGrid.ItemsSource = null;
            LargeFilesGrid.ItemsSource = _cachedLargeFiles;

            if (_largeScanCts.IsCancellationRequested)
            {
                LargeStatusText.Text = Loc.Get("LargeScanCancelled");
            }
            else
            {
                long totalBytes = _cachedLargeFiles.Sum(f => f.SizeBytes);
                LargeStatusText.Text = Loc.Format("LargeScanDone", _cachedLargeFiles.Count, DiskCleanCategory.FormatBytes(totalBytes));
            }
        }
        finally
        {
            LargeScanBtn.IsEnabled = true;
            LargeCancelBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void LargeCancel_Click(object sender, RoutedEventArgs e) => _largeScanCts?.Cancel();

    private void LargeOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (LargeFilesGrid.SelectedItem is LargeFileItem item)
            LargeFileHunterService.OpenFileLocation(item.FullPath);
    }

    private void LargeRecycle_Click(object sender, RoutedEventArgs e)
    {
        if (LargeFilesGrid.SelectedItem is not LargeFileItem item) return;

        var confirm = MessageBox.Show(
            Loc.Format("LargeRecycleConfirmMsg", item.Name, item.SizeDisplay),
            Loc.Get("LargeRecycleConfirmTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        if (LargeFileHunterService.RecycleFile(item.FullPath))
        {
            _cachedLargeFiles.Remove(item);
            LargeFilesGrid.ItemsSource = null;
            LargeFilesGrid.ItemsSource = _cachedLargeFiles;
            var msg = Loc.Format("LargeRecycledLog", item.Name, item.SizeDisplay);
            LargeStatusText.Text = msg;
            _controller.AddLog(msg);
        }
        else
        {
            MessageBox.Show(Loc.Get("LargeRecycleFailed"), "PulseBoost", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // --- Network, Windows Tweaks & Service Pauser ---
    private void RefreshNetworkAndTweaks()
    {
        var net = _controller.NetworkToolsService.GetActiveAdapterInfo(_controller.LatestSnapshot.PingMs);
        NetAdapterInfoText.Text = Loc.Format("NetAdapterLabel", net.AdapterName, net.CurrentDns);

        bool prevInit = _isInitializing;
        _isInitializing = true;
        var state = _controller.GameTweaksService.ReadCurrentState();
        TweakGameModeToggle.IsChecked = state.WindowsGameMode;
        TweakDvrToggle.IsChecked = state.DisableGameDvr;
        TweakMouseAccelToggle.IsChecked = state.DisableMouseAccel;
        TweakHagsToggle.IsChecked = state.HardwareGpuScheduling;
        TweakNetThrottleToggle.IsChecked = state.DisableNetworkThrottling;
        _isInitializing = prevInit;
    }

    private async void NetFlushDns_Click(object sender, RoutedEventArgs e)
    {
        NetFlushDnsBtn.IsEnabled = false;
        try
        {
            var (_, msg) = await _controller.NetworkToolsService.FlushDnsCacheAsync();
            NetFeedbackText.Text = msg;
            _controller.AddLog(msg);
        }
        finally
        {
            NetFlushDnsBtn.IsEnabled = true;
        }
    }

    private async void NetDnsPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string preset) return;
        btn.IsEnabled = false;
        try
        {
            var (_, msg) = await _controller.NetworkToolsService.SetDnsPresetAsync(preset);
            NetFeedbackText.Text = msg;
            _controller.AddLog(msg);
            RefreshNetworkAndTweaks();
        }
        finally
        {
            btn.IsEnabled = true;
        }
    }

    private void TweakGameMode_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var (_, msg) = _controller.GameTweaksService.SetWindowsGameMode(TweakGameModeToggle.IsChecked == true);
        TweakFeedbackText.Text = msg;
        _controller.AddLog(msg);
    }

    private void TweakDvr_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var (_, msg) = _controller.GameTweaksService.SetDisableGameDvr(TweakDvrToggle.IsChecked == true);
        TweakFeedbackText.Text = msg;
        _controller.AddLog(msg);
    }

    private void TweakMouseAccel_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var (_, msg) = _controller.GameTweaksService.SetDisableMouseAcceleration(TweakMouseAccelToggle.IsChecked == true);
        TweakFeedbackText.Text = msg;
        _controller.AddLog(msg);
    }

    private void TweakHags_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var (_, msg) = _controller.GameTweaksService.SetHardwareGpuScheduling(TweakHagsToggle.IsChecked == true);
        TweakFeedbackText.Text = msg;
        _controller.AddLog(msg);
    }

    private void TweakNetThrottle_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var (_, msg) = _controller.GameTweaksService.SetDisableNetworkThrottling(TweakNetThrottleToggle.IsChecked == true);
        TweakFeedbackText.Text = msg;
        _controller.AddLog(msg);
    }

    private void PauseServiceCheck_Click(object sender, RoutedEventArgs e) => _controller.SyncPauseServicesSetting();

    // --- Game Mode & Blacklist Actions ---
    private void AutoGameToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _controller.SetAutoGameDetection(AutoGameToggle.IsChecked == true);
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        var name = PerformanceOptimizerService.NormalizeProcName(NewGameTextBox.Text);
        if (string.IsNullOrWhiteSpace(name)) return;
        AddGameInternal(name);
        NewGameTextBox.Clear();
    }

    private void AddGameInternal(string name)
    {
        var s = _controller.SettingsService.Settings;
        if (!s.GameList.Any(g => g.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            s.GameList.Add(name);
            _controller.SettingsService.Save();
            RefreshGameAndBlacklistUi();
            _controller.AddLog(Loc.Format("LogGameAdded", name));
        }
    }

    private void RemoveGame_Click(object sender, RoutedEventArgs e)
    {
        if (GameListBox.SelectedItem is not string selected) return;
        _controller.SettingsService.Settings.GameList.RemoveAll(g => g.Equals(selected, StringComparison.OrdinalIgnoreCase));
        _controller.SettingsService.Save();
        RefreshGameAndBlacklistUi();
        _controller.AddLog(Loc.Format("LogGameRemoved", selected));
    }

    private void AddBlacklist_Click(object sender, RoutedEventArgs e)
    {
        var name = PerformanceOptimizerService.NormalizeProcName(NewBlacklistTextBox.Text);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (SystemMonitorService.ProtectedProcesses.Contains(name))
        {
            MessageBox.Show(
                Loc.Format("ProtectedDialogMsg", name),
                Loc.Get("ProtectedDialogTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }
        AddBlacklistInternal(name, Loc.Get("NoteAddedByUser"));
        NewBlacklistTextBox.Clear();
    }

    private void AddBlacklistInternal(string name, string note)
    {
        var s = _controller.SettingsService.Settings;
        if (!s.Blacklist.Any(b => b.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            s.Blacklist.Add(new BlacklistEntry { ProcessName = name, Note = note, IsEnabled = true });
            _controller.SettingsService.Save();
            RefreshGameAndBlacklistUi();
            _controller.AddLog(Loc.Format("LogBlacklistAdded", name));
        }
    }

    private void BlacklistCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _controller.SettingsService.Save();
    }

    private void RemoveBlacklistItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string procName) return;
        _controller.SettingsService.Settings.Blacklist.RemoveAll(b => b.ProcessName.Equals(procName, StringComparison.OrdinalIgnoreCase));
        _controller.SettingsService.Save();
        RefreshGameAndBlacklistUi();
        _controller.AddLog(Loc.Format("LogBlacklistRemoved", procName));
    }

    // --- Windows Startup Apps Manager Actions ---
    private void RefreshStartupApps()
    {
        _cachedStartupEntries = _controller.StartupManagerService.GetStartupEntries();
        ApplyStartupFilter();
        UpdateStartupSummary();
    }

    private void ApplyStartupFilter()
    {
        var query = StartupSearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(query)
            ? _cachedStartupEntries
            : _cachedStartupEntries.Where(s =>
                s.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.Command.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        StartupAppsList.ItemsSource = null;
        StartupAppsList.ItemsSource = filtered;
    }

    private void UpdateStartupSummary()
    {
        if (StartupSummaryText is null) return;
        int total = _cachedStartupEntries.Count;
        int active = _cachedStartupEntries.Count(e => e.IsEnabled);
        int disabled = total - active;
        StartupSummaryText.Text = Loc.Format("StartupSummaryFormat", total, active, disabled);
    }

    private void StartupSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyStartupFilter();

    private void StartupRefresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshStartupApps();
        StartupActionFeedbackText.Text = string.Empty;
    }

    private void StartupEntryToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.Tag is not StartupAppEntry entry) return;
        bool wantEnabled = cb.IsChecked == true;

        if (!wantEnabled && entry.IsSystemCritical)
        {
            var confirm = MessageBox.Show(
                Loc.Format("StartupCriticalWarnMsg", entry.Name),
                Loc.Get("StartupCriticalWarnTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                cb.IsChecked = true;
                return;
            }
        }

        var (ok, msg) = _controller.StartupManagerService.SetEntryEnabled(entry, wantEnabled);
        cb.IsChecked = entry.IsEnabled;
        StartupActionFeedbackText.Text = msg;
        _controller.AddLog(msg);
        UpdateStartupSummary();
        if (!ok)
            MessageBox.Show(msg, "PulseBoost", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void StartupAddApp_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Get("StartupAddDialogTitle"),
            Filter = Loc.Get("StartupAddDialogFilter"),
            CheckFileExists = true
        };

        if (dlg.ShowDialog(this) != true)
            return;

        var appName = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
        var (ok, msg) = _controller.StartupManagerService.AddUserStartupApp(appName, dlg.FileName);
        StartupActionFeedbackText.Text = msg;
        _controller.AddLog(msg);
        if (ok)
            RefreshStartupApps();
        else
            MessageBox.Show(msg, "PulseBoost", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void StartupOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is StartupAppEntry entry)
            StartupManagerService.OpenFileLocation(entry);
    }

    private void StartupDeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not StartupAppEntry entry) return;

        var confirm = MessageBox.Show(
            Loc.Format("StartupDeleteConfirmMsg", entry.Name),
            Loc.Get("StartupDeleteConfirmTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        var (ok, msg) = _controller.StartupManagerService.DeleteEntry(entry);
        StartupActionFeedbackText.Text = msg;
        _controller.AddLog(msg);
        if (ok)
            RefreshStartupApps();
        else
            MessageBox.Show(msg, "PulseBoost", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    // --- Settings Actions ---
    private void SetHotkeysToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _controller.SetGlobalHotkeysEnabled(SetHotkeysToggle.IsChecked == true);
    }

    private void RamGuardThresholdCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || RamGuardThresholdCombo.SelectedIndex < 0) return;
        int idx = Math.Clamp(RamGuardThresholdCombo.SelectedIndex, 0, RamGuardThresholds.Length - 1);
        _controller.SettingsService.Settings.AutoRamGuardMinFreeMb = RamGuardThresholds[idx].Mb;
        _controller.SettingsService.Save();
    }

    private void SetStartupToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        bool enable = SetStartupToggle.IsChecked == true;
        var s = _controller.SettingsService.Settings;
        var (ok, msg) = StartupService.SetEnabled(enable, s.StartInGadgetMode);
        s.StartWithWindows = ok ? enable : StartupService.IsEnabled();
        SetStartupToggle.IsChecked = s.StartWithWindows;
        StartupStatusNote.Text = msg;
        _controller.SettingsService.Save();
        _controller.AddLog($"⚙ {msg}");
    }

    private void SettingsOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var s = _controller.SettingsService.Settings;
        s.AutoRamGuardEnabled = SetAutoRamGuardToggle.IsChecked == true;
        s.StartInGadgetMode = SetStartGadgetToggle.IsChecked == true;
        s.GadgetAlwaysOnTop = SetGadgetTopmostToggle.IsChecked == true;
        s.BoostSwitchPowerPlan = SetPowerPlanToggle.IsChecked == true;
        s.BoostPurgeStandbyRam = SetStandbyRamToggle.IsChecked == true;
        s.BoostTimerResolution = SetTimerResToggle.IsChecked == true;
        s.BoostThrottleBackground = SetThrottleToggle.IsChecked == true;
        s.BoostPauseServices = SetPauseServicesToggle.IsChecked == true;
        s.BoostCloseBlacklist = SetCloseBlacklistToggle.IsChecked == true;
        _controller.SettingsService.Save();
        _controller.ApplyGadgetSettings();

        if (s.StartWithWindows)
            StartupService.SetEnabled(true, s.StartInGadgetMode);
    }

    private void GadgetOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || GadgetOpacityLabel is null) return;
        GadgetOpacityLabel.Text = $"{e.NewValue * 100:F0}%";
        _controller.SettingsService.Settings.GadgetOpacity = e.NewValue;
        _controller.SettingsService.Save();
        _controller.ApplyGadgetSettings();
    }

    private void ToggleGadgetBtn_Click(object sender, RoutedEventArgs e) => _controller.ToggleGadget();
}
