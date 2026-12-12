# Milestone 4 Decision — `use` Module System, From-Scratch Standard Library, Optimizer & Profiler

**Status:** Accepted decision (`[Approved] milestone_4_plan.md` by Product Owner; Pass 4D native backend remains an open gate)
**Date:** 2026-12-12
**Approver:** Product Owner
**Extends:** [MILESTONE_3_DECISION_2026-12-12.md](MILESTONE_3_DECISION_2026-12-12.md)

## Context

Following completion of Milestone 3 (`80/80` core tests + `8/8` UDE tests), Milestone 4 adds multi-file module importing via the `use` keyword, removes legacy `.md` docs from `stdlib/`, implements ERA's standard library from scratch in pure `.era` modules backed by safe VM native syscalls, and adds local compiler optimizations alongside VM hot-spot profiling telemetry while keeping LLVM non-required.

## Accepted Scope & Architecture (`Pass 4A -> Pass 4B -> Pass 4C`)

1. **Pass 4A — `use` Module System, Generics, `static`/`const` Members, First-Class Lambdas & `.erab` v1.2:**
   - Added `use <Module>` / `use "./path.era"` resolution in `compiler/m1/sema/ModuleLoader.cs` with cycle detection, diamond deduplication, `ERA_STDLIB_DIR` + workspace/assembly root discovery, and UDE workspace integration.
   - Added `static`/`const` type members, generic `type`/`function` monomorphization and type inference, `(A) -> R` function types, and `(x) => ...` lambdas with read-only capture environments (`EraClosureObj` GC tracing).
   - Extended `.erab` format with `MinorVersion = 2` (`SignatureEntry`, opcodes `0x28..0x2B`: `SYSCALL`, `MKCLOSURE`, `CALL_INDIRECT`, `GETCAPTURE`) and strict CFG verification in `ErabValidator`, keeping `.erab` v1.0 and v1.1 100% backwards-compatible.
2. **Pass 4B — From-Scratch Standard Library (`stdlib/`):**
   - Removed legacy `.md` specification files from `stdlib/`.
   - Implemented pure `.era` modules backed by VM syscall table `0..31` (`bytecode/NativeSyscalls.cs`, `vm/VirtualMachine.cs`):
     - `stdlib/system/system.era` (`System`: `exit`, `currentTimeMillis`, `nanoTime`, `getenv`, `argCount`, `arg`, `lineSeparator`)
     - `stdlib/math/math.era` (`Math`: `PI`, `E`, `min`, `max`, `abs`, `sign`, `clamp`, `isEven`, `isOdd`, `gcd`, `lcm`, `factorial`, `sqrt`, `pow`, `sin`, `cos`, `tan`, `atan2`, `log`, `log10`, `exp`, `floor`, `ceil`, `round`, `random`, `toRadians`, `toDegrees`)
     - `stdlib/io/io.era` (`StringBuilder`, `Io`, `File` text/bytes/line I/O)
     - `stdlib/collections/collections.era` (`Optional<T>`, `Stack<T>`, `Queue<T>`, `StringMap<V>`, `StringSet`, `Collections` sorting/search/aggregations)
     - `stdlib/stream/stream.era` (`Stream<T>` fluent pipeline: `of`, `empty`, `range`, `filter`, `map`, `flatMap`, `take`, `skip`, `forEach`, `reduce`, `count`, `anyMatch`, `allMatch`, `findFirst`, `toList`)
   - Added parser support for multi-line fluent `.method(...)` chaining and contextual `print`/`set` member names inside `type` scopes.
3. **Pass 4C — Bytecode Optimizer & VM Hot-Spot Profiler:**
   - Added `compiler/m1/codegen/BytecodeOptimizer.cs` providing resolved-AST constant folding, algebraic/short-circuit simplification, dead-branch elimination (preserving version inference and divide/modulo-by-zero runtime traps), plus bytecode jump-threading and `NOP`/self-`MOVE`/fallthrough-`JMP` compaction with local IP remapping.
   - Wired `VmProfiler` (`TotalSteps`, `LoopBackEdges`, `SyscallCount`, `IndirectCallCount`, `FunctionCalls[]`) and `era [--profile] <file>` CLI reporting in `vm/EraMain.cs`.
4. **Explicitly Deferred Gate (Pass 4D):**
   - Native JIT / AOT machine-code backend selection (`era build --native`, Cranelift FFI vs pure-C# ELF/PE vs optional LLVM comparison) remains gated on Product Owner architecture approval per `AGENTS.md`.

## Verified Exit Results

- `compiler/m1/build.ps1`: builds `build/m1/erac.exe` and `build/m1/era.exe` cleanly with `/warn:4 /warnaserror+`.
- `tests/m1/run_tests.ps1`: `96 passed, 0 failed, 96 total` (including `Pass4AModuleTests`, `Pass4BStdlibTests`, and `Pass4COptimizerTests`).
- `ude/tests/run_ude_tests.ps1`: `8 passed, 0 failed, 8 total`.
