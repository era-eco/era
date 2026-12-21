# ERA Modular "Space" Subsystem & Core-vs-Space Library Decision

**Status:** Accepted (Product Owner, 2026-12-14)  
**Date:** 2026-12-14  
**Approver:** Product Owner  
**Extends:** [LANGUAGE_V0_2_DECISION_2026-12-13.md](LANGUAGE_V0_2_DECISION_2026-12-13.md) and [STDLIB_BLUEPRINT.md](../plans/STDLIB_BLUEPRINT.md)

## Context

To deliver ERA's full data, scientific, visualization, ML, DL, LLM/RAG, vision, audio, graph, geo, Bayesian, RL, and MLOps ecosystem ([NEBULA_CATALOGUE.md](../plans/NEBULA_CATALOGUE.md)) without bloating `erac.exe`, `era.exe`, or core `stdlib/`, ERA introduces the modular **Space** subsystem (`era load <name> to Space` / `era space ...`). Heavy compute stacks load on demand outside the core toolchain through thin typed ERA facades and self-contained native/worker/service adapters.

## Accepted Decisions

1. **Registry & Distribution Flow (`Local/GitHub -> Hosted Catalog`):**
   - **Phase 1:** Resolve and install Spaces from **local/offline directories** and **GitHub Releases** archives with mandatory SHA-256 verification and atomic staging/rename.
   - **Next Phase:** Connect the hosted catalog index at `era.aisdop.tech/spaces/catalog.json` once offline installs, lockfile resolution, and checksum verification are proven reliable.
2. **Runtime Bridge Policy (`Self-Contained First`):**
   - **Production Standard:** Heavy Spaces execute via self-contained native C-ABI binaries (`native_ffi`), isolated out-of-process worker binaries (`local_runtime`), or explicit HTTP/gRPC endpoints (`service`) so end users never need Python installed.
   - **Prototyping Shortcut Only:** Temporary local-worker bridges are permitted **only** as explicitly marked experimental shortcuts (`--experimental` / non-default) and are rejected under strict production mode (`--no-experimental`).
3. **Core vs. Space Library Boundary & Minimal Hooks:**
   - Core `erac`, `era`, `stdlib/`, and `edk/modules/era.base/` stay compact, fast-starting, and 100% pure ERA (`primitives`, `collections`, `errors`, `math`, `io`, `stream`, `system`, `time`, `types`, `graph`, `itertools`, `stats`, `text`, `path`, `test`, `cli`, `validate`, `json`, `csv`, `toml`, `ini`, `xml`).
   - Heavy numerical, tabular (`DataFrame`/Arrow/DuckDB), plotting, ML, DL, NLP/LLM/RAG, vision, audio, geospatial, Bayesian, RL, and MLOps packs ship as **Modular Spaces**.
   - Compiler, loader, and VM integration remains minimal under strict C# 5 (`LangVersion=5`, `/warn:4 /warnaserror+`):
     - CLI dispatch in `vm/EraMain.cs` + `vm/SpaceCli.cs` / `vm/SpaceManager.cs` (`era load <name> to Space`, `era unload <name> from Space`, `era space list|search|info|update|sync|doctor|clean|init`).
     - Project manifests (`era.space.json`), pinned lockfiles (`era.space.lock`), local lookup index (`.era/space/index.json`), and shared content-addressed cache (`%LOCALAPPDATA%\Era\spaces\` on Windows, `~/.era/spaces/` on Linux/macOS).
     - `ModuleLoader.ProbeSpaceModules(...)` resolving `use <SpaceExport>` without changing parser/lexer grammar.
     - Six generic Space syscalls (`79..84`: `SpaceOpen`, `SpaceCall`, `SpaceCallBin`, `SpaceClose`, `SpaceInfo`, `SpaceAvailable`) gated under `.erab v1.5`, `GcHeap` weak external handle finalization, and `SpaceError` in `stdlib/errors/errors.era`.
4. **Execution Order (`Space Phase 1 -> Wave 1 Stdlib`):**
   - **Step 1 — Space Phase 1 First:** Build the core Space CLI, manifest/lockfile engine, `ModuleLoader` hook, 6 VM syscalls (`v1.5`), `GcHeap` handle cleanup, `SpaceError`, and one self-contained reference self-test Space (`space.echo`).
   - **Step 2 — Wave 1 Pure-ERA `stdlib/` Second:** Implement pure-ERA `stdlib/` expansions and `edk/modules/era.base/` sync documented in [STDLIB_BLUEPRINT.md](../plans/STDLIB_BLUEPRINT.md).

## Production Reliability Requirements (For Client & Production Deployments)

1. **Reproducible Builds & Lockfiles:** Production CI/CD and deployments must run `era space sync --frozen`, failing immediately if `era.space.lock` is missing, stale, or fails SHA-256 verification.
2. **Process, Memory & Timeout Isolation:** Native heavy compute and GPU/worker runtimes must run isolated in `local_runtime` processes or bounded calls with hard timeouts (`timeoutMs`), stderr capture, and clean `SpaceError` propagation so an external crash never corrupts the EVM heap or takes down the host cleanly without diagnostics.
3. **Capability Allowlists & Strict Production Mode:** `era run --no-experimental --frozen --allow-spaces=...` must reject experimental adapters and declare explicit `capabilities` (`cpu`, `gpu`, `fs:read`, `fs:write`, `net`) audited cleanly before launch.
4. **Binary Trust & Code Signing:** Release toolchains (`erac.exe`, `era.exe`) and `native_ffi`/`local_runtime` payloads shipped to Windows/macOS clients must have SHA-256 digests pinned in `era.space.lock` and authentic release signatures (Authenticode / notarization) so endpoint AV/Windows Defender does not quarantine client binaries.
5. **Deterministic Resource Cleanup:** Heavy external allocations (tensors, DataFrames, DB pools) expose `.close()` / try-finally cleanup backed by `GcHeap` sweep finalizers to prevent long-running server memory leaks.
6. **ABI Stability & Health Checks:** Pin `space-abi-1` compatibility cleanly across minor releases and provide `era space doctor --json` for Docker/Kubernetes readiness probes and `era bundle --offline` for air-gapped client environments.
