# KlangBrett – Komplette Einrichtung

## 1. KlangBrett entpacken
1. `KlangBrett-Windows.zip` entpacken, z. B. nach `Dokumente\KlangBrett` (nicht aus dem ZIP heraus starten).
2. `KlangBrett.exe` starten. Falls „Der Computer wurde durch Windows geschützt“ erscheint: **Weitere Informationen → Trotzdem ausführen** (die Datei ist nicht signiert).

## 2. VB-CABLE installieren (virtuelles Mikrofon, kostenlos)
1. https://vb-audio.com/Cable/ → **Download** (ZIP „VBCABLE_Driver_Pack…“).
2. ZIP **komplett entpacken** (Rechtsklick → Alle extrahieren).
3. Rechtsklick auf `VBCABLE_Setup_x64.exe` → **Als Administrator ausführen** → **Install Driver**.
4. **PC neu starten.**
5. Wichtig: Windows stellt danach manchmal „CABLE Input“ als Lautsprecher ein → du hörst nichts mehr.
   Prüfen: Rechtsklick aufs Lautsprecher-Symbol → **Soundeinstellungen** → **Ausgabe** = deine Kopfhörer/Lautsprecher.

## 3. KlangBrett einstellen
**⚙ Einstellungen**:
| Feld | Einstellung |
|---|---|
| Dein echtes Mikrofon | dein Headset-/USB-Mikro **direkt auswählen** (nicht „Standard“) |
| Ausgabe ins virtuelle Kabel | „Automatisch“ oder „CABLE Input (VB-Audio Virtual Cable)“ |
| Mithören über | deine Kopfhörer |

OK klicken. Unten rechts muss jetzt stehen: `🎙 Dein Mikro → CABLE Input | 🎧 Kopfhörer`.
Steht dort „⚠ Kein virtuelles Kabel“, ist VB-CABLE nicht installiert oder der PC wurde nicht neu gestartet.

## 4. Voice-Chat / Spiel umstellen
In jedem Programm, in dem man dich hören soll, ist **„CABLE Output (VB-Audio Virtual Cable)“** dein Mikrofon.

**Discord** – Einstellungen → Sprache & Video:
- Eingabegerät: **CABLE Output (VB-Audio Virtual Cable)**
- Ausgabegerät: deine Kopfhörer
- **Rauschunterdrückung: Keine** (Krisp filtert Sounds sonst weg), Echounterdrückung aus
- Eingabeempfindlichkeit: automatisch, oder Regler so, dass Sounds sicher auslösen
- Mit „Lass uns das überprüfen“ testen: Du solltest dich selbst und abgespielte Sounds hören

**TeamSpeak** – Extras → Optionen → Aufnahme → Gerät: **CABLE Output**

**Spiele mit Mikro-Auswahl**: dort CABLE Output wählen.

**Spiele ohne Mikro-Auswahl** (z. B. CS2): Windows-Standard ändern:
Win+R → `mmsys.cpl` → Reiter **Aufnahme** → Rechtsklick auf **CABLE Output** → „Als Standardgerät“ und „Als Standardkommunikationsgerät“.
→ Dann muss in KlangBrett das echte Mikro **fest ausgewählt** sein (Schritt 3), sonst Rückkopplung.

## 5. Sounds hinzufügen
- Dateien/Ordner ins Fenster ziehen, oder **+ Hinzufügen** / Datei → Ordner hinzufügen
- **🔗 Link**: YouTube-Video, Spotify-Song (wird auf YouTube gesucht) – beim ersten Mal yt-dlp herunterladen lassen
- **Playlists**: YouTube-Playlist oder Spotify-Playlist/-Album in 🔗 Link einfügen → alle Songs landen in einer neuen Kategorie mit dem Playlist-Namen (Spotify-Playlist muss öffentlich sein)
- **🎬 Konvertieren** (Strg+K): Video (z. B. mp4) reinziehen → Format wählen (MP3 320 empfohlen) → **Umwandeln**. Die Audiodatei landet neben dem Video und direkt im Board. mkv/webm-Videos, die du ins Hauptfenster ziehst, öffnen automatisch den Konverter.
- **● Aufnehmen**: nimmt auf, was dein PC gerade abspielt; danach mit **✂ Bearbeiten** zuschneiden
- Links **Kategorien** anlegen; Sounds per Ziehen oder Rechtsklick → „In Kategorie verschieben“

