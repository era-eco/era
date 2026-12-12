# ERA Readable Language and Native Compiler Plan

**Status:** Active implementation plan approved by product owner on 2026-11-30
**Target:** Windows x64 first; ahead-of-time native executable output

## Product direction

ERA is a readability-first programming language with an integrated ecosystem. The language and compiler come first. UDE and AI-assisted development, ERA libraries, application framework, and hosting infrastructure build on stable language and runtime foundations.

## Current approved boundaries

- The first native target is Windows x64.
- Compilation is AOT to a native executable; no ERA VM or JIT is required for this path.
- LLVM is not a required dependency.
- A temporary C# bootstrap compiler is acceptable while ERA's own compiler is being developed.
- ERA should support readable declarations such as `function ... using ... returns ...` and concise forms such as `fn ...(...) -> ...`, with both forms sharing semantics.
- Source syntax should avoid colon and semicolon punctuation in the readable style.
- Variables infer a fixed compile-time type from their initializer; `as` allows an explicit type. A declaration without an initializer needs an explicit type.
- Users write `int` without specifying storage width. Input-driven integer sizing is a runtime requirement; exact overflow and promotion behavior remains to be specified before that runtime milestone.

## Implementation stages

### Stage 1 — Readable integer compiler slice

Extend the Windows AOT prototype to accept newline-separated statements, inferred integer locals, `as int`, and both compact and readable function declaration forms. Keep the existing native PE output and algorithm demo. Build and run the same algorithm in both spellings.

### Stage 2 — Diagnostics and type checking

Add source line/column diagnostics, duplicate and unknown name checks, return/argument validation, and compiler error cases. Keep each change covered by runnable examples.

### Stage 3 — Input and integer runtime

Specify input parsing, invalid input, range growth, arithmetic overflow, and printing. Implement ERA-owned runtime support for `int` values whose internal storage can grow as input requires, while keeping `int` as the only source spelling. Do not imply this behavior exists in Stage 1.

### Stage 4 — Strings, records, and full module system

The initial `use io` and `use collections` import gates are implemented for current intrinsics. Add strings, `type` fields and methods, separately authored ERA modules, and general module loading after the value and calling conventions are defined. Build ERA-owned foundational libraries.

### Stage 5 — Self-hosting and ecosystem

Implement the compiler in ERA, use the bootstrap to build it, and then use the resulting ERA compiler to rebuild itself. Build the application framework, UDE/AI integrations, and hosting workflow on stable compiler/runtime interfaces.

## Stage 1 acceptance check

- The compiler builds a Windows x64 executable from a readable ERA program.
- The generated program computes and prints the expected result and exits successfully.
- The concise syntax continues to build the same result.
- No claim of general reliability or dynamic-width input support is made from this narrow check.
## Progress update — 2026-11-30

Stage 1 is implemented and locally verified. Readable, concise, and legacy syntax examples each produced a Windows x64 executable that printed 55 and exited with code 0. See docs/compiler-architecture/READABLE_AOT_STAGE1_2026-11-30.md. Dynamic-width input integers remain a later runtime milestone.


## Progress update — diagnostics increment

Lexer and parser errors now report source line and column. A malformed expression was rejected at line 3, column 15; the readable AOT demo still built, printed `55`, and exited with code `0`. Semantic diagnostics and validation are still in progress.

## Progress update — semantic analysis increment

Added a pre-code-generation semantic pass. It validates the entry function, duplicate parameters/locals, undeclared variable references, unknown functions, and function argument counts. Temporary invalid programs confirmed the expected errors. Readable, concise, and legacy demos were rebuilt after the change; all printed `55` and exited with code `0`. This is partial progress on Stage 2; source-positioned semantic errors and richer type checking remain open.

## Progress update — native string output

Added string-literal parsing and native `print "..."` output. The compiler places UTF-8 string bytes in the generated PE read-only data section and calls the Windows C runtime `puts` function. `examples/hello_era.era` built into a native executable, printed `ERA native AOT`, and exited with code `0`. The integer example still prints `55` and exits with code `0`.

This is a limited output feature: string variables, string parameters/returns, and general string operations are not supported. The C# bootstrap is still present, so the compiler is not self-hosted yet.

## Progress update — native Writer layer

Replaced both string-literal and integer `print` output in generated executables with native code using `GetStdHandle` and `WriteFile` from `KERNEL32.dll`. Generated executables now import only `KERNEL32.dll` for process exit and I/O; they no longer depend on `msvcrt.dll`. Integer output was checked with zero, a negative value, and the current maximum supported positive value. Readable, concise, legacy, and string examples all rebuilt and ran successfully. `stdlib/README.md` and component notes record the current Writer, Reader, System, and Collections status.

The current compiler still stores integers as signed 32-bit values, so automatic input-sized integers remain unimplemented. Reader and integer-list prototypes now exist; the ERA `use` module system and broader collections remain unimplemented.

## Progress update — Reader and integer collection

Added the `read_int()` intrinsic using `GetStdHandle` and `ReadFile`; it reads one signed integer at a time and exits with status 2 on invalid or out-of-range input. Added an experimental growable integer list with `list_new()`, `list_add(list, value)`, `list_get(list, index)`, and `list_length(list)`, backed by `GetProcessHeap`, `HeapAlloc`, and `HeapReAlloc`. The list example grew beyond its initial capacity and returned the expected length and element. Readable, concise, and legacy algorithm examples continue to work.

