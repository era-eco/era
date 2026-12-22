# Decision: ERA Runtime in C (GCC), with Isolates and a Generational GC

**Status:** Accepted (product owner, in chat, 2026-12-20). D1–D7 accepted as recommended in Section 11; D5 chosen: signed development builds plus Linux CI. Extended by [GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md](GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md). Phase P0 (reader, validator, fuzzing) was merged on 2026-12-22 in `runtime/c/`; P1–P5 are not started, and `era` still uses the C# VM.
**Date:** 2026-12-20
**Author:** Claude (drafted for the product owner)
**Decision owner:** Product owner

## 1. Summary

Replace the C# virtual machine (`era`) with a new runtime written in C11 and built with GCC. The compiler (`erac`, C#) stays as it is for now and keeps producing `.erab` bytecode. The `.erab` format is the contract between the two, so the new runtime can be checked against the old one, program by program, before it replaces it.

The new runtime gives each thread its own heap (an *isolate*), allocates new objects by bumping a pointer in a small *nursery*, and uses a generational garbage collector. Large numeric data such as tensors lives outside the GC heap, so ERA's AI Nebulae can hand memory to C/C++ libraries without copying.

## 2. Where we are today (checked in the code on 2026-12-20)

| Part | Today | Problem for speed or scale |
|---|---|---|
| VM loop | `vm/VirtualMachine.cs`, 3,249 lines, a `switch` over 122 opcodes | One large switch in managed code; no control over dispatch |
| Values | `gc/EraValue.cs`: a struct holding a kind byte plus separate `double`, `int`, `bool`, `long`, and `float` fields | Every register carries all six fields, so each value is several times larger than needed |
| Heap | `gc/GcHeap.cs`: a list of slots holding C# objects (`EraStringObj`, `EraListObj`, `EraInstanceObj`, `EraClosureObj`), mark-and-sweep from a threshold of 256 objects | ERA objects are .NET objects, so two garbage collectors run on top of each other; no generations; every collection walks the whole heap |
| Threads | Single-threaded (one helper thread for output only) | No way to use more than one core from ERA code |
| Nebula bridge | Syscalls 79–84 (`SpaceOpen` … `SpaceAvailable`), handles finalized by `GcHeap` | Works, but there is no stable C interface for native libraries |
| Speed | Informal benchmarks earlier in this work put ERA at roughly CPython speed | Not yet a measured, repeatable benchmark suite |

## 3. Goals and non-goals

**Goals**
1. Run ERA programs much faster than the C# VM, measured with a fixed benchmark suite (Section 10).
2. Predictable memory use: short pauses for young objects, no layered garbage collectors.
3. Reliability that can be shown, not just claimed: stress modes, sanitizers, fuzzing, and side-by-side comparison with the C# VM.
4. A base for next year's backend framework: real multi-core use without global locks.
5. A stable C interface so Nebulae can wrap C/C++ libraries (for example ONNX Runtime, libtorch, Arrow, DuckDB, OpenBLAS) without Python.

**Non-goals for this proposal**
- Rewriting the compiler. `erac` stays in C# until the runtime is done; moving it is a separate decision.
- A JIT. An interpreter first; a JIT can be proposed later, once there are measurements.
- LLVM. Not used and not required (per `AGENTS.md`).

## 4. Language and toolchain

| Item | Proposal |
|---|---|
| Runtime language | C11. C++17 is allowed only inside Nebula adapters that wrap C++ libraries. |
| Compiler | GCC everywhere it is available: MSYS2 **UCRT64** GCC on Windows, GCC on Linux. On macOS, Apple ships Clang as `gcc`; we accept Clang there or install real GCC through Homebrew (decision D3). |
| Build | CMake + Ninja |
| Windows setup | `C:\msys64` is installed but has no GCC yet. In an MSYS2 UCRT64 shell: `pacman -S mingw-w64-ucrt-x86_64-gcc mingw-w64-ucrt-x86_64-cmake mingw-w64-ucrt-x86_64-ninja` |
| Output | A single native `era` executable that needs no .NET, Python, or other runtime |

