#if !defined(_POSIX_C_SOURCE) && (defined(__unix__) || defined(__APPLE__))
#define _POSIX_C_SOURCE 200809L
#endif

#include "era/vm.h"

#include <ctype.h>
#include <errno.h>
#include <inttypes.h>
#include <limits.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#if defined(__unix__) || defined(__APPLE__)
#include <dirent.h>
#include <regex.h>
#include <sys/stat.h>
#endif

static inline void vm_set_num(EraValue *dst, double v) {
    dst->kind = (uint8_t)ERA_VAL_NUMBER;
    dst->as.number = v;
}

static inline void vm_set_i32(EraValue *dst, int32_t v) {
    dst->kind = (uint8_t)ERA_VAL_INT32;
    dst->as.i32 = v;
}

static inline void vm_set_i64(EraValue *dst, int64_t v) {
    dst->kind = (uint8_t)ERA_VAL_INT64;
    dst->as.i64 = v;
}

static inline void vm_set_f32(EraValue *dst, float v) {
    dst->kind = (uint8_t)ERA_VAL_FLOAT32;
    dst->as.f32 = v;
}

static inline void vm_set_bool(EraValue *dst, bool v) {
    dst->kind = (uint8_t)ERA_VAL_BOOL;
    dst->as.b = v;
}

static inline void vm_set_obj(EraValue *dst, EraObj *p) {
    dst->kind = (uint8_t)ERA_VAL_OBJECT_REF;
    dst->as.obj = p;
}

static inline void vm_set_null(EraValue *dst) {
    dst->kind = (uint8_t)ERA_VAL_OBJECT_REF;
    dst->as.obj = NULL;
}

typedef struct CallFrame {
    uint32_t  func_index;
    uint32_t  code_offset;
    uint32_t  code_length;
    uint32_t  ip_rel;
    uint32_t  reg_base;
    uint16_t  reg_count;
    uint16_t  ret_dest_reg;
    bool      has_ret_dest;
    bool      is_closure_call;
    EraObj   *closure_obj;
} CallFrame;

typedef struct VmState {
    const EraErabModule *module;
    EraGcHeap            heap;
    EraVmOptions         opts;
    CallFrame           *frames;
    uint32_t             frame_count;
    uint32_t             frame_cap;
    EraValue            *reg_stack;
    uint32_t             reg_top;
    uint32_t             reg_cap;
    uint64_t             steps;
    bool                 has_error;
    bool                 exited;
    int                  exit_code;
    char                 error_msg[512];
} VmState;

EraVmOptions era_vm_options_default(void) {
    EraVmOptions o;
    memset(&o, 0, sizeof(o));
    o.max_steps = ERA_VM_DEFAULT_MAX_STEPS;
    o.max_heap_bytes = 256u * 1024u * 1024u;
    o.gc_stress = false;
    o.verify_heap = false;
    o.stdout_file = stdout;
    o.stderr_file = stderr;
    o.argc = 0;
    o.argv = NULL;
    o.nebula_host = NULL;
    return o;
}

static void vm_scan_roots(EraGcVisitFn visit, void *visit_ctx, void *scanner_ctx) {
    VmState *vm = (VmState *)scanner_ctx;
    for (uint32_t f = 0u; f < vm->frame_count; f++) {
        CallFrame *cf = &vm->frames[f];
        if (cf->closure_obj != NULL) {
            visit(cf->closure_obj, visit_ctx);
        }
        if (cf->reg_count > 0u) {
            EraValue *frame_regs = vm->reg_stack + cf->reg_base;
            for (uint16_t r = 0u; r < cf->reg_count; r++) {
                if (frame_regs[r].kind == (uint8_t)ERA_VAL_OBJECT_REF && frame_regs[r].as.obj != NULL) {
                    visit(frame_regs[r].as.obj, visit_ctx);
                }
            }
        }
    }
}

static bool lookup_source_line(const EraErabModule *mod, uint32_t func_index, uint32_t ip_rel, const char **out_file, uint32_t *out_line) {
    if (mod->minor_version < ERA_ERAB_V16_MINOR_VERSION || mod->line_table_count == 0u) {
        return false;
    }
    for (uint32_t t = 0u; t < mod->line_table_count; t++) {
        const EraFunctionLineTable *lt = &mod->line_tables[t];
        if (lt->func_index != func_index || lt->entry_count == 0u) {
            continue;
        }
        uint32_t best_src = lt->entries[0].source_index;
        uint32_t best_line = lt->entries[0].line;
        for (uint32_t e = 0u; e < lt->entry_count; e++) {
            if (lt->entries[e].ip_offset <= ip_rel) {
                best_src = lt->entries[e].source_index;
                best_line = lt->entries[e].line;
            } else {
                break;
            }
        }
        if (best_src < mod->source_file_count) {
            uint32_t sym = mod->source_files[best_src].path_sym_idx;
            if (sym < mod->symbol_count && mod->symbols[sym].data != NULL) {
                *out_file = mod->symbols[sym].data;
                *out_line = best_line;
                return true;
            }
        }
    }
    return false;
}

static void vm_set_error(VmState *vm, const char *msg) {
    if (vm->has_error) return;
    vm->has_error = true;
    const char *src_file = NULL;
    uint32_t src_line = 0u;
    if (vm->frame_count > 0u) {
        const CallFrame *top = &vm->frames[vm->frame_count - 1u];
        uint32_t rel = (top->ip_rel > 0u) ? (top->ip_rel - 1u) : 0u;
        if (lookup_source_line(vm->module, top->func_index, rel, &src_file, &src_line)) {
            snprintf(vm->error_msg, sizeof(vm->error_msg), "%s:%" PRIu32 ": %s", src_file, src_line, msg);
            return;
        }
    }
    snprintf(vm->error_msg, sizeof(vm->error_msg), "%s", msg);
}

static EraValue default_value_for_kind(uint8_t kind) {
    switch (kind) {
        case ERA_VAL_NUMBER:     return era_val_number(0.0);
        case ERA_VAL_OBJECT_REF: return era_val_null();
        case ERA_VAL_BOOL:       return era_val_bool(false);
        case ERA_VAL_INT32:      return era_val_i32(0);
        case ERA_VAL_INT64:      return era_val_i64(0);
        case ERA_VAL_FLOAT32:    return era_val_f32(0.0f);
        default:                 return era_val_void();
    }
}

static bool values_equal(EraValue a, EraValue b) {
    if (a.kind != b.kind) return false;
    switch (a.kind) {
        case ERA_VAL_NUMBER:     return a.as.number == b.as.number;
        case ERA_VAL_BOOL:       return a.as.b == b.as.b;
        case ERA_VAL_INT32:      return a.as.i32 == b.as.i32;
        case ERA_VAL_INT64:      return a.as.i64 == b.as.i64;
        case ERA_VAL_FLOAT32:    return a.as.f32 == b.as.f32;
        case ERA_VAL_OBJECT_REF:
            if (a.as.obj == b.as.obj) return true;
            if (a.as.obj == NULL || b.as.obj == NULL) return false;
            if (a.as.obj->kind == (uint8_t)ERA_OBJ_STRING && b.as.obj->kind == (uint8_t)ERA_OBJ_STRING) {
                return era_str_equals((const EraStringObj *)a.as.obj, (const EraStringObj *)b.as.obj);
            }
            return false;
        default:
            return false;
    }
}

static void print_double(FILE *out, double v) {
    if (v == 0.0) {
        fputs("0\n", out);
        return;
    }
    if (isnan(v)) {
        fputs("NaN\n", out);
        return;
    }
    if (isinf(v)) {
        fputs(v < 0.0 ? "-Infinity\n" : "Infinity\n", out);
        return;
    }
    fprintf(out, "%.15g\n", v);
}

static void print_float(FILE *out, float v) {
    if (v == 0.0f) {
        fputs("0\n", out);
        return;
    }
    if (isnan(v)) {
        fputs("NaN\n", out);
        return;
    }
    if (isinf(v)) {
        fputs(v < 0.0f ? "-Infinity\n" : "Infinity\n", out);
        return;
    }
    fprintf(out, "%.7g\n", (double)v);
}

static void print_utf8_char(FILE *out, int32_t code) {
    uint32_t cp = (uint32_t)(code & 0xFFFF);
    if (cp < 0x80u) {
        fputc((int)cp, out);
    } else if (cp < 0x800u) {
        fputc((int)(0xC0u | (cp >> 6)), out);
        fputc((int)(0x80u | (cp & 0x3Fu)), out);
    } else {
        fputc((int)(0xE0u | (cp >> 12)), out);
        fputc((int)(0x80u | ((cp >> 6) & 0x3Fu)), out);
        fputc((int)(0x80u | (cp & 0x3Fu)), out);
    }
    fputc('\n', out);
}

static void print_object(FILE *out, const EraErabModule *module, const EraObj *obj) {
    if (obj == NULL) {
        fputs("null\n", out);
        return;
    }
    if (obj->kind == (uint8_t)ERA_OBJ_STRING) {
        const EraStringObj *s = (const EraStringObj *)obj;
        if (s->byte_len > 0u) {
            fwrite(s->data, 1u, s->byte_len, out);
        }
        fputc('\n', out);
    } else if (obj->kind == (uint8_t)ERA_OBJ_LIST) {
        const EraListObj *l = (const EraListObj *)obj;
        fprintf(out, "<list len=%" PRIu32 ">\n", l->len);
    } else if (obj->kind == (uint8_t)ERA_OBJ_INSTANCE) {
        const EraInstanceObj *inst = (const EraInstanceObj *)obj;
        if (module != NULL && inst->type_id < module->type_count &&
            module->types[inst->type_id].name_sym_idx < module->symbol_count) {
            const EraSymbol *sym = &module->symbols[module->types[inst->type_id].name_sym_idx];
            fprintf(out, "<%.*s>\n", (int)sym->byte_len, sym->data);
        } else {
            fprintf(out, "<instance type=%" PRIu32 ">\n", inst->type_id);
        }
    } else if (obj->kind == (uint8_t)ERA_OBJ_CLOSURE) {
        const EraClosureObj *cl = (const EraClosureObj *)obj;
        fprintf(out, "<closure func=%" PRIu32 ">\n", cl->func_index);
    } else {
        fputs("<object>\n", out);
    }
}

static bool push_frame(
    VmState *vm,
    uint32_t func_index,
    bool has_ret_dest,
    uint16_t ret_dest_reg,
    EraObj *closure_obj,
    uint32_t caller_arg_base,
    uint16_t arg_count)
{
    if (vm->frame_count >= ERA_VM_MAX_STACK_DEPTH) {
        vm_set_error(vm, "Stack overflow: maximum call depth exceeded.");
        return false;
    }
    if (func_index >= vm->module->function_count) {
        vm_set_error(vm, "Function index out of bounds.");
        return false;
    }
    const EraFunctionEntry *fn = &vm->module->functions[func_index];
    if (vm->frame_count == vm->frame_cap) {
        uint32_t new_cap = (vm->frame_cap == 0u) ? 64u : vm->frame_cap * 2u;
        CallFrame *nf = (CallFrame *)realloc(vm->frames, (size_t)new_cap * sizeof(CallFrame));
        if (nf == NULL) {
            vm_set_error(vm, "Out of memory allocating call stack.");
            return false;
        }
        vm->frames = nf;
        vm->frame_cap = new_cap;
    }
    uint32_t reg_base = vm->reg_top;
    uint32_t needed = (uint32_t)fn->register_count;
    if (needed > UINT32_MAX - reg_base) {
        vm_set_error(vm, "Out of memory allocating registers.");
        return false;
    }
    uint32_t new_top = reg_base + needed;
    if (new_top > vm->reg_cap) {
        uint32_t new_cap = (vm->reg_cap == 0u) ? 4096u : vm->reg_cap;
        while (new_cap < new_top) {
            if (new_cap > UINT32_MAX / 2u) {
                new_cap = new_top;
                break;
            }
            new_cap *= 2u;
        }
#if SIZE_MAX < UINT64_MAX
        if ((size_t)new_cap > SIZE_MAX / sizeof(EraValue)) {
            vm_set_error(vm, "Out of memory allocating registers.");
            return false;
        }
#endif
        EraValue *ns = (EraValue *)realloc(vm->reg_stack, (size_t)new_cap * sizeof(EraValue));
        if (ns == NULL) {
            vm_set_error(vm, "Out of memory allocating registers.");
            return false;
        }
        vm->reg_stack = ns;
        vm->reg_cap = new_cap;
    }
    if (fn->register_count > 0u) {
        EraValue *regs = vm->reg_stack + reg_base;
        memset(regs, 0, (size_t)fn->register_count * sizeof(EraValue));
        if (closure_obj != NULL) {
            vm_set_obj(&regs[0], closure_obj);
            if (arg_count > 0u) {
                const EraValue *args = vm->reg_stack + caller_arg_base;
                for (uint16_t i = 0u; i < arg_count; i++) {
                    uint16_t dst = (uint16_t)(i + 1u);
                    if (dst < fn->register_count) regs[dst] = args[i];
                }
            }
        } else if (arg_count > 0u) {
            const EraValue *args = vm->reg_stack + caller_arg_base;
            uint16_t copy_count = (arg_count < fn->register_count) ? arg_count : fn->register_count;
            memcpy(regs, args, (size_t)copy_count * sizeof(EraValue));
        }
    }
    vm->reg_top = new_top;

    CallFrame *cf = &vm->frames[vm->frame_count++];
    cf->func_index = func_index;
    cf->code_offset = fn->code_offset;
    cf->code_length = fn->code_length;
    cf->ip_rel = 0u;
    cf->reg_base = reg_base;
    cf->reg_count = fn->register_count;
    cf->ret_dest_reg = ret_dest_reg;
    cf->has_ret_dest = has_ret_dest;
    cf->is_closure_call = (closure_obj != NULL);
    cf->closure_obj = closure_obj;
    return true;
}

static bool unwind_exception(VmState *vm, EraValue thrown) {
    int32_t thrown_type_id = -1;
    if (thrown.kind == (uint8_t)ERA_VAL_OBJECT_REF &&
        thrown.as.obj != NULL &&
        thrown.as.obj->kind == (uint8_t)ERA_OBJ_INSTANCE) {
        thrown_type_id = (int32_t)((const EraInstanceObj *)thrown.as.obj)->type_id;
    }

    while (vm->frame_count > 0u) {
        CallFrame *cf = &vm->frames[vm->frame_count - 1u];
        uint32_t cur_rel = (cf->ip_rel > 0u) ? (cf->ip_rel - 1u) : 0u;
        for (uint32_t h = 0u; h < vm->module->exception_handler_count; h++) {
            const EraExceptionHandler *eh = &vm->module->exception_handlers[h];
            if (eh->func_index != cf->func_index) continue;
            if (cur_rel < eh->try_start_offset || cur_rel >= eh->try_end_offset) continue;
            if (eh->catch_type_id == -1 || eh->catch_type_id == thrown_type_id) {
                if (eh->catch_reg < cf->reg_count) {
                    vm->reg_stack[cf->reg_base + eh->catch_reg] = thrown;
                }
                cf->ip_rel = eh->handler_offset;
                return true;
            }
        }
        vm->reg_top = cf->reg_base;
        vm->frame_count--;
    }

    if (thrown.kind == (uint8_t)ERA_VAL_OBJECT_REF && thrown.as.obj != NULL) {
        if (thrown.as.obj->kind == (uint8_t)ERA_OBJ_STRING) {
            const EraStringObj *s = (const EraStringObj *)thrown.as.obj;
            vm_set_error(vm, s->data);
            return false;
        }
        if (thrown.as.obj->kind == (uint8_t)ERA_OBJ_INSTANCE) {
            const EraInstanceObj *inst = (const EraInstanceObj *)thrown.as.obj;
            if (inst->field_count > 0u &&
                inst->fields[0].kind == (uint8_t)ERA_VAL_OBJECT_REF &&
                inst->fields[0].as.obj != NULL &&
                inst->fields[0].as.obj->kind == (uint8_t)ERA_OBJ_STRING) {
                const EraStringObj *msg = (const EraStringObj *)inst->fields[0].as.obj;
                vm_set_error(vm, msg->data);
                return false;
            }
        }
    }
    vm_set_error(vm, "Uncaught exception.");
    return false;
}

static bool has_matching_handler(const VmState *vm, int32_t type_id) {
    if (vm->module->exception_handler_count == 0u || vm->frame_count == 0u) return false;
    for (uint32_t f = vm->frame_count; f > 0u; f--) {
        const CallFrame *cf = &vm->frames[f - 1u];
        uint32_t cur_rel = (cf->ip_rel > 0u) ? (cf->ip_rel - 1u) : 0u;
        for (uint32_t h = 0u; h < vm->module->exception_handler_count; h++) {
            const EraExceptionHandler *eh = &vm->module->exception_handlers[h];
            if (eh->func_index != cf->func_index) continue;
            if (cur_rel < eh->try_start_offset || cur_rel >= eh->try_end_offset) continue;
            if (eh->catch_type_id == -1 || eh->catch_type_id == type_id) return true;
        }
    }
    return false;
}

static int32_t find_type_id_by_name(const EraErabModule *mod, const char *name) {
    size_t name_len = strlen(name);
    for (uint32_t i = 0u; i < mod->type_count; i++) {
        uint32_t sym_idx = mod->types[i].name_sym_idx;
        if (sym_idx >= mod->symbol_count) continue;
        const EraSymbol *sym = &mod->symbols[sym_idx];
        if ((size_t)sym->byte_len == name_len && memcmp(sym->data, name, name_len) == 0) {
            return (int32_t)i;
        }
    }
    return -1;
}

static void format_stack_trace(const VmState *vm, char *buf, size_t cap) {
    if (cap == 0u) return;
    size_t pos = 0u;
    buf[0] = '\0';
    for (uint32_t f = vm->frame_count; f > 0u && pos + 1u < cap; f--) {
        const CallFrame *cf = &vm->frames[f - 1u];
        const char *fn_name = "<unknown>";
        if (cf->func_index < vm->module->function_count) {
            uint32_t sym_idx = vm->module->functions[cf->func_index].name_sym_idx;
            if (sym_idx < vm->module->symbol_count && vm->module->symbols[sym_idx].data != NULL) {
                fn_name = vm->module->symbols[sym_idx].data;
            }
        }
        uint32_t rel = (cf->ip_rel > 0u) ? (cf->ip_rel - 1u) : 0u;
        const char *src_file = NULL;
        uint32_t src_line = 0u;
        int n = 0;
        if (lookup_source_line(vm->module, cf->func_index, rel, &src_file, &src_line)) {
            n = snprintf(buf + pos, cap - pos, "%sat %s (%s:%" PRIu32 ")", (pos > 0u) ? "\n" : "", fn_name, src_file, src_line);
        } else {
            n = snprintf(buf + pos, cap - pos, "%sat %s", (pos > 0u) ? "\n" : "", fn_name);
        }
        if (n <= 0) break;
        size_t adv = (size_t)n;
        if (pos + adv >= cap) {
            pos = cap - 1u;
            break;
        }
        pos += adv;
    }
    buf[pos] = '\0';
}

static void vm_trap(VmState *vm, const char *error_type_name, const char *msg) {
    int32_t type_id = find_type_id_by_name(vm->module, error_type_name);
    if (type_id < 0 || !has_matching_handler(vm, type_id)) {
        vm_set_error(vm, msg);
        return;
    }
    const EraTypeDesc *td = &vm->module->types[type_id];
    char trace_buf[1024];
    format_stack_trace(vm, trace_buf, sizeof(trace_buf));
    bool saved_stress = vm->heap.stress_mode;
    vm->heap.stress_mode = false;
    EraInstanceObj *inst = era_gc_alloc_instance(&vm->heap, (uint32_t)type_id, td->field_count, vm_scan_roots, vm);
    if (inst == NULL) {
        vm->heap.stress_mode = saved_stress;
        vm_set_error(vm, msg);
        return;
    }
    EraStringObj *s_msg = (td->field_count > 0u) ? era_gc_alloc_cstr(&vm->heap, msg, vm_scan_roots, vm) : NULL;
    EraStringObj *s_kind = (td->field_count > 1u) ? era_gc_alloc_cstr(&vm->heap, error_type_name, vm_scan_roots, vm) : NULL;
    EraStringObj *s_stack = (td->field_count > 2u) ? era_gc_alloc_cstr(&vm->heap, trace_buf, vm_scan_roots, vm) : NULL;
    vm->heap.stress_mode = saved_stress;
    if (td->field_count > 0u && s_msg != NULL) inst->fields[0] = era_val_obj(&s_msg->header);
    if (td->field_count > 1u && s_kind != NULL) inst->fields[1] = era_val_obj(&s_kind->header);
    if (td->field_count > 2u && s_stack != NULL) inst->fields[2] = era_val_obj(&s_stack->header);
    unwind_exception(vm, era_val_obj(&inst->header));
}

static const EraStringObj *require_string(VmState *vm, EraValue v, const char *err_msg) {
    if (v.kind != (uint8_t)ERA_VAL_OBJECT_REF ||
        v.as.obj == NULL ||
        v.as.obj->kind != (uint8_t)ERA_OBJ_STRING) {
        vm_set_error(vm, err_msg);
        return NULL;
    }
    return (const EraStringObj *)v.as.obj;
}

static EraListObj *require_list(VmState *vm, EraValue v, const char *err_msg) {
    if (v.kind != (uint8_t)ERA_VAL_OBJECT_REF ||
        v.as.obj == NULL ||
        v.as.obj->kind != (uint8_t)ERA_OBJ_LIST) {
        vm_set_error(vm, err_msg);
        return NULL;
    }
    return (EraListObj *)v.as.obj;
}

