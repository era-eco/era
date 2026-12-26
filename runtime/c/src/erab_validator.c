#include "era/erab.h"
#include "erab_limits.h"

#include <inttypes.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/* Internal register kind matches ErabValueKind (ObjectRef=2, Bool=3). */
typedef uint8_t RegValueKind;
#define REG_VOID       ((RegValueKind)0u)
#define REG_NUMBER     ((RegValueKind)1u)
#define REG_OBJECT_REF ((RegValueKind)2u)
#define REG_BOOL       ((RegValueKind)3u)
#define REG_INT32      ((RegValueKind)4u)
#define REG_INT64      ((RegValueKind)5u)
#define REG_FLOAT32    ((RegValueKind)6u)

/* Native syscall descriptor table matching bytecode/NativeSyscalls.cs (IDs 0..84). */
#define ERA_SYSCALL_STR_FROM_CHAR 78u
#define ERA_SYSCALL_NEBULA_OPEN   79u
#define ERA_SYSCALL_COUNT         85u

typedef struct NativeSyscallDesc {
    uint16_t id;
    uint8_t  return_kind;
    uint8_t  param_count;
    uint8_t  param_kinds[4];
} NativeSyscallDesc;

static const NativeSyscallDesc k_native_syscalls[ERA_SYSCALL_COUNT] = {
    /* 0..31: Milestone 4 (v1.2) */
    {  0u, ERA_RET_VOID,       1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    {  1u, ERA_RET_NUMBER,     0u, { 0u, 0u, 0u, 0u } },
    {  2u, ERA_RET_NUMBER,     0u, { 0u, 0u, 0u, 0u } },
    {  3u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    {  4u, ERA_RET_NUMBER,     0u, { 0u, 0u, 0u, 0u } },
    {  5u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    {  6u, ERA_RET_VOID,       1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    {  7u, ERA_RET_OBJECT_REF, 0u, { 0u, 0u, 0u, 0u } },
    {  8u, ERA_RET_NUMBER,     0u, { 0u, 0u, 0u, 0u } },
    {  9u, ERA_RET_VOID,       1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 10u, ERA_RET_BOOL,       1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 11u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 12u, ERA_RET_VOID,       2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 13u, ERA_RET_VOID,       2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 14u, ERA_RET_BOOL,       1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 15u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 16u, ERA_RET_VOID,       2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 17u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 18u, ERA_RET_NUMBER,     2u, { ERA_VAL_NUMBER, ERA_VAL_NUMBER, 0u, 0u } },
    { 19u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 20u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 21u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 22u, ERA_RET_NUMBER,     2u, { ERA_VAL_NUMBER, ERA_VAL_NUMBER, 0u, 0u } },
    { 23u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 24u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 25u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 26u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 27u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 28u, ERA_RET_NUMBER,     0u, { 0u, 0u, 0u, 0u } },
    { 29u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 30u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 31u, ERA_RET_OBJECT_REF, 2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },

    /* 32..63: v1.3 expanded syscalls */
    { 32u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_INT32, 0u, 0u, 0u } },
    { 33u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_INT64, 0u, 0u, 0u } },
    { 34u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_FLOAT32, 0u, 0u, 0u } },
    { 35u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_BOOL, 0u, 0u, 0u } },
    { 36u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 37u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 38u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 39u, ERA_RET_OBJECT_REF, 3u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u } },
    { 40u, ERA_RET_INT32,      2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 41u, ERA_RET_INT32,      2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 42u, ERA_RET_OBJECT_REF, 2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 43u, ERA_RET_INT64,      1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 44u, ERA_RET_BOOL,       1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 45u, ERA_RET_NUMBER,     1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 46u, ERA_RET_BOOL,       1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 47u, ERA_RET_VOID,       2u, { ERA_VAL_OBJECT_REF, ERA_VAL_INT32, 0u, 0u } },
    { 48u, ERA_RET_VOID,       1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 49u, ERA_RET_VOID,       1u, { ERA_VAL_INT64, 0u, 0u, 0u } },
    { 50u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_INT64, 0u, 0u, 0u } },
    { 51u, ERA_RET_INT32,      2u, { ERA_VAL_INT64, ERA_VAL_INT32, 0u, 0u } },
    { 52u, ERA_RET_BOOL,       1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 53u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 54u, ERA_RET_VOID,       1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 55u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 56u, ERA_RET_NUMBER,     2u, { ERA_VAL_NUMBER, ERA_VAL_NUMBER, 0u, 0u } },
    { 57u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 58u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 59u, ERA_RET_NUMBER,     1u, { ERA_VAL_NUMBER, 0u, 0u, 0u } },
    { 60u, ERA_RET_INT64,      0u, { 0u, 0u, 0u, 0u } },
    { 61u, ERA_RET_INT64,      0u, { 0u, 0u, 0u, 0u } },
    { 62u, ERA_RET_INT32,      1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 63u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_INT64, 0u, 0u, 0u } },

    /* 64..77: v0.3.0 EDK core syscalls (gated by v1.3 in ErabValidator.cs) */
    { 64u, ERA_RET_BOOL,       2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 65u, ERA_RET_OBJECT_REF, 2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 66u, ERA_RET_OBJECT_REF, 3u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u } },
    { 67u, ERA_RET_OBJECT_REF, 2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 68u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 69u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 70u, ERA_RET_OBJECT_REF, 2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 71u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 72u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 73u, ERA_RET_OBJECT_REF, 0u, { 0u, 0u, 0u, 0u } },
    { 74u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_INT32, 0u, 0u, 0u } },
    { 75u, ERA_RET_OBJECT_REF, 2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 76u, ERA_RET_INT32,      2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 77u, ERA_RET_INT32,      1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },

    /* 78: v1.4 char support */
    { 78u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_INT32, 0u, 0u, 0u } },

    /* 79..84: v1.5 generic Nebula bridge syscalls */
    { 79u, ERA_RET_INT64,      2u, { ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u, 0u } },
    { 80u, ERA_RET_OBJECT_REF, 3u, { ERA_VAL_INT64, ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, 0u } },
    { 81u, ERA_RET_OBJECT_REF, 4u, { ERA_VAL_INT64, ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF, ERA_VAL_OBJECT_REF } },
    { 82u, ERA_RET_VOID,       1u, { ERA_VAL_INT64, 0u, 0u, 0u } },
    { 83u, ERA_RET_OBJECT_REF, 1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } },
    { 84u, ERA_RET_BOOL,       1u, { ERA_VAL_OBJECT_REF, 0u, 0u, 0u } }
};

void era_validation_result_init(EraValidationResult *res) {
    if (res == NULL) {
        return;
    }
    res->diagnostics = NULL;
    res->count = 0u;
    res->capacity = 0u;
}

void era_validation_result_free(EraValidationResult *res) {
    if (res == NULL) {
        return;
    }
    free(res->diagnostics);
    res->diagnostics = NULL;
    res->count = 0u;
    res->capacity = 0u;
}

typedef struct DiagCollector {
    EraValidationResult *res;
    bool                 has_error;
} DiagCollector;

static bool diag_full(const DiagCollector *dc) {
    if (dc->res == NULL) {
        return false;
    }
    return dc->res->count >= ERA_LIMIT_MAX_DIAGNOSTICS;
}

static void add_diagnostic(
    DiagCollector *dc,
    const char    *code,
    int32_t        func_index,
    int32_t        instr_ip,
    const char    *fmt,
    ...)
{
    dc->has_error = true;
    if (dc->res == NULL) {
        return;
    }
    EraValidationResult *res = dc->res;
    if (res->count >= ERA_LIMIT_MAX_DIAGNOSTICS) {
        return;
    }

    for (uint32_t i = 0u; i < res->count; i++) {
        const EraValidationDiagnostic *existing = &res->diagnostics[i];
        if (existing->function_index == func_index &&
            existing->instruction_ip == instr_ip &&
            strcmp(existing->code, code) == 0) {
            return;
        }
    }

    if (res->count == res->capacity) {
        uint32_t next_cap = (res->capacity == 0u) ? 16u : res->capacity * 2u;
        if (next_cap > ERA_LIMIT_MAX_DIAGNOSTICS) {
            next_cap = ERA_LIMIT_MAX_DIAGNOSTICS;
        }
        EraValidationDiagnostic *grown = (EraValidationDiagnostic *)realloc(
            res->diagnostics,
            (size_t)next_cap * sizeof(EraValidationDiagnostic));
        if (grown == NULL) {
            return;
        }
        res->diagnostics = grown;
        res->capacity = next_cap;
    }

    EraValidationDiagnostic *d = &res->diagnostics[res->count++];
    snprintf(d->code, sizeof(d->code), "%s", code != NULL ? code : "");
    va_list args;
    va_start(args, fmt);
    vsnprintf(d->message, sizeof(d->message), fmt != NULL ? fmt : "", args);
    va_end(args);
    d->message[sizeof(d->message) - 1u] = '\0';
    d->function_index = func_index;
    d->instruction_ip = instr_ip;
}

/* O(1) open-addressing hash set for byte slices (handles embedded NUL bytes). */
typedef struct ByteSliceSlot {
    const uint8_t *ptr;
    uint32_t       len;
    bool           occupied;
} ByteSliceSlot;

typedef struct ByteSliceSet {
    ByteSliceSlot *slots;
    size_t         capacity; /* always power of 2 */
} ByteSliceSet;

static uint64_t fnv1a_bytes(const uint8_t *ptr, uint32_t len) {
    uint64_t h = 14695981039346656037ULL;
    for (uint32_t i = 0u; i < len; i++) {
        h ^= (uint64_t)ptr[i];
        h *= 1099511628211ULL;
    }
    return h;
}

static bool byte_slice_set_init(ByteSliceSet *set, uint32_t expected_items) {
    size_t cap = 16u;
    size_t needed = (size_t)expected_items * 2u + 1u;
    while (cap < needed) {
        if (cap > (SIZE_MAX / 2u)) {
            set->slots = NULL;
            set->capacity = 0u;
            return false;
        }
        cap *= 2u;
    }
    set->slots = (ByteSliceSlot *)calloc(cap, sizeof(ByteSliceSlot));
    if (set->slots == NULL) {
        set->capacity = 0u;
        return false;
    }
    set->capacity = cap;
    return true;
}

static void byte_slice_set_free(ByteSliceSet *set) {
    free(set->slots);
    set->slots = NULL;
    set->capacity = 0u;
}

/* Returns true if newly inserted, false if already present. */
static bool byte_slice_set_add(ByteSliceSet *set, const uint8_t *ptr, uint32_t len) {
    size_t mask = set->capacity - 1u;
    size_t idx = (size_t)(fnv1a_bytes(ptr, len) & (uint64_t)mask);
    for (;;) {
        ByteSliceSlot *slot = &set->slots[idx];
        if (!slot->occupied) {
            slot->ptr = ptr;
            slot->len = len;
            slot->occupied = true;
            return true;
        }
        if (slot->len == len && (len == 0u || memcmp(slot->ptr, ptr, (size_t)len) == 0)) {
            return false;
        }
        idx = (idx + 1u) & mask;
    }
}

typedef struct FunctionSlice {
    uint32_t start;
    uint64_t end;
    int32_t  func_index;
} FunctionSlice;

static int compare_function_slice(const void *lhs, const void *rhs) {
    const FunctionSlice *a = (const FunctionSlice *)lhs;
    const FunctionSlice *b = (const FunctionSlice *)rhs;
    if (a->start < b->start) return -1;
    if (a->start > b->start) return 1;
    if (a->end < b->end) return -1;
    if (a->end > b->end) return 1;
    if (a->func_index < b->func_index) return -1;
    if (a->func_index > b->func_index) return 1;
    return 0;
}

static bool is_valid_return_kind(uint8_t rk, bool is_v11, bool is_v13) {
    if (rk == (uint8_t)ERA_RET_VOID || rk == (uint8_t)ERA_RET_NUMBER) {
        return true;
    }
    if (is_v11 && (rk == (uint8_t)ERA_RET_BOOL || rk == (uint8_t)ERA_RET_OBJECT_REF)) {
        return true;
    }
    if (is_v13 && (rk == (uint8_t)ERA_RET_INT32 || rk == (uint8_t)ERA_RET_INT64 || rk == (uint8_t)ERA_RET_FLOAT32)) {
        return true;
    }
    return false;
}

static bool is_valid_value_kind(uint8_t vk, bool is_v11, bool is_v13) {
    if (vk == (uint8_t)ERA_VAL_NUMBER) {
        return true;
    }
    if (is_v11 && (vk == (uint8_t)ERA_VAL_BOOL || vk == (uint8_t)ERA_VAL_OBJECT_REF)) {
        return true;
    }
    if (is_v13 && (vk == (uint8_t)ERA_VAL_INT32 || vk == (uint8_t)ERA_VAL_INT64 || vk == (uint8_t)ERA_VAL_FLOAT32)) {
        return true;
    }
    return false;
}

