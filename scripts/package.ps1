param(
    [Parameter(Position = 0)]
    [string]$OutDir = '',
    [string]$Configuration = 'Release',
    [string]$Runtime = '',
    [switch]$SelfContained,
    [switch]$Zip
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
    $EdkOut = Join-Path $TargetDir 'edk'
    $StdlibOut = Join-Path $TargetDir 'stdlib'
    $NebulaeOut = Join-Path $TargetDir 'nebulae'
    $ExamplesOut = Join-Path $TargetDir 'examples'
    $DocsOut = Join-Path $TargetDir 'docs'
    $UdeOut = Join-Path $TargetDir 'ude'
    $AssetsOut = Join-Path $TargetDir 'assets\icons'
    $ToolsOut = Join-Path $TargetDir 'tools'

    New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
    foreach ($sub in @($BinDir, $SrcOut, $EdkOut, $StdlibOut, $NebulaeOut, $ExamplesOut, $DocsOut, $UdeOut, $AssetsOut, $ToolsOut)) {
        if (Test-Path -LiteralPath $sub) {
            Remove-Item -LiteralPath $sub -Recurse -Force
        }
        New-Item -ItemType Directory -Path $sub -Force | Out-Null
    }

    $CompilerProj = Join-Path $RepoRoot 'compiler\m1\Era.Compiler.csproj'
    $VmProj = Join-Path $RepoRoot 'vm\Era.Vm.csproj'
    $LspProj = Join-Path $RepoRoot 'ude\lsp\Era.Lsp.csproj'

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

    Write-Host "Publishing Era.Lsp -> $BinDir"
    & dotnet publish $LspProj @publishCommon
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $LspProj (exit code $LASTEXITCODE)"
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

    # Copy edk/ and stdlib/
    $EdkSrc = Join-Path $RepoRoot 'edk'
    if (Test-Path -LiteralPath $EdkSrc) {
        Get-ChildItem -LiteralPath $EdkSrc -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $EdkOut -Recurse -Force
        }
    }

    $StdlibSrc = Join-Path $RepoRoot 'stdlib'
    if (Test-Path -LiteralPath $StdlibSrc) {
        Get-ChildItem -LiteralPath $StdlibSrc -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $StdlibOut -Recurse -Force
        }
    }

    $NebulaeSrc = Join-Path $RepoRoot 'nebulae'
    if (Test-Path -LiteralPath $NebulaeSrc) {
        Get-ChildItem -LiteralPath $NebulaeSrc -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $NebulaeOut -Recurse -Force
        }
        Get-ChildItem -LiteralPath $NebulaeOut -Recurse -Directory -Filter 'native' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    }

    $JbSrc = Join-Path $RepoRoot 'tools\jetbrains-era-bundle'
    if (Test-Path -LiteralPath $JbSrc) {
        Copy-Item -LiteralPath $JbSrc -Destination $ToolsOut -Recurse -Force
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

    $pkgRepoRoot = Split-Path -Parent $PSScriptRoot
    foreach ($topDoc in @('README.md', 'LICENSE', 'CHANGELOG.md')) {
        $srcDoc = Join-Path $pkgRepoRoot $topDoc
        if (Test-Path -LiteralPath $srcDoc) {
            Copy-Item -LiteralPath $srcDoc -Destination (Join-Path $TargetDir $topDoc) -Force
        }
    }

    $docsSrcDir = Join-Path $pkgRepoRoot 'docs'
    foreach ($docName in @('INSTALL_EDK.md', 'BETA_0_3_0.md', 'BEGINNERS_GUIDE.md', 'LANGUAGE_REFERENCE.md', 'STDLIB_REFERENCE.md', 'ARCHITECTURE_INCH_BY_INCH.md')) {
        $docSrc = Join-Path $docsSrcDir $docName
        if (Test-Path -LiteralPath $docSrc) {
            Copy-Item -LiteralPath $docSrc -Destination (Join-Path $DocsOut $docName) -Force
        }
    }

    $udeSrcDir = Join-Path $pkgRepoRoot 'ude'
    foreach ($udeSub in @('core', 'desktop', 'lsp', 'vscode')) {
        $udeSubSrc = Join-Path $udeSrcDir $udeSub
        if (Test-Path -LiteralPath $udeSubSrc) {
            Copy-Item -LiteralPath $udeSubSrc -Destination $UdeOut -Recurse -Force
            $udeSubDst = Join-Path $UdeOut $udeSub
            foreach ($junkDir in @('bin', 'obj', 'node_modules', 'test', 'tests')) {
                $junkPath = Join-Path $udeSubDst $junkDir
                if (Test-Path -LiteralPath $junkPath) {
                    Remove-Item -LiteralPath $junkPath -Recurse -Force -ErrorAction SilentlyContinue
                }
            }
            Get-ChildItem -LiteralPath $udeSubDst -Filter '*.vsix' -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
        }
    }

    $iconsSrcDir = Join-Path $pkgRepoRoot 'assets\icons'
    if (Test-Path -LiteralPath $iconsSrcDir) {
        Get-ChildItem -LiteralPath $iconsSrcDir -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $AssetsOut -Recurse -Force
        }
    }

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    $eraPs1 = @(
        '$ErrorActionPreference = ''Stop''',
        '',
        '$cliArgs = [string[]]@($args)',
        '$DistRoot = (Resolve-Path (Join-Path $PSScriptRoot ''..\..'')).Path',
        'if ([string]::IsNullOrEmpty($env:ERA_EDK_DIR)) {',
        '    $env:ERA_EDK_DIR = Join-Path $DistRoot ''edk''',
        '}',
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
        '$DistRoot = (Resolve-Path (Join-Path $PSScriptRoot ''..\..'')).Path',
        'if ([string]::IsNullOrEmpty($env:ERA_EDK_DIR)) {',
        '    $env:ERA_EDK_DIR = Join-Path $DistRoot ''edk''',
        '}',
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

    $BinInternalDir = Join-Path $BinDir 'internal'
    New-Item -ItemType Directory -Path $BinInternalDir -Force | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $BinInternalDir 'era.ps1'), $eraPs1 + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinInternalDir 'erac.ps1'), $eracPs1 + "`r`n", $utf8NoBom)

    if ($SelfContained.IsPresent) {
        $eraFastInvoke = '"%~dp0bin\Era.Vm.exe" %* 2>"%ERA_ERR%"'
        $eracFastInvoke = '"%~dp0bin\Era.Compiler.exe" %* 2>"%ERA_ERR%"'
        $eraLspFastInvoke = '"%~dp0bin\Era.Lsp.exe" %* 2>"%ERA_ERR%"'

        $eraSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SOURCE="${BASH_SOURCE[0]}"',
            'while [ -L "$SOURCE" ]; do',
            '    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            '    TARGET="$(readlink "$SOURCE")"',
            '    case "$TARGET" in',
            '        /*) SOURCE="$TARGET" ;;',
            '        *) SOURCE="$DIR/$TARGET" ;;',
            '    esac',
            'done',
            'SCRIPT_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            'export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec "$SCRIPT_DIR/bin/Era.Vm" "$@"'
        ) -join "`n"

        $eracSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SOURCE="${BASH_SOURCE[0]}"',
            'while [ -L "$SOURCE" ]; do',
            '    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            '    TARGET="$(readlink "$SOURCE")"',
            '    case "$TARGET" in',
            '        /*) SOURCE="$TARGET" ;;',
            '        *) SOURCE="$DIR/$TARGET" ;;',
            '    esac',
            'done',
            'SCRIPT_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            'export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec "$SCRIPT_DIR/bin/Era.Compiler" "$@"'
        ) -join "`n"

        $eraLspSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SOURCE="${BASH_SOURCE[0]}"',
            'while [ -L "$SOURCE" ]; do',
            '    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            '    TARGET="$(readlink "$SOURCE")"',
            '    case "$TARGET" in',
            '        /*) SOURCE="$TARGET" ;;',
            '        *) SOURCE="$DIR/$TARGET" ;;',
            '    esac',
            'done',
            'SCRIPT_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            'export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec "$SCRIPT_DIR/bin/Era.Lsp" "$@"'
        ) -join "`n"
    } else {
        $eraFastInvoke = 'dotnet "%~dp0bin\Era.Vm.dll" %* 2>"%ERA_ERR%"'
        $eracFastInvoke = 'dotnet "%~dp0bin\Era.Compiler.dll" %* 2>"%ERA_ERR%"'
        $eraLspFastInvoke = 'dotnet "%~dp0bin\Era.Lsp.dll" %* 2>"%ERA_ERR%"'

        $eraSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SOURCE="${BASH_SOURCE[0]}"',
            'while [ -L "$SOURCE" ]; do',
            '    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            '    TARGET="$(readlink "$SOURCE")"',
            '    case "$TARGET" in',
            '        /*) SOURCE="$TARGET" ;;',
            '        *) SOURCE="$DIR/$TARGET" ;;',
            '    esac',
            'done',
            'SCRIPT_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            'export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec dotnet "$SCRIPT_DIR/bin/Era.Vm.dll" "$@"'
        ) -join "`n"

        $eracSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SOURCE="${BASH_SOURCE[0]}"',
            'while [ -L "$SOURCE" ]; do',
            '    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            '    TARGET="$(readlink "$SOURCE")"',
            '    case "$TARGET" in',
            '        /*) SOURCE="$TARGET" ;;',
            '        *) SOURCE="$DIR/$TARGET" ;;',
            '    esac',
            'done',
            'SCRIPT_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            'export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec dotnet "$SCRIPT_DIR/bin/Era.Compiler.dll" "$@"'
        ) -join "`n"

        $eraLspSh = @(
            '#!/usr/bin/env bash',
            'set -euo pipefail',
            'SOURCE="${BASH_SOURCE[0]}"',
            'while [ -L "$SOURCE" ]; do',
            '    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            '    TARGET="$(readlink "$SOURCE")"',
            '    case "$TARGET" in',
            '        /*) SOURCE="$TARGET" ;;',
            '        *) SOURCE="$DIR/$TARGET" ;;',
            '    esac',
            'done',
            'SCRIPT_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
            'export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"',
            'export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"',
            'exec dotnet "$SCRIPT_DIR/bin/Era.Lsp.dll" "$@"'
        ) -join "`n"
    }

    $eraCmd = @(
        '@echo off',
        'setlocal',
        'if "%ERA_EDK_DIR%"=="" set "ERA_EDK_DIR=%~dp0edk"',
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
        'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0bin\internal\era.ps1" %*',
        'exit /b %errorlevel%'
    ) -join "`r`n"

    $eracCmd = @(
        '@echo off',
        'setlocal',
        'if "%ERA_EDK_DIR%"=="" set "ERA_EDK_DIR=%~dp0edk"',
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
        'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0bin\internal\erac.ps1" %*',
        'exit /b %errorlevel%'
    ) -join "`r`n"

    $eraLspCmd = @(
        '@echo off',
        'setlocal',
        'if "%ERA_EDK_DIR%"=="" set "ERA_EDK_DIR=%~dp0edk"',
        'if "%ERA_STDLIB_DIR%"=="" set "ERA_STDLIB_DIR=%~dp0stdlib"',
        'set "ERA_TMP=%TEMP%"',
        'if "%ERA_TMP%"=="" set "ERA_TMP=%TMP%"',
        'if "%ERA_TMP%"=="" set "ERA_TMP=%~dp0"',
        'set "ERA_ERR=%ERA_TMP%\era_lsp_err_%RANDOM%_%RANDOM%_%RANDOM%.tmp"',
        $eraLspFastInvoke,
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
        'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0bin\internal\era-lsp.ps1" %*',
        'exit /b %errorlevel%'
    ) -join "`r`n"

    $udePs1 = @'
