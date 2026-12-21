# ERA Architecture: Inch-by-Inch from `.era` Source to `stdout` (`v0.2.0`)

This document traces the complete execution lifecycle of an ERA program from the moment you run `era run hello.era` (or `erac hello.era` + `era hello.erab`) until characters appear on `stdout` and the process exits. Every stage, class name, opcode, binary offset, and line citation below comes directly from the Wave 1 `v0.2.0` / `.erab v1.3` C# 5 implementation in this repository.

---

## End-to-End Pipeline Overview

```mermaid
flowchart LR
    Src["hello.era + stdlib/*.era"] --> S1["Stage 1: CLI Entry (EraMain / EracMain)"]
    S1 --> S2["Stage 2: ModuleLoader (use tree + cycle check)"]
    S2 --> S3["Stage 3: Lexer (Token stream + SourceSpan)"]
    S3 --> S4["Stage 4: Parser (Pre-scan + ProgramNode AST)"]
    S4 --> S5["Stage 5: SemanticAnalyzer (ResolvedProgram)"]
    S5 --> S6["Stage 6: Optimizer + BytecodeEmitter (.erab v1.0-v1.3)"]
    S6 --> S7["Stage 7: ErabWriter -> ErabReader -> ErabValidator (CFG)"]
    S7 --> S8["Stage 8: VirtualMachine + Syscalls (0..63) + GcHeap -> stdout"]
```

```text
+-----------------------------------------------------------------------------------+
|                                  COMPILE PHASE (erac)                             |
|  .era text -> ModuleLoader -> Lexer -> Parser -> SemanticAnalyzer                 |
|            -> BytecodeOptimizer (AST) -> RegisterAllocator + BytecodeEmitter      |
|            -> BytecodeOptimizer (Peephole) -> ErabValidator -> ErabWriter (.erab) |
+-----------------------------------------------------------------------------------+
                                         |
                                 [.erab binary bytes]
                                         |
                                         v
+-----------------------------------------------------------------------------------+
|                                  EXECUTE PHASE (era)                              |
|  .erab bytes -> ErabReader (bounds + strict UTF-8) -> ErabValidator (CFG pass)    |
|              -> VirtualMachine.ExecuteCore() [CallFrame[] + EraValue[] + GcHeap]  |
|              -> NativeSyscalls (0..63) / BuiltinPrint -> TextWriter stdout        |
+-----------------------------------------------------------------------------------+
```

> **Architectural isolation:** `vm/EraMain.cs` intentionally does **not** hold a C# assembly reference to `compiler/m1/` so `vm/` can compile independently (used by `Era.Vm.csproj` and UDE tests). When running `era run foo.era` or `era build foo.era`, `EraMain` invokes `erac` as an isolated subprocess.

---

## Stage 1: CLI Launcher & Process Entry (`EraMain` / `EracMain`)

**Source files:** [era.cmd](../era.cmd), [erac.cmd](../erac.cmd), [compiler/m1/era.ps1](../compiler/m1/era.ps1), [compiler/m1/erac.ps1](../compiler/m1/erac.ps1), [vm/EraMain.cs](../vm/EraMain.cs), [compiler/m1/cli/EracMain.cs](../compiler/m1/cli/EracMain.cs)

### 1.1 Wrapper Launch & WDAC Fallback

- **Direct binaries:** On `.NET 10` (`dotnet Era.Vm.dll` / `Era.Compiler.dll`) or Windows `.NET Framework 4.0` (`build/m1/era.exe` / `erac.exe`), the OS/runtime jumps directly to `EraMain.Main` or `EracMain.Main`.
- **PowerShell `Add-Type` wrappers (`era.cmd`, `erac.cmd`):** On Windows hosts where Windows Defender Application Control (WDAC) blocks unsigned `.exe`/`.dll` launches (`0x800711C7`), `era.cmd` invokes `compiler/m1/era.ps1`, which loads all `.cs` files under `bytecode/`, `loader/`, `gc/`, and `vm/` via `Add-Type -Path $SourceFiles` and calls `[Era.M1.Vm.EraMain]::Main($cliArgs)`. Similarly, `erac.cmd` sets `ERA_STDLIB_DIR` if unset and runs `compiler/m1/erac.ps1` across `compiler/m1/{lexer,parser,sema,codegen,cli}`.

### 1.2 Command Routing in `EraMain` (`vm/EraMain.cs:35-301`)

1. `EraMain.Main(string[] args)` handles `--version`/`-v`, `--help`/`-h`, `build`, `run`, or legacy positional `era [flags] <file>`.
2. `HandleRun` (`vm/EraMain.cs:158-301`) parses `--profile` and `--max-steps <N>` (default `VirtualMachine.DefaultMaxExecutionSteps = 10_000_000`), then calls `TryResolveInputPath` (`vm/EraMain.cs:303-359`):
   - `.erab` extension or file starting with magic bytes `ERAB` (`HasErabMagic`) goes directly to `ExecuteBytecodeFile`.
   - `.era` source file generates a unique temp path `%TEMP%/era_run_<guid>.erab`, runs `InvokeCompiler([resolvedPath, "-o", tempErab])`, executes the temp bytecode, and deletes it in a `finally` block.
