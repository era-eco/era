# ERA Syntax Freeze for the 0.1 Preview

**Date:** 2026-12-12
**Status:** Accepted (owner, 2026-12-12), except items explicitly marked **Proposed**. Supersedes the type-name and integer-width statements in `docs/language-spec/MVP_DRAFT.md`, and narrows `ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md` (the EVM is the only 0.x runtime; see Product pillars).
**Applies to:** the 0.1 public preview (target 2027-01-01). Breaking changes are allowed only between 0.x releases, with migration notes.

## Decision status

| Item | Status |
|---|---|
| Type names `int`, `float`, `bool`, `double`, `String` | **Accepted** (owner, 2026-12-12) |
| Language identity: class-based OOP, Java-like semantics, natural-language syntax | **Accepted** (owner, 2026-12-12) |
| `long` added as the 64-bit integer; `int` is 32-bit (Java widths) | **Accepted** (owner, 2026-12-12: "go with .md") |
| Both call forms accepted, parentheses canonical, `using` rule below | **Accepted** (same) |
| Freeze scope: 0.1 preview only, with reserved words | **Accepted** (same) |
| Errors: `try` / `catch` / `finally` / `throw` (reserved, not implemented in 0.1) | **Accepted** (same) |
| Product pillars 1 to 3 (natural language, EVM bytecode, Python-like AI ecosystem) | **Accepted** (owner, 2026-12-12) |
| Pillar 4: services and agents built in | **Proposed** |
| Memory model: GC by default, opt-in ownership later | **Proposed** |
| AI ecosystem mechanism (section 10) | **Proposed** |
| Native modules and performance plan (section 11) | **Proposed** |

## Product pillars

1. **Natural language.** Readable by beginners, by Java developers and by LLMs. One canonical formatting.
2. **Own bytecode and virtual machine.** `.erab` bytecode, the validator and the ERA Virtual Machine (EVM) are the only runtime for 0.x. The native x64 backend (`compiler/stage0`, `runtime/ere`) is kept but frozen, with no new features, and Pass 4D (native/JIT) stays gated.
3. **An AI ecosystem like Python's.** Built through interop and a thin AI standard library, not by porting libraries (section 10).
4. **Services and agents built in (proposed).** A `type Service` becomes an HTTP API, and the VM also generates a JSON tool schema for each method so LLMs can call it as a tool. Services run in a sandboxed VM with deny-by-default host capabilities (files, network, environment) and the existing step and call-depth limits. This connects pillars 1 to 3: the language AI agents can read, write and run safely.

## 1. Primitive types

| ERA | Size / meaning | Notes |
|---|---|---|
| `int` | 32-bit signed | Java width. Replaces the "64-bit int" line in MVP_DRAFT. |
| `long` | 64-bit signed | Needed because `int` is 32-bit. Literal `42L`. |
| `float` | 32-bit IEEE | Literal `3.5f`. |
| `double` | 64-bit IEEE | Default for literals such as `3.14`. |
| `bool` | `true` / `false` | |
| `String` | immutable UTF-8 text | Capitalized, like a class. |
| `void` | no value | Return type only. |

Generic library types: `List<T>` today. `Map<K,V>` and `Set<T>` are reserved names (StringMap / StringSet exist in the stdlib).
Reserved, not implemented in 0.1: `byte`, `short`, `char`.

The old `number`, `boolean` and `string` names are **removed**. There is no alias period.

## 2. Declarations

```era
use math                          // module import: `use name` or `use "./path.era"`

type Car {                        // class
    int number;                   // field
    String name;
    static const int WHEELS = 4;  // static / const members

    Car using name and number {   // constructor
        set number = number;      // `set` writes the field when names clash
        set name = name;
    }

    function describe returns String {   // method; `returns` omitted = void or inferred
        return name + " " + number;
    }
}

function add using int a, int b and int c returns int {   // `,` and `and` both separate params
    d = a + b + c;                // implicit local: first assignment declares it
    int e = d * 2;                // explicit typed local is also allowed
    return e;
}
```

