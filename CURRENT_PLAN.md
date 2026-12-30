# ERA Current Plan

**Updated 2026-12-31**

> [Next_Plan.md](Next_Plan.md) tracks trial readiness and the roadmap. The current source preview includes ERA Router (`web.router`), project imports (`era load pandas as pd` followed by `use pd`), local Cosmos Central metadata and an ERA Forge starter. Public package distribution, the proposed domain layout, `.forge` bundles and service hosting still need review.

**Recent verified commits (2026-12-28 to 2026-12-29):** `6945315` (Guardian imported-module suppressions; `era check --strict csv_report.era` exit `0`, M1 **217/217**), `03ec61a` (one-step zero-admin `setup.cmd`/`setup.sh` + rewritten 12-chapter `BEGINNERS_GUIDE.md` **15/15** & `LANGUAGE_REFERENCE.md` **13/13**), `7c39b45`/`85f53a8` (single-file `era-0.3.0-windows-x64-setup.exe`, `era-0.3.0-macos-arm64.pkg`, `era-0.3.0-linux-amd64.deb`, `Directory.Build.props` `AISDOP` metadata, Oracle-standard download center + `docs.html` live on `https://era.aimat-aisdop.workers.dev/`, Release dry-run [52263792708](https://github.com/era-eco/era/actions/runs/52263792708)), `2e5199e` (`erac hello.era` → `era hello` docs/site update).

**Framework planning (December 29).** [ICA and ERA Forge direction](docs/decisions/ICA_AND_FORGE_DIRECTION_2026-12-29.md) is accepted. The [ERA-first implementation plan](Framework/README.md) awaits review. The former [backend prototype](archive/Framework/backend/framework.era) is archived. The private trial and release scope are unchanged.

## Current state (summary)

- **Active runtime:** `.erab` bytecode compiled by `erac` and executed by the ERA Virtual Machine (`era` / EVM), per [MILESTONE_2_AND_TOOLCHAIN_DECISION_2026-12-12.md](docs/decisions/MILESTONE_2_AND_TOOLCHAIN_DECISION_2026-12-12.md). This superseded the `.ern`/ERE native execution track from the 2026-12-11 pivot.
- **Native backend:** A native machine-code JIT/AOT backend (`Pass 4D`) is an **open decision** ([DECISIONS.md](docs/decisions/DECISIONS.md), "Explicitly open"). The Windows x64 AOT prototype (`compiler/stage0/`, `runtime/ere/`, `compiler/bootstrap/`) is frozen for reference.
- **Latest release:** `v0.3.0` ([CHANGELOG.md](CHANGELOG.md)).
- **Unreleased on `preview-0.2`:** structured error handling, extra primitive and big-number types, `.erab v1.4`–`v1.6`, readable runtime errors, Guardian v1, the VS Code extension package, and the package subsystem (Space Phases 1–2, renamed to Cosmos / Nebula / Star on 2026-12-21) (see [CHANGELOG.md](CHANGELOG.md#unreleased)). The version number for the next release has not been decided.
- **Latest verification:** see the dated section "ERA 1.0.0 technical exit gates PASSED — 2026-12-27 to 2026-12-28" below. All hard technical gates in [RELEASE_1_0_PLAN_2026-12-27.md](docs/decisions/RELEASE_1_0_PLAN_2026-12-27.md) are green on `3eddf82`: CTest **27/27** (Release/ASan+UBSan/TSan, including `num_numpy` OpenBLAS/LAPACKE), VM parity **0 failed**, benchmarks **5.085x–6.440x** median (≥ 5.00x), 3-OS `Release` dry-run **PASS**, and 60-minute AFL++ fuzz **1,222,838 execs, 0 crashes, 0 hangs**.
- **Beta / 1.0.0 release plan:** [RELEASE_1_0_PLAN_2026-12-27.md](docs/decisions/RELEASE_1_0_PLAN_2026-12-27.md) (CLI/EDK version stays `0.3.0` until the product owner cuts `1.0.0`).

Decision records in [docs/decisions/](docs/decisions/) are the source of truth for accepted direction. The dated sections below form an append-only history; the earliest ones describe a native AOT direction that is no longer the active runtime.

## Historical planning documents (2026-11-25)

The AOT-native planning documents from 2026-11-25 and 2026-11-30 (master plans, roadmaps, the readable-AOT implementation plan, and `docs/compiler-architecture/`) were removed on 2026-12-16 as outdated; they remain in git history. The related decision records stay in [docs/decisions/](docs/decisions/). The sections below still name some of those files as they stood at the time.

- [Business viability assessment](docs/product/ERA_BUSINESS_VIABILITY_2026-11-25.md) (still present; review pending)

The 2026-11-25 revision included no compiler implementation.

## Implementation update — 2026-11-30

This append-only update supersedes the earlier statement that no compiler implementation is included. The readable Windows AOT compiler slice is implemented and verified. Current plan: project-management/IMPLEMENTATION_PLAN_READABLE_AOT_2026-11-30.md; stage report: docs/compiler-architecture/READABLE_AOT_STAGE1_2026-11-30.md. The bootstrap remains C# and the current integer backend is fixed-width; dynamic-width input integers are planned, not implemented.


## Diagnostics progress — 2026-11-30

The compiler now reports lexer/parser source line and column for malformed syntax. The Windows AOT readable demo continues to build and run. Static semantic diagnostics remain future work.

## Semantic analysis progress — 2026-11-30

A compile-time semantic pass now checks duplicate parameters and locals, unknown variables and functions, and incorrect function argument counts. All three Windows AOT syntax examples still build and run successfully.

## Native string output progress — 2026-11-30

The Windows AOT backend now supports printing string literals as well as integer expressions. A generated executable printed `ERA native AOT` and exited successfully. String variables and a self-hosted ERA compiler are still future work.

## Standard-library progress — native Writer

Generated executables now use native code and Windows `KERNEL32.dll` for integer and string-literal output; the C runtime import was removed. Component status is recorded under `stdlib/`. Reader, collections, and automatic integer sizing remain unimplemented.

## Reader and Collections progress — 2026-11-30

Added native `read_int()` input and an experimental growable integer list. The generated Reader, Writer, and list runtime call Windows `KERNEL32.dll`; generated ERA executables no longer import the C runtime. See `stdlib/io/README.md` and `stdlib/collections/README.md` for limits and current APIs.


## Base libraries and self-hosting — 2026-11-30

The approved Windows x64 AOT direction now includes ERA-owned foundational modules and staged self-hosting. Progress, verified examples, known object-list limitations, and the ordered remaining work are recorded in `project-management/IMPLEMENTATION_PLAN_READABLE_AOT_2026-11-30.md` and `project-management/DAILY_LOG/2026-11-30.md`. The C# bootstrap remains necessary while ERA gains strings, safe object collections, file/source reading, and compiler implementation support.

## Language & Runtime Environment Pivot — 2026-12-11

Approved via `implementation_plan.md` and recorded in `docs/decisions/ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md`:
- Retiring the legacy `fn` / `let` / `as` / `->` syntax entirely in favor of natural-language class-based (`type`) syntax, `function ... using ... and ...`, implicit local declarations, and folder-based modules (`\service\service.era`).
- Moving to a two-stage LLVM-free pipeline: `.era` -> `.ern` (**ERA Native Code**) -> **ERA Runtime Environment (ERE)** loading type metadata at startup and converting `.ern` IR to native x64 machine code (`era run` and `era build`), with `EraBackendFramework` HTTP support and staged self-hosting.

## Architecture, Milestone 1, Local UDE & Milestone 2 Decision — 2026-12-12

- **Milestone 1 Complete (`.erab` v1.0 + EVM):** Built modular C# 5 two-stage pipeline (`compiler/m1/`, `bytecode/`, `loader/`, `vm/`, `gc/`, `tests/m1/`) compiling `.era` -> register-based `.erab` v1.0 bytecode (`erac.cmd`) and executing via `VirtualMachine` (`era.cmd`), passing `49/49` tests.
- **Strategic Sequencing & `stdlib/` Cleanup:** Realigned development order to **Core Language & Compiler -> EDK (ERA Development Kit) -> `Framework/` (`EraBackendFramework`)**. Cleared `.cs` files from `stdlib/` (`BuiltinPrint.cs` moved to `vm/`, legacy emitters moved to `compiler/bootstrap/windows-x64/`) and moved `stdlib/backend/framework.era` to `Framework/backend/framework.era`.
- **Local UDE Phase 1 Complete:** Recorded in `docs/decisions/UDE_LOCAL_ARCHITECTURE_2026-12-12.md`. Implemented local WPF desktop IDE (`ude/desktop/` via `ude.cmd`), stdio LSP server (`ude/lsp/`), and VS Code extension (`ude/vscode/`) with ERA `.era` file icons (`assets/icons/`), passing `8/8` UDE tests.
- **Accepted Milestone 2 Scope (`B1 + 2a + A1-Core + C1`):** Recorded in `docs/decisions/MILESTONE_2_AND_TOOLCHAIN_DECISION_2026-12-12.md`. Advance `.erab`/EVM on C# 5 (`Add-Type`) for Milestone 2 (`A1-Core` reader/writer/validator/VM hardening, deferring branches/`.erab` v1.1/`SourceMap` and `stage0`/stdlib/`Framework` convergence to Milestone 3+), and keep Local UDE at Phase 1 maintenance (`C1`).
- **Milestone 3 Complete (Pass 3A Control Flow + Pass 3B Strings, Lists, Types & Mark-and-Sweep GC):** Recorded in `docs/decisions/MILESTONE_3_DECISION_2026-12-12.md`. Implemented `.erab` v1.1 opcodes (`0x0C..0x27`), `ParamKinds` & `ErabTypeDesc` serialization/validation, forward CFG dataflow verification in `ErabValidator`, `boolean`/`if`/`else`/`loop`/`break`/`continue`/`&&`/`||`/`!`/`++`/`--`, UTF-8 `string` (`.length`/`.byteAt`/`.slice`/value equality/`+`), `List<T>`, `type` declarations (fields/constructors/methods/`null`), and iterative BFS Mark-and-Sweep GC in `gc/GcHeap.cs`. Verified `80/80` core tests and `8/8` UDE tests passing cleanly with zero warnings.
- **Milestone 4 Pass 4A–4C Complete (`use` Modules, From-Scratch `stdlib/`, Bytecode Optimizer & VM Profiler):** Recorded in `docs/decisions/MILESTONE_4_DECISION_2026-12-12.md`. Added `use` module resolution, `static`/`const` members, generics, lambdas/closures, `.erab` v1.2 (`SignatureEntry`, `0x28..0x2B`), native syscalls (`0..31`), removed legacy `stdlib/*.md` and wrote `System`/`Math`/`Io`/`Collections`/`Stream` from scratch in `.era`, and implemented `BytecodeOptimizer` plus `VmProfiler` (`era [--profile] <file>`). Verified `96/96` core tests and `8/8` UDE tests passing with zero warnings; native JIT/AOT backend (`Pass 4D`) remains an open architecture gate.

## `v0.2.0` Language, `.erab v1.3` Runtime & Documentation Upgrade — 2026-12-13

- **Accepted Decision:** Recorded in [docs/decisions/LANGUAGE_V0_2_DECISION_2026-12-13.md](docs/decisions/LANGUAGE_V0_2_DECISION_2026-12-13.md).
- **Wave 1 Landed (`compiler/`, `vm/`, `bytecode/`, `loader/`, `gc/`, `ude/`):** Implemented Java-width primitive types (`int`, `long`, `float`, `double`, `bool`, `String`) and wrapper aliases, `.erab v1.3` typed opcodes (`0x2C..0x56`) and expanded syscalls (`32..63`), beginner syntax (`of` generics, `Collections` wrappers, `function main` in any `type`, constructor param inference, `print a, b, c`, `String + primitive`, dotted `use`, `list[i]`, ternary `? :`, typo hints), and UDE/LSP updates.
- **Wave 2 Deliverables (`docs/`, `stdlib/`, `tests/`, `examples/`, `benchmarks/`):**
  - Documentation suite authored: [docs/BEGINNERS_GUIDE.md](docs/BEGINNERS_GUIDE.md), [docs/STDLIB_REFERENCE.md](docs/STDLIB_REFERENCE.md), and [docs/ARCHITECTURE_INCH_BY_INCH.md](docs/ARCHITECTURE_INCH_BY_INCH.md).
  - Pure-ERA Java-parity `stdlib/` (`System`/`Convert`, `Math`, `Io`/`StringBuilder`/`Scanner`/`File`, `Collections`/`Map`/`Set`/`Deque`/`Random`, `Stream`, `Time`/`DateTime`) and migrated `tests/`, `examples/`, and `benchmarks/` landed on `preview-0.2`.
- **Post-Wave-2 Integration Gate PASSED (`preview-0.2`):**
  - `compiler\m1\build.ps1`: exit `0` (`Built E:\Era\build\m1\erac.exe and E:\Era\build\m1\era.exe`).
  - `tests\m1\run_tests.ps1`: `116 passed, 0 failed, 116 total` (`102` migrated baseline + `10` `V02SyntaxAndTypesTests` + `4` `V02StdlibTests`, zero warnings on `csc.exe /warn:4 /warnaserror+`).
  - `ude\tests\run_ude_tests.ps1`: `8 passed, 0 failed, 8 total`.
  - `dotnet build Era.sln --configuration Release`: `0 Warning(s), 0 Error(s)` across all 6 `net10.0` projects.
  - `scripts\package.ps1` standalone bundle outside `E:\Era`: `examples\program.era` (`Gokulprasath 10`), `examples\hello_era.era`, and `examples\stdlib_showcase.era` all exit `0`.
  - Linux CI execution remains unverified locally until pushed to GitHub Actions.

## Types, error handling & Space subsystem (unreleased) — 2026-12-14 to 2026-12-15

- **Accepted decision:** [docs/decisions/SPACE_SUBSYSTEM_DECISION_2026-12-14.md](docs/decisions/SPACE_SUBSYSTEM_DECISION_2026-12-14.md). Order: Space Phase 1 first, then Wave 1 of the pure-ERA `stdlib/` ([docs/plans/STDLIB_BLUEPRINT.md](docs/plans/STDLIB_BLUEPRINT.md)).
- **Landed (commit `0639ef6`):** `try`/`catch`/`finally`/`throw`/`throws`, the `stdlib/errors/` hierarchy, `byte`/`short`/`char`, `Number`/`BigInt`/`BigDecimal` (`stdlib/types/`), `.erab v1.4`/`v1.5`, Space Phase 1 (CLI, manifests, lockfiles, Space syscalls `79..84`, `space.echo`), plus the `StdLib.md` and `LIBARIES_PLANNED.md` plans (since moved to `docs/plans/STDLIB_BLUEPRINT.md` and `docs/plans/NEBULA_CATALOGUE.md`).
- **Landed (commit `af1a5cc`):** Space Phase 2 pure-ERA facades `num.numpy`, `data.pandas`, `viz.matplotlib` (in-process reference adapter; no dependency on the Python libraries) and a transitive `use` fix in `ModuleLoader`.
- **Verification (2026-12-15):** `dotnet build Era.sln --configuration Release` had 0 warnings and 0 errors; `tests\m1\run_tests.ps1` passed 139 of 139.
- **Not yet done:** Wave 1 `stdlib/` expansion, Linux CI run, and a release. (Line numbers in runtime errors landed with `.erab v1.6`; see `CHANGELOG.md`.)
- **Note:** The Space decision record names `vm/SpaceCli.cs` and `vm/SpaceManager.cs`; the implementation lived in `loader/SpaceCli.cs` and `loader/SpaceManager.cs`, renamed on 2026-12-21 to `loader/CosmosCli.cs` and `loader/CosmosManager.cs` (see below).

## Swarm waves 1 and 2 — 2026-12-20 to 2026-12-21

- **Wave 1 (merged):** `swarm/docs`, `swarm/vscode`, `swarm/errors` (`.erab v1.6` line tables and readable runtime errors), and `swarm/guardian` (Guardian v1). A follow-up commit (`f2a2319`) removed a per-instruction cost the errors branch added to the VM loop.
- **Wave 2 plan:** [docs/plans/SWARM_WAVE_2_2026-12-21.md](docs/plans/SWARM_WAVE_2_2026-12-21.md). Step 1 (Cosmos) is done. WSL could not install a distribution on this machine (`0xc1900401`) and Smart App Control blocks locally built Windows programs, so step 2 (C runtime P0: `@creader`, `@charness`) builds and tests in GitHub Actions instead.
- **GitHub (2026-12-21):** `era-eco/era` was made private and `preview-0.2` was pushed (up to `29a1568`). GitHub Actions "ERA Linux CI" on `ubuntu-latest` for `preview-0.2` at `29a1568`, 2026-12-21 ([run 50856509502](https://github.com/era-eco/era/actions/runs/50856509502)): `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`; M1 suite **165 passed, 0 failed, 165 total**; CLI/packaging and benchmark smoke checks passed.
- **Cosmos / Nebula / Star (merged, commit `29a1568`):** every rename in the [naming decision](docs/decisions/COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md), one-release aliases for the old Space names, and `era cosmos migrate`. The product owner accepted the `NebulaError`/`SpaceError` compatibility rule on review ([DECISIONS.md](docs/decisions/DECISIONS.md)).
- **Verification:** After merging `swarm/cosmos` and the follow-up fixes (one combined migrate note; `era load` docs), 2026-12-21: `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`; `tests\m1\run_tests.ps1` **165 passed, 0 failed, 165 total**; `ude\tests\run_ude_tests.ps1` **13 passed, 0 failed, 13 total**. Old commands, `era cosmos migrate` (including refuse-to-overwrite) and the website example were also run by hand.
- **C runtime P0 (merged and pushed, 2026-12-22):** the C11 `.erab` reader and validator, the comparison with the C# loader, and fuzzing, in `runtime/c/`. On GitHub Actions: ctest passed 3 of 3 in both the Release and the sanitizer build ([run 50971932217](https://github.com/era-eco/era/actions/runs/50971932217)); C and C# agreed on all 295 test files, 177 good and 118 bad ([run 50971932250](https://github.com/era-eco/era/actions/runs/50971932250)); 60 minutes of fuzzing, about 1.4 million runs, had no crash or hang ([run 50976352468](https://github.com/era-eco/era/actions/runs/50976352468)). Those runs used the swarm branches, before the test files were rebuilt with repository-relative source paths. On the merged `preview-0.2` at `85a89a7`, 2026-12-22: ctest passed 3 of 3 in both builds ([run 50991978338](https://github.com/era-eco/era/actions/runs/50991978338)); C and C# agreed on all 295 rebuilt test files ([run 50991978281](https://github.com/era-eco/era/actions/runs/50991978281)); "ERA Linux CI" had 0 warnings, 0 errors, and 165 of 165 M1 tests passed ([run 50991978269](https://github.com/era-eco/era/actions/runs/50991978269)). The 1-hour fuzz run was not repeated, because the C code did not change.
- **Verification after that merge (2026-12-22, Windows):** `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`; the M1 suite **165 passed, 0 failed, 165 total** (the same tests as `tests\m1\run_tests.ps1`, split across 8 processes); `ude\tests\run_ude_tests.ps1` **13 passed, 0 failed, 13 total**.
- **Next:** wire `gc_gen` into `vm.c` and run comparative benchmarks for C runtime P3 (`runtime/c/tools/benchmark_compare.sh`), run `differential_vm.ps1` and the 60-minute fuzz run on the P1/P2 code, complete remaining product-owner decisions (release version, hosting/catalogue, signing cert, AI model G4), and perform the December 30 beta-date review.

## C runtime P1/P2 Linux CI — 2026-12-27

- **Commit:** `preview-0.2` at `f1f8e41` (includes a one-line fix in `runtime/c/src/gc_gen.c:30` for `-Werror=type-limits` on 64-bit GCC).
- **C Runtime CI** ([run 52015638307](https://github.com/era-eco/era/actions/runs/52015638307)): Release **5/5 passed** (`erab_reader`, `erab_validator`, `era_c_cli`, `vm_gc`, `gc_gen`); ASan + UBSan **5/5 passed** (zero warnings, zero leaks, zero UB).
- **C Runtime Differential & Fuzz** ([run 52015638260](https://github.com/era-eco/era/actions/runs/52015638260)): **177/177** good files identical, **118/118** bad files rejected by both (**295/295 passed**).
- **ERA Linux CI** ([run 52015638305](https://github.com/era-eco/era/actions/runs/52015638305)): `dotnet build Era.sln --configuration Release` **0 Warning(s), 0 Error(s)**; M1 suite **189 passed, 0 failed, 189 total** (23.4s).
## C runtime P1–P5 & Wave 1 Linux CI — 2026-12-27

- **Commit:** `preview-0.2` at `ceb2b3d`.
- **C Runtime CI** ([run 52034809739](https://github.com/era-eco/era/actions/runs/52034809739)): Release **7/7 passed**, ASan + UBSan **7/7 passed**, **ThreadSanitizer (TSan) 7/7 passed** (`erab_reader`, `erab_validator`, `era_c_cli`, `vm_gc`, `gc_gen`, `isolate`, `nebula_abi`) — zero warnings, zero leaks, zero UB, zero data races.
- **C Runtime Differential & Fuzz** ([run 52034810026](https://github.com/era-eco/era/actions/runs/52034810026)): **177/177** good files identical, **118/118** bad files rejected by both (**295/295 passed**).
- **ERA Linux CI** ([run 52034809802](https://github.com/era-eco/era/actions/runs/52034809802)): `dotnet build Era.sln --configuration Release` **0 Warning(s), 0 Error(s)**; M1 suite **207 passed, 0 failed, 207 total** (17.3s); CLI/packaging and benchmark smoke checks passed.
- **Local Windows UDE suite:** `ude\tests\run_ude_tests.ps1` **13 passed, 0 failed, 13 total**.
- **Not yet run:** the 60-minute fuzz run, `differential_vm.ps1`, `benchmark_compare.sh`, and release packaging have not yet been run on the P1–P5 code.
- **Local WSL note:** Microsoft Store Ubuntu `2604.1.75.0_x64` is installed and BIOS virtualization is enabled (`AMD Ryzen 7 7730U`), but WSL 2 cannot start until the Windows optional feature "Virtual Machine Platform" is enabled from an elevated PowerShell (`wsl.exe --install --no-distribution`) followed by a reboot.

## C runtime full VM parity & benchmarks — 2026-12-27

- **Commit:** `preview-0.2` at `ffe59f5` (includes P5 VM Nebula bridge `79..84`, end-to-end crypto/Nebula VM tests, cross-platform `differential_vm.ps1`, and 7 C vs C# VM parity fixes).
- **C Runtime CI** ([run 52038776163](https://github.com/era-eco/era/actions/runs/52038776163)):
  - Release **7/7**, ASan + UBSan **7/7**, **ThreadSanitizer (TSan) 7/7** (zero warnings, zero leaks, zero UB, zero data races).
  - `era-c gc-bench --gc-stats --iters=200000`: passed (`minor=50 major=0 promotions=1 resizes=3`).
  - **C vs C# VM Differential Parity:** **`131 exact passed, 43 error-exit matched, 0 failed, 3 skipped (syscalls deferred)`**.
  - **C vs C# Benchmarks (`benchmark_compare.sh`, 6/6 `MATCH`):** `integer_loop` **1.27x** (`671.8` vs `527.1` ms), `fib30` **3.10x** (`572.3` vs `184.4` ms), `list_growth` **4.09x** (`466.6` vs `114.1` ms), `gc_stress` **5.17x** (`426.1` vs `82.4` ms), `matrix_mul` **5.32x** (`438.8` vs `82.5` ms), `string_ops` **8.06x** (`329.9` vs `40.9` ms) — median **~4.63x** (before computed goto or `gc_gen` integration).
- **C Runtime Differential & Fuzz** ([run 52038776290](https://github.com/era-eco/era/actions/runs/52038776290)): **295 passed, 0 failed** (`177/177` good, `118/118` bad).
- **ERA Linux CI** ([run 52038776206](https://github.com/era-eco/era/actions/runs/52038776206)): `dotnet build Era.sln --configuration Release` **0 Warning(s), 0 Error(s)**; M1 suite **207 passed, 0 failed, 207 total** (21.1s); CLI/packaging and benchmark smoke checks passed.
- **Next:** complete December 30 product-owner decisions (release version, `SECURITY.md` contacts, Nebula hosting, code-signing cert, AI model `G4`, default `era` switch approval), run the 60-minute P1–P5 AFL++ fuzz run, and integrate `gc_gen` into live `vm.c` + real external C/C++ Nebula.

## C runtime P3 ≥5.00x PASSED (`7.805x` median) & Wave 4 foundations — 2026-12-27

- **Commits:** `59b8541` (`DECISIONS.md` sync), `345e39d` (`Matrix`/`Vector`, `http_codec`, `Wave4FoundationsTests` **4/4**), `4967936` / `1ac187d` (computed-goto, hoisted locals, contiguous `reg_stack`, inline `vm_set_*`, small-string `STRCONCAT`, POSIX regex `64..67`, `test_v17_float32.c`).
- **Standalone packaging (`scripts/package.ps1`):** exit `0` outside `e:\Era`; `era 0.3.0`, `erac 0.3.0`, `hello_era.era`, `oop_showcase.era`, and `wave1_stdlib_showcase.era` all passed with `ERA_EDK_DIR`/`ERA_STDLIB_DIR` cleared.
- **C Runtime CI on `1ac187d`** ([run 52041971693](https://github.com/era-eco/era/actions/runs/52041971693)): Release **8/8**, ASan + UBSan **8/8**, **TSan 8/8** (including `test_v17_float32` covering `.erab v1.7`, all 13 float32 opcodes, and regex `64..67`).
- **C vs C# Benchmarks (`benchmark_compare.sh`, 6/6 `MATCH`):**
  - `integer_loop`: **3.46x** (`553.227` vs `160.059` ms, up from `1.27x`)
  - `fib30`: **3.18x** (`488.931` vs `153.649` ms)
  - `list_growth`: **7.99x** (`356.910` vs `44.695` ms, up from `4.09x`)
  - `gc_stress`: **7.62x** (`368.270` vs `48.317` ms, up from `5.17x`)
  - `matrix_mul`: **10.23x** (`319.453` vs `31.229` ms, up from `5.32x`)
  - `string_ops`: **13.81x** (`266.059` vs `19.267` ms, up from `8.06x`)
  - **Median: `7.805x` (P3 target `≥ 5.00x`: PASS)**
- **Other Linux CI on `1ac187d`:** `C Runtime Differential & Fuzz` ([run 52041971839](https://github.com/era-eco/era/actions/runs/52041971839)) passed; `ERA Linux CI` ([run 52041971771](https://github.com/era-eco/era/actions/runs/52041971771)) passed.
- **Not yet done:** 60-minute P1–P5 AFL++ fuzz run, wiring `gc_gen` into live `vm.c`, real external C/C++ Nebula adapter, VS Code `.vsix` re-package (`npx @vscode/vsce package`), and switching default `era` to C runtime (requires product-owner sign-off).

## ERA 1.0.0 technical exit gates PASSED — 2026-12-27 to 2026-12-28

- **Commits on `preview-0.2`:** `47528c0` (`RELEASE_1_0_PLAN_2026-12-27.md`, `SECURITY.md`), `d409bf5` (live generational GC `gc_gen.c` wired into `vm.c` + CLI flags), `01dfa77` (native OpenBLAS/LAPACKE `num.numpy` Nebula + `era-c` + CI wiring), `1c1fd86` (dual-track Linux/macOS packaging, `verify-package.sh`, `EraMain.cs`, `website/nebulae/catalog.json`, `Dockerfile`, `.gitattributes`, `run_fuzz.sh -lm -pthread`), `3eddf82` (`differential_vm.ps1` unregistered `space.echo` skip).
- **Local Windows checks:** `dotnet build Era.sln --configuration Release` **0 Warning(s), 0 Error(s)**; `NebulaPhase2Tests` **5/5**; `ude\tests\run_ude_tests.ps1` **13/13**; `examples/nebula_openblas.era` (pure-ERA fallback) exited `0` (`OpenBLAS/LAPACK: false | dot: 32 | scale: 2 4 6 | mean: 2 | solve: 1 3`); VS Code `.vsix` verified PASS (`build/vsix-45b5267f/era-language-ude-0.3.0.vsix`).
- **GitHub Actions on `3eddf82` (all 100% GREEN):**
  - **C Runtime CI** ([run 52146914678](https://github.com/era-eco/era/actions/runs/52146914678)): Release **9/9**, ASan + UBSan **9/9**, **TSan 9/9** (27/27 total, including `num_numpy`); `era-c gc-bench` passed; OpenBLAS/LAPACKE end-to-end exact output (`OpenBLAS/LAPACK: true | dot: 32 | scale: 2 4 6 | mean: 2 | solve: 1 3`); VM differential parity `132 exact passed, 43 error-exit matched, 0 failed, 2 skipped`; benchmarks 6/6 `MATCH`, **median `5.085x` / `5.155x`** (≥ `5.00x`: **PASS**; `d409bf5` [run 52143153833](https://github.com/era-eco/era/actions/runs/52143153833) measured `6.435x` / `6.440x`).
  - **ERA Linux CI** ([run 52146914705](https://github.com/era-eco/era/actions/runs/52146914705)): **0 Error(s)**, M1 **211/211 passed**.
  - **C Runtime Differential & Fuzz (push)** ([run 52146914658](https://github.com/era-eco/era/actions/runs/52146914658)): **295 passed, 0 failed** (`177/177` good, `118/118` bad).
  - **3-OS `Release` dry-run (`version=0.3.0`, no publish)** ([run 52147217545](https://github.com/era-eco/era/actions/runs/52147217545)): `osx-arm64` **45s**, `linux-x64` **1m28s**, `win-x64` **4m34s** (`Publish GitHub Release` skipped).
  - **60-minute AFL++ Fuzz Gate** ([run 52147227682](https://github.com/era-eco/era/actions/runs/52147227682)): **`1,222,838` executions** (`afl-cc`, `file (ASan+UBSan)`, `177` seeds, `60 min`), **`saved_crashes: 0`, `saved_hangs: 0`**, plus `295/295` differential loader check.
- **Remaining (owner-only release cut):** bump version `0.3.0` → `1.0.0`, re-package `.vsix`, tag `v1.0.0` to publish GitHub Releases, deploy `website/nebulae/catalog.json` to Vercel, make `era-eco/era` public, and apply to SignPath Foundation (\$0 RSA Windows code signing).
