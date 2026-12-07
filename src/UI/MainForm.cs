using System.Diagnostics;
using KlangBrett.Audio;
using NAudio.CoreAudioApi;

namespace KlangBrett.UI;

internal sealed class DoubleBufferedListView : ListView
{
    public DoubleBufferedListView() { DoubleBuffered = true; }
}

internal sealed partial class MainForm : Form
{
    private const int HotkeyStop = 1, HotkeyRecord = 2, HotkeySoundBase = 100;

    private readonly AppConfig cfg = AppConfig.Load();
    private readonly AudioEngine engine = new();
    private readonly LoopbackRecorder recorder = new();

    private readonly DoubleBufferedListView list = new();
    private readonly ToolStripTextBox search = new() { ToolTipText = "Suchen (Strg+F)" };
    private readonly ProgressBar progress = new() { Maximum = 1000, Dock = DockStyle.Fill, Height = 14 };
    private readonly Label nowPlaying = new() { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly ToolStripStatusLabel statusLabel = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel deviceLabel = new();
    private readonly NotifyIcon tray = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 50 };
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 1500 };
    private ToolStripButton recordButton = null!, pauseButton = null!;
    private CheckBox micCheck = null!, singleCheck = null!, normCheck = null!;

    private readonly Dictionary<int, SoundItem> hotkeyMap = new();
    private readonly List<int> registeredIds = new();
    private readonly HashSet<SoundItem> hotkeyFailed = new();
    private readonly HashSet<string> analyzing = new(StringComparer.OrdinalIgnoreCase);
    private Task analysisChain = Task.CompletedTask;
    private bool pttDown;
    private DateTime lastActive = DateTime.MinValue;
    private bool reallyExit;
    private bool loaded;
    private bool trayHintShown;

    private readonly bool afterUpdate;

    public MainForm(bool afterUpdate = false)
    {
        this.afterUpdate = afterUpdate;
        SuspendLayout();
        Text = "KlangBrett – Soundboard";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { /* Standard-Icon */ }
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(900, 600);
        MinimumSize = new Size(640, 420);
        KeyPreview = true;
        AllowDrop = true;

        BuildList();
        SetupTiles();
        var categories = BuildCategoryPanel();
        var bottom = BuildBottomPanel();
        var status = new StatusStrip();
        status.Items.Add(statusLabel);
        statusLabel.IsLink = false;
        statusLabel.Click += (_, _) => { if (statusLabel.ForeColor == Color.DarkRed) ShowLastError(); };
        statusLabel.ToolTipText = "Bei Fehlern: klicken für Details";
        status.Items.Add(deviceLabel);
        var toolbar = BuildToolbar();
        var menu = BuildMenu();

        Controls.Add(list);
        Controls.Add(categories);
        Controls.Add(bottom);
        Controls.Add(status);
        Controls.Add(toolbar);
        Controls.Add(menu);
        MainMenuStrip = menu;

        BuildTray();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(false);
        PerformLayout();

        engine.Error += msg => UI(() => SetStatus(msg, true));
        Log.ContextProvider = () =>
            $"Kabel: {(engine.CableActive ? engine.CableName : "AUS")} | Mikro: {(engine.MicActive ? engine.MicName : "AUS")} (durchleiten: {cfg.MicPassthrough}) | " +
            $"Mithören: {(engine.MonitorActive ? engine.MonitorName : "AUS")} | Sounds: {cfg.Sounds.Count} | Kategorien: {cfg.Categories.Count} | " +
            $"Normalisieren: {cfg.Normalize} ({cfg.NormalizeTargetDb} dB) | PTT: {KeyText.Format((Keys)cfg.PttKey)} | Ansicht: {(cfg.TileView ? "Kacheln" : "Liste")}";
        recorder.Finished += (path, ex) => UI(() => OnRecordingFinished(path, ex));
        timer.Tick += (_, _) => OnTick();
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); cfg.Save(); };
        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;
    }

    // ================= Aufbau =================

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("&Datei");
        file.DropDownItems.Add(new ToolStripMenuItem("Sounds hinzufügen…", null, (_, _) => AddFilesDialog()) { ShortcutKeys = Keys.Control | Keys.O });
        file.DropDownItems.Add("Ordner hinzufügen…", null, (_, _) => AddFolderDialog());
        file.DropDownItems.Add(new ToolStripMenuItem("Aus Link importieren (YouTube …)…", null, (_, _) => ShowDownloader()) { ShortcutKeys = Keys.Control | Keys.L });
        file.DropDownItems.Add(new ToolStripMenuItem("Konvertieren (Video → Audio)…", null, (_, _) => ShowConverter()) { ShortcutKeys = Keys.Control | Keys.K });
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("Aufnahme-Ordner öffnen", null, (_, _) => OpenFolder(cfg.GetRecordFolder()));
        file.DropDownItems.Add("Download-Ordner öffnen", null, (_, _) => OpenFolder(cfg.GetDownloadFolder()));
        file.DropDownItems.Add("Einstellungs-Ordner öffnen", null, (_, _) => OpenFolder(AppConfig.ConfigDir));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("Beenden", null, (_, _) => ExitApp());

        var settings = new ToolStripMenuItem("&Einstellungen");
        settings.DropDownItems.Add("Audio, Hotkeys & Rekorder…", null, (_, _) => ShowSettings());
        settings.DropDownItems.Add("Audio neu starten", null, (_, _) => StartAudio());
        settings.DropDownItems.Add("Lautheit aller Sounds neu messen", null, (_, _) => ReanalyzeAll());

        var help = new ToolStripMenuItem("&Hilfe");
        help.DropDownItems.Add("Einrichtung (Sounds ins Mikrofon)…", null, (_, _) => ShowSetupHelp());
        help.DropDownItems.Add("VB-CABLE herunterladen (vb-audio.com)", null, (_, _) => OpenUrl("https://vb-audio.com/Cable/"));
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("Nach Updates suchen…", null, async (_, _) => await CheckForUpdatesAsync(manual: true));
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("Letzten Fehler anzeigen…", null, (_, _) => ShowLastError());
        help.DropDownItems.Add("Fehlerbericht kopieren (zum Einfügen in den Chat)", null, (_, _) => CopyReport());
        help.DropDownItems.Add("Fehlerprotokoll öffnen", null, (_, _) => OpenFolder(Log.LogDir));
        help.DropDownItems.Add("Alle Fehlercodes…", null, (_, _) => ShowCodeList());
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("Über KlangBrett", null, (_, _) => MessageBox.Show(this,
            "KlangBrett " + Log.Version + "\nSoundboard für Voice-Chats – private Nutzung.\n\nAudio: NAudio, NVorbis, Concentus.",
            "Über", MessageBoxButtons.OK, MessageBoxIcon.Information));

        menu.Items.AddRange(new ToolStripItem[] { file, settings, help });
        return menu;
    }

    private ToolStrip BuildToolbar()
    {
        var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4, 2, 4, 2) };
        ToolStripButton B(string text, string tip, Action a)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text };
            b.Click += (_, _) => a();
            ts.Items.Add(b);
            return b;
        }
        B("▶ Abspielen", "Ausgewählten Sound abspielen (Enter / Doppelklick)", PlaySelected);
        pauseButton = B("⏸ Pause", "Alle Sounds anhalten / fortsetzen", TogglePause);
        B("■ Stopp", "Alle Sounds stoppen (zweimal = sofort)", StopAll);
        ts.Items.Add(new ToolStripSeparator());
        B("+ Hinzufügen", "Sounds hinzufügen (oder Dateien ins Fenster ziehen)", AddFilesDialog);
        B("🔗 Link", "Sound aus YouTube-/Web-Link importieren (Strg+L)", ShowDownloader);
        B("🎬 Konvertieren", "Video (mp4, mkv …) oder Audio in MP3/M4A/WAV/FLAC/Opus umwandeln (Strg+K)", () => ShowConverter());
        B("✖ Entfernen", "Aus der Liste entfernen (Entf)", RemoveSelected);
        ts.Items.Add(new ToolStripSeparator());
        B("⌨ Hotkey", "Hotkey für den Sound festlegen", SetHotkeySelected);
        B("🔊 Lautstärke", "Lautstärke dieses Sounds", SetVolumeSelected);
        B("✂ Bearbeiten", "Im Editor schneiden", EditSelected);
        ts.Items.Add(new ToolStripSeparator());
        viewButton = B("▦ Kacheln", "Zwischen Kachel- und Listenansicht wechseln", ToggleView);
        ts.Items.Add(new ToolStripSeparator());
        recordButton = B("● Aufnehmen", "Aufnehmen, was du hörst", ToggleRecording);
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(new ToolStripLabel("Suche:"));
        search.Size = new Size(160, 23);
        search.TextChanged += (_, _) => RefreshList();
        ts.Items.Add(search);
        var settingsBtn = new ToolStripButton("⚙ Einstellungen") { Alignment = ToolStripItemAlignment.Right, DisplayStyle = ToolStripItemDisplayStyle.Text };
        settingsBtn.Click += (_, _) => ShowSettings();
        ts.Items.Add(settingsBtn);
        return ts;
    }

    private void BuildList()
    {
        list.Dock = DockStyle.Fill;
        list.View = View.Details;
        list.FullRowSelect = true;
        list.HideSelection = false;
        list.MultiSelect = true;
        list.LabelEdit = false; // nur per F2/Kontextmenü, sonst startet Klicken auf Kacheln das Umbenennen
        list.AllowDrop = true;
        list.GridLines = false;
        list.Columns.Add("Name", 320);
        list.Columns.Add("Hotkey", 140);
        list.Columns.Add("Lautstärke", 80, HorizontalAlignment.Right);
        list.Columns.Add("Schleife", 65, HorizontalAlignment.Center);
        list.Columns.Add("Datei", 400);

        list.ItemActivate += (_, _) =>
        {
            // In der Kachelansicht spielt schon der Einzelklick – Doppelklick nicht doppelt auslösen
            if (list.View == View.Tile && (DateTime.Now - lastTilePlay).TotalMilliseconds < SystemInformation.DoubleClickTime + 150) return;
            PlaySelected();
        };
        list.AfterLabelEdit += (_, e) =>
        {
            BeginInvoke(() => list.LabelEdit = false);
            if (e.Label == null) return;
            var name = e.Label.Trim();
            if (name.Length == 0) { e.CancelEdit = true; return; }
            if (list.Items[e.Item].Tag is SoundItem s) { s.Name = name; QueueSave(); }
        };
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) { RemoveSelected(); e.Handled = true; }
            else if (e.KeyCode == Keys.F2) { StartRename(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.A) { foreach (ListViewItem i in list.Items) i.Selected = true; e.Handled = true; }
        };
        list.DragEnter += OnDragEnter;
        list.DragDrop += OnDragDrop;

        var ctx = new ContextMenuStrip();
        ctx.Items.Add("▶ Abspielen", null, (_, _) => PlaySelected());
        ctx.Items.Add("⌨ Hotkey festlegen…", null, (_, _) => SetHotkeySelected());
        ctx.Items.Add("Hotkey entfernen", null, (_, _) => { foreach (var s in Selected()) s.Hotkey = 0; AfterSoundsChanged(); });
        ctx.Items.Add("🔊 Lautstärke…", null, (_, _) => SetVolumeSelected());
        ctx.Items.Add("✂ Bearbeiten (Editor)…", null, (_, _) => EditSelected());
        ctx.Items.Add("Umbenennen (F2)", null, (_, _) => StartRename());
        ctx.Items.Add(new ToolStripSeparator());
        ctx.Items.Add("Nach oben", null, (_, _) => MoveSelected(-1));
        ctx.Items.Add("Nach unten", null, (_, _) => MoveSelected(1));
        var loopItem = new ToolStripMenuItem("↻ Wiederholen (Schleife)");
        loopItem.Click += (_, _) =>
        {
            var sel = Selected().ToList();
            bool on = !sel.All(s => s.Loop);
            foreach (var s in sel) s.Loop = on;
            RefreshList();
            QueueSave();
            SetStatus(on ? "Schleife an – nochmal Hotkey/Klick stoppt den Sound." : "Schleife aus.");
        };
        ctx.Opening += (_, _) => { var sel = Selected().ToList(); loopItem.Checked = sel.Count > 0 && sel.All(s => s.Loop); };
        ctx.Items.Add(loopItem);
        ctx.Items.Add(BuildMoveMenu());
        ctx.Items.Add("🎨 Kachelfarbe…", null, (_, _) => PickColor());
        ctx.Items.Add("Standardfarbe", null, (_, _) => { foreach (var s in Selected()) s.Color = 0; list.Invalidate(); QueueSave(); });
        ctx.Items.Add("Im Explorer zeigen", null, (_, _) =>
        {
            var s = Selected().FirstOrDefault();
            if (s != null && File.Exists(s.Path)) Process.Start("explorer.exe", $"/select,\"{s.Path}\"");
        });
        ctx.Items.Add(new ToolStripSeparator());
        ctx.Items.Add("✖ Aus Liste entfernen", null, (_, _) => RemoveSelected());
        list.ContextMenuStrip = ctx;
    }

    private Control BuildBottomPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            ColumnCount = 1,
            Padding = new Padding(8, 4, 8, 4)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var playRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Height = 24, Margin = new Padding(0, 0, 0, 4) };
        playRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        playRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        playRow.Controls.Add(nowPlaying, 0, 0);
        playRow.Controls.Add(progress, 1, 0);
        progress.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        nowPlaying.Text = "Bereit.";
        panel.Controls.Add(playRow);

        var sliders = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
        sliders.Controls.Add(MakeSlider("Sounds im Mikro", cfg.SoundVolume, 200, v => { cfg.SoundVolume = v; engine.SoundVolume = v / 100f; }));
        sliders.Controls.Add(MakeSlider("Sounds für mich", cfg.MonitorVolume, 200, v => { cfg.MonitorVolume = v; engine.MonitorVolume = v / 100f; }));
        sliders.Controls.Add(MakeSlider("Mikrofon", cfg.MicVolume, 200, v => { cfg.MicVolume = v; engine.MicVolume = v / 100f; }));
        panel.Controls.Add(sliders);

        var checks = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        micCheck = new CheckBox { Text = "Mikrofon durchleiten", Checked = cfg.MicPassthrough, AutoSize = true, Margin = new Padding(3, 3, 18, 3) };
        micCheck.CheckedChanged += (_, _) => { cfg.MicPassthrough = micCheck.Checked; engine.MicPassthrough = micCheck.Checked; UpdateDeviceLabel(); QueueSave(); };
        singleCheck = new CheckBox { Text = "Nur ein Sound gleichzeitig", Checked = cfg.SingleSound, AutoSize = true, Margin = new Padding(3, 3, 18, 3) };
        singleCheck.CheckedChanged += (_, _) => { cfg.SingleSound = singleCheck.Checked; QueueSave(); };
        normCheck = new CheckBox { Text = "Lautstärke normalisieren", Checked = cfg.Normalize, AutoSize = true, Margin = new Padding(3, 3, 18, 3) };
        normCheck.CheckedChanged += (_, _) => { cfg.Normalize = normCheck.Checked; QueueSave(); if (cfg.Normalize) AnalyzeMissing(); };
        checks.Controls.AddRange(new Control[] { micCheck, singleCheck, normCheck });
        panel.Controls.Add(checks);
        return panel;
    }

    private Control MakeSlider(string title, int value, int max, Action<int> onChange)
    {
        var box = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, Width = 250, Height = 62, Margin = new Padding(0, 0, 16, 0) };
        box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        box.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50));
        var label = new Label { Text = title, AutoSize = true, Margin = new Padding(3, 3, 3, 0) };
        var valueLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 3, 3, 0) };
        var bar = new TrackBar { Minimum = 0, Maximum = max, TickFrequency = 25, SmallChange = 5, LargeChange = 10, Value = Math.Clamp(value, 0, max), Dock = DockStyle.Fill, AutoSize = false, Height = 32 };
        valueLabel.Text = bar.Value + " %";
        bar.ValueChanged += (_, _) => { valueLabel.Text = bar.Value + " %"; onChange(bar.Value); QueueSave(); };
        box.Controls.Add(label, 0, 0);
        box.Controls.Add(valueLabel, 1, 0);
        box.Controls.Add(bar, 0, 1);
        box.SetColumnSpan(bar, 2);
        return box;
    }

    private void BuildTray()
    {
        tray.Icon = Icon ?? SystemIcons.Application;
        tray.Text = "KlangBrett";
        tray.Visible = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Öffnen", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Alle Sounds stoppen", null, (_, _) => StopAll());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Beenden", null, (_, _) => ExitApp());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => RestoreFromTray();
    }

    // ================= Lebenszyklus =================

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        float scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(Math.Clamp(cfg.WindowWidth, 640, 4000) * scale), (int)(Math.Clamp(cfg.WindowHeight, 420, 3000) * scale));
        loaded = true;
        if (!string.IsNullOrEmpty(cfg.SelectedCategory)) currentCategory = cfg.SelectedCategory;
        ApplyView();
        StartAudio();
        RefreshList();
        timer.Start();
        if (cfg.Normalize) AnalyzeMissing();
        if (afterUpdate) SetStatus($"✔ Update auf Version {Log.Version} installiert.");
        else if (cfg.AutoUpdateCheck) BeginInvoke(async () => { await Task.Delay(3000); await CheckForUpdatesAsync(manual: false); });
        if (!cfg.SetupHintShown && !engine.CableActive)
        {
            cfg.SetupHintShown = true;
            QueueSave();
            BeginInvoke(ShowSetupHelp);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotkeys();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotkeys();
        base.OnHandleDestroyed(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && cfg.MinimizeToTray)
        {
            Hide();
            if (!trayHintShown)
            {
                trayHintShown = true;
                tray.ShowBalloonTip(1500, "KlangBrett", "Läuft im Hintergrund weiter – Hotkeys sind aktiv.", ToolTipIcon.Info);
            }
        }
        else if (WindowState == FormWindowState.Normal && loaded)
        {
            float scale = DeviceDpi / 96f;
            cfg.WindowWidth = (int)(ClientSize.Width / scale);
            cfg.WindowHeight = (int)(ClientSize.Height / scale);
        }
    }

    private void RestoreFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitApp()
    {
        reallyExit = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _ = reallyExit;
        timer.Stop();
        ReleasePtt();
        if (recorder.IsRecording) recorder.Stop();
        cfg.Save();
        tray.Visible = false;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        engine.Dispose();
        tray.Dispose();
        base.OnFormClosed(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.F)) { search.Focus(); return true; }
        if (keyData == Keys.Escape && search.Focused) { search.Text = ""; list.Focus(); return true; }
        if (keyData == Keys.Enter && search.Focused && list.Items.Count > 0)
        {
            if (list.Items[0].Tag is SoundItem s) PlaySound(s);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void UI(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            if (InvokeRequired) BeginInvoke(a);
            else a();
        }
        catch { /* Fenster wird gerade geschlossen */ }
    }

    // ================= Audio =================

    private void StartAudio()
    {
        engine.StopAll();
        ReleasePtt();
        Log.Info("Audio wird gestartet …");
        engine.Start(cfg);
        UpdateDeviceLabel();
        if (engine.CableActive) SetStatus("Bereit.");
    }

    private void UpdateDeviceLabel()
    {
        if (engine.CableActive)
        {
            string mic = !engine.MicActive ? "kein Mikro" : cfg.MicPassthrough ? engine.MicName ?? "Mikro" : "🔇 STUMM";
            deviceLabel.Text = $"🎙 {mic}  →  {engine.CableName}" + (engine.MonitorActive ? $"   |   🎧 {engine.MonitorName}" : "");
            deviceLabel.ForeColor = SystemColors.ControlText;
        }
        else
        {
            deviceLabel.Text = cfg.CableDeviceId == AppConfig.Off
                ? "Nur lokale Wiedergabe"
                : "⚠ Kein virtuelles Kabel – andere hören die Sounds nicht (Hilfe → Einrichtung)";
            deviceLabel.ForeColor = Color.DarkRed;
        }
    }

    private void PlaySound(SoundItem s)
    {
        if (!File.Exists(s.Path))
        {
            ShowError("KB-200", "Datei nicht gefunden: " + s.Path);
            return;
        }
        // Schleifen-Sound läuft schon → nochmal auslösen = ausblenden
        var running = engine.Active.LastOrDefault(p => p.Item == s && !p.Stopping);
        if (s.Loop && running != null && !engine.Paused)
        {
            engine.Stop(running, cfg.FadeOutMs);
            SetStatus("■ " + s.Name);
            return;
        }
        if (cfg.SingleSound) engine.StopAll(Math.Min(cfg.FadeOutMs, 150));

        int delay = 0;
        var ptt = (Keys)cfg.PttKey;
        if (ptt != Keys.None && engine.CableActive)
        {
            if (!pttDown)
            {
                Native.SendKey(ptt, true);
                pttDown = true;
                delay = Math.Max(0, cfg.PttDelayMs);
            }
        }

        try
        {
            engine.Play(s, s.Volume / 100f * NormalizationGain(s), delay);
            lastActive = DateTime.Now;
            SetStatus("▶ " + s.Name);
        }
        catch (NoOutputException ex)
        {
            ShowError("KB-202", ex.Message);
        }
        catch (Exception ex)
        {
            ShowError("KB-201", $"Abspielen fehlgeschlagen ({s.Name}, {Path.GetExtension(s.Path)}): {ex.Message}", ex);
        }
    }

    private float NormalizationGain(SoundItem s)
    {
        if (!cfg.Normalize) return 1f;
        if (s.LoudnessDb is double loud && s.PeakDb is double peak && s.LoudnessKey == Decoders.FileKey(s.Path))
        {
            double gainDb = cfg.NormalizeTargetDb - loud;
            gainDb = Math.Min(gainDb, -peak + 3); // Spitzen höchstens leicht in den Begrenzer
            gainDb = Math.Clamp(gainDb, -30, 24);
            return (float)Math.Pow(10, gainDb / 20);
        }
        QueueAnalysis(s);
        return 1f;
    }

    private void StopAll()
    {
        engine.StopAll(cfg.FadeOutMs);
        SetStatus("■ Gestoppt.");
    }

    private void ReleasePtt()
    {
        if (!pttDown) return;
        try { Native.SendKey((Keys)cfg.PttKey, false); } catch { /* egal */ }
        pttDown = false;
    }

    private void OnTick()
    {
        engine.Cleanup();
        var act = engine.Active;
        if (act.Count > 0)
        {
            lastActive = DateTime.Now;
            var pb = act[^1];
            var pos = pb.Position;
            var dur = pb.Duration;
            nowPlaying.Text = $"{(engine.Paused ? "⏸" : "▶")} {pb.Item.Name}{(pb.Item.Loop ? " ↻" : "")}   {pos:m\\:ss} / {dur:m\\:ss}" + (act.Count > 1 ? $"   (+{act.Count - 1})" : "");
            progress.Value = dur.TotalMilliseconds > 0 ? (int)Math.Clamp(pos.TotalMilliseconds / dur.TotalMilliseconds * 1000, 0, 1000) : 0;
        }
        else if (progress.Value != 0 || nowPlaying.Text.StartsWith("▶") || nowPlaying.Text.StartsWith("⏸"))
        {
            progress.Value = 0;
            nowPlaying.Text = "Bereit.";
        }

        if (list.View == View.Tile && (act.Count > 0 || lastActiveCount > 0)) list.Invalidate();
        lastActiveCount = act.Count;

        string pauseText = engine.Paused ? "▶ Weiter" : "⏸ Pause";
        if (pauseButton.Text != pauseText) pauseButton.Text = pauseText;

        if (engine.Paused) lastActive = DateTime.MinValue;
        if (pttDown && (act.Count == 0 || engine.Paused) && (DateTime.Now - lastActive).TotalMilliseconds > 250) ReleasePtt();

        if (recorder.IsRecording)
        {
            var t = DateTime.Now - recorder.StartedAt;
            recordButton.Text = $"■ Aufnahme stoppen ({t:m\\:ss})";
        }
    }

    // ================= Hotkeys =================

    private void UnregisterHotkeys()
    {
        foreach (var id in registeredIds) Native.UnregisterHotKey(Handle, id);
        registeredIds.Clear();
        hotkeyMap.Clear();
    }

    private void RegisterHotkeys()
    {
        if (!IsHandleCreated) return;
        UnregisterHotkeys();
        hotkeyFailed.Clear();
        var problems = new List<string>();
        if (cfg.StopHotkey != 0 && !Register(HotkeyStop, (Keys)cfg.StopHotkey)) problems.Add("Stopp");
        if (cfg.RecordHotkey != 0 && !Register(HotkeyRecord, (Keys)cfg.RecordHotkey)) problems.Add("Aufnahme");
        if (cfg.MuteHotkey != 0 && !Register(HotkeyMute, (Keys)cfg.MuteHotkey)) problems.Add("Mikro stumm");
        if (cfg.PauseHotkey != 0 && !Register(HotkeyPause, (Keys)cfg.PauseHotkey)) problems.Add("Pause");
        int id = HotkeySoundBase;
        foreach (var s in cfg.Sounds.Where(s => s.Hotkey != 0))
        {
            if (Register(id, (Keys)s.Hotkey)) hotkeyMap[id] = s;
            else { hotkeyFailed.Add(s); problems.Add(s.Name); }
            id++;
        }
        if (problems.Count > 0)
            ShowError("KB-300", "Hotkey bereits von einem anderen Programm belegt: " + string.Join(", ", problems));
    }

    private bool Register(int id, Keys keys)
    {
        uint mods = Native.MOD_NOREPEAT;
        if ((keys & Keys.Control) != 0) mods |= Native.MOD_CONTROL;
        if ((keys & Keys.Shift) != 0) mods |= Native.MOD_SHIFT;
        if ((keys & Keys.Alt) != 0) mods |= Native.MOD_ALT;
        uint vk = (uint)(keys & Keys.KeyCode);
        if (vk == 0) return false;
        bool ok = Native.RegisterHotKey(Handle, id, mods, vk);
        if (ok) registeredIds.Add(id);
        return ok;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == HotkeyStop) StopAll();
            else if (id == HotkeyRecord) ToggleRecording();
            else if (id == HotkeyMute) ToggleMicMute();
            else if (id == HotkeyPause) TogglePause();
            else if (hotkeyMap.TryGetValue(id, out var s)) PlaySound(s);
            return;
        }
        base.WndProc(ref m);
    }

    // ================= Liste =================

    private IEnumerable<SoundItem> Selected() =>
        list.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<SoundItem>().ToList();

    private void RefreshList()
    {
        var selected = new HashSet<SoundItem>(Selected());
        string q = search.Text.Trim();
        list.BeginUpdate();
        list.Items.Clear();
        RefreshCategories();
        missingFiles.Clear();
        foreach (var s in cfg.Sounds)
        {
            if (!InCurrentCategory(s)) continue;
            if (q.Length > 0 && !s.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                             && !KeyText.Format((Keys)s.Hotkey).Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            string hk = KeyText.Format((Keys)s.Hotkey) + (hotkeyFailed.Contains(s) ? " (belegt!)" : "");
            var lvi = new ListViewItem(new[] { s.Name, hk, s.Volume + " %", s.Loop ? "↻ ja" : "", s.Path }) { Tag = s };
            if (!File.Exists(s.Path)) { lvi.ForeColor = Color.Gray; missingFiles.Add(s); }
            if (selected.Contains(s)) lvi.Selected = true;
            list.Items.Add(lvi);
        }
        list.EndUpdate();
        Text = $"KlangBrett – Soundboard ({cfg.Sounds.Count} Sounds)";
    }

    private void AfterSoundsChanged()
    {
        RegisterHotkeys();
        RefreshList();
        QueueSave();
    }

    private void QueueSave()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void PlaySelected()
    {
        var s = Selected().FirstOrDefault() ?? (list.Items.Count > 0 ? list.Items[0].Tag as SoundItem : null);
        if (s != null) PlaySound(s);
    }

    private void AddFilesDialog()
    {
        using var dlg = new OpenFileDialog { Multiselect = true, Filter = Decoders.FileFilter, Title = "Sounds hinzufügen" };
        if (dlg.ShowDialog(this) == DialogResult.OK) AddFiles(dlg.FileNames);
    }

    private void AddFolderDialog()
    {
        using var dlg = new FolderBrowserDialog { Description = "Ordner mit Sounds wählen (inkl. Unterordner)" };
        if (dlg.ShowDialog(this) == DialogResult.OK) AddFiles(new[] { dlg.SelectedPath });
    }

    private List<SoundItem> AddFiles(IEnumerable<string> paths, string? category = null)
    {
        var files = new List<string>();
        foreach (var p in paths)
        {
            try
            {
                if (Directory.Exists(p)) files.AddRange(Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Where(Decoders.IsSupported).OrderBy(f => f));
                else if (File.Exists(p) && Decoders.IsSupported(p)) files.Add(p);
            }
            catch (Exception ex) { ShowError("KB-701", "Ordner konnte nicht gelesen werden: " + ex.Message, ex); }
        }

        var existing = new HashSet<string>(cfg.Sounds.Select(s => s.Path), StringComparer.OrdinalIgnoreCase);
        var added = new List<SoundItem>();
        foreach (var f in files)
        {
            string full = Path.GetFullPath(f);
            if (!existing.Add(full)) continue;
            var item = new SoundItem { Name = Path.GetFileNameWithoutExtension(full), Path = full, Category = category ?? CategoryForNewSounds };
            cfg.Sounds.Add(item);
            added.Add(item);
        }
        if (added.Count > 0)
        {
            AfterSoundsChanged();
            if (cfg.Normalize) foreach (var s in added) QueueAnalysis(s);
            SetStatus($"{added.Count} Sound(s) hinzugefügt.");
        }
        else if (files.Count == 0) SetStatus("Keine unterstützten Audiodateien gefunden.", true);
        else SetStatus("Die Sounds sind bereits in der Liste.");
        return added;
    }

    private void RemoveSelected()
    {
        var sel = Selected().ToList();
        if (sel.Count == 0) return;
        if (sel.Count > 1 && MessageBox.Show(this, $"{sel.Count} Sounds aus der Liste entfernen?\n(Die Dateien bleiben erhalten.)",
                "Entfernen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        foreach (var s in sel) cfg.Sounds.Remove(s);
        AfterSoundsChanged();
    }

    private void MoveSelected(int dir)
    {
        var s = Selected().FirstOrDefault();
        if (s == null) return;
        int i = cfg.Sounds.IndexOf(s), j = i + dir;
        if (i < 0 || j < 0 || j >= cfg.Sounds.Count) return;
        (cfg.Sounds[i], cfg.Sounds[j]) = (cfg.Sounds[j], cfg.Sounds[i]);
        RefreshList();
        QueueSave();
    }

    private void SetHotkeySelected()
    {
        var s = Selected().FirstOrDefault();
        if (s == null) { SetStatus("Bitte zuerst einen Sound auswählen."); return; }
        UnregisterHotkeys(); // damit die Tasten im Dialog ankommen
        using var dlg = new KeyCaptureDialog("Hotkey für „" + s.Name + "“", (Keys)s.Hotkey, false);
        var result = dlg.ShowDialog(this);
        if (result == DialogResult.OK)
        {
            int k = (int)dlg.Result;
            if (k != 0 && (k == cfg.StopHotkey || k == cfg.RecordHotkey || k == cfg.MuteHotkey || k == cfg.PauseHotkey))
                MessageBox.Show(this, "Dieser Hotkey ist schon für Stopp/Pause/Aufnahme/Mikro-stumm vergeben.", "Hotkey", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else
            {
                if (k != 0)
                    foreach (var other in cfg.Sounds.Where(o => o != s && o.Hotkey == k))
                    {
                        other.Hotkey = 0;
                        SetStatus($"Hotkey wurde von „{other.Name}“ übernommen.");
                    }
                s.Hotkey = k;
            }
        }
        AfterSoundsChanged();
    }

    private void SetVolumeSelected()
    {
        var sel = Selected().ToList();
        if (sel.Count == 0) { SetStatus("Bitte zuerst einen Sound auswählen."); return; }
        using var dlg = new VolumeDialog(sel.Count == 1 ? sel[0].Name : $"{sel.Count} Sounds", sel[0].Volume);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        foreach (var s in sel) s.Volume = dlg.Value;
        RefreshList();
        QueueSave();
    }

    private void EditSelected()
    {
        var s = Selected().FirstOrDefault();
        if (s == null) { SetStatus("Bitte zuerst einen Sound auswählen."); return; }
        if (!File.Exists(s.Path)) { ShowError("KB-200", "Datei nicht gefunden: " + s.Path); return; }
        OpenEditor(s);
    }

    private void OpenEditor(SoundItem s)
    {
        using var ed = new EditorForm(engine, s,
            onReplace: newPath =>
            {
                s.Path = newPath;
                s.LoudnessKey = null;
                if (cfg.Normalize) QueueAnalysis(s);
                AfterSoundsChanged();
            },
            onAddNew: newPath =>
            {
                var added = AddFiles(new[] { newPath });
                if (added.Count > 0) added[0].Name = s.Name + " (Schnitt)";
                RefreshList();
            });
        ed.ShowDialog(this);
    }

    // ================= Normalisierung =================

    private void QueueAnalysis(SoundItem s)
    {
        string path = s.Path;
        if (!File.Exists(path) || !analyzing.Add(path)) return;
        analysisChain = analysisChain.ContinueWith(_ =>
        {
            (double, double)? result = null;
            string key = "";
            try
            {
                key = Decoders.FileKey(path);
                result = Decoders.Measure(path);
            }
            catch (Exception ex) { Log.Error("KB-210", $"Lautheit nicht messbar: {Path.GetFileName(path)}: {ex.Message}", ex); }
            UI(() =>
            {
                analyzing.Remove(path);
                if (s.Path != path) return;
                s.LoudnessKey = key;
                s.LoudnessDb = result?.Item1;
                s.PeakDb = result?.Item2;
                if (result == null) s.LoudnessDb = s.PeakDb = null;
                QueueSave();
            });
        }, TaskScheduler.Default);
    }

    private void AnalyzeMissing()
    {
        foreach (var s in cfg.Sounds)
            if (s.LoudnessKey == null || s.LoudnessDb == null || s.LoudnessKey != Decoders.FileKey(s.Path))
                QueueAnalysis(s);
    }

    private void ReanalyzeAll()
    {
        foreach (var s in cfg.Sounds) s.LoudnessKey = null;
        AnalyzeMissing();
        SetStatus("Lautheit wird im Hintergrund neu gemessen …");
    }

    // ================= Rekorder =================

    private void ToggleRecording()
    {
        if (recorder.IsRecording)
        {
            recorder.Stop();
            recordButton.Text = "● Aufnehmen";
            recordButton.ForeColor = SystemColors.ControlText;
            return;
        }
        try
        {
            MMDevice? dev = engine.ResolveRender(cfg.RecordDeviceId);
            if (dev == null) { ShowError("KB-400", "Kein Wiedergabegerät für die Aufnahme gefunden."); return; }
            string folder = cfg.GetRecordFolder();
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, $"Aufnahme {DateTime.Now:yyyy-MM-dd HH-mm-ss}.wav");
            recorder.Start(dev, path);
            recordButton.Text = "■ Aufnahme stoppen (0:00)";
            recordButton.ForeColor = Color.Red;
            SetStatus("● Aufnahme läuft – nimmt auf, was über „" + dev.FriendlyName + "“ zu hören ist.");
        }
        catch (Exception ex)
        {
            ShowError("KB-400", "Aufnahme konnte nicht gestartet werden: " + ex.Message, ex);
        }
    }

    private void OnRecordingFinished(string path, Exception? ex)
    {
        recordButton.Text = "● Aufnehmen";
        recordButton.ForeColor = SystemColors.ControlText;
        if (ex != null) ShowError("KB-401", "Aufnahme abgebrochen: " + ex.Message, ex);
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length < 1000)
            {
                if (fi.Exists) fi.Delete();
                ShowError("KB-402", "Aufnahme war leer und wurde verworfen.");
                return;
            }
        }
        catch { return; }

        var added = AddFiles(new[] { path });
        if (added.Count == 0) return;
        RefreshList();
        foreach (ListViewItem i in list.Items) i.Selected = i.Tag == added[0];
        SetStatus("Aufnahme gespeichert. Mit „✂ Bearbeiten“ zuschneiden.");
        if (Visible && WindowState != FormWindowState.Minimized && ContainsFocus) OpenEditor(added[0]);
    }

    // ================= Drag & Drop =================

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files) return;
        // Videos, die nicht direkt abspielbar sind (mkv, webm, …), im Konverter öffnen
        var videos = files.Where(f => File.Exists(f) && !Decoders.IsSupported(f) && Converter.IsInput(f)).ToList();
        var rest = files.Except(videos).ToList();
        if (rest.Count > 0) AddFiles(rest);
        if (videos.Count > 0) BeginInvoke(() => ShowConverter(videos));
    }

    // ================= Sonstiges =================

    private void ShowDownloader()
    {
        SoundItem? toEdit = null;
        using (var dlg = new DownloadForm(cfg, (path, category, openEditor) =>
               {
                   if (!string.IsNullOrWhiteSpace(category) && !cfg.Categories.Contains(category)) cfg.Categories.Add(category);
                   var added = AddFiles(new[] { path }, category);
                   var item = added.FirstOrDefault() ?? cfg.Sounds.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
                   if (item == null) return;
                   RefreshList();
                   foreach (ListViewItem i in list.Items) i.Selected = i.Tag == item;
                   if (openEditor) toEdit = item;
               }))
        {
            dlg.ShowDialog(this);
        }
        if (toEdit != null) OpenEditor(toEdit);
    }

    private void ShowConverter(IEnumerable<string>? initial = null)
    {
        using var dlg = new ConvertForm(paths =>
        {
            var added = AddFiles(paths);
            RefreshList();
            foreach (ListViewItem i in list.Items) i.Selected = i.Tag is SoundItem s && added.Contains(s);
        }, initial);
        dlg.ShowDialog(this);
    }

    private void ShowSettings()
    {
        UnregisterHotkeys();
        using var dlg = new SettingsForm(cfg, engine);
        bool ok = dlg.ShowDialog(this) == DialogResult.OK;
        if (ok)
        {
            cfg.Save();
            StartAudio();
        }
        RegisterHotkeys();
        RefreshList();
    }

    private void ShowSetupHelp()
    {
        const string text =
            "So landen die Sounds in deinem Mikrofon:\n\n" +
            "1.  VB-CABLE (kostenlos) installieren: vb-audio.com/Cable\n" +
            "     ZIP entpacken → „VBCABLE_Setup_x64.exe“ als Administrator → Install → PC neu starten.\n\n" +
            "2.  KlangBrett → Einstellungen:\n" +
            "     • Dein echtes Mikrofon: dein Headset-/USB-Mikro\n" +
            "     • Ausgabe ins virtuelle Kabel: „CABLE Input“ (wird automatisch erkannt)\n\n" +
            "3.  In Discord / TeamSpeak / im Spiel als Mikrofon (Eingabegerät) wählen:\n" +
            "     „CABLE Output (VB-Audio Virtual Cable)“\n\n" +
            "Tipps:\n" +
            "•  Spiele ohne Mikro-Auswahl (z. B. CS2): in Windows „CABLE Output“ als Standard-Aufnahmegerät setzen\n" +
            "    – in KlangBrett dann dein echtes Mikro fest auswählen (nicht „Standard“).\n" +
            "•  Discord: Rauschunterdrückung (Krisp) kann Sounds wegfiltern → ggf. ausschalten.\n" +
            "•  Push-to-Talk im Spiel? Taste unter Einstellungen eintragen – KlangBrett drückt sie beim Abspielen.\n\n" +
            "VB-CABLE-Webseite jetzt öffnen?";
        if (MessageBox.Show(this, text, "Einrichtung", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            OpenUrl("https://vb-audio.com/Cable/");
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* egal */ }
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch { /* egal */ }
    }

    private void ShowError(string code, string message, Exception? ex = null) =>
        SetStatus(Log.Error(code, message, ex), true);

    private void SetStatus(string text, bool error = false)
    {
        statusLabel.Text = text;
        statusLabel.ForeColor = error ? Color.DarkRed : SystemColors.ControlText;
        if (error && !Visible) tray.ShowBalloonTip(3000, "KlangBrett", text, ToolTipIcon.Warning);
    }
}
