using System.Drawing;
using System.Windows;
using System.Windows.Forms;

namespace PulseBoost.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _boostItem;
    private readonly ToolStripMenuItem _restoreItem;
    private readonly ToolStripMenuItem _gadgetItem;
    private readonly ToolStripMenuItem _dashboardItem;
    private readonly ToolStripMenuItem _autoGameItem;
    private readonly ToolStripMenuItem _langItem;
    private readonly ToolStripMenuItem _langEnItem;
    private readonly ToolStripMenuItem _langTrItem;
    private readonly ToolStripMenuItem _exitItem;
    private bool _disposed;

    public event Action? OpenDashboardRequested;
    public event Action? ToggleGadgetRequested;
    public event Action? TurboBoostRequested;
    public event Action? RestoreNormalRequested;
    public event Action<bool>? AutoGameToggled;
    public event Action<string>? LanguageChangeRequested;
    public event Action? ExitRequested;

    public TrayService(bool autoGameInitial)
    {
        var menu = new ContextMenuStrip();

        _boostItem = new ToolStripMenuItem();
        _boostItem.Click += (_, _) => TurboBoostRequested?.Invoke();

        _restoreItem = new ToolStripMenuItem();
        _restoreItem.Click += (_, _) => RestoreNormalRequested?.Invoke();

        _gadgetItem = new ToolStripMenuItem();
        _gadgetItem.Click += (_, _) => ToggleGadgetRequested?.Invoke();

        _dashboardItem = new ToolStripMenuItem();
        _dashboardItem.Click += (_, _) => OpenDashboardRequested?.Invoke();

        _autoGameItem = new ToolStripMenuItem
        {
            Checked = autoGameInitial,
            CheckOnClick = true
        };
        _autoGameItem.Click += (_, _) => AutoGameToggled?.Invoke(_autoGameItem.Checked);

        _langItem = new ToolStripMenuItem();
        _langEnItem = new ToolStripMenuItem("English");
        _langEnItem.Click += (_, _) => LanguageChangeRequested?.Invoke("en");
        _langTrItem = new ToolStripMenuItem("Türkçe");
        _langTrItem.Click += (_, _) => LanguageChangeRequested?.Invoke("tr");
        _langItem.DropDownItems.Add(_langEnItem);
        _langItem.DropDownItems.Add(_langTrItem);

        _exitItem = new ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(_boostItem);
        menu.Items.Add(_restoreItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_gadgetItem);
        menu.Items.Add(_dashboardItem);
        menu.Items.Add(_autoGameItem);
        menu.Items.Add(_langItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = "PulseBoost",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => OpenDashboardRequested?.Invoke();
        RefreshLanguage();
    }

    public void RefreshLanguage()
    {
        if (_disposed) return;
        _boostItem.Text = Loc.Get("TrayBoost");
        _restoreItem.Text = Loc.Get("TrayRestore");
        _gadgetItem.Text = Loc.Get("TrayToggleGadget");
        _dashboardItem.Text = Loc.Get("TrayOpenDashboard");
        _autoGameItem.Text = Loc.Get("TrayAutoGame");
        _langItem.Text = Loc.Get("TrayLanguage");
        _langEnItem.Checked = !Loc.IsTurkish;
        _langTrItem.Checked = Loc.IsTurkish;
        _exitItem.Text = Loc.Get("TrayExit");
    }

    public void UpdateState(bool autoGame, bool boostActive, double cpu, double ram)
    {
        if (_disposed) return;
        _autoGameItem.Checked = autoGame;
        var mode = boostActive ? Loc.Get("TrayModeBoosted") : Loc.Get("TrayModeReady");
        var tip = Loc.Format("TrayTipFormat", mode, cpu, ram);
        _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    public void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        if (_disposed) return;
        _notifyIcon.ShowBalloonTip(2500, title, message, icon);
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico");
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo is not null)
                return new Icon(streamInfo.Stream);
        }
        catch { }
        return SystemIcons.Application;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
