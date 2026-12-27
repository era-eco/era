#include "era/erab.h"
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

typedef struct ModBuilder {
    EraErabModule mod;
} ModBuilder;

static void mb_init(ModBuilder *mb, uint16_t minor_version) {
    era_erab_module_init(&mb->mod);
    mb->mod.major_version = ERA_ERAB_MAJOR_VERSION;
    mb->mod.minor_version = minor_version;
    mb->mod.entry_func_index = 0;
}

static void mb_free(ModBuilder *mb) {
    era_erab_module_free(&mb->mod);
}

static uint32_t mb_add_sym(ModBuilder *mb, const char *s) {
    uint32_t idx = mb->mod.symbol_count;
    EraSymbol *grown = (EraSymbol *)realloc(mb->mod.symbols, (size_t)(idx + 1u) * sizeof(EraSymbol));
    if (grown == NULL) {
        fprintf(stderr, "OOM in mb_add_sym\n");
        abort();
    }
    mb->mod.symbols = grown;
    mb->mod.symbol_count = idx + 1u;
    size_t len = strlen(s);
    mb->mod.symbols[idx].byte_len = (uint32_t)len;
    mb->mod.symbols[idx].data = (char *)malloc(len + 1u);
    if (mb->mod.symbols[idx].data == NULL) {
        fprintf(stderr, "OOM in mb_add_sym data\n");
        abort();
    }
    memcpy(mb->mod.symbols[idx].data, s, len + 1u);
    return idx;
}

static uint16_t mb_add_f32_const(ModBuilder *mb, float v) {
    uint32_t idx = mb->mod.constant_count;
    EraConstantEntry *grown = (EraConstantEntry *)realloc(
        mb->mod.constants,
        (size_t)(idx + 1u) * sizeof(EraConstantEntry));
    if (grown == NULL) {
        fprintf(stderr, "OOM in mb_add_f32_const\n");
        abort();
    }
    mb->mod.constants = grown;
    mb->mod.constant_count = idx + 1u;
    memset(&mb->mod.constants[idx], 0, sizeof(EraConstantEntry));
    mb->mod.constants[idx].tag = (uint8_t)ERA_CONST_FLOAT32;
    mb->mod.constants[idx].as.float32_value = v;
    return (uint16_t)idx;
}

static uint32_t mb_add_type(ModBuilder *mb, const char *name, const char *field0_name, uint8_t field0_kind) {
    uint32_t name_sym = mb_add_sym(mb, name);
    uint32_t field0_sym = 0u;
    if (field0_name != NULL) {
        field0_sym = mb_add_sym(mb, field0_name);
    }

    uint32_t idx = mb->mod.type_count;
    EraTypeDesc *grown = (EraTypeDesc *)realloc(
        mb->mod.types,
        (size_t)(idx + 1u) * sizeof(EraTypeDesc));
    if (grown == NULL) {
        fprintf(stderr, "OOM in mb_add_type\n");
        abort();
    }
    mb->mod.types = grown;
    mb->mod.type_count = idx + 1u;
    memset(&mb->mod.types[idx], 0, sizeof(EraTypeDesc));
    mb->mod.types[idx].name_sym_idx = name_sym;
    if (field0_name != NULL) {
        mb->mod.types[idx].field_count = 1u;
        mb->mod.types[idx].fields = (EraFieldDesc *)calloc(1u, sizeof(EraFieldDesc));
        if (mb->mod.types[idx].fields == NULL) {
            fprintf(stderr, "OOM in mb_add_type fields\n");
            abort();
        }
        mb->mod.types[idx].fields[0].name_sym_idx = field0_sym;
        mb->mod.types[idx].fields[0].kind = field0_kind;
    }
    return idx;
}

