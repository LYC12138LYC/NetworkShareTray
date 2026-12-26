@echo off
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Setup.ps1" -Uninstall
if errorlevel 1 pause
