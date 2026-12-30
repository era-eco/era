# ERA engineering review and proposed beta scope

**30 December 2026 · Proposal for the AISDOP product owner**

Reviewed `preview-0.2` at `2e5199e` and the additional local work on that date. This review changes no accepted decision, release date, version, infrastructure or language behavior.

## Recommendation

Focus the next trial on **a developer who receives a weekly spreadsheet export and wants a reusable report**. They should be able to install ERA, run a correct report offline, understand a bad row, change a rule and use the program again next week. Test this with learners and junior developers who actually handle recurring files. Demand for this workflow is still a hypothesis.

ERA has a credible way to help that person. Readable loops and static types make the program approachable. Guardian and runtime hints help the developer recover. The EDK already includes files, CSV and JSON. The first task needs no package registry or Python environment. Success is a correct second report the developer can explain and change independently.

This is a cheaper way to test adoption than starting with ML or backend services. ML adds a numerical validation and platform support burden for each library. Services need decisions about transport, storage and deployment. The report tests the language, editor, diagnostics and standard library together using a task people can repeat within a week.

I recommend a corrected private trial before broad beta distribution. Keep January 1 as a readiness checkpoint if trial evidence is still missing. The [accepted 1.0 plan](RELEASE_1_0_PLAN_2026-12-27.md) separately reserves the stable release for owner approval. I found trial instructions but no completed participant scorecard in the checkout.

## Evidence from this review

