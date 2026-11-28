using System.Diagnostics;
using System.IO;
using PulseBoost.Models;
using Microsoft.Win32;

namespace PulseBoost.Services;

public enum StartupEntrySource
{
    HkcuRun,
    HklmRun,
    HklmRun32,
    UserStartupFolder,
    CommonStartupFolder
}

public sealed class StartupAppEntry : ObservableObject
{
    private bool _isEnabled;

    public string Name { get; init; } = string.Empty;
    public string Command { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public StartupEntrySource Source { get; init; }
    public string ValueOrFileName { get; init; } = string.Empty;
    public bool IsSystemCritical { get; init; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetField(ref _isEnabled, value))
                OnPropertyChanged(nameof(StatusLabel));
        }
    }

    public string ScopeLabel => Source switch
    {
        StartupEntrySource.HkcuRun => Loc.Get("StartupScopeUserReg"),
        StartupEntrySource.HklmRun => Loc.Get("StartupScopeMachineReg"),
        StartupEntrySource.HklmRun32 => Loc.Get("StartupScopeMachine32Reg"),
        StartupEntrySource.UserStartupFolder => Loc.Get("StartupScopeUserFolder"),
        StartupEntrySource.CommonStartupFolder => Loc.Get("StartupScopeCommonFolder"),
        _ => ""
    };

    public string StatusLabel => IsEnabled ? Loc.Get("StartupStateEnabled") : Loc.Get("StartupStateDisabled");

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(ScopeLabel));
        OnPropertyChanged(nameof(StatusLabel));
    }
}

