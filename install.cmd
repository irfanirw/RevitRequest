@echo off
rem Installs RevitRequest for the current user only (no administrator rights needed).
rem "-ExecutionPolicy Bypass" applies to this one PowerShell process only; no system setting is changed.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
set RC=%ERRORLEVEL%
if not "%RC%"=="0" echo. & echo Install FAILED - see the message above.
pause
exit /b %RC%
