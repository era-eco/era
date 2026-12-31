#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

OUT_DIR=""
CONFIGURATION="Release"
RUNTIME=""
SELF_CONTAINED=0
CREATE_TAR=0
REQUIRE_OPENBLAS=0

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
        --require-openblas)
            REQUIRE_OPENBLAS=1
            shift
            ;;
        --help|-h)
            echo "Usage: $0 [out_dir] [--out-dir <dir>] [--configuration <Release|Debug>] [--runtime <rid>] [--self-contained] [--tar] [--require-openblas]"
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
NATIVE_SHARED_BUILD=""
NUMPY_SHARED_BUILT=0
case "${RUNTIME:-$NATIVE_RID}" in
    linux-*|osx-*)
        if [ -n "$RUNTIME" ] && [ "$RUNTIME" != "$NATIVE_RID" ]; then
            echo "package.sh: build $RUNTIME on a matching host (this host is $NATIVE_RID)" >&2
            exit 2
        fi
        NATIVE_BUILD="$REPO_ROOT/build/package-$NATIVE_RID"
        cmake -S "$REPO_ROOT/runtime/c" -B "$NATIVE_BUILD" \
            -DCMAKE_BUILD_TYPE="$CONFIGURATION" -DBUILD_TESTING=OFF \
            -DERA_NUMPY_OPENBLAS=OFF -DERA_NUMPY_OPENBLAS_SHARED=OFF
        cmake --build "$NATIVE_BUILD" --config "$CONFIGURATION" --target era-c

        NATIVE_SHARED_BUILD="$REPO_ROOT/build/package-$NATIVE_RID-numpy"
        NUMPY_CMAKE_ARGS=(
            -S "$REPO_ROOT/runtime/c"
            -B "$NATIVE_SHARED_BUILD"
            -DCMAKE_BUILD_TYPE="$CONFIGURATION"
            -DBUILD_TESTING=OFF
            -DERA_NUMPY_OPENBLAS=OFF
            -DERA_NUMPY_OPENBLAS_SHARED=ON
        )
        if [ -n "${CMAKE_PREFIX_PATH:-}" ]; then
            NUMPY_CMAKE_ARGS+=(-DCMAKE_PREFIX_PATH="${CMAKE_PREFIX_PATH}")
        fi
        if cmake "${NUMPY_CMAKE_ARGS[@]}" && cmake --build "$NATIVE_SHARED_BUILD" --config "$CONFIGURATION" --target era_num_numpy_shared; then
            NUMPY_SHARED_BUILT=1
        elif [ "$REQUIRE_OPENBLAS" -eq 1 ]; then
            echo "package.sh: error: OpenBLAS/LAPACKE build of era_num_numpy_shared failed (--require-openblas is set)" >&2
            exit 1
        else
            echo "package.sh: note: OpenBLAS/LAPACKE not available; continuing without bundled native num.numpy" >&2
        fi
        ;;
    *)
        NATIVE_BUILD=""
        if [ "$REQUIRE_OPENBLAS" -eq 1 ]; then
            echo "package.sh: error: --require-openblas is only supported on linux-* and osx-* hosts" >&2
            exit 2
        fi
        ;;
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
NEBULAE_OUT="$OUT_DIR/nebulae"
EXAMPLES_OUT="$OUT_DIR/examples"
DOCS_OUT="$OUT_DIR/docs"
UDE_OUT="$OUT_DIR/ude"
ASSETS_OUT="$OUT_DIR/assets/icons"
TOOLS_JB_OUT="$OUT_DIR/tools/jetbrains-era-bundle"

mkdir -p "$OUT_DIR"
rm -rf "$BIN_DIR" "$EDK_OUT" "$STDLIB_OUT" "$NEBULAE_OUT" "$EXAMPLES_OUT" "$DOCS_OUT" "$UDE_OUT" "$OUT_DIR/assets" "$OUT_DIR/tools"
rm -f "$OUT_DIR/THIRD_PARTY_NOTICES.txt"
mkdir -p "$BIN_DIR" "$EDK_OUT" "$STDLIB_OUT" "$NEBULAE_OUT" "$EXAMPLES_OUT" "$DOCS_OUT" "$UDE_OUT" "$ASSETS_OUT" "$TOOLS_JB_OUT"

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
    case "$NATIVE_RID" in
        linux-*)
            if command -v ldd >/dev/null 2>&1; then
                if ldd "$BIN_DIR/era-c" | grep -Eqi 'libopenblas|liblapacke|liblapack'; then
                    echo "package.sh: error: era-c unexpectedly links OpenBLAS/LAPACK" >&2
                    exit 1
                fi
            fi
            ;;
        osx-*)
            if command -v otool >/dev/null 2>&1; then
                if otool -L "$BIN_DIR/era-c" | grep -Eqi 'openblas|lapacke|lapack'; then
                    echo "package.sh: error: era-c unexpectedly links OpenBLAS/LAPACK" >&2
                    exit 1
                fi
            fi
            ;;
    esac