**g++ vs gcc.** `gcc` compiles C; `g++` is the same compiler family set to C++. We use `gcc` for the runtime and `g++` only for C++ Nebula adapters.

## 5. Runtime design

### 5.1 Values: typed 8-byte registers

ERA is statically typed: the compiler knows whether each register holds an `int`, a `double`, or an object reference. The runtime can therefore store every register as one untagged 8-byte slot (`int64_t`, `double`, or a pointer) instead of a tagged struct.

The garbage collector still needs to know which slots hold references. Each function gets a **stack map**: a small table that says, at each point where a collection can happen, which registers are references.

- If `.erab` already records enough type information for this, the runtime builds the maps while loading.
- If not, `.erab v1.6` adds a per-function register-kind table. This is a small compiler change, and it also helps the validator.

*Needs checking before approval:* how much type information `.erab v1.5` already carries.

### 5.2 Dispatch

The interpreter uses GCC's *computed goto* (`goto *labels[op]`), which is usually noticeably faster than a `switch` on modern CPUs. A plain `switch` build stays available for compilers without the extension. Common instruction pairs can be fused into *superinstructions* later, based on profiling.

### 5.3 Memory: isolates

An **isolate** is one heap plus the ERA code running on it, owned by exactly one OS thread.

- Isolates do not share mutable objects, so allocation and garbage collection need no locks.
- Isolates talk by sending messages. Small values are copied. Large immutable buffers (strings, tensors) are passed by handle with a reference count, so nothing large is copied.
- A program starts with one isolate, so today's programs behave exactly as they do now.
- The backend framework can later run one isolate per core.

### 5.4 Memory: the generational heap (per isolate)

| Space | What lives there | How it is collected |
|---|---|---|
| **Nursery** (for example 2–8 MB, tunable) | Every new object | Allocation is a pointer bump. A *minor GC* copies the surviving objects out, then resets the nursery in one step. |
| **Old generation** | Objects that survived a set number of minor GCs | *Major GC*: mark-and-sweep with size-class free lists. Incremental marking can be added later. |
| **Large-object space** | Objects above a threshold (for example 8 KB) | Allocated directly, never copied, swept with the old generation |
| **External memory** | Tensors and native buffers owned by Nebulae | Freed when the owning handle object dies; its size counts towards the GC trigger, so large native buffers still prompt collections |

- **Write barrier.** When an old object is changed to point at a young one, a *card table* records it, so a minor GC does not have to scan the whole old generation.
- **Pinning.** Objects handed to native code are pinned or kept outside the nursery, so the copying collector never moves memory that C code is using.

### 5.5 Strings