3. **Subprocess compiler discovery (`DiscoverCompilerCandidates`, `vm/EraMain.cs:584-656`):** Probes in priority order:
   1. `ERA_COMPILER` env var (`.dll`, `.cmd`/`.bat`, or native executable)
   2. `ERA_M1_BIN_DIR` env var
   3. Assembly directory and `AppDomain.CurrentDomain.BaseDirectory` (plus `../erac.cmd` or `../erac`)
   4. Repo root `compiler/m1/bin/{Release,Debug}/net10.0`, `build/m1/`, and Windows `erac.cmd` (auto-retrying on WDAC `0x800711C7` / `FileLoadException` via `IsWdacBlocked` at `vm/EraMain.cs:453-483`)
   5. `PATH` lookup.

### 1.3 Compiler Entry (`EracMain.Main`, `compiler/m1/cli/EracMain.cs:18-212`)

1. Validates flags (`-o <out.erab>`, `-v`/`--version`, `-h`/`--help`; unknown options or missing files exit `2`).
2. Reads UTF-8 source text and runs the 4-call compile chain (`EracMain.cs:170-176`):
   - `ModuleLoader.LoadSource(source, inputPath)`
   - `SemanticAnalyzer.Analyze(ast)`
   - `BytecodeEmitter.Emit(resolved)`
   - `ErabWriter.Serialize(module)` -> `File.WriteAllBytes(outputPath, bytes)`
3. Catches `LexerException` (`lexical error`), `ParseException` (`syntax error`), `SemanticException` (`semantic error`), or `ErabLoadException` (`codegen error`), prints `file:line:col: <phase> error: <msg>`, deletes stale output (`TryDeleteStaleOutput`), and exits `1`.

---

## Stage 2: Recursive `use` Module Loader (`ModuleLoader`)

**Source file:** [compiler/m1/sema/ModuleLoader.cs](../compiler/m1/sema/ModuleLoader.cs)

`ModuleLoader.LoadSource` (`ModuleLoader.cs:62-99`) resolves all `use` dependencies before building the combined AST:

1. **Entry tokenization & top-level `use` scan:** Tokenizes the entry source and scans brace-depth-0 `KwUse` tokens (`ExtractUseImports`, `ModuleLoader.cs:258-303`), supporting:
   - Single-name modules: `use Math`
   - Dotted paths: `use helpers.student` (same-line `.Ident` segments)
   - Explicit string path literals: `use "./utils.era"`
2. **Automatic `Collections` resolution (`ShouldAutoImportCollections`, `ModuleLoader.cs:101-152`):** If the entry file does not explicitly import `Collections` and uses `Map`, `Set`, or `Collections.` (without shadowing them with a local `type` declaration), `ModuleLoader` automatically appends `Collections` to the import list if `stdlib/collections/collections.era` is found.
3. **Import path probing (`ResolveImportPath`, `ModuleLoader.cs:305-390`):**
   - Path literals resolve relative to the importing file directory (trying exact path, then `+ ".era"`).
   - Named imports search in order: (1) importing file directory, (2) explicit `extraRoots`, (3) `ERA_STDLIB_DIR`, (4) packaged `<asmDir>/stdlib`, `<baseDir>/stdlib`, and their parent `stdlib/`, (5) walking up to 8 parent directories (`FindStdlibRoot`) from importing dir, assembly dir, `ERA_HOME`, `BaseDirectory`, and `CurrentDirectory`.
   - Dotted names `a.b` probe `a/b.era` and `a/b/b.era` (original and lowercase). Single names `Foo` probe `Foo.era`, `foo.era`, `foo/foo.era`, and `Foo/Foo.era`.
4. **Cycle detection & diamond deduplication (`LoadImportRecursive`, `ModuleLoader.cs:179-238`):**
   - Tracks canonical full paths in `VisitingPaths` (throws `"Circular 'use' dependency involving '...'"` on cycles) and `LoadedPaths` (skips already-loaded diamond imports).
   - Rejects top-level executable statements inside imported modules (`"Imported module '...' cannot contain top-level executable statements"`).
   - Records every imported `type` name and generic arity into `KnownImportedTypeNames` and `KnownImportedGenericArities` so `Parser` recognizes imported generic types like `Map of K and V` in `of` syntax.
5. **AST merge (`MergeModules`, `ModuleLoader.cs:240-256`):** Concatenates all imported `Types` and `Functions` in topological dependency order ahead of the entry module's `Types`, `Functions`, and `TopLevelStatements`.

