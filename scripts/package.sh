#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

OUT_DIR=""
CONFIGURATION="Release"
RUNTIME=""
SELF_CONTAINED=0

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
        --help|-h)
            echo "Usage: $0 [out_dir] [--out-dir <dir>] [--configuration <Release|Debug>] [--runtime <rid>] [--self-contained]"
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
STDLIB_OUT="$OUT_DIR/stdlib"
EXAMPLES_OUT="$OUT_DIR/examples"

mkdir -p "$OUT_DIR"
rm -rf "$BIN_DIR" "$STDLIB_OUT" "$EXAMPLES_OUT"
mkdir -p "$BIN_DIR" "$STDLIB_OUT" "$EXAMPLES_OUT"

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

if [ -d "$REPO_ROOT/stdlib" ]; then
    cp -R "$REPO_ROOT/stdlib/." "$STDLIB_OUT/"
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

if [ "$SELF_CONTAINED" -eq 1 ]; then
    cat > "$OUT_DIR/era" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
exec "$SCRIPT_DIR/bin/Era.Vm" "$@"
EOF

    cat > "$OUT_DIR/erac" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
exec "$SCRIPT_DIR/bin/Era.Compiler" "$@"
EOF

    printf '@echo off\r\nsetlocal\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\n"%%~dp0bin\\Era.Vm.exe" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/era.cmd"
    printf '@echo off\r\nsetlocal\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\n"%%~dp0bin\\Era.Compiler.exe" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/erac.cmd"
else
    cat > "$OUT_DIR/era" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
exec dotnet "$SCRIPT_DIR/bin/Era.Vm.dll" "$@"
EOF

    cat > "$OUT_DIR/erac" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$SCRIPT_DIR/stdlib}"
exec dotnet "$SCRIPT_DIR/bin/Era.Compiler.dll" "$@"
EOF

    printf '@echo off\r\nsetlocal\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\ndotnet "%%~dp0bin\\Era.Vm.dll" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/era.cmd"
    printf '@echo off\r\nsetlocal\r\nif "%%ERA_STDLIB_DIR%%"=="" set "ERA_STDLIB_DIR=%%~dp0stdlib"\r\ndotnet "%%~dp0bin\\Era.Compiler.dll" %%*\r\nexit /b %%errorlevel%%\r\n' > "$OUT_DIR/erac.cmd"
fi

chmod +x "$OUT_DIR/era" "$OUT_DIR/erac"

echo "Packaged ERA 0.1.0 into $OUT_DIR"
