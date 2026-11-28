using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using PulseBoost.Models;
using PulseBoost.Native;
using PulseBoost.Services;

namespace PulseBoost;

public sealed class AppController : IDisposable
{
    public SettingsService SettingsService { get; }
    public SystemMonitorService MonitorService { get; }
    public HardwareSensorService HardwareSensorService { get; }
    public ServicePauserService ServicePauserService { get; }
    public PerformanceOptimizerService OptimizerService { get; }
    public DiskCleanerService DiskCleanerService { get; }
    public LargeFileHunterService LargeFileHunterService { get; }
    public GameDetectorService GameDetectorService { get; }
    public StartupManagerService StartupManagerService { get; }
    public NetworkToolsService NetworkToolsService { get; }
    public GameTweaksService GameTweaksService { get; }
    public HotkeyService HotkeyService { get; }
    public TrayService TrayService { get; }

    public ObservableCollection<string> ActivityLogs { get; } = [];
    public ObservableCollection<DiskCleanCategory> CleanCategories { get; } = [];
    public ObservableCollection<PauseableServiceEntry> PauseableServices { get; } = [];
    public List<double> CpuHistory { get; } = Enumerable.Repeat(0.0, 40).ToList();
    public List<double> RamHistory { get; } = Enumerable.Repeat(0.0, 40).ToList();

    public SystemSnapshot LatestSnapshot { get; private set; } = new();
    public bool IsAdmin { get; }
    public bool IsBusy { get; private set; }
    public string LastBoostSummary { get; private set; } = string.Empty;
    private bool _hasBoostSummary;

    public event Action<SystemSnapshot>? SnapshotUpdated;
    public event Action<string>? StatusToast;
    public event Action? BoostStateChanged;

    private readonly DispatcherTimer _monitorTimer;
    private readonly DispatcherTimer _gameTimer;
    private readonly DispatcherTimer _pingTimer;
    private MainWindow? _mainWindow;
    private GadgetWindow? _gadgetWindow;
    private long _lastPingMs = -1;
    private bool _pingInFlight;
    private DateTime _lastAutoRamGuardUtc = DateTime.MinValue;
    private bool _disposed;

