# Decision: Work Order Before the Public Beta

**Status:** Accepted (product owner, in chat, 2026-12-21).
**Date:** 2026-12-21
**Decision owner:** Product owner
**Related:** [C_RUNTIME_PROPOSAL_2026-12-20.md](C_RUNTIME_PROPOSAL_2026-12-20.md), [COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md](COSMOS_NEBULA_STAR_NAMING_PROPOSAL_2026-12-20.md), [OOP_PROPOSAL_2026-12-20.md](OOP_PROPOSAL_2026-12-20.md), [GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md](GUARDIAN_AND_ADAPTIVE_RUNTIME_DECISION_2026-12-20.md)

## Decision

Before the public beta, the work goes in this order:

1. **The C runtime** and **Cosmos / Nebula / Star** (the Space subsystem renamed and made production-ready), side by side.
2. **OOP Phase A.**
3. **Guardian v2.**

The product owner decides the release date on **December 30, 2026**, based on where this work stands then. January 1, 2027 remains the target until that day.

## What this changes

- Earlier advice (Claude, 2026-12-21) was to make the beta from what already works and leave this work until after. The product owner chose to do it first.
- The swarm plan for this work is [SWARM_WAVE_2_2026-12-21.md](../plans/SWARM_WAVE_2_2026-12-21.md).

## Facts to weigh on December 30

These are stated so the date decision is made on evidence:

- The C runtime has six phases (P0–P5, Section 7 of the C runtime decision). The C runtime replaces the C# VM only at **P3**, after it matches the C# VM on every test and meets the benchmark target. Each phase has a written "done when" check. On December 30 the plan reports which checks have passed.
- On this development machine, Windows **Smart App Control** is on (enforced). It blocks programs built locally that are not signed, which includes anything GCC builds. Until the C runtime is built and tested somewhere else (WSL or Linux CI) or signed, it cannot be run here. See Section 8 of the C runtime decision.
- OOP Phase A changes the language and probably `.erab`, so the C runtime must support it too. Every `.erab` change made while the C runtime is being written is extra work for it.
- Cosmos production-readiness here means the rename, old names kept as aliases for one release, `era cosmos migrate`, tests, and docs. Native Nebulae (`native_ffi`) need C runtime phase P5, and the online catalogue needs a hosting decision; neither is part of this step.

## Still open

- ~~How the C runtime is built and tested on this machine.~~ Settled 2026-12-21 by the product owner: GitHub Actions on Linux, with `era-eco/era` made private first (WSL could not be installed). See the wave 2 plan.
- Whether Claude writes the C runtime's GC core itself (proposed 2026-12-20, not decided).
- The beta version number.
