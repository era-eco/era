param(
    [long]$MaxSteps = 500000000,
    [int]$Warmups = 3,
    [int]$Runs = 7
)

$ErrorActionPreference = 'Stop'

if ($MaxSteps -le 0) {
    throw "MaxSteps must be positive (got $MaxSteps)."
}
if ($Warmups -lt 0) {
    throw "Warmups must be non-negative (got $Warmups)."
}
if ($Runs -le 0) {
    throw "Runs must be positive (got $Runs)."
}

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($env:ERA_STDLIB_DIR)) {
    $env:ERA_STDLIB_DIR = Join-Path $RepoRoot 'stdlib'
}

function Quote-Arg {
    param([string]$Arg)
    if ([string]::IsNullOrEmpty($Arg)) {
        return '""'
    }
    if ($Arg -notmatch '[\s"]') {
        return $Arg
    }
    $escaped = $Arg -replace '(\\*)"', '$1$1\"'
    $escaped = $escaped -replace '(\\+)$', '$1$1'
    return '"' + $escaped + '"'
}

function Join-Args {
    param([string[]]$ArgList)
    if ($null -eq $ArgList -or $ArgList.Count -eq 0) {
        return ''
    }
    return (($ArgList | ForEach-Object { Quote-Arg $_ }) -join ' ')
}

function Resolve-DotnetHost {
    if (-not [string]::IsNullOrWhiteSpace($env:DOTNET_HOST_PATH) -and (Test-Path -LiteralPath $env:DOTNET_HOST_PATH)) {
        return $env:DOTNET_HOST_PATH
    }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -ne $cmd -and -not [string]::IsNullOrWhiteSpace($cmd.Source)) {
        return $cmd.Source
    }
    $defaultWin = Join-Path ${env:ProgramFiles} 'dotnet\dotnet.exe'
    if (Test-Path -LiteralPath $defaultWin) {
        return $defaultWin
    }
    return $null
}

