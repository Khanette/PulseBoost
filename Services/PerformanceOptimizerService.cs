using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using PulseBoost.Models;
using PulseBoost.Native;

namespace PulseBoost.Services;

public sealed class PerformanceOptimizerService
{
    private Guid? _previousPowerPlan;
    private readonly Dictionary<int, ProcessPriorityClass> _originalPriorities = [];
    private readonly ServicePauserService _servicePauser;
    private bool _timerBoostActive;

    public bool IsBoostActive { get; private set; }
    public string? ActiveBoostedGame { get; private set; }

    public PerformanceOptimizerService(ServicePauserService servicePauser)
    {
        _servicePauser = servicePauser;
    }

    public async Task<BoostResult> RunTurboBoostAsync(AppSettings settings, string? activeGameProcessName = null)
    {
        return await Task.Run(async () =>
        {
            var logs = new List<string>();
            double availBeforeMb = GetAvailableRamMb();
            int trimmedCount = 0;
            int throttledCount = 0;
            int closedCount = 0;
            bool standbyPurged = false;
            bool powerSwitched = false;
            string powerPlanName = SystemMonitorService.GetFriendlyPowerPlanName();

            var gameNames = new HashSet<string>(
                settings.GameList.Select(NormalizeProcName),
                StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(activeGameProcessName))
                gameNames.Add(NormalizeProcName(activeGameProcessName));

            if (settings.BoostSwitchPowerPlan)
            {
                var currentGuid = Win32Api.GetActivePowerSchemeGuid();
                if (_previousPowerPlan is null && currentGuid is not null)
                    _previousPowerPlan = currentGuid;

                var targetPlan = FindBestPerformancePlanGuid();
                if (Win32Api.SetActivePowerSchemeGuid(targetPlan))
                {
                    powerSwitched = true;
                    powerPlanName = targetPlan == Win32Api.HighPerformancePlanGuid
                        ? Loc.Get("PowerHigh")
                        : Loc.Get("PowerUltimate");
                    logs.Add(Loc.Format("LogPowerSwitched", powerPlanName));
                }
                else
                {
                    logs.Add(Loc.Get("LogPowerFailed"));
                }
            }

            if (settings.BoostCloseBlacklist)
            {
                var enabledBlacklist = new HashSet<string>(
                    settings.Blacklist.Where(b => b.IsEnabled).Select(b => NormalizeProcName(b.ProcessName)),
                    StringComparer.OrdinalIgnoreCase);

                if (enabledBlacklist.Count > 0)
                {
                    foreach (var proc in Process.GetProcesses())
                    {
                        try
                        {
                            var name = proc.ProcessName;
                            if (!enabledBlacklist.Contains(name)) continue;
                            if (SystemMonitorService.ProtectedProcesses.Contains(name)) continue;
                            if (gameNames.Contains(name)) continue;

                            if (proc.CloseMainWindow())
                            {
                                if (!proc.WaitForExit(800))
                                    proc.Kill(false);
                            }
                            else
                            {
                                proc.Kill(false);
                            }
                            closedCount++;
                            logs.Add(Loc.Format("LogBlacklistClosed", name));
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
            }

            int currentPid = Environment.ProcessId;
            Win32Api.EnablePrivilege(Win32Api.SE_INCREASE_QUOTA_NAME);
            Win32Api.EnablePrivilege(Win32Api.SE_PROFILE_SINGLE_PROCESS_NAME);
            Win32Api.EnablePrivilege(Win32Api.SE_DEBUG_NAME);

            string? boostedGame = null;

            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.Id <= 4 || proc.Id == currentPid) continue;
                    var name = proc.ProcessName;

                    if (gameNames.Contains(name))
                    {
                        try
                        {
                            if (proc.PriorityClass != ProcessPriorityClass.High)
                            {
                                _originalPriorities.TryAdd(proc.Id, proc.PriorityClass);
                                proc.PriorityClass = ProcessPriorityClass.High;
                            }
                            boostedGame = name;
                            logs.Add(Loc.Format("LogGamePrioritized", name));
                        }
                        catch
                        {
                            // Anti-cheat protected games may lock priority
                        }
                        continue;
                    }

                    if (SystemMonitorService.ProtectedProcesses.Contains(name))
                        continue;

                    try
                    {
                        if (proc.WorkingSet64 > 25 * 1024 * 1024)
                        {
                            if (Win32Api.EmptyWorkingSet(proc.Handle))
                                trimmedCount++;
                        }
                    }
                    catch
                    {
                        // ignore
                    }

                    if (settings.BoostThrottleBackground)
                    {
                        try
                        {
                            if (proc.WorkingSet64 > 120 * 1024 * 1024 && proc.PriorityClass == ProcessPriorityClass.Normal)
                            {
                                _originalPriorities.TryAdd(proc.Id, proc.PriorityClass);
                                proc.PriorityClass = ProcessPriorityClass.BelowNormal;
                                throttledCount++;
                            }
                        }
                        catch
                        {
                            // ignore
                        }
                    }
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

            if (settings.BoostPurgeStandbyRam)
            {
                if (Win32Api.IsRunningAsAdministrator())
                {
                    Win32Api.ExecuteMemoryListCommand(Win32Api.MemoryFlushModifiedList);
                    standbyPurged = Win32Api.ExecuteMemoryListCommand(Win32Api.MemoryPurgeStandbyList);
                    logs.Add(standbyPurged ? Loc.Get("LogStandbyPurged") : Loc.Get("LogStandbySkipped"));
                }
                else
                {
                    logs.Add(Loc.Get("LogStandbyNeedAdmin"));
                }
            }

            // 5. System Timer Resolution (0.5 ms)
            if (settings.BoostTimerResolution)
            {
                var (timerOk, currentMs) = Win32Api.SetHighTimerResolution(true);
                if (timerOk)
                {
                    _timerBoostActive = true;
                    logs.Add(Loc.Format("LogTimerSet", currentMs));
                }
            }

            // 6. Temporarily Pause Selected Heavy Background Services
            if (settings.BoostPauseServices && settings.PauseServices.Count > 0 && Win32Api.IsRunningAsAdministrator())
            {
                var (_, svcLogs) = _servicePauser.PauseSelectedServices(settings.PauseServices);
                logs.AddRange(svcLogs);
            }

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true);
            GC.WaitForPendingFinalizers();

            await Task.Delay(250);
            double availAfterMb = GetAvailableRamMb();
            double freedMb = Math.Max(0, availAfterMb - availBeforeMb);

            if (trimmedCount > 0)
                logs.Add(Loc.Format("LogWorkingSetTrimmed", trimmedCount));
            if (throttledCount > 0)
                logs.Add(Loc.Format("LogCpuThrottled", throttledCount));

            logs.Add(freedMb >= 10
                ? Loc.Format("LogRamFreedTotal", freedMb)
                : Loc.Get("LogRamAlreadyOptimal"));

            IsBoostActive = true;
            ActiveBoostedGame = boostedGame;

            return new BoostResult
            {
                Success = true,
                FreedRamMb = freedMb,
                TrimmedProcessCount = trimmedCount,
                ThrottledProcessCount = throttledCount,
                ClosedBlacklistCount = closedCount,
                StandbyPurged = standbyPurged,
                PowerPlanSwitched = powerSwitched,
                ActivePowerPlan = powerPlanName,
                BoostedGameName = boostedGame,
                Logs = logs
            };
        });
    }

    public async Task<BoostResult> RunRamCleanOnlyAsync(bool purgeStandby, IEnumerable<string>? gameList = null)
    {
        return await Task.Run(async () =>
        {
            var logs = new List<string>();
            double availBeforeMb = GetAvailableRamMb();
            int trimmedCount = 0;
            bool standbyPurged = false;
            int currentPid = Environment.ProcessId;

            var gameNames = new HashSet<string>(
                (gameList ?? []).Select(NormalizeProcName),
                StringComparer.OrdinalIgnoreCase);

            Win32Api.EnablePrivilege(Win32Api.SE_INCREASE_QUOTA_NAME);
            Win32Api.EnablePrivilege(Win32Api.SE_PROFILE_SINGLE_PROCESS_NAME);

            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.Id <= 4 || proc.Id == currentPid) continue;
                    if (SystemMonitorService.ProtectedProcesses.Contains(proc.ProcessName)) continue;
                    if (gameNames.Contains(proc.ProcessName)) continue;

                    if (proc.WorkingSet64 > 20 * 1024 * 1024 && Win32Api.EmptyWorkingSet(proc.Handle))
                        trimmedCount++;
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

            if (purgeStandby && Win32Api.IsRunningAsAdministrator())
            {
                Win32Api.ExecuteMemoryListCommand(Win32Api.MemoryFlushModifiedList);
                standbyPurged = Win32Api.ExecuteMemoryListCommand(Win32Api.MemoryPurgeStandbyList);
                if (standbyPurged)
                    logs.Add(Loc.Get("LogStandbyPurged"));
            }

            await Task.Delay(220);
            double freedMb = Math.Max(0, GetAvailableRamMb() - availBeforeMb);
            logs.Add(Loc.Format("LogRamOnlyDone", trimmedCount, freedMb));

            return new BoostResult
            {
                Success = true,
                FreedRamMb = freedMb,
                TrimmedProcessCount = trimmedCount,
                StandbyPurged = standbyPurged,
                ActivePowerPlan = SystemMonitorService.GetFriendlyPowerPlanName(),
                Logs = logs
            };
        });
    }

