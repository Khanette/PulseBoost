using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PulseBoost.Models;
using PulseBoost.Native;
using PulseBoost.Services;

namespace PulseBoost;

public partial class GadgetWindow : Window
{
    private readonly AppController _controller;
    private readonly DispatcherTimer _toastResetTimer;
    private string? _activeToast;

    public GadgetWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;

        _toastResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _toastResetTimer.Tick += (_, _) =>
        {
            _toastResetTimer.Stop();
            _activeToast = null;
            UpdateFromSnapshot(_controller.LatestSnapshot);
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Api.HideFromAltTab(hwnd);
        };

        Loaded += (_, _) =>
        {
            ApplySettings();
            ApplyLanguage();
            PositionWindow();
            UpdateFromSnapshot(_controller.LatestSnapshot);
            UpdateBoostUi();
        };

        _controller.SnapshotUpdated += snap => Dispatcher.Invoke(() => UpdateFromSnapshot(snap));
        _controller.BoostStateChanged += () => Dispatcher.Invoke(UpdateBoostUi);
        _controller.StatusToast += msg => Dispatcher.Invoke(() => ShowToast(msg));
        Loc.LanguageChanged += () => Dispatcher.Invoke(() =>
        {
            ApplyLanguage();
            UpdateFromSnapshot(_controller.LatestSnapshot);
            UpdateBoostUi();
        });
    }

    public void ApplyLanguage()
    {
        CtxBoost.Header = Loc.Get("GadgetCtxBoost");
        CtxRestore.Header = Loc.Get("GadgetCtxRestore");
        CtxAlwaysOnTop.Header = Loc.Get("GadgetCtxTopmost");
        CtxOpacity.Header = Loc.Get("GadgetCtxOpacity");
        CtxOp100.Header = Loc.Get("GadgetCtxOp100");
        CtxOp90.Header = Loc.Get("GadgetCtxOp90");
        CtxOp75.Header = Loc.Get("GadgetCtxOp75");
        CtxOp60.Header = Loc.Get("GadgetCtxOp60");
        CtxLang.Header = Loc.Get("TrayLanguage");
        CtxLangEn.IsChecked = !Loc.IsTurkish;
        CtxLangTr.IsChecked = Loc.IsTurkish;
        CtxDashboard.Header = Loc.Get("GadgetCtxDashboard");
        CtxHide.Header = Loc.Get("GadgetCtxHide");
        CtxExit.Header = Loc.Get("GadgetCtxExit");

        PinBtn.ToolTip = Loc.Get("GadgetPinTip");
        ExpandBtn.ToolTip = Loc.Get("GadgetExpandTip");
        HideBtn.ToolTip = Loc.Get("GadgetHideTip");
        RamOnlyBtn.ToolTip = Loc.Get("GadgetRamTip");
        QuickCleanBtn.ToolTip = Loc.Get("GadgetCleanTip");
    }

    private void PositionWindow()
    {
        var s = _controller.SettingsService.Settings;
        var area = SystemParameters.WorkArea;

        if (s.GadgetLeft >= area.Left && s.GadgetLeft + Width <= area.Right + 40 &&
            s.GadgetTop >= area.Top && s.GadgetTop + Height <= area.Bottom + 40)
        {
            Left = s.GadgetLeft;
            Top = s.GadgetTop;
        }
        else
        {
            Left = area.Right - Width - 18;
            Top = area.Top + 18;
        }
    }

    public void ApplySettings()
    {
        var s = _controller.SettingsService.Settings;
        Topmost = s.GadgetAlwaysOnTop;
        Opacity = Math.Clamp(s.GadgetOpacity, 0.4, 1.0);
        CtxAlwaysOnTop.IsChecked = s.GadgetAlwaysOnTop;
        PinBtn.Opacity = s.GadgetAlwaysOnTop ? 1.0 : 0.45;
    }

    private void UpdateFromSnapshot(SystemSnapshot snap)
    {
        CpuBar.Value = snap.CpuPercent;
        CpuText.Text = $"{snap.CpuPercent:F0}%";
        CpuBar.Foreground = GetMetricBrush(snap.CpuPercent);

        RamBar.Value = snap.RamPercent;
        RamText.Text = $"{snap.RamUsedGb:F1} / {snap.RamTotalGb:F0} GB";
        RamBar.Foreground = GetMetricBrush(snap.RamPercent);

        if (snap.GpuAvailable)
        {
            GpuRow.Visibility = Visibility.Visible;
            GpuBar.Value = snap.GpuPercent;
            GpuBar.Foreground = snap.GpuTempC >= 82
                ? (Brush)FindResource("AccentRedBrush")
                : snap.GpuTempC >= 72
                    ? (Brush)FindResource("AccentAmberBrush")
                    : (Brush)FindResource("AccentGreenBrush");
            GpuText.Text = Loc.Format("GadgetGpuFormat", snap.GpuPercent, snap.GpuTempC);
            GpuText.Foreground = GpuBar.Foreground;
        }
        else
        {
            GpuRow.Visibility = Visibility.Collapsed;
        }

        if (snap.PingMs >= 0)
        {
            PingText.Text = Loc.Format("GadgetPingFormat", snap.PingMs);
            PingText.Foreground = snap.PingMs <= 45
                ? (Brush)FindResource("AccentGreenBrush")
                : snap.PingMs <= 95
                    ? (Brush)FindResource("AccentAmberBrush")
                    : (Brush)FindResource("AccentRedBrush");
        }
        else
        {
            PingText.Text = "-- ms";
            PingText.Foreground = (Brush)FindResource("TextMutedBrush");
        }

        DiskFreeText.Text = Loc.Format("GadgetDiskFree", snap.DiskFreeGb);

        if (_activeToast is null)
        {
            StatusLineText.Text = snap.BottleneckStatus;
            StatusLineText.Foreground = snap.BottleneckSeverity switch
            {
                "Critical" => (Brush)FindResource("AccentRedBrush"),
                "Warning" => (Brush)FindResource("AccentAmberBrush"),
                _ => (Brush)FindResource("AccentGreenBrush")
            };
        }

        DrawSparkline(CpuSparkLine, _controller.CpuHistory);
        DrawSparkline(RamSparkLine, _controller.RamHistory);
    }

    private void DrawSparkline(System.Windows.Shapes.Polyline line, List<double> values)
    {
        double w = MiniSparkCanvas.ActualWidth > 10 ? MiniSparkCanvas.ActualWidth : 240;
        double h = MiniSparkCanvas.ActualHeight > 5 ? MiniSparkCanvas.ActualHeight : 22;
        if (values.Count < 2) return;

        var pts = new PointCollection(values.Count);
        double step = w / (values.Count - 1);
        for (int i = 0; i < values.Count; i++)
        {
            double x = i * step;
            double y = h - (Math.Clamp(values[i], 0, 100) / 100.0 * (h - 2)) - 1;
            pts.Add(new Point(x, y));
        }
        line.Points = pts;
    }

    private void UpdateBoostUi()
    {
        bool busy = _controller.IsBusy;
        bool boosted = _controller.OptimizerService.IsBoostActive;
        string? game = _controller.GameDetectorService.ActiveGame;

        BoostBtn.IsEnabled = !busy;
        RamOnlyBtn.IsEnabled = !busy;
        QuickCleanBtn.IsEnabled = !busy;

        if (busy)
        {
            BoostBtn.Content = Loc.Get("GadgetBusyBtn");
            return;
        }

        if (!string.IsNullOrWhiteSpace(game))
        {
            ModeBadgeText.Text = $"🎮 {game}";
            ModeBadgeText.Foreground = (Brush)FindResource("AccentGreenBrush");
            StatusDot.Fill = (Brush)FindResource("AccentGreenBrush");
            RootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(160, 0, 230, 118));
            BoostBtn.Content = Loc.Get("GadgetReboostBtn");
        }
        else if (boosted)
        {
            ModeBadgeText.Text = Loc.Get("StateTurboActive");
            ModeBadgeText.Foreground = (Brush)FindResource("AccentGreenBrush");
            StatusDot.Fill = (Brush)FindResource("AccentGreenBrush");
            RootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(150, 0, 230, 118));
            BoostBtn.Content = Loc.Get("GadgetRestoreBtn");
        }
        else
        {
            ModeBadgeText.Text = Loc.Get("StateReady");
            ModeBadgeText.Foreground = (Brush)FindResource("AccentCyanBrush");
            StatusDot.Fill = (Brush)FindResource("AccentCyanBrush");
            RootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(75, 0, 229, 255));
            BoostBtn.Content = Loc.Get("GadgetBoostBtn");
        }
    }

    private void ShowToast(string message)
    {
        _activeToast = message;
        StatusLineText.Text = message;
        StatusLineText.Foreground = (Brush)FindResource("AccentCyanBrush");
        _toastResetTimer.Stop();
        _toastResetTimer.Start();
    }

    private Brush GetMetricBrush(double pct)
    {
        if (pct >= 84) return (Brush)FindResource("AccentRedBrush");
        if (pct >= 68) return (Brush)FindResource("AccentAmberBrush");
        return (Brush)FindResource("AccentCyanBrush");
    }

    private void DragWindow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try
        {
            DragMove();
            var s = _controller.SettingsService.Settings;
            s.GadgetLeft = Left;
            s.GadgetTop = Top;
            _controller.SettingsService.Save();
        }
        catch { }
    }

    private async void BoostClick(object sender, RoutedEventArgs e)
    {
        if (_controller.OptimizerService.IsBoostActive && string.IsNullOrWhiteSpace(_controller.GameDetectorService.ActiveGame))
            _controller.ExecuteRestoreNormal();
        else
            await _controller.ExecuteTurboBoostAsync();
    }

    private void RestoreClick(object sender, RoutedEventArgs e) => _controller.ExecuteRestoreNormal();
    private async void RamOnlyClick(object sender, RoutedEventArgs e) => await _controller.ExecuteRamCleanOnlyAsync();
    private async void QuickCleanClick(object sender, RoutedEventArgs e) => await _controller.ExecuteQuickTempCleanAsync();

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        var s = _controller.SettingsService.Settings;
        s.GadgetAlwaysOnTop = !s.GadgetAlwaysOnTop;
        _controller.SettingsService.Save();
        ApplySettings();
    }

    private void PinToggleMenuClick(object sender, RoutedEventArgs e)
    {
        var s = _controller.SettingsService.Settings;
        s.GadgetAlwaysOnTop = CtxAlwaysOnTop.IsChecked;
        _controller.SettingsService.Save();
        ApplySettings();
    }

    private void OpacityMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && double.TryParse(mi.Tag?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out double val))
        {
            _controller.SettingsService.Settings.GadgetOpacity = val;
            _controller.SettingsService.Save();
            ApplySettings();
        }
    }

    private void LangEnClick(object sender, RoutedEventArgs e) => _controller.SetLanguage("en");
    private void LangTrClick(object sender, RoutedEventArgs e) => _controller.SetLanguage("tr");

    private void ExpandClick(object sender, RoutedEventArgs e) => _controller.ShowDashboard();
    private void HideClick(object sender, RoutedEventArgs e) => Hide();
    private void ExitClick(object sender, RoutedEventArgs e) => _controller.ShutdownApp();
}
