# ERA Native Code (`.ern`) and Runtime Environment (ERE) ABI

**Status:** Approved architectural contract (2026-12-11); implementation in progress.

## 1. Two-Stage Execution Model

1. **ERA Compiler (`erac`)** compiles `.era` sources into **ERA Native Code (`.ern`)**.
2. **ERA Runtime Environment (`era`)** loads `.ern`, parses its **Type Metadata Table** into the Runtime Type Registry at program load time, and converts the typed IR into **Windows x64 native machine code** (with zero LLVM).
   - `era run <program.ern>`: Converts IR into executable memory (`VirtualAlloc`) and executes immediately.
   - `era build <program.ern> -o <out.exe>`: Converts IR offline and links a standalone PE32+ executable embedding `.rdata` Type Metadata, `.text` machine code, and ERE runtime services.

## 2. `.ern` Binary Container Layout

Little-endian binary layout:

- **Header (32 bytes)**:
  - `0x00` (4B): Magic `"ERAN"`
  - `0x04` (4B): Format version (`1`)
  - `0x08` (4B): Flags (`0` = console/library, `1` = Application entry)
  - `0x0C` (4B): Entry function ID (`-1` if none)
  - `0x10` (4B): Constant Pool offset
  - `0x14` (4B): Type Metadata Table offset
  - `0x18` (4B): Function IR Table offset
  - `0x1C` (4B): Source Map offset
- **Constant Pool**: Count + entries (`1` = `int64`, `2` = `UTF-8 String`, `3` = `bool`).
- **Type Metadata Table**: Loaded into memory at startup. Stores each `type`: `typeId`, `nameConstIdx`, `packageConstIdx`, `flags` (`IsApplication`, `IsService`), fields (`nameConstIdx`, `typeId`, `byteOffset`), constructor IR ID, and method descriptors (`nameConstIdx`, `irFuncId`, `paramTypes`, `returnType`).
- **Function IR Table**: Parameter types, return type, local count, and typed IR instructions.
- **Source Map**: IR instruction index to `(fileConstIdx, line, col)` for runtime diagnostics.

## 3. ERE Value & Object Representation (Windows x64)

All local slots, stack slots, and parameter/return registers use uniform **64-bit values** (`RAX`, `RCX`, `RDX`, `R8`, `R9` + 32-byte Windows x64 shadow space):

- **`int`**: Signed 64-bit two's-complement integer (`int64`).
- **`bool`**: `0` (`false`) or `1` (`true`) in 64-bit register.
- **`String`**: 64-bit pointer to heap/rodata descriptor:
  `[ +0: RuntimeType* (8B) | +8: UTF-8 BytePtr (8B) | +16: ByteLength (8B) ]`
- **Class Instance (`type`)**: 64-bit pointer to heap block:
  `[ +0: RuntimeType* (8B) | +8: Field0 (8B) | +16: Field1 (8B) | ... ]`
- **`List`**: 64-bit pointer to heap header:
  `[ +0: RuntimeType* (8B) | +8: ItemsPtr (8B) | +16: Length (8B) | +24: Capacity (8B) | +32: ElementTypeId (8B) ]`

Because every object carries its `RuntimeType*` pointer at offset `+0`, collections and generic helpers (`print`, JSON serializer) inspect loaded Type Metadata safely without type-confusion crashes.

## 4. OS Imports (Windows x64)

Standalone PE binaries import only Windows system DLLs (no MSVC CRT, no LLVM, no .NET runtime):
- `KERNEL32.dll`: `ExitProcess`, `GetStdHandle`, `ReadFile`, `WriteFile`, `GetProcessHeap`, `HeapAlloc`, `HeapReAlloc`, `QueryPerformanceCounter`, `QueryPerformanceFrequency`, `CreateFileA`, `GetFileSizeEx`, `CloseHandle`, `GetCommandLineA`, `Sleep`.
- `WS2_32.dll` (when backend framework is linked): `WSAStartup`, `socket`, `bind`, `listen`, `accept`, `recv`, `send`, `closesocket`, `htons`, `WSACleanup`.