static bool is_ascii_space(unsigned char ch) {
    return ch == ' ' || ch == '\t' || ch == '\n' || ch == '\r' || ch == '\v' || ch == '\f';
}

static uint32_t utf8_seq_len(const char *data, uint32_t len, uint32_t pos) {
    unsigned char b = (unsigned char)data[pos];
    uint32_t step = 1u;
    if ((b & 0xE0u) == 0xC0u) step = 2u;
    else if ((b & 0xF0u) == 0xE0u) step = 3u;
    else if ((b & 0xF8u) == 0xF0u) step = 4u;
    if (step > len - pos) step = 1u;
    for (uint32_t k = 1u; k < step; k++) {
        if (((unsigned char)data[pos + k] & 0xC0u) != 0x80u) {
            return 1u;
        }
    }
    return step;
}

static bool parse_strict_i64(const EraStringObj *s, int64_t *out_val) {
    if (s == NULL) return false;
    uint32_t start = 0u;
    uint32_t end = s->byte_len;
    while (start < end && is_ascii_space((unsigned char)s->data[start])) start++;
    while (end > start && is_ascii_space((unsigned char)s->data[end - 1u])) end--;
    if (start == end) return false;

    uint32_t idx = start;
    bool neg = false;
    if (s->data[idx] == '+') {
        idx++;
    } else if (s->data[idx] == '-') {
        neg = true;
        idx++;
    }
    if (idx == end) return false;

    uint64_t limit = neg ? ((uint64_t)INT64_MAX + 1ULL) : (uint64_t)INT64_MAX;
    uint64_t acc = 0ULL;
    while (idx < end) {
        unsigned char ch = (unsigned char)s->data[idx++];
        if (ch < '0' || ch > '9') return false;
        uint64_t digit = (uint64_t)(ch - '0');
        if (acc > (limit - digit) / 10ULL) return false;
        acc = acc * 10ULL + digit;
    }
    if (neg) {
        *out_val = (acc == ((uint64_t)INT64_MAX + 1ULL)) ? INT64_MIN : -(int64_t)acc;
    } else {
        *out_val = (int64_t)acc;
    }
    return true;
}

static bool parse_strict_f64(const EraStringObj *s, double *out_val) {
    if (s == NULL) return false;
    uint32_t start = 0u;
    uint32_t end = s->byte_len;
    while (start < end && is_ascii_space((unsigned char)s->data[start])) start++;
    while (end > start && is_ascii_space((unsigned char)s->data[end - 1u])) end--;
    if (start == end) return false;

    uint32_t idx = start;
    if (s->data[idx] == '+' || s->data[idx] == '-') {
        idx++;
    }
    bool has_digits = false;
    while (idx < end && s->data[idx] >= '0' && s->data[idx] <= '9') {
        has_digits = true;
        idx++;
    }
    if (idx < end && s->data[idx] == '.') {
        idx++;
        while (idx < end && s->data[idx] >= '0' && s->data[idx] <= '9') {
            has_digits = true;
            idx++;
        }
    }
    if (!has_digits) return false;
    if (idx < end && (s->data[idx] == 'e' || s->data[idx] == 'E')) {
        idx++;
        if (idx < end && (s->data[idx] == '+' || s->data[idx] == '-')) {
            idx++;
        }
        bool has_exp_digits = false;
        while (idx < end && s->data[idx] >= '0' && s->data[idx] <= '9') {
            has_exp_digits = true;
            idx++;
        }
        if (!has_exp_digits) return false;
    }
    if (idx != end) return false;

    uint32_t len = end - start;
    char stack_buf[128];
    char *buf = stack_buf;
    if (len >= sizeof(stack_buf)) {
        buf = (char *)malloc((size_t)len + 1u);
        if (buf == NULL) return false;
    }
    memcpy(buf, s->data + start, len);
    buf[len] = '\0';

    errno = 0;
    char *endp = NULL;
    double parsed = strtod(buf, &endp);
    bool ok = (endp == buf + len) && isfinite(parsed);
    if (buf != stack_buf) {
        free(buf);
    }
    if (!ok) return false;
    *out_val = parsed;
    return true;
}

static bool split_epoch_ms_to_utc(int64_t epoch_ms, struct tm *out_tm, int32_t *out_ms) {
    int64_t sec = epoch_ms / 1000;
    int64_t rem = epoch_ms % 1000;
    if (rem < 0) {
        if (sec == INT64_MIN) return false;
        sec -= 1;
        rem += 1000;
    }
    time_t tt = (time_t)sec;
    if ((int64_t)tt != sec) return false;
#if defined(__unix__) || defined(__APPLE__)
    if (gmtime_r(&tt, out_tm) == NULL) return false;
#else
    struct tm *tmp = gmtime(&tt);
    if (tmp == NULL) return false;
    *out_tm = *tmp;
#endif
    int64_t year = (int64_t)out_tm->tm_year + 1900;
    if (year < 1 || year > 9999) return false;
    *out_ms = (int32_t)rem;
    return true;
}

#if defined(__unix__) || defined(__APPLE__)
static int cmp_cstr_ordinal(const void *a, const void *b) {
    const char *sa = *(const char *const *)a;
    const char *sb = *(const char *const *)b;
    return strcmp(sa, sb);
}

static bool make_dirs_recursive(const char *path, char *err_buf, size_t err_cap) {
    if (path[0] == '\0') {
        snprintf(err_buf, err_cap, "File I/O error: path cannot be empty.");
        return false;
    }
    size_t len = strlen(path);
    char *tmp = (char *)malloc(len + 1u);
    if (tmp == NULL) {
        snprintf(err_buf, err_cap, "Out of memory.");
        return false;
    }
    memcpy(tmp, path, len + 1u);
    while (len > 1u && tmp[len - 1u] == '/') {
        tmp[--len] = '\0';
    }

    struct stat st;
    if (stat(tmp, &st) == 0) {
        if (S_ISDIR(st.st_mode)) {
            free(tmp);
            return true;
        }
        free(tmp);
        snprintf(err_buf, err_cap, "File I/O error: path exists and is not a directory.");
        return false;
    }

    for (char *p = tmp + 1; *p != '\0'; p++) {
        if (*p == '/' && p[-1] != '/') {
            *p = '\0';
            if (mkdir(tmp, 0777) != 0) {
                if (errno == EEXIST) {
                    if (stat(tmp, &st) != 0 || !S_ISDIR(st.st_mode)) {
                        free(tmp);
                        snprintf(err_buf, err_cap, "File I/O error: path component exists and is not a directory.");
                        return false;
                    }
                } else {
                    int saved_errno = errno;
                    free(tmp);
                    snprintf(err_buf, err_cap, "File I/O error: %s", strerror(saved_errno));
                    return false;
                }
            }
            *p = '/';
        }
    }

    if (mkdir(tmp, 0777) != 0) {
        if (errno == EEXIST) {
            if (stat(tmp, &st) != 0 || !S_ISDIR(st.st_mode)) {
                free(tmp);
                snprintf(err_buf, err_cap, "File I/O error: path exists and is not a directory.");
                return false;
            }
        } else {
            int saved_errno = errno;
            free(tmp);
            snprintf(err_buf, err_cap, "File I/O error: %s", strerror(saved_errno));
            return false;
        }
    }

    free(tmp);
    return true;
}
#endif

static uint32_t sha256_rotr(uint32_t x, uint32_t n) {
    return (x >> n) | (x << (32u - n));
}

static void sha256_transform(uint32_t state[8], const uint8_t block[64]) {
    static const uint32_t k[64] = {
        0x428a2f98u, 0x71374491u, 0xb5c0fbcfu, 0xe9b5dba5u,
        0x3956c25bu, 0x59f111f1u, 0x923f82a4u, 0xab1c5ed5u,
        0xd807aa98u, 0x12835b01u, 0x243185beu, 0x550c7dc3u,
        0x72be5d74u, 0x80deb1feu, 0x9bdc06a7u, 0xc19bf174u,
        0xe49b69c1u, 0xefbe4786u, 0x0fc19dc6u, 0x240ca1ccu,
        0x2de92c6fu, 0x4a7484aau, 0x5cb0a9dcu, 0x76f988dau,
        0x983e5152u, 0xa831c66du, 0xb00327c8u, 0xbf597fc7u,
        0xc6e00bf3u, 0xd5a79147u, 0x06ca6351u, 0x14292967u,
        0x27b70a85u, 0x2e1b2138u, 0x4d2c6dfcu, 0x53380d13u,
        0x650a7354u, 0x766a0abbu, 0x81c2c92eu, 0x92722c85u,
        0xa2bfe8a1u, 0xa81a664bu, 0xc24b8b70u, 0xc76c51a3u,
        0xd192e819u, 0xd6990624u, 0xf40e3585u, 0x106aa070u,
        0x19a4c116u, 0x1e376c08u, 0x2748774cu, 0x34b0bcb5u,
        0x391c0cb3u, 0x4ed8aa4au, 0x5b9cca4fu, 0x682e6ff3u,
        0x748f82eeu, 0x78a5636fu, 0x84c87814u, 0x8cc70208u,
        0x90befffau, 0xa4506cebu, 0xbef9a3f7u, 0xc67178f2u
    };
    uint32_t w[64];
    for (size_t i = 0u; i < 16u; i++) {
        w[i] = ((uint32_t)block[i * 4u] << 24) |
               ((uint32_t)block[i * 4u + 1u] << 16) |
               ((uint32_t)block[i * 4u + 2u] << 8) |
               ((uint32_t)block[i * 4u + 3u]);
    }
    for (size_t i = 16u; i < 64u; i++) {
        uint32_t s0 = sha256_rotr(w[i - 15u], 7u) ^ sha256_rotr(w[i - 15u], 18u) ^ (w[i - 15u] >> 3);
        uint32_t s1 = sha256_rotr(w[i - 2u], 17u) ^ sha256_rotr(w[i - 2u], 19u) ^ (w[i - 2u] >> 10);
        w[i] = w[i - 16u] + s0 + w[i - 7u] + s1;
    }

    uint32_t a = state[0];
    uint32_t b = state[1];
    uint32_t c = state[2];
    uint32_t d = state[3];
    uint32_t e = state[4];
    uint32_t f = state[5];
    uint32_t g = state[6];
    uint32_t h = state[7];

    for (size_t i = 0u; i < 64u; i++) {
        uint32_t s1 = sha256_rotr(e, 6u) ^ sha256_rotr(e, 11u) ^ sha256_rotr(e, 25u);
        uint32_t ch = (e & f) ^ ((~e) & g);
        uint32_t temp1 = h + s1 + ch + k[i] + w[i];
        uint32_t s0 = sha256_rotr(a, 2u) ^ sha256_rotr(a, 13u) ^ sha256_rotr(a, 22u);
        uint32_t maj = (a & b) ^ (a & c) ^ (b & c);
        uint32_t temp2 = s0 + maj;

        h = g;
        g = f;
        f = e;
        e = d + temp1;
        d = c;
        c = b;
        b = a;
        a = temp1 + temp2;
    }

    state[0] += a;
    state[1] += b;
    state[2] += c;
    state[3] += d;
    state[4] += e;
    state[5] += f;
    state[6] += g;
    state[7] += h;
}

static void bytes_to_lower_hex(const uint8_t *bytes, size_t len, char *out_hex) {
    static const char hex_digits[] = "0123456789abcdef";
    for (size_t i = 0u; i < len; i++) {
        uint8_t b = bytes[i];
        out_hex[i * 2u] = hex_digits[(b >> 4) & 0x0Fu];
        out_hex[i * 2u + 1u] = hex_digits[b & 0x0Fu];
    }
    out_hex[len * 2u] = '\0';
}

typedef struct Sha256Ctx {
    uint32_t state[8];
    uint8_t  block[64];
    size_t   block_len;
    uint64_t total_len;
} Sha256Ctx;

static void sha256_init(Sha256Ctx *ctx) {
    ctx->state[0] = 0x6a09e667u;
    ctx->state[1] = 0xbb67ae85u;
    ctx->state[2] = 0x3c6ef372u;
    ctx->state[3] = 0xa54ff53au;
    ctx->state[4] = 0x510e527fu;
    ctx->state[5] = 0x9b05688cu;
    ctx->state[6] = 0x1f83d9abu;
    ctx->state[7] = 0x5be0cd19u;
    ctx->block_len = 0u;
    ctx->total_len = 0ULL;
}

static void sha256_update(Sha256Ctx *ctx, const uint8_t *data, size_t len) {
    if (len == 0u) {
        return;
    }
    ctx->total_len += (uint64_t)len;
    size_t offset = 0u;
    if (ctx->block_len > 0u) {
        size_t need = 64u - ctx->block_len;
        if (len < need) {
            memcpy(ctx->block + ctx->block_len, data, len);
            ctx->block_len += len;
            return;
        }
        memcpy(ctx->block + ctx->block_len, data, need);
        sha256_transform(ctx->state, ctx->block);
        ctx->block_len = 0u;
        offset = need;
    }
    while (len - offset >= 64u) {
        sha256_transform(ctx->state, data + offset);
        offset += 64u;
    }
    size_t rem = len - offset;
    if (rem > 0u) {
        memcpy(ctx->block, data + offset, rem);
        ctx->block_len = rem;
    }
}

static void sha256_final(Sha256Ctx *ctx, uint8_t out_digest[32]) {
    size_t rem = ctx->block_len;
    ctx->block[rem++] = 0x80u;
    if (rem > 56u) {
        if (rem < 64u) {
            memset(ctx->block + rem, 0, 64u - rem);
        }
        sha256_transform(ctx->state, ctx->block);
        rem = 0u;
    }
    if (rem < 56u) {
        memset(ctx->block + rem, 0, 56u - rem);
    }
    uint64_t bit_len = ctx->total_len << 3;
    for (size_t i = 0u; i < 8u; i++) {
        ctx->block[56u + i] = (uint8_t)((bit_len >> (56u - i * 8u)) & 0xFFULL);
    }
    sha256_transform(ctx->state, ctx->block);

    for (size_t i = 0u; i < 8u; i++) {
        out_digest[i * 4u]      = (uint8_t)((ctx->state[i] >> 24) & 0xFFu);
        out_digest[i * 4u + 1u] = (uint8_t)((ctx->state[i] >> 16) & 0xFFu);
        out_digest[i * 4u + 2u] = (uint8_t)((ctx->state[i] >> 8) & 0xFFu);
        out_digest[i * 4u + 3u] = (uint8_t)(ctx->state[i] & 0xFFu);
    }
}

static void sha256_hex_digest(const uint8_t *data, size_t len, char out_hex[65]) {
    Sha256Ctx ctx;
    uint8_t digest[32];
    sha256_init(&ctx);
    sha256_update(&ctx, data, len);
    sha256_final(&ctx, digest);
    bytes_to_lower_hex(digest, sizeof(digest), out_hex);
}

static void hmac_sha256_hex_digest(
    const uint8_t *key,
    size_t key_len,
    const uint8_t *msg,
    size_t msg_len,
    char out_hex[65])
{
    uint8_t k_block[64];
    uint8_t ipad[64];
    uint8_t opad[64];
    memset(k_block, 0, sizeof(k_block));
    if (key_len > 64u) {
        Sha256Ctx kctx;
        sha256_init(&kctx);
        sha256_update(&kctx, key, key_len);
        sha256_final(&kctx, k_block);
    } else if (key_len > 0u) {
        memcpy(k_block, key, key_len);
    }
    for (size_t i = 0u; i < 64u; i++) {
        ipad[i] = (uint8_t)(k_block[i] ^ 0x36u);
        opad[i] = (uint8_t)(k_block[i] ^ 0x5cu);
    }

    Sha256Ctx ctx;
    uint8_t inner[32];
    uint8_t outer[32];
    sha256_init(&ctx);
    sha256_update(&ctx, ipad, sizeof(ipad));
    sha256_update(&ctx, msg, msg_len);
    sha256_final(&ctx, inner);

    sha256_init(&ctx);
    sha256_update(&ctx, opad, sizeof(opad));
    sha256_update(&ctx, inner, sizeof(inner));
    sha256_final(&ctx, outer);

    bytes_to_lower_hex(outer, sizeof(outer), out_hex);
}

static uint64_t sha512_rotr(uint64_t x, uint32_t n) {
    return (x >> n) | (x << (64u - n));
}

static void sha512_transform(uint64_t state[8], const uint8_t block[128]) {
    static const uint64_t k[80] = {
        0x428a2f98d728ae22ULL, 0x7137449123ef65cdULL, 0xb5c0fbcfec4d3b2fULL, 0xe9b5dba58189dbbcULL,
        0x3956c25bf348b538ULL, 0x59f111f1b605d019ULL, 0x923f82a4af194f9bULL, 0xab1c5ed5da6d8118ULL,
        0xd807aa98a3030242ULL, 0x12835b0145706fbeULL, 0x243185be4ee4b28cULL, 0x550c7dc3d5ffb4e2ULL,
        0x72be5d74f27b896fULL, 0x80deb1fe3b1696b1ULL, 0x9bdc06a725c71235ULL, 0xc19bf174cf692694ULL,
        0xe49b69c19ef14ad2ULL, 0xefbe4786384f25e3ULL, 0x0fc19dc68b8cd5b5ULL, 0x240ca1cc77ac9c65ULL,
        0x2de92c6f592b0275ULL, 0x4a7484aa6ea6e483ULL, 0x5cb0a9dcbd41fbd4ULL, 0x76f988da831153b5ULL,
        0x983e5152ee66dfabULL, 0xa831c66d2db43210ULL, 0xb00327c898fb213fULL, 0xbf597fc7beef0ee4ULL,
        0xc6e00bf33da88fc2ULL, 0xd5a79147930aa725ULL, 0x06ca6351e003826fULL, 0x142929670a0e6e70ULL,
        0x27b70a8546d22ffcULL, 0x2e1b21385c26c926ULL, 0x4d2c6dfc5ac42aedULL, 0x53380d139d95b3dfULL,
        0x650a73548baf63deULL, 0x766a0abb3c77b2a8ULL, 0x81c2c92e47edaee6ULL, 0x92722c851482353bULL,
        0xa2bfe8a14cf10364ULL, 0xa81a664bbc423001ULL, 0xc24b8b70d0f89791ULL, 0xc76c51a30654be30ULL,
        0xd192e819d6ef5218ULL, 0xd69906245565a910ULL, 0xf40e35855771202aULL, 0x106aa07032bbd1b8ULL,
        0x19a4c116b8d2d0c8ULL, 0x1e376c085141ab53ULL, 0x2748774cdf8eeb99ULL, 0x34b0bcb5e19b48a8ULL,
        0x391c0cb3c5c95a63ULL, 0x4ed8aa4ae3418acbULL, 0x5b9cca4f7763e373ULL, 0x682e6ff3d6b2b8a3ULL,
        0x748f82ee5defb2fcULL, 0x78a5636f43172f60ULL, 0x84c87814a1f0ab72ULL, 0x8cc702081a6439ecULL,
        0x90befffa23631e28ULL, 0xa4506cebde82bde9ULL, 0xbef9a3f7b2c67915ULL, 0xc67178f2e372532bULL,
        0xca273eceea26619cULL, 0xd186b8c721c0c207ULL, 0xeada7dd6cde0eb1eULL, 0xf57d4f7fee6ed178ULL,
        0x06f067aa72176fbaULL, 0x0a637dc5a2c898a6ULL, 0x113f9804bef90daeULL, 0x1b710b35131c471bULL,
        0x28db77f523047d84ULL, 0x32caab7b40c72493ULL, 0x3c9ebe0a15c9bebcULL, 0x431d67c49c100d4cULL,
        0x4cc5d4becb3e42b6ULL, 0x597f299cfc657e2aULL, 0x5fcb6fab3ad6faecULL, 0x6c44198c4a475817ULL
    };
    uint64_t w[80];
    for (size_t i = 0u; i < 16u; i++) {
        w[i] = ((uint64_t)block[i * 8u] << 56) |
               ((uint64_t)block[i * 8u + 1u] << 48) |
               ((uint64_t)block[i * 8u + 2u] << 40) |
               ((uint64_t)block[i * 8u + 3u] << 32) |
               ((uint64_t)block[i * 8u + 4u] << 24) |
               ((uint64_t)block[i * 8u + 5u] << 16) |
               ((uint64_t)block[i * 8u + 6u] << 8) |
               ((uint64_t)block[i * 8u + 7u]);
    }
    for (size_t i = 16u; i < 80u; i++) {
        uint64_t s0 = sha512_rotr(w[i - 15u], 1u) ^ sha512_rotr(w[i - 15u], 8u) ^ (w[i - 15u] >> 7);
        uint64_t s1 = sha512_rotr(w[i - 2u], 19u) ^ sha512_rotr(w[i - 2u], 61u) ^ (w[i - 2u] >> 6);
        w[i] = w[i - 16u] + s0 + w[i - 7u] + s1;
    }

    uint64_t a = state[0];
    uint64_t b = state[1];
    uint64_t c = state[2];
    uint64_t d = state[3];
    uint64_t e = state[4];
    uint64_t f = state[5];
    uint64_t g = state[6];
    uint64_t h = state[7];

    for (size_t i = 0u; i < 80u; i++) {
        uint64_t s1 = sha512_rotr(e, 14u) ^ sha512_rotr(e, 18u) ^ sha512_rotr(e, 41u);
        uint64_t ch = (e & f) ^ ((~e) & g);
        uint64_t temp1 = h + s1 + ch + k[i] + w[i];
        uint64_t s0 = sha512_rotr(a, 28u) ^ sha512_rotr(a, 34u) ^ sha512_rotr(a, 39u);
        uint64_t maj = (a & b) ^ (a & c) ^ (b & c);
        uint64_t temp2 = s0 + maj;

        h = g;
        g = f;
        f = e;
        e = d + temp1;
        d = c;
        c = b;
        b = a;
        a = temp1 + temp2;
    }

    state[0] += a;
    state[1] += b;
    state[2] += c;
    state[3] += d;
    state[4] += e;
    state[5] += f;
    state[6] += g;
    state[7] += h;
}

