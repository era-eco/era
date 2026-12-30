# ERA Private Trial Guide (20-User Kit)

Run this two-stage private trial using the exact standalone release bundles (`era-0.3.0-linux-x64.tar.gz`, `era-0.3.0-osx-arm64.tar.gz`, or `era-0.3.0-win-x64.zip`). No `ERA_ROOT`, no Python, and no virtualenv are required.

> **Platform note (`num.numpy`):**
> - **Linux / macOS** bundles default to the native C11 runtime and include offline OpenBLAS/LAPACKE `num.numpy` (`OpenBLAS/LAPACK: true`).
> - **Windows** bundles currently run on the managed C# VM (.NET) and ship the clearly labeled managed fallback (`OpenBLAS/LAPACK: false`) until SignPath Foundation RSA code signing is approved after the repository goes public.

---

## Quick Start (2 Minutes — One-Step Setup)

1. Extract the bundle for your OS and run the built-in setup script (no administrator / `sudo` required):
   - **Windows:** Extract `era-0.3.0-win-x64.zip`, then double-click **`setup.cmd`** inside the folder (installs to `%LOCALAPPDATA%\Programs\Era`, updates your User `PATH`, and adds an **ERA UDE** Desktop shortcut). Open a **new** PowerShell / CMD window afterward.
   - **macOS / Linux:**
     ```bash
     tar -xzf era-0.3.0-*.tar.gz
     cd era-0.3.0-*
     ./setup.sh
     ```
     Then open a new terminal (or `source ~/.zshrc` on macOS / `source ~/.bashrc` on Linux).
2. Confirm the install works with zero manual environment variables:

```bash
era --version
era sdk
```

3. Copy `examples/trial/` to a scratch folder (for example `~/era-trial` or `%TEMP%\era-trial`) so you can edit freely without changing the kit originals.

---

## Task 1 — First CSV Report

Goal: compile and run `csv_report.era` against `orders.csv` with strict Guardian checks passing cleanly.

```bash
cd era-trial
era check --strict csv_report.era
era run csv_report.era
```

Confirm you see:
- `era check --strict csv_report.era` exits `0` with zero warnings and zero errors.
- `era run csv_report.era` prints the summary report for `orders.csv` (5 rows, 58 total units, `$450.00` total revenue, top product `Backpack` at `$135.00`).

The report expects the header `product,units,price_cents` and three fields per record. Product names are trimmed and case-sensitive. Units and prices must be nonnegative whole numbers. Returns are outside this example. Values and accumulated totals must fit signed 64-bit integers. An input error stops the report and identifies the CSV record, counting the header as row 1.

The top product is ranked by combined revenue across all its orders. In a tie, the first product to reach the winning total keeps first place. A header without orders yields zero totals and no top product.

---

## Task 2 — Self-Repair (Unaided)

Goal: diagnose and fix **all 5 seeded error files** using only Guardian output and runtime hints. **Do not use AI assistance** for this task.

From `era-trial/errors/`:

| File | What to run | Focus |
|---|---|---|
| `index.era` | `era check index.era` then `era run index.era` | Out-of-bounds list access |
| `divide.era` | `era check divide.era` then `era run divide.era` | Integer division by zero |
| `modulo.era` | `era check modulo.era` then `era run modulo.era` | Integer modulo by zero |
| `null.era` | `era check null.era` then `era run null.era` | Null field access |
| `parse.era` | `era run parse.era` (reads `invalid.csv`) | Invalid integer text in CSV |

Pass criteria per file:
1. Read the Guardian/runtime message and identify the root cause without external hints.
2. Edit the file (or `invalid.csv` only if you want to verify both data and code handling) so `era check --strict <file>` and `era run <file>` both exit `0`.
3. Record time taken and whether any diagnostic message felt unclear or misleading.

---

## Task 3 — Week-2 Reuse

Goal: adapt `csv_report.era` to run against `orders_week2.csv` (same `product,units,price_cents` schema, 5 new rows).

Requirements:
1. Point the report at `orders_week2.csv` (or pass the filename in cleanly).
2. Add one practical enhancement of your choice, such as:
   - Filtering out rows below a minimum revenue or unit threshold, or
   - Sorting/printing line items by revenue descending.
3. Verify both `era check --strict` and `era run` exit `0`.

Expected baseline totals for `orders_week2.csv` (before filtering): 5 rows, 58 total units, `$673.50` total revenue, top product `Headphones` (`$178.00`).

---

## Scorecard & Decision Gates

Record one row per participant (pass/fail, minutes elapsed, OS, top friction point).

| Stage | Cohort | Pass Gate | Action if Missed |
|---|---|---|---|
| **Stage A** (Week 1 kill-switch) | `n = 5` | **≥ 4 / 5** finish **Task 1** solo in **≤ 30 min** | **Pause new features** and fix onboarding / install / diagnostics first |
| **Stage B** (Weeks 2–3) | `n = 20` total | **≥ 16 / 20** finish **Task 1** solo in **≤ 30 min** | Hold broad release until Task 1 friction is fixed |
| | | **≥ 14 / 20** complete **Task 2** self-repair unaided | Improve Guardian and runtime hint messages for failing cases |
| | | **≥ 8 / 20** complete **Task 3** week-2 reuse | Simplify CSV/stdlib ergonomics or starter templates |

### External Nebula Author Check (`n = 2`)

Alongside Stage B, have **2 external C/C++ authors** build and run a minimal `nebula-abi-1` shared library (see `runtime/c/include/era/era_nebula.h` and `nebulae/space.echo/`) in **< 60 min unaided**.

> **Security & trust model note:** Native `.so` / `.dylib` Nebulae run **in-process and unsandboxed** inside the ERA runtime — the same trust model as Python C extensions. Only load native Nebulae from sources you trust.

---

## Feedback to Capture per Participant

- OS & bundle name (`linux-x64`, `osx-arm64`, or `win-x64`)
- Task 1 / Task 2 / Task 3 pass/fail and elapsed minutes
- Any diagnostic message that confused you or took more than 2 minutes to interpret
- One sentence on what would make you use ERA again next week
