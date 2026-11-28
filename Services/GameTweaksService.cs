using PulseBoost.Native;
using Microsoft.Win32;

namespace PulseBoost.Services;

public sealed class GameTweaksState
{
    public bool WindowsGameMode { get; init; }
    public bool DisableGameDvr { get; init; }
    public bool DisableMouseAccel { get; init; }
    public bool HardwareGpuScheduling { get; init; }
    public bool DisableNetworkThrottling { get; init; }
}

public sealed class GameTweaksService
{
    public GameTweaksState ReadCurrentState()
    {
        return new GameTweaksState
        {
            WindowsGameMode = ReadDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1) == 1,
            DisableGameDvr = ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 1) == 0 &&
                             ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 1) == 0,
            DisableMouseAccel = IsMouseAccelerationDisabled(),
            HardwareGpuScheduling = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1) == 2,
            DisableNetworkThrottling = ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", 10) == unchecked((int)0xFFFFFFFF)
        };
    }

    public (bool Ok, string Message) SetWindowsGameMode(bool enable)
    {
        try
        {
            WriteDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", enable ? 1 : 0);
            WriteDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", enable ? 1 : 0);
            return (true, enable ? Loc.Get("TweakGameModeOn") : Loc.Get("TweakGameModeOff"));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("TweakFailed", ex.Message));
        }
    }

    public (bool Ok, string Message) SetDisableGameDvr(bool disableDvr)
    {
        try
        {
            int val = disableDvr ? 0 : 1;
            WriteDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", val);
            WriteDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", val);
            return (true, disableDvr ? Loc.Get("TweakDvrDisabled") : Loc.Get("TweakDvrEnabled"));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("TweakFailed", ex.Message));
        }
    }

    public (bool Ok, string Message) SetDisableMouseAcceleration(bool disableAccel)
    {
        try
        {
            int[] mouseParams = new int[3];
            Win32Api.SystemParametersInfo(Win32Api.SPI_GETMOUSE, 0, mouseParams, 0);

            if (disableAccel)
            {
                mouseParams[0] = 0;
                mouseParams[1] = 0;
                mouseParams[2] = 0;
            }
            else
            {
                mouseParams[0] = 6;
                mouseParams[1] = 10;
                mouseParams[2] = 1;
            }

            Win32Api.SystemParametersInfo(
                Win32Api.SPI_SETMOUSE,
                0,
                mouseParams,
                Win32Api.SPIF_UPDATEINIFILE | Win32Api.SPIF_SENDCHANGE);

            using var key = Registry.CurrentUser.CreateSubKey(@"Control Panel\Mouse", true);
            key?.SetValue("MouseSpeed", disableAccel ? "0" : "1", RegistryValueKind.String);
            key?.SetValue("MouseThreshold1", disableAccel ? "0" : "6", RegistryValueKind.String);
            key?.SetValue("MouseThreshold2", disableAccel ? "0" : "10", RegistryValueKind.String);

            return (true, disableAccel ? Loc.Get("TweakMouseAccelOff") : Loc.Get("TweakMouseAccelOn"));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("TweakFailed", ex.Message));
        }
    }

    public (bool Ok, string Message) SetHardwareGpuScheduling(bool enable)
    {
        try
        {
            WriteDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", enable ? 2 : 1);
            return (true, enable ? Loc.Get("TweakHagsOn") : Loc.Get("TweakHagsOff"));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("TweakFailed", ex.Message));
        }
    }

    public (bool Ok, string Message) SetDisableNetworkThrottling(bool disableThrottling)
    {
        try
        {
            int netVal = disableThrottling ? unchecked((int)0xFFFFFFFF) : 10;
            int respVal = disableThrottling ? 0 : 20;
            const string path = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
            WriteDword(Registry.LocalMachine, path, "NetworkThrottlingIndex", netVal);
            WriteDword(Registry.LocalMachine, path, "SystemResponsiveness", respVal);
            return (true, disableThrottling ? Loc.Get("TweakNetThrottleOff") : Loc.Get("TweakNetThrottleOn"));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("TweakFailed", ex.Message));
        }
    }

    private static bool IsMouseAccelerationDisabled()
    {
        try
        {
            int[] mouseParams = new int[3];
            if (Win32Api.SystemParametersInfo(Win32Api.SPI_GETMOUSE, 0, mouseParams, 0))
                return mouseParams[2] == 0;
        }
        catch { }

        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse", false);
        return key?.GetValue("MouseSpeed")?.ToString() == "0";
    }

    private static int ReadDword(RegistryKey hive, string subKey, string name, int fallback)
    {
        try
        {
            using var key = hive.OpenSubKey(subKey, false);
            var val = key?.GetValue(name);
            if (val is int i) return i;
            if (val is uint u) return unchecked((int)u);
        }
        catch { }
        return fallback;
    }

    private static void WriteDword(RegistryKey hive, string subKey, string name, int value)
    {
        using var key = hive.CreateSubKey(subKey, true);
        key?.SetValue(name, value, RegistryValueKind.DWord);
    }
}
