# ERA Master Plan & Next Steps (`Next_Plan.md`)

**Updated 31 December 2026**

**0.3.0 developer beta** — The frozen source is [`32377b2`](https://github.com/era-eco/era/commit/32377b23fdd73a54ad01fe91a4aff2a6e3c48338) on `preview-beta-0.3.0-rc1`. CLI and EDK report 0.3.0. The target is 1 January 2027 at 00:00 IST, subject to release approval. [R0](https://github.com/era-eco/era/commit/fb2583bda814dd4c4e8d7df98c8ed8542450c22c) is already on `preview-0.2`. Rust remains deferred.

**Website live at** **[https://era.aisdop.tech](https://era.aisdop.tech)** (Vercel production from `main`; previous Cloudflare Worker removed).

**Public organization** [era-eco](https://github.com/era-eco) hosts the public [ERA source](https://github.com/era-eco/era) (`beta-0.3.0` published) and [Cosmos Central](https://github.com/era-eco/cosmos-central) (21 packages published).

> **Governance note:** Plans marked **Proposed** below await explicit product-owner approval before code changes (per [AGENTS.md](AGENTS.md)). Accepted decisions live in [docs/decisions/](docs/decisions/).

---

## 1. Current state and release evidence

### 0.3.0 beta candidate freeze

The isolated `preview-beta-0.3.0-rc1` branch starts at `ee7eeb5` and includes the reviewed standard library work, fixes, SDK inventory and [beta notes](docs/BETA_0_3_0.md). No new compiler, Rust, native ABI or hosting work is included. The empty [Cosmos Central repository](https://github.com/era-eco/cosmos-central) is separate from the 21 bundled packages. Public registry publication is pending.

Local Release verification passed 265 .NET tests, 261 Windows PowerShell tests, 13 UDE tests, four VS Code discovery checks, three Forge tests, six benchmark smoke programs, catalog verification and the v1.7 fixture check. The two M1 suites overlap.

Keep the experimental listener, ICA Docker setup, Forge CLI and dependent site changes outside the freeze. They introduce additional VM entry points and network behavior. Review request limits, resource cleanup, generated project compatibility and container tests separately.

The [first dry run](https://github.com/era-eco/era/actions/runs/52985396878) found that the Windows launchers could not locate the EDK from a different directory. Both now resolve the adjacent EDK and standard library by default and retain explicit overrides. The strict CSV trial passed on repeat.

**Corrected [packaging dry run](https://github.com/era-eco/era/actions/runs/52986195210)** — Linux x64 passed archive and Debian installation checks. Windows x64 passed portable, installer, uninstall and VSIX checks. GitHub cancelled macOS ARM64 before execution due to hosted runner capacity. The [macOS 15 retry](https://github.com/era-eco/era/actions/runs/52987710322) for the frozen SHA was queued at handoff. Hold the three-platform release until the final packages pass.

**Antigravity handoff** — Own the drafts. In `E:\Era\build\beta-rc1`, review the uncommitted packaging edits for the v1.7 guide, offline package instructions and bundled beta notes. Preserve the frozen commit and the separate development checkout. Test the packaging changes on a new review branch based on `32377b2`. Repeat the branch-only Release dry run with version `0.3.0` and report the SHA, run URL, seven file hashes and any failures. Do not reuse the hashes below for a rebuild. Escalate release blockers to Codex. No tag, publication, deployment, Rust or compiler changes.

[Linux CI](https://github.com/era-eco/era/actions/runs/52986186603) passed. The [C runtime](https://github.com/era-eco/era/actions/runs/52986202374) passed 11 tests in each of three builds. The VMs matched exactly on 136 programs and on error exit for 43 more, with two existing skips. The [loaders and fuzz run](https://github.com/era-eco/era/actions/runs/52986208963) matched all 314 fixtures and completed 38,828 AFL++ executions without a saved crash or hang. Speedups of 4.030× and 4.040× remain below the 5× goal.

The local packaged language server and seven CSV checks passed. The beta example printed `Ada 3`. Two independent Cosmos packs produced matching catalogs and checksums. All 44 aliases, 21 archive installs and 21 frozen offline syncs passed. A fresh project loaded `pandas as pd` and ran `use pd` with `Pandas.parseCsvRows`.

Read the [release review and hashes](docs/decisions/ERA_0_3_0_RC1_2026-12-31.md) before approval. Keep `v*` tags on hold. They trigger a rebuild and automatic publication without an explicit prerelease flag. No tag, release, website deployment or registry upload was made.

**First priority** — validate a recurring CSV report with new developers. The [engineering review](docs/decisions/ERA_ENGINEERING_REVIEW_2026-12-30.md) proposes measuring whether people can install ERA, produce a correct report, diagnose a bad row and independently adapt the program for a second week. January 1 is a public beta target. The [stable 1.0 release](docs/decisions/RELEASE_1_0_PLAN_2026-12-27.md) remains a separate owner decision. There is no completed participant scorecard in this checkout.

### Standard library review before the freeze

The local Antigravity draft for batches 1–3 passed 262/262 .NET tests, including nine new tests. It was outside the R0 push. Additional checks found that `Paths.joinWithin` rejects valid children of `.` and `C:/`, `Paths.withExtension` turns a drive root into a filename, and `Csv.parse` drops a final quoted empty record without a newline.

The subsequent draft corrected parsing and drive roots. The frozen candidate also fixes single-cell CSV serialization and checks for parent traversal before joining even at filesystem roots. It lists installed standalone modules without duplicating EDK entries. Additional Batch 4 capabilities remain proposals.

### Hybrid runtime review

**R0 only was approved on 31 December.** The [decision register](docs/decisions/DECISIONS.md) records the scope of the [Rust, C and ERA proposal](docs/decisions/ERA_HYBRID_RUNTIME_PROPOSAL_2026-12-31.md). The compiler, execution paths, dependencies, native ABI and release gates remain unchanged.

| Review phase | Evidence needed to advance |
| --- | --- |
| R0 · Establish reference behavior | Native Linux reader and VM comparisons passed. Keep the benchmark target and outstanding platform measurements visible. R1 has no approval. |
| R1 · Optional Rust reader | Obtain toolchain approval first. Compare independent validation, canonical dumps, diagnostics, limits and resource costs. No runtime integration. |
| R2 · Optional Rust host | Review a single synchronous C boundary. Verify identical execution and cleanup with the C VM, allocator and relocating collector kept together. |
| R3 · Choose the loading path | Compare measured benefits and maintenance cost with retaining the current loaders. A comparison-only tool is a valid outcome. |
| R4 · Reversible pilot | Verify isolated packages, upgrades and rollback on supported targets before any default change. |
| R5–R6 · Separate decisions | Evaluate Cosmos and editor tooling independently. Compare keeping C#, direct ERA self-hosting and a Rust compiler path only after stabilization. |

### R0 verification

The [dump contract](runtime/c/DUMP_FORMAT.md) now covers v1.0–v1.7. The [four ERA programs](runtime/c/fixtures/v17/) cover type checks, interface dispatch, successful casts, null and a failed cast. The C VM now names both types in a failed cast. The comparison checks the error, source line and call stack instead of accepting any pair of failures.

The original 177 good and 118 bad files at `3184393` are unchanged. The corpus now has **181 good and 133 bad files**. Fourteen negative cases check both opcodes under v1.6 and invalid operands under v1.7. A complete v1.8 module tests version rejection separately from truncation. CI runs `build_corpus.ps1 -CheckV17`. All 19 additions regenerated byte-for-byte locally. A deliberately stale copy failed the check and stayed untouched.

#### Native GitHub Actions results for `fb2583b`

| Ubuntu job | Evidence from 31 December 2026 |
| --- | --- |
| [GCC and CTest](https://github.com/era-eco/era/actions/runs/52943237746/job/163914384997) | All 11 tests passed in each of Release, ASan with UBSan, and ThreadSanitizer. Coverage included the CLI, isolates, GC, v1.7 and dynamic Nebula loading. |
| [C and C# loaders](https://github.com/era-eco/era/actions/runs/52943237837/job/163914499965) | 314/314 passed. The loaders produced 181 identical dumps and rejected the same 133 invalid files. |
| [AFL++ validation](https://github.com/era-eco/era/actions/runs/52943283891/job/163914629295) | A separate dispatch ran for 10 minutes and completed 298,012 executions with zero saved crashes and zero saved hangs. The push workflow skips fuzzing by design. |
| [VM comparison](https://github.com/era-eco/era/actions/runs/52943237746/job/163914385413) | All 19 fixtures regenerated. The VMs matched exactly on 136 programs including all four v1.7 cases. Another 43 matched on error exit only. Two existing cases were skipped. Zero failed. All five diagnostic comparisons and both static and dynamic OpenBLAS/LAPACKE checks passed. |
| [Linux CI](https://github.com/era-eco/era/actions/runs/52943237860) | M1 passed 253/253 and Forge passed 3/3. The Cosmos catalog, CLI, staged Linux package and benchmark smoke checks passed. |

**Performance varied between two runs of the same commit.** The [benchmark script](runtime/c/tools/benchmark_compare.sh) measured whole commands with one warm-up and three timed runs per workload. The first output line matched the managed VM on all six workloads in both C modes. The [5× target](docs/decisions/C_RUNTIME_PROPOSAL_2026-12-20.md) was met on the repeat only. Use a controlled host for a performance decision.

| Median speedup over C# | Default C VM | C VM with `--gc-gen` |
| --- | ---: | ---: |
| [Push run](https://github.com/era-eco/era/actions/runs/52943237746/job/163914385413) | 4.000× | 3.985× |
| [Independent repeat](https://github.com/era-eco/era/actions/runs/52943715354/job/163916007767) | 5.220× | 5.155× |

#### Local checks before the push

| Local checks on 31 December 2026 | Result |
| --- | --- |
| Isolated Release build, Windows x64, .NET SDK 10.0.405 | Zero warnings or errors. M1 passed 253/253 under .NET and 249/249 under Windows PowerShell. |
| C# and C readers | 181 byte-identical dumps, 133 shared rejections, zero differences. All 14 invalid instructions matched the diagnostic code, function and instruction. |
| VM execution with C heap verification | 136 exact comparisons including all four v1.7 programs, 43 legacy error-exit matches, 2 existing skips, 0 failures. Five additional diagnostic comparisons passed. |
| C unit suites | All seven portable suites passed, including 1,336 reader checks, 146 validator checks and the v1.7, diagnostic, GC, VM and Nebula ABI suites. |
| Other checks | UDE 13/13, VS Code discovery 4/4, Forge 3/3, Cosmos catalog verified and all six Windows benchmark smoke programs completed. |

**Test environment.** Windows had no native C compiler or Linux distribution. A temporary YoWASP Clang build executed the C sources via Node WASI. Enabling the existing POSIX paths resolved the initial regex and randomness failures. The harness supplied temporary streams, OS random bytes and source-path mapping. The PowerShell comparisons used the captured C output and exit codes. No test harness or toolchain dependency was added to ERA.

**Reference limits.** Both loaders default to 16 MiB per file, 65,536 symbols, bytes per symbol, constants, functions and source files, 1,048,576 instructions and line entries, and 1,024 registers per function. Corpus SHA-256 values below hash the sorted per-directory list of lowercase file digests, two spaces, filename and LF.

- Good corpus `564721fbe45e5ee14b7ff45ea2efa301f807e5244e8912c5456130380ee55280`
- Bad corpus `ce31db04e8075a603c7b436e81a8a3816d0cef41d589aea642eda12a96799bc1`

**Remaining R0 work.** Capture repeatable per-platform timings, peak process memory and package checksums. The Linux smoke job ran a temporary staged package. It did not publish an installer. R1 remains unapproved and has not started.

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

### Windows verification before the R0 push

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

**Release evidence.** Use the [RC1 results](#030-beta-candidate-freeze) for the current build. The earlier [R0 results](#r0-verification) apply to `fb2583b`. Publication, signing expectations and the platform list remain owner decisions.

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
1. **Cosmos Central** — Approve the first catalog and package release separately. Both repositories already exist and are public.
2. **Directory layout** — keep `.space/cosmos/` or approve the proposed domain folders after migration tests? Project aliases work with the current layout.
3. **Lock `"num"` → `num.numpy` and clarify `"tensor"`** (`dl.tensorflow` vs `dl.torch` vs tensor bundle)?
4. **Choose ERA Forge schema format** (`forge.json` recommended first, vs `forge.toml` / `forge.yaml`) and approve the `.erab` HTTP listener/DB boundary when ready for Phase 4 Step 3.
5. **Trial scope** — choose whether to prioritize repeat use of the weekly report before further package expansion. Publication, version changes and release timing remain separate decisions.

## Authorized 0.3.0 beta release verification

The product owner authorized fixing and releasing 0.3.0 beta. All three platform packaging jobs passed in https://github.com/era-eco/era/actions/runs/53037483368 on source 9dbaa32d153ac94782223b65c4cc648efa914da4. Windows x64, Linux x64 and macOS ARM64 archives and installers passed their workflow checks. The seven assets must match the job digests before publication as the beta-0.3.0 prerelease.

Commit 4796db8 restores the full release workflow on preview-0.2 after the temporary macOS-only workflow was merged. Product sources match 9dbaa32. Automated tag releases now start as draft prereleases. Default-branch CI passed in run 53037771368. Earlier native runtime, loader and fuzz results remain applicable because runtime sources are unchanged.

The public beta remains an evaluation release. Signing and notarization are unverified. Cosmos Central publication and the experimental HTTP/ICA/Forge work remain separate. Rust remains deferred. Supersedes the earlier queued macOS status and instruction to withhold publication pending owner authorization.

Published [ERA 0.3.0 Beta](https://github.com/era-eco/era/releases/tag/beta-0.3.0) at 2026-12-31 21:10:29 UTC. Confirmed public prerelease status and eight uploaded files, including seven tested packages and SHA-256 manifest. Tag beta-0.3.0 targets the tested 9dbaa32 source. Website deployment and Cosmos Central publication remain separate.