## 6. Hotkeys
- Rechtsklick auf einen Sound → **⌨ Hotkey festlegen** → Taste drücken.
  Empfehlung: Ziffernblock (Num 1–9) oder Kombinationen wie Strg+Alt+1 (einfache Buchstaben blockieren das Tippen).
- In den Einstellungen: **Alle Sounds stoppen**, **Pause/Weiter**, **Mikrofon stumm/an**, **Aufnahme**.
- „(belegt!)“ hinter einem Hotkey = ein anderes Programm nutzt die Taste schon → andere wählen.

## 7. Push-to-Talk (nur falls du PTT nutzt)
Einstellungen → **Push-to-Talk-Taste** = dieselbe Taste wie in Discord/Spiel (auch Maustaste 4/5 möglich), Vorlauf 150 ms.
KlangBrett hält die Taste gedrückt, solange ein Sound läuft.

## 8. Lautstärke
- **Sounds im Mikro**: wie laut andere die Sounds hören (Startwert 100 %, bei Bedarf 50–80 %)
- **Sounds für mich**: wie laut du sie hörst
- **Mikrofon**: deine Stimme
- **Lautstärke normalisieren** anlassen → alle Sounds etwa gleich laut. Zu laut/leise insgesamt: Einstellungen → Ziel-Lautheit (z. B. −24 leiser, −16 lauter).
- Einzelnen Sound anpassen: Rechtsklick → 🔊 Lautstärke

## 9. Kurztest
1. Discord-Mikrotest starten (oder `mmsys.cpl` → Aufnahme → Pegel bei CABLE Output beobachten).
2. Sprechen → Pegel bewegt sich. Sound abspielen → Pegel bewegt sich ebenfalls.
3. Fertig.

## 10. Wichtig im Alltag
- **KlangBrett muss laufen, wenn du im Voice-Chat bist** – sonst ist CABLE Output stumm und niemand hört dich.
  Minimieren schickt es in den Tray (unten rechts), Hotkeys bleiben aktiv.
- Autostart: Win+R → `shell:startup` → Verknüpfung zu KlangBrett.exe hineinlegen.

## 11. Fehler melden
Fehler stehen unten links als **[KB-xxx] …** (rot). Draufklicken → Erklärung + Lösung.
Zum Weitergeben: **Hilfe → Fehlerbericht kopieren** → im Chat mit Strg+V einfügen. Bei Abstürzen wird der Bericht automatisch kopiert.

## 12. Probleme & Lösungen
| Problem | Lösung |
|---|---|
| Andere hören die Sounds nicht | Eingabegerät im Chat = CABLE Output? Krisp aus? Statusleiste unten rechts prüfen |
| Andere hören **mich** nicht mehr | KlangBrett läuft nicht, oder „Mikrofon durchleiten“ ist aus (🔇 STUMM) |
| Ich höre gar nichts mehr | Windows-Ausgabe steht auf „CABLE Input“ → auf Kopfhörer zurückstellen (Schritt 2.5) |
| Warnung „Rückkopplung“ / Echo | In KlangBrett ist als Mikro „CABLE Output“ oder „Standard“ gewählt → echtes Mikro wählen |
| Knacksen/Roboterstimme | `mmsys.cpl`: CABLE Input, CABLE Output und Mikro → Eigenschaften → Erweitert → 48000 Hz; dann Einstellungen → Audio neu starten |
| Hotkeys/PTT gehen im Spiel nicht | Spiel läuft als Administrator → KlangBrett auch als Administrator starten |
| Nach Abstecken des Headsets kein Ton | Einstellungen → **Audio neu starten** |
| Link-Import schlägt fehl | Im Import-Fenster „yt-dlp aktualisieren“ klicken |