fi

if [ -d "$REPO_ROOT/edk" ]; then
    cp -R "$REPO_ROOT/edk/." "$EDK_OUT/"
fi

if [ -d "$REPO_ROOT/stdlib" ]; then
    cp -R "$REPO_ROOT/stdlib/." "$STDLIB_OUT/"
fi

if [ -d "$REPO_ROOT/nebulae" ]; then
    cp -R "$REPO_ROOT/nebulae/." "$NEBULAE_OUT/"
    find "$NEBULAE_OUT" -type d -name native -prune -exec rm -rf {} +
fi

if [ "$NUMPY_SHARED_BUILT" -eq 1 ]; then
    BUNDLE_NATIVE_NUMPY=1
    case "$NATIVE_RID" in
        linux-*)
            LIB_NAME="libera_num_numpy.so"
            if ! command -v patchelf >/dev/null 2>&1; then
                if [ "$REQUIRE_OPENBLAS" -eq 1 ]; then
                    echo "package.sh: error: patchelf is required on Linux when --require-openblas is set" >&2
                    exit 1
                fi
                echo "package.sh: note: patchelf not found; skipping native num.numpy bundling" >&2
                BUNDLE_NATIVE_NUMPY=0
            fi
            ;;
        osx-*)
            LIB_NAME="libera_num_numpy.dylib"
            ;;
        *)
            BUNDLE_NATIVE_NUMPY=0
            ;;
    esac

    if [ "$BUNDLE_NATIVE_NUMPY" -eq 1 ]; then
        if ! command -v python3 >/dev/null 2>&1; then
            echo "package.sh: error: python3 is required to bundle native num.numpy" >&2
            exit 1
        fi
        LIB_SRC="$NATIVE_SHARED_BUILD/nebulae/num_numpy/$LIB_NAME"
        if [ ! -f "$LIB_SRC" ]; then
            LIB_SRC="$NATIVE_SHARED_BUILD/nebulae/num_numpy/$CONFIGURATION/$LIB_NAME"
        fi
        if [ ! -f "$LIB_SRC" ]; then
            echo "package.sh: error: built library $LIB_NAME not found under $NATIVE_SHARED_BUILD/nebulae/num_numpy" >&2
            exit 1
        fi

        NATIVE_DIR="$NEBULAE_OUT/num.numpy/native/$NATIVE_RID"
        mkdir -p "$NATIVE_DIR"
        install -m 755 "$LIB_SRC" "$NATIVE_DIR/$LIB_NAME"

        if [ "${NATIVE_RID#linux-}" != "$NATIVE_RID" ]; then
            queue=("$NATIVE_DIR/$LIB_NAME")
            qi=0
            while [ "$qi" -lt "${#queue[@]}" ]; do
                current="${queue[$qi]}"
                qi=$((qi + 1))
                ldd_out="$(ldd "$current")" || {
                    echo "package.sh: error: ldd failed for $current" >&2
                    exit 1
                }
                while IFS= read -r line; do
                    dep_name="$(printf '%s\n' "$line" | awk '{print $1}')"
                    [ -n "$dep_name" ] || continue
                    case "$dep_name" in
                        libc.so*|libm.so*|libmvec.so*|libpthread.so*|libdl.so*|libgcc_s.so*|ld-linux*)
                            continue
                            ;;
                        liblapacke.so*|libopenblas.so*|libblas.so*|liblapack.so*|libtmglib.so*|libgfortran.so*|libquadmath.so*)
                            ;;
                        *)
                            continue
                            ;;
                    esac
                    if printf '%s\n' "$line" | grep -q '=> not found'; then
                        echo "package.sh: error: unresolved shared library dependency: $dep_name (needed by $current)" >&2
                        exit 1
                    fi
                    dep_path="$(printf '%s\n' "$line" | awk '$2 == "=>" && $3 ~ /^\// {print $3}')"
                    [ -n "$dep_path" ] || continue
                    dest_file="$NATIVE_DIR/$dep_name"
                    if [ -e "$dest_file" ]; then
                        continue
                    fi
                    real_dep="$(readlink -f "$dep_path")"
                    if [ ! -f "$real_dep" ]; then
                        echo "package.sh: error: resolved dependency is not a regular file: $dep_path -> $real_dep" >&2
                        exit 1
                    fi
                    install -m 755 "$real_dep" "$dest_file"
                    queue+=("$dest_file")
                done <<< "$ldd_out"
            done

            chmod 755 "$NATIVE_DIR"/*.so*
            for so_file in "$NATIVE_DIR"/*.so*; do
                [ -f "$so_file" ] || continue
                patchelf --set-rpath '$ORIGIN' "$so_file"
            done
            LIB_SHA256="$(sha256sum "$NATIVE_DIR/$LIB_NAME" | awk '{print $1}')"

            NOTICES_FILE="$OUT_DIR/THIRD_PARTY_NOTICES.txt"
            cat > "$NOTICES_FILE" <<'EOF'
THIRD-PARTY NOTICES FOR BUNDLED NATIVE NUM.NUMPY LIBRARIES
===========================================================

This ERA distribution bundles prebuilt native shared libraries for the
optional `num.numpy` Nebula (`nebulae/num.numpy/native/`).

1. OpenBLAS (BSD-3-Clause License)
   Copyright (c) 2011-2026, The OpenBLAS Project. All rights reserved.
   https://github.com/OpenMathLib/OpenBLAS

2. LAPACK / LAPACKE (BSD-3-Clause License)
   Copyright (c) 1992-2026, The University of Tennessee and The University
   of Tennessee Research Foundation, The University of California Berkeley,
   and University of Colorado Denver. All rights reserved.
   https://github.com/Reference-LAPACK/lapack

3. GCC Fortran Runtime Library — libgfortran (GPL-3.0 with GCC Runtime Library Exception 3.1)
   Copyright (c) Free Software Foundation, Inc.
   Distributed under the GNU General Public License v3.0 with the GCC
   Runtime Library Exception version 3.1.
   https://www.gnu.org/licenses/gcc-exception-3.1.html
EOF
            shopt -s nullglob
            for copyright_file in /usr/share/doc/libopenblas*/copyright /usr/share/doc/liblapack*/copyright /usr/share/doc/libgfortran*/copyright; do
                [ -f "$copyright_file" ] || continue
                {
                    printf '\n\n===========================================================\n'
                    printf 'Verbatim notice from %s\n' "$copyright_file"
                    printf '===========================================================\n\n'
                    cat "$copyright_file"
                } >> "$NOTICES_FILE"
            done
            shopt -u nullglob
        else
            python3 - "$LIB_SRC" "$NATIVE_DIR" "$LIB_NAME" "${CMAKE_PREFIX_PATH:-}" <<'PY'
