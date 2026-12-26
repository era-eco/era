#!/usr/bin/env bash
set -euo pipefail

MAX_STEPS="${MAX_STEPS:-500000000}"
WARMUPS="${WARMUPS:-2}"
RUNS="${RUNS:-5}"
NO_BUILD=0
ERA_C_OVERRIDE=""

while [ "$#" -gt 0 ]; do
    case "$1" in
        --max-steps)
            if [ "$#" -lt 2 ]; then
                echo "Missing value after --max-steps" >&2
                exit 2
            fi
            MAX_STEPS="$2"
            shift 2
            ;;
        --max-steps=*)
            MAX_STEPS="${1#--max-steps=}"
            shift
            ;;
        --warmups)
            if [ "$#" -lt 2 ]; then
                echo "Missing value after --warmups" >&2
                exit 2
            fi
            WARMUPS="$2"
            shift 2
            ;;
        --runs)
            if [ "$#" -lt 2 ]; then
                echo "Missing value after --runs" >&2
                exit 2
            fi
            RUNS="$2"
            shift 2
            ;;
        --era-c)
            if [ "$#" -lt 2 ]; then
                echo "Missing value after --era-c" >&2
                exit 2
            fi
            ERA_C_OVERRIDE="$2"
            shift 2
            ;;
        --no-build)
            NO_BUILD=1
            shift
            ;;
        -h|--help)
            echo "Usage: $0 [--max-steps <N>] [--warmups <N>] [--runs <N>] [--era-c <path>] [--no-build]"
            exit 0
            ;;
        *)
            echo "Unknown argument: $1" >&2
            echo "Usage: $0 [--max-steps <N>] [--warmups <N>] [--runs <N>] [--era-c <path>] [--no-build]" >&2
            exit 2
            ;;
    esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../../.." && pwd)"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$REPO_ROOT/stdlib}"

COMPILER_DLL="$REPO_ROOT/compiler/m1/bin/Release/net10.0/Era.Compiler.dll"
VM_DLL="$REPO_ROOT/vm/bin/Release/net10.0/Era.Vm.dll"
ERA_C="${ERA_C_OVERRIDE:-$REPO_ROOT/build/c-release/era-c}"
BENCH_DIR="$REPO_ROOT/benchmarks"
BENCHMARKS=(integer_loop fib30 list_growth string_ops matrix_mul gc_stress)

if [ ! -f "$VM_DLL" ] || [ ! -f "$COMPILER_DLL" ]; then
    if [ "$NO_BUILD" -eq 1 ]; then
        echo "Error: Release .NET binaries missing and --no-build was specified." >&2
        exit 1
    fi
    echo "Building Era.sln (Release)..." >&2
    dotnet build "$REPO_ROOT/Era.sln" --configuration Release >&2
fi

if [ ! -f "$COMPILER_DLL" ]; then
    COMPILER_DLL="$REPO_ROOT/tests/m1/bin/Release/net10.0/Era.Compiler.dll"
fi
if [ ! -f "$COMPILER_DLL" ] || [ ! -f "$VM_DLL" ]; then
    echo "Error: Could not locate Era.Compiler.dll or Era.Vm.dll after Release build." >&2
    exit 1
fi

if [ ! -x "$ERA_C" ]; then
    if [ "$NO_BUILD" -eq 1 ]; then
        echo "Error: era-c binary not found at $ERA_C and --no-build was specified." >&2
        exit 1
    fi
    if [ -n "$ERA_C_OVERRIDE" ]; then
        echo "Error: --era-c binary not found or not executable: $ERA_C_OVERRIDE" >&2
        exit 1
    fi
    echo "Building era-c (Release)..." >&2
    cmake -S "$REPO_ROOT/runtime/c" -B "$REPO_ROOT/build/c-release" -G Ninja \
        -DCMAKE_C_COMPILER=gcc \
        -DCMAKE_BUILD_TYPE=Release \
        -DERA_SANITIZE=OFF >&2
    cmake --build "$REPO_ROOT/build/c-release" >&2
fi

if [ ! -x "$ERA_C" ]; then
    echo "Error: era-c binary still missing or not executable: $ERA_C" >&2
    exit 1
fi

now_ns() {
    local ts
    ts="$(date +%s%N 2>/dev/null || true)"
    case "$ts" in
        ''|*[!0-9]*)
            if command -v python3 >/dev/null 2>&1; then
                python3 -c 'import time; print(time.monotonic_ns())'
            else
                printf '%s000000000\n' "$(date +%s)"
            fi
            ;;
        *)
            printf '%s\n' "$ts"
            ;;
    esac
}

