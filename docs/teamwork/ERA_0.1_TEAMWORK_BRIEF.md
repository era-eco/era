# ERA 0.1 Preview: Teamwork Brief

**Date:** 2026-12-12
**Audience:** the Antigravity `/teamwork` agents (Orchestrator, Workers, Critic, Challenger, Auditor, Success Auditor) and the project owner.
**Source of truth for the language:** `docs/decisions/SYNTAX_FREEZE_0.1_2026-12-12.md`. If this brief and that record disagree, the record wins, except for the items listed in section 8 ("Decisions added by this brief").

---

## 0. Launch checklist (owner, before you run anything)

1. Copy `SYNTAX_FREEZE_0.1_2026-12-12.md` into `E:\Era\docs\decisions\` and this file into `E:\Era\docs\teamwork\`.
2. Make a backup zip of `E:\Era`. The repo has **no git history today**, so initialize it and take a snapshot:
   ```powershell
   cd E:\Era
   git init
   git add -A
   git commit -m "Snapshot before preview-0.1"
   git checkout -b preview-0.1
   ```
3. Install the prerequisites: a current .NET LTS SDK. WSL or Docker Desktop are optional, but without one of them nothing can be verified on Linux (see M0).
4. Start the CLI from the repo root: `cd E:\Era` then `agy`. Keep the default tool-permission settings for the first run. Do **not** use `--dangerously-skip-permissions`. Test that the build scripts work before you rely on `--sandbox`.
5. Paste the prompt from section 1. Answer the scoping interview with section 2.
6. Read the prompt artifact it produces. Approve it only if it contains the milestones, their gates and the off-limits shortcuts below.
7. Watch the progress artifact during the first hour. A bad plan is cheapest to stop early. In the CLI, `Alt`+`J` jumps to subagents that are waiting for approval.

---

## 1. The prompt to paste

```
/teamwork Take ERA from its current prototype to a runnable, Linux-capable 0.1 public preview, following docs/decisions/SYNTAX_FREEZE_0.1_2026-12-12.md and docs/teamwork/ERA_0.1_TEAMWORK_BRIEF.md. Work in the repo at E:\Era on branch preview-0.1. Deliver milestones M0 to M4 in order: (M0) baseline, repo hygiene, Linux CI and a benchmark baseline, (M1) the int/long/float/double/bool/String type system with a real 64-bit integer and typed opcodes in the ERA Virtual Machine, (M2) syntax conformance, (M3) a host-function registry with capabilities, networking and JSON, (M4) services running on the ERA Virtual Machine. M5 (ai module), M6 (packaging and docs) and M7 (interpreter performance) are in scope only after M0 to M4 pass their gates. Every milestone must pass the objective acceptance checks in the brief, with real command output as evidence. Do not make language, product, security or licensing decisions beyond the decision record. Write a proposal in docs/decisions/ and continue with unrelated work instead.
```

---

## 2. Scoping-interview answers (paste these)

**Scope.** ERA 0.1 public preview. In scope: M0 to M4 (must), M5, M6 and M7 (should, only after M0 to M4 pass). Out of scope: everything in section 6.

**Requirements.** The language follows `docs/decisions/SYNTAX_FREEZE_0.1_2026-12-12.md` exactly. The only runtime is the ERA Virtual Machine (EVM): `.erab` bytecode, validator and VM. Core source stays C# 5 compatible and zero-dependency. The detailed requirements are the milestones in section 4.

**Verification checks.**
- Windows: `compiler\m1\build.ps1`, `tests\m1\run_tests.ps1`, `ude\tests\run_ude_tests.ps1`. The docs claim 96/96 and 8/8, and the real numbers must be recorded in M0.
- Linux (WSL or Docker): `dotnet build` of the new core and test projects, then the test runner (`dotnet run` on the test project; the tests use a custom harness, not a test framework), once M0 creates them.
- Per milestone: the acceptance checks in section 4, run by the Auditor from a clean checkout of the branch.

**Acceptance criteria.** A milestone passes only when every item in its "Gate" list is true, every claim is backed by pasted command output, and a milestone report exists at `project-management\MILESTONE_REPORTS\M<n>.md`. The Success Auditor re-runs the commands itself.

**Project directory.** `E:\Era` (the existing repo, not `~/teamwork_projects/...`), branch `preview-0.1`. One commit per passed milestone. No pushes, no force operations.

**Shortcuts that are off-limits.**
- Deleting, skipping, weakening or rewriting existing tests or their expected output to make them pass. Tests may be migrated to the new syntax, but the test count must not drop.
- Changing the language design, the decision record or `AGENTS.md`.
- Touching `compiler\stage0\`, `runtime\ere\`, `compiler\bootstrap\` (the frozen native backend).
- Adding LLVM or any third-party package to the core compiler, VM, loader or GC.
- C# 6 or newer syntax in core projects.
- Committing build outputs, `.exe`/`.dll` files, API keys or any secret.
- Claiming a check passed without running it and pasting the output.
- Choosing a license, a package-registry design or a hosting provider.

**Integrity mode.** `development`.

---

## 3. Context: what exists today

Facts below were read from the repo, not assumed.

- ERA is a natural-language, class-based language. About 30k lines of C# plus a standard library written in ERA (`stdlib\system`, `math`, `io`, `collections`, `stream`).
- The **EVM path** is `compiler\m1` (lexer, parser, semantic analyzer, bytecode emitter and optimizer), `bytecode\`, `loader\` (including `ErabValidator.cs`), `vm\VirtualMachine.cs` and `gc\GcHeap.cs`. It has a mark-and-sweep GC over object slot IDs, generics, lambdas, `use` modules, a bytecode optimizer and a profiler. The `.erab` format is at v1.2.
- The VM stores **every number as a `double`** (`gc\EraValue.cs`). There is no integer value kind.
- The VM has a **fixed table of 32 syscalls** (`bytecode\NativeSyscalls.cs`, ids 0 to 31). None of them does networking.
- The default VM step limit is 10,000,000 (`DefaultMaxExecutionSteps`).
- The VM re-checks operand kinds and register bounds on every instruction, and updates the step counter and profiler on every instruction (`vm\VirtualMachine.cs`). These are the main known interpreter overheads. No VM benchmark has been recorded yet. The only measured numbers are for the frozen native path, in `benchmarks\README.md`.
- The **native x64 path** (`compiler\stage0`, `runtime\ere`) emits Windows `.exe` files. `Framework\backend\framework.era` (the HTTP service framework) depends on it through `_net_*` and `_type_*` intrinsics that the VM does not have. **This path is frozen for 0.x.**
- The type names currently differ: the VM compiler and stdlib use `number`, `boolean`, `string`. The record replaces them with `int`, `long`, `float`, `double`, `bool`, `String`.
- Build and test run only through PowerShell scripts that call `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`. The end-to-end tests call `erac.cmd` and `era.cmd`. Six lines in four test files hard-code `E:\Era`: `tests\m1\Pass4COptimizerTests.cs` (around line 256), `tests\m1\Pass4BStdlibTests.cs` (around line 479), `tests\m1\EndToEndTests.cs` (around line 99) and `ude\tests\UdeTests.cs` (around line 366).
- There is no `.git`, no `.gitignore` and no CI. `build\` holds committed binaries.
- `benchmarks\*.era` use the retired `let` syntax. The README still describes the native path.
- The UDE (`ude\desktop`, WPF) is Windows-only. The LSP server (`ude\lsp`) only provides diagnostics and document symbols.

---

## 4. Milestones

Order is strict. A milestone starts only after the previous one passed its gate. Within a milestone, workers may run in parallel on files they exclusively own.

### M0. Baseline, repo hygiene, Linux CI (MUST)

Work:
1. Before changing code, run the three Windows scripts and record the real output in `project-management\BASELINE_2026-12-12.md`. If the baseline is not green, make the minimal fix, document it, and say so in the report.
2. Add `.gitignore` (at least `build/`, `*.exe`, `*.ern`, `*.erab` outputs, editor folders). Remove committed build outputs from the index, not from disk.
3. Remove every hard-coded `E:\Era`. Use an `ERA_ROOT` environment variable with a fallback that finds the repo root from the test assembly location.
4. Add SDK-style projects for the core (`bytecode`, `loader`, `gc`, `vm`, `compiler\m1`) and the tests, targeting the current .NET LTS. Keep the existing `csc.exe` scripts working. Core source must stay C# 5 compatible.
5. Make the end-to-end tests able to run without `.cmd` or PowerShell, by invoking the built assemblies directly.
6. Add `.github\workflows\ci.yml`: build and test the core on Linux. The UDE (WPF) and the frozen native backend are excluded and the workflow says why. A Windows job that runs the existing scripts is optional.
7. Add a `--max-steps` flag to `era` (the default stays 10,000,000) and a benchmark harness (`benchmarks\run_benchmarks.ps1` plus a portable runner for Linux). The suite is written in the **current** syntax so it runs before M1: a 10M-iteration integer loop, recursive `fib(30)`, 1M list appends and reads, string concatenation and slicing, a 100x100 matrix multiply on nested lists, and an object-allocation loop that stresses the GC. Method: 3 untimed warm-ups, median of 7 runs, machine and exact command recorded. Write the results to `benchmarks\results\BASELINE_2026-12-12.md`.

Gate:
- The baseline file exists with real numbers.
- The three Windows scripts still pass with the same or higher counts.
- `dotnet build` passes and the full test suite passes when run through the new test project. They must be run on Linux (WSL or Docker) and the output pasted. If no Linux environment is available, the report must say **"Linux unverified"** in the first line.
- `git grep -n "E:\\\\Era"` finds nothing in code or scripts (docs history may mention it).
- `benchmarks\results\BASELINE_2026-12-12.md` exists with machine details, the method, and numbers for every suite program.

### M1. Numeric type system and 64-bit integers (MUST)

Work: implement section 1 and section 9 of the decision record for the EVM path.
1. Types: `int` (32-bit), `long` (64-bit), `float` (32-bit), `double` (64-bit), `bool`, `String`, `void`. Remove `number`, `boolean`, `string` with no alias. Literals: `42`, `42L`, `3.14`, `3.5f`.
2. VM and format: add an integer value kind to `EraValue` and the VM, and introduce `.erab` v1.3 with **typed arithmetic and comparison opcodes** (int, long, float and double variants of add, subtract, multiply, divide and compare). The loader must still read v1.0 to v1.2. The validator must type-check the new kinds and guarantee operand kinds, and its adversarial tests must be extended. Per-instruction operand-kind checks may be skipped only for modules that passed `ErabValidator`. Add adversarial tests proving an unvalidated module can never reach that fast path.
3. Conversions follow section 8 (A and B): no cast syntax, conversion methods only.
4. Migrate `stdlib\*.era`, every test snippet in `tests\m1\*.cs` and `ude\tests\UdeTests.cs`, `examples\*.era`, `ude\vscode\syntaxes\era.tmLanguage.json` and the LSP keyword handling. `Math` uses `double`. Collection sizes and indexes use `int`.
5. Port the benchmark suite from M0 to the new syntax and record the post-M1 results in `benchmarks\results\M1_<date>.md`, with the same method as the baseline.

Gate (each item needs a test that runs in the suite):
- `int` overflow wraps: `2147483647 + 1` prints `-2147483648`.
- `long` is exact above 2^53: `9007199254740993L` prints unchanged, and `9007199254740993L + 1L` prints `9007199254740994`.
- `int x = 3000000000;` is a compile error with line and column.
- Widening: `int + long` is `long`, `long + double` is `double`, `int + float` is `float`, `float + double` is `double`. An implicit narrowing assignment is a compile error.
- `7 / 2` prints `3`, `-7 / 2` prints `-3`, `-7 % 2` prints `-1`. Division and modulo by zero trap for `int` and `long`. `1.0 / 0.0` is Infinity.
- `float` and `double` results differ where they should (`0.1f + 0.2f` vs `0.1 + 0.2`), and print as the shortest string that round-trips.
- A `.erab` v1.2 file produced by the old compiler still loads and runs. A corrupted v1.3 file is rejected by the validator.
- The old test count is preserved or higher (no deletions). The stdlib compiles and its tests pass.
- The ported benchmarks print the same results as the baseline, and both result files exist. Any speed change is reported as measured, whichever direction it goes.
- Windows scripts: all pass. UDE tests: all pass, with at least one new test for the new keywords.

### M2. Syntax conformance (MUST)

Work: make the compiler enforce sections 2 to 7 of the decision record.
1. Both call forms (`add(1, 2)` and `add using 1 and 2`) must compile to **identical bytecode**.
2. A `using` call nested inside another `using` list is a compile error whose message says to use parentheses.
3. Reserved-but-inactive words (`try catch finally throw extends implements interface abstract override public private protected this super enum match async await package import final byte short char Map Set own move borrow with`) are rejected as identifiers with the message "reserved for future use". Rename any stdlib identifier that collides.
4. Every diagnostic carries `file:line:column`.
5. Replace `docs\language-spec\MVP_DRAFT.md` with `docs\language-spec\ERA_0.1.md`, derived from the record. Mark old drafts as historical with a banner. Do not delete them.

Gate:
- A golden test proves identical bytecode for each pair of call forms.
- One test per reserved word, one test for nested `using`.
- No existing test regresses.

### M3. Host registry, capabilities, networking, JSON (MUST)

Work:
1. Replace the fixed syscall table with a named **host-function registry**. `.erab` modules import host functions by name and signature, and the loader fails with a clear error for an unknown import. The existing 32 syscalls keep working through the registry, so old modules still run.
2. Add the capability model (section 8, D). Every file, network and environment function checks a capability granted by the host. The default for embedding hosts is deny.
3. Add TCP (listen, accept, receive, send, close) and an HTTP client (GET and POST, HTTPS supported through the host runtime, with timeouts).
4. Add a `Json` module in ERA: parse and stringify, with a `JsonValue` type built on the existing `StringMap` and `List`. There are no exceptions yet, so `Json.tryParse` returns `Optional<JsonValue>`.

Gate:
- Tests prove that, without the capability, each of file, network and environment access fails with a clear error, and that granting it makes the same program work.
- Network tests use a local loopback server only. No test may reach the internet.
- JSON tests cover nesting, escapes, Unicode, numbers (int and double), and invalid input (returns empty, never crashes the VM).
- Old `.erab` v1.2 programs using file I/O still run through the registry.

### M4. Services on the EVM (MUST)

Work: run the service framework on the EVM instead of the native backend.
1. Add a `Reflect` host module (type count, type name, method list, parameter names and types, invoke, object field read) so `Framework\backend\framework.era` can be ported to the EVM. Do not modify the native-path copy of anything frozen. Add the VM-path framework as a new file (for example `Framework\backend\framework_evm.era`).
2. Add `era serve <dir> --port N --allow net`.
3. Harden request handling: read until the request headers are complete, respect `Content-Length`, URL-decode query parameters, reject oversized requests (414 for a long URL, 413 for a large body), and survive malformed input.
4. Apply a per-request step budget (section 8, E).
5. `GET /_tools` returns a JSON tool schema for every service method (section 8, F).

Gate (run against `examples\app_service_demo`, with the output pasted):
- `GET /` lists the services and their endpoints as JSON.
- `GET /greet?name=Era` returns `Hello, Era`. `GET /add?a=1&b=2&c=3` returns `6`. `GET /car` returns a JSON object with the car's fields.
- `GET /nope` returns 404 JSON. A malformed request returns 400 and the server keeps serving.
- A service method containing an infinite loop returns an error response when the step budget runs out, and the next request still works.
- `GET /_tools` returns the exact expected JSON for the demo service (the expected file is committed as a golden test).
- Starting the server without `--allow net` fails with a clear capability error.

### M5. `ai` module (SHOULD, only after M0 to M4 pass)

Work: an `Llm` module written in ERA on top of the Http host module.
- OpenAI-compatible chat-completions and embeddings request shapes, with a configurable base URL (so hosted and local servers both work). A second adapter for the Anthropic Messages API if time allows.
- API keys come only from environment variables through the `env` capability. Keys must never be printed, logged, or written to files.
- `examples\ai_chat.era`.

Gate: all tests use a local mock server. A test proves that a key never appears in any output, log or error message. No real key and no internet are used anywhere in the test suite.

### M6. Packaging and docs (SHOULD, only after M0 to M4 pass)

Work:
1. One `era` entry point with `run`, `build` (compile to `.erab`), `serve`, `version` and `--help`, on Windows and Linux. Keep `erac` working.
2. A multi-stage `Dockerfile` that builds the core and runs `era serve` for the demo service.
3. Rewrite `README.md` so it describes only what runs today. Add `CHANGELOG.md`. Add a `LICENSE` **placeholder file stating that the owner has not chosen a license** (do not choose one).
4. A language reference and a tutorial under `docs\`, with every code sample compiled and run, and the real output pasted.
5. Publish the recorded results from `benchmarks\results\` with the machine and method. No comparison claims unless a same-machine run of the other language exists.

Gate: `docker build` and a `curl` of the demo service work (output pasted), or the report says **"Docker unverified"**.

### M7. Interpreter performance and measured proposals (SHOULD, only after M0 to M4 pass)

Work:
1. Leaner dispatch loop. Count the step limit at loop back-edges and calls instead of on every instruction, while still guaranteeing that every infinite loop and infinite recursion terminates. Keep frames in arrays. Update the profiler only when `--profile` is set. Add fused compare-and-jump instructions in `BytecodeOptimizer`. Document the new step-limit precision.
2. Keep a `--checked` mode that restores every per-instruction check. Tests that feed corrupted modules run in this mode too.
3. Re-run the benchmark suite with the baseline method and write `benchmarks\results\M7_<date>.md` with a before and after table (baseline, M1, M7).
4. Write two proposals, and do **not** implement them: `docs\decisions\PROPOSAL_jit_to_il_<date>.md` (compile hot functions to .NET IL; must preserve step limits and capability checks) and `docs\decisions\PROPOSAL_typed_arrays_<date>.md` (language-level typed arrays for tensors). Each must cite the benchmark data that motivates it, list the options and trade-offs, and state the decision needed from the owner.

Gate:
- All tests pass in normal and in `--checked` mode.
- Infinite loops and infinite recursion still trap, and the M4 per-request step budget still works.
- Every benchmark prints the same output as in the baseline.
- The before and after table exists. No speed comparison with another language appears unless same-machine runs of that language are included and labelled.
- The two proposal files exist and cite measurements.

---

## 5. Priority and stop-line

M0 to M4 are the preview. If the run stops after M4, ERA 0.1 is still releasable as "VM plus services". M5, M6 and M7 are valuable but optional. Never start them while an earlier gate is red.

## 6. Out of scope for this run

The native x64 backend (frozen), LLVM, a JIT to .NET IL (needs owner approval, Pass 4D gate), typed-array language types (need a proposal), loading native package binaries, inheritance, interfaces, access modifiers, enums, `this`/`super`, exceptions (`try`/`catch` are reserved, not implemented), concurrency, the Python bridge, local model inference (ONNX), the memory-model features (`with`, `own`, `borrow`), a package manager and registry, a web playground, a formatter, and the website.

## 7. Rules for all agents

- `AGENTS.md` applies in full. In particular: keep documentation consistent with the real state of the project, do not claim checks that were not run, and keep decisions traceable in `docs\decisions\`.
- Work only on branch `preview-0.1`. Commit once per passed milestone with the message `M<n>: <summary>`.
- Each milestone writes a decision file in the same style as `docs\decisions\MILESTONE_4_DECISION_2026-12-12.md` and a report in `project-management\MILESTONE_REPORTS\M<n>.md`. The report lists: commands run (verbatim), their real output, test counts before and after, files changed, and known gaps.
- Existing behavior must keep working unless the record says otherwise. Old `.erab` v1.0 to v1.2 files must load.
- Keep changes small and reviewable. Prefer many focused edits to rewrites of whole files.
- No performance claim may appear in any document, README or commit message without a recorded measurement (machine, command, method, raw numbers).

**Escalation.** If a language, product, security, hosting or licensing decision is needed that the record and this brief do not cover, write `docs\decisions\PROPOSAL_<topic>_<date>.md` with the options and trade-offs, stop only the workstream that depends on it, and continue the rest.

## 8. Decisions added by this brief (owner: confirm before launch)

These are not in the decision record. They are reasonable defaults chosen to make the milestones testable, and they are easy to change now but costly later.

- **A. Numeric semantics.** `int` and `long` arithmetic wraps on overflow (two's complement, as in Java). Division and modulo by zero trap for `int` and `long`. `float` and `double` follow IEEE-754 (Infinity, NaN) and print as the shortest string that round-trips.
- **B. No cast syntax.** Conversions use zero-argument methods: `x.toInt`, `x.toLong`, `x.toFloat`, `x.toDouble`. Narrowing conversions truncate.
- **C. `.erab` v1.3** introduces the integer value kind and typed arithmetic and comparison opcodes. The loader still reads v1.0 to v1.2. The new compiler emits v1.3. Per-instruction operand-kind checks are skipped only for validated modules.
- **D. Capability defaults.** Capabilities are `fs`, `net`, `env`. `era run` grants `fs` and `env` and denies `net` unless `--allow net` is given. `era serve` requires `--allow net`. Embedding hosts default to deny.
- **E. Per-request step budget.** The default is 1,000,000 VM steps per request, configurable with a flag. Exceeding it returns an HTTP 500 JSON error and the server keeps running.
- **F. `GET /_tools`.** Returns one entry per service method with its name, parameters and return type, as a JSON Schema fragment (integer, number, string, boolean). This is pillar 4, which the record marks as **Proposed**. It lives behind a single endpoint so it is easy to remove.
- **G. Toolchain.** The Linux build targets the current .NET LTS. Core source stays C# 5 compatible so the Windows `csc.exe` scripts keep working until the owner retires them.

## 9. Risks the owner should watch

- **Quota stop mid-run.** Teamwork can stop partway when quota runs out and leave code half-changed. One commit per passed milestone and the snapshot commit from the checklist are the protection.
- **Vague requirements.** The Auditor can only check what is measurable. Every gate above is written so it can be run.
- **Spec drift.** Agents may try to "improve" the language. The off-limits list forbids it, and Critic and Challenger should reject any spec change.
- **Windows-only build path.** Linux results are only trustworthy if they were actually run on Linux. Reports must say "Linux unverified" otherwise.
- **Public exposure.** `era serve` runs program code behind HTTP. Do not expose it publicly before the sandbox limits (capabilities, step budget, size limits) have been reviewed by a person.

---

## Appendix A. Commands to use after (or alongside) the Teamwork run

**Use `/teamwork` for M0 to M4.** The work is tightly coupled (lexer to parser to semantic analyzer to emitter to validator to VM), it has objective checks (tests), and the milestones need independent gates. Consider two runs to limit quota risk: Run A for M0 to M2, Run B for M3 to M4 (and M5).

**Use `/swarm` for clean fan-out chores once the compiler work is done**, for example the M6 documentation set:

```
/swarm Using docs/decisions/SYNTAX_FREEZE_0.1_2026-12-12.md as the only source of truth, write the ERA 0.1 documentation set in docs/reference and docs/tutorial: one page per topic (types and numbers, functions and calls, types and constructors, control flow, modules, standard library Math/Io/Collections/Stream/Json, services, ai). Use one worker per page. Every code sample must be compiled and run with `era run`, and its real output pasted next to it. The verifier rejects any page with a sample that does not run. Do not change compiler, VM, stdlib or spec files.
```

**Use `/boost` for a single hard, tightly coupled problem** that a Teamwork gate keeps failing on, for example:

```
/boost In loader/ErabValidator.cs and compiler/m1/codegen/BytecodeEmitter.cs, the new long and double value kinds fail validation in a branch-merge case (a register holds long on one path and int on the other). Make the validator and emitter agree on one rule, add adversarial tests for it, and do not change any existing test or the decision record.
```

## Sources

- [Teamwork agent teams (/teamwork)](https://antigravity.google/docs/teamwork/): phases, roles, integrity modes.
- [CLI commands, Antigravity CLI](https://antigravity.google/docs/cli/reference/): `/teamwork`, `/swarm`, `/boost`, flags and settings.
- [Antigravity Teamwork vs Boost vs Swarm: When to Use Each](https://agentspulse.github.io/tutorials/antigravity-teamwork/): third-party comparison.
- [Use Antigravity CLI /swarm to update NPM dependencies](https://geshan.com.np/blog/2026/11/google-antigravity-swarm/): third-party swarm example.