param(
    [string]$WorkspaceRoot = ""
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($WorkspaceRoot)) {
    $WorkspaceRoot = (Get-Location).Path
}

if ([System.Threading.Thread]::CurrentThread.ApartmentState -ne [System.Threading.ApartmentState]::STA) {
    & powershell -NoProfile -ExecutionPolicy Bypass -STA -File $PSCommandPath $WorkspaceRoot
    exit $LASTEXITCODE
}

$DistRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$SrcRoot = Join-Path $DistRoot 'src'
$UdeRoot = Join-Path $DistRoot 'ude'

$SourceFiles = @()
$SourceGlobs = @(
    (Join-Path $SrcRoot 'bytecode\*.cs'),
    (Join-Path $SrcRoot 'loader\*.cs'),
    (Join-Path $SrcRoot 'gc\*.cs'),
    (Join-Path $SrcRoot 'vm\BuiltinPrint.cs'),
    (Join-Path $SrcRoot 'vm\CallFrame.cs'),
    (Join-Path $SrcRoot 'vm\VirtualMachine.cs'),
    (Join-Path $SrcRoot 'compiler\m1\lexer\*.cs'),
    (Join-Path $SrcRoot 'compiler\m1\parser\*.cs'),
    (Join-Path $SrcRoot 'compiler\m1\sema\*.cs'),
    (Join-Path $SrcRoot 'compiler\m1\codegen\*.cs'),
    (Join-Path $UdeRoot 'core\*.cs'),
    (Join-Path $UdeRoot 'desktop\*.cs')
)

