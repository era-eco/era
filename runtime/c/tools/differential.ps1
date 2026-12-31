param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$EraC,

    [string]$CorpusDir = ''
)

$ErrorActionPreference = 'Stop'

$ScriptDir = $PSScriptRoot
$RepoRoot = (Resolve-Path (Join-Path (Join-Path (Join-Path $ScriptDir '..') '..') '..')).Path
$DumpCsScript = Join-Path $ScriptDir 'dump_cs.ps1'

if (-not (Test-Path -LiteralPath $EraC)) {
    throw "era-c binary not found at: $EraC"
}
$EraCPath = (Resolve-Path -LiteralPath $EraC).Path

if (-not (Test-Path -LiteralPath $DumpCsScript)) {
    throw "dump_cs.ps1 not found at: $DumpCsScript"
}

if ([string]::IsNullOrWhiteSpace($CorpusDir)) {
    $CorpusDir = Join-Path (Join-Path (Join-Path $RepoRoot 'runtime') 'c') 'corpus'
}
$GoodDir = Join-Path $CorpusDir 'good'
$BadDir = Join-Path $CorpusDir 'bad'

if (-not (Test-Path -LiteralPath $GoodDir)) {
    throw "Good corpus directory not found: $GoodDir"
}
if (-not (Test-Path -LiteralPath $BadDir)) {
    throw "Bad corpus directory not found: $BadDir"
}

$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Invoke-NativeRaw {
    param(
        [string]$FileName,
        [string[]]$Arguments
    )

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FileName
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true

    if ($PSVersionTable.PSVersion.Major -ge 6) {
        foreach ($arg in $Arguments) {
            [void]$psi.ArgumentList.Add($arg)
        }
    } else {
        $quoted = foreach ($arg in $Arguments) {
            if ($arg -match '[\s"]') { '"' + ($arg -replace '"', '\"') + '"' } else { $arg }
        }
        $psi.Arguments = ($quoted -join ' ')
    }

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    try {
        [void]$proc.Start()
        $msOut = New-Object System.IO.MemoryStream
        $msErr = New-Object System.IO.MemoryStream
        $outTask = $proc.StandardOutput.BaseStream.CopyToAsync($msOut)
        $errTask = $proc.StandardError.BaseStream.CopyToAsync($msErr)
        [System.Threading.Tasks.Task]::WaitAll(@($outTask, $errTask))
        $proc.WaitForExit()

        return @{
            ExitCode    = $proc.ExitCode
            StdOutBytes = $msOut.ToArray()
            StdErrBytes = $msErr.ToArray()
            StdErrText  = $Utf8NoBom.GetString($msErr.ToArray())
        }
    } finally {
        $proc.Dispose()
    }
}

function Find-FirstDiff {
    param(
        [byte[]]$Expected,
        [byte[]]$Actual
    )

    $minLen = [Math]::Min($Expected.Length, $Actual.Length)
    $diffByte = -1
    $lineNum = 1
    for ($i = 0; $i -lt $minLen; $i++) {
        if ($Expected[$i] -ne $Actual[$i]) {
            $diffByte = $i
            break
        }
        if ($Expected[$i] -eq 0x0A) {
            $lineNum++
        }
    }

    if ($diffByte -eq -1 -and $Expected.Length -eq $Actual.Length) {
        return $null
    }

    if ($diffByte -eq -1) {
        $diffByte = $minLen
    }

    $expLines = $Utf8NoBom.GetString($Expected) -split "`n"
    $actLines = $Utf8NoBom.GetString($Actual) -split "`n"
    $lineIdx = $lineNum - 1
    $expLine = if ($lineIdx -lt $expLines.Length) { $expLines[$lineIdx] } else { '<EOF>' }
    $actLine = if ($lineIdx -lt $actLines.Length) { $actLines[$lineIdx] } else { '<EOF>' }

    return "byte offset $diffByte (line $lineNum, len cs=$($Expected.Length) vs c=$($Actual.Length))`n  cs: $expLine`n  c:  $actLine"
}

$goodFiles = @(Get-ChildItem -LiteralPath $GoodDir -Filter '*.erab' -File | Sort-Object Name)
$badFiles = @(Get-ChildItem -LiteralPath $BadDir -Filter '*.erab' -File | Sort-Object Name)

