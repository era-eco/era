# Plan: ERA Standard Library & Ecosystem Blueprint

> **Status:** **Plan** — Planning blueprint for ERA v0.4+ (Target: Public Beta Jan 1, 2027). Sections marked **Implemented** reflect the `preview-0.2` baseline; all other waves are plans, not implemented features.
> **Decision Records:** [SPACE_SUBSYSTEM_DECISION_2026-12-14.md](../decisions/SPACE_SUBSYSTEM_DECISION_2026-12-14.md) and [COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md](../decisions/COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md) *(accepted 2026-12-20; Cosmos / Nebula / Star naming is implemented on `preview-0.2` with one-release Space compatibility aliases)*.
> **Source Inventory:** [NEBULA_CATALOGUE.md](NEBULA_CATALOGUE.md) (moved from `LIBARIES_PLANNED.md`; planned Nebula catalogue grouped by provider mode plus upstream Java JDK and Python reference inventory).
> **Rule of Separation:** This document clearly separates **Implemented Baseline (`preview-0.2` / `.erab v1.4`–`v1.5`)** from **Planned Core `stdlib/` Waves and Modular Nebulae**.

---

## 1. Vision & Design Principles

ERA gives beginners and production engineers one cohesive, readable ecosystem—keeping the **core toolchain (`erac`, `era`, `stdlib/`, `era.base`) 100% pure ERA and lightweight**, while offloading heavy numerical, tabular, visualization, ML, DL, LLM/RAG, vision, audio, graph, geo, Bayesian, RL, and MLOps workloads into on-demand **Modular Nebulae** (`era load <name>`) inside a project or machine **Cosmos** (environment) with zero Python installation required for end users.

1. **Readable ERA Idioms Everywhere:**
   - **Lowercase primitives** (`byte`, `short`, `int`, `long`, `float`, `double`, `bool`, `char`, `void`) and **capitalized non-primitives** (`String`, `Number`, `BigInt`, `BigDecimal`, `Error`, `Exception`, `NebulaError`, `List`, `Set`, `Map`, `Optional`, `Stream`, `NDArray`, `DataFrame`, etc.).
   - Natural English-style signatures (`List of T`, `using ... and ...`, `returns ...`, `throws ...`, `try / catch / finally`), while staying compatible with parentheses and `<T>` generic calls.
   - Explicit typed errors from `stdlib/errors/errors.era` (`InvalidArgumentError`, `ArithmeticError`, `IndexOutOfBoundsError`, `StateError`, `ParseError`, `IOError`, `NotFoundError`, `NebulaError`, with legacy `SpaceError` compatibility for one release) instead of silent sentinel failures.
