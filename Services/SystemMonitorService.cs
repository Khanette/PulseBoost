using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using PulseBoost.Models;
using PulseBoost.Native;

namespace PulseBoost.Services;

public sealed class SystemMonitorService
{
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasCpuBaseline;

    private readonly Dictionary<int, (TimeSpan CpuTime, DateTime Timestamp)> _procCpuCache = [];
    private readonly int _logicalProcessors = Math.Max(1, Environment.ProcessorCount);

    public static readonly HashSet<string> ProtectedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "services", "lsass",
        "svchost", "winlogon", "dwm", "fontdrvhost", "sihost", "explorer", "taskhostw",
        "RuntimeBroker", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost",
        "TextInputHost", "ctfmon", "audiodg", "spoolsv", "MsMpEng", "NisSrv",
        "SecurityHealthService", "SecurityHealthSystray", "WmiPrvSE", "conhost",
        "dllhost", "Memory Compression", "SystemSettings", "ApplicationFrameHost",
        "PulseBoost", "nvcontainer", "NVDisplay.Container", "RadeonSoftware",
        "AMDRSServ", "igfxEM", "vgc", "vgtray", "EasyAntiCheat", "EasyAntiCheat_EOS",
        "BEService", "SteamService"
    };

    public SystemSnapshot CaptureSnapshot(GpuMetrics? gpu = null, long pingMs = -1)
    {
        var cpuPercent = SampleSystemCpuPercent();

        var mem = new Win32Api.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Win32Api.MEMORYSTATUSEX>() };
        Win32Api.GlobalMemoryStatusEx(ref mem);

        var totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
        var availGb = mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
        var usedGb = Math.Max(0, totalGb - availGb);
        var ramPercent = totalGb > 0 ? (usedGb / totalGb) * 100.0 : mem.dwMemoryLoad;

        double cacheGb = 0;
        int procCount = 0;
        if (Win32Api.GetPerformanceInfo(out var perf, (uint)Marshal.SizeOf<Win32Api.PERFORMANCE_INFORMATION>()))
        {
            var pageSize = (double)perf.PageSize.ToUInt64();
            cacheGb = (perf.SystemCache.ToUInt64() * pageSize) / (1024.0 * 1024.0 * 1024.0);
            procCount = (int)perf.ProcessCount;
        }

        double diskTotalGb = 0, diskFreeGb = 0, diskPercent = 0;
        try
        {
            var sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            var drive = new DriveInfo(sysRoot);
            if (drive.IsReady)
            {
                diskTotalGb = drive.TotalSize / (1024.0 * 1024.0 * 1024.0);
                diskFreeGb = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                diskPercent = diskTotalGb > 0 ? ((diskTotalGb - diskFreeGb) / diskTotalGb) * 100.0 : 0;
            }
        }
        catch
        {
            // Disk okunamazsa 0 bırak
        }

        var (status, severity) = EvaluateBottleneck(cpuPercent, ramPercent, diskPercent);

        return new SystemSnapshot
        {
            CpuPercent = Math.Clamp(cpuPercent, 0, 100),
            RamPercent = Math.Clamp(ramPercent, 0, 100),
            RamUsedGb = usedGb,
            RamTotalGb = totalGb,
            RamAvailableGb = availGb,
            SystemCacheGb = cacheGb,
            DiskPercent = Math.Clamp(diskPercent, 0, 100),
            DiskFreeGb = diskFreeGb,
            DiskTotalGb = diskTotalGb,
            ProcessCount = procCount,
            GpuAvailable = gpu?.IsAvailable ?? false,
            GpuName = gpu?.Name ?? string.Empty,
            GpuPercent = gpu?.UsagePercent ?? 0,
            GpuTempC = gpu?.TemperatureC ?? 0,
            GpuVramUsedGb = gpu?.VramUsedGb ?? 0,
            GpuVramTotalGb = gpu?.VramTotalGb ?? 0,
            PingMs = pingMs,
            TimerResolutionMs = Win32Api.GetCurrentTimerResolutionMs(),
            ActivePowerPlanName = GetFriendlyPowerPlanName(),
            BottleneckStatus = status,
            BottleneckSeverity = severity
        };
    }

    public List<ProcessItem> GetTopProcesses(int maxCount = 30)
    {
        var now = DateTime.UtcNow;
        var currentPids = new HashSet<int>();
        var list = new List<ProcessItem>();

        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return list;
        }

        foreach (var proc in processes)
        {
            try
            {
                int pid = proc.Id;
                if (pid <= 4) continue;
                currentPids.Add(pid);

                string name = proc.ProcessName;
                double memMb = proc.WorkingSet64 / (1024.0 * 1024.0);
                double cpuPct = 0;
                string priorityText = "Normal";

                try
                {
                    var totalCpu = proc.TotalProcessorTime;
                    if (_procCpuCache.TryGetValue(pid, out var prev))
                    {
                        var elapsedMs = (now - prev.Timestamp).TotalMilliseconds;
                        if (elapsedMs > 100)
                        {
                            var cpuDeltaMs = (totalCpu - prev.CpuTime).TotalMilliseconds;
                            cpuPct = Math.Clamp((cpuDeltaMs / (elapsedMs * _logicalProcessors)) * 100.0, 0, 100);
                        }
                    }
                    _procCpuCache[pid] = (totalCpu, now);
                }
                catch
                {
                    // Sistem korumasındaki süreçlerde TotalProcessorTime erişilemeyebilir
                }

                try
                {
                    priorityText = proc.PriorityClass switch
                    {
                        ProcessPriorityClass.Idle => Loc.Get("PrioIdle"),
                        ProcessPriorityClass.BelowNormal => Loc.Get("PrioBelowNormal"),
                        ProcessPriorityClass.Normal => Loc.Get("PrioNormal"),
                        ProcessPriorityClass.AboveNormal => Loc.Get("PrioAboveNormal"),
                        ProcessPriorityClass.High => Loc.Get("PrioHigh"),
                        ProcessPriorityClass.RealTime => Loc.Get("PrioRealtime"),
                        _ => Loc.Get("PrioNormal")
                    };
                }
                catch
                {
                    priorityText = Loc.Get("PrioProtected");
                }

                bool isProtected = ProtectedProcesses.Contains(name);
                bool isBottleneck = !isProtected && (cpuPct >= 15.0 || memMb >= 700.0);

                list.Add(new ProcessItem
                {
                    Pid = pid,
                    Name = name,
                    CpuPercent = cpuPct,
                    MemoryMb = memMb,
                    PriorityText = priorityText,
                    IsProtected = isProtected,
                    IsBottleneck = isBottleneck
                });
            }
            catch
            {
                // Süreç tarama sırasında kapanmış olabilir
            }
            finally
            {
                proc.Dispose();
            }
        }

        // Kapanan süreçleri önbellekten temizle
        var stale = _procCpuCache.Keys.Where(k => !currentPids.Contains(k)).ToList();
        foreach (var pid in stale)
            _procCpuCache.Remove(pid);

        return list
            .OrderByDescending(p => p.CpuPercent >= 2.0 ? p.CpuPercent * 100 + p.MemoryMb : p.MemoryMb)
            .Take(maxCount)
            .ToList();
    }

    public List<string> GetRunningUserProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.Id > 4 && !ProtectedProcesses.Contains(proc.ProcessName))
                        names.Add(proc.ProcessName);
                }
                catch
                {
                    // ignore
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // ignore
        }
        return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private double SampleSystemCpuPercent()
    {
        if (!Win32Api.GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return 0;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasCpuBaseline)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasCpuBaseline = true;
            return 0;
        }

        ulong idleDiff = idle - _prevIdle;
        ulong kernelDiff = kernel - _prevKernel;
        ulong userDiff = user - _prevUser;

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        ulong total = kernelDiff + userDiff;
        if (total == 0) return 0;

        ulong busy = total > idleDiff ? total - idleDiff : 0;
        return (busy * 100.0) / total;
    }

    private static (string Status, string Severity) EvaluateBottleneck(double cpu, double ram, double disk)
    {
        if (ram >= 85 && cpu >= 80)
            return (Loc.Get("StatusBothBottleneck"), "Critical");
        if (ram >= 85)
            return (Loc.Get("StatusHighRam"), "Critical");
        if (cpu >= 82)
            return (Loc.Get("StatusHighCpu"), "Critical");
        if (ram >= 72 || cpu >= 65)
            return (Loc.Get("StatusModerateLoad"), "Warning");
        if (disk >= 92)
            return (Loc.Get("StatusDiskCritical"), "Warning");
        return (Loc.Get("StatusHealthy"), "Healthy");
    }

    public static string GetFriendlyPowerPlanName()
    {
        var guid = Win32Api.GetActivePowerSchemeGuid();
        if (guid is null) return Loc.Get("PowerUnknown");

        if (guid == Win32Api.HighPerformancePlanGuid) return Loc.Get("PowerHigh");
        if (guid == Win32Api.BalancedPlanGuid) return Loc.Get("PowerBalanced");
        if (guid == Win32Api.UltimatePerformanceTemplateGuid) return Loc.Get("PowerUltimate");

        return Loc.Get("PowerCustom");
    }
}
