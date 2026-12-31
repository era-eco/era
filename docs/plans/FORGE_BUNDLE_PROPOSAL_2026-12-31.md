# Proposal: `.forge` Single-File Deployable Application Bundle

> **Status:** **Proposal** — awaits explicit product-owner approval before any compiler, bundler, or runtime changes.
> **Date:** 2026-12-31
> **Related:** [Next_Plan.md](../../Next_Plan.md#phase-3--tree-shaken-single-file-forge-server-bundle), [Framework/FORGE.md](../../Framework/FORGE.md)

---

## 1. Distinction: `.erab` vs `.forge`

- **`.erab` (implemented):** Single compiled ERA bytecode module (`v1.0`–`v1.7`).
- **`.forge` (proposed):** Single self-contained, integrity-verified deployable application bundle (`era build main.era -o app.forge`, executed via `era app.forge`) packaging only reachable modules, Stars, resources, and target-OS native libraries.

---

## 2. Measured Baseline (2026-12-31)

Across the 21 pure-ERA Nebulae currently in `nebulae/`:
- **Total combined size:** **`278,301` bytes (~272 KB)** uncompressed
- Largest pure-ERA packages: `data.pandas` (`41,720` B), `viz.matplotlib` (`34,584` B), `num.numpy` (`34,208` B), `ml.sklearn` (`23,869` B)
- Smallest: `bundle.datascience` (`2,084` B), `ml.optuna` (`4,142` B)

**Engineering takeaway:** For pure-ERA projects today, tree-shaking removes only kilobytes. The major size and cold-start benefit of `.forge` arrives when heavy native engines (`OpenBLAS`, `ONNX Runtime`, `DuckDB`, `libtorch` — tens to hundreds of MB per platform) are bundled, ensuring an app that imports only `use pd` excludes unrelated installed native packages.

---

## 3. Proposed Container Layout (Deterministic ZIP)

```text
app.forge
├── META/
│   ├── forge.json          # entry module, bytecode ABI (v1.7), target OS, capabilities, bundle format version
│   └── checksums.sha256    # SHA-256 of every member in the archive
├── bytecode/
│   ├── main.erab           # compiled entry module
│   └── deps/               # only reachable modules (linked or loaded at startup)
├── cosmos/                 # only reachable Nebula manifests + Stars (no unused packages)
├── resources/              # explicitly declared static assets/config (if any)
└── native/                 # only reachable target-OS .so / .dylib / .dll (omitted for pure ERA)
```

---

## 4. Technical Evaluation

1. **Reachability & dependency graph:** Walk static `use` imports from the entry `.era` file through local modules, EDK modules, project aliases, Stars, and transitive Nebula dependencies.
2. **Dead-code elimination:** Start with **module/Nebula-level pruning** first (simple, deterministic, easy to verify). Defer function-level dead-code elimination until profiling shows real benefit.
3. **Dynamic imports & reflection:** ERA currently has no dynamic string-based `use` or runtime reflection loader. Any future dynamic plugin mechanism must declare explicit include entries in `forge.json`.
4. **Native libraries:** Extract only reachable target-OS native libs into a content-addressed cache (`~/.era/cache/forge/<bundle-sha256>/`), verify SHA-256 before `dlopen`/`LoadLibrary`, and reuse across restarts.
5. **Reproducible builds:** Fixed DOS timestamps, ordinal path sorting, STORE or fixed-level Deflate, matching `scripts/pack-nebula.ps1` conventions.
6. **Integrity & security:** Verify `checksums.sha256` before loading; reject tampered archives by default; enforce `--frozen` and declared capability allowlists.
7. **Debugging & source maps:** Keep `.erab v1.6` line tables inside bundled `.erab` modules so production crashes retain readable file/line diagnostics (with an optional `--strip-debug` flag later).
8. **Cross-platform compatibility:** Pure-ERA `.forge` bundles are platform-independent (`target: "any"`). Native `.forge` bundles pin `--target linux-x64|osx-arm64|win-x64` and refuse to run on a mismatched OS/arch with a clear message.
9. **Version compatibility:** Record `eraAbiVersion` and `forgeFormatVersion: 1` in `META/forge.json`; reject incompatible runtimes cleanly.

---

## 5. Recommendation

- **Defer implementation** until Cosmos Central distribution and at least one non-trial native Nebula beyond `num.numpy` (such as `dl.onnx` or `data.duckdb`) establish a real multi-megabyte deployment use case.
- When approved, implement **Milestone 1** (module-level reachability + deterministic ZIP + SHA-256 verification + `era app.forge` pure-ERA execution) before adding cross-OS native extraction or function-level tree-shaking.