---

## Stage 3: Lexical Analysis & Span Tracking (`Lexer` -> `Token`)

**Source files:** [compiler/m1/lexer/Token.cs](../compiler/m1/lexer/Token.cs), [compiler/m1/lexer/Lexer.cs](../compiler/m1/lexer/Lexer.cs)

`Lexer.Tokenize()` (`Lexer.cs:90-335`) converts UTF-16 source text into `List<Token>`, tracking `SourceSpan(file, line, column)`:

- **Whitespace & newlines:** Spaces/tabs/form-feeds are skipped; `\r\n` and `\n` emit `TokenKind.Newline` (preserving line-sensitive statement termination and adjacency checks). `//` line comments and `/* ... */` block comments are stripped while updating `_line`/`_column`.
- **Keywords (`Lexer.cs:16-46`):**
  - Active `v0.2.0` keywords (28): `function`, `using`, `and`, `returns`, `return`, `print`, `int`, `long`, `float`, `double`, `bool`, `void`, `end`, `true`, `false`, `if`, `else`, `loop`, `break`, `continue`, `List`, `type`, `set`, `new`, `null`, `use`, `static`, `const`.
  - Removed legacy keywords: `number`, `boolean`, `string` are now ordinary identifiers caught by `Parser` with migration hints.
  - Reserved future keywords (`ReservedFutureKeywords`, `Lexer.cs:48-79`, 29 words plus `this` checked in `Parser`/`Sema`): `class`, `Class`, `try`, `catch`, `finally`, `throw`, `extends`, `implements`, `interface`, `abstract`, `override`, `public`, `private`, `protected`, `super`, `enum`, `match`, `async`, `await`, `package`, `import`, `final`, `byte`, `short`, `char`, `own`, `move`, `borrow`, `with` -> emitted as `TokenKind.ReservedKeyword`.
- **Typed numeric literals (`ReadNumber`, `Lexer.cs:382-562`):**
  - **Dot-disambiguation invariant (`Lexer.cs:395`):** Consumes `.` as a decimal point *only* if followed by a digit (`IsDigit(PeekNext())`), so `42.toString` lexes as `IntLiteral(42)`, `Dot`, `Ident("toString")`!
  - Suffix `L`/`l` -> `LongLiteral` (64-bit signed; `9223372036854775808UL` sets `IsMinMagnitude = true` so `Parser` folds `-9223372036854775808L` to `long.MinValue` while rejecting positive overflow).
  - Suffix `f`/`F` -> `FloatLiteral` (32-bit IEEE-754 `float`).
  - Suffix `d`/`D`, decimal point, or exponent `e`/`E` -> `DoubleLiteral` (64-bit IEEE-754 `double`).
  - Bare integer -> `IntLiteral` (32-bit signed `-2147483648..2147483647`; `2147483648UL` sets `IsMinMagnitude = true` for `-2147483648`; out-of-range throws a `LexerException` suggesting `'...L' for long`).
- **String escapes (`ReadStringLiteral`, `Lexer.cs:588-638`):** Supports `\n`, `\r`, `\t`, `\\`, `\"`, `\0`; rejects multi-line unescaped strings and unknown escapes.
- **Operators & delimiters:** `++`, `--`, `->`, `=>`, `==`, `!=`, `<=`, `>=`, `&&`, `||`, `?`, `:`, `[`, `]`, `(`, `)`, `{`, `}`, `,`, `.`, `;`.

---

## Stage 4: Syntax Analysis (`Parser` -> AST)

**Source files:** [compiler/m1/parser/Parser.cs](../compiler/m1/parser/Parser.cs), [compiler/m1/parser/Ast.cs](../compiler/m1/parser/Ast.cs)

1. **Forward type & generic-arity pre-scan (`PreScanDeclaredTypes`, `Parser.cs:118-167`):** Before parsing statement 1, `Parser` scans the token stream for all `type Name` declarations (plus `<T>` or `of T and U` arities) and merges them with built-in capitalized names (`String`, `Integer`, `Long`, `Float`, `Double`, `Boolean`, `Map`, `Set`, `Collections`, arities `List:1, Set:1, Map:2, Optional:1, Stack:1, Queue:1, Stream:1, StringMap:1`) and imported types from `ModuleLoader`. This enables forward type references and disambiguates `TypeName varName = ...` vs `varName = ...`.
2. **Dual generic & call syntax (`Parser.cs:358-435, 919-1079, 1826-1894`):**
   - Contextual `of` generics (`List of String`, `Map of Integer and String`, `type Box of ItemType`) and `<...>` generics (`List<String>`, `Map<Integer, String>`) produce identical `TypeRefNode` / `TypeDeclNode` / `FunctionDeclNode` AST nodes.
   - Calls support parentheses `f(a, b)`, natural-language `f using a and b` (or comma-separated), and zero-arg `obj.method` / `new List` / `new Map` without `()`. Nested `using` without `()` throws `"Use parentheses when nesting a 'using' call"` (`Parser.cs:1868-1871`).
