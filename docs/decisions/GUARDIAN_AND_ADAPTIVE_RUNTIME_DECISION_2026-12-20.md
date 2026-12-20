# Decision: Guardian, Readable Runtime Errors, Adaptive Memory, and the Assistant Nebula

**Status:** Accepted (product owner, in chat, 2026-12-20). The open details in Section 7 still need decisions before the parts they affect are built. Not implemented yet.
**Date:** 2026-12-20
**Author:** Claude (drafted for the product owner)
**Decision owner:** Product owner
**Extends:** [C_RUNTIME_PROPOSAL_2026-12-20.md](C_RUNTIME_PROPOSAL_2026-12-20.md)

## 1. The idea and how it is built

The product owner's idea: an agent inside the compiler that catches runtime errors before the program runs, and an agent inside the runtime that decides how to create and free memory efficiently. Both run locally, make no cloud calls, are built only for ERA, and explain problems in readable language in the terminal.

**Decision:** build these "agents" as **deterministic analysis and tuning**, not as AI models inside the compiler or runtime.

| Reason | Detail |
|---|---|
| Size | A local language model is hundreds of megabytes; ERA must stay lightweight |
| Speed | Memory decisions happen millions of times per second, each in nanoseconds; a model needs milliseconds per answer |
| Trust | A compiler must give the same answer for the same code every time, and must not report errors that do not exist |
| Testability | Deterministic behaviour can be tested exactly; model output cannot |

A real AI model is still offered, but only as an optional Nebula that stays out of the compile and run path (Section 5).

## 2. Guardian (inside `erac`)

Guardian is a set of checks that runs after type checking, on every compile.

**What it finds first (v1):**

| Check | Example |
|---|---|
| Possibly `null` value used | A variable that may still be `null` has a method called on it |
| Index that can be out of range | `list.get using 5` when the list is known to hold 3 items; `loop i from 0 to list.size` (one past the end) |
| Division by a value that can be zero | `a / b` where `b` can be `0` on some path |
| Loop that can never end | `loop while true` with no `break`, `return`, or `throw` |
| Variable used before it is set | A variable read on a path where nothing has been assigned to it |
| Unused variables, unreachable code | Code after `return`; a variable that is never read |
| Missing `return` | A function with `returns int` that can reach its end without returning |

**Rules:**
- An **error** stops compilation only when Guardian can *prove* the problem. When the problem only *may* happen, Guardian reports a **warning**. This keeps false errors out.
- Every message says what is wrong, where, why, and how to fix it, in plain words. Example:
  ```
  Main.era:14:20  warning: 'names' may have fewer than 6 items here.
      14 |  String first = names.get using 5;
  Positions in a list start at 0. Check 'names.size' first,
  or loop with 'loop each name in names'.
  ```
- Guardian runs in three places: `erac` (every compile), `era check` (check without running), and `era watch` (re-checks on every file save and prints to the terminal). The VS Code extension shows the same messages through the language server.
- **Time budget:** Guardian adds no more than about 20% to compile time on the test programs.
- It is built in the current C# compiler, so it helps learners before the C runtime exists.

## 3. Readable runtime errors

When a program still fails while running, the error shows:
- the file, line, and source line
- the chain of calls that led there
- the values involved, where known (for example the list size and the index asked for)
- a hint

This needs a line table in `.erab` (the planned `v1.6`). The current C# VM gets it first, so beginners benefit now. The C runtime implements the same format.

## 4. Adaptive memory (inside the C runtime)

The runtime watches how each program uses memory and adjusts, using fast fixed rules with no model:

| Rule | What it does |
|---|---|
| Nursery sizing | If most new objects die young, keep the nursery small (short pauses); if many survive, grow it |
| Pretenuring | If objects created at one place in the code usually live long, create them directly in the old generation |
| Escape analysis (compiler) | Objects that never leave their function do not go on the heap at all |
| External memory pressure | Large native buffers (tensors) count towards when to collect |
| Isolate-local decisions | Each isolate tunes itself, so threads never wait on each other |

- **Reproducibility.** Every adaptive choice can be fixed with a flag (for example `--gc-nursery=8m --gc-adaptive=off`), so benchmarks and production can be made repeatable.
- **Visibility.** `era run --gc-stats` prints what the memory manager did and why.

## 5. Assistant Nebula (optional, local AI)

- `era load assistant` installs it; `era explain` uses it to explain an error or a piece of code in more depth and suggest fixes.
- **Local by default.** The model runs on the developer's machine with no network calls. A team can later point it at its own server ("infrastructure mode"); this is never on by default.
- **Never required, never in the path.** `erac` and `era` work exactly the same with or without it, and never wait for it.
- It follows the accepted Nebula rules: manifest, lockfile, and SHA-256 checks.

## 6. Order of work

| Step | Work | Depends on |
|---|---|---|
| 1 | Line table in `.erab v1.6`; readable runtime errors in the C# VM | — |
| 2 | Guardian v1 checks, `era check`, `era watch` | Step 1 for line positions |
| 3 | Guardian messages in the language server and VS Code | Step 2 |
| 4 | Adaptive memory rules and `--gc-stats` | C runtime phases P2–P3 |
| 5 | Assistant Nebula | Nebula renaming done; model choice (G4) |

## 7. Open details

| # | Detail | Recommendation |
|---|---|---|
| G1 | Which Guardian findings are errors and which are warnings | Errors only when proven (Section 2) |
| G2 | How to silence a warning on one line | `// guardian: ignore <check-name>` with the reason after it |
| G3 | Whether warnings can be made errors for CI | Yes: `erac --strict` |
| G4 | Which local model the Assistant Nebula uses, and its license | Decide when step 5 starts; must allow redistribution |
