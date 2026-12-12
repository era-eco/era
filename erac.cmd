@echo off
setlocal
if "%ERA_STDLIB_DIR%"=="" set "ERA_STDLIB_DIR=%~dp0stdlib"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0compiler\m1\erac.ps1" %*
exit /b %errorlevel%
