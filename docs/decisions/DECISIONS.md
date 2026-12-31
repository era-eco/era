# Decision Register

Record decisions here with date, status, context, options, consequences, and approver. A proposal is not an accepted decision.

## Hybrid runtime reference behavior (2026-12-31)

**Accepted by the AISDOP product owner for R0 only.** Both readers support bytecode v1.7 but the shared positive corpus stopped at v1.6. Establish agreement between the two existing implementations before considering a third. R0 covers the [format contract](../../runtime/c/DUMP_FORMAT.md), reproducible fixtures, validation and execution comparisons, and correcting the C cast diagnostic to match the managed VM.

**R1–R6 remain proposals.** The [architecture proposal](ERA_HYBRID_RUNTIME_PROPOSAL_2026-12-31.md) grants no authority to add Rust, change the compiler or native ABI, switch defaults or ship a release. [D7](C_RUNTIME_PROPOSAL_2026-12-20.md) keeps `erac` in C#. See the [verification record](../../Next_Plan.md#r0-verification) for remaining native checks.

## ERA Router and project imports (2026-12-30)

**Accepted by the product owner in chat.** Use ERA's own name for the routing Nebula. `web.router` (`era load router`, `use Router`) supersedes the unpublished `web.fastapi` name in the [December 29 inventory](SPACE_COSMOS_DIRECTORY_LAYOUT_DECISION_2026-12-29.md). The ERA implementation dispatches requests in process. It has no Python dependency or network listener. Existing local experiments should reload the new package and replace `FastAPI` and `FastAPIApp` with `Router` and `RouterApp`.

