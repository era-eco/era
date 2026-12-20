---
trigger: always_on
description: Rules for every Antigravity swarm worker on the ERA repository
---

# ERA swarm rules

These rules add to `AGENTS.md` at the repository root. If they ever disagree, `AGENTS.md` wins.

## Ownership
- Work only on the files your brief says you own. If you need a change in a file you do not own, post it on the board for the coordinator; never edit it yourself.
- Only one worker at a time may edit `compiler/m1/parser/`.
- Do not edit `CHANGELOG.md`, `README.md`, `AGENTS.md`, anything in `docs/decisions/`, or anything under a `sources/` folder. Put a one-line changelog entry in your final report instead; the reviewer adds it.

## Branches and commits
- Work in your own working copy, on a branch named `swarm/<your-name>` made from `preview-0.2`.
- Commit only to your own branch. Never push, never merge, never commit to `main` or `preview-0.2`. The human reviewer merges.
- Small commits, each with a clear message. End every commit message with a `Co-Authored-By:` line for your model.
- Never commit secrets, tokens, keys, or personal data.

## Code rules
- C# code must compile as C# 5 (`<LangVersion>5</LangVersion>`) with warnings as errors (`/warn:4 /warnaserror+`). No newer C# features.
- No new third-party dependencies. LLVM must not become a required dependency.
- Do not make language, architecture, hosting, security, or release decisions. Accepted decisions are in `docs/decisions/DECISIONS.md`. If your task needs a new decision, stop and post the options on the board.
- The release version stays `0.3.0` until the product owner decides otherwise.

## Building and testing (Windows)
- This machine's application-control policy blocks unsigned `.exe` and `.dll` files built locally, so never try to run `bin\...\*.exe` directly.
- Build check: `dotnet build Era.sln --configuration Release` must report `0 Warning(s), 0 Error(s)`.
- Run ERA programs with `.\era.cmd run <file.era>` and compile with `.\erac.cmd <file.era>` from the repository root (PowerShell).
- The full suites run through PowerShell: `tests\m1\run_tests.ps1` (about 8 minutes) and `ude\tests\run_ude_tests.ps1`. **Only `@verifier` runs the full suites**, one at a time. Workers run the build and their own `.era` probe programs.
- `tests\m1\run_tests.ps1` compiles only the source files it lists (lines 20–32). If you add a new `.cs` file outside the folders it already globs (for example in `vm/`), add it to that list.
- New tests go in new files under `tests/m1/` (picked up automatically), using `[Test]` methods like `tests/m1/LoopSyntaxTests.cs`.

## Honesty
- Never claim a check passed unless you ran it and saw the result. Report what you ran and what you did not run.
- Docs must describe what the code does today. Mark plans as plans.
- Every code sample you put in docs or tests must compile and run with the current toolchain.

## Done means
1. The build is clean.
2. New behaviour has tests.
3. `@verifier` has run the full suites on your branch and reported the counts.
4. Your final report lists: files changed, tests added, checks run with results, the changelog line, and anything left undone.