foreach ($glob in $SourceGlobs) {
    $matched = Get-ChildItem -Path $glob -File | Sort-Object FullName
    foreach ($item in $matched) {
        $SourceFiles += $item.FullName
    }
}

if (-not ('Era.Ude.Desktop.UdeDesktopMain' -as [type])) {
    Add-Type -Path $SourceFiles -ReferencedAssemblies @(
        'System.Core',
        'PresentationFramework',
        'PresentationCore',
        'WindowsBase',
        'System.Xaml'
    ) -ErrorAction Stop
}

$code = [Era.Ude.Desktop.UdeDesktopMain]::Run([string[]]@($WorkspaceRoot))
exit $code
'@

    $eraLspInternalPs1 = @'
$ErrorActionPreference = 'Stop'

$cliArgs = [string[]]@($args)
$DistRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if ([string]::IsNullOrEmpty($env:ERA_EDK_DIR)) {
    $env:ERA_EDK_DIR = Join-Path $DistRoot 'edk'
}
if ([string]::IsNullOrEmpty($env:ERA_STDLIB_DIR)) {
    $env:ERA_STDLIB_DIR = Join-Path $DistRoot 'stdlib'
}
$SrcRoot = Join-Path $DistRoot 'src'
$UdeRoot = Join-Path $DistRoot 'ude'

