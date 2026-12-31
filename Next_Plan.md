# ERA Master Plan & Next Steps (`Next_Plan.md`)

**Updated 31 December 2026**

**Source preview** `preview-0.2` includes the registry and Forge corrections reviewed against `bb7514a`. CLI and EDK remain at `0.3.0` for the private preview.

**Website recorded on 29 December** `https://era.aimat-aisdop.workers.dev/`. Local site edits have not been deployed as part of this review.

**Public Organization:** `https://github.com/era-eco` (`era-eco/era` source repo currently **private** during trial)

> **Governance note:** Plans marked **Proposed** below await explicit product-owner approval before code changes (per [AGENTS.md](AGENTS.md)). Accepted decisions live in [docs/decisions/](docs/decisions/).

---

## 1. Current state and release evidence

**First priority** — validate a recurring CSV report with new developers. The [engineering review](docs/decisions/ERA_ENGINEERING_REVIEW_2026-12-30.md) proposes measuring whether people can install ERA, produce a correct report, diagnose a bad row and independently adapt the program for a second week. January 1 is a public beta target. The [stable 1.0 release](docs/decisions/RELEASE_1_0_PLAN_2026-12-27.md) remains a separate owner decision. There is no completed participant scorecard in this checkout.

### Source preview on 31 December