    public List<string> RestoreNormalMode()
    {
        var logs = new List<string>();

        if (_previousPowerPlan is Guid prevPlan)
        {
            if (Win32Api.SetActivePowerSchemeGuid(prevPlan))
                logs.Add(Loc.Format("LogPowerRestored", SystemMonitorService.GetFriendlyPowerPlanName()));
            _previousPowerPlan = null;
        }

        int restoredCount = 0;
        foreach (var (pid, origPriority) in _originalPriorities)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (!proc.HasExited)
                {
                    proc.PriorityClass = origPriority;
                    restoredCount++;
                }
            }
            catch
            {
                // ignore
            }
        }
        _originalPriorities.Clear();

        if (restoredCount > 0)
            logs.Add(Loc.Format("LogPrioRestored", restoredCount));

        if (_timerBoostActive)
        {
            Win32Api.SetHighTimerResolution(false);
            _timerBoostActive = false;
            logs.Add(Loc.Get("LogTimerRestored"));
        }

        var resumedLogs = _servicePauser.ResumePausedServices();
        logs.AddRange(resumedLogs);

        IsBoostActive = false;
        ActiveBoostedGame = null;
        if (logs.Count == 0)
            logs.Add(Loc.Get("LogNormalRestored"));

        return logs;
    }

    public (bool Ok, string Message) SetProcessPriority(int pid, ProcessPriorityClass priority)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            if (SystemMonitorService.ProtectedProcesses.Contains(proc.ProcessName))
                return (false, Loc.Format("LogProtectedProc", proc.ProcessName));

            _originalPriorities.TryAdd(pid, proc.PriorityClass);
            proc.PriorityClass = priority;
            string label = priority == ProcessPriorityClass.High ? Loc.Get("PrioHigh") :
                           priority == ProcessPriorityClass.BelowNormal ? Loc.Get("PrioBelowNormal") :
                           Loc.Get("PrioNormal");
            return (true, Loc.Format("LogPrioChanged", proc.ProcessName, label));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("LogPrioFailed", ex.Message));
        }
    }

    public (bool Ok, string Message) TerminateProcess(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            string name = proc.ProcessName;
            if (SystemMonitorService.ProtectedProcesses.Contains(name))
                return (false, Loc.Format("LogProtectedKill", name));

            proc.Kill(false);
            return (true, Loc.Format("LogProcKilled", name));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("LogProcKillFailed", ex.Message));
        }
    }

    public static double GetAvailableRamMb()
    {
        var mem = new Win32Api.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Win32Api.MEMORYSTATUSEX>() };
        if (Win32Api.GlobalMemoryStatusEx(ref mem))
            return mem.ullAvailPhys / (1024.0 * 1024.0);
        return 0;
    }

    private static Guid FindBestPerformancePlanGuid()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powercfg.exe",
                Arguments = "/list",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true
            };
            using var proc = Process.Start(psi);
            var output = proc?.StandardOutput.ReadToEnd() ?? string.Empty;
            proc?.WaitForExit(3000);

            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Contains("Ultimate", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("Nihai", StringComparison.OrdinalIgnoreCase))
                {
                    var match = Regex.Match(line, @"[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
                    if (match.Success && Guid.TryParse(match.Value, out var guid))
                        return guid;
                }
            }
        }
        catch
        {
            // Fallback High Performance
        }

        return Win32Api.HighPerformancePlanGuid;
    }

    public static string NormalizeProcName(string raw)
    {
        var trimmed = raw.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }
}
