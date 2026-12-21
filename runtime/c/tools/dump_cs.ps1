param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$Path,

    [string]$OutFile = '',

    [switch]$QuietErrors
)

$ErrorActionPreference = 'Stop'

$ScriptDir = $PSScriptRoot
$RepoRoot = (Resolve-Path (Join-Path (Join-Path (Join-Path $ScriptDir '..') '..') '..')).Path

# Load existing C# bytecode/ and loader/ sources with Add-Type (same approach as era.cmd).
# Only compiles once per PowerShell session.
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

$Inv = [System.Globalization.CultureInfo]::InvariantCulture
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false, $true)

function Append-JsonString {
    param(
        [System.Text.StringBuilder]$Sb,
        [string]$Value
    )
    [void]$Sb.Append('"')
    $len = $Value.Length
    for ($i = 0; $i -lt $len; $i++) {
        $ch = $Value[$i]
        $code = [int]$ch
        if ($code -lt 0x20) {
            switch ($code) {
                0x08 { [void]$Sb.Append('\b') }
                0x0C { [void]$Sb.Append('\f') }
                0x0A { [void]$Sb.Append('\n') }
                0x0D { [void]$Sb.Append('\r') }
                0x09 { [void]$Sb.Append('\t') }
                default {
                    [void]$Sb.Append('\u00')
                    [void]$Sb.Append($code.ToString('x2', $Inv))
                }
            }
        } elseif ($code -eq 0x22) {
            [void]$Sb.Append('\"')
        } elseif ($code -eq 0x5C) {
            [void]$Sb.Append('\\')
        } else {
            [void]$Sb.Append($ch)
        }
    }
    [void]$Sb.Append('"')
}

function Format-DoubleBitsU64 {
    param([double]$Value)
    $i64 = [System.BitConverter]::DoubleToInt64Bits($Value)
    $bytes = [System.BitConverter]::GetBytes($i64)
    $u64 = [System.BitConverter]::ToUInt64($bytes, 0)
    return $u64.ToString($Inv)
}

function Format-FloatBitsU32 {
    param([float]$Value)
    $bytes = [System.BitConverter]::GetBytes($Value)
    $u32 = [System.BitConverter]::ToUInt32($bytes, 0)
    return $u32.ToString($Inv)
}

# 1. Read and validate completely before writing anything to stdout.
$mod = $null
try {
    $mod = [Era.M1.Loader.ErabReader]::Read($Path)
    [Era.M1.Loader.ErabValidator]::Validate($mod)
} catch {
    $ex = $_.Exception
    while ($null -ne $ex -and $null -ne $ex.InnerException) {
        $ex = $ex.InnerException
    }
    $errMsg = if ($null -ne $ex) { $ex.Message } else { $_.ToString() }
    if ([string]::IsNullOrEmpty($errMsg)) {
        $errMsg = $_.ToString()
    }
    $errMsg = ($errMsg -replace '[\r\n]+', ' ').Trim()
    if (-not $QuietErrors) {
        [Console]::Error.Write($errMsg + "`n")
        [Console]::Error.Flush()
    }
    exit 1
}

# 2. Format canonical dump per runtime/c/DUMP_FORMAT.md (exact read order, decimal, LF only).
$sb = New-Object System.Text.StringBuilder(4096)
$nl = "`n"

# 2.1 Header
[void]$sb.Append('header.magic="ERAB"').Append($nl)
[void]$sb.Append('header.major_version=').Append($mod.MajorVersion.ToString($Inv)).Append($nl)
[void]$sb.Append('header.minor_version=').Append($mod.MinorVersion.ToString($Inv)).Append($nl)
[void]$sb.Append('header.flags=').Append($mod.Flags.ToString($Inv)).Append($nl)
[void]$sb.Append('header.entry_func_index=').Append($mod.EntryFuncIndex.ToString($Inv)).Append($nl)
[void]$sb.Append('header.symbol_count=').Append($mod.Symbols.Count.ToString($Inv)).Append($nl)
[void]$sb.Append('header.constant_count=').Append($mod.Constants.Count.ToString($Inv)).Append($nl)
[void]$sb.Append('header.function_count=').Append($mod.Functions.Count.ToString($Inv)).Append($nl)
[void]$sb.Append('header.instruction_count=').Append($mod.Instructions.Count.ToString($Inv)).Append($nl)

