# ERA Implementation Master Plan

**Current milestone:** Approve and build the first native compiler demo  
**Product owner:** AISDOP  
**Public beta target:** January 1, 2027 (planning target)  
**Official product domain:** `era.aisdop.tech`

## Product direction

ERA is an AISDOP product: an independent programming language and developer ecosystem. The long-term product includes a language and compiler toolchain, runtime and libraries, ERA UDE, developer platform, and infrastructure. The compiler must not require LLVM. The frontend is intended for Vercel as a project separate from `gokulprasath.aisdop.tech`; the backend is intended to be separately hosted and Dockerized. Development cadence remains daily, with weekly LinkedIn engineering updates.

## Immediate milestone: native algorithm demo

The chosen first target is a native Linux x86-64 executable, built and run from Windows through WSL. The proposed compiler owns ERA's frontend and x86-64 code generation, then uses GNU `as` and `ld` as non-LLVM assembly/link tools. LLVM is not required. WSL availability is not yet confirmed.

The architecture and language draft are documented for review:

- `docs/compiler-architecture/NATIVE_MVP_PROPOSAL.md`
- `docs/language-spec/MVP_DRAFT.md`

The MVP aims to compile and run a small integer algorithm using functions, variables, arithmetic, conditions, and the proposed `loop` forms. It will not claim to be faster than LLVM. Compile time and executable runtime are separate metrics and must be benchmarked on matched workloads.

## Sequence

1. Review and approve the native architecture proposal and initial language scope.
2. Confirm WSL Linux x64 and the availability of GNU `as` and `ld`.
3. Implement a minimal native compiler slice and a runnable algorithm example.
4. Expand language features based on the demo and validated product needs.
5. Revisit the January 1, 2027 beta target against measured scope and readiness.

## Other workstreams

The business showcase brief and static website concept remain available. The commercial model is still a hypothesis to validate. The website mockup is not a functional compiler or product. Runtime/libraries, UDE, production developer platform, Docker backend, packaging, and beta support remain later workstreams.
