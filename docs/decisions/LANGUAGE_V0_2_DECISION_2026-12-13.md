# ERA `v0.2.0` Language, `.erab v1.3` Runtime & Pure-ERA Library Decision

**Status:** Accepted (Product Owner, 2026-12-13)  
**Date:** 2026-12-13  
**Approver:** Product Owner  
**Extends:** [SYNTAX_FREEZE_0.1_2026-12-12.md](SYNTAX_FREEZE_0.1_2026-12-12.md) and [MILESTONE_4_DECISION_2026-12-12.md](MILESTONE_4_DECISION_2026-12-12.md)

## Context

Following the `v0.1.0` syntax freeze in [SYNTAX_FREEZE_0.1_2026-12-12.md](SYNTAX_FREEZE_0.1_2026-12-12.md), the `v0.2.0` release implements the Java-width primitive type system, beginner-friendly natural-language ergonomics, typed `.erab v1.3` VM execution, and an expanded pure-ERA standard library with Java parity and a pure-ERA roadmap for Python-inspired data/AI libraries.

## Accepted Decisions (`v0.2.0`)

1. **Java-Width Primitive & Capitalized Type System (Breaking change from `v0.1.0`):**
   - Replaced `number`, `boolean`, and `string` with lowercase primitives `int` (32-bit signed), `long` (64-bit signed, `L` suffix), `float` (32-bit IEEE-754, `f` suffix), `double` (64-bit IEEE-754), `bool`, `void`, and capitalized `String`.
   - Added capitalized wrapper aliases (`Integer`, `Long`, `Float`, `Double`, `Boolean`) mapping cleanly to their underlying types for readable generics such as `Map of Integer and String`.
   - Enforced safe implicit widening (`int -> long/float/double`, `long -> double`, `float -> double`), rejected implicit narrowing, and provided `.toInt`, `.toLong`, `.toFloat`, `.toDouble`, and `.toString` conversion methods (with or without `()`).
   - Reserved 30 future keywords (`class`, `Class`, `try`, `catch`, `finally`, `throw`, `extends`, `implements`, `interface`, `abstract`, `override`, `public`, `private`, `protected`, `super`, `enum`, `match`, `async`, `await`, `package`, `import`, `final`, `byte`, `short`, `char`, `own`, `move`, `borrow`, `with`, plus `this`).
2. **Beginner Ergonomics & Natural-Language Generics (`of` / `using`):**
   - Added contextual `of` generics (`List of String`, `Map of Integer and String`, `type Box of ItemType`, `function f of T`) alongside `<...>` syntax, zero-arg `new List` / `new Map` / `new Set` RHS inference, and generic constructor inference (`new Box(42)`).
   - Added `function main` discovery inside any non-generic `type` (without requiring `type Application`), constructor parameter type inference from `set field = param;` / field names, multi-argument `print a, b, c;`, Java-style `String + value`, uninitialized typed variable declarations (`int count;`), bracket indexing (`list[i]`, `list[i] = v`), ternary `cond ? a : b`, dotted module imports (`use helpers.student`), named function callbacks (`filter(isEven)`), and beginner typo hints (`string` -> `String`, `boolean` -> `bool`, `Print` -> `print`, edit-distance suggestions).
   - Added polymorphic `Collections` variable support (`Collections names = new List of String;`, `Collections map = new Map of Integer and String;`) retaining concrete backing types statically, and automatic `Collections` module resolution when `Map`, `Set`, or `Collections.*` are used.
3. **`.erab v1.3` Typed Runtime & Syscalls (`32..63`):**
   - Extended `.erab` (`bytecode/`, `loader/`, `gc/`, `vm/`) with `MinorVersion = 3`, `ConstTag.Int64`/`Float32`, `ErabValueKind`/`ReturnKind` (`Int32`, `Int64`, `Float32`), opcodes `0x2C..0x56` (`LOADI32`, `LOADI64`, `LOADF32`, typed arithmetic/comparisons, `CONV`, `PRINT_I32`/`I64`/`F32`), and expanded native syscalls `32..63` while preserving full `v1.0–v1.2` backwards compatibility and forward CFG verification in `ErabValidator`.
4. **Pure-ERA Java-Parity Standard Library & Python-Library Roadmap:**
   - Migrated and expanded `stdlib/` (`System`/`Convert`, `Math`, `Io`/`StringBuilder`/`Scanner`/`File`, `Collections`/`Map`/`Set`/`Optional`/`Stack`/`Queue`/`Deque`/`StringMap`/`StringSet`/`Random`, `Stream`, and `Time`/`DateTime`).
   - Confirmed pure-ERA direction for future Python-inspired data & AI modules (`Vector`, `Matrix`, `Table`, `Csv`, `Json`, `Http`, `Ai`) without requiring an external Python process; host network capabilities and any native tensor/SIMD host modules remain gated on owner capability/security approval.

## Verification Status

- **Wave 1 (`compiler/`, `vm/`, `bytecode/`, `loader/`, `gc/`, `ude/` — commits `516d931`, `6cb7bc6`):** Compiler, runtime, validator, and UDE changes implemented under strict C# 5 (`/warn:4 /warnaserror+`) and merged to `preview-0.2`.
- **Wave 2 (`stdlib/`, `docs/`, `tests/`, `examples/`, `benchmarks/`) — Post-Wave-2 Integration Gate PASSED on `preview-0.2`:**
  - `compiler\m1\build.ps1`: exit `0` (`Built E:\Era\build\m1\erac.exe and E:\Era\build\m1\era.exe`)
  - `tests\m1\run_tests.ps1`: `116 passed, 0 failed, 116 total` (`102` migrated baseline + `10` `V02SyntaxAndTypesTests` + `4` `V02StdlibTests`, zero warnings on `csc.exe /warn:4 /warnaserror+`)
  - `ude\tests\run_ude_tests.ps1`: `8 passed, 0 failed, 8 total`
  - `dotnet build Era.sln --configuration Release`: `0 Warning(s), 0 Error(s)` across all 6 `net10.0` projects
  - `scripts\package.ps1` standalone bundle outside `E:\Era`: `examples\program.era` (`Gokulprasath 10`), `examples\hello_era.era`, and `examples\stdlib_showcase.era` all exit `0`
  - Linux CI execution remains unverified locally until pushed to GitHub Actions.
