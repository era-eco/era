# ERA `v0.1.0` Release Guide & Notes

- **Release Tag:** `v0.1.0`
- **Source Branch:** `preview-0.1` -> `main`
- **License:** Apache License, Version 2.0 ([LICENSE](../LICENSE))
- **Product Milestone:** Preview release toward the January 1, 2027 public beta target (target, not a promise)

---

## 1. Ready-to-Publish GitHub Release Notes

> Copy everything below the horizontal rule when publishing the `v0.1.0` GitHub Release.

---

### ERA `v0.1.0` — Cross-Platform EVM Preview

`ERA v0.1.0` is the first public preview of the **ERA Virtual Machine (EVM)** toolchain, compiler, standard library, and local editor tooling. It compiles `.era` source programs to register-based `.erab` bytecode (`v1.0`–`v1.2`) and executes them cross-platform on `.NET 10` (Linux, macOS, Windows) as well as Windows `.NET Framework 4.0.30319` (`csc.exe` / PowerShell `Add-Type`).

#### Highlights
- **Unified `era` & `erac` CLI:**
  - `era --version` / `-v` (`era 0.1.0`), `erac --version` / `-v` (`erac 0.1.0`), and `--help` / `-h`
  - `era build <file.era> [-o <out.erab>]` to compile ERA source to `.erab`
  - `era run [--profile] [--max-steps <N>] <file.era|file.erab>` for single-command compile-and-run with temporary `.erab` cleanup
  - `era [--profile] [--max-steps <N>] <file.erab>` for direct bytecode execution, VM hot-spot profiling, and step-budget enforcement (default `10,000,000` steps)
- **Compiler, Bytecode & EVM Runtime (Milestones 0–4):**
  - Strict C# 5 zero-dependency core (`Era.Bytecode`, `Era.Loader`, `Era.Gc`, `Era.Vm`, `Era.Compiler`)
  - Forward CFG dataflow validator (`ErabValidator`), `16 MiB` file bounds, and runtime defense-in-depth traps
  - Control flow (`if`/`else if`/`else`, `loop`, `break`, `continue`), `type` classes, generics, first-class lambdas/closures, and iterative BFS Mark-and-Sweep GC
  - Resolved-AST and peephole `BytecodeOptimizer` plus `VmProfiler` telemetry
- **From-Scratch Standard Library (`stdlib/`):**
  - `use System`, `use Math`, `use Io` (`StringBuilder`, `Io`, `File`), `use Collections` (`Optional<T>`, `Stack<T>`, `Queue<T>`, `StringMap<V>`, `StringSet`, `Collections`), and `use Stream` (`Stream<T>`), automatically discovered from packaged distributions
- **Local UDE, LSP & VS Code Extension (`ude/`):**
  - Windows WPF desktop IDE (`ude.cmd`), stdio JSON-RPC 2.0 Language Server (`ude/lsp/`), and VS Code extension (`ude/vscode/`) with ERA `.era` file icons
- **Packaging, Containers & Examples:**
  - Portable packaging scripts (`scripts/package.sh`, `scripts/package.ps1`), multi-stage Linux `Dockerfile`, and runnable examples (`examples/hello_era.era`, `examples/stdlib_showcase.era`)

#### Quickstart

```bash
# From a packaged release archive:
era --version
era run examples/hello_era.era
era run examples/stdlib_showcase.era

# Compile to bytecode and inspect profiler telemetry:
era build examples/hello_era.era -o hello_era.erab
era --profile hello_era.erab
```

```bash
# From Docker:
docker build -t era:0.1.0 .
docker run --rm era:0.1.0 --version
docker run --rm era:0.1.0 run examples/hello_era.era
```

#### Benchmark Baseline (`2026-12-12`)

Measured on `AMD Ryzen 7 7730U` (Windows 11, `.NET SDK 10.0.405`, `erac.cmd` / `era.cmd` via PowerShell `Add-Type`, 3 untimed warm-ups + median of 7 runs; see [benchmarks/results/BASELINE_2026-12-12.md](../benchmarks/results/BASELINE_2026-12-12.md) for raw runs and outer wall-clock startup overhead notes):

| Benchmark | Workload | Deterministic Output | Internal Median (µs) | Internal Median (ms) |
|---|---|---:|---:|---:|
| `integer_loop` | 10M-iteration sum (`0..9999999`) | `49999995000000` | `1276369` | `1276.37` |
| `fib30` | Recursive `fib(30)` (`2,692,537` calls) | `832040` | `742447` | `742.45` |
| `list_growth` | 1M `List<number>.add` + 1M `.get` | `499999500000` | `395855` | `395.86` |
| `string_ops` | 100k bounded `+`, `.slice`, `.byteAt` | `130514705` | `146131` | `146.13` |
| `matrix_mul` | `100x100` `List<List<number>>` multiply | `14994474` | `315572` | `315.57` |
| `gc_stress` | 200k `Item` + string allocs (64 live) | `4833732` | `331030` | `331.03` |

---

## 2. Compatibility, Upgrade & Known Limitations Notes

### Bytecode Compatibility
- `v0.1.0` reads and validates `.erab` `v1.0`, `v1.1`, and `v1.2` modules.
- Numeric operations in `v0.1.0` execute over IEEE 754 `double` values (`number`) inside `VirtualMachine`.

