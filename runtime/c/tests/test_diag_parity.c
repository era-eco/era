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

static void check_eq_str(const char *actual, const char *expected, const char *label) {
    if (actual == NULL || expected == NULL || strcmp(actual, expected) != 0) {
        fprintf(stderr, "FAIL: %s\n--- expected ---\n%s\n--- actual ---\n%s\n----------------\n",
                label,
                expected != NULL ? expected : "(null)",
                actual != NULL ? actual : "(null)");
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
    if (grown == NULL) abort();
    mb->mod.symbols = grown;
    mb->mod.symbol_count = idx + 1u;
    size_t len = strlen(s);
    mb->mod.symbols[idx].byte_len = (uint32_t)len;
    mb->mod.symbols[idx].data = (char *)malloc(len + 1u);
    if (mb->mod.symbols[idx].data == NULL) abort();
    memcpy(mb->mod.symbols[idx].data, s, len + 1u);
    return idx;
}

static uint16_t mb_add_str_const(ModBuilder *mb, const char *s) {
    uint32_t sym_idx = mb_add_sym(mb, s);
    uint32_t idx = mb->mod.constant_count;
    EraConstantEntry *grown = (EraConstantEntry *)realloc(
        mb->mod.constants,
        (size_t)(idx + 1u) * sizeof(EraConstantEntry));
    if (grown == NULL) abort();
    mb->mod.constants = grown;
    mb->mod.constant_count = idx + 1u;
    memset(&mb->mod.constants[idx], 0, sizeof(EraConstantEntry));
    mb->mod.constants[idx].tag = (uint8_t)ERA_CONST_UTF8_STRING;
    mb->mod.constants[idx].as.string_sym_idx = sym_idx;
    return (uint16_t)idx;
}

static uint16_t mb_add_num_const(ModBuilder *mb, double v) {
    uint32_t idx = mb->mod.constant_count;
    EraConstantEntry *grown = (EraConstantEntry *)realloc(
        mb->mod.constants,
        (size_t)(idx + 1u) * sizeof(EraConstantEntry));
    if (grown == NULL) abort();
    mb->mod.constants = grown;
    mb->mod.constant_count = idx + 1u;
    memset(&mb->mod.constants[idx], 0, sizeof(EraConstantEntry));
    mb->mod.constants[idx].tag = (uint8_t)ERA_CONST_NUMBER;
    mb->mod.constants[idx].as.number_value = v;
    return (uint16_t)idx;
}

static void mb_emit(ModBuilder *mb, uint8_t op, uint8_t aux, uint16_t a, uint16_t b, uint16_t c) {
    uint32_t idx = mb->mod.instruction_count;
    EraInstruction *grown = (EraInstruction *)realloc(
        mb->mod.instructions,
        (size_t)(idx + 1u) * sizeof(EraInstruction));
    if (grown == NULL) abort();
    mb->mod.instructions = grown;
    mb->mod.instruction_count = idx + 1u;
    mb->mod.instructions[idx].op = op;
    mb->mod.instructions[idx].aux = aux;
    mb->mod.instructions[idx].a = a;
    mb->mod.instructions[idx].b = b;
    mb->mod.instructions[idx].c = c;
}

static uint32_t mb_add_error_type(ModBuilder *mb, const char *name) {
    uint32_t sym_name = mb_add_sym(mb, name);
    uint32_t sym_msg = mb_add_sym(mb, "message");
    uint32_t sym_kind = mb_add_sym(mb, "kind");
    uint32_t sym_trace = mb_add_sym(mb, "stackTrace");
    uint32_t idx = mb->mod.type_count;
    EraTypeDesc *grown = (EraTypeDesc *)realloc(
        mb->mod.types,
        (size_t)(idx + 1u) * sizeof(EraTypeDesc));
    if (grown == NULL) abort();
    mb->mod.types = grown;
    mb->mod.type_count = idx + 1u;
    memset(&mb->mod.types[idx], 0, sizeof(EraTypeDesc));
    mb->mod.types[idx].name_sym_idx = sym_name;
    mb->mod.types[idx].field_count = 3u;
    mb->mod.types[idx].fields = (EraFieldDesc *)calloc(3u, sizeof(EraFieldDesc));
    if (mb->mod.types[idx].fields == NULL) abort();
    mb->mod.types[idx].fields[0].name_sym_idx = sym_msg;
    mb->mod.types[idx].fields[0].kind = (uint8_t)ERA_VAL_OBJECT_REF;
    mb->mod.types[idx].fields[1].name_sym_idx = sym_kind;
    mb->mod.types[idx].fields[1].kind = (uint8_t)ERA_VAL_OBJECT_REF;
    mb->mod.types[idx].fields[2].name_sym_idx = sym_trace;
    mb->mod.types[idx].fields[2].kind = (uint8_t)ERA_VAL_OBJECT_REF;
    return idx;
}

static void mb_add_source_and_line_table(
    ModBuilder *mb,
    const char *src_path,
    uint32_t line_count,
    uint32_t func_index,
    const EraLineEntry *entries,
    uint32_t entry_count)
{
    uint32_t path_sym = mb_add_sym(mb, src_path);
    mb->mod.source_file_count = 1u;
    mb->mod.source_files = (EraSourceFile *)calloc(1u, sizeof(EraSourceFile));
    if (mb->mod.source_files == NULL) abort();
    mb->mod.source_files[0].path_sym_idx = path_sym;
    mb->mod.source_files[0].line_count = line_count;

    mb->mod.line_table_count = 1u;
    mb->mod.line_tables = (EraFunctionLineTable *)calloc(1u, sizeof(EraFunctionLineTable));
    if (mb->mod.line_tables == NULL) abort();
    mb->mod.line_tables[0].func_index = func_index;
    mb->mod.line_tables[0].entry_count = entry_count;
    mb->mod.line_tables[0].entries = (EraLineEntry *)malloc((size_t)entry_count * sizeof(EraLineEntry));
    if (mb->mod.line_tables[0].entries == NULL) abort();
    memcpy(mb->mod.line_tables[0].entries, entries, (size_t)entry_count * sizeof(EraLineEntry));
}

static void mb_finish_main(ModBuilder *mb, uint16_t reg_count) {
    uint32_t name_idx = mb_add_sym(mb, "main");
    mb->mod.function_count = 1u;
    mb->mod.functions = (EraFunctionEntry *)calloc(1u, sizeof(EraFunctionEntry));
    if (mb->mod.functions == NULL) abort();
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
        fprintf(stderr, "Validation error (%s): [%s] %s\n",
                label, val.diagnostics[0].code, val.diagnostics[0].message);
    }
    era_validation_result_free(&val);
    check(ok, label);
    return ok;
}

