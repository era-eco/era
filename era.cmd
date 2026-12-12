@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0compiler\m1\era.ps1" %*
exit /b %errorlevel%