median_of() {
    if [ "$#" -eq 0 ]; then
        printf '0.000\n'
        return 0
    fi
    printf '%s\n' "$@" | sort -n | awk '
        { a[NR] = $1 }
        END {
            if (NR == 0) {
                printf "0.000\n"
            } else if (NR % 2 == 1) {
                printf "%.3f\n", a[(NR + 1) / 2]
            } else {
                printf "%.3f\n", (a[NR / 2] + a[NR / 2 + 1]) / 2.0
            }
        }'
}

TMP_DIR="$(mktemp -d)"
cleanup() {
    rm -rf "$TMP_DIR"
}
trap cleanup EXIT

# Compile all benchmark workloads up front
ERAB_PATHS=()
for name in "${BENCHMARKS[@]}"; do
    src_path="$BENCH_DIR/$name.era"
    erab_path="$TMP_DIR/$name.erab"
    if [ ! -f "$src_path" ]; then
        echo "Error: benchmark source not found: $src_path" >&2
        exit 1
    fi
    dotnet "$COMPILER_DLL" "$src_path" -o "$erab_path" >/dev/null
    ERAB_PATHS+=("$erab_path")
done

# Detect whether `era-c run` supports --gc-gen
HAS_GC_GEN=0
PROBE_ERR="$TMP_DIR/gc_gen_probe.err"
if "$ERA_C" run --max-steps 1 --gc-gen "${ERAB_PATHS[0]}" >/dev/null 2>"$PROBE_ERR"; then
    HAS_GC_GEN=1
else
    if ! grep -Eqi 'unexpected argument|unknown (option|flag|argument)|unrecognized|--gc-gen' "$PROBE_ERR"; then
        if grep -Eqi 'step limit|max.?steps' "$PROBE_ERR"; then
            HAS_GC_GEN=1
        fi
    fi
fi

# Run a command WARMUPS + RUNS times and emit:
#   status|median_ms|first_line
measure_cmd() {
    local out_file="$TMP_DIR/run.out"
    local err_file="$TMP_DIR/run.err"
    local w r t0 t1 line1 expected_line1="" ms
    local times=()

    for ((w = 1; w <= WARMUPS; w++)); do
        if ! "$@" >"$out_file" 2>"$err_file"; then
            printf 'FAIL||%s\n' "$(head -n 1 "$err_file" | tr -d '\r' | tr '|' '/')"
            return 0
        fi
        line1="$(sed -n '1p' "$out_file" | tr -d '\r')"
        if [ -z "$expected_line1" ]; then
            expected_line1="$line1"
        fi
    done

    for ((r = 1; r <= RUNS; r++)); do
        t0="$(now_ns)"
        if ! "$@" >"$out_file" 2>"$err_file"; then
            printf 'FAIL||%s\n' "$(head -n 1 "$err_file" | tr -d '\r' | tr '|' '/')"
            return 0
        fi
        t1="$(now_ns)"
        line1="$(sed -n '1p' "$out_file" | tr -d '\r')"
        if [ -z "$expected_line1" ]; then
            expected_line1="$line1"
        elif [ "$line1" != "$expected_line1" ]; then
            printf 'MISMATCH||nondeterministic\n'
            return 0
        fi
        ms="$(awk -v d="$((t1 - t0))" 'BEGIN { printf "%.3f", d / 1000000.0 }')"
        times+=("$ms")
    done

    printf 'OK|%s|%s\n' "$(median_of "${times[@]}")" "$expected_line1"
}

ratio_of() {
    local num="$1"
    local den="$2"
    awk -v n="$num" -v d="$den" 'BEGIN { if (d <= 0) printf "n/a"; else printf "%.2f", n / d }'
}

echo "### ERA VM Benchmark Comparison (C# vs C)"
echo ""
echo "- **max-steps:** \`$MAX_STEPS\` | **warmups:** \`$WARMUPS\` | **runs:** \`$RUNS\`"
echo "- **C# VM:** \`dotnet vm/bin/Release/net10.0/Era.Vm.dll\`"
echo "- **C VM:** \`$ERA_C\`"
if [ "$HAS_GC_GEN" -eq 1 ]; then
    echo "- **C VM (--gc-gen):** supported"
else
    echo "- **C VM (--gc-gen):** not supported in this build (skipped)"
fi
echo ""

