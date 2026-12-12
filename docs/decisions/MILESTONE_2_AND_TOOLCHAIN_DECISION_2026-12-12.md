# Milestone 2 Scope, Host Toolchain, and Pipeline Reconciliation Decision

**Status:** Accepted decision (`Proposal Accepted` by Product Owner)
**Date:** 2026-12-12
**Approver:** Product Owner
**Reconciles:** [ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md](ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md) (runtime/IR track) and [UDE_LOCAL_ARCHITECTURE_2026-12-12.md](UDE_LOCAL_ARCHITECTURE_2026-12-12.md)

## Context

Following completion of Milestone 1 (`compiler/m1/`, `bytecode/`, `loader/`, `vm/`, `gc/`, `tests/m1/`, `49/49` tests passing) and Phase 1 of the Local UDE (`ude/`, `8/8` tests passing), a planning-only team meeting evaluated open Gate 0 decisions for Milestone 2 against the verified state of `E:\Era` and the local Windows toolchain (where unsigned `.exe` binaries are blocked by Application Control and scripts execute via PowerShell `Add-Type`).

## Accepted Decisions (B1 + 2a + A1-Core + C1)

1. **Host Language Choice (`B1`):**
   - Continue using **C# 5 / `.NET Framework 4.0.30319` (`csc.exe` + PowerShell `Add-Type`)** for Milestone 2 compiler, bytecode, loader, VM, and UDE components.
   - Defer any host-language migration (`.NET 8+`, OpenJDK 21, native systems, or self-hosting) until after core VM/EDK milestones stabilize and toolchain constraints allow.
2. **Active Pipeline Reconciliation (`2a`):**
   - Advance **`.erab` v1.0 / ERA Virtual Machine (`m1` + `ude`)** as the active Milestone 2 pipeline.
   - Keep `compiler/stage0/` (`.ern`) and `runtime/ere/` preserved as reference/legacy prototypes during Milestone 2, deferring syntax/module/`stdlib/`/`Framework/` convergence to Milestone 3+.
   - Retain the strategic sequencing rule: **Core Language & Compiler -> EDK (ERA Development Kit) -> `Framework/` (`EraBackendFramework`)**.
3. **Milestone 2 Scope (`A1-Core` — `.erab` v1.0 Hardening):**
   - Scope Milestone 2 strictly to hardening the `.erab` v1.0 (`0x00..0x0B`) reader, writer, validator, VM, and tests:
     - `ErabReader` / `ErabWriter`: enforce `MaxFileBytes` (`16 MiB`), early header checks before list allocations, strict UTF-8 encoding/decoding, `Utf8String` 4-byte zero-padding checks, and concrete `LoaderLimits` defaults (bounding `RegisterCount * MaxCallDepth` and `MaxFunctions <= 65,536`).
     - `ErabValidator`: enforce `Symbols[i] != null`, empty library support (`Functions.Count == 0, EntryFuncIndex == -1`), `NaN`/`±Infinity` allowance, `EntryFuncIndex` empty-name exemption, pairwise disjoint non-empty slices (`CodeLength >= 1`), static `RET`/`HALT` termination, canonical zero unused operands, linear def-before-use / `EraValue.Kind` checks, and structured `TryValidate(...)` diagnostics.
     - `VirtualMachine` & Tests: enforce runtime `ValueKind.Number` defense-in-depth, `DefaultMaxExecutionSteps` (`10_000_000`), and an internal `ExecuteUnvalidated()` test seam; refactor `LoaderVmTests.cs` (`fallOff`) cleanly onto that seam and add adversarial loader/validator/VM tests.
     - Enforce `/warn:4 /warnaserror+` in `compiler/m1/build.ps1`.
   - Defer control-flow branches (`if`/`loop`), `.erab` v1.1, and `SourceMap` to Milestone 3 (`A1-Ext`).
4. **Local UDE Stance (`C1`):**
   - Keep `ude/` at Phase 1 maintenance under strict directory isolation (`ude/` only reads public `compiler/m1/`, `bytecode/`, `loader/`, `vm/` APIs), deferring `SourceSpan.Length` and multi-file `use` navigation to Milestone 3+.

## Measurable Milestone 2 Exit Criteria

1. Gate 0 decisions recorded in `docs/decisions/DECISIONS.md` and `CURRENT_PLAN.md` *(completed by this decision record)*.
2. `ErabReader`, `ErabWriter`, `ErabValidator`, and `VirtualMachine` enforce all `A1-Core` safety bounds, canonical checks, static termination, and runtime guards listed above.
3. `compiler/m1/build.ps1` compiles cleanly with `/warn:4 /warnaserror+`.
4. All Milestone 1 + new Milestone 2 adversarial tests in `tests/m1/run_tests.ps1` and all tests in `ude/tests/run_ude_tests.ps1` pass via `Add-Type` runners with zero regressions.
