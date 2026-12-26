# Changelog

All notable changes to ERA are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and ERA `0.x` preview releases follow semantic versioning with breaking language changes explicitly called out between `0.x` milestones.

## [Unreleased]

Work committed on `preview-0.2` after `v0.3.0` (commits `0639ef6` and `af1a5cc`, 2026-12-15). The commit messages call this `v0.4`, but no release has been cut: `erac --version`, `era --version`, and `edk/edk-release.json` still report `0.3.0`. The release version number is a pending product-owner decision.

### Added
- **Structured error handling:** `try`/`catch`/`finally`, `throw`, and `throws` clauses (previously reserved keywords), with typed catch matching, nested unwinding, and a clean diagnostic plus non-zero exit for uncaught exceptions. `fail` is also a keyword.
- **Error hierarchy (`stdlib/errors/errors.era`, mirrored in `edk/modules/era.base/errors.era`):** `Error`, `Exception`, `RuntimeError`, `InvalidArgumentError`, `NullReferenceError`, `IndexOutOfBoundsError`, `ArithmeticError`, `StateError`, `IOError`, `NotFoundError`, `TimeoutError`, `ParseError`, and `SpaceError`.
- **Types:** `byte`, `short`, and `char` primitives (with char literals) alongside the existing `int`, `long`, `float`, `double`, `bool`, and `void`; `Number`, `BigInt`, and `BigDecimal` in `stdlib/types/types.era`.
- **`.erab v1.4` and `v1.5`:** reader, writer, and validator support for the new type/error constructs (`v1.4`) and Space syscalls (`v1.5`); `v1.0`–`v1.3` modules remain loadable.
- **Space subsystem, Phase 1** (per [SPACE_SUBSYSTEM_DECISION_2026-12-14.md](docs/decisions/SPACE_SUBSYSTEM_DECISION_2026-12-14.md)): `era load <name> to Space`, `era unload <name> from Space`, and `era space list|search|info|update|sync|doctor|clean|init`; `era.space.json` manifests and `era.space.lock` lockfiles with SHA-256 verification; `ModuleLoader` resolution of Space exports; Space syscalls `79..84`; `GcHeap` external-handle finalization; and the `space.echo` reference Space. Implementation lives in `loader/SpaceCli.cs`, `loader/SpaceManager.cs`, `loader/SpaceManifest.cs`, and `loader/SpaceBridge.cs`.
- **Space Phase 2 Spaces** (`spaces/num.numpy`, `spaces/data.pandas`, `spaces/viz.matplotlib`): pure-ERA facades using the in-process `inproc_reference` adapter. They are ERA reimplementations of a small subset of array, table, and plotting functionality; they do not wrap or depend on NumPy, pandas, or matplotlib.
- **Planning documents:** `StdLib.md` (standard library and Space blueprint) and `LIBARIES_PLANNED.md` (planned library catalogue), since moved to `docs/plans/STDLIB_BLUEPRINT.md` and `docs/plans/NEBULA_CATALOGUE.md`. These are plans, not implemented features.
- **Examples:** `examples/types_and_errors.era`, `examples/big_numbers.era`, `examples/space_echo_demo.era`, and `examples/space_datascience_demo.era`.
- **Tests:** `tests/m1/TypesAndErrorsTests.cs`, `tests/m1/SpaceTests.cs`, and `tests/m1/SpacePhase2Tests.cs`.
- **Beginner loop forms** (per [LOOP_SYNTAX_DECISION_2026-12-16.md](docs/decisions/LOOP_SYNTAX_DECISION_2026-12-16.md)): counting loops `loop [int] i from a to|until b [step s]` and `loop from [int] i = a to|until b [step s]`; `loop each [Type] x in list`; `loop while cond`; `while cond`; and `for` with or without parentheses. All forms are lowered in the parser to the existing loop, so bytecode and the VM are unchanged. Tests: `tests/m1/LoopSyntaxTests.cs`.
- **Runtime diagnostics (`.erab v1.6`):** per-function bytecode line tables and readable VM runtime errors showing `file:line`, the source line, the values involved, the call stack, and a beginner hint (index out of range, division/modulo by zero, null reference, stack overflow, step limit). `.erab v1.0`–`v1.5` modules still load and keep their earlier messages. Tests: `tests/m1/RuntimeErrorTests.cs`.
- **Guardian v1 (`erac`):** a warning severity and deterministic compile-time checks (unreachable code, `loop true` with no exit, unused locals as warnings; literal divide/modulo by zero and negative literal list `get` as errors), plain-language diagnostics with hints, `erac --strict` (warnings fail the build), and `erac --check` (check without writing bytecode). Per [GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md](docs/decisions/GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md). Tests: `tests/m1/GuardianTests.cs`.
- **VS Code extension:** packaged as a Marketplace-ready `era-language-ude-0.3.0.vsix` (not published) that starts the EDK-bundled `era-lsp` launcher, found through the `era.edkPath` setting, then `ERA_EDK_DIR`, then `PATH`; adds `README.md`, `CHANGELOG.md`, `LICENSE`, and `.vscodeignore`. `scripts/package.ps1` and `scripts/package.sh` now build and ship `era-lsp`. Tests: `ude/vscode/test/edkDiscovery.test.js` and `ude/vscode/test/edkLspSmoke.js`.
- **C runtime, phase P0** (`runtime/c/`, per [C_RUNTIME_PROPOSAL_2026-12-20.md](docs/decisions/C_RUNTIME_PROPOSAL_2026-12-20.md)): a C11 `.erab` `v1.0`–`v1.6` reader and validator, the `era-c validate` and `era-c dump` commands, a written dump format (`DUMP_FORMAT.md`), and unit tests. It only loads and checks files; it does not run programs, and `era` still uses the C# VM.
- **C and C# comparison** (`runtime/c/`): a check that both loaders accept, dump, and reject the same files, a 295-file test corpus, an AFL++ fuzzing harness, and the GitHub Actions workflows `c-runtime.yml` and `c-runtime-compare.yml`. The comparison also runs when `bytecode/` or the C# loader changes.
- **Validator hardening:** widened `ErabValidator` CFG step-guard counter from `int` to `ulong` to prevent overflow skipping register checks on maximum-size functions, and added per-argument bounds checking inside `SYSCALL` validation so malformed syscalls report `ERAB_REG_OUT_OF_BOUNDS` instead of throwing `IndexOutOfRangeException`. Tests: `tests/m1/AdversarialM2Tests.cs`.
- **OOP Phase A & `.erab v1.7`** (per [OOP_PROPOSAL_2026-12-20.md](docs/decisions/OOP_PROPOSAL_2026-12-20.md)): `public`/`private`/`protected` visibility on fields, constructors, methods, and static fields (default public); `interface` and multi-interface `implements` with compile-time signature verification and synthesized runtime dispatch; `enum` (singleton factory access, `.name`, `.ordinal`, `.values()`, ordinal `==`/`!=`, `toString()`, `equals()`, `hash()`); contextual `is`/`as` type checks and checked casts; default/custom `toString()`/`equals()`/`hash()` (custom `toString()` used by `print` and `String + obj`); and `.erab v1.7` opcodes `ISTYPE` (`0x59`) and `CASTTYPE` (`0x5A`). Tests: `tests/m1/OopPhaseATests.cs`.
- **Guardian v2 & LSP diagnostics** (per [GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md](docs/decisions/GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md)): added `possibly-null`, `possible-division-by-zero`, and `possible-list-out-of-range` warning checks with simple `if x != null` / `if d != 0` narrowing; `// guardian: ignore <check-name>` inline/previous-line suppression for warnings only (never errors); `era check [--strict] <file.era>` and `era watch [--strict] [--once] <file.era>` CLI commands; LSP warning severity (`severity: 2`) with `code` and hints in `ude/core/EraWorkspaceService.cs` and `ude/lsp/LspServer.cs`; and updated syntax keywords in `ude/desktop/SyntaxHighlighter.cs` and `ude/vscode/syntaxes/era.tmLanguage.json`. Tests: `tests/m1/GuardianV2Tests.cs`.
- **C runtime, phase P1 (source written; Linux CI pending)** (`runtime/c/`, per [C_RUNTIME_PROPOSAL_2026-12-20.md](docs/decisions/C_RUNTIME_PROPOSAL_2026-12-20.md)): updated the C11 reader and validator for `.erab v1.7` (`ISTYPE`, `CASTTYPE`); added a non-moving mark-sweep GC (`include/era/gc.h`, `src/gc.c`) with iterative BFS marking, stress mode, heap verifier, and byte accounting; added a C11 bytecode interpreter (`include/era/vm.h`, `src/vm.c`) covering opcodes `0x00`–`0x5A`, exception unwinding, line-number error formatting, and core syscalls; added `era-c run [--gc-stress] [--verify-heap] [--max-steps N] <file.erab>`; added `tests/test_vm_gc.c` and `tools/differential_vm.ps1`. Not yet compiled or run on Linux CI (kept local until push).
- **OOP Phase B (inheritance)** (per [OOP_PROPOSAL_2026-12-20.md](docs/decisions/OOP_PROPOSAL_2026-12-20.md)): single inheritance via `extends`, required `override` modifier, `super using ...` / `super(...)` constructor calls, `super.method(...)` base calls, `abstract type` / `abstract function`, `final type` / `final function`, `protected` visibility inside subclasses, cycle detection, synthesized virtual dispatch on `.erab v1.7`, subclass-aware `is`/`as`, and updated desktop UDE & VS Code syntax highlighters. Tests: `tests/m1/OopPhaseBTests.cs`.
- **C runtime P1 core syscalls** (`runtime/c/src/vm.c`, Linux CI pending): implemented 22 additional syscalls (`10..14` file I/O, `31` join, `36..46` string helpers & strict parsers, `49` sleep, `50..51` UTC ISO/part time, `52` isDir, `63` hex) with POSIX guards and strict C11 static auditing.
- **Docs and examples:** added `examples/oop_showcase.era` and documented OOP Phases A/B and Guardian v2 (`era check`, `era watch`, `// guardian: ignore`) in `docs/LANGUAGE_REFERENCE.md`, `docs/BEGINNERS_GUIDE.md`, and `website/learn.html`.
- **Documentation:** `CONTRIBUTING.md`, `SECURITY.md` (contact details still to be filled in by the product owner), and `docs/LANGUAGE_REFERENCE.md` with runnable snippets.

