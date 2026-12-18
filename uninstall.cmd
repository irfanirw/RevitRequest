@echo off
rem Removes RevitRequest for the current user. Add -RemoveSettings to also delete settings and cached sheet lists.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1" %*
