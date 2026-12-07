@echo off
echo KlangBrett wird aktualisiert ...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0update.ps1"
echo.
pause