import os
import re
import shutil
import subprocess
import sys

lib_src, native_dir, lib_name, cmake_prefix_path = sys.argv[1:5]
allowed_roots = ["/opt/homebrew/", "/usr/local/"]
extra_prefixes = []
for part in re.split(r"[;:]", cmake_prefix_path):
    p = part.strip()
    if p:
        extra_prefixes.append(p.rstrip("/") + "/")
        if p.rstrip("/") + "/" not in allowed_roots:
            allowed_roots.append(p.rstrip("/") + "/")

search_dirs = [
    "/opt/homebrew/opt/gcc/lib/gcc/current",
    "/opt/homebrew/lib/gcc/current",
    "/opt/homebrew/lib",
    "/usr/local/opt/gcc/lib/gcc/current",
    "/usr/local/lib",
]
for pref in extra_prefixes:
    search_dirs.append(os.path.join(pref.rstrip("/"), "lib"))

def otool_id(path):
    out = subprocess.check_output(["otool", "-D", path], text=True)
    lines = [ln.strip() for ln in out.splitlines() if ln.strip()]
    if len(lines) >= 2:
        return lines[1]
    return None

def otool_deps(path):
    install_id = otool_id(path)
    out = subprocess.check_output(["otool", "-L", path], text=True)
    deps = []
    for ln in out.splitlines()[1:]:
        stripped = ln.strip()
        if not stripped:
            continue
        dep = stripped.split(" (", 1)[0]
        if install_id and dep == install_id:
            continue
        deps.append(dep)
    return deps

