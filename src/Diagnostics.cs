using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace KlangBrett;

/// <summary>Fehlercodes + Protokolldatei (%APPDATA%\KlangBrett\logs\klangbrett.log).</summary>
public static class Log
{
    private static readonly object Sync = new();

    public static string LogDir => Path.Combine(AppConfig.ConfigDir, "logs");
    public static string FilePath => Path.Combine(LogDir, "klangbrett.log");
    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";

    /// <summary>Letzter Fehler (Code, Meldung) für den Fehler-Dialog.</summary>
    public static (string Code, string Message, DateTime Time)? LastError { get; private set; }

    /// <summary>Liefert Zusatzinfos (Geräte usw.) für den Fehlerbericht.</summary>
    public static Func<string>? ContextProvider { get; set; }

    public static readonly IReadOnlyDictionary<string, (string Title, string Hint)> Codes = new Dictionary<string, (string, string)>
    {
        ["KB-101"] = ("Kein virtuelles Kabel gefunden", "VB-CABLE installieren und PC neu starten (Anleitung Schritt 2)."),
        ["KB-102"] = ("Virtuelles Kabel konnte nicht geöffnet werden", "Anderes Programm nutzt CABLE Input exklusiv? mmsys.cpl → CABLE Input → Eigenschaften → Erweitert → „Exklusiven Modus“ deaktivieren."),
        ["KB-103"] = ("Virtuelles Kabel wurde während des Betriebs gestoppt", "Gerät getrennt/geändert → Einstellungen → Audio neu starten."),
        ["KB-104"] = ("Gewähltes Kabel-Gerät nicht gefunden", "In den Einstellungen das Kabel neu auswählen."),
        ["KB-110"] = ("Kein Mikrofon gefunden", "Mikro anschließen und in den Einstellungen auswählen."),
        ["KB-111"] = ("Mikrofon ist das virtuelle Kabel (Rückkopplung)", "In den Einstellungen dein echtes Mikrofon fest auswählen, nicht „Standard“."),
        ["KB-112"] = ("Mikrofon konnte nicht geöffnet werden", "Windows-Datenschutz: Einstellungen → Datenschutz → Mikrofon → Desktop-Apps erlauben."),
        ["KB-113"] = ("Mikrofon wurde während des Betriebs gestoppt", "Mikro getrennt? → Einstellungen → Audio neu starten."),
        ["KB-120"] = ("Mithör-Gerät konnte nicht geöffnet werden", "Anderes Ausgabegerät wählen oder Audio neu starten."),
        ["KB-121"] = ("Mithören wurde während des Betriebs gestoppt", "Kopfhörer getrennt? → Audio neu starten."),
        ["KB-122"] = ("Vorschau-Ausgabe fehlgeschlagen", "Mithören-Gerät prüfen."),
        ["KB-130"] = ("Audiogeräte konnten nicht gelesen werden", "Windows-Audiodienst neu starten oder PC neu starten."),
        ["KB-200"] = ("Sound-Datei nicht gefunden", "Datei wurde verschoben/gelöscht → Sound entfernen und neu hinzufügen."),
        ["KB-201"] = ("Sound konnte nicht abgespielt werden", "Datei defekt oder Format nicht lesbar → mit dem Editor als WAV speichern oder andere Datei nehmen."),
        ["KB-202"] = ("Kein Audio-Ausgang aktiv", "Weder Kabel noch Mithören läuft → Einstellungen prüfen."),
        ["KB-210"] = ("Lautheit konnte nicht gemessen werden", "Datei evtl. defekt – Normalisierung für diesen Sound inaktiv."),
        ["KB-300"] = ("Hotkey bereits belegt", "Ein anderes Programm nutzt die Taste → andere Taste wählen."),
        ["KB-400"] = ("Aufnahme konnte nicht gestartet werden", "Aufnahmequelle in den Einstellungen prüfen."),
        ["KB-401"] = ("Aufnahme abgebrochen", "Gerät getrennt? Nochmal versuchen."),
        ["KB-402"] = ("Aufnahme war leer", "Während der Aufnahme lief kein Ton über das gewählte Gerät."),
        ["KB-500"] = ("Editor: Datei konnte nicht geladen werden", "Datei defekt oder zu lang (max. 20 Minuten)."),
        ["KB-501"] = ("Editor: Speichern fehlgeschlagen", "Datei schreibgeschützt oder Ordner ohne Schreibrecht."),
        ["KB-502"] = ("Editor: Vorschau nicht möglich", "Ausgabegerät prüfen."),
        ["KB-600"] = ("yt-dlp konnte nicht heruntergeladen werden", "Internet/Firewall prüfen; Virenscanner blockiert evtl. yt-dlp.exe."),
        ["KB-601"] = ("yt-dlp meldet einen Fehler", "„yt-dlp aktualisieren“ klicken; Video evtl. privat/gesperrt/altersbeschränkt."),
        ["KB-602"] = ("Heruntergeladene Datei nicht gefunden", "Download-Ordner prüfen."),
        ["KB-603"] = ("Heruntergeladenes Format nicht unterstützt", "ffmpeg.exe in %APPDATA%\\KlangBrett\\tools legen."),
        ["KB-604"] = ("yt-dlp konnte nicht gestartet werden", "Virenscanner/Defender blockiert yt-dlp.exe → Ausnahme hinzufügen."),
        ["KB-610"] = ("Spotify-Song: Titel nicht lesbar", "Titel manuell eingeben."),
        ["KB-611"] = ("Spotify-Playlist/Album nicht lesbar", "Playlist öffentlich? Link aus „Teilen → Link kopieren“ verwenden."),
        ["KB-612"] = ("Song nicht auf YouTube gefunden/geladen", "Wird übersprungen; ggf. einzeln mit angepasstem Suchbegriff laden."),
        ["KB-650"] = ("Konvertierung fehlgeschlagen", "Datei evtl. beschädigt oder noch im Download; mit ffmpeg erneut versuchen."),
        ["KB-651"] = ("Format braucht ffmpeg", "Im Konvertieren-Fenster „ffmpeg herunterladen“ klicken oder MP3/M4A/WAV wählen."),
        ["KB-652"] = ("ffmpeg-Download fehlgeschlagen", "Internet/Firewall prüfen oder ffmpeg.exe manuell in %APPDATA%\\KlangBrett\\tools legen."),
        ["KB-653"] = ("Zielordner nicht beschreibbar", "Anderen Zielordner wählen; Rechte/Virenschutz (Ordnerzugriff) prüfen."),
        ["KB-654"] = ("Datei hat keine Tonspur", "Video ohne Ton? In einem Player prüfen."),
        ["KB-700"] = ("Einstellungen konnten nicht gelesen werden", "Defekte config.json wurde als „config.json.defekt“ gesichert."),
        ["KB-701"] = ("Ordner konnte nicht gelesen werden", "Zugriffsrechte prüfen."),
        ["KB-800"] = ("Update-Prüfung fehlgeschlagen", "Internet prüfen; Update-Quelle in den Einstellungen korrekt (z. B. 71NikoW/KlangBrett)?"),
        ["KB-801"] = ("Update-Download fehlgeschlagen oder beschädigt", "Später erneut versuchen oder neue Version manuell von der Release-Seite laden."),
        ["KB-802"] = ("Update konnte nicht installiert werden", "KlangBrett liegt in einem geschützten Ordner (z. B. Programme) → in Dokumente verschieben oder neue Version manuell laden."),
        ["KB-900"] = ("Unerwarteter Programmfehler", "Bitte Fehlerbericht (Hilfe → Fehlerbericht kopieren) an den Entwickler schicken."),
    };

