#!/usr/bin/env bash
# One-step setup & uninstaller for standalone ERA Linux and macOS release bundles.
set -euo pipefail

INSTALL_DIR="${HOME}/.era"
UNINSTALL=0
MODIFY_PATH=1
NON_INTERACTIVE=0

while [ $# -gt 0 ]; do
    case "$1" in
        --prefix|--dir|-d)
            if [ $# -lt 2 ]; then
                echo "setup.sh: missing value after $1" >&2
                exit 2
            fi
            INSTALL_DIR="$2"
            shift 2
            ;;
        --prefix=*|--dir=*)
            INSTALL_DIR="${1#*=}"
            shift
            ;;
        --uninstall|-u)
            UNINSTALL=1
            shift
            ;;
        --no-modify-path|--no-env)
            MODIFY_PATH=0
            shift
            ;;
        --non-interactive|--yes|-y)
            NON_INTERACTIVE=1
            shift
            ;;
        --help|-h)
            cat <<EOF
ERA Setup (Linux & macOS)

Usage:
  ./setup.sh [--prefix <dir>] [--no-modify-path] [--yes]
  ./setup.sh --uninstall [--prefix <dir>] [--no-modify-path] [--yes]

Default install directory: ${HOME}/.era (no sudo required)
EOF
            exit 0
            ;;
        *)
            echo "setup.sh: unknown option '$1' (run ./setup.sh --help)" >&2
            exit 2
            ;;
    esac
done

