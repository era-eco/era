# Decision: ERA 1.0.0 Public Release Plan

**Status:** Accepted (product owner, via `/grill-me`, 2026-12-27).
**Date:** 2026-12-27
**Decision owner:** Product owner
**Related:** [DECISIONS.md](DECISIONS.md), [C_RUNTIME_PROPOSAL_2026-12-20.md](C_RUNTIME_PROPOSAL_2026-12-20.md), [GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md](GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md), [BETA_SEQUENCING_DECISION_2026-12-21.md](BETA_SEQUENCING_DECISION_2026-12-21.md)

## Decisions locked

1. **Release bar & date:** Hold **`ERA 1.0.0`** past January 1, 2027 (Apple-style quality bar: ship only when cohesive, polished, and complete) until all three hard technical gates below pass. CLI/EDK version stays `0.3.0` until release cut.
2. **Runtime & Windows signing (\$0 student budget):** **Dual-track** launch:
   - Default `era` to the native C11 runtime on **Linux/macOS** (already passing `5.900x`–`7.805x` median speedup and `0` parity failures on `e3a98e3`).
   - Keep the C# VM (.NET) as default `era` on **Windows** until free **SignPath Foundation** open-source code signing is approved after `era-eco/era` becomes public (Apache 2.0 already satisfies license eligibility). Avoids Smart App Control blocks and requires zero upfront certificate cost.
   - Note: Microsoft Trusted Root Program requirements only allow **RSA** (not ECC/ECDSA) for Windows Smart App Control code signing.
3. **Online Nebula catalogue & artifact hosting (\$0):** Serve `era.aisdop.tech/nebulae/catalog.json` as a static file on **Vercel** alongside the ERA frontend, and store release archives/Nebula artifacts on **GitHub Releases**.
4. **Security policy (`SECURITY.md`):** Primary channel is GitHub Private Vulnerability Reporting; fallback contact is `aimat.aisdop@gmail.com`. SLAs: **72h acknowledgement / 7-day triage / 90-day coordinated disclosure**. Fix forward on latest release (no backports before `1.0.0`).
5. **Assistant Nebula local AI model (`G4`):** Deferred to **post-1.0 (`v1.1`)** so `1.0.0` remains lean, predictable, and zero-bloat.
6. **Scope boundary — deferred to post-1.0:**
   - `Pass 4D` native machine-code JIT/AOT backend
   - `BigInt` auto-promotion rules
   - UDE Phase 2 feature scope
   - Separately hosted Dockerized backend server
   - Rewriting `erac` in ERA (kept in C# per `D7`)
   - Coding-agent subscription selection remains a personal workflow choice outside `1.0.0` gates.

## Hard exit gates before tagging `ERA 1.0.0`

- [x] **Live generational GC (`gc_gen.c`)** wired into `runtime/c/src/vm.c` (relocating root scanning + `--gc-nursery=` / `--gc-adaptive=on|off` / `--gc-stats` / `--gc-gen` on `era-c run`), passing Release, ASan+UBSan, TSan, VM differential parity (`0 failed`), and benchmarks (`≥ 5.00x` median). Verified on `d409bf5` ([run 52143153833](https://github.com/era-eco/era/actions/runs/52143153833): 8/8 × 3, `6.435x` / `6.440x` median) and `3eddf82` ([run 52146914678](https://github.com/era-eco/era/actions/runs/52146914678): 9/9 × 3, `132 exact passed, 43 error-exit matched, 0 failed, 2 skipped`, `5.085x` / `5.155x` median).
- [x] **60-minute AFL++ fuzz run** on the P1–P5 C runtime with zero crashes or hangs. Verified on `3eddf82` ([run 52147227682](https://github.com/era-eco/era/actions/runs/52147227682): `afl-cc`, `file (ASan+UBSan)`, `60 min`, `177` seeds, `1,222,838` executions, `saved_crashes: 0`, `saved_hangs: 0`, plus `295/295` differential loader check).
- [x] **First real external C/C++ Nebula** wrapped via `era_nebula.h` (`nebula-abi-1`) + `dlpack_lite.h`, running from ERA with no Python required. Verified `num.numpy` backed by OpenBLAS CBLAS + LAPACKE (`01dfa77` / `3eddf82`, [run 52146914678](https://github.com/era-eco/era/actions/runs/52146914678): `test_num_numpy` PASS across Release/ASan+UBSan/TSan, `examples/nebula_openblas.era` exact output `OpenBLAS/LAPACK: true | dot: 32 | scale: 2 4 6 | mean: 2 | solve: 1 3`).
- [ ] **Release packaging:** standalone Linux/macOS/Windows bundles verified ([`Release` dry-run 52147217545](https://github.com/era-eco/era/actions/runs/52147217545): `osx-arm64` 45s, `linux-x64` 1m28s, `win-x64` 4m34s, `Publish GitHub Release` skipped), VS Code `.vsix` packaged and verified PASS (`build/vsix-45b5267f/era-language-ude-0.3.0.vsix`, `edkDiscovery.test.js` 4/4), and static `website/nebulae/catalog.json` verified against all 4 Nebula manifests. **Remaining (owner release cut):** bump `0.3.0` → `1.0.0`, re-package `.vsix`, tag `v1.0.0` to publish GitHub Releases, and deploy `website/nebulae/catalog.json` live to Vercel.
- [ ] **Post-public Windows signing follow-up:** after making `era-eco/era` public, apply to SignPath Foundation (\$0 RSA) to switch Windows to the signed native C runtime in the next release (or before `1.0.0` if approved in time).