static RegValueKind map_return_to_reg_kind(uint8_t rk) {
    switch (rk) {
        case ERA_RET_BOOL:       return REG_BOOL;
        case ERA_RET_OBJECT_REF: return REG_OBJECT_REF;
        case ERA_RET_INT32:      return REG_INT32;
        case ERA_RET_INT64:      return REG_INT64;
        case ERA_RET_FLOAT32:    return REG_FLOAT32;
        case ERA_RET_VOID:       return REG_VOID;
        default:                 return REG_NUMBER;
    }
}

static bool try_map_erab_value_kind(uint8_t raw_kind, bool is_v13, RegValueKind *out_kind) {
    if (raw_kind == (uint8_t)ERA_VAL_NUMBER) {
        *out_kind = REG_NUMBER;
        return true;
    }
    if (raw_kind == (uint8_t)ERA_VAL_BOOL) {
        *out_kind = REG_BOOL;
        return true;
    }
    if (raw_kind == (uint8_t)ERA_VAL_OBJECT_REF) {
        *out_kind = REG_OBJECT_REF;
        return true;
    }
    if (is_v13) {
        if (raw_kind == (uint8_t)ERA_VAL_INT32) {
            *out_kind = REG_INT32;
            return true;
        }
        if (raw_kind == (uint8_t)ERA_VAL_INT64) {
            *out_kind = REG_INT64;
            return true;
        }
        if (raw_kind == (uint8_t)ERA_VAL_FLOAT32) {
            *out_kind = REG_FLOAT32;
            return true;
        }
    }
    *out_kind = REG_VOID;
    return false;
}

static bool try_get_conv_kinds(uint8_t aux, bool is_v14, RegValueKind *src_kind, RegValueKind *dst_kind) {
    switch (aux) {
        case ERA_CONV_I2L: *src_kind = REG_INT32;   *dst_kind = REG_INT64;   return true;
        case ERA_CONV_I2F: *src_kind = REG_INT32;   *dst_kind = REG_FLOAT32; return true;
        case ERA_CONV_I2D: *src_kind = REG_INT32;   *dst_kind = REG_NUMBER;  return true;
        case ERA_CONV_L2I: *src_kind = REG_INT64;   *dst_kind = REG_INT32;   return true;
        case ERA_CONV_L2F: *src_kind = REG_INT64;   *dst_kind = REG_FLOAT32; return true;
        case ERA_CONV_L2D: *src_kind = REG_INT64;   *dst_kind = REG_NUMBER;  return true;
        case ERA_CONV_F2I: *src_kind = REG_FLOAT32; *dst_kind = REG_INT32;   return true;
        case ERA_CONV_F2L: *src_kind = REG_FLOAT32; *dst_kind = REG_INT64;   return true;
        case ERA_CONV_F2D: *src_kind = REG_FLOAT32; *dst_kind = REG_NUMBER;  return true;
        case ERA_CONV_D2I: *src_kind = REG_NUMBER;  *dst_kind = REG_INT32;   return true;
        case ERA_CONV_D2L: *src_kind = REG_NUMBER;  *dst_kind = REG_INT64;   return true;
        case ERA_CONV_D2F: *src_kind = REG_NUMBER;  *dst_kind = REG_FLOAT32; return true;
        case ERA_CONV_I2B:
        case ERA_CONV_I2S:
        case ERA_CONV_I2C:
            if (is_v14) {
                *src_kind = REG_INT32;
                *dst_kind = REG_INT32;
                return true;
            }
            *src_kind = REG_VOID;
            *dst_kind = REG_VOID;
            return false;
        default:
            *src_kind = REG_VOID;
            *dst_kind = REG_VOID;
            return false;
    }
}

static RegValueKind get_param_kind(const EraFunctionEntry *fn, uint32_t param_idx) {
    if (fn->param_kinds == NULL || param_idx >= fn->param_kinds_count) {
        return REG_NUMBER;
    }
    switch (fn->param_kinds[param_idx]) {
        case ERA_VAL_BOOL:       return REG_BOOL;
        case ERA_VAL_OBJECT_REF: return REG_OBJECT_REF;
        case ERA_VAL_INT32:      return REG_INT32;
        case ERA_VAL_INT64:      return REG_INT64;
        case ERA_VAL_FLOAT32:    return REG_FLOAT32;
        default:                 return REG_NUMBER;
    }
}

static void validate_type_table(
    const EraErabModule *module,
    bool                 is_v11,
    bool                 is_v13,
    DiagCollector       *dc)
{
    if (!is_v11 && module->type_count > 0u) {
        add_diagnostic(dc, "ERAB_BAD_TYPE", -1, -1, "Type descriptors require .erab v1.1.");
        return;
    }
    if (module->type_count == 0u) {
        return;
    }

    ByteSliceSet seen_type_names;
    if (!byte_slice_set_init(&seen_type_names, module->type_count)) {
        add_diagnostic(dc, "ERAB_INTERNAL_OOM", -1, -1, "Out of memory validating type table.");
        return;
    }

    for (uint32_t t = 0u; t < module->type_count && !diag_full(dc); t++) {
        const EraTypeDesc *td = &module->types[t];
        if (td->name_sym_idx >= module->symbol_count) {
            add_diagnostic(
                dc,
                "ERAB_BAD_TYPE_NAME_SYMBOL",
                -1,
                -1,
                "Type %" PRIu32 " references invalid symbol index %" PRIu32 ".",
                t,
                td->name_sym_idx);
        } else {
            const EraSymbol *sym = &module->symbols[td->name_sym_idx];
            if (sym->data == NULL || sym->byte_len == 0u) {
                add_diagnostic(dc, "ERAB_EMPTY_TYPE_NAME", -1, -1, "Type %" PRIu32 " has an empty name.", t);
            } else if (!byte_slice_set_add(&seen_type_names, (const uint8_t *)sym->data, sym->byte_len)) {
                add_diagnostic(dc, "ERAB_DUPLICATE_TYPE_NAME", -1, -1, "Duplicate type name at index %" PRIu32 ".", t);
            }
        }

        if (td->field_count > 0u && td->fields == NULL) {
            add_diagnostic(dc, "ERAB_BAD_TYPE", -1, -1, "Type %" PRIu32 " has null Fields list.", t);
            continue;
        }
        if (td->field_count > ERA_LIMIT_MAX_TYPE_FIELDS) {
            add_diagnostic(dc, "ERAB_LIMIT_EXCEEDED", -1, -1, "Type %" PRIu32 " field count exceeds ushort.MaxValue.", t);
            continue;
        }

        if (td->field_count > 0u) {
            ByteSliceSet seen_field_names;
            if (!byte_slice_set_init(&seen_field_names, td->field_count)) {
                add_diagnostic(dc, "ERAB_INTERNAL_OOM", -1, -1, "Out of memory validating type fields.");
                break;
            }
            for (uint32_t k = 0u; k < td->field_count && !diag_full(dc); k++) {
                const EraFieldDesc *fd = &td->fields[k];
                if (fd->name_sym_idx >= module->symbol_count) {
                    add_diagnostic(
                        dc,
                        "ERAB_BAD_FIELD_NAME_SYMBOL",
                        -1,
                        -1,
                        "Type %" PRIu32 " field %" PRIu32 " references invalid symbol index %" PRIu32 ".",
                        t,
                        k,
                        fd->name_sym_idx);
                } else {
                    const EraSymbol *fsym = &module->symbols[fd->name_sym_idx];
                    if (fsym->data == NULL || fsym->byte_len == 0u) {
                        add_diagnostic(
                            dc,
                            "ERAB_BAD_FIELD_NAME_SYMBOL",
                            -1,
                            -1,
                            "Type %" PRIu32 " field %" PRIu32 " has empty name.",
                            t,
                            k);
                    } else if (!byte_slice_set_add(&seen_field_names, (const uint8_t *)fsym->data, fsym->byte_len)) {
                        add_diagnostic(
                            dc,
                            "ERAB_DUPLICATE_FIELD_NAME",
                            -1,
                            -1,
                            "Type %" PRIu32 " defines duplicate field at index %" PRIu32 ".",
                            t,
                            k);
                    }
                }
                if (!is_valid_value_kind(fd->kind, true, is_v13)) {
                    add_diagnostic(
                        dc,
                        "ERAB_BAD_TYPE",
                        -1,
                        -1,
                        "Type %" PRIu32 " field %" PRIu32 " has unsupported kind %" PRIu8 ".",
                        t,
                        k,
                        fd->kind);
                }
            }
            byte_slice_set_free(&seen_field_names);
        }
    }

    byte_slice_set_free(&seen_type_names);
}

static void validate_signature_table(
    const EraErabModule *module,
    bool                 is_v12,
    bool                 is_v13,
    DiagCollector       *dc)
{
    if (!is_v12 && module->signature_count > 0u) {
        add_diagnostic(dc, "ERAB_BAD_SIGNATURE", -1, -1, "Signature descriptors require .erab v1.2.");
        return;
    }

    for (uint32_t s = 0u; s < module->signature_count && !diag_full(dc); s++) {
        const EraFuncSig *sig = &module->signatures[s];
        if (sig->param_count > 0u && sig->param_kinds == NULL) {
            add_diagnostic(dc, "ERAB_BAD_SIGNATURE", -1, -1, "Signature %" PRIu32 " has null ParamKinds.", s);
            continue;
        }
        if (!is_valid_return_kind(sig->return_kind, true, is_v13)) {
            add_diagnostic(
                dc,
                "ERAB_BAD_SIGNATURE",
                -1,
                -1,
                "Signature %" PRIu32 " has invalid ReturnKind %" PRIu8 ".",
                s,
                sig->return_kind);
        }
        if (sig->param_count > ERA_LIMIT_MAX_SIGNATURE_PARAMS) {
            add_diagnostic(dc, "ERAB_BAD_SIGNATURE", -1, -1, "Signature %" PRIu32 " exceeds 254 parameters.", s);
            continue;
        }
        for (uint32_t p = 0u; p < sig->param_count; p++) {
            if (!is_valid_value_kind(sig->param_kinds[p], true, is_v13)) {
                add_diagnostic(
                    dc,
                    "ERAB_BAD_SIGNATURE",
                    -1,
                    -1,
                    "Signature %" PRIu32 " parameter %" PRIu32 " has invalid kind %" PRIu8 ".",
                    s,
                    p,
                    sig->param_kinds[p]);
            }
        }
    }
}

static void validate_exception_handler_table(
    const EraErabModule *module,
    bool                 is_v14,
    DiagCollector       *dc)
{
    if (!is_v14 && module->exception_handler_count > 0u) {
        add_diagnostic(dc, "ERAB_BAD_EXCEPTION_HANDLER", -1, -1, "Exception handlers require .erab v1.4.");
        return;
    }

    for (uint32_t h = 0u; h < module->exception_handler_count && !diag_full(dc); h++) {
        const EraExceptionHandler *eh = &module->exception_handlers[h];
        if (eh->func_index >= module->function_count) {
            add_diagnostic(
                dc,
                "ERAB_BAD_EXCEPTION_HANDLER",
                -1,
                (int32_t)h,
                "Exception handler %" PRIu32 " references invalid function index %" PRIu32 ".",
                h,
                eh->func_index);
            continue;
        }

        int32_t h_func_idx = (int32_t)eh->func_index;
        const EraFunctionEntry *fn = &module->functions[eh->func_index];

        if (eh->try_start_offset >= eh->try_end_offset || eh->try_end_offset > fn->code_length) {
            add_diagnostic(
                dc,
                "ERAB_BAD_EXCEPTION_HANDLER_RANGE",
                h_func_idx,
                (int32_t)h,
                "Exception handler %" PRIu32 " has invalid try range [%" PRIu32 ", %" PRIu32 ") for function %" PRId32 " (CodeLength=%" PRIu32 ").",
                h,
                eh->try_start_offset,
                eh->try_end_offset,
                h_func_idx,
                fn->code_length);
        }

        if (eh->handler_offset >= fn->code_length) {
            add_diagnostic(
                dc,
                "ERAB_BAD_EXCEPTION_HANDLER_TARGET",
                h_func_idx,
                (int32_t)h,
                "Exception handler %" PRIu32 " HandlerOffset (%" PRIu32 ") exceeds function %" PRId32 " CodeLength (%" PRIu32 ").",
                h,
                eh->handler_offset,
                h_func_idx,
                fn->code_length);
        }

        if (eh->catch_type_id < -1 || (eh->catch_type_id >= 0 && (uint32_t)eh->catch_type_id >= module->type_count)) {
            add_diagnostic(
                dc,
                "ERAB_BAD_EXCEPTION_HANDLER_TYPE",
                h_func_idx,
                (int32_t)h,
                "Exception handler %" PRIu32 " has invalid CatchTypeId %" PRId32 ".",
                h,
                eh->catch_type_id);
        }

        if (eh->catch_reg >= fn->register_count) {
            add_diagnostic(
                dc,
                "ERAB_REG_OUT_OF_BOUNDS",
                h_func_idx,
                (int32_t)h,
                "Exception handler %" PRIu32 " CatchReg (%" PRIu16 ") exceeds function %" PRId32 " RegisterCount (%" PRIu16 ").",
                h,
                eh->catch_reg,
                h_func_idx,
                fn->register_count);
        }
    }
}

