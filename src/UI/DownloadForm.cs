using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KlangBrett.UI;

/// <summary>Importiert Audio von YouTube & Co. über yt-dlp (beste verfügbare Tonspur, ohne Umwandlung).</summary>
internal sealed class DownloadForm : Form
{
    private static readonly string ToolsDir = Path.Combine(AppConfig.ConfigDir, "tools");
    private static readonly string YtDlpPath = Path.Combine(ToolsDir, "yt-dlp.exe");
    private const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";

    private readonly AppConfig cfg;
    private readonly Action<string, string?, bool> onDownloaded;
    private readonly TextBox urlBox = new() { Dock = DockStyle.Fill, PlaceholderText = "https://www.youtube.com/watch?v=…" };
    private readonly CheckBox editorCheck = new() { Text = "Danach im Editor öffnen (zum Zuschneiden)", Checked = true, AutoSize = true };
    private readonly ProgressBar progress = new() { Dock = DockStyle.Fill, Maximum = 1000, Height = 18 };
    private readonly TextBox log = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font(FontFamily.GenericMonospace, 8.5f) };
    private readonly Button startButton = new() { Text = "Herunterladen", AutoSize = true };
    private readonly Button closeButton = new() { Text = "Schließen", AutoSize = true };
    private readonly LinkLabel updateLink = new() { Text = "yt-dlp aktualisieren", AutoSize = true };
    private Process? process;
    private CancellationTokenSource? cts;

    public DownloadForm(AppConfig cfg, Action<string, string?, bool> onDownloaded)
    {
        this.cfg = cfg;
        this.onDownloaded = onDownloaded;
        SuspendLayout();
        Text = "Sound aus Link importieren";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 360);
        MinimumSize = new Size(480, 300);
        ShowInTaskbar = false;

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(10) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var hint = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            Text = "Link einfügen: YouTube-Video oder -Playlist, Spotify-Song, -Playlist oder -Album (und viele andere Seiten). " +
                   "Playlists/Alben werden als eigene Kategorie angelegt. Spotify ist kopiergeschützt – Titel und Interpret " +
                   "werden ausgelesen und die Songs auf YouTube gesucht. Es wird die beste Tonspur ohne Umwandlung gespeichert."
        };
        grid.Controls.Add(hint, 0, 0);
        grid.SetColumnSpan(hint, 2);
        grid.Controls.Add(urlBox, 0, 1);
        grid.Controls.Add(startButton, 1, 1);
        grid.Controls.Add(editorCheck, 0, 2);
        grid.Controls.Add(updateLink, 1, 2);
        grid.Controls.Add(progress, 0, 3);
        grid.SetColumnSpan(progress, 2);
        grid.Controls.Add(log, 0, 4);
        grid.SetColumnSpan(log, 2);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(closeButton);
        grid.Controls.Add(buttons, 0, 5);
        grid.SetColumnSpan(buttons, 2);
        Controls.Add(grid);

        AcceptButton = startButton;
        startButton.Click += async (_, _) => await StartAsync();
        closeButton.Click += (_, _) => Close();
        updateLink.LinkClicked += async (_, _) => await UpdateAsync();

        try
        {
            if (Clipboard.ContainsText())
            {
                var t = Clipboard.GetText().Trim();
                if (Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http")) urlBox.Text = t;
            }
        }
        catch { /* Zwischenablage gesperrt */ }

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(false);
        PerformLayout();
    }

    private void Out(string line)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) { BeginInvoke(() => Out(line)); return; }
            log.AppendText(line + Environment.NewLine);
        }
        catch { /* Fenster wurde geschlossen */ }
    }

    private void SetBusy(bool busy)
    {
        startButton.Text = busy ? "Abbrechen" : "Herunterladen";
        editorCheck.Enabled = !busy;
        urlBox.Enabled = !busy;
        updateLink.Enabled = !busy;
        if (!busy) progress.Value = 0;
    }

    // ---------- yt-dlp besorgen ----------

    private async Task<bool> EnsureYtDlpAsync()
    {
        if (File.Exists(YtDlpPath)) return true;
        if (MessageBox.Show(this,
                "Für den Import wird das kostenlose Open-Source-Tool „yt-dlp“ benötigt (ca. 18 MB, von github.com/yt-dlp).\n\nJetzt herunterladen?",
                "yt-dlp herunterladen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        Directory.CreateDirectory(ToolsDir);
        string tmp = YtDlpPath + ".part";
        try
        {
            Out("Lade yt-dlp …");
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("KlangBrett/1.0");
            using var resp = await http.GetAsync(YtDlpUrl, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? 0;
            await using (var src = await resp.Content.ReadAsStreamAsync())
            await using (var dst = File.Create(tmp))
            {
                var buf = new byte[81920];
                long done = 0;
                int r;
                while ((r = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, r));
                    done += r;
                    if (total > 0) progress.Value = (int)Math.Min(1000, done * 1000 / total);
                }
            }
            File.Move(tmp, YtDlpPath, true);
            Out("yt-dlp installiert.");
            return true;
        }
        catch (Exception ex)
        {
            try { File.Delete(tmp); } catch { /* egal */ }
            Out("Fehler beim Laden von yt-dlp: " + ex.Message);
            return false;
        }
        finally
        {
            progress.Value = 0;
        }
    }

    private static string? FindFfmpeg()
    {
        string local = Path.Combine(ToolsDir, "ffmpeg.exe");
        if (File.Exists(local)) return local;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                var p = Path.Combine(dir.Trim('"'), "ffmpeg.exe");
                if (File.Exists(p)) return p;
            }
            catch { /* ungültiger Pfad */ }
        }
        return null;
    }

    // ---------- Download ----------

    private enum LinkKind { Single, SpotifyTrack, SpotifyCollection, YouTubePlaylist }

    private bool busy;
    private string? lastYtError;

    private async Task StartAsync()
    {
        if (busy)
        {
            cts?.Cancel();
            try { process?.Kill(true); } catch { /* schon beendet */ }
            return;
        }

        string url = urlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.Scheme.StartsWith("http"))
        {
            MessageBox.Show(this, "Bitte einen gültigen Link (https://…) eingeben.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        LinkKind kind;
        bool isSpotify = uri.Host.Contains("spotify.", StringComparison.OrdinalIgnoreCase);
        bool isYouTube = uri.Host.Contains("youtube.", StringComparison.OrdinalIgnoreCase) || uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);
        if (isSpotify)
        {
            if (uri.AbsolutePath.Contains("/track/")) kind = LinkKind.SpotifyTrack;
            else if (uri.AbsolutePath.Contains("/playlist/") || uri.AbsolutePath.Contains("/album/")) kind = LinkKind.SpotifyCollection;
            else
            {
                Out(KlangBrett.Log.Error("KB-611", "Dieser Spotify-Link wird nicht unterstützt (nur Song, Playlist oder Album): " + url));
                return;
            }
        }
        else if (isYouTube)
        {
            var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
            string? list = q["list"];
            bool hasVideo = q["v"] != null || uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);
            kind = LinkKind.Single;
            if (!string.IsNullOrEmpty(list) && !list.StartsWith("RD")) // RD… = automatischer Mix, keine echte Playlist
            {
                if (!hasVideo) kind = LinkKind.YouTubePlaylist;
                else
                {
                    var answer = MessageBox.Show(this, "Der Link gehört zu einer Playlist.\n\nJa = ganze Playlist als Kategorie importieren\nNein = nur dieses Video",
                        Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (answer == DialogResult.Cancel) return;
                    if (answer == DialogResult.Yes) kind = LinkKind.YouTubePlaylist;
                }
            }
        }
        else kind = LinkKind.Single;

        busy = true;
        cts = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            if (!await EnsureYtDlpAsync()) return;
            string root = cfg.GetDownloadFolder();
            Directory.CreateDirectory(root);

            switch (kind)
            {
                case LinkKind.SpotifyTrack:
                {
                    Out("Lese Titel und Interpret aus dem Spotify-Link …");
                    string? term = await SpotifyLookup.GetSearchTermAsync(url);
                    if (term == null) KlangBrett.Log.Error("KB-610", "Spotify-Titel nicht lesbar: " + url);
                    term = InputBox.Show(this, "Auf YouTube suchen",
                        term == null
                            ? "[KB-610] Titel konnte nicht automatisch gelesen werden. Bitte Interpret und Titel eingeben:"
                            : "Gefunden – bei Bedarf anpassen, dann wird auf YouTube gesucht:",
                        term ?? "");
                    if (string.IsNullOrWhiteSpace(term)) { Out("Abgebrochen."); return; }
                    Out("Suche auf YouTube: " + term.Trim());
                    await DownloadSingleAsync("ytsearch1:" + term.Trim() + " audio", root, null, editorCheck.Checked, 0, 1, false);
                    break;
                }
                case LinkKind.SpotifyCollection:
                    await ImportSpotifyCollectionAsync(url, root);
                    break;
                case LinkKind.YouTubePlaylist:
                    await ImportYouTubePlaylistAsync(url, root);
                    break;
                default:
                    Out("Starte Download: " + url);
                    await DownloadSingleAsync(url, root, null, editorCheck.Checked, 0, 1, false);
                    break;
            }
        }
        catch (Exception ex)
        {
            Out(KlangBrett.Log.Error("KB-601", "Download fehlgeschlagen: " + ex.Message, ex));
        }
        finally
        {
            busy = false;
            process = null;
            SetBusy(false);
        }
    }

    /// <summary>Einzelner Download. step/steps = Position in einer Playlist (für den Fortschritt).</summary>
    private async Task<bool> DownloadSingleAsync(string target, string folder, string? category, bool openEditor, int step, int steps, bool useArchive)
    {
        var files = new List<string>();
        bool skipped = false;
        var started = DateTime.Now;
        var args = new List<string> { "--no-playlist", "-o", "%(title).120B.%(ext)s" };
        if (useArchive) { args.Add("--download-archive"); args.Add(Path.Combine(folder, ".klangbrett-archiv.txt")); }

        int code = await RunYtDlpAsync(args, target, folder,
            onFile: f => files.Add(f),
            onProgress: pct => SetProgress((step + pct / 100.0) / steps),
            onLine: l => { if (l.Contains("already been recorded in the archive")) skipped = true; });

        if (cts?.IsCancellationRequested == true) { Out("Abgebrochen."); return false; }
        if (skipped && files.Count == 0) { Out("Schon vorhanden – übersprungen."); return true; }
        if (code != 0)
        {
            Out(KlangBrett.Log.Error("KB-601", $"yt-dlp Fehler {code} bei „{target}“: {lastYtError ?? "unbekannt"}"));
            return false;
        }

        string? path = files.LastOrDefault(File.Exists);
        if (path == null)
        {
            path = new DirectoryInfo(folder).EnumerateFiles()
                .Where(f => f.LastWriteTime >= started.AddSeconds(-5) && !f.Name.EndsWith(".part") && !f.Name.StartsWith("."))
                .OrderByDescending(f => f.LastWriteTime).FirstOrDefault()?.FullName;
        }
        if (path == null) { Out(KlangBrett.Log.Error("KB-602", "Heruntergeladene Datei nicht gefunden: " + target)); return false; }
        if (!Audio.Decoders.IsSupported(path))
        {
            Out(KlangBrett.Log.Error("KB-603", "Format „" + Path.GetExtension(path) + "“ nicht unterstützt. ffmpeg.exe in " + ToolsDir + " legen."));
            return false;
        }

        Out("✔ " + Path.GetFileName(path));
        onDownloaded(path, category, openEditor);
        if (openEditor && steps == 1) Close();
        return true;
    }

    private async Task ImportSpotifyCollectionAsync(string url, string root)
    {
        Out("Lese Spotify-Playlist/Album …");
        var col = await SpotifyLookup.GetCollectionAsync(url);
        if (col == null || col.Tracks.Count == 0)
        {
            Out(KlangBrett.Log.Error("KB-611", "Spotify-Playlist/Album konnte nicht gelesen werden: " + url));
            return;
        }
        KlangBrett.Log.Info($"Spotify „{col.Name}“: {col.Tracks.Count} Songs gelesen");
        int n = col.Tracks.Count;
        if (MessageBox.Show(this,
                $"„{col.Name}“: {n} Songs gefunden.\n\nAlle auf YouTube suchen und in die Kategorie „{col.Name}“ laden?\n(Dauer ca. {Math.Max(1, n * 8 / 60)} Min. – Abbrechen jederzeit möglich)",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            Out("Abgebrochen.");
            return;
        }

        string folder = Path.Combine(root, SafeFolderName(col.Name));
        Directory.CreateDirectory(folder);
        int ok = 0;
        var failed = new List<string>();
        for (int i = 0; i < n; i++)
        {
            if (cts?.IsCancellationRequested == true) break;
            string term = col.Tracks[i];
            Out($"[{i + 1}/{n}] {term}");
            if (await DownloadSingleAsync("ytsearch1:" + term + " audio", folder, col.Name, false, i, n, true)) ok++;
            else if (cts?.IsCancellationRequested != true)
            {
                failed.Add(term);
                KlangBrett.Log.Error("KB-612", "Nicht geladen: " + term);
            }
        }
        SetProgress(1);
        Out($"Fertig: {ok} von {n} Songs in Kategorie „{col.Name}“." + (failed.Count > 0 ? $" {failed.Count} fehlgeschlagen [KB-612]: " + string.Join("; ", failed) : ""));
    }

    private async Task ImportYouTubePlaylistAsync(string url, string root)
    {
        Out("Lade YouTube-Playlist …");
        string? title = null;
        int count = 0;
        var itemRx = new Regex(@"Downloading item (\d+) of (\d+)");
        int item = 0, total = 1;
        var args = new List<string>
        {
            "--yes-playlist", "-i",
            "-o", "%(playlist_title).80B/%(title).120B.%(ext)s",
            "--print", "before_dl:KBPL:%(playlist_title)s"
        };
        int code = await RunYtDlpAsync(args, url, root,
            onFile: f =>
            {
                count++;
                onDownloaded(f, title ?? "YouTube-Playlist", false);
                Out("✔ " + Path.GetFileName(f));
            },
            onProgress: pct => SetProgress((Math.Max(0, item - 1) + pct / 100.0) / Math.Max(1, total)),
            onLine: l =>
            {
                if (l.StartsWith("KBPL:")) title ??= l[5..].Trim();
                var m = itemRx.Match(l);
                if (m.Success) { item = int.Parse(m.Groups[1].Value); total = int.Parse(m.Groups[2].Value); }
            });
        if (cts?.IsCancellationRequested == true) { Out($"Abgebrochen ({count} geladen)."); return; }
        SetProgress(1);
        if (code != 0)
            Out(KlangBrett.Log.Error("KB-601", $"Playlist: {count} geladen, einige Videos nicht ladbar (Fehler {code}): {lastYtError ?? "unbekannt"}"));
        else
            Out($"Fertig: {count} Videos in Kategorie „{title}“.");
    }

    private static string SafeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (s.Length > 80) s = s[..80];
        return s.Length == 0 ? "Playlist" : s;
    }

    private void SetProgress(double fraction)
    {
        void Apply() { if (!IsDisposed) progress.Value = (int)Math.Clamp(fraction * 1000, 0, 1000); }
        try
        {
            if (InvokeRequired) BeginInvoke(Apply);
            else Apply();
        }
        catch { /* Fenster geschlossen */ }
    }

    /// <summary>Startet yt-dlp. Callbacks laufen im UI-Thread.</summary>
    private async Task<int> RunYtDlpAsync(List<string> extraArgs, string target, string folder,
        Action<string> onFile, Action<double> onProgress, Action<string>? onLine)
    {
        string? ffmpeg = FindFfmpeg();
        lastYtError = null;
        var psi = new ProcessStartInfo(YtDlpPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = folder
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (var a in new[]
                 {
                     "--newline", "--progress", "--no-quiet", "--no-mtime", "--windows-filenames", "--encoding", "utf-8",
                     "-P", folder,
                     "--print", "before_dl:KBTITLE:%(title)s",
                     "--print", "after_move:KBFILE:%(filepath)s"
                 })
            psi.ArgumentList.Add(a);
        foreach (var a in extraArgs) psi.ArgumentList.Add(a);
        if (ffmpeg != null)
        {
            // Beste Tonspur, nur in Audio-Container umpacken (keine Neukodierung)
            foreach (var a in new[] { "-f", "bestaudio/best", "-x", "--audio-format", "best", "--ffmpeg-location", ffmpeg })
                psi.ArgumentList.Add(a);
        }
        else
        {
            // Ohne ffmpeg: direkt abspielbare Formate bevorzugen (AAC/M4A, MP3, Opus/Ogg)
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("bestaudio[ext=m4a]/bestaudio[ext=mp3]/bestaudio[ext=ogg]/bestaudio[ext=opus]/bestaudio[acodec^=mp4a]/best[ext=mp4]/bestaudio");
        }
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add(target);

        var progressRx = new Regex(@"\[download\]\s+([\d.]+)%");
        void Ui(Action a)
        {
            try { BeginInvoke(a); } catch { /* Fenster geschlossen */ }
        }
        void OnLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (line.StartsWith("KBFILE:")) { string f = line[7..].Trim(); Ui(() => onFile(f)); return; }
            if (line.StartsWith("KBTITLE:")) { Out("Lade: " + line[8..].Trim()); return; }
            var m = progressRx.Match(line);
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
            {
                Ui(() => onProgress(pct));
                return;
            }
            if (line.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase)) lastYtError = line;
            if (onLine != null) Ui(() => onLine(line));
            if (!line.StartsWith("KBPL:")) Out(line);
        }

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => OnLine(e.Data);
        proc.ErrorDataReceived += (_, e) => OnLine(e.Data);
        try
        {
            proc.Start();
        }
        catch (Exception ex)
        {
            Out(KlangBrett.Log.Error("KB-604", "yt-dlp konnte nicht gestartet werden: " + ex.Message, ex));
            proc.Dispose();
            return -1;
        }
        process = proc;
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        await proc.WaitForExitAsync();
        int code = proc.ExitCode;
        process = null;
        proc.Dispose();
        await Task.Delay(50); // restliche Ausgabezeilen (BeginInvoke) abarbeiten lassen
        return code;
    }

    private async Task UpdateAsync()
    {
        if (!File.Exists(YtDlpPath)) { await EnsureYtDlpAsync(); return; }
        SetBusy(true);
        try
        {
            Out("Aktualisiere yt-dlp …");
            var psi = new ProcessStartInfo(YtDlpPath, "-U")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var p = Process.Start(psi)!;
            string output = await p.StandardOutput.ReadToEndAsync() + await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            Out(output.Trim());
        }
        catch (Exception ex) { Out(KlangBrett.Log.Error("KB-604", "yt-dlp-Update fehlgeschlagen: " + ex.Message, ex)); }
        finally { SetBusy(false); }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy)
        {
            cts?.Cancel();
            try { process?.Kill(true); } catch { /* egal */ }
        }
        base.OnFormClosing(e);
    }
}

