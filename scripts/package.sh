#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

OUT_DIR=""
CONFIGURATION="Release"
RUNTIME=""
SELF_CONTAINED=0
CREATE_TAR=0

while [ "$#" -gt 0 ]; do
    case "$1" in
        --out-dir|-o)
            if [ "$#" -lt 2 ]; then
                echo "package.sh: error: missing directory after $1" >&2
                exit 2
            fi
            OUT_DIR="$2"
            shift 2
            ;;
        --out-dir=*)
            OUT_DIR="${1#--out-dir=}"
            shift
            ;;
        --configuration|-c)
            if [ "$#" -lt 2 ]; then
                echo "package.sh: error: missing value after $1" >&2
                exit 2
            fi
            CONFIGURATION="$2"
            shift 2
            ;;
        --runtime|-r)
            if [ "$#" -lt 2 ]; then
                echo "package.sh: error: missing value after $1" >&2
                exit 2
            fi
            RUNTIME="$2"
            shift 2
            ;;
        --self-contained)
            SELF_CONTAINED=1
            shift
            ;;
        --tar)
            CREATE_TAR=1
            shift
            ;;
        --help|-h)
            echo "Usage: $0 [out_dir] [--out-dir <dir>] [--configuration <Release|Debug>] [--runtime <rid>] [--self-contained] [--tar]"
            exit 0
            ;;
        -*)
            echo "package.sh: error: unknown option: $1" >&2
            exit 2
            ;;
        *)
            if [ -n "$OUT_DIR" ]; then
                echo "package.sh: error: unexpected argument: $1" >&2
                exit 2
            fi
            OUT_DIR="$1"
            shift
            ;;
    esac
done

if [ -z "$OUT_DIR" ]; then
    OUT_DIR="$REPO_ROOT/dist"
