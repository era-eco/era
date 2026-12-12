param([string]$Source = (Join-Path $PSScriptRoot '..\examples\sum_to.era'), [string]$Output = (Join-Path $PSScriptRoot '..\build\sum_to.exe'))
$ErrorActionPreference = 'Stop'
$sourcePath = (Resolve-Path -LiteralPath $Source).Path
$outputPath = [System.IO.Path]::GetFullPath($Output)
Add-Type -Path @((Join-Path $PSScriptRoot 'bootstrap\EraCompiler.cs'), (Join-Path $PSScriptRoot 'bootstrap\windows-x64\IoRuntimeEmitter.cs'), (Join-Path $PSScriptRoot 'bootstrap\windows-x64\CollectionsRuntimeEmitter.cs'), (Join-Path $PSScriptRoot 'bootstrap\windows-x64\ObjectsRuntimeEmitter.cs'))
[EraCompiler]::Compile($sourcePath, $outputPath, (Join-Path $PSScriptRoot "..\stdlib"))
Write-Host "Built native Windows executable: $outputPath"