static void validate_line_tables(
    const EraErabModule   *module,
    bool                   is_v16,
    const EraLoaderLimits *limits,
    DiagCollector         *dc)
{
    if (!is_v16 && (module->source_file_count > 0u || module->line_table_count > 0u)) {
        add_diagnostic(dc, "ERAB_BAD_LINE_TABLE", -1, -1, "Source and line tables require .erab v1.6.");
        return;
    }

    for (uint32_t s = 0u; s < module->source_file_count && !diag_full(dc); s++) {
        const EraSourceFile *sf = &module->source_files[s];
        if (sf->path_sym_idx >= module->symbol_count) {
            add_diagnostic(
                dc,
                "ERAB_BAD_SOURCE_SYMBOL",
                -1,
                (int32_t)s,
                "Source file %" PRIu32 " references invalid symbol index %" PRIu32 ".",
                s,
                sf->path_sym_idx);
        } else {
            const EraSymbol *sym = &module->symbols[sf->path_sym_idx];
            if (sym->data == NULL || sym->byte_len == 0u) {
                add_diagnostic(
                    dc,
                    "ERAB_EMPTY_SOURCE_PATH",
                    -1,
                    (int32_t)s,
                    "Source file %" PRIu32 " has an empty path.",
                    s);
            }
        }
        if (sf->line_count == 0u) {
            add_diagnostic(
                dc,
                "ERAB_BAD_SOURCE_LINE_COUNT",
                -1,
                (int32_t)s,
                "Source file %" PRIu32 " must have LineCount >= 1.",
                s);
        }
    }

    if (module->line_table_count == 0u) {
        return;
    }

    uint8_t *seen_funcs = NULL;
    if (module->function_count > 0u) {
        seen_funcs = (uint8_t *)calloc((size_t)module->function_count, 1u);
        if (seen_funcs == NULL) {
            add_diagnostic(dc, "ERAB_INTERNAL_OOM", -1, -1, "Out of memory validating line tables.");
            return;
        }
    }

    uint64_t total_entries = 0ULL;
    for (uint32_t t = 0u; t < module->line_table_count && !diag_full(dc); t++) {
        const EraFunctionLineTable *lt = &module->line_tables[t];
        if (lt->entry_count > 0u && lt->entries == NULL) {
            add_diagnostic(dc, "ERAB_BAD_LINE_TABLE", -1, (int32_t)t, "Line table %" PRIu32 " has null Entries.", t);
            continue;
        }
        if (lt->func_index >= module->function_count) {
            add_diagnostic(
                dc,
                "ERAB_LINE_TABLE_FUNC_OUT_OF_BOUNDS",
                -1,
                (int32_t)t,
                "Line table %" PRIu32 " references invalid function index %" PRIu32 ".",
                t,
                lt->func_index);
            continue;
        }

        int32_t f_idx = (int32_t)lt->func_index;
        if (seen_funcs[lt->func_index]) {
            add_diagnostic(
                dc,
                "ERAB_DUPLICATE_LINE_TABLE",
                f_idx,
                -1,
                "Duplicate line table for function %" PRId32 ".",
                f_idx);
            continue;
        }
        seen_funcs[lt->func_index] = 1u;

        total_entries += (uint64_t)lt->entry_count;
        if (total_entries > (uint64_t)limits->max_line_entries) {
            add_diagnostic(
                dc,
                "ERAB_LIMIT_EXCEEDED",
                f_idx,
                -1,
                "Line entry count exceeds MaxLineEntries (%" PRIu32 ").",
                limits->max_line_entries);
            break;
        }

        const EraFunctionEntry *fn = &module->functions[lt->func_index];
        uint32_t prev_ip = 0u;
        for (uint32_t e = 0u; e < lt->entry_count && !diag_full(dc); e++) {
            const EraLineEntry *entry = &lt->entries[e];
            if (entry->ip_offset >= fn->code_length) {
                add_diagnostic(
                    dc,
                    "ERAB_LINE_IP_OUT_OF_BOUNDS",
                    f_idx,
                    (int32_t)e,
                    "Line table entry %" PRIu32 " in function %" PRId32 " has IpOffset %" PRIu32 " outside function code length %" PRIu32 ".",
                    e,
                    f_idx,
                    entry->ip_offset,
                    fn->code_length);
            }
            if (e > 0u && entry->ip_offset <= prev_ip) {
                add_diagnostic(
                    dc,
                    "ERAB_LINE_TABLE_UNSORTED",
                    f_idx,
                    (int32_t)e,
                    "Line table entry %" PRIu32 " in function %" PRId32 " has non-increasing IpOffset %" PRIu32 " (previous %" PRIu32 ").",
                    e,
                    f_idx,
                    entry->ip_offset,
                    prev_ip);
            }
            prev_ip = entry->ip_offset;

            if (entry->source_index >= module->source_file_count) {
                add_diagnostic(
                    dc,
                    "ERAB_LINE_SOURCE_OUT_OF_BOUNDS",
                    f_idx,
                    (int32_t)e,
                    "Line table entry %" PRIu32 " in function %" PRId32 " references invalid source index %" PRIu32 ".",
                    e,
                    f_idx,
                    entry->source_index);
            } else {
                const EraSourceFile *src = &module->source_files[entry->source_index];
                if (entry->line == 0u || entry->line > src->line_count) {
                    add_diagnostic(
                        dc,
                        "ERAB_LINE_OUT_OF_SOURCE",
                        f_idx,
                        (int32_t)e,
                        "Line table entry %" PRIu32 " in function %" PRId32 " references line %" PRIu32 ", outside source line range 1..%" PRIu32 ".",
                        e,
                        f_idx,
                        entry->line,
                        src->line_count);
                }
            }
        }
    }

    free(seen_funcs);
}

static void validate_field_descriptor(
    const EraErabModule *module,
    int32_t              f_idx,
    int32_t              ip,
    int32_t              known_type_id,
    uint16_t             field_idx,
    uint8_t              expected_kind,
    DiagCollector       *dc)
{
    if (known_type_id >= 0 && (uint32_t)known_type_id < module->type_count) {
        const EraTypeDesc *td = &module->types[(uint32_t)known_type_id];
        if (td->fields == NULL || (uint32_t)field_idx >= td->field_count) {
            add_diagnostic(
                dc,
                "ERAB_FIELD_OUT_OF_BOUNDS",
                f_idx,
                ip,
                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Field index out of bounds for type descriptor.",
                f_idx,
                ip);
            return;
        }
        if (td->fields[field_idx].kind != expected_kind) {
            add_diagnostic(
                dc,
                "ERAB_TYPE_MISMATCH",
                f_idx,
                ip,
                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Field kind does not match instruction Aux.",
                f_idx,
                ip);
        }
        return;
    }

    for (uint32_t t = 0u; t < module->type_count; t++) {
        const EraTypeDesc *td = &module->types[t];
        if (td->fields != NULL && (uint32_t)field_idx < td->field_count && td->fields[field_idx].kind == expected_kind) {
            return;
        }
    }

    add_diagnostic(
        dc,
        "ERAB_FIELD_OUT_OF_BOUNDS",
        f_idx,
        ip,
        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": No loaded type defines matching field index and kind.",
        f_idx,
        ip);
}

static void validate_typed_binary_op(
    int32_t         f_idx,
    int32_t         ip,
    EraInstruction  ins,
    uint16_t        reg_count,
    RegValueKind   *reg_kinds,
    int32_t        *reg_types,
    bool            skip_def_before_use,
    RegValueKind    operand_kind,
    RegValueKind    result_kind,
    DiagCollector  *dc)
{
    if (ins.aux != 0u) {
        add_diagnostic(
            dc,
            "ERAB_NONZERO_UNUSED_OPERAND",
            f_idx,
            ip,
            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Typed binary op must have zero Aux operand.",
            f_idx,
            ip);
    }
    if (ins.a >= reg_count || ins.b >= reg_count || ins.c >= reg_count) {
        add_diagnostic(
            dc,
            "ERAB_REG_OUT_OF_BOUNDS",
            f_idx,
            ip,
            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Typed binary op register index out of bounds.",
            f_idx,
            ip);
    }
    if (!skip_def_before_use) {
        if ((ins.b < reg_count && reg_kinds[ins.b] != operand_kind) ||
            (ins.c < reg_count && reg_kinds[ins.c] != operand_kind)) {
            add_diagnostic(
                dc,
                "ERAB_TYPE_MISMATCH",
                f_idx,
                ip,
                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Typed binary op operand register kind mismatch.",
                f_idx,
                ip);
        }
        if (ins.a < reg_count) {
            reg_kinds[ins.a] = result_kind;
            if (reg_types != NULL) {
                reg_types[ins.a] = -1;
            }
        }
    }
}

static void validate_typed_unary_op(
    int32_t         f_idx,
    int32_t         ip,
    EraInstruction  ins,
    uint16_t        reg_count,
    RegValueKind   *reg_kinds,
    int32_t        *reg_types,
    bool            skip_def_before_use,
    RegValueKind    operand_kind,
    RegValueKind    result_kind,
    DiagCollector  *dc)
{
    if (ins.aux != 0u || ins.c != 0u) {
        add_diagnostic(
            dc,
            "ERAB_NONZERO_UNUSED_OPERAND",
            f_idx,
            ip,
            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Typed unary op must have zero Aux and C operands.",
            f_idx,
            ip);
    }
    if (ins.a >= reg_count || ins.b >= reg_count) {
        add_diagnostic(
            dc,
            "ERAB_REG_OUT_OF_BOUNDS",
            f_idx,
            ip,
            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Typed unary op register index out of bounds.",
            f_idx,
            ip);
    }
    if (!skip_def_before_use) {
        if (ins.b < reg_count && reg_kinds[ins.b] != operand_kind) {
            add_diagnostic(
                dc,
                "ERAB_TYPE_MISMATCH",
                f_idx,
                ip,
                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Typed unary op source register kind mismatch.",
                f_idx,
                ip);
        }
        if (ins.a < reg_count) {
            reg_kinds[ins.a] = result_kind;
            if (reg_types != NULL) {
                reg_types[ins.a] = -1;
            }
        }
    }
}

