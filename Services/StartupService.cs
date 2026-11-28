using System.Diagnostics;
using PulseBoost.Native;
using Microsoft.Win32;

namespace PulseBoost.Services;

public static class StartupService
{
    private const string TaskName = "PulseBoost";
    private const string LegacyTaskName = "PulseBoostGameGadget";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "PulseBoost";
    private const string LegacyRunValueName = "PulseBoostGameGadget";

    public static bool IsEnabled()
    {
        try
        {
            if (QueryScheduledTask())
                return true;

            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(RunValueName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static (bool Success, string Message) SetEnabled(bool enable, bool startInGadgetMode)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
            return (false, Loc.Get("StartupNoPath"));

        if (!enable)
        {
            DeleteScheduledTask();
            RemoveRegistryEntry();
            return (true, Loc.Get("StartupRemoved"));
        }

        var args = startInGadgetMode ? " --gadget" : "";

        if (Win32Api.IsRunningAsAdministrator())
        {
            RemoveRegistryEntry();
            var tr = $"\\\"{exePath}\\\"{args}";
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Create /TN \"{TaskName}\" /TR \"{tr}\" /SC ONLOGON /RL HIGHEST /F",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            try
            {
                using var proc = Process.Start(psi);
                proc?.WaitForExit(5000);
                if (proc?.ExitCode == 0)
                    return (true, Loc.Get("StartupAddedTask"));
            }
            catch
            {
                // Fallback to Registry
            }
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            key?.SetValue(RunValueName, $"\"{exePath}\"{args}");
            return (true, Loc.Get("StartupAddedReg"));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("StartupFailed", ex.Message));
        }
    }

    private static bool QueryScheduledTask()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TaskName}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(3000);
            return proc?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void DeleteScheduledTask()
    {
        foreach (var tn in new[] { TaskName, LegacyTaskName })
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = $"/Delete /TN \"{tn}\" /F",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var proc = Process.Start(psi);
                proc?.WaitForExit(3000);
            }
            catch { }
        }
    }

    private static void RemoveRegistryEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (key?.GetValue(RunValueName) is not null)
                key.DeleteValue(RunValueName, false);
            if (key?.GetValue(LegacyRunValueName) is not null)
                key.DeleteValue(LegacyRunValueName, false);
        }
        catch { }
    }
}
