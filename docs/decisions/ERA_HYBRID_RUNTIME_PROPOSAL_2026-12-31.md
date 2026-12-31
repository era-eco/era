# ERA hybrid runtime architecture

**R0 approved · R1–R6 proposed · 31 December 2026 · Baseline `preview-0.2` at `3184393`**

Decision owner — AISDOP product owner. No migration, dependency, release change or implementation is approved by this document. The [accepted C runtime decisions](C_RUNTIME_PROPOSAL_2026-12-20.md), [toolchain decision](MILESTONE_2_AND_TOOLCHAIN_DECISION_2026-12-12.md) and [release plan](RELEASE_1_0_PLAN_2026-12-27.md) remain in force.

## 1. Recommendation and decision boundary

**First establish whether the two existing readers agree on every supported bytecode version.** After that baseline, consider a standalone Rust reader and validator as an optional experiment. Its first job would be to report differences. It would have no execution authority, no native pointers and no place in the installed EDK.

The candidate end state gives Rust responsibility for host resources and admission of bytecode, C11 responsibility for execution and the entire managed heap, and ERA responsibility for the standard library and application APIs. Preserve the current C# compiler unless a separate review demonstrates a reason to replace it. A short loader experiment can succeed even if the host and compiler never move.

The primary question is whether a bounded implementation in safe Rust can reproduce ERA's bytecode semantics, reduce the amount of native parsing we must maintain, and keep startup, memory and distribution costs acceptable. A second production parser that permanently runs on every load would add costs without retiring the existing parser.

**Owner decision.** The [decision register](DECISIONS.md) authorizes R0 compatibility work only. Rust tooling, the R1 prototype and later phases require independent decisions. Neither this investigation nor standard library redesign is a prerequisite for the current private trial.

## 2. What exists and what could change