static void validate_and_step_instruction(
    const EraErabModule    *module,
    const EraFunctionEntry *fn,
    int32_t                 f_idx,
    int32_t                 ip,
    uint32_t                func_len,
    EraInstruction          ins,
    bool                    is_v11,
    bool                    is_v12,
    bool                    is_v13,
    bool                    is_v14,
    bool                    is_v17,
    uint16_t                reg_count,
    RegValueKind           *reg_kinds,
    int32_t                *reg_types,
    bool                    skip_def_before_use,
    DiagCollector          *dc,
    bool                   *out_has_fallthrough,
    int64_t                *out_jump_target)
{
    *out_has_fallthrough = true;
    *out_jump_target = -1;

    if (!is_v11 && ins.op > (uint8_t)ERA_OP_HALT) {
        add_diagnostic(
            dc,
            "ERAB_UNKNOWN_OPCODE",
            f_idx,
            ip,
            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Opcode 0x%02X requires .erab v1.1.",
            f_idx,
            ip,
            (unsigned int)ins.op);
        return;
    }
    if (!is_v12 && ins.op > (uint8_t)ERA_OP_PRINT_OBJ) {
        add_diagnostic(
            dc,
            "ERAB_UNKNOWN_OPCODE",
            f_idx,
            ip,
            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Opcode 0x%02X requires .erab v1.2.",
            f_idx,
            ip,
            (unsigned int)ins.op);
        return;
    }
    if (!is_v13 && ins.op > (uint8_t)ERA_OP_GETCAPTURE) {
        add_diagnostic(
            dc,
            "ERAB_UNKNOWN_OPCODE",
            f_idx,
            ip,
            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Opcode 0x%02X requires .erab v1.3.",
            f_idx,
            ip,
            (unsigned int)ins.op);
        return;
    }
    if (!is_v14 && ins.op > (uint8_t)ERA_OP_PRINT_F32) {
        add_diagnostic(
            dc,
            "ERAB_UNKNOWN_OPCODE",
            f_idx,
            ip,
            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Opcode 0x%02X requires .erab v1.4.",
            f_idx,
            ip,
            (unsigned int)ins.op);
        return;
    }
    if (!is_v17 && ins.op > (uint8_t)ERA_OP_PRINT_CHAR) {
        add_diagnostic(
            dc,
            "ERAB_UNKNOWN_OPCODE",
            f_idx,
            ip,
            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Opcode 0x%02X requires .erab v1.7.",
            f_idx,
            ip,
            (unsigned int)ins.op);
        return;
    }

    switch (ins.op) {
        case ERA_OP_NOP:
            if (ins.aux != 0u || ins.a != 0u || ins.b != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NOP must have zero Aux, A, B, and C operands.", f_idx, ip);
            }
            break;

        case ERA_OP_LOADK:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADK must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADK destination register out of bounds.", f_idx, ip);
            }
            if ((uint32_t)ins.b >= module->constant_count) {
                add_diagnostic(dc, "ERAB_CONST_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADK constant index out of bounds.", f_idx, ip);
            } else if (module->constants[ins.b].tag != (uint8_t)ERA_CONST_NUMBER) {
                add_diagnostic(dc, "ERAB_CONST_NOT_NUMBER", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADK constant is not a Number.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_NUMBER;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;

        case ERA_OP_LOADB:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADB must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.b > 1u) {
                add_diagnostic(dc, "ERAB_INVALID_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADB immediate B must be 0 or 1.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADB destination register out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_BOOL;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;

        case ERA_OP_LOADNULL:
            if (ins.aux != 0u || ins.b != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADNULL must have zero Aux, B, and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADNULL destination register out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_OBJECT_REF;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;

        case ERA_OP_LOADS:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADS must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADS destination register out of bounds.", f_idx, ip);
            }
            if ((uint32_t)ins.b >= module->constant_count) {
                add_diagnostic(dc, "ERAB_CONST_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADS constant index out of bounds.", f_idx, ip);
            } else if (module->constants[ins.b].tag != (uint8_t)ERA_CONST_UTF8_STRING) {
                add_diagnostic(dc, "ERAB_CONST_NOT_STRING", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADS constant is not a Utf8String.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_OBJECT_REF;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;

        case ERA_OP_MOVE:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": MOVE must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.b < reg_count) {
                RegValueKind src_kind = reg_kinds[ins.b];
                int32_t src_type = (reg_types != NULL) ? reg_types[ins.b] : -1;
                bool ok_move = is_v13
                    ? (src_kind != REG_VOID)
                    : (is_v11
                        ? (src_kind == REG_NUMBER || src_kind == REG_BOOL || src_kind == REG_OBJECT_REF)
                        : (src_kind == REG_NUMBER));
                if (!ok_move) {
                    add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": MOVE source register is uninitialized or incompatible.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = ok_move ? src_kind : REG_VOID;
                    if (reg_types != NULL) {
                        reg_types[ins.a] = (ok_move && src_kind == REG_OBJECT_REF) ? src_type : -1;
                    }
                }
            }
            break;

        case ERA_OP_ADD:
        case ERA_OP_SUB:
        case ERA_OP_MUL:
        case ERA_OP_DIV:
        case ERA_OP_MOD:
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Arithmetic instruction must have zero Aux operand.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count || ins.c >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Arithmetic register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if ((ins.b < reg_count && reg_kinds[ins.b] != REG_NUMBER) ||
                    (ins.c < reg_count && reg_kinds[ins.c] != REG_NUMBER)) {
                    add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Arithmetic operand register is uninitialized or not a Number.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = REG_NUMBER;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;

        case ERA_OP_NEG:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NEG must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if (ins.b < reg_count && reg_kinds[ins.b] != REG_NUMBER) {
                    add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NEG source register is uninitialized or not a Number.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = REG_NUMBER;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;

        case ERA_OP_NOT:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NOT must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NOT register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if (ins.b < reg_count && reg_kinds[ins.b] != REG_BOOL) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NOT source register must be Bool.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = REG_BOOL;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;

        case ERA_OP_CMPEQ:
        case ERA_OP_CMPNE:
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Equality comparison must have zero Aux operand.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count || ins.c >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Comparison register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if (ins.b < reg_count && ins.c < reg_count) {
                    RegValueKind kb = reg_kinds[ins.b];
                    RegValueKind kc = reg_kinds[ins.c];
                    bool valid_kind = (kb == REG_NUMBER || kb == REG_BOOL || (is_v11 && kb == REG_OBJECT_REF));
                    if (!valid_kind || kb != kc) {
                        add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Equality comparison operands must be initialized and have identical kind.", f_idx, ip);
                    }
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = REG_BOOL;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;

        case ERA_OP_CMPLT:
        case ERA_OP_CMPLE:
        case ERA_OP_CMPGT:
        case ERA_OP_CMPGE:
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Numeric comparison must have zero Aux operand.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count || ins.c >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Comparison register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if ((ins.b < reg_count && reg_kinds[ins.b] != REG_NUMBER) ||
                    (ins.c < reg_count && reg_kinds[ins.c] != REG_NUMBER)) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Numeric comparison operands must be initialized Number registers.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = REG_BOOL;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;

        case ERA_OP_JMP: {
            *out_has_fallthrough = false;
            if (ins.aux != 0u || ins.a != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": JMP must have zero Aux and A operands.", f_idx, ip);
            }
            uint32_t target = (uint32_t)ins.b | ((uint32_t)ins.c << 16);
            if (target >= func_len) {
                add_diagnostic(dc, "ERAB_JUMP_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": JMP target exceeds function code slice.", f_idx, ip);
            } else {
                *out_jump_target = (int64_t)target;
            }
            break;
        }

        case ERA_OP_JMP_IF_FALSE: {
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": JMP_IF_FALSE must have zero Aux operand.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": JMP_IF_FALSE condition register out of bounds.", f_idx, ip);
            } else if (!skip_def_before_use && reg_kinds[ins.a] != REG_BOOL) {
                add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": JMP_IF_FALSE condition register must be Bool.", f_idx, ip);
            }
            uint32_t target = (uint32_t)ins.b | ((uint32_t)ins.c << 16);
            if (target >= func_len) {
                add_diagnostic(dc, "ERAB_JUMP_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": JMP_IF_FALSE target exceeds function code slice.", f_idx, ip);
            } else {
                *out_jump_target = (int64_t)target;
            }
            break;
        }

        case ERA_OP_CALL: {
            if ((uint32_t)ins.b >= module->function_count) {
                add_diagnostic(dc, "ERAB_CALL_TARGET_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL target function index out of bounds.", f_idx, ip);
                break;
            }
            const EraFunctionEntry *callee = &module->functions[ins.b];
            if ((uint16_t)ins.aux != callee->arity) {
                add_diagnostic(dc, "ERAB_CALL_ARITY_MISMATCH", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL argument count does not match callee arity.", f_idx, ip);
            }
            if (callee->return_kind != (uint8_t)ERA_RET_VOID &&
                is_valid_return_kind(callee->return_kind, is_v11, is_v13)) {
                if (ins.a >= reg_count) {
                    add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL return register out of bounds.", f_idx, ip);
                }
            } else if (callee->return_kind == (uint8_t)ERA_RET_VOID && ins.a != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL to Void function must have zero A operand.", f_idx, ip);
            }

            if (ins.aux > 0u) {
                if ((uint32_t)ins.c + (uint32_t)ins.aux > (uint32_t)reg_count) {
                    add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL argument register range out of bounds.", f_idx, ip);
                } else if (!skip_def_before_use) {
                    for (uint32_t k = 0u; k < (uint32_t)ins.aux; k++) {
                        RegValueKind expected = get_param_kind(callee, k);
                        if (reg_kinds[(uint32_t)ins.c + k] != expected) {
                            add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL argument register is uninitialized or incompatible with callee parameter.", f_idx, ip);
                            break;
                        }
                    }
                }
            } else if (ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL with zero arguments must have zero C operand.", f_idx, ip);
            }

            if (!skip_def_before_use && callee->return_kind != (uint8_t)ERA_RET_VOID && ins.a < reg_count) {
                reg_kinds[ins.a] = map_return_to_reg_kind(callee->return_kind);
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;
        }

        case ERA_OP_RET: {
            *out_has_fallthrough = false;
            if (ins.b != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": RET must have zero B and C operands.", f_idx, ip);
            }
            uint8_t expected_aux = (fn->return_kind != (uint8_t)ERA_RET_VOID) ? 1u : 0u;
            if (ins.aux != expected_aux) {
                add_diagnostic(dc, "ERAB_RET_KIND_MISMATCH", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": RET Aux does not match function ReturnKind.", f_idx, ip);
            }
            if (ins.aux == 1u) {
                if (ins.a >= reg_count) {
                    add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": RET value register out of bounds.", f_idx, ip);
                } else if (!skip_def_before_use) {
                    RegValueKind expected_ret = map_return_to_reg_kind(fn->return_kind);
                    if (reg_kinds[ins.a] != expected_ret) {
                        add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                            "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": RET value register is uninitialized or does not match function return kind.", f_idx, ip);
                    }
                }
            } else if (ins.aux == 0u && ins.a != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Void RET must have zero A operand.", f_idx, ip);
            }
            break;
        }

        case ERA_OP_PRINT:
        case ERA_OP_PRINT_BOOL:
        case ERA_OP_PRINT_STR:
        case ERA_OP_PRINT_OBJ:
            if (ins.aux != 0u || ins.b != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": PRINT must have zero Aux, B, and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": PRINT register index out of bounds.", f_idx, ip);
            } else if (!skip_def_before_use) {
                RegValueKind required = REG_NUMBER;
                if (ins.op == (uint8_t)ERA_OP_PRINT_BOOL) {
                    required = REG_BOOL;
                } else if (ins.op == (uint8_t)ERA_OP_PRINT_STR || ins.op == (uint8_t)ERA_OP_PRINT_OBJ) {
                    required = REG_OBJECT_REF;
                }
                if (reg_kinds[ins.a] != required) {
                    add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": PRINT register is uninitialized or has wrong kind.", f_idx, ip);
                }
            }
            break;

        case ERA_OP_STRCONCAT:
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": STRCONCAT must have zero Aux operand.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count || ins.c >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": STRCONCAT register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if ((ins.b < reg_count && reg_kinds[ins.b] != REG_OBJECT_REF) ||
                    (ins.c < reg_count && reg_kinds[ins.c] != REG_OBJECT_REF)) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": STRCONCAT operands must be ObjectRef registers.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = REG_OBJECT_REF;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;

        case ERA_OP_STRLEN:
        case ERA_OP_LISTLEN:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LEN must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LEN register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if (ins.b < reg_count && reg_kinds[ins.b] != REG_OBJECT_REF) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LEN source register must be ObjectRef.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = REG_NUMBER;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;

        case ERA_OP_STRBYTE:
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": STRBYTE must have zero Aux operand.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count || ins.c >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": STRBYTE register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if ((ins.b < reg_count && reg_kinds[ins.b] != REG_OBJECT_REF) ||
                    (ins.c < reg_count && reg_kinds[ins.c] != REG_NUMBER)) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": STRBYTE expects (ObjectRef, Number) operands.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = REG_NUMBER;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;

        case ERA_OP_STRSLICE:
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": STRSLICE must have zero Aux operand.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count || (uint32_t)ins.c + 1u >= (uint32_t)reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": STRSLICE register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if ((ins.b < reg_count && reg_kinds[ins.b] != REG_OBJECT_REF) ||
                    ((uint32_t)ins.c + 1u < (uint32_t)reg_count &&
                     (reg_kinds[ins.c] != REG_NUMBER || reg_kinds[(uint32_t)ins.c + 1u] != REG_NUMBER))) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": STRSLICE expects (ObjectRef, Number, Number) operands.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = REG_OBJECT_REF;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;

        case ERA_OP_NEWLIST: {
            if (ins.b != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NEWLIST must have zero B and C operands.", f_idx, ip);
            }
            RegValueKind elem_kind = REG_VOID;
            if (!try_map_erab_value_kind(ins.aux, is_v13, &elem_kind)) {
                add_diagnostic(dc, "ERAB_INVALID_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NEWLIST Aux element kind is invalid.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NEWLIST destination register out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_OBJECT_REF;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;
        }

        case ERA_OP_LISTADD: {
            if (ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTADD must have zero C operand.", f_idx, ip);
            }
            RegValueKind add_kind = REG_VOID;
            bool valid_kind = try_map_erab_value_kind(ins.aux, is_v13, &add_kind);
            if (!valid_kind) {
                add_diagnostic(dc, "ERAB_INVALID_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTADD Aux element kind is invalid.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTADD register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use && valid_kind) {
                if ((ins.a < reg_count && reg_kinds[ins.a] != REG_OBJECT_REF) ||
                    (ins.b < reg_count && reg_kinds[ins.b] != add_kind)) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTADD operands do not match list or element kind.", f_idx, ip);
                }
            }
            break;
        }

        case ERA_OP_LISTGET: {
            RegValueKind get_kind = REG_VOID;
            bool valid_kind = try_map_erab_value_kind(ins.aux, is_v13, &get_kind);
            if (!valid_kind) {
                add_diagnostic(dc, "ERAB_INVALID_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTGET Aux element kind is invalid.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count || ins.c >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTGET register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if ((ins.b < reg_count && reg_kinds[ins.b] != REG_OBJECT_REF) ||
                    (ins.c < reg_count && reg_kinds[ins.c] != REG_NUMBER)) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTGET expects (ObjectRef, Number) operands.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = valid_kind ? get_kind : REG_VOID;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;
        }

        case ERA_OP_LISTSET: {
            RegValueKind set_kind = REG_VOID;
            bool valid_kind = try_map_erab_value_kind(ins.aux, is_v13, &set_kind);
            if (!valid_kind) {
                add_diagnostic(dc, "ERAB_INVALID_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTSET Aux element kind is invalid.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count || ins.c >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTSET register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use && valid_kind) {
                if ((ins.a < reg_count && reg_kinds[ins.a] != REG_OBJECT_REF) ||
                    (ins.b < reg_count && reg_kinds[ins.b] != REG_NUMBER) ||
                    (ins.c < reg_count && reg_kinds[ins.c] != set_kind)) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LISTSET operands do not match expected kinds.", f_idx, ip);
                }
            }
            break;
        }

        case ERA_OP_NEWOBJ:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NEWOBJ must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NEWOBJ destination register out of bounds.", f_idx, ip);
            }
            if ((uint32_t)ins.b >= module->type_count) {
                add_diagnostic(dc, "ERAB_TYPE_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": NEWOBJ type index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_OBJECT_REF;
                if (reg_types != NULL) {
                    reg_types[ins.a] = ((uint32_t)ins.b < module->type_count) ? (int32_t)ins.b : -1;
                }
            }
            break;

        case ERA_OP_GETFIELD: {
            RegValueKind field_kind = REG_VOID;
            bool valid_kind = try_map_erab_value_kind(ins.aux, is_v13, &field_kind);
            if (!valid_kind) {
                add_diagnostic(dc, "ERAB_INVALID_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": GETFIELD Aux field kind is invalid.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": GETFIELD register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if (ins.b < reg_count && reg_kinds[ins.b] != REG_OBJECT_REF) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": GETFIELD object register must be ObjectRef.", f_idx, ip);
                } else if (valid_kind) {
                    int32_t obj_type = (ins.b < reg_count && reg_types != NULL) ? reg_types[ins.b] : -1;
                    validate_field_descriptor(module, f_idx, ip, obj_type, ins.c, ins.aux, dc);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = valid_kind ? field_kind : REG_VOID;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            } else if (valid_kind) {
                validate_field_descriptor(module, f_idx, ip, -1, ins.c, ins.aux, dc);
            }
            break;
        }

        case ERA_OP_SETFIELD: {
            RegValueKind field_kind = REG_VOID;
            bool valid_kind = try_map_erab_value_kind(ins.aux, is_v13, &field_kind);
            if (!valid_kind) {
                add_diagnostic(dc, "ERAB_INVALID_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": SETFIELD Aux field kind is invalid.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.c >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": SETFIELD register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if (ins.a < reg_count && reg_kinds[ins.a] != REG_OBJECT_REF) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": SETFIELD object register must be ObjectRef.", f_idx, ip);
                } else if (ins.c < reg_count && valid_kind && reg_kinds[ins.c] != field_kind) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": SETFIELD value register does not match field kind.", f_idx, ip);
                } else if (valid_kind) {
                    int32_t obj_type = (ins.a < reg_count && reg_types != NULL) ? reg_types[ins.a] : -1;
                    validate_field_descriptor(module, f_idx, ip, obj_type, ins.b, ins.aux, dc);
                }
            } else if (valid_kind) {
                validate_field_descriptor(module, f_idx, ip, -1, ins.b, ins.aux, dc);
            }
            break;
        }

        case ERA_OP_SYSCALL: {
            if (ins.b >= ERA_SYSCALL_COUNT) {
                add_diagnostic(dc, "ERAB_BAD_SYSCALL", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Unknown native syscall ID.", f_idx, ip);
                break;
            }
            const NativeSyscallDesc *sys_desc = &k_native_syscalls[ins.b];
            if (!is_v13 && ins.b >= 32u) {
                add_diagnostic(dc, "ERAB_BAD_SYSCALL", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Native syscall ID requires .erab v1.3.", f_idx, ip);
                break;
            }
            if (!is_v14 && ins.b >= ERA_SYSCALL_STR_FROM_CHAR) {
                add_diagnostic(dc, "ERAB_BAD_SYSCALL", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Native syscall ID requires .erab v1.4.", f_idx, ip);
                break;
            }
            bool is_v15 = is_v14 && (module->minor_version >= ERA_ERAB_V15_MINOR_VERSION);
            if (!is_v15 && ins.b >= ERA_SYSCALL_NEBULA_OPEN) {
                add_diagnostic(dc, "ERAB_BAD_SYSCALL", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Native syscall ID requires .erab v1.5.", f_idx, ip);
                break;
            }
            if (ins.aux != sys_desc->param_count) {
                add_diagnostic(dc, "ERAB_CALL_ARITY_MISMATCH", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": SYSCALL argument count does not match native signature.", f_idx, ip);
            }
            if (sys_desc->return_kind != (uint8_t)ERA_RET_VOID) {
                if (ins.a >= reg_count) {
                    add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": SYSCALL destination register out of bounds.", f_idx, ip);
                }
            } else if (ins.a != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Void SYSCALL must have zero A operand.", f_idx, ip);
            }
            if (ins.aux > 0u) {
                if ((uint32_t)ins.c + (uint32_t)ins.aux > (uint32_t)reg_count) {
                    add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": SYSCALL argument register range out of bounds.", f_idx, ip);
                } else if (!skip_def_before_use) {
                    for (uint32_t k = 0u; k < (uint32_t)sys_desc->param_count; k++) {
                        if ((uint32_t)ins.c + k >= (uint32_t)reg_count) {
                            add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": SYSCALL argument register range out of bounds.", f_idx, ip);
                            break;
                        }
                        RegValueKind expected_kind = REG_VOID;
                        try_map_erab_value_kind(sys_desc->param_kinds[k], is_v13, &expected_kind);
                        if (reg_kinds[(uint32_t)ins.c + k] != expected_kind) {
                            add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": SYSCALL argument register is uninitialized or incompatible.", f_idx, ip);
                            break;
                        }
                    }
                }
            } else if (ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Zero-arg SYSCALL must have zero C operand.", f_idx, ip);
            }
            if (!skip_def_before_use && sys_desc->return_kind != (uint8_t)ERA_RET_VOID && ins.a < reg_count) {
                reg_kinds[ins.a] = map_return_to_reg_kind(sys_desc->return_kind);
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;
        }

        case ERA_OP_MKCLOSURE: {
            if ((uint32_t)ins.b >= module->function_count) {
                add_diagnostic(dc, "ERAB_CALL_TARGET_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": MKCLOSURE target function index out of bounds.", f_idx, ip);
            } else {
                const EraFunctionEntry *target_fn = &module->functions[ins.b];
                if (target_fn->arity < 1u || get_param_kind(target_fn, 0u) != REG_OBJECT_REF) {
                    add_diagnostic(dc, "ERAB_BAD_CLOSURE_TARGET", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": MKCLOSURE target function must accept closure environment in param 0.", f_idx, ip);
                }
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": MKCLOSURE destination register out of bounds.", f_idx, ip);
            }
            if (ins.aux > 0u) {
                if ((uint32_t)ins.c + (uint32_t)ins.aux > (uint32_t)reg_count) {
                    add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": MKCLOSURE capture register range out of bounds.", f_idx, ip);
                } else if (!skip_def_before_use) {
                    for (uint32_t k = 0u; k < (uint32_t)ins.aux; k++) {
                        if (reg_kinds[(uint32_t)ins.c + k] == REG_VOID) {
                            add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": MKCLOSURE capture register is uninitialized.", f_idx, ip);
                            break;
                        }
                    }
                }
            } else if (ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Zero-capture MKCLOSURE must have zero C operand.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_OBJECT_REF;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;
        }

        case ERA_OP_CALL_INDIRECT: {
            if ((uint32_t)ins.aux >= module->signature_count) {
                add_diagnostic(dc, "ERAB_BAD_SIGNATURE", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL_INDIRECT signature index out of bounds.", f_idx, ip);
                break;
            }
            const EraFuncSig *sig = &module->signatures[ins.aux];
            if (sig->param_count > 0u && sig->param_kinds == NULL) {
                add_diagnostic(dc, "ERAB_BAD_SIGNATURE", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL_INDIRECT signature has null ParamKinds.", f_idx, ip);
                break;
            }
            if (ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL_INDIRECT closure register out of bounds.", f_idx, ip);
            } else if (!skip_def_before_use && reg_kinds[ins.b] != REG_OBJECT_REF) {
                add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL_INDIRECT target register must be ObjectRef.", f_idx, ip);
            }
            if (sig->return_kind != (uint8_t)ERA_RET_VOID) {
                if (ins.a >= reg_count) {
                    add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL_INDIRECT return register out of bounds.", f_idx, ip);
                }
            } else if (ins.a != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Void CALL_INDIRECT must have zero A operand.", f_idx, ip);
            }
            if (sig->param_count > 0u) {
                if ((uint64_t)ins.c + (uint64_t)sig->param_count > (uint64_t)reg_count) {
                    add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL_INDIRECT argument register range out of bounds.", f_idx, ip);
                } else if (!skip_def_before_use) {
                    for (uint32_t k = 0u; k < sig->param_count; k++) {
                        RegValueKind expected_kind = REG_VOID;
                        try_map_erab_value_kind(sig->param_kinds[k], is_v13, &expected_kind);
                        if (reg_kinds[(uint32_t)ins.c + k] != expected_kind) {
                            add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CALL_INDIRECT argument register is uninitialized or incompatible.", f_idx, ip);
                            break;
                        }
                    }
                }
            } else if (ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Zero-arg CALL_INDIRECT must have zero C operand.", f_idx, ip);
            }
            if (!skip_def_before_use && sig->return_kind != (uint8_t)ERA_RET_VOID && ins.a < reg_count) {
                reg_kinds[ins.a] = map_return_to_reg_kind(sig->return_kind);
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;
        }

        case ERA_OP_GETCAPTURE: {
            RegValueKind cap_kind = REG_VOID;
            bool valid_kind = try_map_erab_value_kind(ins.aux, is_v13, &cap_kind);
            if (!valid_kind) {
                add_diagnostic(dc, "ERAB_INVALID_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": GETCAPTURE Aux kind is invalid.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": GETCAPTURE register index out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if (ins.b < reg_count && reg_kinds[ins.b] != REG_OBJECT_REF) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": GETCAPTURE closure register must be ObjectRef.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = valid_kind ? cap_kind : REG_VOID;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;
        }

        case ERA_OP_LOADI32:
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADI32 must have zero Aux operand.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADI32 destination register out of bounds.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_INT32;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;

        case ERA_OP_LOADI64:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADI64 must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADI64 destination register out of bounds.", f_idx, ip);
            }
            if ((uint32_t)ins.b >= module->constant_count) {
                add_diagnostic(dc, "ERAB_CONST_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADI64 constant index out of bounds.", f_idx, ip);
            } else if (module->constants[ins.b].tag != (uint8_t)ERA_CONST_INT64) {
                add_diagnostic(dc, "ERAB_CONST_NOT_INT64", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADI64 constant is not an Int64.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_INT64;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;

        case ERA_OP_LOADF32:
            if (ins.aux != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADF32 must have zero Aux and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADF32 destination register out of bounds.", f_idx, ip);
            }
            if ((uint32_t)ins.b >= module->constant_count) {
                add_diagnostic(dc, "ERAB_CONST_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADF32 constant index out of bounds.", f_idx, ip);
            } else if (module->constants[ins.b].tag != (uint8_t)ERA_CONST_FLOAT32) {
                add_diagnostic(dc, "ERAB_CONST_NOT_FLOAT32", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": LOADF32 constant is not a Float32.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_FLOAT32;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;

        case ERA_OP_ADDI:
        case ERA_OP_SUBI:
        case ERA_OP_MULI:
        case ERA_OP_DIVI:
        case ERA_OP_MODI:
            validate_typed_binary_op(f_idx, ip, ins, reg_count, reg_kinds, reg_types, skip_def_before_use, REG_INT32, REG_INT32, dc);
            break;

        case ERA_OP_NEGI:
            validate_typed_unary_op(f_idx, ip, ins, reg_count, reg_kinds, reg_types, skip_def_before_use, REG_INT32, REG_INT32, dc);
            break;

        case ERA_OP_ADDL:
        case ERA_OP_SUBL:
        case ERA_OP_MULL:
        case ERA_OP_DIVL:
        case ERA_OP_MODL:
            validate_typed_binary_op(f_idx, ip, ins, reg_count, reg_kinds, reg_types, skip_def_before_use, REG_INT64, REG_INT64, dc);
            break;

        case ERA_OP_NEGL:
            validate_typed_unary_op(f_idx, ip, ins, reg_count, reg_kinds, reg_types, skip_def_before_use, REG_INT64, REG_INT64, dc);
            break;

        case ERA_OP_ADDF:
        case ERA_OP_SUBF:
        case ERA_OP_MULF:
        case ERA_OP_DIVF:
        case ERA_OP_MODF:
            validate_typed_binary_op(f_idx, ip, ins, reg_count, reg_kinds, reg_types, skip_def_before_use, REG_FLOAT32, REG_FLOAT32, dc);
            break;

        case ERA_OP_NEGF:
            validate_typed_unary_op(f_idx, ip, ins, reg_count, reg_kinds, reg_types, skip_def_before_use, REG_FLOAT32, REG_FLOAT32, dc);
            break;

        case ERA_OP_CMPEQ_I:
        case ERA_OP_CMPNE_I:
        case ERA_OP_CMPLT_I:
        case ERA_OP_CMPLE_I:
        case ERA_OP_CMPGT_I:
        case ERA_OP_CMPGE_I:
            validate_typed_binary_op(f_idx, ip, ins, reg_count, reg_kinds, reg_types, skip_def_before_use, REG_INT32, REG_BOOL, dc);
            break;

        case ERA_OP_CMPEQ_L:
        case ERA_OP_CMPNE_L:
        case ERA_OP_CMPLT_L:
        case ERA_OP_CMPLE_L:
        case ERA_OP_CMPGT_L:
        case ERA_OP_CMPGE_L:
            validate_typed_binary_op(f_idx, ip, ins, reg_count, reg_kinds, reg_types, skip_def_before_use, REG_INT64, REG_BOOL, dc);
            break;

        case ERA_OP_CMPEQ_F:
        case ERA_OP_CMPNE_F:
        case ERA_OP_CMPLT_F:
        case ERA_OP_CMPLE_F:
        case ERA_OP_CMPGT_F:
        case ERA_OP_CMPGE_F:
            validate_typed_binary_op(f_idx, ip, ins, reg_count, reg_kinds, reg_types, skip_def_before_use, REG_FLOAT32, REG_BOOL, dc);
            break;

        case ERA_OP_CONV: {
            if (ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CONV must have zero C operand.", f_idx, ip);
            }
            if (ins.a >= reg_count || ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CONV register index out of bounds.", f_idx, ip);
            }
            RegValueKind src_kind = REG_VOID;
            RegValueKind dst_kind = REG_VOID;
            bool valid_conv = try_get_conv_kinds(ins.aux, is_v14, &src_kind, &dst_kind);
            if (!valid_conv) {
                add_diagnostic(dc, "ERAB_INVALID_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CONV Aux conversion kind is invalid.", f_idx, ip);
            }
            if (!skip_def_before_use) {
                if (valid_conv && ins.b < reg_count && reg_kinds[ins.b] != src_kind) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CONV source register kind does not match conversion.", f_idx, ip);
                }
                if (ins.a < reg_count) {
                    reg_kinds[ins.a] = valid_conv ? dst_kind : REG_VOID;
                    if (reg_types != NULL) reg_types[ins.a] = -1;
                }
            }
            break;
        }

        case ERA_OP_PRINT_I32:
        case ERA_OP_PRINT_I64:
        case ERA_OP_PRINT_F32:
        case ERA_OP_PRINT_CHAR:
            if (ins.aux != 0u || ins.b != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Typed PRINT must have zero Aux, B, and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Typed PRINT register index out of bounds.", f_idx, ip);
            } else if (!skip_def_before_use) {
                RegValueKind required = (ins.op == (uint8_t)ERA_OP_PRINT_I32 || ins.op == (uint8_t)ERA_OP_PRINT_CHAR)
                    ? REG_INT32
                    : (ins.op == (uint8_t)ERA_OP_PRINT_I64 ? REG_INT64 : REG_FLOAT32);
                if (reg_kinds[ins.a] != required) {
                    add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Typed PRINT register is uninitialized or has wrong kind.", f_idx, ip);
                }
            }
            break;

        case ERA_OP_THROW:
            *out_has_fallthrough = false;
            if (ins.aux != 0u || ins.b != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": THROW must have zero Aux, B, and C operands.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": THROW register index out of bounds.", f_idx, ip);
            } else if (!skip_def_before_use) {
                if (reg_kinds[ins.a] == REG_VOID) {
                    add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": THROW register is uninitialized.", f_idx, ip);
                } else if (reg_kinds[ins.a] != REG_OBJECT_REF) {
                    add_diagnostic(dc, "ERAB_TYPE_MISMATCH", f_idx, ip,
                        "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": THROW register must hold an ObjectRef.", f_idx, ip);
                }
            }
            break;

        case ERA_OP_ISTYPE:
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": ISTYPE must have zero Aux operand.", f_idx, ip);
            }
            if ((uint32_t)ins.c >= module->type_count) {
                add_diagnostic(dc, "ERAB_BAD_TYPE", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": ISTYPE type index out of bounds.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": ISTYPE destination register out of bounds.", f_idx, ip);
            }
            if (ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": ISTYPE source register out of bounds.", f_idx, ip);
            } else if (!skip_def_before_use && reg_kinds[ins.b] != REG_OBJECT_REF) {
                add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": ISTYPE source register must hold an initialized ObjectRef.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_BOOL;
                if (reg_types != NULL) reg_types[ins.a] = -1;
            }
            break;

        case ERA_OP_CASTTYPE:
            if (ins.aux != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CASTTYPE must have zero Aux operand.", f_idx, ip);
            }
            if ((uint32_t)ins.c >= module->type_count) {
                add_diagnostic(dc, "ERAB_BAD_TYPE", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CASTTYPE type index out of bounds.", f_idx, ip);
            }
            if (ins.a >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CASTTYPE destination register out of bounds.", f_idx, ip);
            }
            if (ins.b >= reg_count) {
                add_diagnostic(dc, "ERAB_REG_OUT_OF_BOUNDS", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CASTTYPE source register out of bounds.", f_idx, ip);
            } else if (!skip_def_before_use && reg_kinds[ins.b] != REG_OBJECT_REF) {
                add_diagnostic(dc, "ERAB_UNINITIALIZED_REG", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": CASTTYPE source register must hold an initialized ObjectRef.", f_idx, ip);
            }
            if (!skip_def_before_use && ins.a < reg_count) {
                reg_kinds[ins.a] = REG_OBJECT_REF;
                if (reg_types != NULL) {
                    reg_types[ins.a] = ((uint32_t)ins.c < module->type_count) ? (int32_t)ins.c : -1;
                }
            }
            break;

        case ERA_OP_HALT:
            *out_has_fallthrough = false;
            if (ins.aux != 0u || ins.a != 0u || ins.b != 0u || ins.c != 0u) {
                add_diagnostic(dc, "ERAB_NONZERO_UNUSED_OPERAND", f_idx, ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": HALT must have zero Aux, A, B, and C operands.", f_idx, ip);
            }
            break;

        default:
            add_diagnostic(
                dc,
                "ERAB_UNKNOWN_OPCODE",
                f_idx,
                ip,
                "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Unknown opcode 0x%02X.",
                f_idx,
                ip,
                (unsigned int)ins.op);
            break;
    }
}

typedef struct CfgWorkQueue {
    uint32_t *ring;
    uint32_t  cap;
    uint32_t  head;
    uint32_t  tail;
    uint32_t  count;
    uint8_t  *in_queue;
} CfgWorkQueue;

static void cfg_queue_push(CfgWorkQueue *q, uint32_t local_ip) {
    if (!q->in_queue[local_ip]) {
        q->in_queue[local_ip] = 1u;
        q->ring[q->tail] = local_ip;
        q->tail = (q->tail + 1u == q->cap) ? 0u : (q->tail + 1u);
        q->count++;
    }
}

static uint32_t cfg_queue_pop(CfgWorkQueue *q) {
    uint32_t v = q->ring[q->head];
    q->head = (q->head + 1u == q->cap) ? 0u : (q->head + 1u);
    q->count--;
    q->in_queue[v] = 0u;
    return v;
}

static bool merge_state(
    uint8_t       *visited,
    RegValueKind **entry_kinds,
    int32_t      **entry_types,
    bool           track_types,
    uint32_t       target_ip,
    const RegValueKind *incoming_kinds,
    const int32_t      *incoming_types,
    uint16_t       reg_count,
    CfgWorkQueue  *q)
{
    if (!visited[target_ip]) {
        if (reg_count > 0u) {
            RegValueKind *kbuf = (RegValueKind *)malloc((size_t)reg_count * sizeof(RegValueKind));
            if (kbuf == NULL) {
                return false;
            }
            memcpy(kbuf, incoming_kinds, (size_t)reg_count * sizeof(RegValueKind));
            entry_kinds[target_ip] = kbuf;

            if (track_types) {
                int32_t *tbuf = (int32_t *)malloc((size_t)reg_count * sizeof(int32_t));
                if (tbuf == NULL) {
                    return false;
                }
                memcpy(tbuf, incoming_types, (size_t)reg_count * sizeof(int32_t));
                entry_types[target_ip] = tbuf;
            }
        }
        visited[target_ip] = 1u;
        cfg_queue_push(q, target_ip);
        return true;
    }

    if (reg_count == 0u) {
        return true;
    }

    RegValueKind *target_kinds = entry_kinds[target_ip];
    int32_t *target_types = track_types ? entry_types[target_ip] : NULL;
    bool changed = false;

    for (uint16_t r = 0u; r < reg_count; r++) {
        if (target_kinds[r] != incoming_kinds[r] && target_kinds[r] != REG_VOID) {
            target_kinds[r] = REG_VOID;
            if (target_types != NULL) {
                target_types[r] = -1;
            }
            changed = true;
        } else if (track_types &&
                   target_kinds[r] == REG_OBJECT_REF &&
                   target_types[r] != incoming_types[r] &&
                   target_types[r] != -1) {
            target_types[r] = -1;
            changed = true;
        }
    }

    if (changed) {
        cfg_queue_push(q, target_ip);
    }
    return true;
}

static void validate_function_cfg(
    const EraErabModule    *module,
    const EraFunctionEntry *fn,
    int32_t                 f_idx,
    bool                    is_v11,
    bool                    is_v12,
    bool                    is_v13,
    bool                    is_v14,
    bool                    is_v17,
    DiagCollector          *dc)
{
    uint16_t reg_count = fn->register_count;
    uint32_t start = fn->code_offset;
    uint32_t len = fn->code_length;
    bool track_types = (reg_count > 0u && module->type_count > 0u);

    const EraExceptionHandler **func_handlers = NULL;
    uint32_t func_handler_count = 0u;

    uint8_t *visited = NULL;
    uint8_t *in_queue = NULL;
    uint32_t *queue_ring = NULL;
    RegValueKind **entry_kinds = NULL;
    int32_t **entry_types = NULL;
    RegValueKind *next_kinds = NULL;
    int32_t *next_types = NULL;
    RegValueKind *handler_kinds = NULL;
    int32_t *handler_types = NULL;

    if (is_v14 && module->exception_handler_count > 0u) {
        for (uint32_t h = 0u; h < module->exception_handler_count; h++) {
            const EraExceptionHandler *eh = &module->exception_handlers[h];
            if (eh->func_index == (uint32_t)f_idx &&
                eh->try_start_offset < eh->try_end_offset &&
                eh->try_end_offset <= fn->code_length &&
                eh->handler_offset < fn->code_length &&
                eh->catch_reg < reg_count &&
                (eh->catch_type_id == -1 ||
                 (eh->catch_type_id >= 0 && (uint32_t)eh->catch_type_id < module->type_count))) {
                func_handler_count++;
            }
        }
        if (func_handler_count > 0u) {
            func_handlers = (const EraExceptionHandler **)malloc((size_t)func_handler_count * sizeof(const EraExceptionHandler *));
            if (func_handlers == NULL) {
                add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, -1, "Out of memory collecting function exception handlers.");
                goto cleanup;
            }
            uint32_t out_h = 0u;
            for (uint32_t h = 0u; h < module->exception_handler_count; h++) {
                const EraExceptionHandler *eh = &module->exception_handlers[h];
                if (eh->func_index == (uint32_t)f_idx &&
                    eh->try_start_offset < eh->try_end_offset &&
                    eh->try_end_offset <= fn->code_length &&
                    eh->handler_offset < fn->code_length &&
                    eh->catch_reg < reg_count &&
                    (eh->catch_type_id == -1 ||
                     (eh->catch_type_id >= 0 && (uint32_t)eh->catch_type_id < module->type_count))) {
                    func_handlers[out_h++] = eh;
                }
            }
        }
    }

    visited = (uint8_t *)calloc((size_t)len, 1u);
    in_queue = (uint8_t *)calloc((size_t)len, 1u);
    queue_ring = (uint32_t *)malloc((size_t)len * sizeof(uint32_t));
    if (visited == NULL || in_queue == NULL || queue_ring == NULL) {
        add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, -1, "Out of memory allocating CFG structures.");
        goto cleanup;
    }

    if (reg_count > 0u) {
        entry_kinds = (RegValueKind **)calloc((size_t)len, sizeof(RegValueKind *));
        next_kinds = (RegValueKind *)malloc((size_t)reg_count * sizeof(RegValueKind));
        if (entry_kinds == NULL || next_kinds == NULL) {
            add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, -1, "Out of memory allocating CFG register state.");
            goto cleanup;
        }
        if (track_types) {
            entry_types = (int32_t **)calloc((size_t)len, sizeof(int32_t *));
            next_types = (int32_t *)malloc((size_t)reg_count * sizeof(int32_t));
            if (entry_types == NULL || next_types == NULL) {
                add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, -1, "Out of memory allocating CFG type state.");
                goto cleanup;
            }
        }
        if (func_handler_count > 0u) {
            handler_kinds = (RegValueKind *)malloc((size_t)reg_count * sizeof(RegValueKind));
            if (handler_kinds == NULL) {
                add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, -1, "Out of memory allocating handler state.");
                goto cleanup;
            }
            if (track_types) {
                handler_types = (int32_t *)malloc((size_t)reg_count * sizeof(int32_t));
                if (handler_types == NULL) {
                    add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, -1, "Out of memory allocating handler type state.");
                    goto cleanup;
                }
            }
        }

        for (uint16_t r = 0u; r < fn->arity; r++) {
            next_kinds[r] = get_param_kind(fn, (uint32_t)r);
            if (next_types != NULL) next_types[r] = -1;
        }
        for (uint16_t r = fn->arity; r < reg_count; r++) {
            next_kinds[r] = REG_VOID;
            if (next_types != NULL) next_types[r] = -1;
        }
    }

    CfgWorkQueue q;
    q.ring = queue_ring;
    q.cap = len;
    q.head = 0u;
    q.tail = 0u;
    q.count = 0u;
    q.in_queue = in_queue;

    if (!merge_state(visited, entry_kinds, entry_types, track_types, 0u, next_kinds, next_types, reg_count, &q)) {
        add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, -1, "Out of memory initializing CFG entry state.");
        goto cleanup;
    }

    uint64_t max_step_guard = ((uint64_t)len + 1ULL) * ((uint64_t)reg_count * 2ULL + 8ULL);
    uint64_t guard_steps = 0ULL;

    while (q.count > 0u && !diag_full(dc) && guard_steps < max_step_guard) {
        guard_steps++;
        uint32_t local_ip = cfg_queue_pop(&q);
        int32_t ip = (int32_t)(start + local_ip);
        EraInstruction ins = module->instructions[start + local_ip];

        if (func_handler_count > 0u) {
            for (uint32_t h = 0u; h < func_handler_count; h++) {
                const EraExceptionHandler *eh = func_handlers[h];
                if (local_ip >= eh->try_start_offset && local_ip < eh->try_end_offset) {
                    if (reg_count > 0u) {
                        memcpy(handler_kinds, entry_kinds[local_ip], (size_t)reg_count * sizeof(RegValueKind));
                        handler_kinds[eh->catch_reg] = REG_OBJECT_REF;
                        if (track_types) {
                            memcpy(handler_types, entry_types[local_ip], (size_t)reg_count * sizeof(int32_t));
                            handler_types[eh->catch_reg] = (eh->catch_type_id >= 0) ? eh->catch_type_id : -1;
                        }
                    }
                    if (!merge_state(visited, entry_kinds, entry_types, track_types, eh->handler_offset, handler_kinds, handler_types, reg_count, &q)) {
                        add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, ip, "Out of memory propagating handler CFG state.");
                        goto cleanup;
                    }
                }
            }
        }

        if (reg_count > 0u) {
            memcpy(next_kinds, entry_kinds[local_ip], (size_t)reg_count * sizeof(RegValueKind));
            if (track_types) {
                memcpy(next_types, entry_types[local_ip], (size_t)reg_count * sizeof(int32_t));
            }
        }

        bool has_fallthrough = true;
        int64_t jump_target = -1;
        validate_and_step_instruction(
            module,
            fn,
            f_idx,
            ip,
            len,
            ins,
            is_v11,
            is_v12,
            is_v13,
            is_v14,
            is_v17,
            reg_count,
            next_kinds,
            next_types,
            false,
            dc,
            &has_fallthrough,
            &jump_target);

        if (jump_target >= 0 && (uint64_t)jump_target < (uint64_t)len) {
            if (!merge_state(visited, entry_kinds, entry_types, track_types, (uint32_t)jump_target, next_kinds, next_types, reg_count, &q)) {
                add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, ip, "Out of memory propagating jump CFG state.");
                goto cleanup;
            }
        }

        if (has_fallthrough) {
            uint32_t next_local_ip = local_ip + 1u;
            if (next_local_ip >= len) {
                add_diagnostic(
                    dc,
                    "ERAB_MISSING_TERMINATOR",
                    f_idx,
                    ip,
                    "Invalid instruction in function %" PRId32 " at ip %" PRId32 ": Control flow falls off end of function without RET or HALT.",
                    f_idx,
                    ip);
            } else {
                if (!merge_state(visited, entry_kinds, entry_types, track_types, next_local_ip, next_kinds, next_types, reg_count, &q)) {
                    add_diagnostic(dc, "ERAB_INTERNAL_OOM", f_idx, ip, "Out of memory propagating fallthrough CFG state.");
                    goto cleanup;
                }
            }
        }
    }

    /* Structurally validate unreachable instructions so dead code cannot hide bad opcodes/operands. */
    if (reg_count > 0u) {
        memset(next_kinds, 0, (size_t)reg_count * sizeof(RegValueKind));
        if (next_types != NULL) {
            for (uint16_t r = 0u; r < reg_count; r++) {
                next_types[r] = -1;
            }
        }
    }
    for (uint32_t local_ip = 0u; local_ip < len && !diag_full(dc); local_ip++) {
        if (visited[local_ip]) {
            continue;
        }
        int32_t ip = (int32_t)(start + local_ip);
        EraInstruction ins = module->instructions[start + local_ip];
        bool unused_fallthrough = true;
        int64_t unused_jump = -1;
        validate_and_step_instruction(
            module,
            fn,
            f_idx,
            ip,
            len,
            ins,
            is_v11,
            is_v12,
            is_v13,
            is_v14,
            is_v17,
            reg_count,
            next_kinds,
            next_types,
            true,
            dc,
            &unused_fallthrough,
            &unused_jump);
    }

cleanup:
    if (entry_kinds != NULL) {
        for (uint32_t i = 0u; i < len; i++) {
            free(entry_kinds[i]);
        }
        free(entry_kinds);
    }
    if (entry_types != NULL) {
        for (uint32_t i = 0u; i < len; i++) {
            free(entry_types[i]);
        }
        free(entry_types);
    }
    free(handler_types);
    free(handler_kinds);
    free(next_types);
    free(next_kinds);
    free(queue_ring);
    free(in_queue);
    free(visited);
    free(func_handlers);
}

bool era_erab_validate(
    const EraErabModule   *module,
    const EraLoaderLimits *limits,
    EraValidationResult   *out_result)
{
    if (out_result != NULL) {
        era_validation_result_free(out_result);
        era_validation_result_init(out_result);
    }

    DiagCollector dc;
    dc.res = out_result;
    dc.has_error = false;

    EraLoaderLimits effective_limits;
    if (limits == NULL) {
        effective_limits = era_loader_limits_default();
        limits = &effective_limits;
    } else {
        char lim_err[128];
        if (!era_loader_limits_valid(limits, lim_err, sizeof(lim_err))) {
            add_diagnostic(&dc, "ERAB_BAD_LIMITS", -1, -1, "%s", lim_err);
            return false;
        }
    }

    /* 1. Module header & section lists */
    if (module == NULL) {
        add_diagnostic(&dc, "ERAB_NULL_MODULE", -1, -1, "Module is null.");
        return false;
    }

    if (module->magic[0] != 0x45u ||
        module->magic[1] != 0x52u ||
        module->magic[2] != 0x41u ||
        module->magic[3] != 0x42u) {
        add_diagnostic(&dc, "ERAB_BAD_MAGIC", -1, -1, "Invalid .erab magic header.");
    }

    bool is_v11 = false;
    bool is_v12 = false;
    bool is_v13 = false;
    bool is_v14 = false;
    bool is_v16 = false;
    bool is_v17 = false;
    if (module->major_version != ERA_ERAB_MAJOR_VERSION ||
        module->minor_version > ERA_ERAB_V17_MINOR_VERSION) {
        add_diagnostic(
            &dc,
            "ERAB_BAD_VERSION",
            -1,
            -1,
            "Unsupported .erab version %" PRIu16 ".%" PRIu16 ".",
            module->major_version,
            module->minor_version);
    } else {
        is_v11 = (module->minor_version >= ERA_ERAB_V11_MINOR_VERSION);
        is_v12 = (module->minor_version >= ERA_ERAB_V12_MINOR_VERSION);
        is_v13 = (module->minor_version >= ERA_ERAB_V13_MINOR_VERSION);
        is_v14 = (module->minor_version >= ERA_ERAB_V14_MINOR_VERSION);
        is_v16 = (module->minor_version >= ERA_ERAB_V16_MINOR_VERSION);
        is_v17 = (module->minor_version >= ERA_ERAB_V17_MINOR_VERSION);
    }

    if (module->flags != 0u) {
        add_diagnostic(&dc, "ERAB_BAD_FLAGS", -1, -1, "Unsupported .erab flags: %" PRIu32 ".", module->flags);
    }

    bool has_symbols   = (module->symbol_count == 0u || module->symbols != NULL);
    bool has_constants = (module->constant_count == 0u || module->constants != NULL);
    bool has_functions = (module->function_count == 0u || module->functions != NULL);
    bool has_instrs    = (module->instruction_count == 0u || module->instructions != NULL);
    bool has_types     = (module->type_count == 0u || module->types != NULL);
    bool has_sigs      = (module->signature_count == 0u || module->signatures != NULL);
    bool has_handlers  = (module->exception_handler_count == 0u || module->exception_handlers != NULL);
    bool has_sources   = (module->source_file_count == 0u || module->source_files != NULL);
    bool has_lines     = (module->line_table_count == 0u || module->line_tables != NULL);

    if (!has_symbols || !has_constants || !has_functions || !has_instrs ||
        !has_types || !has_sigs || !has_handlers || !has_sources || !has_lines) {
        add_diagnostic(&dc, "ERAB_NULL_SECTION", -1, -1, "Module contains uninitialized section list.");
    }

    uint32_t sym_count        = has_symbols ? module->symbol_count : 0u;
    uint32_t const_count      = has_constants ? module->constant_count : 0u;
    uint32_t func_count       = has_functions ? module->function_count : 0u;
    uint32_t instr_count      = has_instrs ? module->instruction_count : 0u;
    uint32_t type_count       = has_types ? module->type_count : 0u;
    uint32_t sig_count        = has_sigs ? module->signature_count : 0u;
    uint32_t handler_count    = has_handlers ? module->exception_handler_count : 0u;
    uint32_t source_count     = has_sources ? module->source_file_count : 0u;
    uint32_t line_table_count = has_lines ? module->line_table_count : 0u;

    if (has_symbols && sym_count > limits->max_symbols) {
        add_diagnostic(&dc, "ERAB_LIMIT_EXCEEDED", -1, -1,
            "Symbol count (%" PRIu32 ") exceeds MaxSymbols (%" PRIu32 ").", sym_count, limits->max_symbols);
    }
    if (has_constants && const_count > limits->max_constants) {
        add_diagnostic(&dc, "ERAB_LIMIT_EXCEEDED", -1, -1,
            "Constant count (%" PRIu32 ") exceeds MaxConstants (%" PRIu32 ").", const_count, limits->max_constants);
    }
    if (has_functions && func_count > limits->max_functions) {
        add_diagnostic(&dc, "ERAB_LIMIT_EXCEEDED", -1, -1,
            "Function count (%" PRIu32 ") exceeds MaxFunctions (%" PRIu32 ").", func_count, limits->max_functions);
    }
    if (has_types && type_count > limits->max_functions) {
        add_diagnostic(&dc, "ERAB_LIMIT_EXCEEDED", -1, -1,
            "Type count (%" PRIu32 ") exceeds limit (%" PRIu32 ").", type_count, limits->max_functions);
    }
    if (has_sigs && sig_count > ERA_LIMIT_MAX_SIGNATURES) {
        add_diagnostic(&dc, "ERAB_LIMIT_EXCEEDED", -1, -1,
            "Signature count (%" PRIu32 ") exceeds maximum (256).", sig_count);
    }
    if (has_instrs && instr_count > limits->max_instructions) {
        add_diagnostic(&dc, "ERAB_LIMIT_EXCEEDED", -1, -1,
            "Instruction count (%" PRIu32 ") exceeds MaxInstructions (%" PRIu32 ").", instr_count, limits->max_instructions);
    }
    if (has_handlers && handler_count > limits->max_instructions) {
        add_diagnostic(&dc, "ERAB_LIMIT_EXCEEDED", -1, -1,
            "Exception handler count (%" PRIu32 ") exceeds limit (%" PRIu32 ").", handler_count, limits->max_instructions);
    }
    if (has_sources && source_count > limits->max_source_files) {
        add_diagnostic(&dc, "ERAB_LIMIT_EXCEEDED", -1, -1,
            "Source file count (%" PRIu32 ") exceeds MaxSourceFiles (%" PRIu32 ").", source_count, limits->max_source_files);
    }
    if (has_lines && line_table_count > limits->max_functions) {
        add_diagnostic(&dc, "ERAB_LIMIT_EXCEEDED", -1, -1,
            "Line table count (%" PRIu32 ") exceeds MaxFunctions (%" PRIu32 ").", line_table_count, limits->max_functions);
    }

    if (has_functions && (module->entry_func_index < -1 || (module->entry_func_index >= 0 && (uint32_t)module->entry_func_index >= func_count))) {
        add_diagnostic(&dc, "ERAB_BAD_ENTRY_INDEX", -1, -1, "EntryFuncIndex is out of range.");
    }

    /* 2. Symbol table */
    if (has_symbols && sym_count <= limits->max_symbols) {
        for (uint32_t i = 0u; i < sym_count && !diag_full(&dc); i++) {
            if (module->symbols[i].data == NULL) {
                add_diagnostic(&dc, "ERAB_NULL_SYMBOL", -1, -1, "Symbol at index %" PRIu32 " is null.", i);
            }
        }
    }

    /* 3. Constant pool */
    if (has_constants && const_count <= limits->max_constants) {
        for (uint32_t i = 0u; i < const_count && !diag_full(&dc); i++) {
            const EraConstantEntry *c = &module->constants[i];
            bool valid_tag = (c->tag == (uint8_t)ERA_CONST_NUMBER || c->tag == (uint8_t)ERA_CONST_UTF8_STRING) ||
                (is_v13 && (c->tag == (uint8_t)ERA_CONST_INT64 || c->tag == (uint8_t)ERA_CONST_FLOAT32));
            if (!valid_tag) {
                add_diagnostic(&dc, "ERAB_BAD_CONST_TAG", -1, -1,
                    "Invalid constant tag %" PRIu8 " at index %" PRIu32 ".", c->tag, i);
            } else if (c->tag == (uint8_t)ERA_CONST_UTF8_STRING && has_symbols && c->as.string_sym_idx >= sym_count) {
                add_diagnostic(&dc, "ERAB_BAD_CONST_SYMBOL", -1, -1,
                    "String constant at index %" PRIu32 " references invalid symbol %" PRIu32 ".", i, c->as.string_sym_idx);
            }
        }
    }

    /* 3b. Type descriptors (v1.1+) & signature table (v1.2+) */
    if (has_types && type_count <= limits->max_functions && has_symbols) {
        validate_type_table(module, is_v11, is_v13, &dc);
    }
    if (has_sigs && sig_count <= ERA_LIMIT_MAX_SIGNATURES) {
        validate_signature_table(module, is_v12, is_v13, &dc);
    }

    /* 4. Function table */
    if (has_functions && func_count <= limits->max_functions) {
        for (uint32_t f_u = 0u; f_u < func_count && !diag_full(&dc); f_u++) {
            int32_t f_idx = (int32_t)f_u;
            const EraFunctionEntry *fn = &module->functions[f_u];

            if (has_symbols) {
                if (fn->name_sym_idx >= sym_count) {
                    add_diagnostic(&dc, "ERAB_BAD_FUNC_NAME_SYMBOL", f_idx, -1,
                        "Function %" PRId32 " references invalid name symbol %" PRIu32 ".", f_idx, fn->name_sym_idx);
                } else {
                    const EraSymbol *fn_sym = &module->symbols[fn->name_sym_idx];
                    if (fn_sym->data != NULL && fn_sym->byte_len == 0u) {
                        bool is_valid_entry_empty = (f_idx == module->entry_func_index && module->entry_func_index >= 0);
                        if (!is_valid_entry_empty) {
                            add_diagnostic(&dc, "ERAB_EMPTY_FUNC_NAME", f_idx, -1,
                                "Function %" PRId32 " must have a non-empty name.", f_idx);
                        }
                    }
                }
            }

            if (fn->arity > ERA_LIMIT_MAX_FUNCTION_ARITY) {
                add_diagnostic(&dc, "ERAB_BAD_ARITY", f_idx, -1,
                    "Function %" PRId32 " arity %" PRIu16 " exceeds maximum 255.", f_idx, fn->arity);
            }
            if (fn->register_count < fn->arity) {
                add_diagnostic(&dc, "ERAB_REG_LESS_THAN_ARITY", f_idx, -1,
                    "Function %" PRId32 " RegisterCount (%" PRIu16 ") is less than Arity (%" PRIu16 ").",
                    f_idx, fn->register_count, fn->arity);
            }
            if ((uint32_t)fn->register_count > limits->max_registers_per_function) {
                add_diagnostic(&dc, "ERAB_REG_LIMIT_EXCEEDED", f_idx, -1,
                    "Function %" PRId32 " RegisterCount (%" PRIu16 ") exceeds MaxRegistersPerFunction (%" PRIu32 ").",
                    f_idx, fn->register_count, limits->max_registers_per_function);
            }
            if (!is_valid_return_kind(fn->return_kind, is_v11, is_v13)) {
                add_diagnostic(&dc, "ERAB_BAD_RETURN_KIND", f_idx, -1,
                    "Function %" PRId32 " has invalid ReturnKind %" PRIu8 ".", f_idx, fn->return_kind);
            }
            if (fn->param_kinds != NULL) {
                if (fn->param_kinds_count != (uint32_t)fn->arity) {
                    add_diagnostic(&dc, "ERAB_BAD_PARAM_KIND", f_idx, -1,
                        "Function %" PRId32 " ParamKinds length does not match Arity.", f_idx);
                } else {
                    for (uint32_t p = 0u; p < fn->param_kinds_count; p++) {
                        if (!is_valid_value_kind(fn->param_kinds[p], is_v11, is_v13)) {
                            add_diagnostic(&dc, "ERAB_BAD_PARAM_KIND", f_idx, -1,
                                "Function %" PRId32 " parameter %" PRIu32 " has unsupported kind %" PRIu8 ".",
                                f_idx, p, fn->param_kinds[p]);
                        }
                    }
                }
            }
            if (fn->reserved != 0u || fn->reserved2 != 0u || fn->reserved3 != 0u) {
                add_diagnostic(&dc, "ERAB_NONZERO_RESERVED", f_idx, -1,
                    "Function %" PRId32 " has non-zero reserved field.", f_idx);
            }
        }

        if (!diag_full(&dc) &&
            module->entry_func_index >= 0 &&
            (uint32_t)module->entry_func_index < func_count &&
            module->functions[(uint32_t)module->entry_func_index].arity != 0u) {
            add_diagnostic(&dc, "ERAB_ENTRY_NONZERO_ARITY", module->entry_func_index, -1,
                "Entry function must have arity 0.");
        }
    }

    /* 5. Pairwise disjoint non-empty slices (CodeLength >= 1) */
    if (has_functions && has_instrs && func_count <= limits->max_functions && instr_count <= limits->max_instructions) {
        FunctionSlice *slices = NULL;
        uint32_t slice_count = 0u;
        if (func_count > 0u) {
            slices = (FunctionSlice *)malloc((size_t)func_count * sizeof(FunctionSlice));
            if (slices == NULL) {
                add_diagnostic(&dc, "ERAB_INTERNAL_OOM", -1, -1, "Out of memory validating function slices.");
                return false;
            }
        }

        for (uint32_t f_u = 0u; f_u < func_count && !diag_full(&dc); f_u++) {
            int32_t f_idx = (int32_t)f_u;
            const EraFunctionEntry *fn = &module->functions[f_u];
            if (fn->code_length < 1u) {
                add_diagnostic(&dc, "ERAB_EMPTY_FUNC_SLICE", f_idx, -1,
                    "Function %" PRId32 " has empty code slice (CodeLength == 0).", f_idx);
                continue;
            }
            uint64_t end = (uint64_t)fn->code_offset + (uint64_t)fn->code_length;
            if (end > (uint64_t)instr_count) {
                add_diagnostic(&dc, "ERAB_SLICE_OUT_OF_BOUNDS", f_idx, -1,
                    "Function %" PRId32 " code slice exceeds instruction stream length.", f_idx);
                continue;
            }
            slices[slice_count].start = fn->code_offset;
            slices[slice_count].end = end;
            slices[slice_count].func_index = f_idx;
            slice_count++;
        }

        if (!diag_full(&dc) && slice_count > 1u) {
            qsort(slices, (size_t)slice_count, sizeof(FunctionSlice), compare_function_slice);
            uint64_t max_end = slices[0].end;
            for (uint32_t i = 1u; i < slice_count && !diag_full(&dc); i++) {
                if ((uint64_t)slices[i].start < max_end) {
                    add_diagnostic(&dc, "ERAB_SLICE_OVERLAP", slices[i].func_index, -1,
                        "Function %" PRId32 " code slice overlaps another function slice.", slices[i].func_index);
                }
                if (slices[i].end > max_end) {
                    max_end = slices[i].end;
                }
            }
        }

        free(slices);
    }

    /* 5b. Exception handler table (v1.4+) */
    if (has_handlers && handler_count <= limits->max_instructions && has_functions && has_types) {
        validate_exception_handler_table(module, is_v14, &dc);
    }

    /* 5c. Source files and per-function line tables (v1.6+) */
    if (has_sources && has_lines &&
        source_count <= limits->max_source_files &&
        line_table_count <= limits->max_functions &&
        has_symbols && has_functions) {
        validate_line_tables(module, is_v16, limits, &dc);
    }

    /* 6. Per-function CFG dataflow, termination, canonical operands, and type safety */
    if (has_functions && has_instrs &&
        has_constants && has_types && has_sigs && has_handlers &&
        func_count <= limits->max_functions && instr_count <= limits->max_instructions) {
        for (uint32_t f_u = 0u; f_u < func_count && !diag_full(&dc); f_u++) {
            const EraFunctionEntry *fn = &module->functions[f_u];
            if (fn->code_length < 1u ||
                (uint64_t)fn->code_offset + (uint64_t)fn->code_length > (uint64_t)instr_count ||
                fn->arity > ERA_LIMIT_MAX_FUNCTION_ARITY ||
                fn->register_count < fn->arity ||
                (uint32_t)fn->register_count > limits->max_registers_per_function) {
                continue;
            }
            validate_function_cfg(module, fn, (int32_t)f_u, is_v11, is_v12, is_v13, is_v14, is_v17, &dc);
        }
    }

    return !dc.has_error;
}