static void sha512_hex_digest(const uint8_t *data, size_t len, char out_hex[129]) {
    uint64_t state[8] = {
        0x6a09e667f3bcc908ULL, 0xbb67ae8584caa73bULL,
        0x3c6ef372fe94f82bULL, 0xa54ff53a5f1d36f1ULL,
        0x510e527fade682d1ULL, 0x9b05688c2b3e6c1fULL,
        0x1f83d9abfb41bd6bULL, 0x5be0cd19137e2179ULL
    };
    size_t offset = 0u;
    while (len - offset >= 128u) {
        sha512_transform(state, data + offset);
        offset += 128u;
    }

    uint8_t tail[128];
    memset(tail, 0, sizeof(tail));
    size_t rem = len - offset;
    if (rem > 0u) {
        memcpy(tail, data + offset, rem);
    }
    tail[rem] = 0x80u;
    if (rem >= 112u) {
        sha512_transform(state, tail);
        memset(tail, 0, sizeof(tail));
    }

    uint64_t bit_len_hi = ((uint64_t)len) >> 61;
    uint64_t bit_len_lo = ((uint64_t)len) << 3;
    for (size_t i = 0u; i < 8u; i++) {
        tail[112u + i] = (uint8_t)((bit_len_hi >> (56u - i * 8u)) & 0xFFULL);
        tail[120u + i] = (uint8_t)((bit_len_lo >> (56u - i * 8u)) & 0xFFULL);
    }
    sha512_transform(state, tail);

    uint8_t digest[64];
    for (size_t i = 0u; i < 8u; i++) {
        for (size_t j = 0u; j < 8u; j++) {
            digest[i * 8u + j] = (uint8_t)((state[i] >> (56u - j * 8u)) & 0xFFULL);
        }
    }
    bytes_to_lower_hex(digest, sizeof(digest), out_hex);
}

static bool read_csprng_bytes(uint8_t *buf, size_t len) {
    if (len == 0u) {
        return true;
    }
#if defined(__unix__) || defined(__APPLE__)
    FILE *fp = fopen("/dev/urandom", "rb");
    if (fp == NULL) {
        return false;
    }
    size_t offset = 0u;
    while (offset < len) {
        errno = 0;
        size_t n = fread(buf + offset, 1u, len - offset, fp);
        if (n == 0u) {
            if (ferror(fp) && errno == EINTR) {
                clearerr(fp);
                continue;
            }
            fclose(fp);
            return false;
        }
        offset += n;
    }
    fclose(fp);
    return true;
#else
    (void)buf;
    return false;
#endif
}

static bool is_b64_space(unsigned char ch) {
    return ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n';
}

static int base64_decode_char(unsigned char ch) {
    if (ch >= 'A' && ch <= 'Z') return (int)(ch - 'A');
    if (ch >= 'a' && ch <= 'z') return (int)(ch - 'a') + 26;
    if (ch >= '0' && ch <= '9') return (int)(ch - '0') + 52;
    if (ch == '+') return 62;
    if (ch == '/') return 63;
    return -1;
}

static void base64_encode(const uint8_t *in, size_t in_len, char *out) {
    static const char alphabet[] =
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    size_t i = 0u;
    size_t o = 0u;
    while (in_len - i >= 3u) {
        uint32_t triple = ((uint32_t)in[i] << 16) |
                          ((uint32_t)in[i + 1u] << 8) |
                          ((uint32_t)in[i + 2u]);
        out[o++] = alphabet[(triple >> 18) & 0x3Fu];
        out[o++] = alphabet[(triple >> 12) & 0x3Fu];
        out[o++] = alphabet[(triple >> 6) & 0x3Fu];
        out[o++] = alphabet[triple & 0x3Fu];
        i += 3u;
    }
    size_t rem = in_len - i;
    if (rem == 1u) {
        uint32_t triple = (uint32_t)in[i] << 16;
        out[o++] = alphabet[(triple >> 18) & 0x3Fu];
        out[o++] = alphabet[(triple >> 12) & 0x3Fu];
        out[o++] = '=';
        out[o++] = '=';
    } else if (rem == 2u) {
        uint32_t triple = ((uint32_t)in[i] << 16) |
                          ((uint32_t)in[i + 1u] << 8);
        out[o++] = alphabet[(triple >> 18) & 0x3Fu];
        out[o++] = alphabet[(triple >> 12) & 0x3Fu];
        out[o++] = alphabet[(triple >> 6) & 0x3Fu];
        out[o++] = '=';
    }
}

static void vm_set_nebula_error(VmState *vm, EraNebulaHost *host, EraNebulaStatus st) {
    const char *detail = era_nebula_last_error(host);
    if (detail == NULL || detail[0] == '\0') {
        detail = era_nebula_status_str(st);
    }
    char msg[384];
    snprintf(msg, sizeof(msg), "Nebula error: %s", detail);
    vm_set_error(vm, msg);
}

static bool is_empty_nebula_args_json(const EraStringObj *s) {
    if (s == NULL) {
        return true;
    }
    size_t start = 0u;
    size_t end = (size_t)s->byte_len;
    while (start < end && is_ascii_space((unsigned char)s->data[start])) start++;
    while (end > start && is_ascii_space((unsigned char)s->data[end - 1u])) end--;
    size_t len = end - start;
    if (len == 0u) {
        return true;
    }
    if (len == 2u && s->data[start] == '[' && s->data[start + 1u] == ']') {
        return true;
    }
    if (len == 4u && memcmp(s->data + start, "null", 4u) == 0) {
        return true;
    }
    return false;
}

static void vm_free_call_bin_tensor(EraDLManagedTensor *self) {
    if (self == NULL) {
        return;
    }
    if (self->manager_ctx != NULL) {
        free(self->manager_ctx);
        self->manager_ctx = NULL;
    }
    self->dl_tensor.data = NULL;
}

#if defined(__unix__) || defined(__APPLE__)
static bool regex_compile_or_trap(VmState *vm, regex_t *re, const char *pattern) {
    int rc = regcomp(re, pattern, REG_EXTENDED);
    if (rc != 0) {
        char reg_err[192];
        char msg[256];
        regerror(rc, re, reg_err, sizeof(reg_err));
        snprintf(msg, sizeof(msg), "Invalid regex pattern: %s", reg_err);
        /* Match vm/VirtualMachine.cs:3288 ("Invalid regex" -> ParseError). */
        vm_trap(vm, "ParseError", msg);
        return false;
    }
    return true;
}

static bool cbuf_append(char **buf, size_t *len, size_t *cap, const char *src, size_t n) {
    if (n == 0u) {
        return true;
    }
    if (n > (size_t)UINT32_MAX || *len > (size_t)UINT32_MAX - n) {
        return false;
    }
    size_t need = *len + n;
    if (need > *cap) {
        size_t new_cap = (*cap == 0u) ? 64u : *cap;
        while (new_cap < need) {
            if (new_cap > (size_t)UINT32_MAX / 2u) {
                new_cap = (size_t)UINT32_MAX;
                break;
            }
            new_cap *= 2u;
        }
        if (new_cap < need) {
            return false;
        }
        char *grown = (char *)realloc(*buf, new_cap);
        if (grown == NULL) {
            return false;
        }
        *buf = grown;
        *cap = new_cap;
    }
    memcpy(*buf + *len, src, n);
    *len = need;
    return true;
}
#endif

