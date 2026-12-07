using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace KlangBrett.Audio;

internal static class AudioUtil
{
    public static readonly WaveFormat MixFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    private static readonly Guid SubtypePcm = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid SubtypeFloat = new("00000003-0000-0010-8000-00aa00389b71");

    /// <summary>Wandelt z. B. WAVE_FORMAT_EXTENSIBLE in ein gleichwertiges einfaches Format um (gleiches Byte-Layout).</summary>
    public static WaveFormat? PlainFormat(WaveFormat wf)
    {
        bool isFloat = wf.Encoding == WaveFormatEncoding.IeeeFloat;
        bool isPcm = wf.Encoding == WaveFormatEncoding.Pcm;
        if (wf.Encoding == WaveFormatEncoding.Extensible)
        {
            if (wf is WaveFormatExtensible ext)
            {
                isFloat = ext.SubFormat == SubtypeFloat;
                isPcm = ext.SubFormat == SubtypePcm;
            }
            else
            {
                isFloat = wf.BitsPerSample == 32;
                isPcm = !isFloat;
            }
        }
        if (isFloat && wf.BitsPerSample == 32) return WaveFormat.CreateIeeeFloatWaveFormat(wf.SampleRate, wf.Channels);
        if (isPcm && wf.BitsPerSample is 8 or 16 or 24 or 32) return new WaveFormat(wf.SampleRate, wf.BitsPerSample, wf.Channels);
        return null;
    }

    public static ISampleProvider ToSamples(IWaveProvider provider)
    {
        if (provider is ISampleProvider sp) return sp;
        var plain = PlainFormat(provider.WaveFormat)
                    ?? throw new NotSupportedException("Nicht unterstütztes Audioformat: " + provider.WaveFormat);
        return new FormatOverride(provider, plain).ToSampleProvider();
    }

    /// <summary>Bringt beliebige Quellen auf 48 kHz Stereo (Float).</summary>
    public static ISampleProvider To48kStereo(ISampleProvider src)
    {
        ISampleProvider s = src.WaveFormat.Channels == 2 ? src : new ToStereoProvider(src);
        if (s.WaveFormat.SampleRate != 48000) s = new WdlResamplingSampleProvider(s, 48000);
        return s;
    }

    /// <summary>Wandelt den internen 48-kHz-Stereo-Mix in das native Format eines Ausgabegeräts um.</summary>
    public static ISampleProvider ToDeviceFormat(ISampleProvider mix, int sampleRate, int channels)
    {
        ISampleProvider s = mix;
        if (sampleRate != s.WaveFormat.SampleRate) s = new WdlResamplingSampleProvider(s, sampleRate);
        if (channels != 2) s = new StereoToChannelsProvider(s, channels);
        return s;
    }
}

internal sealed class FormatOverride : IWaveProvider
{
    private readonly IWaveProvider src;
    public FormatOverride(IWaveProvider src, WaveFormat format) { this.src = src; WaveFormat = format; }
    public WaveFormat WaveFormat { get; }
    public int Read(byte[] buffer, int offset, int count) => src.Read(buffer, offset, count);
}

/// <summary>Mono → Stereo, Mehrkanal → erste zwei Kanäle.</summary>
internal sealed class ToStereoProvider : ISampleProvider
{
    private readonly ISampleProvider src;
    private readonly int ch;
    private float[] buf = Array.Empty<float>();

    public ToStereoProvider(ISampleProvider src)
    {
        this.src = src;
        ch = src.WaveFormat.Channels;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(src.WaveFormat.SampleRate, 2);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        int frames = count / 2;
        int need = frames * ch;
        if (buf.Length < need) buf = new float[need];
        int read = src.Read(buf, 0, need);
        int got = read / ch;
        for (int i = 0; i < got; i++)
        {
            float l = buf[i * ch];
            float r = ch == 1 ? l : buf[i * ch + 1];
            buffer[offset + i * 2] = l;
            buffer[offset + i * 2 + 1] = r;
        }
        return got * 2;
    }
}

