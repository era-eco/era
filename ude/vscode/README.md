# ERA Language & Local UDE for VS Code

Language support for the **ERA** programming language (`v0.3.0`), an [AISDOP](https://aisdop.tech) independent programming language and development ecosystem ([era.aisdop.tech](https://era.aisdop.tech)).

This extension works with a standalone installation of the **ERA Development Kit (EDK)**—no clone of the ERA source repository is required.

## Features

- **Syntax Highlighting & Language Configuration:** TextMate grammar for `.era` files (keywords, primitive and EDK/stdlib types, strings, numbers, comments, operators) plus bracket matching and auto-closing pairs.
- **ERA File Icons:** Optional `ERA File Icons` icon theme for `.era` source files.
- **Live Diagnostics (`era-lsp`):** Real-time lexical, syntax, semantic, and bytecode validation diagnostics powered by the bundled EDK stdio JSON-RPC 2.0 language server.
- **Outline / Document Symbols:** Function and method signatures in the VS Code Outline view and Breadcrumbs.
- **Go to Definition:** Jump to local `type` / `function` declarations and installed EDK module definitions.
- **Completions:** Keyword and built-in/EDK type completion suggestions.
- **Build & Run Commands:**
  - `ERA: Compile Current File (erac)` (`era.compile`) — compiles the active `.era` file with `erac` into the `ERA Toolchain` output channel.
  - `ERA: Run Current File (era)` (`era.run`) — compiles to `.erab` and executes on the ERA Virtual Machine (`era`).
  - `ERA: Open Local Desktop UDE` (`era.openUde`) — launches the Windows WPF Local Desktop UDE (`ude.cmd`) for the current workspace (Windows only).

### Example `.era` Program

```era
function add using int a and int b returns int {
    return a + b;
}

function main {
    int result = add using 20 and 22;
    print "ERA", result;
}
```

## Requirements

Install the **ERA Development Kit (EDK `v0.3.0` or later)** for your operating system:

- Download: [https://github.com/era-eco/era/releases/latest](https://github.com/era-eco/era/releases/latest)
- Standard install directories: `C:\Era\edk` (Windows) or `/opt/era` (Linux/macOS)

The extension locates `era-lsp`, `erac`, `era`, and (on Windows) `ude` automatically in this order:

1. VS Code setting **`era.edkPath`**
2. Environment variable **`ERA_EDK_DIR`** (either the install root such as `C:\Era\edk` or the `edk/` modules subdirectory such as `C:\Era\edk\edk`)
3. System **`PATH`** (for example `C:\Era\edk\bin` or `/opt/era/bin`)

If no EDK installation is found, VS Code displays a notification with direct links to the EDK download page and the `era.edkPath` setting.

## Extension Settings

| Setting | Type | Default | Description |
| --- | --- | --- | --- |
| `era.edkPath` | `string` | `""` | Path to your installed ERA Development Kit (EDK) directory (e.g. `C:\Era\edk` on Windows or `/opt/era` on Linux/macOS). Leave empty to discover from `ERA_EDK_DIR` or `PATH`. |

## Screenshots

> **TODO (before Marketplace publish):** Attach real VS Code screenshots showing:
> 1. `.era` syntax highlighting with live diagnostics squiggles from `era-lsp`.
> 2. Document Outline symbols and Go to Definition into an EDK module.
> 3. `ERA: Run Current File (era)` output in the `ERA Toolchain` panel.

## Links

- Website: [era.aisdop.tech](https://era.aisdop.tech)
- Repository: [github.com/era-eco/era](https://github.com/era-eco/era)
- Issue Tracker: [github.com/era-eco/era/issues](https://github.com/era-eco/era/issues)

## License

Licensed under the [Apache License, Version 2.0](LICENSE).
