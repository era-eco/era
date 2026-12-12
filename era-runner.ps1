param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Command
)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot

if (-not $Command -or $Command.Count -eq 0) {
    Write-Host 'Usage: .\run.ps1 [run] [era] <example-name.era>'
    Write-Host 'Example: .\run.ps1 hello_era.era'
    exit 2
}

while ($Command.Count -gt 1 -and $Command[0] -in @('run', 'era')) {
    $Command = @($Command | Select-Object -Skip 1)
}
if ($Command.Count -ne 1) {
    Write-Error 'Give one ERA source file or example name.'
    exit 2
}

$sourceName = $Command[0]
if ([System.IO.Path]::GetExtension($sourceName) -ne '.era') {
    $sourceName += '.era'
}

if (Test-Path -LiteralPath $sourceName -PathType Leaf) {
    $sourcePath = (Resolve-Path -LiteralPath $sourceName).Path
} else {
    $examplePath = Join-Path $projectRoot (Join-Path 'examples' $sourceName)
    if (-not (Test-Path -LiteralPath $examplePath -PathType Leaf)) {
        Write-Error "ERA source not found: $sourceName (looked in the current directory and examples\)."
        exit 2
    }
    $sourcePath = (Resolve-Path -LiteralPath $examplePath).Path
}

$exePath = Join-Path $projectRoot (Join-Path 'build' (([System.IO.Path]::GetFileNameWithoutExtension($sourcePath)) + '.exe'))
$buildScript = Join-Path $projectRoot 'compiler\build.ps1'
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $buildScript -Source $sourcePath -Output $exePath
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$executionTimer = [System.Diagnostics.Stopwatch]::StartNew()
& $exePath
$programExitCode = $LASTEXITCODE
$executionTimer.Stop()
Write-Host ("ERA executable wall time: {0:N3} ms" -f $executionTimer.Elapsed.TotalMilliseconds)
exit $programExitCode

