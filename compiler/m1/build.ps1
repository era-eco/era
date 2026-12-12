$ErrorActionPreference = 'Stop'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$BuildDir = Join-Path $RepoRoot 'build\m1'
$CscPath = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path $CscPath)) {
    Write-Error "C# compiler not found at $CscPath"
    exit 1
}

if (-not (Test-Path $BuildDir)) {
    New-Item -ItemType Directory -Path $BuildDir -Force | Out-Null
}

foreach ($staleExe in @('erac.exe', 'era.exe')) {
    $stalePath = Join-Path $RepoRoot $staleExe
    if (Test-Path -LiteralPath $stalePath) {
        Remove-Item -LiteralPath $stalePath -Force
    }
}

$EracOut = Join-Path $BuildDir 'erac.exe'
$EraOut = Join-Path $BuildDir 'era.exe'

$EracSources = @(
    (Join-Path $RepoRoot 'bytecode\*.cs'),
    (Join-Path $RepoRoot 'loader\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\lexer\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\parser\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\sema\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\codegen\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\cli\*.cs')
)

$EraSources = @(
    (Join-Path $RepoRoot 'bytecode\*.cs'),
    (Join-Path $RepoRoot 'loader\*.cs'),
    (Join-Path $RepoRoot 'gc\*.cs'),
    (Join-Path $RepoRoot 'vm\*.cs')
)

& $CscPath /nologo /optimize+ /warn:4 /warnaserror+ /utf8output "/out:$EracOut" $EracSources
if ($LASTEXITCODE -ne 0) {
    Write-Error "Failed to compile erac.exe (exit code $LASTEXITCODE)"
    exit $LASTEXITCODE
}

& $CscPath /nologo /optimize+ /warn:4 /warnaserror+ /utf8output "/out:$EraOut" $EraSources
if ($LASTEXITCODE -ne 0) {
    Write-Error "Failed to compile era.exe (exit code $LASTEXITCODE)"
    exit $LASTEXITCODE
}

Write-Host "Built $EracOut and $EraOut"
