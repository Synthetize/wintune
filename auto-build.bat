@echo off
setlocal
cd /d "%~dp0"
title WinTune - auto build
rem Needs administrator rights (WinTune itself runs as administrator).
net session >nul 2>nul
if errorlevel 1 (
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0auto-build.ps1"
pause
