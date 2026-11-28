using System.ComponentModel;
using System.Runtime.CompilerServices;
using PulseBoost.Services;

namespace PulseBoost.Models;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}

public sealed class SystemSnapshot
{
    public double CpuPercent { get; init; }
    public double RamPercent { get; init; }
    public double RamUsedGb { get; init; }
    public double RamTotalGb { get; init; }
    public double RamAvailableGb { get; init; }
    public double SystemCacheGb { get; init; }
    public double DiskPercent { get; init; }
    public double DiskFreeGb { get; init; }
    public double DiskTotalGb { get; init; }
    public int ProcessCount { get; init; }
    public bool GpuAvailable { get; init; }
    public string GpuName { get; init; } = string.Empty;
    public double GpuPercent { get; init; }
    public double GpuTempC { get; init; }
    public double GpuVramUsedGb { get; init; }
    public double GpuVramTotalGb { get; init; }
    public long PingMs { get; init; } = -1;
    public double TimerResolutionMs { get; init; } = 15.63;
    public string ActivePowerPlanName { get; init; } = "Balanced";
    public string BottleneckStatus { get; init; } = "System Smooth";
    public string BottleneckSeverity { get; init; } = "Healthy"; // Healthy, Warning, Critical
}

public sealed class ProcessItem
{
    public int Pid { get; init; }
    public string Name { get; init; } = string.Empty;
    public double CpuPercent { get; init; }
    public double MemoryMb { get; init; }
    public string PriorityText { get; init; } = "Normal";
    public bool IsProtected { get; init; }
    public bool IsBottleneck { get; init; }
    public string MemoryDisplay => MemoryMb >= 1024 ? $"{MemoryMb / 1024.0:F2} GB" : $"{MemoryMb:F0} MB";
    public string CpuDisplay => $"{CpuPercent:F1}%";
}

public sealed class DiskCleanCategory : ObservableObject
{
    private bool _isSelected;
    private long _sizeBytes;
    private int _fileCount;
    private string _statusText = string.Empty;
    private string _statusKey = "CatNotScanned";
    private object[]? _statusArgs;

    public string Id { get; init; } = string.Empty;
    public string SafetyTagKey { get; init; } = "TagSafe";
    public bool IsCaution { get; init; }

    public string Title => Loc.Get($"Cat_{Id}_Title");
    public string Description => Loc.Get($"Cat_{Id}_Desc");
    public string SafetyTag => Loc.Get(SafetyTagKey);

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public long SizeBytes
    {
        get => _sizeBytes;
        set
        {
            if (SetField(ref _sizeBytes, value))
                OnPropertyChanged(nameof(SizeDisplay));
        }
    }

    public int FileCount
    {
        get => _fileCount;
        set => SetField(ref _fileCount, value);
    }

    public string StatusText
    {
        get => string.IsNullOrEmpty(_statusText)
            ? (_statusArgs is { Length: > 0 } ? Loc.Format(_statusKey, _statusArgs) : Loc.Get(_statusKey))
            : _statusText;
        set => SetField(ref _statusText, value);
    }

    public void SetLocalizedStatus(string key, params object[] args)
    {
        _statusKey = key;
        _statusArgs = args;
        _statusText = string.Empty;
        OnPropertyChanged(nameof(StatusText));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(SafetyTag));
        OnPropertyChanged(nameof(StatusText));
    }

    public string SizeDisplay => FormatBytes(SizeBytes);

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double val = bytes;
        int idx = 0;
        while (val >= 1024 && idx < units.Length - 1)
        {
            val /= 1024;
            idx++;
        }
        return idx >= 2 ? $"{val:F2} {units[idx]}" : $"{val:F0} {units[idx]}";
    }
}

public sealed class BlacklistEntry : ObservableObject
{
    private bool _isEnabled;
    public string ProcessName { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;

    public string DisplayNote
    {
        get
        {
            var key = $"BlNote_{ProcessName}";
            var localized = Loc.Get(key);
            return localized != key ? localized : Note;
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetField(ref _isEnabled, value);
    }
}

public sealed class BoostResult
{
    public bool Success { get; init; }
    public double FreedRamMb { get; init; }
    public int TrimmedProcessCount { get; init; }
    public int ThrottledProcessCount { get; init; }
    public int ClosedBlacklistCount { get; init; }
    public bool StandbyPurged { get; init; }
    public bool PowerPlanSwitched { get; init; }
    public string ActivePowerPlan { get; init; } = string.Empty;
    public string? BoostedGameName { get; init; }
    public List<string> Logs { get; init; } = [];
}

public sealed class CleanResult
{
    public long FreedBytes { get; init; }
    public int DeletedFiles { get; init; }
    public int SkippedFiles { get; init; }
    public List<string> Logs { get; init; } = [];
}

public sealed class AppSettings
{
    public string Language { get; set; } = "en";
    public bool AutoGameDetection { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool StartInGadgetMode { get; set; } = false;
    public bool GadgetAlwaysOnTop { get; set; } = true;
    public double GadgetOpacity { get; set; } = 0.92;
    public double GadgetLeft { get; set; } = -1;
    public double GadgetTop { get; set; } = -1;

    public bool BoostSwitchPowerPlan { get; set; } = true;
    public bool BoostPurgeStandbyRam { get; set; } = true;
    public bool BoostThrottleBackground { get; set; } = true;
    public bool BoostCloseBlacklist { get; set; } = true;
    public bool BoostTimerResolution { get; set; } = true;
    public bool BoostPauseServices { get; set; } = true;

    public bool AutoRamGuardEnabled { get; set; } = true;
    public int AutoRamGuardMinFreeMb { get; set; } = 2048;
    public bool GlobalHotkeysEnabled { get; set; } = true;

    public List<string> PauseServices { get; set; } = ["SysMain", "WSearch", "DiagTrack"];
    public List<BlacklistEntry> Blacklist { get; set; } = [];
    public List<string> GameList { get; set; } = [];
}