if ($goodFiles.Count -eq 0) {
    throw "No .erab files found in $GoodDir"
}
if ($badFiles.Count -eq 0) {
    throw "No .erab files found in $BadDir"
}

Write-Host "Running differential comparison against: $EraCPath"
Write-Host "Corpus: $($goodFiles.Count) good files, $($badFiles.Count) bad files"
Write-Host ""

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ('era_diff_' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

$goodPass = 0
$goodFail = 0
$badPass = 0
$badFail = 0

try {
    $csOutFile = Join-Path $tempDir 'cs_dump.txt'

    # 1. Good corpus: both must accept, and dump output must match byte-for-byte
    $firstGoodCheckedStandalone = $false
    foreach ($file in $goodFiles) {
        if (Test-Path -LiteralPath $csOutFile) {
            Remove-Item -LiteralPath $csOutFile -Force
        }

        $csErr = (& $DumpCsScript -Path $file.FullName -OutFile $csOutFile 2>&1 | Out-String).Trim()
        $csExit = $LASTEXITCODE

        $cDump = Invoke-NativeRaw -FileName $EraCPath -Arguments @('dump', $file.FullName)
        $cVal = Invoke-NativeRaw -FileName $EraCPath -Arguments @('validate', $file.FullName)

        if ($csExit -ne 0) {
            Write-Host "FAIL [good] $($file.Name): dump_cs.ps1 rejected (exit=$csExit): $csErr"
            $goodFail++
            continue
        }
        if ($cDump.ExitCode -ne 0) {
            Write-Host "FAIL [good] $($file.Name): era-c dump rejected (exit=$($cDump.ExitCode)): $($cDump.StdErrText.Trim())"
            $goodFail++
            continue
        }
        if ($cDump.StdErrBytes.Length -ne 0) {
            Write-Host "FAIL [good] $($file.Name): era-c dump wrote to stderr on success: $($cDump.StdErrText.Trim())"
            $goodFail++
            continue
        }
        if ($cVal.ExitCode -ne 0 -or $cVal.StdOutBytes.Length -ne 0 -or $cVal.StdErrBytes.Length -ne 0) {
            Write-Host "FAIL [good] $($file.Name): era-c validate failed (exit=$($cVal.ExitCode), stdout=$($cVal.StdOutBytes.Length)B, stderr=$($cVal.StdErrText.Trim()))"
            $goodFail++
            continue
        }

        $csBytes = [System.IO.File]::ReadAllBytes($csOutFile)
        $diff = Find-FirstDiff -Expected $csBytes -Actual $cDump.StdOutBytes
        if ($null -ne $diff) {
            Write-Host "FAIL [good] $($file.Name): output mismatch at $diff"
            $goodFail++
            continue
        }

        # Also verify standalone subprocess stdout of dump_cs.ps1 once
        if (-not $firstGoodCheckedStandalone) {
            $firstGoodCheckedStandalone = $true
            $psHost = if ($PSVersionTable.PSVersion.Major -ge 6) { 'pwsh' } else { 'powershell.exe' }
            $subRes = Invoke-NativeRaw -FileName $psHost -Arguments @('-NoProfile', '-File', $DumpCsScript, $file.FullName)
            if ($subRes.ExitCode -ne 0) {
                Write-Host "FAIL [good/standalone] $($file.Name): standalone dump_cs.ps1 failed (exit=$($subRes.ExitCode)): $($subRes.StdErrText.Trim())"
                $goodFail++
                continue
            }
            $subDiff = Find-FirstDiff -Expected $subRes.StdOutBytes -Actual $cDump.StdOutBytes
            if ($null -ne $subDiff) {
                Write-Host "FAIL [good/standalone] $($file.Name): standalone stdout mismatch at $subDiff"
                $goodFail++
                continue
            }
        }

        $goodPass++
    }

    # 2. Bad corpus: both must reject (exit 1, empty stdout)
    $firstBadCheckedStandalone = $false
    foreach ($file in $badFiles) {
        if (Test-Path -LiteralPath $csOutFile) {
            Remove-Item -LiteralPath $csOutFile -Force
        }

        & $DumpCsScript -Path $file.FullName -OutFile $csOutFile -QuietErrors | Out-Null
        $csExit = $LASTEXITCODE

        $cDump = Invoke-NativeRaw -FileName $EraCPath -Arguments @('dump', $file.FullName)
        $cVal = Invoke-NativeRaw -FileName $EraCPath -Arguments @('validate', $file.FullName)

        if ($csExit -eq 0) {
            Write-Host "FAIL [bad]  $($file.Name): dump_cs.ps1 unexpectedly ACCEPTED bad file"
            $badFail++
            continue
        }
        if ($file.Name -eq 'bad_119_version_minor_1_8.erab' -and
            (-not $cDump.StdErrText.Contains('Unsupported .erab version 1.8.') -or
             -not $cVal.StdErrText.Contains('Unsupported .erab version 1.8.'))) {
            Write-Host "FAIL [bad] $($file.Name) expected an unsupported version diagnostic"
            $badFail++
            continue
        }
        if ($file.Name -like 'v17_*.erab') {
            # A failure at the wrong instruction can mask a validator regression.
            $module = [Era.M1.Loader.ErabReader]::Read($file.FullName)
            $diag = $null
            if ([Era.M1.Loader.ErabValidator]::TryValidate($module, [ref]$diag)) {
                throw "Expected an invalid v1.7 instruction in $($file.Name)"
            }
            $first = $diag[0]
            $location = "[$($first.Code)] Invalid instruction in function $($first.FunctionIndex) at ip $($first.InstructionIp):"
            if (-not $cDump.StdErrText.Contains($location) -or -not $cVal.StdErrText.Contains($location)) {
                Write-Host "FAIL [bad] $($file.Name) expected $location dump=$($cDump.StdErrText) validate=$($cVal.StdErrText)"
                $badFail++
                continue
            }
        }
        if ($cDump.ExitCode -ne 1) {
            Write-Host "FAIL [bad]  $($file.Name): era-c dump exited with $($cDump.ExitCode) (expected 1); stderr=$($cDump.StdErrText.Trim())"
            $badFail++
            continue
        }
        if ($cDump.StdOutBytes.Length -ne 0) {
            Write-Host "FAIL [bad]  $($file.Name): era-c dump wrote $($cDump.StdOutBytes.Length) bytes to stdout on rejection"
            $badFail++
            continue
        }
        if ([string]::IsNullOrWhiteSpace($cDump.StdErrText)) {
            Write-Host "FAIL [bad]  $($file.Name): era-c dump produced empty stderr on rejection"
            $badFail++
            continue
        }
        if ($cVal.ExitCode -ne 1 -or $cVal.StdOutBytes.Length -ne 0 -or [string]::IsNullOrWhiteSpace($cVal.StdErrText)) {
            Write-Host "FAIL [bad]  $($file.Name): era-c validate disagreed (exit=$($cVal.ExitCode), stdout=$($cVal.StdOutBytes.Length)B, stderr=$($cVal.StdErrText.Trim()))"
            $badFail++
            continue
        }

        if (-not $firstBadCheckedStandalone) {
            $firstBadCheckedStandalone = $true
            $psHost = if ($PSVersionTable.PSVersion.Major -ge 6) { 'pwsh' } else { 'powershell.exe' }
            $subBad = Invoke-NativeRaw -FileName $psHost -Arguments @('-NoProfile', '-File', $DumpCsScript, $file.FullName)
            if ($subBad.ExitCode -ne 1 -or $subBad.StdOutBytes.Length -ne 0 -or [string]::IsNullOrWhiteSpace($subBad.StdErrText)) {
                Write-Host "FAIL [bad/standalone] $($file.Name): standalone dump_cs.ps1 bad-file contract mismatch (exit=$($subBad.ExitCode), stdout=$($subBad.StdOutBytes.Length)B)"
                $badFail++
                continue
            }
        }

        $badPass++
    }
} finally {
    Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}

$totalPass = $goodPass + $badPass
$totalFail = $goodFail + $badFail

Write-Host ""
Write-Host "=== Differential Check Summary ==="
Write-Host "Good files: $goodPass/$($goodFiles.Count) passed ($goodFail failed)"
Write-Host "Bad files:  $badPass/$($badFiles.Count) passed ($badFail failed)"
Write-Host "Total:      $totalPass passed, $totalFail failed"

if ($totalFail -gt 0) {
    exit 1
}
exit 0
