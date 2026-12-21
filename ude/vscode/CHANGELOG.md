# Changelog

All notable changes to the **ERA Language & Local UDE** VS Code extension are documented in this file.

## [0.3.0]

### Added
- Standalone EDK toolchain discovery via `era.edkPath` setting, `ERA_EDK_DIR` environment variable, and `PATH`—no ERA source repository required.
- Helpful missing-EDK error notification with direct links to the ERA EDK releases page and VS Code settings.
- Language server (`era-lsp`) integration for live diagnostics, document outline symbols, go-to-definition, and keyword/type completions.
- Marketplace metadata (`repository`, `license`, `keywords`, `homepage`, `bugs`, `galleryBanner`), `README.md`, `LICENSE`, and `.vscodeignore`.
- Commands for compiling (`era.compile`), running (`era.run`), and launching the Windows Local Desktop UDE (`era.openUde`) using the installed EDK launchers.

### Changed
- Removed dependency on the repository-local `ude/era-lsp.ps1`, `compiler/m1/erac.ps1`, `compiler/m1/era.ps1`, and `ude/ude.ps1` scripts in favor of the packaged EDK launchers (`era-lsp`, `erac`, `era`, `ude`).