$SourceFiles = @()
$SourceGlobs = @(
    (Join-Path $SrcRoot 'bytecode\*.cs'),
    (Join-Path $SrcRoot 'loader\*.cs'),
    (Join-Path $SrcRoot 'gc\*.cs'),
    (Join-Path $SrcRoot 'vm\BuiltinPrint.cs'),
    (Join-Path $SrcRoot 'vm\CallFrame.cs'),
    (Join-Path $SrcRoot 'vm\VirtualMachine.cs'),
    (Join-Path $SrcRoot 'compiler\m1\lexer\*.cs'),
    (Join-Path $SrcRoot 'compiler\m1\parser\*.cs'),
    (Join-Path $SrcRoot 'compiler\m1\sema\*.cs'),
    (Join-Path $SrcRoot 'compiler\m1\codegen\*.cs'),
    (Join-Path $UdeRoot 'core\*.cs'),
    (Join-Path $UdeRoot 'lsp\*.cs')
)

foreach ($glob in $SourceGlobs) {
    $matched = Get-ChildItem -Path $glob -File | Sort-Object FullName
    foreach ($item in $matched) {
        $SourceFiles += $item.FullName
    }
}

if (-not ('Era.Ude.Lsp.LspMain' -as [type])) {
    Add-Type -Path $SourceFiles -ErrorAction Stop
}

$code = [Era.Ude.Lsp.LspMain]::RunArgs($cliArgs)
exit $code
'@

    $eraLspPs1 = @'
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'internal\era-lsp.ps1') @args
exit $LASTEXITCODE
'@

    $udeCmd = @'
