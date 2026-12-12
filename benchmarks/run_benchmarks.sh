#!/usr/bin/env bash
set -euo pipefail

MAX_STEPS="${MAX_STEPS:-500000000}"
WARMUPS="${WARMUPS:-3}"
RUNS="${RUNS:-7}"
NO_BUILD=0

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
        --no-build)
            NO_BUILD=1
            shift
            ;;
        *)
            echo "Unknown argument: $1" >&2
            echo "Usage: $0 [--max-steps <N>] [--warmups <N>] [--runs <N>] [--no-build]" >&2
            exit 2
            ;;
    esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
export ERA_STDLIB_DIR="${ERA_STDLIB_DIR:-$REPO_ROOT/stdlib}"

if [ "$NO_BUILD" -eq 0 ]; then
    dotnet build "$REPO_ROOT/Era.sln" --configuration Release
fi

resolve_dll() {
    local primary="$1"
    local secondary="$2"
    if [ -f "$primary" ]; then
        printf '%s\n' "$primary"
        return 0
    fi
    if [ -f "$secondary" ]; then
        printf '%s\n' "$secondary"
        return 0
    fi
    return 1
}

COMPILER_DLL="$(resolve_dll \
    "$REPO_ROOT/compiler/m1/bin/Release/net10.0/Era.Compiler.dll" \
    "$REPO_ROOT/tests/m1/bin/Release/net10.0/Era.Compiler.dll")" || {
    echo "Could not locate Era.Compiler.dll after Release build." >&2
    exit 1
}

VM_DLL="$(resolve_dll \
    "$REPO_ROOT/vm/bin/Release/net10.0/Era.Vm.dll" \
    "$REPO_ROOT/tests/m1/bin/Release/net10.0/Era.Vm.dll")" || {
    echo "Could not locate Era.Vm.dll after Release build." >&2
    exit 1
}

now_ns() {
    local ts
    ts="$(date +%s%N 2>/dev/null || true)"
    if [[ "$ts" =~ ^[0-9]+$ ]]; then
        printf '%s\n' "$ts"
    elif command -v python3 >/dev/null 2>&1; then
        python3 -c 'import time; print(time.monotonic_ns())'
    else
        printf '%s000000000\n' "$(date +%s)"
    fi
}

median_of() {
    printf '%s\n' "$@" | sort -n | awk '{ a[NR] = $1 } END { print a[int((NR + 1) / 2)] }'
}

TMP_DIR="$(mktemp -d)"
cleanup() {
    rm -rf "$TMP_DIR"
}
trap cleanup EXIT

CPU_INFO="unknown"
if [ -r /proc/cpuinfo ]; then
    CPU_INFO="$(awk -F: '/model name/ { gsub(/^[ \t]+/, "", $2); print $2; exit }' /proc/cpuinfo)"
fi
OS_INFO="$(uname -srmo 2>/dev/null || uname -a)"
DOTNET_VER="$(dotnet --version)"

echo "=== ERA M0 Benchmark Suite (Linux) ==="
echo "RepoRoot: $REPO_ROOT"
echo "CPU: $CPU_INFO"
echo "OS: $OS_INFO"
echo ".NET SDK: $DOTNET_VER"
echo "Compiler: dotnet $COMPILER_DLL"
echo "VM: dotnet $VM_DLL --max-steps $MAX_STEPS"
echo "Method: compile once, $WARMUPS warm-ups + $RUNS measured runs"
echo ""

BENCHMARKS=(integer_loop fib30 list_growth string_ops matrix_mul gc_stress)

for name in "${BENCHMARKS[@]}"; do
    src_path="$SCRIPT_DIR/$name.era"
    erab_path="$TMP_DIR/$name.erab"

    dotnet "$COMPILER_DLL" "$src_path" -o "$erab_path"

    expected_line1=""
    for ((w = 1; w <= WARMUPS; w++)); do
        out="$(dotnet "$VM_DLL" --max-steps "$MAX_STEPS" "$erab_path")"
        line1="$(printf '%s\n' "$out" | sed -n '1p' | tr -d '\r')"
        line2="$(printf '%s\n' "$out" | sed -n '2p' | tr -d '\r')"
        if [ -z "$line1" ] || [ -z "$line2" ]; then
            echo "Expected 2 output lines from $name warm-up $w" >&2
            exit 1
        fi
        if [ -z "$expected_line1" ]; then
            expected_line1="$line1"
        elif [ "$line1" != "$expected_line1" ]; then
            echo "Non-deterministic output in $name warm-up $w: expected $expected_line1, got $line1" >&2
            exit 1
        fi
    done

    internal_runs=()
    wall_runs_ms=()
    for ((r = 1; r <= RUNS; r++)); do
        t0="$(now_ns)"
        out="$(dotnet "$VM_DLL" --max-steps "$MAX_STEPS" "$erab_path")"
        t1="$(now_ns)"

        line1="$(printf '%s\n' "$out" | sed -n '1p' | tr -d '\r')"
        line2="$(printf '%s\n' "$out" | sed -n '2p' | tr -d '\r')"
        if [ -z "$line1" ] || [ -z "$line2" ]; then
            echo "Expected 2 output lines from $name run $r" >&2
            exit 1
        fi
        if [ -z "$expected_line1" ]; then
            expected_line1="$line1"
        elif [ "$line1" != "$expected_line1" ]; then
            echo "Non-deterministic output in $name run $r: expected $expected_line1, got $line1" >&2
            exit 1
        fi

        wall_ms="$(awk -v d="$((t1 - t0))" 'BEGIN { printf "%.3f", d / 1000000.0 }')"
        internal_runs+=("$line2")
        wall_runs_ms+=("$wall_ms")
    done

    internal_median="$(median_of "${internal_runs[@]}")"
    wall_median="$(median_of "${wall_runs_ms[@]}")"

    echo "[$name] line1=$expected_line1 | internal_median=${internal_median} us | wall_median=${wall_median} ms"
    echo "  raw internal (us): ${internal_runs[*]}"
    echo "  raw wall (ms):     ${wall_runs_ms[*]}"
done
