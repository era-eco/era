param(
    [Parameter(Position = 0)]
    [string]$OutDir = '',
    [string]$Configuration = 'Release',
    [string]$Runtime = '',
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $TargetDir = Join-Path $RepoRoot 'dist'
} else {
    if ([System.IO.Path]::IsPathRooted($OutDir)) {
        $TargetDir = [System.IO.Path]::GetFullPath($OutDir)
    } else {
        $TargetDir = [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $OutDir))
    }
}

function Test-DirWritable {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $false
    }
    try {
        if (-not (Test-Path -LiteralPath $Path)) {
            New-Item -ItemType Directory -Path $Path -Force | Out-Null
        }
        $probe = Join-Path $Path ('.era_write_probe_' + [guid]::NewGuid().ToString('N'))
        [System.IO.File]::WriteAllText($probe, 'ok')
        Remove-Item -LiteralPath $probe -Force -ErrorAction SilentlyContinue
        return $true
    } catch {
        return $false
    }
}

$tempDotnetRoot = $null
$savedEnv = @{}

function Set-ScopedEnv {
    param([string]$Name, [string]$Value)
    if (-not $savedEnv.ContainsKey($Name)) {
        $savedEnv[$Name] = [System.Environment]::GetEnvironmentVariable($Name, 'Process')
    }
    [System.Environment]::SetEnvironmentVariable($Name, $Value, 'Process')
}

