# Decision: Cosmos, Nebula, and Star — Naming for ERA's Package System

**Status:** Accepted (product owner, in chat, 2026-12-20). Decisions N1–N6 are accepted as recommended in Section 7. Not implemented yet.
**Date:** 2026-12-20
**Author:** Claude (drafted for the product owner)
**Decision owner:** Product owner
**Changes:** Only the names in [SPACE_SUBSYSTEM_DECISION_2026-12-14.md](SPACE_SUBSYSTEM_DECISION_2026-12-14.md). The architecture accepted there (core vs. add-on boundary, self-contained native adapters first, lockfiles with SHA-256 checks) stays the same.

## 1. The three names

| Level | Name | Meaning | Familiar equivalent |
|---|---|---|---|
| 1 | **Cosmos** | The environment that holds what a project or machine has installed | Python virtual environment, `node_modules`, Maven local repository |
| 2 | **Nebula** (plural **Nebulae**) | One installable bundle with a version, a manifest, and one or more modules | Python package, npm package, Maven artifact |
| 3 | **Star** | One module inside a Nebula that code can `use` | Python module, Java package, JavaScript module |

In one sentence: **a Star lives inside a Nebula, and Nebulae are loaded into the Cosmos.**

Today the word "Space" does two jobs: it names the environment ("load numpy *to Space*") and each package ("the `num.numpy` Space"). The new names split those two jobs and add a name for single modules.

## 2. What changes, mapped from today's code

| Today | Proposed | Where it is today |
|---|---|---|
| `era load numpy to Space` | `era load numpy` (into the project's Cosmos) | `loader/SpaceCli.cs` |
| `era unload numpy from Space` | `era unload numpy` | `loader/SpaceCli.cs` |
| `era space list\|search\|info\|update\|sync\|doctor\|clean\|init` | `era cosmos list\|search\|info\|update\|sync\|doctor\|clean\|init` | `loader/SpaceCli.cs` |
| A Space package (`spaces/num.numpy/`) | A Nebula (`nebulae/num.numpy/`) | `spaces/` |
| Package manifest `space.json` | `nebula.json` | `loader/SpaceManifest.cs` |
| `"exports"` in `space.json` (for example `"NumPy": "facades/numpy.era"`) | `"stars"` in `nebula.json` | `loader/SpaceManifest.cs` |
| Project manifest `era.space.json` | `era.cosmos.json` | `loader/SpaceManifest.cs` |
| Lockfile `era.space.lock` | `era.cosmos.lock` | `loader/SpaceManifest.cs` |
| Project index `.era/space/index.json` | `.era/cosmos/index.json` | `loader/SpaceManifest.cs` |
| `ERA_SPACE_HOME` | `ERA_COSMOS_HOME` | `loader/SpaceManifest.cs` |
| Shared cache `%LOCALAPPDATA%\Era\spaces\`, `~/.era/spaces/` | `...\Era\nebulae\`, `~/.era/nebulae/` | `loader/SpaceManifest.cs` |
| ABI tag `space-abi-1` | `nebula-abi-1` | `space.json` files |
| `SpaceError` | `NebulaError` | `stdlib/errors/errors.era` |
| Syscall names `SpaceOpen` … `SpaceAvailable` (79–84) | `NebulaOpen` … `NebulaAvailable`, **same numbers** | `bytecode/NativeSyscalls.cs` |
| Planned catalog `era.aisdop.tech/spaces/catalog.json` | `era.aisdop.tech/nebulae/catalog.json` | Not built yet; hosting decision |
| C# class names (`SpaceManager`, `SpaceCli`, …) | `CosmosManager`, `CosmosCli`, `NebulaManifest`, … | `loader/` |

How code uses a Star does not change: `use NumPy` keeps working. The name after `use` is the Star's name from `nebula.json`.

## 3. Compatibility

ERA is before its public beta, so a clean rename is acceptable. To avoid breaking anyone who already tried Spaces:

- For one release, the old commands (`to Space`, `era space …`) and file names (`space.json`, `era.space.json`, `era.space.lock`, `ERA_SPACE_HOME`) still work and print a one-line note pointing to the new name.
- `era cosmos migrate` renames a project's files.
- Syscall numbers do not change, so compiled `.erab` files keep running.
- The ABI tag `space-abi-1` is still accepted alongside `nebula-abi-1`.

## 4. Keeping it clear for beginners

The cosmic names are memorable but do not explain themselves the way "package" and "module" do. To keep ERA easy to learn and to transfer to other languages:

- Docs and `era help` use the familiar word on first mention: "a Nebula (a package)", "a Star (a module)".
- Error messages name both: "Nebula 'numpy' (package) is not loaded. Run: era load numpy".
- The Learn page gets a short table matching Cosmos/Nebula/Star to pip/npm/Maven.

## 5. What a Nebula can hold: the big Python library list

The product owner's list (NumPy, pandas, PyTorch, transformers, scikit-learn, and so on) becomes the Nebula catalogue. Users load only what they need, when they need it. There are three ways a Nebula can provide such a library, and which one is used decides what "ERA supports PyTorch" really means:

| Way | How it works | Good for | Honest limits |
|---|---|---|---|
| **Pure ERA** (`inproc_reference`, today's `num.numpy`, `data.pandas`, `viz.matplotlib`) | The functions are rewritten in ERA | Small, teachable subsets | Not the real library; slow for heavy maths |
| **Native C/C++** (`native_ffi`, through `era_nebula.h` in the C runtime proposal) | ERA calls an existing C/C++ library directly | ONNX Runtime, libtorch, Arrow, DuckDB, OpenBLAS, OpenCV, SQLite | The library must have a C or C++ interface |
| **Out-of-process worker** (`local_runtime`) or **service** | A separate process or server does the work | Libraries that exist only in Python | Needs that process or server present; experimental-only under the accepted Space policy |

**Recommendation:** build the important Nebulae on native C/C++ libraries. Most well-known Python AI libraries are themselves built on C/C++ engines that ERA can call directly:

- PyTorch → libtorch
- ONNX → ONNX Runtime
- pandas, polars, pyarrow → Apache Arrow, DuckDB
- NumPy-style maths → OpenBLAS, LAPACK
- OpenCV → OpenCV

This keeps the accepted "no Python needed" rule. The full catalogue and build order belong in `docs/plans/NEBULA_CATALOGUE.md` (a plan, moved from `LIBARIES_PLANNED.md`).

## 6. Plan

1. Approve this document.
2. Rename in one focused change: loader, CLI, manifests, `spaces/` → `nebulae/`, `SpaceError`, tests, examples, docs, and website. Add the compatibility aliases from Section 3.
3. Full test suites and the Space tests must pass unchanged apart from the names.
4. Update the CHANGELOG with the breaking renames and the aliases.

## 7. Decisions (accepted 2026-12-20 as recommended)

| # | Decision | Recommendation |
|---|---|---|
| N1 | Approve Cosmos / Nebula / Star and the mapping in Section 2 | Approve |
| N2 | Plural: "Nebulae" or "Nebulas" | "Nebulae" in docs; the CLI accepts both |
| N3 | Command form: `era load numpy` or `era load numpy into Cosmos` | `era load numpy`; also accept `into Cosmos` as optional readable words |
| N4 | Keep the old Space names as aliases for one release | Yes |
| N5 | Catalog path on `era.aisdop.tech` | `/nebulae/catalog.json` once hosting is decided |
| N6 | Build heavy Nebulae on native C/C++ libraries (Section 5) | Yes |
