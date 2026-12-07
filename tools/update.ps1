# KlangBrett-Update: ersetzt alte KlangBrett.exe-Dateien durch die neue aus diesem Ordner.
$ErrorActionPreference = 'Stop'
$new = Join-Path $PSScriptRoot 'KlangBrett.exe'
function Info($t) { Write-Host $t }
if (-not (Test-Path $new)) { Info "Neue KlangBrett.exe nicht gefunden. Bitte die ZIP zuerst entpacken (Rechtsklick -> Alle extrahieren)."; exit 1 }
$new = (Resolve-Path $new).Path
if ($new -like "$env:TEMP*") { Info "Bitte die ZIP zuerst entpacken (Rechtsklick -> Alle extrahieren) und das Skript dort starten."; exit 1 }
$newHash = (Get-FileHash $new).Hash
$targets = New-Object System.Collections.Generic.List[string]
function Add-Target($p) {
    if (-not $p) { return }
    try { $p = (Resolve-Path $p -ErrorAction Stop).Path } catch { return }
    if ($p -ieq $new -or $p -like "$env:TEMP*" -or $p -like "$PSScriptRoot\*") { return }
    if (-not ($targets | Where-Object { $_ -ieq $p })) { $targets.Add($p) }
}

# 1) laufende KlangBrett-Prozesse
$running = @(Get-Process KlangBrett -ErrorAction SilentlyContinue)
foreach ($pr in $running) { try { Add-Target $pr.Path } catch {} }

# 2) Verknüpfungen (Desktop, Startmenü, Autostart)
$sh = New-Object -ComObject WScript.Shell
$lnkDirs = @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonDesktopDirectory'),
             [Environment]::GetFolderPath('StartMenu'), [Environment]::GetFolderPath('Startup'))
foreach ($d in $lnkDirs) {
    if (-not $d -or -not (Test-Path $d)) { continue }
    Get-ChildItem $d -Filter *.lnk -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
        try { $t = $sh.CreateShortcut($_.FullName).TargetPath; if ($t -like '*\KlangBrett.exe') { Add-Target $t } } catch {}
    }
}

# 3) übliche Ordner durchsuchen
$searchDirs = @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('MyDocuments'),
                (Join-Path $env:USERPROFILE 'Downloads'), $env:OneDrive, 'C:\KlangBrett', "$env:LOCALAPPDATA\Programs")
foreach ($d in $searchDirs) {
    if (-not $d -or -not (Test-Path $d)) { continue }
    Get-ChildItem $d -Filter KlangBrett.exe -Recurse -Depth 5 -ErrorAction SilentlyContinue | ForEach-Object { Add-Target $_.FullName }
}

$old = @($targets | Where-Object { (Get-FileHash $_).Hash -ne $newHash })
if ($old.Count -eq 0) {
    if (Get-Process KlangBrett -ErrorAction SilentlyContinue) { Info "KlangBrett ist bereits aktuell und läuft."; exit 0 }
    Info "Keine alte KlangBrett.exe gefunden. Starte die neue Version aus diesem Ordner."
    Start-Process $new
    exit 0
}

Info "Gefunden:"; $old | ForEach-Object { Info "  $_" }
Info "KlangBrett wird beendet ..."
Get-Process KlangBrett -ErrorAction SilentlyContinue | ForEach-Object { $_.CloseMainWindow() | Out-Null }
Start-Sleep -Seconds 2
Get-Process KlangBrett -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

$ok = @()
foreach ($t in $old) {
    try { Copy-Item $new $t -Force; $ok += $t; Info "Aktualisiert: $t" }
    catch { Info "FEHLER bei $t : $($_.Exception.Message)  (Ordner geschützt? Als Administrator starten.)" }
}
if ($ok.Count -gt 0) { Start-Process $ok[0]; Info "`nFertig! KlangBrett wurde aktualisiert und gestartet." }
else { exit 1 }