if [ "$HAS_GC_GEN" -eq 1 ]; then
    echo "| Workload | C# VM (ms) | C VM (ms) | C VM Output | Speedup | C VM --gc-gen (ms) | --gc-gen Output | --gc-gen Speedup |"
    echo "| --- | ---: | ---: | :---: | ---: | ---: | :---: | ---: |"
else
    echo "| Workload | C# VM (ms) | C VM (ms) | Output Match | Speedup (C# / C) |"
    echo "| --- | ---: | ---: | :---: | ---: |"
fi

c_ratios=()
gc_gen_ratios=()
had_error=0

for idx in "${!BENCHMARKS[@]}"; do
    name="${BENCHMARKS[$idx]}"
    erab_path="${ERAB_PATHS[$idx]}"

    cs_res="$(measure_cmd dotnet "$VM_DLL" --max-steps "$MAX_STEPS" "$erab_path")"
    IFS='|' read -r cs_status cs_ms cs_line1 <<<"$cs_res"

    c_res="$(measure_cmd "$ERA_C" run --max-steps "$MAX_STEPS" "$erab_path")"
    IFS='|' read -r c_status c_ms c_line1 <<<"$c_res"

    cs_cell="$cs_ms"
    if [ "$cs_status" != "OK" ]; then
        cs_cell="$cs_status"
        had_error=1
    fi

    c_cell="$c_ms"
    c_match="ERR"
    c_speedup="n/a"
    if [ "$c_status" = "OK" ] && [ "$cs_status" = "OK" ]; then
        if [ "$c_line1" = "$cs_line1" ]; then
            c_match="MATCH"
        else
            c_match="MISMATCH"
            had_error=1
        fi
        r="$(ratio_of "$cs_ms" "$c_ms")"
        c_speedup="${r}x"
        if [ "$r" != "n/a" ]; then
            c_ratios+=("$r")
        fi
    else
        c_cell="$c_status"
        had_error=1
    fi

    if [ "$HAS_GC_GEN" -eq 1 ]; then
        gen_res="$(measure_cmd "$ERA_C" run --max-steps "$MAX_STEPS" --gc-gen "$erab_path")"
        IFS='|' read -r gen_status gen_ms gen_line1 <<<"$gen_res"
        gen_cell="$gen_ms"
        gen_match="ERR"
        gen_speedup="n/a"
        if [ "$gen_status" = "OK" ] && [ "$cs_status" = "OK" ]; then
            if [ "$gen_line1" = "$cs_line1" ]; then
                gen_match="MATCH"
            else
                gen_match="MISMATCH"
                had_error=1
            fi
            gr="$(ratio_of "$cs_ms" "$gen_ms")"
            gen_speedup="${gr}x"
            if [ "$gr" != "n/a" ]; then
                gc_gen_ratios+=("$gr")
            fi
        else
            gen_cell="$gen_status"
            had_error=1
        fi
        printf '| `%s` | %s | %s | %s | %s | %s | %s | %s |\n' \
            "$name" "$cs_cell" "$c_cell" "$c_match" "$c_speedup" "$gen_cell" "$gen_match" "$gen_speedup"
    else
        printf '| `%s` | %s | %s | %s | %s |\n' \
            "$name" "$cs_cell" "$c_cell" "$c_match" "$c_speedup"
    fi
done

echo ""
if [ "${#c_ratios[@]}" -gt 0 ]; then
    c_med="$(median_of "${c_ratios[@]}")"
    c_target="$(awk -v m="$c_med" 'BEGIN { if (m >= 5.0) print "PASS"; else print "BELOW TARGET" }')"
    echo "- **C VM median speedup:** \`${c_med}x\` (P3 target >= 5.00x: **$c_target**)"
else
    echo "- **C VM median speedup:** n/a (no successful workload pairs)"
fi

if [ "$HAS_GC_GEN" -eq 1 ]; then
    if [ "${#gc_gen_ratios[@]}" -gt 0 ]; then
        gen_med="$(median_of "${gc_gen_ratios[@]}")"
        gen_target="$(awk -v m="$gen_med" 'BEGIN { if (m >= 5.0) print "PASS"; else print "BELOW TARGET" }')"
        echo "- **C VM --gc-gen median speedup:** \`${gen_med}x\` (P3 target >= 5.00x: **$gen_target**)"
    else
        echo "- **C VM --gc-gen median speedup:** n/a (no successful workload pairs)"
    fi
fi

if [ "$had_error" -ne 0 ]; then
    exit 1
fi
