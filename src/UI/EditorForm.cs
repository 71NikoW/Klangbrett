using System.Drawing.Drawing2D;
using KlangBrett.Audio;
using NAudio.Wave;

namespace KlangBrett.UI;

/// <summary>Wellenform-Anzeige mit Auswahl, Zoom (Strg + Mausrad) und Abspielposition.</summary>
internal sealed class WaveformView : Control
{
    private float[] data = Array.Empty<float>();
    private int frames;
    private double viewStart, viewLen = 1;
    private int dragAnchor = -1;

    public int SelStart { get; private set; }
    public int SelEnd { get; private set; }
    public int Playhead { get; set; } = -1;
    public bool HasSelection => SelEnd > SelStart;
    public int Frames => frames;
    public event EventHandler? SelectionChanged;

    public WaveformView()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.FromArgb(28, 30, 36);
    }

    public void SetData(float[] d, bool keepView = false)
    {
        data = d;
        frames = d.Length / 2;
        if (!keepView || viewStart + viewLen > frames)
        {
            viewStart = 0;
            viewLen = Math.Max(1, frames);
        }
        SelStart = SelEnd = 0;
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetSelection(int start, int end)
    {
        SelStart = Math.Clamp(Math.Min(start, end), 0, frames);
        SelEnd = Math.Clamp(Math.Max(start, end), 0, frames);
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private int FrameAt(int x) => (int)Math.Clamp(viewStart + x * viewLen / Math.Max(1, Width), 0, frames);
    private float XOf(double frame) => (float)((frame - viewStart) * Width / viewLen);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int w = Width, h = Height;
        if (frames == 0 || w <= 0) return;

        if (HasSelection)
        {
            float x1 = Math.Max(0, XOf(SelStart)), x2 = Math.Min(w, XOf(SelEnd));
            using var sel = new SolidBrush(Color.FromArgb(55, 85, 140));
            if (x2 > x1) g.FillRectangle(sel, x1, 0, Math.Max(1, x2 - x1), h);
        }

        float mid = h / 2f;
        using (var axis = new Pen(Color.FromArgb(60, 64, 72))) g.DrawLine(axis, 0, mid, w, mid);

        using var pen = new Pen(Color.FromArgb(90, 200, 255));
        double fpp = viewLen / w; // Frames pro Pixel
        for (int x = 0; x < w; x++)
        {
            long a = (long)(viewStart + x * fpp);
            long b = (long)(viewStart + (x + 1) * fpp);
            if (b <= a) b = a + 1;
            if (a >= frames) break;
            b = Math.Min(b, frames);
            long step = Math.Max(1, (b - a) / 400);
            float min = 0, max = 0;
            for (long f = a; f < b; f += step)
            {
                float v = (data[f * 2] + data[f * 2 + 1]) * 0.5f;
                if (v < min) min = v;
                if (v > max) max = v;
            }
            float y1 = mid - max * mid * 0.95f, y2 = mid - min * mid * 0.95f;
            g.DrawLine(pen, x, y1, x, Math.Max(y2, y1 + 1));
        }

        if (!HasSelection && SelStart > 0)
        {
            using var cur = new Pen(Color.White) { DashStyle = DashStyle.Dash };
            float x = XOf(SelStart);
            g.DrawLine(cur, x, 0, x, h);
        }
        if (Playhead >= 0)
        {
            using var ph = new Pen(Color.FromArgb(255, 200, 60), 2);
            float x = XOf(Playhead);
            g.DrawLine(ph, x, 0, x, h);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left || frames == 0) return;
        if ((ModifierKeys & Keys.Shift) != 0 && dragAnchor >= 0)
        {
            SetSelection(dragAnchor, FrameAt(e.X));
            return;
        }
        dragAnchor = FrameAt(e.X);
        Capture = true;
        SetSelection(dragAnchor, dragAnchor);
        SelStart = dragAnchor; // Cursor-Position merken
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Capture && e.Button == MouseButtons.Left && dragAnchor >= 0)
        {
            int f = FrameAt(e.X);
            SetSelection(dragAnchor, f);
            if (!HasSelection) SelStart = dragAnchor;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        Capture = false;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (frames == 0) return;
        if ((ModifierKeys & Keys.Control) != 0)
        {
            double anchor = viewStart + e.X * viewLen / Math.Max(1, Width);
            double factor = e.Delta > 0 ? 0.7 : 1 / 0.7;
            viewLen = Math.Clamp(viewLen * factor, Math.Min(frames, Math.Max(50, Width / 4.0)), frames);
            viewStart = anchor - e.X * viewLen / Math.Max(1, Width);
        }
        else
        {
            viewStart -= Math.Sign(e.Delta) * viewLen / 8;
        }
        viewStart = Math.Clamp(viewStart, 0, Math.Max(0, frames - viewLen));
        Invalidate();
    }

    public void ZoomToFit()
    {
        viewStart = 0;
        viewLen = Math.Max(1, frames);
        Invalidate();
    }
}

