# Cosmos Central Publish Guide

This guide explains how the product owner creates the public **`era-eco/cosmos-central`** GitHub repository for **binary and Nebula `.zip` releases only** (keeping `era-eco/era` private) and publishes every packed Nebula release produced by `scripts/pack-nebula.ps1`.

> **Status:** Preparation only. Neither the repository nor any release has been created or published yet. Run these commands manually only after approving the package set and version tags.

---

## Why a separate repository?

- **`era-eco/era`** stays **private** (compiler, runtime, internal planning, and source history).
- **`era-eco/cosmos-central`** is **public** and hosts **only** versioned release artifacts (`.zip` archives, `SHA256SUMS.txt`, and `catalog.v2.json`) — never private compiler source code.
- GitHub Releases on `era-eco/cosmos-central` serve immutable URLs matching:
  ```text
  https://github.com/era-eco/cosmos-central/releases/download/<id>-v<version>/<id>-<version>.zip
  ```

---

## Prerequisites

- GitHub CLI authenticated as an org owner for `era-eco`:
  ```powershell
  & "C:\Program Files\GitHub CLI\gh.exe" auth status
  ```
- PowerShell 5.1+ (Windows) or PowerShell 7+.

---

## 1. Create the public `era-eco/cosmos-central` repository

Run once when ready to go live:

```powershell
$gh = "C:\Program Files\GitHub CLI\gh.exe"
& $gh repo create era-eco/cosmos-central `
  --public `
  --description "Public binary and Nebula release artifacts for ERA Cosmos Central (no private compiler source)." `
  --license Apache-2.0
```

Keep the repo contents minimal (just a short `README.md`, `LICENSE`, and optional `catalog.v2.json` / `SHA256SUMS.txt` snapshot). Do **not** mirror `era-eco/era`.

---

## 2. Pack all Nebulae deterministically

The local package manifests supply aliases, Stars and experimental flags. After editing a manifest run `node scripts/sync-nebula-catalog.js`, review the generated CLI and website files, and run `node scripts/sync-nebula-catalog.js --check`. A local preview needs only `.\scripts\pack-nebula.ps1 -OutDir .\dist\cosmos-central-preview`. With no registry configured, artifact URLs remain empty.

For an approved publication set `ERA_COSMOS_REGISTRY_URL` in the packer and the test client's environment to the **same** release base. The loader retains its older default when the variable is unset. The following proposed URL applies only if the owner selects this destination. Check that the versioned ZIP exists before advertising it.

```powershell
$env:ERA_COSMOS_REGISTRY_URL = 'https://github.com/era-eco/cosmos-central/releases/download'
```

From `e:\Era`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\pack-nebula.ps1 `
  -OutDir .\dist\cosmos-central `
  -PublishedAt (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
```

To pack with native libraries included (only when shipping a verified platform build containing `native/`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\pack-nebula.ps1 `
  -OutDir .\dist\cosmos-central `
  -IncludeNative `
  -PublishedAt (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
```

Verify the generated outputs before uploading anything:

```powershell
Get-Content .\dist\cosmos-central\SHA256SUMS.txt
$cat = Get-Content .\dist\cosmos-central\catalog.v2.json -Raw | ConvertFrom-Json
$cat.nebulae | Select-Object id, version, releaseTag, @{N='bytes';E={$_.artifacts[0].sizeBytes}}, @{N='sha256';E={$_.artifacts[0].sha256.Substring(0,12)}}
```

Every `.zip` lives at:
```text
dist\cosmos-central\releases\<id>-v<version>\<id>-<version>.zip
```

---

## 3. Publish each Nebula release via `gh release create`

Releases are **immutable**: never overwrite or re-upload bytes for an already published `<id>-v<version>` tag. Bump the version in `nebula.json` instead.

```powershell
$gh = "C:\Program Files\GitHub CLI\gh.exe"
$outDir = "e:\Era\dist\cosmos-central"
$cat = Get-Content (Join-Path $outDir "catalog.v2.json") -Raw | ConvertFrom-Json

foreach ($neb in $cat.nebulae) {
    $tag = $neb.releaseTag
    $zip = Join-Path $outDir ("releases\{0}\{1}" -f $tag, $neb.artifacts[0].filename)
    $sha = $neb.artifacts[0].sha256
    $notes = @"
ERA Nebula ``$($neb.id)`` v$($neb.version)

- ABI: ``$($neb.abiVersion)``
- Adapter: ``$($neb.defaultAdapter)``
- License: ``$($neb.license)``
- SHA-256: ``$sha``
- Archive size: $($neb.artifacts[0].sizeBytes) bytes
"@

    Write-Host "Publishing $tag ..."
    & $gh release create $tag $zip `
      --repo era-eco/cosmos-central `
      --title "$($neb.id) v$($neb.version)" `
      --notes $notes
}
```

Optional index release (publishes the aggregate `catalog.v2.json` and `SHA256SUMS.txt` alongside a dated tag):

```powershell
$indexTag = "catalog-" + (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd")
& $gh release create $indexTag `
  "$outDir\catalog.v2.json" `
  "$outDir\SHA256SUMS.txt" `
  --repo era-eco/cosmos-central `
  --title "Cosmos Central Catalog ($indexTag)" `
  --notes "Aggregated v2 catalog index and SHA-256 checksums."
```

---

## 4. Verify live downloads and checksums

After publishing, download one archive into a temp folder and confirm its SHA-256 matches `SHA256SUMS.txt`:

```powershell
$tmp = Join-Path $env:TEMP "cosmos-verify"
New-Item -ItemType Directory -Path $tmp -Force | Out-Null
Invoke-WebRequest `
  -Uri "https://github.com/era-eco/cosmos-central/releases/download/space.echo-v1.0.0/space.echo-1.0.0.zip" `
  -OutFile (Join-Path $tmp "space.echo-1.0.0.zip")
(Get-FileHash (Join-Path $tmp "space.echo-1.0.0.zip") -Algorithm SHA256).Hash.ToLowerInvariant()
```

Compare the printed hash with the `space.echo` line in `dist\cosmos-central\SHA256SUMS.txt`.

---

## 5. Update the website catalog (separate review step)

When ready for `hub.html` and online clients to resolve the published artifact URLs:

1. Review the diff between `website\nebulae\catalog.json` (v1) and `dist\cosmos-central\catalog.v2.json` (v2).
2. Keep `catalog.json` (v1) intact until loader compatibility tests for `schemaVersion: 2` pass.
3. Deploy the approved static catalog alongside the website build.

---

## Checklist before announcing publicly

- [ ] `era-eco/era` remains private.
- [ ] `era-eco/cosmos-central` contains zero compiler source files or secrets.
- [ ] Every release tag `<id>-v<version>` matches `nebula.json` and `catalog.v2.json`.
- [ ] Live downloaded `.zip` digests match `SHA256SUMS.txt`.
- [ ] Withdrawn/bad versions remain documented rather than silently replaced.