# 2.2 Symbol Table
for ($i = 0; $i -lt $mod.Symbols.Count; $i++) {
    $sym = $mod.Symbols[$i]
    $idxStr = $i.ToString($Inv)
    $byteLen = $Utf8NoBom.GetByteCount($sym)
    [void]$sb.Append('symbol.').Append($idxStr).Append('.byte_length=').Append($byteLen.ToString($Inv)).Append($nl)
    [void]$sb.Append('symbol.').Append($idxStr).Append('.value=')
    Append-JsonString -Sb $sb -Value $sym
    [void]$sb.Append($nl)
}

# 2.3 Constant Pool
for ($i = 0; $i -lt $mod.Constants.Count; $i++) {
    $c = $mod.Constants[$i]
    $idxStr = $i.ToString($Inv)
    $tagNum = [byte]$c.Tag
    [void]$sb.Append('constant.').Append($idxStr).Append('.tag=').Append($tagNum.ToString($Inv)).Append($nl)
    if ($tagNum -eq 1) {
        [void]$sb.Append('constant.').Append($idxStr).Append('.number_bits=').Append((Format-DoubleBitsU64 -Value $c.NumberValue)).Append($nl)
    } elseif ($tagNum -eq 2) {
        [void]$sb.Append('constant.').Append($idxStr).Append('.string_sym_idx=').Append($c.StringSymIdx.ToString($Inv)).Append($nl)
    } elseif ($tagNum -eq 3) {
        [void]$sb.Append('constant.').Append($idxStr).Append('.int64=').Append($c.Int64Value.ToString($Inv)).Append($nl)
    } elseif ($tagNum -eq 4) {
        [void]$sb.Append('constant.').Append($idxStr).Append('.float32_bits=').Append((Format-FloatBitsU32 -Value $c.Float32Value)).Append($nl)
    } else {
        [Console]::Error.Write("Unexpected constant tag $tagNum`n")
        [Console]::Error.Flush()
        exit 1
    }
}

# 2.4 Function Table
for ($i = 0; $i -lt $mod.Functions.Count; $i++) {
    $fn = $mod.Functions[$i]
    $idxStr = $i.ToString($Inv)
    [void]$sb.Append('function.').Append($idxStr).Append('.name_sym_idx=').Append($fn.NameSymIdx.ToString($Inv)).Append($nl)
    [void]$sb.Append('function.').Append($idxStr).Append('.arity=').Append($fn.Arity.ToString($Inv)).Append($nl)
    [void]$sb.Append('function.').Append($idxStr).Append('.return_kind=').Append(([byte]$fn.ReturnKind).ToString($Inv)).Append($nl)
    [void]$sb.Append('function.').Append($idxStr).Append('.reserved=').Append($fn.Reserved.ToString($Inv)).Append($nl)
    [void]$sb.Append('function.').Append($idxStr).Append('.register_count=').Append($fn.RegisterCount.ToString($Inv)).Append($nl)
    [void]$sb.Append('function.').Append($idxStr).Append('.reserved2=').Append($fn.Reserved2.ToString($Inv)).Append($nl)
    [void]$sb.Append('function.').Append($idxStr).Append('.code_offset=').Append($fn.CodeOffset.ToString($Inv)).Append($nl)
    [void]$sb.Append('function.').Append($idxStr).Append('.code_length=').Append($fn.CodeLength.ToString($Inv)).Append($nl)
    [void]$sb.Append('function.').Append($idxStr).Append('.reserved3=').Append($fn.Reserved3.ToString($Inv)).Append($nl)
}

