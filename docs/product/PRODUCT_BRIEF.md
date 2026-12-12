# ERA Product Brief — Business Validation Draft

**Status:** Concept for discussion; company/user evidence and commercial model are not yet validated.

## Product concept

ERA is an AISDOP product envisioned as an independent programming-language and developer ecosystem. The concept connects a language and compiler toolchain, runtime and libraries, a Unified Development Environment (UDE), and a developer platform. The compiler toolchain must not require LLVM.

## Why discuss it as a business

The opportunity is not only a language implementation. If ERA solves a specific development problem, it could offer a coherent path from writing code to building, learning, and distributing software. That value proposition is a hypothesis; the company meeting should identify whether a concrete user problem exists and what evidence would make the concept useful to them.

## Showcase prototype

`website/prototype/index.html` is a static product-concept mockup. It illustrates an editor/build workflow and ecosystem navigation. It is not a functional compiler, editor, cloud service, or production website. All screen content is illustrative.

## Business-model hypothesis to test

**Working hypothesis:** keep the entry experience accessible to individual developers, then explore paid team or organizational value where there is clear demand—for example collaboration, managed workflows, support, training, or enterprise deployment. These are options for discovery, not announced features or a final pricing model.

Questions to validate:
- Which user and workflow has a costly or frequent problem?
- Would ERA's language/toolchain itself be valuable, or is the larger developer workflow the stronger proposition?
- Who would adopt, sponsor, and pay? What existing tool or budget would it replace?
- What must be open, self-hosted, or controlled by the customer?
- Is there interest in a pilot, design partnership, or technical evaluation? What commitment and success measure would be realistic?

## Confirmed direction

- AISDOP product; product domain `era.aisdop.tech`.
- Public beta target January 1, 2027, currently a planning target.
- Frontend direction: Vercel, separate from existing `gokulprasath.aisdop.tech` project.
- Backend direction: separately hosted and Dockerized; local development and HTTPS support are planning requirements.
- Independent compiler toolchain; LLVM is not a required dependency.
- Daily development and weekly LinkedIn engineering updates.

## Open decisions

Target user, validated problem, business model, pricing, beta scope, supported platforms, UDE responsibilities, compiler architecture and initial language scope, backend host, and success criteria all remain open. No company interest, agreement, or partnership is implied by preparing this discussion.
