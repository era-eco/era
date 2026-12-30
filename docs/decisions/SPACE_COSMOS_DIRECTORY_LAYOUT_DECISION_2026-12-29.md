# Decision: Unified `.space/cosmos/` Project Layout & First-Class `to space` / `from space` CLI

**Status:** Accepted (product owner, 2026-12-29).
**Date:** 2026-12-29
**Decision owner:** Product owner
**Builds on:** [COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md](COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md) and [SPACE_SUBSYSTEM_DECISION_2026-12-14.md](SPACE_SUBSYSTEM_DECISION_2026-12-14.md).

## 1. Context

Previously, running `era load <name>` in a project created loose metadata files in the project root alongside user `.era` source files:

- `era.cosmos.json`
- `era.cosmos.lock`
- `.era/cosmos/index.json`

The product owner requested a single, clean, browsable `.space/` directory at the project root so user code stays uncluttered and installed Nebulae are clearly visible inside the project workspace.

## 2. Decision

### 2.1 Unified `.space/cosmos/` Project Directory Layout

For all new projects (and migrated projects), running `era load` or `era cosmos init` creates a single `.space/` folder at the project root:

```text
<projectRoot>/
└── .space/
    └── cosmos/
        ├── cosmos.json                        # Project manifest
        ├── cosmos.lock                        # Pinned versions & SHA-256 lockfile
        ├── index.json                         # Fast compiler/runtime Star index
        └── nebulae/
            └── <nebula-id>/
                └── <version>/
                    ├── nebula.json
                    └── facades/...            # Mirrored non-native Star files
```

- First-time `era load` creates `.space/cosmos/` with zero loose `era.cosmos.json`, `era.cosmos.lock`, or `.era/` entries in the project root.
- Subsequent `era load` and `era cosmos sync` commands reuse `.space/cosmos/`.
- Non-native files (such as `nebula.json`, `facades/*.era`, docs) are mirrored from the verified global store (`$ERA_COSMOS_HOME/store/<id>/<version>/`) into `.space/cosmos/nebulae/<id>/<version>/`. Heavy `native/` shared libraries (`.so`, `.dylib`, `.dll`) are skipped during mirroring.
- `era unload <name>` / `era cosmos remove <name>` removes `.space/cosmos/nebulae/<id>` for the unloaded Nebula and any pruned unused transitive dependencies.

### 2.2 Global Store Integrity Invariant

`CosmosIndexEntry.Path` (the `InstalledPath` read by `vm/EraMain.cs` `ResolveNativeNebulaRoute` and `scripts/verify-package.sh`) continues to point to the global store directory (`store/<id>/<version>`). This preserves native FFI SHA-256 tamper verification without duplicating native binaries inside every project folder.

### 2.3 Backward Compatibility & Migration

Resolution checks layouts in order:

1. `.space/cosmos/{cosmos.json, cosmos.lock, index.json}` (primary)
2. Root `era.cosmos.json`, `era.cosmos.lock`, `.era/cosmos/index.json` (previous root layout)
3. Legacy root `era.space.json`, `era.space.lock`, `.era/space/index.json` (legacy Space layout)

Projects already using an older root layout continue reading and updating that layout in place until migrated. Running `era cosmos migrate` upgrades both legacy `era.space.*` / `.era/space/*` files and previous root `era.cosmos.*` / `.era/cosmos/*` files into `.space/cosmos/`, removes empty `.era/space/`, `.era/cosmos/`, and `.era/` directories, and refuses to overwrite conflicting destination files atomically.

### 2.4 First-Class `to space` / `from space` CLI Phrasing

Because `.space/cosmos/` is the official project directory hierarchy, the CLI accepts these phrases as first-class forms with **no deprecation note on stderr**:

- `era load <name>[@ver] ...`
- `era load <name>[@ver] ... to space` (case-insensitive)
- `era load <name>[@ver] ... into cosmos` (case-insensitive)
- `era unload <name> ...`
- `era unload <name> ... from space` (case-insensitive)
- `era unload <name> ... from cosmos` (case-insensitive)

Legacy `era space ...`, `ERA_SPACE_HOME`, `space.json`, `era.space.json`, `era.space.lock`, and `.era/space/index.json` continue to emit one-line migration notes.

### 2.5 Pure-ERA Catalogue Additions

Five pure-ERA (`inproc_reference`, non-experimental) Nebulae are registered in `NebulaCatalog` (`loader/NebulaManifest.cs`) and `website/nebulae/catalog.json`:

- `data.validate` (`validate`, `pydantic`, `pandera`)
- `graph.networkx` (`networkx`, `nx`)
- `test.pytest` (`pytest`)
- `web.fastapi` (`fastapi`)
- `bundle.datascience` (`datascience`, `DataScience`, `ds`) — depends on `num.numpy`, `data.pandas`, `viz.matplotlib`
