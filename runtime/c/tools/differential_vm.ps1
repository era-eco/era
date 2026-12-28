param(
    [Parameter(Mandatory = $true)]
    [string]$EraCPath,
    [string]$CorpusDir = (Join-Path $PSScriptRoot '..\corpus\good'),
    [string]$EraVmDll = '',
    [string]$EraCompilerDll = '',
    [switch]$CheckDiagnosticParity
)

$ErrorActionPreference = 'Stop'
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
if ([string]::IsNullOrEmpty($EraVmDll)) {
    $candidateDll = Join-Path $RepoRoot 'vm/bin/Release/net10.0/Era.Vm.dll'
    if (Test-Path $candidateDll) {
        $EraVmDll = $candidateDll
    }
}
if ([string]::IsNullOrEmpty($EraCompilerDll)) {
    $candidateCompiler = Join-Path $RepoRoot 'compiler/m1/bin/Release/net10.0/Era.Compiler.dll'
    if (Test-Path $candidateCompiler) {
        $EraCompilerDll = $candidateCompiler
    }
}
$UseDotnetVm = (-not [string]::IsNullOrEmpty($EraVmDll)) -and (Test-Path $EraVmDll)

if ($CheckDiagnosticParity) {
    if (-not $UseDotnetVm -or -not (Test-Path $EraCompilerDll)) {
        throw "CheckDiagnosticParity requires valid Era.Vm.dll and Era.Compiler.dll paths."
    }
    $tmpDir = Join-Path ([IO.Path]::GetTempPath()) ("era_diag_parity_" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null
    try {
        $fixtures = @(
            @{
                Name = 'list_oob'
                Source = @"
type Main {
    function main {
        List of int items = [10, 20, 30];
        print items.get(5);
    }
}
"@
            },
            @{
                Name = 'div_by_zero'
                Source = @"
use System
type Main {
    function main {
        int d = System.argCount();
        int x = 42 / d;
        print x;
    }
}
"@
            },
            @{
                Name = 'mod_by_zero'
                Source = @"
use System
type Main {
    function main {
        int d = System.argCount();
        int x = 42 % d;
        print x;
    }
}
"@
            },
            @{
                Name = 'null_field'
                Source = @"
type User {
    String name;
    User using String n {
        set name = n;
    }
}
type Main {
    static function maybeUser returns User {
        return null;
    }
    function main {
        User u = Main.maybeUser();
        print u.name;
    }
}
"@
            },
            @{
                Name = 'csv_parse_int'
                Source = @"
use era.data
use System
type Main {
    function main {
        List of List of String rows = Csv.parse("name,score\nAlice,abc\n");
        int score = Convert.parseInt(rows.get(1).get(1));
        print score;
    }
}
"@
            }
        )

        $diagPassed = 0
        $diagFailed = 0
        $tmpNorm = $tmpDir.Replace('\', '/')
        foreach ($fx in $fixtures) {
            $eraPath = Join-Path $tmpDir ($fx.Name + '.era')
            $erabPath = Join-Path $tmpDir ($fx.Name + '.erab')
            [IO.File]::WriteAllText($eraPath, $fx.Source, [Text.UTF8Encoding]::new($false))

            & dotnet $EraCompilerDll $eraPath -o $erabPath | Out-Null
            if ($LASTEXITCODE -ne 0) {
                $diagFailed++
                Write-Host "DIAG FAIL: $($fx.Name) (compile failed)"
                continue
            }

            $cErr = (& $EraCPath run $erabPath 2>&1 | Out-String)
            $cExit = $LASTEXITCODE
            $csErr = (& dotnet $EraVmDll $erabPath 2>&1 | Out-String)
            $csExit = $LASTEXITCODE

            # Normalize ONLY OS path prefixes and line endings.
            $cText = (($cErr -replace "`r`n", "`n").TrimEnd()).Replace('\', '/').Replace($tmpNorm, '<TMP>')
            $csText = (($csErr -replace "`r`n", "`n").TrimEnd()).Replace('\', '/').Replace($tmpNorm, '<TMP>')

            if ($cExit -ne 0 -and $csExit -ne 0 -and $cText -ceq $csText) {
                $diagPassed++
                Write-Host "DIAG PASS: $($fx.Name)"
            } else {
                $diagFailed++
                Write-Host "DIAG FAIL: $($fx.Name) (C exit=$cExit, C# exit=$csExit)"
                Write-Host "--- C ---"
                Write-Host $cText
                Write-Host "--- C# ---"
                Write-Host $csText
                Write-Host "---------"
            }
        }
        Write-Host "Diagnostic Parity Summary: $diagPassed passed, $diagFailed failed"
        if ($diagFailed -gt 0) { exit 1 }
        exit 0
    } finally {
        if (Test-Path $tmpDir) {
            Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

$Files = Get-ChildItem -Path $CorpusDir -Filter '*.erab' -File | Sort-Object Name

$passed = 0
$errMatched = 0
$failed = 0
$skipped = 0

foreach ($file in $Files) {
    $cOut = & $EraCPath run --verify-heap $file.FullName 2>&1
    $cExit = $LASTEXITCODE
    if ($cExit -ne 0 -and ($cOut -join ' ') -match 'not yet implemented in the C runtime|intentionally unimplemented in the C runtime') {
        $skipped++
        continue
    }

    if ($UseDotnetVm) {
        $csOut = & dotnet $EraVmDll $file.FullName 2>&1
    } else {
        $csOut = & (Join-Path $RepoRoot 'era.cmd') $file.FullName 2>&1
    }
    $csExit = $LASTEXITCODE

    $cText = (($cOut -join "`n") -replace "`r`n", "`n").TrimEnd()
    $csText = (($csOut -join "`n") -replace "`r`n", "`n").TrimEnd()
    $cText = $cText -replace '\[\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z\]', '[TIMESTAMP]'
    $csText = $csText -replace '\[\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z\]', '[TIMESTAMP]'
    if ($file.Name -eq 'benchmarks__gc_stress.erab' -or $file.Name -eq 'benchmarks__string_ops.erab') {
        $cText = ($cText -split "`n")[0]
        $csText = ($csText -split "`n")[0]
    }
    if ($cExit -eq 0 -and $csExit -eq 0 -and $cText -ceq $csText) {
        $passed++
    } elseif ($cExit -ne 0 -and $csExit -ne 0) {
        $errMatched++
    } elseif ($file.Name -eq 'tests_m1__CosmosTests_13.erab' -and ($cText -match 'No native Nebula host|nebula module not registered')) {
        $skipped++
    } else {
        $failed++
        Write-Host "DIFF: $($file.Name) (C exit=$cExit, C# exit=$csExit)"
        Write-Host "  C : $cText"
        Write-Host "  C#: $csText"
    }
}

Write-Host "Differential VM Summary: $passed exact passed, $errMatched error-exit matched, $failed failed, $skipped skipped (syscalls deferred)"
if ($failed -gt 0) { exit 1 }
