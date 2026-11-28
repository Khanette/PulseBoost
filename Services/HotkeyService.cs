using System.Windows.Interop;
using PulseBoost.Native;

namespace PulseBoost.Services;

public sealed class HotkeyService : IDisposable
{
    private const int HOTKEY_BOOST = 9001;
    private const int HOTKEY_RAM = 9002;
    private const int HOTKEY_GADGET = 9003;

    private const uint VK_B = 0x42;
    private const uint VK_R = 0x52;
    private const uint VK_G = 0x47;

    private HwndSource? _hwndSource;
    private bool _registered;
    private bool _disposed;

    public event Action? BoostHotkeyPressed;
    public event Action? RamHotkeyPressed;
    public event Action? GadgetHotkeyPressed;

    public void Initialize(bool enable)
    {
        if (_hwndSource is null)
        {
            var parameters = new HwndSourceParameters("PulseBoostHotkeySink")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };
            _hwndSource = new HwndSource(parameters);
            _hwndSource.AddHook(WndProc);
        }

        SetEnabled(enable);
    }

    public bool SetEnabled(bool enable)
    {
        if (_hwndSource is null) return false;
        var hwnd = _hwndSource.Handle;

        if (!enable)
        {
            UnregisterAll(hwnd);
            return true;
        }

        if (_registered) return true;

        uint mods = Win32Api.MOD_CONTROL | Win32Api.MOD_SHIFT | Win32Api.MOD_NOREPEAT;
        bool ok1 = Win32Api.RegisterHotKey(hwnd, HOTKEY_BOOST, mods, VK_B);
        bool ok2 = Win32Api.RegisterHotKey(hwnd, HOTKEY_RAM, mods, VK_R);
        bool ok3 = Win32Api.RegisterHotKey(hwnd, HOTKEY_GADGET, mods, VK_G);

        _registered = ok1 || ok2 || ok3;
        return _registered;
    }

    private void UnregisterAll(IntPtr hwnd)
    {
        if (!_registered) return;
        Win32Api.UnregisterHotKey(hwnd, HOTKEY_BOOST);
        Win32Api.UnregisterHotKey(hwnd, HOTKEY_RAM);
        Win32Api.UnregisterHotKey(hwnd, HOTKEY_GADGET);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Api.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            switch (id)
            {
                case HOTKEY_BOOST:
                    BoostHotkeyPressed?.Invoke();
                    handled = true;
                    break;
                case HOTKEY_RAM:
                    RamHotkeyPressed?.Invoke();
                    handled = true;
                    break;
                case HOTKEY_GADGET:
                    GadgetHotkeyPressed?.Invoke();
                    handled = true;
                    break;
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hwndSource is not null)
        {
            UnregisterAll(_hwndSource.Handle);
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}