Current boundary: integers and input remain signed 32-bit, list elements are integers only, storage is reclaimed at process exit, and `use` modules are not implemented. These are incremental runtime primitives, not the completed ERA standard library.


## Progress update — import gates (2026-11-30)

Added top-level `use io` and `use collections` declarations. The compiler rejects duplicate imports, unknown module names, I/O operations without `use io`, and collection operations without `use collections`. Updated examples and standard-library notes to use/document the declarations. All eight runnable examples built as Windows x64 executables and produced expected output. These are compiler/runtime intrinsic gates; separately authored module files, generic collections, and dynamic-width integers remain future work.

## Progress update — runtime component boundary (2026-11-30)

Moved Windows x64 I/O and integer-list machine-code emission into separate bootstrap components under `runtime/windows-x64/`. The compiler now delegates runtime routine generation to those components. `runtime/ABI.md` documents the current calling convention, list layout, process-lifetime ownership, and error exits. These components still use the C# bootstrap to emit native code; they are not yet ERA-authored modules. All current examples were rebuilt after extraction.

## Progress update — stdlib Reader, Writer, and collections (2026-11-30)

Organized the Windows x64 I/O and collections runtime implementations under `stdlib/io/` and `stdlib/collections/`. The Reader accepts the full signed 32-bit range and optional leading plus/minus signs; malformed input and overflow exit with status 2. Added `list_set` and `list_contains`, preserving status 3 for invalid indexes and status 5 for allocation/capacity failure. Added API specifications and ERA examples. These remain C# bootstrap emitters that generate native code, not ERA-authored modules.

## Progress update — ERA-authored I/O and collection logic (2026-11-30)

The AOT compiler now loads imported standard-library `.era` files before semantic analysis. `stdlib/io/io.era` implements signed integer parsing, range/overflow checks, decimal formatting, and print newlines in ERA. `stdlib/collections/collections.era` implements `list_contains` in ERA and receives its list as an inferred opaque handle. Native Windows primitives now provide byte I/O, process exit, and heap-backed list storage. Boundary tests cover signed limits, malformed/overflow input, list operations, and module-linked AOT output. This is the first step toward ERA-authored libraries; the bootstrap and platform primitives remain.

## Collections source increment — 2026-11-30

- Added `list_length` as an ERA-authored function. It reads the collection length through a private low-level native memory-read helper; append/get/set and heap storage remain native Windows x64 primitives.
- Kept `list_contains` in ERA, now traversing the source-level `list_length` and `list_get` APIs.
- Updated the runtime ABI and collections API docs to distinguish ERA functions from native primitives.
- Rebuilt every `.era` example as a Windows x64 executable. All 11 compiled successfully. Ran the eight non-input demos; all exited 0 with expected outputs. Reader inputs accepted `-2147483648` and `2147483647`; `2147483648`, `-2147483649`, and `12x` exited with status 2.
- Current native boundary remains byte console I/O, process exit, heap allocation/growth, indexed list storage, and one private 32-bit memory read. The C# bootstrap and fixed signed 32-bit integer model remain.

### Next recommended implementation task

Add ERA-authored `list_index_of` with a documented not-found result and a runnable example, then improve source-positioned semantic/type diagnostics before broadening the type system. Keep collection item ownership, freeing, and integer overflow policy explicit before adding APIs that depend on them.

## Base libraries and object AOT increment — 2026-11-30

The product owner approved the Windows x64 AOT direction, ERA-owned foundational libraries, and a staged move from the C# bootstrap to an ERA-written self-hosting compiler.

Implemented in this increment:
- Added `use system` and an ERA-authored `exit(status)` wrapper over the native Windows process-exit service.
- Added `use math` and ERA-authored `min`, `max`, `is_even`, `is_odd`, and `clamp` functions.
- Added AOT support for `type` declarations with `int` and `string` fields, constructors, `set field = parameter`, `new Type(...)`, and direct field reads.
- Changed list slots to 64-bit so an object handle can be appended while retaining existing integer-list behavior.
- Added `examples/car_direct.era`, `examples/math_basics.era`, and `examples/system_basics.era`.

Verification completed:
- `math_basics.era` printed `3, 8, 1, 0, 10` and exited 0.
- `system_basics.era` printed its message and exited 0 through `exit(0)`.
- `car_direct.era` printed `BMW` and `256` and exited 0.
- The user's current `integer_list_api.era` built and ran after appending a `Car` handle.
- Existing integer list access still printed `5, 50` and exited 0.

Known limitations:
- Retrieving an object handle from a list and then reading its fields currently crashes; object-containing lists are not reliable until fixed.
- Strings are not yet general values: object string fields currently require literal initializers.
- System APIs beyond process exit, and most base libraries, remain unimplemented.
- `EraCompiler.cs` remains the C# bootstrap that emits native PE executables. The compiler has not yet been rewritten in ERA or self-hosted.

Next implementation sequence:
1. Fix and type-check object values in collections; add safe object-list readback.
2. Implement first-class ERA strings and the agreed Reader/Writer text APIs.
3. Add essential file, command-line, environment, time, and error APIs through ERA modules and small target-specific primitives.
4. Port the compiler frontend and then code generator into ERA, using the C# bootstrap until ERA can rebuild and verify itself.
5. Remove the bootstrap only after the ERA compiler can reproduce working Windows x64 executables.
