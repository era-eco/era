param(
    [string]$OutDir = '',
    [int]$MaxJobs = 4,
    [switch]$SkipTestExtraction,
    [switch]$SynthAndBadOnly,
    [switch]$V17Only,
    [switch]$CheckV17
)

$ErrorActionPreference = 'Stop'

$ScriptDir = $PSScriptRoot
$RepoRoot = (Resolve-Path (Join-Path (Join-Path (Join-Path $ScriptDir '..') '..') '..')).Path
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path (Join-Path (Join-Path $RepoRoot 'runtime') 'c') 'corpus'
}

$GoodDir = Join-Path $OutDir 'good'
$BadDir = Join-Path $OutDir 'bad'

if ([string]::IsNullOrWhiteSpace($env:ERA_STDLIB_DIR)) {
    $env:ERA_STDLIB_DIR = Join-Path $RepoRoot 'stdlib'
}

# Load C# bytecode + loader sources via Add-Type (same approach as era.cmd)
if (-not ('Era.M1.Loader.ErabReader' -as [type])) {
    $bcDir = Join-Path $RepoRoot 'bytecode'
    $ldDir = Join-Path $RepoRoot 'loader'
    $sourceFiles = @()
    $sourceFiles += Get-ChildItem -LiteralPath $bcDir -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName }
    $sourceFiles += (Join-Path $ldDir 'LoaderLimits.cs')
    $sourceFiles += (Join-Path $ldDir 'ErabReader.cs')
    $sourceFiles += (Join-Path $ldDir 'ErabValidator.cs')
    Add-Type -Path $sourceFiles -ErrorAction Stop
}

$Sha256 = [System.Security.Cryptography.SHA256]::Create()