static bool write_temp_source(const char *path, bool with_bom) {
    static const unsigned char kBom[3] = { 0xEFu, 0xBBu, 0xBFu };
    static const char kBody[] =
        "var nums = [10, 20]\r\n"
        "print nums[5]\r\n"
        "print 42 / 0\r\n"
        "print 42 % 0\r\n"
        "print obj.value\r\n"
        "print Convert.toInt(\"abc\")\r\n"
        "throw ParseError(\"Invalid integer string: 'abc'.\")\r\n"
        "print nums[0]\r\n";
    FILE *fp = fopen(path, "wb");
    if (fp == NULL) return false;
    bool ok = true;
    if (with_bom) {
        ok = (fwrite(kBom, 1u, sizeof(kBom), fp) == sizeof(kBom));
    }
    if (ok) {
        ok = (fwrite(kBody, 1u, sizeof(kBody) - 1u, fp) == sizeof(kBody) - 1u);
    }
    if (fclose(fp) != 0) ok = false;
    return ok;
}

static void test_list_oob_and_source_search_dir(const char *src_path) {
    /* Non-empty list OOB: size 2, index 5. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        uint16_t k_10 = mb_add_num_const(&mb, 10.0);
        uint16_t k_20 = mb_add_num_const(&mb, 20.0);
        uint16_t k_5 = mb_add_num_const(&mb, 5.0);

        mb_emit(&mb, (uint8_t)ERA_OP_NEWLIST, (uint8_t)ERA_VAL_NUMBER, 0u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 1u, k_10, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTADD, (uint8_t)ERA_VAL_NUMBER, 0u, 1u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 1u, k_20, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTADD, (uint8_t)ERA_VAL_NUMBER, 0u, 1u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 2u, k_5, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_NUMBER, 3u, 0u, 2u); /* ip 6 -> line 2 */
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);

        mb_finish_main(&mb, 4u);
        EraLineEntry entries[2] = {
            { 0u, 0u, 1u },
            { 6u, 0u, 2u }
        };
        mb_add_source_and_line_table(&mb, src_path, 8u, 0u, entries, 2u);

        if (mb_validate(&mb, "list oob v1.6 module validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            check(!era_vm_execute(&mb.mod, &opts, &res) && !res.ok, "list oob fails");
            check(res.has_source_location, "list oob has_source_location");
            check(!res.is_uncaught_exception, "list oob !is_uncaught_exception");
            check(res.exit_code == 1, "list oob exit_code 1");

            char expected[1024];
            snprintf(
                expected,
                sizeof(expected),
                "in %s:2\n"
                "     2 | print nums[5]\n"
                "List index out of bounds: index 5, list size 2.\n"
                "Call stack:\n"
                "  at main (%s:2)\n"
                "Hint: Positions in a list start at 0, so valid indices for size 2 are 0..1. Check '.length' first, or loop with 'loop each item in list'.",
                src_path, src_path);
            check_eq_str(res.error_message, expected, "list oob exact body parity");
        }
        mb_free(&mb);
    }

    /* Empty list OOB via source_search_dir + relative filename + UTF-8 BOM on line 1. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        uint16_t k_0 = mb_add_num_const(&mb, 0.0);

        mb_emit(&mb, (uint8_t)ERA_OP_NEWLIST, (uint8_t)ERA_VAL_NUMBER, 0u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 1u, k_0, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_NUMBER, 2u, 0u, 1u); /* ip 2 -> line 1 */
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);

        mb_finish_main(&mb, 3u);
        EraLineEntry entries[1] = {
            { 2u, 0u, 1u }
        };
        const char *fake_rel = "missing_dir/test_diag_parity_tmp.era";
        mb_add_source_and_line_table(&mb, fake_rel, 8u, 0u, entries, 1u);

        if (mb_validate(&mb, "empty list oob v1.6 module validates")) {
            EraVmOptions opts = era_vm_options_default();
            opts.source_search_dir = ".";
            EraVmResult res;
            check(!era_vm_execute(&mb.mod, &opts, &res) && !res.ok, "empty list oob fails");
            check(res.has_source_location, "empty list oob has_source_location");

            char expected[1024];
            snprintf(
                expected,
                sizeof(expected),
                "in %s:1\n"
                "     1 | var nums = [10, 20]\n"
                "List index out of bounds: index 0, list size 0.\n"
                "Call stack:\n"
                "  at main (%s:1)\n"
                "Hint: The list is empty (size 0), so there are no items to access. Add items first or check '.length > 0' before indexing.",
                fake_rel, fake_rel);
            check_eq_str(res.error_message, expected, "empty list oob + BOM strip + search_dir parity");
        }
        mb_free(&mb);
    }
}