2. **Core `stdlib/` vs. Modular Nebulae (`era load <name>`):**
   - **Core `stdlib/` & `era.base`:** Small, pure-ERA modules auto-discovered via `use <Module>`.
   - **Nebulae (`%LOCALAPPDATA%\Era\nebulae\` / `~/.era/nebulae/`):** Versioned capability packs containing thin typed ERA **Stars** (`facades/*.era`) backed by self-contained **`native_ffi`**, isolated **`local_runtime`** workers, or explicit **`service`** bridges over 6 generic `.erab v1.5` Nebula syscalls (`79..84`). Temporary local-worker bridges are restricted to explicitly flagged prototyping mode (`--experimental`) and rejected in production mode (`--no-experimental --frozen`).
3. **Distribution & Production Reliability:**
   - Install from local/offline directories or GitHub Releases in Cosmos Phase 1, then connect the planned hosted catalog at `era.aisdop.tech/nebulae/catalog.json`.
   - Pin exact versions and SHA-256 digests in `era.cosmos.json` + `era.cosmos.lock` for deterministic `era cosmos sync --frozen` builds.

---

## 2. Current Baseline (Implemented Today on `preview-0.2`, refreshed 2026-12-31)

### 2.1 Existing `stdlib/` Modules (17 `.era` files)

| Module File | `use` Import | Status |
|---|---|---|
| `stdlib/cli/cli.era` | `Cli` | Implemented (`CliArgs`, `CliParser`) |
| `stdlib/collections/collections.era` | `Collections` | Implemented (14 types, synced with `era.base`) |
| `stdlib/errors/errors.era` | `Errors` (auto-loaded) | Implemented (14 types using `extends`) |
| `stdlib/graph/graph.era` | `Graph` | Implemented (`Graph`, `DiGraph`) |
| `stdlib/io/io.era` | `Io` | Implemented (`StringBuilder`, `Io`, `Scanner`, `File`) |
| `stdlib/itertools/itertools.era` | `IterTools` | Implemented (`IterTools`) |
| `stdlib/math/math.era` | `Math` | Implemented (`Math`) |
| `stdlib/matrix/matrix.era` | `Matrix` | Implemented (`Vector`, `Matrix`) |
| `stdlib/path/path.era` | `Path` (`Paths`) | Implemented (`Paths`) |
| `stdlib/stats/stats.era` | `Stats` | Implemented (`Stats`) |
| `stdlib/stream/stream.era` | `Stream` (auto-loaded) | Implemented (`Stream<T>`) |
| `stdlib/system/system.era` | `System` | Implemented (`System`, `Convert`) |
| `stdlib/test/test.era` | `Test` | Implemented (`TestReport`, `Assertions`) |
| `stdlib/text/text.era` | `Text` | Implemented (`Text`) |
| `stdlib/time/time.era` | `Time` | Implemented (`Time`, `DateTime`, `Duration`, `Stopwatch`) |
| `stdlib/types/types.era` | `Types` (auto-loaded) | Implemented (`Number`, `BigInt`, `BigDecimal`, `Fraction`, `Complex`) |
| `stdlib/validate/validate.era` | `Validate` | Implemented (`Validate`) |

### 2.2 Existing `edk/modules/` Packages (5 modules, 18 `.era` files, `edk/edk-release.json`)

| EDK Package | Files | Notes |
|---|---|---|
| `era.base` | `collections.era`, `errors.era`, `io.era`, `math.era`, `regex.era`, `stream.era`, `system.era`, `time.era`, `types.era` | Synced with core `stdlib/`; includes `Regex` |
| `era.compiler` | `compiler.era` | `EraFileKind`, `SimpleEraFileObject`, `EraCompilerTool` |
| `era.data` | `csv.era`, `http_codec.era`, `ini.era`, `json.era`, `toml.era`, `xml.era` | Pure-ERA codecs (`http_codec.era` added to `edk-release.json` 2026-12-31) |
| `era.logging` | `logging.era` | `LogLevel`, `Logger` |
| `era.security` | `security.era` | `Hash`, `Base64`, `Uuid`, `SecureRandom` |

> **Note:** As of 2026-12-31, `stdlib/` and `edk/modules/` declare **80 unique concrete `type`s** (**0 `interface`**, **0 `abstract`**). The compiler already parses `interface`, `abstract`, `extends`, and `implements` (OOP Phases A–C); adopting them across core libraries remains planned work. The 9 extra `stdlib/` modules (`cli`, `graph`, `itertools`, `matrix`, `path`, `stats`, `test`, `text`, `validate`) remain outside `edk/edk-release.json` pending owner packaging approval.

### 2.3 Compiler Built-in Wrapper & Value Helpers
Implemented directly in `compiler/m1/sema/SemanticAnalyzer.Builtins.cs`:
- Static constants & utility methods on **`Byte`**, **`Short`**, **`Integer`**, **`Long`**, **`Float`**, **`Double`**, **`Character`**, **`Boolean`**, and **`String`** (`MIN_VALUE`, `MAX_VALUE`, `SIZE`, `parse`/`parseInt`/etc., `toHexString`, `compare`, `isNaN`, `Character.isDigit`/`isLetter`/`isWhitespace`/`toUpperCase`, `String.fromChar`/`join`/`isNullOrEmpty`, etc.).

### 2.4 Observed Gaps & Codebase Constraints to Respect
1. **EDK `era.base` Drift:** `edk/modules/era.base/` already includes `errors.era`, but does **not** yet contain `types.era`, and `edk/modules/era.base/io.era` lags behind `stdlib/io/io.era`. Wave 1 must sync `era.base` and update `edk/edk-release.json`.
2. **`ModuleLoader.MapShortEdkAlias` `"random"` Alias:** `compiler/m1/sema/ModuleLoader.cs` currently maps short name `"random"` to `era.base/collections.era` (`type Random` already lives in `stdlib/collections/collections.era`). Therefore, enhanced PRNG/distributions must either extend `Random` inside `collections.era` or use non-colliding names such as `Rng` / `Distributions` / `Stats` in `stdlib/stats/stats.era`.
3. **Reserved Future Keywords (23 active blockers):** `extends`, `interface`, `abstract`, `override`, `implements`, `enum`, `match`, `with`, `this`, `borrow`, `own`, `move`, `final`, `class`, `Class`, `public`, `private`, `protected`, `super`, `async`, `await`, `package`, `import` are currently **rejected by the lexer/parser**.
   - **Rule for Waves 1–3:** Do **not** use any of those 23 words as type names, method names, parameter names, or local variables in `.era` files. Model contracts via concrete generic `type`s and composition until Wave 4 unreserves `extends` & `interface`.

---

## 3. Coverage Tiers for `NEBULA_CATALOGUE.md`

To build high-value libraries without drowning the runtime in obsolete APIs, [NEBULA_CATALOGUE.md](NEBULA_CATALOGUE.md) is triaged into three tiers:

- **Tier A — Core Standard Library (`stdlib/` + `era.base` — Pure ERA, Zero Bloat)**:
  Lightweight language essentials (`java.lang` / `java.util` / `java.math` / `java.text` / `java.time` / `java.io` / Python `builtins` / `collections` / `itertools` / `functools` / `math` / `statistics` / `decimal` / `fractions` / `graphlib` / `heapq` / `bisect` / `re` / `pathlib` / `unittest` / `argparse` equivalents + `json`/`csv`/`toml`/`ini`/`xml` + `NebulaError`), written 100% in pure ERA.
- **Tier B — On-Demand Modular Nebulae (`era load <name>`)**:
  Heavy domain stacks packaged outside the core binary via thin typed ERA Stars + self-contained `native_ffi` / `local_runtime` / `service` adapters: Numerical (`num.numpy`, `num.scipy`), Tabular/Lakehouse (`data.pandas`, `data.polars`, `data.statsmodels`, `data.duckdb`, `data.arrow`, `data.sql`, `data.http`, `data.scrape`, `data.validate`, `data.distributed`, `data.lakehouse`), Visualization (`viz.matplotlib`, `viz.seaborn`, `viz.plotly`, `viz.altair`, `viz.bokeh`, `viz.apps`), Classical ML (`ml.sklearn`, `ml.xgboost`, `ml.lightgbm`, `ml.catboost`, `ml.optuna`, `ml.explain`), Deep Learning (`dl.torch`, `dl.tensorflow`, `dl.jax`, `dl.lightning`, `dl.onnx`), LLM/RAG (`llm.transformers`, `llm.tokenizers`, `llm.datasets`, `llm.peft`, `llm.nlp`, `llm.vector`, `llm.agents`, `llm.serving`, `llm.eval`), Vision (`vision.opencv`, `vision.pillow`, `vision.skimage`), Audio (`audio.librosa`, `audio.torchaudio`), Graph/Geo (`graph.networkx`, `geo.shapely`, `geo.geopandas`), Bayesian (`bayes.pymc`, `bayes.arviz`), RL (`rl.gymnasium`, `rl.sb3`), MLOps (`mlops.tracking`, `mlops.workflows`), Web/Test (`web.router`, `test.pytest`), plus curated beginner bundles (`DataScience`, `DeepLearning`, `GenAI`).
- **Tier C — Intentionally Excluded Legacy / Out-of-Scope Baggage**:
  JDK desktop/legacy modules (`java.desktop` Swing/AWT, `java.rmi`, `java.smartcardio`, `java.management.rmi`, `java.scripting`/Nashorn, `java.xml.crypto`, `Pack200`, `CORBA`/`orb`, `jdk.editpad`) and Python runtime-specific internals (`pickle`, `marshal`, `tkinter`, `wsgiref`, `xmlrpc`, `ctypes`, `pdb`, `venv`, `ensurepip`).

---

## 4. Rollout Roadmap (`Cosmos Phase 1 -> Wave 1 Core Stdlib -> Heavy Nebulae & Systems`)

Per [SPACE_SUBSYSTEM_DECISION_2026-12-14.md](../decisions/SPACE_SUBSYSTEM_DECISION_2026-12-14.md) and [COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md](../decisions/COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md), implementation follows a clean foundation-first sequence (note: Phase S1 core and Phase 2 pure-ERA prototype Nebulae `space.echo`, `num.numpy`, `data.pandas`, `viz.matplotlib` under `nebulae/` have landed on `preview-0.2`; Wave 1 `stdlib/` expansion and native C/C++ Nebula backends remain planned):

### Phase S1 — Cosmos / Nebula Subsystem Core *(Implemented on `preview-0.2`)*
Minimal C# 5 toolchain foundation keeping `erac.exe`/`era.exe` lightweight:
- **CLI & Manifest Engine (`vm/EraMain.cs`, `loader/CosmosCli.cs`, `loader/CosmosManager.cs`, `loader/NebulaManifest.cs`):** `era load <name>[@ver]`, `era unload <name>`, `era cosmos list|search|info|update|sync|doctor|clean|init|migrate` (plus one-release legacy `era space ...` / `to Space` / `from Space` aliases); `nebula.json` (`"stars"`, `nebula-abi-1`), `era.cosmos.json`, `era.cosmos.lock`, `.era/cosmos/index.json`, shared global cache (`%LOCALAPPDATA%\Era\nebulae\` / `~/.era/nebulae/`, `ERA_COSMOS_HOME`), SHA-256 verification, offline/local-folder + GitHub Releases installs.
- **Compiler Module Loader Hook (`compiler/m1/sema/ModuleLoader.cs`):** `ProbeCosmosModules(...)` + beginner-friendly missing-Nebula compile hint (`Nebula '<alias>' (package) is not loaded. Run: era load <alias>`).
- **6 Generic Nebula Syscalls (`bytecode/`, `loader/`, `vm/`, `gc/`):** `.erab v1.5` syscalls `79..84` (`NebulaOpen`, `NebulaCall`, `NebulaCallBin`, `NebulaClose`, `NebulaInfo`, `NebulaAvailable`), `loader/NebulaBridge.cs` (`LocalRuntimeAdapter`, `ServiceAdapter`, `NativeFfiAdapter` skeleton), `GcHeap` external handle finalization, and `NebulaError` (with one-release `SpaceError` compatibility) in `stdlib/errors/errors.era`.
- **Self-Test Verification:** Reference Nebula (`nebulae/space.echo/`) + M1 end-to-end tests (`CosmosTests.cs`, `NebulaPhase2Tests.cs`, `--frozen`, `--no-experimental`, `doctor --json`, `era cosmos migrate`, `catch NebulaError` / legacy `catch SpaceError`).

### Wave 1 — Pure ERA Core Standard Library & Formats *(Plan — Next Swarm Target)*
Zero core binary bloat; pure `.era` libraries with full `throws`/`Error` integration and M1 tests:

| Area | Files (`use` Name) | Planned Types & Key Capabilities | Maps From (`NEBULA_CATALOGUE.md`) |
|---|---|---|---|
| **Collections & Priority Structures** | `stdlib/collections/collections.era` (`Collections`) | Add `PriorityQueue<T>` (min/max binary heap), `OrderedMap<K, V>`, `Counter<T>`, `DefaultMap<K, V>`, `Collections.binarySearch` / `sortDesc` / `reverse` / `shuffle` / `chunk` / `zip` / `flatten`, `Random` seeded helpers (`nextGaussian`, `choice`, `sample`) | `java.util`, `collections`, `heapq`, `bisect`, `random` |
| **Graphs & DAGs** | `stdlib/graph/graph.era` (`Graph`) | `Graph<T>`, `DiGraph<T>`, `WeightedEdge<T>`, BFS, DFS, shortest path (Dijkstra / Bellman-Ford), topological sort (`TopologicalSorter`), cycle detection (`CycleError` / `StateError`), connected components, MST | `graphlib`, `networkx`, `scipy.sparse.csgraph` |
| **Iterators & Functional Helpers** | `stdlib/itertools/itertools.era` (`IterTools`) | `IterTools`: `rangeStep`, `enumerate`, `zipLists`, `chain`, `chunked`, `windowed`, `pairwise`, `takeWhile`, `dropWhile`, `combinations`, `permutations`, `product`, `accumulate`, `groupByKey`, `frequencies` | `itertools`, `functools`, `operator` |
| **Math, Rational, Complex & Big Numbers** | `stdlib/math/math.era` (`Math`), `stdlib/types/types.era` (`Types`) | `Math`: `gcd`, `lcm`, `comb`, `perm`, `factorial`, `isqrt`, `isPrime`, `hypot`, `expm1`, `log1p`, `erf`, `gamma`, `atan2`, `sinh`, `cosh`, `tanh`, `lerp`, `clampInt`/`clampDouble`. `Types`: `Fraction` (`numerator`, `denominator`, exact `+ - * /`, `reduce`), `Complex` (`real`, `imag`, polar, `+ - * /`, `abs`, `pow`), `BigInt.sqrt` & `BigDecimal.sqrt` | `java.math`, `math`, `cmath`, `fractions`, `numbers` |
| **Statistics & Distributions** | `stdlib/stats/stats.era` (`Stats`) | `Stats`: `mean`, `median`, `mode`, `variance`, `stdev`, `pvariance`, `pstdev`, `quantiles`, `percentile`, `iqr`, `covariance`, `correlation`, `linearRegression`, `zScores`, `minMaxScale`; `NormalDist` (`pdf`, `cdf`, `zScore`); `Rng` (seeded Xorshift/LCG utilities) | `statistics`, `scipy.stats` (core) |
| **Text, Formatting & String Utils** | `stdlib/text/text.era` (`Text`) | `Text`: `format` (`{}` positional templates), `padLeft`, `padRight`, `center`, `titleCase`, `capitalize`, `wrap`, `dedent`, `indent`, `truncate`, `levenshtein`, `similarity`, `startsWithAny`, `countOccurrences`, `isBlank`, `lines`, `words` | `java.text`, `textwrap`, `difflib`, Python `str` & `string` helpers |
| **Paths, Temp & Tree Ops** | `stdlib/path/path.era` (`Paths`) | `PathInfo`: `join`, `normalize`, `basename`, `dirname`, `stem`, `extension`, `withExtension`, `isAbsolute`, `parts`, `asPosix`; `Paths`: glob pattern match (`fnmatch`), safe path join, temp file naming helpers | `java.nio.file.Path`, `pathlib`, `fnmatch`, `os.path` |
| **Time Extensions (`Duration`, `Stopwatch`, `LocalDate`, `LocalTime`)** | `stdlib/time/time.era` (`Time`) | Extend `Time` / add `Duration` (`ofMillis`/`ofSeconds`/`ofMinutes`/`ofHours`/`totalSeconds`/`add`/`compareTo`), `Stopwatch` (`start`/`stop`/`elapsedMs`/`reset`), `LocalDate` (`isLeapYear`, `daysInMonth`, `dayOfWeek`, `plusDays`, `toIso`), `LocalTime` (`toIso`, `plusSeconds`) | `java.time` (`Duration`, `LocalDate`, `LocalTime`), `datetime`, `calendar` |
| **Config & Structured Data** | `edk/modules/era.data/toml.era` (`era.data.toml`), `ini.era` (`era.data.ini`), `xml.era` (`era.data.xml`) | Pure-ERA parsers/serializers: `Toml.parse`/`stringify`, `Ini.parse`/`stringify`, `XmlNode` + `Xml.parse`/`stringify` (throwing `ParseError` on malformed input) | `tomllib`, `configparser`, `xml.etree.ElementTree`, `java.util.Properties` |
| **Native Unit Testing** | `stdlib/test/test.era` (`Test`) | `TestSuite`, `Assertions` (`assertEqual`, `assertNotEqual`, `assertTrue`, `assertFalse`, `assertApprox`, `assertContains`, `assertThrowsMessage`, `failTest`), `TestReport` summary printer | `unittest`, `pytest` (core) |
| **CLI Arg Parser & Validation** | `stdlib/cli/cli.era` (`Cli`), `stdlib/validate/validate.era` (`Validate`) | `CliParser` (`addFlag`, `addOption`, `addPositional`, `parse`, `helpText`), `CliArgs`; `Validator` (`requireNotBlank`, `requireRange`, `requireMinLength`, `isEmail`, `isUrl`, `isNumeric`, returning structured error list or throwing `InvalidArgumentError`) | `argparse`, `pydantic` (core field validation) |

---

### Wave 2 / Nebula Phase 2 — Flagship Data, Numerical & Visualization Nebulae (`era load <name>`) *(Plan — Native Backends)*
Delivered as Nebulae (thin ERA Stars + self-contained `native_ffi` / `local_runtime` adapters, **not** bundled into core `era.exe`), building on the pure-ERA prototypes under `nebulae/`:
- `num.numpy`, `num.scipy`, `data.statsmodels` (`NDArray`, `LinAlg`, `Fft`, `Optimize`, `Signal`, `OLS`/`ARIMA`).
- `data.pandas`, `data.polars`, `data.duckdb`, `data.arrow` (`Series`, `DataFrame`, `LazyFrame`, SQL analytics, Parquet/IPC).
- `viz.matplotlib`, `viz.seaborn`, `viz.plotly`, `viz.altair` (SVG/PNG/HTML figure & interactive chart generation).

---

### Wave 3 / Nebula Phase 3 — Classical ML & Inference Nebulae *(Plan)*
Thin ERA Stars backed by self-contained native engines (`native_ffi` / `local_runtime` + zero-copy `NebulaCallBin`):
- `ml.sklearn` (`StandardScaler`, `MinMaxScaler`, `OneHotEncoder`, linear/tree/forest/clustering/PCA/metrics, `Pipeline`).
- `ml.lightgbm`, `ml.xgboost`, `ml.catboost`, `ml.optuna`, `ml.explain` (`SHAP`/`LIME`), and `dl.onnx` (ONNX Runtime inference).

---

### Wave 4 — Language Polymorphism, OS Systems & Hosted Nebula Catalog *(Plan)*
Requires **compiler & VM upgrades** (separate Architecture Proposal required per `AGENTS.md`):
1. **Language Upgrades:** Unreserve `interface`, `extends`, `abstract`, `override`, `enum`, `async`, `await` -> enables polymorphic `Comparable`, `Iterable`, `AutoCloseable`, `Stream` / `Channel` / `Estimator` interfaces across `stdlib/` and Nebula facades.
2. **Core Networking / Concurrency / Compression / Crypto:** Fixed `ByteBuffer` + OS syscalls for `era.net` (`HttpClient`, `HttpServer`, `WebSocket`, TLS), `era.compress` (`gzip`/`zip`), `era.sql` (`Connection`/`PreparedStatement`/`ResultSet`), `era.concurrent` (`Future<T>`, pools, locks), and `era.crypto`.
3. **Hosted Catalog:** Connect `era load <name>` to the planned hosted catalog at `era.aisdop.tech/nebulae/catalog.json` alongside GitHub Releases & offline mirrors.

---

### Wave 5 / Nebula Phase 4–5 — Deep Learning, Vision, Audio, Geo, GenAI/LLM, Bayesian, RL & MLOps Nebulae *(Plan)*
- **Deep Learning & Multimodal Nebulae:** `dl.torch`, `dl.tensorflow`, `dl.jax`, `dl.lightning`, `vision.opencv`, `vision.pillow`, `vision.skimage`, `audio.librosa`, `audio.torchaudio`, `geo.shapely`, `geo.geopandas`, `graph.networkx`.
- **LLM/RAG, Bayesian, RL & MLOps Nebulae:** `llm.transformers`, `llm.tokenizers`, `llm.datasets`, `llm.peft`, `llm.nlp`, `llm.vector` (FAISS/Qdrant/Chroma), `llm.agents`, `llm.serving` (vLLM/Ollama HTTP), `llm.eval`, `bayes.pymc`, `bayes.arviz`, `rl.gymnasium`, `rl.sb3`, `mlops.tracking` (`mlflow`/`wandb`), `mlops.workflows`.

---

### Wave 6 — Optional Native Acceleration & `EraBackendFramework` *(Plan)*
- **Unified Native/GPU Acceleration** across Nebulae (while core `erac`/`era` always preserve the independent toolchain).
- **ERA Forge** (proposed backend framework for ERA): DI container, declarative HTTP routing (`web.router`-style ergonomics), middleware, config binding, ORM/SQL repositories, JWT security, OpenAPI spec generation, and test client built cleanly on core `stdlib/` + Wave 4 systems + Nebulae.

---

## 5. Execution Blueprints (`Phase S1 Implemented -> Wave 1 Next`)

### 5.1 Step A — Cosmos / Nebula Phase 1 Scope *(Implemented on `preview-0.2`)*
Core Cosmos / Nebula subsystem components now in place on `preview-0.2`:
1. **ABI & Module Loader** (`bytecode/`, `loader/`, `compiler/m1/sema/ModuleLoader.cs`): `.erab v1.5` 6 generic Nebula syscalls (`79..84`), `ErabValidator` checks (preserving `v1.0`–`v1.4` unchanged), and `ModuleLoader.ProbeCosmosModules(...)` + missing-Nebula diagnostics.
2. **VM Runtime & Bridge** (`loader/NebulaBridge.cs`, `vm/VirtualMachine.cs`, `gc/GcHeap.cs`, `stdlib/errors/errors.era`, `edk/modules/era.base/errors.era`): `INebulaAdapter` (`LocalRuntimeAdapter`, `ServiceAdapter`, `NativeFfiAdapter` skeleton), timeouts, `NebulaError` (with one-release `SpaceError` compatibility), and `GcHeap` external handle finalization.
3. **CLI & Package Manager** (`vm/EraMain.cs`, `loader/CosmosCli.cs`, `loader/CosmosManager.cs`, `loader/NebulaManifest.cs`): `era load <name>`, `era unload <name>`, `era cosmos list|search|info|update|sync|doctor|clean|init|migrate`, alias normalization, SHA-256 verification, atomic staging, `era.cosmos.json` / `era.cosmos.lock` / `.era/cosmos/index.json`, legacy Space compatibility, and local + GitHub Release archive resolution.
4. **Tests & Demos** (`tests/m1/`, `examples/`): Self-contained reference Nebula (`nebulae/space.echo/`), pure-ERA prototype Nebulae (`num.numpy`, `data.pandas`, `viz.matplotlib`), `examples/nebula_echo_demo.era`, `examples/nebula_datascience_demo.era`, and M1 unit/E2E tests (`CosmosTests.cs`, `NebulaPhase2Tests.cs`).

---

### 5.2 Step B — Wave 1 Core `stdlib/` Swarm Blueprint *(Plan — Next)*

With Cosmos Phase 1 in place, run this `/swarm` configuration to implement **all of Wave 1 pure-ERA core `stdlib/`** in parallel with zero merge conflicts.

#### Pre-Flight Model & Quota Check
- Requested models: **`Claude Opus 5.5 (High)`** (`claude-opus-5-5-high`) + **`Gemini 4 Neon (High)`** (`gemini-4-neon-high`).
- *Note:* If `claude-opus-5-5-high` reports third-party `RESOURCE_EXHAUSTED (429)` at launch time, wait for the 5-hour quota reset before running, or fall back to `gemini-4-neon-xhigh`.

#### Disjoint Worker Ownership & Model Assignment

| Worker Name (`<= 24 chars`) | Model | Strictly Owned Paths (No Overlaps) | Scope |
|---|---|---|---|
| `lib-collections-graph` | `claude-opus-5-5-high` | `stdlib/collections/`, `stdlib/graph/`, `stdlib/itertools/` | `PriorityQueue<T>`, `OrderedMap<K,V>`, `Counter<T>`, `DefaultMap<K,V>`, `Collections` sort/search/chunk/zip helpers, `Random` extras; new `Graph`/`DiGraph` + Dijkstra/toposort/cycles; new `IterTools` |
| `lib-math-stats` | `claude-opus-5-5-high` | `stdlib/math/`, `stdlib/types/`, `stdlib/stats/` | Extended `Math` (`gcd`, `lcm`, `comb`, `perm`, `factorial`, `isqrt`, `isPrime`, `hypot`, `erf`, `gamma`, hyperbolic trig, `lerp`); `Fraction` & `Complex` + `BigInt.sqrt`/`BigDecimal.sqrt` in `types.era`; new `stdlib/stats/stats.era` (`Stats`, `NormalDist`, `Rng`) |
| `lib-text-data-tools` | `gemini-4-neon-high` | `stdlib/text/`, `stdlib/path/`, `stdlib/time/`, `stdlib/test/`, `stdlib/cli/`, `stdlib/validate/`, `edk/modules/era.data/toml.era`, `edk/modules/era.data/ini.era`, `edk/modules/era.data/xml.era` | New `Text`, `Paths`/`PathInfo`, extended `Time`/`Duration`/`Stopwatch`/`LocalDate`/`LocalTime`, new `Test` assertions/suite, new `Cli`/`CliParser`, new `Validate`/`Validator`, plus `Toml`, `Ini`, `Xml` (`era.data.*` — leave `json.era` and `csv.era` untouched) |
| `lib-edk-tests` | `gemini-4-neon-high` | `edk/modules/era.base/`, `edk/edk-release.json`, `tests/m1/`, `examples/` | Sync `edk/modules/era.base/` (copy `errors.era`, `types.era`, updated `io.era`, `collections.era`, `math.era`, `time.era`), update `edk/edk-release.json` for new Wave 1 modules, write `tests/m1/Wave1StdlibTests.cs` + `examples/wave1_showcase.era`, and run **all 4 sequential verification gates** after peers post ready |
| `monitor-7` | default | Read-only board monitor | Stall monitor (`swarm_monitor` skill) |

#### Mandatory Wave 1 Coding Guardrails
1. **No Reserved Keywords:** Never use any of the 23 reserved keywords (`borrow`, `match`, `with`, `this`, `final`, `own`, `move`, `extends`, `implements`, `interface`, `abstract`, `override`, `enum`, `class`, `Class`, `public`, `private`, `protected`, `super`, `async`, `await`, `package`, `import`) as variable, field, param, or method names in `.era` files.
2. **`ModuleLoader` Alias Safety:** Do **not** add `stdlib/random/` or name a standalone module `Random` because `MapShortEdkAlias` maps `"random"` -> `era.base/collections.era` (`Random` lives in `collections.era`; statistical RNG helpers belong in `Random` there or `Rng` in `stdlib/stats/stats.era`). Also verify `ModuleLoader.cs` resolution for new `stdlib/<name>/<name>.era` (`use Graph`, `use IterTools`, `use Stats`, `use Text`, `use Paths`, `use Test`, `use Cli`, `use Validate` — folder + lowercase file name matches `ProbeDir` convention cleanly!).
3. **Preserve Backward Compatibility:** Keep every existing type and method signature in `collections.era`, `math.era`, `time.era`, `types.era`, `errors.era`, `io.era`, `json.era`, `csv.era` intact so all `128` existing M1 tests and `13` UDE tests remain green.
4. **Strict C# 5 in `tests/m1/`:** No `$"..."`, `?.`, `nameof()`, `=>`, or unused variables in `.cs` test files (`LangVersion=5`, `/warn:4 /warnaserror+`).
5. **Single Build Runner Rule:** Only `@lib-edk-tests` runs `compiler\m1\build.ps1`, `tests\m1\run_tests.ps1`, `ude\tests\run_ude_tests.ps1`, and `dotnet build Era.sln --configuration Release -m:1 --disable-build-servers` sequentially after all 3 library workers post `[*-ready]`.
6. **Frozen Paths Untouched:** Never touch `AGENTS.md`, `docs/decisions/SYNTAX_FREEZE_0.1_2026-12-12.md`, `docs/plans/NEBULA_CATALOGUE.md`, `compiler/stage0/`, `runtime/ere/`, `compiler/bootstrap/`, `sources/`, `website/`, `ude/`, `compiler/`, `vm/`, `loader/`, `bytecode/`, or `gc/`.

#### Copy-Paste `/swarm` Launch Prompt for Wave 1
```text
/swarm Read docs/plans/STDLIB_BLUEPRINT.md Section 5.2 ("Step B — Wave 1 Core stdlib/ Swarm Blueprint") and implement all Wave 1 pure-ERA standard libraries cleanly with workspace:"inherit".

Spawn 4 workers + stall monitor:
1. @lib-collections-graph (model: claude-opus-5-5-high) — owns stdlib/collections/, stdlib/graph/, stdlib/itertools/
2. @lib-math-stats (model: claude-opus-5-5-high) — owns stdlib/math/, stdlib/types/, stdlib/stats/
3. @lib-text-data-tools (model: gemini-4-neon-high) — owns stdlib/text/, stdlib/path/, stdlib/time/, stdlib/test/, stdlib/cli/, stdlib/validate/, and NEW files edk/modules/era.data/toml.era, ini.era, xml.era
4. @lib-edk-tests (model: gemini-4-neon-high) — owns edk/modules/era.base/, edk/edk-release.json, tests/m1/, examples/

Rules: Follow Section 5.2 guardrails strictly (no 23 reserved keywords in .era, keep all existing APIs intact, strict C# 5 in tests/m1/, single sequential build runner = @lib-edk-tests, never touch compiler/, vm/, loader/, bytecode/, gc/, website/, ude/, or frozen files). Verify build.ps1, run_tests.ps1, run_ude_tests.ps1, and dotnet build Era.sln --configuration Release pass with 0 warnings/errors.
```
