# Local ERA UDE (IDE) Architecture & Simultaneous Development Boundary

**Status:** Accepted decision (approved via `ude_ide_plan.md`)
**Date:** 2026-12-12
**Approver:** Product owner

## Context

The product owner requested a **local-only ERA IDE (UDE)** developed in parallel with Milestone 2+ compiler/VM milestones, keeping the `era.aisdop.tech` website stream separate from the local developer IDE.

## Decision

1. **Local-Only IDE Scope (No Web UDE):**
   - `ude/` implements a **Hybrid Local UDE** consisting of:
     - `ude/core/` — In-process C# 5 adapter and `.erab` disassembler over the public `compiler/m1/`, `bytecode/`, `loader/`, and `vm/` APIs.
     - `ude/desktop/` (`ude.cmd` / `ude/ude.ps1`) — Standalone local Windows WPF desktop IDE launched via PowerShell `Add-Type -Sta`.
     - `ude/lsp/` + `ude/vscode/` (`ude/era-lsp.ps1`) — Dependency-free stdio JSON-RPC 2.0 Language Server and thin VS Code extension.
   - `era.aisdop.tech` (Vercel frontend) and `infrastructure/` remain separate product website / hosting tracks and are not required for the local IDE.
2. **Compiler & VM Host Clarity:**
   - `erac` compiles `.era` source code directly into binary `.erab` bytecode, and `era` executes `.erab` inside the ERA Virtual Machine (`VirtualMachine.cs`). C# 5 (`.NET Framework 4.0.30319`) is strictly the host implementation language, not a compilation target for `.era` code.
3. **Simultaneous Development Isolation Rule:**
   - All IDE code resides strictly inside `ude/` (and root launcher `ude.cmd`).
   - Core toolchain tracks (Milestone 2–4 and EDK) evolve `compiler/`, `bytecode/`, `loader/`, `vm/`, `gc/`, `stdlib/`, and `tests/` independently while keeping public compiler/VM classes usable by `ude/core/`.

## Consequences

- IDE Phase 1 runs immediately against Milestone 1 without touching `compiler/m1/` or `vm/`.
- Milestone 2 can proceed independently in `/teamwork` or directly without merge conflicts in `ude/`.
- Future enhancements (step debugging, `GcHeap` inspection, `SourceSpan.Length`) integrate cleanly via additive interfaces.
