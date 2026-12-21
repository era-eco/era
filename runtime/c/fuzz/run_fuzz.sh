#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RUNTIME_C_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"

MINUTES=10
CORPUS_DIR="$RUNTIME_C_DIR/corpus/good"
OUT_DIR="$SCRIPT_DIR/out"

while [ "$#" -gt 0 ]; do
    case "$1" in
        --minutes)
            MINUTES="$2"
            shift 2
            ;;
        --corpus)
            CORPUS_DIR="$2"
            shift 2
            ;;
        --out)
            OUT_DIR="$2"
            shift 2
            ;;
        -h|--help)
            echo "Usage: $0 [--minutes N] [--corpus DIR] [--out DIR]"
            exit 0
            ;;
        *)
            echo "Unknown argument: $1" >&2
            exit 2
            ;;
    esac
done

if ! [[ "$MINUTES" =~ ^[0-9]+$ ]] || [ "$MINUTES" -lt 1 ]; then
    echo "Error: --minutes must be a positive integer (got '$MINUTES')" >&2
    exit 2
fi

if [ ! -d "$CORPUS_DIR" ]; then
    echo "Error: seed corpus directory not found: $CORPUS_DIR" >&2
    exit 2
fi

if ! command -v afl-fuzz >/dev/null 2>&1; then
    echo "Error: afl-fuzz not found in PATH. Install afl++ first." >&2
    exit 1
fi

# Pick AFL++ compiler wrapper (prefer GCC-based afl-gcc-fast / afl-gcc)
AFL_CC=""
for cand in afl-gcc-fast afl-gcc afl-cc afl-clang-fast; do
    if command -v "$cand" >/dev/null 2>&1; then
        AFL_CC="$cand"
        break
    fi
done
if [ -z "$AFL_CC" ]; then
    echo "Error: no AFL++ compiler wrapper found (checked afl-gcc-fast, afl-gcc, afl-cc, afl-clang-fast)." >&2
    exit 1
fi

DURATION_SECS=$((MINUTES * 60))
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

