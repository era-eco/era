#include "era/vm.h"

#include <ctype.h>
#include <inttypes.h>
#include <limits.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

typedef struct CallFrame {
    uint32_t  func_index;
    uint32_t  code_offset;
    uint32_t  code_length;
    uint32_t  ip_rel;
    uint16_t  reg_count;
    uint16_t  ret_dest_reg;
    bool      has_ret_dest;
    bool      is_closure_call;
    EraObj   *closure_obj;
    EraValue *regs;
} CallFrame;

typedef struct VmState {
    const EraErabModule *module;
    EraGcHeap            heap;
    EraVmOptions         opts;
    CallFrame           *frames;
    uint32_t             frame_count;
    uint32_t             frame_cap;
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
    return o;
}

static void vm_scan_roots(EraGcVisitFn visit, void *visit_ctx, void *scanner_ctx) {
    VmState *vm = (VmState *)scanner_ctx;
    for (uint32_t f = 0u; f < vm->frame_count; f++) {
        CallFrame *cf = &vm->frames[f];
        if (cf->closure_obj != NULL) {
            visit(cf->closure_obj, visit_ctx);
        }
        for (uint16_t r = 0u; r < cf->reg_count; r++) {
            if (cf->regs[r].kind == (uint8_t)ERA_VAL_OBJECT_REF && cf->regs[r].as.obj != NULL) {
                visit(cf->regs[r].as.obj, visit_ctx);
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

static void print_object(FILE *out, const EraObj *obj) {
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
        fprintf(out, "<instance type=%" PRIu32 ">\n", inst->type_id);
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
    const EraValue *args,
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
    EraValue *regs = NULL;
    if (fn->register_count > 0u) {
        regs = (EraValue *)calloc(fn->register_count, sizeof(EraValue));
        if (regs == NULL) {
            vm_set_error(vm, "Out of memory allocating registers.");
            return false;
        }
    }
    if (closure_obj != NULL) {
        if (fn->register_count > 0u) {
            regs[0] = era_val_obj(closure_obj);
        }
        for (uint16_t i = 0u; i < arg_count; i++) {
            uint16_t dst = (uint16_t)(i + 1u);
            if (dst < fn->register_count) regs[dst] = args[i];
        }
    } else {
        for (uint16_t i = 0u; i < arg_count; i++) {
            if (i < fn->register_count) regs[i] = args[i];
        }
    }

    CallFrame *cf = &vm->frames[vm->frame_count++];
    cf->func_index = func_index;
    cf->code_offset = fn->code_offset;
    cf->code_length = fn->code_length;
    cf->ip_rel = 0u;
    cf->reg_count = fn->register_count;
    cf->ret_dest_reg = ret_dest_reg;
    cf->has_ret_dest = has_ret_dest;
    cf->is_closure_call = (closure_obj != NULL);
    cf->closure_obj = closure_obj;
    cf->regs = regs;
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
                    cf->regs[eh->catch_reg] = thrown;
                }
                cf->ip_rel = eh->handler_offset;
                return true;
            }
        }
        free(cf->regs);
        cf->regs = NULL;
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

static bool exec_syscall(VmState *vm, CallFrame *cf, EraInstruction ins) {
    EraValue *regs = cf->regs;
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
                regs[ins.a] = era_val_null();
            } else {
                EraStringObj *s = era_gc_alloc_cstr(&vm->heap, vm->opts.argv[idx], vm_scan_roots, vm);
                if (s == NULL) { vm_set_error(vm, "Out of memory."); return false; }
                regs[ins.a] = era_val_obj(&s->header);
            }
            return true;
        }
        case 6: { /* _io_print */
            const EraStringObj *s = (const EraStringObj *)regs[c].as.obj;
            if (s != NULL && s->byte_len > 0u) {
                fwrite(s->data, 1u, s->byte_len, out);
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
        case 84: /* _nebula_available (native ABI arrives in P5) */
            regs[ins.a] = era_val_bool(false);
            return true;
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
    if (module == NULL || module->entry_func_index < 0 || (uint32_t)module->entry_func_index >= module->function_count) {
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

    if (!push_frame(&vm, (uint32_t)module->entry_func_index, false, 0u, NULL, NULL, 0u)) {
        out_result->ok = false;
        snprintf(out_result->error_message, sizeof(out_result->error_message), "%s", vm.error_msg);
        era_gc_free(&vm.heap);
        free(vm.frames);
        return false;
    }

    bool finished = false;
    while (!finished && !vm.has_error && !vm.exited && vm.frame_count > 0u) {
        if (vm.steps >= vm.opts.max_steps) {
            vm_set_error(&vm, "Execution step limit exceeded.");
            break;
        }
        vm.steps++;

        CallFrame *cf = &vm.frames[vm.frame_count - 1u];
        if (cf->ip_rel >= cf->code_length) {
            vm_set_error(&vm, "Instruction pointer fell off end of function.");
            break;
        }

        EraInstruction ins = module->instructions[cf->code_offset + cf->ip_rel++];
        EraValue *regs = cf->regs;

        switch (ins.op) {
            case ERA_OP_NOP:
                break;
            case ERA_OP_LOADK:
                regs[ins.a] = era_val_number(module->constants[ins.b].as.number_value);
                break;
            case ERA_OP_MOVE:
                regs[ins.a] = regs[ins.b];
                break;
            case ERA_OP_ADD:
                regs[ins.a] = era_val_number(regs[ins.b].as.number + regs[ins.c].as.number);
                break;
            case ERA_OP_SUB:
                regs[ins.a] = era_val_number(regs[ins.b].as.number - regs[ins.c].as.number);
                break;
            case ERA_OP_MUL:
                regs[ins.a] = era_val_number(regs[ins.b].as.number * regs[ins.c].as.number);
                break;
            case ERA_OP_DIV:
                if (regs[ins.c].as.number == 0.0) { vm_set_error(&vm, "Division by zero."); break; }
                regs[ins.a] = era_val_number(regs[ins.b].as.number / regs[ins.c].as.number);
                break;
            case ERA_OP_MOD:
                if (regs[ins.c].as.number == 0.0) { vm_set_error(&vm, "Modulo by zero."); break; }
                regs[ins.a] = era_val_number(fmod(regs[ins.b].as.number, regs[ins.c].as.number));
                break;
            case ERA_OP_NEG:
                regs[ins.a] = era_val_number(-regs[ins.b].as.number);
                break;
            case ERA_OP_LOADB:
                regs[ins.a] = era_val_bool(ins.aux != 0u);
                break;
            case ERA_OP_NOT:
                regs[ins.a] = era_val_bool(!regs[ins.b].as.b);
                break;
            case ERA_OP_CMPEQ:
                regs[ins.a] = era_val_bool(values_equal(regs[ins.b], regs[ins.c]));
                break;
            case ERA_OP_CMPNE:
                regs[ins.a] = era_val_bool(!values_equal(regs[ins.b], regs[ins.c]));
                break;
            case ERA_OP_CMPLT:
                regs[ins.a] = era_val_bool(regs[ins.b].as.number < regs[ins.c].as.number);
                break;
            case ERA_OP_CMPLE:
                regs[ins.a] = era_val_bool(regs[ins.b].as.number <= regs[ins.c].as.number);
                break;
            case ERA_OP_CMPGT:
                regs[ins.a] = era_val_bool(regs[ins.b].as.number > regs[ins.c].as.number);
                break;
            case ERA_OP_CMPGE:
                regs[ins.a] = era_val_bool(regs[ins.b].as.number >= regs[ins.c].as.number);
                break;
            case ERA_OP_JMP:
                cf->ip_rel = ins.b;
                break;
            case ERA_OP_JMP_IF_FALSE:
                if (!regs[ins.a].as.b) cf->ip_rel = ins.b;
                break;
            case ERA_OP_PRINT:
                print_double(out, regs[ins.a].as.number);
                break;
            case ERA_OP_PRINT_BOOL:
                fputs(regs[ins.a].as.b ? "true\n" : "false\n", out);
                break;
            case ERA_OP_PRINT_STR:
            case ERA_OP_PRINT_OBJ:
                print_object(out, regs[ins.a].as.obj);
                break;
            case ERA_OP_PRINT_I32:
                fprintf(out, "%" PRId32 "\n", regs[ins.a].as.i32);
                break;
            case ERA_OP_PRINT_I64:
                fprintf(out, "%" PRId64 "\n", regs[ins.a].as.i64);
                break;
            case ERA_OP_PRINT_F32:
                print_float(out, regs[ins.a].as.f32);
                break;
            case ERA_OP_PRINT_CHAR:
                print_utf8_char(out, regs[ins.a].as.i32);
                break;
            case ERA_OP_LOADNULL:
                regs[ins.a] = era_val_null();
                break;
            case ERA_OP_LOADS: {
                uint32_t sym_idx = module->constants[ins.b].as.string_sym_idx;
                const EraSymbol *sym = &module->symbols[sym_idx];
                EraStringObj *s = era_gc_alloc_string(&vm.heap, sym->data, sym->byte_len, vm_scan_roots, &vm);
                if (s == NULL) { vm_set_error(&vm, "Out of memory."); break; }
                regs[ins.a] = era_val_obj(&s->header);
                break;
            }
            case ERA_OP_STRCONCAT: {
                const EraStringObj *a = (const EraStringObj *)regs[ins.b].as.obj;
                const EraStringObj *b = (const EraStringObj *)regs[ins.c].as.obj;
                uint32_t la = (a != NULL) ? a->byte_len : 0u;
                uint32_t lb = (b != NULL) ? b->byte_len : 0u;
                char *tmp = (char *)malloc((size_t)la + (size_t)lb + 1u);
                if (tmp == NULL) { vm_set_error(&vm, "Out of memory."); break; }
                if (la > 0u) memcpy(tmp, a->data, la);
                if (lb > 0u) memcpy(tmp + la, b->data, lb);
                tmp[la + lb] = '\0';
                EraStringObj *s = era_gc_alloc_string(&vm.heap, tmp, la + lb, vm_scan_roots, &vm);
                free(tmp);
                if (s == NULL) { vm_set_error(&vm, "Out of memory."); break; }
                regs[ins.a] = era_val_obj(&s->header);
                break;
            }
            case ERA_OP_STRLEN: {
                const EraStringObj *s = (const EraStringObj *)regs[ins.b].as.obj;
                if (s == NULL) { vm_set_error(&vm, "Null reference in STRLEN."); break; }
                regs[ins.a] = era_val_number((double)s->byte_len);
                break;
            }
            case ERA_OP_STRBYTE: {
                const EraStringObj *s = (const EraStringObj *)regs[ins.b].as.obj;
                int64_t idx = (int64_t)regs[ins.c].as.number;
                if (s == NULL) { vm_set_error(&vm, "Null reference in STRBYTE."); break; }
                if (idx < 0 || (uint64_t)idx >= s->byte_len) { vm_set_error(&vm, "String index out of range."); break; }
                regs[ins.a] = era_val_number((double)(uint8_t)s->data[idx]);
                break;
            }
            case ERA_OP_STRSLICE: {
                const EraStringObj *s = (const EraStringObj *)regs[ins.b].as.obj;
                int64_t start = (int64_t)regs[ins.c].as.number;
                int64_t len = (int64_t)regs[ins.c + 1u].as.number;
                if (s == NULL) { vm_set_error(&vm, "Null reference in STRSLICE."); break; }
                if (start < 0 || len < 0 || (uint64_t)start > s->byte_len || (uint64_t)len > (s->byte_len - (uint64_t)start)) {
                    vm_set_error(&vm, "String slice range out of bounds.");
                    break;
                }
                EraStringObj *sub = era_gc_alloc_string(&vm.heap, s->data + start, (uint32_t)len, vm_scan_roots, &vm);
                if (sub == NULL) { vm_set_error(&vm, "Out of memory."); break; }
                regs[ins.a] = era_val_obj(&sub->header);
                break;
            }
            case ERA_OP_NEWLIST: {
                EraListObj *list = era_gc_alloc_list(&vm.heap, ins.aux, vm_scan_roots, &vm);
                if (list == NULL) { vm_set_error(&vm, "Out of memory."); break; }
                regs[ins.a] = era_val_obj(&list->header);
                break;
            }
            case ERA_OP_LISTADD: {
                EraListObj *list = (EraListObj *)regs[ins.a].as.obj;
                if (list == NULL) { vm_set_error(&vm, "Null reference in LISTADD."); break; }
                if (!era_list_push(&vm.heap, list, regs[ins.b])) {
                    vm_set_error(&vm, "Out of memory growing list.");
                }
                break;
            }
            case ERA_OP_LISTGET: {
                const EraListObj *list = (const EraListObj *)regs[ins.b].as.obj;
                int64_t idx = (int64_t)regs[ins.c].as.number;
                if (list == NULL) { vm_set_error(&vm, "Null reference in LISTGET."); break; }
                if (idx < 0 || (uint64_t)idx >= list->len) { vm_set_error(&vm, "List index out of range."); break; }
                regs[ins.a] = list->items[idx];
                break;
            }
            case ERA_OP_LISTSET: {
                EraListObj *list = (EraListObj *)regs[ins.a].as.obj;
                int64_t idx = (int64_t)regs[ins.b].as.number;
                if (list == NULL) { vm_set_error(&vm, "Null reference in LISTSET."); break; }
                if (idx < 0 || (uint64_t)idx >= list->len) { vm_set_error(&vm, "List index out of range."); break; }
                list->items[idx] = regs[ins.c];
                break;
            }
            case ERA_OP_LISTLEN: {
                const EraListObj *list = (const EraListObj *)regs[ins.b].as.obj;
                if (list == NULL) { vm_set_error(&vm, "Null reference in LISTLEN."); break; }
                regs[ins.a] = era_val_number((double)list->len);
                break;
            }
            case ERA_OP_NEWOBJ: {
                const EraTypeDesc *td = &module->types[ins.b];
                EraInstanceObj *inst = era_gc_alloc_instance(&vm.heap, ins.b, td->field_count, vm_scan_roots, &vm);
                if (inst == NULL) { vm_set_error(&vm, "Out of memory."); break; }
                for (uint32_t f = 0u; f < td->field_count; f++) {
                    inst->fields[f] = default_value_for_kind(td->fields[f].kind);
                }
                regs[ins.a] = era_val_obj(&inst->header);
                break;
            }
            case ERA_OP_GETFIELD: {
                const EraInstanceObj *inst = (const EraInstanceObj *)regs[ins.b].as.obj;
                if (inst == NULL) { vm_set_error(&vm, "Null reference: cannot read field."); break; }
                regs[ins.a] = inst->fields[ins.c];
                break;
            }
            case ERA_OP_SETFIELD: {
                EraInstanceObj *inst = (EraInstanceObj *)regs[ins.a].as.obj;
                if (inst == NULL) { vm_set_error(&vm, "Null reference: cannot set field."); break; }
                inst->fields[ins.b] = regs[ins.c];
                break;
            }
            case ERA_OP_ISTYPE: {
                bool matches = false;
                if (regs[ins.b].kind == (uint8_t)ERA_VAL_OBJECT_REF &&
                    regs[ins.b].as.obj != NULL &&
                    regs[ins.b].as.obj->kind == (uint8_t)ERA_OBJ_INSTANCE) {
                    const EraInstanceObj *inst = (const EraInstanceObj *)regs[ins.b].as.obj;
                    matches = (inst->type_id == (uint32_t)ins.c);
                }
                regs[ins.a] = era_val_bool(matches);
                break;
            }
            case ERA_OP_CASTTYPE: {
                if (regs[ins.b].as.obj == NULL) {
                    regs[ins.a] = era_val_null();
                    break;
                }
                if (regs[ins.b].as.obj->kind != (uint8_t)ERA_OBJ_INSTANCE ||
                    ((const EraInstanceObj *)regs[ins.b].as.obj)->type_id != (uint32_t)ins.c) {
                    vm_set_error(&vm, "Invalid type cast.");
                    break;
                }
                regs[ins.a] = regs[ins.b];
                break;
            }
            case ERA_OP_MKCLOSURE: {
                EraClosureObj *cl = era_gc_alloc_closure(&vm.heap, ins.b, ins.aux, vm_scan_roots, &vm);
                if (cl == NULL) { vm_set_error(&vm, "Out of memory."); break; }
                for (uint32_t k = 0u; k < ins.aux; k++) {
                    cl->captures[k] = regs[ins.c + k];
                }
                regs[ins.a] = era_val_obj(&cl->header);
                break;
            }
            case ERA_OP_GETCAPTURE: {
                if (!cf->is_closure_call || cf->closure_obj == NULL) {
                    vm_set_error(&vm, "GETCAPTURE outside closure.");
                    break;
                }
                const EraClosureObj *cl = (const EraClosureObj *)cf->closure_obj;
                regs[ins.a] = cl->captures[ins.b];
                break;
            }
            case ERA_OP_CALL: {
                const EraFunctionEntry *callee = &module->functions[ins.b];
                bool has_ret = (callee->return_kind != (uint8_t)ERA_RET_VOID);
                EraValue *args = (ins.aux > 0u) ? &regs[ins.c] : NULL;
                push_frame(&vm, ins.b, has_ret, ins.a, NULL, args, ins.aux);
                break;
            }
            case ERA_OP_CALL_INDIRECT: {
                EraClosureObj *cl = (EraClosureObj *)regs[ins.b].as.obj;
                if (cl == NULL) { vm_set_error(&vm, "Null reference in indirect call."); break; }
                const EraFunctionEntry *callee = &module->functions[cl->func_index];
                bool has_ret = (callee->return_kind != (uint8_t)ERA_RET_VOID);
                EraValue *args = (ins.aux > 0u) ? &regs[ins.c] : NULL;
                push_frame(&vm, cl->func_index, has_ret, ins.a, &cl->header, args, ins.aux);
                break;
            }
            case ERA_OP_RET: {
                bool has_val = (ins.aux != 0u);
                EraValue ret_val = has_val ? regs[ins.a] : era_val_void();
                bool has_dest = cf->has_ret_dest;
                uint16_t dest_reg = cf->ret_dest_reg;
                free(cf->regs);
                cf->regs = NULL;
                vm.frame_count--;
                if (vm.frame_count == 0u) {
                    finished = true;
                } else if (has_dest && has_val) {
                    vm.frames[vm.frame_count - 1u].regs[dest_reg] = ret_val;
                }
                break;
            }
            case ERA_OP_SYSCALL:
                exec_syscall(&vm, cf, ins);
                break;
            case ERA_OP_LOADI32:
                regs[ins.a] = era_val_i32((int32_t)(((uint32_t)ins.b << 16) | (uint32_t)ins.c));
                break;
            case ERA_OP_LOADI64:
                regs[ins.a] = era_val_i64(module->constants[ins.b].as.int64_value);
                break;
            case ERA_OP_LOADF32:
                regs[ins.a] = era_val_f32(module->constants[ins.b].as.float32_value);
                break;
            case ERA_OP_ADDI:
                regs[ins.a] = era_val_i32((int32_t)((uint32_t)regs[ins.b].as.i32 + (uint32_t)regs[ins.c].as.i32));
                break;
            case ERA_OP_SUBI:
                regs[ins.a] = era_val_i32((int32_t)((uint32_t)regs[ins.b].as.i32 - (uint32_t)regs[ins.c].as.i32));
                break;
            case ERA_OP_MULI:
                regs[ins.a] = era_val_i32((int32_t)((uint32_t)regs[ins.b].as.i32 * (uint32_t)regs[ins.c].as.i32));
                break;
            case ERA_OP_DIVI:
                if (regs[ins.c].as.i32 == 0) { vm_set_error(&vm, "Division by zero."); break; }
                if (regs[ins.b].as.i32 == INT32_MIN && regs[ins.c].as.i32 == -1) { vm_set_error(&vm, "Integer division overflow."); break; }
                regs[ins.a] = era_val_i32(regs[ins.b].as.i32 / regs[ins.c].as.i32);
                break;
            case ERA_OP_MODI:
                if (regs[ins.c].as.i32 == 0) { vm_set_error(&vm, "Modulo by zero."); break; }
                if (regs[ins.b].as.i32 == INT32_MIN && regs[ins.c].as.i32 == -1) { regs[ins.a] = era_val_i32(0); break; }
                regs[ins.a] = era_val_i32(regs[ins.b].as.i32 % regs[ins.c].as.i32);
                break;
            case ERA_OP_NEGI:
                regs[ins.a] = era_val_i32((int32_t)(0u - (uint32_t)regs[ins.b].as.i32));
                break;
            case ERA_OP_ADDL:
                regs[ins.a] = era_val_i64((int64_t)((uint64_t)regs[ins.b].as.i64 + (uint64_t)regs[ins.c].as.i64));
                break;
            case ERA_OP_SUBL:
                regs[ins.a] = era_val_i64((int64_t)((uint64_t)regs[ins.b].as.i64 - (uint64_t)regs[ins.c].as.i64));
                break;
            case ERA_OP_MULL:
                regs[ins.a] = era_val_i64((int64_t)((uint64_t)regs[ins.b].as.i64 * (uint64_t)regs[ins.c].as.i64));
                break;
            case ERA_OP_DIVL:
                if (regs[ins.c].as.i64 == 0) { vm_set_error(&vm, "Division by zero."); break; }
                if (regs[ins.b].as.i64 == INT64_MIN && regs[ins.c].as.i64 == -1) { vm_set_error(&vm, "Integer division overflow."); break; }
                regs[ins.a] = era_val_i64(regs[ins.b].as.i64 / regs[ins.c].as.i64);
                break;
            case ERA_OP_MODL:
                if (regs[ins.c].as.i64 == 0) { vm_set_error(&vm, "Modulo by zero."); break; }
                if (regs[ins.b].as.i64 == INT64_MIN && regs[ins.c].as.i64 == -1) { regs[ins.a] = era_val_i64(0); break; }
                regs[ins.a] = era_val_i64(regs[ins.b].as.i64 % regs[ins.c].as.i64);
                break;
            case ERA_OP_NEGL:
                regs[ins.a] = era_val_i64((int64_t)(0ULL - (uint64_t)regs[ins.b].as.i64));
                break;
            case ERA_OP_ADDF: regs[ins.a] = era_val_f32(regs[ins.b].as.f32 + regs[ins.c].as.f32); break;
            case ERA_OP_SUBF: regs[ins.a] = era_val_f32(regs[ins.b].as.f32 - regs[ins.c].as.f32); break;
            case ERA_OP_MULF: regs[ins.a] = era_val_f32(regs[ins.b].as.f32 * regs[ins.c].as.f32); break;
            case ERA_OP_DIVF: regs[ins.a] = era_val_f32(regs[ins.b].as.f32 / regs[ins.c].as.f32); break;
            case ERA_OP_MODF: regs[ins.a] = era_val_f32(fmodf(regs[ins.b].as.f32, regs[ins.c].as.f32)); break;
            case ERA_OP_NEGF: regs[ins.a] = era_val_f32(-regs[ins.b].as.f32); break;
            case ERA_OP_CMPEQ_I: regs[ins.a] = era_val_bool(regs[ins.b].as.i32 == regs[ins.c].as.i32); break;
            case ERA_OP_CMPNE_I: regs[ins.a] = era_val_bool(regs[ins.b].as.i32 != regs[ins.c].as.i32); break;
            case ERA_OP_CMPLT_I: regs[ins.a] = era_val_bool(regs[ins.b].as.i32 <  regs[ins.c].as.i32); break;
            case ERA_OP_CMPLE_I: regs[ins.a] = era_val_bool(regs[ins.b].as.i32 <= regs[ins.c].as.i32); break;
            case ERA_OP_CMPGT_I: regs[ins.a] = era_val_bool(regs[ins.b].as.i32 >  regs[ins.c].as.i32); break;
            case ERA_OP_CMPGE_I: regs[ins.a] = era_val_bool(regs[ins.b].as.i32 >= regs[ins.c].as.i32); break;
            case ERA_OP_CMPEQ_L: regs[ins.a] = era_val_bool(regs[ins.b].as.i64 == regs[ins.c].as.i64); break;
            case ERA_OP_CMPNE_L: regs[ins.a] = era_val_bool(regs[ins.b].as.i64 != regs[ins.c].as.i64); break;
            case ERA_OP_CMPLT_L: regs[ins.a] = era_val_bool(regs[ins.b].as.i64 <  regs[ins.c].as.i64); break;
            case ERA_OP_CMPLE_L: regs[ins.a] = era_val_bool(regs[ins.b].as.i64 <= regs[ins.c].as.i64); break;
            case ERA_OP_CMPGT_L: regs[ins.a] = era_val_bool(regs[ins.b].as.i64 >  regs[ins.c].as.i64); break;
            case ERA_OP_CMPGE_L: regs[ins.a] = era_val_bool(regs[ins.b].as.i64 >= regs[ins.c].as.i64); break;
            case ERA_OP_CMPEQ_F: regs[ins.a] = era_val_bool(regs[ins.b].as.f32 == regs[ins.c].as.f32); break;
            case ERA_OP_CMPNE_F: regs[ins.a] = era_val_bool(regs[ins.b].as.f32 != regs[ins.c].as.f32); break;
            case ERA_OP_CMPLT_F: regs[ins.a] = era_val_bool(regs[ins.b].as.f32 <  regs[ins.c].as.f32); break;
            case ERA_OP_CMPLE_F: regs[ins.a] = era_val_bool(regs[ins.b].as.f32 <= regs[ins.c].as.f32); break;
            case ERA_OP_CMPGT_F: regs[ins.a] = era_val_bool(regs[ins.b].as.f32 >  regs[ins.c].as.f32); break;
            case ERA_OP_CMPGE_F: regs[ins.a] = era_val_bool(regs[ins.b].as.f32 >= regs[ins.c].as.f32); break;
            case ERA_OP_CONV:
                switch (ins.aux) {
                    case ERA_CONV_I2L: regs[ins.a] = era_val_i64((int64_t)regs[ins.b].as.i32); break;
                    case ERA_CONV_I2F: regs[ins.a] = era_val_f32((float)regs[ins.b].as.i32); break;
                    case ERA_CONV_I2D: regs[ins.a] = era_val_number((double)regs[ins.b].as.i32); break;
                    case ERA_CONV_L2I: regs[ins.a] = era_val_i32((int32_t)regs[ins.b].as.i64); break;
                    case ERA_CONV_L2F: regs[ins.a] = era_val_f32((float)regs[ins.b].as.i64); break;
                    case ERA_CONV_L2D: regs[ins.a] = era_val_number((double)regs[ins.b].as.i64); break;
                    case ERA_CONV_F2I: regs[ins.a] = era_val_i32((int32_t)regs[ins.b].as.f32); break;
                    case ERA_CONV_F2L: regs[ins.a] = era_val_i64((int64_t)regs[ins.b].as.f32); break;
                    case ERA_CONV_F2D: regs[ins.a] = era_val_number((double)regs[ins.b].as.f32); break;
                    case ERA_CONV_D2I: regs[ins.a] = era_val_i32((int32_t)regs[ins.b].as.number); break;
                    case ERA_CONV_D2L: regs[ins.a] = era_val_i64((int64_t)regs[ins.b].as.number); break;
                    case ERA_CONV_D2F: regs[ins.a] = era_val_f32((float)regs[ins.b].as.number); break;
                    case ERA_CONV_I2B: regs[ins.a] = era_val_i32((int32_t)(uint8_t)regs[ins.b].as.i32); break;
                    case ERA_CONV_I2S: regs[ins.a] = era_val_i32((int32_t)(int16_t)regs[ins.b].as.i32); break;
                    case ERA_CONV_I2C: regs[ins.a] = era_val_i32((int32_t)(uint16_t)regs[ins.b].as.i32); break;
                    default: vm_set_error(&vm, "Unknown CONV kind."); break;
                }
                break;
            case ERA_OP_THROW:
                unwind_exception(&vm, regs[ins.a]);
                break;
            case ERA_OP_HALT:
                finished = true;
                break;
            default:
                vm_set_error(&vm, "Unknown opcode in C VM.");
                break;
        }
    }

    if (!vm.has_error && vm.opts.verify_heap) {
        char verify_err[128];
        if (!era_gc_verify(&vm.heap, verify_err, sizeof(verify_err))) {
            vm_set_error(&vm, verify_err);
        }
    }

    for (uint32_t f = 0u; f < vm.frame_count; f++) {
        free(vm.frames[f].regs);
    }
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
