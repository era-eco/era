# `.erab` Canonical Text Dump Format

This document defines the exact plain-text dump format printed by `era-c dump <file.erab>` (C) and `runtime/c/tools/dump_cs.ps1` (C#). Both tools MUST produce byte-for-byte identical output for every valid `.erab` file (versions 1.0 through 1.7), and MUST reject every invalid `.erab` file with exit code `1`.

## 1. General Rules

1. **Validation before dumping.** Both `era-c dump` and `dump_cs.ps1` MUST run both reading (`ErabReader`) and full validation (`ErabValidator`) before printing anything to `stdout`.
   - If the file is valid: write the dump to `stdout`, nothing to `stderr`, and exit with status `0`.
   - If the file is invalid (or cannot be read): write nothing to `stdout`, write a single diagnostic line terminated by `\n` to `stderr`, and exit with status `1`.
   - For `era-c validate <file.erab>`: exit `0` with no output if accepted; exit `1` with a single error line on `stderr` if rejected.
2. **Encoding and line endings.**
   - Output is **UTF-8 with no BOM**.
   - Every line ends with a single LF (`\n`, `0x0A`), including the final line. Never emit CR (`\r`).
3. **One line per field.** Every line has the form `key=value` with no surrounding whitespace.
4. **Order.** Fields appear in the exact order that `loader/ErabReader.cs` reads them from the `.erab` binary stream.
5. **Numbers.** All numeric fields are printed in base-10 decimal with no leading zeros (except `0` itself), no `+` sign, and no thousands separators:
   - Unsigned integers (`uint8`, `uint16`, `uint32`, `uint64`): base-10 decimal (`0` .. max).
   - Signed integers (`int32`, `int64`): base-10 decimal with leading `-` if negative (`-2147483648` .. `2147483647` / `-9223372036854775808` .. `9223372036854775807`).
   - IEEE 754 floating-point constants (`ConstTag.Number` binary64 and `ConstTag.Float32` binary32): printed as their exact little-endian IEEE 754 bit pattern interpreted as an **unsigned decimal integer** (`uint64` for `double`, `uint32` for `float`). This guarantees exact bit-level identity across C11/glibc, .NET Framework 4.x, and .NET 10, including `-0.0`, subnormals, infinities, and NaN payloads:
     - C# `double`: `unchecked((ulong)BitConverter.DoubleToInt64Bits(value))`
     - C# `float`: `byte[] b = BitConverter.GetBytes(value); if (!BitConverter.IsLittleEndian) Array.Reverse(b); uint bits = (uint)b[0] | ((uint)b[1] << 8) | ((uint)b[2] << 16) | ((uint)b[3] << 24);`
     - C `double`: `uint64_t bits; memcpy(&bits, &value, sizeof(bits));` (printed with `PRIu64`)
     - C `float`: `uint32_t bits; memcpy(&bits, &value, sizeof(bits));` (printed with `PRIu32`)
6. **JSON string escaping.** Strings are enclosed in ASCII double quotes (`"`). Encode the string as valid UTF-8 bytes, then process each byte `b`:
   - `0x22` (`"`) → `\"`
   - `0x5C` (`\`) → `\\`
   - `0x08` (BS) → `\b`
   - `0x0C` (FF) → `\f`
   - `0x0A` (LF) → `\n`
   - `0x0D` (CR) → `\r`
   - `0x09` (TAB) → `\t`
   - Any other byte `< 0x20` → `\u00xx` using **lowercase** hexadecimal digits (e.g., `0x00` → `\u0000`, `0x1F` → `\u001f`)
   - All other bytes (`0x20`..`0xFF` except `0x22` and `0x5C`, including `/` `0x2F`, `0x7F`, and all multi-byte UTF-8 sequences `0x80`..`0xFF`) → emitted verbatim as raw UTF-8 bytes.

   Because UTF-8 never uses bytes `< 0x80` inside multi-byte sequences, this byte-level transform is identical in C and C# (`new UTF8Encoding(false, true).GetBytes(s)`) and always produces a valid RFC 8259 JSON string.

---

## 2. Exact Field Layout (in Read Order)

All indices (`i`, `p`, `t`, `k`, `s`, `h`, `e`) are `0`-based unsigned decimals.

### 2.1 Header (all versions v1.0–v1.7)

```text
header.magic="ERAB"
header.major_version=<uint16>
header.minor_version=<uint16>
header.flags=<uint32>
header.entry_func_index=<int32>
header.symbol_count=<uint32>
header.constant_count=<uint32>
header.function_count=<uint32>
header.instruction_count=<uint32>
```

### 2.2 Symbol Table (all versions, `i = 0 .. header.symbol_count - 1`)

```text
symbol.<i>.byte_length=<uint32>
symbol.<i>.value=<json-string>
```

`byte_length` is the exact UTF-8 byte length of the symbol (`Encoding.UTF8.GetByteCount(sym)` in C#).

### 2.3 Constant Pool (all versions, `i = 0 .. header.constant_count - 1`)

```text
constant.<i>.tag=<uint8>
```

Followed immediately by one value line determined by `tag`:

- If `tag == 1` (`ConstTag.Number`):
  ```text
  constant.<i>.number_bits=<uint64>
  ```
- If `tag == 2` (`ConstTag.Utf8String`):
  ```text
  constant.<i>.string_sym_idx=<uint32>
  ```
- If `tag == 3` (`ConstTag.Int64`, v1.3+):
  ```text
  constant.<i>.int64=<int64>
  ```
- If `tag == 4` (`ConstTag.Float32`, v1.3+):
  ```text
  constant.<i>.float32_bits=<uint32>
  ```

### 2.4 Function Table (all versions, `i = 0 .. header.function_count - 1`)

```text
function.<i>.name_sym_idx=<uint32>
function.<i>.arity=<uint16>
function.<i>.return_kind=<uint8>
function.<i>.reserved=<uint8>
function.<i>.register_count=<uint16>
function.<i>.reserved2=<uint16>
function.<i>.code_offset=<uint32>
function.<i>.code_length=<uint32>
function.<i>.reserved3=<uint32>
```

### 2.5 Instruction Stream (all versions, `i = 0 .. header.instruction_count - 1`)

```text
instruction.<i>.op=<uint8>
instruction.<i>.aux=<uint8>
instruction.<i>.a=<uint16>
instruction.<i>.b=<uint16>
instruction.<i>.c=<uint16>
```

#### v1.7 type instructions

Version 1.7 retains the v1.6 sections, source files and line tables. Both new
instructions use the existing eight-byte layout. The dump prints decimal
operands in the order above. Neither instruction adds a dump field.

| `op` | Instruction | Result in register A |
| ---: | --- | --- |
| 89 (0x59) | `ISTYPE` | Boolean. True only for an instance whose concrete type ID equals C. Null and non-instance objects give false. |
| 90 (0x5A) | `CASTTYPE` | Object reference. Copy a matching instance, preserve null or raise a runtime error on any other value. |

Both require zero Aux, an in-range destination A, an initialized ObjectRef
register B and a valid type-table index C. The compiler can combine concrete
checks for an interface. A valid checked cast can still fail at execution.
The reader and dumper must accept that module.

The [source fixtures](fixtures/v17/) cover matching and mismatching types,
interface dispatch, field reads, null and a failed cast with a source line
and call stack. The negative corpus checks each opcode against these rules.

| Mutation | First diagnostic at function 0, instruction 1 |
| --- | --- |
| v1.6 header | `ERAB_UNKNOWN_OPCODE` |
| Nonzero Aux | `ERAB_NONZERO_UNUSED_OPERAND` |
| Missing type index | `ERAB_BAD_TYPE` |
| Invalid A or B | `ERAB_REG_OUT_OF_BOUNDS` |
| Uninitialized B or Boolean B | `ERAB_UNINITIALIZED_REG` |

The historical `bad_005` is a truncated v1.7 file. `bad_119` changes only the
minor version of a complete module to 1.8 and must fail at the version check.

From the repository root, build the Release compiler and the native C CLI.
Use `-CheckV17` for a read-only comparison and `-V17Only` to regenerate just
these fixtures. Run the VM comparison from the root so both VMs can open
the repository-relative source paths.

```powershell
dotnet build Era.sln -c Release
cmake -S runtime/c -B build/c-release -DCMAKE_BUILD_TYPE=Release
cmake --build build/c-release
pwsh -NoProfile -File runtime/c/tools/build_corpus.ps1 -CheckV17
pwsh -NoProfile -File runtime/c/tools/differential.ps1 -EraC ./build/c-release/era-c
pwsh -NoProfile -File runtime/c/tools/differential_vm.ps1 -EraCPath ./build/c-release/era-c
```

### 2.6 v1.1+ Parameter Kinds and Type Descriptors (ONLY when `minor_version >= 1`)

First, for each function `i = 0 .. header.function_count - 1`, for each parameter `p = 0 .. function[i].arity - 1` (0 lines if `arity == 0`):

```text
function.<i>.param_kind.<p>=<uint8>
```

Next, the type descriptor table:

```text
type_count=<uint32>
```

For each type `t = 0 .. type_count - 1`:

```text
type.<t>.name_sym_idx=<uint32>
type.<t>.field_count=<uint16>
```

Followed by, for each field `k = 0 .. field_count - 1`:

```text
type.<t>.field.<k>.name_sym_idx=<uint32>
type.<t>.field.<k>.kind=<uint8>
```

### 2.7 v1.2+ Signature Table (ONLY when `minor_version >= 2`)

```text
signature_count=<uint32>
```

For each signature `s = 0 .. signature_count - 1`:

```text
signature.<s>.return_kind=<uint8>
signature.<s>.param_count=<uint8>
```

Followed by, for each parameter `p = 0 .. param_count - 1`:

```text
signature.<s>.param_kind.<p>=<uint8>
```

### 2.8 v1.4+ Exception Handler Table (ONLY when `minor_version >= 4`)

Note: v1.3 and v1.5 add no new trailing sections to the binary format.

```text
exception_handler_count=<uint32>
```

For each handler `h = 0 .. exception_handler_count - 1`:

```text
exception_handler.<h>.func_index=<uint32>
exception_handler.<h>.try_start_offset=<uint32>
exception_handler.<h>.try_end_offset=<uint32>
exception_handler.<h>.handler_offset=<uint32>
exception_handler.<h>.catch_type_id=<int32>
exception_handler.<h>.catch_reg=<uint16>
```

### 2.9 v1.6+ Source Files and Line Tables (ONLY when `minor_version >= 6`)

```text
source_file_count=<uint32>
```

For each source file `s = 0 .. source_file_count - 1`:

```text
source_file.<s>.path_sym_idx=<uint32>
source_file.<s>.line_count=<uint32>
```

Then the per-function line tables:

```text
line_table_count=<uint32>
```

For each line table `t = 0 .. line_table_count - 1`:

```text
line_table.<t>.func_index=<uint32>
line_table.<t>.entry_count=<uint32>
```

Followed by, for each entry `e = 0 .. entry_count - 1`:

```text
line_table.<t>.entry.<e>.ip_offset=<uint32>
line_table.<t>.entry.<e>.source_index=<uint32>
line_table.<t>.entry.<e>.line=<uint32>
```

---

## 3. Minimal Example (v1.0)

A v1.0 module with one entry function `"main"` returning `Void` and executing `HALT`:

```text
header.magic="ERAB"
header.major_version=1
header.minor_version=0
header.flags=0
header.entry_func_index=0
header.symbol_count=1
header.constant_count=0
header.function_count=1
header.instruction_count=1
symbol.0.byte_length=4
symbol.0.value="main"
function.0.name_sym_idx=0
function.0.arity=0
function.0.return_kind=0
function.0.reserved=0
function.0.register_count=0
function.0.reserved2=0
function.0.code_offset=0
function.0.code_length=1
function.0.reserved3=0
instruction.0.op=11
instruction.0.aux=0
instruction.0.a=0
instruction.0.b=0
instruction.0.c=0
```
