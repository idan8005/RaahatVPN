@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Build-Local.ps1" -BuildInstaller
if errorlevel 1 pause & exit /b 1
echo Build completed.
pause