    public AppController()
    {
        IsAdmin = Win32Api.IsRunningAsAdministrator();
        SettingsService = new SettingsService();
        Loc.SetLanguage(SettingsService.Settings.Language, notify: false);

        LastBoostSummary = Loc.Get("LastBoostNever");

        MonitorService = new SystemMonitorService();
        HardwareSensorService = new HardwareSensorService();
        ServicePauserService = new ServicePauserService();
        OptimizerService = new PerformanceOptimizerService(ServicePauserService);
        DiskCleanerService = new DiskCleanerService();
        LargeFileHunterService = new LargeFileHunterService();
        GameDetectorService = new GameDetectorService();
        StartupManagerService = new StartupManagerService();
        NetworkToolsService = new NetworkToolsService();
        GameTweaksService = new GameTweaksService();
        HotkeyService = new HotkeyService();

        SettingsService.Settings.StartWithWindows = StartupService.IsEnabled();

        foreach (var cat in DiskCleanerService.CreateCategories())
            CleanCategories.Add(cat);

        var savedSvcs = new HashSet<string>(SettingsService.Settings.PauseServices, StringComparer.OrdinalIgnoreCase);
        foreach (var svc in ServicePauserService.CreateDefaultEntries())
        {
            svc.IsSelected = savedSvcs.Contains(svc.ServiceName);
            PauseableServices.Add(svc);
        }

        TrayService = new TrayService(SettingsService.Settings.AutoGameDetection);
        TrayService.OpenDashboardRequested += () => RunOnUi(ShowDashboard);
        TrayService.ToggleGadgetRequested += () => RunOnUi(ToggleGadget);
        TrayService.TurboBoostRequested += () => RunOnUi(async () => await ExecuteTurboBoostAsync());
        TrayService.RestoreNormalRequested += () => RunOnUi(ExecuteRestoreNormal);
        TrayService.AutoGameToggled += enabled => RunOnUi(() => SetAutoGameDetection(enabled));
        TrayService.LanguageChangeRequested += lang => RunOnUi(() => SetLanguage(lang));
        TrayService.ExitRequested += () => RunOnUi(ShutdownApp);

        HotkeyService.BoostHotkeyPressed += () => RunOnUi(async () =>
        {
            AddLog(Loc.Get("LogHotkeyBoost"));
            await ExecuteTurboBoostAsync();
        });
        HotkeyService.RamHotkeyPressed += () => RunOnUi(async () =>
        {
            AddLog(Loc.Get("LogHotkeyRam"));
            await ExecuteRamCleanOnlyAsync();
        });
        HotkeyService.GadgetHotkeyPressed += () => RunOnUi(ToggleGadget);

        GameDetectorService.GameDetected += gameName => RunOnUi(async () =>
        {
            if (!SettingsService.Settings.AutoGameDetection) return;
            AddLog(Loc.Format("LogGameDetected", gameName));
            TrayService.ShowBalloon(
                Loc.Get("BalloonGameDetectedTitle"),
                Loc.Format("BalloonGameDetectedMsg", gameName));
            await ExecuteTurboBoostAsync(gameName);
        });

        GameDetectorService.GameExited += gameName => RunOnUi(() =>
        {
            if (!SettingsService.Settings.AutoGameDetection) return;
            AddLog(Loc.Format("LogGameExited", gameName));
            ExecuteRestoreNormal();
            TrayService.ShowBalloon(
                Loc.Get("BalloonGameExitedTitle"),
                Loc.Format("BalloonGameExitedMsg", gameName));
        });

        _monitorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _monitorTimer.Tick += (_, _) => TickMonitor();

        _gameTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _gameTimer.Tick += (_, _) =>
        {
            if (SettingsService.Settings.AutoGameDetection)
                GameDetectorService.Poll(SettingsService.Settings.GameList);

            CheckAutoRamGuard();
        };

        _pingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _pingTimer.Tick += async (_, _) => await RefreshPingAsync();

        AddLog(IsAdmin ? Loc.Get("LogStartedAdmin") : Loc.Get("LogStartedStandard"));
    }

    public void Start(bool startInGadgetMode)
    {
        HotkeyService.Initialize(SettingsService.Settings.GlobalHotkeysEnabled);

        _ = MonitorService.CaptureSnapshot(HardwareSensorService.ReadGpuMetrics(), _lastPingMs);
        _monitorTimer.Start();
        _gameTimer.Start();
        _pingTimer.Start();
        _ = RefreshPingAsync();

        _mainWindow = new MainWindow(this);
        _gadgetWindow = new GadgetWindow(this);

        if (startInGadgetMode || SettingsService.Settings.StartInGadgetMode)
            ShowGadget();
        else
            ShowDashboard();
    }

    public void SyncPauseServicesSetting()
    {
        SettingsService.Settings.PauseServices = PauseableServices
            .Where(s => s.IsSelected)
            .Select(s => s.ServiceName)
            .ToList();
        SettingsService.Save();
    }

    public void SetGlobalHotkeysEnabled(bool enabled)
    {
        SettingsService.Settings.GlobalHotkeysEnabled = enabled;
        SettingsService.Save();
        HotkeyService.SetEnabled(enabled);
        AddLog(enabled ? Loc.Get("LogHotkeysOn") : Loc.Get("LogHotkeysOff"));
    }

    public void SetLanguage(string langCode)
    {
        var normalized = string.Equals(langCode, "tr", StringComparison.OrdinalIgnoreCase) ? "tr" : "en";
        if (SettingsService.Settings.Language == normalized && Loc.CurrentLanguage == normalized)
            return;

        SettingsService.Settings.Language = normalized;
        SettingsService.Save();

        Loc.SetLanguage(normalized, notify: true);

        if (!_hasBoostSummary)
            LastBoostSummary = Loc.Get("LastBoostNever");

        foreach (var cat in CleanCategories)
            cat.RefreshLocalization();

        foreach (var svc in PauseableServices)
            svc.RefreshLocalization();

        TrayService.RefreshLanguage();
        AddLog(Loc.Get("LogLanguageChanged"));
        TickMonitor();
        BoostStateChanged?.Invoke();
    }

