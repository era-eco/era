# Compiler Architecture Review — Day 1

**Review type:** Read-only baseline review  
**Implementation status:** None observed; target directory was empty at inspection.  
**Decision status:** No compiler architecture is approved.

## Evidence reviewed

- The exact target `E:\Era` existed and contained no files or child directories at inspection.
- The referenced planning conversation describes ERA as an independent compiler/toolchain product, with LLVM not required, and asks for compiler implementation to wait for architecture approval.
- No source code, language specification, compiler design, or project source files were available in the workspace mirror.

## Findings

There is no existing implementation to evaluate for correctness, portability, performance, or maintainability. The available information expresses product goals, not enough technical constraints to select a compiler pipeline, implementation language, intermediate representation, code-generation strategy, target platform, runtime ABI, or build system. Choosing these now would be an architectural decision without evidence or owner approval.

The “independent toolchain” requirement is recorded as a constraint that LLVM cannot be mandatory. It does not, by itself, settle whether LLVM can be an optional backend, nor does it select an alternative.

## Decisions needed before compiler implementation

1. Initial beta users, supported OS/CPU targets, and distribution format.
2. Initial language feature set and semantic rules.
3. Compiler implementation language and portability requirements.
4. Pipeline and representation strategy (for example, direct code generation versus one or more intermediate representations).
5. Native code-generation approach and any permitted optional dependencies.
6. Runtime responsibilities, calling convention/ABI, and standard-library boundary.
7. Diagnostics, debugging, testing, and reproducible-build expectations.

## Recommendation

Prepare two or three architecture options against the answers above, including dependency, portability, learning, delivery-time, and maintenance trade-offs. Ask the product owner to select/approve an option and initial language scope before writing compiler code.