/// <summary>Stereo → n Kanäle (Mono: Mittelwert; mehr Kanäle: L/R vorne, Rest still).</summary>
internal sealed class StereoToChannelsProvider : ISampleProvider
{
    private readonly ISampleProvider src;
    private readonly int ch;
    private float[] buf = Array.Empty<float>();

    public StereoToChannelsProvider(ISampleProvider src, int channels)
    {
        this.src = src;
        ch = channels;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(src.WaveFormat.SampleRate, channels);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        int frames = count / ch;
        if (buf.Length < frames * 2) buf = new float[frames * 2];
        int got = src.Read(buf, 0, frames * 2) / 2;
        for (int i = 0; i < got; i++)
        {
            float l = buf[i * 2], r = buf[i * 2 + 1];
            int o = offset + i * ch;
            if (ch == 1) { buffer[o] = (l + r) * 0.5f; continue; }
            buffer[o] = l;
            buffer[o + 1] = r;
            for (int c = 2; c < ch; c++) buffer[o + c] = 0;
        }
        return got * ch;
    }
}

/// <summary>Merkt sich, ob die eigentliche Quelle zu Ende ist.</summary>
internal sealed class EndTracker : ISampleProvider
{
    private readonly ISampleProvider src;
    public volatile bool Ended;
    public EndTracker(ISampleProvider src) { this.src = src; }
    public WaveFormat WaveFormat => src.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        if (Ended || count <= 0) return 0; // count = 0 kommt z. B. vom OffsetSampleProvider und heißt NICHT "Ende"
        int r = src.Read(buffer, offset, count);
        if (r <= 0) Ended = true;
        return r;
    }
}

/// <summary>Liefert immer volle Puffer, bis die Quelle wirklich zu Ende ist (sonst entfernt der Mixer sie zu früh).</summary>
internal sealed class FillProvider : ISampleProvider
{
    private readonly ISampleProvider src;
    private readonly EndTracker tracker;
    private readonly Action onEnd;
    private bool ended;

    public FillProvider(ISampleProvider src, EndTracker tracker, Action onEnd)
    {
        this.src = src;
        this.tracker = tracker;
        this.onEnd = onEnd;
    }

    public WaveFormat WaveFormat => src.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        if (ended) return 0;
        int total = 0, zeroReads = 0;
        while (total < count)
        {
            int r;
            try { r = src.Read(buffer, offset + total, count - total); }
            catch { r = 0; tracker.Ended = true; }
            if (r > 0) { total += r; zeroReads = 0; continue; }
            if (tracker.Ended || ++zeroReads > 4) break;
        }
        if (total < count)
        {
            ended = true;
            onEnd();
        }
        return total;
    }
}

/// <summary>Gibt immer exakt die angeforderte Menge zurück (fehlendes = Stille). Für Dauer-Ströme wie das Mikrofon.</summary>
internal sealed class AlwaysFullProvider : ISampleProvider
{
    private readonly ISampleProvider src;
    public AlwaysFullProvider(ISampleProvider src) { this.src = src; }
    public WaveFormat WaveFormat => src.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int total = 0;
        for (int tries = 0; total < count && tries < 4; tries++)
        {
            int r;
            try { r = src.Read(buffer, offset + total, count - total); }
            catch { r = 0; }
            if (r <= 0) break;
            total += r;
        }
        if (total < count) Array.Clear(buffer, offset + total, count - total);
        return count;
    }
}

/// <summary>Weicher Begrenzer gegen hartes Clipping.</summary>
internal sealed class SoftClipProvider : ISampleProvider
{
    private readonly ISampleProvider src;
    public SoftClipProvider(ISampleProvider src) { this.src = src; }
    public WaveFormat WaveFormat => src.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int r = src.Read(buffer, offset, count);
        for (int i = offset; i < offset + r; i++)
        {
            float x = buffer[i];
            float a = Math.Abs(x);
            if (a > 0.9f)
                buffer[i] = Math.Sign(x) * (0.9f + 0.1f * MathF.Tanh((a - 0.9f) / 0.1f));
        }
        return r;
    }
}

