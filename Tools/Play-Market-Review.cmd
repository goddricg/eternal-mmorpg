@echo off
setlocal
powershell.exe -NoProfile -File "%~dp0Play-Market.ps1" -Review
if errorlevel 1 pause
