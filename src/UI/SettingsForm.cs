using KlangBrett.Audio;
using NAudio.CoreAudioApi;

namespace KlangBrett.UI;

internal sealed class SettingsForm : Form
{
    private sealed record Choice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly AppConfig cfg;
    private readonly ComboBox micBox = NewCombo(), cableBox = NewCombo(), monitorBox = NewCombo(), recordBox = NewCombo();
    private readonly NumericUpDown targetDb = new() { Minimum = -35, Maximum = -6, Width = 70 };
    private readonly NumericUpDown fadeMs = new() { Minimum = 0, Maximum = 5000, Increment = 100, Width = 70 };
    private readonly NumericUpDown pttDelay = new() { Minimum = 0, Maximum = 1000, Increment = 50, Width = 70 };
    private readonly CheckBox trayBox = new() { Text = "Beim Minimieren in den Infobereich (Tray) verstecken", AutoSize = true };
    private readonly TextBox folderBox = new() { Width = 300 };
    private readonly TextBox updateBox = new() { Width = 300 };
    private readonly CheckBox autoUpdateBox = new() { Text = "Beim Start automatisch nach Updates suchen", AutoSize = true };
    private Keys stopKey, recordKey, pttKey, muteKey, pauseKey;

    public SettingsForm(AppConfig cfg, AudioEngine engine)
    {
        this.cfg = cfg;
        stopKey = (Keys)cfg.StopHotkey;
        recordKey = (Keys)cfg.RecordHotkey;
        muteKey = (Keys)cfg.MuteHotkey;
        pauseKey = (Keys)cfg.PauseHotkey;
        pttKey = (Keys)cfg.PttKey;

        SuspendLayout();
        Text = "Einstellungen";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(10);

        var capture = engine.GetDevices(DataFlow.Capture);
        var render = engine.GetDevices(DataFlow.Render);

        Fill(micBox, cfg.MicDeviceId, new[] { new Choice("", "Windows-Standard-Aufnahmegerät"), new Choice(AppConfig.Off, "Aus – nur Sounds senden") }, capture);
        Fill(cableBox, cfg.CableDeviceId, new[] { new Choice("", "Automatisch erkennen (VB-CABLE: „CABLE Input“)"), new Choice(AppConfig.Off, "Aus – Sounds nur lokal abspielen") }, render);
        Fill(monitorBox, cfg.MonitorDeviceId, new[] { new Choice("", "Windows-Standard-Wiedergabegerät"), new Choice(AppConfig.Off, "Aus – selbst nichts hören") }, render);
        Fill(recordBox, cfg.RecordDeviceId, new[] { new Choice("", "Windows-Standard-Wiedergabegerät") }, render);

        targetDb.Value = Math.Clamp(cfg.NormalizeTargetDb, -35, -6);
        pttDelay.Value = Math.Clamp(cfg.PttDelayMs, 0, 1000);
        fadeMs.Value = Math.Clamp(cfg.FadeOutMs, 0, 5000);
        trayBox.Checked = cfg.MinimizeToTray;
        folderBox.Text = cfg.GetRecordFolder();
        updateBox.Text = cfg.UpdateSource;
        autoUpdateBox.Checked = cfg.AutoUpdateCheck;

        var grid = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Location = new Point(10, 10) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        AddHeader(grid, "Audio");
        AddRow(grid, "Dein echtes Mikrofon:", micBox);
        AddRow(grid, "Ausgabe ins virtuelle Kabel:", cableBox);
        AddHint(grid, "Im Voice-Chat (Discord, TeamSpeak, Spiel …) als Mikrofon „CABLE Output“ wählen.");
        AddRow(grid, "Mithören über:", monitorBox);
        AddRow(grid, "Normalisierung – Ziel-Lautheit (dB):", targetDb);
        AddRow(grid, "Ausblenden beim Stoppen (ms):", fadeMs);
        AddHint(grid, "0 = sofort stoppen. Zweimal Stopp drücken stoppt immer sofort.");

        AddHeader(grid, "Hotkeys");
        AddRow(grid, "Alle Sounds stoppen:", KeyRow(() => stopKey, k => stopKey = k, false));
        AddRow(grid, "Pause / Weiter:", KeyRow(() => pauseKey, k => pauseKey = k, false));
        AddRow(grid, "Aufnahme starten/stoppen:", KeyRow(() => recordKey, k => recordKey = k, false));
        AddRow(grid, "Mikrofon stumm / an:", KeyRow(() => muteKey, k => muteKey = k, false));
        AddHint(grid, "Schaltet nur deine Stimme stumm – Sounds laufen weiter. Kurzer Ton als Bestätigung.");
        AddRow(grid, "Push-to-Talk-Taste drücken:", KeyRow(() => pttKey, k => pttKey = k, true));
        AddHint(grid, "Wird beim Abspielen automatisch gedrückt gehalten (für Spiele/Chats mit Push-to-Talk).");
        AddRow(grid, "Push-to-Talk-Vorlauf (ms):", pttDelay);

        AddHeader(grid, "Rekorder");
        AddRow(grid, "Aufnehmen von (was du hörst):", recordBox);
        var browse = new Button { Text = "…", Width = 30 };
        browse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { SelectedPath = folderBox.Text, Description = "Ordner für Aufnahmen" };
            if (dlg.ShowDialog(this) == DialogResult.OK) folderBox.Text = dlg.SelectedPath;
        };
        AddRow(grid, "Aufnahme-Ordner:", Flow(folderBox, browse));

