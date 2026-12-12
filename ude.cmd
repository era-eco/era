@echo off
powershell.exe -Sta -NoProfile -ExecutionPolicy Bypass -File "%~dp0ude\ude.ps1" %*
exit /b %errorlevel%
