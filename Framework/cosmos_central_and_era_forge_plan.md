# Cosmos Central, ERA Forge and the Intent Contract API

**Revised 29 December 2026 · AISDOP · Proposal for owner review**

The [accepted direction](../docs/decisions/ICA_AND_FORGE_DIRECTION_2026-12-29.md) gives ERA first priority. Implementation, publication and release changes await separate approval. This replaces the earlier choice between ERA and Spring Boot as first target.

## Three independent responsibilities

| Work | Responsibility | Independence test |
| --- | --- | --- |
| [ICA](ICA.md) | AISDOP stewards an open, language-neutral specification for declaring, previewing, approving, executing and tracking business actions. | A team can implement a compatible client or server from public documentation and examples, with no ERA, Forge, Cosmos, AISDOP account or hosted service required. |
| [ERA Forge](FORGE.md) | Independent AISDOP product that generates backend code and optional ICA bindings. ERA is the first supported target. Java and Python follow when the ERA workflow is proven. | The same contract can be served by hand-written code. A developer can adopt a future Java or Python target without rewriting the application in ERA. |
| [Cosmos Central](#cosmos-central) | Online discovery and distribution of versioned ERA Nebulae and their exported Stars. | A local ERA service and Forge regeneration work without a registry connection. ICA remains usable by projects that never install a Nebula. |

## What exists today

The EDK has CSV, JSON and HTTP message codecs. The working tree includes ERA Router (web.router), a pure ERA module that dispatches requests in process. The [old framework](../archive/Framework/backend/framework.era) relies on networking and reflection from the frozen native prototype. It does not establish that a generated service can listen for HTTP requests on the current VM. An actual listener, persistent storage and a recoverable execution model must be demonstrated before describing an end-to-end server as working.

The [ERA release plan](../docs/decisions/RELEASE_1_0_PLAN_2026-12-27.md) and [private trial](../examples/trial/TRIAL_GUIDE.md) retain their existing criteria. Neither Forge nor a new ICA implementation adds a launch requirement. Existing catalogue publication work stays distinct from the expanded registry below.

## Proposed order and exit tests

For a solo maintainer, finish one demonstrable step before starting the next. The numbers indicate sequence, not dates or implementation approval.

| Step | Deliverable | Evidence required to advance |
| --- | --- | --- |
| 0 · Review | Resolve the checklist below. Record each accepted decision separately. | Product owner explicitly approves the next scope. |
| 1 · Open ICA draft | Document behavior and portable request, response and failure fixtures independently of code generation. | An independent reader can identify the target, allowed effects and retry outcome without reading Forge source. |
| 2 · ERA reference first | Hand-write one ERA intent using synthetic orders and a simulated refund. Begin with in-process execution. | Exercise preview, stale approval, duplicate and conflicting retries, delayed completion and process restart. No real money or customer data. |
| 3 · ERA backend proof | After runtime approval, connect a real local HTTP listener and persistent store. | A separate client previews and commits over HTTP. Restart the service and retrieve the same receipt. An in-memory demo alone cannot pass. |
| 4 · Forge for ERA | Generate the same use case and keep the pricing rule developer-owned. | Run identical ICA fixtures against both implementations. Apply the day-30 change below, then run generation again with no differences. |
| 5 · Portability | Have an outside implementer use the public ICA material without Forge. Select one Java or Python target for Forge only after the ERA checks pass. | Independent client or server exchanges compatible messages. A second generated target passes the shared tests before being called supported. |

Central has its own approval and test sequence. It can support package distribution without sitting on the critical path for the ERA reference.

## One example across all three designs

A customer asks to cancel their latest order. Preview identifies a particular order, revision, refund amount and currency. The client approves that specific plan. The service must never substitute a different order. If another order becomes latest, relevant facts change or permission is revoked, the old plan cannot authorize a new action. A lost response must be recoverable through the original receipt.

On day 30, add a discount field and an invoice table. Regenerate while preserving the custom pricing hook, prior migrations and existing rows. Test an outstanding preview from day 29. If the discount changes the approved refund, reject the stale preview and require a new one. A committed receipt remains readable under its original contract. A previously handled retry must never issue another refund. This scenario tests protocol stability and regeneration together.

## Cosmos Central

### C1 · Catalogue and resolution

- Follow the [accepted project layout](../docs/decisions/SPACE_COSMOS_DIRECTORY_LAYOUT_DECISION_2026-12-29.md). New projects use `.space/cosmos/{cosmos.json,cosmos.lock,index.json}`. Mirror non-native package content under `.space/cosmos/nebulae/`. Keep native files in the verified global store. Respect both earlier layouts until explicit migration.
- Treat [catalog.json](../website/nebulae/catalog.json) as a starting inventory. A listed manifest with empty artifacts is not a published download. Keep the static index on the approved website host. Preserve the existing GitHub Releases artifact direction pending confirmation of the public destination. R2 remains an alternative requiring approval.
- Propose a versioned v2 index alongside v1 until compatibility tests pass. Retain searchable names, categories, aliases, descriptions and Stars. For each package version record license, ABI, capabilities, dependencies, publication time and artifacts. Each artifact needs a platform, adapter, format, URL, byte size and archive digest. Define signature identity and verification rules before claiming publisher trust.
- Make search, info and load share a resolver. Accept a valid registry-only ID even when the built-in catalogue lacks it. Distinguish a local directory, bundled package and remote entry. Show the selected source. Avoid silently substituting another source when a pinned download fails.
- Prefer an exact supported platform. Permit an `any` pure-ERA variant only when the contract allows it. Use ZIP first because the current loader extracts ZIP. Gate tar.gz on explicit extraction and compatibility tests.

### C2 · Repeatable installs

- Resolve dependency constraints as a graph before installation. Report incompatible ranges and cycles with the dependency chain. Verify every archive, including transitive dependencies, against the expected digest before extraction. Keep archive and installed-tree hashes distinct.
- Proposed lock behavior pins version, source, adapter and per-platform artifact identity. Distinct variants must not collide in storage. Decide whether to extend the current store key or restrict a store to one target before changing the format. Frozen installs must fail on absent pins. Offline installs must use verified local data or explain what is missing.
- Stage and verify the complete install before updating the project's active index and lock. Simulate interruptions, invalid archives, missing dependencies, incompatible ABI and digest mismatches. The previous working environment must remain usable.

### C3 · Publishing and discovery

- Proposed `era cosmos pack` validates the manifest, includes only declared files, checks for forbidden content and emits reproducible ZIP bytes plus metadata. Proposed `era cosmos index` validates metadata and emits a reviewable catalogue change. No automatic public upload.
- A proposed review workflow checks ownership, version immutability, signatures under the approved policy and smoke tests. Publish a complete verified artifact set before advertising the version. Reject replacement of previously released bytes. Document how a bad version is withdrawn without silently rewriting existing locks.
- A searchable hub should display supported platforms, capabilities, provenance, license and installation instructions. Show prototype and unavailable states explicitly.
- Acceptance test uses a registry-only package with a transitive dependency in an empty cache outside the checkout. Confirm actual remote resolution, then repeat offline and frozen. Repeat from a second platform and verify the correct pin. A bundled NumPy demo alone cannot prove online installation.

## Owner review checklist

| Decision needed | Proposed starting point | Trade-off |
| --- | --- | --- |
| First implementation scope | Approve only the ICA draft and ERA reference example first. | Delays framework breadth while testing the central behavior cheaply. |
| Open specification governance | Publish the normative text, examples, change process and compatibility suite independently. Select spec and example licenses before publication. | Independent adoption requires maintaining public versions and handling errata. |
| Forge input | Start with strictly validated JSON. Keep a format-independent model. | Nested fields and relations fit JSON. The existing minimal TOML reader needs more work for lists. YAML introduces another parser. |
| Runtime and persistence | Decide listener, data store, durability and authorization boundaries before the real service phase. | The in-process example is faster to build but cannot establish network or recovery guarantees. |
| Central | Choose the archive destination, platform locking, trusted publishers and withdrawal policy separately. | A curated registry is easier to review but requires maintainer involvement. |

No product activation, public deployment, package publication, compiler modification, paid service or release tag follows from this document.
