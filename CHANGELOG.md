# Changelog

All notable changes to ERA are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and ERA `0.x` preview releases follow semantic versioning with breaking language changes explicitly called out between `0.x` milestones.

## [0.3.0] - 2026-12-14

Core ERA Development Kit (`EDK 0.3.0`), natural-English generics, bare single-argument method calls, Enterprise WPF Desktop UDE & LSP integration, JDK-style EDK install docs & packaging, and public static landing site (`121/121` M1 tests, `11/11` UDE tests).

### Added / Changed
- **Language & Compiler (`erac 0.3.0` & EVM `era 0.3.0`):**
  - Preserved natural-English generics (`List of String`, `Map of Integer and String`, optional `<>`), `type` constructors, dotted `use` imports, and lambdas/closures.
  - Added bare single-argument method call syntax (`obj.add "Language"`, `obj.get 0`, `obj.add var`) alongside `using` and parenthesized `(...)` call forms, supporting `;`, `.`, and newline statement terminators without binary/cross-line ambiguity.
  - Added `era sdk` CLI inspection command and EVM EDK syscalls `64..77` (`bytecode/NativeSyscalls.cs`, `vm/VirtualMachine.cs`).
- **Core EDK (`edk/` — 5 Modules, 12 Files):**
  - Added `edk/edk-release.json` and pure-ERA EDK modules under `edk/modules/`: `era.base` (`collections`, `io`, `math`, `regex`, `stream`, `system`, `time`), `era.compiler` (`SimpleEraFileObject`), `era.data` (`csv`, `json`), `era.logging` (`Logger`), and `era.security` (`Hash`, `Base64`).
  - Added `examples/edk_showcase.era` and `tests/m1/EdkV03Tests.cs`.
- **Enterprise Desktop UDE, LSP & Editor Bundles (`ude/`, `tools/`):**
  - Upgraded `ude/desktop/MainWindow.cs` with an Enterprise Menu Bar (`File`, `Edit`, `Samples & EDK`, `Build & Run`, `View`), themed split-dropdown buttons (`New ▾`, `Sample ▾`, `Open ▾`, `Save ▾`), numbered untitled tabs, `Open Workspace Folder...`, `Save As...`, recent files, and a `Clear Console` bottom-dock strip.
  - Added `ude/desktop/EnterpriseTemplates.cs` (5 curated starter templates), live lexer-driven syntax highlighting (`ude/desktop/SyntaxHighlighter.cs`) with active-line band, and Dark/Light Stitch palettes & custom WPF control templates (`ude/desktop/ThemeManager.cs`, `ude/desktop/ProjectTreeHelper.cs`).
  - Extended `ude/core/EraWorkspaceService.cs` and `ude/lsp/LspServer.cs` for EDK discovery (`ERA_EDK_DIR`) and read-only EDK navigation, bumped `ude/vscode/package.json` to `0.3.0`, and added `tools/jetbrains-era-bundle/`.
- **Packaging, Install Docs & Public Website (`docs/`, `scripts/`, `website/`):**
  - Added JDK-style setup guide `docs/INSTALL_EDK.md`, updated `README.md`, `scripts/package.ps1` (including `bin\` forwarding launchers and `bin\internal\` PowerShell isolation), `scripts/package.sh`, `Dockerfile`, and `.github/workflows/ci.yml` + `.github/workflows/release.yml` for `v0.3.0`.
  - Upgraded `website/index.html`, `website/styles.css`, and `website/ude-stitch.html` into a self-contained static landing & EDK download portal using official brand assets (`website/assets/*`).
- **Verified Test Gate:**
  - `tests/m1/run_tests.ps1`: **121 passed, 0 failed, 121 total**.
  - `ude/tests/run_ude_tests.ps1`: **11 passed, 0 failed, 11 total** (strict C# 5 `/warn:4 /warnaserror+`).

## [0.2.0] - 2026-12-14

Beginner-friendly syntax, typed `.erab v1.3` VM & stdlib parity, offline documentation, and public multi-OS release packaging.

### Added / Changed
- **Beginner-Friendly Language & Generics (`erac` & EVM `.erab v1.3`):**
  - Added explicit primitive & capitalized non-primitive types (`int`, `long` `L`, `float` `f`, `double`, `bool`, `void`, `String`, `Integer`, `Long`, `Float`, `Double`, `Boolean`, `List`, `Map`, `Set`, `Collections`).
  - Added natural-English generics (`List of String`, `Map of Integer and String`, optional `<>`), zero-arg `new List`, `Collections` polymorphic references, `function main` inside any `type`, forward `type` pre-scan, constructor parameter inference, reserved `class` keyword, dotted `use` imports, and named callbacks (`filter(isEven)`).
- **Built-In Standard Library (`stdlib/`):** Rebuilt `System`, `Convert`, `Math`, `Io` (`StringBuilder`, `Scanner`, `File`), `Collections`, `Stream`, and `Time`/`DateTime` from scratch in pure `.era` backed by EVM syscalls `32..63`.
- **Documentation & Examples:** Added `docs/BEGINNERS_GUIDE.md`, `docs/STDLIB_REFERENCE.md`, `docs/ARCHITECTURE_INCH_BY_INCH.md`, and `examples/program.era`.
- **Developer Release Packaging & CI/Release Automation:**
  - Bumped toolchain and VS Code extension (`ude/vscode/package.json`) to `0.2.0`.
  - Updated `scripts/package.ps1` and `scripts/package.sh` to bundle `docs/`, `README.md`, `LICENSE`, `CHANGELOG.md`, `ude/` (Windows `ude.cmd` + `bin/ude.ps1` + `bin/era-lsp.ps1` + `ude/vscode/` + icons).
  - Added `.github/workflows/release.yml` for self-contained `linux-x64`, `osx-arm64`, and `win-x64` release bundles with `checksums-sha256.txt` on `v*` tags, and added `examples/program.era` to `.github/workflows/ci.yml` and `Dockerfile`.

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