else
    case "$OUT_DIR" in
        /*) ;;
        *) OUT_DIR="$(pwd)/$OUT_DIR" ;;
    esac
fi

# The C runtime is a host executable. Do not put a host binary into a bundle
# for a different OS or CPU just because dotnet can cross-publish the CLI.
NATIVE_RID=""
case "$(uname -s)" in
    Linux) NATIVE_RID=linux ;;
    Darwin) NATIVE_RID=osx ;;
esac
case "$(uname -m)" in
    x86_64|amd64) NATIVE_RID="$NATIVE_RID-x64" ;;
    arm64|aarch64) NATIVE_RID="$NATIVE_RID-arm64" ;;
    *) NATIVE_RID="$NATIVE_RID-$(uname -m)" ;;
esac
case "${RUNTIME:-$NATIVE_RID}" in
    linux-*|osx-*)
        if [ -n "$RUNTIME" ] && [ "$RUNTIME" != "$NATIVE_RID" ]; then
            echo "package.sh: build $RUNTIME on a matching host (this host is $NATIVE_RID)" >&2
            exit 2
        fi
        NATIVE_BUILD="$REPO_ROOT/build/package-$NATIVE_RID"
        cmake -S "$REPO_ROOT/runtime/c" -B "$NATIVE_BUILD" \
            -DCMAKE_BUILD_TYPE="$CONFIGURATION" -DBUILD_TESTING=OFF
        cmake --build "$NATIVE_BUILD" --config "$CONFIGURATION" --target era-c
        ;;
    *) NATIVE_BUILD="" ;;
esac

export DOTNET_CLI_TELEMETRY_OPTOUT="${DOTNET_CLI_TELEMETRY_OPTOUT:-1}"
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE="${DOTNET_SKIP_FIRST_TIME_EXPERIENCE:-1}"
export DOTNET_NOLOGO="${DOTNET_NOLOGO:-1}"

TMP_DOTNET_ROOT=""
cleanup() {
    if [ -n "$TMP_DOTNET_ROOT" ] && [ -d "$TMP_DOTNET_ROOT" ]; then
        rm -rf "$TMP_DOTNET_ROOT"
    fi
}
trap cleanup EXIT

CLI_HOME_CHECK="${DOTNET_CLI_HOME:-${HOME:-}}"
if [ -z "$CLI_HOME_CHECK" ] || ! mkdir -p "$CLI_HOME_CHECK/.dotnet" 2>/dev/null || [ ! -w "$CLI_HOME_CHECK/.dotnet" ]; then
    TMP_DOTNET_ROOT="$(mktemp -d)"
    export DOTNET_CLI_HOME="$TMP_DOTNET_ROOT"
    export NUGET_PACKAGES="${NUGET_PACKAGES:-$TMP_DOTNET_ROOT/nuget}"
    mkdir -p "$NUGET_PACKAGES"
fi

BIN_DIR="$OUT_DIR/bin"
EDK_OUT="$OUT_DIR/edk"
STDLIB_OUT="$OUT_DIR/stdlib"
EXAMPLES_OUT="$OUT_DIR/examples"
DOCS_OUT="$OUT_DIR/docs"
UDE_OUT="$OUT_DIR/ude"
ASSETS_OUT="$OUT_DIR/assets/icons"
TOOLS_JB_OUT="$OUT_DIR/tools/jetbrains-era-bundle"

mkdir -p "$OUT_DIR"
rm -rf "$BIN_DIR" "$EDK_OUT" "$STDLIB_OUT" "$EXAMPLES_OUT" "$DOCS_OUT" "$UDE_OUT" "$OUT_DIR/assets" "$OUT_DIR/tools"
mkdir -p "$BIN_DIR" "$EDK_OUT" "$STDLIB_OUT" "$EXAMPLES_OUT" "$DOCS_OUT" "$UDE_OUT" "$ASSETS_OUT" "$TOOLS_JB_OUT"

PUBLISH_ARGS=(--configuration "$CONFIGURATION" --output "$BIN_DIR" --nologo)
if [ -n "$RUNTIME" ]; then
    PUBLISH_ARGS+=(--runtime "$RUNTIME")
fi
if [ "$SELF_CONTAINED" -eq 1 ]; then
    PUBLISH_ARGS+=(--self-contained true)
else
    PUBLISH_ARGS+=(--self-contained false)
fi

echo "Publishing Era.Compiler -> $BIN_DIR"
dotnet publish "$REPO_ROOT/compiler/m1/Era.Compiler.csproj" "${PUBLISH_ARGS[@]}"

echo "Publishing Era.Vm -> $BIN_DIR"
dotnet publish "$REPO_ROOT/vm/Era.Vm.csproj" "${PUBLISH_ARGS[@]}"

echo "Publishing Era.Lsp -> $BIN_DIR"
dotnet publish "$REPO_ROOT/ude/lsp/Era.Lsp.csproj" "${PUBLISH_ARGS[@]}"

if [ -n "$NATIVE_BUILD" ]; then
    NATIVE_CLI="$NATIVE_BUILD/era-c"
    if [ ! -x "$NATIVE_CLI" ]; then
        NATIVE_CLI="$NATIVE_BUILD/$CONFIGURATION/era-c"
    fi
    install -m 755 "$NATIVE_CLI" "$BIN_DIR/era-c"
fi

if [ -d "$REPO_ROOT/edk" ]; then
    cp -R "$REPO_ROOT/edk/." "$EDK_OUT/"
fi

if [ -d "$REPO_ROOT/stdlib" ]; then
    cp -R "$REPO_ROOT/stdlib/." "$STDLIB_OUT/"
fi

if [ -d "$REPO_ROOT/tools/jetbrains-era-bundle" ]; then
    cp -R "$REPO_ROOT/tools/jetbrains-era-bundle/." "$TOOLS_JB_OUT/"
fi

if [ -d "$REPO_ROOT/examples" ]; then
    for entry in "$REPO_ROOT/examples/"*; do
        [ -e "$entry" ] || continue
        base="$(basename "$entry")"
        if [ "$base" = "legacy" ] && [ -d "$entry" ]; then
            continue
        fi
        case "$base" in
            *.erab) continue ;;
        esac
        cp -R "$entry" "$EXAMPLES_OUT/"
    done
    find "$EXAMPLES_OUT" -type f -name '*.erab' -delete
fi

PKG_REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
for top_doc in README.md LICENSE CHANGELOG.md; do
    if [ -f "$PKG_REPO_ROOT/$top_doc" ]; then
        cp "$PKG_REPO_ROOT/$top_doc" "$OUT_DIR/$top_doc"
    fi
done

for doc_name in INSTALL_EDK.md BEGINNERS_GUIDE.md STDLIB_REFERENCE.md ARCHITECTURE_INCH_BY_INCH.md; do
    if [ -f "$PKG_REPO_ROOT/docs/$doc_name" ]; then
        cp "$PKG_REPO_ROOT/docs/$doc_name" "$DOCS_OUT/$doc_name"
    fi
done

for ude_sub in core desktop lsp vscode; do
    if [ -d "$PKG_REPO_ROOT/ude/$ude_sub" ]; then
        mkdir -p "$UDE_OUT/$ude_sub"
        cp -R "$PKG_REPO_ROOT/ude/$ude_sub/." "$UDE_OUT/$ude_sub/"
        rm -rf "$UDE_OUT/$ude_sub/bin" "$UDE_OUT/$ude_sub/obj" "$UDE_OUT/$ude_sub/node_modules" "$UDE_OUT/$ude_sub/test" "$UDE_OUT/$ude_sub/tests"
        rm -f "$UDE_OUT/$ude_sub/"*.vsix
    fi
done

if [ -d "$PKG_REPO_ROOT/assets/icons" ]; then
    cp -R "$PKG_REPO_ROOT/assets/icons/." "$ASSETS_OUT/"
fi

if [ "$SELF_CONTAINED" -eq 1 ]; then
    cat > "$OUT_DIR/era" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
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
export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
export ERA_COMPILER="${ERA_COMPILER:-$SCRIPT_DIR/bin/Era.Compiler}"
exec "$SCRIPT_DIR/bin/Era.Vm" "$@"
EOF

    cat > "$OUT_DIR/erac" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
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
export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
exec "$SCRIPT_DIR/bin/Era.Compiler" "$@"
EOF

    cat > "$OUT_DIR/era-lsp" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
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
export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
exec "$SCRIPT_DIR/bin/Era.Lsp" "$@"
EOF

    printf '@echo off\r\nsetlocal\r\nif "%%ERA_EDK_DIR%%"=="" set "ERA_EDK_DIR=%%~dp0edk"\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\n"%%~dp0bin\\Era.Vm.exe" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/era.cmd"
    printf '@echo off\r\nsetlocal\r\nif "%%ERA_EDK_DIR%%"=="" set "ERA_EDK_DIR=%%~dp0edk"\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\n"%%~dp0bin\\Era.Compiler.exe" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/erac.cmd"
    printf '@echo off\r\nsetlocal\r\nif "%%ERA_EDK_DIR%%"=="" set "ERA_EDK_DIR=%%~dp0edk"\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\n"%%~dp0bin\\Era.Lsp.exe" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/era-lsp.cmd"
else
    cat > "$OUT_DIR/era" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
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
export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
exec dotnet "$SCRIPT_DIR/bin/Era.Vm.dll" "$@"
EOF

    cat > "$OUT_DIR/erac" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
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
export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
exec dotnet "$SCRIPT_DIR/bin/Era.Compiler.dll" "$@"
EOF

    cat > "$OUT_DIR/era-lsp" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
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
export ERA_EDK_DIR="${ERA_EDK_DIR:-$SCRIPT_DIR/edk}"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
exec dotnet "$SCRIPT_DIR/bin/Era.Lsp.dll" "$@"
EOF

    printf '@echo off\r\nsetlocal\r\nif "%%ERA_EDK_DIR%%"=="" set "ERA_EDK_DIR=%%~dp0edk"\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\ndotnet "%%~dp0bin\\Era.Vm.dll" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/era.cmd"
    printf '@echo off\r\nsetlocal\r\nif "%%ERA_EDK_DIR%%"=="" set "ERA_EDK_DIR=%%~dp0edk"\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\ndotnet "%%~dp0bin\\Era.Compiler.dll" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/erac.cmd"
    printf '@echo off\r\nsetlocal\r\nif "%%ERA_EDK_DIR%%"=="" set "ERA_EDK_DIR=%%~dp0edk"\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\ndotnet "%%~dp0bin\\Era.Lsp.dll" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/era-lsp.cmd"
fi

cat > "$BIN_DIR/era" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
SOURCE="${BASH_SOURCE[0]}"
while [ -L "$SOURCE" ]; do
    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"
    TARGET="$(readlink "$SOURCE")"
    case "$TARGET" in
        /*) SOURCE="$TARGET" ;;
        *) SOURCE="$DIR/$TARGET" ;;
    esac
done
BIN_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"
DIST_DIR="$(cd -P "$BIN_DIR/.." && pwd)"
exec "$DIST_DIR/era" "$@"
EOF

cat > "$BIN_DIR/erac" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
SOURCE="${BASH_SOURCE[0]}"
while [ -L "$SOURCE" ]; do
    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"
    TARGET="$(readlink "$SOURCE")"
    case "$TARGET" in
        /*) SOURCE="$TARGET" ;;
        *) SOURCE="$DIR/$TARGET" ;;
    esac
done
BIN_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"
DIST_DIR="$(cd -P "$BIN_DIR/.." && pwd)"
exec "$DIST_DIR/erac" "$@"
EOF

cat > "$BIN_DIR/era-lsp" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
SOURCE="${BASH_SOURCE[0]}"
while [ -L "$SOURCE" ]; do
    DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"
    TARGET="$(readlink "$SOURCE")"
    case "$TARGET" in
        /*) SOURCE="$TARGET" ;;
        *) SOURCE="$DIR/$TARGET" ;;
    esac
done
BIN_DIR="$(cd -P "$(dirname "$SOURCE")" && pwd)"
DIST_DIR="$(cd -P "$BIN_DIR/.." && pwd)"
exec "$DIST_DIR/era-lsp" "$@"
EOF

printf '@echo off\r\nsetlocal\r\nfor %%%%I in ("%%~dp0..") do set "ERA_BUNDLE_ROOT=%%%%~fI"\r\ncall "%%ERA_BUNDLE_ROOT%%\\era.cmd" %%*\r\nexit /b %%errorlevel%%\r\n' > "$BIN_DIR/era.cmd"
printf '@echo off\r\nsetlocal\r\nfor %%%%I in ("%%~dp0..") do set "ERA_BUNDLE_ROOT=%%%%~fI"\r\ncall "%%ERA_BUNDLE_ROOT%%\\erac.cmd" %%*\r\nexit /b %%errorlevel%%\r\n' > "$BIN_DIR/erac.cmd"
printf '@echo off\r\nsetlocal\r\nfor %%%%I in ("%%~dp0..") do set "ERA_BUNDLE_ROOT=%%%%~fI"\r\ncall "%%ERA_BUNDLE_ROOT%%\\era-lsp.cmd" %%*\r\nexit /b %%errorlevel%%\r\n' > "$BIN_DIR/era-lsp.cmd"

chmod +x "$OUT_DIR/era" "$OUT_DIR/erac" "$OUT_DIR/era-lsp" "$BIN_DIR/era" "$BIN_DIR/erac" "$BIN_DIR/era-lsp"

if [ "$CREATE_TAR" -eq 1 ]; then
    TAR_PATH="${OUT_DIR}.tar.gz"
    tar -C "$(dirname "$OUT_DIR")" -czf "$TAR_PATH" "$(basename "$OUT_DIR")"
    echo "Created archive $TAR_PATH"
fi

echo "Packaged ERA 0.3.0 into $OUT_DIR"
