@echo off
title PC QuickInspect - Sync to GitHub and Google Drive
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0sync.ps1" %*
echo.
pause
