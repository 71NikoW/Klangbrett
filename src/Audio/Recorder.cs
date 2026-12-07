using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace KlangBrett.Audio;

/// <summary>Nimmt auf, was über ein Wiedergabegerät läuft ("was du hörst", WASAPI-Loopback).</summary>
public sealed class LoopbackRecorder : IDisposable
{
    private WasapiLoopbackCapture? capture;
    private WasapiOut? keepAlive;

    public bool IsRecording => capture != null;
    public DateTime StartedAt { get; private set; }

    /// <summary>Wird im UI-Thread ausgelöst, wenn die Datei fertig geschrieben ist.</summary>
    public event Action<string, Exception?>? Finished;

    public void Start(MMDevice device, string path)
    {
        if (IsRecording) return;
        var cap = new WasapiLoopbackCapture(device);
        var plain = AudioUtil.PlainFormat(cap.WaveFormat);
        if (plain == null)
        {
            cap.Dispose();
            throw new NotSupportedException("Aufnahmeformat nicht unterstützt: " + cap.WaveFormat);
        }

        var writer = new WaveFileWriter(path, plain);
        cap.DataAvailable += (_, e) =>
        {
            try { writer.Write(e.Buffer, 0, e.BytesRecorded); } catch { /* Platte voll o. ä. */ }
        };
        cap.RecordingStopped += (_, e) =>
        {
            try { writer.Dispose(); } catch { /* egal */ }
            // Läuft über den SynchronizationContext im UI-Thread → Join auf den Aufnahme-Thread ist sicher.
            if (SynchronizationContext.Current != null) { try { cap.Dispose(); } catch { /* egal */ } }
            Finished?.Invoke(path, e.Exception);
        };

        // Loopback liefert bei Stille keine Daten → Stille abspielen, damit Pausen erhalten bleiben.
        try
        {
            keepAlive = new WasapiOut(device, AudioClientShareMode.Shared, false, 100);
            keepAlive.Init(new SilenceProvider(plain));
            keepAlive.Play();
        }
        catch
        {
            keepAlive?.Dispose();
            keepAlive = null;
        }

        try
        {
            cap.StartRecording();
        }
        catch
        {
            writer.Dispose();
            cap.Dispose();
            keepAlive?.Dispose();
            keepAlive = null;
            throw;
        }
        capture = cap;
        StartedAt = DateTime.Now;
    }

    public void Stop()
    {
        var cap = capture;
        capture = null;
        try { cap?.StopRecording(); } catch { /* egal */ }
        try { keepAlive?.Dispose(); } catch { /* egal */ }
        keepAlive = null;
    }

    public void Dispose() => Stop();
}
