param(
    [string]$WorkspaceRoot = ''
)

$ErrorActionPreference = 'Stop'

if ([System.Threading.Thread]::CurrentThread.ApartmentState -ne [System.Threading.ApartmentState]::STA) {
    $psArgs = @('-Sta', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath)
    if ($WorkspaceRoot) {
        $psArgs += $WorkspaceRoot
    }
    & powershell.exe @psArgs
    exit $LASTEXITCODE
}

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrEmpty($WorkspaceRoot)) {
    $WorkspaceRoot = $RepoRoot
}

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
    (Join-Path $RepoRoot 'ude\desktop\*.cs')
)

foreach ($glob in $SourceGlobs) {
    $matched = Get-ChildItem -Path $glob -File | Sort-Object FullName
    foreach ($item in $matched) {
        $SourceFiles += $item.FullName
    }
}

$Refs = @(
    'PresentationFramework',
    'PresentationCore',
    'WindowsBase',
    'System.Xaml'
)

if (-not ('Era.Ude.Desktop.UdeDesktopMain' -as [type])) {
    Add-Type -Path $SourceFiles -ReferencedAssemblies $Refs -ErrorAction Stop
}

$code = [Era.Ude.Desktop.UdeDesktopMain]::Run([string[]]@($WorkspaceRoot))
exit $code
