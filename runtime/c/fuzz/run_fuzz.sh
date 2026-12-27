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

FIRST_SEED="$(find "$SEED_DIR" -maxdepth 1 -name '*.erab' | sort | head -n 1)"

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
AFL_CC=""

# Build with ASan + UBSan enabled under AFL++ so any memory safety or UB bug triggers a crash.
export AFL_USE_ASAN=1
export AFL_USE_UBSAN=1
export ASAN_OPTIONS="abort_on_error=1:symbolize=0:detect_leaks=0:allocator_may_return_null=1"
export UBSAN_OPTIONS="abort_on_error=1:halt_on_error=1"

# Pass 1: try persistent shared-memory mode across available AFL++ compiler wrappers.
for cand in afl-gcc-fast afl-clang-fast afl-cc; do
    if ! command -v "$cand" >/dev/null 2>&1; then
        continue
    fi
    rm -f "$FUZZ_BIN"
    if "$cand" -std=c11 -Wall -Wextra -Werror -O2 -g \
        -DERA_AFL_PERSISTENT \
        -I"$RUNTIME_C_DIR/include" -I"$RUNTIME_C_DIR/src" \
        "$SCRIPT_DIR/fuzz_validate.c" "${LIB_SRCS[@]}" \
        -lm -pthread \
        -o "$FUZZ_BIN" 2>"$WORK_DIR/build_${cand}_persistent.err"; then
        if [ "$("$FUZZ_BIN" --mode 2>/dev/null || true)" = "persistent" ] && \
           "$FUZZ_BIN" "$FIRST_SEED" >/dev/null 2>&1; then
            AFL_CC="$cand"
            PERSISTENT_MODE=1
            break
        fi
    fi
done

# Pass 2: standard file-mode fallback across available AFL++ compiler wrappers.
if [ "$PERSISTENT_MODE" -eq 0 ]; then
    for cand in afl-gcc-fast afl-gcc afl-cc afl-clang-fast; do
        if ! command -v "$cand" >/dev/null 2>&1; then
            continue
        fi
        rm -f "$FUZZ_BIN"
        if "$cand" -std=c11 -Wall -Wextra -Werror -O2 -g \
            -I"$RUNTIME_C_DIR/include" -I"$RUNTIME_C_DIR/src" \
            "$SCRIPT_DIR/fuzz_validate.c" "${LIB_SRCS[@]}" \
            -lm -pthread \
            -o "$FUZZ_BIN" 2>"$WORK_DIR/build_${cand}_file.err"; then
            if "$FUZZ_BIN" "$FIRST_SEED" >/dev/null 2>&1; then
                AFL_CC="$cand"
                break
            fi
        fi
    done
fi

if [ -z "$AFL_CC" ]; then
    echo "Error: failed to build working AFL++ harness with any compiler wrapper." >&2
    for errf in "$WORK_DIR"/build_*.err; do
        [ -f "$errf" ] || continue
        echo "--- $(basename "$errf") ---" >&2
        cat "$errf" >&2
    done
    exit 1
fi

MODE_LABEL="file"
if [ "$PERSISTENT_MODE" -eq 1 ]; then
    MODE_LABEL="persistent"
fi

echo "=== ERA C Loader AFL++ Fuzzing ==="
echo "Compiler:    $AFL_CC"
echo "Mode:        $MODE_LABEL (ASan+UBSan)"
echo "Duration:    ${MINUTES} minute(s) (${DURATION_SECS}s)"
echo "Seed corpus: $SEED_COUNT file(s) from $CORPUS_DIR"
echo "Output dir:  $OUT_DIR"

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
            -lm -pthread \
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