### Language Compatibility & Upcoming `v0.2` Breaking Type Freeze
- **`v0.1.0` Syntax:** Programs in `v0.1.0` use the M0/M4 EVM types: `number`, `boolean`, `string`, `List<T>`, and `void`.
- **Upcoming `v0.2` Migration ([SYNTAX_FREEZE_0.1_2026-12-12.md](decisions/SYNTAX_FREEZE_0.1_2026-12-12.md)):** Future `v0.2` will introduce the accepted syntax-freeze breaking changes:
  - Primitive rename: `number` / `boolean` / `string` -> `int` (32-bit signed), `long` (64-bit signed, `42L`), `float` (32-bit IEEE, `3.5f`), `double` (64-bit IEEE), `bool`, and `String`.
  - `.erab` `v1.3` typed arithmetic/comparison opcodes and true 64-bit integer value representation in `EraValue` and `VirtualMachine`.
  - Migration notes and updated `stdlib/` / `examples/` / `benchmarks/` will ship with `v0.2`.

### Explicitly Deferred Beyond `v0.1.0` (`v0.2` / `v1.1`)
- **Exception Handling:** `try`, `catch`, `finally`, and `throw` are reserved keywords; `v0.1.0` traps on runtime errors with exit code `1`.
- **Networking, Services & AI Stdlib:** `http`, `Json`, `Reflect`, `era serve`, `ai` stdlib module, and Python stdio bridge are deferred to `v0.2` / `v1.1`.
- **Additional Reserved Constructs:** `Map<K,V>` / `Set<T>` generic syntax (`StringMap<V>` and `StringSet` are available in `use Collections`), inheritance (`extends`), interfaces, access modifiers, and `with` deterministic cleanup.
- **Native / JIT Backend (Pass 4D):** Remains gated on Product Owner architecture approval; LLVM is not a required dependency.

### Platform & Toolchain Notes
- **Frozen `stage0` Native Prototype:** `compiler/stage0/`, `runtime/ere/`, and `compiler/bootstrap/` are preserved as frozen reference code and excluded from Linux builds and `v0.1.0` release packages. Legacy examples using that syntax are archived in `examples/legacy/`.
- **Windows WDAC Policy Hosts:** On Windows machines where Application Control blocks unsigned `.exe`/`.dll` execution, use `erac.cmd` and `era.cmd` (PowerShell `Add-Type` runners).
- **Windows-Only Desktop IDE:** `ude.cmd` (`ude/desktop/`) requires Windows WPF (`PresentationFramework` / `WindowsBase`) and is excluded from Linux CI and Linux Docker images.

---

## 3. Release Verification Summary Template

> Populate all fields below from post-integration runs on the release candidate commit before tagging `v0.1.0`.

- **Release Candidate Commit:** `<git-rev-parse-HEAD>`
- **Target Branch / Tag:** `main` / `v0.1.0`
- **Verified By:** `<name>`
- **Verification Date:** `<YYYY-MM-DD>`

### Verification Checklist

| Check | Command | Status | Observed Output / Notes |
|---|---|---|---|
| GitHub Actions Linux CI | `.github/workflows/ci.yml` (`ubuntu-latest`) | `[ ] PASS / FAIL` | `<workflow run URL>` |
| `.NET 10` Release Build | `dotnet build Era.sln --configuration Release` | `[ ] PASS / FAIL` | `<0 Warnings, 0 Errors>` |
| `.NET 10` M1 Test Suite | `dotnet run --project tests/m1/Era.M1.Tests.csproj --configuration Release --no-build` | `[ ] PASS / FAIL` | `<passed/failed/total>` |
| Windows C# 5 Build | `powershell -NoProfile -ExecutionPolicy Bypass -File compiler\m1\build.ps1` | `[ ] PASS / FAIL` | `<Built erac.exe and era.exe>` |
| Windows M1 Test Suite | `powershell -NoProfile -ExecutionPolicy Bypass -File tests\m1\run_tests.ps1` | `[ ] PASS / FAIL` | `<passed/failed/total>` |
| Windows UDE Test Suite | `powershell -NoProfile -ExecutionPolicy Bypass -File ude\tests\run_ude_tests.ps1` | `[ ] PASS / FAIL` | `<passed/failed/total>` |
| Portable Packaging (Linux) | `bash scripts/package.sh <temp_dir>` + `--version`, `run hello_era.era`, `run stdlib_showcase.era` | `[ ] PASS / FAIL` | `<exact output>` |
| Portable Packaging (Windows) | `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1 -OutDir <temp_dir>` | `[ ] PASS / FAIL` | `<exact output>` |
| Docker Build & Smoke | `docker build -t era:0.1.0 .` + `docker run --rm era:0.1.0 --version` | `[ ] PASS / FAIL` | `<exact output>` |
| Linux Benchmark Smoke | `bash benchmarks/run_benchmarks.sh --warmups 1 --runs 1 --no-build` | `[ ] PASS / FAIL` | `<all 6 deterministic>` |
| Clean Tree Check | `git status` (no `build/`, `dist/`, `bin/`, `obj/`, or secrets committed) | `[ ] PASS / FAIL` | `<clean>` |
