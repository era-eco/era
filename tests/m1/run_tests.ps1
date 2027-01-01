param([switch]$InMemory)

$ErrorActionPreference = 'Stop'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if ([string]::IsNullOrEmpty($env:ERA_ROOT)) {
    $env:ERA_ROOT = $RepoRoot
}
$BuildDir = Join-Path $RepoRoot 'build\m1'
$CscPath = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path $CscPath)) {
    Write-Error "C# compiler not found at $CscPath"
    exit 1
}

if (-not (Test-Path $BuildDir)) {
    New-Item -ItemType Directory -Path $BuildDir -Force | Out-Null
}

$TestExe = Join-Path $BuildDir 'm1_tests.exe'

$SourceGlobs = @(
    (Join-Path $RepoRoot 'bytecode\*.cs'),
    (Join-Path $RepoRoot 'loader\*.cs'),
    (Join-Path $RepoRoot 'gc\*.cs'),
    (Join-Path $RepoRoot 'vm\BuiltinPrint.cs'),
    (Join-Path $RepoRoot 'vm\VirtualMachine.cs'),
    (Join-Path $RepoRoot 'vm\CallFrame.cs'),
    (Join-Path $RepoRoot 'vm\EraHttpServer.cs'),
    (Join-Path $RepoRoot 'vm\EraForgeCli.cs'),
    (Join-Path $RepoRoot 'compiler\m1\lexer\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\parser\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\sema\*.cs'),
    (Join-Path $RepoRoot 'compiler\m1\codegen\*.cs'),
    (Join-Path $RepoRoot 'tests\m1\*.cs')
)

$SourceFiles = @()
foreach ($glob in $SourceGlobs) {
    $matched = Get-ChildItem -Path $glob -File | Sort-Object FullName
    foreach ($item in $matched) {
        $SourceFiles += $item.FullName
    }
}

if ($InMemory) {
    # Focused Windows PowerShell runs only need the assembly that runs the tests.
    # Avoid rebuilding the shared m1_tests.exe, which can be locked between runs.
    $options = New-Object System.CodeDom.Compiler.CompilerParameters
    $options.ReferencedAssemblies.AddRange([string[]]@('System.dll', 'System.Core.dll'))
    $options.GenerateInMemory = $true
    $options.WarningLevel = 4
    $options.TreatWarningsAsErrors = $true
    $options.CompilerOptions = '/optimize+ /langversion:5'
    Add-Type -Path $SourceFiles -CompilerParameters $options -ErrorAction Stop
} else {
    & $CscPath /nologo /optimize+ /warn:4 /warnaserror+ /utf8output "/out:$TestExe" $SourceFiles
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Failed to compile $TestExe (exit code $LASTEXITCODE)"
        exit $LASTEXITCODE
    }

    if (-not ('Era.M1.Tests.TestRunner' -as [type])) {
        Add-Type -Path $SourceFiles -ErrorAction Stop
    }
}

$testArgs = [string[]]$args
$exitCode = [Era.M1.Tests.TestRunner]::Main($testArgs)
exit $exitCode
