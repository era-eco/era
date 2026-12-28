$ErrorActionPreference = 'Stop'

$InstallDir = ''
$Uninstall = $false
$SkipUserEnv = $false
$NoShortcut = $false
$NonInteractive = $false
$ShowHelp = $false

$rawArgs = [string[]]@($args)
for ($i = 0; $i -lt $rawArgs.Length; $i++) {
    $a = $rawArgs[$i]
    switch -Regex ($a) {
        '^(--dir|-InstallDir|-d)$' {
            if ($i + 1 -ge $rawArgs.Length) { throw "Missing value after $a" }
            $i++
            $InstallDir = $rawArgs[$i]
        }
        '^(--dir=|-InstallDir=)(.+)$' {
            $InstallDir = $Matches[2]
        }
        '^(--uninstall|-Uninstall|-u)$' {
            $Uninstall = $true
        }
        '^(--no-env|--no-modify-path|-SkipUserEnv)$' {
            $SkipUserEnv = $true
        }
        '^(--no-shortcut|-NoShortcut)$' {
            $NoShortcut = $true
        }
        '^(--non-interactive|--yes|-NonInteractive|-y)$' {
            $NonInteractive = $true
        }
        '^(--help|-Help|-h|/\?)$' {
            $ShowHelp = $true
        }
        default {
            throw "Unknown option: $a (run setup.cmd --help for usage)"
        }
    }
}

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\Era'
    } else {
        $InstallDir = 'C:\Era\edk'
    }
}
$InstallDir = [System.IO.Path]::GetFullPath($InstallDir).TrimEnd('\')

if ($ShowHelp) {
    Write-Host 'ERA Setup (Windows)'
    Write-Host ''
    Write-Host 'Usage:'
    Write-Host '  setup.cmd [--dir <path>] [--no-env] [--no-shortcut] [--non-interactive]'
    Write-Host '  setup.cmd --uninstall [--dir <path>] [--no-env] [--non-interactive]'
    Write-Host ''
    Write-Host "Default install directory: $InstallDir"
    exit 0
}

function Remove-PathEntry([string]$pathValue, [string]$targetEntry) {
    if ([string]::IsNullOrWhiteSpace($pathValue)) { return '' }
    $normTarget = $targetEntry.Trim().TrimEnd('\')
    $kept = New-Object System.Collections.Generic.List[string]
    foreach ($part in ($pathValue -split ';')) {
        $trimmed = $part.Trim()
        if ([string]::IsNullOrEmpty($trimmed)) { continue }
        $normPart = $trimmed.TrimEnd('\')
        if (-not $normPart.Equals($normTarget, [System.StringComparison]::OrdinalIgnoreCase)) {
            $kept.Add($trimmed)
        }
    }
    return ($kept -join ';')
}

function Add-PathEntry([string]$pathValue, [string]$targetEntry) {
    $cleaned = Remove-PathEntry -pathValue $pathValue -targetEntry $targetEntry
    if ([string]::IsNullOrEmpty($cleaned)) { return $targetEntry }
    return "$cleaned;$targetEntry"
}

$desktopPath = [System.Environment]::GetFolderPath('Desktop')
$shortcutPath = if (-not [string]::IsNullOrWhiteSpace($desktopPath)) { Join-Path $desktopPath 'ERA UDE.lnk' } else { '' }

if ($Uninstall) {
    Write-Host "=== Uninstalling ERA from $InstallDir ==="
    $tempWork = if (-not [string]::IsNullOrWhiteSpace($env:TEMP)) { $env:TEMP } else { [System.IO.Path]::GetTempPath() }
    Set-Location -LiteralPath $tempWork

    if (-not $SkipUserEnv) {
        $binEntry = Join-Path $InstallDir 'bin'
        $curUserPath = [System.Environment]::GetEnvironmentVariable('Path', 'User')
        $newUserPath = Remove-PathEntry -pathValue $curUserPath -targetEntry $binEntry
        if ($newUserPath -ne ($curUserPath -as [string])) {
            [System.Environment]::SetEnvironmentVariable('Path', $newUserPath, 'User')
            Write-Host "Removed $binEntry from User PATH."
        }
        $curEdk = [System.Environment]::GetEnvironmentVariable('ERA_EDK_DIR', 'User')
        $expectedEdk = (Join-Path $InstallDir 'edk').TrimEnd('\')
        if (-not [string]::IsNullOrWhiteSpace($curEdk) -and $curEdk.Trim().TrimEnd('\').Equals($expectedEdk, [System.StringComparison]::OrdinalIgnoreCase)) {
            [System.Environment]::SetEnvironmentVariable('ERA_EDK_DIR', $null, 'User')
            Write-Host 'Cleared User ERA_EDK_DIR.'
        }
        $uninstRegKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AISDOP.Era.EDK'
        if (Test-Path -LiteralPath $uninstRegKey) {
            Remove-Item -LiteralPath $uninstRegKey -Recurse -Force -ErrorAction SilentlyContinue
            Write-Host 'Removed ERA entry from Windows Installed Apps.'
        }
    }

    if (-not $NoShortcut -and -not [string]::IsNullOrEmpty($shortcutPath) -and (Test-Path -LiteralPath $shortcutPath)) {
        Remove-Item -LiteralPath $shortcutPath -Force -ErrorAction SilentlyContinue
        Write-Host 'Removed ERA UDE Desktop shortcut.'
    }

    if (Test-Path -LiteralPath $InstallDir) {
        Remove-Item -LiteralPath $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath $InstallDir) {
            Start-Process -FilePath 'cmd.exe' -ArgumentList "/c ping 127.0.0.1 -n 2 >nul & rmdir /s /q `"$InstallDir`"" -WindowStyle Hidden | Out-Null
        }
        Write-Host "Removed $InstallDir."
    } else {
        Write-Host "Nothing to remove at $InstallDir."
    }

    Write-Host 'ERA uninstall complete.'
    exit 0
}

Write-Host '=== ERA Development Kit (EDK) Setup ==='

# Locate bundle source: either running inside an extracted bundle (<root>\bin\internal\setup.ps1 or <root>\setup.ps1)
# or placed next to an era-*-win-x64.zip archive.
$scriptDir = $PSScriptRoot
$candidateRoots = @(
    $scriptDir,
    (Split-Path -Parent $scriptDir),
    (Split-Path -Parent (Split-Path -Parent $scriptDir))
)

$sourceBundle = $null
foreach ($cand in $candidateRoots) {
    if (-not [string]::IsNullOrWhiteSpace($cand) -and
        (Test-Path -LiteralPath (Join-Path $cand 'edk\edk-release.json')) -and
        (Test-Path -LiteralPath (Join-Path $cand 'era.cmd'))) {
        $sourceBundle = [System.IO.Path]::GetFullPath($cand).TrimEnd('\')
        break
    }
}

$tempExtractDir = $null
try {
    if ($null -eq $sourceBundle) {
        $zipMatch = Get-ChildItem -LiteralPath $scriptDir -Filter 'era-*-win-x64.zip' -File -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1
        if ($null -eq $zipMatch) {
            throw "Could not find an extracted ERA bundle or 'era-*-win-x64.zip' next to $scriptDir."
        }
        Write-Host "Unblocking and extracting $($zipMatch.Name)..."
        Unblock-File -LiteralPath $zipMatch.FullName -ErrorAction SilentlyContinue
        $tempExtractDir = Join-Path ([System.IO.Path]::GetTempPath()) ('era-setup-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $tempExtractDir -Force | Out-Null
        Expand-Archive -LiteralPath $zipMatch.FullName -DestinationPath $tempExtractDir -Force
        $inner = Get-ChildItem -LiteralPath $tempExtractDir -Directory | Select-Object -First 1
        if ($null -ne $inner -and (Test-Path -LiteralPath (Join-Path $inner.FullName 'edk\edk-release.json'))) {
            $sourceBundle = $inner.FullName.TrimEnd('\')
        } elseif (Test-Path -LiteralPath (Join-Path $tempExtractDir 'edk\edk-release.json')) {
            $sourceBundle = $tempExtractDir.TrimEnd('\')
        } else {
            throw "Archive $($zipMatch.Name) did not contain a valid ERA bundle."
        }
    }

    Write-Host "Target directory: $InstallDir"

    if (-not $sourceBundle.Equals($InstallDir, [System.StringComparison]::OrdinalIgnoreCase)) {
        $parentDir = Split-Path -Parent $InstallDir
        if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path -LiteralPath $parentDir)) {
            New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
        }
        if (Test-Path -LiteralPath $InstallDir) {
            Remove-Item -LiteralPath $InstallDir -Recurse -Force
        }
        New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
        Copy-Item -Path (Join-Path $sourceBundle '*') -Destination $InstallDir -Recurse -Force
    } else {
        Write-Host 'Configuring ERA in place...'
    }

    Get-ChildItem -LiteralPath $InstallDir -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object {
        Unblock-File -LiteralPath $_.FullName -ErrorAction SilentlyContinue
    }

    $binDir = Join-Path $InstallDir 'bin'
    $edkDir = Join-Path $InstallDir 'edk'

    if (-not $SkipUserEnv) {
        $curUserPath = [System.Environment]::GetEnvironmentVariable('Path', 'User')
        $updatedPath = Add-PathEntry -pathValue $curUserPath -targetEntry $binDir
        [System.Environment]::SetEnvironmentVariable('Path', $updatedPath, 'User')
        [System.Environment]::SetEnvironmentVariable('ERA_EDK_DIR', $edkDir, 'User')
        $env:Path = Add-PathEntry -pathValue $env:Path -targetEntry $binDir
        $env:ERA_EDK_DIR = $edkDir
        Write-Host "Added $binDir to User PATH and set ERA_EDK_DIR."

        $uninstRegKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AISDOP.Era.EDK'
        try {
            New-Item -Path $uninstRegKey -Force | Out-Null
            Set-ItemProperty -LiteralPath $uninstRegKey -Name 'DisplayName' -Value 'ERA Development Kit (EDK)'
            Set-ItemProperty -LiteralPath $uninstRegKey -Name 'DisplayVersion' -Value '0.3.0'
            Set-ItemProperty -LiteralPath $uninstRegKey -Name 'Publisher' -Value 'AISDOP'
            Set-ItemProperty -LiteralPath $uninstRegKey -Name 'URLInfoAbout' -Value 'https://era.aimat-aisdop.workers.dev'
            Set-ItemProperty -LiteralPath $uninstRegKey -Name 'InstallLocation' -Value $InstallDir
            $icoReg = Join-Path $InstallDir 'assets\icons\era-file.ico'
            if (Test-Path -LiteralPath $icoReg) {
                Set-ItemProperty -LiteralPath $uninstRegKey -Name 'DisplayIcon' -Value $icoReg
            }
            $uninstCmdPath = Join-Path $InstallDir 'uninstall.cmd'
            Set-ItemProperty -LiteralPath $uninstRegKey -Name 'UninstallString' -Value "`"$uninstCmdPath`""
            Set-ItemProperty -LiteralPath $uninstRegKey -Name 'QuietUninstallString' -Value "`"$uninstCmdPath`" --non-interactive"
            Set-ItemProperty -LiteralPath $uninstRegKey -Name 'NoModify' -Type DWord -Value 1
            Set-ItemProperty -LiteralPath $uninstRegKey -Name 'NoRepair' -Type DWord -Value 1
        } catch {
            Write-Host "Note: Could not register Installed Apps entry ($($_.Exception.Message))"
        }
    }

    if (-not $NoShortcut -and -not [string]::IsNullOrEmpty($shortcutPath)) {
        $udeCmdPath = Join-Path $InstallDir 'ude.cmd'
        if (Test-Path -LiteralPath $udeCmdPath) {
            try {
                $wsh = New-Object -ComObject WScript.Shell
                $lnk = $wsh.CreateShortcut($shortcutPath)
                $lnk.TargetPath = $udeCmdPath
                $lnk.WorkingDirectory = $InstallDir
                $lnk.Description = 'ERA Development Environment (UDE)'
                $icoPath = Join-Path $InstallDir 'assets\icons\era-file.ico'
                if (Test-Path -LiteralPath $icoPath) {
                    $lnk.IconLocation = $icoPath
                }
                $lnk.Save()
                Write-Host "Created Desktop shortcut: $shortcutPath"
            } catch {
                Write-Host "Note: Skipped Desktop shortcut ($($_.Exception.Message))"
            }
        }
    }

    # Optional VS Code extension auto-install if a .vsix was placed alongside the bundle or in tools/
    $vsixCandidate = @(
        (Get-ChildItem -LiteralPath $InstallDir -Filter 'era-language-ude-*.vsix' -File -ErrorAction SilentlyContinue),
        (Get-ChildItem -LiteralPath (Join-Path $InstallDir 'tools') -Filter 'era-language-ude-*.vsix' -File -ErrorAction SilentlyContinue),
        (Get-ChildItem -LiteralPath $scriptDir -Filter 'era-language-ude-*.vsix' -File -ErrorAction SilentlyContinue)
    ) | Where-Object { $null -ne $_ } | Select-Object -First 1

    if ($null -ne $vsixCandidate) {
        $codePath = $null
        $codeCli = Get-Command 'code.cmd' -ErrorAction SilentlyContinue
        if ($null -ne $codeCli) { $codePath = $codeCli.Source }
        if ([string]::IsNullOrEmpty($codePath) -and -not [string]::IsNullOrEmpty($env:LOCALAPPDATA)) {
            $candCode = Join-Path $env:LOCALAPPDATA 'Programs\Microsoft VS Code\bin\code.cmd'
            if (Test-Path -LiteralPath $candCode) { $codePath = $candCode }
        }
        if ([string]::IsNullOrEmpty($codePath) -and -not [string]::IsNullOrEmpty($env:ProgramFiles)) {
            $candCode = Join-Path $env:ProgramFiles 'Microsoft VS Code\bin\code.cmd'
            if (Test-Path -LiteralPath $candCode) { $codePath = $candCode }
        }
        if (-not [string]::IsNullOrEmpty($codePath)) {
            Write-Host "Installing VS Code extension ($($vsixCandidate.Name))..."
            & $codePath --install-extension $vsixCandidate.FullName --force | Out-Null
        }
    }

    # Verify the installed CLI works cleanly
    $installedEra = Join-Path $binDir 'era.cmd'
    if (-not (Test-Path -LiteralPath $installedEra)) {
        throw "Expected launcher missing: $installedEra"
    }

    Write-Host ''
    Write-Host 'Verifying installation...'
    $verOut = (& $installedEra --version | Out-String).Trim()
    if ($LASTEXITCODE -ne 0) { throw "Verification failed: era --version exited $LASTEXITCODE" }
    Write-Host "  Version : $verOut"
    & $installedEra sdk
    if ($LASTEXITCODE -ne 0) { throw "Verification failed: era sdk exited $LASTEXITCODE" }

    Write-Host ''
    Write-Host '=========================================================='
    Write-Host '  ERA Setup Complete!'
    Write-Host "  Installed at : $InstallDir"
    Write-Host "  Learn Guide  : $(Join-Path $InstallDir 'docs\BEGINNERS_GUIDE.md')"
    Write-Host "  Trial Kit    : $(Join-Path $InstallDir 'examples\trial\TRIAL_GUIDE.md')"
    Write-Host ''
    Write-Host '  Open a NEW PowerShell or Command Prompt window and run:'
    Write-Host '    era --version'
    Write-Host "    era run `"$(Join-Path $InstallDir 'examples\hello_era.era')`""
    Write-Host '    ude'
    $runningVsCode = Get-Process -Name 'Code' -ErrorAction SilentlyContinue
    if ($null -ne $runningVsCode) {
        Write-Host ''
        Write-Host '  IMPORTANT: Visual Studio Code is currently open!'
        Write-Host '  Close all VS Code windows and reopen VS Code once so its'
        Write-Host '  integrated terminal loads the updated PATH for "era".'
    }
    Write-Host "  (To uninstall later, use Windows Settings -> Installed Apps or $(Join-Path $InstallDir 'uninstall.cmd'))"
    Write-Host '=========================================================='
} finally {
    if ($null -ne $tempExtractDir -and (Test-Path -LiteralPath $tempExtractDir)) {
        Remove-Item -LiteralPath $tempExtractDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