public sealed class StartupManagerService
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32SubKey = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRun32SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    private const string ApprovedFolderSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    private static readonly HashSet<string> CriticalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "SecurityHealth",
        "WindowsDefender",
        "RtkAudUService",
        "Realtek HD Audio Universal Service"
    };

    public List<StartupAppEntry> GetStartupEntries()
    {
        var list = new List<StartupAppEntry>();

        ReadRegistryRun(Registry.CurrentUser, RunSubKey, ApprovedRunSubKey, StartupEntrySource.HkcuRun, list);
        ReadRegistryRun(Registry.LocalMachine, RunSubKey, ApprovedRunSubKey, StartupEntrySource.HklmRun, list);
        ReadRegistryRun(Registry.LocalMachine, Run32SubKey, ApprovedRun32SubKey, StartupEntrySource.HklmRun32, list);

        ReadStartupFolder(
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Registry.CurrentUser,
            StartupEntrySource.UserStartupFolder,
            list);

        ReadStartupFolder(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            Registry.LocalMachine,
            StartupEntrySource.CommonStartupFolder,
            list);

        return list
            .OrderByDescending(e => e.IsEnabled)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public (bool Ok, string Message) SetEntryEnabled(StartupAppEntry entry, bool enable)
    {
        try
        {
            var (hive, approvedPath) = GetApprovedLocation(entry.Source);
            using var key = hive.CreateSubKey(approvedPath, true);
            if (key is null)
                return (false, Loc.Format("StartupToggleFailed", entry.Name, "Registry access denied"));

            byte[] data = new byte[12];
            if (enable)
            {
                data[0] = 0x02; // Standard Windows Task Manager ENABLED flag
            }
            else
            {
                data[0] = 0x03; // Standard Windows Task Manager DISABLED flag
                var fileTimeBytes = BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc());
                Array.Copy(fileTimeBytes, 0, data, 4, 8);
            }

            key.SetValue(entry.ValueOrFileName, data, RegistryValueKind.Binary);
            entry.IsEnabled = enable;

            return (true, enable
                ? Loc.Format("StartupEntryEnabledLog", entry.Name)
                : Loc.Format("StartupEntryDisabledLog", entry.Name));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("StartupToggleFailed", entry.Name, ex.Message));
        }
    }

    public (bool Ok, string Message) AddUserStartupApp(string name, string exePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exePath))
                return (false, Loc.Get("StartupAddInvalid"));

            var cleanName = name.Trim();
            var quotedPath = exePath.Trim().StartsWith('"') ? exePath.Trim() : $"\"{exePath.Trim()}\"";

            using var runKey = Registry.CurrentUser.CreateSubKey(RunSubKey, true);
            runKey?.SetValue(cleanName, quotedPath, RegistryValueKind.String);

            // Ensure StartupApproved marks it enabled if an older disabled flag existed
            using var approvedKey = Registry.CurrentUser.CreateSubKey(ApprovedRunSubKey, true);
            if (approvedKey?.GetValue(cleanName) is not null)
            {
                byte[] enabledData = new byte[12];
                enabledData[0] = 0x02;
                approvedKey.SetValue(cleanName, enabledData, RegistryValueKind.Binary);
            }

            return (true, Loc.Format("StartupEntryAddedLog", cleanName));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("StartupAddFailed", ex.Message));
        }
    }

    public (bool Ok, string Message) DeleteEntry(StartupAppEntry entry)
    {
        try
        {
            switch (entry.Source)
            {
                case StartupEntrySource.HkcuRun:
                    DeleteRegValue(Registry.CurrentUser, RunSubKey, entry.ValueOrFileName);
                    DeleteRegValue(Registry.CurrentUser, ApprovedRunSubKey, entry.ValueOrFileName);
                    break;
                case StartupEntrySource.HklmRun:
                    DeleteRegValue(Registry.LocalMachine, RunSubKey, entry.ValueOrFileName);
                    DeleteRegValue(Registry.LocalMachine, ApprovedRunSubKey, entry.ValueOrFileName);
                    break;
                case StartupEntrySource.HklmRun32:
                    DeleteRegValue(Registry.LocalMachine, Run32SubKey, entry.ValueOrFileName);
                    DeleteRegValue(Registry.LocalMachine, ApprovedRun32SubKey, entry.ValueOrFileName);
                    break;
                case StartupEntrySource.UserStartupFolder:
                case StartupEntrySource.CommonStartupFolder:
                    if (File.Exists(entry.Command))
                        File.Delete(entry.Command);
                    var hive = entry.Source == StartupEntrySource.UserStartupFolder
                        ? Registry.CurrentUser
                        : Registry.LocalMachine;
                    DeleteRegValue(hive, ApprovedFolderSubKey, entry.ValueOrFileName);
                    break;
            }

            return (true, Loc.Format("StartupEntryDeletedLog", entry.Name));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("StartupDeleteFailed", entry.Name, ex.Message));
        }
    }

    public static void OpenFileLocation(StartupAppEntry entry)
    {
        try
        {
            var path = !string.IsNullOrWhiteSpace(entry.FilePath) && File.Exists(entry.FilePath)
                ? entry.FilePath
                : entry.Command;

            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
            }
            else if (Directory.Exists(Path.GetDirectoryName(path)))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{Path.GetDirectoryName(path)}\"",
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // ignore
        }
    }

    private static void ReadRegistryRun(
        RegistryKey hive,
        string runPath,
        string approvedPath,
        StartupEntrySource source,
        List<StartupAppEntry> results)
    {
        try
        {
            using var runKey = hive.OpenSubKey(runPath, false);
            if (runKey is null) return;

            using var approvedKey = hive.OpenSubKey(approvedPath, false);

            foreach (var valueName in runKey.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(valueName)) continue;
                var cmd = runKey.GetValue(valueName)?.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(cmd)) continue;

                bool isEnabled = ReadApprovedEnabledState(approvedKey, valueName);
                var exePath = ExtractExecutablePath(cmd);

                results.Add(new StartupAppEntry
                {
                    Name = valueName,
                    ValueOrFileName = valueName,
                    Command = cmd,
                    FilePath = exePath,
                    Source = source,
                    IsEnabled = isEnabled,
                    IsSystemCritical = CriticalNames.Contains(valueName)
                });
            }
        }
        catch
        {
            // ignore inaccessible hive
        }
    }

    private static void ReadStartupFolder(
        string folderPath,
        RegistryKey approvedHive,
        StartupEntrySource source,
        List<StartupAppEntry> results)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return;

        try
        {
            using var approvedKey = approvedHive.OpenSubKey(ApprovedFolderSubKey, false);

            foreach (var file in Directory.EnumerateFiles(folderPath))
            {
                var fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    continue;

                bool isEnabled = ReadApprovedEnabledState(approvedKey, fileName);
                results.Add(new StartupAppEntry
                {
                    Name = Path.GetFileNameWithoutExtension(fileName),
                    ValueOrFileName = fileName,
                    Command = file,
                    FilePath = file,
                    Source = source,
                    IsEnabled = isEnabled,
                    IsSystemCritical = false
                });
            }
        }
        catch
        {
            // ignore
        }
    }

    private static bool ReadApprovedEnabledState(RegistryKey? approvedKey, string valueName)
    {
        try
        {
            if (approvedKey?.GetValue(valueName) is byte[] bytes && bytes.Length >= 1)
            {
                // Even first byte (0x02, 0x06) => Enabled; Odd first byte (0x03, 0x07) => Disabled
                return (bytes[0] & 0x01) == 0;
            }
        }
        catch
        {
            // ignore
        }
        return true;
    }

    private static (RegistryKey Hive, string ApprovedPath) GetApprovedLocation(StartupEntrySource source) => source switch
    {
        StartupEntrySource.HkcuRun => (Registry.CurrentUser, ApprovedRunSubKey),
        StartupEntrySource.HklmRun => (Registry.LocalMachine, ApprovedRunSubKey),
        StartupEntrySource.HklmRun32 => (Registry.LocalMachine, ApprovedRun32SubKey),
        StartupEntrySource.UserStartupFolder => (Registry.CurrentUser, ApprovedFolderSubKey),
        StartupEntrySource.CommonStartupFolder => (Registry.LocalMachine, ApprovedFolderSubKey),
        _ => (Registry.CurrentUser, ApprovedRunSubKey)
    };

    private static void DeleteRegValue(RegistryKey hive, string subKey, string valueName)
    {
        using var key = hive.OpenSubKey(subKey, true);
        if (key?.GetValue(valueName) is not null)
            key.DeleteValue(valueName, false);
    }

    private static string ExtractExecutablePath(string command)
    {
        var expanded = Environment.ExpandEnvironmentVariables(command).Trim();
        if (expanded.StartsWith('"'))
        {
            int endQuote = expanded.IndexOf('"', 1);
            if (endQuote > 1)
                return expanded[1..endQuote];
        }

        int exeIdx = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
            return expanded[..(exeIdx + 4)].Trim('"');

        int spaceIdx = expanded.IndexOf(' ');
        return spaceIdx > 0 ? expanded[..spaceIdx] : expanded;
    }
}
