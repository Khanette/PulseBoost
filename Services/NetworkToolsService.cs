using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PulseBoost.Services;

public sealed class NetworkInfo
{
    public string AdapterName { get; init; } = string.Empty;
    public string CurrentDns { get; init; } = string.Empty;
    public long PingMs { get; init; } = -1;
    public bool IsOnline => PingMs >= 0;
}

public sealed class NetworkToolsService
{
    public async Task<long> MeasurePingAsync()
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync("1.1.1.1", 1800);
            if (reply.Status == IPStatus.Success)
                return reply.RoundtripTime;

            var fallback = await ping.SendPingAsync("8.8.8.8", 1800);
            if (fallback.Status == IPStatus.Success)
                return fallback.RoundtripTime;
        }
        catch
        {
            // Offline or ICMP blocked
        }
        return -1;
    }

    public NetworkInfo GetActiveAdapterInfo(long lastPingMs)
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .ThenByDescending(n => n.Speed)
                .FirstOrDefault();

            if (nic is null)
            {
                return new NetworkInfo
                {
                    AdapterName = Loc.Get("NetNoAdapter"),
                    CurrentDns = "-",
                    PingMs = lastPingMs
                };
            }

            var dnsList = nic.GetIPProperties().DnsAddresses
                .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork)
                .Select(ip => ip.ToString())
                .Take(2)
                .ToList();

            return new NetworkInfo
            {
                AdapterName = nic.Name,
                CurrentDns = dnsList.Count > 0 ? string.Join(", ", dnsList) : Loc.Get("NetDnsAuto"),
                PingMs = lastPingMs
            };
        }
        catch
        {
            return new NetworkInfo { AdapterName = "-", CurrentDns = "-", PingMs = lastPingMs };
        }
    }

    public async Task<(bool Ok, string Message)> FlushDnsCacheAsync()
    {
        return await Task.Run(() =>
        {
            try
            {
                var (code, _) = RunCommand("ipconfig.exe", "/flushdns");
                return code == 0
                    ? (true, Loc.Get("NetFlushDnsOk"))
                    : (false, Loc.Get("NetFlushDnsFail"));
            }
            catch (Exception ex)
            {
                return (false, $"{Loc.Get("NetFlushDnsFail")} ({ex.Message})");
            }
        });
    }

    public async Task<(bool Ok, string Message)> SetDnsPresetAsync(string presetId)
    {
        return await Task.Run(() =>
        {
            var adapter = GetActiveAdapterInfo(-1).AdapterName;
            if (string.IsNullOrWhiteSpace(adapter) || adapter == "-" || adapter == Loc.Get("NetNoAdapter"))
                return (false, Loc.Get("NetNoAdapter"));

            try
            {
                if (presetId == "dhcp")
                {
                    var (code, err) = RunCommand("netsh.exe", $"interface ipv4 set dnsservers name=\"{adapter}\" source=dhcp");
                    if (code != 0)
                        return (false, Loc.Format("NetDnsFailed", err));
                    RunCommand("ipconfig.exe", "/flushdns");
                    return (true, Loc.Format("NetDnsChangedOk", Loc.Get("NetDnsAuto"), adapter));
                }

                var (primary, secondary, label) = presetId switch
                {
                    "cloudflare" => ("1.1.1.1", "1.0.0.1", "Cloudflare (1.1.1.1)"),
                    "google" => ("8.8.8.8", "8.8.4.4", "Google (8.8.8.8)"),
                    "quad9" => ("9.9.9.9", "149.112.112.112", "Quad9 (9.9.9.9)"),
                    _ => ("1.1.1.1", "1.0.0.1", "Cloudflare (1.1.1.1)")
                };

                var (c1, e1) = RunCommand("netsh.exe", $"interface ipv4 set dnsservers name=\"{adapter}\" static {primary} primary validate=no");
                if (c1 != 0)
                    return (false, Loc.Format("NetDnsFailed", e1));

                RunCommand("netsh.exe", $"interface ipv4 add dnsservers name=\"{adapter}\" {secondary} index=2 validate=no");
                RunCommand("ipconfig.exe", "/flushdns");

                return (true, Loc.Format("NetDnsChangedOk", label, adapter));
            }
            catch (Exception ex)
            {
                return (false, Loc.Format("NetDnsFailed", ex.Message));
            }
        });
    }

    private static (int ExitCode, string Error) RunCommand(string file, string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = file,
            Arguments = args,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi);
        if (proc is null) return (-1, "Failed to start process");
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(6000);
        return (proc.ExitCode, stderr.Trim());
    }
}