/// <summary>Spielt einen Ausschnitt aus einem Float-Array (48 kHz Stereo) – für die Vorschau im Editor.</summary>
internal sealed class ArraySampleProvider : ISampleProvider
{
    private readonly float[] data;
    private readonly int end;
    private int pos;

    public ArraySampleProvider(float[] data, int startFrame, int endFrame)
    {
        this.data = data;
        pos = Math.Clamp(startFrame, 0, data.Length / 2) * 2;
        end = Math.Clamp(endFrame, 0, data.Length / 2) * 2;
    }

    public WaveFormat WaveFormat => AudioUtil.MixFormat;
    public int PositionFrame => Volatile.Read(ref pos) / 2;
    public bool Finished => Volatile.Read(ref pos) >= end;

    public int Read(float[] buffer, int offset, int count)
    {
        int n = Math.Min(count, end - pos);
        if (n <= 0) return 0;
        Array.Copy(data, pos, buffer, offset, n);
        Volatile.Write(ref pos, pos + n);
        return n;
    }
}

/// <summary>Spielt eine Datei endlos in Schleife (springt am Ende an den Anfang).</summary>
internal sealed class LoopProvider : ISampleProvider
{
    private readonly SoundSource src;
    public LoopProvider(SoundSource src) { this.src = src; }
    public WaveFormat WaveFormat => src.Samples.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int total = 0, resets = 0;
        while (total < count)
        {
            int r = src.Samples.Read(buffer, offset + total, count - total);
            if (r > 0) { total += r; resets = 0; continue; }
            if (++resets > 1) break; // leere/nicht spulbare Datei → wirklich Ende
            try { src.Stream.Position = 0; } catch { break; }
        }
        return total;
    }
}

/// <summary>Hält die Wiedergabe an (liefert Stille, ohne die Quelle weiterzulesen).</summary>
internal sealed class PauseGate : ISampleProvider
{
    private readonly ISampleProvider src;
    private readonly Func<bool> paused;
    public PauseGate(ISampleProvider src, Func<bool> paused) { this.src = src; this.paused = paused; }
    public WaveFormat WaveFormat => src.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        if (!paused()) return src.Read(buffer, offset, count);
        Array.Clear(buffer, offset, count);
        return count;
    }
}

/// <summary>Blendet auf Wunsch linear aus und meldet danach das Ende (der Mixer entfernt die Quelle).</summary>
internal sealed class FadeOutProvider : ISampleProvider
{
    private readonly ISampleProvider src;
    private readonly Action onDone;
    private int fadeTotal, fadeLeft = -1;
    private bool done;

    public FadeOutProvider(ISampleProvider src, Action onDone) { this.src = src; this.onDone = onDone; }
    public WaveFormat WaveFormat => src.WaveFormat;

    public void BeginFadeOut(int ms)
    {
        int samples = Math.Max(1, (int)((long)ms * WaveFormat.SampleRate / 1000) * WaveFormat.Channels);
        Volatile.Write(ref fadeTotal, samples);
        Volatile.Write(ref fadeLeft, samples);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (done) return 0;
        int r = src.Read(buffer, offset, count);
        int left = Volatile.Read(ref fadeLeft);
        if (left < 0) return r;
        int total = Math.Max(1, Volatile.Read(ref fadeTotal));
        int ch = WaveFormat.Channels;
        int n = 0;
        for (; n < r && left > 0; n++)
        {
            buffer[offset + n] *= left / (float)total;
            if ((n + 1) % ch == 0) left -= ch;
        }
        fadeLeft = left;
        if (left <= 0)
        {
            n -= n % ch;
            done = true;
            onDone();
            return n; // weniger als angefordert → Mixer entfernt die Quelle
        }
        return r;
    }
}