function Get-BytesSha256Hex {
    param([byte[]]$Bytes)
    $hash = $Sha256.ComputeHash($Bytes)
    return ([System.BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
}

function Ensure-CleanDir {
    param([string]$DirPath)
    if (Test-Path -LiteralPath $DirPath) {
        Remove-Item -LiteralPath $DirPath -Recurse -Force
    }
    New-Item -ItemType Directory -Path $DirPath -Force | Out-Null
}

# .erab v1.6 stores the full path of every source file. Rewrite those paths to
# repository-relative ones, so the committed corpus is the same on every machine
# and does not reveal the folder (or user name) it was built in.
function ConvertTo-NeutralPaths {
    param([byte[]]$Bytes, [string]$TempRoot)
    $mod = [Era.M1.Loader.ErabReader]::Deserialize($Bytes)
    $changed = $false
    for ($i = 0; $i -lt $mod.Symbols.Count; $i++) {
        $sym = $mod.Symbols[$i]
        $neutral = $null
        foreach ($root in @(@($TempRoot, 'tests/m1/'), @($RepoRoot, ''))) {
            $prefix = $root[0].TrimEnd('\', '/')
            if ($sym.Length -gt $prefix.Length + 1 -and
                $sym.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase) -and
                ($sym[$prefix.Length] -eq '\' -or $sym[$prefix.Length] -eq '/')) {
                $neutral = $root[1] + ($sym.Substring($prefix.Length + 1) -replace '\\', '/')
                break
            }
        }
        if ($null -ne $neutral) {
            $mod.Symbols[$i] = $neutral
            $changed = $true
        }
    }
    if (-not $changed) { return ,$Bytes }
    return ,([Era.M1.Bytecode.ErabWriter]::Serialize($mod))
}

function Test-CsAccepts {
    param([byte[]]$Bytes)
    try {
        $mod = [Era.M1.Loader.ErabReader]::Deserialize($Bytes)
        [Era.M1.Loader.ErabValidator]::Validate($mod)
        return $true
    } catch {
        return $false
    }
}

function Write-GoodBytes {
    param(
        [string]$Name,
        [byte[]]$Bytes,
        [hashtable]$SeenHashes,
        [switch]$AlwaysKeep
    )
    if (-not (Test-CsAccepts -Bytes $Bytes)) {
        throw "Synthetic good corpus file '$Name' was rejected by C# ErabReader/ErabValidator!"
    }
    $h = Get-BytesSha256Hex -Bytes $Bytes
    if (-not $AlwaysKeep -and $SeenHashes.ContainsKey($h)) {
        return $false
    }
    $SeenHashes[$h] = $Name
    $dest = Join-Path $GoodDir $Name
    [System.IO.File]::WriteAllBytes($dest, $Bytes)
    return $true
}

function Write-BadBytes {
    param(
        [string]$Name,
        [byte[]]$Bytes
    )
    if (Test-CsAccepts -Bytes $Bytes) {
        throw "Bad corpus file '$Name' was unexpectedly ACCEPTED by C# ErabReader/ErabValidator!"
    }
    $dest = Join-Path $BadDir $Name
    [System.IO.File]::WriteAllBytes($dest, $Bytes)
}

function New-Ins {
    param(
        [Era.M1.Bytecode.Opcode]$Op,
        [byte]$Aux = 0,
        [uint16]$A = 0,
        [uint16]$B = 0,
        [uint16]$C = 0
    )
    return (New-Object Era.M1.Bytecode.Instruction($Op, $Aux, $A, $B, $C))
}

function New-ValidBaseModule {
    param([uint16]$MinorVersion = 0)
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = [uint16]1
    $m.MinorVersion = $MinorVersion
    $m.Flags = [uint32]0
    $m.EntryFuncIndex = 0
    $nameIdx = $m.InternSymbol('main')
    $fn = New-Object Era.M1.Bytecode.FunctionEntry($nameIdx, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]2, [uint32]0, [uint32]1)
    $m.Functions.Add($fn)
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    return $m
}

function Set-U16LE {
    param([byte[]]$Buf, [int]$Offset, [uint16]$Val)
    $Buf[$Offset]     = [byte]($Val -band 0xFF)
    $Buf[$Offset + 1] = [byte](($Val -shr 8) -band 0xFF)
}

function Set-U32LE {
    param([byte[]]$Buf, [int]$Offset, [uint32]$Val)
    $Buf[$Offset]     = [byte]($Val -band 0xFF)
    $Buf[$Offset + 1] = [byte](($Val -shr 8) -band 0xFF)
    $Buf[$Offset + 2] = [byte](($Val -shr 16) -band 0xFF)
    $Buf[$Offset + 3] = [byte](($Val -shr 24) -band 0xFF)
}

function Set-I32LE {
    param([byte[]]$Buf, [int]$Offset, [int]$Val)
    $bytes = [System.BitConverter]::GetBytes([int]$Val)
    if (-not [System.BitConverter]::IsLittleEndian) { [Array]::Reverse($bytes) }
    [Array]::Copy($bytes, 0, $Buf, $Offset, 4)
}

function Concat-Bytes {
    param([object[]]$Chunks)
    $total = 0
    foreach ($ch in $Chunks) {
        $total += ([byte[]]$ch).Length
    }
    $out = New-Object byte[] $total
    $pos = 0
    foreach ($ch in $Chunks) {
        $arr = [byte[]]$ch
        [Array]::Copy($arr, 0, $out, $pos, $arr.Length)
        $pos += $arr.Length
    }
    return ,$out
}

function Make-RawHeader {
    param(
        [byte[]]$Magic = ([byte[]]@(0x45, 0x52, 0x41, 0x42)),
        [uint16]$Major = 1,
        [uint16]$Minor = 0,
        [uint32]$Flags = 0,
        [int]$Entry = -1,
        [uint32]$SymCount = 0,
        [uint32]$ConstCount = 0,
        [uint32]$FuncCount = 0,
        [uint32]$InstrCount = 0
    )
    $hdr = New-Object byte[] 32
    [Array]::Copy($Magic, 0, $hdr, 0, 4)
    Set-U16LE -Buf $hdr -Offset 4  -Val $Major
    Set-U16LE -Buf $hdr -Offset 6  -Val $Minor
    Set-U32LE -Buf $hdr -Offset 8  -Val $Flags
    Set-I32LE -Buf $hdr -Offset 12 -Val $Entry
    Set-U32LE -Buf $hdr -Offset 16 -Val $SymCount
    Set-U32LE -Buf $hdr -Offset 20 -Val $ConstCount
    Set-U32LE -Buf $hdr -Offset 24 -Val $FuncCount
    Set-U32LE -Buf $hdr -Offset 28 -Val $InstrCount
    return ,$hdr
}

function Make-U32Bytes {
    param([uint32]$Val)
    $b = New-Object byte[] 4
    Set-U32LE -Buf $b -Offset 0 -Val $Val
    return ,$b
}

function Make-U16Bytes {
    param([uint16]$Val)
    $b = New-Object byte[] 2
    Set-U16LE -Buf $b -Offset 0 -Val $Val
    return ,$b
}

# ---------------------------------------------------------------------------
# Compiler runner (uses .\erac.cmd on Windows; dotnet Era.Compiler.dll fallback on Linux)
# ---------------------------------------------------------------------------
function Resolve-EracCommand {
    $isWin = ($env:OS -eq 'Windows_NT') -or ($PSVersionTable.PSVersion.Major -lt 6)
    if ($isWin) {
        $cmdPath = Join-Path $RepoRoot 'erac.cmd'
        if (-not (Test-Path -LiteralPath $cmdPath)) {
            throw "erac.cmd not found at $cmdPath"
        }
        $comspec = $env:ComSpec
        if ([string]::IsNullOrWhiteSpace($comspec)) { $comspec = 'cmd.exe' }
        return @{ FileName = $comspec; Mode = 'cmd'; EracCmd = $cmdPath }
    }
    $dll = Join-Path (Join-Path (Join-Path (Join-Path (Join-Path $RepoRoot 'compiler') 'm1') 'bin') 'Release') 'net10.0'
    $dll = Join-Path $dll 'Era.Compiler.dll'
    if (Test-Path -LiteralPath $dll) {
        return @{ FileName = 'dotnet'; Mode = 'dotnet'; CompilerDll = $dll }
    }
    throw "No compiler found for non-Windows platform (expected $dll)."
}

function Quote-WinArg {
    param([string]$Arg)
    if ([string]::IsNullOrEmpty($Arg)) { return '""' }
    if ($Arg -notmatch '[\s"]') { return $Arg }
    $esc = $Arg -replace '(\\*)"', '$1$1\"'
    $esc = $esc -replace '(\\+)$', '$1$1'
    return '"' + $esc + '"'
}

function Invoke-EracBatch {
    param(
        [hashtable]$EracInfo,
        [System.Collections.Generic.List[hashtable]]$Jobs,
        [int]$Concurrency
    )
    if ($Concurrency -lt 1) { $Concurrency = 1 }
    $results = New-Object System.Collections.Generic.List[hashtable]
    $running = New-Object System.Collections.Generic.List[hashtable]
    $idx = 0

    while ($idx -lt $Jobs.Count -or $running.Count -gt 0) {
        while ($idx -lt $Jobs.Count -and $running.Count -lt $Concurrency) {
            $job = $Jobs[$idx]
            $idx++

            $psi = New-Object System.Diagnostics.ProcessStartInfo
            $psi.WorkingDirectory = $RepoRoot
            $psi.UseShellExecute = $false
            $psi.RedirectStandardOutput = $true
            $psi.RedirectStandardError = $true
            $psi.CreateNoWindow = $true
            $psi.EnvironmentVariables['ERA_STDLIB_DIR'] = $env:ERA_STDLIB_DIR

            if ($EracInfo.Mode -eq 'cmd') {
                $psi.FileName = $EracInfo.FileName
                $inner = (Quote-WinArg $EracInfo.EracCmd) + ' ' + (Quote-WinArg $job.SrcPath) + ' -o ' + (Quote-WinArg $job.OutPath)
                $psi.Arguments = "/c `"$inner`""
            } else {
                $psi.FileName = $EracInfo.FileName
                $psi.Arguments = (Quote-WinArg $EracInfo.CompilerDll) + ' ' + (Quote-WinArg $job.SrcPath) + ' -o ' + (Quote-WinArg $job.OutPath)
            }

            $proc = New-Object System.Diagnostics.Process
            $proc.StartInfo = $psi
            [void]$proc.Start()
            $outTask = $proc.StandardOutput.ReadToEndAsync()
            $errTask = $proc.StandardError.ReadToEndAsync()
            $running.Add(@{
                Job     = $job
                Proc    = $proc
                OutTask = $outTask
                ErrTask = $errTask
            })
        }

        $completedAny = $false
        for ($r = $running.Count - 1; $r -ge 0; $r--) {
            $item = $running[$r]
            if ($item.Proc.HasExited) {
                $item.Proc.WaitForExit()
                $exitCode = $item.Proc.ExitCode
                $stdErr = $item.ErrTask.GetAwaiter().GetResult()
                $item.Proc.Dispose()
                $results.Add(@{
                    Label    = $item.Job.Label
                    OutPath  = $item.Job.OutPath
                    ExitCode = $exitCode
                    StdErr   = $stdErr
                })
                $running.RemoveAt($r)
                $completedAny = $true
            }
        }
        if (-not $completedAny -and $running.Count -gt 0) {
            Start-Sleep -Milliseconds 50
        }
    }

    return $results
}

# ---------------------------------------------------------------------------
# Extract ERA source programs embedded as C# string literals in tests/m1/*.cs
# ---------------------------------------------------------------------------
function Unescape-CSharpRegularString {
    param([string]$Raw)
    $sb = New-Object System.Text.StringBuilder
    $i = 0
    while ($i -lt $Raw.Length) {
        $ch = $Raw[$i]
        if ($ch -eq '\' -and ($i + 1) -lt $Raw.Length) {
            $next = $Raw[$i + 1]
            switch ($next) {
                'n'  { [void]$sb.Append("`n"); $i += 2 }
                'r'  { [void]$sb.Append("`r"); $i += 2 }
                't'  { [void]$sb.Append("`t"); $i += 2 }
                '\'  { [void]$sb.Append('\');  $i += 2 }
                '"'  { [void]$sb.Append('"');  $i += 2 }
                "'"  { [void]$sb.Append("'");  $i += 2 }
                '0'  { [void]$sb.Append([char]0); $i += 2 }
                'u'  {
                    if (($i + 5) -lt $Raw.Length) {
                        $hex = $Raw.Substring($i + 2, 4)
                        $code = 0
                        if ([int]::TryParse($hex, [System.Globalization.NumberStyles]::HexNumber, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$code)) {
                            [void]$sb.Append([char]$code)
                            $i += 6
                        } else {
                            [void]$sb.Append($ch)
                            $i++
                        }
                    } else {
                        [void]$sb.Append($ch)
                        $i++
                    }
                }
                default {
                    [void]$sb.Append($next)
                    $i += 2
                }
            }
        } else {
            [void]$sb.Append($ch)
            $i++
        }
    }
    return $sb.ToString()
}

function Extract-CSharpStringExpressions {
    param([string]$CsText)
    $found = New-Object System.Collections.Generic.List[hashtable]
    $len = $CsText.Length
    $i = 0

    while ($i -lt $len) {
        $ch = $CsText[$i]
        # Skip single-line comments
        if ($ch -eq '/' -and ($i + 1) -lt $len -and $CsText[$i + 1] -eq '/') {
            while ($i -lt $len -and $CsText[$i] -ne "`n") { $i++ }
            continue
        }
        # Skip multi-line comments
        if ($ch -eq '/' -and ($i + 1) -lt $len -and $CsText[$i + 1] -eq '*') {
            $i += 2
            while (($i + 1) -lt $len -and -not ($CsText[$i] -eq '*' -and $CsText[$i + 1] -eq '/')) { $i++ }
            $i += 2
            continue
        }
        # Skip char literals
        if ($ch -eq "'") {
            $i++
            while ($i -lt $len) {
                if ($CsText[$i] -eq '\') { $i += 2; continue }
                if ($CsText[$i] -eq "'") { $i++; break }
                $i++
            }
            continue
        }

        $isVerbatim = ($ch -eq '@' -and ($i + 1) -lt $len -and $CsText[$i + 1] -eq '"')
        $isRegular = ($ch -eq '"')
        if (-not $isVerbatim -and -not $isRegular) {
            $i++
            continue
        }

        # Check preceding context for WrapInMain(
        $ctxStart = [Math]::Max(0, $i - 40)
        $prefix = $CsText.Substring($ctxStart, $i - $ctxStart)
        $isWrapInMain = ($prefix -match 'WrapInMain\s*\(\s*$')

        # Parse one or more string literals concatenated with '+'
        $sb = New-Object System.Text.StringBuilder
        $partCount = 0
        while ($i -lt $len) {
            if ($CsText[$i] -eq '@' -and ($i + 1) -lt $len -and $CsText[$i + 1] -eq '"') {
                $i += 2
                $start = $i
                while ($i -lt $len) {
                    if ($CsText[$i] -eq '"') {
                        if (($i + 1) -lt $len -and $CsText[$i + 1] -eq '"') {
                            [void]$sb.Append($CsText.Substring($start, $i - $start))
                            [void]$sb.Append('"')
                            $i += 2
                            $start = $i
                            continue
                        }
                        [void]$sb.Append($CsText.Substring($start, $i - $start))
                        $i++
                        break
                    }
                    $i++
                }
                $partCount++
            } elseif ($CsText[$i] -eq '"') {
                $i++
                $start = $i
                while ($i -lt $len) {
                    if ($CsText[$i] -eq '\') { $i += 2; continue }
                    if ($CsText[$i] -eq '"') {
                        [void]$sb.Append((Unescape-CSharpRegularString -Raw $CsText.Substring($start, $i - $start)))
                        $i++
                        break
                    }
                    $i++
                }
                $partCount++
            } else {
                break
            }

            # Check if followed by whitespace + '+' + whitespace + next string literal
            $save = $i
            while ($save -lt $len -and [char]::IsWhiteSpace($CsText[$save])) { $save++ }
            if ($save -lt $len -and $CsText[$save] -eq '+') {
                $save++
                while ($save -lt $len -and [char]::IsWhiteSpace($CsText[$save])) { $save++ }
                if ($save -lt $len -and ($CsText[$save] -eq '"' -or ($CsText[$save] -eq '@' -and ($save + 1) -lt $len -and $CsText[$save + 1] -eq '"'))) {
                    $i = $save
                    continue
                }
            }
            break
        }

        $text = $sb.ToString()
        if ($isWrapInMain) {
            $text = "type Main {`n    function main {`n" + $text + "`n    }`n}`n"
        }

        # Filter to likely ERA source programs
        if ($text.Length -ge 12 -and $text.Length -le 32768 -and
            ($text -match '\b(function|type|print|loop|while|for|if|return|use)\b') -and
            ($text -notmatch '\b(namespace|public class|private static|using System|Assert\.)\b') -and
            ($text -match '[.;\{\}]')) {
            $found.Add(@{ Text = $text })
        }
    }

    return $found
}

# ---------------------------------------------------------------------------
# Generate synthetic GOOD .erab files across v1.0..v1.6 and edge cases
# ---------------------------------------------------------------------------
function Build-SyntheticGoodCorpus {
    param([hashtable]$SeenHashes)
    $added = 0

    # 1. v1.0 empty module (EntryFuncIndex = -1)
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = 1; $m.MinorVersion = 0; $m.EntryFuncIndex = -1
    if (Write-GoodBytes -Name 'synth_v10_empty.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes -AlwaysKeep) { $added++ }

    # 2. v1.0 empty-name entry function (allowed ONLY when fIdx == EntryFuncIndex)
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = 1; $m.MinorVersion = 0; $m.EntryFuncIndex = 0
    $emptySym = $m.InternSymbol('')
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($emptySym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]1, [uint32]0, [uint32]1)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    if (Write-GoodBytes -Name 'synth_v10_empty_entry_name.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes) { $added++ }

    # 3. v1.0 rich constants (special IEEE-754 doubles, JSON-escaped + UTF-8 strings) + arithmetic + call/ret
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = 1; $m.MinorVersion = 0; $m.EntryFuncIndex = 1
    $helperSym = $m.InternSymbol('add_one')
    $mainSym = $m.InternSymbol('main')
    $ctrlStr = "quote`"slash\bs" + [char]8 + "ff" + [char]12 + "nl`ncr`rtab`tnul" + [char]0 + "ctrl" + [char]1 + [char]31 + "utf8:caf" + [char]0x00E9
    [void]$m.AddStringConstant('')
    [void]$m.AddStringConstant($ctrlStr)
    $k0 = $m.AddNumberConstant(0.0)
    $kNeg0 = $m.AddNumberConstant(-0.0)
    $k1 = $m.AddNumberConstant(1.5)
    [void]$m.AddNumberConstant([double]::NaN)
    [void]$m.AddNumberConstant([double]::PositiveInfinity)
    [void]$m.AddNumberConstant([double]::NegativeInfinity)
    [void]$m.AddNumberConstant([double]::Epsilon)
    # func 0: add_one(r0: Number) -> Number
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($helperSym, [uint16]1, [Era.M1.Bytecode.ReturnKind]::Number, [uint16]3, [uint32]0, [uint32]6)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOP)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 1 -B $k1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::ADD) -A 2 -B 0 -C 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NEG) -A 2 -B 2))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::MOVE) -A 1 -B 2))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::RET) -Aux 1 -A 1))
    # func 1: main() -> Void
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($mainSym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]3, [uint32]6, [uint32]6)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 0 -B $k0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 1 -B $kNeg0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::SUB) -A 0 -B 0 -C 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CALL) -Aux 1 -A 2 -B 0 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT) -A 2))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    if (Write-GoodBytes -Name 'synth_v10_rich.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes) { $added++ }

    # 4. v1.1 types, param kinds, booleans, lists, objects, control flow, unreachable NOP
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = 1; $m.MinorVersion = 1; $m.EntryFuncIndex = 0
    $mainSym = $m.InternSymbol('main')
    $boxSym = $m.InternSymbol('Box')
    $fValSym = $m.InternSymbol('val')
    $fFlagSym = $m.InternSymbol('flag')
    $fRefSym = $m.InternSymbol('ref')
    $td = New-Object Era.M1.Bytecode.ErabTypeDesc($boxSym)
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc($fValSym, [Era.M1.Bytecode.ErabValueKind]::Number)))
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc($fFlagSym, [Era.M1.Bytecode.ErabValueKind]::Bool)))
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc($fRefSym, [Era.M1.Bytecode.ErabValueKind]::ObjectRef)))
    $m.Types.Add($td)
    $kNum = $m.AddNumberConstant(7.0)
    $kStr = $m.AddStringConstant('hello')
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($mainSym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]8, [uint32]0, [uint32]16)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 0 -B $kNum))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADB) -A 1 -B 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOT) -A 1 -B 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADS) -A 2 -B $kStr))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NEWOBJ) -A 3 -B 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::SETFIELD) -Aux ([byte][Era.M1.Bytecode.ErabValueKind]::Number) -A 3 -B 0 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::GETFIELD) -Aux ([byte][Era.M1.Bytecode.ErabValueKind]::Number) -A 4 -B 3 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NEWLIST) -Aux ([byte][Era.M1.Bytecode.ErabValueKind]::Number) -A 5))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LISTADD) -Aux ([byte][Era.M1.Bytecode.ErabValueKind]::Number) -A 5 -B 4))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LISTLEN) -A 6 -B 5))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CMPLT) -A 7 -B 0 -C 6))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::JMP_IF_FALSE) -A 7 -B 14 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT_STR) -A 2))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::JMP) -B 14 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOP))) # unreachable valid instruction
    if (Write-GoodBytes -Name 'synth_v11_types_cfg.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes) { $added++ }

    # 5. v1.2 closures, signatures, syscalls
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = 1; $m.MinorVersion = 2; $m.EntryFuncIndex = 1
    $lamSym = $m.InternSymbol('lam')
    $mainSym = $m.InternSymbol('main')
    $sigIdx = $m.AddSignature([Era.M1.Bytecode.ReturnKind]::Number, [Era.M1.Bytecode.ErabValueKind[]]@([Era.M1.Bytecode.ErabValueKind]::Number))
    $lamParams = [Era.M1.Bytecode.ErabValueKind[]]@([Era.M1.Bytecode.ErabValueKind]::ObjectRef, [Era.M1.Bytecode.ErabValueKind]::Number)
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($lamSym, [uint16]2, [Era.M1.Bytecode.ReturnKind]::Number, [uint16]4, [uint32]0, [uint32]3, $lamParams)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::GETCAPTURE) -Aux ([byte][Era.M1.Bytecode.ErabValueKind]::Number) -A 2 -B 0 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::ADD) -A 3 -B 1 -C 2))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::RET) -Aux 1 -A 3))
    $kNum = $m.AddNumberConstant(10.0)
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($mainSym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]5, [uint32]3, [uint32]6)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 0 -B $kNum))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::MKCLOSURE) -Aux 1 -A 1 -B 0 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CALL_INDIRECT) -Aux $sigIdx -A 2 -B 1 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::SYSCALL) -Aux 1 -A 3 -B ([Era.M1.Bytecode.NativeSyscalls]::MathSqrt) -C 2))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT) -A 3))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    if (Write-GoodBytes -Name 'synth_v12_closures.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes) { $added++ }

    # 6. v1.3 typed ints/longs/floats, special float32s, conversions, v1.3 syscall
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = 1; $m.MinorVersion = 3; $m.EntryFuncIndex = 0
    $mainSym = $m.InternSymbol('main')
    $kI64Min = $m.InternInt64([long]::MinValue)
    $kI64Max = $m.InternInt64([long]::MaxValue)
    [void]$m.InternInt64(-1L)
    $kF32 = $m.InternFloat32([float]3.25)
    [void]$m.InternFloat32([float](-0.0))
    [void]$m.InternFloat32([float]::NaN)
    [void]$m.InternFloat32([float]::PositiveInfinity)
    [void]$m.InternFloat32([float]::NegativeInfinity)
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($mainSym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]8, [uint32]0, [uint32]11)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADI32) -A 0 -B 42 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADI64) -A 1 -B $kI64Min))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADI64) -A 2 -B $kI64Max))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::ADDL) -A 3 -B 1 -C 2))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADF32) -A 4 -B $kF32))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CONV) -Aux ([byte][Era.M1.Bytecode.ConvKind]::I2D) -A 5 -B 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::SYSCALL) -Aux 1 -A 6 -B ([Era.M1.Bytecode.NativeSyscalls]::StrFromInt) -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT_I32) -A 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT_I64) -A 3))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT_F32) -A 4))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    if (Write-GoodBytes -Name 'synth_v13_typed.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes) { $added++ }

    # 7. v1.4 exception handlers (typed + catch-all), THROW, PRINT_CHAR, I2C, StrFromChar
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = 1; $m.MinorVersion = 4; $m.EntryFuncIndex = 0
    $mainSym = $m.InternSymbol('main')
    $errSym = $m.InternSymbol('MyError')
    $m.Types.Add((New-Object Era.M1.Bytecode.ErabTypeDesc($errSym)))
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($mainSym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]5, [uint32]0, [uint32]8)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADI32) -A 0 -B 65 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CONV) -Aux ([byte][Era.M1.Bytecode.ConvKind]::I2C) -A 0 -B 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT_CHAR) -A 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::SYSCALL) -Aux 1 -A 1 -B ([Era.M1.Bytecode.NativeSyscalls]::StrFromChar) -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NEWOBJ) -A 2 -B 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::THROW) -A 2))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT_OBJ) -A 3))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.ExceptionHandlers.Add((New-Object Era.M1.Bytecode.ErabExceptionHandler([uint32]0, [uint32]4, [uint32]6, [uint32]6, 0, [uint16]3)))
    $m.ExceptionHandlers.Add((New-Object Era.M1.Bytecode.ErabExceptionHandler([uint32]0, [uint32]0, [uint32]6, [uint32]6, -1, [uint16]3)))
    if (Write-GoodBytes -Name 'synth_v14_exceptions.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes) { $added++ }

    # 8. v1.5 Nebula syscalls (79..84)
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = 1; $m.MinorVersion = 5; $m.EntryFuncIndex = 0
    $mainSym = $m.InternSymbol('main')
    $kName = $m.AddStringConstant('demo')
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($mainSym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]4, [uint32]0, [uint32]4)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADS) -A 0 -B $kName))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::SYSCALL) -Aux 1 -A 1 -B ([Era.M1.Bytecode.NativeSyscalls]::NebulaAvailable) -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT_BOOL) -A 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    if (Write-GoodBytes -Name 'synth_v15_nebula.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes) { $added++ }

    # 9. v1.6 source files and per-function line tables
    $m = New-Object Era.M1.Bytecode.ErabModule
    $m.MajorVersion = 1; $m.MinorVersion = 6; $m.EntryFuncIndex = 0
    $mainSym = $m.InternSymbol('main')
    $helperSym = $m.InternSymbol('helper')
    $s0 = $m.AddSourceFile('src/main.era', [uint32]42)
    $s1 = $m.AddSourceFile('src/util.era', [uint32]10)
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($mainSym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]2, [uint32]0, [uint32]3)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOP)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CALL) -Aux 0 -A 0 -B 1 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($helperSym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]1, [uint32]3, [uint32]2)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOP)))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::RET) -Aux 0 -A 0))
    $lt0 = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]0)
    $lt0.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]0, $s0, [uint32]1)))
    $lt0.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]1, $s0, [uint32]12)))
    $lt0.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]2, $s0, [uint32]42)))
    $lt1 = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]1)
    $lt1.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]0, $s1, [uint32]3)))
    $lt1.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]1, $s1, [uint32]10)))
    $m.LineTables.Add($lt0)
    $m.LineTables.Add($lt1)
    if (Write-GoodBytes -Name 'synth_v16_linetables.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes) { $added++ }

    # 10. v1.6 library-only module (EntryFuncIndex = -1)
    $m.EntryFuncIndex = -1
    if (Write-GoodBytes -Name 'synth_v16_no_entry.erab' -Bytes ([Era.M1.Bytecode.ErabWriter]::Serialize($m)) -SeenHashes $SeenHashes) { $added++ }

    return $added
}

# ---------------------------------------------------------------------------
# Generate hand-made BAD .erab files (at least one for every C# reader & validator rule)
# ---------------------------------------------------------------------------
function Build-BadCorpus {
    $count = 0
    $add = {
        param([string]$Name, [byte[]]$Bytes)
        Write-BadBytes -Name $Name -Bytes $Bytes
        $script:badAdded++
    }
    $script:badAdded = 0

    # --- A. ErabReader binary / header / limit / section errors ---
    & $add 'bad_001_empty_file.erab' ([byte[]]@())
    & $add 'bad_002_truncated_header.erab' (New-Object byte[] 31)
    & $add 'bad_003_magic.erab' (Make-RawHeader -Magic ([byte[]]@(0x45, 0x52, 0x41, 0x58)))
    & $add 'bad_004_version_major.erab' (Make-RawHeader -Major 2 -Minor 0)
    # Preserve the historical file. Its v1.7 header is now supported but its body is truncated.
    & $add 'bad_005_version_minor.erab' (Make-RawHeader -Major 1 -Minor 7)
    & $add 'bad_006_flags_nonzero.erab' (Make-RawHeader -Flags 1)
    & $add 'bad_007_sym_count_limit.erab' (Make-RawHeader -SymCount 65537)
    & $add 'bad_008_const_count_limit.erab' (Make-RawHeader -ConstCount 65537)
    & $add 'bad_009_func_count_limit.erab' (Make-RawHeader -FuncCount 65537)
    & $add 'bad_010_instr_count_limit.erab' (Make-RawHeader -InstrCount 1048577)
    & $add 'bad_011_entry_negative.erab' (Make-RawHeader -Entry -2)
    & $add 'bad_012_entry_oob.erab' (Make-RawHeader -Entry 0 -FuncCount 0)
    & $add 'bad_013_truncated_sections.erab' (Make-RawHeader -SymCount 1)
    & $add 'bad_014_symbol_len_limit.erab' (Concat-Bytes @((Make-RawHeader -SymCount 1), (Make-U32Bytes 65537)))
    & $add 'bad_015_symbol_len_eof.erab' (Concat-Bytes @((Make-RawHeader -SymCount 1), (Make-U32Bytes 10), ([byte[]]@(0x41, 0x42))))
    & $add 'bad_016_symbol_utf8_invalid.erab' (Concat-Bytes @((Make-RawHeader -SymCount 1), (Make-U32Bytes 2), ([byte[]]@(0xFF, 0xFE))))
    & $add 'bad_017_symbol_utf8_surrogate.erab' (Concat-Bytes @((Make-RawHeader -SymCount 1), (Make-U32Bytes 3), ([byte[]]@(0xED, 0xA0, 0x80))))
    & $add 'bad_018_const_tag_invalid.erab' (Concat-Bytes @((Make-RawHeader -ConstCount 1), ([byte[]]@(99, 0, 0, 0, 0, 0, 0, 0, 0))))
    & $add 'bad_019_const_int64_in_v12.erab' (Concat-Bytes @((Make-RawHeader -Minor 2 -ConstCount 1), ([byte[]]@(3, 0, 0, 0, 0, 0, 0, 0, 0)), (Make-U32Bytes 0), (Make-U32Bytes 0)))
    & $add 'bad_020_const_float32_in_v12.erab' (Concat-Bytes @((Make-RawHeader -Minor 2 -ConstCount 1), ([byte[]]@(4, 0, 0, 0, 0, 0, 0, 0, 0)), (Make-U32Bytes 0), (Make-U32Bytes 0)))
    & $add 'bad_021_const_string_padding.erab' (Concat-Bytes @((Make-RawHeader -SymCount 1 -ConstCount 1), (Make-U32Bytes 1), ([byte[]]@(0x61)), ([byte[]]@(2, 0, 0, 0, 0, 1, 0, 0, 0))))
    & $add 'bad_022_const_float32_padding.erab' (Concat-Bytes @((Make-RawHeader -Minor 3 -ConstCount 1), ([byte[]]@(4, 0, 0, 0, 0, 1, 0, 0, 0)), (Make-U32Bytes 0), (Make-U32Bytes 0)))

    # Function RegisterCount > MaxRegistersPerFunction (1024)
    $m = New-ValidBaseModule 0
    $m.Functions[0].RegisterCount = 1025
    & $add 'bad_023_func_reg_limit.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # v1.1 truncated params / type count
    & $add 'bad_024_v11_truncated_meta.erab' (Make-RawHeader -Minor 1)

    # v1.1 invalid param kind (value 4 = Int32 not valid in v1.1)
    $m = New-ValidBaseModule 1
    $m.EntryFuncIndex = -1
    $m.Functions[0].Arity = 1
    $m.Functions[0].RegisterCount = 1
    $m.Functions[0].ParamKinds = [Era.M1.Bytecode.ErabValueKind[]]@([Era.M1.Bytecode.ErabValueKind]::Int32)
    & $add 'bad_025_v11_param_kind_invalid.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # v1.1 typeCount > limit
    & $add 'bad_026_v11_type_count_limit.erab' (Concat-Bytes @((Make-RawHeader -Minor 1), (Make-U32Bytes 65537)))

    # v1.1 truncated type descriptor
    & $add 'bad_027_v11_truncated_types.erab' (Concat-Bytes @((Make-RawHeader -Minor 1), (Make-U32Bytes 1), ([byte[]]@(0, 0, 0))))

    # v1.1 invalid field kind (Int32 in v1.1)
    $m = New-ValidBaseModule 1
    $td = New-Object Era.M1.Bytecode.ErabTypeDesc($m.InternSymbol('T'))
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc($m.InternSymbol('f'), [Era.M1.Bytecode.ErabValueKind]::Int32)))
    $m.Types.Add($td)
    & $add 'bad_028_v11_field_kind_invalid.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # v1.2 missing signature table / sigCount > 256 / sig paramCount > 254 / bad sig param kind
    & $add 'bad_029_v12_truncated_sigs.erab' (Concat-Bytes @((Make-RawHeader -Minor 2), (Make-U32Bytes 0)))
    & $add 'bad_030_v12_sig_count_limit.erab' (Concat-Bytes @((Make-RawHeader -Minor 2), (Make-U32Bytes 0), (Make-U32Bytes 257)))
    & $add 'bad_031_v12_sig_param_count_limit.erab' (Concat-Bytes @((Make-RawHeader -Minor 2), (Make-U32Bytes 0), (Make-U32Bytes 1), ([byte[]]@(0, 255))))
    & $add 'bad_032_v12_sig_param_kind_invalid.erab' (Concat-Bytes @((Make-RawHeader -Minor 2), (Make-U32Bytes 0), (Make-U32Bytes 1), ([byte[]]@(0, 1, 99))))

    # v1.4 truncated handlers / handlerCount > limit
    & $add 'bad_033_v14_truncated_handlers.erab' (Concat-Bytes @((Make-RawHeader -Minor 4), (Make-U32Bytes 0), (Make-U32Bytes 0)))
    & $add 'bad_034_v14_handler_count_limit.erab' (Concat-Bytes @((Make-RawHeader -Minor 4), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 1048577)))

    # v1.6 truncated sources / sourceCount limit / truncated linetables / lineTableCount limit / line entries limit
    & $add 'bad_035_v16_truncated_sources.erab' (Concat-Bytes @((Make-RawHeader -Minor 6), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 0)))
    & $add 'bad_036_v16_source_count_limit.erab' (Concat-Bytes @((Make-RawHeader -Minor 6), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 65537)))
    & $add 'bad_037_v16_truncated_linetables.erab' (Concat-Bytes @((Make-RawHeader -Minor 6), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 0)))
    & $add 'bad_038_v16_linetable_count_limit.erab' (Concat-Bytes @((Make-RawHeader -Minor 6), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 65537)))
    & $add 'bad_039_v16_line_entries_limit.erab' (Concat-Bytes @((Make-RawHeader -Minor 6), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 0), (Make-U32Bytes 1), (Make-U32Bytes 0), (Make-U32Bytes 1048577)))

    # Trailing bytes (v1.0 and v1.6)
    $m = New-ValidBaseModule 0
    & $add 'bad_040_v10_trailing_bytes.erab' (Concat-Bytes @(([Era.M1.Bytecode.ErabWriter]::Serialize($m)), ([byte[]]@(0x00))))
    $m = New-ValidBaseModule 6
    & $add 'bad_041_v16_trailing_bytes.erab' (Concat-Bytes @(([Era.M1.Bytecode.ErabWriter]::Serialize($m)), ([byte[]]@(0x00))))

    # --- B. ErabValidator section / table rules ---

    # ERAB_BAD_CONST_SYMBOL
    $m = New-ValidBaseModule 0
    $m.Constants.Add([Era.M1.Bytecode.ConstantEntry]::FromStringSym([uint32]99))
    & $add 'bad_042_const_string_sym_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_BAD_FUNC_NAME_SYMBOL
    $m = New-ValidBaseModule 0
    $m.Functions[0].NameSymIdx = 99
    & $add 'bad_043_func_name_sym_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_EMPTY_FUNC_NAME (non-entry function with empty name)
    $m = New-ValidBaseModule 0
    $m.EntryFuncIndex = -1
    $emptyIdx = $m.InternSymbol('')
    $m.Functions[0].NameSymIdx = $emptyIdx
    & $add 'bad_044_func_name_empty_nonentry.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_BAD_ARITY (> 255)
    $m = New-ValidBaseModule 0
    $m.EntryFuncIndex = -1
    $m.Functions[0].Arity = 256
    $m.Functions[0].RegisterCount = 256
    & $add 'bad_045_func_arity_over_255.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_REG_LESS_THAN_ARITY
    $m = New-ValidBaseModule 0
    $m.EntryFuncIndex = -1
    $m.Functions[0].Arity = 3
    $m.Functions[0].RegisterCount = 2
    & $add 'bad_046_func_reg_lt_arity.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_BAD_RETURN_KIND (invalid enum, Bool in v1.0, Int32 in v1.2)
    $m = New-ValidBaseModule 0
    $m.Functions[0].ReturnKind = [System.Enum]::ToObject([Era.M1.Bytecode.ReturnKind], [byte]99)
    & $add 'bad_047_func_return_kind_invalid.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 0
    $m.Functions[0].ReturnKind = [Era.M1.Bytecode.ReturnKind]::Bool
    & $add 'bad_048_func_return_kind_v11_in_v10.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 2
    $m.Functions[0].ReturnKind = [Era.M1.Bytecode.ReturnKind]::Int32
    & $add 'bad_049_func_return_kind_v13_in_v12.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_NONZERO_RESERVED (Reserved, Reserved2, Reserved3)
    $m = New-ValidBaseModule 0; $m.Functions[0].Reserved = 1
    & $add 'bad_050_func_reserved1.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))
    $m = New-ValidBaseModule 0; $m.Functions[0].Reserved2 = 1
    & $add 'bad_051_func_reserved2.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))
    $m = New-ValidBaseModule 0; $m.Functions[0].Reserved3 = 1
    & $add 'bad_052_func_reserved3.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_ENTRY_NONZERO_ARITY
    $m = New-ValidBaseModule 0
    $m.Functions[0].Arity = 1
    $m.Functions[0].RegisterCount = 2
    & $add 'bad_053_entry_nonzero_arity.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_EMPTY_FUNC_SLICE
    $m = New-ValidBaseModule 0
    $m.Functions[0].CodeLength = 0
    & $add 'bad_054_func_empty_slice.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_SLICE_OUT_OF_BOUNDS
    $m = New-ValidBaseModule 0
    $m.Functions[0].CodeLength = 2
    & $add 'bad_055_func_slice_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_SLICE_OVERLAP
    $m = New-ValidBaseModule 0
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeOffset = 0; $m.Functions[0].CodeLength = 2
    $f2Sym = $m.InternSymbol('other')
    $m.Functions.Add((New-Object Era.M1.Bytecode.FunctionEntry($f2Sym, [uint16]0, [Era.M1.Bytecode.ReturnKind]::Void, [uint16]1, [uint32]1, [uint32]1)))
    & $add 'bad_056_func_slice_overlap.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # Type table rules (v1.1+)
    $m = New-ValidBaseModule 1
    $m.Types.Add((New-Object Era.M1.Bytecode.ErabTypeDesc([uint32]99)))
    & $add 'bad_057_type_name_sym_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 1
    $m.Types.Add((New-Object Era.M1.Bytecode.ErabTypeDesc($m.InternSymbol(''))))
    & $add 'bad_058_type_name_empty.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 1
    $tSym = $m.InternSymbol('Dup')
    $m.Types.Add((New-Object Era.M1.Bytecode.ErabTypeDesc($tSym)))
    $m.Types.Add((New-Object Era.M1.Bytecode.ErabTypeDesc($tSym)))
    & $add 'bad_059_type_name_duplicate.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 1
    $td = New-Object Era.M1.Bytecode.ErabTypeDesc($m.InternSymbol('T'))
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc([uint32]99, [Era.M1.Bytecode.ErabValueKind]::Number)))
    $m.Types.Add($td)
    & $add 'bad_060_field_name_sym_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 1
    $td = New-Object Era.M1.Bytecode.ErabTypeDesc($m.InternSymbol('T'))
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc($m.InternSymbol(''), [Era.M1.Bytecode.ErabValueKind]::Number)))
    $m.Types.Add($td)
    & $add 'bad_061_field_name_empty.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 1
    $td = New-Object Era.M1.Bytecode.ErabTypeDesc($m.InternSymbol('T'))
    $fSym = $m.InternSymbol('x')
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc($fSym, [Era.M1.Bytecode.ErabValueKind]::Number)))
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc($fSym, [Era.M1.Bytecode.ErabValueKind]::Bool)))
    $m.Types.Add($td)
    & $add 'bad_062_field_name_duplicate.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # Signature table rules (v1.2+)
    $m = New-ValidBaseModule 2
    $badSigRet = [System.Enum]::ToObject([Era.M1.Bytecode.ReturnKind], [byte]99)
    $m.Signatures.Add((New-Object Era.M1.Bytecode.ErabFuncSig($badSigRet, [Era.M1.Bytecode.ErabValueKind[]]@())))
    & $add 'bad_063_sig_return_kind_invalid.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 2
    $m.Signatures.Add((New-Object Era.M1.Bytecode.ErabFuncSig([Era.M1.Bytecode.ReturnKind]::Int32, [Era.M1.Bytecode.ErabValueKind[]]@())))
    & $add 'bad_064_sig_return_kind_v13_in_v12.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # Exception handler table rules (v1.4+)
    $m = New-ValidBaseModule 4
    $m.ExceptionHandlers.Add((New-Object Era.M1.Bytecode.ErabExceptionHandler([uint32]5, [uint32]0, [uint32]1, [uint32]0, -1, [uint16]0)))
    & $add 'bad_065_eh_func_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 4
    $m.ExceptionHandlers.Add((New-Object Era.M1.Bytecode.ErabExceptionHandler([uint32]0, [uint32]1, [uint32]1, [uint32]0, -1, [uint16]0)))
    & $add 'bad_066_eh_try_range_empty.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 4
    $m.ExceptionHandlers.Add((New-Object Era.M1.Bytecode.ErabExceptionHandler([uint32]0, [uint32]0, [uint32]2, [uint32]0, -1, [uint16]0)))
    & $add 'bad_067_eh_try_range_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 4
    $m.ExceptionHandlers.Add((New-Object Era.M1.Bytecode.ErabExceptionHandler([uint32]0, [uint32]0, [uint32]1, [uint32]1, -1, [uint16]0)))
    & $add 'bad_068_eh_handler_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 4
    $m.ExceptionHandlers.Add((New-Object Era.M1.Bytecode.ErabExceptionHandler([uint32]0, [uint32]0, [uint32]1, [uint32]0, -2, [uint16]0)))
    & $add 'bad_069_eh_catch_type_neg2.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 4
    $m.ExceptionHandlers.Add((New-Object Era.M1.Bytecode.ErabExceptionHandler([uint32]0, [uint32]0, [uint32]1, [uint32]0, 0, [uint16]0)))
    & $add 'bad_070_eh_catch_type_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 4
    $m.ExceptionHandlers.Add((New-Object Era.M1.Bytecode.ErabExceptionHandler([uint32]0, [uint32]0, [uint32]1, [uint32]0, -1, [uint16]2)))
    & $add 'bad_071_eh_catch_reg_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # Source file & line table rules (v1.6+)
    $m = New-ValidBaseModule 6
    $m.SourceFiles.Add((New-Object Era.M1.Bytecode.ErabSourceFile([uint32]99, [uint32]10)))
    & $add 'bad_072_src_path_sym_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    $m.SourceFiles.Add((New-Object Era.M1.Bytecode.ErabSourceFile($m.InternSymbol(''), [uint32]10)))
    & $add 'bad_073_src_path_empty.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    $m.SourceFiles.Add((New-Object Era.M1.Bytecode.ErabSourceFile($m.InternSymbol('a.era'), [uint32]0)))
    & $add 'bad_074_src_linecount_zero.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    [void]$m.AddSourceFile('a.era', [uint32]10)
    $lt = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]5)
    $lt.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]0, [uint32]0, [uint32]1)))
    $m.LineTables.Add($lt)
    & $add 'bad_075_lt_func_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    [void]$m.AddSourceFile('a.era', [uint32]10)
    $lt1 = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]0)
    $lt2 = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]0)
    $m.LineTables.Add($lt1); $m.LineTables.Add($lt2)
    & $add 'bad_076_lt_duplicate_func.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    [void]$m.AddSourceFile('a.era', [uint32]10)
    $lt = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]0)
    $lt.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]1, [uint32]0, [uint32]1)))
    $m.LineTables.Add($lt)
    & $add 'bad_077_lt_ip_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOP)))
    $m.Functions[0].CodeLength = 2
    [void]$m.AddSourceFile('a.era', [uint32]10)
    $lt = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]0)
    $lt.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]1, [uint32]0, [uint32]2)))
    $lt.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]0, [uint32]0, [uint32]1)))
    $m.LineTables.Add($lt)
    & $add 'bad_078_lt_unsorted.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOP)))
    $m.Functions[0].CodeLength = 2
    [void]$m.AddSourceFile('a.era', [uint32]10)
    $lt = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]0)
    $lt.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]0, [uint32]0, [uint32]1)))
    $lt.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]0, [uint32]0, [uint32]2)))
    $m.LineTables.Add($lt)
    & $add 'bad_079_lt_duplicate_ip.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    [void]$m.AddSourceFile('a.era', [uint32]10)
    $lt = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]0)
    $lt.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]0, [uint32]1, [uint32]1)))
    $m.LineTables.Add($lt)
    & $add 'bad_080_lt_source_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    [void]$m.AddSourceFile('a.era', [uint32]10)
    $lt = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]0)
    $lt.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]0, [uint32]0, [uint32]0)))
    $m.LineTables.Add($lt)
    & $add 'bad_081_lt_line_zero.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 6
    [void]$m.AddSourceFile('a.era', [uint32]10)
    $lt = New-Object Era.M1.Bytecode.ErabFunctionLineTable([uint32]0)
    $lt.Entries.Add((New-Object Era.M1.Bytecode.ErabLineEntry([uint32]0, [uint32]0, [uint32]11)))
    $m.LineTables.Add($lt)
    & $add 'bad_082_lt_line_gt_source.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # --- C. ErabValidator CFG, opcode, operand, and type-safety rules ---

    # ERAB_MISSING_TERMINATOR
    $m = New-ValidBaseModule 0
    $m.Instructions[0] = (New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOP))
    & $add 'bad_083_cfg_missing_terminator.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_UNKNOWN_OPCODE (0xFF, and version gating v1.1/v1.2/v1.3/v1.4)
    $m = New-ValidBaseModule 6
    $badOpFF = [System.Enum]::ToObject([Era.M1.Bytecode.Opcode], [byte]0xFF)
    $m.Instructions[0] = (New-Ins -Op $badOpFF)
    & $add 'bad_084_op_unknown.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 0
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADB) -A 0 -B 1))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_085_op_v11_in_v10.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 1
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::SYSCALL) -Aux 0 -A 0 -B 1))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_086_op_v12_in_v11.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 2
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADI32) -A 0 -B 1))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_087_op_v13_in_v12.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 3
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADNULL) -A 0))
    $m.Instructions[1] = (New-Ins -Op ([Era.M1.Bytecode.Opcode]::THROW) -A 0)
    $m.Functions[0].CodeLength = 2
    & $add 'bad_088_op_v14_in_v13.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_NONZERO_UNUSED_OPERAND
    $m = New-ValidBaseModule 0
    $m.Instructions[0] = (New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT) -A 1)
    & $add 'bad_089_op_unused_operand_halt.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 0
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOP) -Aux 1))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_090_op_unused_operand_nop.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_REG_OUT_OF_BOUNDS
    $m = New-ValidBaseModule 0
    $k0 = $m.AddNumberConstant(1.0)
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 2 -B $k0))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_091_op_reg_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_CONST_OUT_OF_BOUNDS
    $m = New-ValidBaseModule 0
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 0 -B 0))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_092_op_const_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_CONST_NOT_NUMBER / STRING / INT64 / FLOAT32
    $m = New-ValidBaseModule 0
    $ks = $m.AddStringConstant('abc')
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 0 -B $ks))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_093_op_const_not_number.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 1
    $kn = $m.AddNumberConstant(1.0)
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADS) -A 0 -B $kn))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_094_op_const_not_string.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 3
    $kn = $m.AddNumberConstant(1.0)
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADI64) -A 0 -B $kn))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_095_op_const_not_int64.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 3
    $kn = $m.AddNumberConstant(1.0)
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADF32) -A 0 -B $kn))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_096_op_const_not_float32.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_INVALID_OPERAND (LOADB B=2)
    $m = New-ValidBaseModule 1
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADB) -A 0 -B 2))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_097_op_loadb_imm.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_UNINITIALIZED_REG (ADD reading uninitialized reg)
    $m = New-ValidBaseModule 0
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::ADD) -A 0 -B 0 -C 1))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_098_op_uninit_reg.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_TYPE_MISMATCH (NOT on Number)
    $m = New-ValidBaseModule 1
    $kn = $m.AddNumberConstant(1.0)
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 0 -B $kn))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NOT) -A 1 -B 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 3
    & $add 'bad_099_op_type_mismatch.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # CFG merge kills mismatched reg kind (r1 = Number on path A, Bool on path B -> Void at merge -> PRINT fails)
    $m = New-ValidBaseModule 1
    $kn = $m.AddNumberConstant(1.0)
    $m.Functions[0].RegisterCount = 3
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADB) -A 0 -B 1))           # 0
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::JMP_IF_FALSE) -A 0 -B 4))    # 1 -> 4
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 1 -B $kn))         # 2
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::JMP) -B 5))                  # 3 -> 5
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADB) -A 1 -B 0))           # 4
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::PRINT) -A 1))                # 5
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))                      # 6
    $m.Functions[0].CodeLength = 7
    & $add 'bad_100_cfg_merge_mismatch.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_JUMP_OUT_OF_BOUNDS (JMP and JMP_IF_FALSE)
    $m = New-ValidBaseModule 1
    $m.Instructions[0] = (New-Ins -Op ([Era.M1.Bytecode.Opcode]::JMP) -B 5)
    & $add 'bad_101_op_jmp_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 1
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADB) -A 0 -B 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::JMP_IF_FALSE) -A 0 -B 9))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 3
    & $add 'bad_102_op_jmp_if_false_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_CALL_TARGET_OUT_OF_BOUNDS & ERAB_CALL_ARITY_MISMATCH
    $m = New-ValidBaseModule 0
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::CALL) -Aux 0 -A 0 -B 5 -C 0))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_103_op_call_target_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 0
    $kn = $m.AddNumberConstant(1.0)
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 0 -B $kn))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CALL) -Aux 1 -A 0 -B 0 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 3
    & $add 'bad_104_op_call_arity_mismatch.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_RET_KIND_MISMATCH (RET aux=1 in Void function)
    $m = New-ValidBaseModule 0
    $kn = $m.AddNumberConstant(1.0)
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 0 -B $kn))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::RET) -Aux 1 -A 0))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_105_op_ret_kind_mismatch.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_TYPE_OUT_OF_BOUNDS (NEWOBJ)
    $m = New-ValidBaseModule 1
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::NEWOBJ) -A 0 -B 0))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_106_op_newobj_type_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_FIELD_OUT_OF_BOUNDS (GETFIELD) & SETFIELD kind mismatch
    $m = New-ValidBaseModule 1
    $td = New-Object Era.M1.Bytecode.ErabTypeDesc($m.InternSymbol('T'))
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc($m.InternSymbol('f'), [Era.M1.Bytecode.ErabValueKind]::Number)))
    $m.Types.Add($td)
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NEWOBJ) -A 0 -B 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::GETFIELD) -Aux ([byte][Era.M1.Bytecode.ErabValueKind]::Number) -A 1 -B 0 -C 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 3
    & $add 'bad_107_op_getfield_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 1
    $td = New-Object Era.M1.Bytecode.ErabTypeDesc($m.InternSymbol('T'))
    $td.Fields.Add((New-Object Era.M1.Bytecode.ErabFieldDesc($m.InternSymbol('f'), [Era.M1.Bytecode.ErabValueKind]::Number)))
    $m.Types.Add($td)
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::NEWOBJ) -A 0 -B 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADB) -A 1 -B 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::SETFIELD) -Aux ([byte][Era.M1.Bytecode.ErabValueKind]::Bool) -A 0 -B 0 -C 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 4
    & $add 'bad_108_op_setfield_kind_mismatch.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_BAD_SYSCALL (unknown, v1.3 in v1.2, v1.4 in v1.3, v1.5 in v1.4)
    $m = New-ValidBaseModule 6
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::SYSCALL) -Aux 0 -A 0 -B 999))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_109_op_syscall_unknown.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 2
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::SYSCALL) -Aux 0 -A 0 -B 60))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_110_op_syscall_v13_in_v12.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 3
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADI32) -A 0 -B 65))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::SYSCALL) -Aux 1 -A 1 -B 78 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 3
    & $add 'bad_111_op_syscall_v14_in_v13.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 4
    $ks = $m.AddStringConstant('x')
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADS) -A 0 -B $ks))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::SYSCALL) -Aux 1 -A 1 -B 84 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 3
    & $add 'bad_112_op_syscall_v15_in_v14.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_BAD_CLOSURE_TARGET (target arity 0)
    $m = New-ValidBaseModule 2
    $m.Instructions.Insert(0, (New-Ins -Op ([Era.M1.Bytecode.Opcode]::MKCLOSURE) -Aux 0 -A 0 -B 0 -C 0))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_113_op_mkclosure_bad_target.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # ERAB_BAD_SIGNATURE (CALL_INDIRECT sig oob)
    $m = New-ValidBaseModule 2
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADNULL) -A 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CALL_INDIRECT) -Aux 0 -A 0 -B 0 -C 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 3
    & $add 'bad_114_op_call_indirect_sig_oob.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # CONV invalid aux (99, and I2B=13 in v1.3)
    $m = New-ValidBaseModule 4
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADI32) -A 0 -B 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CONV) -Aux 99 -A 1 -B 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 3
    & $add 'bad_115_op_conv_invalid_aux.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    $m = New-ValidBaseModule 3
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADI32) -A 0 -B 1))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::CONV) -Aux 13 -A 1 -B 0))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::HALT)))
    $m.Functions[0].CodeLength = 3
    & $add 'bad_116_op_conv_v14_in_v13.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # THROW non-ObjectRef
    $m = New-ValidBaseModule 4
    $kn = $m.AddNumberConstant(1.0)
    $m.Instructions.Clear()
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::LOADK) -A 0 -B $kn))
    $m.Instructions.Add((New-Ins -Op ([Era.M1.Bytecode.Opcode]::THROW) -A 0))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_117_op_throw_non_obj.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    # Unreachable bad opcode after HALT (must still be rejected)
    $m = New-ValidBaseModule 6
    $badOpFE = [System.Enum]::ToObject([Era.M1.Bytecode.Opcode], [byte]0xFE)
    $m.Instructions.Add((New-Ins -Op $badOpFE))
    $m.Functions[0].CodeLength = 2
    & $add 'bad_118_unreachable_bad_opcode.erab' ([Era.M1.Bytecode.ErabWriter]::Serialize($m))

    return $script:badAdded
}

# ===========================================================================
# Main
# ===========================================================================
# Check mode regenerates in memory and never cleans or writes the corpus.
function Write-V17Fixture {
    param([string]$Path, [byte[]]$Bytes)
    if ($CheckV17) {
        if (-not (Test-Path -LiteralPath $Path) -or
            (Get-BytesSha256Hex $Bytes) -ne (Get-BytesSha256Hex ([IO.File]::ReadAllBytes($Path)))) {
            throw "Missing or stale fixture $Path. Run build_corpus.ps1 -V17Only."
        }
    } else {
        [IO.File]::WriteAllBytes($Path, $Bytes)
    }
}

function Build-V17Corpus {
    # Change only the minor version of a complete module so truncation cannot mask acceptance.
    $future = [Era.M1.Bytecode.ErabWriter]::Serialize((New-ValidBaseModule 7))
    if (-not (Test-CsAccepts $future)) { throw 'Invalid v1.7 version-control module' }
    Set-U16LE -Buf $future -Offset 6 -Val 8
    try {
        [void][Era.M1.Loader.ErabReader]::Deserialize($future)
        throw 'Unexpected acceptance of v1.8'
    } catch {
        if (-not $_.Exception.GetBaseException().Message.Contains('Unsupported .erab version 1.8.')) { throw }
    }
    Write-V17Fixture (Join-Path $BadDir 'bad_119_version_minor_1_8.erab') $future

    if (-not $SynthAndBadOnly) {
        $compiler = Join-Path $RepoRoot 'compiler/m1/bin/Release/net10.0/Era.Compiler.dll'
        if (-not (Test-Path -LiteralPath $compiler)) { throw 'Build Era.sln in Release first.' }
        foreach ($name in 'types', 'dispatch', 'null', 'cast_error') {
            $source = Join-Path $RepoRoot "runtime/c/fixtures/v17/$name.era"
            $output = Join-Path $tempRoot "$name.erab"
            & dotnet $compiler $source -o $output
            if ($LASTEXITCODE -ne 0) { throw "Compilation failed for $source" }
            $bytes = ConvertTo-NeutralPaths -Bytes ([IO.File]::ReadAllBytes($output)) -TempRoot $tempRoot
            $module = [Era.M1.Loader.ErabReader]::Deserialize($bytes)
            [Era.M1.Loader.ErabValidator]::Validate($module)
            if ($module.MinorVersion -ne 7 -or $module.SourceFiles.Count -eq 0 -or
                $module.LineTables.Count -eq 0 -or $module.Instructions.Op -notcontains 'CASTTYPE' -or
                ($name -ne 'cast_error' -and $module.Instructions.Op -notcontains 'ISTYPE')) {
                throw "Missing v1.7 opcode or debug coverage in $source"
            }
            Write-V17Fixture (Join-Path $GoodDir "v17_$name.erab") $bytes
        }
    }

    $cases = [ordered]@{
        v16 = 'ERAB_UNKNOWN_OPCODE'
        aux = 'ERAB_NONZERO_UNUSED_OPERAND'
        type = 'ERAB_BAD_TYPE'
        dest = 'ERAB_REG_OUT_OF_BOUNDS'
        source = 'ERAB_REG_OUT_OF_BOUNDS'
        uninitialized = 'ERAB_UNINITIALIZED_REG'
        wrong_kind = 'ERAB_UNINITIALIZED_REG'
    }
    foreach ($op in 'ISTYPE', 'CASTTYPE') {
        foreach ($case in $cases.Keys) {
            $m = New-ValidBaseModule 7
            $m.Types.Add([Era.M1.Bytecode.ErabTypeDesc]::new($m.InternSymbol('Item')))
            $init = New-Ins -Op NEWOBJ
            $argsForOp = @{ Op = $op; A = 1; B = 0; C = 0; Aux = 0 }
            switch ($case) {
                v16           { $m.MinorVersion = 6 }
                aux           { $argsForOp.Aux = 1 }
                type          { $argsForOp.C = 1 }
                dest          { $argsForOp.A = 2 }
                source        { $argsForOp.B = 2 }
                uninitialized { $argsForOp.B = 1 }
                wrong_kind    { $init = New-Ins -Op LOADB -B 1 }
            }
            $m.Instructions.Insert(0, $init)
            $m.Instructions.Insert(1, (New-Ins @argsForOp))
            $m.Functions[0].CodeLength = 3
            $bytes = [Era.M1.Bytecode.ErabWriter]::Serialize($m)
            $decoded = [Era.M1.Loader.ErabReader]::Deserialize($bytes)
            $diag = $null
            if ([Era.M1.Loader.ErabValidator]::TryValidate($decoded, [ref]$diag) -or
                $diag[0].Code -ne $cases[$case] -or $diag[0].InstructionIp -ne 1) {
                throw "Unexpected validation result for $op $case, expected $($cases[$case]) at IP 1, got $diag"
            }
            Write-V17Fixture (Join-Path $BadDir "v17_$($op.ToLowerInvariant())_$case.erab") $bytes
        }
    }
}

if ($V17Only -or $CheckV17) {
    if ($SynthAndBadOnly -or ($V17Only -and $CheckV17)) { throw 'Select a single corpus mode.' }
    if (-not $CheckV17) {
        New-Item -ItemType Directory -Path $GoodDir, $BadDir -Force | Out-Null
    }
    $tempRoot = Join-Path ([IO.Path]::GetTempPath()) ('era_v17_' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tempRoot | Out-Null
    try {
        Build-V17Corpus
        Write-Host 'Verified 4 compiled programs, 14 opcode rejections and the unsupported minor version.'
    } finally {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force
    }
    return
}

Write-Host "Building .erab corpus into: $OutDir"
if ($SynthAndBadOnly) {
    if (-not (Test-Path -LiteralPath $GoodDir)) {
        New-Item -ItemType Directory -Path $GoodDir -Force | Out-Null
    }
    Ensure-CleanDir -DirPath $BadDir
} else {
    Ensure-CleanDir -DirPath $GoodDir
    Ensure-CleanDir -DirPath $BadDir
}

$seenGoodHashes = @{}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('era_corpus_build_' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null

try {
    if (-not $SynthAndBadOnly) {
        $eracInfo = Resolve-EracCommand
        # 1. Collect all .era files in examples/, benchmarks/, stdlib/
        $compileJobs = New-Object System.Collections.Generic.List[hashtable]
        foreach ($subDir in @('examples', 'benchmarks', 'stdlib')) {
            $dirPath = Join-Path $RepoRoot $subDir
            if (-not (Test-Path -LiteralPath $dirPath)) { continue }
            $eraFiles = Get-ChildItem -LiteralPath $dirPath -Filter '*.era' -Recurse -File | Sort-Object FullName
            foreach ($f in $eraFiles) {
                $rel = $f.FullName.Substring($RepoRoot.Length + 1)
                $safeName = ($rel -replace '[\\/]', '__') -replace '\.era$', '.erab'
                $tmpOut = Join-Path $tempRoot $safeName
                $compileJobs.Add(@{
                    Label   = $safeName
                    SrcPath = $f.FullName
                    OutPath = $tmpOut
                    Kind    = $subDir
                })
            }
        }

        # 2. Extract ERA test programs from tests/m1/*.cs
        if (-not $SkipTestExtraction) {
            $testDir = Join-Path (Join-Path $RepoRoot 'tests') 'm1'
            if (Test-Path -LiteralPath $testDir) {
                $seenSrcHashes = @{}
                $csFiles = Get-ChildItem -LiteralPath $testDir -Filter '*.cs' -File | Sort-Object Name
                $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
                $testIdx = 0
                foreach ($cs in $csFiles) {
                    $csText = [System.IO.File]::ReadAllText($cs.FullName, [System.Text.Encoding]::UTF8)
                    $extracted = Extract-CSharpStringExpressions -CsText $csText
                    $baseName = [System.IO.Path]::GetFileNameWithoutExtension($cs.Name)
                    $localIdx = 0
                    foreach ($item in $extracted) {
                        $srcBytes = $utf8NoBom.GetBytes($item.Text)
                        $srcHash = Get-BytesSha256Hex -Bytes $srcBytes
                        if ($seenSrcHashes.ContainsKey($srcHash)) { continue }
                        $seenSrcHashes[$srcHash] = $true
                        $localIdx++
                        $testIdx++
                        $tmpEra = Join-Path $tempRoot ("test_${baseName}_${localIdx}.era")
                        $tmpOut = Join-Path $tempRoot ("tests_m1__${baseName}_${localIdx}.erab")
                        [System.IO.File]::WriteAllBytes($tmpEra, $srcBytes)
                        $compileJobs.Add(@{
                            Label   = "tests_m1__${baseName}_${localIdx}.erab"
                            SrcPath = $tmpEra
                            OutPath = $tmpOut
                            Kind    = 'tests/m1'
                        })
                    }
                }
                Write-Host "Extracted $testIdx unique candidate test programs from tests/m1/*.cs"
            }
        }

        Write-Host "Compiling $($compileJobs.Count) .era sources with erac (MaxJobs=$MaxJobs)..."
        $batchResults = Invoke-EracBatch -EracInfo $eracInfo -Jobs $compileJobs -Concurrency $MaxJobs

        $compiledOk = 0
        $compiledSkipped = 0
        $deduped = 0
        foreach ($res in ($batchResults | Sort-Object { $_.Label })) {
            if ($res.ExitCode -eq 0 -and (Test-Path -LiteralPath $res.OutPath)) {
                $bytes = [System.IO.File]::ReadAllBytes($res.OutPath)
                if ($bytes.Length -gt 0 -and (Test-CsAccepts -Bytes $bytes)) {
                    $bytes = ConvertTo-NeutralPaths -Bytes $bytes -TempRoot $tempRoot
                    if (-not (Test-CsAccepts -Bytes $bytes)) {
                        throw "File no longer validates after rewriting its source paths: $($res.Label)"
                    }
                    $h = Get-BytesSha256Hex -Bytes $bytes
                    if ($seenGoodHashes.ContainsKey($h)) {
                        $deduped++
                    } else {
                        $seenGoodHashes[$h] = $res.Label
                        [System.IO.File]::WriteAllBytes((Join-Path $GoodDir $res.Label), $bytes)
                        $compiledOk++
                    }
                } else {
                    Write-Warning "Compiled file failed C# validation (skipping): $($res.Label)"
                    $compiledSkipped++
                }
            } else {
                if (-not $res.Label.StartsWith('tests_m1__')) {
                    Write-Host "  SKIP ($($res.Label)): exit=$($res.ExitCode)"
                }
                $compiledSkipped++
            }
        }

        Write-Host "Compiled good .erab files kept: $compiledOk (deduped: $deduped, skipped: $compiledSkipped)"
    } else {
        Write-Host "SynthAndBadOnly mode: keeping existing compiled files in $GoodDir"
        foreach ($existing in @(Get-ChildItem -LiteralPath $GoodDir -Filter '*.erab' -File | Where-Object { -not $_.Name.StartsWith('synth_') })) {
            $seenGoodHashes[(Get-BytesSha256Hex -Bytes ([System.IO.File]::ReadAllBytes($existing.FullName)))] = $existing.Name
        }
    }

    # 3. Synthetic good edge-case files across v1.0..v1.6
    $synthGood = Build-SyntheticGoodCorpus -SeenHashes $seenGoodHashes
    Write-Host "Synthetic good .erab files added: $synthGood"

    # 4. Hand-made bad .erab files for every C# reader & validator rule
    $badCount = Build-BadCorpus
    Build-V17Corpus
    Write-Host "Bad .erab files generated and verified rejected by C#: $($badCount + 15)"
} finally {
    Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
}

# Summary & size check
$goodFiles = @(Get-ChildItem -LiteralPath $GoodDir -Filter '*.erab' -File)
$badFiles = @(Get-ChildItem -LiteralPath $BadDir -Filter '*.erab' -File)
$totalBytes = 0L
foreach ($f in $goodFiles) { $totalBytes += $f.Length }
foreach ($f in $badFiles) { $totalBytes += $f.Length }
$totalMB = [Math]::Round($totalBytes / 1048576.0, 3)

Write-Host ""
Write-Host "=== Corpus Summary ==="
Write-Host "Good files: $($goodFiles.Count)"
Write-Host "Bad files:  $($badFiles.Count)"
Write-Host "Total size: $totalBytes bytes ($totalMB MiB)"

if ($goodFiles.Count -eq 0) {
    throw "No good corpus files were generated."
}

# The corpus is committed, so it must not contain paths from the machine that built it.
foreach ($f in @($goodFiles) + @($badFiles)) {
    if ($f.Length -eq 0) { continue }
    $text = [System.Text.Encoding]::UTF8.GetString([System.IO.File]::ReadAllBytes($f.FullName))
    foreach ($local in @($RepoRoot, $tempRoot, $HOME)) {
        if ($text.IndexOf($local, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "$($f.Name) contains a path from this machine: $local"
        }
    }
}
if ($totalBytes -ge (5 * 1024 * 1024)) {
    Write-Warning "Corpus size ($totalMB MiB) exceeds 5 MiB target!"
}