static uint16_t mb_add_str_const(ModBuilder *mb, const char *s) {
    uint32_t sym_idx = mb_add_sym(mb, s);
    uint32_t idx = mb->mod.constant_count;
    EraConstantEntry *grown = (EraConstantEntry *)realloc(
        mb->mod.constants,
        (size_t)(idx + 1u) * sizeof(EraConstantEntry));
    if (grown == NULL) {
        fprintf(stderr, "OOM in mb_add_str_const\n");
        abort();
    }
    mb->mod.constants = grown;
    mb->mod.constant_count = idx + 1u;
    memset(&mb->mod.constants[idx], 0, sizeof(EraConstantEntry));
    mb->mod.constants[idx].tag = (uint8_t)ERA_CONST_UTF8_STRING;
    mb->mod.constants[idx].as.string_sym_idx = sym_idx;
    return (uint16_t)idx;
}

static void mb_emit(ModBuilder *mb, uint8_t op, uint8_t aux, uint16_t a, uint16_t b, uint16_t c) {
    uint32_t idx = mb->mod.instruction_count;
    EraInstruction *grown = (EraInstruction *)realloc(
        mb->mod.instructions,
        (size_t)(idx + 1u) * sizeof(EraInstruction));
    if (grown == NULL) {
        fprintf(stderr, "OOM in mb_emit\n");
        abort();
    }
    mb->mod.instructions = grown;
    mb->mod.instruction_count = idx + 1u;
    mb->mod.instructions[idx].op = op;
    mb->mod.instructions[idx].aux = aux;
    mb->mod.instructions[idx].a = a;
    mb->mod.instructions[idx].b = b;
    mb->mod.instructions[idx].c = c;
}

static void mb_finish_main(ModBuilder *mb, uint16_t reg_count) {
    uint32_t name_idx = mb_add_sym(mb, "main");
    mb->mod.function_count = 1u;
    mb->mod.functions = (EraFunctionEntry *)calloc(1u, sizeof(EraFunctionEntry));
    if (mb->mod.functions == NULL) {
        fprintf(stderr, "OOM in mb_finish_main\n");
        abort();
    }
    mb->mod.functions[0].name_sym_idx = name_idx;
    mb->mod.functions[0].arity = 0u;
    mb->mod.functions[0].return_kind = (uint8_t)ERA_RET_VOID;
    mb->mod.functions[0].register_count = reg_count;
    mb->mod.functions[0].code_offset = 0u;
    mb->mod.functions[0].code_length = mb->mod.instruction_count;
}

static bool mb_validate(const ModBuilder *mb, const char *label) {
    EraLoaderLimits limits = era_loader_limits_default();
    EraValidationResult val;
    era_validation_result_init(&val);
    bool ok = era_erab_validate(&mb->mod, &limits, &val);
    if (!ok && val.count > 0u) {
        fprintf(stderr, "Validation error (%s): [%s] %s\n", label, val.diagnostics[0].code, val.diagnostics[0].message);
    }
    era_validation_result_free(&val);
    check(ok, label);
    return ok;
}

static size_t read_tmpfile_all(FILE *fp, char *buf, size_t cap) {
    if (fp == NULL || buf == NULL || cap == 0u) {
        return 0u;
    }
    fflush(fp);
    if (fseek(fp, 0L, SEEK_SET) != 0) {
        buf[0] = '\0';
        return 0u;
    }
    size_t n = fread(buf, 1u, cap - 1u, fp);
    buf[n] = '\0';
    return n;
}

static size_t split_lines(char *buf, char **lines, size_t max_lines) {
    size_t count = 0u;
    char *p = buf;
    while (*p != '\0' && count < max_lines) {
        lines[count++] = p;
        char *nl = strchr(p, '\n');
        if (nl == NULL) {
            break;
        }
        *nl = '\0';
        p = nl + 1;
    }
    return count;
}

