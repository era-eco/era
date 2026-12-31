# Proposal: Namespace-Style Package Import Aliases (`use pd` → `pd.fromCsv(...)`)

> **Status:** **Proposal** — awaits explicit product-owner approval before any compiler, LSP, or language grammar changes.
> **Date:** 2026-12-31
> **Related:** [DECISIONS.md](../decisions/DECISIONS.md#era-router-and-project-imports-2026-12-30), [Next_Plan.md](../../Next_Plan.md#phase-2--project-imports-and-proposed-domain-layout)

---

## 1. Current Behavior vs Proposed Syntax

### Implemented today (zero grammar changes)
```bash
era load pandas as pd
```
```era
use pd

function main {
    print Pandas.parseCsvRows("name\nERA").size;
}
```
Here `pd` is a **project-local module import alias** stored in `.space/cosmos/cosmos.json`. It selects the module file during `ModuleLoader` resolution, while the exported type name remains `Pandas`.

### Proposed syntax (not implemented)
```era
use pd

function main {
    print pd.parseCsvRows("name\nERA").size;
}
```
Or, for multi-Star Nebulae:
```era
use api

function main {
    RouterApp app = api.Router.app("Orders", "1");
}
```

---

## 2. Design Analysis & Trade-offs

| Dimension | Current Module Alias (`use pd` + `Pandas.*`) | Option A: Star-Level Alias (`pd.method(...)` if 1 primary Star) | Option B: Namespace Qualifier (`api.Router.app(...)`) |
|---|---|---|---|
| **Grammar change** | None | Small (resolver binding) | Medium (`qualified.member` chains) |
| **Multi-Star Nebulae** (e.g., `data.pandas` exports `Pandas` & `DataFrame`) | Clear (both types imported) | Ambiguous unless a "primary Star" is declared in `nebula.json` | Unambiguous (`pd.Pandas`, `pd.DataFrame`) |
| **Local variable shadowing** (`int pd = 5;`) | No conflict | Must forbid or disambiguate `pd` as namespace vs value | Must forbid or disambiguate `pd` as namespace vs value |
| **Type positions** (`pd.DataFrame df = ...;`) | Uses `DataFrame` directly | Requires parser + sema support for dotted type names | Requires parser + sema support for dotted type names |
| **LSP / UDE autocomplete** | Verify project alias completion separately | Needs namespace symbol table in `EraWorkspaceService` | Needs nested namespace completion in `EraWorkspaceService` |
| **Backward compatibility** | Existing behavior | Must preserve `use pd` + `Pandas.*` | Must preserve `use pd` + `Pandas.*` |

### Key Compiler & Tooling Implications
1. **Symbol resolution (`SemanticAnalyzer`):** Introduce a `NamespaceSymbol` distinct from types, locals, and fields; reject ambiguous rebindings and decide precedence when a local variable shares the alias name.
2. **Type resolution (`Parser` + `SemanticAnalyzer`):** `pd.DataFrame df = ...;` requires dotted type annotations anywhere a `TypeRef` is parsed (locals, fields, parameters, `returns`, generics `List of pd.DataFrame`).
3. **Multiple Stars per Nebula:** `data.pandas` exports both `Pandas` and `DataFrame`; `web.router` exports `Router` and `RouterApp`. Option A needs a `"defaultStar"` manifest rule or fails cleanly with a helpful diagnostic.
4. **Collision & diagnostics:** If a project runs `era load pandas as pd` and a developer writes `pd = 1;`, the compiler must emit a single actionable diagnostic explaining the collision.
5. **Migration & testing:** Keep module-alias imports (`use pd` + `Pandas.*`) supported permanently or with a long deprecation window. Test nested source files, frozen sync, generics, LSP hover/definition/completion, and C/C# VM bytecode equivalence (no `.erab` format change should be needed — namespaces erase at compile time).

---

## 3. Recommendation

**Defer implementation until after the Stage A private trial (`n = 5`).**
- The packaged CLI supports `era load pandas as pd` + `use pd` + `Pandas.*` with the existing grammar.
- Ask Stage A participants whether calling `Pandas` after writing `use pd` actually trips them up.
- If participants struggle with the current syntax, consider **Option B**. Resolve the qualifier at compile time to ordinary `.erab` symbol references and verify behavior on both VMs.