        AddHeader(grid, "Sonstiges");
        grid.Controls.Add(trayBox);
        grid.SetColumnSpan(trayBox, 2);
        grid.Controls.Add(autoUpdateBox);
        grid.SetColumnSpan(autoUpdateBox, 2);
        AddRow(grid, "Update-Quelle:", updateBox);
        AddHint(grid, "GitHub „besitzer/repo“ (Releases mit KlangBrett.exe) oder Link zu einer update.json.");

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 100 };
        var cancel = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, Width = 100 };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 12, 0, 0) };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);

        Controls.Add(grid);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) => Apply();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(false);
        PerformLayout();
    }

    private static ComboBox NewCombo() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380 };

    private static void Fill(ComboBox box, string current, IEnumerable<Choice> fixedChoices, List<DeviceInfo> devices)
    {
        foreach (var c in fixedChoices) box.Items.Add(c);
        foreach (var d in devices) box.Items.Add(new Choice(d.Id, d.Name));
        int idx = box.Items.Cast<Choice>().ToList().FindIndex(c => c.Id == current);
        if (idx < 0 && !string.IsNullOrEmpty(current))
        {
            box.Items.Add(new Choice(current, "(nicht verbunden) " + current));
            idx = box.Items.Count - 1;
        }
        box.SelectedIndex = Math.Max(0, idx);
    }

    private static void AddHeader(TableLayoutPanel grid, string text)
    {
        var l = new Label { Text = text, AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont ?? Control.DefaultFont, FontStyle.Bold), Margin = new Padding(0, 12, 0, 4) };
        grid.Controls.Add(l);
        grid.SetColumnSpan(l, 2);
    }

    private static void AddRow(TableLayoutPanel grid, string label, Control control)
    {
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 10, 0) });
        grid.Controls.Add(control);
    }

    private static void AddHint(TableLayoutPanel grid, string text)
    {
        grid.Controls.Add(new Label());
        grid.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(400, 0) });
    }

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        p.Controls.AddRange(controls);
        return p;
    }

    private Control KeyRow(Func<Keys> get, Action<Keys> set, bool single)
    {
        var text = new TextBox { ReadOnly = true, Width = 200, Text = Display(get()) };
        var change = new Button { Text = "Festlegen…", AutoSize = true };
        change.Click += (_, _) =>
        {
            using var dlg = new KeyCaptureDialog(single ? "Push-to-Talk-Taste" : "Hotkey festlegen", get(), single);
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                set(dlg.Result);
                text.Text = Display(dlg.Result);
            }
        };
        return Flow(text, change);
    }

    private static string Display(Keys k) => k == Keys.None ? "(keiner)" : KeyText.Format(k);

    private void Apply()
    {
        cfg.MicDeviceId = ((Choice)micBox.SelectedItem!).Id;
        cfg.CableDeviceId = ((Choice)cableBox.SelectedItem!).Id;
        cfg.MonitorDeviceId = ((Choice)monitorBox.SelectedItem!).Id;
        cfg.RecordDeviceId = ((Choice)recordBox.SelectedItem!).Id;
        cfg.NormalizeTargetDb = (int)targetDb.Value;
        cfg.PttDelayMs = (int)pttDelay.Value;
        cfg.MinimizeToTray = trayBox.Checked;
        cfg.StopHotkey = (int)stopKey;
        cfg.RecordHotkey = (int)recordKey;
        cfg.MuteHotkey = (int)muteKey;
        cfg.PauseHotkey = (int)pauseKey;
        cfg.FadeOutMs = (int)fadeMs.Value;
        cfg.PttKey = (int)pttKey;
        cfg.RecordFolder = folderBox.Text.Trim();
        cfg.UpdateSource = updateBox.Text.Trim();
        cfg.AutoUpdateCheck = autoUpdateBox.Checked;
    }
}
