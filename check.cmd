@echo off
setlocal
if not "%~2"=="" (
    echo Use one test filter or command at a time. Run .\check.cmd for help. 1>&2
    exit /b 2
)
if "%~1"=="" goto help
if /i "%~1"=="help" goto help
if /i "%~1"=="list" (
    for %%F in ("%~dp0tests\m1\*Tests.cs") do echo %%~nF
    exit /b 0
)

pushd "%~dp0" || exit /b 1
set "ERA_ROOT=%CD%"
if /i "%~1"=="ude" (
    powershell.exe -NoProfile -Sta -ExecutionPolicy Bypass -File "ude\tests\run_ude_tests.ps1"
) else if /i "%~1"=="m1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "tests\m1\run_tests.ps1"
) else (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "tests\m1\run_tests.ps1" -InMemory "%~1"
)
set "result=%errorlevel%"
popd
exit /b %result%

:help
echo ERA Windows tests
echo   .\check.cmd list             List core test groups
echo   .\check.cmd LoopSyntaxTests  Run one group
echo   .\check.cmd CountingLoops    Match part of a class or method name
echo   .\check.cmd m1               Run the full core suite
echo   .\check.cmd ude              Run the Windows editor and LSP suite
exit /b 0
