using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace KlangBrett.Audio;

public sealed record DeviceInfo(string Id, string Name);

/// <summary>Ein laufender Sound (je eine Kette fürs virtuelle Kabel und fürs Mithören).</summary>
public sealed class Playback : IDisposable
{
    internal Playback(SoundItem item) { Item = item; }
    public SoundItem Item { get; }
    internal SoundSource? CableSrc, MonitorSrc;
    internal ISampleProvider? CableChain, MonitorChain;
    internal volatile bool CableEnded, MonitorEnded;
    internal FadeOutProvider? CableFade, MonitorFade;
    /// <summary>Wird gerade ausgeblendet.</summary>
    public bool Stopping { get; internal set; }

    private SoundSource? Primary => CableSrc ?? MonitorSrc;
    public TimeSpan Position => Primary?.Current ?? TimeSpan.Zero;
    public TimeSpan Duration => Primary?.Total ?? TimeSpan.Zero;

    public void Dispose()
    {
        CableSrc?.Dispose();
        MonitorSrc?.Dispose();
    }
}

/// <summary>
/// Audio-Kern: Mikrofon + Sounds werden gemischt und auf das virtuelle Kabel (z. B. "CABLE Input") ausgegeben.
/// Voice-Chat-Programme nehmen dann "CABLE Output" als Mikrofon. Sounds laufen parallel auf das Mithör-Gerät.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private readonly MMDeviceEnumerator enumerator = new();
    private readonly List<Playback> active = new();

    private WasapiOut? cableOut, monitorOut, previewOut;
    private WasapiCapture? micCapture;
    private BufferedWaveProvider? micBuffer;
    private MixingSampleProvider? soundsCable, soundsMonitor;
    private VolumeSampleProvider? soundsCableVol, monitorVolProv, micVolProv;
    private ISampleProvider? previewChain;
    private volatile bool cableAlive, monitorAlive, paused;

    /// <summary>Alle laufenden Sounds anhalten/fortsetzen.</summary>
    public bool Paused { get => paused; set => paused = value; }

    private float soundVolume = 1f, monitorVolume = 0.7f, micVolume = 1f;
    private bool micPassthrough = true;

    public event Action<string>? Error;

    public string? CableName { get; private set; }
    public string? MonitorName { get; private set; }
    public string? MicName { get; private set; }
    public bool CableActive => cableAlive;
    public bool MonitorActive => monitorAlive;
    public bool MicActive => micCapture != null;
    public IReadOnlyList<Playback> Active => active;

    public float SoundVolume
    {
        get => soundVolume;
        set { soundVolume = value; if (soundsCableVol != null) soundsCableVol.Volume = value; }
    }

    public float MonitorVolume
    {
        get => monitorVolume;
        set { monitorVolume = value; if (monitorVolProv != null) monitorVolProv.Volume = value; }
    }

    public float MicVolume
    {
        get => micVolume;
        set { micVolume = value; ApplyMicVolume(); }
    }

    public bool MicPassthrough
    {
        get => micPassthrough;
        set { micPassthrough = value; ApplyMicVolume(); }
    }

    private void ApplyMicVolume()
    {
        if (micVolProv != null) micVolProv.Volume = micPassthrough ? micVolume : 0f;
    }

    // ---------- Geräte ----------

    public List<DeviceInfo> GetDevices(DataFlow flow)
    {
        var list = new List<DeviceInfo>();
        try
        {
            foreach (var d in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                try { list.Add(new DeviceInfo(d.ID, d.FriendlyName)); } catch { /* Gerät überspringen */ }
            }
        }
        catch (Exception ex) { Error?.Invoke(Log.Error("KB-130", "Geräte konnten nicht gelesen werden: " + ex.Message, ex)); }
        return list.OrderBy(d => d.Name).ToList();
    }

    private MMDevice? FindDevice(string id)
    {
        try
        {
            var d = enumerator.GetDevice(id);
            return d.State == DeviceState.Active ? d : null;
        }
        catch { return null; }
    }

    private MMDevice? DefaultDevice(DataFlow flow)
    {
        try { return enumerator.GetDefaultAudioEndpoint(flow, Role.Console); }
        catch { return null; }
    }

    /// <summary>Sucht ein virtuelles Kabel (VB-CABLE, VoiceMeeter …).</summary>
    public MMDevice? FindVirtualCable()
    {
        try
        {
            var all = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
            string[] patterns = { "CABLE Input", "VB-Audio Virtual", "CABLE-A Input", "Voicemeeter Input", "VoiceMeeter Input", "Virtual" };
            foreach (var p in patterns)
            {
                var hit = all.FirstOrDefault(d => SafeName(d).Contains(p, StringComparison.OrdinalIgnoreCase));
                if (hit != null) return hit;
            }
        }
        catch { /* keins gefunden */ }
        return null;
    }

    public MMDevice? ResolveRender(string id) =>
        string.IsNullOrEmpty(id) || id == AppConfig.Off ? DefaultDevice(DataFlow.Render) : FindDevice(id) ?? DefaultDevice(DataFlow.Render);

    private static string SafeName(MMDevice d) { try { return d.FriendlyName; } catch { return ""; } }
    private static string SafeAdapter(MMDevice d) { try { return d.DeviceFriendlyName; } catch { return ""; } }

    // ---------- Start / Stopp ----------

    public void Start(AppConfig cfg)
    {
        Stop();

        soundVolume = cfg.SoundVolume / 100f;
        monitorVolume = cfg.MonitorVolume / 100f;
        micVolume = cfg.MicVolume / 100f;
        micPassthrough = cfg.MicPassthrough;

        var mixFormat = AudioUtil.MixFormat;
        var cableMixer = new MixingSampleProvider(mixFormat) { ReadFully = true };
        soundsCable = new MixingSampleProvider(mixFormat) { ReadFully = true };
        soundsMonitor = new MixingSampleProvider(mixFormat) { ReadFully = true };
        soundsCableVol = new VolumeSampleProvider(soundsCable) { Volume = soundVolume };
        monitorVolProv = new VolumeSampleProvider(soundsMonitor) { Volume = monitorVolume };
        cableMixer.AddMixerInput(soundsCableVol);

        // 1) Virtuelles Kabel
        MMDevice? cable = null;
        if (cfg.CableDeviceId != AppConfig.Off)
        {
            if (!string.IsNullOrEmpty(cfg.CableDeviceId))
            {
                cable = FindDevice(cfg.CableDeviceId);
                if (cable == null) Error?.Invoke(Log.Error("KB-104", "Das gewählte Kabel-Gerät wurde nicht gefunden – suche automatisch."));
            }
            cable ??= FindVirtualCable();
            if (cable == null) Error?.Invoke(Log.Error("KB-101", "Kein virtuelles Kabel gefunden – ist VB-CABLE installiert?"));
        }

        if (cable != null)
        {
            try
            {
                cableOut = CreateOutput(cable, cableMixer, 30, alwaysFull: true, () => cableAlive = false, "Virtuelles Kabel", "KB-103");
                cableAlive = true;
                CableName = SafeName(cable);
            }
            catch (Exception ex)
            {
                cableOut?.Dispose();
                cableOut = null;
                Error?.Invoke(Log.Error("KB-102", "Virtuelles Kabel konnte nicht geöffnet werden: " + ex.Message, ex));
            }
        }

        // 2) Mikrofon → Kabel
        if (cableAlive && cfg.MicDeviceId != AppConfig.Off)
        {
            var mic = string.IsNullOrEmpty(cfg.MicDeviceId) ? DefaultDevice(DataFlow.Capture) : FindDevice(cfg.MicDeviceId);
            if (mic == null)
                Error?.Invoke(Log.Error("KB-110", "Kein Mikrofon gefunden – es werden nur Sounds übertragen."));
            else if (cable != null && SafeAdapter(mic) != "" && SafeAdapter(mic) == SafeAdapter(cable))
                Error?.Invoke(Log.Error("KB-111", "Als Mikrofon ist das virtuelle Kabel selbst eingestellt (Rückkopplung!). Bitte in den Einstellungen dein echtes Mikrofon wählen."));
            else
            {
                try { StartMic(mic, cableMixer); }
                catch (Exception ex)
                {
                    micCapture?.Dispose();
                    micCapture = null;
                    Error?.Invoke(Log.Error("KB-112", "Mikrofon konnte nicht geöffnet werden: " + ex.Message, ex));
                }
            }
        }

        // 3) Mithören
        if (cfg.MonitorDeviceId != AppConfig.Off)
        {
            var mon = string.IsNullOrEmpty(cfg.MonitorDeviceId) ? DefaultDevice(DataFlow.Render) : FindDevice(cfg.MonitorDeviceId) ?? DefaultDevice(DataFlow.Render);
            if (mon != null && (cable == null || mon.ID != cable.ID))
            {
                try
                {
                    monitorOut = CreateOutput(mon, monitorVolProv, 50, alwaysFull: true, () => monitorAlive = false, "Mithören", "KB-121");
                    monitorAlive = true;
                    MonitorName = SafeName(mon);
                }
                catch (Exception ex)
                {
                    monitorOut?.Dispose();
                    monitorOut = null;
                    Error?.Invoke(Log.Error("KB-120", "Mithör-Gerät konnte nicht geöffnet werden: " + ex.Message, ex));
                }
            }
        }
    }

    private WasapiOut CreateOutput(MMDevice device, ISampleProvider mix, int latencyMs, bool alwaysFull, Action onDead, string label, string stopCode)
    {
        int rate = 48000, channels = 2;
        try
        {
            using var ac = device.AudioClient;
            var mf = ac.MixFormat;
            rate = mf.SampleRate;
            channels = mf.Channels;
        }
        catch { /* Standardformat verwenden */ }

        try
        {
            var o = OpenOutput(device, mix, rate, channels, latencyMs, alwaysFull, onDead, label, stopCode);
            Log.Info($"{label}: „{SafeName(device)}“ geöffnet ({rate} Hz, {channels} Kanäle)");
            return o;
        }
        catch when (rate != 48000 || channels != 2)
        {
            // Fallback: Windows soll selbst umwandeln
            Log.Info($"{label}: natives Format {rate} Hz/{channels} Kanäle abgelehnt – nutze 48000/2");
            return OpenOutput(device, mix, 48000, 2, latencyMs, alwaysFull, onDead, label, stopCode);
        }
    }

    private WasapiOut OpenOutput(MMDevice device, ISampleProvider mix, int rate, int channels, int latencyMs,
        bool alwaysFull, Action onDead, string label, string stopCode)
    {
        ISampleProvider chain = AudioUtil.ToDeviceFormat(mix, rate, channels);
        if (alwaysFull) chain = new AlwaysFullProvider(chain);
        chain = new SoftClipProvider(chain);

        var output = new WasapiOut(device, AudioClientShareMode.Shared, true, latencyMs);
        try
        {
            output.Init(chain);
        }
        catch
        {
            output.Dispose();
            throw;
        }
        output.PlaybackStopped += (_, e) =>
        {
            onDead();
            if (e.Exception != null) Error?.Invoke(Log.Error(stopCode, label + " wurde gestoppt: " + e.Exception.Message + " (Einstellungen → Audio neu starten)", e.Exception));
        };
        output.Play();
        return output;
    }

    private void StartMic(MMDevice mic, MixingSampleProvider cableMixer)
    {
        var capture = new WasapiCapture(mic, true, 20);
        var plain = AudioUtil.PlainFormat(capture.WaveFormat)
                    ?? throw new NotSupportedException("Mikrofonformat nicht unterstützt: " + capture.WaveFormat);
        var buffer = new BufferedWaveProvider(plain)
        {
            DiscardOnBufferOverflow = true,
            BufferDuration = TimeSpan.FromSeconds(1),
            ReadFully = true
        };
        int block = plain.BlockAlign;
        int maxBytes = plain.AverageBytesPerSecond * 150 / 1000 / block * block;
        int targetBytes = plain.AverageBytesPerSecond * 50 / 1000 / block * block;
        var discard = new byte[plain.AverageBytesPerSecond];

        capture.DataAvailable += (_, e) =>
        {
            buffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
            // Uhren von Mikro und Ausgabe laufen nie exakt gleich → Latenz klein halten
            int buffered = buffer.BufferedBytes;
            if (buffered > maxBytes)
            {
                int drop = (buffered - targetBytes) / block * block;
                if (drop > 0) buffer.Read(discard, 0, Math.Min(drop, discard.Length));
            }
        };
        capture.RecordingStopped += (_, e) =>
        {
            if (e.Exception != null) Error?.Invoke(Log.Error("KB-113", "Mikrofon wurde gestoppt: " + e.Exception.Message, e.Exception));
        };

        ISampleProvider chain = AudioUtil.To48kStereo(buffer.ToSampleProvider());
        chain = new AlwaysFullProvider(chain);
        micVolProv = new VolumeSampleProvider(chain) { Volume = micPassthrough ? micVolume : 0f };
        cableMixer.AddMixerInput(micVolProv);

        micBuffer = buffer;
        micCapture = capture;
        capture.StartRecording();
        MicName = SafeName(mic);
        Log.Info($"Mikrofon: „{MicName}“ geöffnet ({capture.WaveFormat.SampleRate} Hz, {capture.WaveFormat.Channels} Kanäle, {capture.WaveFormat.BitsPerSample} Bit)");
    }

    public void Stop()
    {
        StopAll();
        StopPreview();
        try { micCapture?.StopRecording(); } catch { /* egal */ }
        try { micCapture?.Dispose(); } catch { /* egal */ }
        try { cableOut?.Dispose(); } catch { /* egal */ }
        try { monitorOut?.Dispose(); } catch { /* egal */ }
        micCapture = null;
        cableOut = monitorOut = null;
        micBuffer = null;
        micVolProv = null;
        cableAlive = monitorAlive = false;
        CableName = MonitorName = MicName = null;
    }

    // ---------- Sounds ----------

    /// <summary>Spielt eine Datei ab. gain = lineare Verstärkung, delayMs = Vorlauf (für Push-to-Talk).</summary>
    public Playback Play(SoundItem item, float gain, int delayMs)
    {
        paused = false;
        if (!cableAlive && !monitorAlive)
            throw new NoOutputException();

        var pb = new Playback(item);
        try
        {
            if (cableAlive)
            {
                pb.CableSrc = Decoders.Open(item.Path);
                (pb.CableChain, pb.CableFade) = BuildChain(pb.CableSrc, gain, delayMs, item.Loop, () => pb.CableEnded = true);
            }
            if (monitorAlive)
            {
                pb.MonitorSrc = Decoders.Open(item.Path);
                (pb.MonitorChain, pb.MonitorFade) = BuildChain(pb.MonitorSrc, gain, delayMs, item.Loop, () => pb.MonitorEnded = true);
            }
        }
        catch
        {
            pb.Dispose();
            throw;
        }

        if (pb.CableChain != null) soundsCable!.AddMixerInput(pb.CableChain); else pb.CableEnded = true;
        if (pb.MonitorChain != null) soundsMonitor!.AddMixerInput(pb.MonitorChain); else pb.MonitorEnded = true;
        active.Add(pb);
        return pb;
    }

    private (ISampleProvider chain, FadeOutProvider fade) BuildChain(SoundSource src, float gain, int delayMs, bool loop, Action onEnd)
    {
        var tracker = new EndTracker(loop ? new LoopProvider(src) : src.Samples);
        ISampleProvider s = AudioUtil.To48kStereo(tracker);
        if (Math.Abs(gain - 1f) > 0.001f) s = new VolumeSampleProvider(s) { Volume = gain };
        if (delayMs > 0) s = new OffsetSampleProvider(s) { DelayBy = TimeSpan.FromMilliseconds(delayMs) };
        s = new FillProvider(s, tracker, onEnd);
        s = new PauseGate(s, () => paused);
        var fade = new FadeOutProvider(s, onEnd);
        return (fade, fade);
    }

    /// <summary>Muss regelmäßig im UI-Thread aufgerufen werden: räumt beendete Sounds auf.</summary>
    public void Cleanup()
    {
        for (int i = active.Count - 1; i >= 0; i--)
        {
            var pb = active[i];
            bool cableDone = pb.CableEnded || !cableAlive;
            bool monitorDone = pb.MonitorEnded || !monitorAlive;
            if (cableDone && monitorDone) Remove(pb);
        }
        if (active.Count == 0) paused = false;
    }

    /// <summary>Stoppt alle Sounds; mit fadeMs > 0 werden sie ausgeblendet (zweiter Aufruf stoppt sofort).</summary>
    public void StopAll(int fadeMs = 0)
    {
        foreach (var pb in active.ToList()) Stop(pb, fadeMs);
        if (active.Count == 0) paused = false;
    }

    public void Stop(Playback pb, int fadeMs)
    {
        if (fadeMs <= 0 || paused || pb.Stopping)
        {
            Remove(pb);
            return;
        }
        pb.Stopping = true;
        pb.CableFade?.BeginFadeOut(fadeMs);
        pb.MonitorFade?.BeginFadeOut(fadeMs);
    }

    private void Remove(Playback pb)
    {
        if (pb.CableChain != null) soundsCable?.RemoveMixerInput(pb.CableChain);
        if (pb.MonitorChain != null) soundsMonitor?.RemoveMixerInput(pb.MonitorChain);
        pb.Dispose();
        active.Remove(pb);
    }

    /// <summary>Kurzer Bestätigungston nur für dich (z. B. Mikro stumm/an).</summary>
    public void PlayCue(bool high)
    {
        if (!monitorAlive || soundsMonitor == null) return;
        var gen = new SignalGenerator(48000, 2) { Frequency = high ? 880 : 440, Gain = 0.2, Type = SignalGeneratorType.Sin };
        soundsMonitor.AddMixerInput(gen.Take(TimeSpan.FromMilliseconds(high ? 90 : 160)));
    }

    // ---------- Vorschau (Editor) ----------

    public void PlayPreview(ISampleProvider source48kStereo)
    {
        StopPreview();
        if (monitorAlive && soundsMonitor != null)
        {
            previewChain = source48kStereo;
            soundsMonitor.AddMixerInput(source48kStereo);
            return;
        }
        var dev = DefaultDevice(DataFlow.Render) ?? throw new InvalidOperationException("Kein Wiedergabegerät gefunden.");
        previewOut = CreateOutput(dev, source48kStereo, 60, alwaysFull: false, () => { }, "Vorschau", "KB-122");
    }

    public void StopPreview()
    {
        if (previewChain != null) soundsMonitor?.RemoveMixerInput(previewChain);
        previewChain = null;
        try { previewOut?.Dispose(); } catch { /* egal */ }
        previewOut = null;
    }

    public void Dispose()
    {
        Stop();
        try { enumerator.Dispose(); } catch { /* egal */ }
    }
}

public sealed class NoOutputException : InvalidOperationException
{
    public NoOutputException() : base("Kein Audio-Ausgang aktiv – bitte Einstellungen prüfen.") { }
}