3. **Member & postfix rules (`ParsePostfixContinuation`, `Parser.cs:1703-1782`):**
   - `.member` requires the identifier (or contextual `set`/`print`) to be immediately adjacent to `.` on the same line (`memberTok.Span.Line == dotTok.Span.Line && memberTok.Span.Column == dotTok.Span.Column + 1`).
   - Bracket indexing `expr[idx]` parses to `IndexExpr` (or `IndexAssignStmt` when followed by `=`).
   - Ternary `cond ? a : b` (`ParseTernary`, `Parser.cs:1488-1503`) sits at lowest expression precedence above `||`.
4. **Beginner diagnostics (`ThrowUnknownOrDeprecatedTypeError`, `Parser.cs:188-281, 1234-1252`):** Recognizes removed types (`string`, `boolean`, `number`), capitalized primitive typos (`Int`, `Bool`), `Print`, and Levenshtein edit-distance `<= 2` typos (`Sting` -> `String`).

---

## Stage 5: Semantic Analysis (`SemanticAnalyzer` -> `ResolvedProgram`)

**Source files:** [compiler/m1/sema/SemanticAnalyzer.cs](../compiler/m1/sema/SemanticAnalyzer.cs), [compiler/m1/sema/Diagnostic.cs](../compiler/m1/sema/Diagnostic.cs), [compiler/m1/sema/SemanticAnalyzer.ResolvedAst.cs](../compiler/m1/sema/SemanticAnalyzer.ResolvedAst.cs)

`SemanticAnalyzer.Analyze(ProgramNode)` (`SemanticAnalyzer.cs:289-495`) runs multi-pass static resolution:

1. **Pass 1a/1b/1c — Registration:**
   - Registers concrete `type` declarations (`TypeSignature` with `TypeId` and field layout) and generic `GenericTypeTemplate`s.
   - Registers top-level functions and `GenericFunctionTemplate`s.
   - Populates fields, `static`/`const` fields (compile-time constant evaluated), constructors (with **constructor parameter type inference** from `set field = param;` or matching field names at `SemanticAnalyzer.cs:658-736`), and methods. Note: any 0-arg `function main` inside a non-generic `type` (or any method on a stateless non-generic `type`) is marked `effectiveStatic = true` (`SemanticAnalyzer.cs:606-609`).
2. **Type system, widening & conversions (`Diagnostic.cs:114-197`, `SemanticAnalyzer.cs:1707-1810, 2300-2382`):**
   - `EraType` kinds: `Int32` (`int`/`Integer`), `Int64` (`long`/`Long`), `Float32` (`float`/`Float`), `Double` (`double`/`Double`), `Boolean` (`bool`/`Boolean`), `String`, `List<T>`, `Object(TypeId)`, `Function`, `Void`, `Null`.
   - **Implicit widening (`CanImplicitlyWiden`):** `int -> {long, float, double}`, `long -> double`, `float -> double`. Implicit narrowing is a compile-time error.
   - **Explicit conversions:** `.toInt`, `.toLong`, `.toFloat`, `.toDouble`, `.toString` resolve to `ResolvedConvertExpr(ConvKind)` for numeric types or `_str_to_i64` / `_str_to_f64` / `_str_from_*` syscalls for `String`/`bool`.
   - **Polymorphic `Collections` variables (`SemanticAnalyzer.cs:1343-1368`):** `Collections x = new List of String;` stores the concrete RHS `EraType` (`List<String>`) in `scope` so method calls on `x` remain statically typed.
   - **String concatenation & `print a, b, c` (`SemanticAnalyzer.cs:1087-1107, 2815-2824`):** Multi-arg `print` desugars into `" "`-separated `String` additions; `String + X` or `X + String` inserts `ConvertToStringExpr` (`_str_from_int`, `_str_from_long`, `_str_from_float`, `_str_from_number`, `_str_from_bool`, or `obj.toString()`).
3. **Generic monomorphization & RHS inference (`SemanticAnalyzer.cs:2194-2298, 3045-3188`):**
   - `new List;` infers element type from LHS `expectedType`; `new Box(42)` unifies constructor parameter patterns against argument types (`UnifyTypePattern`) and stamps out a concrete `TypeSignature` (`Box<int>`).
   - Generic calls (`map(doubleIt)`, `Stream.of(nums)`) perform 2-pass unification: Pass 1 evaluates non-lambda arguments (including named function references like `filter(isEven)`, wrapped into zero-capture closures via `SynthesizeFunctionRefClosure`) to bind type parameters; Pass 2 types lambda parameters and infers return type parameters.