static void test_v17_istype_and_casttype(void) {
    /* ISTYPE (positive, negative, null, non-instance string) and CASTTYPE (positive, field read, null). */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V17_MINOR_VERSION);
        uint16_t dog_id = (uint16_t)mb_add_type(&mb, "Dog", "name", (uint8_t)ERA_VAL_OBJECT_REF);
        uint16_t cat_id = (uint16_t)mb_add_type(&mb, "Cat", NULL, 0u);
        uint16_t k_rex = mb_add_str_const(&mb, "Rex");

        mb_emit(&mb, (uint8_t)ERA_OP_NEWOBJ,     0u, 0u, dog_id, 0u); /* r0 = new Dog() */
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,      0u, 1u, k_rex,  0u); /* r1 = "Rex" */
        mb_emit(&mb, (uint8_t)ERA_OP_SETFIELD,   (uint8_t)ERA_VAL_OBJECT_REF, 0u, 0u, 1u);

        mb_emit(&mb, (uint8_t)ERA_OP_ISTYPE,     0u, 2u, 0u, dog_id); /* true */
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 2u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_ISTYPE,     0u, 3u, 0u, cat_id); /* false */
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 3u, 0u, 0u);

        mb_emit(&mb, (uint8_t)ERA_OP_LOADNULL,   0u, 4u, 0u, 0u);     /* r4 = null */
        mb_emit(&mb, (uint8_t)ERA_OP_ISTYPE,     0u, 5u, 4u, dog_id); /* false */
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 5u, 0u, 0u);

        mb_emit(&mb, (uint8_t)ERA_OP_ISTYPE,     0u, 6u, 1u, dog_id); /* string is Dog -> false */
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 6u, 0u, 0u);

        mb_emit(&mb, (uint8_t)ERA_OP_CASTTYPE,   0u, 7u, 0u, dog_id); /* (Dog)r0 */
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_OBJ,  0u, 7u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_GETFIELD,   (uint8_t)ERA_VAL_OBJECT_REF, 8u, 7u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR,  0u, 8u, 0u, 0u);

        mb_emit(&mb, (uint8_t)ERA_OP_CASTTYPE,   0u, 9u, 4u, dog_id); /* (Dog)null -> null */
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_OBJ,  0u, 9u, 0u, 0u);

        mb_emit(&mb, (uint8_t)ERA_OP_HALT,       0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 10u);

        if (mb_validate(&mb, "v1.7 istype/casttype positive validates")) {
            FILE *out = tmpfile();
            check(out != NULL, "tmpfile for istype/casttype");
            if (out != NULL) {
                EraVmOptions opts = era_vm_options_default();
                opts.stdout_file = out;
                opts.gc_stress = true;
                opts.verify_heap = true;
                EraVmResult res;
                check(era_vm_execute(&mb.mod, &opts, &res), "v1.7 istype/casttype executes");
                if (!res.ok) {
                    fprintf(stderr, "istype/casttype error: %s\n", res.error_message);
                }
                check(res.exit_code == 0, "v1.7 istype/casttype exit code 0");

                char buf[256];
                read_tmpfile_all(out, buf, sizeof(buf));
                check(strcmp(buf, "true\nfalse\nfalse\nfalse\n<Dog>\nRex\nnull\n") == 0,
                      "v1.7 istype/casttype output matches expected");
                fclose(out);
            }
        }
        mb_free(&mb);
    }

    /* CASTTYPE error: casting Dog instance to Cat must fail with invalid type cast error. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V17_MINOR_VERSION);
        uint16_t dog_id = (uint16_t)mb_add_type(&mb, "Dog", NULL, 0u);
        uint16_t cat_id = (uint16_t)mb_add_type(&mb, "Cat", NULL, 0u);

        mb_emit(&mb, (uint8_t)ERA_OP_NEWOBJ,   0u, 0u, dog_id, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_CASTTYPE, 0u, 1u, 0u, cat_id);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT,     0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 2u);

        if (mb_validate(&mb, "v1.7 invalid casttype (Dog->Cat) validates")) {
            EraVmOptions opts = era_vm_options_default();
            opts.gc_stress = true;
            opts.verify_heap = true;
            EraVmResult res;
            bool ok = era_vm_execute(&mb.mod, &opts, &res);
            check(!ok && !res.ok, "v1.7 invalid casttype (Dog->Cat) fails");
            check(strstr(res.error_message, "Invalid type cast") != NULL,
                  "v1.7 invalid casttype (Dog->Cat) error mentions Invalid type cast");
        }
        mb_free(&mb);
    }

    /* CASTTYPE error: casting non-instance string object to Dog must fail cleanly. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V17_MINOR_VERSION);
        uint16_t dog_id = (uint16_t)mb_add_type(&mb, "Dog", NULL, 0u);
        uint16_t k_str = mb_add_str_const(&mb, "not-a-dog");

        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,    0u, 0u, k_str, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_CASTTYPE, 0u, 1u, 0u, dog_id);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT,     0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 2u);

        if (mb_validate(&mb, "v1.7 invalid casttype (string->Dog) validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            bool ok = era_vm_execute(&mb.mod, &opts, &res);
            check(!ok && !res.ok, "v1.7 invalid casttype (string->Dog) fails");
            check(strstr(res.error_message, "Invalid type cast") != NULL,
                  "v1.7 invalid casttype (string->Dog) error mentions Invalid type cast");
        }
        mb_free(&mb);
    }

    /* Version gate: ISTYPE must be rejected in .erab v1.6. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        uint16_t dog_id = (uint16_t)mb_add_type(&mb, "Dog", NULL, 0u);

        mb_emit(&mb, (uint8_t)ERA_OP_NEWOBJ, 0u, 0u, dog_id, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_ISTYPE, 0u, 1u, 0u, dog_id);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT,   0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 2u);

        EraLoaderLimits limits = era_loader_limits_default();
        EraValidationResult val;
        era_validation_result_init(&val);
        bool ok = era_erab_validate(&mb.mod, &limits, &val);
        check(!ok && val.count > 0u && strcmp(val.diagnostics[0].code, "ERAB_UNKNOWN_OPCODE") == 0,
              "v1.6 rejects ISTYPE with ERAB_UNKNOWN_OPCODE");
        era_validation_result_free(&val);
        mb_free(&mb);
    }
}

static void test_float32_all_13_opcodes(void) {
    static const char *const kExpected[28] = {
        /* Arithmetic & IEEE-754 special values (12 lines) */
        "7.5",       /* ADDF(5.5, 2.0) */
        "3.5",       /* SUBF(5.5, 2.0) */
        "-6.5",      /* MULF(2.0, -3.25) */
        "2.75",      /* DIVF(5.5, 2.0) */
        "1.5",       /* MODF(5.5, 2.0) */
        "-5.5",      /* NEGF(5.5) */
        "-1.5",      /* MODF(-5.5, 2.0) */
        "3.25",      /* NEGF(-3.25) */
        "Infinity",  /* DIVF(1.0, 0.0) */
        "-Infinity", /* DIVF(-1.0, 0.0) */
        "NaN",       /* DIVF(0.0, 0.0) */
        "NaN",       /* MODF(1.0, 0.0) */
        /* Comparisons (16 lines) */
        "true",      /* CMPEQ_F(5.5, 5.5) */
        "false",     /* CMPEQ_F(5.5, 2.0) */
        "false",     /* CMPEQ_F(NaN, NaN) */
        "true",      /* CMPNE_F(5.5, 2.0) */
        "false",     /* CMPNE_F(5.5, 5.5) */
        "true",      /* CMPNE_F(NaN, NaN) */
        "true",      /* CMPLT_F(-3.25, 2.0) */
        "false",     /* CMPLT_F(2.0, 2.0) */
        "true",      /* CMPLT_F(-Inf, -3.25) */
        "true",      /* CMPLE_F(2.0, 2.0) */
        "false",     /* CMPLE_F(5.5, 2.0) */
        "true",      /* CMPGT_F(5.5, -3.25) */
        "false",     /* CMPGT_F(2.0, 2.0) */
        "true",      /* CMPGT_F(+Inf, 5.5) */
        "true",      /* CMPGE_F(2.0, 2.0) */
        "false"      /* CMPGE_F(-3.25, 2.0) */
    };

    ModBuilder mb;
    mb_init(&mb, ERA_ERAB_V13_MINOR_VERSION);

    uint16_t k_5_5      = mb_add_f32_const(&mb, 5.5f);
    uint16_t k_2_0      = mb_add_f32_const(&mb, 2.0f);
    uint16_t k_neg_3_25 = mb_add_f32_const(&mb, -3.25f);
    uint16_t k_0_0      = mb_add_f32_const(&mb, 0.0f);
    uint16_t k_1_0      = mb_add_f32_const(&mb, 1.0f);
    uint16_t k_neg_1_0  = mb_add_f32_const(&mb, -1.0f);

    /* 1. LOADF32 */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADF32, 0u, 0u, k_5_5,      0u); /* r0 = 5.5f */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADF32, 0u, 1u, k_2_0,      0u); /* r1 = 2.0f */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADF32, 0u, 2u, k_neg_3_25, 0u); /* r2 = -3.25f */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADF32, 0u, 3u, k_0_0,      0u); /* r3 = 0.0f */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADF32, 0u, 4u, k_1_0,      0u); /* r4 = 1.0f */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADF32, 0u, 5u, k_neg_1_0,  0u); /* r5 = -1.0f */

    /* 2..7. ADDF, SUBF, MULF, DIVF, MODF, NEGF */
    mb_emit(&mb, (uint8_t)ERA_OP_ADDF, 0u, 6u,  0u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 6u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_SUBF, 0u, 7u,  0u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 7u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_MULF, 0u, 8u,  1u, 2u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 8u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_DIVF, 0u, 9u,  0u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 9u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_MODF, 0u, 10u, 0u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 10u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_NEGF, 0u, 11u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 11u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_MODF, 0u, 12u, 11u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 12u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_NEGF, 0u, 13u, 2u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 13u, 0u, 0u);

    /* IEEE-754 division/modulo by zero */
    mb_emit(&mb, (uint8_t)ERA_OP_DIVF, 0u, 14u, 4u, 3u); /* 1.0f / 0.0f -> +Infinity */
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 14u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_DIVF, 0u, 15u, 5u, 3u); /* -1.0f / 0.0f -> -Infinity */
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 15u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_DIVF, 0u, 16u, 3u, 3u); /* 0.0f / 0.0f -> NaN */
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 16u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_MODF, 0u, 17u, 4u, 3u); /* 1.0f % 0.0f -> NaN */
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_F32, 0u, 17u, 0u, 0u);

    /* 8..13. CMPEQ_F, CMPNE_F, CMPLT_F, CMPLE_F, CMPGT_F, CMPGE_F */
    mb_emit(&mb, (uint8_t)ERA_OP_CMPEQ_F, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPEQ_F, 0u, 18u, 0u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPEQ_F, 0u, 18u, 16u, 16u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);

    mb_emit(&mb, (uint8_t)ERA_OP_CMPNE_F, 0u, 18u, 0u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPNE_F, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPNE_F, 0u, 18u, 16u, 16u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);

    mb_emit(&mb, (uint8_t)ERA_OP_CMPLT_F, 0u, 18u, 2u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPLT_F, 0u, 18u, 1u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPLT_F, 0u, 18u, 15u, 2u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);

    mb_emit(&mb, (uint8_t)ERA_OP_CMPLE_F, 0u, 18u, 1u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPLE_F, 0u, 18u, 0u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);

    mb_emit(&mb, (uint8_t)ERA_OP_CMPGT_F, 0u, 18u, 0u, 2u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPGT_F, 0u, 18u, 1u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPGT_F, 0u, 18u, 14u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);

    mb_emit(&mb, (uint8_t)ERA_OP_CMPGE_F, 0u, 18u, 1u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_CMPGE_F, 0u, 18u, 2u, 1u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 18u, 0u, 0u);

    mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
    mb_finish_main(&mb, 19u);

    if (mb_validate(&mb, "float32 13 opcodes module validates")) {
        FILE *out = tmpfile();
        check(out != NULL, "tmpfile for float32");
        if (out != NULL) {
            EraVmOptions opts = era_vm_options_default();
            opts.stdout_file = out;
            opts.gc_stress = true;
            opts.verify_heap = true;
            EraVmResult res;
            check(era_vm_execute(&mb.mod, &opts, &res), "float32 13 opcodes execute");
            if (!res.ok) {
                fprintf(stderr, "float32 error: %s\n", res.error_message);
            }
            check(res.exit_code == 0, "float32 exit code 0");

            char buf[512];
            read_tmpfile_all(out, buf, sizeof(buf));
            char *lines[32];
            size_t line_count = split_lines(buf, lines, 32u);
            check(line_count == 28u, "float32 produced 28 lines");
            if (line_count == 28u) {
                for (size_t i = 0u; i < 28u; i++) {
                    if (strcmp(lines[i], kExpected[i]) != 0) {
                        fprintf(stderr, "FAIL: float32 line %zu: got '%s', expected '%s'\n",
                                i, lines[i], kExpected[i]);
                        g_failures++;
                    }
                }
            }
            fclose(out);
        }
    }
    mb_free(&mb);
}