### Changed
- **Cosmos / Nebula / Star rename** (per [COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md](docs/decisions/COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md)): the Space package subsystem is now Cosmos (environment), Nebula (package), and Star (module). Commands are `era load <name>`, `era unload <name>`, and `era cosmos list|search|info|update|sync|doctor|clean|init|migrate`; files are `nebulae/`, `nebula.json` (with `"stars"`), `era.cosmos.json`, `era.cosmos.lock`, and `.era/cosmos/index.json`; also `ERA_COSMOS_HOME`, `--allow-nebulae`, the `nebula-abi-1` tag, `NebulaError`, and syscalls `NebulaOpen`–`NebulaAvailable` (same IDs `79..84`). C# classes are now `CosmosCli`, `CosmosManager`, `NebulaManifest`, and `NebulaBridge`. For one release the old Space commands, file names, `ERA_SPACE_HOME`, `--allow-spaces`, `space-abi-1`, and `SpaceError` keep working with a note, and `.erab` files built before the rename still run. Old file names and keys are reported together on one note line.
- **`era cosmos migrate`** renames a project's old Space files and keys to the new names (`--dry-run` shows the plan) and refuses to overwrite a file that already exists.
- **`NebulaError` and `SpaceError`** catch each other and can be assigned to each other for one release, following the existing `RuntimeError` rule. Nebula failures now report the kind `"NebulaError"`.
- **Examples and tests renamed:** `examples/nebula_echo_demo.era`, `examples/nebula_datascience_demo.era`, `tests/m1/CosmosTests.cs`, and `tests/m1/NebulaPhase2Tests.cs`.
- **Website:** `learn.html` has a packages section with a Cosmos/Nebula/Star table next to pip, npm, and Maven.
- **Website redesign:** `index.html`, `download.html`, and `learn.html` use a cream (`#F3EEE3`), black (`#111111`), and burnt orange (`#D9541E`) theme with full-width layout, large headlines, tinted cards, and a shared `site.js` that fades sections in on scroll (skipped for reduced motion; content stays visible without JavaScript). Still plain HTML/CSS with no build step and no external requests. Checked by hand in a browser at desktop and phone widths.
- **UDE desktop redesign** (`ude/desktop/`): a simpler, quieter window. The hover-to-reveal menu, toolbar dropdowns, theme dropdown and footer panel buttons are gone. In their place: an always-visible menu bar (File, Edit, View, Run, Help); one search box for files, templates and commands (`Ctrl+P`); **Check**, **Build** and **Run** buttons; a sun/moon theme toggle; a left rail with icons and labels (Files, Outline, EDK, Starters, Output, Keys) instead of two-letter codes; flat editor tabs with a lock icon for read-only EDK files; a breadcrumb above the editor; and a status bar whose single indicator (*No problems*, *2 problems*, *Read-only*, *Run succeeded*) opens the Problems panel. Problems show the message, phase and line. New: a keyboard shortcuts sheet (`F1`), `Ctrl+=`/`Ctrl+-`/`Ctrl+0` zoom, themed scrollbars, tooltips and list rows, folder icons in the file tree, and a title bar that follows the dark/light theme on Windows 10 20H1+ and Windows 11. The bottom panel now opens on its own only when problems first appear, not on every re-check. New colors modelled on the IntelliJ "New UI" layout (lighter tool chrome, darker editor, one accent) but in ERA's own warm graphite and burnt-orange, with an IntelliJ-style project widget in the top bar and an underline on the active tab; the default syntax themes are renamed *ERA Ember* (dark) and *ERA Paper* (light) and recolored. The **Files** panel no longer lists the read-only `edk/`, `stdlib/` and `nebulae/` folders at the workspace root, nor an *External Libraries* node; the EDK stays browsable, read-only, in the **EDK** panel. Shortcuts and compiler behaviour are unchanged. Checked with `ude/tests/run_ude_tests.ps1` (13/13) and by rendering the window in dark and light themes.
- **Breaking:** `for` and `while` are now reserved keywords and can no longer be variable or function names.
- **Breaking:** in range arguments such as `Stream.range(1 to 10)`, `to` now includes the end (1..10). Use `until` for the old behaviour (`Stream.range(0 until list.size)`).
- **Website:** replaced the dark landing page with a clean, light, plain HTML/CSS site: `website/index.html`, `download.html`, `learn.html`, and `styles.css`, with no build step and no external requests. The earlier Vite/React work is kept on the `website-react-wip` branch.