4. **Closures & flat slot allocation (`LocalScope`, `SemanticAnalyzer.cs:161-268`):**
   - Every local variable and parameter receives an integer register slot (`0..LocalCount - 1`). For instance methods and constructors, slot `0` is `this`. For lambdas/closures, slot `0` is `__closure_env`, and captured outer variables (read-only) produce `ResolvedCaptureExpr(captureIndex)`.
5. **Entry point resolution (`SemanticAnalyzer.cs:419-493`):**
   - Searches top-level `main` and all non-generic `type` `main` methods (`Main` must take 0 args; >1 `main` is a semantic error).
   - If top-level statements exist, synthesizes an entry function (`IsSynthesizedEntry = true`) that executes top-level statements and then calls `main()` if present; otherwise `EntryFuncIndex = mainSig.Index` (or `-1` for library-only modules).

---

## Stage 6: Optimization & Register Bytecode Generation

**Source files:** [compiler/m1/codegen/BytecodeOptimizer.cs](../compiler/m1/codegen/BytecodeOptimizer.cs), [compiler/m1/codegen/RegisterAllocator.cs](../compiler/m1/codegen/RegisterAllocator.cs), [compiler/m1/codegen/BytecodeEmitter.cs](../compiler/m1/codegen/BytecodeEmitter.cs)