| Responsibility | Verified starting point | Candidate responsibility | Constraint |
| --- | --- | --- | --- |
| Compiler, Guardian and bytecode emission | [C# compiler](../../compiler/m1/) and [bytecode](../../bytecode/) | Retain C# through the runtime experiment | Preserve language semantics, diagnostics and the `.erab` wire format |
| CLI and execution selection | [EraMain.cs](../../vm/EraMain.cs) handles commands and can invoke bundled `era-c` | Optional Rust host for running a bytecode file first | No change to `era`, `erac`, project discovery or default routing |
| Reader, validator and limits | [C# reader](../../loader/ErabReader.cs), [C# validator](../../loader/ErabValidator.cs), [C reader](../../runtime/c/src/erab_reader.c), [C validator](../../runtime/c/src/erab_validator.c) | Independent Rust verifier, then evaluate a single authoritative path | Preserve supported versions, limits, error categories and canonical dumps |
| VM | [C VM](../../runtime/c/src/vm.c) plus [managed VM](../../vm/VirtualMachine.cs) | Retain C execution and the managed comparison path | No language boundary inside the instruction loop |
| Allocation, roots and collection | [Generational collector](../../runtime/c/src/gc_gen.c) with a relocating root protocol | Keep allocator, collector, write barriers, stacks and object layout together in C | No Rust ownership of movable objects |
| Package management | [Cosmos](../../loader/CosmosManager.cs), project manifests, aliases, locks and local stores | Keep current implementation. Reassess later as a separate project | No concurrent writers or implicit lockfile migration |
| Native packages | [Nebula host ABI](../../runtime/c/include/era/era_nebula.h) and native adapters | Keep the existing native ABI separate from the internal host bridge | No new public plugin ABI |
| Library and applications | [ERA source library](../../stdlib/), [EDK](../../edk/modules/), Router and other Nebulae | Continue in ERA using current language facilities | Library work proceeds independently |
| LSP, UDE and packaging | Managed tooling, [Windows packaging](../../scripts/package.ps1) and [Unix packaging](../../scripts/package.sh) | Retain until a separate proposal demonstrates a benefit | A Rust host alone cannot eliminate all .NET dependencies |

Linux and macOS currently target native C execution where supported. The managed runtime remains the Windows default under the accepted signing plan. The native engine and managed command launcher serve different roles. Keep both available for verification. Do not change the signing, deployment or release policy as a side effect of this work.

### Coverage at the original baseline

At `3184393` both readers accepted headers through v1.7. The [canonical dump document](../../runtime/c/DUMP_FORMAT.md) described v1.0–v1.6. The 177 checked-in files under [corpus/good](../../runtime/c/corpus/good/) had this distribution, read from the two little-endian 16-bit header fields at offsets 4 and 6.

| Header | 1.0 | 1.1 | 1.2 | 1.3 | 1.4 | 1.5 | 1.6 | 1.7 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Files | 4 | 1 | 1 | 1 | 1 | 1 | 168 | 0 |

The baseline also contained 118 [negative fixtures](../../runtime/c/corpus/bad/). The [managed OOP tests](../../tests/m1/OopPhaseATests.cs) covered v1.7 operations and rejection under v1.6. R0 preserves these files and adds four compiled programs and fifteen negative fixtures. See [R0 verification](../../Next_Plan.md#r0-verification) for the results and outstanding native checks.

## 3. Candidate execution model

```mermaid
flowchart TD
    S["ERA source and library modules"] --> CC["Existing C# erac and Guardian"]
    CC --> B["Versioned .erab bytes"]
    B --> M["Existing managed reference path"]
    B --> C["Existing C reader and validator"]
    B -. "R1 comparison only" .-> V["Standalone Rust verifier"]
    V -. "R2 separate consent" .-> H["Experimental Rust host"]
    H --> A["Private C bridge"]
    A --> C
    C --> VM["C VM"]
    VM --> G["C allocator, root tracking and GC"]
    VM --> N["Existing native Nebula ABI"]
```

**R1** compares independent processes. The test harness gives each reader the same immutable fixture, version policy and resource limits. It collects acceptance, diagnostic category and canonical output. A rejection never initiates execution.

**R2** experiments with a deliberately redundant path to measure integration risk. The host opens the input once, bounds its size, reads one immutable buffer, and passes the same bytes to Rust validation and the C bridge. C receives a borrowed byte span, deserializes into C-owned memory and validates before calling the VM. If either check fails, stop and report the discrepancy. Never reopen the path to run different bytes. Retain the independent C checks during the experiment.

**R3** must choose an end state. A permanent two-parser execution path is a poor default. If the measurements favor the existing implementation, keep C authoritative and retain Rust only as an optional comparison tool or retire it. If Rust has a demonstrated advantage, design a reviewed translation from validated Rust data into C-owned module storage and prove equivalent behavior before retiring a production parser. No stage may cast a Rust object graph to an `EraErabModule`.

### Proposed Rust responsibilities

These are working design names, not additions to ERA syntax or public APIs.

| Unit | Owns | Must not own |
| --- | --- | --- |
| Input reader | Bounded immutable bytes, verified length, input origin | Heap objects, package installation or execution |
| Decoder | Version-aware parsing, explicit checked lengths, offsets and counts | Runtime effects or the decision to execute |
| Validator | Instruction, control-flow, type, index, handler and resource checks matching the reference implementations | VM stacks or object pointers |
| Verified module | Immutable description tied to its backing bytes and validation policy | Pointers that outlive the buffer or bypass validation |
| Diagnostic mapper | Stable category, context and source positions where available | New public exit conventions |
| Host controller | Arguments, environment snapshot, resource limits and execution lifetime | Instruction dispatch, garbage collection or package format changes |
| Native bridge | The single reviewed boundary for calling the C implementation | General application logic or an alternate object allocator |

Use concrete private data types for the first reader. Introduce an interface only if a real second implementation or test seam needs it. Keep the parser and validator free of unsafe Rust. Confine unavoidable foreign calls to the bridge, with explicit safety preconditions and failure tests.

## 4. The C boundary and memory contract

The current [reader API](../../runtime/c/include/era/erab.h) already exposes module initialization, byte-span deserialization, validation, diagnostic cleanup and module cleanup. [The VM API](../../runtime/c/include/era/vm.h) accepts an `EraErabModule`, `EraVmOptions` and an `EraVmResult`. Options include C streams, argument pointers and a native host pointer. Keep those platform-specific types inside C.

**Proposed private boundary for R2.** Start with one synchronous execution call. Describe inputs as immutable bytes and a checked length, an explicitly versioned options record, checked argument slices and bounded output buffers. Describe results as a status, program exit code, step count and diagnostic length. Review exact field widths, alignment, encoding, truncation and size limits before implementation. Reject unknown ABI versions and unsupported options before parsing. Keep bridge ABI versions independent of bytecode versions.

| Resource | Owner and validity | Cleanup and failure rule |
| --- | --- | --- |
| Byte buffer, arguments and path text | Rust owns them for the duration of the call. C borrows read-only spans. | C may retain no pointer after return. Reject illegal lengths and unrepresentable paths explicitly. |
| Deserialized module and validation diagnostics | C initializes, populates and frees them. | Release partially initialized state once on every failure path. Never free a Rust allocation in C. |
| VM stack, frames, heap objects and roots | C owns them throughout execution within the existing isolate. | Stop VM activity before releasing its backing module. Use the existing collector and barriers. |
| Native resources and streams | The side that opens or allocates a resource owns its close operation unless documented otherwise. | Borrowed standard streams remain open. End native work before releasing the host. |
| Results | Copy plain values and bounded diagnostic text into caller-owned storage. | Return explicit status. Keep validation failure, uncaught program error, explicit exit and host failure distinguishable. |

The [collector's root visitor](../../runtime/c/include/era/gc_gen.h) updates slots when objects move. A Rust reference cannot follow an unregistered relocation. R2 therefore exports **no managed object pointers**, callbacks, shared mutable heaps or asynchronous access. A future embedding use case would need a separate rooted-handle design with isolate identity, stale-handle detection and deterministic release. Avoid retaining pointers even briefly across allocation points.

Specify a non-unwinding boundary. Translate recoverable errors into results locally. A Rust panic, native exception or non-local jump must never cross the boundary. An in-process C fault can still terminate the process. Use subprocesses for differential tests and evaluate keeping a process boundary when isolation matters. Document layouts and runtime checks against the [Rust layout reference](https://doc.rust-lang.org/reference/type-layout.html) and [Rust FFI guidance](https://doc.rust-lang.org/nomicon/ffi.html#ffi-and-unwinding).

## 5. Migration phases and stop conditions

These phases describe review order. They are not a delivery commitment. Start each phase only after the owner approves its scope. Keep experiments out of release packages and preserve the ability to ship the current toolchain without Rust.

### R0 — Establish the C# and C reference behavior

**Inputs.** Record an immutable commit, supported platforms, configuration, loader limits, package checksums, corpus hashes and versions. Reconcile [LoaderLimits.cs](../../loader/LoaderLimits.cs) with [the native definitions](../../runtime/c/include/era/erab.h) and [native limit checks](../../runtime/c/src/erab_limits.h).

**Work.** Document the actual v1.7 dump fields and opcode behavior. Propose reproducible fixtures from small source examples for type checks, successful and failing checked casts, line information and version rejection. Include programs that exercise interfaces, dispatch and errors. Distinguish a well-formed program that raises an exception from an invalid module. Keep older fixtures unchanged. Run the existing reader and VM comparison tools. Establish baseline cost by platform.

**Exit.** Each supported version has demonstrated coverage, the two reference readers agree on accepted dumps and rejection outcomes, and differences are explained or resolved with tests. Record the approved contract for any ambiguous case.

**Stop or rollback.** If the references disagree, resolve the format or implementation question first. Retain the current readers and release behavior. R0 requires no Rust dependency.

### R1 — Compare an optional Rust reader and validator

**Work.** After toolchain approval, build a separate validation and dump tool. Start with header and limits, then decode tables and instructions, then verify semantic relationships and produce canonical diagnostics. Reuse the same files and test expectations. Do not link it into `era`, `erac`, Cosmos or a release package.

**Exit.** Three-way results agree for the entire approved corpus, including v1.7. Accepted modules produce byte-identical canonical dumps. Rejected modules produce no partial dump and agree on exit status and error category. Require bounded allocations, termination under existing limits, clean stress checks and a written maintenance-cost comparison.

**Stop or rollback.** Retain the tool only if its independent checks justify its upkeep. Removing the optional target must leave the default build, CI and packages functional.

### R2 — Prove a Rust host can invoke the current C engine

**Work.** Begin with one local bytecode file, one synchronous execution and no package installation or network operations. Use the bridge described above. Test success, explicit exit, invalid input, uncaught exceptions, resource exhaustion and repeated initialization and teardown. Add native modules only after lifecycle review.

**Exit.** Compare Rust-hosted C execution with direct C and managed execution for observable results. Verify cleanup on each failure path, root correctness under forced collections, and agreement on diagnostics. Measure duplicate parsing separately from execution overhead.

**Stop or rollback.** Any stale pointer, leak, unexpected acceptance, crash or unexplained output difference blocks progression. Remove the experimental launcher from the test path. Preserve the previous public entry points.

### R3 — Select one production loading strategy

| Option | Benefit | Cost or reason to decline |
| --- | --- | --- |
| Keep C# and C as today | Lowest deployment and support cost | Existing duplication and native parsing remain |
| Keep Rust as a comparison tool only | Independent checks without changing execution | Third reader to maintain |
| Rust host calling a C-owned reader and VM | Clear host lifecycle with minimal changes to execution | C still parses the bytecode. A host rewrite needs separate value |
| Rust loader feeding C-owned execution data | Could remove native parsing from the new execution path | Translation, ABI review, new ownership tests and migration cost |

**Exit.** Provide measured data for each viable option, a recommendation, an owner decision and a deprecation plan. If the last option wins, prove a C-owned builder with checked counts and complete cleanup. Preserve independent C validation until its replacement and all consumers have been reviewed. Choose one authoritative execution path per supported target.

**Stop or rollback.** If no option has sufficient benefit, stay on the current architecture. Keep reference paths accessible to the test harness. A program rejected by the selected path must never be retried automatically on a more permissive loader.

### R4 — Pilot packaging and operational rollback

**Work.** Only after R3 approval, produce a separately named test artifact for one approved OS and architecture. Preserve existing installers, CLI spellings, environment variables, source maps, stack traces, exit codes, search order and offline operation. Test install, upgrade, uninstall and return to the previous package. Repeat on every target before considering any default change.

**Exit.** Existing applications, EDK modules, Nebulae, UDE and editor integrations run from clean environments. Capture checksums, binary sizes, dependency lists and startup results. Confirm Windows signing policy independently. An owner decision is required per change to distribution defaults.

**Stop or rollback.** Withdraw the test artifact, restore the previously approved launcher and package, then rerun the same smoke tests. Preserve user projects, aliases, lockfiles and caches. Keep the managed Windows path while signing requirements remain unresolved.

### R5 — Optional tooling work, independently prioritized

**Cosmos.** First prove read-only manifest, alias, dependency and lockfile equivalence. If justified, run resolution against the current C# implementation before introducing any writes. Reuse the registry compatibility, digest, wrong-version, missing-dependency, cycle, failure cleanup and frozen-offline tests. Only one implementation may own a transaction. Resume with the current manager if output or state diverges.

**LSP and UDE.** Keep the current compiler integration. Consider a shared semantic service only if measurements show real duplication or latency. Require equivalent diagnostics, completion, hover, definition lookup and project import behavior before switching clients.

Neither stream is a prerequisite for the loader. Each needs a separate cost estimate and owner approval.

### R6 — Compiler and self-hosting decision after stabilization

| Path | When to prefer it | Required evidence |
| --- | --- | --- |
| Retain C# | Current compiler delivers the best cost and reliability | Survey startup, build time, editor needs and installation burden |
| C# directly to an ERA compiler | ERA can already express and test the frontend and emit bytecode | Demonstrate a small, independently specified compiler slice and a working bootstrap |
| C# to Rust, with ERA considered later | Measured tooling or deployment needs justify two possible migrations | Show a material improvement, shared assets and budget for keeping both compilers in sync |

The default recommendation is to keep C# and evaluate direct self-hosting before accepting two rewrites. A compiler project requires its own written architecture, initial language subset and explicit owner approval. No grammar, backend, bytecode or compiler edits are authorized here.

If self-hosting is approved later, keep a pinned, reproducible C# seed. Compile the ERA compiler source with the seed, run that first compiler to rebuild the same source, and repeat with the second. Compare the second and third outputs under deterministic inputs, document any allowed metadata differences, and run the full language, diagnostic and compatibility suites. Retain the seed for recovery. Matching output alone does not establish correctness.

## 6. Verification and decision thresholds

These are proposed criteria for review. They do not replace the existing release gates.

| Area | Evidence | Proposed blocking condition |
| --- | --- | --- |
| Bytecode and diagnostics | Extend [reader comparisons](../../runtime/c/tools/differential.ps1) and the [dump specification](../../runtime/c/DUMP_FORMAT.md). Record input hashes and concrete mismatches. | Any incorrect acceptance, rejection, unexplained dump difference or missing version |
| Execution | [VM comparisons](../../runtime/c/tools/differential_vm.ps1), examples, the trial CSV report, OOP, Guardian, package imports and both successful and failing programs | Different output, exit status, source location, error type or visible side effect on deterministic cases |
| Resource lifetime | Forced collections, heap verification, repeated create and destroy cycles, sanitizers, bounded negative tests and the existing fuzz workflow on each changed native path | Any unexplained crash, hang, leak, invalid memory access or limit bypass |
| Performance | Compare each candidate with the same native C build on the same host. Record read, validate, translate, startup, execution, peak memory and installed size separately. | Establish budgets from R0 data before R1. Hold rollout for an unexplained regression or insufficient evidence |
| Distribution | Clean Windows, Linux and macOS installs on supported architectures, offline restore and rollback with existing projects | Newly required developer toolchain, failed rollback, state drift or an unapproved packaging change |

For timing, pin CPU, OS, compiler versions, optimization flags, fixture hashes and GC settings. Measure cold and warmed runs separately. Alternate baseline and candidate order. Start with 30 measured repetitions per workload and repeat noisy comparisons. Report median, p95, spread, absolute change and percentage. Do not infer Rust speed from older C-versus-C# measurements. Use [the benchmark tooling](../../runtime/c/tools/benchmark_compare.sh) where appropriate. A faster median cannot compensate for incorrect output.

At each review supply a table of tested commits, commands, environments, passing and failing cases, artifact checksums, untested targets, engineering cost, benefit and rollback outcome. Keep experimental evidence separate from a production release decision.

## 7. Toolchain independence and open decisions

ERA currently emits its own bytecode. Choosing a host implementation language and choosing an ERA code-generation backend are distinct decisions. The [Rust compiler development guide](https://rustc-dev-guide.rust-lang.org/backend/codegen.html) explains that Rust normally uses LLVM for code generation and describes alternatives. A prebuilt executable can hide a build-time dependency from users. It cannot establish that a source build is independent of that dependency.

Keep the existing build usable without Rust or LLVM. Do not add a mandatory LLVM dependency. Before approving a production Rust path, define whether the independence requirement also covers the bootstrap compiler and its entire build chain. If it does, demonstrate a supported compliant build on every target or retain the current implementation. No backend is selected by this proposal.

| Owner decision | Recommendation | When needed |
| --- | --- | --- |
| Reference behavior and fixtures | R0 only | Approved 31 December 2026 |
| Rust experiment and permitted toolchain | Separate, optional R1 target only after R0 and toolchain review | Before adding Rust files or toolchain dependencies |
| ABI and memory ownership | One synchronous call, C-owned execution memory and no exported managed references | Before R2 |
| Production strategy and deployment | Retain existing defaults until a measured advantage and reversible rollout are demonstrated | R3 and R4 |
| Cosmos, tooling and compiler | Keep separate from the runtime experiment. Preserve the current C# compiler decision | Separate proposals for R5 and R6 |

**Current disposition.** R0 is the only accepted phase. Standard library design review proceeds independently of the runtime decision.