Decision D4: use UTF-8 (compact, matches most C libraries and the web) or keep UTF-16 (matches today's C# behaviour for `length` and `char`). The answer changes what `"é".length` returns, so it must be fixed before the runtime is built.

### 5.6 Native interface for Nebulae

A versioned C header, `era_nebula.h` (`nebula-abi-1`), defines how a native Nebula registers functions, receives arguments, and creates handles and tensors.

- Tensors follow the **DLPack** layout, so they can move between ONNX Runtime, libtorch, and others without copying.
- The existing adapter kinds (`native_ffi`, `local_runtime`, `service`) stay. `native_ffi` becomes the fast path.
- Syscalls 79–84 keep their numbers, so existing `.erab v1.5` files keep running.

### 5.7 Errors

Runtime errors carry the source file and line. This needs a line table in `.erab`, which the C# VM also lacks today. The table should be added in the same `.erab` version as the stack maps.

## 6. Reliability

| Method | What it catches |
|---|---|
| **Differential testing** | Run every test program and example on both the C# VM and the C runtime; outputs and exit codes must match exactly. |
| **GC stress mode** | Collect at every allocation. Finds missing roots and wrong stack maps quickly. |
| **Heap verifier** | A debug pass that checks every pointer after each collection |
| **AddressSanitizer + UndefinedBehaviorSanitizer** | Builds in CI on Linux that catch memory errors and undefined behaviour |
| **Fuzzing** | Feed random and mutated `.erab` files to the loader and validator (AFL++ with GCC). The validator must reject bad input without crashing. |
| **Limits** | Hard caps on heap size, stack depth, and steps, with clean errors instead of crashes (the C# VM already has step and loader limits; keep them) |

## 7. Plan and exit criteria

| Phase | Work | Done when |
|---|---|---|
| P0 | Toolchain, CMake project, `.erab` reader and validator in C, fuzzing | Reads every `.erab` the C# loader reads; fuzzing runs for 1 hour without a crash |
| P1 | Interpreter and a simple non-moving mark-sweep GC | Every test program and example matches the C# VM exactly |
| P2 | Nursery, copying minor GC, card table, stress mode | Still matches the C# VM with GC stress on; sanitizer builds are clean |
| P3 | Benchmarks, tuning, switch the default `era` to the C runtime | Benchmark targets met (Section 10); the C# VM is kept as a reference for one release |
| P4 | Isolates and message passing | Multi-isolate tests pass under the sanitizers' thread checker |
| P5 | `era_nebula.h`, DLPack tensors, first native Nebula | One real C/C++ library (for example ONNX Runtime) runs from ERA with no Python installed |

## 8. Testing on this machine

Windows Application Control (WDAC) on the development machine blocks unsigned executables. Today the C# tests get around it by loading the code into PowerShell. A native `era.exe` built with GCC will be blocked the same way, and PowerShell cannot load it in-process.

Options (decision D5):
1. Sign development builds with a code-signing certificate the policy trusts.
2. Ask whoever manages the policy to allow the build folder.
3. Run the native tests in WSL or a Linux CI runner, and on Windows only for release builds.

Without one of these, the C runtime cannot be run or tested on this machine.

**Correction (2026-12-21).** Checked on the machine: the block comes from Windows **Smart App Control** (Windows 11 Home; registry `HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy`, `VerifiedAndReputablePolicyState = 1`, meaning enforced), which is built on WDAC. There is no administrator policy to change, so option 2 does not apply. Smart App Control lets through only signed or well-known programs. The remaining ways are option 1 (a signing certificate that Smart App Control trusts) and option 3 (WSL or Linux CI). WSL is present on the machine but has no Linux distribution installed. MSYS2's own programs run; GCC is not installed in it yet.

## 9. Risks

- **Size of the work.** This is the largest change in ERA so far. Phase exit criteria keep it in reviewable steps.
- **Two runtimes for a while.** They must stay identical in behaviour; differential testing is the guard.
- **GC bugs are subtle.** Stress mode, the heap verifier, and sanitizers are required from P1, not added later.
- **macOS toolchain.** Apple's toolchain is Clang; supporting both compilers needs care with GCC-only features (computed goto works in both).

## 10. How "faster" will be measured

Build a fixed benchmark suite in `benchmarks/` (integer loops, method calls, object allocation, string building, list operations, a GC-heavy tree benchmark) and record times for the C# VM, the C runtime, CPython, and Java on the same machine.

Proposed target for P3: **at least 5× faster than the C# VM on the suite's median**. This is a target to measure against, not a promise.

## 11. Decisions (accepted 2026-12-20 as recommended)

| # | Decision | Recommendation |
|---|---|---|
| D1 | Approve the C11 + GCC runtime with the `.erab` format as the contract | Approve |
| D2 | Approve isolates, the nursery with bump allocation, and generational GC as the memory model (agreed in chat; record it here) | Approve |
| D3 | macOS compiler: accept Apple Clang, or require Homebrew GCC | Accept Clang for macOS builds |
| D4 | String encoding: UTF-8 or UTF-16 | UTF-8 |
| D5 | How native builds run under WDAC (Section 8) | **Chosen 2026-12-20:** signed development builds, plus Linux CI |
| D6 | Allow `.erab v1.6` (stack maps and line table) | Approve |
| D7 | Keep the compiler in C# for now | Keep it; revisit after P3 |
