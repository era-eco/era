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
    $StdlibOut = Join-Path $TargetDir 'stdlib'
    $ExamplesOut = Join-Path $TargetDir 'examples'

    New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
    foreach ($sub in @($BinDir, $StdlibOut, $ExamplesOut)) {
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

    if ($SelfContained.IsPresent) {
        $eraCmd = @(
            '@echo off',
            'setlocal',
            'if "%ERA_STDLIB_DIR%"=="" set "ERA_STDLIB_DIR=%~dp0stdlib"',
            '"%~dp0bin\Era.Vm.exe" %*',
            'exit /b %errorlevel%'
        ) -join "`r`n"

        $eracCmd = @(
            '@echo off',
            'setlocal',
            'if "%ERA_STDLIB_DIR%"=="" set "ERA_STDLIB_DIR=%~dp0stdlib"',
            '"%~dp0bin\Era.Compiler.exe" %*',
            'exit /b %errorlevel%'
        ) -join "`r`n"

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
        $eraCmd = @(
            '@echo off',
            'setlocal',
            'if "%ERA_STDLIB_DIR%"=="" set "ERA_STDLIB_DIR=%~dp0stdlib"',
            'dotnet "%~dp0bin\Era.Vm.dll" %*',
            'exit /b %errorlevel%'
        ) -join "`r`n"

        $eracCmd = @(
            '@echo off',
            'setlocal',
            'if "%ERA_STDLIB_DIR%"=="" set "ERA_STDLIB_DIR=%~dp0stdlib"',
            'dotnet "%~dp0bin\Era.Compiler.dll" %*',
            'exit /b %errorlevel%'
        ) -join "`r`n"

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