| Area | What exists | Evidence or limitation |
| --- | --- | --- |
| Language and tools | Independent `erac` → `.erab` pipeline through bytecode v1.7, OOP, error handling, Guardian v2, five EDK modules, UDE and VS Code | Windows uses the managed VM. Linux and macOS packages normally use `era-c` with native OpenBLAS. |
| [Trial report](examples/trial/csv_report.era) | Validates the header, field count, product names and nonnegative whole numbers. Checks 64-bit products and running totals before arithmetic. Groups repeated product names and retains the first product to reach a tied total. | Both supplied datasets still yield $450.00 and $673.50. A 50,000 × 50,000-cent order yields $25,000,000.00. Invalid records stop the report with a row number. Returns are outside this example. |
| [Cosmos](docs/decisions/SPACE_COSMOS_DIRECTORY_LAYOUT_DECISION_2026-12-29.md) | New projects use `.space/cosmos/{cosmos.json,cosmos.lock,index.json}`. Non-native files are mirrored under `nebulae/<id>/<version>/`. Existing layouts remain readable. | The older Windows trial ZIP contains four packages. Current sources contain 21, including 12 experimental subsets. No public registry was created. |
| [Catalog generation](scripts/sync-nebula-catalog.js) | Manifests supply IDs, aliases, exported Stars, adapter and experimental status to CLI search, [website metadata](website/nebulae/catalog.json) and the offline hub. Nine planned entries are separate. | All 21 primary aliases now work offline, including `statsmodels`, `catboost`, `optuna`, `shap` and `sympy`. One end-to-end program imports and exercises all five. Planned entries have no download command in the hub or CLI info. |
| [ERA Router](nebulae/web.router/nebula.json) | `era load router` and `use Router` expose route matching, path and query parameters, JSON responses and OpenAPI output in pure ERA. | The [name change](docs/decisions/DECISIONS.md#era-router-and-project-imports-2026-12-30) supersedes the unpublished name. Dispatch is in process. There is no Python dependency or HTTP listener. |
| [ERA Forge](website/forge.html) | The browser starter includes an optional `GET /health` example and setup commands for selected packages. [ICA and Forge direction](docs/decisions/ICA_AND_FORGE_DIRECTION_2026-12-29.md) is accepted. The earlier backend is archived. | Generated ERA ZIPs with and without Router passed strict checking and ran. The default route returned `200`. The protocol, persistent service, regeneration and deployment designs remain proposals. |

### Registry and Forge review on 31 December

Antigravity's audit of `bb7514a` identified failures in registry-only dependency resolution, cycle detection, failed installs and Forge hook compilation. The fixes and the follow-up review are combined below. The earlier 243- and 248-test results cover intermediate revisions.

- **Cosmos distribution.** [The loader](loader/CosmosManager.cs) reads a configured HTTP catalog, tries v2 before v1 and resolves custom IDs, aliases and ranges. It recognizes the packer's local `releases/<id>-v<version>/` layout. It reports planned packages, rejects cycles with the dependency chain and delays store promotion until dependency resolution succeeds. Interrupted writes during promotion still need separate testing.
- **Artifact selection.** Choose the highest release that satisfies the version constraint and offers a compatible artifact. Prefer a matching platform over `any` within that release. When a catalog lists the package but offers no usable archive, fail without constructing an alternative URL. Check the supplied ZIP digest and require the manifest ID and exact version to match the selected release before installation.
- **Publication remains pending.** Cosmos Central is opt-in through `ERA_COSMOS_REGISTRY_URL`. The review restored the prior default release base for exact pins. Tests verified URL construction with and without the override. They did not contact a public registry. The [publish guide](docs/COSMOS_CENTRAL_PUBLISH_GUIDE.md) describes the proposed destination.
- **Forge.** [The generator](website/forge.js) emits valid hook syntax and checks normalized field names before download. It rejects names such as `123abc` and `_123abc`, reserved words and duplicates. [Starter tests](tests/forge/starter.test.js) extract both ZIP variants, load their dependencies offline, check hooks and entry points in strict mode, and run the projects. CI now includes these tests.
- **EDK.** The two copies of `collections.era` match. The [EDK inventory](edk/edk-release.json) includes `http_codec.era`. All 18 listed files were present. The [standard library inventory](docs/plans/STDLIB_BLUEPRINT.md) records 17 standalone library files.
- **Proposals awaiting review.** [Namespace aliases](docs/plans/NAMESPACE_ALIASES_PROPOSAL_2026-12-31.md) and [single-file application bundles](docs/plans/FORGE_BUNDLE_PROPOSAL_2026-12-31.md) remain proposals. No compiler grammar, bytecode, publishing or hosting change was approved here.

### Verification for this checkout

| Check | Windows result |
| --- | --- |
| Release build and M1 | .NET 10 Release built with zero warnings and errors. **253/253** passed in both the working tree and an isolated export of the staged code, including five additional [catalog selection and identity checks](tests/m1/CosmosTests.cs). |
| PowerShell M1 | **249/249** passed using the Release CLI for subprocesses. Both alias tests passed separately using the original PowerShell CLI. The suites overlap. Four [native routing tests](tests/m1/NativeNebulaRoutingTests.cs) require modern .NET. |
| Tooling and Forge | UDE/LSP **13/13**, VS Code discovery **4/4**, Forge **3/3**. JavaScript syntax and catalog freshness passed. The fetched and offline hub previews matched the CLI inventory of 21 local and nine planned entries. The Router starter returned `200` in process. |
| Local HTTP registry | The packaged VM passed six cases covering a valid ZIP, incompatible platform, mismatched version, incorrect digest, empty artifact list and an older compatible release. The incompatible and empty listings triggered zero ZIP requests. |
| Registry-only dependencies | In a clean directory without bundled Nebulae, `era load datascience as science` fetched the starter and its three dependencies over loopback HTTP. With the server stopped, frozen offline sync rebuilt the deleted index and restored the alias without changing any lockfile bytes. |
| Packaged CLI | The [guide program](docs/BEGINNERS_GUIDE.md#choose-an-import-name-for-your-project) passed strict checking and printed `2` and `200`. All **44/44** catalog aliases loaded in fresh projects. All **21/21** local ZIPs passed checksum verification, explicit installation and frozen offline sync. Two separate packs produced identical ZIP checksums. |
| Trial and benchmarks | All **7/7** [packaged CSV checks](scripts/verify-trial.ps1) passed. The M1 suite includes [the 20 trial inputs](tests/m1/ReleaseCliTests.cs). Six benchmark workloads completed with one warm-up and one measured run. These timings are smoke checks. |

The framework-dependent Windows test ZIP `edk-preview.zip` has SHA-256 `97A50179C99A154DC51C77BE90351A5DFCE650CCF20D2F9EF5CF5A4216B89AF1`. It is a local test artifact. Existing self-contained trial installers remain unchanged.

**Pending** — run the Linux and macOS native VM checks, OpenBLAS, sanitizer and fuzz jobs, and the three-platform installer dry run on the reviewed candidate. This Windows environment lacks a Linux distribution and the required native build tools. No public release was made.

### Earlier evidence

[Linux CI](https://github.com/era-eco/era/actions/runs/52449283676) passed on `2e5199e`. The [three-platform packaging dry run](https://github.com/era-eco/era/actions/runs/52263792708) passed on `85f53a8`. The [recorded runtime gates](docs/decisions/RELEASE_1_0_PLAN_2026-12-27.md) cover earlier revisions and compare ERA's own VMs. The GitHub release list returned no entries during the review. Treat existing trial files as private test artifacts and identify each candidate by commit and checksum.

---

## 2. Proposed ecosystem architecture

The diagram shows a possible distribution and directory layout. The current implementation supports project imports in `.space/cosmos/`. The public registry and domain-specific folders remain proposals.

```mermaid
flowchart TB
    CORE["Core ERA + EDK (erac, era, era.base, era.data, era.logging, era.security, era.compiler)"]
    CENTRAL["Cosmos Central (Static HTML/CSS hub.html + catalog.json on Cloudflare + .zip releases on public GitHub era-eco/cosmos-central)"]
    SPACE[".space/ Workspace (ONE cosmos.json + cosmos.lock + index.json)"]
    DOMAINS["Domain Cosmos Folders: core/ | ml/ | dl/ | ai/ | forge/ -> nebulae/<id>/stars/"]
    FORGE_GEN["ERA Forge (forge.html Starter + Schema Generator: generated/ vs src/)"]
    ICA["AISDOP ICA (Open Protocol ica/0.1: describe, preview, approve, commit, lookup)"]
    BUNDLE["Single-File Server Build: app.forge (Tree-shaken, SHA-256 verified)"]

    CENTRAL -->|"era load <name> as <alias>"| SPACE
    SPACE --> DOMAINS
    CORE --> SPACE
    FORGE_GEN -.->|"optional backend packages"| DOMAINS
    FORGE_GEN -.->|"optional action bindings"| ICA
    DOMAINS -->|"era build main.era -o app.forge (drops unused Cosmos/Nebulae/Stars)"| BUNDLE
    CORE --> BUNDLE
```

### Proposed definitions for this diagram
- **`.space/`** — The project's workspace universe.
- **Cosmos** — A domain folder inside `.space/` (`core`, `ml`, `dl`, `ai`, `forge`). All Cosmos folders share **one** `.space/cosmos.json`, **one** `.space/cosmos.lock`, and **one** `.space/index.json` so shared dependencies (like `num.numpy`) never conflict or duplicate.
- **Nebula** (plural **Nebulae**) — An installable versioned package inside `<cosmos>/nebulae/<id>/` (built first to keep heavy numeric, scientific, pandas, plotting, ML, DL, and AI libraries out of the core compiler).
- **Star** — An `.era` module inside `<nebula>/stars/` imported via `use <Star>` (or a project alias like `use pd`).
- **Cosmos Central** — ERA's **Maven Central / PyPI** (static HTML/CSS catalog + free GitHub Releases hosting `.zip` Nebula archives and desktop installers).
- **ERA Forge** — A separate schema-driven backend framework & generator that regenerates boilerplate (`generated/`) without overwriting developer code (`src/`).
- **`.forge` file** — A **tree-shaken, single-file, SHA-256-verified server/app bundle** created by `era build main.era -o app.forge` and executed with `era app.forge`.
- **ICA (`ica/0.1`)** — Open, language-neutral Intent Contract API (`describe`, `preview`, `approve`, `commit`, `lookup`) stewarded by AISDOP; ERA is the first reference implementation.

---

## 3. Detailed Proposed Next Plan (Phase by Phase)

### Phase 0 — Stabilize the trial candidate first

1. Review the existing compiler change, Cosmos changes, package contents, website and framework work separately. Preserve personal scratch files outside the release candidate. Build from a clean reviewed commit. Keep the [independent toolchain](AGENTS.md) and current runtime strategy.
2. Run `node scripts/sync-nebula-catalog.js --check`, the Release build, full M1 and UDE suites, VS Code tests, C runtime checks and the three-OS package dry run. Verify strict checking, exact CSV results, diagnostic messages, and offline package installation outside the repository. Record the commit, platform, runtime, installer filename and checksum.
3. Run [Stage A](examples/trial/TRIAL_GUIDE.md) on one identified candidate. At least 4 of 5 users should independently finish Task 1 in 30 minutes. If they miss that mark, address the biggest obstacle and repeat before adding features.
4. Expand to 20 total participants for Stage B. Look for at least 16 first reports in 30 minutes, 14 unaided repairs of all five errors and 8 week-two adaptations. Track two external C/C++ extension authors separately. Record elapsed time, first obstacle and whether the developer would use ERA for a real file.
5. Review the evidence with the owner before broad distribution. If people return, prioritize one observed need such as grouped charts. If they complete the exercises but do not return, reconsider the workflow before expanding the library list.

### Phase 1 — Cosmos distribution after owner approval

- **Already local** — [hub](website/hub.html), generated v1 inventory, CLI search, offline snapshot and [deterministic ZIP packer](scripts/pack-nebula.ps1). Regenerate with `node scripts/sync-nebula-catalog.js` after manifest edits. The three-dependency starter is `era load datascience`. The legacy five-package group is `era load data-science`.
- **Before publication** — review the package set and choose an artifact destination. [Cosmos Central](docs/COSMOS_CENTRAL_PUBLISH_GUIDE.md) proposes `era-eco/cosmos-central`. Confirm all published URLs, versions, ABI, platform, archive sizes and hashes. Approve the release destination and update defaults together. Do not publish previews automatically.
- **Next proof** — repeat the successful Windows registry-only test on another OS. Exercise interrupted downloads and store promotion, verify cleanup and retry, then compare v1 and v2 compatibility before retiring either format.
- **After that proof** — review remote catalog caching, publishing tools, immutable releases and the download links on the website. A local package alias is separate from a project-defined import name.

---

### Phase 2 — Project imports and proposed domain layout

#### Available in the source preview

Run each load from the project directory. Import the package in any file in that project, including nested source folders.

| Load once | Import in source | Exported type |
| --- | --- | --- |
| `era load pandas as pd` | `use pd` | `Pandas` |
| `era load data.pandas as sales` | `use sales` | `Pandas` |
| `era load router as api` | `use api` | `Router`, `RouterApp` |

- `pd` is also a built-in shorthand. Canonical imports such as `use Pandas` and `use Router` still work. The alias selects a module. Calls use the exported type, for example `Pandas.parseCsvRows(...)`. See [the runnable example](docs/BEGINNERS_GUIDE.md#choose-an-import-name-for-your-project).
- `as` accepts one package per command and a project-local identifier. Cosmos rejects reserved names, conflicting bindings and global aliases. Frozen mode cannot create new bindings.
- `.space/cosmos/cosmos.json` stores mappings such as `"aliases": { "sales": "data.pandas" }`. Sync rebuilds `index.json` from the manifest, including offline frozen sync. Unloading a package removes all its project aliases.

#### Proposed domain layout

Keep the [accepted layout](docs/decisions/SPACE_COSMOS_DIRECTORY_LAYOUT_DECISION_2026-12-29.md) until there is evidence for moving packages into `.space/{core,ml,dl,ai,forge}/nebulae/<id>/stars/`. The proposal would use a shared manifest, lockfile and index at the root of `.space/`. It needs owner approval, a migration path for previous projects, and tests that keep native libraries in the verified store.

The source manifests already supply `sci` for `num.scipy` and `forest` for `ml.sklearn`. Keep `num` and `tensor` as owner decisions. Measure import and runtime costs before promising tree shaking or memory savings.

---

### Phase 3 — Tree-Shaken Single-File `.forge` Server Bundle
> **`.erab`** = single compiled module bytecode · **`.forge`** = one clean, pruned, deployable app/server file.

```bash
era build main.era -o app.forge          # builds lean single-file bundle
era build main.era -o app.forge --target linux-x64   # includes only server OS native libs
era app.forge                            # runs single file on server (no .space/ needed!)
```

1. **Reachability Pruning (Tree-Shaking):**
   - Starting from `main.era`, walk all reachable `use` imports (local files, EDK modules, Stars, aliases, and transitive Nebula dependencies).
   - **Drop automatically:** unused Cosmos folders (`ml/`, `dl/`, `ai/` if never imported), unused Nebulae, unused Stars inside a Nebula, dev-only packages (`test.pytest`), docs, and examples.
2. **Deterministic ZIP Container Layout:**
   ```text
   app.forge
   ├── META/
   │   ├── forge.json          # entry module, ERA ABI (v1.7), capabilities, target OS, bundle version
   │   └── checksums.sha256    # SHA-256 of every file inside the bundle
   ├── bytecode/
   │   ├── main.erab
   │   └── deps/               # only reachable modules
   ├── space/                  # only reachable <cosmos>/nebulae/<id>/stars/
   └── native/                 # only reachable OS native libs (omitted if pure ERA)
   ```
3. **Runtime Loading & Security:**
   - Pure-ERA `.erab` + Stars load directly from memory.
   - If a reachable Nebula contains `.so`/`.dylib`/`.dll`, extract **only used** native libs once into `~/.era/cache/forge/<bundle-sha256>/`, verify SHA-256, and reuse on future starts.
   - Server enforces strict integrity + `--frozen` policy by default — any tampered byte refuses execution.
4. **Tests:** Build a project with `data.pandas`, `ml.xgboost`, and `dl.torch` installed where `main.era` only imports `use pd` → assert `app.forge` contains **zero** files from `ml/` or `dl/`, runs in a clean empty folder with zero `.space/`, and rejects a 1-byte tampered copy.

---

### Phase 4 — ERA Forge (`start.spring.io`-Style Site + Backend Generator) & ICA Reference
Follow the disciplined sequence in [Framework/cosmos_central_and_era_forge_plan.md](Framework/cosmos_central_and_era_forge_plan.md):

1. **[ERA Forge browser starter](website/forge.html) is available locally.**
   - Simple HTML/CSS + zero-dependency client-side ZIP writer.
   - Visitor picks: service name, target (**ERA** first; Java/Python marked *Planned*), entities/fields/actions, checkboxes (`era.data`, `era.logging`, `era.security`, `web.router`, `data.validate`, `test.pytest`, optional `ICA` sample).
   - Live *Explore* file preview (`forge.json`, `src/hooks/`, `README.md`) + instant `<service>.zip` download.
   - With `web.router` selected, the starter dispatches `GET /health` locally. Network transport and database integration remain proposals.
2. **Open ICA (`ica/0.1`) Draft & Fixtures:** Publish language-neutral request/response/failure fixtures for `describe`, `preview`, `approve`, `commit`, `lookup` (`cancel_latest_order`, stale preview, idempotency conflict, lost-response recovery).
3. **ERA Reference Example (In-Process First → Real Service After Transport Approval):**
   - Prove the full `preview` → `approve` → `commit` → `lookup` flow in-process on synthetic orders, then attach an approved HTTP listener + persistent DB.
4. **ERA Forge Two-Layer Regeneration Engine:**
   - Developer owns `forge.json`, `src/` (hooks, custom services, routes), custom tests, and reviewed `migrations/`.
   - Forge owns **only** `generated/` + `.forge/manifest.json` (hashes) + `.forge/schema.snapshot.json`.
   - Commands: `forge init`, `forge validate`, `forge diff`, `forge generate` (stage → verify → atomic swap; refuses overwritten `generated/` edits, missing hooks, or destructive schema drops without review), `forge check` (CI drift guard).
   - Day-30 acceptance test: add `discount_cents` + `Invoice` table → regenerate → custom cancellation hook in `src/` is byte-for-byte unchanged, existing rows remain intact, exactly 1 new migration appended.
5. **Java & Python Targets (Post-ERA Proof):** Add Spring Boot / FastAPI / Flask / Django emitters sharing the same schema model and conformance tests.

---

### Phase 5 — Data, ML and AI options after user validation

- **Nine non-experimental packages** — `space.echo`, `num.numpy`, `data.pandas`, `viz.matplotlib`, `data.validate`, `graph.networkx`, `test.pytest`, `web.router` and `bundle.datascience`.
- **Twelve experimental ERA subsets** — `num.scipy`, `num.sympy`, `data.polars`, `data.statsmodels`, `viz.seaborn`, `viz.plotly`, `ml.sklearn`, `ml.lightgbm`, `ml.xgboost`, `ml.catboost`, `ml.optuna` and `ml.shap`. Validate specific operations against reference results with explicit tolerances before making compatibility claims.
- **Nine planned entries** — `dl.torch`, `dl.tensorflow`, `dl.jax`, `dl.onnx`, `genai.transformers`, `genai.tokenizers`, `genai.langchain`, `genai.openai` and `cv.opencv`. None is in the local installable inventory.

**Candidate native integrations for later review**

1. **Wave A — Data & Science (`core/`):** `data.duckdb` + `data.arrow` (fast Parquet/CSV/SQL backing Pandas/Polars), `num.scipy` (OpenBLAS/LAPACK), `viz.plotly` (interactive HTML).
2. **Wave B — ML & DL (`ml/`, `dl/`):** **`dl.onnx` (`ONNX Runtime` C API)** first (one engine unlocks inference for PyTorch, TensorFlow, scikit-learn, and XGBoost models), then `ml.xgboost` (`libxgboost`), `ml.lightgbm` (`lib_lightgbm`), `dl.torch` (`libtorch`).
3. **Wave C — Backend & Data Engineering (`forge/`):** `data.sql` (`sqlite3` + `libpq`), `data.http` (`libcurl` / OS TLS), `sec.auth` (`argon2`/`bcrypt`, JWT).
4. **Wave D — GenAI / Vision / Audio (`ai/`):** `cv.opencv`, `genai.tokenizers`, `llm.llama`/`vllm` service adapter, vector search (`faiss`/`qdrant`).

*(Non-goal: Do not wrap frontend JS, mobile, or game engines like React/Next.js/Flutter/Unity/Unreal as ERA Nebulae.)*

---

### Phase 6 — Public `ERA 1.0.0` Launch & Verified Publisher Checklist (Owner-Gated)
1. Review Stage A/B results and the clean release evidence with the product owner before merging `preview-0.2` into `main`.
2. Bump `0.3.0` → `1.0.0` in: `vm/EraMain.cs`, `compiler/m1/cli/EracMain.cs`, `edk/edk-release.json`, `ude/vscode/package.json`, `Directory.Build.props`, `Dockerfile`, `.github/workflows/release.yml`, and `website/`.
3. Flip `era-eco/era` public + enable GitHub Private Vulnerability Reporting ([SECURITY.md](SECURITY.md)).
4. Re-package `.vsix`, push tag `v1.0.0` to auto-publish GitHub Releases + `checksums-sha256.txt`.
5. Attach `era.aisdop.tech` custom domain (Cloudflare Workers) while keeping `gokulprasath.aisdop.tech` untouched.
6. **Windows RSA Code Signing** (replaces `"Unknown publisher"`):
   - *Track A (`$0`):* Apply to **SignPath Foundation** after `era-eco/era` goes public.
   - *Track B (Corporate `"Verified publisher: AISDOP"`):* Register AISDOP legal entity + D-U-N-S + Azure Trusted Signing or OV/EV RSA certificate.
   - *Track C (Optional macOS notarization):* Apple Developer Program (`$99/yr`).
7. Switch Windows from managed C# fallback to signed native C11 `era-c` + native OpenBLAS once RSA signing lands.

---

## 4. Explicitly Deferred (Do Not Block `1.0.0`)
- `Pass 4D` native machine-code JIT/AOT backend (independent, no required LLVM)
- `with` deterministic-cleanup block syntax (reserved keyword)
- `BigInt` auto-promotion rules
- Local AI Assistant Nebula (`G4` → `v1.1`)
- UDE Phase 2 features & self-hosting `erac` in ERA
- `linux-arm64` / Intel `osx-x64` release bundles
- Cross-language speed benchmarks (vs Python/Go/C — current `4x–7.8x` is `era-c` vs ERA's own C# VM only)

---

## 5. Decisions Needed Before Coding Phases 1–4
1. **Approve creating public `era-eco/cosmos-central`** (binary/Nebula releases only; keeps `era-eco/era` private)?
2. **Directory layout** — keep `.space/cosmos/` or approve the proposed domain folders after migration tests? Project aliases work with the current layout.
3. **Lock `"num"` → `num.numpy` and clarify `"tensor"`** (`dl.tensorflow` vs `dl.torch` vs tensor bundle)?
4. **Choose ERA Forge schema format** (`forge.json` recommended first, vs `forge.toml` / `forge.yaml`) and approve the `.erab` HTTP listener/DB boundary when ready for Phase 4 Step 3.
5. **Trial scope** — choose whether to prioritize repeat use of the weekly report before further package expansion. Publication, version changes and release timing remain separate decisions.
