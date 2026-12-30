# ERA (`v0.3.0`)

> **Source preview** · [Cosmos Central](website/hub.html) lists the packages in this checkout. Run `era load pandas as pd` once per project, then write `use pd` in each file that needs it. [ERA Forge](website/forge.html) can generate a starter that uses `web.router` to dispatch an in-process request. See the [working example](docs/BEGINNERS_GUIDE.md#choose-an-import-name-for-your-project). These changes are unreleased.

**ERA** is an [AISDOP](https://aisdop.tech) product ([era.aisdop.tech](https://era.aisdop.tech)): an independent programming language and development ecosystem targeting a January 1, 2027 public beta (target, not a promise).

- **Website:** [era.aisdop.tech](https://era.aisdop.tech) · **Organization:** [aisdop.tech](https://aisdop.tech)
- **Repository:** [github.com/era-eco/era](https://github.com/era-eco/era)
- **Releases:** [github.com/era-eco/era/releases/latest](https://github.com/era-eco/era/releases/latest)

ERA ships the **ERA Development Kit (EDK `v0.3.0`)** with a cross-platform **`.erab` bytecode compiler (`erac`) and ERA Virtual Machine (`era` / EVM)** runtime (`.erab v1.0–v1.3`), 5 Core EDK modules (`edk/`), a pure-ERA standard library (`stdlib/`), local IDE/editor tooling (`ude/` + `tools/jetbrains-era-bundle/`), portable packaging scripts, and Docker support.

> **Start Reading:**
> - **[EDK Installation Guide (`docs/INSTALL_EDK.md`)](docs/INSTALL_EDK.md)** — Java-JDK-style setup (`C:\Era\edk` / `/opt/era`, `ERA_EDK_DIR`, `PATH`, SHA-256 verification, and `era sdk`)
> - **[ERA Beginner's Guide (`docs/BEGINNERS_GUIDE.md`)](docs/BEGINNERS_GUIDE.md)** — Zero-to-hero tutorial (`function main`, `of` generics, `using`, `Collections`)
> - **[Standard Library & Built-In Reference (`docs/STDLIB_REFERENCE.md`)](docs/STDLIB_REFERENCE.md)** — Complete built-in `.era` standard library API reference + data/AI roadmap
> - **[Architecture Inch-by-Inch (`docs/ARCHITECTURE_INCH_BY_INCH.md`)](docs/ARCHITECTURE_INCH_BY_INCH.md)** — Deep trace from `.era` source text through `.erab v1.3` to `stdout`

> **Unreleased work on this branch:** `preview-0.2` also contains changes committed after `v0.3.0` that are not in any release. These are structured error handling (`try`/`catch`/`finally`/`throw`/`throws`), `byte`/`short`/`char` primitives, `BigInt`/`BigDecimal`, `.erab v1.4`/`v1.5`/`v1.6` (v1.6 adds readable runtime errors with source lines), Guardian compile-time checks (`erac --check`, `erac --strict`), and the Cosmos / Nebula / Star package subsystem (`era load <name>`, `era cosmos ...`; the earlier Space commands and file names still work for one release, with a note). The CLIs still report `0.3.0`. See [CHANGELOG.md](CHANGELOG.md#unreleased) for details and verification status.

---

## What's New & Architecture in `v0.3.0`

- **ERA Development Kit (`edk/`, `era sdk`):**
  - Ships 5 modular Core EDK packages under `edk/modules/` (manifest in `edk/edk-release.json`):
    - `era.base` (`system`, `math`, `io`, `collections`, `stream`, `time`, `regex`)
    - `era.logging` (structured severity levels and UTC ISO `Logger`)
    - `era.data` (pure-ERA JSON parser/serializer and RFC-4180 CSV codecs)
    - `era.security` (`SHA-256`, `SHA-512`, `HMAC-SHA256`, `Base64`, `UUID v4`, cryptographic random hex)
    - `era.compiler` (`SimpleEraFileObject` programmatic source API)
  - Inspect installed modules anytime with `era sdk` and run `era run examples/edk_showcase.era`.
- **Bytecode & EVM Runtime (`bytecode/`, `loader/`, `gc/`, `vm/`, `compiler/m1/`):**
  - Two-stage register-based pipeline compiling `.era` source files into binary `.erab` modules (`v1.0`–`v1.3`) and executing them on `VirtualMachine` with forward CFG dataflow verification (`ErabValidator`), iterative BFS Mark-and-Sweep garbage collection (`GcHeap`), resolved-AST and peephole bytecode optimization (`BytecodeOptimizer`), typed 32/64-bit integer and 32-bit float instructions (`0x2C..0x56`), and VM execution telemetry (`VmProfiler`).
  - Core source is strict C# 5 (`<LangVersion>5</LangVersion>`, `/warn:4 /warnaserror+`) with zero third-party dependencies, building identically with the cross-platform **.NET 10 SDK** (`Era.sln`, `net10.0`) and Windows **.NET Framework 4.0.30319** (`csc.exe` via `compiler/m1/build.ps1`).
  - Independent compiler toolchain goal: LLVM is not a required dependency.
- **Language & Standard Library (`stdlib/`):**
  - Explicit primitive types (`int`, `long`, `float`, `double`, `bool`, `void`) and capitalized non-primitives (`String`, `List`, `Map`, `Set`, `Collections`, wrapper aliases `Integer`/`Long`/`Float`/`Double`/`Boolean`, and user `type` declarations).
  - Readable natural-language ergonomics: `function main` inside any `type`, `of` generics (`List of String`, `Map of Integer and String`), zero-arg `new List` / `new Map` / `new Set` inference, polymorphic `Collections` variables, `using ... and ...` and `(...)` calls, `print a, b, c;`, `String + value`, constructor parameter inference, `list[i]`, ternary `cond ? a : b`, dotted `use era.data` / `use era.base.*`, named function callbacks (`filter(isEven)`), and lambdas `(x) => ...`.
  - Pure-ERA `.era` standard library modules backed by VM native syscalls (`0..63`): `System` & `Convert`, `Math`, `Io` (`StringBuilder`, `Io`, `Scanner`, `File`), `Collections` (`Optional`, `Stack`, `Queue`, `Deque`, `StringMap`, `StringSet`, `Map`, `Set`, `Random`, `Collections`), `Stream`, and `Time` (`Time`, `DateTime`).
- **UDE `v0.3.0`, LSP, VS Code & JetBrains (`ude/`, `tools/jetbrains-era-bundle/`):**
  - Windows WPF desktop IDE (`ude.cmd` / `ude/desktop/`) featuring Light & Dark UI modes, 4 syntax themes (ERA Ember, Monokai Shrimp, Nord Frost, ERA Paper), starter templates (`EnterpriseTemplates`), recent files, `.erab` bytecode disassembly, and an **EDK Modules** explorer tab.
  - Dependency-free stdio JSON-RPC 2.0 Language Server (`ude/lsp/` / `ude/era-lsp.ps1`), VS Code extension (`ude/vscode/`) with ERA `.era` file icons (`assets/icons/`), and JetBrains TextMate bundle (`tools/jetbrains-era-bundle/`).
- **Deferred Roadmap & Frozen Prototypes:**
  - **Deferred Features:** `try`/`catch`/`finally`/`throw` (reserved keywords in `v0.3.0`; implemented on `preview-0.2` but unreleased, see [CHANGELOG.md](CHANGELOG.md#unreleased)), inheritance (`extends` / `implements`), `with` deterministic cleanup, `Http`/`Ai`/`Vector`/`Matrix`/`Table`, `era serve`, and optional native/ONNX modules remain deferred until explicit capability/design approval.
  - **Frozen Native Prototype:** Legacy Windows x64 AOT prototype directories (`compiler/stage0/`, `runtime/ere/`, `compiler/bootstrap/`) are kept frozen for reference; EVM is the active `0.x` runtime, and Pass 4D (native/JIT backend) remains gated on architecture approval.

---

## 30-Second Quickstart

### From an Official `v0.3.0` Release Archive (Recommended)

Download `era-0.3.0-win-x64.zip`, `era-0.3.0-linux-x64.tar.gz`, or `era-0.3.0-osx-arm64.tar.gz` from [github.com/era-eco/era/releases/latest](https://github.com/era-eco/era/releases/latest) and follow [docs/INSTALL_EDK.md](docs/INSTALL_EDK.md) to extract to `C:\Era\edk` (Windows) or `/opt/era` (Linux/macOS), set `ERA_EDK_DIR`, and add `bin` to `PATH`.

```bash
# Check CLI versions, usage, and installed EDK modules
era --version       # prints: era 0.3.0
erac --version      # prints: erac 0.3.0
era sdk             # lists Core EDK v0.3.0 modules and ABI
era --help

# Run the v0.3.0 EDK showcase and core examples
era run examples/edk_showcase.era
era run examples/hello_era.era
era run examples/stdlib_showcase.era

# Or compile to .erab bytecode and execute separately
era build examples/hello_era.era -o hello_era.erab
era hello_era.erab

# Inspect VM hot-spots, GC counts, and override step limit (default: 10,000,000)
era run --profile examples/stdlib_showcase.era
era --max-steps 500000000 hello_era.erab
```

### From a source checkout with `.NET 10` SDK (Linux / macOS / Windows)

```bash
dotnet build Era.sln --configuration Release
export ERA_STDLIB_DIR="$PWD/stdlib"
export ERA_M1_BIN_DIR="$PWD/compiler/m1/bin/Release/net10.0"

dotnet compiler/m1/bin/Release/net10.0/Era.Compiler.dll --version
dotnet vm/bin/Release/net10.0/Era.Vm.dll --version
dotnet vm/bin/Release/net10.0/Era.Vm.dll run examples/hello_era.era
dotnet vm/bin/Release/net10.0/Era.Vm.dll run examples/stdlib_showcase.era
```

### On Windows using repo-root wrappers (PowerShell `Add-Type`)

```powershell
.\erac.cmd --version
.\era.cmd --version
.\era.cmd run examples\hello_era.era
.\era.cmd build examples\stdlib_showcase.era -o build\stdlib_showcase.erab
.\era.cmd --profile build\stdlib_showcase.erab
```

> **Note:** On Windows hosts where Application Control (WDAC) blocks direct execution of unsigned `.exe`/`.dll` binaries, `erac.cmd` and `era.cmd` run the C# 5 compiler and VM via PowerShell `Add-Type`. To launch the Windows-only WPF Local UDE desktop app, run `.\ude.cmd`.

---

## Build, Test & Packaging

### Linux / Cross-Platform (`.NET 10` SDK)

```bash
# Build solution (Release, zero warnings treated as errors)
dotnet build Era.sln --configuration Release

# Run M1 core and end-to-end test suite
dotnet run --project tests/m1/Era.M1.Tests.csproj --configuration Release --no-build

# Create a portable distribution bundle under ./dist
bash scripts/package.sh dist

# Run the Linux benchmark suite (3 warm-ups + 7 runs per workload)
bash benchmarks/run_benchmarks.sh
# Or a quick single-run smoke pass:
bash benchmarks/run_benchmarks.sh --warmups 1 --runs 1 --no-build
```

### Docker (Linux runtime image)

```bash
docker build -t era:0.3.0 .
docker run --rm era:0.3.0 --version
docker run --rm era:0.3.0 run examples/edk_showcase.era
```

### Windows (C# 5 `csc.exe` + `.NET 10` SDK)

```powershell
# Build Windows native Framework 4.0 binaries (build\m1\erac.exe and build\m1\era.exe)
powershell -NoProfile -ExecutionPolicy Bypass -File compiler\m1\build.ps1

# Run M1 core and end-to-end test suite
powershell -NoProfile -ExecutionPolicy Bypass -File tests\m1\run_tests.ps1

# Run Windows WPF UDE + LSP test suite
powershell -NoProfile -ExecutionPolicy Bypass -File ude\tests\run_ude_tests.ps1

# Create a portable distribution bundle under .\dist
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1

# Run the Windows benchmark suite (3 warm-ups + 7 runs per workload)
powershell -NoProfile -ExecutionPolicy Bypass -File benchmarks\run_benchmarks.ps1
```

---

## Benchmark Baseline (`2026-12-12`)

Recorded in [benchmarks/results/BASELINE_2026-12-12.md](benchmarks/results/BASELINE_2026-12-12.md) on branch `preview-0.1` (M0 EVM bytecode `v1.0`–`v1.2`).

- **Machine & Environment:** `AMD Ryzen 7 7730U with Radeon Graphics` (16 logical processors), `Microsoft Windows NT 10.0.26300.0`, PowerShell `5.1.26100.10068`, `.NET SDK 10.0.405`.
- **Command:** `powershell.exe -NoProfile -ExecutionPolicy Bypass -File benchmarks\run_benchmarks.ps1`
  - Compiles each `.era` benchmark once (`erac.cmd benchmarks\<name>.era -o <temp>\<name>.erab`), then runs 3 untimed warm-ups + 7 measured runs (`era.cmd --max-steps 500000000 <temp>\<name>.erab`).
- **Measurement Method:**
  - **Internal Median (µs / ms):** Measured inside the benchmark body via `System.nanoTime()` (`Math.floor((System.nanoTime() - started) / 1000)`), excluding compilation, PowerShell, `Add-Type`, and `.erab` load/validation startup. Line 1 deterministic output was verified identical across all 3 warm-ups and 7 measured runs.
  - **Wall-Clock Median (ms):** Measured separately around the outer `era.cmd` process via `System.Diagnostics.Stopwatch`. Because local Windows Application Control (WDAC) blocked direct unsigned `.dll`/`.exe` launches (`0x800711C7`), `run_benchmarks.ps1` fell back to `era.cmd` (PowerShell `Add-Type`), which adds ~1.6 s per-process startup overhead to wall-clock timings.
  - **Linux Status:** Full 3+7 Linux baseline timings (`benchmarks/run_benchmarks.sh`) were not recorded in the `2026-12-12` Windows run.

| Benchmark | Workload | Line 1 (Deterministic) | Internal Median (µs) | Internal Median (ms) | Wall-Clock Median (ms) |
|---|---|---:|---:|---:|---:|
| `integer_loop` | 10,000,000-iteration integer sum (`0..9999999`) | `49999995000000` | `1276369` | `1276.37` | `2903.404` |
| `fib30` | Recursive `fib(30)` (`2,692,537` calls) | `832040` | `742447` | `742.45` | `2360.107` |
| `list_growth` | 1,000,000 `List<number>.add` + 1,000,000 `.get` | `499999500000` | `395855` | `395.86` | `2032.962` |
| `string_ops` | 100,000 bounded `+`, `.slice`, `.byteAt` | `130514705` | `146131` | `146.13` | `1778.405` |
| `matrix_mul` | `100x100` `List<List<number>>` multiply sum | `14994474` | `315572` | `315.57` | `1952.79` |
| `gc_stress` | 200,000 `Item` + string allocs with 64-item live list | `4833732` | `331030` | `331.03` | `1968.598` |

---

## Repository Structure

| Path | Purpose |
|---|---|
| `bytecode/`, `loader/`, `gc/`, `vm/` | `.erab` format, validator, Mark-and-Sweep GC, and EVM runtime (`era`) |
| `compiler/m1/` | C# 5 compiler (`erac`: lexer, parser, semantic analyzer, module loader, register allocator, optimizer, emitter) |
| `edk/` | Core EDK `v0.3.0` modules (`era.base`, `era.logging`, `era.data`, `era.security`, `era.compiler`) & manifest |
| `stdlib/` | Pure-ERA standard library (`system`, `math`, `io`, `collections`, `stream`, `time`; unreleased: `errors`, `types`) |
| `nebulae/` | Unreleased Nebulae (packages): `space.echo` (reference Nebula) and pure-ERA `num.numpy`, `data.pandas`, `viz.matplotlib` facades (ERA reimplementations; they do not wrap NumPy, pandas, or matplotlib) |
| `examples/` | Runnable examples (`edk_showcase.era`, `hello_era.era`, `program.era`, `stdlib_showcase.era`; unreleased: `types_and_errors.era`, `big_numbers.era`, `nebula_echo_demo.era`, `nebula_datascience_demo.era`; archived `stage0` samples in `examples/legacy/`) |
| `tests/m1/` | Core compiler, loader, validator, GC, stdlib, EDK, optimizer, and CLI E2E test suite |
| `ude/` | Windows WPF desktop IDE (`ude.cmd`), stdio LSP server, VS Code extension, and UDE tests |
| `tools/jetbrains-era-bundle/` | JetBrains TextMate syntax & language configuration bundle |
| `benchmarks/` | 6-workload EVM benchmark suite (`run_benchmarks.ps1`, `run_benchmarks.sh`, `results/BASELINE_2026-12-12.md`) |
| `scripts/` | Portable packaging scripts (`package.sh`, `package.ps1`) |
| `docs/` | Installation guide (`INSTALL_EDK.md`), architecture, decision records (`docs/decisions/`), and release notes |
| `runtime/c/` | C runtime, phase P0: `.erab` reader and validator in C11 (does not run programs yet; `era` uses the C# VM) |
| `compiler/stage0/`, `runtime/ere/`, `compiler/bootstrap/` | Frozen native Windows x64 prototype (excluded from active `0.x` EVM builds) |

---

## Documentation & Governance

- [docs/INSTALL_EDK.md](docs/INSTALL_EDK.md) — Java-JDK-style EDK `v0.3.0` installation, SHA-256 verification, `ERA_EDK_DIR`, and `PATH` setup
- [docs/BEGINNERS_GUIDE.md](docs/BEGINNERS_GUIDE.md) — Zero-to-hero `v0.2.0`+ beginner tutorial
- [docs/STDLIB_REFERENCE.md](docs/STDLIB_REFERENCE.md) — Built-in standard library reference + pure-ERA data/AI roadmap
- [docs/ARCHITECTURE_INCH_BY_INCH.md](docs/ARCHITECTURE_INCH_BY_INCH.md) — Step-by-step trace from `.era` source to `stdout`
- [AGENTS.md](AGENTS.md) — Engineering governance and product constraints
- [SYNTAX_FREEZE_0.1_2026-12-12.md](docs/decisions/SYNTAX_FREEZE_0.1_2026-12-12.md) — Syntax freeze record for the `0.x` series
- [CHANGELOG.md](CHANGELOG.md) — Release history starting at `v0.1.0`
- [docs/RELEASE_v0.1.0.md](docs/RELEASE_v0.1.0.md) — `v0.1.0` release notes, compatibility, and verification template
- [docs/decisions/LANGUAGE_V0_2_DECISION_2026-12-13.md](docs/decisions/LANGUAGE_V0_2_DECISION_2026-12-13.md) — Accepted `v0.2.0` language, `.erab v1.3`, and library decisions
- [docs/decisions/SPACE_SUBSYSTEM_DECISION_2026-12-14.md](docs/decisions/SPACE_SUBSYSTEM_DECISION_2026-12-14.md) — Accepted Space subsystem and core-vs-Space library boundary
- [docs/decisions/COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md](docs/decisions/COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md) — Accepted Cosmos / Nebula / Star naming (decisions N1–N6)
- [docs/decisions/DECISIONS.md](docs/decisions/DECISIONS.md) — Accepted architectural and milestone decisions
- [LICENSE](LICENSE) — Apache License, Version 2.0
- [era.aisdop.tech](https://era.aisdop.tech) · [aisdop.tech](https://aisdop.tech) · [github.com/era-eco/era](https://github.com/era-eco/era)
