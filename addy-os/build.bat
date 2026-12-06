@echo off
rem Builds AddyOS and deploys it to %LOCALAPPDATA%\AddyOS (see bi.ps1).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0bi.ps1"
pause