- Program entry: `type Application` (body or `function start` / `function main`) or a standalone `function main`.
- Statement terminator: `;` is accepted anywhere and optional at a line break.
- Comments: `// line` and `/* block */`.
- Known risk: a typo in an assignment silently declares a new local. The compiler should warn on variables that are assigned and never read.

## 3. Calls

Both forms are valid and mean the same thing:

```era
x = add(1, 2, 3);
x = add using 1, 2 and 3;
car = new Car("BMW", 256);
car = new Car using "BMW" and 256;
car.describe;        // zero-argument method: parentheses optional
car.describe();
```

Rules:

1. Docs, the formatter and the LSP use **parentheses** in expressions and **`using`** in declarations.
2. A `using` call extends to the end of the statement and cannot be nested inside another `using` list. Write `f using (g using x) and 2` or `f(g(x), 2)`.
3. Zero-argument calls without parentheses are allowed only for methods and functions.

## 4. Control flow and operators

```era
if a < b { ... } else if a == b { ... } else { ... }
loop count < 10 { ... }                     // condition loop
loop i = 0; i < n; i++ { ... }              // counted loop
break;  continue;
```

Operators: `+ - * / %`, `== != < <= > >=`, `&& || !`, `++ --`, assignment `=`.
`while` and `for` are **not** keywords. `loop` is the only loop.

## 5. Functions as values

```era
(int) -> bool isEven = (x) => x % 2 == 0;   // function type and lambda
```

## 6. Errors (reserved, not implemented in 0.1)

```era
try {
    data = File.readText(path);
} catch IoError e {
    print e.message;
} finally {
    cleanup();
}
throw new Error("something failed");
```

In 0.1 the VM still traps on runtime errors. `try`, `catch`, `finally` and `throw` are reserved so adding them later is not a breaking change.

## 7. Reserved words

Active: `type function using and set returns return use new if else loop break continue print true false null static const int long float double bool String void List`

Reserved, not yet active: `try catch finally throw extends implements interface abstract override public private protected this super enum match async await package import final byte short char Map Set own move borrow with`

## 7a. Memory model (proposed)

- The garbage collector is the default and the only memory model in 0.1. No ownership syntax is active.
- `with` is reserved for deterministic cleanup (0.2): `with file = File.open(path) { ... }` closes the resource at scope end.
- Value types come after that (0.3). Opt-in `own` unique references and `borrow` parameters, with no lifetime annotations, come later and mainly serve safe concurrency.
- Note: `GcHeap` manages object slot IDs for C# objects, and .NET reclaims the real memory. Ownership rules add compile-time safety, not lower memory use, until the VM manages its own memory.

## 8. Not in the language yet (OOP gaps vs Java)

These do not exist today. Syntax is reserved above, design is not done:
inheritance (`extends`), interfaces, access modifiers, `this`/`super`, enums, method overloading, packages, exceptions, concurrency, `long` and `float` support in the VM (the VM stores every number as a `double`).

## 9. Migration impact of the type rename

| Area | Work |
|---|---|
| `compiler/m1/lexer/Lexer.cs`, `Token.cs` | Replace `number`, `boolean`, `string` keywords with `int`, `long`, `float`, `double`, `bool`, `String` |
| `compiler/m1/parser/Parser.cs`, `sema/SemanticAnalyzer.cs`, `SemanticAnalyzer.ResolvedAst.cs`, `codegen/BytecodeEmitter.cs`, `BytecodeOptimizer.cs` | New type enum and numeric rules (widening `int` to `long` to `double`, no implicit narrowing) |
| `gc/EraValue.cs`, `vm/VirtualMachine.cs`, `bytecode/` | Add an integer value kind (int64). Numbers are `double` only today. This is a `.erab` format change |
| `stdlib/*.era` | About 170 `number`, 26 `boolean`, 43 `string` type-word occurrences across 5 files (`Math` is mostly `double`) |
| `tests/m1/*.cs` | About 90 embedded `number ` snippets in 11 test files, plus `Opcode` tests for the new value kind |
| `compiler/stage0/`, `runtime/ere/` | Frozen for 0.x (see Product pillars). No changes. The native backend keeps `int` / `String` / `bool` until it is revisited |
| `ude/vscode/syntaxes/era.tmLanguage.json`, LSP | Update keyword and type highlighting |
| `docs/language-spec/MVP_DRAFT.md`, `README.md`, `benchmarks/*.era` | Rewrite to match this record (benchmarks still use the retired `let` syntax) |

