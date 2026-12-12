# ERA Roadmap — AOT Ecosystem Revision

## Direction
Native AOT compilation, ERA-owned runtime support and libraries, target-specific executables, and an expanding ecosystem. No required LLVM dependency and no Python bridge. This is a planning direction; architecture details remain open.

## Stage 1: validate the problem and define the technical slice
- Identify first user, buyer, workflow, and success measure.
- Define language semantics needed for one algorithmic or domain-specific demonstration.
- Select one OS/CPU target and verify its compiler/linker toolchain.
- Decide runtime and memory-model requirements for that slice.

## Stage 2: prove AOT end to end
- Implement the approved compiler frontend and target backend.
- Produce a native executable for the selected target.
- Include only the necessary ERA runtime and library support.
- Demonstrate correct output and measure build time, startup, runtime, memory, and binary size.

## Stage 3: build core libraries and packaging
- Prioritize math, text, collections, I/O, and networking based on the selected users.
- Define `use`/module resolution and package versioning.
- Provide compiler installation, build workflow, docs, examples, and diagnostics.

## Stage 4: expand specialized capabilities
- Validate chart/visualization and AI needs with actual workflows.
- Implement ERA APIs and portable behavior; document any target-specific native or service dependencies.
- Add supported platforms with separate AOT backends and runtime/library validation.

## Business gates
- Demonstrated user problem before broad feature expansion.
- Repeat use or a design partner before pricing investment.
- Paid pilot or willingness-to-pay evidence before treating any revenue model as selected.

## Release
January 1, 2027 remains a public beta planning target. Set the beta scope according to verified functionality, platform support, docs, and support capacity.
