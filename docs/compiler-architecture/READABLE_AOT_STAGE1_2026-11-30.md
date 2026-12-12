# Readable AOT Compiler — Stage 1

**Status:** Implemented and locally verified on Windows x64
**Date:** 2026-11-30
**Plan:** `project-management/IMPLEMENTATION_PLAN_READABLE_AOT_2026-11-30.md`

## Implemented source forms

Readable form:

```era
function add using a and b and c returns int {
    return a + b + c
}
```

Concise form:

```era
fn add(let a, let b, let c) -> int {
    return a + b + c
}
```

Both forms generate the same integer function representation. The compiler also accepts newline-terminated statements, inferred integer locals (`let total = 0`), explicit `as int`, a condition-based `loop`, and `print value`. The earlier semicolon/colon spelling remains accepted for compatibility. Braces still delimit code blocks.

## Windows AOT verification

The bootstrap compiler generated native Windows x64 PE executables for all three examples. Each printed `55` and returned exit code `0`:

- `examples/sum_to.era` — readable declaration form
- `examples/sum_to_compact.era` — concise `fn` form
- `examples/sum_to_legacy.era` — earlier syntax compatibility

Build the primary readable example with:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File E:\Era\compiler\build.ps1
E:\Era\build\sum_to.exe
```

## Current boundaries

This is still a narrow prototype. The bootstrap implementation is C# hosted by PowerShell, while the emitted program is native x64 code. Expressions, parameters, returns, and locals are integer-only; the current backend uses a fixed 32-bit representation. User input, dynamic-width integers, strings, `type` records/objects, `use` modules, constructors, and ERA-owned standard libraries are not implemented. Therefore this stage does not yet satisfy the planned input-driven integer sizing behavior. Overflow and promotion rules must be specified as part of the integer runtime stage.