    private async Task RefreshPingAsync()
    {
        if (_pingInFlight || _disposed) return;
        _pingInFlight = true;
        try
        {
            _lastPingMs = await NetworkToolsService.MeasurePingAsync();
        }
        finally
        {
            _pingInFlight = false;
        }
    }

    private void CheckAutoRamGuard()
    {
        var s = SettingsService.Settings;
        if (!s.AutoRamGuardEnabled || IsBusy) return;
        if ((DateTime.UtcNow - _lastAutoRamGuardUtc).TotalSeconds < 45) return;

        double availMb = PerformanceOptimizerService.GetAvailableRamMb();
        if (availMb > 0 && availMb < s.AutoRamGuardMinFreeMb)
        {
            _lastAutoRamGuardUtc = DateTime.UtcNow;
            _ = RunAutoRamGuardPurgeAsync(availMb);
        }
    }

    private async Task RunAutoRamGuardPurgeAsync(double triggeredAvailMb)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var res = await OptimizerService.RunRamCleanOnlyAsync(
                SettingsService.Settings.BoostPurgeStandbyRam,
                SettingsService.Settings.GameList);

            AddLog(Loc.Format("LogAutoRamGuardTriggered", triggeredAvailMb, res.FreedRamMb));
            if (res.FreedRamMb >= 25)
                StatusToast?.Invoke(Loc.Format("ToastAutoRamGuard", res.FreedRamMb));
            TickMonitor();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void TickMonitor()
    {
        var gpu = HardwareSensorService.ReadGpuMetrics();
        var snap = MonitorService.CaptureSnapshot(gpu, _lastPingMs);
        LatestSnapshot = snap;

        CpuHistory.RemoveAt(0);
        CpuHistory.Add(snap.CpuPercent);
        RamHistory.RemoveAt(0);
        RamHistory.Add(snap.RamPercent);

        TrayService.UpdateState(
            SettingsService.Settings.AutoGameDetection,
            OptimizerService.IsBoostActive,
            snap.CpuPercent,
            snap.RamPercent);

        SnapshotUpdated?.Invoke(snap);
    }

    private void RefreshPausedServiceTags()
    {
        var pausedSet = new HashSet<string>(ServicePauserService.PausedServices, StringComparer.OrdinalIgnoreCase);
        foreach (var svc in PauseableServices)
            svc.IsCurrentlyPausedByUs = pausedSet.Contains(svc.ServiceName);
    }

    public async Task<BoostResult?> ExecuteTurboBoostAsync(string? detectedGame = null)
    {
        if (IsBusy) return null;
        IsBusy = true;
        BoostStateChanged?.Invoke();

        try
        {
            SyncPauseServicesSetting();
            var game = detectedGame ?? GameDetectorService.ActiveGame;
            var res = await OptimizerService.RunTurboBoostAsync(SettingsService.Settings, game);

            foreach (var log in res.Logs)
                AddLog(log);

            _hasBoostSummary = true;
            LastBoostSummary = res.FreedRamMb >= 10
                ? Loc.Format("SummaryBoostFreed", res.FreedRamMb, res.ActivePowerPlan)
                : Loc.Format("SummaryBoostOpt", res.ActivePowerPlan);

            if (res.ClosedBlacklistCount > 0)
                LastBoostSummary += Loc.Format("SummaryClosedApps", res.ClosedBlacklistCount);

            RefreshPausedServiceTags();
            StatusToast?.Invoke(LastBoostSummary);
            TickMonitor();
            return res;
        }
        finally
        {
            IsBusy = false;
            BoostStateChanged?.Invoke();
        }
    }

