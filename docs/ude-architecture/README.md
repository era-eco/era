# ERA UDE (Unified Development Environment)

**Status:** Phase 1 Local UDE implemented alongside Milestone 1 compiler/VM ([UDE_LOCAL_ARCHITECTURE_2026-12-12.md](../decisions/UDE_LOCAL_ARCHITECTURE_2026-12-12.md)).

## Architecture & Simultaneous Development Boundary

The ERA UDE is **local-only** and separated strictly from the compiler/VM codebase (`compiler/`, `bytecode/`, `loader/`, `vm/`, `gc/`, `stdlib/`) so core language milestones and IDE tooling evolve concurrently without file conflicts.

- **`ude/core/` (`EraWorkspaceService`, `ErabDisassembler`):** Read-only in-process adapter over `Era.M1.Compiler.*`, `Era.M1.Bytecode.*`, `Era.M1.Loader.*`, and `Era.M1.Vm.*` providing live diagnostics, function outline symbols, `.erab` compilation, EVM execution with captured stdout, and register bytecode disassembly.
- **`ude/desktop/` (`ude.cmd` → `ude/ude.ps1`):** Local Windows WPF desktop IDE window (`EraIdeWindow`) with workspace file explorer, line-numbered editor, function outline, live diagnostics list, stdout console, and `.erab` bytecode inspector. Launched via PowerShell `Add-Type -Sta` so local runs avoid unsigned `.exe` Application Control blocks.
- **`ude/lsp/` & `ude/vscode/` (`ude/era-lsp.ps1`):** Dependency-free stdio JSON-RPC 2.0 language server (`LspServer`, `JsonCodec`) plus a zero-dependency VS Code extension providing `.era` TextMate syntax highlighting, live diagnostics, document symbols, and `erac`/`era` commands.
- **`ude/tests/`:** Automated unit and protocol tests (`run_ude_tests.ps1`).

## Planned Future Phases (Deferred Until Matching Core Milestones)

- **IDE Phase 2 (alongside Milestone 2–3):** Multi-file `use` import navigation, `SourceSpan` range underlines, and live VM register/heap inspection hooks.
- **IDE Phase 3 (alongside Milestone 4 / EDK):** Step-by-step EVM debugger, GC snapshot viewer, and integrated test/EDK browser.
