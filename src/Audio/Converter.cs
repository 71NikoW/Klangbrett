using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace KlangBrett.Audio;

internal sealed record ConvertFormat(string Name, string Extension, string[] FfmpegCodec, bool NeedsFfmpeg, int MfBitrate)
{
    public override string ToString() => Name + (NeedsFfmpeg ? "  (braucht ffmpeg)" : "");
}

internal sealed class ConvertException(string code, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;
}

/// <summary>Wandelt Video-/Audiodateien in Audio um – mit ffmpeg (alle Formate) oder Windows Media Foundation (MP3/M4A/WAV).</summary>
internal static class Converter
{
    public static readonly ConvertFormat[] Formats =
    {
        new("MP3 – 320 kbit/s (beste Qualität)", ".mp3", new[] { "-c:a", "libmp3lame", "-b:a", "320k", "-id3v2_version", "3" }, false, 320000),
        new("MP3 – 192 kbit/s (kleiner)", ".mp3", new[] { "-c:a", "libmp3lame", "-b:a", "192k", "-id3v2_version", "3" }, false, 192000),
        new("M4A (AAC)", ".m4a", new[] { "-c:a", "aac", "-b:a", "256k" }, false, 192000),
        new("WAV (verlustfrei, groß)", ".wav", new[] { "-c:a", "pcm_s16le" }, false, 0),
        new("FLAC (verlustfrei, kompakt)", ".flac", new[] { "-c:a", "flac" }, true, 0),
        new("Opus – 160 kbit/s", ".opus", new[] { "-c:a", "libopus", "-b:a", "160k" }, true, 0),
    };