def otool_rpaths(path):
    out = subprocess.check_output(["otool", "-l", path], text=True)
    rpaths = []
    in_rpath = False
    for ln in out.splitlines():
        s = ln.strip()
        if s == "cmd LC_RPATH":
            in_rpath = True
        elif s.startswith("cmd "):
            in_rpath = False
        elif in_rpath and s.startswith("path "):
            rp = s[len("path "):].split(" (offset ", 1)[0].strip()
            rpaths.append(rp)
            in_rpath = False
    return rpaths

def is_allowed(path):
    norm = os.path.realpath(path)
    return any(path.startswith(r) or norm.startswith(r) for r in allowed_roots)

def resolve_dep(ref, source_real, rpaths):
    if ref.startswith("/usr/lib/") or ref.startswith("/System/"):
        return None
    if ref.startswith("@loader_path/"):
        rel = ref[len("@loader_path/"):]
        cand = os.path.normpath(os.path.join(os.path.dirname(source_real), rel))
        if os.path.exists(cand) and not cand.startswith(("/usr/lib/", "/System/")):
            return cand
        return None
    if ref.startswith("@rpath/"):
        rel = ref[len("@rpath/"):]
        src_dir = os.path.dirname(source_real)
        candidates = []
        for rp in rpaths:
            if rp.startswith("@loader_path/"):
                rp_dir = os.path.normpath(os.path.join(src_dir, rp[len("@loader_path/"):]))
            elif rp == "@loader_path":
                rp_dir = src_dir
            else:
                rp_dir = rp
            candidates.append(os.path.join(rp_dir, rel))
        for sd in search_dirs:
            candidates.append(os.path.join(sd, rel))
        for cand in candidates:
            if os.path.exists(cand) and is_allowed(cand):
                return cand
        raise RuntimeError(f"Could not resolve {ref} needed by {source_real}")
    if ref.startswith("/"):
        if os.path.exists(ref) and is_allowed(ref):
            return ref
        return None
    return None

dest_main = os.path.join(native_dir, lib_name)
real_to_dest = {os.path.realpath(lib_src): lib_name}
queue = [(dest_main, os.path.realpath(lib_src))]
changes_by_file = {}
all_local_files = [dest_main]

qi = 0
while qi < len(queue):
    local_path, orig_real = queue[qi]
    qi += 1
    rpaths = otool_rpaths(orig_real)
    file_changes = []
    seen_refs = set()
    for ref in otool_deps(orig_real):
        resolved = resolve_dep(ref, orig_real, rpaths)
        if resolved is None:
            continue
        dep_real = os.path.realpath(resolved)
        if dep_real in real_to_dest:
            dest_name = real_to_dest[dep_real]
        else:
            dest_name = os.path.basename(ref)
            dest_path = os.path.join(native_dir, dest_name)
            if os.path.exists(dest_path):
                dest_name = os.path.basename(dep_real)
                dest_path = os.path.join(native_dir, dest_name)
            shutil.copyfile(dep_real, dest_path)
            os.chmod(dest_path, 0o755)
            real_to_dest[dep_real] = dest_name
            all_local_files.append(dest_path)
            queue.append((dest_path, dep_real))
        if ref not in seen_refs:
            seen_refs.add(ref)
            file_changes.append((ref, f"@loader_path/{dest_name}"))
    changes_by_file[local_path] = file_changes

for local_path in all_local_files:
    local_name = os.path.basename(local_path)
    os.chmod(local_path, 0o755)
    subprocess.check_call(["install_name_tool", "-id", f"@loader_path/{local_name}", local_path])
    for old_ref, new_ref in changes_by_file.get(local_path, []):
        subprocess.check_call(["install_name_tool", "-change", old_ref, new_ref, local_path])

for local_path in all_local_files:
    subprocess.check_call(["codesign", "--force", "--sign", "-", local_path])

for local_path in all_local_files:
    for dep in otool_deps(local_path):
        if dep.startswith(("/opt/homebrew/", "/usr/local/", "@rpath/")):
            raise RuntimeError(f"Unrelocated dependency in {local_path}: {dep}")
PY
            LIB_SHA256="$(shasum -a 256 "$NATIVE_DIR/$LIB_NAME" | awk '{print $1}')"

            NOTICES_FILE="$OUT_DIR/THIRD_PARTY_NOTICES.txt"
            cat > "$NOTICES_FILE" <<'EOF'
