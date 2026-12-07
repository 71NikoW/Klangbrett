using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace KlangBrett;

public sealed record UpdateInfo(Version Version, string DownloadUrl, string Notes, string PageUrl, string? Sha256);

/// <summary>Sucht neue Versionen (GitHub Releases oder eigene JSON-Datei) und installiert sie.</summary>
public static class Updater
{
    public static Version CurrentVersion =>
        typeof(Updater).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    private static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("KlangBrett", CurrentVersion.ToString()));
        return http;
    }

    /// <summary>source = "besitzer/repo" (GitHub) oder https-URL zu einer JSON-Datei {version,url,notes,sha256}.</summary>
    public static async Task<UpdateInfo?> CheckAsync(string source)
    {
        source = source.Trim();
        if (source.Length == 0) return null;
        using var http = NewClient();
        if (source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(source));
            var r = doc.RootElement;
            var ver = ParseVersion(r.GetProperty("version").GetString());
            if (ver == null) return null;
            return new UpdateInfo(ver, r.GetProperty("url").GetString()!,
                r.TryGetProperty("notes", out var n) ? n.GetString() ?? "" : "",
                r.TryGetProperty("page", out var pg) ? pg.GetString() ?? source : source,
                r.TryGetProperty("sha256", out var h) ? h.GetString() : null);
        }
        else
        {
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{source}/releases/latest"));
            var r = doc.RootElement;
            var ver = ParseVersion(r.GetProperty("tag_name").GetString());
            if (ver == null) return null;
            string? url = null, sha = null;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                string name = a.GetProperty("name").GetString() ?? "";
                if (!name.Equals("KlangBrett.exe", StringComparison.OrdinalIgnoreCase)) continue;
                url = a.GetProperty("browser_download_url").GetString();
                if (a.TryGetProperty("digest", out var d) && d.GetString() is { } dg && dg.StartsWith("sha256:")) sha = dg[7..];
            }
            if (url == null) return null;
            return new UpdateInfo(ver, url,
                r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                r.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : $"https://github.com/{source}/releases", sha);
        }
    }

    private static Version? ParseVersion(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().TrimStart('v', 'V');
        int dash = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (dash > 0) s = s[..dash];
        if (!Version.TryParse(s, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>Lädt die neue EXE herunter und prüft sie. Liefert den Pfad der heruntergeladenen Datei.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct)
    {
        string dir = Path.Combine(Path.GetTempPath(), "KlangBrett-Update");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, $"KlangBrett-{info.Version}.exe");
        using var http = NewClient();
        http.Timeout = TimeSpan.FromMinutes(10);
        using var resp = await http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? 0;
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(file))
        {
            var buf = new byte[81920];
            long done = 0;
            int r;
            while ((r = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, r), ct);
                done += r;
                if (total > 0) progress?.Report(done / (double)total);
            }
        }

        // Plausibilität: Windows-Programm (MZ-Kopf), Mindestgröße, ggf. SHA-256
        var fi = new FileInfo(file);
        if (fi.Length < 1_000_000) throw new InvalidDataException($"Download zu klein ({fi.Length} Bytes).");
        using (var fs = File.OpenRead(file))
        {
            if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z') throw new InvalidDataException("Download ist keine gültige EXE-Datei.");
        }
        if (!string.IsNullOrEmpty(info.Sha256))
        {
            await using var fs = File.OpenRead(file);
            string hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            if (!hash.Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Prüfsumme stimmt nicht – Download beschädigt.");
        }
        return file;
    }

    /// <summary>
    /// Ersetzt die laufende EXE: Windows erlaubt das Umbenennen einer laufenden EXE → alte wird zu .old,
    /// neue kommt an ihre Stelle, dann Neustart. Die .old wird beim nächsten Start gelöscht.
    /// </summary>
    public static void Install(string newExe)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Programmpfad unbekannt");
        string old = exe + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old);
        try
        {
            File.Copy(newExe, exe, true);
        }
        catch
        {
            File.Move(old, exe); // zurückrollen
            throw;
        }
        Log.Info($"Update installiert: {exe}");
        Process.Start(new ProcessStartInfo(exe, "--nach-update") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
    }

    /// <summary>Beim Start aufrufen: Reste eines Updates entfernen.</summary>
    public static void CleanupOldVersion()
    {
        try
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Programmpfad unbekannt");
            string old = exe + ".old";
            if (File.Exists(old)) File.Delete(old);
            string dir = Path.Combine(Path.GetTempPath(), "KlangBrett-Update");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch { /* alte Version läuft evtl. noch kurz – beim nächsten Start erneut */ }
    }
}
