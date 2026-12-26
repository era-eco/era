#include "era/erab.h"
#include "era/gc.h"
#include "era/vm.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int g_failures = 0;

static void check(bool cond, const char *label) {
    if (!cond) {
        fprintf(stderr, "FAIL: %s\n", label);
        g_failures++;
    }
}

static void noop_scanner(EraGcVisitFn visit, void *visit_ctx, void *scanner_ctx) {
    (void)visit;
    (void)visit_ctx;
    (void)scanner_ctx;
}

typedef struct SingleRoot {
    EraObj *obj;
} SingleRoot;

static void single_root_scanner(EraGcVisitFn visit, void *visit_ctx, void *scanner_ctx) {
    SingleRoot *sr = (SingleRoot *)scanner_ctx;
    if (sr->obj != NULL) {
        visit(sr->obj, visit_ctx);
    }
}

static void test_gc_collect_and_verify(void) {
    EraGcHeap heap;
    era_gc_init(&heap, 1024u * 1024u, true, true);

    EraStringObj *kept = era_gc_alloc_cstr(&heap, "keep-me", noop_scanner, NULL);
    check(kept != NULL, "alloc kept string");
    SingleRoot root = { &kept->header };

    for (int i = 0; i < 16; i++) {
        EraStringObj *garbage = era_gc_alloc_cstr(&heap, "trash", single_root_scanner, &root);
        check(garbage != NULL, "alloc garbage string");
    }
    era_gc_collect(&heap, single_root_scanner, &root);

    char err[128];
    check(era_gc_verify(&heap, err, sizeof(err)), "gc verify after collect");
    EraGcStats st = era_gc_get_stats(&heap);
    check(st.live_objects == 1u, "only rooted string remains live");
    check(st.total_freed >= 16u, "garbage strings were collected");

    era_gc_free(&heap);
}

static void test_vm_arithmetic_and_istype(void) {
    EraErabModule mod;
    era_erab_module_init(&mod);
    mod.major_version = ERA_ERAB_MAJOR_VERSION;
    mod.minor_version = ERA_ERAB_V17_MINOR_VERSION;
    mod.entry_func_index = 0;

    static const char *syms[2] = { "main", "Box" };
    mod.symbol_count = 2u;
    mod.symbols = (EraSymbol *)calloc(2u, sizeof(EraSymbol));
    for (int i = 0; i < 2; i++) {
        mod.symbols[i].byte_len = (uint32_t)strlen(syms[i]);
        mod.symbols[i].data = (char *)malloc(mod.symbols[i].byte_len + 1u);
        memcpy(mod.symbols[i].data, syms[i], mod.symbols[i].byte_len + 1u);
    }

    mod.type_count = 1u;
    mod.types = (EraTypeDesc *)calloc(1u, sizeof(EraTypeDesc));
    mod.types[0].name_sym_idx = 1u;

    mod.function_count = 1u;
    mod.functions = (EraFunctionEntry *)calloc(1u, sizeof(EraFunctionEntry));
    mod.functions[0].name_sym_idx = 0u;
    mod.functions[0].arity = 0u;
    mod.functions[0].return_kind = (uint8_t)ERA_RET_VOID;
    mod.functions[0].register_count = 4u;
    mod.functions[0].code_offset = 0u;
    mod.functions[0].code_length = 6u;

    mod.instruction_count = 6u;
    mod.instructions = (EraInstruction *)calloc(6u, sizeof(EraInstruction));
    mod.instructions[0] = (EraInstruction){ (uint8_t)ERA_OP_NEWOBJ,    0u, 0u, 0u, 0u };
    mod.instructions[1] = (EraInstruction){ (uint8_t)ERA_OP_ISTYPE,    0u, 1u, 0u, 0u };
    mod.instructions[2] = (EraInstruction){ (uint8_t)ERA_OP_CASTTYPE,  0u, 2u, 0u, 0u };
    mod.instructions[3] = (EraInstruction){ (uint8_t)ERA_OP_LOADI32,   0u, 3u, 0u, 42u };
    mod.instructions[4] = (EraInstruction){ (uint8_t)ERA_OP_PRINT_I32, 0u, 3u, 0u, 0u };
    mod.instructions[5] = (EraInstruction){ (uint8_t)ERA_OP_HALT,      0u, 0u, 0u, 0u };

    EraLoaderLimits limits = era_loader_limits_default();
    EraValidationResult val;
    era_validation_result_init(&val);
    check(era_erab_validate(&mod, &limits, &val), "v1.7 module validates");
    era_validation_result_free(&val);

    EraVmOptions opts = era_vm_options_default();
    opts.gc_stress = true;
    opts.verify_heap = true;
    EraVmResult res;
    check(era_vm_execute(&mod, &opts, &res), "v1.7 module executes cleanly");
    check(res.exit_code == 0, "exit code 0");

    era_erab_module_free(&mod);
}

int main(void) {
    test_gc_collect_and_verify();
    test_vm_arithmetic_and_istype();
    if (g_failures > 0) {
        fprintf(stderr, "test_vm_gc: %d failure(s)\n", g_failures);
        return 1;
    }
    printf("test_vm_gc: all tests passed\n");
    return 0;
}
