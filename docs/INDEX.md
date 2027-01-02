# ERA Repository & Documentation Index (`docs/INDEX.md`)

Single organized map of ERA (`main` / EDK `0.3.0`, `.erab v1.7`).

## Live Site & Releases
- **[era.aisdop.tech](https://era.aisdop.tech)** — official ERA website (hosted on Vercel)
- **[Download ERA (`0.3.0` beta)](https://era.aisdop.tech/download.html)** — Windows, macOS (Apple Silicon), Linux x64, and VS Code extension
- **[Cosmos Hub](https://era.aisdop.tech/hub.html)** — browse all 21 published Nebulae & 9 planned entries
- **[ERA Forge Starter](https://era.aisdop.tech/forge.html)** — browser project generator with Docker starter files
- **[Learn ERA](https://era.aisdop.tech/learn.html)** · **[Web Docs](https://era.aisdop.tech/docs.html)**
- **[GitHub Release `beta-0.3.0`](https://github.com/era-eco/era/releases/tag/beta-0.3.0)** · **[Cosmos Central Releases](https://github.com/era-eco/cosmos-central/releases)**

## Start Here
- [README.md](../README.md) — overview, quickstart, build/test commands
- [Next_Plan.md](../Next_Plan.md) — active roadmap, verification status, release readiness
- [CHANGELOG.md](../CHANGELOG.md) — release history & development changes
- [AGENTS.md](../AGENTS.md) — engineering governance & constraints
- [SECURITY.md](../SECURITY.md) — vulnerability reporting & SLAs
- [CONTRIBUTING.md](../CONTRIBUTING.md) — contribution workflow

## Guides for Developers
- [BEGINNERS_GUIDE.md](BEGINNERS_GUIDE.md) — zero-to-hero tutorial (`erac hello.era` → `era hello`, project import aliases)
- [LANGUAGE_REFERENCE.md](LANGUAGE_REFERENCE.md) — syntax, types, OOP, error handling, Guardian checks
- [STDLIB_REFERENCE.md](STDLIB_REFERENCE.md) — core `stdlib/` & EDK API reference
- [INSTALL_EDK.md](INSTALL_EDK.md) — Windows/macOS/Linux installation & `ERA_EDK_DIR` setup
- [ARCHITECTURE_INCH_BY_INCH.md](ARCHITECTURE_INCH_BY_INCH.md) — full trace from `.era` source to `.erab` execution
- [COSMOS_CENTRAL_PUBLISH_GUIDE.md](COSMOS_CENTRAL_PUBLISH_GUIDE.md) — packing & publishing Nebulae (`era-eco/cosmos-central`)
- [Trial Guide](../examples/trial/TRIAL_GUIDE.md) — Stage A (`n=5`) / Stage B (`n=20`) CSV report trial

## Active Plans & Proposals (`docs/plans/`)
- [STDLIB_SURFACE_2026-12-31.md](plans/STDLIB_SURFACE_2026-12-31.md) — complete 27-file / 80-type / 684-function inventory
- [STDLIB_API_DESIGN.md](plans/STDLIB_API_DESIGN.md) — full stdlib architectural design (`Batches 1–3` implemented locally)
- [STDLIB_BATCH4_PLAN_2026-12-31.md](plans/STDLIB_BATCH4_PLAN_2026-12-31.md) — Option A (`era sdk`) + syscall-gated roadmap
- [STDLIB_BLUEPRINT.md](plans/STDLIB_BLUEPRINT.md) — long-term stdlib wave blueprint
- [NEBULA_CATALOGUE.md](plans/NEBULA_CATALOGUE.md) — planned ecosystem packages grouped by adapter mode
- [NAMESPACE_ALIASES_PROPOSAL_2026-12-31.md](plans/NAMESPACE_ALIASES_PROPOSAL_2026-12-31.md) — `pd.fromCsv(...)` proposal
- [FORGE_BUNDLE_PROPOSAL_2026-12-31.md](plans/FORGE_BUNDLE_PROPOSAL_2026-12-31.md) — `.forge` single-file bundle proposal

## Accepted Decisions & Reviews (`docs/decisions/`)
- [DECISIONS.md](decisions/DECISIONS.md) — master decision register
- [ERA_ENGINEERING_REVIEW_2026-12-30.md](decisions/ERA_ENGINEERING_REVIEW_2026-12-30.md) — senior review & beta scope
- [ERA_HYBRID_RUNTIME_PROPOSAL_2026-12-31.md](decisions/ERA_HYBRID_RUNTIME_PROPOSAL_2026-12-31.md) — Rust / C / ERA architecture (R0 green; R1–R6 proposed)
- [SPACE_COSMOS_DIRECTORY_LAYOUT_DECISION_2026-12-29.md](decisions/SPACE_COSMOS_DIRECTORY_LAYOUT_DECISION_2026-12-29.md) — `.space/cosmos/` layout
- [ICA_AND_FORGE_DIRECTION_2026-12-29.md](decisions/ICA_AND_FORGE_DIRECTION_2026-12-29.md) — open ICA & ERA Forge direction
- [RELEASE_1_0_PLAN_2026-12-27.md](decisions/RELEASE_1_0_PLAN_2026-12-27.md) — ERA `1.0.0` gates & signing plan

## Framework & ICA (`Framework/`)
- [Framework/README.md](../Framework/README.md) — overview
- [Framework/ICA.md](../Framework/ICA.md) — open `ica/0.1` intent contract spec draft (+ stateless demo [examples/ica_stateless_demo.era](../examples/ica_stateless_demo.era))
- [Framework/FORGE.md](../Framework/FORGE.md) — two-layer schema regeneration design
- [Framework/cosmos_central_and_era_forge_plan.md](../Framework/cosmos_central_and_era_forge_plan.md) — joint roadmap

## Repository Directories
| Path | Purpose |
|---|---|
| `compiler/m1/`, `bytecode/`, `loader/`, `vm/`, `gc/` | C# 5 compiler (`erac`), `.erab v1.7` format, Cosmos loader, managed VM (`era`) |
| `runtime/c/` | C11 native runtime (`era-c`), generational GC, isolates, OpenBLAS `num.numpy`, corpus & fuzzing |
| `edk/` | Core EDK modules (`era.base`, `era.data`, `era.logging`, `era.security`, `era.compiler`) |
| `stdlib/` | Core + 9 standalone pure-ERA modules (`cli`, `graph`, `itertools`, `matrix`, `path`, `stats`, `test`, `text`, `validate`) |
| `nebulae/` | 21 local Nebulae (9 non-experimental, 12 experimental pure-ERA subsets) |
| `ude/` | WPF desktop IDE, stdio LSP server, VS Code extension |
| `website/` | Static HTML/CSS site (`index`, `hub`, `forge`, `download`, `learn`, `docs`) |
| `examples/` | Runnable demos & private trial kit (`examples/trial/`, `examples/ica_stateless_demo.era`) |
| `tests/` | M1 C# test suite (`tests/m1/`) & Forge starter tests (`tests/forge/`) |
| `scripts/` | Packagers (`package.{ps1,sh}`), installers, `sync-nebula-catalog.js`, `pack-nebula.ps1`, verifiers |
| `benchmarks/` | 6-workload VM benchmark suite |
| `archive/` | Retired prototypes kept for traceability (`Framework/backend/framework.era`) |
