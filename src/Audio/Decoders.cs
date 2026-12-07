using Concentus;
using Concentus.Oggfile;
using NAudio.Vorbis;
using NAudio.Wave;

namespace KlangBrett.Audio;

/// <summary>Geöffnete Audiodatei: Stream (für Zeit/Position) + Samples.</summary>
public sealed class SoundSource : IDisposable
{
    internal SoundSource(WaveStream stream, ISampleProvider samples) { Stream = stream; Samples = samples; }
    public WaveStream Stream { get; }
    public ISampleProvider Samples { get; }

    public TimeSpan Current { get { try { return Stream.CurrentTime; } catch { return TimeSpan.Zero; } } }
    public TimeSpan Total { get { try { return Stream.TotalTime; } catch { return TimeSpan.Zero; } } }

    public void Dispose() { try { Stream.Dispose(); } catch { /* egal */ } }
}

public static class Decoders
{
    public static readonly string[] Extensions =
        { ".aac", ".flac", ".m4a", ".mp3", ".ogg", ".opus", ".wav", ".wma", ".aif", ".aiff", ".mp4" };

    public static string FileFilter =>
        "Audiodateien|" + string.Join(";", Extensions.Select(e => "*" + e)) + "|Alle Dateien|*.*";

    public static bool IsSupported(string path) =>
        Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    static Decoders() { OpusCodecFactory.AttemptToUseNativeLibrary = false; }

    public static SoundSource Open(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        switch (ext)
        {
            case ".opus":
                return Wrap(new OpusWaveStream(path));
            case ".ogg":
                try { return Wrap(new VorbisWaveReader(path)); }
                catch { return Wrap(new OpusWaveStream(path)); }
            case ".aif":
            case ".aiff":
                return Wrap(new AiffFileReader(path));
            case ".wav":
                try
                {
                    var w = new WaveFileReader(path);
                    if (AudioUtil.PlainFormat(w.WaveFormat) != null) return Wrap(w);
                    w.Dispose();
                }
                catch { /* z. B. komprimiertes WAV → Media Foundation */ }
                return OpenMediaFoundation(path);
            default:
                return OpenMediaFoundation(path);
        }
    }

    private static SoundSource OpenMediaFoundation(string path) =>
        Wrap(new MediaFoundationReader(path, new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true }));

    private static SoundSource Wrap(WaveStream ws) => new(ws, AudioUtil.ToSamples(ws));

    /// <summary>Komplette Datei als 48-kHz-Stereo-Float dekodieren (für den Editor).</summary>
    public static float[] DecodeAll(string path, TimeSpan maxLength)
    {
        using var src = Open(path);
        var sp = AudioUtil.To48kStereo(src.Samples);
        long max = (long)(maxLength.TotalSeconds * 48000 * 2);
        var list = new List<float>(Math.Min((int)Math.Max(src.Total.TotalSeconds * 96000 + 1, 96000), 200_000_000));
        var buf = new float[48000];
        int zeros = 0;
        while (true)
        {
            int r = sp.Read(buf, 0, buf.Length);
            if (r <= 0) { if (++zeros > 3) break; continue; }
            zeros = 0;
            list.AddRange(new ArraySegment<float>(buf, 0, r));
            if (list.Count > max) throw new InvalidOperationException("Die Datei ist zu lang für den Editor (max. " + maxLength.TotalMinutes + " Minuten).");
        }
        if (list.Count % 2 == 1) list.RemoveAt(list.Count - 1);
        return list.ToArray();
    }

    /// <summary>Misst Lautheit (gegatete RMS, dBFS) und Spitzenpegel einer Datei.</summary>
    public static (double loudnessDb, double peakDb)? Measure(string path)
    {
        using var src = Open(path);
        var sp = src.Samples;
        int ch = sp.WaveFormat.Channels;
        int blockFrames = Math.Max(1, sp.WaveFormat.SampleRate / 20); // 50 ms
        var buf = new float[blockFrames * ch];
        var blocks = new List<double>();
        double peak = 0;
        int zeros = 0;
        while (true)
        {
            int r = sp.Read(buf, 0, buf.Length);
            if (r <= 0) { if (++zeros > 3) break; continue; }
            zeros = 0;
            double sum = 0;
            for (int i = 0; i < r; i++)
            {
                double x = buf[i];
                sum += x * x;
                double a = Math.Abs(x);
                if (a > peak) peak = a;
            }
            blocks.Add(sum / r);
        }
        var gated = blocks.Where(m => m > 1e-7).ToList(); // absolutes Gate: -70 dBFS
        if (gated.Count == 0 || peak <= 0) return null;
        double mean = gated.Average();
        var gated2 = gated.Where(m => m >= mean * 0.1).ToList(); // relatives Gate: -10 dB
        double ms = gated2.Count > 0 ? gated2.Average() : mean;
        return (10 * Math.Log10(ms), 20 * Math.Log10(peak));
    }

    public static string FileKey(string path)
    {
        var fi = new FileInfo(path);
        return fi.Exists ? $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}" : "";
    }
}

/// <summary>Ogg-Opus-Datei als WaveStream (48 kHz Stereo Float), dekodiert mit Concentus.</summary>
internal sealed class OpusWaveStream : WaveStream, ISampleProvider
{
    private readonly FileStream file;
    private OpusOggReadStream ogg;
    private readonly WaveFormat format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    private readonly long length;
    private short[]? packet;
    private int packetPos;
    private long position;
    private float[] tmp = Array.Empty<float>();

    public OpusWaveStream(string path)
    {
        file = File.OpenRead(path);
        try
        {
            var decoder = OpusCodecFactory.CreateDecoder(48000, 2, null);
            ogg = new OpusOggReadStream(decoder, file);
            if (!ogg.HasNextPacket)
                throw new InvalidDataException("Keine gültigen Opus-Daten. " + ogg.LastError);
            try { length = ogg.CanSeek ? (long)(ogg.TotalTime.TotalSeconds * 48000) * 8 : 0; }
            catch { length = 0; }
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public override WaveFormat WaveFormat => format;
    public override long Length => length;

    public override long Position
    {
        get => position;
        set
        {
            if (value <= 0)
            {
                // Zurück an den Anfang: Datei neu einlesen (zuverlässiger als SeekTo)
                file.Position = 0;
                ogg = new OpusOggReadStream(OpusCodecFactory.CreateDecoder(48000, 2, null), file);
                value = 0;
            }
            else
            {
                ogg.SeekTo(TimeSpan.FromSeconds(value / 8.0 / 48000));
            }
            packet = null;
            packetPos = 0;
            position = value;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int written = 0, guard = 0;
        while (written < count)
        {
            if (packet == null || packetPos >= packet.Length)
            {
                if (!ogg.HasNextPacket) break;
                packet = ogg.DecodeNextPacket();
                packetPos = 0;
                if (packet == null || packet.Length == 0)
                {
                    if (++guard > 50) break;
                    continue;
                }
            }
            int n = Math.Min(count - written, packet.Length - packetPos);
            for (int i = 0; i < n; i++) buffer[offset + written + i] = packet[packetPos + i] / 32768f;
            packetPos += n;
            written += n;
        }
        position += written * 4L;
        return written;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int samples = count / 4;
        if (tmp.Length < samples) tmp = new float[samples];
        int r = Read(tmp, 0, samples);
        Buffer.BlockCopy(tmp, 0, buffer, offset, r * 4);
        return r * 4;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) file.Dispose();
        base.Dispose(disposing);
    }
}
