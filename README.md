# ERA (`v0.1.0`)

**ERA** is an [AISDOP](AGENTS.md) product: an independent programming language and development ecosystem targeting a January 1, 2027 public beta (target, not a promise).

ERA `0.1.0` ships the cross-platform **`.erab` bytecode compiler (`erac`) and ERA Virtual Machine (`era` / EVM)** runtime, a pure-ERA standard library (`stdlib/`), local editor/IDE tooling (`ude/`), portable packaging scripts, and Docker support.

---

## Architecture & Scope in `v0.1.0`

- **Bytecode & EVM Runtime (`bytecode/`, `loader/`, `gc/`, `vm/`, `compiler/m1/`):**
  - Two-stage register-based pipeline compiling `.era` source files into binary `.erab` modules (`v1.0`–`v1.2`) and executing them on `VirtualMachine` with forward CFG dataflow verification (`ErabValidator`), iterative BFS Mark-and-Sweep garbage collection (`GcHeap`), resolved-AST and peephole bytecode optimization (`BytecodeOptimizer`), and VM execution telemetry (`VmProfiler`).
  - Core source is strict C# 5 (`<LangVersion>5</LangVersion>`, `/warn:4 /warnaserror+`) with zero third-party dependencies, building identically with the cross-platform **.NET 10 SDK** (`Era.sln`, `net10.0`) and Windows **.NET Framework 4.0.30319** (`csc.exe` via `compiler/m1/build.ps1`).
  - Independent compiler toolchain goal: LLVM is not a required dependency.
- **Language & Standard Library (`0.1.0` M0/M4 EVM Syntax):**
  - Supports class-style `type` declarations (fields, constructors with `set`, methods, `static`/`const` members), `function ... using ... and ... returns ...`, control flow (`if`/`else`, condition and 3-part `loop`, `break`, `continue`), `number`, `boolean`, `string`, `List<T>`, `void`, generics, first-class lambdas `(x) => ...`, and `use` module imports.
  - Five from-scratch `.era` standard library modules backed by VM native syscalls (`0..31`): `System`, `Math`, `Io` (`StringBuilder`, `Io`, `File`), `Collections` (`Optional<T>`, `Stack<T>`, `Queue<T>`, `StringMap<V>`, `StringSet`, `Collections`), and `Stream<T>`.
- **Local UDE, LSP & VS Code Extension (`ude/`):**
  - Windows WPF desktop IDE (`ude.cmd` / `ude/desktop/`), dependency-free stdio JSON-RPC 2.0 Language Server (`ude/lsp/` / `ude/era-lsp.ps1`), and VS Code extension (`ude/vscode/`) with ERA `.era` file icons (`assets/icons/`).
- **Deferred Roadmap & Frozen Prototypes:**
  - **Upcoming `v0.2` / `v1.1` Language & Runtime Changes:** The breaking type-system freeze in [SYNTAX_FREEZ.md](SYNTAX_FREEZ.md) (`int`, `long`, `float`, `double`, `bool`, `String` replacing `number`, `boolean`, `string`, along with 64-bit integer `.erab` opcodes) as well as HTTP, `Json`, `Reflect`, `era serve`, `ai` stdlib, and `try`/`catch`/`finally`/`throw` are explicitly deferred past `v0.1.0`.
  - **Frozen Native Prototype:** Legacy Windows x64 AOT prototype directories (`compiler/stage0/`, `runtime/ere/`, `compiler/bootstrap/`) are kept frozen for reference; EVM is the active `0.x` runtime, and Pass 4D (native/JIT backend) remains gated on architecture approval.

---

## 30-Second Quickstart

### From a packaged bundle (`scripts/package.sh` or `scripts/package.ps1`)

```bash
# Check CLI versions and usage
era --version       # prints: era 0.1.0
erac --version      # prints: erac 0.1.0
era --help

# Compile and run an example directly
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
docker build -t era:0.1.0 .
docker run --rm era:0.1.0 --version
docker run --rm era:0.1.0 run examples/hello_era.era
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
| `stdlib/` | Pure-ERA standard library (`system`, `math`, `io`, `collections`, `stream`) |
| `examples/` | Runnable `v0.1.0` examples (`hello_era.era`, `stdlib_showcase.era`; archived `stage0` samples in `examples/legacy/`) |
| `tests/m1/` | Core compiler, loader, validator, GC, stdlib, optimizer, and CLI E2E test suite |
| `ude/` | Windows WPF desktop IDE (`ude.cmd`), stdio LSP server, VS Code extension, and UDE tests |
| `benchmarks/` | 6-workload EVM benchmark suite (`run_benchmarks.ps1`, `run_benchmarks.sh`, `results/BASELINE_2026-12-12.md`) |
| `scripts/` | Portable packaging scripts (`package.sh`, `package.ps1`) |
| `docs/` | Architecture, decision records (`docs/decisions/`), and release notes (`docs/RELEASE_v0.1.0.md`) |
| `compiler/stage0/`, `runtime/ere/`, `compiler/bootstrap/` | Frozen native Windows x64 prototype (excluded from active `0.1.0` EVM builds) |

---

## Documentation & Governance

- [AGENTS.md](AGENTS.md) — Engineering governance and product constraints
- [SYNTAX_FREEZ.md](SYNTAX_FREEZ.md) — Syntax freeze record for the `0.x` series (scheduled for `v0.2` migration)
- [CHANGELOG.md](CHANGELOG.md) — Release history starting at `v0.1.0`
- [docs/RELEASE_v0.1.0.md](docs/RELEASE_v0.1.0.md) — `v0.1.0` release notes, compatibility, and verification template
- [docs/decisions/DECISIONS.md](docs/decisions/DECISIONS.md) — Accepted architectural and milestone decisions
- [LICENSE](LICENSE) — Apache License, Version 2.0