SEED_DIR="$WORK_DIR/seeds"
mkdir -p "$SEED_DIR"
SEED_COUNT=0
for f in "$CORPUS_DIR"/*.erab; do
    [ -f "$f" ] || continue
    SZ=$(wc -c < "$f")
    if [ "$SZ" -gt 0 ] && [ "$SZ" -le 1048576 ]; then
        cp "$f" "$SEED_DIR/"
        SEED_COUNT=$((SEED_COUNT + 1))
    fi
done

if [ "$SEED_COUNT" -eq 0 ]; then
    echo "Error: no usable .erab seed files found in $CORPUS_DIR" >&2
    exit 1
fi

echo "=== ERA C Loader AFL++ Fuzzing ==="
echo "Compiler:    $AFL_CC"
echo "Duration:    ${MINUTES} minute(s) (${DURATION_SECS}s)"
echo "Seed corpus: $SEED_COUNT file(s) from $CORPUS_DIR"
echo "Output dir:  $OUT_DIR"

# Collect library sources (all runtime/c/src/*.c except era_c.c)
LIB_SRCS=()
for src in "$RUNTIME_C_DIR"/src/*.c; do
    base="$(basename "$src")"
    if [ "$base" != "era_c.c" ]; then
        LIB_SRCS+=("$src")
    fi
done

if [ "${#LIB_SRCS[@]}" -eq 0 ]; then
    echo "Error: no C runtime library sources found under $RUNTIME_C_DIR/src/" >&2
    exit 1
fi

FUZZ_BIN="$WORK_DIR/fuzz_validate"
PERSISTENT_MODE=0

# Build with ASan + UBSan enabled under AFL++ so any memory safety or UB bug triggers a crash.
export AFL_USE_ASAN=1
export AFL_USE_UBSAN=1
export ASAN_OPTIONS="abort_on_error=1:symbolize=0:detect_leaks=0:allocator_may_return_null=1"
export UBSAN_OPTIONS="abort_on_error=1:halt_on_error=1"

# Try persistent shared-memory mode first; fall back cleanly to file-argument mode if unsupported.
if "$AFL_CC" -std=c11 -Wall -Wextra -Werror -O2 -g \
    -DERA_AFL_PERSISTENT \
    -I"$RUNTIME_C_DIR/include" -I"$RUNTIME_C_DIR/src" \
    "$SCRIPT_DIR/fuzz_validate.c" "${LIB_SRCS[@]}" \
    -o "$FUZZ_BIN" 2>"$WORK_DIR/build_persistent.err"; then
    if [ "$("$FUZZ_BIN" --mode 2>/dev/null || true)" = "persistent" ]; then
        PERSISTENT_MODE=1
    fi
fi

if [ "$PERSISTENT_MODE" -eq 0 ]; then
    echo "Persistent shared-memory mode unavailable with $AFL_CC; building standard AFL++ file-mode harness."
    "$AFL_CC" -std=c11 -Wall -Wextra -Werror -O2 -g \
        -I"$RUNTIME_C_DIR/include" -I"$RUNTIME_C_DIR/src" \
        "$SCRIPT_DIR/fuzz_validate.c" "${LIB_SRCS[@]}" \
        -o "$FUZZ_BIN"
else
    echo "Built persistent-mode AFL++ harness with ASan+UBSan."
fi

# Quick sanity check on one seed before launching afl-fuzz
FIRST_SEED="$(find "$SEED_DIR" -maxdepth 1 -name '*.erab' | sort | head -n 1)"
"$FUZZ_BIN" "$FIRST_SEED"

rm -rf "$OUT_DIR"
mkdir -p "$OUT_DIR/afl" "$OUT_DIR/crashes"

export AFL_SKIP_CPUFREQ=1
export AFL_I_DONT_CARE_ABOUT_MISSING_CRASHES=1
export AFL_NO_UI=1
export AFL_NO_AFFINITY=1

DICT_ARGS=()
if [ -f "$SCRIPT_DIR/erab.dict" ]; then
    DICT_ARGS=(-x "$SCRIPT_DIR/erab.dict")
fi

TARGET_ARGS=("$FUZZ_BIN")
if [ "$PERSISTENT_MODE" -eq 0 ]; then
    TARGET_ARGS+=("@@")
fi

echo "Starting afl-fuzz..."
set +e
afl-fuzz \
    -i "$SEED_DIR" \
    -o "$OUT_DIR/afl" \
    "${DICT_ARGS[@]}" \
    -V "$DURATION_SECS" \
    -m none \
    -t 1000+ \
    -- "${TARGET_ARGS[@]}"
AFL_EXIT=$?
set -e

STATS_FILE="$OUT_DIR/afl/default/fuzzer_stats"
if [ ! -f "$STATS_FILE" ]; then
    echo "Error: afl-fuzz exited with code $AFL_EXIT and produced no fuzzer_stats." >&2
    exit 1
fi

echo ""
echo "=== AFL++ fuzzer_stats ==="
cat "$STATS_FILE"

EXECS_DONE=$(awk -F': ' '/^execs_done/ {print $2}' "$STATS_FILE" | tr -d ' ')
SAVED_CRASHES=$(awk -F': ' '/^saved_crashes/ {print $2}' "$STATS_FILE" | tr -d ' ')
SAVED_HANGS=$(awk -F': ' '/^saved_hangs/ {print $2}' "$STATS_FILE" | tr -d ' ')

echo ""
echo "=== Fuzz Summary ==="
echo "execs_done:    ${EXECS_DONE:-0}"
echo "saved_crashes: ${SAVED_CRASHES:-0}"
echo "saved_hangs:   ${SAVED_HANGS:-0}"

# Collect any crashes and reproduce with a symbolized ASan+UBSan era-c build
CRASH_DIR="$OUT_DIR/afl/default/crashes"
CRASH_FOUND=0
if [ -d "$CRASH_DIR" ]; then
    shopt -s nullglob
    CRASH_FILES=("$CRASH_DIR"/id:*)
    shopt -u nullglob
    CRASH_FOUND="${#CRASH_FILES[@]}"
    if [ "$CRASH_FOUND" -gt 0 ]; then
        echo "Found $CRASH_FOUND crash(es)! Collecting into $OUT_DIR/crashes/"
        REPRO_BIN="$WORK_DIR/era-c-asan"
        gcc -std=c11 -Wall -Wextra -Werror -O1 -g -fsanitize=address,undefined -fno-omit-frame-pointer \
            -I"$RUNTIME_C_DIR/include" -I"$RUNTIME_C_DIR/src" \
            "$RUNTIME_C_DIR/src/era_c.c" "${LIB_SRCS[@]}" \
            -o "$REPRO_BIN" || true

        for cf in "${CRASH_FILES[@]}"; do
            cname="$(basename "$cf")"
            cp "$cf" "$OUT_DIR/crashes/$cname"
            if [ -x "$REPRO_BIN" ]; then
                ASAN_OPTIONS="symbolize=1:detect_leaks=0" UBSAN_OPTIONS="print_stacktrace=1" \
                    "$REPRO_BIN" validate "$cf" >"$OUT_DIR/crashes/$cname.repro.txt" 2>&1 || true
            fi
        done
    fi
fi

if [ "$CRASH_FOUND" -gt 0 ] || [ "${SAVED_CRASHES:-0}" -gt 0 ]; then
    echo "FAIL: AFL++ found $CRASH_FOUND crash(es). Saved in $OUT_DIR/crashes/." >&2
    exit 1
fi

if [ "${EXECS_DONE:-0}" -eq 0 ]; then
    echo "FAIL: AFL++ completed 0 executions." >&2
    exit 1
fi

echo "PASS: 0 crashes found across ${EXECS_DONE} executions."
exit 0