1. **Resolved-AST optimization (`BytecodeOptimizer.Optimize`, `BytecodeOptimizer.cs:15-48, 237-946`):**
   - Constant folds `Int32` (with two's-complement wrap and preserving `/ 0` and `int.MinValue / -1` traps for runtime), `Int64`, `Float32`, `Double`, `Bool`, `String` `+`/`==`/`!=`, and `ConvKind` casts.
   - Simplifies short-circuit `&&`/`||`, algebraic identities (`x + 0`, `x * 1`, `x * 0` when pure), `if (true/false)` dead-branch pruning, `loop false` removal (keeping initializer), and unreachable code after `return`/`break`/`continue`.
2. **Version inference (`BytecodeEmitter.Emit`, `BytecodeEmitter.cs:33-42`):** Automatically selects the minimum `.erab` minor version required (`1.0`, `1.1`, `1.2`, or `1.3` when `Int32`/`Int64`/`Float32`, `CONV`, or syscalls `>= 32` are used).
3. **Watermark register allocation (`RegisterAllocator`, `RegisterAllocator.cs:7-98`):**
   - Registers `0 .. LocalCount - 1` hold parameters and locals permanently for the function frame.
   - Temporaries grow upward from `_tempTop = LocalCount` (`AllocateTemp()` / `AllocateBlock(count)`) and rewind via `ReleaseTo(savedTop)` after each statement/subexpression, tracking `MaxRegistersUsed` (capped at `65,535`) for `FunctionEntry.RegisterCount`.
4. **Bytecode emission (`BytecodeEmitter.cs:436-1578`):**
   - Emits 8-byte `Instruction(Opcode, Aux, A, B, C)` records.
   - Typed arithmetic (`ADDI`/`ADDL`/`ADDF`/`ADD`), comparisons (`CMPEQ_I`..`CMPGE_F`), `LOADI32` (inline 32-bit immediate split across `B` and `C`), `LOADI64` / `LOADF32` (constant pool), and `CONV`.
   - Emits `I2D`/`D2I` bridges around legacy `Double`-typed list/string opcodes (`STRLEN`, `STRBYTE`, `STRSLICE`, `LISTLEN`, `LISTGET`, `LISTSET`).
   - Synthesizes inline loops/branches for `String.substring`, `String.endsWith`, `List.insert`, and `List.indexOf`.
5. **Peephole & jump-threading (`BytecodeOptimizer.OptimizeModule`, `BytecodeOptimizer.cs:50-235`):** Threads `JMP -> JMP` and `JMP_IF_FALSE -> JMP` chains, strips `NOP`, self-`MOVE`, and fallthrough `JMP`s, remaps local jump targets, and verifies the final `ErabModule` through `ErabValidator.Validate(module)` before returning.

---

## Stage 7: `.erab` Binary Format, Reader & Forward CFG Verifier

**Source files:** [bytecode/Opcodes.cs](../bytecode/Opcodes.cs), [bytecode/ErabModule.cs](../bytecode/ErabModule.cs), [bytecode/ErabWriter.cs](../bytecode/ErabWriter.cs), [loader/ErabReader.cs](../loader/ErabReader.cs), [loader/ErabValidator.cs](../loader/ErabValidator.cs)

### 7.1 `.erab` Binary Layout (Little-Endian, Max `16 MiB`)

```text
+-----------------------------------------------------------------------+
| Header (32 bytes)                                                     |
|   Magic[4]="ERAB" | Major(u16)=1 | Minor(u16)=0..3 | Flags(u32)=0     |
|   EntryFuncIndex(i32) | SymCount | ConstCount | FuncCount | InstrCount|
+-----------------------------------------------------------------------+
| Symbol Table: SymCount x [ ByteLen(u32) + Strict UTF-8 bytes ]        |
+-----------------------------------------------------------------------+
| Constant Pool: ConstCount x 9 bytes [ Tag(u8) + 8-byte payload ]      |
|   Tag 1: Number (f64)  | Tag 2: Utf8String (u32 SymIdx + u32 0)       |
|   Tag 3 (v1.3): Int64  | Tag 4 (v1.3): Float32 (f32 + u32 0)          |
+-----------------------------------------------------------------------+
| Function Table: FuncCount x 24 bytes                                  |
|   NameSymIdx(u32), Arity(u16), ReturnKind(u8), Reserved(u8),          |
|   RegisterCount(u16), Reserved2(u16), CodeOffset(u32), CodeLength(u32)|
+-----------------------------------------------------------------------+
| Instruction Stream: InstrCount x 8 bytes                              |
|   [ Opcode(u8) | Aux(u8) | A(u16) | B(u16) | C(u16) ]                 |
+-----------------------------------------------------------------------+
| v1.1+ Metadata (when Minor >= 1):                                     |
|   - Func ParamKinds: sum(Fn.Arity) bytes (ErabValueKind 1..6)         |
|   - Type Table: TypeCount(u32) + [NameSymIdx(u32), FieldCount(u16),   |
|     Fields x (NameSymIdx(u32), Kind(u8))]                             |
| v1.2+ Metadata (when Minor >= 2):                                     |
|   - Signature Table: SigCount(u32, <=256) + [ReturnKind(u8),          |
|     ParamCount(u8, <=254), ParamKinds...]                             |
+-----------------------------------------------------------------------+
```

### 7.2 Defensive Deserialization (`ErabReader`, `loader/ErabReader.cs:22-544`)

Before allocating tables, `ErabReader.Deserialize` validates `Magic`, `MajorVersion == 1`, `MinorVersion <= 3`, `Flags == 0`, section limits (`LoaderLimits.Default`), `EntryFuncIndex`, minimum remaining byte counts (`minRequired`), strict UTF-8 decoding (throwing on malformed bytes), zero padding on `Utf8String`/`Float32` constants, version-gated `ConstTag`/`ErabValueKind`, and exact EOF alignment (`offset == data.Length`).

### 7.3 Forward CFG Dataflow Verification (`ErabValidator`, `loader/ErabValidator.cs:52-950+`)

For every function, `ValidateFunctionCfg` (`ErabValidator.cs:695-847`) runs an abstract-interpretation worklist over `RegValueKind[]` (`Void`, `Number`, `ObjectRef`, `Bool`, `Int32`, `Int64`, `Float32`) and `regTypeIds[]`:
- Initializes parameter registers `0 .. Arity - 1` to `ParamKinds` and remaining registers to `Void` (uninitialized).
- Steps every instruction, checking opcode version gates, register bounds, constant/function/type/signature/syscall indices, and exact operand kinds (def-before-use!).
- At branch joins (`MergeState`, `ErabValidator.cs:849-894`), mismatched register kinds across incoming CFG edges collapse to `Void` (forcing re-initialization before use); mismatched `ObjectRef` type IDs widen to `-1`.
- Rejects any fallthrough past `CodeLength - 1` without `RET` or `HALT` (`ERAB_MISSING_TERMINATOR`), and also structurally validates unreachable instructions inside the slice.

---

## Stage 8: EVM Execution Engine, Syscalls (`0..63`) & Mark-and-Sweep GC

**Source files:** [vm/VirtualMachine.cs](../vm/VirtualMachine.cs), [vm/CallFrame.cs](../vm/CallFrame.cs), [vm/BuiltinPrint.cs](../vm/BuiltinPrint.cs), [gc/EraValue.cs](../gc/EraValue.cs), [gc/GcHeap.cs](../gc/GcHeap.cs), [bytecode/NativeSyscalls.cs](../bytecode/NativeSyscalls.cs)

### 8.1 Frame Stack & Tagged Register Representation (`CallFrame` & `EraValue`)

- **`CallFrame` (`vm/CallFrame.cs:7-38`):** Holds `FunctionIndex`, `EraValue[RegisterCount]`, `Ip = CodeOffset`, `EndIp = CodeOffset + CodeLength`, and caller `ReturnRegister`. Default call stack cap: `DefaultMaxCallDepth = 4096`; step budget: `DefaultMaxExecutionSteps = 10_000_000`.
- **`EraValue` (`gc/EraValue.cs:14-92`):** Tagged value struct storing `ValueKind` (`Void=0`, `Number=1`, `ObjectRef=2`, `Bool=3`, `Int32=4`, `Int64=5`, `Float32=6`), `NumberValue` (`double`), `ObjectId` (`int`, `-1` for `null`), `BoolValue` (`bool`), `Int64Value` (`long`, with `Int32Value` casting `(int)Int64Value`), and `Float32Value` (`float`).

### 8.2 Dispatch Loop & Typed Semantics (`VirtualMachine.ExecuteCore`, `vm/VirtualMachine.cs:260-1349`)

- **32/64-bit integer arithmetic (`ADDI`..`NEGI`, `ADDL`..`NEGL`):** Two's-complement wrap via `unchecked(...)`, with runtime traps on division/modulo by zero and explicit overflow guards for `int.MinValue / -1` and `long.MinValue / -1`.
- **IEEE-754 floating point (`ADDF`..`NEGF`, `ADD`..`NEG`):** `v1.3` follows IEEE-754 float/double semantics (`v1.0–v1.2` `DIV`/`MOD` by `0.0` traps preserved).
- **Direct & indirect calls (`CALL`, `CALL_INDIRECT`, `MKCLOSURE`, `GETCAPTURE`):**
  - `MKCLOSURE` allocates `EraClosureObj(funcIndex, captures[])` on `GcHeap`.
  - `CALL_INDIRECT` validates the closure against `ErabFuncSig` at `Signatures[ins.Aux]`, pushes a `CallFrame` with closure in register `0` and arguments in `1..N`, and increments `VmProfiler.IndirectCallCount`.
- **Printing (`PRINT`, `PRINT_I32`, `PRINT_I64`, `PRINT_F32`, `PRINT_BOOL`, `PRINT_STR`, `PRINT_OBJ`):** Routes through `BuiltinPrint` (`vm/BuiltinPrint.cs:7-113`) to `_stdout` (`TextWriter`). `FormatNumber` formats exact integers `< 1e15` without `.0` and uses `"G15"` otherwise; `FormatFloat` uses `"R"`; `PRINT_OBJ` prints string contents, `[List count=N]`, `<TypeName>`, or `null`.

### 8.3 Native Syscall Bridge (`0..63`, `ExecuteSyscall`, `vm/VirtualMachine.cs:1461-2022`)

`SYSCALL` (`0x28`, `Aux = argCount`, `A = destReg`, `B = syscallId`, `C = argBase`) validates against `NativeSyscalls.TryGet(id)` and dispatches across 64 built-in host primitives:
- **0..31 (v1.2+):** `_sys_exit` (0), `_sys_clock_millis` (1), `_sys_clock_nanos` (2), `_sys_getenv` (3), `_sys_arg_count` (4), `_sys_arg_get` (5), `_io_print` (6), `_io_read_line` (7), `_io_read_byte` (8), `_io_write_byte` (9), `_file_exists`..`_file_write_bytes` (10..16), `_math_sqrt`..`_math_random` (17..28), `_str_from_number` (29), `_str_from_byte` (30), `_str_join` (31).
- **32..63 (v1.3+):** `_str_from_int` (32), `_str_from_long` (33), `_str_from_float` (34), `_str_from_bool` (35), `_str_upper` (36), `_str_lower` (37), `_str_trim` (38), `_str_replace` (39), `_str_index_of` (40), `_str_last_index_of` (41), `_str_split` (42), `_str_to_i64` (43), `_str_is_f64` (44), `_str_to_f64` (45), `_str_is_i64` (46), `_list_remove_at` (47), `_list_clear` (48), `_sys_sleep_ms` (49), `_time_format_iso` (50), `_time_utc_part` (51), `_file_is_dir` (52), `_file_list_dir` (53), `_file_make_dirs` (54), `_math_cbrt` (55), `_math_hypot` (56), `_math_asin` (57), `_math_acos` (58), `_math_atan` (59), `_sys_now_millis_i64` (60), `_sys_now_nanos_i64` (61), `_str_hash_code` (62), `_str_to_hex` (63).

### 8.4 Iterative BFS Mark-and-Sweep GC (`GcHeap`, `gc/GcHeap.cs:125-324`)

1. **Slotted Heap:** Heap objects (`EraStringObj`, `EraListObj`, `EraInstanceObj`, `EraClosureObj`) live in `GcHeap._slots` (`List<HeapObject>`), addressed by integer `ObjectId` inside `EraValue`.
2. **Allocation Trigger (`AllocateManaged`, `GcHeap.cs:169-196`):** When `LiveObjectCount >= _threshold` (initial `DefaultCollectionThreshold = 256`), `GcHeap` triggers `Collect(rootScanner)` *before* assigning a slot (reusing popped `_freeSlots` IDs when available).
3. **Mark Phase (`Collect`, `GcHeap.cs:252-292`):** `VirtualMachine.ScanRoots` (`VirtualMachine.cs:1444-1459`) visits every `ValueKind.ObjectRef` (`ObjectId >= 0`) across all active `CallFrame.Registers` arrays. An iterative `Queue<int>` BFS calls `TraceChildren` on `EraListObj.Items`, `EraInstanceObj.Fields`, and `EraClosureObj.Captures`, marking reachable objects without C# call-stack recursion.
4. **Sweep & Adaptive Threshold (`Sweep`, `GcHeap.cs:294-323`):** Clears `Marked` on live objects, nulls dead slots, pushes freed IDs onto `_freeSlots`, and updates `_threshold = Math.Max(_minThreshold, Math.Max(LiveObjectCount * 2, LiveObjectCount + 32))`.
5. **Profiling (`--profile`, `vm/EraMain.cs:1097-1144`):** On exit, `EraMain.WriteProfileSummary` prints total steps, loop back-edges, syscalls, indirect calls, GC allocations/frees/collections/live objects, and top 10 hottest functions to `stderr`.

---

## Stage 9: Cosmos, Nebula & Star Package Subsystem (`preview-0.2` / `.erab v1.5`)

On the `preview-0.2` development branch (unreleased after `v0.3.0`), ERA extends the pipeline above with a modular package subsystem organized around three terms: a **Cosmos** (the project or machine environment), a **Nebula** (an installable package bundle), and a **Star** (a module exported inside a Nebula and imported with `use`).

**Source files:** [vm/EraMain.cs](../vm/EraMain.cs), [loader/CosmosCli.cs](../loader/CosmosCli.cs), [loader/CosmosManager.cs](../loader/CosmosManager.cs), [loader/NebulaManifest.cs](../loader/NebulaManifest.cs), [loader/NebulaBridge.cs](../loader/NebulaBridge.cs), [compiler/m1/sema/ModuleLoader.cs](../compiler/m1/sema/ModuleLoader.cs), [bytecode/NativeSyscalls.cs](../bytecode/NativeSyscalls.cs), [vm/VirtualMachine.cs](../vm/VirtualMachine.cs), [gc/GcHeap.cs](../gc/GcHeap.cs)

1. **CLI & Environment Management (`EraMain` -> `CosmosCli` -> `CosmosManager`):**
   - `EraMain` routes `era load <name>`, `era unload <name>`, and `era cosmos list|search|info|update|sync|doctor|clean|init|migrate` (plus one-release legacy `era space ...`, `to Space`, and `from Space` aliases with a one-line `stderr` note) to `CosmosCli.Run`.
   - Each Nebula package declares `nebula.json` (ABI tag `nebula-abi-1`, `"stars"` export map, adapter spec, and facades); each project tracks dependencies in `era.cosmos.json`, pins SHA-256 digests in `era.cosmos.lock`, and indexes active facades in `.era/cosmos/index.json`. Shared cached Nebulae live under `ERA_COSMOS_HOME` (default `%LOCALAPPDATA%\Era\nebulae` on Windows, `~/.era/nebulae` on Linux/macOS). Legacy `space.json` (`"exports"`, `space-abi-1`), `era.space.json`, `era.space.lock`, `.era/space/index.json`, and `ERA_SPACE_HOME` continue to be read with a one-line note, and `era cosmos migrate` upgrades a project in place without overwriting existing files.
2. **Compile-Time Star Resolution (`ModuleLoader.ProbeCosmosModules`):**
   - When `use <Star>` is not found locally or in `stdlib/`/`edk/`, `ModuleLoader` probes `.era/cosmos/index.json` (and active user-level entries in `ERA_COSMOS_HOME`) to locate the Nebula's `.era` facade. If a known Nebula is not loaded, it reports a beginner-oriented hint such as `Nebula 'numpy' (package) is not loaded. Run: era load numpy`.
3. **Runtime Bridge & Syscalls (`79..84`, `.erab v1.5`):**
   - Six generic Nebula syscalls — `NebulaOpen` (`79`, `_nebula_open`), `NebulaCall` (`80`, `_nebula_call`), `NebulaCallBin` (`81`, `_nebula_call_bin`), `NebulaClose` (`82`, `_nebula_close`), `NebulaInfo` (`83`, `_nebula_info`), and `NebulaAvailable` (`84`, `_nebula_available`) — keep numbers `79..84` and legacy `_space_*` intrinsic aliases so existing `.erab` modules continue to run.
   - `VirtualMachine` dispatches these syscalls through `NebulaBridgeRegistry` (`INebulaAdapter`: `EchoReferenceAdapter`, `LocalRuntimeAdapter`, `ServiceAdapter`, `NativeFfiAdapter`), enforces `CosmosRuntimePolicy` (`--allow-nebulae` / `--allow-nebulas`, legacy `--allow-spaces`, `--frozen`, `--no-experimental`), binds open handles to `GcHeap` objects for deterministic finalization, and raises `NebulaError` (remaining catchable by legacy `catch SpaceError` for one release).
