# Milestone 3 Decision — Control Flow, Strings, Lists, Objects, and Mark-and-Sweep GC

**Status:** Accepted decision (`[Approved] milestone_3_plan.md` by Product Owner)
**Date:** 2026-12-12
**Approver:** Product Owner
**Extends:** [MILESTONE_2_AND_TOOLCHAIN_DECISION_2026-12-12.md](MILESTONE_2_AND_TOOLCHAIN_DECISION_2026-12-12.md)

## Context

Following completion of Milestone 2 (`A1-Core` `.erab` v1.0 hardening, `62/62` core tests + `8/8` UDE tests), Milestone 3 adds control flow, `boolean`, `string`, `List<T>`, `type` declarations (fields, constructors, methods), heap allocation, and automatic Mark-and-Sweep garbage collection while preserving backwards compatibility with `.erab` v1.0.

## Accepted Scope & Architecture (`Option 1: Pass 3A -> Pass 3B`)

1. **Sequenced Delivery (`Option 1`):**
   - **Pass 3A — Control Flow & `boolean`:** `boolean`, `true`/`false`, `%`, `==`, `!=`, `<`, `<=`, `>`, `>=`, short-circuit `&&`/`||`, `!`, `++`/`--`, `if`/`else`/`else if`, condition and 3-part `loop`, `break`/`continue`, block scoping, forward-dataflow CFG verifier in `ErabValidator`, and `.erab` v1.1 `ParamKinds` metadata.
   - **Pass 3B — Heap, `string`, `List<T>`, `type` Objects, and Mark-and-Sweep GC:** UTF-8 `string` literals/concatenation/value-equality/`.length`/`.byteAt`/`.slice`, `null`, `List<T>` (`.add`, `.get`, `.set`, `.length`), `type` classes (fields, `set field = ...` constructors, methods, `this`, `new Type(...)`), `.erab` v1.1 `ErabTypeDesc` metadata, and an iterative BFS Mark-and-Sweep Garbage Collector in `gc/GcHeap.cs` scanning active VM `CallFrame` registers with free-slot reuse.
   - **Deferred (`3C` / Milestone 4):** Multi-file `use` imports/`stdlib/` convergence and UDE Phase 2 (`SourceSpan.Length`, multi-error diagnostics).
2. **Canonical M3 Types & Versioning:**
   - Canonical M3 types are `number`, `boolean`, `string`, `List<T>`, `void`, and declared `type` classes; boolean operators are `&&`, `||`, `!` (`and` stays parameter/argument connector `KwAnd`).
   - Emit `.erab` v1.1 (`Major=1, Minor=1`) when M3 features (`0x0C..0x27`, `boolean`, ref types, or `Types`) are present, while pure M1/M2 numeric programs emit `.erab` v1.0 (`Minor=0`); `ErabReader` and `ErabValidator` support both v1.0 and v1.1.
3. **Isolation & Toolchain:**
   - Maintain C# 5 / `.NET 4.0.30319` (`csc.exe /warn:4 /warnaserror+` + PowerShell `Add-Type`) and keep `ude/` isolated from core compiler internals (`ude/core/ErabDisassembler.cs` updated for new opcodes).

## Verified Exit Results

- `compiler/m1/build.ps1`: builds `erac.exe` and `era.exe` cleanly with `/warn:4 /warnaserror+`.
- `tests/m1/run_tests.ps1`: `80 passed, 0 failed, 80 total` (including `Pass3ATests` and `Pass3BTests` covering CFG rejections, CLI `erac.cmd`/`era.cmd` E2E programs, cycle survival, and a 10,000-iteration Mark-and-Sweep GC allocation stress test).
- `ude/tests/run_ude_tests.ps1`: `8 passed, 0 failed, 8 total`.