static void test_divi_and_modi_by_zero(const char *src_path) {
    /* DIVI by zero: 42 / 0 */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADI32, 0u, 0u, 42u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADI32, 0u, 1u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_DIVI, 0u, 2u, 0u, 1u); /* ip 2 -> line 3 */
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 3u);
        EraLineEntry entries[1] = { { 2u, 0u, 3u } };
        mb_add_source_and_line_table(&mb, src_path, 8u, 0u, entries, 1u);

        if (mb_validate(&mb, "divi zero v1.6 module validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            check(!era_vm_execute(&mb.mod, &opts, &res) && !res.ok, "divi zero fails");
            check(res.has_source_location, "divi zero has_source_location");
            check(!res.is_uncaught_exception, "divi zero !is_uncaught_exception");

            char expected[1024];
            snprintf(
                expected,
                sizeof(expected),
                "in %s:3\n"
                "     3 | print 42 / 0\n"
                "Division by zero (42 / 0).\n"
                "Call stack:\n"
                "  at main (%s:3)\n"
                "Hint: Check that the divisor is not 0 before dividing (for example: 'if divisor != 0 { ... }').",
                src_path, src_path);
            check_eq_str(res.error_message, expected, "divi zero exact body parity");
        }
        mb_free(&mb);
    }

    /* MODI by zero: 42 % 0 */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADI32, 0u, 0u, 42u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADI32, 0u, 1u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_MODI, 0u, 2u, 0u, 1u); /* ip 2 -> line 4 */
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 3u);
        EraLineEntry entries[1] = { { 2u, 0u, 4u } };
        mb_add_source_and_line_table(&mb, src_path, 8u, 0u, entries, 1u);

        if (mb_validate(&mb, "modi zero v1.6 module validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            check(!era_vm_execute(&mb.mod, &opts, &res) && !res.ok, "modi zero fails");
            check(res.has_source_location, "modi zero has_source_location");
            check(!res.is_uncaught_exception, "modi zero !is_uncaught_exception");

            char expected[1024];
            snprintf(
                expected,
                sizeof(expected),
                "in %s:4\n"
                "     4 | print 42 %% 0\n"
                "Modulo by zero (42 %% 0).\n"
                "Call stack:\n"
                "  at main (%s:4)\n"
                "Hint: Check that the divisor is not 0 before using '%%' (for example: 'if divisor != 0 { ... }').",
                src_path, src_path);
            check_eq_str(res.error_message, expected, "modi zero exact body parity");
        }
        mb_free(&mb);
    }
}