THIRD-PARTY NOTICES FOR BUNDLED NATIVE NUM.NUMPY LIBRARIES
===========================================================

This ERA distribution bundles prebuilt native shared libraries for the
optional `num.numpy` Nebula (`nebulae/num.numpy/native/`).

1. OpenBLAS (BSD-3-Clause License)
   Copyright (c) 2011-2026, The OpenBLAS Project. All rights reserved.
   https://github.com/OpenMathLib/OpenBLAS

2. LAPACK / LAPACKE (BSD-3-Clause License)
   Copyright (c) 1992-2026, The University of Tennessee and The University
   of Tennessee Research Foundation, The University of California Berkeley,
   and University of Colorado Denver. All rights reserved.
   https://github.com/Reference-LAPACK/lapack

3. GCC Fortran Runtime Library — libgfortran (GPL-3.0 with GCC Runtime Library Exception 3.1)
   Copyright (c) Free Software Foundation, Inc.
   Distributed under the GNU General Public License v3.0 with the GCC
   Runtime Library Exception version 3.1.
   https://www.gnu.org/licenses/gcc-exception-3.1.html
EOF
            if command -v brew >/dev/null 2>&1; then
                shopt -s nullglob
                for formula in openblas lapack gcc; do
                    prefix="$(brew --prefix "$formula" 2>/dev/null || true)"
                    [ -n "$prefix" ] && [ -d "$prefix" ] || continue
                    for license_file in "$prefix"/LICENSE* "$prefix"/COPYING*; do
                        [ -f "$license_file" ] || continue
                        {
                            printf '\n\n===========================================================\n'
                            printf 'Verbatim notice from Homebrew %s (%s)\n' "$formula" "$license_file"
                            printf '===========================================================\n\n'
                            cat "$license_file"
                        } >> "$NOTICES_FILE"
                    done
                done
                shopt -u nullglob
            fi
        fi

        python3 - "$NEBULAE_OUT/num.numpy/nebula.json" "$NATIVE_RID" "$LIB_NAME" "$LIB_SHA256" <<'PY'
import json
import sys

manifest_path, rid, lib_name, sha256 = sys.argv[1:5]
with open(manifest_path, "r", encoding="utf-8") as f:
    data = json.load(f)

adapters = [
    entry for entry in data.get("adapters", [])
    if isinstance(entry, dict) and entry.get("kind") != "native_ffi"
]
adapters.append({
    "kind": "native_ffi",
    "protocol": "nebula-abi-1",
    "experimental": False,
    "platforms": [
        {
            "platform": rid,
            "path": f"native/{rid}/{lib_name}",
            "sha256": sha256,
        }
    ],
})
data["adapters"] = adapters

with open(manifest_path, "w", encoding="utf-8") as f:
    json.dump(data, f, indent=2)
    f.write("\n")
PY
    fi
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

for doc_name in INSTALL_EDK.md BETA_0_3_0.md BEGINNERS_GUIDE.md LANGUAGE_REFERENCE.md STDLIB_REFERENCE.md ARCHITECTURE_INCH_BY_INCH.md; do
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

if [ -f "$PKG_REPO_ROOT/scripts/setup.sh" ]; then
    cp "$PKG_REPO_ROOT/scripts/setup.sh" "$OUT_DIR/setup.sh"
fi

cat > "$OUT_DIR/uninstall.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd -P "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
TMP_SH="${TMPDIR:-/tmp}/era-uninstall-$$.sh"
cp "$SCRIPT_DIR/setup.sh" "$TMP_SH"
trap 'rm -f "$TMP_SH"' EXIT
bash "$TMP_SH" --uninstall --prefix "$SCRIPT_DIR" "$@"
EOF

chmod +x "$OUT_DIR/era" "$OUT_DIR/erac" "$OUT_DIR/era-lsp" "$BIN_DIR/era" "$BIN_DIR/erac" "$BIN_DIR/era-lsp"
if [ -f "$OUT_DIR/setup.sh" ]; then
    chmod +x "$OUT_DIR/setup.sh" "$OUT_DIR/uninstall.sh"
fi

if [ "$CREATE_TAR" -eq 1 ]; then
    TAR_PATH="${OUT_DIR}.tar.gz"
    tar -C "$(dirname "$OUT_DIR")" -czf "$TAR_PATH" "$(basename "$OUT_DIR")"
    echo "Created archive $TAR_PATH"
fi

echo "Packaged ERA 0.3.0 into $OUT_DIR"
