# Contributing to ERA

Thank you for your interest in contributing to **ERA**. Before opening a pull request, read [AGENTS.md](AGENTS.md) for project governance and [docs/decisions/DECISIONS.md](docs/decisions/DECISIONS.md) for accepted architectural decisions.

---

## 1. Building ERA

ERA builds from the same strict C# 5 codebase using either the cross-platform **.NET 10 SDK** or Windows **.NET Framework 4.0.30319 (`csc.exe`)**.

### Cross-Platform (.NET 10 SDK — Linux, macOS, Windows)

```bash
dotnet build Era.sln --configuration Release
```

The build must report **`0 Warning(s)` and `0 Error(s)`** across all six projects in [Era.sln](Era.sln) (`Era.Bytecode`, `Era.Loader`, `Era.Gc`, `Era.Vm`, `Era.Compiler`, and `Era.M1.Tests`).

To compile and run an `.era` program with the `.NET 10` build on Linux or macOS:

```bash
export ERA_STDLIB_DIR="$PWD/stdlib"
export ERA_M1_BIN_DIR="$PWD/compiler/m1/bin/Release/net10.0"
dotnet vm/bin/Release/net10.0/Era.Vm.dll run examples/hello_era.era
```

### Windows (.NET Framework 4.0.30319 + Repo Wrappers)

```powershell
# Build build\m1\erac.exe and build\m1\era.exe
powershell -NoProfile -ExecutionPolicy Bypass -File compiler\m1\build.ps1

# Compile or run an ERA program from the repository root
.\erac.cmd examples\hello_era.era
.\era.cmd run examples\hello_era.era
```

> **Windows Application Control (WDAC) note:** On Windows machines where Application Control blocks locally built unsigned `.exe` and `.dll` files, do not execute `bin\...\*.exe` directly. Use `.\erac.cmd`, `.\era.cmd`, and the PowerShell test scripts below, which run through PowerShell `Add-Type`.

---

## 2. Running the Tests

### Linux / macOS (.NET 10 SDK)

```bash
dotnet build Era.sln --configuration Release
dotnet run --project tests/m1/Era.M1.Tests.csproj --configuration Release --no-build
```

The WPF desktop UDE (`ude/desktop/`) is Windows-only and excluded on Linux CI (see [.github/workflows/ci.yml](.github/workflows/ci.yml)).

### Windows (PowerShell)

For quick feedback, run `.\check.cmd list` from the repository root, then use a class name (`.\check.cmd LoopSyntaxTests`) or part of a method name (`.\check.cmd CountingLoops`). The core runner reports a failure if no tests match. See the [solo workflow](project-management/SOLO_WORKFLOW.md) for an example.

Run the suites **one at a time**:

```powershell
# Core compiler, bytecode, loader, validator, GC, VM, stdlib, EDK, and CLI tests
powershell -NoProfile -ExecutionPolicy Bypass -File tests\m1\run_tests.ps1

# Windows WPF UDE and LSP tests
powershell -NoProfile -ExecutionPolicy Bypass -File ude\tests\run_ude_tests.ps1
```

### Adding New Tests or Source Files

- Place new core tests in new files under `tests/m1/` using `[Test]` methods (see [tests/m1/LoopSyntaxTests.cs](tests/m1/LoopSyntaxTests.cs) for the pattern). Files under `tests/m1/*.cs` are picked up automatically.
- [tests/m1/run_tests.ps1](tests/m1/run_tests.ps1) and [ude/tests/run_ude_tests.ps1](ude/tests/run_ude_tests.ps1) compile explicit source lists (`$SourceGlobs`). If you add a new `.cs` file outside the folders already globbed (for example, a new file under `vm/`), add it to those scripts as well as [compiler/m1/build.ps1](compiler/m1/build.ps1) when applicable.

---

## 3. C# 5 and Engineering Rules

All C# code in the repository must compile cleanly as **C# 5** (`<LangVersion>5</LangVersion>`) with warnings treated as errors (`/warn:4 /warnaserror+`, `<WarningLevel>4</WarningLevel>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`).

### C# 5 Constraints

Do **not** use C# 6+ features, including:

- String interpolation (`$"..."`) — use `string.Format(...)` or `+` concatenation
- Null-conditional operators (`?.`, `?[]`) — use explicit `!= null` checks
- `nameof(...)` — use string literals
- Expression-bodied methods, constructors, or properties (`=>`) — use `{ ... }` blocks
- Getter-only auto-properties or auto-property initializers
- Inline `out var`, pattern matching (`is Type x`), value tuples, `switch` expressions, target-typed `new()`, or file-scoped namespaces
- Unused variables, unused fields, or any compiler warning

### Dependency and Scope Rules

- **No new third-party dependencies.** Keep the core toolchain self-contained.
- **Compiler independence:** LLVM must not become a required dependency.
- **Frozen / read-only directories:** Do not edit frozen Windows x64 AOT prototypes (`compiler/stage0/`, `runtime/ere/`, `compiler/bootstrap/`) or any read-only `sources/` directory.
- **Documentation honesty:** Documentation must describe what the code does today. Mark planned work clearly as **Plan**. Every `.era` code snippet added to docs or tests must compile and run with the current toolchain.
- **Never commit secrets:** Do not commit credentials, tokens, private keys, or personal data.

---

## 4. How Decisions Are Recorded

Product, language, architecture, hosting, security, and release decisions (including version bumps — currently `0.3.0`) belong to the product owner.

1. **Before implementing** a change that introduces or alters language semantics, `.erab` format, runtime architecture, hosting, security policy, or release scope, check [docs/decisions/DECISIONS.md](docs/decisions/DECISIONS.md).
2. If no accepted decision covers your change, draft a dated proposal in `docs/decisions/` (for example `docs/decisions/MY_PROPOSAL_YYYY-MM-DD.md`) marked **Status: Proposal**. Document the context, options, trade-offs, and the specific decision needed.
3. Do not treat a proposal as accepted until the product owner approves it.
4. Once approved, update the document status to **Accepted** and add a summary entry to [docs/decisions/DECISIONS.md](docs/decisions/DECISIONS.md).

---

## 5. Pull-Request Checklist

Before marking a pull request ready for review, verify every item:

- [ ] **Scope & governance:** Changes are small, focused, and align with accepted decisions in [docs/decisions/DECISIONS.md](docs/decisions/DECISIONS.md) (no unapproved language, architecture, hosting, security, or release decisions).
- [ ] **C# 5 & clean build:** `dotnet build Era.sln --configuration Release` succeeds with `0 Warning(s), 0 Error(s)` and no C# 6+ syntax.
- [ ] **Tests added & passing:** New behaviour or bug fixes include tests; relevant test suites (`tests\m1\run_tests.ps1` / `Era.M1.Tests.csproj`, and `ude\tests\run_ude_tests.ps1` on Windows when `ude/` is touched) pass.
- [ ] **Script globs updated:** Any new `.cs` file outside existing glob patterns is listed in `tests\m1\run_tests.ps1`, `ude\tests\run_ude_tests.ps1`, and `compiler\m1\build.ps1` as needed.
- [ ] **No banned changes:** No new third-party dependencies, no required LLVM dependency, no secrets/credentials, and no edits to frozen prototypes or read-only `sources/` folders.
- [ ] **Docs & snippets verified:** Documentation reflects current code, plans are marked **Plan**, relative Markdown links resolve, and every new `.era` snippet compiles and runs with `era run`.
- [ ] **Honest verification report:** The PR description states what changed, which commands were run with exact pass/fail counts, and which checks were not run.