/// <summary>Liest Titel und Interpret aus einer öffentlichen Spotify-Song-Seite (keine Audiodaten).</summary>
internal sealed record SpotifyCollection(string Name, List<string> Tracks);

internal static class SpotifyLookup
{
    private static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        return http;
    }

    /// <summary>Liest Name und Songliste (Interpret - Titel) einer öffentlichen Playlist bzw. eines Albums.</summary>
    public static async Task<SpotifyCollection?> GetCollectionAsync(string url)
    {
        var m = Regex.Match(url, @"spotify\.com/(?:intl-[\w-]+/)?(?:embed/)?(playlist|album)/([A-Za-z0-9]+)", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        string type = m.Groups[1].Value.ToLowerInvariant(), id = m.Groups[2].Value;
        using var http = NewClient();
        try
        {
            var parsed = ParseEmbed(await http.GetStringAsync($"https://open.spotify.com/embed/{type}/{id}"));
            if (parsed != null && parsed.Tracks.Count > 0) return parsed;
            KlangBrett.Log.Info("Spotify-Embed ohne Songliste – versuche Fallback");
        }
        catch (Exception ex) { KlangBrett.Log.Info("Spotify-Embed nicht lesbar: " + ex.Message); }

        try
        {
            string html = await http.GetStringAsync($"https://open.spotify.com/{type}/{id}");
            string name = Regex.Match(html, "<meta[^>]+property=\"og:title\"[^>]+content=\"([^\"]*)\"").Groups[1].Value;
            var trackUrls = Regex.Matches(html, @"https://open\.spotify\.com/track/[A-Za-z0-9]+")
                .Select(x => x.Value).Distinct().Take(100).ToList();
            var terms = new List<string>();
            foreach (var t in trackUrls)
            {
                var term = await GetSearchTermAsync(t);
                if (term != null) terms.Add(term);
            }
            if (terms.Count > 0)
                return new SpotifyCollection(string.IsNullOrWhiteSpace(name) ? "Spotify-Playlist" : System.Net.WebUtility.HtmlDecode(name), terms);
        }
        catch (Exception ex) { KlangBrett.Log.Info("Spotify-Seite nicht lesbar: " + ex.Message); }
        return null;
    }

    internal static SpotifyCollection? ParseEmbed(string html)
    {
        var m = Regex.Match(html, "<script[^>]*id=\"__NEXT_DATA__\"[^>]*>(.*?)</script>", RegexOptions.Singleline);
        if (!m.Success) return null;
        using var doc = System.Text.Json.JsonDocument.Parse(m.Groups[1].Value);
        var owner = FindOwner(doc.RootElement, "trackList", 0);
        if (owner == null) return null;
        var o = owner.Value;
        string name = Str(o, "name") ?? Str(o, "title") ?? "Spotify-Playlist";
        var terms = new List<string>();
        foreach (var t in o.GetProperty("trackList").EnumerateArray())
        {
            string? title = Clean(Str(t, "title"));
            if (string.IsNullOrEmpty(title)) continue;
            string? artist = Clean(Str(t, "subtitle"));
            terms.Add(string.IsNullOrEmpty(artist) ? title : $"{artist} - {title}");
        }
        return new SpotifyCollection(Clean(name) ?? "Spotify-Playlist", terms);
    }

    private static System.Text.Json.JsonElement? FindOwner(System.Text.Json.JsonElement e, string prop, int depth)
    {
        if (depth > 40) return null;
        if (e.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            if (e.TryGetProperty(prop, out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Array) return e;
            foreach (var child in e.EnumerateObject())
            {
                var r = FindOwner(child.Value, prop, depth + 1);
                if (r != null) return r;
            }
        }
        else if (e.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var child in e.EnumerateArray())
            {
                var r = FindOwner(child, prop, depth + 1);
                if (r != null) return r;
            }
        }
        return null;
    }

    private static string? Str(System.Text.Json.JsonElement e, string prop) =>
        e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String
            ? v.GetString() : null;

    private static string? Clean(string? s) =>
        s == null ? null : Regex.Replace(s.Replace('\u00a0', ' '), @"\s+", " ").Trim();

    public static async Task<string?> GetSearchTermAsync(string url)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
            http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
            try
            {
                var parsed = ParseHtml(await http.GetStringAsync(url));
                if (parsed != null) return parsed;
            }
            catch { /* weiter mit oEmbed */ }

            string json = await http.GetStringAsync("https://open.spotify.com/oembed?url=" + Uri.EscapeDataString(url));
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("title", out var t) && t.GetString() is { Length: > 0 } title) return title;
        }
        catch { /* manuell eingeben */ }
        return null;
    }

    internal static string? ParseHtml(string html)
    {
        static string? Meta(string html, string key)
        {
            var m = Regex.Match(html, "<meta[^>]+(?:property|name)=\"" + Regex.Escape(key) + "\"[^>]+content=\"([^\"]*)\"", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(html, "<meta[^>]+content=\"([^\"]*)\"[^>]+(?:property|name)=\"" + Regex.Escape(key) + "\"", RegexOptions.IgnoreCase);
            return m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : null;
        }

        // <title>Song - song and lyrics by Artist | Spotify</title>
        var tm = Regex.Match(html, "<title>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (tm.Success)
        {
            string t = System.Net.WebUtility.HtmlDecode(tm.Groups[1].Value).Trim();
            var m = Regex.Match(t, @"^(.*?) - (?:song|single)(?: and lyrics)? by (.*?) \| Spotify$", RegexOptions.IgnoreCase);
            if (m.Success) return $"{m.Groups[2].Value} - {m.Groups[1].Value}";
        }

        string? title = Meta(html, "og:title");
        if (string.IsNullOrEmpty(title)) return null;
        string? artist = Meta(html, "music:musician_description");
        if (string.IsNullOrEmpty(artist))
        {
            // og:description: "Artist · Album · Song · 2020"
            var desc = Meta(html, "og:description");
            if (!string.IsNullOrEmpty(desc)) artist = desc.Split('·')[0].Trim();
            if (artist != null && artist.StartsWith("Listen to", StringComparison.OrdinalIgnoreCase)) artist = null;
        }
        return string.IsNullOrEmpty(artist) ? title : $"{artist} - {title}";
    }
}

/// <summary>Einfaches Eingabefeld.</summary>
internal static class InputBox
{
    public static string? Show(IWin32Window owner, string title, string prompt, string value, string okText = "Suchen & laden")
    {
        using var f = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(460, 130),
            AutoScaleDimensions = new SizeF(96F, 96F), AutoScaleMode = AutoScaleMode.Dpi
        };
        var label = new Label { Text = prompt, Location = new Point(10, 10), Size = new Size(440, 34) };
        var box = new TextBox { Text = value, Location = new Point(10, 48), Width = 440 };
        var ok = new Button { Text = okText, DialogResult = DialogResult.OK, Location = new Point(230, 88), Width = 120 };
        var cancel = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, Location = new Point(355, 88), Width = 95 };
        f.Controls.AddRange(new Control[] { label, box, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
    }
}
