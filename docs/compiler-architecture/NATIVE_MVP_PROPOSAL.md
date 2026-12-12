# ERA Native Compiler MVP — Architecture Proposal

**Status:** Proposed for owner approval; no compiler code has been written.  
**Target:** Linux x86-64 ELF, developed and run through WSL from Windows Command Prompt or PowerShell.  
**LLVM:** Not required.

## Goal

Compile a small ERA program into a native Linux executable and run a basic algorithm. This is a narrow first target, not a claim that ERA already outperforms LLVM-based compilers. Measure compiler time and program runtime separately before making performance claims.

## Proposed pipeline

1. A small bootstrap compiler reads `.era` source and performs lexing, parsing, and basic type checking.
2. ERA's own x86-64 Linux code generator emits assembly for the System V AMD64 ABI.
3. GNU `as` and `ld` assemble and link the output into an ELF executable. These are non-LLVM system tools; this MVP depends on them being available in WSL.
4. Run the resulting executable in the Linux distribution under WSL. Windows can invoke the Linux commands with `wsl <command>`.

This makes ERA's language frontend and code-generation logic our own while reusing the platform assembler and linker. A future project can replace those tools if a fully self-contained toolchain becomes a requirement.

## Why this first target

Linux x86-64 gives the first native compiler one concrete instruction set and executable format. WSL lets development happen from the existing Windows workspace and command line. The compiler does not need LLVM. WSL status could not be verified in the current session; confirm or enable WSL before building/running the ELF demo.

## Initial language slice

The first algorithm demo should support:

- `fn`, `let`, `if`, `else`, `loop`, and `return`.
- `int` as 32-bit signed integer and `int64`; `bool` for conditions.
- Integer literals, variable declarations/assignments, function calls, and return values.
- Arithmetic `+ - * / %`, comparisons, logical `&& || !`, and assignment.
- Condition loop: `loop condition { ... }`.
- Three-part loop: `loop initializer; condition; update { ... }`.
- A small output operation sufficient to display the algorithm result.

Working syntax examples:

```era
fn sum_to(n: int) -> int {
    let total: int = 0;
    loop let i = 1; i <= n; i = i + 1 {
        total = total + i;
    }
    return total;
}
```

```era
if total > 10 {
    print(total);
} else {
    print(0);
}
```

The exact `print` runtime interface and whether `let` permits reassignment while fixing the variable's type must be confirmed as part of the language draft. `float32`, `float64`, `String`, `char`, `input`, `type`/object values, and constructors are planned follow-up work, not promised in the first algorithm executable.

## Performance approach

Prioritize a correct, small executable and transparent measurements. Compare with a suitable LLVM-based baseline only on the same machine, inputs, optimization intent, and target. Report compile time and runtime separately. Do not claim “faster than LLVM” without reproducible benchmark evidence.

## Risks and limits

- First backend supports only Linux x86-64; Windows `.exe` and other CPU targets are out of scope.
- GNU `as` and `ld` are required build tools for this MVP, though LLVM is not.
- WSL installation/state is not confirmed and may require an administrator-enabled install and restart.
- A custom optimizer is not part of the first slice; generated programs may be slower than LLVM-optimized code.
- Bootstrap compiler implementation language is still open; choose after confirming available WSL tools and reviewing this proposal.
- Object types, floating-point behavior, strings, input, and advanced diagnostics need separate design.