| Evidence | What it establishes | Limit |
| --- | --- | --- |
| Windows Release build with .NET 10, zero warnings or errors. M1 passed 237/237 and UDE passed 13/13. | The current working tree builds and passes the local managed and editor suites. | Includes uncommitted changes. The successful build used one MSBuild worker after the parallel invocation exited unsuccessfully without a diagnostic. |
| [Linux CI](https://github.com/era-eco/era/actions/runs/52449283676) succeeded on `2e5199e`. The [release dry run](https://github.com/era-eco/era/actions/runs/52263792708) succeeded on `85f53a8`. | There is a working packaging path on earlier committed code. | The current checkout still needs its own clean three-platform run. The [recorded fuzz and performance results](RELEASE_1_0_PLAN_2026-12-27.md) belong to earlier commits and were not repeated here. Speed ratios compare ERA runtimes only. |
| Extracted the Windows 0.3.0 portable ZIP outside the checkout. Strict checking passed. Both supplied datasets produced the expected totals of $450.00 and $673.50. All five seeded errors exited unsuccessfully with hints. | The normal trial path works on this machine. | Week two used replacement input. No human repair, retention or fresh-machine installer results can be inferred. |
| All 21 local preview ZIPs matched the local v2 catalog hashes. All 21 full package IDs loaded offline from local sources. Explicit ZIP loads followed by frozen offline sync also passed 21/21. | The local package foundation is practical. | Tests used fresh project folders and stores with local sources available for dependencies. Remote distribution and numerical equivalence to upstream libraries remain unverified. |

## Three issues to address first

### 1. The trial can report success with incorrect data

Use the [trial program](../../examples/trial/csv_report.era) in a scratch folder. Keep the header `product,units,price_cents` and test these datasets separately. The large order failed in both the Windows ZIP and the current managed build.

| Data rows | Observed with exit code 0 | Proposed acceptance test |
| --- | --- | --- |
| `Sample,50000,50000` | The multiplication wrapped to −1,794,967,296 cents. | Report $25,000,000.00 or reject the value with a clear range error. |
| `Mug,3` | The missing price silently removed the row. | Identify row 2 and the missing field. Reject incomplete reports by default. |
| `Pen,1,600`, `Book,1,1000`, `Pen,1,600` | “Top product” was Book at $10.00. | Aggregate Pen to $12.00 if ranking products, or label the existing calculation “Largest order line”. |
| `Return,-1,750` | The formatter printed `$-7.0-50`. | State whether returns are supported. Format the signed amount correctly or explain the rejection. |

Start in the example and library layer. Validate fields, widen operands **before** multiplication, and check the range of products and running totals. Keep the existing language arithmetic rules. For conversion errors, show the user's input location first where possible. The current parse demonstration leads with `system.era` and places `parse.era:8` in the stack.

Turn the table into tests against each packaged runtime. [Windows verification](../../.github/workflows/release.yml#L270) checks the program exit code and [Unix verification](../../scripts/verify-package.sh#L156) checks for nonempty output. Compare exact totals, rankings and expected failures across both VMs. Agreement between VMs alone cannot establish the correct answer.

### 2. The package names make different promises in different places

The Windows trial ZIP contains four manifests. The [website catalog](../../website/nebulae/catalog.json) lists nine packages with empty artifact arrays. The local preview contains 21 packages. The [CLI catalog](../../loader/NebulaManifest.cs#L3553) contains 24 entries, including eight without local package directories. These inventories serve different purposes, so each entry needs an explicit availability label.

Only **16 of 21** primary aliases from the local v2 catalog loaded offline. The failures were `statsmodels`, `catboost`, `optuna`, `shap` and `sympy`. For example, `era load ml.catboost --offline` succeeded while `era load catboost --offline` failed. The [ML tests](../../tests/m1/MlCosmosWave2Tests.cs#L53) import by path. Add a separate test that uses the installed CLI, documented alias, import and one real calculation.

Generate CLI and site listings from reviewed package metadata. Distinguish bundled, downloadable, experimental and planned entries. Keep the implementation type visible. Twelve local descriptions identify prototypes while their experimental flags are false. For example, [ml.xgboost](../../nebulae/ml.xgboost/nebula.json) implements a subset in ERA. Name the supported operations and check results against fixed reference outputs with stated tolerances before promising compatibility.

Keep the [accepted project layout](SPACE_COSMOS_DIRECTORY_LAYOUT_DECISION_2026-12-29.md). Treat the [proposed domain folders](../../Next_Plan.md) as search categories first to avoid another migration. Before approving Central, reconcile the [loader default](../../loader/CosmosManager.cs#L582) with the [proposed publication destination](../COSMOS_CENTRAL_PUBLISH_GUIDE.md). Demonstrate a registry-only package with a dependency on a clean machine, then repeat offline from the lockfile.

### 3. Give every tester the same identifiable build

The [README](../../README.md) directs readers to a 0.3.0 GitHub release. The GitHub release list for `era-eco/era` returned no entries during review. The [download page configuration](../../website/site.js#L5) still routes users to private access. Both the trial and newer checkout report 0.3.0. Use “private preview” consistently and record commit, OS, runtime, artifact filename and checksum with every trial result. Preserve the approved version until the owner changes it.

Build from a clean reviewed commit. Keep compiler changes, package resolution, libraries and website work separately reviewable. Compare the packaged file list against the intended contents. The [packager](../../scripts/package.ps1#L178) copies local package and example directories, so a developer checkout can include scratch files.

## Proposed work order

| When | Deliverable | Evidence to continue |
| --- | --- | --- |
| Next three engineering sessions | First reproduce the four cases in automated tests. Then correct the report and hints. Finally produce one traceable candidate with the offline guide. | Exact answers or actionable failures on packaged Windows x64, Linux x64 and macOS arm64. A new user can follow one documented path. |
| Stage A | Observe five first-time users without coaching. Record the first obstacle and time to a correct report. | Follow the [trial guide](../../examples/trial/TRIAL_GUIDE.md). At least 4/5 finish solo within 30 minutes. Otherwise fix the most common obstacle and repeat. |
| Stage B | Expand to 20 total. Measure all five unaided repairs and week-two reuse. Ask what each person would use for their next real file. | At least 16/20 finish the first task, 14/20 repair all five and 8/20 reuse ERA. Track the two external native extension authors separately. |
| After repeat use | Pick one improvement driven by observed friction. If users need charts, prove one end-to-end CSV → validation → grouped totals → chart workflow. | Compare time, incorrect results and help needed against each participant's usual workflow. Seek a recurring team pilot before expanding the package list. |

## Longer-term scope

Keep the independent `erac` → `.erab` pipeline and both existing runtimes. Maintain a shared set of source programs, expected output, expected errors and older bytecode fixtures. For each proposed language feature, require one real example that existing library code cannot express cleanly. Review its impact on the compiler, bytecode, both VMs, Guardian, editor and documentation together. Measure startup, peak memory and time to process a representative file before investing in a new backend. Leave JIT/AOT, self-hosting and further IDE expansion deferred.

The strongest longer-term experiment is [ICA and Forge](ICA_AND_FORGE_DIRECTION_2026-12-29.md). After separate approval, reuse the order domain to test one in-process cancellation. Reject stale previews, recover a lost response and prove a retry changes the order only once. Then test whether [Forge](../../Framework/FORGE.md) can regenerate a schema change while preserving developer hooks and existing rows. Keep HTTP, persistent storage, additional language targets and the proposed `.forge` bundle outside this trial.

**Owner decision requested for future implementation** — prioritize the recurring-report trial and defer further package expansion until the results are reviewed. If users complete the exercises but do not return, revisit the use case before extending the language.