expand_path() {
    local target="$1"
    case "$target" in
        "~") printf '%s\n' "$HOME" ;;
        "~/"*) printf '%s/%s\n' "$HOME" "${target#~/}" ;;
        /*) printf '%s\n' "$target" ;;
        *) printf '%s/%s\n' "$(pwd)" "$target" ;;
    esac
}

INSTALL_DIR="$(expand_path "$INSTALL_DIR")"
INSTALL_DIR="${INSTALL_DIR%/}"

MARKER_BEGIN="# >>> ERA setup >>>"
MARKER_END="# <<< ERA setup <<<"

strip_rc_block() {
    local rc_file="$1"
    if [ ! -f "$rc_file" ]; then
        return 0
    fi
    if ! grep -Fq "$MARKER_BEGIN" "$rc_file" 2>/dev/null; then
        return 0
    fi
    local tmp_rc="${rc_file}.era-tmp.$$"
    awk -v b="$MARKER_BEGIN" -v e="$MARKER_END" '
        $0 == b { skip = 1; next }
        $0 == e { skip = 0; next }
        !skip { print }
    ' "$rc_file" > "$tmp_rc"
    mv "$tmp_rc" "$rc_file"
}

detect_rc_files() {
    if [ -n "${ERA_SETUP_RC_FILE:-}" ]; then
        printf '%s\n' "$ERA_SETUP_RC_FILE"
        return 0
    fi
    local shell_name
    shell_name="$(basename "${SHELL:-}")"
    case "$shell_name" in
        zsh)
            printf '%s\n' "${HOME}/.zshrc"
            ;;
        bash)
            if [ "$(uname -s)" = "Darwin" ] && [ ! -f "${HOME}/.bashrc" ]; then
                printf '%s\n' "${HOME}/.bash_profile"
            else
                printf '%s\n' "${HOME}/.bashrc"
            fi
            ;;
        *)
            if [ "$(uname -s)" = "Darwin" ]; then
                printf '%s\n' "${HOME}/.zshrc"
            else
                printf '%s\n' "${HOME}/.profile"
            fi
            ;;
    esac
}

if [ "$UNINSTALL" -eq 1 ]; then
    echo "=== Uninstalling ERA from $INSTALL_DIR ==="
    cd "${TMPDIR:-/tmp}"

    if [ "$MODIFY_PATH" -eq 1 ]; then
        for rc in \
            "${ERA_SETUP_RC_FILE:-}" \
            "${HOME}/.zshrc" \
            "${HOME}/.bashrc" \
            "${HOME}/.bash_profile" \
            "${HOME}/.profile"; do
            if [ -n "$rc" ] && [ -f "$rc" ]; then
                strip_rc_block "$rc"
            fi
        done
        echo "Cleaned ERA PATH block from shell profile(s)."
    fi

    if [ -d "$INSTALL_DIR" ]; then
        rm -rf "$INSTALL_DIR"
        echo "Removed $INSTALL_DIR."
    else
        echo "Nothing to remove at $INSTALL_DIR."
    fi
    echo "ERA uninstall complete."
    exit 0
fi

echo "=== ERA Development Kit (EDK) Setup ==="

SOURCE="${BASH_SOURCE[0]}"
while [ -L "$SOURCE" ]; do
    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"
    TARGET="$(readlink "$SOURCE")"
    case "$TARGET" in
        /*) SOURCE="$TARGET" ;;
        *) SOURCE="$DIR/$TARGET" ;;
    esac
done
SCRIPT_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"

SOURCE_BUNDLE=""
for cand in "$SCRIPT_DIR" "$(cd -P "$SCRIPT_DIR/.." 2>/dev/null && pwd || true)"; do
    if [ -n "$cand" ] && [ -f "$cand/edk/edk-release.json" ] && [ -f "$cand/bin/era" ]; then
        SOURCE_BUNDLE="$cand"
        break
    fi
done

TEMP_EXTRACT=""
cleanup() {
    if [ -n "$TEMP_EXTRACT" ] && [ -d "$TEMP_EXTRACT" ]; then
        rm -rf "$TEMP_EXTRACT"
    fi
}
trap cleanup EXIT

if [ -z "$SOURCE_BUNDLE" ]; then
    ARCHIVE_MATCH="$(find "$SCRIPT_DIR" -maxdepth 1 -type f -name 'era-*.tar.gz' | sort | tail -n 1 || true)"
    if [ -z "$ARCHIVE_MATCH" ]; then
        echo "setup.sh: could not find an extracted ERA bundle or 'era-*.tar.gz' in $SCRIPT_DIR" >&2
        exit 1
    fi
    echo "Extracting $(basename "$ARCHIVE_MATCH")..."
    TEMP_EXTRACT="$(mktemp -d "${TMPDIR:-/tmp}/era-setup.XXXXXX")"
    tar -xzf "$ARCHIVE_MATCH" -C "$TEMP_EXTRACT"
    INNER_DIR="$(find "$TEMP_EXTRACT" -mindepth 1 -maxdepth 1 -type d | head -n 1 || true)"
    if [ -n "$INNER_DIR" ] && [ -f "$INNER_DIR/edk/edk-release.json" ]; then
        SOURCE_BUNDLE="$INNER_DIR"
    elif [ -f "$TEMP_EXTRACT/edk/edk-release.json" ]; then
        SOURCE_BUNDLE="$TEMP_EXTRACT"
    else
        echo "setup.sh: archive $(basename "$ARCHIVE_MATCH") did not contain a valid ERA bundle" >&2
        exit 1
    fi
fi

echo "Target directory: $INSTALL_DIR"
mkdir -p "$(dirname "$INSTALL_DIR")"
REAL_SOURCE="$(cd -P "$SOURCE_BUNDLE" && pwd)"
REAL_TARGET=""
if [ -d "$INSTALL_DIR" ]; then
    REAL_TARGET="$(cd -P "$INSTALL_DIR" && pwd)"
fi

if [ "$REAL_SOURCE" != "$REAL_TARGET" ]; then
    rm -rf "$INSTALL_DIR"
    mkdir -p "$INSTALL_DIR"
    tar -C "$SOURCE_BUNDLE" -cf - . | tar -C "$INSTALL_DIR" -xf -
else
    echo "Configuring ERA in place..."
fi

if [ "$(uname -s)" = "Darwin" ] && command -v xattr >/dev/null 2>&1; then
    xattr -dr com.apple.quarantine "$INSTALL_DIR" 2>/dev/null || true
fi

for exe in \
    "$INSTALL_DIR/era" \
    "$INSTALL_DIR/erac" \
    "$INSTALL_DIR/era-lsp" \
    "$INSTALL_DIR/setup.sh" \
    "$INSTALL_DIR/uninstall.sh" \
    "$INSTALL_DIR/bin/era" \
    "$INSTALL_DIR/bin/erac" \
    "$INSTALL_DIR/bin/era-c" \
    "$INSTALL_DIR/bin/era-lsp"; do
    if [ -f "$exe" ]; then
        chmod +x "$exe"
    fi
done

PRIMARY_RC="$(detect_rc_files)"
if [ "$MODIFY_PATH" -eq 1 ] && [ -n "$PRIMARY_RC" ]; then
    mkdir -p "$(dirname "$PRIMARY_RC")"
    touch "$PRIMARY_RC"
    strip_rc_block "$PRIMARY_RC"
    cat >> "$PRIMARY_RC" <<EOF

$MARKER_BEGIN
export ERA_EDK_DIR="$INSTALL_DIR/edk"
export PATH="$INSTALL_DIR/bin:\$PATH"
$MARKER_END
EOF
    echo "Updated shell profile: $PRIMARY_RC"
fi

echo ""
echo "Verifying installation..."
VER_OUT="$("$INSTALL_DIR/bin/era" --version)"
echo "  Version : $VER_OUT"
"$INSTALL_DIR/bin/era" sdk

echo ""
echo "=========================================================="
echo "  ERA Setup Complete!"
echo "  Installed at : $INSTALL_DIR"
echo "  Learn Guide  : $INSTALL_DIR/docs/BEGINNERS_GUIDE.md"
echo "  Trial Kit    : $INSTALL_DIR/examples/trial/TRIAL_GUIDE.md"
echo ""
if [ "$MODIFY_PATH" -eq 1 ] && [ -n "$PRIMARY_RC" ]; then
    echo "  Activate in your current terminal (or open a new terminal):"
    echo "    source \"$PRIMARY_RC\""
fi
echo "  Then try:"
echo "    era --version"
echo "    era run \"$INSTALL_DIR/examples/hello_era.era\""
echo "  (To uninstall later, run: \"$INSTALL_DIR/uninstall.sh\")"
echo "=========================================================="