**Requested workflow.** `era load pandas as pd` makes `use pd` available across the project. Cosmos stores the mapping in the existing project manifest and rebuilds it during sync. Exported type names stay intact. This leaves the language grammar and the proposed domain layout unchanged. [Usage and limitations](../../Next_Plan.md#phase-2--project-imports-and-proposed-domain-layout).

## ICA and ERA Forge direction (2026-12-29)

**Accepted direction.** [AISDOP ICA and ERA Forge](ICA_AND_FORGE_DIRECTION_2026-12-29.md). ICA is an open specification usable independently of Forge. ERA is the first priority for the reference implementation and Forge target. Detailed designs remain proposals.

## Accepted product constraints (2026-11-24)

- **Owner/product:** AISDOP owns ERA as a product.
- **Beta target:** Public beta target is January 1, 2027.
- **Domain:** `era.aisdop.tech` is the product domain.
- **Frontend hosting:** Vercel; keep ERA separate from existing `gokulprasath.aisdop.tech` project.
- **Backend direction:** Separately hosted Dockerized backend; local server and HTTPS support are planning requirements.
- **Compiler independence:** LLVM is not a required dependency.
- **Operating cadence:** Daily development work; weekly LinkedIn engineering updates focused on meaningful work and lessons.
- **Subscription:** One paid subscription planned; coding agent selection remains open.

## Accepted architecture and language pivot (2026-12-11)

- **Decision:** [ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md](ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md) (approved `implementation_plan.md`).
- **Supersedes:** [READABLE_LANGUAGE_AOT_DIRECTION_2026-11-30.md](READABLE_LANGUAGE_AOT_DIRECTION_2026-11-30.md).
- **Summary:** Retire `fn`/`let`/`as`/`->` syntax; standardize `type` (classes), `function ... using ... and ...`, implicit typed locals (`x = expr;`), folder modules (`\service\service.era`), static compile-time type inference, `.ern` ERA Native Code, and the ERA Runtime Environment (ERE) loading types at startup and converting `.ern` to native x64 machine code without LLVM.

## Accepted Local UDE Architecture (2026-12-12)

- **Decision:** [UDE_LOCAL_ARCHITECTURE_2026-12-12.md](UDE_LOCAL_ARCHITECTURE_2026-12-12.md) (approved `ude_ide_plan.md`).
- **Summary:** Build a 100% local ERA UDE (`ude/core/`, `ude/desktop/` WPF IDE via `ude.cmd`, and `ude/lsp/` + `ude/vscode/` thin LSP client) isolated under `ude/` for simultaneous development alongside Milestone 2+ (`compiler/`, `bytecode/`, `loader/`, `vm/`, `gc/`), keeping `era.aisdop.tech` separate.

## Accepted Milestone 2 & Toolchain Decision (2026-12-12)

- **Decision:** [MILESTONE_2_AND_TOOLCHAIN_DECISION_2026-12-12.md](MILESTONE_2_AND_TOOLCHAIN_DECISION_2026-12-12.md) (`Proposal Accepted` by Product Owner).
- **Reconciles:** Selects **Option 2a** to advance **`.erab` v1.0 / EVM** (`compiler/m1/`, `bytecode/`, `loader/`, `vm/`, `ude/`) as the active Milestone 2 pipeline, superseding the `.ern`/ERE runtime execution track in [ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md](ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md) for Milestone 2 while deferring `stage0`/stdlib/`Framework` convergence to Milestone 3+.
- **Summary (`B1 + 2a + A1-Core + C1`):** Stay on C# 5 / `.NET 4.0` (`csc.exe` + PowerShell `Add-Type`); scope Milestone 2 to `.erab` v1.0 (`0x00..0x0B`) reader/writer/validator/VM hardening (`A1-Core`); keep Local UDE at Phase 1 maintenance (`C1`); preserve `Language -> EDK -> Framework/` sequencing.

## Accepted Milestone 3 Decision (2026-12-12)

- **Decision:** [MILESTONE_3_DECISION_2026-12-12.md](MILESTONE_3_DECISION_2026-12-12.md) (approved `milestone_3_plan.md`).
- **Summary (`Option 1: Pass 3A -> Pass 3B`):** Deliver control flow (`if`/`else`/`loop`/`break`/`continue`, `boolean`, `&&`/`||`/`!`, comparisons, `%`, `++`/`--`, CFG verifier) and heap-allocated reference types (`string`, `List<T>`, `type` objects/constructors/methods, `null`, `.erab` v1.1 `ParamKinds` + `ErabTypeDesc`, and iterative BFS Mark-and-Sweep GC in `gc/GcHeap.cs`), keeping `.erab` v1.0 backwards compatibility and deferring `use` module linking / `stdlib/` convergence and UDE Phase 2 to Milestone 4.

### Milestone 4 — `use` Module System, From-Scratch `stdlib/`, Optimizer & Profiler (Accepted)

- **Decision doc:** [MILESTONE_4_DECISION_2026-12-12.md](MILESTONE_4_DECISION_2026-12-12.md)
- **Summary (`Pass 4A -> Pass 4B -> Pass 4C`):** Added `use` module resolution, `static`/`const` members, generic types/methods, lambdas/closures, `.erab` v1.2 opcodes (`0x28..0x2B`) + `SignatureEntry`, cleared legacy `stdlib/*.md` and implemented `System`/`Math`/`Io`/`Collections`/`Stream` in `.era` over VM syscalls `0..31`, and added resolved-AST + peephole `BytecodeOptimizer` plus `VmProfiler` (`era [--profile] <file>`).

### ERA `v0.2.0` — Java-Width Type System, Beginner Ergonomics, `.erab v1.3` & Java-Parity Stdlib (Accepted)

- **Decision doc:** [LANGUAGE_V0_2_DECISION_2026-12-13.md](LANGUAGE_V0_2_DECISION_2026-12-13.md)
- **Summary:** Implemented `int`/`long`/`float`/`double`/`bool`/`String` + wrapper aliases (`Integer`, `Long`, `Float`, `Double`, `Boolean`), contextual `of` generics (`List of String`, `Map of Integer and String`), `Collections` polymorphic wrappers, `function main` inside any `type`, constructor parameter inference, `.erab v1.3` opcodes (`0x2C..0x56`) + syscalls (`32..63`), Java-parity pure-ERA `stdlib/` expansion (`Time`/`DateTime`, `Map`/`Set`/`Deque`/`Scanner`/`Convert`), full beginner/stdlib/architecture docs (`docs/BEGINNERS_GUIDE.md`, `docs/STDLIB_REFERENCE.md`, `docs/ARCHITECTURE_INCH_BY_INCH.md`), and pure-ERA Python-inspired data/AI roadmap (`Vector`, `Matrix`, `Table`, `Csv`, `Json`, `Http`, `Ai`). Verified `116/116` M1 tests, `8/8` UDE tests, `dotnet build Era.sln` (`0` warnings/errors), and standalone `scripts/package.ps1` smoke examples (`program.era`, `hello_era.era`, `stdlib_showcase.era`).

### Modular "Space" Subsystem & Core-vs-Space Library Boundary (Accepted)

- **Decision doc:** [SPACE_SUBSYSTEM_DECISION_2026-12-14.md](SPACE_SUBSYSTEM_DECISION_2026-12-14.md)
- **Summary:** Kept core `erac`/`era`/`stdlib/`/`era.base` lightweight and 100% pure ERA while isolating heavy numerical, DataFrame, visualization, ML, DL, LLM/RAG, vision, audio, graph, geo, Bayesian, RL, and MLOps libraries inside on-demand versioned **Spaces** (`era load <name> to Space`, `era space ...`). Approved local/offline + GitHub Releases installs first (followed by `era.aisdop.tech/spaces/catalog.json`), self-contained `native_ffi`/`local_runtime`/`service` adapters as the production standard (temporary prototyping bridges flagged non-default only), minimal hooks (`ModuleLoader.ProbeSpaceModules`, 6 generic `.erab v1.5` Space syscalls `79..84`, `GcHeap` external handle finalization, `SpaceError`), production reliability gates (`--frozen`, capability allowlists, isolation, code-signing readiness, `era space doctor --json`), and execution order: **Space Phase 1 first**, followed by **Wave 1 pure-ERA `stdlib/`**.

## Explicitly open

Deferred to **post-1.0** by [RELEASE_1_0_PLAN_2026-12-27.md](RELEASE_1_0_PLAN_2026-12-27.md): native machine-code JIT/AOT backend design (`Pass 4D`), Linux/Docker target emitter, UDE Phase 2 feature scope, backend cloud host selection, Assistant Nebula model (`G4`, targeted for `v1.1`), and post-v0.1 arbitrary-precision `BigInt` promotion rules. Coding-agent subscription selection remains open outside `1.0.0` release gates.

## Accepted beginner loop syntax (2026-12-16)

- **Decision:** [LOOP_SYNTAX_DECISION_2026-12-16.md](LOOP_SYNTAX_DECISION_2026-12-16.md) (approved by the product owner in chat, 2026-12-16).
- **Summary:** Add English-style counting loops (`from ... to|until ... [step]`, both word orders), `loop each`, `loop while`, `while`, and `for` (with or without parentheses), keeping the existing `loop` forms. `to` includes the end and `until` excludes it everywhere, which changes `Stream.range(a to b)`. `for` and `while` become reserved keywords.

## Proposals and decisions of 2026-12-20

- **C runtime (Accepted):** [C_RUNTIME_PROPOSAL_2026-12-20.md](C_RUNTIME_PROPOSAL_2026-12-20.md). Replace the C# VM with a C11/GCC runtime using isolates, nursery bump allocation, and a generational GC; `.erab` stays the contract. D1–D7 accepted as recommended; D5: signed development builds plus Linux CI. **Status (2026-12-27):** P0–P1 (`.erab v1.7` loader/validator, mark-sweep VM, 131 exact + 43 error-exit, 0 failed across 177 corpus files) and standalone P2 (`gc_gen.c`), P4 (`isolate.c`, TSan-clean), and P5 (`era_nebula.h`, `dlpack_lite.h`, `echo_native.c`, syscalls `79..84`) have landed and pass Linux CI (`ffe59f5`). Remaining: wire `gc_gen` into live `vm.c`, hit P3 `≥5.00x` median (currently `~4.63x`, up to `8.06x`), switch default `era`, wrap a real external C/C++ library, and run the 60-minute P1–P5 fuzz run.
- **Guardian and adaptive runtime (Accepted):** [GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md](GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md). Deterministic compile-time checks (Guardian), readable runtime errors with source lines, self-tuning memory in the C runtime, and an optional local AI Assistant Nebula kept out of the compile and run path. Details G1–G4 open (G4 model choice pending). **Status (2026-12-27):** `.erab v1.6` readable runtime errors, Guardian v1 & v2 (`erac --check/--strict`, `era check`, `era watch`, `// guardian: ignore`, LSP warning diagnostics), and `--gc-stats` / `era-c gc-bench` have landed; live VM adaptive tuning, `era explain`, and the Assistant Nebula remain pending.
- **Package naming (Accepted):** [COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md](COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md). Rename Space to Cosmos (environment), Nebula (package), and Star (module), with the old names as aliases for one release. N1–N6 accepted as recommended. **Status (2026-12-27):** Implemented on `preview-0.2` (with one-release legacy aliases and `era cosmos migrate`).
- **Object-oriented programming (Accepted):** [OOP_PROPOSAL_2026-12-20.md](OOP_PROPOSAL_2026-12-20.md). Visibility, interfaces, single inheritance, abstract types, enums, and `match`, in phases A → B → C. O1–O7 accepted as recommended. **Status (2026-12-27):** Phases A, B, and C (`.erab v1.7`, `ISTYPE`/`CASTTYPE`, inheritance/virtual dispatch, `match` exhaustiveness, generic `where` constraints, OOP error hierarchy) are implemented on `preview-0.2`.

## Decisions of 2026-12-21

- **Work order before the public beta (Accepted):** [BETA_SEQUENCING_DECISION_2026-12-21.md](BETA_SEQUENCING_DECISION_2026-12-21.md). The C runtime and Cosmos/Nebula/Star first, side by side; then OOP Phase A; then Guardian v2. The product owner sets the release date on 2026-12-30 based on progress.
- **C runtime builds on GitHub Actions (Accepted, product owner in chat, 2026-12-21):** WSL could not be installed on the development machine (`0xc1900401`), so the C runtime is built and tested on GitHub Actions (Linux). The product owner had `era-eco/era` made private before the first push. Swarm workers may push only their own `swarm/<name>` branch to get build results ([wave 2 plan](../plans/SWARM_WAVE_2_2026-12-21.md), [swarm rules](../../.agents/rules/era-swarm.md)).
- **UDE desktop redesign (Accepted, product owner in chat, 2026-12-21):** the product owner asked for the UDE interface to be redesigned to be easy to use, simple, neat and focused on ERA developers. Implemented in `ude/desktop/` only, inside the boundary set by [UDE_LOCAL_ARCHITECTURE_2026-12-12.md](UDE_LOCAL_ARCHITECTURE_2026-12-12.md): always-visible menu bar, a single `Ctrl+P` search, Check/Build/Run in the top bar, a labelled icon rail, flat tabs with a breadcrumb, a bottom panel (Output, Problems, Bytecode, EDK modules), a one-indicator status bar, and an `F1` shortcuts sheet. On review the product owner asked for new colors in the spirit of IntelliJ's New UI but unique to ERA (now warm graphite with the ERA burnt-orange accent; syntax themes *ERA Ember* / *ERA Paper*), and for the read-only `edk/`, `stdlib/` and `nebulae/` folders to be left out of the Files panel, with the EDK kept in its own read-only side panel. No change to the compiler, VM, LSP, VS Code extension or shortcuts. Icons come from the Windows `Segoe Fluent Icons` / `Segoe MDL2 Assets` fonts, so the UDE now assumes Windows 10 or later for its icons.
- **`NebulaError` and `SpaceError` treated as one error for one release (Accepted, product owner in chat, 2026-12-21):** to keep `catch SpaceError` working after the rename in [COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md](COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md), the compiler lets each type catch and be assigned to the other (`compiler/m1/sema/SemanticAnalyzer.Builtins.cs`), the same name-based way `RuntimeError` covers its sub-errors. The VM raises `NebulaError` when the program declares it and falls back to `SpaceError` for `.erab` files built before the rename. Side effect: `getKind()` now returns `"NebulaError"`. The rule goes when the `SpaceError` alias is removed. The swarm worker added it although its brief said to ask first; the product owner accepted it on review.

## Decisions of 2026-12-27

- **ERA 1.0.0 Public Release Plan (Accepted, product owner via `/grill-me`, 2026-12-27):** [RELEASE_1_0_PLAN_2026-12-27.md](RELEASE_1_0_PLAN_2026-12-27.md). Hold `ERA 1.0.0` past Jan 1, 2027 until live `gc_gen`, 60-min P1–P5 AFL++ fuzz, and a real external C/C++ Nebula pass. Dual-track \$0 runtime/signing (C default on Linux/macOS, C# default on Windows until free SignPath Foundation signing after going public). Static Nebula catalog on Vercel (`era.aisdop.tech/nebulae/catalog.json`) + GitHub Releases artifacts. `SECURITY.md` filled (`aimat.aisdop@gmail.com` fallback, 72h / 7d / 90d, fix-forward). Assistant Nebula (`G4`) deferred to `v1.1`; `Pass 4D`, `BigInt` auto-promotion, UDE Phase 2, and backend server hosting deferred to post-1.0.
