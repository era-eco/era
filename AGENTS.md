# ERA Engineering Governance

## Product and delivery context
- ERA is an AISDOP product: an independent programming language and development ecosystem.
- The public beta target is January 1, 2027. Treat this as a target, not a promise; keep scope and readiness visible.
- Development work is planned daily. Share a weekly LinkedIn engineering update about meaningful challenges, discoveries, experiments, and lessons; do not turn routine daily work into promotional posts.
- The ERA frontend is intended for Vercel, with `era.aisdop.tech` as the product domain. The existing Vercel project `gokulprasath.aisdop.tech` is separate and must not be disrupted.
- The backend is intended to be separately hosted and Dockerized, with local development and HTTPS support considered in the design.
- Evaluate coding-agent options before treating one as the default. The plan is to use one paid subscription.

## Engineering rules
- Do not implement compiler code until the user approves a written compiler architecture and initial language scope.
- Do not make product, language, architecture, hosting, security, or release decisions that require user approval. Document options, trade-offs, and the decision needed.
- Preserve the independent compiler toolchain goal. LLVM must not be a required dependency. Do not infer that LLVM is prohibited as an optional comparison or backend; ask before committing to any backend design.
- Keep product decisions and technical decisions traceable in `docs/decisions/`. Mark proposals as proposals and accepted decisions as accepted.
- Prefer small, reviewable changes. Explain what changed and how it was checked. Do not claim checks were run when they were not.
- Never commit secrets, credentials, personal tokens, or production data. Use documented secret management when infrastructure work begins.
- Keep documentation consistent with the actual state of the project. Clearly distinguish existing implementation from plans and assumptions.
- Treat all files under any `sources/` directory in a ChatGPT project mirror as read-only reference material. Do not edit, rename, move, or delete them.

## Working agreement
- The product owner leads architecture, planning, priorities, and release approval.
- Codex supports repository inspection, documentation, implementation after approval, and verification.
- Ask for a decision only when progress depends on it; continue independent, reversible documentation work meanwhile.
