$ErrorActionPreference = 'Stop'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

$SourceFiles = @()
$SourceGlobs = @(
    (Join-Path $RepoRoot 'bytecode\*.cs'),
    (Join-Path $RepoRoot 'loader\*.cs'),
    (Join-Path $RepoRoot 'gc\*.cs'),
    (Join-Path $RepoRoot 'vm\BuiltinPrint.cs'),
    (Join-Path $RepoRoot 'vm\CallFrame.cs'),
    (Join-Path $RepoRoot 'vm\VirtualMachine.cs'),
    (Join-Path $RepoRoot 'compiler\m1\lexer\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\parser\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\sema\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\codegen\*.cs'),
    (Join-Path $RepoRoot 'ude\core\*.cs'),
    (Join-Path $RepoRoot 'ude\lsp\*.cs')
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

$cliArgs = [string[]]@($args)
$code = [Era.Ude.Lsp.LspMain]::RunArgs($cliArgs)
exit $code
