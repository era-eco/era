#!/usr/bin/env bash
# Verify a freshly extracted Linux or macOS release outside the source tree.
set -euo pipefail

archive="${1:?Expected a release .tar.gz archive}"
script_dir="$(cd "$(dirname "$0")" && pwd)"
work="$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/ERA package.XXXXXX")"
trap 'rm -rf "$work"' EXIT
tar -xzf "$archive" -C "$work"
bundle="$work/$(basename "$archive" .tar.gz)"
cd "$work"
unset ERA_ROOT ERA_EDK_DIR ERA_STDLIB_DIR ERA_M1_BIN_DIR ERA_COMPILER
export ERA_COSMOS_HOME="$work/cosmos-home"
era="$bundle/bin/era"
runtime="$bundle/bin/era-c"
source_file="$bundle/examples/program.era"
module="$work/sample program.erab"

test -s "$bundle/docs/BETA_0_3_0.md"
test -x "$runtime"
"$era" build "$source_file" -o "$module"
expected="$("$runtime" run "$module")"
test "$expected" = "Gokulprasath 10"
test "$("$era" "$module")" = "$expected"
test "$("$era" run "$source_file")" = "$expected"

# Run outside the checkout using only the extracted library and EDK.
cp "$script_dir/verify-beta.era" "$work/verify-beta.era"
"$era" sdk > sdk.txt
grep -Fq 'Bytecode ABI: .erab v1.7' sdk.txt
grep -Fq '  - graph' sdk.txt
test "$("$era" run "$work/verify-beta.era")" = "3 2 0 src/main.era"

# Disable execute permission only in this disposable extraction. Both kinds
# of input must reach the native binary and fail once, without a managed retry.
chmod a-x "$runtime"
for input in "$module" "$source_file"; do
    if "$era" run "$input" >program.out 2>program.err; then
        echo "Expected a native launch failure for $input" >&2
        exit 1
    fi
    test ! -s program.out
    grep -Fq 'could not start bundled era-c' program.err
done

# The profiler and Cosmos policy checks are provided by the managed VM.
test "$("$era" --profile "$module" 2>profile.log)" = "$expected"
grep -Fq '[era profile]' profile.log
test "$("$era" --frozen "$module")" = "$expected"
chmod 755 "$runtime"

if "$era" run --max-steps=1 "$module" >limit.out 2>limit.err; then
    echo "Expected the native step limit to stop the program" >&2
    exit 1
fi
test ! -s limit.out
test -s limit.err
printf '%s\n' 'use System' 'type Main { function main { System.exit(23); } }' >exit.era
status=0
"$era" run exit.era || status=$?
test "$status" = 23

# Check 1: Offline OpenBLAS bundling and SHA-256 tamper rejection
if [ -d "$bundle/nebulae/num.numpy/native" ]; then
    test -f "$bundle/THIRD_PARTY_NOTICES.txt"
    mkdir -p "$work/proj"
    (
        cd "$work/proj"
        "$era" load numpy
        out="$(LD_LIBRARY_PATH= DYLD_LIBRARY_PATH= "$era" run "$bundle/examples/nebula_openblas.era")"
        expected_blas="OpenBLAS/LAPACK: true | dot: 32 | scale: 2 4 6 | mean: 2 | solve: 1 3"
        if [ "$out" != "$expected_blas" ]; then
            echo "Unexpected nebula_openblas.era output: '$out' (expected '$expected_blas')" >&2
            exit 1
        fi
        installed_lib="$(find "$ERA_COSMOS_HOME/store/num.numpy/1.0.0/native" -type f \( -name 'libera_num_numpy.so' -o -name 'libera_num_numpy.dylib' \) | head -n 1)"
        if [ -z "$installed_lib" ] || [ ! -f "$installed_lib" ]; then
            echo "Could not locate installed native library under $ERA_COSMOS_HOME/store/num.numpy/1.0.0/native" >&2
            exit 1
        fi
        chmod u+w "$installed_lib"
        printf '\xff' | dd of="$installed_lib" bs=1 seek=0 conv=notrunc 2>/dev/null
        if "$era" run "$bundle/examples/nebula_openblas.era" >"$work/tamper.out" 2>"$work/tamper.err"; then
            echo "Expected tampered native library to be rejected" >&2
            exit 1
        fi
        test ! -s "$work/tamper.out"
        if ! grep -Fq 'SHA-256 mismatch' "$work/tamper.err"; then
            echo "Expected 'SHA-256 mismatch' in stderr for tampered library, got:" >&2
            cat "$work/tamper.err" >&2
            exit 1
        fi
    )
    echo "Offline OpenBLAS and tamper rejection checks passed"
