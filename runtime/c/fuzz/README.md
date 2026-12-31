# AFL++ Fuzz Harness for `era-c validate`

Fuzzes the C11 `.erab` reader and validator (`era_erab_deserialize` / `era_erab_read_file` + `era_erab_validate`) with AFL++ under AddressSanitizer and UndefinedBehaviorSanitizer.

## Files

- `fuzz_validate.c`: C11 AFL++ target (uses AFL++ persistent shared-memory mode when supported by the AFL++ compiler wrapper, with a standard file-argument fallback).
- `erab.dict`: AFL++ token dictionary for `.erab` headers, versions (v1.0–v1.7), limits, and opcodes.
- `run_fuzz.sh`: builds the instrumented harness, seeds AFL++ from `runtime/c/corpus/good/`, runs for `--minutes N`, saves any crash inputs (plus symbolized ASan/UBSan repro logs) under `--out DIR/crashes/`, and exits non-zero if any crash is found.

## Usage (Linux)

```bash
sudo apt-get update && sudo apt-get install -y afl++ cmake ninja-build
bash runtime/c/fuzz/run_fuzz.sh --minutes 10 --corpus runtime/c/corpus/good --out runtime/c/fuzz/out
```

In GitHub Actions, `.github/workflows/c-runtime-compare.yml` runs this harness automatically when pushing any branch ending in `-fuzz` (60 minutes for `swarm/verifier-fuzz`, 10 minutes for other `*-fuzz` branches) or via `workflow_dispatch`.
