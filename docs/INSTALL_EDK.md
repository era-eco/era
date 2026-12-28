# Installing ERA Development Kit (EDK `v0.3.0`)

Welcome to **ERA**, an [AISDOP](https://aisdop.tech) independent programming language and development ecosystem ([era.aisdop.tech](https://era.aisdop.tech)).

This guide walks you through installing the **ERA Development Kit (EDK `v0.3.0`)** the same way you install a Java JDK: download the self-contained archive for your OS, verify its SHA-256 checksum, extract it into a standard location (`C:\Era\edk` on Windows or `/opt/era` on Linux/macOS), set `ERA_EDK_DIR`, and add `bin` to your `PATH`.

> **No external SDK required:** Official release archives are self-contained and bundle the **`erac` compiler**, **`era` Virtual Machine (EVM, `.erab v1.3`)**, **5 Core EDK modules** (`era.base`, `era.logging`, `era.data`, `era.security`, `era.compiler`), the pure-ERA **`stdlib/`**, **UDE** (`ude.cmd` on Windows, plus LSP & VS Code / JetBrains bundles), runnable examples, and offline documentation.

---

## 1. Download ERA `v0.3.0`

Download the archive for your platform from the official GitHub Releases page:

- **Repository:** [https://github.com/era-eco/era](https://github.com/era-eco/era)
- **Latest Releases:** [https://github.com/era-eco/era/releases/latest](https://github.com/era-eco/era/releases/latest)

| Platform | Architecture | Release Archive | Standard Install Path |
|---|---|---|---|
| **Windows** | `win-x64` | `era-0.3.0-win-x64.zip` | `C:\Era\edk` |
| **Linux** | `linux-x64` | `era-0.3.0-linux-x64.tar.gz` | `/opt/era` |
| **macOS** | `osx-arm64` (Apple Silicon) | `era-0.3.0-osx-arm64.tar.gz` | `/opt/era` |
| **Checksums** | All | `checksums-sha256.txt` | Verify before extracting |

### Verify the SHA-256 Checksum

Download `checksums-sha256.txt` alongside your archive and compare the SHA-256 hash:

**Windows (PowerShell):**
```powershell
Get-FileHash -Algorithm SHA256 .\era-0.3.0-win-x64.zip
Get-Content .\checksums-sha256.txt
```

**Linux:**
```bash
sha256sum -c checksums-sha256.txt --ignore-missing
```

**macOS:**
```bash
shasum -a 256 era-0.3.0-osx-arm64.tar.gz
cat checksums-sha256.txt
```

Confirm the printed 64-character hex digest matches the entry in `checksums-sha256.txt`.

---

## 1B. Fastest Option: One-Step Automatic Setup (Recommended)

Every official release archive includes a zero-admin setup script (`setup.cmd` on Windows, `setup.sh` on Linux and macOS) that extracts/copies ERA into your user account, unblocks files / clears macOS Gatekeeper quarantine, configures `ERA_EDK_DIR` and `PATH`, creates an **ERA UDE** Desktop shortcut on Windows, and verifies `era --version` and `era sdk` automatically.

### Windows (No Administrator Prompt Needed)
1. Extract `era-0.3.0-win-x64.zip` anywhere (for example `Downloads\era-0.3.0-win-x64`).
2. Double-click **`setup.cmd`** inside the extracted folder (or run `.\setup.cmd` in PowerShell / Command Prompt).
   - Installs to `%LOCALAPPDATA%\Programs\Era` by default (pass `.\setup.cmd --dir C:\Era\edk` for a custom folder).
   - Creates an **ERA UDE** shortcut on your Desktop and adds `bin` to your User `PATH`.
   - Open a **new** terminal window and run `era --version` or `ude`.
   - To remove ERA cleanly later, run `uninstall.cmd` inside the installed directory.

### macOS & Linux (No `sudo` Needed)
```bash
tar -xzf era-0.3.0-*.tar.gz
cd era-0.3.0-*
./setup.sh
```
- Installs to `~/.era` by default (pass `./setup.sh --prefix /opt/era` for a custom path), clears macOS Gatekeeper quarantine automatically, and updates `~/.zshrc` / `~/.bashrc`.
- Activate in your current shell with `source ~/.zshrc` (macOS) or `source ~/.bashrc` (Linux), then run `era --version`.
- To remove ERA cleanly later, run `~/.era/uninstall.sh`.

---

## 2. Manual Installation: Extract to a Standard Directory

Think of the install root (`C:\Era\edk` or `/opt/era`) like `JAVA_HOME`: keep all EDK files inside one clean folder so upgrading versions later is effortless.

### Windows (`C:\Era\edk`)

Using PowerShell (extracts the archive and moves its contents directly into `C:\Era\edk` so `bin\`, `edk\`, and `examples\` live at `C:\Era\edk\`):

```powershell
$stage = Join-Path $env:TEMP "era-unpack"
Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive -Path .\era-0.3.0-win-x64.zip -DestinationPath $stage -Force

New-Item -ItemType Directory -Path "C:\Era" -Force | Out-Null
if (Test-Path "C:\Era\edk") { Remove-Item -LiteralPath "C:\Era\edk" -Recurse -Force }
Move-Item -Path (Join-Path $stage "era-0.3.0-win-x64") -Destination "C:\Era\edk"
Remove-Item -LiteralPath $stage -Recurse -Force
```

> **Tip:** If extracting manually with File Explorer, avoid double-nesting `C:\Era\edk\era-0.3.0-win-x64\bin`. Ensure `C:\Era\edk\bin` and `C:\Era\edk\edk` sit directly inside `C:\Era\edk`.

### Linux & macOS (`/opt/era`)

```bash
sudo mkdir -p /opt/era
# Linux:
sudo tar -xzf era-0.3.0-linux-x64.tar.gz -C /opt/era --strip-components=1
# macOS (Apple Silicon):
# sudo tar -xzf era-0.3.0-osx-arm64.tar.gz -C /opt/era --strip-components=1
```

> **macOS Gatekeeper note:** If macOS blocks a freshly downloaded binary from running outside the App Store, inspect and clear quarantine on `/opt/era` only after verifying `checksums-sha256.txt`:
> ```bash
> sudo xattr -dr com.apple.quarantine /opt/era
> ```

### Installed Directory Layout

```text
C:\Era\edk\   (or /opt/era/)
├── bin\                  # era / erac / ude launchers + runtime binaries
├── edk\                  # Core EDK v0.3.0 modules (edk-release.json + modules/)
├── stdlib\               # Pure-ERA standard library (System, Math, Io, Collections, Stream, Time)
├── examples\             # Runnable examples including edk_showcase.era
├── docs\                 # Offline guides (INSTALL_EDK.md, BEGINNERS_GUIDE.md, STDLIB_REFERENCE.md, ...)
├── ude\                  # Windows WPF UDE, stdio LSP server, and VS Code extension
├── tools\jetbrains-era-bundle\  # JetBrains TextMate bundle
├── assets\icons\         # ERA .era file and brand icons
├── era.cmd / era         # Root runtime CLI launcher
├── erac.cmd / erac       # Root compiler CLI launcher
└── ude.cmd               # Windows WPF UDE desktop launcher
```

---

## 3. Configure `ERA_EDK_DIR` and `PATH`

Adding the `bin` directory to `PATH` lets you run `era`, `erac`, and (on Windows) `ude` from any working directory. Setting `ERA_EDK_DIR` pins the EDK module registry (`modules/` and `edk-release.json`) explicitly, just like `JAVA_HOME`.

### Windows — PowerShell (Current User, Persistent)

Run these commands once in PowerShell, then **open a new terminal window** for the updated environment variables to take effect:

```powershell
# 1. Point ERA_EDK_DIR to the edk/ module directory inside C:\Era\edk
[Environment]::SetEnvironmentVariable("ERA_EDK_DIR", "C:\Era\edk\edk", "User")

# 2. Add C:\Era\edk\bin to your User PATH (without duplicating if already present)
$userPath = [Environment]::GetEnvironmentVariable("PATH", "User")
$binDir = "C:\Era\edk\bin"
if (($userPath -split ';') -notcontains $binDir) {
    $newPath = if ([string]::IsNullOrWhiteSpace($userPath)) { $binDir } else { "$userPath;$binDir" }
    [Environment]::SetEnvironmentVariable("PATH", $newPath, "User")
}
```

To try it immediately in your **current** PowerShell session without reopening the window:
```powershell
$env:ERA_EDK_DIR = "C:\Era\edk\edk"
$env:PATH = "C:\Era\edk\bin;$env:PATH"
```

### Windows — System Environment Variables GUI

1. Press `Win + S`, type **Environment Variables**, and select **Edit environment variables for your account** (or **Edit the system environment variables** → **Environment Variables...**).
2. Under **User variables**, click **New...**:
   - **Variable name:** `ERA_EDK_DIR`
   - **Variable value:** `C:\Era\edk\edk`
3. Under **User variables**, select **Path** → **Edit...** → **New**, and add:
   - `C:\Era\edk\bin`
4. Click **OK** on all dialogs, then open a new Command Prompt or PowerShell window.

### Linux & macOS (`bash` / `zsh`)

Add these lines to your shell profile (`~/.bashrc`, `~/.zshrc`, or `~/.profile`):

```bash
export ERA_EDK_DIR="/opt/era/edk"
export PATH="/opt/era/bin:$PATH"
```

Reload your shell configuration:
```bash
# bash:
source ~/.bashrc
# zsh:
source ~/.zshrc
```

> **Note:** Both the `bin/` folder (`C:\Era\edk\bin` or `/opt/era/bin`) and the bundle root (`C:\Era\edk` or `/opt/era`) work on `PATH`. If `ERA_EDK_DIR` is not explicitly set, the bundled `era` and `erac` launchers default it to `<install-root>/edk` automatically.

### Optional: Cosmos Package Cache (`ERA_COSMOS_HOME`, `preview-0.2`)

On the `preview-0.2` development branch (unreleased after `v0.3.0`), ERA manages optional packages (**Nebulae**) and their modules (**Stars**) inside a project or machine **Cosmos** (environment):

- Load a Nebula (package): `era load <name>` (for example `era load numpy`). `era load` finds the bundled Nebulae in the repository's `nebulae/` folder when you run it from a folder inside the repository or set `ERA_ROOT` to the repository folder; otherwise give the folder with `--from`, for example `era load echo --from nebulae/space.echo`. The EDK zip does not include `nebulae/` yet.
- Remove a Nebula: `era unload <name>`
- Manage your Cosmos: `era cosmos list`, `era cosmos doctor`, `era cosmos sync --frozen`, `era cosmos migrate`

By default, shared Nebulae are cached under `%LOCALAPPDATA%\Era\nebulae` on Windows and `~/.era/nebulae` on Linux and macOS. Set `ERA_COSMOS_HOME` to use a different cache directory. For one release, `ERA_SPACE_HOME` and the earlier `era space ...` / `to Space` commands continue to work and print a one-line migration note.

---

## 4. Verify Your Installation

Change to a **different working directory** (such as your home or temp directory) and run every verification command:

### Windows (PowerShell or Command Prompt)

```powershell
cd $env:TEMP
era --version
erac --version
era sdk
era run C:\Era\edk\examples\edk_showcase.era
```

### Linux & macOS

```bash
cd ~
era --version
erac --version
era sdk
era run /opt/era/examples/edk_showcase.era
```

### Expected Output

- `era --version` prints:
  ```text
  era 0.3.0
  ```
- `erac --version` prints:
  ```text
  erac 0.3.0
  ```
- `era sdk` prints the EDK version, `.erab v1.3` bytecode ABI, `EDK Location`, and all 5 installed modules (`era.base`, `era.compiler`, `era.data`, `era.logging`, `era.security`).
- `era run .../examples/edk_showcase.era` logs an info message via `era.logging`, parses JSON with `era.data`, computes a SHA-256 digest with `era.security`, and inspects an in-memory source object with `era.compiler`.

---

## 5. Launch UDE & Editor Tooling

### Windows WPF UDE (`ude.cmd` / `ude`)

With `C:\Era\edk\bin` on `PATH`, launch the **ERA Unified Development Environment (UDE v0.3.0)** from any project directory:

```powershell
ude
```

Or run directly from the install root:

```powershell
C:\Era\edk\ude.cmd C:\path\to\your\workspace
```

**Finding your way around the UDE:**
- **Top bar:** the menus (File, Edit, View, Run, Help), the open folder (click it to open another), one search box for files, templates and commands (`Ctrl+P`), and the **Check** (`F7`), **Build** (`Ctrl+B`) and **Run** (`F5`) buttons. The sun/moon button switches between the dark and light themes.
- **Left rail:** **Files** (your own code; the read-only `edk/`, `stdlib/` and `nebulae/` folders are not listed), **Outline** (functions in the open file), **EDK** (the read-only EDK library), and **Starters** (templates such as *Blank ERA Module* and *EDK v0.3.0 Enterprise Showcase*). Click the active one again to hide the sidebar.
- **Bottom panel:** **Output**, **Problems**, **Bytecode** (`.erab` disassembly) and **EDK modules**. It opens when you run, build, or when problems first appear, and hides with ``Ctrl+` `` or the rail's **Output** button.
- **Status bar:** the dot on the left shows the state of the open file (*No problems*, *2 problems*, *Read-only*, *Run succeeded*); click it to open Problems. The right side shows the cursor position and the syntax colors in use.
- **Keyboard shortcuts:** press `F1` (or **Help → Keyboard Shortcuts**) for the full list. Syntax colors (*ERA Ember*, *Monokai Shrimp*, *Nord Frost*, *ERA Paper*) are under **View → Syntax Colors**.

### VS Code & JetBrains Bundles

- **VS Code Extension (`ude/vscode/`):** Includes ERA syntax highlighting, `.era` file icons (`assets/icons/`), and language configuration backed by the bundled stdio JSON-RPC 2.0 Language Server (`bin/era-lsp.ps1`).
- **JetBrains Bundle (`tools/jetbrains-era-bundle/`):** TextMate syntax and language configuration bundle for JetBrains IDEs.

---

## 6. Next Steps & Troubleshooting

- **Learn ERA syntax & types:** Read [Beginner's Guide](BEGINNERS_GUIDE.md) (`docs/BEGINNERS_GUIDE.md`)
- **Explore standard library APIs:** Read [Standard Library Reference](STDLIB_REFERENCE.md) (`docs/STDLIB_REFERENCE.md`)
- **Deep dive into compiler & EVM:** Read [Architecture Inch-by-Inch](ARCHITECTURE_INCH_BY_INCH.md) (`docs/ARCHITECTURE_INCH_BY_INCH.md`)
- **Product & ecosystem home:** [era.aisdop.tech](https://era.aisdop.tech) · [aisdop.tech](https://aisdop.tech) · [github.com/era-eco/era](https://github.com/era-eco/era)

**Common Troubleshooting:**
- **`'era' is not recognized` / `command not found`:** Confirm `C:\Era\edk\bin` (Windows) or `/opt/era/bin` (Linux/macOS) is in `PATH`, and open a new terminal session.
- **Windows Application Control (WDAC) blocks `.dll`/`.exe` execution:** The bundled `era.cmd` and `erac.cmd` wrappers automatically detect WDAC blocks and fall back to PowerShell `Add-Type` execution (`bin\era.ps1` / `bin\erac.ps1`) with no extra flags required.
- **`EDK Location: <not found>` in `era sdk`:** Verify `ERA_EDK_DIR` points to the `edk` folder containing `modules\` (for example, `C:\Era\edk\edk` or `/opt/era/edk`).
