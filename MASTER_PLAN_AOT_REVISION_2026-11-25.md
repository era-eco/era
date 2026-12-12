# ERA Master Plan — AOT Ecosystem Revision

**Date:** November 25, 2026  
**Product owner:** AISDOP  
**Beta target:** January 1, 2027, as a planning target  
**Status:** Direction captured; technical and commercial details still require specification and validation.

## Product vision

ERA is an AISDOP programming-language ecosystem. The long-term vision is an AOT language with its own compiler, runtime support, standard and specialized libraries, package/build tools, UDE, documentation, and developer platform. The aim is broad capability comparable to the ecosystems developers find in languages such as Python and Java, with APIs and implementations designed for ERA. Python is an example of ecosystem breadth; a Python bridge is not planned.

## Compilation direction

ERA source is compiled ahead of execution into native code. A compiler may use an internal IR or bytecode as a temporary representation, but the current direction is to deliver target-specific native executables. The same source can build for multiple platforms; each OS/CPU target needs its own executable and validated runtime/library implementation.

AOT can remove runtime JIT warm-up. It does not guarantee faster steady-state performance. ERA performance claims require comparable, reproducible measurements.

## ERA-owned libraries

Candidate module syntax includes `use math`, `use chart`, and `use ai.chat`. These are examples, not a finalized grammar or library roadmap. The long-term portfolio may include math, text, collections, files, networking, data, charts/visualization, AI, and other capabilities. Each API, implementation, target support, dependencies, and maintenance cost must be defined.

## Business thesis

A business may be possible if ERA solves a valuable, specific problem for a reachable group of developers or organizations. A broad language and library catalog alone is not a business case. The buyer, urgent use case, differentiation, adoption path, willingness to pay, and revenue model have not been validated. Use the business viability document to test these assumptions before committing to a large build-out.

## Near-term sequence

1. Decide the first target and compiler implementation architecture.
2. Specify a small language slice and runtime contract.
3. Identify one target user and one workflow to demonstrate.
4. Build one end-to-end AOT executable for that workflow.
5. Add only the ERA-owned library capability needed by the use case.
6. Benchmark and gather user evidence; expand platform and library coverage in stages.
7. Reassess beta scope and date against what is working and supportable.

## Constraints retained

- LLVM must not be a required dependency.
- Website direction: separate Vercel project at `era.aisdop.tech`, separate from `gokulprasath.aisdop.tech`.
- Backend direction: separately hosted and Dockerized.
- Development cadence: daily; LinkedIn engineering updates: weekly.
- No compiler code is implemented by this revision.