    public static string Describe(string code) => Codes.TryGetValue(code, out var c) ? c.Title : "Unbekannter Fehler";
    public static string Hint(string code) => Codes.TryGetValue(code, out var c) ? c.Hint : "";

    public static void Info(string message) => Write("INFO  ", message, null);

    /// <summary>Protokolliert einen Fehler und liefert den Anzeigetext „[KB-xxx] Meldung“.</summary>
    public static string Error(string code, string message, Exception? ex = null)
    {
        LastError = (code, message, DateTime.Now);
        Write("FEHLER", $"[{code}] {message}", ex);
        return $"[{code}] {message}";
    }

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(LogDir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000) File.Move(FilePath, FilePath + ".alt", true);
                var sb = new StringBuilder();
                sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(' ').Append(level).Append(' ').AppendLine(message);
                if (ex != null) sb.AppendLine("    " + ex.ToString().Replace("\n", "\n    "));
                File.AppendAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
        }
        catch { /* Protokoll darf nie stören */ }
    }

    /// <summary>Kompakter Bericht zum Einfügen in den Chat.</summary>
    public static string BuildReport(int lines = 80)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== KlangBrett-Fehlerbericht ===");
        sb.AppendLine($"Version: {Version} | {RuntimeInformation.OSDescription} | {RuntimeInformation.OSArchitecture} | {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Zeit: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        if (LastError is { } le) sb.AppendLine($"Letzter Fehler: [{le.Code}] {le.Message} ({le.Time:HH:mm:ss})");
        try { if (ContextProvider != null) sb.AppendLine(ContextProvider()); } catch { /* egal */ }
        sb.AppendLine($"--- Protokoll (letzte {lines} Zeilen) ---");
        try
        {
            if (File.Exists(FilePath))
            {
                string[] all;
                lock (Sync) all = File.ReadAllLines(FilePath, Encoding.UTF8);
                foreach (var l in all.Skip(Math.Max(0, all.Length - lines))) sb.AppendLine(l);
            }
            else sb.AppendLine("(leer)");
        }
        catch (Exception ex) { sb.AppendLine("Protokoll nicht lesbar: " + ex.Message); }
        return sb.ToString();
    }
}