try {
    Set-ScopedEnv 'DOTNET_CLI_TELEMETRY_OPTOUT' '1'
    Set-ScopedEnv 'DOTNET_SKIP_FIRST_TIME_EXPERIENCE' '1'
    Set-ScopedEnv 'DOTNET_NOLOGO' '1'

    $defaultCliHome = if (-not [string]::IsNullOrWhiteSpace($env:DOTNET_CLI_HOME)) { $env:DOTNET_CLI_HOME } else { $env:USERPROFILE }
    $defaultAppData = $env:APPDATA
    $defaultLocalAppData = $env:LOCALAPPDATA
    $defaultNuget = if (-not [string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { $env:NUGET_PACKAGES } elseif (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { '' }

    $needsTempHome = -not (Test-DirWritable (Join-Path $defaultCliHome '.dotnet'))
    $needsTempAppData = -not (Test-DirWritable $defaultAppData)
    $needsTempLocalAppData = -not (Test-DirWritable $defaultLocalAppData)
    $needsTempNuget = -not (Test-DirWritable $defaultNuget)

    if ($needsTempHome -or $needsTempAppData -or $needsTempLocalAppData -or $needsTempNuget) {
        $tempDotnetRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('era_pkg_dotnet_' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $tempDotnetRoot -Force | Out-Null
        if ($needsTempHome) {
            Set-ScopedEnv 'DOTNET_CLI_HOME' $tempDotnetRoot
        }
        if ($needsTempAppData) {
            $tmpAppData = Join-Path $tempDotnetRoot 'appdata'
            New-Item -ItemType Directory -Path $tmpAppData -Force | Out-Null
            Set-ScopedEnv 'APPDATA' $tmpAppData
        }
        if ($needsTempLocalAppData) {
            $tmpLocal = Join-Path $tempDotnetRoot 'localappdata'
            New-Item -ItemType Directory -Path $tmpLocal -Force | Out-Null
            Set-ScopedEnv 'LOCALAPPDATA' $tmpLocal
        }
        if ($needsTempNuget) {
            $tmpNuget = Join-Path $tempDotnetRoot 'nuget'
            New-Item -ItemType Directory -Path $tmpNuget -Force | Out-Null
            Set-ScopedEnv 'NUGET_PACKAGES' $tmpNuget
        }
    }

    $BinDir = Join-Path $TargetDir 'bin'
    $SrcOut = Join-Path $TargetDir 'src'
    $StdlibOut = Join-Path $TargetDir 'stdlib'
    $ExamplesOut = Join-Path $TargetDir 'examples'

    New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
    foreach ($sub in @($BinDir, $SrcOut, $StdlibOut, $ExamplesOut)) {
        if (Test-Path -LiteralPath $sub) {
            Remove-Item -LiteralPath $sub -Recurse -Force
        }
        New-Item -ItemType Directory -Path $sub -Force | Out-Null
    }

    $CompilerProj = Join-Path $RepoRoot 'compiler\m1\Era.Compiler.csproj'
    $VmProj = Join-Path $RepoRoot 'vm\Era.Vm.csproj'

    $publishCommon = @('--configuration', $Configuration, '--output', $BinDir, '--nologo', '--disable-build-servers', '-m:1')
    if (-not [string]::IsNullOrWhiteSpace($Runtime)) {
        $publishCommon += @('--runtime', $Runtime)
    }
    if ($SelfContained.IsPresent) {
        $publishCommon += @('--self-contained', 'true')
    } else {
        $publishCommon += @('--self-contained', 'false')
    }

    Write-Host "Publishing Era.Compiler -> $BinDir"
    & dotnet publish $CompilerProj @publishCommon
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $CompilerProj (exit code $LASTEXITCODE)"
    }

    Write-Host "Publishing Era.Vm -> $BinDir"
    & dotnet publish $VmProj @publishCommon
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $VmProj (exit code $LASTEXITCODE)"
    }

    # Copy minimal C# 5 core sources for standalone PowerShell Add-Type fallback (Windows WDAC hosts)
    $CoreSourceRelDirs = @(
        'bytecode',
        'loader',
        'gc',
        'vm',
        'compiler\m1\lexer',
        'compiler\m1\parser',
        'compiler\m1\sema',
        'compiler\m1\codegen',
        'compiler\m1\cli'
    )
    foreach ($relDir in $CoreSourceRelDirs) {
        $srcDir = Join-Path $RepoRoot $relDir
        $dstDir = Join-Path $SrcOut $relDir
        New-Item -ItemType Directory -Path $dstDir -Force | Out-Null
        Get-ChildItem -LiteralPath $srcDir -Filter '*.cs' -File | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $dstDir -Force
        }
    }

    # Copy stdlib/
    $StdlibSrc = Join-Path $RepoRoot 'stdlib'
    if (Test-Path -LiteralPath $StdlibSrc) {
        Get-ChildItem -LiteralPath $StdlibSrc -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $StdlibOut -Recurse -Force
        }
    }

    # Copy examples/ (excluding examples/legacy/ and compiled .erab files)
    $ExamplesSrc = Join-Path $RepoRoot 'examples'
    if (Test-Path -LiteralPath $ExamplesSrc) {
        Get-ChildItem -LiteralPath $ExamplesSrc -Force | ForEach-Object {
            if ($_.PSIsContainer -and $_.Name.Equals('legacy', [System.StringComparison]::OrdinalIgnoreCase)) {
                return
            }
            if (-not $_.PSIsContainer -and $_.Extension.Equals('.erab', [System.StringComparison]::OrdinalIgnoreCase)) {
                return
            }
            Copy-Item -LiteralPath $_.FullName -Destination $ExamplesOut -Recurse -Force
        }
        Get-ChildItem -LiteralPath $ExamplesOut -Recurse -Filter '*.erab' -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    }

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    $eraPs1 = @(
        '$ErrorActionPreference = ''Stop''',
        '',
        '$cliArgs = [string[]]@($args)',
        '$DistRoot = (Resolve-Path (Join-Path $PSScriptRoot ''..'')).Path',
        'if ([string]::IsNullOrEmpty($env:ERA_STDLIB_DIR)) {',
        '    $env:ERA_STDLIB_DIR = Join-Path $DistRoot ''stdlib''',
        '}',
        'if ([string]::IsNullOrEmpty($env:ERA_COMPILER)) {',
        '    $env:ERA_COMPILER = Join-Path $DistRoot ''erac.cmd''',
        '}',
        '',
        '$SourceDirs = @(',
        '    (Join-Path $DistRoot ''src\bytecode''),',
        '    (Join-Path $DistRoot ''src\loader''),',
        '    (Join-Path $DistRoot ''src\gc''),',
        '    (Join-Path $DistRoot ''src\vm'')',
        ')',
        '',
        '$SourceFiles = @()',
        'foreach ($dir in $SourceDirs) {',
        '    $SourceFiles += Get-ChildItem -LiteralPath $dir -Filter ''*.cs'' -File | Sort-Object Name | ForEach-Object { $_.FullName }',
        '}',
        '',
        'Add-Type -Path $SourceFiles',
        '$code = [Era.M1.Vm.EraMain]::Main($cliArgs)',
        'exit $code'
    ) -join "`r`n"

    $eracPs1 = @(
        '$ErrorActionPreference = ''Stop''',
        '',
        '$cliArgs = [string[]]@($args)',
        '$DistRoot = (Resolve-Path (Join-Path $PSScriptRoot ''..'')).Path',
        'if ([string]::IsNullOrEmpty($env:ERA_STDLIB_DIR)) {',
        '    $env:ERA_STDLIB_DIR = Join-Path $DistRoot ''stdlib''',
        '}',
        '',
        '$SourceDirs = @(',
        '    (Join-Path $DistRoot ''src\bytecode''),',
        '    (Join-Path $DistRoot ''src\loader''),',
        '    (Join-Path $DistRoot ''src\compiler\m1\lexer''),',
        '    (Join-Path $DistRoot ''src\compiler\m1\parser''),',
        '    (Join-Path $DistRoot ''src\compiler\m1\sema''),',
        '    (Join-Path $DistRoot ''src\compiler\m1\codegen''),',
        '    (Join-Path $DistRoot ''src\compiler\m1\cli'')',
        ')',
        '',
        '$SourceFiles = @()',
        'foreach ($dir in $SourceDirs) {',
        '    $SourceFiles += Get-ChildItem -LiteralPath $dir -Filter ''*.cs'' -File | Sort-Object Name | ForEach-Object { $_.FullName }',
        '}',
        '',
        'Add-Type -Path $SourceFiles',
        '$code = [Era.M1.Compiler.Cli.EracMain]::Main($cliArgs)',
        'exit $code'
    ) -join "`r`n"

    [System.IO.File]::WriteAllText((Join-Path $BinDir 'era.ps1'), $eraPs1 + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinDir 'erac.ps1'), $eracPs1 + "`r`n", $utf8NoBom)

    if ($SelfContained.IsPresent) {
        $eraFastInvoke = '"%~dp0bin\Era.Vm.exe" %* 2>"%ERA_ERR%"'
        $eracFastInvoke = '"%~dp0bin\Era.Compiler.exe" %* 2>"%ERA_ERR%"'

        $eraSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec "$SCRIPT_DIR/bin/Era.Vm" "$@"'
        ) -join "`n"

        $eracSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec "$SCRIPT_DIR/bin/Era.Compiler" "$@"'
        ) -join "`n"
    } else {
        $eraFastInvoke = 'dotnet "%~dp0bin\Era.Vm.dll" %* 2>"%ERA_ERR%"'
        $eracFastInvoke = 'dotnet "%~dp0bin\Era.Compiler.dll" %* 2>"%ERA_ERR%"'

        $eraSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec dotnet "$SCRIPT_DIR/bin/Era.Vm.dll" "$@"'
        ) -join "`n"

        $eracSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec dotnet "$SCRIPT_DIR/bin/Era.Compiler.dll" "$@"'
        ) -join "`n"
    }

    $eraCmd = @(
        '@echo off',
        'setlocal',
        'if "%ERA_STDLIB_DIR%"=="" set "ERA_STDLIB_DIR=%~dp0stdlib"',
        'set "ERA_TMP=%TEMP%"',
        'if "%ERA_TMP%"=="" set "ERA_TMP=%TMP%"',
        'if "%ERA_TMP%"=="" set "ERA_TMP=%~dp0"',
        'set "ERA_ERR=%ERA_TMP%\era_vm_err_%RANDOM%_%RANDOM%_%RANDOM%.tmp"',
        $eraFastInvoke,
        'set "ERA_RC=%errorlevel%"',
        'if "%ERA_RC%"=="9009" goto :fallback',
        'if "%ERA_RC%"=="5" goto :fallback',
        'if "%ERA_RC%"=="4551" goto :fallback',
        'if "%ERA_RC%"=="-532462766" goto :fallback',
        'if exist "%ERA_ERR%" (',
        '    findstr /i /c:"0x800711C7" /c:"Application Control" /c:"FileLoadException" "%ERA_ERR%" >nul 2>&1',
        '    if not errorlevel 1 goto :fallback',
        '    for %%I in ("%ERA_ERR%") do if %%~zI gtr 0 type "%ERA_ERR%" 1>&2',
        '    del /f /q "%ERA_ERR%" >nul 2>&1',
        ')',
        'exit /b %ERA_RC%',
        ':fallback',
        'if exist "%ERA_ERR%" del /f /q "%ERA_ERR%" >nul 2>&1',
        'if "%ERA_COMPILER%"=="" set "ERA_COMPILER=%~dp0erac.cmd"',
        'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0bin\era.ps1" %*',
        'exit /b %errorlevel%'
    ) -join "`r`n"

    $eracCmd = @(
        '@echo off',
        'setlocal',
        'if "%ERA_STDLIB_DIR%"=="" set "ERA_STDLIB_DIR=%~dp0stdlib"',
        'set "ERA_TMP=%TEMP%"',
        'if "%ERA_TMP%"=="" set "ERA_TMP=%TMP%"',
        'if "%ERA_TMP%"=="" set "ERA_TMP=%~dp0"',
        'set "ERA_ERR=%ERA_TMP%\erac_err_%RANDOM%_%RANDOM%_%RANDOM%.tmp"',
        $eracFastInvoke,
        'set "ERA_RC=%errorlevel%"',
        'if "%ERA_RC%"=="9009" goto :fallback',
        'if "%ERA_RC%"=="5" goto :fallback',
        'if "%ERA_RC%"=="4551" goto :fallback',
        'if "%ERA_RC%"=="-532462766" goto :fallback',
        'if exist "%ERA_ERR%" (',
        '    findstr /i /c:"0x800711C7" /c:"Application Control" /c:"FileLoadException" "%ERA_ERR%" >nul 2>&1',
        '    if not errorlevel 1 goto :fallback',
        '    for %%I in ("%ERA_ERR%") do if %%~zI gtr 0 type "%ERA_ERR%" 1>&2',
        '    del /f /q "%ERA_ERR%" >nul 2>&1',
        ')',
        'exit /b %ERA_RC%',
        ':fallback',
        'if exist "%ERA_ERR%" del /f /q "%ERA_ERR%" >nul 2>&1',
        'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0bin\erac.ps1" %*',
        'exit /b %errorlevel%'
    ) -join "`r`n"

    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'era.cmd'), $eraCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'erac.cmd'), $eracCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'era'), $eraSh + "`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'erac'), $eracSh + "`n", $utf8NoBom)

    Write-Host "Packaged ERA 0.1.0 into $TargetDir"
} finally {
    foreach ($key in $savedEnv.Keys) {
        [System.Environment]::SetEnvironmentVariable($key, $savedEnv[$key], 'Process')
    }
    if ($null -ne $tempDotnetRoot -and (Test-Path -LiteralPath $tempDotnetRoot)) {
        Remove-Item -LiteralPath $tempDotnetRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
