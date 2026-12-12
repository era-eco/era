$ErrorActionPreference = 'Stop'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$IconPath = Join-Path $RepoRoot 'assets\icons\era-file.ico'
$UdeScript = Join-Path $RepoRoot 'ude\ude.ps1'

if (-not (Test-Path -LiteralPath $IconPath)) {
    Write-Error "ERA icon not found at $IconPath"
    exit 1
}

$ClassesRoot = 'HKCU:\Software\Classes'
$ExtKey = Join-Path $ClassesRoot '.era'
$ShellNewKey = Join-Path $ExtKey 'ShellNew'
$ProgIdKey = Join-Path $ClassesRoot 'Era.SourceFile'
$DefaultIconKey = Join-Path $ProgIdKey 'DefaultIcon'
$OpenUdeCmdKey = Join-Path $ProgIdKey 'shell\open_with_era_ude\command'

New-Item -Path $ExtKey -Force | Out-Null
Set-Item -Path $ExtKey -Value 'Era.SourceFile'
New-ItemProperty -Path $ExtKey -Name 'PerceivedType' -Value 'text' -PropertyType String -Force | Out-Null
New-ItemProperty -Path $ExtKey -Name 'Content Type' -Value 'text/plain' -PropertyType String -Force | Out-Null

New-Item -Path $ShellNewKey -Force | Out-Null
New-ItemProperty -Path $ShellNewKey -Name 'NullFile' -Value '' -PropertyType String -Force | Out-Null

New-Item -Path $ProgIdKey -Force | Out-Null
Set-Item -Path $ProgIdKey -Value 'ERA Source File'

New-Item -Path $DefaultIconKey -Force | Out-Null
Set-Item -Path $DefaultIconKey -Value "$IconPath,0"

New-Item -Path $OpenUdeCmdKey -Force | Out-Null
Set-Item -Path $OpenUdeCmdKey -Value "powershell.exe -Sta -NoProfile -ExecutionPolicy Bypass -File `"$UdeScript`" `"$RepoRoot`""

# Notify Windows Explorer to refresh file icons immediately
$native = @'
using System;
using System.Runtime.InteropServices;
public static class ShellRefresh {
    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
'@
Add-Type -TypeDefinition $native
[ShellRefresh]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)

Write-Host "Registered .era Windows Explorer file icon -> $IconPath"
