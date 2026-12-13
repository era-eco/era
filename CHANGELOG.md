# Changelog

All notable changes to ERA are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and ERA `0.x` preview releases follow semantic versioning with breaking language changes explicitly called out between `0.x` milestones.

## [0.1.0] - 2026-12-13

First public-preview release of the **ERA Virtual Machine (EVM)** toolchain, compiler, standard library, local UDE, and cross-platform `.NET 10` SDK / Windows C# 5 builds.

### Added

#### CLI, Packaging & Containers (`v0.1.0` Release Surface)
- **Frozen `era` & `erac` CLI Contract:**
  - `era --version` / `-v` (`era 0.1.0`) and `erac --version` / `-v` (`erac 0.1.0`)
  - `era --help` / `-h` and `erac --help` / `-h`
  - `era build <file.era> [-o <out.erab>]` to compile ERA source to `.erab` bytecode
  - `era run [--profile] [--max-steps <N>] <file.era|file.erab>` to compile-and-run `.era` sources (with temporary `.erab` cleanup) or execute `.erab` directly while preserving exit codes
- **Packaged Standard Library Discovery:** Updated `ModuleLoader.ResolveImportPath` to probe `<assemblyDir>/stdlib` and `<baseDir>/stdlib` so packaged distributions resolve `use System`, `use Math`, `use Io`, `use Collections`, and `use Stream` without requiring repository paths or environment variables.
- **Portable Packaging & Docker:** Added `scripts/package.sh`, `scripts/package.ps1`, `Dockerfile`, and `.dockerignore` for self-contained distribution bundles and Linux container images.
- **Runnable Examples & CLI Tests:** Added `examples/hello_era.era`, `examples/stdlib_showcase.era`, archived legacy `stage0` examples under `examples/legacy/`, and added `tests/m1/ReleaseCliTests.cs`.
- **Release Governance & Documentation:** Added Apache-2.0 `LICENSE`, updated `README.md`, `CHANGELOG.md`, `docs/RELEASE_v0.1.0.md`, and expanded `.github/workflows/ci.yml` (`main`, `master`, `preview-*`, `v*` tags, Linux CLI/packaging smoke check, and benchmark smoke check).

#### Milestone 0 — Cross-Platform `.NET 10` SDK Toolchain, Hygiene, CI & Benchmark Baseline
- Added `Era.sln` and six `net10.0` SDK-style projects (`Era.Bytecode`, `Era.Loader`, `Era.Gc`, `Era.Vm`, `Era.Compiler`, `Era.M1.Tests`) pinned to `<LangVersion>5</LangVersion>`, `<WarningLevel>4</WarningLevel>`, and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` alongside the Windows `.NET Framework 4.0.30319` `csc.exe` scripts.
- Added root `.gitignore`, removed tracked binaries under `build/`, and replaced hardcoded repository paths with `ERA_ROOT` discovery and cross-platform `TestToolRunner` in `tests/m1/TestHarness.cs`.
- Added `--max-steps <N>` / `--max-steps=<N>` execution budget override to `era` (default `10,000,000`).
- Added `.github/workflows/ci.yml` for Linux (`ubuntu-latest`, `.NET 10` SDK) builds and tests.
- Added 6-program EVM benchmark suite (`benchmarks/integer_loop.era`, `fib30.era`, `list_growth.era`, `string_ops.era`, `matrix_mul.era`, `gc_stress.era`) with `benchmarks/run_benchmarks.ps1`, `benchmarks/run_benchmarks.sh`, and recorded Windows baseline in `benchmarks/results/BASELINE_2026-12-12.md`.

#### Milestone 4 — `use` Modules, From-Scratch `stdlib/`, Optimizer & Profiler
- **Module System, Generics & Closures (`.erab` v1.2):** Added `use <Module>` and `use "./path.era"` resolution with cycle detection and diamond deduplication, `static`/`const` type members, generic `type`/`function` monomorphization, `(A) -> R` function types, and `(x) => ...` lambdas with read-only capture environments (`SignatureEntry`, opcodes `0x28..0x2B`, native syscalls `0..31`).
- **From-Scratch Standard Library (`stdlib/`):** Implemented pure-ERA modules `System`, `Math`, `Io` (`StringBuilder`, `Io`, `File`), `Collections` (`Optional<T>`, `Stack<T>`, `Queue<T>`, `StringMap<V>`, `StringSet`, `Collections`), and `Stream<T>`.
- **Bytecode Optimizer & Profiler:** Added resolved-AST constant folding, algebraic/short-circuit simplification, dead-branch elimination, and peephole jump-threading/NOP compaction (`compiler/m1/codegen/BytecodeOptimizer.cs`), plus `VmProfiler` reporting (`era --profile`).

#### Milestone 3 — Control Flow, Heap Reference Types & Mark-and-Sweep GC
- Extended `.erab` to `v1.1` (`opcodes 0x0C..0x27`, `ParamKinds`, `ErabTypeDesc`) with forward CFG dataflow verification in `ErabValidator` while preserving `.erab` v1.0 compatibility.
- Added `boolean`, relational/logical short-circuit operators (`&&`, `||`, `!`), `++`/`--`, `if`/`else if`/`else`, condition and 3-part `loop`, `break`/`continue`, and block scoping.
- Added heap-allocated UTF-8 `string` (`.length`, `.byteAt`, `.slice`, value equality, `+`), `List<T>`, `type` classes (fields, `set` constructors, methods, `null`), and iterative BFS Mark-and-Sweep GC in `gc/GcHeap.cs`.

#### Milestone 1 & Milestone 2 — `.erab` v1.0 Pipeline & Hardening
- Built modular C# 5 compiler (`compiler/m1/`), `.erab` v1.0 binary format (`bytecode/`), `ErabReader`/`ErabWriter`/`ErabValidator` (`loader/`), and register-based `VirtualMachine` (`vm/`).
- Hardened loader/validator bounds (`MaxFileBytes` 16 MiB, `LoaderLimits`, strict UTF-8 and padding checks, disjoint slice validation, static `RET`/`HALT` termination, canonical zero unused operands, linear def-before-use, `TryValidate`, and `ExecuteUnvalidated` runtime traps).

#### Local UDE Phase 1 (`ude/`)
- Added Windows WPF desktop IDE (`ude.cmd`, `ude/desktop/`), stdio JSON-RPC 2.0 Language Server (`ude/lsp/`, `ude/era-lsp.ps1`), VS Code extension (`ude/vscode/`), ERA `.era` file icons (`assets/icons/`), and UDE tests (`ude/tests/run_ude_tests.ps1`).

### Known Limitations & Deferred Scope
- **Language Version (`0.1.0` vs `SYNTAX_FREEZ.md`):** `v0.1.0` compiles the M0/M4 EVM syntax (`number`, `boolean`, `string`, `List<T>`, `void`). The breaking `SYNTAX_FREEZ.md` primitive rename (`int`, `long`, `float`, `double`, `bool`, `String`) and 64-bit integer `.erab` opcodes are deferred to `v0.2`.
- **Deferred Features:** HTTP networking, `Json`, `Reflect`, `era serve`, `ai` stdlib module, `try`/`catch`/`finally`/`throw` (reserved keywords), Python bridge, and Pass 4D native/JIT backend remain deferred past `v0.1.0`.
- **Platform & Frozen Prototypes:** WPF desktop UDE (`ude.cmd`) is Windows-only. Legacy Windows x64 AOT prototype directories (`compiler/stage0/`, `runtime/ere/`, `compiler/bootstrap/`) remain frozen and excluded from `.NET 10` Linux builds.
