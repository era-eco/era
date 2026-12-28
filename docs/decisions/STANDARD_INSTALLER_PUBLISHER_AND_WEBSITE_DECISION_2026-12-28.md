# Decision: Standard Single-File Installers, AISDOP Publisher Metadata & Live Cloudflare Website

**Status:** Accepted (product owner in chat, 2026-12-28).
**Date:** 2026-12-28
**Decision owner:** Product owner
**Related:** [DECISIONS.md](DECISIONS.md), [RELEASE_1_0_PLAN_2026-12-27.md](RELEASE_1_0_PLAN_2026-12-27.md)

## Decisions Locked

### 1. Live Website Hosting & Zero-404 Link Standard (`https://era.aimat-aisdop.workers.dev/`)
- **Live host:** `website/` is served live on **Cloudflare Workers** at `https://era.aimat-aisdop.workers.dev/` (including static `https://era.aimat-aisdop.workers.dev/nebulae/catalog.json`), keeping the separate Vercel project `gokulprasath.aisdop.tech` untouched. `era.aisdop.tech` remains the target custom domain to attach when public launch DNS is cut over.
- **Oracle-standard download & docs experience:**
  - Upgrade `website/download.html` to an Oracle Java-style Desktop Download Center featuring OS auto-detection, single-file native installers (`.exe` for Windows, `.pkg` for macOS Apple Silicon, `.deb` for Debian/Ubuntu Linux) alongside portable archives (`.zip` / `.tar.gz`), direct VS Code `.vsix` download (`downloads/era-language-ude-0.3.0.vsix`), automatic `PATH` & clean uninstall documentation, and post-install VS Code terminal refresh / SmartScreen guidance.
  - Add a self-contained online documentation hub (`website/docs.html`) so documentation links work directly on the live website.
- **No private-repository `404` links:** While `era-eco/era` remains private during the 20-user trial, **never** link public website pages to `https://github.com/era-eco/era` or `.../releases/latest` (which return HTTP 404 to unauthenticated visitors). All public GitHub links on `website/` must point to the public organization profile **`https://github.com/era-eco`**, and `website/site.js` exposes a single `ERA_RELEASE_BASE_URL` setting ready to switch on direct public release asset URLs when public binary hosting goes live.

### 2. Standard Publisher & Product Metadata (`AISDOP` / `ERA Development Kit (EDK)`)
Follow the standard enterprise publisher/product hierarchy (analogous to *Publisher: Oracle Corporation* / *Product: Java Platform SE*):
- **Publisher / Company:** `AISDOP` (`https://aisdop.tech`)
- **Product Name:** `ERA Development Kit (EDK)`
- **Copyright:** `Copyright (c) 2026 AISDOP`
- **Icon:** `assets/icons/era-file.ico`
- Embed this metadata consistently across:
  1. All compiled `.NET` executables (`Era.Vm.exe`, `Era.Compiler.exe`, `Era.Lsp.exe`) via `Directory.Build.props`.
  2. Windows single-file installer (`era-<version>-windows-x64-setup.exe`, Inno Setup 6) and Windows **Settings → Apps → Installed Apps** entry.
  3. macOS installer package (`era-<version>-macos-arm64.pkg`, identifier `tech.aisdop.era.edk`).
  4. Linux Debian package (`era-<version>-linux-amd64.deb`, package `era-edk`, maintainer `AISDOP <aimat.aisdop@gmail.com>`).

### 3. Single-File Setup & Automatic Uninstall Behavior
- **Windows (`era-<version>-windows-x64-setup.exe`):**
  - Single-file LZMA2-compressed GUI setup wizard (per-user `%LOCALAPPDATA%\Programs\Era` by default, zero Administrator prompt required, optional all-users override).
  - Automatically configures User `PATH` (`{app}\bin`) and `ERA_EDK_DIR` (`{app}\edk`), broadcasts `WM_SETTINGCHANGE` (`ChangesEnvironment=yes`), registers `.era` file icon, creates Start Menu and optional Desktop **ERA UDE** shortcuts, and optionally auto-installs the bundled VS Code extension (`era-language-ude-<version>.vsix`) if VS Code is detected.
  - Registers in **Windows Settings → Installed Apps**; clicking **Uninstall** automatically removes `{app}\bin` from `PATH`, clears `ERA_EDK_DIR`, removes shortcuts, and deletes all installed files.
  - Keep `era-<version>-win-x64.zip` (`setup.cmd` / `uninstall.cmd`) available alongside the `.exe` as the portable & Windows 11 Smart App Control fallback until RSA code signing is active.