@echo off
setlocal
set "DIST=%~dp0"
if "%ERA_EDK_DIR%"=="" set "ERA_EDK_DIR=%DIST%edk"
if "%ERA_STDLIB_DIR%"=="" set "ERA_STDLIB_DIR=%DIST%stdlib"
powershell -NoProfile -ExecutionPolicy Bypass -STA -File "%DIST%bin\internal\ude.ps1" %*
exit /b %errorlevel%
'@

    $binEraCmd = @(
        '@echo off',
        'setlocal',
        'for %%I in ("%~dp0..") do set "ERA_BUNDLE_ROOT=%%~fI"',
        'call "%ERA_BUNDLE_ROOT%\era.cmd" %*',
        'exit /b %errorlevel%'
    ) -join "`r`n"

    $binEracCmd = @(
        '@echo off',
        'setlocal',
        'for %%I in ("%~dp0..") do set "ERA_BUNDLE_ROOT=%%~fI"',
        'call "%ERA_BUNDLE_ROOT%\erac.cmd" %*',
        'exit /b %errorlevel%'
    ) -join "`r`n"

    $binUdeCmd = @(
        '@echo off',
        'setlocal',
        'for %%I in ("%~dp0..") do set "ERA_BUNDLE_ROOT=%%~fI"',
        'call "%ERA_BUNDLE_ROOT%\ude.cmd" %*',
        'exit /b %errorlevel%'
    ) -join "`r`n"

    $binEraLspCmd = @(
        '@echo off',
        'setlocal',
        'for %%I in ("%~dp0..") do set "ERA_BUNDLE_ROOT=%%~fI"',
        'call "%ERA_BUNDLE_ROOT%\era-lsp.cmd" %*',
        'exit /b %errorlevel%'
    ) -join "`r`n"

    $binEraSh = @(
        '#!/usr/bin/env bash',
        'set -euo pipefail',
        'SOURCE="${BASH_SOURCE[0]}"',
        'while [ -L "$SOURCE" ]; do',
        '    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
        '    TARGET="$(readlink "$SOURCE")"',
        '    case "$TARGET" in',
        '        /*) SOURCE="$TARGET" ;;',
        '        *) SOURCE="$DIR/$TARGET" ;;',
        '    esac',
        'done',
        'BIN_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
        'DIST_DIR="$(cd -P "$BIN_DIR/.." && pwd)"',
        'exec "$DIST_DIR/era" "$@"'
    ) -join "`n"

    $binEracSh = @(
        '#!/usr/bin/env bash',
        'set -euo pipefail',
        'SOURCE="${BASH_SOURCE[0]}"',
        'while [ -L "$SOURCE" ]; do',
        '    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
        '    TARGET="$(readlink "$SOURCE")"',
        '    case "$TARGET" in',
        '        /*) SOURCE="$TARGET" ;;',
        '        *) SOURCE="$DIR/$TARGET" ;;',
        '    esac',
        'done',
        'BIN_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
        'DIST_DIR="$(cd -P "$BIN_DIR/.." && pwd)"',
        'exec "$DIST_DIR/erac" "$@"'
    ) -join "`n"

    $binEraLspSh = @(
        '#!/usr/bin/env bash',
        'set -euo pipefail',
        'SOURCE="${BASH_SOURCE[0]}"',
        'while [ -L "$SOURCE" ]; do',
        '    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
        '    TARGET="$(readlink "$SOURCE")"',
        '    case "$TARGET" in',
        '        /*) SOURCE="$TARGET" ;;',
        '        *) SOURCE="$DIR/$TARGET" ;;',
        '    esac',
        'done',
        'BIN_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"',
        'DIST_DIR="$(cd -P "$BIN_DIR/.." && pwd)"',
        'exec "$DIST_DIR/era-lsp" "$@"'
    ) -join "`n"

    $setupSrcPs1 = Join-Path $pkgRepoRoot 'scripts\setup.ps1'
    if (Test-Path -LiteralPath $setupSrcPs1) {
        Copy-Item -LiteralPath $setupSrcPs1 -Destination (Join-Path $BinInternalDir 'setup.ps1') -Force
    }

    $setupCmd = @(
        '@echo off',
        'setlocal',
        'set "ERA_NONINTERACTIVE=0"',
        'for %%A in (%*) do (',
        '    if /i "%%~A"=="--non-interactive" set "ERA_NONINTERACTIVE=1"',
        '    if /i "%%~A"=="-NonInteractive" set "ERA_NONINTERACTIVE=1"',
        '    if /i "%%~A"=="--yes" set "ERA_NONINTERACTIVE=1"',
        '    if /i "%%~A"=="-y" set "ERA_NONINTERACTIVE=1"',
        '    if /i "%%~A"=="--help" set "ERA_NONINTERACTIVE=1"',
        '    if /i "%%~A"=="-h" set "ERA_NONINTERACTIVE=1"',
        ')',
        'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0bin\internal\setup.ps1" %*',
        'set "ERA_RC=%errorlevel%"',
        'if "%ERA_NONINTERACTIVE%"=="0" (',
        '    echo %CMDCMDLINE% | findstr /i /c:" /c " >nul 2>&1',
        '    if not errorlevel 1 pause',
        ')',
        'exit /b %ERA_RC%'
    ) -join "`r`n"

    $uninstallCmd = @(
        '@echo off',
        'set "ERA_TMP=%TEMP%"',
        'if "%ERA_TMP%"=="" set "ERA_TMP=%TMP%"',
        'set "ERA_U_ID=%RANDOM%_%RANDOM%"',
        'set "ERA_U_PS1=%ERA_TMP%\era_uninstall_%ERA_U_ID%.ps1"',
        'set "ERA_U_CMD=%ERA_TMP%\era_uninstall_%ERA_U_ID%.cmd"',
        'copy /y "%~dp0bin\internal\setup.ps1" "%ERA_U_PS1%" >nul',
        '(',
        '    echo @echo off',
        '    echo setlocal',
        '    echo cd /d "%ERA_TMP%"',
        '    echo set "ERA_NONINTERACTIVE=0"',
        '    echo for %%%%A in ^(%%*^) do ^(',
        '    echo     if /i "%%%%~A"=="--non-interactive" set "ERA_NONINTERACTIVE=1"',
        '    echo     if /i "%%%%~A"=="-NonInteractive" set "ERA_NONINTERACTIVE=1"',
        '    echo     if /i "%%%%~A"=="--yes" set "ERA_NONINTERACTIVE=1"',
        '    echo     if /i "%%%%~A"=="-y" set "ERA_NONINTERACTIVE=1"',
        '    echo ^)',
        '    echo powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ERA_U_PS1%" --uninstall --dir "%~dp0." %%*',
        '    echo set "ERA_RC=%%errorlevel%%"',
        '    echo del /f /q "%ERA_U_PS1%" ^>nul 2^>^&1',
        '    echo if "%%ERA_NONINTERACTIVE%%"=="0" ^(',
        '    echo     echo %%CMDCMDLINE%% ^| findstr /i /c:" /c " ^>nul 2^>^&1',
        '    echo     if not errorlevel 1 pause',
        '    echo ^)',
        '    echo (goto^) 2^>nul ^& del /f /q "%%~f0" ^>nul 2^>^&1 ^& exit /b %%ERA_RC%%',
        ') > "%ERA_U_CMD%"',
        '"%ERA_U_CMD%" %*'
    ) -join "`r`n"

    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'setup.cmd'), $setupCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'uninstall.cmd'), $uninstallCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinInternalDir 'ude.ps1'), $udePs1 + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinInternalDir 'era-lsp.ps1'), $eraLspInternalPs1 + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinDir 'era-lsp.ps1'), $eraLspPs1 + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinDir 'era.cmd'), $binEraCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinDir 'erac.cmd'), $binEracCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinDir 'ude.cmd'), $binUdeCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinDir 'era-lsp.cmd'), $binEraLspCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinDir 'era'), $binEraSh + "`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinDir 'erac'), $binEracSh + "`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $BinDir 'era-lsp'), $binEraLspSh + "`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'ude.cmd'), $udeCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'era.cmd'), $eraCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'erac.cmd'), $eracCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'era-lsp.cmd'), $eraLspCmd + "`r`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'era'), $eraSh + "`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'erac'), $eracSh + "`n", $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $TargetDir 'era-lsp'), $eraLspSh + "`n", $utf8NoBom)

    if ($Zip.IsPresent) {
        $zipPath = "$TargetDir.zip"
        if (Test-Path -LiteralPath $zipPath) {
            Remove-Item -LiteralPath $zipPath -Force
        }
        Compress-Archive -Path $TargetDir -DestinationPath $zipPath -Force
        Write-Host "Created archive $zipPath"
    }

    Write-Host "Packaged ERA 0.3.0 into $TargetDir"
} finally {
    foreach ($key in $savedEnv.Keys) {
        [System.Environment]::SetEnvironmentVariable($key, $savedEnv[$key], 'Process')
    }
    if ($null -ne $tempDotnetRoot -and (Test-Path -LiteralPath $tempDotnetRoot)) {
        Remove-Item -LiteralPath $tempDotnetRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
