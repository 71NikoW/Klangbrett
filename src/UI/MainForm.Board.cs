using System.Drawing.Drawing2D;
using KlangBrett.Audio;

namespace KlangBrett.UI;

/// <summary>Kategorien, Kachelansicht und Mikro-Stumm-Hotkey.</summary>
internal sealed partial class MainForm
{
    private const int HotkeyMute = 3, HotkeyPause = 4;
    private const string AllCategory = "\u0001alle", NoCategory = "\u0001ohne";
    private const string DragFormat = "KlangBrett.Sounds";

    private sealed record CatEntry(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly ListBox categoryBox = new() { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None, AllowDrop = true };
    private readonly HashSet<SoundItem> missingFiles = new();
    private readonly Font tileFont = new("Segoe UI", 9.5f, FontStyle.Bold);
    private readonly Font tileSmallFont = new("Segoe UI", 8f);
    private ToolStripButton viewButton = null!;
    private string currentCategory = AllCategory;
    private bool suppressCategoryEvent;
    private List<SoundItem>? draggedItems;
    private DateTime lastTilePlay, lastDragEnd;
    private int lastActiveCount;

    // ================= Kategorien =================

    private string? CategoryForNewSounds =>
        currentCategory is AllCategory or NoCategory ? null : currentCategory;

    private bool InCurrentCategory(SoundItem s) => currentCategory switch
    {
        AllCategory => true,
        NoCategory => string.IsNullOrEmpty(s.Category) || !cfg.Categories.Contains(s.Category),
        _ => s.Category == currentCategory
    };

    private Control BuildCategoryPanel()
    {
        var panel = new Panel { Dock = DockStyle.Left, Width = 190, Padding = new Padding(6, 6, 4, 6), BackColor = SystemColors.Window };
        var header = new Label { Text = "Kategorien", Dock = DockStyle.Top, Height = 24, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, Padding = new Padding(0, 4, 0, 0) };
        Button Btn(string text, string tip, Action a)
        {
            var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 4, 4) };
            new ToolTip().SetToolTip(b, tip);
            b.Click += (_, _) => a();
            buttons.Controls.Add(b);
            return b;
        }
        Btn("+ Neu", "Neue Kategorie anlegen", () => AddCategory(select: true));
        Btn("✎", "Kategorie umbenennen", RenameCategory);
        Btn("✖", "Kategorie löschen (Sounds bleiben erhalten)", DeleteCategory);
        Btn("↑", "Kategorie nach oben", () => MoveCategory(-1));
        Btn("↓", "Kategorie nach unten", () => MoveCategory(1));

        categoryBox.ItemHeight = Math.Max(categoryBox.ItemHeight, 20);
        categoryBox.SelectedIndexChanged += (_, _) =>
        {
            if (suppressCategoryEvent || categoryBox.SelectedItem is not CatEntry c) return;
            currentCategory = c.Key;
            cfg.SelectedCategory = c.Key;
            RefreshList();
            QueueSave();
        };
        categoryBox.DoubleClick += (_, _) => RenameCategory();
        categoryBox.DragOver += (_, e) =>
        {
            e.Effect = DragDropEffects.None;
            if (draggedItems == null || e.Data?.GetDataPresent(DragFormat) != true) return;
            int idx = categoryBox.IndexFromPoint(categoryBox.PointToClient(new Point(e.X, e.Y)));
            if (idx >= 0 && categoryBox.Items[idx] is CatEntry c && c.Key != AllCategory)
            {
                e.Effect = DragDropEffects.Move;
            }
        };
        categoryBox.DragDrop += (_, e) =>
        {
            if (draggedItems == null) return;
            int idx = categoryBox.IndexFromPoint(categoryBox.PointToClient(new Point(e.X, e.Y)));
            if (idx < 0 || categoryBox.Items[idx] is not CatEntry c || c.Key == AllCategory) return;
            MoveToCategory(draggedItems, c.Key == NoCategory ? null : c.Key);
        };