#if defined(__unix__) || defined(__APPLE__)
static uint16_t mb_add_num_const_posix(ModBuilder *mb, double v) {
    uint32_t idx = mb->mod.constant_count;
    EraConstantEntry *grown = (EraConstantEntry *)realloc(
        mb->mod.constants,
        (size_t)(idx + 1u) * sizeof(EraConstantEntry));
    if (grown == NULL) {
        fprintf(stderr, "OOM in mb_add_num_const_posix\n");
        abort();
    }
    mb->mod.constants = grown;
    mb->mod.constant_count = idx + 1u;
    memset(&mb->mod.constants[idx], 0, sizeof(EraConstantEntry));
    mb->mod.constants[idx].tag = (uint8_t)ERA_CONST_NUMBER;
    mb->mod.constants[idx].as.number_value = v;
    return (uint16_t)idx;
}

static void check_regex_invalid_pattern(uint16_t syscall_id, uint8_t argc, const char *label) {
    ModBuilder mb;
    mb_init(&mb, ERA_ERAB_V13_MINOR_VERSION);
    uint16_t k_text = mb_add_str_const(&mb, "abc");
    uint16_t k_bad = mb_add_str_const(&mb, "[unclosed");
    uint16_t k_repl = mb_add_str_const(&mb, "#");

    mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 0u, k_text, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 1u, k_bad,  0u);
    if (argc == 3u) {
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 2u, k_repl, 0u);
    }
    mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, argc, 3u, syscall_id, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_HALT,    0u,   0u, 0u,         0u);
    mb_finish_main(&mb, 4u);

    if (mb_validate(&mb, label)) {
        EraVmOptions opts = era_vm_options_default();
        EraVmResult res;
        bool ok = era_vm_execute(&mb.mod, &opts, &res);
        check(!ok && !res.ok, label);
    }
    mb_free(&mb);
}

