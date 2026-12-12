$ErrorActionPreference = 'Stop'

$cliArgs = [string[]]@($args)
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path

$SourceDirs = @(
    (Join-Path $RepoRoot 'bytecode'),
    (Join-Path $RepoRoot 'loader'),
    (Join-Path $RepoRoot 'gc'),
    (Join-Path $RepoRoot 'vm'),
    (Join-Path $RepoRoot 'compiler\m1\lexer'),
    (Join-Path $RepoRoot 'compiler\m1\parser'),
    (Join-Path $RepoRoot 'compiler\m1\sema'),
    (Join-Path $RepoRoot 'compiler\m1\codegen'),
    (Join-Path $RepoRoot 'compiler\m1\cli')
)

$SourceFiles = @()
foreach ($dir in $SourceDirs) {
    $SourceFiles += Get-ChildItem -LiteralPath $dir -Filter '*.cs' -File | ForEach-Object { $_.FullName }
}

Add-Type -Path $SourceFiles
$code = [Era.M1.Compiler.Cli.EracMain]::Main($cliArgs)
exit $code
