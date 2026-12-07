using System.Text.Json;

namespace KlangBrett;

public sealed class SoundItem
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public int Hotkey { get; set; }
    public int Volume { get; set; } = 100;
    public string? Category { get; set; }
    /// <summary>In Schleife abspielen.</summary>
    public bool Loop { get; set; }
    /// <summary>Kachelfarbe (ARGB), 0 = Standard.</summary>
    public int Color { get; set; }
    /// <summary>Gemessene Lautheit (RMS, dBFS) für die Normalisierung.</summary>
    public double? LoudnessDb { get; set; }
    public double? PeakDb { get; set; }
    public string? LoudnessKey { get; set; }
}

public sealed class AppConfig
{
    public const string Off = "off";

    public string MicDeviceId { get; set; } = "";
    public string CableDeviceId { get; set; } = "";
    public string MonitorDeviceId { get; set; } = "";
    public string RecordDeviceId { get; set; } = "";

    public int SoundVolume { get; set; } = 100;
    public int MonitorVolume { get; set; } = 70;
    public int MicVolume { get; set; } = 100;
    public bool MicPassthrough { get; set; } = true;
    public bool SingleSound { get; set; } = true;
    public bool Normalize { get; set; } = true;
    public int NormalizeTargetDb { get; set; } = -20;
    public bool MinimizeToTray { get; set; } = true;
    public bool SetupHintShown { get; set; }
    /// <summary>GitHub "besitzer/repo" oder URL zu update.json.</summary>
    public string UpdateSource { get; set; } = "71NikoW/KlangBrett";
    public bool AutoUpdateCheck { get; set; } = true;
    public string? SkippedVersion { get; set; }

    public int StopHotkey { get; set; }
    public int RecordHotkey { get; set; }
    public int MuteHotkey { get; set; }
    public int PauseHotkey { get; set; }
    public int FadeOutMs { get; set; } = 400;
    public int PttKey { get; set; }
    public int PttDelayMs { get; set; } = 150;

    public string RecordFolder { get; set; } = "";
    public int WindowWidth { get; set; } = 900;
    public int WindowHeight { get; set; } = 600;

    public bool TileView { get; set; } = true;
    public string? SelectedCategory { get; set; }
    public List<string> Categories { get; set; } = new();
    public List<SoundItem> Sounds { get; set; } = new();

    public static string ConfigDir =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KlangBrett");

    public static string ConfigFile => System.IO.Path.Combine(ConfigDir, "config.json");

    public string DownloadFolder { get; set; } = "";

    public string GetDownloadFolder() => string.IsNullOrWhiteSpace(DownloadFolder)
        ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "KlangBrett Downloads")
        : DownloadFolder;

    public string GetRecordFolder() => string.IsNullOrWhiteSpace(RecordFolder)
        ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "KlangBrett Aufnahmen")
        : RecordFolder;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigFile))
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigFile), Json) ?? new AppConfig();
        }
        catch (Exception ex)
        {
            Log.Error("KB-700", "Einstellungen konnten nicht gelesen werden: " + ex.Message, ex);
            try { File.Copy(ConfigFile, ConfigFile + ".defekt", true); } catch { /* egal */ }
        }
        return new AppConfig();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            string tmp = ConfigFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, ConfigFile, true);
        }
        catch { /* Speichern darf die App nie abstürzen lassen */ }
    }
}