# 2.5 Instruction Stream
for ($i = 0; $i -lt $mod.Instructions.Count; $i++) {
    $ins = $mod.Instructions[$i]
    $idxStr = $i.ToString($Inv)
    [void]$sb.Append('instruction.').Append($idxStr).Append('.op=').Append(([byte]$ins.Op).ToString($Inv)).Append($nl)
    [void]$sb.Append('instruction.').Append($idxStr).Append('.aux=').Append($ins.Aux.ToString($Inv)).Append($nl)
    [void]$sb.Append('instruction.').Append($idxStr).Append('.a=').Append($ins.A.ToString($Inv)).Append($nl)
    [void]$sb.Append('instruction.').Append($idxStr).Append('.b=').Append($ins.B.ToString($Inv)).Append($nl)
    [void]$sb.Append('instruction.').Append($idxStr).Append('.c=').Append($ins.C.ToString($Inv)).Append($nl)
}

# 2.6 v1.1+ Parameter Kinds and Type Descriptors
if ($mod.MinorVersion -ge 1) {
    for ($i = 0; $i -lt $mod.Functions.Count; $i++) {
        $fn = $mod.Functions[$i]
        $idxStr = $i.ToString($Inv)
        for ($p = 0; $p -lt $fn.Arity; $p++) {
            $pk = [byte]$fn.ParamKinds[$p]
            [void]$sb.Append('function.').Append($idxStr).Append('.param_kind.').Append($p.ToString($Inv)).Append('=').Append($pk.ToString($Inv)).Append($nl)
        }
    }

    [void]$sb.Append('type_count=').Append($mod.Types.Count.ToString($Inv)).Append($nl)
    for ($t = 0; $t -lt $mod.Types.Count; $t++) {
        $td = $mod.Types[$t]
        $tStr = $t.ToString($Inv)
        [void]$sb.Append('type.').Append($tStr).Append('.name_sym_idx=').Append($td.NameSymIdx.ToString($Inv)).Append($nl)
        [void]$sb.Append('type.').Append($tStr).Append('.field_count=').Append($td.Fields.Count.ToString($Inv)).Append($nl)
        for ($k = 0; $k -lt $td.Fields.Count; $k++) {
            $fd = $td.Fields[$k]
            $kStr = $k.ToString($Inv)
            [void]$sb.Append('type.').Append($tStr).Append('.field.').Append($kStr).Append('.name_sym_idx=').Append($fd.NameSymIdx.ToString($Inv)).Append($nl)
            [void]$sb.Append('type.').Append($tStr).Append('.field.').Append($kStr).Append('.kind=').Append(([byte]$fd.Kind).ToString($Inv)).Append($nl)
        }
    }
}

# 2.7 v1.2+ Signature Table
if ($mod.MinorVersion -ge 2) {
    [void]$sb.Append('signature_count=').Append($mod.Signatures.Count.ToString($Inv)).Append($nl)
    for ($s = 0; $s -lt $mod.Signatures.Count; $s++) {
        $sig = $mod.Signatures[$s]
        $sStr = $s.ToString($Inv)
        [void]$sb.Append('signature.').Append($sStr).Append('.return_kind=').Append(([byte]$sig.ReturnKind).ToString($Inv)).Append($nl)
        [void]$sb.Append('signature.').Append($sStr).Append('.param_count=').Append($sig.ParamKinds.Length.ToString($Inv)).Append($nl)
        for ($p = 0; $p -lt $sig.ParamKinds.Length; $p++) {
            $pk = [byte]$sig.ParamKinds[$p]
            [void]$sb.Append('signature.').Append($sStr).Append('.param_kind.').Append($p.ToString($Inv)).Append('=').Append($pk.ToString($Inv)).Append($nl)
        }
    }
}