        var ctx = new ContextMenuStrip();
        ctx.Items.Add("Neue Kategorie…", null, (_, _) => AddCategory(select: true));
        ctx.Items.Add("Umbenennen…", null, (_, _) => RenameCategory());
        ctx.Items.Add("Löschen", null, (_, _) => DeleteCategory());
        categoryBox.ContextMenuStrip = ctx;
        categoryBox.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            int idx = categoryBox.IndexFromPoint(e.Location);
            if (idx >= 0) categoryBox.SelectedIndex = idx;
        };

        panel.Controls.Add(categoryBox);
        panel.Controls.Add(buttons);
        panel.Controls.Add(header);
        return panel;
    }

    private void RefreshCategories()
    {
        suppressCategoryEvent = true;
        try
        {
            if (currentCategory != AllCategory && currentCategory != NoCategory && !cfg.Categories.Contains(currentCategory))
                currentCategory = AllCategory;
            if (currentCategory == NoCategory && cfg.Categories.Count == 0) currentCategory = AllCategory;

            categoryBox.BeginUpdate();
            categoryBox.Items.Clear();
            categoryBox.Items.Add(new CatEntry(AllCategory, $"Alle Sounds ({cfg.Sounds.Count})"));
            foreach (var c in cfg.Categories)
                categoryBox.Items.Add(new CatEntry(c, $"{c} ({cfg.Sounds.Count(s => s.Category == c)})"));
            if (cfg.Categories.Count > 0)
            {
                int none = cfg.Sounds.Count(s => string.IsNullOrEmpty(s.Category) || !cfg.Categories.Contains(s.Category));
                categoryBox.Items.Add(new CatEntry(NoCategory, $"Ohne Kategorie ({none})"));
            }
            int sel = categoryBox.Items.Cast<CatEntry>().ToList().FindIndex(c => c.Key == currentCategory);
            categoryBox.SelectedIndex = Math.Max(0, sel);
            categoryBox.EndUpdate();
        }
        finally
        {
            suppressCategoryEvent = false;
        }
    }

    private string? AddCategory(bool select)
    {
        string? name = InputBox.Show(this, "Neue Kategorie", "Name der Kategorie (z. B. Memes, Musik, Reaktionen):", "", "Anlegen")?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        if (name.StartsWith('\u0001')) return null;
        if (!cfg.Categories.Contains(name)) cfg.Categories.Add(name);
        if (select) currentCategory = name;
        RefreshList();
        QueueSave();
        return name;
    }

    private void RenameCategory()
    {
        if (currentCategory is AllCategory or NoCategory) { SetStatus("Bitte links eine eigene Kategorie auswählen."); return; }
        string old = currentCategory;
        string? name = InputBox.Show(this, "Kategorie umbenennen", "Neuer Name:", old, "Umbenennen")?.Trim();
        if (string.IsNullOrEmpty(name) || name == old || name.StartsWith('\u0001')) return;
        if (cfg.Categories.Contains(name)) { SetStatus("Diese Kategorie gibt es schon.", true); return; }
        cfg.Categories[cfg.Categories.IndexOf(old)] = name;
        foreach (var s in cfg.Sounds.Where(s => s.Category == old)) s.Category = name;
        currentCategory = name;
        RefreshList();
        QueueSave();
    }

    private void DeleteCategory()
    {
        if (currentCategory is AllCategory or NoCategory) { SetStatus("Bitte links eine eigene Kategorie auswählen."); return; }
        string cat = currentCategory;
        int n = cfg.Sounds.Count(s => s.Category == cat);
        if (MessageBox.Show(this, $"Kategorie „{cat}“ löschen?\n{n} Sound(s) bleiben erhalten (dann ohne Kategorie).",
                "Kategorie löschen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        cfg.Categories.Remove(cat);
        foreach (var s in cfg.Sounds.Where(s => s.Category == cat)) s.Category = null;
        currentCategory = AllCategory;
        RefreshList();
        QueueSave();
    }

    private void MoveCategory(int dir)
    {
        int i = cfg.Categories.IndexOf(currentCategory), j = i + dir;
        if (i < 0 || j < 0 || j >= cfg.Categories.Count) return;
        (cfg.Categories[i], cfg.Categories[j]) = (cfg.Categories[j], cfg.Categories[i]);
        RefreshList();
        QueueSave();
    }

    private void MoveToCategory(IEnumerable<SoundItem> items, string? cat)
    {
        int n = 0;
        foreach (var s in items) { s.Category = cat; n++; }
        RefreshList();
        QueueSave();
        SetStatus($"{n} Sound(s) → {cat ?? "Ohne Kategorie"}");
    }

    private ToolStripMenuItem BuildMoveMenu()
    {
        var menu = new ToolStripMenuItem("📁 In Kategorie verschieben");
        menu.DropDownItems.Add("…"); // Platzhalter, damit das Untermenü aufklappt
        menu.DropDownOpening += (_, _) =>
        {
            menu.DropDownItems.Clear();
            var sel = Selected().ToList();
            foreach (var c in cfg.Categories)
            {
                string cat = c;
                menu.DropDownItems.Add(new ToolStripMenuItem(cat, null, (_, _) => MoveToCategory(sel, cat))
                {
                    Checked = sel.Count > 0 && sel.All(s => s.Category == cat)
                });
            }
            if (cfg.Categories.Count > 0)
            {
                menu.DropDownItems.Add(new ToolStripSeparator());
                menu.DropDownItems.Add("Ohne Kategorie", null, (_, _) => MoveToCategory(sel, null));
            }
            menu.DropDownItems.Add("Neue Kategorie…", null, (_, _) =>
            {
                var name = AddCategory(select: false);
                if (name != null) MoveToCategory(sel, name);
            });
        };
        return menu;
    }

    // ================= Kachelansicht =================

    private void SetupTiles()
    {
        list.DrawItem += DrawTile;
        list.DrawColumnHeader += (_, e) => e.DrawDefault = true;
        list.DrawSubItem += (_, e) => e.DrawDefault = true;
        list.MouseClick += (_, e) =>
        {
            if (list.View != View.Tile || e.Button != MouseButtons.Left || ModifierKeys != Keys.None) return;
            if ((DateTime.Now - lastDragEnd).TotalMilliseconds < 300) return;
            if (list.GetItemAt(e.X, e.Y)?.Tag is SoundItem s)
            {
                lastTilePlay = DateTime.Now;
                PlaySound(s);
            }
        };
        list.ItemDrag += (_, _) =>
        {
            var items = Selected().ToList();
            if (items.Count == 0) return;
            draggedItems = items;
            try { list.DoDragDrop(new DataObject(DragFormat, "sounds"), DragDropEffects.Move); }
            finally
            {
                draggedItems = null;
                lastDragEnd = DateTime.Now;
            }
        };
    }

    private void ApplyView()
    {
        bool tiles = cfg.TileView;
        list.BeginUpdate();
        list.OwnerDraw = tiles;
        list.View = tiles ? View.Tile : View.Details;
        if (tiles) list.TileSize = new Size(LogicalToDeviceUnits(176), LogicalToDeviceUnits(64));
        list.EndUpdate();
        viewButton.Text = tiles ? "☰ Liste" : "▦ Kacheln";
        list.Invalidate();
    }

    private void StartRename()
    {
        if (list.SelectedItems.Count == 0) return;
        list.LabelEdit = true;
        list.SelectedItems[0].BeginEdit();
    }

    private void ToggleView()
    {
        cfg.TileView = !cfg.TileView;
        ApplyView();
        QueueSave();
    }

    private void DrawTile(object? sender, DrawListViewItemEventArgs e)
    {
        if (list.View != View.Tile || e.Item.Tag is not SoundItem s)
        {
            e.DrawDefault = true;
            return;
        }
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int d3 = LogicalToDeviceUnits(3), pad = LogicalToDeviceUnits(8);
        var r = Rectangle.Inflate(e.Bounds, -d3, -d3);
        if (r.Width <= 0 || r.Height <= 0) return;

        Playback? pb = null;
        foreach (var p in engine.Active) if (p.Item == s) pb = p;

        Color baseColor = s.Color != 0 ? Color.FromArgb(255, Color.FromArgb(s.Color)) : Color.FromArgb(58, 72, 92);
        if (missingFiles.Contains(s)) baseColor = Color.FromArgb(150, 150, 150);
        if (pb != null) baseColor = Blend(baseColor, Color.White, 0.25f);

        using (var path = RoundRect(r, LogicalToDeviceUnits(8)))
        {
            using (var b = new SolidBrush(baseColor)) g.FillPath(b, path);
            if (e.Item.Selected)
                using (var pen = new Pen(Color.FromArgb(255, 196, 0), LogicalToDeviceUnits(3)))
                    g.DrawPath(pen, path);
        }

        Color fg = (baseColor.R * 0.299 + baseColor.G * 0.587 + baseColor.B * 0.114) > 160 ? Color.Black : Color.White;
        string hk = KeyText.Format((Keys)s.Hotkey);
        int hkH = hk.Length > 0 ? tileSmallFont.Height : 0;
        var area = new Rectangle(r.X + pad, r.Y + d3, r.Width - 2 * pad, r.Height - 2 * d3 - hkH);
        const TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter
                                      | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
        var size = TextRenderer.MeasureText(g, s.Name, tileFont, new Size(area.Width, 0), flags);
        int h = Math.Min(size.Height, area.Height);
        var textRect = new Rectangle(area.X, area.Y + (area.Height - h) / 2, area.Width, h);
        TextRenderer.DrawText(g, s.Name, tileFont, textRect, fg, flags);
        if (s.Loop)
            TextRenderer.DrawText(g, "↻", tileSmallFont, new Point(r.Right - pad - LogicalToDeviceUnits(6), r.Y + d3), fg, TextFormatFlags.NoPrefix);
        if (hk.Length > 0)
            TextRenderer.DrawText(g, hk, tileSmallFont, new Rectangle(r.X + pad, r.Bottom - hkH - d3, r.Width - 2 * pad, hkH),
                Blend(fg, baseColor, 0.3f), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        if (pb != null && pb.Duration.TotalMilliseconds > 0)
        {
            double frac = Math.Clamp(pb.Position.TotalMilliseconds / pb.Duration.TotalMilliseconds, 0, 1);
            int barH = LogicalToDeviceUnits(4);
            using var bar = new SolidBrush(Color.FromArgb(220, fg));
            g.FillRectangle(bar, r.X + pad, r.Bottom - barH - 1, (int)((r.Width - 2 * pad) * frac), barH);
        }
    }

    private static Color Blend(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private void PickColor()
    {
        var sel = Selected().ToList();
        if (sel.Count == 0) { SetStatus("Bitte zuerst einen Sound auswählen."); return; }
        using var dlg = new ColorDialog
        {
            FullOpen = true,
            Color = sel[0].Color != 0 ? Color.FromArgb(sel[0].Color) : Color.FromArgb(58, 72, 92),
            // Vorschläge: BGR-codiert
            CustomColors = new[] { 0x3C4CE7, 0x2283E6, 0x0FC4F1, 0x71CC2E, 0x9CBC1A, 0xDB9834, 0xB6599B, 0x5E4934, 0x8D8C7F, 0x7E00C0 }
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        foreach (var s in sel) s.Color = dlg.Color.ToArgb();
        list.Invalidate();
        QueueSave();
    }

    // ================= Pause =================

    private async void TogglePause()
    {
        if (engine.Active.Count == 0) { engine.Paused = false; return; }
        if (!engine.Paused)
        {
            engine.Paused = true;
            SetStatus("⏸ Pausiert");
            return;
        }
        // Fortsetzen: ggf. erst Push-to-Talk drücken, dann kurz warten
        var ptt = (Keys)cfg.PttKey;
        if (ptt != Keys.None && engine.CableActive && !pttDown)
        {
            Native.SendKey(ptt, true);
            pttDown = true;
            lastActive = DateTime.Now;
            if (cfg.PttDelayMs > 0) await Task.Delay(cfg.PttDelayMs);
        }
        engine.Paused = false;
        lastActive = DateTime.Now;
        SetStatus("▶ Weiter");
    }

    // ================= Updates =================

    private bool updateRunning;

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (updateRunning) return;
        if (string.IsNullOrWhiteSpace(cfg.UpdateSource))
        {
            if (manual) MessageBox.Show(this, "Keine Update-Quelle eingestellt (Einstellungen → Sonstiges).", "Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        updateRunning = true;
        try
        {
            if (manual) SetStatus("Suche nach Updates …");
            UpdateInfo? info;
            try { info = await Updater.CheckAsync(cfg.UpdateSource); }
            catch (Exception ex)
            {
                string msg = Log.Error("KB-800", $"Update-Prüfung fehlgeschlagen ({cfg.UpdateSource}): {ex.Message}", ex);
                if (manual) SetStatus(msg, true);
                return;
            }

            var current = Updater.CurrentVersion;
            if (info == null || info.Version <= current)
            {
                if (manual)
                {
                    SetStatus($"KlangBrett ist aktuell (Version {current}).");
                    MessageBox.Show(this, $"Du hast die neueste Version ({current}).", "Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }
            if (!manual && cfg.SkippedVersion == info.Version.ToString()) return;

            string notes = info.Notes.Length > 800 ? info.Notes[..800] + " …" : info.Notes;
            var answer = MessageBox.Show(this,
                $"Neue Version {info.Version} verfügbar (installiert: {current}).\n\n{notes}\n\n" +
                "Ja = jetzt aktualisieren (KlangBrett startet neu)\nNein = diese Version überspringen\nAbbrechen = später erinnern",
                "Update verfügbar", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
            if (answer == DialogResult.No) { cfg.SkippedVersion = info.Version.ToString(); QueueSave(); return; }
            if (answer != DialogResult.Yes) return;

            string file;
            try
            {
                var prog = new Progress<double>(p => SetStatus($"Update wird geladen … {p:P0}"));
                file = await Updater.DownloadAsync(info, prog, CancellationToken.None);
            }
            catch (Exception ex)
            {
                SetStatus(Log.Error("KB-801", "Update-Download fehlgeschlagen: " + ex.Message, ex), true);
                return;
            }

            try
            {
                engine.StopAll();
                ReleasePtt();
                if (recorder.IsRecording) recorder.Stop();
                cfg.Save();
                Updater.Install(file);
            }
            catch (Exception ex)
            {
                string msg = Log.Error("KB-802", "Update konnte nicht installiert werden: " + ex.Message, ex);
                SetStatus(msg, true);
                if (MessageBox.Show(this, msg + "\n\n" + Log.Hint("KB-802") + "\n\nRelease-Seite zum manuellen Download öffnen?",
                        "Update", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    OpenUrl(info.PageUrl);
                return;
            }
            ExitApp();
        }
        finally
        {
            updateRunning = false;
        }
    }

    // ================= Fehler =================

    private void CopyReport()
    {
        try
        {
            Clipboard.SetText(Log.BuildReport());
            SetStatus("Fehlerbericht kopiert – jetzt im Chat mit Strg+V einfügen.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Zwischenablage nicht verfügbar: " + ex.Message + "\nProtokoll liegt unter:\n" + Log.FilePath, "Fehlerbericht");
        }
    }

    private void ShowLastError()
    {
        if (Log.LastError is not { } e)
        {
            MessageBox.Show(this, "Seit dem Start ist kein Fehler aufgetreten.", "Fehler", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        string text = $"Fehlercode: {e.Code}  ({e.Time:HH:mm:ss})\n{Log.Describe(e.Code)}\n\n{e.Message}\n\nLösungsvorschlag:\n{Log.Hint(e.Code)}\n\n" +
                      "„Ja“ = Fehlerbericht in die Zwischenablage kopieren (zum Einfügen in den Chat).";
        if (MessageBox.Show(this, text, "Fehler " + e.Code, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            CopyReport();
    }

    private void ShowCodeList()
    {
        using var f = new Form
        {
            Text = "Fehlercodes", StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(720, 480),
            ShowInTaskbar = false, MinimizeBox = false, AutoScaleDimensions = new SizeF(96F, 96F), AutoScaleMode = AutoScaleMode.Dpi
        };
        var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
        lv.Columns.Add("Code", 70);
        lv.Columns.Add("Bedeutung", 260);
        lv.Columns.Add("Lösung", 380);
        foreach (var (code, info) in Log.Codes) lv.Items.Add(new ListViewItem(new[] { code, info.Title, info.Hint }));
        f.Controls.Add(lv);
        f.ShowDialog(this);
    }

    // ================= Mikro stumm =================

    private void ToggleMicMute()
    {
        micCheck.Checked = !micCheck.Checked; // aktualisiert Engine, Anzeige und Einstellungen
        engine.PlayCue(micCheck.Checked);
        SetStatus(micCheck.Checked ? "🎙 Mikrofon an" : "🔇 Mikrofon stumm – Sounds laufen weiter");
    }
}
