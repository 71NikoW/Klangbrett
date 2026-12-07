# KlangBrett – Soundboard fürs Mikrofon (Windows 10/11)

## Einrichtung (einmalig, ca. 5 Minuten)
1. **VB-CABLE installieren** (kostenlos): https://vb-audio.com/Cable/
   ZIP entpacken → `VBCABLE_Setup_x64.exe` per Rechtsklick „Als Administrator ausführen“ → *Install Driver* → PC neu starten.
2. **KlangBrett.exe starten** (keine Installation nötig; bei SmartScreen „Weitere Informationen → Trotzdem ausführen“).
3. **Einstellungen** in KlangBrett:
   - *Dein echtes Mikrofon*: dein Headset/USB-Mikro
   - *Ausgabe ins virtuelle Kabel*: „CABLE Input“ (wird automatisch erkannt)
4. **Im Voice-Chat** (Discord, TeamSpeak, Spiel …) als Mikrofon/Eingabegerät wählen:
   **„CABLE Output (VB-Audio Virtual Cable)“**

Spiele ohne Mikro-Auswahl (z. B. CS2): In Windows „CABLE Output“ als Standard-Aufnahmegerät setzen und in KlangBrett das echte Mikro *fest* auswählen.
Discord: Die Rauschunterdrückung (Krisp) filtert Sounds manchmal weg. Dann ausschalten.

## Funktionen
- **Kachelansicht** (Klick = abspielen, laufende Sounds mit Fortschrittsbalken, Farbe pro Sound per Rechtsklick) oder Listenansicht (Button „☰ Liste / ▦ Kacheln“)
- **Kategorien** links: anlegen, umbenennen, sortieren; Sounds per Drag & Drop oder Rechtsklick → „In Kategorie verschieben“. Neue Sounds landen in der gerade gewählten Kategorie.
- Sounds per Klick, Enter oder **globalem Hotkey** (auch im Spiel) abspielen; Stopp-Hotkey
- **Schleife pro Sound** (Rechtsklick → „↻ Wiederholen“): läuft endlos; nochmal Hotkey/Klick blendet ihn aus
- **Sanftes Ausblenden** beim Stoppen (Dauer in den Einstellungen; zweimal Stopp = sofort)
- **Pause / Weiter** für alle laufenden Sounds (Button + eigener Hotkey)
- **Mikro-stumm-Hotkey** (Einstellungen): schaltet nur deine Stimme ab, Sounds laufen weiter; kurzer Ton als Bestätigung
- Läuft über dein Mikrofon; du hörst die Sounds selbst mit (eigene Lautstärke)
- **Push-to-Talk**: KlangBrett drückt beim Abspielen deine PTT-Taste (auch Maustaste 4/5)
- **Lautstärke-Normalisierung** (gleich laute Sounds) + Lautstärke pro Sound
- **Rekorder**: nimmt auf, was du hörst → **Editor**: zuschneiden, Ausschnitt löschen, ein-/ausblenden, Stille entfernen, normalisieren
- **Link-Import** (🔗): YouTube & viele weitere Seiten über yt-dlp (wird beim ersten Mal angeboten), beste Tonspur ohne Umwandlung.
  Optional `ffmpeg.exe` in `%APPDATA%\KlangBrett\tools` legen, dann lädt KlangBrett immer die bestmögliche Tonspur (Opus).
  **Playlists als Ordner**: YouTube-Playlist oder Spotify-Playlist/-Album einfügen → eigene Kategorie + eigener Ordner unter `Musik\KlangBrett Downloads`; schon geladene Songs werden beim erneuten Import übersprungen.
  Spotify: Titel und Interpret werden ausgelesen und die Songs auf YouTube gesucht (Spotify selbst ist kopiergeschützt).
- **Konverter** (🎬, Strg+K): Videos (mp4, mkv, webm, mov, avi …) oder Audiodateien → MP3 320/192, M4A, WAV, FLAC, Opus; mehrere Dateien auf einmal, Ergebnis landet direkt im Board.
  Ohne ffmpeg gehen MP3/M4A/WAV (über Windows); für FLAC/Opus und mkv/webm bietet KlangBrett ffmpeg zum Download an (~150 MB, einmalig).
- Formate: aac, flac, m4a, mp3, ogg, opus, wav, wma, aiff, mp4
- Dateien per Drag & Drop hinzufügen, Suche (Strg+F), Umbenennen (F2), Minimieren in den Tray

## Updates
KlangBrett sucht beim Start nach einer neuen Version (GitHub-Releases von 71NikoW/KlangBrett) und fragt, ob es sich aktualisieren soll – danach startet es automatisch neu. Manuell: Hilfe → Nach Updates suchen. Abschalten/Quelle ändern: Einstellungen → Sonstiges.

## Fehlercodes
Fehler erscheinen unten in der Statusleiste als **[KB-xxx]**. Klick darauf → Details + Lösungsvorschlag.
**Hilfe → Fehlerbericht kopieren** kopiert Version, Geräte und die letzten Protokollzeilen – einfach im Chat einfügen.
Protokoll: `%APPDATA%\KlangBrett\logs\klangbrett.log` · Liste aller Codes: Hilfe → Alle Fehlercodes.

## Speicherorte
- Einstellungen & Soundliste: `%APPDATA%\KlangBrett\config.json`
- Aufnahmen: `Musik\KlangBrett Aufnahmen` · Downloads: `Musik\KlangBrett Downloads`

## Selbst bauen
.NET 8 SDK installieren, dann `build.cmd` ausführen → `publish\KlangBrett.exe`

Neue Version veröffentlichen: `release-notes.md` anpassen, Tag `vX.Y.Z` pushen → GitHub Actions baut die EXE und erstellt das Release.
