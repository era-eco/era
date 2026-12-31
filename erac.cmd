@echo off
setlocal
if not defined ERA_EDK_DIR set "ERA_EDK_DIR=%~dp0edk"
if not defined ERA_STDLIB_DIR set "ERA_STDLIB_DIR=%~dp0stdlib"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0compiler\m1\erac.ps1" %*
exit /b %errorlevel%
