$ErrorActionPreference = 'Stop'

$cliArgs = [string[]]@($args)
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path

$SourceDirs = @(
    (Join-Path $RepoRoot 'bytecode'),
    (Join-Path $RepoRoot 'loader'),
    (Join-Path $RepoRoot 'gc'),
    (Join-Path $RepoRoot 'vm')
)

$SourceFiles = @()
foreach ($dir in $SourceDirs) {
    $SourceFiles += Get-ChildItem -LiteralPath $dir -Filter '*.cs' -File | ForEach-Object { $_.FullName }
}

Add-Type -Path $SourceFiles
$code = [Era.M1.Vm.EraMain]::Main($cliArgs)
exit $code
