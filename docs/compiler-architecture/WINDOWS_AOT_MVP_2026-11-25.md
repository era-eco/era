# ERA Windows AOT MVP — Initial Implementation

**Status:** Implemented and demonstrated locally
**Target:** Windows x64 PE executable
**Execution model:** Ahead of time (AOT); the generated program contains x64 machine code and needs no ERA VM or JIT.

## Bootstrap approach

The current environment provides Windows PowerShell 5.1 and its `Add-Type` C# compiler, but no native C/C++ compiler or linker. The bootstrap compiler frontend and PE writer are C# loaded by `compiler/build.ps1`. The ERA compiler emits x64 machine code and writes a PE32+ executable directly. The bootstrap host is a development tool; it is not part of the generated ERA executable.

The generated program imports `printf` from Windows `msvcrt.dll` and `ExitProcess` from `KERNEL32.dll`. LLVM and external assemblers/linkers are not required for this slice. The emitted PE format, imports, and Windows x64 calling convention are prototype code and need more validation before general use.

## MVP syntax

- `fn name(int parameter) -> int { ... }`
- `let name = integer;` and `let name: int = integer;`
- Assignment, `++`, `--`, arithmetic, comparisons, `&&`, `||`, unary `!` and `-`
- `if condition { ... } else { ... }`
- `loop condition { ... }` and `loop let i = start; condition; update { ... }`
- `return integer;` and `print(integer);`
- Signed 32-bit integer operations and up to four integer function parameters
- No objects, strings, floats, input, or external ERA libraries in this first slice

## Demo and verified result

`examples/sum_to.era` sums integers from 1 through 10. Build it from PowerShell with:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File E:\Era\compiler\build.ps1
E:\Era\build\sum_to.exe
```

The generated executable printed `55` and exited with code `0` on the Windows development machine on 2026-11-25.

## Limitations and next engineering work

This is a narrow first backend. It does not define a stable ABI, memory model, cross-platform runtime, standard library, package format, or performance claim. It depends on Windows system DLLs. Add diagnostics and semantic validation, improve compiler organization, and broaden executable-format and behavior coverage before treating it as a usable compiler. Keep the Windows x64 target as the first prototype target; other platform targets remain future work.