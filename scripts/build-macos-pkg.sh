#!/usr/bin/env bash
# Build a single-file macOS .pkg GUI installer for ERA Development Kit (EDK).
set -euo pipefail

STAGE_DIR="${1:?Usage: build-macos-pkg.sh <stage-dir> <version> <out-pkg>}"
VERSION="${2:?Usage: build-macos-pkg.sh <stage-dir> <version> <out-pkg>}"
OUT_PKG="${3:?Usage: build-macos-pkg.sh <stage-dir> <version> <out-pkg>}"

WORK="$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/era-pkg.XXXXXX")"
trap 'rm -rf "$WORK"' EXIT

PAYLOAD="$WORK/payload/usr/local/era"
SCRIPTS="$WORK/scripts"
mkdir -p "$PAYLOAD" "$SCRIPTS" "$WORK/payload/etc/paths.d"

tar -C "$STAGE_DIR" -cf - . | tar -C "$PAYLOAD" -xf -
printf '/usr/local/era/bin\n' > "$WORK/payload/etc/paths.d/era"

cat > "$PAYLOAD/uninstall-pkg.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
echo "Removing ERA Development Kit from /usr/local/era and /etc/paths.d/era..."
sudo rm -f /etc/paths.d/era
sudo rm -rf /usr/local/era
sudo pkgutil --forget tech.aisdop.era.edk >/dev/null 2>&1 || true
echo "ERA uninstall complete."
EOF
chmod 0755 "$PAYLOAD/uninstall-pkg.sh"

cat > "$SCRIPTS/postinstall" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
if command -v xattr >/dev/null 2>&1; then
    xattr -dr com.apple.quarantine /usr/local/era 2>/dev/null || true
fi
chmod 0755 /usr/local/era/era /usr/local/era/erac /usr/local/era/era-lsp \
           /usr/local/era/bin/era /usr/local/era/bin/erac /usr/local/era/bin/era-c /usr/local/era/bin/era-lsp 2>/dev/null || true
exit 0
EOF
chmod 0755 "$SCRIPTS/postinstall"

mkdir -p "$(dirname "$OUT_PKG")"
pkgbuild \
    --root "$WORK/payload" \
    --scripts "$SCRIPTS" \
    --identifier "tech.aisdop.era.edk" \
    --version "$VERSION" \
    --install-location "/" \
    "$OUT_PKG"

echo "Built macOS installer package: $OUT_PKG"
