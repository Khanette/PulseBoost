using System.Diagnostics;

namespace PulseBoost.Services;

public sealed class GameDetectorService
{
    private string? _activeGame;
    private DateTime? _missingSince;
    private static readonly TimeSpan ExitGracePeriod = TimeSpan.FromSeconds(5);

    public string? ActiveGame => _activeGame;

    public event Action<string>? GameDetected;
    public event Action<string>? GameExited;

    public void Poll(IEnumerable<string> configuredGames)
    {
        var gameSet = new HashSet<string>(
            configuredGames.Select(PerformanceOptimizerService.NormalizeProcName),
            StringComparer.OrdinalIgnoreCase);

        if (gameSet.Count == 0)
            return;

        string? foundGame = null;
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.Id > 4 && gameSet.Contains(proc.ProcessName))
                    {
                        foundGame = proc.ProcessName;
                        break;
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
        }
        catch
        {
            return;
        }

        if (foundGame is not null)
        {
            _missingSince = null;
            if (!string.Equals(_activeGame, foundGame, StringComparison.OrdinalIgnoreCase))
            {
                _activeGame = foundGame;
                GameDetected?.Invoke(foundGame);
            }
        }
        else if (_activeGame is not null)
        {
            _missingSince ??= DateTime.UtcNow;
            if (DateTime.UtcNow - _missingSince >= ExitGracePeriod)
            {
                var exited = _activeGame;
                _activeGame = null;
                _missingSince = null;
                GameExited?.Invoke(exited);
            }
        }
    }
}
