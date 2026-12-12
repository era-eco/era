# ERA Roadmap — Native Compiler First Slice

## Completed foundation
- [x] Inspect the exact `E:\Era` directory and preserve existing work.
- [x] Create project governance, planning, product, and architecture documentation.
- [x] Prepare a business showcase brief and static product concept prototype.

## Current: native algorithm compiler
- [x] Choose Linux x86-64 as the first native executable target, accessed through WSL from Windows command line.
- [x] Draft compiler architecture and initial language scope.
- [ ] Product-owner approval of `docs/compiler-architecture/NATIVE_MVP_PROPOSAL.md` and `docs/language-spec/MVP_DRAFT.md`.
- [ ] Confirm WSL installation/state and GNU assembler/linker availability.
- [ ] Implement a small ERA compiler backend that emits a native Linux executable without requiring LLVM.
- [ ] Compile and run one algorithm example; clearly document supported syntax and limitations.
- [ ] Measure compile time and program runtime separately. Make no performance claim without reproducible comparisons.

## After the first executable
- Expand types and language features in small reviewed increments.
- Reassess whether to keep GNU `as`/`ld` or replace them with ERA-owned assembler/linker components.
- Validate beta scope and readiness against the January 1, 2027 planning target.

## Later product work
- Validate the business model and beta audience with prospective users.
- Define runtime, standard libraries, UDE, packaging, documentation, support, and release scope.
- Build the separate Vercel developer platform and plan the separately hosted Docker backend.
