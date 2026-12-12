# Natural-Language OOP Syntax, `.ern` Intermediate Code, and ERA Runtime Environment

**Status:** Accepted architectural and language direction (approved via `implementation_plan.md`)
**Date:** 2026-12-11
**Approver:** Product owner
**Supersedes:** [READABLE_LANGUAGE_AOT_DIRECTION_2026-11-30.md](READABLE_LANGUAGE_AOT_DIRECTION_2026-11-30.md)

## Decision

ERA pivots cleanly away from its legacy `fn` / `let` / `returns` / single-pass PE prototype onto a unified, readability-first class-based (`type`) language and a two-stage LLVM-free toolchain:

1. **Remove Legacy Syntax Entirely**:
   - Retire `fn`, `let`, `as`, `->`, and mandatory `returns int`.
   - Standardize natural-language declarations:
     - `type` defines a class (`type Car`, `type Application`, `type Service`) with `<Type> <name>;` fields, `using`/`and` constructors (`set field = value;`), and `function` methods.
     - `function` defines standalone functions and class methods (`function add using a , b and c { ... }`).
     - Implicit local declaration on first assignment (`d = a + b + c;`) plus optional explicit typed declarations (`int d = ...;`).
     - Semicolons `;` are optional at line breaks and accepted on any statement.
     - Folder-based multi-file modules (e.g., `\service\service.era`).
2. **Static Compile-Time Type Inference + Load-Time Type Loading**:
   - All local variables, unannotated function parameters, and inferred returns are resolved and checked statically at compile time via constraint gathering and call-site specialization.
   - Type metadata (fields, offsets, constructors, methods, and service flags) is serialized into the `.ern` container and loaded into the Runtime Type Registry when a program starts.
3. **Two-Stage Compilation & Execution (ERA Native Code -> Native Machine Code)**:
   - **Stage 1 (`erac`)**: Compiles `.era` project files to **ERA Native Code (`.ern`)** containing a Constant Pool, Type Metadata Table, Typed IR, and Source Map.
   - **Stage 2 (`era` — ERA Runtime Environment)**: Loads `.ern` type metadata at startup, converts `.ern` IR directly into native x86-64 machine code (zero LLVM), and executes either in-memory (`era run`) or as a standalone packaged executable (`era build`).
4. **Bootstrap & Self-Hosting**:
   - Replace the old single-pass `compiler/bootstrap/EraCompiler.cs` with a clean Stage-0 host (`compiler/stage0/` + `runtime/ere/`) to compile the new language and `.ern` pipeline immediately, then implement `erac` in ERA itself (`compiler/era/`) and retire the C# Stage-0 compiler once fixed-point self-hosting is verified.

## Target Scope for Beta v0.1 (2027-01-01 Planning Target)

- Multi-file `.era` compiler (`erac`) with natural-language syntax, static type inference, and `.ern` output.
- Windows x64 ERA Runtime Environment (`era run` and `era build`) loading types at startup and converting `.ern` IR to native x64 machine code.
- Rewritten ERA stdlib (`io`, `collections`, `math`, `system`, `backend/framework`) and local `EraBackendFramework` HTTP server (`WS2_32.dll`) wired to `\service\service.era`.
- Post-v0.1: Linux x64 ELF/Docker cross-compilation target and full UDE integration.
