@echo off
cd /d "%~dp0src"
dotnet publish -c Release -o "%~dp0publish"
pause
