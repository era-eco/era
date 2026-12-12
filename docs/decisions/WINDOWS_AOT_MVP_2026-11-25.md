# Windows AOT MVP implementation

**Status:** Accepted for the first runnable prototype
**Date:** 2026-11-25
**Approver:** Product owner (in this Codex conversation)

## Decision

Start implementation with a small Windows x64 AOT compiler slice and an executable algorithm demonstration. The first sample uses `fn`, integer parameters and return values, `let`, a counted `loop`, arithmetic, comparisons, and `print`.

## Scope boundary

This approves the Windows-first prototype target and the narrow language slice demonstrated by `examples/sum_to.era`. It does not settle the production ABI, memory management, object model, runtime distribution, full standard library, cross-platform release strategy, or performance claims. LLVM is not a required dependency. The implementation currently uses a C# PowerShell-hosted bootstrap compiler and writes a Windows PE32+ executable directly; both are prototype choices subject to review.

## Evidence

`compiler/build.ps1` generated `build/sum_to.exe`. Running the executable printed `55` and returned exit code `0` on the Windows development machine on 2026-11-25. Implementation details and limitations are recorded in `docs/compiler-architecture/WINDOWS_AOT_MVP_2026-11-25.md`.