## 10. Ecosystem decision: AI capabilities like Python

**Accepted direction:** the EVM stays the runtime, and the ecosystem comes from interop plus a thin AI standard library.
**Rejected for 0.x:** targeting the JVM, and porting Python libraries by hand. Most popular Python libraries wrap C or Fortran code and cannot be mechanically converted.

**Mechanism (proposed), in order:**

| Release | Work | Needs |
|---|---|---|
| 0.1 | `ai` stdlib module written in ERA: HTTPS client, JSON, and a provider-neutral LLM chat and embeddings client | New VM host functions for network and HTTP; `Map` type; JSON module |
| 0.1 | Replace the fixed syscall table (0 to 31) with a registry of native host modules, imported by name and signature (`SignatureEntry` in `.erab` v1.2 already carries signatures) | `.erab` change, `IVmHost` extension point |
| 0.2 | `python` bridge: a separate worker process speaking JSON over stdio, e.g. `Python.import("numpy")`, with marshalling for `int long float double bool String List Map` | Python installed on the machine; error model (`try`/`catch`) |
| 0.3 | Local inference through ONNX Runtime called from the C# host, with a `Tensor` type and `Model.load` | Native host module registry |
| After demand | Hand-port a short list of high-value libraries into ERA | |

The sandbox rule for pillar 4 applies to all of these: a program can reach the network, files or Python only through a capability the host grants.

## 11. Native modules and performance (proposed)

**Principle.** ERA code orchestrates, and heavy numeric work runs in native kernels. This is how Python's ecosystem works: NumPy, TensorFlow and PyTorch are mostly C, C++, Fortran and CUDA behind a Python API. Wrap existing engines first. Rewrite in ERA only where it gives a clear benefit.

**Three package layers**

1. ERA packages written in ERA: charts, CSV and dataframes, statistics, `http`, `ai`.
2. Native modules: C# or C/C++ kernels shipped as prebuilt per-platform binaries, loaded through the host-function registry (M3 in the Teamwork brief).
3. Wrappers over existing engines (candidates: ONNX Runtime, TorchSharp, the TensorFlow C API) behind a natural-language ERA API. Which engines to use is **undecided**. Each candidate must be checked for current maintenance, platform support and license before adoption.

A future `era load <name>` would install the ERA package and, where needed, the native binary for the developer's platform. Its design is not part of this record.

**Rules for native modules**

- A native module is not sandboxed and bypasses the capability model. In 0.x only signed, official modules may be loaded.
- Binaries are verified by hash before loading, and each module declares the capabilities it needs.
- A package name must not use a third-party trademark (for example `tensorflow`) unless the package is official. Keep the upstream license and notices for anything derived from, or bundled with, third-party code.

**Porting method.** For a pure-Python library ported to ERA, acceptance is that the original library's own test suite, translated to ERA, passes. Check the upstream license before porting.

**Performance roadmap (hypotheses, not measured results)**

| Step | Change | Status |
|---|---|---|
| 1 | Typed opcodes, and no per-instruction operand-kind checks on validated modules | In the 0.1 brief (M1) |
| 2 | Leaner dispatch loop (step limit counted at back-edges and calls, no per-step profiler writes) and fused compare-and-jump instructions | In the 0.1 brief (M7) |
| 3 | JIT hot functions to .NET IL | **Not approved.** This is a backend design, so Pass 4D and `AGENTS.md` require owner approval. M7 produces a proposal backed by measurements |
| 4 | Typed native arrays (`int[]`, `double[]`) with SIMD and BLAS | **Not approved.** Language change. M7 produces a proposal |
| 5 | Wrap native ML engines through the host registry | Later |

**Measurement rule.** No document may state a performance claim without a recorded measurement: machine, command, method and raw numbers. Comparisons with another language are allowed only with same-machine runs of that language. `benchmarks\README.md` already follows this rule for the native path.