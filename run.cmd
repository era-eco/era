@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0era-runner.ps1" %*
exit /b %errorlevel%
