# ERA AOT and Runtime Direction

**Status:** Approved implementation direction (2026-11-30). Windows x64 AOT and ERA-owned foundational libraries are the current implementation target. Self-hosting is a staged goal, not yet achieved.

## Compilation model

```text
ERA source
  → lexer/parser/type and semantic checks
  → compiler IR (internal representation; bytecode is optional, not the current product artifact)
  → optimizations
  → target-specific native code generation
  → assembler/linker and ERA runtime/library components
  → native executable for one OS/CPU target
```

The compiler can have its own frontend, IR, optimizer, and backend without requiring LLVM. The target assembler/linker is a separate decision; an initial implementation may use platform toolchain components, while a fully self-contained assembler/linker would be a later, much larger undertaking.

AOT executables are target-specific. Cross-platform support means compiling the same ERA source separately for each supported platform and maintaining compatible runtime and library implementations. If one universal bytecode artifact becomes a requirement, that implies a VM/JIT or install-time compilation model and must be designed separately.

## Runtime

AOT does not remove all runtime code. ERA may need target runtime components for memory management, strings, collections, exceptions, I/O, threading, and library operations. Decide which services are linked into each executable and which are shipped as runtime libraries.

## Library model

ERA owns its module APIs and library implementations; example uses are `use math`, `use chart`, and `use ai.chat`. No Python bridge is planned. Libraries may be authored in ERA or use documented target-specific native components, operating-system APIs, graphics/GPU facilities, or hosted model services behind ERA interfaces. “ERA-owned” means ERA controls the public API and compatibility contract; every low-level facility need not be reimplemented from scratch.

## Language positioning

AOT does not by itself make ERA low-level. Current direction is “native AOT language with its own runtime and broad libraries.” Before describing ERA as a low-level/systems language, specify:

- Memory ownership and garbage-collection policy
- Pointers, references, and unsafe operations
- Struct/object layout and ABI
- FFI and operating-system access
- Whether users can opt out of runtime services
- Safety guarantees and error behavior

The existing syntax discussion includes `fn`, `let`, `if`, `else`, unified `loop`, `return`, `type`, and `use`; exact semantics remain open.

## Optimization and benchmarks

AOT optimization is performed before execution using static program information. Measure build time, cold startup, steady-state runtime, peak memory, executable size, and correctness. Compare the same workload and target with suitable AOT and JIT baselines. Do not promise that ERA is faster than Java or LLVM until measurements support the claim.

## First proof

Build a narrow compiler/runtime path that produces and runs one native executable for a declared target. Add a library module only when it is needed for the selected demonstration. Windows x64 is the first target. Additional targets require separate runtime and ABI implementations.
