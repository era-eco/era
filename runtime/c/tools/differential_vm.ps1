param(
    [Parameter(Mandatory = $true)]
    [string]$EraCPath,
    [string]$CorpusDir = (Join-Path $PSScriptRoot '..\corpus\good')
)

$ErrorActionPreference = 'Stop'
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$Files = Get-ChildItem -Path $CorpusDir -Filter '*.erab' -File | Sort-Object Name

$passed = 0
$failed = 0
$skipped = 0

foreach ($file in $Files) {
    $cOut = & $EraCPath run --verify-heap $file.FullName 2>&1
    $cExit = $LASTEXITCODE
    if ($cExit -ne 0 -and ($cOut -join ' ') -match 'not yet implemented in the C runtime P1') {
        $skipped++
        continue
    }

    $csOut = & (Join-Path $RepoRoot 'era.cmd') $file.FullName 2>&1
    $csExit = $LASTEXITCODE

    $cText = ($cOut -join "`n").TrimEnd()
    $csText = ($csOut -join "`n").TrimEnd()
    if ($cExit -eq $csExit -and $cText -ceq $csText) {
        $passed++
    } else {
        $failed++
        Write-Host "DIFF: $($file.Name) (C exit=$cExit, C# exit=$csExit)"
        Write-Host "  C : $cText"
        Write-Host "  C#: $csText"
    }
}

Write-Host "Differential VM Summary: $passed passed, $failed failed, $skipped skipped (syscalls deferred)"
if ($failed -gt 0) { exit 1 }