    public static readonly string[] VideoExtensions =
        { ".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".flv", ".3gp", ".mpg", ".mpeg", ".ts", ".mts", ".m2ts" };

    public static bool IsInput(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return VideoExtensions.Contains(ext) || Decoders.Extensions.Contains(ext);
    }

    public static string InputFilter =>
        "Video- und Audiodateien|" + string.Join(";", VideoExtensions.Concat(Decoders.Extensions).Distinct().Select(e => "*" + e)) +
        "|Alle Dateien|*.*";

    /// <summary>Freier Zieldateiname (überschreibt nie etwas, auch nicht die Quelle).</summary>
    public static string UniqueOutputPath(string input, string? folder, ConvertFormat fmt)
    {
        string dir = string.IsNullOrWhiteSpace(folder) ? Path.GetDirectoryName(Path.GetFullPath(input))! : folder;
        string name = Path.GetFileNameWithoutExtension(input);
        string path = Path.Combine(dir, name + fmt.Extension);
        for (int i = 2; File.Exists(path) || string.Equals(Path.GetFullPath(path), Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase); i++)
            path = Path.Combine(dir, $"{name} ({i}){fmt.Extension}");
        return path;
    }

    /// <summary>Konvertiert eine Datei. Fortschritt 0..1. Wirft ConvertException mit KB-Code.</summary>
    public static async Task ConvertAsync(string input, string output, ConvertFormat fmt, string? ffmpeg,
        IProgress<double>? progress, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            using (File.Create(output, 1, FileOptions.DeleteOnClose)) { }
        }
        catch (Exception ex)
        {
            throw new ConvertException("KB-653", "Zielordner nicht beschreibbar: " + ex.Message, ex);
        }

        bool ok = false;
        try
        {
            if (ffmpeg != null) await RunFfmpegAsync(ffmpeg, input, output, fmt, progress, ct);
            else if (fmt.NeedsFfmpeg) throw new ConvertException("KB-651", fmt.Name + " braucht ffmpeg.");
            else await Task.Run(() => ConvertWithMediaFoundation(input, output, fmt, progress, ct), ct);
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(output) || new FileInfo(output).Length == 0)
                throw new ConvertException("KB-650", "Es wurde keine Datei erzeugt.");
            ok = true;
        }
        finally
        {
            if (!ok) try { File.Delete(output); } catch { /* egal */ }
        }
    }

    // ---------- ffmpeg ----------

    public static List<string> FfmpegArgs(string input, string output, ConvertFormat fmt)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-i", input, "-vn", "-sn", "-dn", "-map", "0:a:0", "-map_metadata", "0" };
        args.AddRange(fmt.FfmpegCodec);
        args.AddRange(new[] { "-progress", "pipe:1", "-nostats", output });
        return args;
    }

    private static readonly Regex DurationRx = new(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)", RegexOptions.Compiled);

    private static async Task RunFfmpegAsync(string ffmpeg, string input, string output, ConvertFormat fmt,
        IProgress<double>? progress, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in FfmpegArgs(input, output, fmt)) psi.ArgumentList.Add(a);

        Process proc;
        try { proc = Process.Start(psi) ?? throw new InvalidOperationException("Prozess nicht gestartet."); }
        catch (Exception ex) { throw new ConvertException("KB-650", "ffmpeg konnte nicht gestartet werden: " + ex.Message, ex); }

        using (proc)
        {
            double duration = 0;
            var errTail = new Queue<string>();
            bool noAudio = false;

            var errTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardError.ReadLineAsync()) != null)
                {
                    var m = DurationRx.Match(line);
                    if (m.Success && duration <= 0)
                        duration = int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 +
                                   double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    if (line.Contains("matches no streams") || line.Contains("does not contain any stream")) noAudio = true;
                    lock (errTail)
                    {
                        errTail.Enqueue(line);
                        while (errTail.Count > 8) errTail.Dequeue();
                    }
                }
            });
            var outTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardOutput.ReadLineAsync()) != null)
                {
                    if (duration <= 0) continue;
                    double sec = -1;
                    if (line.StartsWith("out_time_us=") && long.TryParse(line[12..], out var us)) sec = us / 1e6;
                    else if (line.StartsWith("out_time_ms=") && long.TryParse(line[12..], out var ms)) sec = ms / 1e6; // ffmpeg: ebenfalls µs
                    if (sec >= 0) progress?.Report(Math.Clamp(sec / duration, 0, 0.99));
                }
            });

            using (ct.Register(() => { try { proc.Kill(true); } catch { /* schon beendet */ } }))
            {
                await proc.WaitForExitAsync(CancellationToken.None);
                await Task.WhenAll(errTask, outTask);
            }
            ct.ThrowIfCancellationRequested();
            if (proc.ExitCode != 0)
            {
                if (noAudio) throw new ConvertException("KB-654", "Die Datei enthält keine Tonspur.");
                string tail;
                lock (errTail) tail = string.Join(" | ", errTail.Where(l => !string.IsNullOrWhiteSpace(l)).TakeLast(3));
                throw new ConvertException("KB-650", $"ffmpeg-Fehler (Code {proc.ExitCode}): {tail}");
            }
            progress?.Report(1);
        }
    }

    // ---------- Windows Media Foundation (ohne ffmpeg) ----------

    private static void ConvertWithMediaFoundation(string input, string output, ConvertFormat fmt, IProgress<double>? progress, CancellationToken ct)
    {
        MediaFoundationReader reader;
        try
        {
            MediaFoundationApi.Startup();
            reader = new MediaFoundationReader(input);
        }
        catch (Exception ex)
        {
            throw new ConvertException("KB-651", "Windows kann dieses Format nicht lesen – ffmpeg wird benötigt.", ex);
        }

        using (reader)
        {
            try
            {
                long total = reader.Length;
                var counted = new ProgressWaveProvider(reader, total, progress, ct);
                switch (fmt.Extension)
                {
                    case ".wav":
                        WaveFileWriter.CreateWaveFile(output, counted);
                        break;
                    case ".mp3":
                    case ".m4a":
                    {
                        // MF-Encoder wollen 44,1/48 kHz, 16 Bit, Stereo
                        using var resampler = new MediaFoundationResampler(counted, new WaveFormat(48000, 16, 2)) { ResamplerQuality = 60 };
                        if (fmt.Extension == ".mp3") MediaFoundationEncoder.EncodeToMp3(resampler, output, fmt.MfBitrate);
                        else MediaFoundationEncoder.EncodeToAac(resampler, output, fmt.MfBitrate);
                        break;
                    }
                    default:
                        throw new ConvertException("KB-651", fmt.Name + " braucht ffmpeg.");
                }
            }
            catch (ConvertException) { throw; }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                throw new ConvertException("KB-650", "Umwandlung mit Windows fehlgeschlagen: " + ex.Message + " (ffmpeg installieren hilft meist)", ex);
            }
        }
        progress?.Report(1);
    }

    /// <summary>Zählt gelesene Bytes für den Fortschritt und bricht bei Abbruch mit Dateiende ab.</summary>
    private sealed class ProgressWaveProvider(IWaveProvider source, long total, IProgress<double>? progress, CancellationToken ct) : IWaveProvider
    {
        private long done;
        private double lastReport = -1;
        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(byte[] buffer, int offset, int count)
        {
            if (ct.IsCancellationRequested) return 0;
            int n = source.Read(buffer, offset, count);
            done += n;
            if (total > 0 && progress != null)
            {
                double p = Math.Min(0.99, (double)done / total);
                if (p - lastReport >= 0.005) { lastReport = p; progress.Report(p); }
            }
            return n;
        }
    }
}