static void test_getfield_null(const char *src_path) {
    ModBuilder mb;
    mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
    (void)mb_add_error_type(&mb, "Box");
    mb_emit(&mb, (uint8_t)ERA_OP_LOADNULL, 0u, 0u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_GETFIELD, (uint8_t)ERA_VAL_OBJECT_REF, 1u, 0u, 0u); /* ip 1 -> line 5 */
    mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
    mb_finish_main(&mb, 2u);
    EraLineEntry entries[1] = { { 1u, 0u, 5u } };
    mb_add_source_and_line_table(&mb, src_path, 8u, 0u, entries, 1u);

    if (mb_validate(&mb, "getfield null v1.6 module validates")) {
        EraVmOptions opts = era_vm_options_default();
        EraVmResult res;
        check(!era_vm_execute(&mb.mod, &opts, &res) && !res.ok, "getfield null fails");
        check(res.has_source_location, "getfield null has_source_location");
        check(!res.is_uncaught_exception, "getfield null !is_uncaught_exception");

        char expected[1024];
        snprintf(
            expected,
            sizeof(expected),
            "in %s:5\n"
            "     5 | print obj.value\n"
            "Null reference: cannot read field on a null object.\n"
            "Call stack:\n"
            "  at main (%s:5)\n"
            "Hint: A variable or expression evaluated to 'null' where a value was expected. Initialize it before use, or guard with 'if x != null { ... }'.",
            src_path, src_path);
        check_eq_str(res.error_message, expected, "getfield null exact body parity");
    }
    mb_free(&mb);
}

