@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Setup-GitHub.ps1"
set "EXIT_CODE=%ERRORLEVEL%"
echo.
if not "%EXIT_CODE%"=="0" echo Setup did not finish. Read the message above.
if "%EXIT_CODE%"=="0" echo GitHub setup finished. Check the repository Actions and Releases pages.
pause
exit /b %EXIT_CODE%
