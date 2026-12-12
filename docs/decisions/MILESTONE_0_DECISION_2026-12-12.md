# Milestone 0 Decision — Cross-Platform .NET 10 SDK Build, Git Hygiene, Linux CI & Benchmark Baseline

**Status:** Accepted decision (Milestone 0 foundation, CI, and EVM benchmark baseline; Linux CI runtime verification deferred to GitHub Actions)
**Date:** 2026-12-12
**Approver:** Product Owner
**Extends:** [MILESTONE_4_DECISION_2026-12-12.md](MILESTONE_4_DECISION_2026-12-12.md)

## Context

Following completion of Milestone 4 (`96/96` core/E2E tests + `8/8` UDE tests, captured in `project-management/BASELINE_2026-12-12.md`), ERA's M1 compiler, VM, and test suite relied exclusively on Windows `.NET Framework 4.0.30319` (`csc.exe`), PowerShell `Add-Type` scripts, generated binaries committed under `build/`, and hardcoded `E:\Era` repository paths. Milestone 0 establishes a clean, reproducible cross-platform `.NET 10` SDK toolchain, cleans Git tracking of build artifacts, enables headless Linux CI, adds `--max-steps` to the VM CLI, and establishes a 6-program EVM benchmark baseline without modifying the frozen native x64 backend or `SYNTAX_FREEZ.md`.

## Accepted Scope & Decisions

1. **Git Hygiene & Untracked `build/` Artifacts (`.gitignore`):**
   - Added root `.gitignore` ignoring `build/`, `bin/`, `obj/`, `*.exe`, `*.dll`, `*.pdb`, `*.erab`, `*.ern`, `.vs/`, `/.vscode/`, `.idea/`, `*.suo`, and `*.user`.
   - Anchored `/.vscode/` to the repository root so `ude/vscode/` (the 8-file VS Code extension) remains tracked.
   - Untracked previously committed binaries under `build/` from the Git index while preserving local `compiler/m1/build.ps1` output generation into `build/m1/`.
2. **Cross-Platform `.NET 10` SDK Projects (`Era.sln`, `net10.0`, `<LangVersion>5</LangVersion>`):**
   - Added `Era.sln` and six SDK-style `.csproj` files targeting `net10.0`:
     - `bytecode/Era.Bytecode.csproj` (`Era.Bytecode`)
     - `loader/Era.Loader.csproj` (`Era.Loader`)
     - `gc/Era.Gc.csproj` (`Era.Gc`)
     - `vm/Era.Vm.csproj` (`Era.Vm`, with `InternalsVisibleTo("Era.M1.Tests")`)
     - `compiler/m1/Era.Compiler.csproj` (`Era.Compiler`, `StartupObject=Era.M1.Compiler.Cli.EracMain`)
     - `tests/m1/Era.M1.Tests.csproj` (`Era.M1.Tests`, `StartupObject=Era.M1.Tests.TestRunner`)
   - Pinned `<LangVersion>5</LangVersion>`, `<WarningLevel>4</WarningLevel>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<ImplicitUsings>disable</ImplicitUsings>`, and `<Nullable>disable</Nullable>` across all six projects so `dotnet build` (`net10.0`) and Windows `csc.exe` (`v4.0.30319`) compile the exact same C# 5 source files with zero warnings.
3. **Repository Root Discovery (`ERA_ROOT`) & Cross-Platform `TestToolRunner`:**
   - Removed hardcoded `E:\Era` / `E:/Era` paths from `tests/m1/` and `ude/tests/`.
   - Added `TestToolRunner.TryFindRepoRoot()` / `FindRepoRoot()` in `tests/m1/TestHarness.cs` checking `ERA_ROOT` and walking up parent directories for `stdlib/` + `bytecode/`, and set `$env:ERA_ROOT` defaults in `tests/m1/run_tests.ps1` and `ude/tests/run_ude_tests.ps1`.
   - Updated `TestToolRunner.RunTool` to resolve tools in order: `ERA_M1_BIN_DIR`, adjacent SDK outputs (`Era.Compiler.dll` / `Era.Vm.dll` + `.runtimeconfig.json` invoked directly via `dotnet <dll>` with zero `.cmd`/PowerShell overhead), Windows `.cmd` fallback (`erac.cmd` / `era.cmd` for WDAC-restricted hosts), and `build/m1/` or `bin/` fallbacks.
4. **VM CLI `--max-steps` Support (`vm/EraMain.cs`):**
   - Added `--max-steps <N>` and `--max-steps=<N>` flag parsing (`TryParsePositiveSteps`, rejecting non-positive, missing, or duplicate values with exit code `2`) to `vm/EraMain.cs`, forwarding the step limit into `VirtualMachine` (defaulting to `VirtualMachine.DefaultMaxExecutionSteps`).
   - Added `EndToEndTests.Cli_EraMaxSteps_ValidOverride_ExceededTrap_And_InvalidFlags` in `tests/m1/EndToEndTests.cs`, increasing core/E2E coverage from `96` to `97` tests.
5. **Linux CI Workflow (`.github/workflows/ci.yml`):**
   - Added `.github/workflows/ci.yml` running on `ubuntu-latest` for `main` and `preview-*` pushes/PRs with `actions/checkout@v4` and `actions/setup-dotnet@v4` (`dotnet-version: "10.0.x"`).
   - Executes `dotnet build Era.sln --configuration Release` and `dotnet run --project tests/m1/Era.M1.Tests.csproj --configuration Release --no-build`.
   - Explicitly excludes WPF UDE (`ude/desktop`, Windows-only `PresentationFramework` / `WindowsBase`) and the frozen native x64 backend (`compiler/stage0/`, `runtime/ere/`, `compiler/bootstrap/`).
6. **6-Program M0 EVM Benchmark Baseline (`benchmarks/`):**
   - Standardized six M0 EVM benchmark workloads (`integer_loop.era`, `fib30.era`, `list_growth.era`, `string_ops.era`, `matrix_mul.era`, `gc_stress.era`) with Windows (`benchmarks/run_benchmarks.ps1`) and Linux (`benchmarks/run_benchmarks.sh`) runners using `--max-steps 500000000`, 3 untimed warm-ups, median-of-7 internal VM microseconds (`System.nanoTime()`), separate outer wall-clock timings, and `--profile` telemetry.
   - Recorded the Windows baseline in `benchmarks/results/BASELINE_2026-12-12.md`.

## Verified Exit Results

- `compiler/m1/build.ps1`: exit `0`; built `E:\Era\build\m1\erac.exe` and `E:\Era\build\m1\era.exe`.
- `tests/m1/run_tests.ps1`: exit `0`; `97 passed, 0 failed, 97 total (176756 ms)` (up from `96/96` baseline).
- `ude/tests/run_ude_tests.ps1`: exit `0`; `UDE Summary: 8 passed, 0 failed, 8 total`.
- `dotnet build E:\Era\Era.sln --configuration Release`: exit `0`; `0 Warning(s)`, `0 Error(s)` across all 6 `net10.0` projects.
- `benchmarks\run_benchmarks.ps1`: all 6 benchmarks deterministic and measured; results recorded in `benchmarks/results/BASELINE_2026-12-12.md`.
- **Unverified Locally:** Linux execution of `.github/workflows/ci.yml` and `benchmarks/run_benchmarks.sh` remains unverified locally because WSL and Docker are unavailable in this Windows sandbox.