- **macOS (`era-<version>-macos-arm64.pkg`) & Linux (`era-<version>-linux-amd64.deb`):**
  - Single-file native OS packages that place `era`, `erac`, and `era-lsp` on system `PATH` immediately (`/etc/paths.d/era` on macOS, `/usr/bin/*` symlinks on Debian/Ubuntu) and remove `PATH` entries automatically on uninstall (`/usr/local/era/uninstall.sh` on macOS, `apt remove era-edk` on Linux), alongside the zero-`sudo` portable `.tar.gz` (`./setup.sh` / `~/.era/uninstall.sh`).

---

## Verified Publisher Roadmap (How AISDOP Eliminates "Unknown Publisher")

Embedding `Company = AISDOP` in `.exe` version info sets the metadata shown in File Explorer and Windows Installed Apps, **but** Windows SmartScreen and UAC only replace `"Unknown publisher"` with `"Verified publisher: AISDOP"` when binaries and `*-setup.exe` are cryptographically signed with a trusted **RSA Authenticode Code-Signing Certificate** (note: Microsoft's Trusted Root Program requires **RSA**, not ECC/ECDSA, for Windows Smart App Control).

### Track A — \$0 Open-Source Signing (Already Planned for Public Launch)
1. Flip `era-eco/era` from private to **public** (Apache 2.0 license already qualifies).
2. Apply to **SignPath Foundation** (`https://about.signpath.io/product/open-source`) for free open-source RSA Authenticode signing integrated directly with GitHub Actions `release.yml`.
3. *Note:* Foundation-issued open-source certificates display the open-source foundation / project identity according to SignPath's certificate profile rather than a commercial corporate entity.

### Track B — Commercial `"Verified publisher: AISDOP"` Certificate (When Ready for Corporate Identity)
To have Windows UAC and SmartScreen literally display **`Verified publisher: AISDOP`**:
1. **Legal Entity Registration:** Register **AISDOP** as a recognized legal business entity (e.g., LLP / Pvt Ltd / Sole Proprietorship with government registration documents matching the exact name `AISDOP` and domain `aisdop.tech`).
2. **D-U-N-S Number (Free):** Request a free Dun & Bradstreet D-U-N-S number matching the registered business name and address (used by Certificate Authorities for Organization Validation).
3. **Choose an RSA Code-Signing Authority:**
   - **Option B1 — Microsoft Azure Trusted Signing** (~USD \$9.99/month where geographically eligible): Cloud HSM-backed RSA signing with immediate SmartScreen reputation and GitHub Actions integration; verify country availability in Azure Portal before relying on it.
   - **Option B2 — Commercial OV or EV Code-Signing Certificate** (DigiCert, Sectigo, GlobalSign; ~USD \$250–\$500/year, stored on a FIPS 140-2 Level 2 hardware token or cloud HSM such as Azure Key Vault / DigiCert KeyLocker for GitHub Actions). EV certificates build SmartScreen reputation fastest.
4. **Sign Both Inner Executables & Outer Installer in `release.yml`:**
   - Step 1: `signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256` on `Era.Vm.exe`, `Era.Compiler.exe`, `Era.Lsp.exe`, and any native `.dll`.
   - Step 2: Build `era-<version>-windows-x64-setup.exe` with Inno Setup (`SignTool=...`) and sign the outer `*-setup.exe` + `unins000.exe` with the same timestamped RSA certificate.

### Track C — macOS Gatekeeper Notarization (Optional Paid Track)
1. Enroll **AISDOP** in the **Apple Developer Program** (USD \$99/year).
2. Issue **Developer ID Application** (for `era-c` and `.dylib` binaries) and **Developer ID Installer** (for `era-<version>-macos-arm64.pkg`).
3. Run `codesign --options runtime`, `productsign`, and `xcrun notarytool submit --wait` + `xcrun stapler staple` inside the `package-macos` job of `.github/workflows/release.yml` so macOS `.pkg` installers open with zero Gatekeeper quarantine prompts.
