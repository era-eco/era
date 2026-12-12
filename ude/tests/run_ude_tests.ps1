$ErrorActionPreference = 'Stop'

if ([System.Threading.Thread]::CurrentThread.ApartmentState -ne [System.Threading.ApartmentState]::STA) {
    & powershell.exe -Sta -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath @args
    exit $LASTEXITCODE
}

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if ([string]::IsNullOrEmpty($env:ERA_ROOT)) {
    $env:ERA_ROOT = $RepoRoot
}
$BuildDir = Join-Path $RepoRoot 'build\ude'
$CscPath = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path $CscPath)) {
    Write-Error "C# compiler not found at $CscPath"
    exit 1
}

if (-not (Test-Path $BuildDir)) {
    New-Item -ItemType Directory -Path $BuildDir -Force | Out-Null
}

$TestExe = Join-Path $BuildDir 'ude_tests.exe'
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
    (Join-Path $RepoRoot 'ude\desktop\*.cs'),
    (Join-Path $RepoRoot 'ude\lsp\*.cs'),
    (Join-Path $RepoRoot 'ude\tests\*.cs')
)

$SourceFiles = @()
foreach ($glob in $SourceGlobs) {
    $matched = Get-ChildItem -Path $glob -File | Sort-Object FullName
    foreach ($item in $matched) {
        $SourceFiles += $item.FullName
    }
}

$WpfDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'
$CscRefs = @(
    "/r:$WpfDir\PresentationFramework.dll",
    "/r:$WpfDir\PresentationCore.dll",
    "/r:$WpfDir\WindowsBase.dll",
    "/r:System.Xaml.dll"
)

& $CscPath /nologo /optimize+ /warn:4 /warnaserror+ /utf8output $CscRefs "/out:$TestExe" $SourceFiles
if ($LASTEXITCODE -ne 0) {
    Write-Error "Failed to compile $TestExe (exit code $LASTEXITCODE)"
    exit $LASTEXITCODE
}

$AddTypeRefs = @(
    'PresentationFramework',
    'PresentationCore',
    'WindowsBase',
    'System.Xaml'
)

if (-not ('Era.Ude.Tests.UdeTestRunner' -as [type])) {
    Add-Type -Path $SourceFiles -ReferencedAssemblies $AddTypeRefs -ErrorAction Stop
}

$exitCode = [Era.Ude.Tests.UdeTestRunner]::Main([string[]]$args)
exit $exitCode