fi

# Check 2: Exact 5-case cross-OS beginner diagnostic parity inside standalone bundle
if [ -d "$bundle/examples/trial/errors" ]; then
    mkdir -p "$work/diag"
    cp -R "$bundle/examples/trial/errors/." "$work/diag/"
    (
        cd "$work/diag"
        for err_file in index.era divide.era modulo.era null.era parse.era; do
            native_rc=0
            "$era" run "$work/diag/$err_file" >"$work/diag_native.out" 2>"$work/diag_native.err" || native_rc=$?
            if [ "$native_rc" -eq 0 ]; then
                echo "Expected non-zero exit from native era-c for $err_file" >&2
                exit 1
            fi
            test ! -s "$work/diag_native.out"

            managed_rc=0
            "$era" run --profile "$work/diag/$err_file" >"$work/diag_managed.out" 2>"$work/diag_managed.err" || managed_rc=$?
            if [ "$managed_rc" -eq 0 ]; then
                echo "Expected non-zero exit from managed Era.Vm for $err_file" >&2
                exit 1
            fi
            test ! -s "$work/diag_managed.out"

            python3 - "$work/diag_native.err" "$work/diag_managed.err" "$work" "$bundle" "$err_file" <<'PY'
import difflib
import sys

native_path, managed_path, work_dir, bundle_dir, err_file = sys.argv[1:6]

def normalize(text, strip_profile):
    text = text.replace("\r\n", "\n").replace("\r", "\n")
    lines = text.splitlines(keepends=True)
    if strip_profile:
        lines = [ln for ln in lines if not ln.startswith("[era profile]")]
    joined = "".join(lines)
    joined = joined.replace(bundle_dir, "<BUNDLE>")
    joined = joined.replace(work_dir, "<WORK>")
    joined = joined.replace("\\", "/")
    return joined

with open(native_path, "r", encoding="utf-8", errors="replace") as f:
    native_norm = normalize(f.read(), False)
with open(managed_path, "r", encoding="utf-8", errors="replace") as f:
    managed_norm = normalize(f.read(), True)

if native_norm != managed_norm:
    sys.stderr.write(f"Diagnostic parity mismatch for {err_file}:\n")
    diff = difflib.unified_diff(
        native_norm.splitlines(keepends=True),
        managed_norm.splitlines(keepends=True),
        fromfile=f"native/{err_file}",
        tofile=f"managed/{err_file}",
    )
    sys.stderr.writelines(diff)
    sys.exit(1)
PY
        done
    )
    echo "5/5 beginner diagnostic parity checks passed"
fi

# Check 3: Share the exact report and rejection fixtures with Windows release CI.
pwsh -NoProfile -File "$script_dir/verify-trial.ps1" -Bundle "$bundle" -WorkDir "$work/trial"

# Check 4: One-step setup.sh & uninstall.sh smoke test
test -x "$bundle/setup.sh"
test -x "$bundle/uninstall.sh"
ERA_SETUP_RC_FILE="$work/test_zshrc" "$bundle/setup.sh" --prefix "$work/installed-era" --yes >/dev/null
test -x "$work/installed-era/bin/era"
grep -Fq "$work/installed-era/bin" "$work/test_zshrc"
"$work/installed-era/bin/era" run "$work/installed-era/examples/hello_era.era" >/dev/null
ERA_SETUP_RC_FILE="$work/test_zshrc" "$work/installed-era/uninstall.sh" --yes >/dev/null
test ! -d "$work/installed-era"
if grep -Fq "ERA setup" "$work/test_zshrc"; then
    echo "Expected ERA setup block to be removed from RC file on uninstall" >&2
    exit 1
fi
echo "One-step setup.sh and uninstall.sh checks passed"

echo "Standalone native and managed checks passed for $archive"