static void test_regex_syscalls(void) {
    /* Valid patterns for syscalls 64 (IsMatch), 65 (FindAll), 66 (Replace), 67 (Split). */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V13_MINOR_VERSION);
        uint16_t k_text1   = mb_add_str_const(&mb, "abc123");
        uint16_t k_text2   = mb_add_str_const(&mb, "abcdef");
        uint16_t k_digits  = mb_add_str_const(&mb, "[0-9]+");
        uint16_t k_find_in = mb_add_str_const(&mb, "a1b22c333");
        uint16_t k_repl_in = mb_add_str_const(&mb, "a1b22c");
        uint16_t k_hash    = mb_add_str_const(&mb, "#");
        uint16_t k_spl_in  = mb_add_str_const(&mb, "x,y;z");
        uint16_t k_sep_pat = mb_add_str_const(&mb, "[,;]");
        uint16_t k_0       = mb_add_num_const_posix(&mb, 0.0);
        uint16_t k_1       = mb_add_num_const_posix(&mb, 1.0);
        uint16_t k_2       = mb_add_num_const_posix(&mb, 2.0);

        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 15u, k_0, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 16u, k_1, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 17u, k_2, 0u);

        /* 64: _regex_is_match("abc123", "[0-9]+") -> true */
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,   0u, 0u, k_text1,  0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,   0u, 1u, k_digits, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 2u, 10u, 64u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 10u, 0u, 0u);

        /* 64: _regex_is_match("abcdef", "[0-9]+") -> false */
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,   0u, 0u, k_text2,  0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 2u, 10u, 64u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 10u, 0u, 0u);

        /* 65: _regex_find_all("a1b22c333", "[0-9]+") -> ["1", "22", "333"] */
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,   0u, 0u, k_find_in, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 2u, 11u, 65u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTLEN, 0u, 12u, 11u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT,   0u, 12u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_OBJECT_REF, 13u, 11u, 15u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 13u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_OBJECT_REF, 13u, 11u, 16u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 13u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_OBJECT_REF, 13u, 11u, 17u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 13u, 0u, 0u);

        /* 66: _regex_replace("a1b22c", "[0-9]+", "#") -> "a#b#c" */
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,   0u, 0u, k_repl_in, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,   0u, 2u, k_hash,    0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 3u, 13u, 66u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 13u, 0u, 0u);

        /* 67: _regex_split("x,y;z", "[,;]") -> ["x", "y", "z"] */
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,   0u, 0u, k_spl_in,  0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS,   0u, 1u, k_sep_pat, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 2u, 14u, 67u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTLEN, 0u, 12u, 14u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT,   0u, 12u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_OBJECT_REF, 13u, 14u, 15u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 13u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_OBJECT_REF, 13u, 14u, 16u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 13u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_OBJECT_REF, 13u, 14u, 17u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 13u, 0u, 0u);

        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 18u);

        if (mb_validate(&mb, "regex syscalls 64..67 module validates")) {
            FILE *out = tmpfile();
            check(out != NULL, "tmpfile for regex syscalls");
            if (out != NULL) {
                EraVmOptions opts = era_vm_options_default();
                opts.stdout_file = out;
                opts.gc_stress = true;
                opts.verify_heap = true;
                EraVmResult res;
                check(era_vm_execute(&mb.mod, &opts, &res), "regex syscalls 64..67 execute");
                if (!res.ok) {
                    fprintf(stderr, "regex syscalls error: %s\n", res.error_message);
                }
                check(res.exit_code == 0, "regex syscalls exit code 0");

                char buf[512];
                read_tmpfile_all(out, buf, sizeof(buf));
                check(strcmp(buf, "true\nfalse\n3\n1\n22\n333\na#b#c\n3\nx\ny\nz\n") == 0,
                      "regex syscalls 64..67 output matches expected");
                fclose(out);
            }
        }
        mb_free(&mb);
    }

    /* Invalid pattern error handling for all 4 regex syscalls. */
    check_regex_invalid_pattern(64u, 2u, "regex_is_match invalid pattern fails cleanly");
    check_regex_invalid_pattern(65u, 2u, "regex_find_all invalid pattern fails cleanly");
    check_regex_invalid_pattern(66u, 3u, "regex_replace invalid pattern fails cleanly");
    check_regex_invalid_pattern(67u, 2u, "regex_split invalid pattern fails cleanly");
}
#endif

int main(void) {
    test_v17_istype_and_casttype();
    test_float32_all_13_opcodes();
#if defined(__unix__) || defined(__APPLE__)
    test_regex_syscalls();
#endif
    if (g_failures > 0) {
        fprintf(stderr, "test_v17_float32: %d failure(s)\n", g_failures);
        return 1;
    }
    printf("test_v17_float32: all tests passed\n");
    return 0;
}