static bool exec_syscall(VmState *vm, CallFrame *cf, EraInstruction ins) {
    EraValue *regs = (cf->reg_count > 0u) ? (vm->reg_stack + cf->reg_base) : NULL;
    uint16_t id = ins.b;
    uint16_t c = ins.c;
    FILE *out = vm->opts.stdout_file != NULL ? vm->opts.stdout_file : stdout;

    switch (id) {
        case 0: /* _sys_exit */
            vm->exited = true;
            vm->exit_code = (int)regs[c].as.number;
            return true;
        case 1: /* _sys_clock_millis */
            regs[ins.a] = era_val_number((double)time(NULL) * 1000.0);
            return true;
        case 2: /* _sys_clock_nanos */
            regs[ins.a] = era_val_number(((double)clock() / (double)CLOCKS_PER_SEC) * 1e9);
            return true;
        case 3: { /* _sys_getenv */
            const EraStringObj *k = (const EraStringObj *)regs[c].as.obj;
            const char *val = (k != NULL) ? getenv(k->data) : NULL;
            if (val == NULL) {
                regs[ins.a] = era_val_null();
            } else {
                EraStringObj *s = era_gc_alloc_cstr(&vm->heap, val, vm_scan_roots, vm);
                if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&s->header);
            }
            return true;
        }
        case 4: /* _sys_arg_count */
            regs[ins.a] = era_val_number((double)vm->opts.argc);
            return true;
        case 5: { /* _sys_arg_get */
            int idx = (int)regs[c].as.number;
            if (idx < 0 || idx >= vm->opts.argc) {
                vm_trap(vm, "IndexOutOfBoundsError", "Program argument index out of bounds.");
                return !vm->has_error;
            }
            EraStringObj *s = era_gc_alloc_cstr(&vm->heap, vm->opts.argv[idx], vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 6: { /* _io_print */
            const EraStringObj *s = (const EraStringObj *)regs[c].as.obj;
            if (s != NULL && s->byte_len > 0u) {
                fwrite(s->data, 1u, s->byte_len, out);
            }
            return true;
        }
        case 7: { /* _io_read_line */
            char *buf = NULL;
            size_t cap = 0u;
            size_t len = 0u;
            bool saw_any = false;
            for (;;) {
                int ch = fgetc(stdin);
                if (ch == EOF) {
                    if (ferror(stdin)) {
                        free(buf);
                        vm_set_error(vm, "I/O error reading from stdin.");
                        return false;
                    }
                    break;
                }
                saw_any = true;
                if (ch == '\n') {
                    break;
                }
                if (ch == '\r') {
                    int next = fgetc(stdin);
                    if (next != '\n' && next != EOF) {
                        ungetc(next, stdin);
                    } else if (next == EOF && ferror(stdin)) {
                        free(buf);
                        vm_set_error(vm, "I/O error reading from stdin.");
                        return false;
                    }
                    break;
                }
                if (len >= (size_t)UINT32_MAX) {
                    free(buf);
                    vm_set_error(vm, "Input line exceeds maximum string length.");
                    return false;
                }
                if (len == cap) {
                    size_t new_cap = (cap == 0u) ? 256u : ((cap > (size_t)UINT32_MAX / 2u) ? (size_t)UINT32_MAX : cap * 2u);
                    char *nbuf = (char *)realloc(buf, new_cap);
                    if (nbuf == NULL) {
                        free(buf);
                        vm_set_error(vm, "Out of memory.");
                        return false;
                    }
                    buf = nbuf;
                    cap = new_cap;
                }
                buf[len++] = (char)ch;
            }
            if (!saw_any) {
                free(buf);
                regs[ins.a] = era_val_null();
                return true;
            }
            EraStringObj *s = era_gc_alloc_string(&vm->heap, (len > 0u) ? buf : "", (uint32_t)len, vm_scan_roots, vm);
            free(buf);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 8: { /* _io_read_byte */
            int ch = fgetc(stdin);
            if (ch == EOF && ferror(stdin)) {
                vm_set_error(vm, "I/O error reading from stdin.");
                return false;
            }
            regs[ins.a] = era_val_number((double)(ch == EOF ? -1 : ch));
            return true;
        }
        case 9: { /* _io_write_byte */
            double raw = regs[c].as.number;
            unsigned char byte_val = 0u;
            if (isfinite(raw)) {
                double mod_val = fmod(trunc(raw), 256.0);
                byte_val = (unsigned char)((int)mod_val & 0xFF);
            }
            if (fputc((int)byte_val, out) == EOF || fflush(out) != 0) {
                vm_set_error(vm, "I/O error writing byte.");
                return false;
            }
            return true;
        }
        case 10: { /* _file_exists */
            const EraStringObj *path = require_string(vm, regs[c], "file_exists requires non-null path.");
            if (path == NULL) return false;
            if (memchr(path->data, '\0', path->byte_len) != NULL) {
                regs[ins.a] = era_val_bool(false);
                return true;
            }
#if defined(__unix__) || defined(__APPLE__)
            struct stat st;
            bool exists = (stat(path->data, &st) == 0 && S_ISREG(st.st_mode));
#else
            FILE *fp = fopen(path->data, "rb");
            bool exists = (fp != NULL);
            if (fp != NULL) fclose(fp);
#endif
            regs[ins.a] = era_val_bool(exists);
            return true;
        }
        case 11: { /* _file_read_text */
            const EraStringObj *path = require_string(vm, regs[c], "file_read_text requires non-null path.");
            if (path == NULL) return false;
            if (memchr(path->data, '\0', path->byte_len) != NULL) {
                vm_set_error(vm, "File I/O error: path contains NUL byte.");
                return false;
            }
            FILE *fp = fopen(path->data, "rb");
            if (fp == NULL) {
                char msg[256];
                snprintf(msg, sizeof(msg), "File I/O error: %s", strerror(errno));
                vm_set_error(vm, msg);
                return false;
            }
            size_t cap = 4096u;
            size_t len = 0u;
            char *buf = (char *)malloc(cap);
            if (buf == NULL) {
                fclose(fp);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            for (;;) {
                if (len == cap) {
                    if (cap >= (size_t)UINT32_MAX) {
                        free(buf);
                        fclose(fp);
                        vm_set_error(vm, "File I/O error: file is too large.");
                        return false;
                    }
                    size_t new_cap = (cap > (size_t)UINT32_MAX / 2u) ? (size_t)UINT32_MAX : cap * 2u;
                    char *nbuf = (char *)realloc(buf, new_cap);
                    if (nbuf == NULL) {
                        free(buf);
                        fclose(fp);
                        vm_set_error(vm, "Out of memory.");
                        return false;
                    }
                    buf = nbuf;
                    cap = new_cap;
                }
                size_t n = fread(buf + len, 1u, cap - len, fp);
                len += n;
                if (n == 0u) break;
            }
            int read_err = ferror(fp);
            fclose(fp);
            if (read_err) {
                free(buf);
                vm_set_error(vm, "File I/O error: failed to read file.");
                return false;
            }
            const char *payload = buf;
            size_t payload_len = len;
            if (payload_len >= 3u &&
                (unsigned char)payload[0] == 0xEFu &&
                (unsigned char)payload[1] == 0xBBu &&
                (unsigned char)payload[2] == 0xBFu) {
                payload += 3u;
                payload_len -= 3u;
            }
            if (payload_len > (size_t)UINT32_MAX) {
                free(buf);
                vm_set_error(vm, "File I/O error: file is too large.");
                return false;
            }
            EraStringObj *s = era_gc_alloc_string(&vm->heap, payload, (uint32_t)payload_len, vm_scan_roots, vm);
            free(buf);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 12: /* _file_write_text */
        case 13: { /* _file_append_text */
            const char *mode = (id == 12) ? "wb" : "ab";
            const EraStringObj *path = require_string(
                vm,
                regs[c],
                (id == 12) ? "file_write_text requires non-null path." : "file_append_text requires non-null path.");
            if (path == NULL) return false;
            const EraStringObj *content = require_string(
                vm,
                regs[c + 1u],
                (id == 12) ? "file_write_text requires non-null content." : "file_append_text requires non-null content.");
            if (content == NULL) return false;
            if (memchr(path->data, '\0', path->byte_len) != NULL) {
                vm_set_error(vm, "File I/O error: path contains NUL byte.");
                return false;
            }
            FILE *fp = fopen(path->data, mode);
            if (fp == NULL) {
                char msg[256];
                snprintf(msg, sizeof(msg), "File I/O error: %s", strerror(errno));
                vm_set_error(vm, msg);
                return false;
            }
            bool ok = true;
            if (content->byte_len > 0u) {
                size_t written = fwrite(content->data, 1u, content->byte_len, fp);
                if (written != content->byte_len) ok = false;
            }
            if (ok && fflush(fp) != 0) ok = false;
            if (fclose(fp) != 0) ok = false;
            if (!ok) {
                vm_set_error(vm, "File I/O error: failed to write file.");
                return false;
            }
            return true;
        }
        case 14: { /* _file_delete */
            const EraStringObj *path = require_string(vm, regs[c], "file_delete requires non-null path.");
            if (path == NULL) return false;
            if (memchr(path->data, '\0', path->byte_len) != NULL) {
                vm_set_error(vm, "File I/O error: path contains NUL byte.");
                return false;
            }
#if defined(__unix__) || defined(__APPLE__)
            struct stat st;
            if (stat(path->data, &st) != 0) {
                if (errno == ENOENT || errno == ENOTDIR) {
                    regs[ins.a] = era_val_bool(false);
                    return true;
                }
                char msg[256];
                snprintf(msg, sizeof(msg), "File I/O error: %s", strerror(errno));
                vm_set_error(vm, msg);
                return false;
            }
            if (S_ISDIR(st.st_mode)) {
                regs[ins.a] = era_val_bool(false);
                return true;
            }
#endif
            if (remove(path->data) == 0) {
                regs[ins.a] = era_val_bool(true);
                return true;
            }
            if (errno == ENOENT) {
                regs[ins.a] = era_val_bool(false);
                return true;
            }
            {
                char msg[256];
                snprintf(msg, sizeof(msg), "File I/O error: %s", strerror(errno));
                vm_set_error(vm, msg);
                return false;
            }
        }
        case 15: { /* _file_read_bytes */
            const EraStringObj *path = require_string(vm, regs[c], "file_read_bytes requires non-null path.");
            if (path == NULL) return false;
            if (memchr(path->data, '\0', path->byte_len) != NULL) {
                vm_set_error(vm, "File I/O error: path contains NUL byte.");
                return false;
            }
#if defined(__unix__) || defined(__APPLE__)
            {
                struct stat st;
                if (stat(path->data, &st) == 0 && S_ISDIR(st.st_mode)) {
                    vm_set_error(vm, "File I/O error: path is a directory.");
                    return false;
                }
            }
#endif
            FILE *fp = fopen(path->data, "rb");
            if (fp == NULL) {
                char msg[256];
                snprintf(msg, sizeof(msg), "File I/O error: %s", strerror(errno));
                vm_set_error(vm, msg);
                return false;
            }
            size_t cap = 4096u;
            size_t len = 0u;
            unsigned char *buf = (unsigned char *)malloc(cap);
            if (buf == NULL) {
                fclose(fp);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            for (;;) {
                if (len == cap) {
                    if (cap >= (size_t)UINT32_MAX) {
                        free(buf);
                        fclose(fp);
                        vm_set_error(vm, "File I/O error: file is too large.");
                        return false;
                    }
                    size_t new_cap = (cap > (size_t)UINT32_MAX / 2u) ? (size_t)UINT32_MAX : cap * 2u;
                    unsigned char *nbuf = (unsigned char *)realloc(buf, new_cap);
                    if (nbuf == NULL) {
                        free(buf);
                        fclose(fp);
                        vm_set_error(vm, "Out of memory.");
                        return false;
                    }
                    buf = nbuf;
                    cap = new_cap;
                }
                size_t n = fread(buf + len, 1u, cap - len, fp);
                len += n;
                if (n == 0u) break;
            }
            int read_err = ferror(fp);
            fclose(fp);
            if (read_err) {
                free(buf);
                vm_set_error(vm, "File I/O error: failed to read file.");
                return false;
            }
            EraListObj *list = era_gc_alloc_list(&vm->heap, (uint8_t)ERA_VAL_NUMBER, vm_scan_roots, vm);
            if (list == NULL) {
                free(buf);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            regs[ins.a] = era_val_obj(&list->header);
            for (size_t i = 0u; i < len; i++) {
                EraListObj *cur_list = (EraListObj *)regs[ins.a].as.obj;
                if (!era_list_push(&vm->heap, cur_list, era_val_number((double)buf[i]))) {
                    free(buf);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
            }
            free(buf);
            return true;
        }
        case 16: { /* _file_write_bytes */
            const EraStringObj *path = require_string(vm, regs[c], "file_write_bytes requires non-null path.");
            if (path == NULL) return false;
            EraListObj *list = require_list(vm, regs[c + 1u], "file_write_bytes requires List<number>.");
            if (list == NULL) return false;
            if (memchr(path->data, '\0', path->byte_len) != NULL) {
                vm_set_error(vm, "File I/O error: path contains NUL byte.");
                return false;
            }
            uint32_t count = list->len;
            unsigned char *bytes = NULL;
            if (count > 0u) {
                bytes = (unsigned char *)malloc((size_t)count);
                if (bytes == NULL) {
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                for (uint32_t i = 0u; i < count; i++) {
                    if (list->items[i].kind != (uint8_t)ERA_VAL_NUMBER) {
                        free(bytes);
                        vm_set_error(vm, "file_write_bytes requires numeric byte elements.");
                        return false;
                    }
                    double n = list->items[i].as.number;
                    if (isnan(n) || isinf(n) || n < 0.0 || n > 255.0) {
                        free(bytes);
                        vm_set_error(vm, "Byte value out of range (0..255).");
                        return false;
                    }
                    bytes[i] = (unsigned char)n;
                }
            }
            FILE *fp = fopen(path->data, "wb");
            if (fp == NULL) {
                int saved_errno = errno;
                free(bytes);
                char msg[256];
                snprintf(msg, sizeof(msg), "File I/O error: %s", strerror(saved_errno));
                vm_set_error(vm, msg);
                return false;
            }
            bool ok = true;
            if (count > 0u) {
                size_t written = fwrite(bytes, 1u, (size_t)count, fp);
                if (written != (size_t)count) ok = false;
            }
            free(bytes);
            if (ok && fflush(fp) != 0) ok = false;
            if (fclose(fp) != 0) ok = false;
            if (!ok) {
                vm_set_error(vm, "File I/O error: failed to write file.");
                return false;
            }
            return true;
        }
        case 17: regs[ins.a] = era_val_number(sqrt(regs[c].as.number)); return true;
        case 18: regs[ins.a] = era_val_number(pow(regs[c].as.number, regs[c + 1u].as.number)); return true;
        case 19: regs[ins.a] = era_val_number(sin(regs[c].as.number)); return true;
        case 20: regs[ins.a] = era_val_number(cos(regs[c].as.number)); return true;
        case 21: regs[ins.a] = era_val_number(tan(regs[c].as.number)); return true;
        case 22: regs[ins.a] = era_val_number(atan2(regs[c].as.number, regs[c + 1u].as.number)); return true;
        case 23: regs[ins.a] = era_val_number(log(regs[c].as.number)); return true;
        case 24: regs[ins.a] = era_val_number(exp(regs[c].as.number)); return true;
        case 25: regs[ins.a] = era_val_number(floor(regs[c].as.number)); return true;
        case 26: regs[ins.a] = era_val_number(ceil(regs[c].as.number)); return true;
        case 27: regs[ins.a] = era_val_number(round(regs[c].as.number)); return true;
        case 28: regs[ins.a] = era_val_number((double)rand() / ((double)RAND_MAX + 1.0)); return true;
        case 29: { /* _str_from_number */
            char buf[64];
            double v = regs[c].as.number;
            if (v == 0.0) strcpy(buf, "0");
            else if (isnan(v)) strcpy(buf, "NaN");
            else if (isinf(v)) strcpy(buf, v < 0.0 ? "-Infinity" : "Infinity");
            else snprintf(buf, sizeof(buf), "%.15g", v);
            EraStringObj *s = era_gc_alloc_cstr(&vm->heap, buf, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 30: { /* _str_from_byte */
            char ch = (char)((uint8_t)regs[c].as.number);
            EraStringObj *s = era_gc_alloc_string(&vm->heap, &ch, 1u, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 31: { /* _str_join */
            const EraListObj *list = require_list(vm, regs[c], "str_join requires non-null List<string>.");
            if (list == NULL) return false;
            const EraStringObj *sep = require_string(vm, regs[c + 1u], "str_join requires non-null separator string.");
            if (sep == NULL) return false;
            size_t total = 0u;
            for (uint32_t i = 0u; i < list->len; i++) {
                const EraStringObj *part = require_string(vm, list->items[i], "str_join elements must be non-null strings.");
                if (part == NULL) return false;
                if (i > 0u) {
                    if (sep->byte_len > SIZE_MAX - total) { vm_set_error(vm, "Out of memory."); return false; }
                    total += (size_t)sep->byte_len;
                }
                if (part->byte_len > SIZE_MAX - total) { vm_set_error(vm, "Out of memory."); return false; }
                total += (size_t)part->byte_len;
            }
            if (total > (size_t)UINT32_MAX) { vm_set_error(vm, "Out of memory."); return false; }
            if (total == 0u) {
                EraStringObj *empty = era_gc_alloc_string(&vm->heap, "", 0u, vm_scan_roots, vm);
                if (empty == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&empty->header);
                return true;
            }
            char *tmp = (char *)malloc(total);
            if (tmp == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            size_t pos = 0u;
            for (uint32_t i = 0u; i < list->len; i++) {
                if (i > 0u && sep->byte_len > 0u) {
                    memcpy(tmp + pos, sep->data, sep->byte_len);
                    pos += (size_t)sep->byte_len;
                }
                const EraStringObj *part = (const EraStringObj *)list->items[i].as.obj;
                if (part->byte_len > 0u) {
                    memcpy(tmp + pos, part->data, part->byte_len);
                    pos += (size_t)part->byte_len;
                }
            }
            EraStringObj *s = era_gc_alloc_string(&vm->heap, tmp, (uint32_t)total, vm_scan_roots, vm);
            free(tmp);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 32: { /* _str_from_int */
            char buf[32];
            snprintf(buf, sizeof(buf), "%" PRId32, regs[c].as.i32);
            EraStringObj *s = era_gc_alloc_cstr(&vm->heap, buf, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 33: { /* _str_from_long */
            char buf[32];
            snprintf(buf, sizeof(buf), "%" PRId64, regs[c].as.i64);
            EraStringObj *s = era_gc_alloc_cstr(&vm->heap, buf, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 34: { /* _str_from_float */
            char buf[64];
            float v = regs[c].as.f32;
            if (v == 0.0f) strcpy(buf, "0");
            else if (isnan(v)) strcpy(buf, "NaN");
            else if (isinf(v)) strcpy(buf, v < 0.0f ? "-Infinity" : "Infinity");
            else snprintf(buf, sizeof(buf), "%.7g", (double)v);
            EraStringObj *s = era_gc_alloc_cstr(&vm->heap, buf, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 35: { /* _str_from_bool */
            EraStringObj *s = era_gc_alloc_cstr(&vm->heap, regs[c].as.b ? "true" : "false", vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 36: { /* _str_upper */
            const EraStringObj *src = require_string(vm, regs[c], "str_upper requires non-null string.");
            if (src == NULL) return false;
            if (src->byte_len == 0u) {
                EraStringObj *s = era_gc_alloc_string(&vm->heap, "", 0u, vm_scan_roots, vm);
                if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&s->header);
                return true;
            }
            char *tmp = (char *)malloc(src->byte_len);
            if (tmp == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            for (uint32_t i = 0u; i < src->byte_len; i++) {
                unsigned char ch = (unsigned char)src->data[i];
                tmp[i] = (ch >= 'a' && ch <= 'z') ? (char)(ch - ('a' - 'A')) : (char)ch;
            }
            EraStringObj *s = era_gc_alloc_string(&vm->heap, tmp, src->byte_len, vm_scan_roots, vm);
            free(tmp);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 37: { /* _str_lower */
            const EraStringObj *src = require_string(vm, regs[c], "str_lower requires non-null string.");
            if (src == NULL) return false;
            if (src->byte_len == 0u) {
                EraStringObj *s = era_gc_alloc_string(&vm->heap, "", 0u, vm_scan_roots, vm);
                if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&s->header);
                return true;
            }
            char *tmp = (char *)malloc(src->byte_len);
            if (tmp == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            for (uint32_t i = 0u; i < src->byte_len; i++) {
                unsigned char ch = (unsigned char)src->data[i];
                tmp[i] = (ch >= 'A' && ch <= 'Z') ? (char)(ch + ('a' - 'A')) : (char)ch;
            }
            EraStringObj *s = era_gc_alloc_string(&vm->heap, tmp, src->byte_len, vm_scan_roots, vm);
            free(tmp);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 38: { /* _str_trim */
            const EraStringObj *src = require_string(vm, regs[c], "str_trim requires non-null string.");
            if (src == NULL) return false;
            uint32_t start = 0u;
            uint32_t end = src->byte_len;
            while (start < end && is_ascii_space((unsigned char)src->data[start])) start++;
            while (end > start && is_ascii_space((unsigned char)src->data[end - 1u])) end--;
            EraStringObj *s = era_gc_alloc_string(&vm->heap, src->data + start, end - start, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 39: { /* _str_replace */
            const EraStringObj *src = require_string(vm, regs[c], "str_replace requires non-null string.");
            if (src == NULL) return false;
            const EraStringObj *old_s = require_string(vm, regs[c + 1u], "str_replace requires non-null target string.");
            if (old_s == NULL) return false;
            const EraStringObj *new_s = require_string(vm, regs[c + 2u], "str_replace requires non-null replacement string.");
            if (new_s == NULL) return false;
            if (old_s->byte_len == 0u || old_s->byte_len > src->byte_len) {
                EraStringObj *copy = era_gc_alloc_string(&vm->heap, src->data, src->byte_len, vm_scan_roots, vm);
                if (copy == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&copy->header);
                return true;
            }
            size_t matches = 0u;
            uint32_t i = 0u;
            uint32_t max_start = src->byte_len - old_s->byte_len;
            while (i <= max_start) {
                if (memcmp(src->data + i, old_s->data, old_s->byte_len) == 0) {
                    matches++;
                    if (old_s->byte_len > src->byte_len - i) break;
                    i += old_s->byte_len;
                } else {
                    i++;
                }
            }
            if (matches == 0u) {
                EraStringObj *copy = era_gc_alloc_string(&vm->heap, src->data, src->byte_len, vm_scan_roots, vm);
                if (copy == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&copy->header);
                return true;
            }
            size_t kept = (size_t)src->byte_len - matches * (size_t)old_s->byte_len;
            if (new_s->byte_len > 0u && matches > (SIZE_MAX - kept) / (size_t)new_s->byte_len) {
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            size_t total = kept + matches * (size_t)new_s->byte_len;
            if (total > (size_t)UINT32_MAX) {
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            if (total == 0u) {
                EraStringObj *empty = era_gc_alloc_string(&vm->heap, "", 0u, vm_scan_roots, vm);
                if (empty == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&empty->header);
                return true;
            }
            char *tmp = (char *)malloc(total);
            if (tmp == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            size_t dst = 0u;
            i = 0u;
            while (i <= max_start) {
                if (memcmp(src->data + i, old_s->data, old_s->byte_len) == 0) {
                    if (new_s->byte_len > 0u) {
                        memcpy(tmp + dst, new_s->data, new_s->byte_len);
                        dst += (size_t)new_s->byte_len;
                    }
                    if (old_s->byte_len > src->byte_len - i) {
                        i = src->byte_len;
                        break;
                    }
                    i += old_s->byte_len;
                } else {
                    tmp[dst++] = src->data[i++];
                }
            }
            if (i < src->byte_len) {
                size_t tail = (size_t)(src->byte_len - i);
                memcpy(tmp + dst, src->data + i, tail);
                dst += tail;
            }
            EraStringObj *res = era_gc_alloc_string(&vm->heap, tmp, (uint32_t)dst, vm_scan_roots, vm);
            free(tmp);
            if (res == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&res->header);
            return true;
        }
        case 40: { /* _str_index_of */
            const EraStringObj *src = require_string(vm, regs[c], "str_index_of requires non-null string.");
            if (src == NULL) return false;
            const EraStringObj *needle = require_string(vm, regs[c + 1u], "str_index_of requires non-null search string.");
            if (needle == NULL) return false;
            if (needle->byte_len == 0u) {
                regs[ins.a] = era_val_i32(0);
                return true;
            }
            if (needle->byte_len > src->byte_len) {
                regs[ins.a] = era_val_i32(-1);
                return true;
            }
            uint32_t max_start = src->byte_len - needle->byte_len;
            for (uint32_t i = 0u; i <= max_start; i++) {
                if (memcmp(src->data + i, needle->data, needle->byte_len) == 0) {
                    if (i > (uint32_t)INT32_MAX) {
                        vm_set_error(vm, "String index exceeds 32-bit range.");
                        return false;
                    }
                    regs[ins.a] = era_val_i32((int32_t)i);
                    return true;
                }
            }
            regs[ins.a] = era_val_i32(-1);
            return true;
        }
        case 41: { /* _str_last_index_of */
            const EraStringObj *src = require_string(vm, regs[c], "str_last_index_of requires non-null string.");
            if (src == NULL) return false;
            const EraStringObj *needle = require_string(vm, regs[c + 1u], "str_last_index_of requires non-null search string.");
            if (needle == NULL) return false;
            if (needle->byte_len == 0u) {
                if (src->byte_len > (uint32_t)INT32_MAX) {
                    vm_set_error(vm, "String index exceeds 32-bit range.");
                    return false;
                }
                regs[ins.a] = era_val_i32((int32_t)src->byte_len);
                return true;
            }
            if (needle->byte_len > src->byte_len) {
                regs[ins.a] = era_val_i32(-1);
                return true;
            }
            uint32_t pos = src->byte_len - needle->byte_len;
            for (;;) {
                if (memcmp(src->data + pos, needle->data, needle->byte_len) == 0) {
                    if (pos > (uint32_t)INT32_MAX) {
                        vm_set_error(vm, "String index exceeds 32-bit range.");
                        return false;
                    }
                    regs[ins.a] = era_val_i32((int32_t)pos);
                    return true;
                }
                if (pos == 0u) break;
                pos--;
            }
            regs[ins.a] = era_val_i32(-1);
            return true;
        }
        case 42: { /* _str_split */
            const EraStringObj *src = require_string(vm, regs[c], "str_split requires non-null string.");
            if (src == NULL) return false;
            const EraStringObj *sep = require_string(vm, regs[c + 1u], "str_split requires non-null separator string.");
            if (sep == NULL) return false;

            /* Copy inputs off the GC heap so allocating the result list and parts is
               safe even under GC stress and when ins.a aliases c or c + 1. */
            uint32_t src_len = src->byte_len;
            uint32_t sep_len = sep->byte_len;
            char *src_copy = NULL;
            char *sep_copy = NULL;
            if (src_len > 0u) {
                src_copy = (char *)malloc(src_len);
                if (src_copy == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                memcpy(src_copy, src->data, src_len);
            }
            if (sep_len > 0u) {
                sep_copy = (char *)malloc(sep_len);
                if (sep_copy == NULL) {
                    free(src_copy);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                memcpy(sep_copy, sep->data, sep_len);
            }

            EraListObj *list = era_gc_alloc_list(&vm->heap, (uint8_t)ERA_VAL_OBJECT_REF, vm_scan_roots, vm);
            if (list == NULL) {
                free(src_copy);
                free(sep_copy);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            regs[ins.a] = era_val_obj(&list->header);

            if (sep_len == 0u) {
                uint32_t pos = 0u;
                while (pos < src_len) {
                    uint32_t step = utf8_seq_len(src_copy, src_len, pos);
                    EraStringObj *part = era_gc_alloc_string(&vm->heap, src_copy + pos, step, vm_scan_roots, vm);
                    if (part == NULL || !era_list_push(&vm->heap, list, era_val_obj(&part->header))) {
                        free(src_copy);
                        free(sep_copy);
                        vm_set_error(vm, "Out of memory.");
                        return false;
                    }
                    pos += step;
                }
            } else {
                uint32_t part_start = 0u;
                uint32_t pos = 0u;
                while (sep_len <= src_len && pos <= src_len - sep_len) {
                    if (memcmp(src_copy + pos, sep_copy, sep_len) == 0) {
                        uint32_t part_len = pos - part_start;
                        const char *part_ptr = (part_len > 0u) ? (src_copy + part_start) : "";
                        EraStringObj *part = era_gc_alloc_string(&vm->heap, part_ptr, part_len, vm_scan_roots, vm);
                        if (part == NULL || !era_list_push(&vm->heap, list, era_val_obj(&part->header))) {
                            free(src_copy);
                            free(sep_copy);
                            vm_set_error(vm, "Out of memory.");
                            return false;
                        }
                        pos += sep_len;
                        part_start = pos;
                    } else {
                        pos++;
                    }
                }
                {
                    uint32_t part_len = src_len - part_start;
                    const char *part_ptr = (part_len > 0u) ? (src_copy + part_start) : "";
                    EraStringObj *part = era_gc_alloc_string(&vm->heap, part_ptr, part_len, vm_scan_roots, vm);
                    if (part == NULL || !era_list_push(&vm->heap, list, era_val_obj(&part->header))) {
                        free(src_copy);
                        free(sep_copy);
                        vm_set_error(vm, "Out of memory.");
                        return false;
                    }
                }
            }

            free(src_copy);
            free(sep_copy);
            return true;
        }
        case 43: { /* _str_to_i64 */
            const EraStringObj *src = require_string(vm, regs[c], "str_to_i64 requires non-null string.");
            if (src == NULL) return false;
            int64_t parsed = 0;
            if (!parse_strict_i64(src, &parsed)) {
                vm_set_error(vm, "Invalid integer string.");
                return false;
            }
            regs[ins.a] = era_val_i64(parsed);
            return true;
        }
        case 44: { /* _str_is_f64 */
            EraValue v = regs[c];
            if (v.kind == (uint8_t)ERA_VAL_OBJECT_REF && v.as.obj == NULL) {
                regs[ins.a] = era_val_bool(false);
                return true;
            }
            const EraStringObj *src = require_string(vm, v, "str_is_f64 requires string.");
            if (src == NULL) return false;
            double parsed = 0.0;
            regs[ins.a] = era_val_bool(parse_strict_f64(src, &parsed));
            return true;
        }
        case 45: { /* _str_to_f64 */
            const EraStringObj *src = require_string(vm, regs[c], "str_to_f64 requires non-null string.");
            if (src == NULL) return false;
            double parsed = 0.0;
            if (!parse_strict_f64(src, &parsed)) {
                vm_set_error(vm, "Invalid floating-point string.");
                return false;
            }
            regs[ins.a] = era_val_number(parsed);
            return true;
        }
        case 46: { /* _str_is_i64 */
            EraValue v = regs[c];
            if (v.kind == (uint8_t)ERA_VAL_OBJECT_REF && v.as.obj == NULL) {
                regs[ins.a] = era_val_bool(false);
                return true;
            }
            const EraStringObj *src = require_string(vm, v, "str_is_i64 requires string.");
            if (src == NULL) return false;
            int64_t parsed = 0;
            regs[ins.a] = era_val_bool(parse_strict_i64(src, &parsed));
            return true;
        }
        case 47: { /* _list_remove_at */
            EraListObj *list = (EraListObj *)regs[c].as.obj;
            int32_t idx = regs[c + 1u].as.i32;
            if (list == NULL || idx < 0 || (uint32_t)idx >= list->len) {
                vm_set_error(vm, "List removeAt index out of range.");
                return false;
            }
            era_list_remove_at(&vm->heap, list, (uint32_t)idx);
            return true;
        }
        case 48: { /* _list_clear */
            EraListObj *list = (EraListObj *)regs[c].as.obj;
            if (list == NULL) {
                vm_set_error(vm, "Null reference in list clear.");
                return false;
            }
            era_list_clear(&vm->heap, list);
            return true;
        }
        case 49: { /* _sys_sleep_ms */
            int64_t ms = regs[c].as.i64;
            if (ms < 0) {
                vm_set_error(vm, "Sleep duration must be non-negative.");
                return false;
            }
            if (ms == 0) {
                return true;
            }
#if defined(__unix__) || defined(__APPLE__)
            struct timespec req;
            struct timespec rem;
            req.tv_sec = (time_t)(ms / 1000);
            req.tv_nsec = (long)((ms % 1000) * 1000000LL);
            while (nanosleep(&req, &rem) == -1 && errno == EINTR) {
                req = rem;
            }
            return true;
#else
            vm_set_error(vm, "sys_sleep_ms is not supported on this platform.");
            return false;
#endif
        }
        case 50: { /* _time_format_iso */
            struct tm tm_utc;
            int32_t ms = 0;
            if (!split_epoch_ms_to_utc(regs[c].as.i64, &tm_utc, &ms)) {
                vm_set_error(vm, "Timestamp out of supported range.");
                return false;
            }
            char buf[128];
            snprintf(
                buf,
                sizeof(buf),
                "%04d-%02d-%02dT%02d:%02d:%02d.%03" PRId32 "Z",
                tm_utc.tm_year + 1900,
                tm_utc.tm_mon + 1,
                tm_utc.tm_mday,
                tm_utc.tm_hour,
                tm_utc.tm_min,
                tm_utc.tm_sec,
                ms);
            EraStringObj *s = era_gc_alloc_cstr(&vm->heap, buf, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 51: { /* _time_utc_part */
            struct tm tm_utc;
            int32_t ms = 0;
            if (!split_epoch_ms_to_utc(regs[c].as.i64, &tm_utc, &ms)) {
                vm_set_error(vm, "Timestamp out of supported range.");
                return false;
            }
            int32_t part = regs[c + 1u].as.i32;
            int32_t val = 0;
            switch (part) {
                case 0: val = (int32_t)(tm_utc.tm_year + 1900); break;
                case 1: val = (int32_t)(tm_utc.tm_mon + 1); break;
                case 2: val = (int32_t)tm_utc.tm_mday; break;
                case 3: val = (int32_t)tm_utc.tm_hour; break;
                case 4: val = (int32_t)tm_utc.tm_min; break;
                case 5: val = (int32_t)tm_utc.tm_sec; break;
                case 6: val = ms; break;
                case 7: val = (int32_t)tm_utc.tm_wday; break;
                case 8: val = (int32_t)(tm_utc.tm_yday + 1); break;
                default:
                    vm_set_error(vm, "Invalid UTC time part index.");
                    return false;
            }
            regs[ins.a] = era_val_i32(val);
            return true;
        }
        case 52: { /* _file_is_dir */
            const EraStringObj *path = require_string(vm, regs[c], "file_is_dir requires non-null path.");
            if (path == NULL) return false;
            if (memchr(path->data, '\0', path->byte_len) != NULL) {
                regs[ins.a] = era_val_bool(false);
                return true;
            }
#if defined(__unix__) || defined(__APPLE__)
            struct stat st;
            bool is_dir = (stat(path->data, &st) == 0 && S_ISDIR(st.st_mode));
#else
            bool is_dir = false;
#endif
            regs[ins.a] = era_val_bool(is_dir);
            return true;
        }
        case 53: { /* _file_list_dir */
            const EraStringObj *path = require_string(vm, regs[c], "file_list_dir requires non-null path.");
            if (path == NULL) return false;
            if (memchr(path->data, '\0', path->byte_len) != NULL) {
                vm_set_error(vm, "File I/O error: path contains NUL byte.");
                return false;
            }
#if defined(__unix__) || defined(__APPLE__)
            DIR *dir = opendir(path->data);
            if (dir == NULL) {
                char msg[256];
                snprintf(msg, sizeof(msg), "File I/O error: %s", strerror(errno));
                vm_set_error(vm, msg);
                return false;
            }
            char **names = NULL;
            size_t count = 0u;
            size_t cap = 0u;
            bool read_ok = true;
            char err_msg[256];
            err_msg[0] = '\0';

            for (;;) {
                errno = 0;
                struct dirent *ent = readdir(dir);
                if (ent == NULL) {
                    if (errno != 0) {
                        read_ok = false;
                        snprintf(err_msg, sizeof(err_msg), "File I/O error: %s", strerror(errno));
                    }
                    break;
                }
                if (ent->d_name[0] == '.' &&
                    (ent->d_name[1] == '\0' || (ent->d_name[1] == '.' && ent->d_name[2] == '\0'))) {
                    continue;
                }
                size_t name_len = strlen(ent->d_name);
                if (name_len > (size_t)UINT32_MAX || count >= (size_t)UINT32_MAX) {
                    read_ok = false;
                    snprintf(err_msg, sizeof(err_msg), "File I/O error: directory listing exceeds limits.");
                    break;
                }
                if (count == cap) {
                    size_t new_cap = (cap == 0u) ? 16u : (cap > (size_t)UINT32_MAX / 2u ? (size_t)UINT32_MAX : cap * 2u);
                    if (new_cap <= cap || new_cap > SIZE_MAX / sizeof(char *)) {
                        read_ok = false;
                        snprintf(err_msg, sizeof(err_msg), "Out of memory.");
                        break;
                    }
                    char **new_names = (char **)realloc(names, new_cap * sizeof(char *));
                    if (new_names == NULL) {
                        read_ok = false;
                        snprintf(err_msg, sizeof(err_msg), "Out of memory.");
                        break;
                    }
                    names = new_names;
                    cap = new_cap;
                }
                char *dup = (char *)malloc(name_len + 1u);
                if (dup == NULL) {
                    read_ok = false;
                    snprintf(err_msg, sizeof(err_msg), "Out of memory.");
                    break;
                }
                memcpy(dup, ent->d_name, name_len + 1u);
                names[count++] = dup;
            }
            closedir(dir);

            if (!read_ok) {
                for (size_t i = 0u; i < count; i++) {
                    free(names[i]);
                }
                free(names);
                vm_set_error(vm, err_msg);
                return false;
            }
            if (count > 1u) {
                qsort(names, count, sizeof(char *), cmp_cstr_ordinal);
            }

            EraListObj *list = era_gc_alloc_list(&vm->heap, (uint8_t)ERA_VAL_OBJECT_REF, vm_scan_roots, vm);
            if (list == NULL) {
                for (size_t i = 0u; i < count; i++) {
                    free(names[i]);
                }
                free(names);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            regs[ins.a] = era_val_obj(&list->header);

            for (size_t i = 0u; i < count; i++) {
                size_t name_len = strlen(names[i]);
                EraStringObj *entry_str = era_gc_alloc_string(&vm->heap, names[i], (uint32_t)name_len, vm_scan_roots, vm);
                if (entry_str == NULL) {
                    for (size_t k = 0u; k < count; k++) {
                        free(names[k]);
                    }
                    free(names);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                EraListObj *cur_list = (EraListObj *)regs[ins.a].as.obj;
                if (!era_list_push(&vm->heap, cur_list, era_val_obj(&entry_str->header))) {
                    for (size_t k = 0u; k < count; k++) {
                        free(names[k]);
                    }
                    free(names);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
            }
            for (size_t i = 0u; i < count; i++) {
                free(names[i]);
            }
            free(names);
            return true;
#else
            vm_set_error(vm, "file_list_dir is not supported on this platform.");
            return false;
#endif
        }
        case 54: { /* _file_make_dirs */
            const EraStringObj *path = require_string(vm, regs[c], "file_make_dirs requires non-null path.");
            if (path == NULL) return false;
            if (memchr(path->data, '\0', path->byte_len) != NULL) {
                vm_set_error(vm, "File I/O error: path contains NUL byte.");
                return false;
            }
#if defined(__unix__) || defined(__APPLE__)
            char err_msg[256];
            if (!make_dirs_recursive(path->data, err_msg, sizeof(err_msg))) {
                vm_set_error(vm, err_msg);
                return false;
            }
            return true;
#else
            vm_set_error(vm, "file_make_dirs is not supported on this platform.");
            return false;
#endif
        }
        case 55: regs[ins.a] = era_val_number(cbrt(regs[c].as.number)); return true;
        case 56: regs[ins.a] = era_val_number(hypot(regs[c].as.number, regs[c + 1u].as.number)); return true;
        case 57: regs[ins.a] = era_val_number(asin(regs[c].as.number)); return true;
        case 58: regs[ins.a] = era_val_number(acos(regs[c].as.number)); return true;
        case 59: regs[ins.a] = era_val_number(atan(regs[c].as.number)); return true;
        case 60: regs[ins.a] = era_val_i64((int64_t)time(NULL) * 1000LL); return true;
        case 61: regs[ins.a] = era_val_i64((int64_t)(((double)clock() / (double)CLOCKS_PER_SEC) * 1e9)); return true;
        case 62: { /* _str_hash_code */
            const EraStringObj *s = (const EraStringObj *)regs[c].as.obj;
            regs[ins.a] = era_val_i32(s != NULL ? (int32_t)s->hash : 0);
            return true;
        }
        case 63: { /* _str_to_hex */
            char buf[32];
            snprintf(buf, sizeof(buf), "%" PRIx64, (uint64_t)regs[c].as.i64);
            EraStringObj *s = era_gc_alloc_cstr(&vm->heap, buf, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 64: { /* _regex_is_match */
            const EraStringObj *text = require_string(vm, regs[c], "regex_is_match requires non-null text.");
            if (text == NULL) return false;
            const EraStringObj *pattern = require_string(vm, regs[c + 1u], "regex_is_match requires non-null pattern.");
            if (pattern == NULL) return false;
            if (memchr(text->data, '\0', text->byte_len) != NULL) {
                vm_set_error(vm, "regex_is_match text must not contain embedded NUL bytes.");
                return false;
            }
            if (memchr(pattern->data, '\0', pattern->byte_len) != NULL) {
                vm_trap(vm, "ParseError", "Invalid regex pattern: pattern contains embedded NUL byte.");
                return !vm->has_error;
            }
#if defined(__unix__) || defined(__APPLE__)
            regex_t re;
            if (!regex_compile_or_trap(vm, &re, pattern->data)) {
                return !vm->has_error;
            }
            int rc = regexec(&re, text->data, 0u, NULL, 0);
            if (rc == 0) {
                regfree(&re);
                vm_set_bool(&regs[ins.a], true);
                return true;
            }
            if (rc == REG_NOMATCH) {
                regfree(&re);
                vm_set_bool(&regs[ins.a], false);
                return true;
            }
            {
                char reg_err[192];
                char msg[256];
                regerror(rc, &re, reg_err, sizeof(reg_err));
                snprintf(msg, sizeof(msg), "Regex execution error: %s", reg_err);
                regfree(&re);
                vm_set_error(vm, msg);
                return false;
            }
#else
            vm_set_error(vm, "regex_is_match is not supported on this platform.");
            return false;
#endif
        }
        case 65: { /* _regex_find_all */
            const EraStringObj *text = require_string(vm, regs[c], "regex_find_all requires non-null text.");
            if (text == NULL) return false;
            const EraStringObj *pattern = require_string(vm, regs[c + 1u], "regex_find_all requires non-null pattern.");
            if (pattern == NULL) return false;
            if (memchr(text->data, '\0', text->byte_len) != NULL) {
                vm_set_error(vm, "regex_find_all text must not contain embedded NUL bytes.");
                return false;
            }
            if (memchr(pattern->data, '\0', pattern->byte_len) != NULL) {
                vm_trap(vm, "ParseError", "Invalid regex pattern: pattern contains embedded NUL byte.");
                return !vm->has_error;
            }
#if defined(__unix__) || defined(__APPLE__)
            regex_t re;
            if (!regex_compile_or_trap(vm, &re, pattern->data)) {
                return !vm->has_error;
            }
            uint32_t text_len = text->byte_len;
            char *text_copy = (char *)malloc((size_t)text_len + 1u);
            if (text_copy == NULL) {
                regfree(&re);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            if (text_len > 0u) {
                memcpy(text_copy, text->data, text_len);
            }
            text_copy[text_len] = '\0';

            EraListObj *list = era_gc_alloc_list(&vm->heap, (uint8_t)ERA_VAL_OBJECT_REF, vm_scan_roots, vm);
            if (list == NULL) {
                free(text_copy);
                regfree(&re);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            vm_set_obj(&regs[ins.a], &list->header);

            size_t offset = 0u;
            for (;;) {
                int eflags = (offset > 0u) ? REG_NOTBOL : 0;
                regmatch_t pm;
                int rc = regexec(&re, text_copy + offset, 1u, &pm, eflags);
                if (rc == REG_NOMATCH) {
                    break;
                }
                if (rc != 0) {
                    char reg_err[192];
                    char msg[256];
                    regerror(rc, &re, reg_err, sizeof(reg_err));
                    snprintf(msg, sizeof(msg), "Regex execution error: %s", reg_err);
                    free(text_copy);
                    regfree(&re);
                    vm_set_error(vm, msg);
                    return false;
                }
                size_t m_start = offset + (size_t)pm.rm_so;
                size_t m_end = offset + (size_t)pm.rm_eo;
                size_t m_len = m_end - m_start;
                if (m_len > (size_t)UINT32_MAX) {
                    free(text_copy);
                    regfree(&re);
                    vm_set_error(vm, "Regex match exceeds maximum string length.");
                    return false;
                }
                EraStringObj *m_str = era_gc_alloc_string(
                    &vm->heap,
                    (m_len > 0u) ? (text_copy + m_start) : "",
                    (uint32_t)m_len,
                    vm_scan_roots,
                    vm);
                EraListObj *cur_list = (EraListObj *)regs[ins.a].as.obj;
                if (m_str == NULL || !era_list_push(&vm->heap, cur_list, era_val_obj(&m_str->header))) {
                    free(text_copy);
                    regfree(&re);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                if (m_len == 0u) {
                    if (m_end >= (size_t)text_len) {
                        break;
                    }
                    offset = m_end + (size_t)utf8_seq_len(text_copy, text_len, (uint32_t)m_end);
                } else {
                    offset = m_end;
                }
            }
            free(text_copy);
            regfree(&re);
            return true;
#else
            vm_set_error(vm, "regex_find_all is not supported on this platform.");
            return false;
#endif
        }
        case 66: { /* _regex_replace */
            const EraStringObj *text = require_string(vm, regs[c], "regex_replace requires non-null text.");
            if (text == NULL) return false;
            const EraStringObj *pattern = require_string(vm, regs[c + 1u], "regex_replace requires non-null pattern.");
            if (pattern == NULL) return false;
            const EraStringObj *replacement = require_string(vm, regs[c + 2u], "regex_replace requires non-null replacement.");
            if (replacement == NULL) return false;
            if (memchr(text->data, '\0', text->byte_len) != NULL) {
                vm_set_error(vm, "regex_replace text must not contain embedded NUL bytes.");
                return false;
            }
            if (memchr(pattern->data, '\0', pattern->byte_len) != NULL) {
                vm_trap(vm, "ParseError", "Invalid regex pattern: pattern contains embedded NUL byte.");
                return !vm->has_error;
            }
#if defined(__unix__) || defined(__APPLE__)
            regex_t re;
            if (!regex_compile_or_trap(vm, &re, pattern->data)) {
                return !vm->has_error;
            }
            uint32_t text_len = text->byte_len;
            size_t rep_len = (size_t)replacement->byte_len;
            char *out_buf = NULL;
            size_t out_len = 0u;
            size_t out_cap = 0u;
            size_t offset = 0u;
            for (;;) {
                int eflags = (offset > 0u) ? REG_NOTBOL : 0;
                regmatch_t pm;
                int rc = regexec(&re, text->data + offset, 1u, &pm, eflags);
                if (rc == REG_NOMATCH) {
                    if (offset < (size_t)text_len &&
                        !cbuf_append(&out_buf, &out_len, &out_cap, text->data + offset, (size_t)text_len - offset)) {
                        free(out_buf);
                        regfree(&re);
                        vm_set_error(vm, "Out of memory.");
                        return false;
                    }
                    break;
                }
                if (rc != 0) {
                    char reg_err[192];
                    char msg[256];
                    regerror(rc, &re, reg_err, sizeof(reg_err));
                    snprintf(msg, sizeof(msg), "Regex execution error: %s", reg_err);
                    free(out_buf);
                    regfree(&re);
                    vm_set_error(vm, msg);
                    return false;
                }
                size_t m_start = offset + (size_t)pm.rm_so;
                size_t m_end = offset + (size_t)pm.rm_eo;
                size_t m_len = m_end - m_start;
                if (m_start > offset &&
                    !cbuf_append(&out_buf, &out_len, &out_cap, text->data + offset, m_start - offset)) {
                    free(out_buf);
                    regfree(&re);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                if (rep_len > 0u &&
                    !cbuf_append(&out_buf, &out_len, &out_cap, replacement->data, rep_len)) {
                    free(out_buf);
                    regfree(&re);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                if (m_len == 0u) {
                    if (m_end >= (size_t)text_len) {
                        break;
                    }
                    size_t step = (size_t)utf8_seq_len(text->data, text_len, (uint32_t)m_end);
                    if (!cbuf_append(&out_buf, &out_len, &out_cap, text->data + m_end, step)) {
                        free(out_buf);
                        regfree(&re);
                        vm_set_error(vm, "Out of memory.");
                        return false;
                    }
                    offset = m_end + step;
                } else {
                    offset = m_end;
                }
            }
            regfree(&re);
            EraStringObj *res = era_gc_alloc_string(
                &vm->heap,
                (out_len > 0u) ? out_buf : "",
                (uint32_t)out_len,
                vm_scan_roots,
                vm);
            free(out_buf);
            if (res == NULL) {
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            vm_set_obj(&regs[ins.a], &res->header);
            return true;
#else
            vm_set_error(vm, "regex_replace is not supported on this platform.");
            return false;
#endif
        }
        case 67: { /* _regex_split */
            const EraStringObj *text = require_string(vm, regs[c], "regex_split requires non-null text.");
            if (text == NULL) return false;
            const EraStringObj *pattern = require_string(vm, regs[c + 1u], "regex_split requires non-null pattern.");
            if (pattern == NULL) return false;
            if (memchr(text->data, '\0', text->byte_len) != NULL) {
                vm_set_error(vm, "regex_split text must not contain embedded NUL bytes.");
                return false;
            }
            if (memchr(pattern->data, '\0', pattern->byte_len) != NULL) {
                vm_trap(vm, "ParseError", "Invalid regex pattern: pattern contains embedded NUL byte.");
                return !vm->has_error;
            }
#if defined(__unix__) || defined(__APPLE__)
            regex_t re;
            if (!regex_compile_or_trap(vm, &re, pattern->data)) {
                return !vm->has_error;
            }
            uint32_t text_len = text->byte_len;
            char *text_copy = (char *)malloc((size_t)text_len + 1u);
            if (text_copy == NULL) {
                regfree(&re);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            if (text_len > 0u) {
                memcpy(text_copy, text->data, text_len);
            }
            text_copy[text_len] = '\0';

            EraListObj *list = era_gc_alloc_list(&vm->heap, (uint8_t)ERA_VAL_OBJECT_REF, vm_scan_roots, vm);
            if (list == NULL) {
                free(text_copy);
                regfree(&re);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            vm_set_obj(&regs[ins.a], &list->header);

            size_t part_start = 0u;
            size_t offset = 0u;
            for (;;) {
                int eflags = (offset > 0u) ? REG_NOTBOL : 0;
                regmatch_t pm;
                int rc = regexec(&re, text_copy + offset, 1u, &pm, eflags);
                if (rc == REG_NOMATCH) {
                    break;
                }
                if (rc != 0) {
                    char reg_err[192];
                    char msg[256];
                    regerror(rc, &re, reg_err, sizeof(reg_err));
                    snprintf(msg, sizeof(msg), "Regex execution error: %s", reg_err);
                    free(text_copy);
                    regfree(&re);
                    vm_set_error(vm, msg);
                    return false;
                }
                size_t m_start = offset + (size_t)pm.rm_so;
                size_t m_end = offset + (size_t)pm.rm_eo;
                size_t m_len = m_end - m_start;
                size_t part_len = m_start - part_start;
                EraStringObj *part = era_gc_alloc_string(
                    &vm->heap,
                    (part_len > 0u) ? (text_copy + part_start) : "",
                    (uint32_t)part_len,
                    vm_scan_roots,
                    vm);
                EraListObj *cur_list = (EraListObj *)regs[ins.a].as.obj;
                if (part == NULL || !era_list_push(&vm->heap, cur_list, era_val_obj(&part->header))) {
                    free(text_copy);
                    regfree(&re);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                part_start = m_end;
                if (m_len == 0u) {
                    if (m_end >= (size_t)text_len) {
                        break;
                    }
                    offset = m_end + (size_t)utf8_seq_len(text_copy, text_len, (uint32_t)m_end);
                } else {
                    offset = m_end;
                }
            }
            {
                size_t tail_len = (size_t)text_len - part_start;
                EraStringObj *tail = era_gc_alloc_string(
                    &vm->heap,
                    (tail_len > 0u) ? (text_copy + part_start) : "",
                    (uint32_t)tail_len,
                    vm_scan_roots,
                    vm);
                EraListObj *cur_list = (EraListObj *)regs[ins.a].as.obj;
                if (tail == NULL || !era_list_push(&vm->heap, cur_list, era_val_obj(&tail->header))) {
                    free(text_copy);
                    regfree(&re);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
            }
            free(text_copy);
            regfree(&re);
            return true;
#else
            vm_set_error(vm, "regex_split is not supported on this platform.");
            return false;
#endif
        }
        case 68: { /* _sec_sha256 */
            const EraStringObj *src = require_string(vm, regs[c], "sec_sha256 requires non-null input.");
            if (src == NULL) return false;
            char hex[65];
            sha256_hex_digest((const uint8_t *)src->data, (size_t)src->byte_len, hex);
            EraStringObj *s = era_gc_alloc_string(&vm->heap, hex, 64u, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 69: { /* _sec_sha512 */
            const EraStringObj *src = require_string(vm, regs[c], "sec_sha512 requires non-null input.");
            if (src == NULL) return false;
            char hex[129];
            sha512_hex_digest((const uint8_t *)src->data, (size_t)src->byte_len, hex);
            EraStringObj *s = era_gc_alloc_string(&vm->heap, hex, 128u, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 70: { /* _sec_hmac_sha256 */
            const EraStringObj *key = require_string(vm, regs[c], "sec_hmac_sha256 requires non-null key.");
            if (key == NULL) return false;
            const EraStringObj *msg = require_string(vm, regs[c + 1u], "sec_hmac_sha256 requires non-null message.");
            if (msg == NULL) return false;
            char hex[65];
            hmac_sha256_hex_digest(
                (const uint8_t *)key->data,
                (size_t)key->byte_len,
                (const uint8_t *)msg->data,
                (size_t)msg->byte_len,
                hex);
            EraStringObj *s = era_gc_alloc_string(&vm->heap, hex, 64u, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 71: { /* _sec_base64_encode */
            const EraStringObj *src = require_string(vm, regs[c], "sec_base64_encode requires non-null input.");
            if (src == NULL) return false;
            size_t in_len = (size_t)src->byte_len;
            if (in_len == 0u) {
                EraStringObj *empty = era_gc_alloc_string(&vm->heap, "", 0u, vm_scan_roots, vm);
                if (empty == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&empty->header);
                return true;
            }
            size_t groups = (in_len - 1u) / 3u + 1u;
            if (groups > (size_t)UINT32_MAX / 4u) {
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            size_t out_len = groups * 4u;
            char *encoded = (char *)malloc(out_len);
            if (encoded == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            base64_encode((const uint8_t *)src->data, in_len, encoded);
            EraStringObj *s = era_gc_alloc_string(&vm->heap, encoded, (uint32_t)out_len, vm_scan_roots, vm);
            free(encoded);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 72: { /* _sec_base64_decode */
            const EraStringObj *src = require_string(vm, regs[c], "sec_base64_decode requires non-null input.");
            if (src == NULL) return false;
            size_t in_len = (size_t)src->byte_len;
            size_t non_ws = 0u;
            for (size_t i = 0u; i < in_len; i++) {
                if (!is_b64_space((unsigned char)src->data[i])) {
                    non_ws++;
                }
            }
            if (non_ws == 0u) {
                EraStringObj *empty = era_gc_alloc_string(&vm->heap, "", 0u, vm_scan_roots, vm);
                if (empty == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&empty->header);
                return true;
            }
            if ((non_ws % 4u) != 0u) {
                vm_set_error(vm, "Invalid Base64 string.");
                return false;
            }
            size_t max_out = (non_ws / 4u) * 3u;
            uint8_t *decoded = (uint8_t *)malloc(max_out);
            if (decoded == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            size_t out_len = 0u;
            unsigned char q[4];
            size_t qlen = 0u;
            bool seen_pad = false;
            bool valid = true;
            for (size_t i = 0u; i < in_len; i++) {
                unsigned char ch = (unsigned char)src->data[i];
                if (is_b64_space(ch)) continue;
                q[qlen++] = ch;
                if (qlen == 4u) {
                    if (seen_pad) {
                        valid = false;
                        break;
                    }
                    int v0 = base64_decode_char(q[0]);
                    int v1 = base64_decode_char(q[1]);
                    if (v0 < 0 || v1 < 0) {
                        valid = false;
                        break;
                    }
                    if (q[2] == '=') {
                        if (q[3] != '=') {
                            valid = false;
                            break;
                        }
                        seen_pad = true;
                        decoded[out_len++] = (uint8_t)(((unsigned int)v0 << 2) | ((unsigned int)v1 >> 4));
                    } else {
                        int v2 = base64_decode_char(q[2]);
                        if (v2 < 0) {
                            valid = false;
                            break;
                        }
                        if (q[3] == '=') {
                            seen_pad = true;
                            decoded[out_len++] = (uint8_t)(((unsigned int)v0 << 2) | ((unsigned int)v1 >> 4));
                            decoded[out_len++] = (uint8_t)((((unsigned int)v1 & 0x0Fu) << 4) | ((unsigned int)v2 >> 2));
                        } else {
                            int v3 = base64_decode_char(q[3]);
                            if (v3 < 0) {
                                valid = false;
                                break;
                            }
                            decoded[out_len++] = (uint8_t)(((unsigned int)v0 << 2) | ((unsigned int)v1 >> 4));
                            decoded[out_len++] = (uint8_t)((((unsigned int)v1 & 0x0Fu) << 4) | ((unsigned int)v2 >> 2));
                            decoded[out_len++] = (uint8_t)((((unsigned int)v2 & 0x03u) << 6) | (unsigned int)v3);
                        }
                    }
                    qlen = 0u;
                }
            }
            if (!valid) {
                free(decoded);
                vm_set_error(vm, "Invalid Base64 string.");
                return false;
            }
            EraStringObj *s = era_gc_alloc_string(&vm->heap, (const char *)decoded, (uint32_t)out_len, vm_scan_roots, vm);
            free(decoded);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 73: { /* _sec_uuid_v4 */
            static const char hex_digits[] = "0123456789abcdef";
            uint8_t raw[16];
            if (!read_csprng_bytes(raw, sizeof(raw))) {
                vm_set_error(vm, "CSPRNG unavailable: failed to read random bytes.");
                return false;
            }
            raw[6] = (uint8_t)((raw[6] & 0x0Fu) | 0x40u);
            raw[8] = (uint8_t)((raw[8] & 0x3Fu) | 0x80u);
            char uuid[37];
            size_t pos = 0u;
            for (size_t i = 0u; i < 16u; i++) {
                if (i == 4u || i == 6u || i == 8u || i == 10u) {
                    uuid[pos++] = '-';
                }
                uuid[pos++] = hex_digits[(raw[i] >> 4) & 0x0Fu];
                uuid[pos++] = hex_digits[raw[i] & 0x0Fu];
            }
            uuid[pos] = '\0';
            EraStringObj *s = era_gc_alloc_string(&vm->heap, uuid, 36u, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 74: { /* _sec_random_hex */
            int32_t count = regs[c].as.i32;
            if (count < 0 || count > 4096) {
                char msg[96];
                if (vm->module->minor_version >= ERA_ERAB_V16_MINOR_VERSION && vm->module->line_table_count > 0u) {
                    snprintf(msg, sizeof(msg), "sec_random_hex byte count must be between 0 and 4096: got %" PRId32 ".", count);
                } else {
                    snprintf(msg, sizeof(msg), "sec_random_hex byte count must be between 0 and 4096.");
                }
                vm_set_error(vm, msg);
                return false;
            }
            if (count == 0) {
                EraStringObj *empty = era_gc_alloc_string(&vm->heap, "", 0u, vm_scan_roots, vm);
                if (empty == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&empty->header);
                return true;
            }
            size_t byte_len = (size_t)count;
            uint8_t *raw = (uint8_t *)malloc(byte_len);
            if (raw == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            if (!read_csprng_bytes(raw, byte_len)) {
                free(raw);
                vm_set_error(vm, "CSPRNG unavailable: failed to read random bytes.");
                return false;
            }
            size_t hex_len = byte_len * 2u;
            char *hex = (char *)malloc(hex_len + 1u);
            if (hex == NULL) {
                free(raw);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            bytes_to_lower_hex(raw, byte_len, hex);
            free(raw);
            EraStringObj *s = era_gc_alloc_string(&vm->heap, hex, (uint32_t)hex_len, vm_scan_roots, vm);
            free(hex);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 75: /* _compiler_check_source */
        case 76: /* _compiler_build_file */
        case 77: { /* _compiler_run_file */
            char msg[128];
            snprintf(
                msg,
                sizeof(msg),
                "Syscall %" PRIu16 " (Compiler*) is intentionally unimplemented in the C runtime (decision D7: compiler remains in C#).",
                id);
            vm_set_error(vm, msg);
            return false;
        }
        case 78: { /* _str_from_char */
            uint32_t cp = (uint32_t)(regs[c].as.i32 & 0xFFFF);
            char buf[4];
            uint32_t len = 0u;
            if (cp < 0x80u) {
                buf[len++] = (char)cp;
            } else if (cp < 0x800u) {
                buf[len++] = (char)(0xC0u | (cp >> 6));
                buf[len++] = (char)(0x80u | (cp & 0x3Fu));
            } else {
                buf[len++] = (char)(0xE0u | (cp >> 12));
                buf[len++] = (char)(0x80u | ((cp >> 6) & 0x3Fu));
                buf[len++] = (char)(0x80u | (cp & 0x3Fu));
            }
            EraStringObj *s = era_gc_alloc_string(&vm->heap, buf, len, vm_scan_roots, vm);
            if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 79: { /* _nebula_open */
            const EraStringObj *nebula_id = require_string(vm, regs[c], "_nebula_open requires non-null nebulaId.");
            if (nebula_id == NULL) return false;
            const EraStringObj *config_json = NULL;
            if (regs[c + 1u].kind != (uint8_t)ERA_VAL_OBJECT_REF || regs[c + 1u].as.obj != NULL) {
                config_json = require_string(vm, regs[c + 1u], "_nebula_open requires string configJson.");
                if (config_json == NULL) return false;
            }
            EraNebulaHost *host = vm->opts.nebula_host;
            if (host == NULL) {
                vm_set_error(vm, "No native Nebula host is configured.");
                return false;
            }
            if (memchr(nebula_id->data, '\0', (size_t)nebula_id->byte_len) != NULL) {
                vm_set_error(vm, "_nebula_open nebulaId must not contain embedded NUL bytes.");
                return false;
            }
            const char *cfg_cstr = "";
            if (config_json != NULL) {
                if (memchr(config_json->data, '\0', (size_t)config_json->byte_len) != NULL) {
                    vm_set_error(vm, "_nebula_open configJson must not contain embedded NUL bytes.");
                    return false;
                }
                cfg_cstr = config_json->data;
            }
            EraNebulaHandle handle = ERA_NEBULA_HANDLE_INVALID;
            EraNebulaStatus st = era_nebula_open(host, nebula_id->data, cfg_cstr, &handle);
            if (st != ERA_NEBULA_OK) {
                vm_set_nebula_error(vm, host, st);
                return false;
            }
            regs[ins.a] = era_val_i64((int64_t)handle);
            return true;
        }
        case 80: { /* _nebula_call */
            EraNebulaHandle handle = (EraNebulaHandle)regs[c].as.i64;
            const EraStringObj *op = require_string(vm, regs[c + 1u], "_nebula_call requires non-null op.");
            if (op == NULL) return false;
            const EraStringObj *args_json = NULL;
            if (regs[c + 2u].kind != (uint8_t)ERA_VAL_OBJECT_REF || regs[c + 2u].as.obj != NULL) {
                args_json = require_string(vm, regs[c + 2u], "_nebula_call requires string argsJson.");
                if (args_json == NULL) return false;
            }
            EraNebulaHost *host = vm->opts.nebula_host;
            if (host == NULL) {
                vm_set_error(vm, "No native Nebula host is configured.");
                return false;
            }
            if (memchr(op->data, '\0', (size_t)op->byte_len) != NULL) {
                vm_set_error(vm, "_nebula_call op must not contain embedded NUL bytes.");
                return false;
            }
            EraNebulaVal arg_vals[1];
            const EraNebulaVal *call_args = NULL;
            size_t call_arg_count = 0u;
            if (!is_empty_nebula_args_json(args_json)) {
                arg_vals[0] = era_nebula_val_utf8_borrowed(args_json->data, (size_t)args_json->byte_len);
                call_args = arg_vals;
                call_arg_count = 1u;
            }
            EraNebulaVal res = era_nebula_val_null();
            EraNebulaStatus st = era_nebula_call(host, handle, op->data, call_args, call_arg_count, &res);
            if (st != ERA_NEBULA_OK) {
                era_nebula_val_release(&res);
                vm_set_nebula_error(vm, host, st);
                return false;
            }
            EraStringObj *out_str = NULL;
            switch (res.kind) {
                case ERA_NEBULA_VAL_NULL:
                    out_str = era_gc_alloc_string(&vm->heap, "", 0u, vm_scan_roots, vm);
                    break;
                case ERA_NEBULA_VAL_BOOL: {
                    const char *bstr = res.as.b ? "true" : "false";
                    out_str = era_gc_alloc_string(&vm->heap, bstr, (uint32_t)strlen(bstr), vm_scan_roots, vm);
                    break;
                }
                case ERA_NEBULA_VAL_I64: {
                    char buf[32];
                    int n = snprintf(buf, sizeof(buf), "%" PRId64, res.as.i64);
                    out_str = (n >= 0) ? era_gc_alloc_string(&vm->heap, buf, (uint32_t)n, vm_scan_roots, vm) : NULL;
                    break;
                }
                case ERA_NEBULA_VAL_F64: {
                    char buf[64];
                    int n;
                    if (isnan(res.as.f64)) {
                        n = snprintf(buf, sizeof(buf), "NaN");
                    } else if (isinf(res.as.f64)) {
                        n = snprintf(buf, sizeof(buf), "%s", res.as.f64 < 0.0 ? "-Infinity" : "Infinity");
                    } else {
                        n = snprintf(buf, sizeof(buf), "%.17g", res.as.f64);
                    }
                    out_str = (n >= 0) ? era_gc_alloc_string(&vm->heap, buf, (uint32_t)n, vm_scan_roots, vm) : NULL;
                    break;
                }
                case ERA_NEBULA_VAL_HANDLE: {
                    char buf[32];
                    int n = snprintf(buf, sizeof(buf), "%" PRIu64, (uint64_t)res.as.handle);
                    out_str = (n >= 0) ? era_gc_alloc_string(&vm->heap, buf, (uint32_t)n, vm_scan_roots, vm) : NULL;
                    break;
                }
                case ERA_NEBULA_VAL_UTF8: {
                    if (res.as.utf8.len > (size_t)UINT32_MAX ||
                        (res.as.utf8.data == NULL && res.as.utf8.len > 0u)) {
                        era_nebula_val_release(&res);
                        vm_set_error(vm, "Nebula call returned invalid UTF-8 string.");
                        return false;
                    }
                    const char *ptr = (res.as.utf8.len > 0u) ? res.as.utf8.data : "";
                    out_str = era_gc_alloc_string(&vm->heap, ptr, (uint32_t)res.as.utf8.len, vm_scan_roots, vm);
                    break;
                }
                case ERA_NEBULA_VAL_BYTES:
                case ERA_NEBULA_VAL_TENSOR:
                default:
                    era_nebula_val_release(&res);
                    vm_set_error(vm, "Nebula call returned unsupported non-string value kind.");
                    return false;
            }
            era_nebula_val_release(&res);
            if (out_str == NULL) {
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            regs[ins.a] = era_val_obj(&out_str->header);
            return true;
        }
        case 81: { /* _nebula_call_bin */
            EraNebulaHandle handle = (EraNebulaHandle)regs[c].as.i64;
            const EraStringObj *op = require_string(vm, regs[c + 1u], "_nebula_call_bin requires non-null op.");
            if (op == NULL) return false;
            const EraListObj *input_list = require_list(vm, regs[c + 2u], "_nebula_call_bin requires List<double> data.");
            if (input_list == NULL) return false;
            const EraStringObj *meta_json = NULL;
            if (regs[c + 3u].kind != (uint8_t)ERA_VAL_OBJECT_REF || regs[c + 3u].as.obj != NULL) {
                meta_json = require_string(vm, regs[c + 3u], "_nebula_call_bin requires string metaJson.");
                if (meta_json == NULL) return false;
            }
            EraNebulaHost *host = vm->opts.nebula_host;
            if (host == NULL) {
                vm_set_error(vm, "No native Nebula host is configured.");
                return false;
            }
            if (memchr(op->data, '\0', (size_t)op->byte_len) != NULL) {
                vm_set_error(vm, "_nebula_call_bin op must not contain embedded NUL bytes.");
                return false;
            }
            if (input_list->elem_kind != (uint8_t)ERA_VAL_NUMBER) {
                vm_set_error(vm, "_nebula_call_bin requires List<double> data.");
                return false;
            }
            size_t in_len = (size_t)input_list->len;
            double *in_buf = NULL;
            if (in_len > 0u) {
                if (in_len > SIZE_MAX / sizeof(double)) {
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                in_buf = (double *)malloc(in_len * sizeof(double));
                if (in_buf == NULL) {
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                for (size_t i = 0u; i < in_len; i++) {
                    if (input_list->items[i].kind != (uint8_t)ERA_VAL_NUMBER) {
                        free(in_buf);
                        vm_set_error(vm, "_nebula_call_bin requires List<double> data.");
                        return false;
                    }
                    in_buf[i] = input_list->items[i].as.number;
                }
            }
            int64_t shape[1];
            shape[0] = (int64_t)in_len;
            EraDLManagedTensor managed;
            memset(&managed, 0, sizeof(managed));
            managed.dl_tensor.data = in_buf;
            managed.dl_tensor.device.device_type = ERA_DL_CPU;
            managed.dl_tensor.device.device_id = 0;
            managed.dl_tensor.ndim = 1;
            managed.dl_tensor.dtype = era_dl_dtype_make((uint8_t)ERA_DL_FLOAT, 64u, 1u);
            managed.dl_tensor.shape = shape;
            managed.dl_tensor.strides = NULL;
            managed.dl_tensor.byte_offset = 0u;
            managed.manager_ctx = in_buf;
            managed.deleter = vm_free_call_bin_tensor;

            EraNebulaVal extra_vals[1];
            const EraNebulaVal *extra_args = NULL;
            size_t extra_arg_count = 0u;
            if (!is_empty_nebula_args_json(meta_json)) {
                extra_vals[0] = era_nebula_val_utf8_borrowed(meta_json->data, (size_t)meta_json->byte_len);
                extra_args = extra_vals;
                extra_arg_count = 1u;
            }
            EraNebulaVal res = era_nebula_val_null();
            EraNebulaStatus st = era_nebula_call_bin(host, handle, op->data, &managed, extra_args, extra_arg_count, &res);
            if (st != ERA_NEBULA_OK) {
                era_nebula_val_release(&res);
                vm_set_nebula_error(vm, host, st);
                return false;
            }
            EraListObj *out_list = era_gc_alloc_list(&vm->heap, (uint8_t)ERA_VAL_NUMBER, vm_scan_roots, vm);
            if (out_list == NULL) {
                era_nebula_val_release(&res);
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            switch (res.kind) {
                case ERA_NEBULA_VAL_NULL:
                    break;
                case ERA_NEBULA_VAL_F64:
                    if (!era_list_push(&vm->heap, out_list, era_val_number(res.as.f64))) {
                        era_nebula_val_release(&res);
                        vm_set_error(vm, "Out of memory growing list.");
                        return false;
                    }
                    break;
                case ERA_NEBULA_VAL_I64:
                    if (!era_list_push(&vm->heap, out_list, era_val_number((double)res.as.i64))) {
                        era_nebula_val_release(&res);
                        vm_set_error(vm, "Out of memory growing list.");
                        return false;
                    }
                    break;
                case ERA_NEBULA_VAL_BOOL:
                    if (!era_list_push(&vm->heap, out_list, era_val_number(res.as.b ? 1.0 : 0.0))) {
                        era_nebula_val_release(&res);
                        vm_set_error(vm, "Out of memory growing list.");
                        return false;
                    }
                    break;
                case ERA_NEBULA_VAL_BYTES: {
                    if ((res.as.bytes.len % sizeof(double)) != 0u ||
                        (res.as.bytes.data == NULL && res.as.bytes.len > 0u)) {
                        era_nebula_val_release(&res);
                        vm_set_error(vm, "Nebula call_bin returned byte buffer not aligned to float64 elements.");
                        return false;
                    }
                    size_t count = res.as.bytes.len / sizeof(double);
                    if (count > (size_t)UINT32_MAX) {
                        era_nebula_val_release(&res);
                        vm_set_error(vm, "Nebula call_bin byte buffer element count overflow.");
                        return false;
                    }
                    for (size_t i = 0u; i < count; i++) {
                        double elem = 0.0;
                        memcpy(&elem, res.as.bytes.data + i * sizeof(double), sizeof(double));
                        if (!era_list_push(&vm->heap, out_list, era_val_number(elem))) {
                            era_nebula_val_release(&res);
                            vm_set_error(vm, "Out of memory growing list.");
                            return false;
                        }
                    }
                    break;
                }
                case ERA_NEBULA_VAL_TENSOR: {
                    if (res.as.tensor == NULL) {
                        era_nebula_val_release(&res);
                        vm_set_error(vm, "Nebula call_bin returned null tensor.");
                        return false;
                    }
                    const EraDLTensor *t = &res.as.tensor->dl_tensor;
                    EraDLStatus dl_st = era_dl_tensor_validate(t, true);
                    if (dl_st != ERA_DL_OK ||
                        t->device.device_type != ERA_DL_CPU ||
                        t->dtype.code != (uint8_t)ERA_DL_FLOAT ||
                        t->dtype.bits != 64u ||
                        t->dtype.lanes != 1u) {
                        era_nebula_val_release(&res);
                        vm_set_error(vm, "Nebula call_bin returned unsupported tensor format (expected contiguous CPU float64).");
                        return false;
                    }
                    size_t count = 0u;
                    dl_st = era_dl_tensor_element_count(t, &count);
                    if (dl_st != ERA_DL_OK || count > (size_t)UINT32_MAX) {
                        era_nebula_val_release(&res);
                        vm_set_error(vm, "Nebula call_bin tensor element count overflow.");
                        return false;
                    }
                    if (count > 0u) {
                        const uint8_t *base = (const uint8_t *)t->data + (size_t)t->byte_offset;
                        for (size_t i = 0u; i < count; i++) {
                            double elem = 0.0;
                            memcpy(&elem, base + i * sizeof(double), sizeof(double));
                            if (!era_list_push(&vm->heap, out_list, era_val_number(elem))) {
                                era_nebula_val_release(&res);
                                vm_set_error(vm, "Out of memory growing list.");
                                return false;
                            }
                        }
                    }
                    break;
                }
                default:
                    era_nebula_val_release(&res);
                    vm_set_error(vm, "Nebula call_bin returned unsupported value kind.");
                    return false;
            }
            era_nebula_val_release(&res);
            regs[ins.a] = era_val_obj(&out_list->header);
            return true;
        }
        case 82: { /* _nebula_close */
            EraNebulaHost *host = vm->opts.nebula_host;
            if (host == NULL) {
                vm_set_error(vm, "No native Nebula host is configured.");
                return false;
            }
            EraNebulaHandle handle = (EraNebulaHandle)regs[c].as.i64;
            EraNebulaStatus st = era_nebula_close(host, handle);
            if (st != ERA_NEBULA_OK) {
                vm_set_nebula_error(vm, host, st);
                return false;
            }
            return true;
        }
        case 83: { /* _nebula_info */
            const EraStringObj *nebula_id = require_string(vm, regs[c], "_nebula_info requires non-null nebulaId.");
            if (nebula_id == NULL) return false;
            EraNebulaHost *host = vm->opts.nebula_host;
            if (host == NULL) {
                vm_set_error(vm, "No native Nebula host is configured.");
                return false;
            }
            if (memchr(nebula_id->data, '\0', (size_t)nebula_id->byte_len) != NULL) {
                vm_set_error(vm, "_nebula_info nebulaId must not contain embedded NUL bytes.");
                return false;
            }
            size_t cap = 4096u;
            char *buf = (char *)malloc(cap);
            if (buf == NULL) {
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            EraNebulaStatus st = ERA_NEBULA_OK;
            for (;;) {
                st = era_nebula_info(host, nebula_id->data, buf, cap);
                if (st != ERA_NEBULA_ERR_OVERFLOW || cap >= 1024u * 1024u) {
                    break;
                }
                size_t new_cap = cap * 2u;
                char *grown = (char *)realloc(buf, new_cap);
                if (grown == NULL) {
                    free(buf);
                    vm_set_error(vm, "Out of memory.");
                    return false;
                }
                buf = grown;
                cap = new_cap;
            }
            if (st != ERA_NEBULA_OK) {
                free(buf);
                vm_set_nebula_error(vm, host, st);
                return false;
            }
            size_t info_len = strlen(buf);
            if (info_len > (size_t)UINT32_MAX) {
                free(buf);
                vm_set_error(vm, "Nebula info exceeds maximum string length.");
                return false;
            }
            EraStringObj *s = era_gc_alloc_string(&vm->heap, buf, (uint32_t)info_len, vm_scan_roots, vm);
            free(buf);
            if (s == NULL) {
                vm_set_error(vm, "Out of memory.");
                return false;
            }
            regs[ins.a] = era_val_obj(&s->header);
            return true;
        }
        case 84: { /* _nebula_available */
            const EraStringObj *nebula_id = require_string(vm, regs[c], "_nebula_available requires non-null nebulaId.");
            if (nebula_id == NULL) return false;
            EraNebulaHost *host = vm->opts.nebula_host;
            if (host == NULL || memchr(nebula_id->data, '\0', (size_t)nebula_id->byte_len) != NULL) {
                regs[ins.a] = era_val_bool(false);
                return true;
            }
            regs[ins.a] = era_val_bool(era_nebula_available(host, nebula_id->data));
            return true;
        }
        default: {
            char msg[96];
            snprintf(msg, sizeof(msg), "Syscall %" PRIu16 " is not yet implemented in the C runtime P1.", id);
            vm_set_error(vm, msg);
            return false;
        }
    }
}

bool era_vm_execute(const EraErabModule *module, const EraVmOptions *options, EraVmResult *out_result) {
    memset(out_result, 0, sizeof(*out_result));
    if (module == NULL) {
        snprintf(out_result->error_message, sizeof(out_result->error_message), "Module is null.");
        return false;
    }
    if (module->entry_func_index == -1) {
        out_result->ok = true;
        out_result->exit_code = 0;
        return true;
    }
    if (module->entry_func_index < 0 || (uint32_t)module->entry_func_index >= module->function_count) {
        snprintf(out_result->error_message, sizeof(out_result->error_message), "Module has no valid entry function.");
        return false;
    }

    VmState vm;
    memset(&vm, 0, sizeof(vm));
    vm.module = module;
    vm.opts = (options != NULL) ? *options : era_vm_options_default();
    if (vm.opts.max_steps == 0u) vm.opts.max_steps = ERA_VM_DEFAULT_MAX_STEPS;
    FILE *out = vm.opts.stdout_file != NULL ? vm.opts.stdout_file : stdout;

    era_gc_init(&vm.heap, vm.opts.max_heap_bytes, vm.opts.gc_stress, vm.opts.verify_heap);

    if (!push_frame(&vm, (uint32_t)module->entry_func_index, false, 0u, NULL, 0u, 0u)) {
        out_result->ok = false;
        snprintf(out_result->error_message, sizeof(out_result->error_message), "%s", vm.error_msg);
        era_gc_free(&vm.heap);
        free(vm.reg_stack);
        free(vm.frames);
        return false;
    }

#if (defined(__GNUC__) || defined(__clang__)) && defined(ERA_USE_COMPUTED_GOTO)
#define ERA_VM_THREADED 1
#else
#define ERA_VM_THREADED 0
#endif

#define VM_SYNC_FRAME() do { \
    cf->ip_rel = ip_rel; \
    vm.steps = steps; \
} while (0)

#define VM_LOAD_FRAME() do { \
    cf = &vm.frames[vm.frame_count - 1u]; \
    code_offset = cf->code_offset; \
    code_length = cf->code_length; \
    ip_rel = cf->ip_rel; \
    code_base = instrs + code_offset; \
    regs = (cf->reg_count > 0u) ? (vm.reg_stack + cf->reg_base) : NULL; \
} while (0)

    const EraInstruction * const instrs = module->instructions;
    const uint64_t max_steps = vm.opts.max_steps;
    uint64_t steps = vm.steps;
    CallFrame *cf = NULL;
    EraValue *regs = NULL;
    uint32_t code_offset = 0u;
    uint32_t code_length = 0u;
    uint32_t ip_rel = 0u;
    const EraInstruction *code_base = NULL;
    EraInstruction ins;

    VM_LOAD_FRAME();

#if ERA_VM_THREADED
    __extension__ static const void * const dispatch_table[(size_t)ERA_OP_CASTTYPE + 1u] = {
        [ERA_OP_NOP]           = &&op_NOP,
        [ERA_OP_LOADK]         = &&op_LOADK,
        [ERA_OP_MOVE]          = &&op_MOVE,
        [ERA_OP_ADD]           = &&op_ADD,
        [ERA_OP_SUB]           = &&op_SUB,
        [ERA_OP_MUL]           = &&op_MUL,
        [ERA_OP_DIV]           = &&op_DIV,
        [ERA_OP_NEG]           = &&op_NEG,
        [ERA_OP_CALL]          = &&op_CALL,
        [ERA_OP_RET]           = &&op_RET,
        [ERA_OP_PRINT]         = &&op_PRINT,
        [ERA_OP_HALT]          = &&op_HALT,
        [ERA_OP_MOD]           = &&op_MOD,
        [ERA_OP_LOADB]         = &&op_LOADB,
        [ERA_OP_NOT]           = &&op_NOT,
        [ERA_OP_CMPEQ]         = &&op_CMPEQ,
        [ERA_OP_CMPNE]         = &&op_CMPNE,
        [ERA_OP_CMPLT]         = &&op_CMPLT,
        [ERA_OP_CMPLE]         = &&op_CMPLE,
        [ERA_OP_CMPGT]         = &&op_CMPGT,
        [ERA_OP_CMPGE]         = &&op_CMPGE,
        [ERA_OP_JMP]           = &&op_JMP,
        [ERA_OP_JMP_IF_FALSE]  = &&op_JMP_IF_FALSE,
        [ERA_OP_PRINT_BOOL]    = &&op_PRINT_BOOL,
        [ERA_OP_LOADNULL]      = &&op_LOADNULL,
        [ERA_OP_LOADS]         = &&op_LOADS,
        [ERA_OP_STRCONCAT]     = &&op_STRCONCAT,
        [ERA_OP_STRLEN]        = &&op_STRLEN,
        [ERA_OP_STRBYTE]       = &&op_STRBYTE,
        [ERA_OP_STRSLICE]      = &&op_STRSLICE,
        [ERA_OP_NEWLIST]       = &&op_NEWLIST,
        [ERA_OP_LISTADD]       = &&op_LISTADD,
        [ERA_OP_LISTGET]       = &&op_LISTGET,
        [ERA_OP_LISTSET]       = &&op_LISTSET,
        [ERA_OP_LISTLEN]       = &&op_LISTLEN,
        [ERA_OP_NEWOBJ]        = &&op_NEWOBJ,
        [ERA_OP_GETFIELD]      = &&op_GETFIELD,
        [ERA_OP_SETFIELD]      = &&op_SETFIELD,
        [ERA_OP_PRINT_STR]     = &&op_PRINT_STR,
        [ERA_OP_PRINT_OBJ]     = &&op_PRINT_OBJ,
        [ERA_OP_SYSCALL]       = &&op_SYSCALL,
        [ERA_OP_MKCLOSURE]     = &&op_MKCLOSURE,
        [ERA_OP_CALL_INDIRECT] = &&op_CALL_INDIRECT,
        [ERA_OP_GETCAPTURE]    = &&op_GETCAPTURE,
        [ERA_OP_LOADI32]       = &&op_LOADI32,
        [ERA_OP_LOADI64]       = &&op_LOADI64,
        [ERA_OP_LOADF32]       = &&op_LOADF32,
        [ERA_OP_ADDI]          = &&op_ADDI,
        [ERA_OP_SUBI]          = &&op_SUBI,
        [ERA_OP_MULI]          = &&op_MULI,
        [ERA_OP_DIVI]          = &&op_DIVI,
        [ERA_OP_MODI]          = &&op_MODI,
        [ERA_OP_NEGI]          = &&op_NEGI,
        [ERA_OP_ADDL]          = &&op_ADDL,
        [ERA_OP_SUBL]          = &&op_SUBL,
        [ERA_OP_MULL]          = &&op_MULL,
        [ERA_OP_DIVL]          = &&op_DIVL,
        [ERA_OP_MODL]          = &&op_MODL,
        [ERA_OP_NEGL]          = &&op_NEGL,
        [ERA_OP_ADDF]          = &&op_ADDF,
        [ERA_OP_SUBF]          = &&op_SUBF,
        [ERA_OP_MULF]          = &&op_MULF,
        [ERA_OP_DIVF]          = &&op_DIVF,
        [ERA_OP_MODF]          = &&op_MODF,
        [ERA_OP_NEGF]          = &&op_NEGF,
        [ERA_OP_CMPEQ_I]       = &&op_CMPEQ_I,
        [ERA_OP_CMPNE_I]       = &&op_CMPNE_I,
        [ERA_OP_CMPLT_I]       = &&op_CMPLT_I,
        [ERA_OP_CMPLE_I]       = &&op_CMPLE_I,
        [ERA_OP_CMPGT_I]       = &&op_CMPGT_I,
        [ERA_OP_CMPGE_I]       = &&op_CMPGE_I,
        [ERA_OP_CMPEQ_L]       = &&op_CMPEQ_L,
        [ERA_OP_CMPNE_L]       = &&op_CMPNE_L,
        [ERA_OP_CMPLT_L]       = &&op_CMPLT_L,
        [ERA_OP_CMPLE_L]       = &&op_CMPLE_L,
        [ERA_OP_CMPGT_L]       = &&op_CMPGT_L,
        [ERA_OP_CMPGE_L]       = &&op_CMPGE_L,
        [ERA_OP_CMPEQ_F]       = &&op_CMPEQ_F,
        [ERA_OP_CMPNE_F]       = &&op_CMPNE_F,
        [ERA_OP_CMPLT_F]       = &&op_CMPLT_F,
        [ERA_OP_CMPLE_F]       = &&op_CMPLE_F,
        [ERA_OP_CMPGT_F]       = &&op_CMPGT_F,
        [ERA_OP_CMPGE_F]       = &&op_CMPGE_F,
        [ERA_OP_CONV]          = &&op_CONV,
        [ERA_OP_PRINT_I32]     = &&op_PRINT_I32,
        [ERA_OP_PRINT_I64]     = &&op_PRINT_I64,
        [ERA_OP_PRINT_F32]     = &&op_PRINT_F32,
        [ERA_OP_THROW]         = &&op_THROW,
        [ERA_OP_PRINT_CHAR]    = &&op_PRINT_CHAR,
        [ERA_OP_ISTYPE]        = &&op_ISTYPE,
        [ERA_OP_CASTTYPE]      = &&op_CASTTYPE
    };

#define VM_OP(name) op_##name:
#define VM_DISPATCH() do { \
    if (steps >= max_steps) { \
        VM_SYNC_FRAME(); \
        vm_set_error(&vm, "Execution step limit exceeded."); \
        goto vm_exit; \
    } \
    steps++; \
    if (ip_rel >= code_length) { \
        VM_SYNC_FRAME(); \
        vm_set_error(&vm, "Instruction pointer fell off end of function."); \
        goto vm_exit; \
    } \
    ins = code_base[ip_rel++]; \
    if (ins.op > (uint8_t)ERA_OP_CASTTYPE) { \
        VM_SYNC_FRAME(); \
        vm_set_error(&vm, "Unknown opcode in C VM."); \
        goto vm_exit; \
    } \
    goto *dispatch_table[ins.op]; \
} while (0)

    VM_DISPATCH();
#else
#define VM_OP(name) case ERA_OP_##name:
#define VM_DISPATCH() break

    for (;;) {
        if (steps >= max_steps) {
            VM_SYNC_FRAME();
            vm_set_error(&vm, "Execution step limit exceeded.");
            goto vm_exit;
        }
        steps++;
        if (ip_rel >= code_length) {
            VM_SYNC_FRAME();
            vm_set_error(&vm, "Instruction pointer fell off end of function.");
            goto vm_exit;
        }
        ins = code_base[ip_rel++];

        switch (ins.op) {
#endif
            VM_OP(NOP)
                VM_DISPATCH();
            VM_OP(LOADK)
                vm_set_num(&regs[ins.a], module->constants[ins.b].as.number_value);
                VM_DISPATCH();
            VM_OP(MOVE)
                regs[ins.a] = regs[ins.b];
                VM_DISPATCH();
            VM_OP(ADD)
                vm_set_num(&regs[ins.a], regs[ins.b].as.number + regs[ins.c].as.number);
                VM_DISPATCH();
            VM_OP(SUB)
                vm_set_num(&regs[ins.a], regs[ins.b].as.number - regs[ins.c].as.number);
                VM_DISPATCH();
            VM_OP(MUL)
                vm_set_num(&regs[ins.a], regs[ins.b].as.number * regs[ins.c].as.number);
                VM_DISPATCH();
            VM_OP(DIV)
                if (module->minor_version < ERA_ERAB_V13_MINOR_VERSION && regs[ins.c].as.number == 0.0) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "ArithmeticError", "Division by zero.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                vm_set_num(&regs[ins.a], regs[ins.b].as.number / regs[ins.c].as.number);
                VM_DISPATCH();
            VM_OP(MOD)
                if (module->minor_version < ERA_ERAB_V13_MINOR_VERSION && regs[ins.c].as.number == 0.0) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "ArithmeticError", "Modulo by zero.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                vm_set_num(&regs[ins.a], fmod(regs[ins.b].as.number, regs[ins.c].as.number));
                VM_DISPATCH();
            VM_OP(NEG)
                vm_set_num(&regs[ins.a], -regs[ins.b].as.number);
                VM_DISPATCH();
            VM_OP(LOADB)
                if (ins.b > 1u) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "LOADB immediate out of range.");
                    goto vm_exit;
                }
                vm_set_bool(&regs[ins.a], ins.b != 0u);
                VM_DISPATCH();
            VM_OP(NOT)
                vm_set_bool(&regs[ins.a], !regs[ins.b].as.b);
                VM_DISPATCH();
            VM_OP(CMPEQ)
                vm_set_bool(&regs[ins.a], values_equal(regs[ins.b], regs[ins.c]));
                VM_DISPATCH();
            VM_OP(CMPNE)
                vm_set_bool(&regs[ins.a], !values_equal(regs[ins.b], regs[ins.c]));
                VM_DISPATCH();
            VM_OP(CMPLT)
                vm_set_bool(&regs[ins.a], regs[ins.b].as.number < regs[ins.c].as.number);
                VM_DISPATCH();
            VM_OP(CMPLE)
                vm_set_bool(&regs[ins.a], regs[ins.b].as.number <= regs[ins.c].as.number);
                VM_DISPATCH();
            VM_OP(CMPGT)
                vm_set_bool(&regs[ins.a], regs[ins.b].as.number > regs[ins.c].as.number);
                VM_DISPATCH();
            VM_OP(CMPGE)
                vm_set_bool(&regs[ins.a], regs[ins.b].as.number >= regs[ins.c].as.number);
                VM_DISPATCH();
            VM_OP(JMP)
                ip_rel = ins.b;
                VM_DISPATCH();
            VM_OP(JMP_IF_FALSE)
                if (!regs[ins.a].as.b) ip_rel = ins.b;
                VM_DISPATCH();
            VM_OP(PRINT)
                print_double(out, regs[ins.a].as.number);
                VM_DISPATCH();
            VM_OP(PRINT_BOOL)
                fputs(regs[ins.a].as.b ? "true\n" : "false\n", out);
                VM_DISPATCH();
            VM_OP(PRINT_STR)
            VM_OP(PRINT_OBJ)
                print_object(out, module, regs[ins.a].as.obj);
                VM_DISPATCH();
            VM_OP(PRINT_I32)
                fprintf(out, "%" PRId32 "\n", regs[ins.a].as.i32);
                VM_DISPATCH();
            VM_OP(PRINT_I64)
                fprintf(out, "%" PRId64 "\n", regs[ins.a].as.i64);
                VM_DISPATCH();
            VM_OP(PRINT_F32)
                print_float(out, regs[ins.a].as.f32);
                VM_DISPATCH();
            VM_OP(PRINT_CHAR)
                print_utf8_char(out, regs[ins.a].as.i32);
                VM_DISPATCH();
            VM_OP(LOADNULL)
                vm_set_null(&regs[ins.a]);
                VM_DISPATCH();
            VM_OP(LOADS) {
                uint32_t sym_idx = module->constants[ins.b].as.string_sym_idx;
                const EraSymbol *sym = &module->symbols[sym_idx];
                VM_SYNC_FRAME();
                EraStringObj *s = era_gc_alloc_string(&vm.heap, sym->data, sym->byte_len, vm_scan_roots, &vm);
                if (s == NULL) {
                    vm_set_error(&vm, "Out of memory.");
                    goto vm_exit;
                }
                vm_set_obj(&regs[ins.a], &s->header);
                VM_DISPATCH();
            }
            VM_OP(STRCONCAT) {
                const EraStringObj *a = (const EraStringObj *)regs[ins.b].as.obj;
                const EraStringObj *b = (const EraStringObj *)regs[ins.c].as.obj;
                uint32_t la = (a != NULL) ? a->byte_len : 0u;
                uint32_t lb = (b != NULL) ? b->byte_len : 0u;
                if (lb > UINT32_MAX - la) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Out of memory.");
                    goto vm_exit;
                }
                uint32_t total = la + lb;
                char stack_buf[256];
                char *tmp = ((size_t)total < sizeof(stack_buf)) ? stack_buf : (char *)malloc((size_t)total + 1u);
                if (tmp == NULL) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Out of memory.");
                    goto vm_exit;
                }
                if (la > 0u) memcpy(tmp, a->data, la);
                if (lb > 0u) memcpy(tmp + la, b->data, lb);
                tmp[total] = '\0';
                VM_SYNC_FRAME();
                EraStringObj *s = era_gc_alloc_string(&vm.heap, tmp, total, vm_scan_roots, &vm);
                if (tmp != stack_buf) free(tmp);
                if (s == NULL) {
                    vm_set_error(&vm, "Out of memory.");
                    goto vm_exit;
                }
                vm_set_obj(&regs[ins.a], &s->header);
                VM_DISPATCH();
            }
            VM_OP(STRLEN) {
                const EraStringObj *s = (const EraStringObj *)regs[ins.b].as.obj;
                if (s == NULL) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "NullReferenceError", "Null reference: cannot read length of null string.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                vm_set_num(&regs[ins.a], (double)s->byte_len);
                VM_DISPATCH();
            }
            VM_OP(STRBYTE) {
                const EraStringObj *s = (const EraStringObj *)regs[ins.b].as.obj;
                int64_t idx = (int64_t)regs[ins.c].as.number;
                if (s == NULL) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "NullReferenceError", "Null reference in STRBYTE.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                if (idx < 0 || (uint64_t)idx >= s->byte_len) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "IndexOutOfBoundsError", "String index out of range.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                vm_set_num(&regs[ins.a], (double)(uint8_t)s->data[idx]);
                VM_DISPATCH();
            }
            VM_OP(STRSLICE) {
                const EraStringObj *s = (const EraStringObj *)regs[ins.b].as.obj;
                int64_t start = (int64_t)regs[ins.c].as.number;
                int64_t len = (int64_t)regs[ins.c + 1u].as.number;
                if (s == NULL) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "NullReferenceError", "Null reference in STRSLICE.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                if (start < 0 || len < 0 || (uint64_t)start > s->byte_len || (uint64_t)len > (s->byte_len - (uint64_t)start)) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "String slice range out of bounds.");
                    goto vm_exit;
                }
                VM_SYNC_FRAME();
                EraStringObj *sub = era_gc_alloc_string(&vm.heap, s->data + start, (uint32_t)len, vm_scan_roots, &vm);
                if (sub == NULL) {
                    vm_set_error(&vm, "Out of memory.");
                    goto vm_exit;
                }
                vm_set_obj(&regs[ins.a], &sub->header);
                VM_DISPATCH();
            }
            VM_OP(NEWLIST) {
                VM_SYNC_FRAME();
                EraListObj *list = era_gc_alloc_list(&vm.heap, ins.aux, vm_scan_roots, &vm);
                if (list == NULL) {
                    vm_set_error(&vm, "Out of memory.");
                    goto vm_exit;
                }
                vm_set_obj(&regs[ins.a], &list->header);
                VM_DISPATCH();
            }
            VM_OP(LISTADD) {
                EraListObj *list = (EraListObj *)regs[ins.a].as.obj;
                if (list == NULL) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Null reference in LISTADD.");
                    goto vm_exit;
                }
                if (!era_list_push(&vm.heap, list, regs[ins.b])) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Out of memory growing list.");
                    goto vm_exit;
                }
                VM_DISPATCH();
            }
            VM_OP(LISTGET) {
                const EraListObj *list = (const EraListObj *)regs[ins.b].as.obj;
                int64_t idx = (int64_t)regs[ins.c].as.number;
                if (list == NULL) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "NullReferenceError", "Null reference in LISTGET.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                if (idx < 0 || (uint64_t)idx >= list->len) {
                    char msg[96];
                    snprintf(msg, sizeof(msg), "List index out of range: index %" PRId64 ", list size %" PRIu32 ".", idx, list->len);
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "IndexOutOfBoundsError", msg);
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                regs[ins.a] = list->items[idx];
                VM_DISPATCH();
            }
            VM_OP(LISTSET) {
                EraListObj *list = (EraListObj *)regs[ins.a].as.obj;
                int64_t idx = (int64_t)regs[ins.b].as.number;
                if (list == NULL) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "NullReferenceError", "Null reference in LISTSET.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                if (idx < 0 || (uint64_t)idx >= list->len) {
                    char msg[96];
                    snprintf(msg, sizeof(msg), "List index out of range: index %" PRId64 ", list size %" PRIu32 ".", idx, list->len);
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "IndexOutOfBoundsError", msg);
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                list->items[idx] = regs[ins.c];
                VM_DISPATCH();
            }
            VM_OP(LISTLEN) {
                const EraListObj *list = (const EraListObj *)regs[ins.b].as.obj;
                if (list == NULL) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Null reference in LISTLEN.");
                    goto vm_exit;
                }
                vm_set_num(&regs[ins.a], (double)list->len);
                VM_DISPATCH();
            }
            VM_OP(NEWOBJ) {
                const EraTypeDesc *td = &module->types[ins.b];
                VM_SYNC_FRAME();
                EraInstanceObj *inst = era_gc_alloc_instance(&vm.heap, ins.b, td->field_count, vm_scan_roots, &vm);
                if (inst == NULL) {
                    vm_set_error(&vm, "Out of memory.");
                    goto vm_exit;
                }
                for (uint32_t f = 0u; f < td->field_count; f++) {
                    inst->fields[f] = default_value_for_kind(td->fields[f].kind);
                }
                vm_set_obj(&regs[ins.a], &inst->header);
                VM_DISPATCH();
            }
            VM_OP(GETFIELD) {
                const EraInstanceObj *inst = (const EraInstanceObj *)regs[ins.b].as.obj;
                if (inst == NULL) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Null reference: cannot read field.");
                    goto vm_exit;
                }
                regs[ins.a] = inst->fields[ins.c];
                VM_DISPATCH();
            }
            VM_OP(SETFIELD) {
                EraInstanceObj *inst = (EraInstanceObj *)regs[ins.a].as.obj;
                if (inst == NULL) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Null reference: cannot set field.");
                    goto vm_exit;
                }
                inst->fields[ins.b] = regs[ins.c];
                VM_DISPATCH();
            }
            VM_OP(ISTYPE) {
                bool matches = false;
                if (regs[ins.b].kind == (uint8_t)ERA_VAL_OBJECT_REF &&
                    regs[ins.b].as.obj != NULL &&
                    regs[ins.b].as.obj->kind == (uint8_t)ERA_OBJ_INSTANCE) {
                    const EraInstanceObj *inst = (const EraInstanceObj *)regs[ins.b].as.obj;
                    matches = (inst->type_id == (uint32_t)ins.c);
                }
                vm_set_bool(&regs[ins.a], matches);
                VM_DISPATCH();
            }
            VM_OP(CASTTYPE) {
                if (regs[ins.b].as.obj == NULL) {
                    vm_set_null(&regs[ins.a]);
                    VM_DISPATCH();
                }
                if (regs[ins.b].as.obj->kind != (uint8_t)ERA_OBJ_INSTANCE ||
                    ((const EraInstanceObj *)regs[ins.b].as.obj)->type_id != (uint32_t)ins.c) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Invalid type cast.");
                    goto vm_exit;
                }
                regs[ins.a] = regs[ins.b];
                VM_DISPATCH();
            }
            VM_OP(MKCLOSURE) {
                VM_SYNC_FRAME();
                EraClosureObj *cl = era_gc_alloc_closure(&vm.heap, ins.b, ins.aux, vm_scan_roots, &vm);
                if (cl == NULL) {
                    vm_set_error(&vm, "Out of memory.");
                    goto vm_exit;
                }
                for (uint32_t k = 0u; k < ins.aux; k++) {
                    cl->captures[k] = regs[ins.c + k];
                }
                vm_set_obj(&regs[ins.a], &cl->header);
                VM_DISPATCH();
            }
            VM_OP(GETCAPTURE) {
                if (regs[ins.b].kind != (uint8_t)ERA_VAL_OBJECT_REF ||
                    regs[ins.b].as.obj == NULL ||
                    regs[ins.b].as.obj->kind != (uint8_t)ERA_OBJ_CLOSURE) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Null reference: cannot read capture from a null closure.");
                    goto vm_exit;
                }
                const EraClosureObj *cl = (const EraClosureObj *)regs[ins.b].as.obj;
                if ((uint32_t)ins.c >= cl->capture_count) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Closure capture index out of bounds.");
                    goto vm_exit;
                }
                regs[ins.a] = cl->captures[ins.c];
                VM_DISPATCH();
            }
            VM_OP(CALL) {
                const EraFunctionEntry *callee = &module->functions[ins.b];
                bool has_ret = (callee->return_kind != (uint8_t)ERA_RET_VOID);
                uint32_t caller_arg_base = cf->reg_base + (uint32_t)ins.c;
                VM_SYNC_FRAME();
                if (!push_frame(&vm, ins.b, has_ret, ins.a, NULL, caller_arg_base, ins.aux)) {
                    goto vm_exit;
                }
                VM_LOAD_FRAME();
                VM_DISPATCH();
            }
            VM_OP(CALL_INDIRECT) {
                if ((uint32_t)ins.aux >= module->signature_count) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "CALL_INDIRECT signature out of bounds.");
                    goto vm_exit;
                }
                if (regs[ins.b].kind != (uint8_t)ERA_VAL_OBJECT_REF ||
                    regs[ins.b].as.obj == NULL ||
                    regs[ins.b].as.obj->kind != (uint8_t)ERA_OBJ_CLOSURE) {
                    VM_SYNC_FRAME();
                    vm_set_error(&vm, "Null reference in indirect call.");
                    goto vm_exit;
                }
                const EraFuncSig *sig = &module->signatures[ins.aux];
                EraClosureObj *cl = (EraClosureObj *)regs[ins.b].as.obj;
                bool has_ret = (sig->return_kind != (uint8_t)ERA_RET_VOID);
                uint16_t arg_count = (uint16_t)sig->param_count;
                uint32_t caller_arg_base = cf->reg_base + (uint32_t)ins.c;
                VM_SYNC_FRAME();
                if (!push_frame(&vm, cl->func_index, has_ret, ins.a, &cl->header, caller_arg_base, arg_count)) {
                    goto vm_exit;
                }
                VM_LOAD_FRAME();
                VM_DISPATCH();
            }
            VM_OP(RET) {
                bool has_val = (ins.aux != 0u);
                EraValue ret_val = has_val ? regs[ins.a] : era_val_void();
                bool has_dest = cf->has_ret_dest;
                uint16_t dest_reg = cf->ret_dest_reg;
                vm.reg_top = cf->reg_base;
                vm.frame_count--;
                if (vm.frame_count == 0u) {
                    goto vm_exit;
                }
                VM_LOAD_FRAME();
                if (has_dest && has_val) {
                    regs[dest_reg] = ret_val;
                }
                VM_DISPATCH();
            }
            VM_OP(SYSCALL)
                VM_SYNC_FRAME();
                if (!exec_syscall(&vm, cf, ins) || vm.has_error || vm.exited || vm.frame_count == 0u) {
                    goto vm_exit;
                }
                VM_LOAD_FRAME();
                VM_DISPATCH();
            VM_OP(LOADI32)
                vm_set_i32(&regs[ins.a], (int32_t)((uint32_t)ins.b | ((uint32_t)ins.c << 16)));
                VM_DISPATCH();
            VM_OP(LOADI64)
                vm_set_i64(&regs[ins.a], module->constants[ins.b].as.int64_value);
                VM_DISPATCH();
            VM_OP(LOADF32)
                vm_set_f32(&regs[ins.a], module->constants[ins.b].as.float32_value);
                VM_DISPATCH();
            VM_OP(ADDI)
                vm_set_i32(&regs[ins.a], (int32_t)((uint32_t)regs[ins.b].as.i32 + (uint32_t)regs[ins.c].as.i32));
                VM_DISPATCH();
            VM_OP(SUBI)
                vm_set_i32(&regs[ins.a], (int32_t)((uint32_t)regs[ins.b].as.i32 - (uint32_t)regs[ins.c].as.i32));
                VM_DISPATCH();
            VM_OP(MULI)
                vm_set_i32(&regs[ins.a], (int32_t)((uint32_t)regs[ins.b].as.i32 * (uint32_t)regs[ins.c].as.i32));
                VM_DISPATCH();
            VM_OP(DIVI)
                if (regs[ins.c].as.i32 == 0) {
                    char msg[64];
                    snprintf(msg, sizeof(msg), "Division by zero (%" PRId32 " / 0).", regs[ins.b].as.i32);
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "ArithmeticError", msg);
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                if (regs[ins.b].as.i32 == INT32_MIN && regs[ins.c].as.i32 == -1) {
                    vm_set_i32(&regs[ins.a], INT32_MIN);
                    VM_DISPATCH();
                }
                vm_set_i32(&regs[ins.a], regs[ins.b].as.i32 / regs[ins.c].as.i32);
                VM_DISPATCH();
            VM_OP(MODI)
                if (regs[ins.c].as.i32 == 0) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "ArithmeticError", "Modulo by zero.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                if (regs[ins.b].as.i32 == INT32_MIN && regs[ins.c].as.i32 == -1) {
                    vm_set_i32(&regs[ins.a], 0);
                    VM_DISPATCH();
                }
                vm_set_i32(&regs[ins.a], regs[ins.b].as.i32 % regs[ins.c].as.i32);
                VM_DISPATCH();
            VM_OP(NEGI)
                vm_set_i32(&regs[ins.a], (int32_t)(0u - (uint32_t)regs[ins.b].as.i32));
                VM_DISPATCH();
            VM_OP(ADDL)
                vm_set_i64(&regs[ins.a], (int64_t)((uint64_t)regs[ins.b].as.i64 + (uint64_t)regs[ins.c].as.i64));
                VM_DISPATCH();
            VM_OP(SUBL)
                vm_set_i64(&regs[ins.a], (int64_t)((uint64_t)regs[ins.b].as.i64 - (uint64_t)regs[ins.c].as.i64));
                VM_DISPATCH();
            VM_OP(MULL)
                vm_set_i64(&regs[ins.a], (int64_t)((uint64_t)regs[ins.b].as.i64 * (uint64_t)regs[ins.c].as.i64));
                VM_DISPATCH();
            VM_OP(DIVL)
                if (regs[ins.c].as.i64 == 0) {
                    char msg[64];
                    snprintf(msg, sizeof(msg), "Division by zero (%" PRId64 " / 0).", regs[ins.b].as.i64);
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "ArithmeticError", msg);
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                if (regs[ins.b].as.i64 == INT64_MIN && regs[ins.c].as.i64 == -1) {
                    vm_set_i64(&regs[ins.a], INT64_MIN);
                    VM_DISPATCH();
                }
                vm_set_i64(&regs[ins.a], regs[ins.b].as.i64 / regs[ins.c].as.i64);
                VM_DISPATCH();
            VM_OP(MODL)
                if (regs[ins.c].as.i64 == 0) {
                    VM_SYNC_FRAME();
                    vm_trap(&vm, "ArithmeticError", "Modulo by zero.");
                    if (vm.has_error || vm.exited || vm.frame_count == 0u) goto vm_exit;
                    VM_LOAD_FRAME();
                    VM_DISPATCH();
                }
                if (regs[ins.b].as.i64 == INT64_MIN && regs[ins.c].as.i64 == -1) {
                    vm_set_i64(&regs[ins.a], 0);
                    VM_DISPATCH();
                }
                vm_set_i64(&regs[ins.a], regs[ins.b].as.i64 % regs[ins.c].as.i64);
                VM_DISPATCH();
            VM_OP(NEGL)
                vm_set_i64(&regs[ins.a], (int64_t)(0ULL - (uint64_t)regs[ins.b].as.i64));
                VM_DISPATCH();
            VM_OP(ADDF)
                vm_set_f32(&regs[ins.a], regs[ins.b].as.f32 + regs[ins.c].as.f32);
                VM_DISPATCH();
            VM_OP(SUBF)
                vm_set_f32(&regs[ins.a], regs[ins.b].as.f32 - regs[ins.c].as.f32);
                VM_DISPATCH();
            VM_OP(MULF)
                vm_set_f32(&regs[ins.a], regs[ins.b].as.f32 * regs[ins.c].as.f32);
                VM_DISPATCH();
            VM_OP(DIVF)
                vm_set_f32(&regs[ins.a], regs[ins.b].as.f32 / regs[ins.c].as.f32);
                VM_DISPATCH();
            VM_OP(MODF)
                vm_set_f32(&regs[ins.a], fmodf(regs[ins.b].as.f32, regs[ins.c].as.f32));
                VM_DISPATCH();
            VM_OP(NEGF)
                vm_set_f32(&regs[ins.a], -regs[ins.b].as.f32);
                VM_DISPATCH();
            VM_OP(CMPEQ_I) vm_set_bool(&regs[ins.a], regs[ins.b].as.i32 == regs[ins.c].as.i32); VM_DISPATCH();
            VM_OP(CMPNE_I) vm_set_bool(&regs[ins.a], regs[ins.b].as.i32 != regs[ins.c].as.i32); VM_DISPATCH();
            VM_OP(CMPLT_I) vm_set_bool(&regs[ins.a], regs[ins.b].as.i32 <  regs[ins.c].as.i32); VM_DISPATCH();
            VM_OP(CMPLE_I) vm_set_bool(&regs[ins.a], regs[ins.b].as.i32 <= regs[ins.c].as.i32); VM_DISPATCH();
            VM_OP(CMPGT_I) vm_set_bool(&regs[ins.a], regs[ins.b].as.i32 >  regs[ins.c].as.i32); VM_DISPATCH();
            VM_OP(CMPGE_I) vm_set_bool(&regs[ins.a], regs[ins.b].as.i32 >= regs[ins.c].as.i32); VM_DISPATCH();
            VM_OP(CMPEQ_L) vm_set_bool(&regs[ins.a], regs[ins.b].as.i64 == regs[ins.c].as.i64); VM_DISPATCH();
            VM_OP(CMPNE_L) vm_set_bool(&regs[ins.a], regs[ins.b].as.i64 != regs[ins.c].as.i64); VM_DISPATCH();
            VM_OP(CMPLT_L) vm_set_bool(&regs[ins.a], regs[ins.b].as.i64 <  regs[ins.c].as.i64); VM_DISPATCH();
            VM_OP(CMPLE_L) vm_set_bool(&regs[ins.a], regs[ins.b].as.i64 <= regs[ins.c].as.i64); VM_DISPATCH();
            VM_OP(CMPGT_L) vm_set_bool(&regs[ins.a], regs[ins.b].as.i64 >  regs[ins.c].as.i64); VM_DISPATCH();
            VM_OP(CMPGE_L) vm_set_bool(&regs[ins.a], regs[ins.b].as.i64 >= regs[ins.c].as.i64); VM_DISPATCH();
            VM_OP(CMPEQ_F) vm_set_bool(&regs[ins.a], regs[ins.b].as.f32 == regs[ins.c].as.f32); VM_DISPATCH();
            VM_OP(CMPNE_F) vm_set_bool(&regs[ins.a], regs[ins.b].as.f32 != regs[ins.c].as.f32); VM_DISPATCH();
            VM_OP(CMPLT_F) vm_set_bool(&regs[ins.a], regs[ins.b].as.f32 <  regs[ins.c].as.f32); VM_DISPATCH();
            VM_OP(CMPLE_F) vm_set_bool(&regs[ins.a], regs[ins.b].as.f32 <= regs[ins.c].as.f32); VM_DISPATCH();
            VM_OP(CMPGT_F) vm_set_bool(&regs[ins.a], regs[ins.b].as.f32 >  regs[ins.c].as.f32); VM_DISPATCH();
            VM_OP(CMPGE_F) vm_set_bool(&regs[ins.a], regs[ins.b].as.f32 >= regs[ins.c].as.f32); VM_DISPATCH();
            VM_OP(CONV)
                switch (ins.aux) {
                    case ERA_CONV_I2L: vm_set_i64(&regs[ins.a], (int64_t)regs[ins.b].as.i32); break;
                    case ERA_CONV_I2F: vm_set_f32(&regs[ins.a], (float)regs[ins.b].as.i32); break;
                    case ERA_CONV_I2D: vm_set_num(&regs[ins.a], (double)regs[ins.b].as.i32); break;
                    case ERA_CONV_L2I: vm_set_i32(&regs[ins.a], (int32_t)regs[ins.b].as.i64); break;
                    case ERA_CONV_L2F: vm_set_f32(&regs[ins.a], (float)regs[ins.b].as.i64); break;
                    case ERA_CONV_L2D: vm_set_num(&regs[ins.a], (double)regs[ins.b].as.i64); break;
                    case ERA_CONV_F2I: vm_set_i32(&regs[ins.a], (int32_t)regs[ins.b].as.f32); break;
                    case ERA_CONV_F2L: vm_set_i64(&regs[ins.a], (int64_t)regs[ins.b].as.f32); break;
                    case ERA_CONV_F2D: vm_set_num(&regs[ins.a], (double)regs[ins.b].as.f32); break;
                    case ERA_CONV_D2I: vm_set_i32(&regs[ins.a], (int32_t)regs[ins.b].as.number); break;
                    case ERA_CONV_D2L: vm_set_i64(&regs[ins.a], (int64_t)regs[ins.b].as.number); break;
                    case ERA_CONV_D2F: vm_set_f32(&regs[ins.a], (float)regs[ins.b].as.number); break;
                    case ERA_CONV_I2B: vm_set_i32(&regs[ins.a], (int32_t)(int8_t)regs[ins.b].as.i32); break;
                    case ERA_CONV_I2S: vm_set_i32(&regs[ins.a], (int32_t)(int16_t)regs[ins.b].as.i32); break;
                    case ERA_CONV_I2C: vm_set_i32(&regs[ins.a], (int32_t)(uint16_t)regs[ins.b].as.i32); break;
                    default:
                        VM_SYNC_FRAME();
                        vm_set_error(&vm, "Unknown CONV kind.");
                        goto vm_exit;
                }
                VM_DISPATCH();
            VM_OP(THROW) {
                EraValue thrown = regs[ins.a];
                VM_SYNC_FRAME();
                if (thrown.kind == (uint8_t)ERA_VAL_OBJECT_REF &&
                    thrown.as.obj != NULL &&
                    thrown.as.obj->kind == (uint8_t)ERA_OBJ_INSTANCE) {
                    EraInstanceObj *inst = (EraInstanceObj *)thrown.as.obj;
                    if (inst->field_count > 2u &&
                        (inst->fields[2].kind != (uint8_t)ERA_VAL_OBJECT_REF ||
                         inst->fields[2].as.obj == NULL ||
                         (inst->fields[2].as.obj->kind == (uint8_t)ERA_OBJ_STRING &&
                          ((const EraStringObj *)inst->fields[2].as.obj)->byte_len == 0u))) {
                        char trace_buf[1024];
                        format_stack_trace(&vm, trace_buf, sizeof(trace_buf));
                        EraStringObj *st = era_gc_alloc_cstr(&vm.heap, trace_buf, vm_scan_roots, &vm);
                        if (st != NULL) vm_set_obj(&inst->fields[2], &st->header);
                    }
                }
                if (!unwind_exception(&vm, thrown) || vm.has_error || vm.frame_count == 0u) {
                    goto vm_exit;
                }
                VM_LOAD_FRAME();
                VM_DISPATCH();
            }
            VM_OP(HALT)
                VM_SYNC_FRAME();
                goto vm_exit;
#if !ERA_VM_THREADED
            default:
                VM_SYNC_FRAME();
                vm_set_error(&vm, "Unknown opcode in C VM.");
                goto vm_exit;
        }
    }
#endif

#undef VM_OP
#undef VM_DISPATCH
#undef VM_SYNC_FRAME
#undef VM_LOAD_FRAME
#undef ERA_VM_THREADED

vm_exit:
    vm.steps = steps;

    if (!vm.has_error && vm.opts.verify_heap) {
        char verify_err[128];
        if (!era_gc_verify(&vm.heap, verify_err, sizeof(verify_err))) {
            vm_set_error(&vm, verify_err);
        }
    }

    if (vm.opts.gc_stats) {
        EraGcStats st = era_gc_get_stats(&vm.heap);
        FILE *err_out = (vm.opts.stderr_file != NULL) ? vm.opts.stderr_file : stderr;
        fprintf(
            err_out,
            "[era-c gc] mode=mark-sweep allocated=%" PRIu64 " freed=%" PRIu64 " collections=%" PRIu64 " live=%" PRIu64 " live_bytes=%zu steps=%" PRIu64 "\n",
            st.total_allocated,
            st.total_freed,
            st.collections,
            st.live_objects,
            st.live_bytes,
            vm.steps);
    }

    free(vm.reg_stack);
    free(vm.frames);
    era_gc_free(&vm.heap);

    out_result->steps_executed = vm.steps;
    out_result->exited_explicitly = vm.exited;
    out_result->exit_code = vm.exited ? vm.exit_code : (vm.has_error ? 1 : 0);
    out_result->ok = !vm.has_error;
    if (vm.has_error) {
        snprintf(out_result->error_message, sizeof(out_result->error_message), "%s", vm.error_msg);
    }
    return out_result->ok;
}