    public async Task<BoostResult?> ExecuteRamCleanOnlyAsync()
    {
        if (IsBusy) return null;
        IsBusy = true;
        BoostStateChanged?.Invoke();

        try
        {
            var res = await OptimizerService.RunRamCleanOnlyAsync(
                SettingsService.Settings.BoostPurgeStandbyRam,
                SettingsService.Settings.GameList);

            foreach (var log in res.Logs)
                AddLog(log);

            var msg = Loc.Format("ToastRamOnly", res.FreedRamMb, res.TrimmedProcessCount);
            StatusToast?.Invoke(msg);
            TickMonitor();
            return res;
        }
        finally
        {
            IsBusy = false;
            BoostStateChanged?.Invoke();
        }
    }

    public void ExecuteRestoreNormal()
    {
        var logs = OptimizerService.RestoreNormalMode();
        foreach (var log in logs)
            AddLog(log);

        RefreshPausedServiceTags();
        _hasBoostSummary = true;
        LastBoostSummary = Loc.Get("SummaryRestored");
        StatusToast?.Invoke(Loc.Get("ToastRestored"));
        BoostStateChanged?.Invoke();
        TickMonitor();
    }

    public async Task<CleanResult?> ExecuteQuickTempCleanAsync()
    {
        if (IsBusy) return null;
        IsBusy = true;
        BoostStateChanged?.Invoke();

        try
        {
            var safeQuickCats = CleanCategories
                .Where(c => c.Id is "user_temp" or "win_temp" or "crash_logs")
                .ToList();

            var prevStates = safeQuickCats.ToDictionary(c => c.Id, c => c.IsSelected);
            foreach (var c in safeQuickCats) c.IsSelected = true;

            var res = await DiskCleanerService.CleanSelectedAsync(safeQuickCats);

            foreach (var c in safeQuickCats) c.IsSelected = prevStates[c.Id];
            foreach (var log in res.Logs) AddLog(log);

            var msg = res.FreedBytes > 0
                ? Loc.Format("ToastQuickCleanFreed", DiskCleanCategory.FormatBytes(res.FreedBytes))
                : Loc.Get("ToastQuickCleanEmpty");
            StatusToast?.Invoke(msg);
            TickMonitor();
            return res;
        }
        finally
        {
            IsBusy = false;
            BoostStateChanged?.Invoke();
        }
    }

    public void SetAutoGameDetection(bool enabled)
    {
        SettingsService.Settings.AutoGameDetection = enabled;
        SettingsService.Save();
        AddLog(enabled ? Loc.Get("LogAutoGameOn") : Loc.Get("LogAutoGameOff"));
        BoostStateChanged?.Invoke();
    }

    public void ShowDashboard()
    {
        if (_mainWindow is null) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    public void SwitchToGadgetMode()
    {
        _mainWindow?.Hide();
        ShowGadget();
    }

    public void ShowGadget()
    {
        if (_gadgetWindow is null) return;
        _gadgetWindow.ApplySettings();
        _gadgetWindow.Show();
    }

    public void HideGadget() => _gadgetWindow?.Hide();

    public void ToggleGadget()
    {
        if (_gadgetWindow is null) return;
        if (_gadgetWindow.IsVisible)
            _gadgetWindow.Hide();
        else
            ShowGadget();
    }

    public void ApplyGadgetSettings() => _gadgetWindow?.ApplySettings();

    public void AddLog(string message)
    {
        RunOnUi(() =>
        {
            var entry = $"[{DateTime.Now:HH:mm:ss}] {message}";
            ActivityLogs.Insert(0, entry);
            while (ActivityLogs.Count > 100)
                ActivityLogs.RemoveAt(ActivityLogs.Count - 1);
        });
    }

    public void ShutdownApp()
    {
        if (OptimizerService.IsBoostActive)
            OptimizerService.RestoreNormalMode();
        SettingsService.Save();
        Dispose();
        Application.Current.Shutdown();
    }

    private static void RunOnUi(Action action)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp is null || disp.CheckAccess())
            action();
        else
            disp.Invoke(action);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _monitorTimer.Stop();
        _gameTimer.Stop();
        _pingTimer.Stop();
        HotkeyService.Dispose();
        HardwareSensorService.Dispose();
        TrayService.Dispose();
    }
}
