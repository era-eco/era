#!/usr/bin/env bash
# Build a single-file Debian/Ubuntu .deb installer for ERA Development Kit (EDK).
set -euo pipefail

STAGE_DIR="${1:?Usage: build-deb.sh <stage-dir> <version> <out-deb>}"
VERSION="${2:?Usage: build-deb.sh <stage-dir> <version> <out-deb>}"
OUT_DEB="${3:?Usage: build-deb.sh <stage-dir> <version> <out-deb>}"

WORK="$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/era-deb.XXXXXX")"
trap 'rm -rf "$WORK"' EXIT

PKG_ROOT="$WORK/era-edk_${VERSION}_amd64"
mkdir -p "$PKG_ROOT/DEBIAN" "$PKG_ROOT/opt/era" "$PKG_ROOT/usr/bin"

tar -C "$STAGE_DIR" -cf - . | tar -C "$PKG_ROOT/opt/era" -xf -

ln -sf /opt/era/bin/era "$PKG_ROOT/usr/bin/era"
ln -sf /opt/era/bin/erac "$PKG_ROOT/usr/bin/erac"
ln -sf /opt/era/bin/era-lsp "$PKG_ROOT/usr/bin/era-lsp"

INSTALLED_KB="$(du -sk "$PKG_ROOT/opt/era" | awk '{print $1}')"

cat > "$PKG_ROOT/DEBIAN/control" <<EOF
Package: era-edk
Version: ${VERSION}
Section: devel
Priority: optional
Architecture: amd64
Installed-Size: ${INSTALLED_KB}
Maintainer: AISDOP <aimat.aisdop@gmail.com>
Homepage: https://era.aimat-aisdop.workers.dev
Description: ERA Development Kit (EDK) by AISDOP
 Self-contained ERA programming language compiler (erac), native C11 and
 managed Virtual Machine (era), Guardian static analyzer, 5 Core EDK modules,
 offline OpenBLAS num.numpy Nebula, and stdio Language Server (era-lsp).
EOF

chmod 0755 "$PKG_ROOT/DEBIAN"
chmod 0644 "$PKG_ROOT/DEBIAN/control"

mkdir -p "$(dirname "$OUT_DEB")"
dpkg-deb --root-owner-group --build "$PKG_ROOT" "$OUT_DEB"
echo "Built Debian package: $OUT_DEB"
