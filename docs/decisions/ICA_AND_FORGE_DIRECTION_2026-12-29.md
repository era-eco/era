# AISDOP ICA and ERA Forge direction

**Date** 2026-12-29 · **Decision owner** Product owner · **Status** Accepted direction only

The owner confirmed in chat that AISDOP will steward the Intent Contract API (ICA) as an open specification. Independent implementations must be possible without ERA Forge. The specification must explain observable behavior without referring implementers to Forge internals.

ERA Forge is an independent AISDOP product for backend generation. ERA takes priority as the first target and the first ICA reference implementation. Java and Python developers are intended future users. ERA-first determines development order and gives no language exclusive access to the protocol.

This gives ERA a concrete use case while letting independent implementations test whether the specification is complete. The trade-off is maintaining conformance examples separately from the generator.

**Pending approval.** The [framework plan](../../Framework/cosmos_central_and_era_forge_plan.md), protocol details, schema format, target frameworks, licensing, distribution and operational policies are proposals. This record does not approve implementation, infrastructure, publication, version changes or changes to [ERA 1.0](RELEASE_1_0_PLAN_2026-12-27.md).