function Invoke-ProcessCaptured {
    param(
        [string]$FileName,
        [string[]]$Arguments,
        [string]$WorkingDirectory,
        [bool]$ViaComSpec = $false
    )

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    if ($ViaComSpec) {
        $comspec = $env:ComSpec
        if ([string]::IsNullOrWhiteSpace($comspec)) {
            $comspec = 'cmd.exe'
        }
        $psi.FileName = $comspec
        $inner = Quote-Arg $FileName
        $joined = Join-Args $Arguments
        if (-not [string]::IsNullOrEmpty($joined)) {
            $inner = "$inner $joined"
        }
        $psi.Arguments = "/c `"$inner`""
    } else {
        $psi.FileName = $FileName
        $psi.Arguments = Join-Args $Arguments
    }

    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi

    try {
        if (-not $proc.Start()) {
            throw "Failed to start $FileName"
        }
        $stdErrTask = $proc.StandardError.ReadToEndAsync()
        $stdOut = $proc.StandardOutput.ReadToEnd()
        $stdErr = $stdErrTask.GetAwaiter().GetResult()
        $proc.WaitForExit()
        $sw.Stop()

        return [pscustomobject]@{
            ExitCode  = $proc.ExitCode
            StdOut    = $stdOut
            StdErr    = $stdErr
            ElapsedMs = $sw.Elapsed.TotalMilliseconds
        }
    } finally {
        $proc.Dispose()
    }
}

function Test-ToolCandidate {
    param(
        [hashtable]$Candidate,
        [string]$WorkingDirectory
    )

    try {
        $res = Invoke-ProcessCaptured -FileName $Candidate.FileName -Arguments $Candidate.PrefixArgs -WorkingDirectory $WorkingDirectory -ViaComSpec $Candidate.ViaComSpec
        if ($res.ExitCode -eq 2 -and
            $res.StdErr -match 'Usage:' -and
            $res.StdErr -notmatch 'FileLoadException|0x800711C7|Application Control') {
            return $true
        }
        return $false
    } catch {
        return $false
    }
}

function Resolve-EraTool {
    param(
        [ValidateSet('erac', 'era')]
        [string]$ToolName,
        [string]$RootDir
    )

    $dotnet = Resolve-DotnetHost
    $isCompiler = ($ToolName -eq 'erac')
    $dllName = if ($isCompiler) { 'Era.Compiler.dll' } else { 'Era.Vm.dll' }
    $rcName = if ($isCompiler) { 'Era.Compiler.runtimeconfig.json' } else { 'Era.Vm.runtimeconfig.json' }
    $apphostExe = if ($isCompiler) { 'Era.Compiler.exe' } else { 'Era.Vm.exe' }
    $legacyExe = if ($isCompiler) { 'erac.exe' } else { 'era.exe' }
    $cmdName = if ($isCompiler) { 'erac.cmd' } else { 'era.cmd' }
    $projRel = if ($isCompiler) { 'compiler\m1' } else { 'vm' }

    $candidates = New-Object System.Collections.Generic.List[hashtable]

    if (-not [string]::IsNullOrWhiteSpace($env:ERA_M1_BIN_DIR) -and (Test-Path -LiteralPath $env:ERA_M1_BIN_DIR)) {
        $envDll = Join-Path $env:ERA_M1_BIN_DIR $dllName
        $envRc = Join-Path $env:ERA_M1_BIN_DIR $rcName
        if ($null -ne $dotnet -and (Test-Path -LiteralPath $envDll) -and (Test-Path -LiteralPath $envRc)) {
            $candidates.Add(@{ Label = "dotnet $envDll"; FileName = $dotnet; PrefixArgs = @($envDll); ViaComSpec = $false })
        }
        $envApp = Join-Path $env:ERA_M1_BIN_DIR $apphostExe
        if (Test-Path -LiteralPath $envApp) {
            $candidates.Add(@{ Label = $envApp; FileName = $envApp; PrefixArgs = @(); ViaComSpec = $false })
        }
        $envLeg = Join-Path $env:ERA_M1_BIN_DIR $legacyExe
        if (Test-Path -LiteralPath $envLeg) {
            $candidates.Add(@{ Label = $envLeg; FileName = $envLeg; PrefixArgs = @(); ViaComSpec = $false })
        }
    }

    if ($null -ne $dotnet) {
        $dllDirs = @(
            (Join-Path $RootDir "$projRel\bin\Release\net10.0"),
            (Join-Path $RootDir "tests\m1\bin\Release\net10.0"),
            (Join-Path $RootDir "$projRel\bin\Debug\net10.0")
        )
        foreach ($dir in $dllDirs) {
            $dllPath = Join-Path $dir $dllName
            $rcPath = Join-Path $dir $rcName
            if ((Test-Path -LiteralPath $dllPath) -and (Test-Path -LiteralPath $rcPath)) {
                $candidates.Add(@{ Label = "dotnet $dllPath"; FileName = $dotnet; PrefixArgs = @($dllPath); ViaComSpec = $false })
            }
        }
    }

    $buildExe = Join-Path $RootDir "build\m1\$legacyExe"
    if (Test-Path -LiteralPath $buildExe) {
        $candidates.Add(@{ Label = $buildExe; FileName = $buildExe; PrefixArgs = @(); ViaComSpec = $false })
    }

    $cmdPath = Join-Path $RootDir $cmdName
    if (Test-Path -LiteralPath $cmdPath) {
        $candidates.Add(@{ Label = "$cmdPath (Add-Type PowerShell fallback)"; FileName = $cmdPath; PrefixArgs = @(); ViaComSpec = $true })
    }

    foreach ($cand in $candidates) {
        if (Test-ToolCandidate -Candidate $cand -WorkingDirectory $RootDir) {
            return $cand
        }
    }

    throw "Could not find working runner for '$ToolName'."
}

function Invoke-ResolvedTool {
    param(
        [hashtable]$Tool,
        [string[]]$ToolArgs,
        [string]$WorkingDirectory
    )

    $allArgs = @()
    if ($null -ne $Tool.PrefixArgs -and $Tool.PrefixArgs.Count -gt 0) {
        $allArgs += $Tool.PrefixArgs
    }
    if ($null -ne $ToolArgs -and $ToolArgs.Count -gt 0) {
        $allArgs += $ToolArgs
    }
    return Invoke-ProcessCaptured -FileName $Tool.FileName -Arguments $allArgs -WorkingDirectory $WorkingDirectory -ViaComSpec $Tool.ViaComSpec
}

function Get-Median {
    param([double[]]$Values)
    $sorted = @($Values | Sort-Object)
    $mid = [int][Math]::Floor($sorted.Count / 2)
    return $sorted[$mid]
}

$compiler = Resolve-EraTool -ToolName 'erac' -RootDir $RepoRoot
$vm = Resolve-EraTool -ToolName 'era' -RootDir $RepoRoot

$cpuName = (Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0').ProcessorNameString.Trim()
$osVersion = [System.Environment]::OSVersion.VersionString
$cpuCount = [System.Environment]::ProcessorCount
$psVer = $PSVersionTable.PSVersion.ToString()
$dotnetExe = Resolve-DotnetHost
$dotnetVer = if ($null -ne $dotnetExe) { (& $dotnetExe --version 2>$null) } else { 'unavailable' }

Write-Host "=== ERA M0 Benchmark Suite (Windows) ==="
Write-Host "RepoRoot: $RepoRoot"
Write-Host "CPU: $cpuName ($cpuCount logical processors)"
Write-Host "OS: $osVersion"
Write-Host "PowerShell: $psVer | .NET SDK: $dotnetVer"
Write-Host "Compiler runner: $($compiler.Label)"
Write-Host "VM runner: $($vm.Label)"
Write-Host "Method: compile once, $Warmups warm-ups + $Runs measured runs, --max-steps $MaxSteps"
Write-Host ""

$benchmarks = @(
    'integer_loop',
    'fib30',
    'list_growth',
    'string_ops',
    'matrix_mul',
    'gc_stress'
)

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("era_bench_" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

$results = New-Object System.Collections.Generic.List[psobject]

try {
    foreach ($name in $benchmarks) {
        $srcPath = Join-Path $PSScriptRoot "$name.era"
        if (-not (Test-Path -LiteralPath $srcPath)) {
            throw "Missing benchmark source: $srcPath"
        }
        $erabPath = Join-Path $tempDir "$name.erab"

        $compRes = Invoke-ResolvedTool -Tool $compiler -ToolArgs @($srcPath, '-o', $erabPath) -WorkingDirectory $RepoRoot
        if ($compRes.ExitCode -ne 0) {
            throw "Compilation failed for $name (exit $($compRes.ExitCode)): $($compRes.StdErr)"
        }

        $expectedLine1 = $null
        for ($w = 1; $w -le $Warmups; $w++) {
            $warmRes = Invoke-ResolvedTool -Tool $vm -ToolArgs @('--max-steps', "$MaxSteps", $erabPath) -WorkingDirectory $RepoRoot
            if ($warmRes.ExitCode -ne 0) {
                throw "Warm-up $w failed for $name (exit $($warmRes.ExitCode)): $($warmRes.StdErr)"
            }
            $lines = @($warmRes.StdOut -split "\r?\n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
            if ($lines.Count -lt 2) {
                throw "Expected at least 2 output lines from $name warm-up $w, got: $($warmRes.StdOut)"
            }
            if ($null -eq $expectedLine1) {
                $expectedLine1 = $lines[0]
            } elseif ($lines[0] -ne $expectedLine1) {
                throw "Non-deterministic Line 1 output in $name warm-up ${w}: expected '$expectedLine1', got '$($lines[0])'"
            }
        }

        $internalReadings = New-Object System.Collections.Generic.List[double]
        $wallReadingsMs = New-Object System.Collections.Generic.List[double]

        for ($r = 1; $r -le $Runs; $r++) {
            $runRes = Invoke-ResolvedTool -Tool $vm -ToolArgs @('--max-steps', "$MaxSteps", $erabPath) -WorkingDirectory $RepoRoot
            if ($runRes.ExitCode -ne 0) {
                throw "Measured run $r failed for $name (exit $($runRes.ExitCode)): $($runRes.StdErr)"
            }
            $lines = @($runRes.StdOut -split "\r?\n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
            if ($lines.Count -lt 2) {
                throw "Expected at least 2 output lines from $name run $r, got: $($runRes.StdOut)"
            }
            if ($null -eq $expectedLine1) {
                $expectedLine1 = $lines[0]
            } elseif ($lines[0] -ne $expectedLine1) {
                throw "Non-deterministic Line 1 output in $name run ${r}: expected '$expectedLine1', got '$($lines[0])'"
            }
            [double]$internalUs = 0
            if (-not [double]::TryParse($lines[1], [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$internalUs)) {
                throw "Invalid Line 2 microsecond output in $name run ${r}: '$($lines[1])'"
            }
            $internalReadings.Add($internalUs)
            $wallReadingsMs.Add([Math]::Round($runRes.ElapsedMs, 3))
        }

        $internalMedian = Get-Median -Values $internalReadings.ToArray()
        $wallMedian = Get-Median -Values $wallReadingsMs.ToArray()

        $row = [pscustomobject]@{
            Benchmark       = $name
            Line1           = $expectedLine1
            InternalRunsUs  = ($internalReadings -join ', ')
            InternalMedianUs = $internalMedian
            WallRunsMs      = ($wallReadingsMs -join ', ')
            WallMedianMs    = $wallMedian
        }
        $results.Add($row)

        Write-Host ("[{0}] line1={1} | internal_median={2} us | wall_median={3} ms" -f $name, $expectedLine1, $internalMedian, $wallMedian)
        Write-Host ("  raw internal (us): {0}" -f $row.InternalRunsUs)
        Write-Host ("  raw wall (ms):     {0}" -f $row.WallRunsMs)
    }
} finally {
    Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "=== Summary ==="
$results | Format-Table Benchmark, Line1, InternalMedianUs, WallMedianMs -AutoSize | Out-String | Write-Host