static void test_uncaught_parse_error(const char *src_path) {
    /* Case A: Syscall 43 (_str_to_i64("abc")) uncaught */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        uint16_t k_abc = mb_add_str_const(&mb, "abc");
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 0u, k_abc, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 1u, 43u, 0u); /* ip 1 -> line 6 */
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 2u);
        EraLineEntry entries[1] = { { 1u, 0u, 6u } };
        mb_add_source_and_line_table(&mb, src_path, 8u, 0u, entries, 1u);

        if (mb_validate(&mb, "str_to_i64 parse error v1.6 module validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            check(!era_vm_execute(&mb.mod, &opts, &res) && !res.ok, "str_to_i64 parse error fails");
            check(res.has_source_location, "str_to_i64 parse error has_source_location");
            check(!res.is_uncaught_exception, "str_to_i64 parse error !is_uncaught_exception");

            char expected[1024];
            snprintf(
                expected,
                sizeof(expected),
                "in %s:6\n"
                "     6 | print Convert.toInt(\"abc\")\n"
                "Invalid integer string: 'abc'.\n"
                "Call stack:\n"
                "  at main (%s:6)\n"
                "Hint: Check that the value contains only digits and an optional leading sign before converting it to an integer.",
                src_path, src_path);
            check_eq_str(res.error_message, expected, "str_to_i64 parse error exact body parity");
        }
        mb_free(&mb);
    }

    /* Case B: Uncaught THROW of ParseError instance */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        uint32_t tid_parse = mb_add_error_type(&mb, "ParseError");
        uint16_t k_msg = mb_add_str_const(&mb, "Invalid integer string: 'abc'.");
        uint16_t k_kind = mb_add_str_const(&mb, "ParseError");
        uint16_t k_empty = mb_add_str_const(&mb, "");

        mb_emit(&mb, (uint8_t)ERA_OP_NEWOBJ, 0u, 0u, (uint16_t)tid_parse, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 1u, k_msg, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SETFIELD, (uint8_t)ERA_VAL_OBJECT_REF, 0u, 0u, 1u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 1u, k_kind, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SETFIELD, (uint8_t)ERA_VAL_OBJECT_REF, 0u, 1u, 1u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 1u, k_empty, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SETFIELD, (uint8_t)ERA_VAL_OBJECT_REF, 0u, 2u, 1u);
        mb_emit(&mb, (uint8_t)ERA_OP_THROW, 0u, 0u, 0u, 0u); /* ip 7 -> line 7 */
        mb_finish_main(&mb, 2u);
        EraLineEntry entries[1] = { { 7u, 0u, 7u } };
        mb_add_source_and_line_table(&mb, src_path, 8u, 0u, entries, 1u);

        if (mb_validate(&mb, "uncaught throw ParseError v1.6 module validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            check(!era_vm_execute(&mb.mod, &opts, &res) && !res.ok, "uncaught throw ParseError fails");
            check(res.has_source_location, "uncaught throw ParseError has_source_location");
            check(res.is_uncaught_exception, "uncaught throw ParseError is_uncaught_exception");

            char expected[1024];
            snprintf(
                expected,
                sizeof(expected),
                "in %s:7\n"
                "     7 | throw ParseError(\"Invalid integer string: 'abc'.\")\n"
                "Uncaught ParseError: Invalid integer string: 'abc'.\n"
                "Call stack:\n"
                "  at main (%s:7)",
                src_path, src_path);
            check_eq_str(res.error_message, expected, "uncaught throw ParseError exact body parity");
        }
        mb_free(&mb);
    }
}

