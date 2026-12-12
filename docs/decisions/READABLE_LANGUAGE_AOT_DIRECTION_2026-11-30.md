# Readability-first language and native compiler direction

**Status:** Superseded on 2026-12-11 by [ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md](ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md)
**Date:** 2026-11-30
**Approver:** Product owner (this Codex conversation)

## Decision

ERA's central product direction is a readability-first language and integrated ecosystem. The compiler targets Windows x64 first and emits native code ahead of execution. LLVM is not a required dependency. The C# compiler remains a temporary bootstrap, not ERA's intended implementation language.

ERA should offer readable and concise spellings that compile to the same semantics. The readable spelling avoids colon and semicolon syntax. Variables infer a fixed compile-time type from an initializer; `as` provides an explicit type. Users write `int` without a width suffix. The runtime is expected to choose integer storage based on input magnitude; overflow and promotion rules require specification before implementation.

## Deferred decisions

This direction does not settle exact integer representation, overflow/promotion rules, string/object layout, ABI, constructors, module semantics, or hosting design. The implementation sequence and boundaries are in `project-management/IMPLEMENTATION_PLAN_READABLE_AOT_2026-11-30.md`.