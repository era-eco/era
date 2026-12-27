#!/usr/bin/env bash
# Verify a freshly extracted Linux or macOS release outside the source tree.
set -euo pipefail

archive="${1:?Expected a release .tar.gz archive}"
work="$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/ERA package.XXXXXX")"
trap 'rm -rf "$work"' EXIT
tar -xzf "$archive" -C "$work"
bundle="$work/$(basename "$archive" .tar.gz)"
cd "$work"
unset ERA_ROOT ERA_EDK_DIR ERA_STDLIB_DIR ERA_M1_BIN_DIR ERA_COMPILER
era="$bundle/bin/era"
runtime="$bundle/bin/era-c"
source_file="$bundle/examples/program.era"
module="$work/sample program.erab"

test -x "$runtime"
"$era" build "$source_file" -o "$module"
expected="$("$runtime" run "$module")"
test "$expected" = "Gokulprasath 10"
test "$("$era" "$module")" = "$expected"
test "$("$era" run "$source_file")" = "$expected"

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
echo "Standalone native and managed checks passed for $archive"
