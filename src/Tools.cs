using System.IO.Compression;

namespace KlangBrett;

/// <summary>Externe Hilfsprogramme (ffmpeg) in %APPDATA%\KlangBrett\tools.</summary>
internal static class Tools
{
    public static readonly string Dir = Path.Combine(AppConfig.ConfigDir, "tools");
    public static string FfmpegPath => Path.Combine(Dir, "ffmpeg.exe");
    public const string FfmpegZipUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";

    /// <summary>ffmpeg.exe im tools-Ordner oder im PATH.</summary>
    public static string? FindFfmpeg()
    {
        if (File.Exists(FfmpegPath)) return FfmpegPath;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                if (dir.Length == 0) continue;
                var p = Path.Combine(dir.Trim('"'), "ffmpeg.exe");
                if (File.Exists(p)) return p;
            }
            catch { /* ungültiger Pfad */ }
        }
        return null;
    }

    /// <summary>Lädt das ffmpeg-ZIP (~150 MB) und entpackt nur bin/ffmpeg.exe. Fortschritt 0..1.</summary>
    public static async Task DownloadFfmpegAsync(IProgress<double>? progress, CancellationToken ct, string url = FfmpegZipUrl)
    {
        Directory.CreateDirectory(Dir);
        string zip = Path.Combine(Dir, "ffmpeg-download.zip.part");
        string tmpExe = FfmpegPath + ".part";
        try
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("KlangBrett/" + Log.Version);
                using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? 0;
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(zip);
                var buf = new byte[1 << 17];
                long done = 0;
                int r;
                while ((r = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, r), ct);
                    done += r;
                    if (total > 0) progress?.Report(Math.Min(0.99, (double)done / total));
                }
            }

            await Task.Run(() =>
            {
                using var archive = ZipFile.OpenRead(zip);
                var entry = archive.Entries.FirstOrDefault(e =>
                                e.FullName.Replace('\\', '/').EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                            ?? archive.Entries.FirstOrDefault(e => e.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                            ?? throw new InvalidDataException("ffmpeg.exe nicht im ZIP gefunden.");
                entry.ExtractToFile(tmpExe, true);
            }, ct);
            var head = new byte[2];
            await using (var fs = File.OpenRead(tmpExe)) _ = await fs.ReadAsync(head, ct);
            if (head[0] != 'M' || head[1] != 'Z') throw new InvalidDataException("Heruntergeladene ffmpeg.exe ist ungültig.");
            File.Move(tmpExe, FfmpegPath, true);
            progress?.Report(1);
            Log.Info("ffmpeg installiert: " + FfmpegPath);
        }
        finally
        {
            try { File.Delete(zip); } catch { /* egal */ }
            try { File.Delete(tmpExe); } catch { /* egal */ }
        }
    }
}
