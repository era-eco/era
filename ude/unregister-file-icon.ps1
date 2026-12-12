$ErrorActionPreference = 'Stop'

$ClassesRoot = 'HKCU:\Software\Classes'
foreach ($path in @((Join-Path $ClassesRoot '.era'), (Join-Path $ClassesRoot 'Era.SourceFile'))) {
    if (Test-Path -LiteralPath $path) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}

$native = @'
using System;
using System.Runtime.InteropServices;
public static class ShellRefreshUnreg {
    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
'@
Add-Type -TypeDefinition $native
[ShellRefreshUnreg]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)

Write-Host 'Removed per-user .era file icon registration.'