static void test_caught_traps_succeed(const char *src_path) {
    /* Caught DIVI by zero succeeds with exit code 0. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        uint32_t tid_arith = mb_add_error_type(&mb, "ArithmeticError");
        mb_emit(&mb, (uint8_t)ERA_OP_LOADI32, 0u, 0u, 42u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADI32, 0u, 1u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_DIVI, 0u, 2u, 0u, 1u); /* ip 2: try [2, 3) */
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u); /* ip 3: handler */
        mb_finish_main(&mb, 4u);

        mb.mod.exception_handler_count = 1u;
        mb.mod.exception_handlers = (EraExceptionHandler *)calloc(1u, sizeof(EraExceptionHandler));
        if (mb.mod.exception_handlers == NULL) abort();
        mb.mod.exception_handlers[0].func_index = 0u;
        mb.mod.exception_handlers[0].try_start_offset = 2u;
        mb.mod.exception_handlers[0].try_end_offset = 3u;
        mb.mod.exception_handlers[0].handler_offset = 3u;
        mb.mod.exception_handlers[0].catch_type_id = (int32_t)tid_arith;
        mb.mod.exception_handlers[0].catch_reg = 3u;

        EraLineEntry entries[1] = { { 2u, 0u, 3u } };
        mb_add_source_and_line_table(&mb, src_path, 8u, 0u, entries, 1u);

        if (mb_validate(&mb, "caught divi zero v1.6 validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            check(era_vm_execute(&mb.mod, &opts, &res) && res.ok, "caught divi zero succeeds");
            check(res.exit_code == 0, "caught divi zero exit code 0");
            check(!res.has_source_location, "caught divi zero !has_source_location");
            check(!res.is_uncaught_exception, "caught divi zero !is_uncaught_exception");
        }
        mb_free(&mb);
    }

    /* Caught LISTGET OOB succeeds with exit code 0. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        uint32_t tid_oob = mb_add_error_type(&mb, "IndexOutOfBoundsError");
        uint16_t k_5 = mb_add_num_const(&mb, 5.0);
        mb_emit(&mb, (uint8_t)ERA_OP_NEWLIST, (uint8_t)ERA_VAL_NUMBER, 0u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 1u, k_5, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_NUMBER, 2u, 0u, 1u); /* ip 2: try [2, 3) */
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u); /* ip 3: handler */
        mb_finish_main(&mb, 4u);

        mb.mod.exception_handler_count = 1u;
        mb.mod.exception_handlers = (EraExceptionHandler *)calloc(1u, sizeof(EraExceptionHandler));
        if (mb.mod.exception_handlers == NULL) abort();
        mb.mod.exception_handlers[0].func_index = 0u;
        mb.mod.exception_handlers[0].try_start_offset = 2u;
        mb.mod.exception_handlers[0].try_end_offset = 3u;
        mb.mod.exception_handlers[0].handler_offset = 3u;
        mb.mod.exception_handlers[0].catch_type_id = (int32_t)tid_oob;
        mb.mod.exception_handlers[0].catch_reg = 3u;

        EraLineEntry entries[1] = { { 2u, 0u, 2u } };
        mb_add_source_and_line_table(&mb, src_path, 8u, 0u, entries, 1u);

        if (mb_validate(&mb, "caught list oob v1.6 validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            check(era_vm_execute(&mb.mod, &opts, &res) && res.ok, "caught list oob succeeds");
            check(res.exit_code == 0, "caught list oob exit code 0");
            check(!res.has_source_location, "caught list oob !has_source_location");
            check(!res.is_uncaught_exception, "caught list oob !is_uncaught_exception");
        }
        mb_free(&mb);
    }

    /* Caught ParseError from syscall 43 (_str_to_i64("abc")) succeeds with exit code 0. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V16_MINOR_VERSION);
        uint32_t tid_parse = mb_add_error_type(&mb, "ParseError");
        uint16_t k_abc = mb_add_str_const(&mb, "abc");
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 0u, k_abc, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 1u, 43u, 0u); /* ip 1: try [1, 2) */
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u); /* ip 2: handler */
        mb_finish_main(&mb, 3u);

        mb.mod.exception_handler_count = 1u;
        mb.mod.exception_handlers = (EraExceptionHandler *)calloc(1u, sizeof(EraExceptionHandler));
        if (mb.mod.exception_handlers == NULL) abort();
        mb.mod.exception_handlers[0].func_index = 0u;
        mb.mod.exception_handlers[0].try_start_offset = 1u;
        mb.mod.exception_handlers[0].try_end_offset = 2u;
        mb.mod.exception_handlers[0].handler_offset = 2u;
        mb.mod.exception_handlers[0].catch_type_id = (int32_t)tid_parse;
        mb.mod.exception_handlers[0].catch_reg = 2u;

        EraLineEntry entries[1] = { { 1u, 0u, 6u } };
        mb_add_source_and_line_table(&mb, src_path, 8u, 0u, entries, 1u);

        if (mb_validate(&mb, "caught parse error v1.6 validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            check(era_vm_execute(&mb.mod, &opts, &res) && res.ok, "caught parse error succeeds");
            check(res.exit_code == 0, "caught parse error exit code 0");
        }
        mb_free(&mb);
    }
}

int main(void) {
    const char *src_path = "test_diag_parity_tmp.era";
    check(write_temp_source(src_path, true), "write temp source file with UTF-8 BOM");
    if (g_failures == 0) {
        test_list_oob_and_source_search_dir(src_path);
        test_divi_and_modi_by_zero(src_path);
        test_getfield_null(src_path);
        test_uncaught_parse_error(src_path);
        test_caught_traps_succeed(src_path);
    }
    remove(src_path);

    if (g_failures > 0) {
        fprintf(stderr, "test_diag_parity: %d failure(s)\n", g_failures);
        return 1;
    }
    printf("test_diag_parity: all tests passed\n");
    return 0;
}