# 2.8 v1.4+ Exception Handler Table
if ($mod.MinorVersion -ge 4) {
    [void]$sb.Append('exception_handler_count=').Append($mod.ExceptionHandlers.Count.ToString($Inv)).Append($nl)
    for ($h = 0; $h -lt $mod.ExceptionHandlers.Count; $h++) {
        $eh = $mod.ExceptionHandlers[$h]
        $hStr = $h.ToString($Inv)
        [void]$sb.Append('exception_handler.').Append($hStr).Append('.func_index=').Append($eh.FuncIndex.ToString($Inv)).Append($nl)
        [void]$sb.Append('exception_handler.').Append($hStr).Append('.try_start_offset=').Append($eh.TryStartOffset.ToString($Inv)).Append($nl)
        [void]$sb.Append('exception_handler.').Append($hStr).Append('.try_end_offset=').Append($eh.TryEndOffset.ToString($Inv)).Append($nl)
        [void]$sb.Append('exception_handler.').Append($hStr).Append('.handler_offset=').Append($eh.HandlerOffset.ToString($Inv)).Append($nl)
        [void]$sb.Append('exception_handler.').Append($hStr).Append('.catch_type_id=').Append($eh.CatchTypeId.ToString($Inv)).Append($nl)
        [void]$sb.Append('exception_handler.').Append($hStr).Append('.catch_reg=').Append($eh.CatchReg.ToString($Inv)).Append($nl)
    }
}

# 2.9 v1.6+ Source Files and Line Tables
if ($mod.MinorVersion -ge 6) {
    [void]$sb.Append('source_file_count=').Append($mod.SourceFiles.Count.ToString($Inv)).Append($nl)
    for ($s = 0; $s -lt $mod.SourceFiles.Count; $s++) {
        $sf = $mod.SourceFiles[$s]
        $sStr = $s.ToString($Inv)
        [void]$sb.Append('source_file.').Append($sStr).Append('.path_sym_idx=').Append($sf.PathSymIdx.ToString($Inv)).Append($nl)
        [void]$sb.Append('source_file.').Append($sStr).Append('.line_count=').Append($sf.LineCount.ToString($Inv)).Append($nl)
    }

    [void]$sb.Append('line_table_count=').Append($mod.LineTables.Count.ToString($Inv)).Append($nl)
    for ($t = 0; $t -lt $mod.LineTables.Count; $t++) {
        $lt = $mod.LineTables[$t]
        $tStr = $t.ToString($Inv)
        [void]$sb.Append('line_table.').Append($tStr).Append('.func_index=').Append($lt.FuncIndex.ToString($Inv)).Append($nl)
        [void]$sb.Append('line_table.').Append($tStr).Append('.entry_count=').Append($lt.Entries.Count.ToString($Inv)).Append($nl)
        for ($e = 0; $e -lt $lt.Entries.Count; $e++) {
            $ent = $lt.Entries[$e]
            $eStr = $e.ToString($Inv)
            [void]$sb.Append('line_table.').Append($tStr).Append('.entry.').Append($eStr).Append('.ip_offset=').Append($ent.IpOffset.ToString($Inv)).Append($nl)
            [void]$sb.Append('line_table.').Append($tStr).Append('.entry.').Append($eStr).Append('.source_index=').Append($ent.SourceIndex.ToString($Inv)).Append($nl)
            [void]$sb.Append('line_table.').Append($tStr).Append('.entry.').Append($eStr).Append('.line=').Append($ent.Line.ToString($Inv)).Append($nl)
        }
    }
}

$outBytes = $Utf8NoBom.GetBytes($sb.ToString())
if (-not [string]::IsNullOrWhiteSpace($OutFile)) {
    [System.IO.File]::WriteAllBytes($OutFile, $outBytes)
} else {
    $stdout = [Console]::OpenStandardOutput()
    $stdout.Write($outBytes, 0, $outBytes.Length)
    $stdout.Flush()
}

exit 0
