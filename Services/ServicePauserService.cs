using System.Diagnostics;
using PulseBoost.Models;

namespace PulseBoost.Services;

public sealed class PauseableServiceEntry : ObservableObject
{
    private bool _isSelected;
    private bool _isCurrentlyPausedByUs;

    public string ServiceName { get; set; } = string.Empty;
    public string DescKey { get; set; } = string.Empty;

    public string DisplayDesc => Loc.Get(DescKey);

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public bool IsCurrentlyPausedByUs
    {
        get => _isCurrentlyPausedByUs;
        set
        {
            if (SetField(ref _isCurrentlyPausedByUs, value))
                OnPropertyChanged(nameof(StateTag));
        }
    }

    public string StateTag => IsCurrentlyPausedByUs ? Loc.Get("SvcStatePaused") : Loc.Get("SvcStateReady");

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(DisplayDesc));
        OnPropertyChanged(nameof(StateTag));
    }
}

public sealed class ServicePauserService
{
    private readonly List<string> _pausedServices = [];

    public IReadOnlyList<string> PausedServices => _pausedServices;

    public static List<PauseableServiceEntry> CreateDefaultEntries() =>
    [
        new() { ServiceName = "SysMain", DescKey = "SvcDesc_SysMain", IsSelected = true },
        new() { ServiceName = "WSearch", DescKey = "SvcDesc_WSearch", IsSelected = true },
        new() { ServiceName = "DiagTrack", DescKey = "SvcDesc_DiagTrack", IsSelected = true },
        new() { ServiceName = "Spooler", DescKey = "SvcDesc_Spooler", IsSelected = false },
        new() { ServiceName = "MapsBroker", DescKey = "SvcDesc_MapsBroker", IsSelected = false },
        new() { ServiceName = "Fax", DescKey = "SvcDesc_Fax", IsSelected = false }
    ];

    public (int PausedCount, List<string> Logs) PauseSelectedServices(IEnumerable<string> serviceNames)
    {
        var logs = new List<string>();
        int count = 0;

        foreach (var svc in serviceNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_pausedServices.Contains(svc, StringComparer.OrdinalIgnoreCase))
                continue;

            if (!IsServiceRunning(svc))
                continue;

            if (RunSc($"stop \"{svc}\""))
            {
                _pausedServices.Add(svc);
                count++;
                logs.Add(Loc.Format("LogSvcPaused", svc));
            }
        }

        return (count, logs);
    }

    public List<string> ResumePausedServices()
    {
        var logs = new List<string>();
        if (_pausedServices.Count == 0)
            return logs;

        foreach (var svc in _pausedServices.ToList())
        {
            if (RunSc($"start \"{svc}\""))
                logs.Add(Loc.Format("LogSvcResumed", svc));
        }

        _pausedServices.Clear();
        return logs;
    }

    private static bool IsServiceRunning(string serviceName)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = $"query \"{serviceName}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            var output = proc?.StandardOutput.ReadToEnd() ?? string.Empty;
            proc?.WaitForExit(3000);
            return output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool RunSc(string args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(5000);
            return proc?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
