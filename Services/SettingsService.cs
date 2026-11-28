using System.IO;
using System.Text.Json;
using PulseBoost.Models;

namespace PulseBoost.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsPath;

    public AppSettings Settings { get; private set; }

    public SettingsService()
    {
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appDir = Path.Combine(localApp, "PulseBoost");
        Directory.CreateDirectory(appDir);
        _settingsPath = Path.Combine(appDir, "settings.json");

        // Seamlessly migrate settings from earlier folder name if present
        var legacyPath = Path.Combine(localApp, "GameBoostGadget", "settings.json");
        if (!File.Exists(_settingsPath) && File.Exists(legacyPath))
        {
            try { File.Copy(legacyPath, _settingsPath); } catch { }
        }

        Settings = Load();
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    if (loaded.Blacklist.Count == 0)
                        loaded.Blacklist = CreateDefaultBlacklist();
                    if (loaded.GameList.Count == 0)
                        loaded.GameList = CreateDefaultGameList();
                    return loaded;
                }
            }
        }
        catch
        {
            // Bozuk ayar dosyasını varsayılanlarla yenile
        }

        var defaults = new AppSettings
        {
            Blacklist = CreateDefaultBlacklist(),
            GameList = CreateDefaultGameList()
        };
        Save(defaults);
        return defaults;
    }

    public void Save(AppSettings? settings = null)
    {
        try
        {
            if (settings is not null)
                Settings = settings;
            var json = JsonSerializer.Serialize(Settings, JsonOptions);
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
            // Disk yazma hatasını sessizce yut
        }
    }

    private static List<BlacklistEntry> CreateDefaultBlacklist() =>
    [
        new() { ProcessName = "Widgets", Note = "Windows 11 News & Widgets service", IsEnabled = true },
        new() { ProcessName = "WidgetService", Note = "Windows Widget background component", IsEnabled = true },
        new() { ProcessName = "PhoneExperienceHost", Note = "Phone Link background host", IsEnabled = true },
        new() { ProcessName = "OneDrive", Note = "Cloud sync (uses disk/network)", IsEnabled = true },
        new() { ProcessName = "ms-teams", Note = "Microsoft Teams", IsEnabled = false },
        new() { ProcessName = "Teams", Note = "Microsoft Teams (Classic)", IsEnabled = false },
        new() { ProcessName = "chrome", Note = "Google Chrome (high RAM usage)", IsEnabled = false },
        new() { ProcessName = "msedge", Note = "Microsoft Edge", IsEnabled = false },
        new() { ProcessName = "opera", Note = "Opera / Opera GX", IsEnabled = false },
        new() { ProcessName = "Spotify", Note = "Spotify desktop app", IsEnabled = false },
        new() { ProcessName = "Discord", Note = "Discord client", IsEnabled = false },
        new() { ProcessName = "EpicGamesLauncher", Note = "Epic Games Launcher", IsEnabled = false },
        new() { ProcessName = "Creative Cloud", Note = "Adobe Creative Cloud background", IsEnabled = true }
    ];

    private static List<string> CreateDefaultGameList() =>
    [
        "cs2",
        "VALORANT-Win64-Shipping",
        "League of Legends",
        "GTA5",
        "GTA5_Enhanced",
        "RDR2",
        "Cyberpunk2077",
        "FortniteClient-Win64-Shipping",
        "r5apex",
        "TslGame",
        "dota2",
        "eldenring",
        "witcher3",
        "RustClient",
        "RainbowSix",
        "Overwatch",
        "RocketLeague",
        "FC24",
        "FC25",
        "cod",
        "bf2042",
        "bg3",
        "bg3_dx11",
        "helldivers2",
        "Starfield",
        "Minecraft.Windows",
        "ForzaHorizon5",
        "PathOfExileSteam",
        "PathOfExile_x64",
        "EscapeFromTarkov",
        "DeadByDaylight-Win64-Shipping",
        "Palworld-Win64-Shipping"
    ];
}
