using KlangBrett.Audio;

namespace KlangBrett.UI;

/// <summary>Wandelt Videos (mp4, mkv, …) und Audiodateien in MP3/M4A/WAV/FLAC/Opus um.</summary>
internal sealed class ConvertForm : Form
{
    private readonly Action<List<string>> onConverted;
    private readonly ListView files = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, AllowDrop = true
    };
    private readonly ComboBox formatBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
    private readonly TextBox folderBox = new() { Width = 330, PlaceholderText = "(gleicher Ordner wie die Quelldatei)" };
    private readonly CheckBox addCheck = new() { Text = "Fertige Dateien zu KlangBrett hinzufügen", Checked = true, AutoSize = true };
    private readonly Label ffmpegLabel = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly LinkLabel ffmpegLink = new() { Text = "ffmpeg herunterladen", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly ProgressBar progress = new() { Dock = DockStyle.Fill, Maximum = 1000, Height = 18 };
    private readonly Label status = new() { AutoSize = true, Text = "Dateien hinzufügen oder ins Fenster ziehen." };
    private readonly Button startButton = new() { Text = "Umwandeln", AutoSize = true };
    private readonly Button closeButton = new() { Text = "Schließen", AutoSize = true };
    private readonly Button addButton = new() { Text = "Dateien…", AutoSize = true };
    private readonly Button removeButton = new() { Text = "Entfernen", AutoSize = true };
    private CancellationTokenSource? cts;
    private bool busy;

    public ConvertForm(Action<List<string>> onConverted, IEnumerable<string>? initialFiles = null)
    {
        this.onConverted = onConverted;
        SuspendLayout();
        Text = "Konvertieren – Video zu Audio";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(680, 470);
        MinimumSize = new Size(560, 400);
        ShowInTaskbar = false;
        AllowDrop = true;

        files.Columns.Add("Datei", 430);
        files.Columns.Add("Status", 200);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(10) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 7; i++) grid.RowStyles.Add(new RowStyle(i == 1 ? SizeType.Percent : SizeType.AutoSize, 100));

        var hint = new Label
        {
            AutoSize = true, MaximumSize = new Size(640, 0),
            Text = "Holt die Tonspur aus Videos (mp4, mkv, webm, mov, avi …) oder wandelt Audiodateien in ein anderes Format um. " +
                   "Originaldateien bleiben unverändert, vorhandene Dateien werden nie überschrieben."
        };
        grid.Controls.Add(hint, 0, 0);
        grid.SetColumnSpan(hint, 2);

        grid.Controls.Add(files, 0, 1);
        var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        side.Controls.Add(addButton);
        side.Controls.Add(removeButton);
        grid.Controls.Add(side, 1, 1);

        var opts = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        opts.Controls.Add(new Label { Text = "Format:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        opts.Controls.Add(formatBox, 1, 0);
        opts.Controls.Add(new Label { Text = "Zielordner:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        opts.Controls.Add(folderBox, 1, 1);
        var folderBtns = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        var browse = new Button { Text = "…", Width = 32, Height = folderBox.Height + 2 };
        var reset = new Button { Text = "✖", Width = 32, Height = folderBox.Height + 2 };
        new ToolTip().SetToolTip(reset, "Gleicher Ordner wie die Quelldatei");
        folderBtns.Controls.Add(browse);
        folderBtns.Controls.Add(reset);
        opts.Controls.Add(folderBtns, 2, 1);
        opts.Controls.Add(addCheck, 1, 2);
        opts.SetColumnSpan(addCheck, 2);
        var ff = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        ff.Controls.Add(ffmpegLabel);
        ff.Controls.Add(ffmpegLink);
        opts.Controls.Add(ff, 1, 3);
        opts.SetColumnSpan(ff, 2);
        grid.Controls.Add(opts, 0, 2);
        grid.SetColumnSpan(opts, 2);

        grid.Controls.Add(progress, 0, 3);
        grid.SetColumnSpan(progress, 2);
        grid.Controls.Add(status, 0, 4);
        grid.SetColumnSpan(status, 2);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(closeButton);
        buttons.Controls.Add(startButton);
        grid.Controls.Add(buttons, 0, 5);
        grid.SetColumnSpan(buttons, 2);
        Controls.Add(grid);

        formatBox.Items.AddRange(Converter.Formats);
        formatBox.SelectedIndex = 0;
        CancelButton = closeButton;

        addButton.Click += (_, _) => BrowseFiles();
        removeButton.Click += (_, _) => { foreach (ListViewItem i in files.SelectedItems) files.Items.Remove(i); };
        files.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete && !busy) removeButton.PerformClick(); };
        browse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Zielordner wählen" };
            if (dlg.ShowDialog(this) == DialogResult.OK) folderBox.Text = dlg.SelectedPath;
        };
        reset.Click += (_, _) => folderBox.Text = "";
        startButton.Click += async (_, _) => { if (busy) cts?.Cancel(); else await StartAsync(); };
        closeButton.Click += (_, _) => Close();
        ffmpegLink.LinkClicked += async (_, _) => await DownloadFfmpegAsync();
        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;
        files.DragEnter += OnDragEnter;
        files.DragDrop += OnDragDrop;

        if (initialFiles != null) AddFiles(initialFiles);
        UpdateFfmpegState();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(false);
        PerformLayout();
    }

    private void UpdateFfmpegState()
    {
        var ff = Tools.FindFfmpeg();
        ffmpegLabel.Text = ff != null ? "ffmpeg gefunden – alle Formate und Videotypen möglich." : "Ohne ffmpeg: nur MP3/M4A/WAV, Videos nur mp4/mov/wmv/avi.";
        ffmpegLink.Visible = ff == null;
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (!busy && e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (!busy && e.Data?.GetData(DataFormats.FileDrop) is string[] dropped) AddFiles(dropped);
    }

    private void BrowseFiles()
    {
        using var dlg = new OpenFileDialog { Multiselect = true, Filter = Converter.InputFilter, Title = "Videos oder Audiodateien wählen" };
        if (dlg.ShowDialog(this) == DialogResult.OK) AddFiles(dlg.FileNames);
    }

    private void AddFiles(IEnumerable<string> paths)
    {
        var have = new HashSet<string>(files.Items.Cast<ListViewItem>().Select(i => (string)i.Tag!), StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        foreach (var p in paths)
        {
            IEnumerable<string> list;
            try
            {
                list = Directory.Exists(p)
                    ? Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Where(Converter.IsInput).OrderBy(f => f)
                    : new[] { p };
            }
            catch { continue; }
            foreach (var f in list)
            {
                if (!File.Exists(f) || !Converter.IsInput(f)) { skipped++; continue; }
                var full = Path.GetFullPath(f);
                if (!have.Add(full)) continue;
                var item = new ListViewItem(Path.GetFileName(full)) { Tag = full, ToolTipText = full };
                item.SubItems.Add("wartet");
                files.Items.Add(item);
            }
        }
        status.Text = $"{files.Items.Count} Datei(en) in der Liste." + (skipped > 0 ? $" {skipped} nicht unterstützte übersprungen." : "");
    }

    private void SetBusy(bool on)
    {
        busy = on;
        startButton.Text = on ? "Abbrechen" : "Umwandeln";
        foreach (var c in new Control[] { addButton, removeButton, formatBox, folderBox, addCheck, ffmpegLink, closeButton }) c.Enabled = !on;
        if (!on) progress.Value = 0;
    }

    private async Task StartAsync()
    {
        var items = files.Items.Cast<ListViewItem>().Where(i => i.SubItems[1].Text != "fertig").ToList();
        if (items.Count == 0)
        {
            if (files.Items.Count == 0) BrowseFiles();
            else status.Text = "Alles schon umgewandelt – neue Dateien hinzufügen.";
            return;
        }
        var fmt = (ConvertFormat)formatBox.SelectedItem!;
        string? folder = string.IsNullOrWhiteSpace(folderBox.Text) ? null : folderBox.Text.Trim();
        string? ffmpeg = Tools.FindFfmpeg();
        if (ffmpeg == null && fmt.NeedsFfmpeg)
        {
            if (!await DownloadFfmpegAsync()) return;
            ffmpeg = Tools.FindFfmpeg();
            if (ffmpeg == null) return;
        }

        SetBusy(true);
        cts = new CancellationTokenSource();
        var done = new List<string>();
        int failed = 0;
        string? lastError = null;
        try
        {
            for (int n = 0; n < items.Count; n++)
            {
                if (cts.IsCancellationRequested) break;
                var item = items[n];
                string input = (string)item.Tag!;
                string output = Converter.UniqueOutputPath(input, folder, fmt);
                item.SubItems[1].Text = "läuft …";
                item.EnsureVisible();
                status.Text = $"[{n + 1}/{items.Count}] {Path.GetFileName(input)} → {Path.GetFileName(output)}";
                int step = n;
                var prog = new Progress<double>(p =>
                {
                    if (IsDisposed) return;
                    progress.Value = (int)Math.Clamp((step + p) / items.Count * 1000, 0, 1000);
                    item.SubItems[1].Text = $"läuft … {p * 100:0} %";
                });
                try
                {
                    await Converter.ConvertAsync(input, output, fmt, ffmpeg, prog, cts.Token);
                    item.SubItems[1].Text = "fertig";
                    item.ToolTipText = output;
                    done.Add(output);
                    Log.Info($"Konvertiert: {input} → {output}");
                }
                catch (OperationCanceledException)
                {
                    item.SubItems[1].Text = "abgebrochen";
                    break;
                }
                catch (ConvertException ex)
                {
                    failed++;
                    lastError = Log.Error(ex.Code, Path.GetFileName(input) + ": " + ex.Message, ex.InnerException ?? ex);
                    item.SubItems[1].Text = $"Fehler [{ex.Code}]";
                    item.ToolTipText = ex.Message;
                }
                catch (Exception ex)
                {
                    failed++;
                    lastError = Log.Error("KB-650", Path.GetFileName(input) + ": " + ex.Message, ex);
                    item.SubItems[1].Text = "Fehler [KB-650]";
                    item.ToolTipText = ex.Message;
                }
            }
        }
        finally
        {
            cts.Dispose();
            cts = null;
            if (!IsDisposed) SetBusy(false);
        }

        if (IsDisposed) return;
        status.Text = $"{done.Count} umgewandelt" + (failed > 0 ? $", {failed} fehlgeschlagen – {lastError}" : ".");
        if (done.Count > 0 && addCheck.Checked) onConverted(done);
        if (done.Count > 0 && !addCheck.Checked && folder == null)
            status.Text += " Die Dateien liegen neben den Originalen.";
    }

    private async Task<bool> DownloadFfmpegAsync()
    {
        if (Tools.FindFfmpeg() != null) { UpdateFfmpegState(); return true; }
        if (MessageBox.Show(this,
                "Für dieses Format/Video wird das kostenlose Open-Source-Tool „ffmpeg“ benötigt.\n\n" +
                "Download ca. 150 MB (von github.com/BtbN/FFmpeg-Builds), gespeichert wird nur ffmpeg.exe in\n" + Tools.Dir +
                "\n\nffmpeg verbessert auch den Link-Import. Jetzt herunterladen?",
                "ffmpeg herunterladen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;

        SetBusy(true);
        cts = new CancellationTokenSource();
        try
        {
            status.Text = "Lade ffmpeg … (Abbrechen möglich)";
            var prog = new Progress<double>(p =>
            {
                if (IsDisposed) return;
                progress.Value = (int)(p * 1000);
                status.Text = p < 0.99 ? $"Lade ffmpeg … {p * 100:0} %" : "Entpacke ffmpeg …";
            });
            await Tools.DownloadFfmpegAsync(prog, cts.Token);
            status.Text = "ffmpeg installiert.";
            return true;
        }
        catch (OperationCanceledException)
        {
            status.Text = "ffmpeg-Download abgebrochen.";
            return false;
        }
        catch (Exception ex)
        {
            status.Text = Log.Error("KB-652", "ffmpeg-Download fehlgeschlagen: " + ex.Message, ex);
            return false;
        }
        finally
        {
            cts.Dispose();
            cts = null;
            if (!IsDisposed)
            {
                SetBusy(false);
                UpdateFfmpegState();
            }
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy)
        {
            if (MessageBox.Show(this, "Vorgang abbrechen und schließen?", "Konvertieren", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            cts?.Cancel();
        }
        base.OnFormClosing(e);
    }
}