/// <summary>Einfacher Editor: Zuschneiden, Ausschnitt löschen, Ein-/Ausblenden, Normalisieren.</summary>
internal sealed class EditorForm : Form
{
    private const int Rate = 48000;
    private readonly AudioEngine engine;
    private readonly SoundItem item;
    private readonly Action<string> onReplace, onAddNew;
    private readonly WaveformView view = new() { Dock = DockStyle.Fill };
    private readonly Label info = new() { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };
    private readonly ToolStrip tools = new() { GripStyle = ToolStripGripStyle.Hidden, ImageScalingSize = new Size(16, 16) };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 30 };
    private readonly Stack<float[]> undo = new();
    private float[] data = Array.Empty<float>();
    private ArraySampleProvider? preview;
    private bool dirty;

    public EditorForm(AudioEngine engine, SoundItem item, Action<string> onReplace, Action<string> onAddNew)
    {
        this.engine = engine;
        this.item = item;
        this.onReplace = onReplace;
        this.onAddNew = onAddNew;

        SuspendLayout();
        Text = "Editor – " + item.Name;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1000, 420);
        MinimumSize = new Size(600, 300);
        KeyPreview = true;

        AddButton("▶ Abspielen", "Auswahl bzw. ab Cursor abspielen (Leertaste)", TogglePlay);
        AddButton("■ Stopp", "Vorschau stoppen", StopPreview);
        tools.Items.Add(new ToolStripSeparator());
        AddButton("✂ Zuschneiden", "Nur die Auswahl behalten", () => Edit(Crop));
        AddButton("Auswahl löschen", "Markierten Bereich entfernen (Entf)", () => Edit(DeleteSelection));
        AddButton("Einblenden", "Auswahl einblenden", () => Edit(() => Fade(true)));
        AddButton("Ausblenden", "Auswahl ausblenden", () => Edit(() => Fade(false)));
        AddButton("Normalisieren", "Spitzenpegel auf -1 dB anheben/absenken", () => Edit(NormalizePeak));
        AddButton("Stille entfernen", "Stille am Anfang und Ende abschneiden", () => Edit(TrimSilence));
        tools.Items.Add(new ToolStripSeparator());
        AddButton("↶ Rückgängig", "Letzten Schritt rückgängig machen (Strg+Z)", Undo);
        AddButton("Alles zeigen", "Zoom zurücksetzen", view.ZoomToFit);
        tools.Items.Add(new ToolStripSeparator());
        AddButton("💾 Speichern", "Sound ersetzen (als WAV speichern)", Save);
        AddButton("Als neuen Sound…", "Als neue WAV-Datei speichern und zur Liste hinzufügen", SaveAsNew);

        Controls.Add(view);
        Controls.Add(info);
        Controls.Add(tools);
        info.Text = "Lade …";

        view.SelectionChanged += (_, _) => UpdateInfo();
        timer.Tick += (_, _) => OnTick();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(false);
        PerformLayout();
    }

    private void AddButton(string text, string tip, Action action)
    {
        var b = new ToolStripButton(text) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text };
        b.Click += (_, _) => action();
        tools.Items.Add(b);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            string path = item.Path;
            data = await Task.Run(() => Decoders.DecodeAll(path, TimeSpan.FromMinutes(20)));
            view.SetData(data);
            UpdateInfo();
            view.Focus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Log.Error("KB-500", "Datei konnte nicht geladen werden: " + ex.Message, ex), "Editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private static string T(int frames) => TimeSpan.FromSeconds(frames / (double)Rate).ToString(@"m\:ss\.fff");

    private void UpdateInfo()
    {
        string sel = view.HasSelection
            ? $"Auswahl: {T(view.SelStart)} – {T(view.SelEnd)} ({T(view.SelEnd - view.SelStart)})"
            : $"Cursor: {T(view.SelStart)}";
        info.Text = $"Länge: {T(view.Frames)}    {sel}    |  Ziehen = markieren, Umschalt+Klick = erweitern, Mausrad = scrollen, Strg+Mausrad = zoomen"
                    + (dirty ? "    ● ungespeichert" : "");
    }

    // ---------- Vorschau ----------

    private void TogglePlay()
    {
        if (preview != null && !preview.Finished) { StopPreview(); return; }
        if (data.Length == 0) return;
        int start = view.SelStart;
        int end = view.HasSelection ? view.SelEnd : view.Frames;
        if (start >= end) start = 0;
        try
        {
            preview = new ArraySampleProvider(data, start, end);
            engine.PlayPreview(preview);
            timer.Start();
        }
        catch (Exception ex)
        {
            preview = null;
            MessageBox.Show(this, Log.Error("KB-502", "Vorschau nicht möglich: " + ex.Message, ex), "Editor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void StopPreview()
    {
        engine.StopPreview();
        preview = null;
        view.Playhead = -1;
        view.Invalidate();
        timer.Stop();
    }

    private void OnTick()
    {
        if (preview == null) { timer.Stop(); return; }
        if (preview.Finished) { StopPreview(); return; }
        view.Playhead = preview.PositionFrame;
        view.Invalidate();
    }

    // ---------- Bearbeiten ----------

    private void Edit(Func<float[]?> op)
    {
        if (data.Length == 0) return;
        StopPreview();
        var result = op();
        if (result == null) return;
        undo.Push(data);
        data = result;
        dirty = true;
        view.SetData(data, keepView: false);
        UpdateInfo();
    }

    private bool NeedSelection()
    {
        if (view.HasSelection) return true;
        MessageBox.Show(this, "Bitte zuerst mit der Maus einen Bereich markieren.", "Editor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }

    private float[]? Crop()
    {
        if (!NeedSelection()) return null;
        return data[(view.SelStart * 2)..(view.SelEnd * 2)];
    }

    private float[]? DeleteSelection()
    {
        if (!NeedSelection()) return null;
        var r = new float[data.Length - (view.SelEnd - view.SelStart) * 2];
        Array.Copy(data, 0, r, 0, view.SelStart * 2);
        Array.Copy(data, view.SelEnd * 2, r, view.SelStart * 2, data.Length - view.SelEnd * 2);
        return r;
    }

    private float[]? Fade(bool fadeIn)
    {
        if (!NeedSelection()) return null;
        var r = (float[])data.Clone();
        int len = view.SelEnd - view.SelStart;
        for (int i = 0; i < len; i++)
        {
            float t = i / (float)Math.Max(1, len - 1);
            float g = fadeIn ? t : 1 - t;
            int f = (view.SelStart + i) * 2;
            r[f] *= g;
            r[f + 1] *= g;
        }
        return r;
    }

    private float[]? NormalizePeak()
    {
        float peak = 0;
        foreach (var v in data) peak = Math.Max(peak, Math.Abs(v));
        if (peak < 1e-5f) return null;
        float gain = 0.891f / peak; // -1 dBFS
        var r = new float[data.Length];
        for (int i = 0; i < r.Length; i++) r[i] = data[i] * gain;
        return r;
    }

    private float[]? TrimSilence()
    {
        const float threshold = 0.01f; // ca. -40 dBFS
        int first = 0, last = data.Length / 2 - 1;
        while (first <= last && Math.Abs(data[first * 2]) < threshold && Math.Abs(data[first * 2 + 1]) < threshold) first++;
        while (last >= first && Math.Abs(data[last * 2]) < threshold && Math.Abs(data[last * 2 + 1]) < threshold) last--;
        if (first > last) return null;
        int pad = Rate / 50; // 20 ms Luft lassen
        first = Math.Max(0, first - pad);
        last = Math.Min(data.Length / 2 - 1, last + pad);
        if (first == 0 && last == data.Length / 2 - 1) return null;
        return data[(first * 2)..((last + 1) * 2)];
    }

    private void Undo()
    {
        if (undo.Count == 0) return;
        StopPreview();
        data = undo.Pop();
        dirty = undo.Count > 0;
        view.SetData(data);
        UpdateInfo();
    }

    // ---------- Speichern ----------

    private void WriteWav(string path)
    {
        string tmp = path + ".tmp";
        using (var w = new WaveFileWriter(tmp, new WaveFormat(Rate, 16, 2)))
        {
            var buf = new byte[65536];
            int pos = 0;
            while (pos < data.Length)
            {
                int n = Math.Min(buf.Length / 2, data.Length - pos);
                for (int i = 0; i < n; i++)
                {
                    short s = (short)Math.Clamp(Math.Round(data[pos + i] * 32767f), short.MinValue, short.MaxValue);
                    buf[i * 2] = (byte)s;
                    buf[i * 2 + 1] = (byte)(s >> 8);
                }
                w.Write(buf, 0, n * 2);
                pos += n;
            }
        }
        File.Move(tmp, path, true);
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? "", name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            string p = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(p)) return p;
        }
    }

    private void Save()
    {
        if (data.Length == 0) return;
        StopPreview();
        engine.StopAll(); // Datei freigeben
        try
        {
            bool isWav = Path.GetExtension(item.Path).Equals(".wav", StringComparison.OrdinalIgnoreCase);
            string target = isWav ? item.Path : UniquePath(Path.ChangeExtension(item.Path, ".wav"));
            WriteWav(target);
            dirty = false;
            undo.Clear();
            onReplace(target);
            UpdateInfo();
            info.Text = "Gespeichert: " + target;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Log.Error("KB-501", "Speichern fehlgeschlagen: " + ex.Message, ex), "Editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveAsNew()
    {
        if (data.Length == 0) return;
        StopPreview();
        using var dlg = new SaveFileDialog
        {
            Filter = "WAV-Datei|*.wav",
            FileName = Path.GetFileNameWithoutExtension(item.Path) + " (Schnitt).wav",
            InitialDirectory = Path.GetDirectoryName(item.Path)
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            WriteWav(dlg.FileName);
            dirty = false;
            onAddNew(dlg.FileName);
            UpdateInfo();
            info.Text = "Als neuer Sound gespeichert: " + dlg.FileName;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Log.Error("KB-501", "Speichern fehlgeschlagen: " + ex.Message, ex), "Editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------- Tastatur / Schließen ----------

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Space: TogglePlay(); return true;
            case Keys.Delete: Edit(DeleteSelection); return true;
            case Keys.Control | Keys.Z: Undo(); return true;
            case Keys.Control | Keys.S: Save(); return true;
            case Keys.Escape: Close(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (dirty && MessageBox.Show(this, "Ungespeicherte Änderungen verwerfen?", "Editor",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        StopPreview();
        base.OnFormClosing(e);
    }
}