### Fixed
- `ModuleLoader` now resolves transitive `use` imports from Space facades.

### Verification
- `tests\m1\run_tests.ps1` on Windows (PowerShell `Add-Type` route), 2026-12-15: **139 passed, 0 failed, 139 total**.
- After the loop-syntax work, 2026-12-20: `tests\m1\run_tests.ps1` **144 passed, 0 failed, 144 total**; `ude\tests\run_ude_tests.ps1` **13 passed, 0 failed, 13 total**.
- After merging the swarm wave 1 branches (`swarm/docs`, `swarm/vscode`, `swarm/errors`, `swarm/guardian`), 2026-12-21: `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`; `tests\m1\run_tests.ps1` **161 passed, 0 failed, 161 total**; `ude\tests\run_ude_tests.ps1` **13 passed, 0 failed, 13 total**. The `.vsix` was packaged and smoke-tested on the `swarm/vscode` branch, not re-packaged after the merge.
- After merging `swarm/cosmos` and the follow-up fixes (one combined migrate note; `era load` docs), 2026-12-21: `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`; `tests\m1\run_tests.ps1` **165 passed, 0 failed, 165 total**; `ude\tests\run_ude_tests.ps1` **13 passed, 0 failed, 13 total**. Old commands, `era cosmos migrate` (including refuse-to-overwrite) and the website example were also run by hand.
- `dotnet build Era.sln --configuration Release`, 2026-12-15: `0 Warning(s), 0 Error(s)`.
- GitHub Actions "ERA Linux CI" on `ubuntu-latest` for `preview-0.2` at `29a1568`, 2026-12-21 ([run 50856509502](https://github.com/era-eco/era/actions/runs/50856509502)): `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`; M1 suite **165 passed, 0 failed, 165 total**; CLI/packaging and benchmark smoke checks passed.
- C runtime P0 on GitHub Actions, 2026-12-21: ctest passed 3 of 3 in both the Release and the sanitizer build ([run 50971932217](https://github.com/era-eco/era/actions/runs/50971932217)); C and C# agreed on all 295 test files, 177 good and 118 bad ([run 50971932250](https://github.com/era-eco/era/actions/runs/50971932250)); 60 minutes of fuzzing, about 1.4 million runs, had no crash or hang ([run 50976352468](https://github.com/era-eco/era/actions/runs/50976352468)). Those runs used the swarm branches, before the test files were rebuilt with repository-relative source paths. On the merged `preview-0.2` at `85a89a7`, 2026-12-22: ctest passed 3 of 3 in both builds ([run 50991978338](https://github.com/era-eco/era/actions/runs/50991978338)); C and C# agreed on all 295 rebuilt test files ([run 50991978281](https://github.com/era-eco/era/actions/runs/50991978281)); "ERA Linux CI" had 0 warnings, 0 errors, and 165 of 165 M1 tests passed ([run 50991978269](https://github.com/era-eco/era/actions/runs/50991978269)). The 1-hour fuzz run was not repeated, because the C code did not change.
- After merging the C runtime, 2026-12-22, on Windows: `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`; the M1 suite **165 passed, 0 failed, 165 total** (the same tests as `tests\m1\run_tests.ps1`, split across 8 processes); `ude\tests\run_ude_tests.ps1` **13 passed, 0 failed, 13 total**.
- After the validator fixes, OOP Phase A (`.erab v1.7`), Guardian v2 & LSP, and C runtime P1 source updates, 2026-12-27, on Windows: `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`; `tests\m1\run_tests.ps1` **175 passed, 2 failed, 177 total** (the 2 failures were `Pass3ATests.Validator_CfgAdversarialRejections` and `RuntimeErrorTests.V16_Validator_And_Reader_RejectCorruptLineTables`, which hardcoded `MinorVersion = 7` as unsupported — updated to `8`, after which both passed via `.\check.cmd`); `ude\tests\run_ude_tests.ps1` **13 passed, 0 failed, 13 total**; `.\era.cmd check examples\hello_era.era` and `.\era.cmd watch --once examples\hello_era.era` exited `0`.
- After OOP Phase B, C runtime P1 core syscalls, and docs/examples updates, 2026-12-27, on Windows: `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`; `.\check.cmd OopPhase` **8 passed, 0 failed, 8 total**; `.\check.cmd V02SyntaxAndTypesTests` **13 passed, 0 failed, 13 total**; `ude\tests\run_ude_tests.ps1` **13 passed, 0 failed, 13 total**; `.\era.cmd run examples\oop_showcase.era` and `.\era.cmd check --strict examples\oop_showcase.era` exited `0`. (The full M1 suite was not re-run after Phase B; it passed 175/177 before Phase B with the 2 hardcoded-version tests updated and re-verified.)
- Not verified for this work: release packaging, and Linux GCC/ASan/UBSan/ctest/differential VM checks for the `.erab v1.7` and C runtime P1 changes (not pushed to GitHub Actions).

### Known limitations
- `era load <name>` without `--from` finds the bundled Nebulae only from a folder inside the ERA repository or with `ERA_ROOT` set to it. The EDK zip does not include `nebulae/` yet, and there is no online catalogue.
- Compiled `.erab v1.6` files store the full path of each source file (used for runtime error locations), so they reveal the folder they were built in.
- The C comparison corpus does not yet use 13 of the 89 instructions (mostly 32-bit float arithmetic and comparisons), the 2 new `.erab v1.7` instructions (`ISTYPE`, `CASTTYPE`), or 4 of the 85 system calls in its good files.
- `match` and generic constraints (OOP Phase C), `async`/`await`, and `with` remain reserved future keywords (plus `class`, `Class`, `package`, `import`, `own`, `move`, `borrow`).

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
