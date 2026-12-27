param(
    [Parameter(Mandatory = $true)]
    [string]$EraCPath,
    [string]$CorpusDir = (Join-Path $PSScriptRoot '..\corpus\good'),
    [string]$EraVmDll = ''
)

$ErrorActionPreference = 'Stop'
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$Files = Get-ChildItem -Path $CorpusDir -Filter '*.erab' -File | Sort-Object Name
if ([string]::IsNullOrEmpty($EraVmDll)) {
    $candidateDll = Join-Path $RepoRoot 'vm/bin/Release/net10.0/Era.Vm.dll'
    if (Test-Path $candidateDll) {
        $EraVmDll = $candidateDll
    }
}
$UseDotnetVm = (-not [string]::IsNullOrEmpty($EraVmDll)) -and (Test-Path $EraVmDll)

$passed = 0
$errMatched = 0
$failed = 0
$skipped = 0

foreach ($file in $Files) {
    $cOut = & $EraCPath run --verify-heap $file.FullName 2>&1
    $cExit = $LASTEXITCODE
    if ($cExit -ne 0 -and ($cOut -join ' ') -match 'not yet implemented in the C runtime') {
        $skipped++
        continue
    }

    if ($UseDotnetVm) {
        $csOut = & dotnet $EraVmDll $file.FullName 2>&1
    } else {
        $csOut = & (Join-Path $RepoRoot 'era.cmd') $file.FullName 2>&1
    }
    $csExit = $LASTEXITCODE

    $cText = (($cOut -join "`n") -replace "`r`n", "`n").TrimEnd()
    $csText = (($csOut -join "`n") -replace "`r`n", "`n").TrimEnd()
    if ($cExit -eq 0 -and $csExit -eq 0 -and $cText -ceq $csText) {
        $passed++
    } elseif ($cExit -ne 0 -and $csExit -ne 0) {
        $errMatched++
    } else {
        $failed++
        Write-Host "DIFF: $($file.Name) (C exit=$cExit, C# exit=$csExit)"
        Write-Host "  C : $cText"
        Write-Host "  C#: $csText"
    }
}

Write-Host "Differential VM Summary: $passed exact passed, $errMatched error-exit matched, $failed failed, $skipped skipped (syscalls deferred)"
if ($failed -gt 0) { exit 1 }
