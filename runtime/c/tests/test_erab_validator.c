#include "era/erab.h"
#include "erab_limits.h"
#include "test_builder.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static void expect_validation_code(const EraErabModule *mod, const char *code, const char *label) {
    EraValidationResult res;
    era_validation_result_init(&res);
    bool ok = era_erab_validate(mod, NULL, &res);
    TEST_CHECK(!ok, label);
    if (!has_diag_code(&res, code)) {
        fprintf(
            stderr,
            "  expected code %s for '%s', got %s\n",
            code,
            label,
            res.count > 0u ? res.diagnostics[0].code : "<none>");
        g_test_failures++;
    } else {
        g_test_checks++;
    }
    era_validation_result_free(&res);
}

static void expect_buf_validation_code(const ByteBuf *buf, const char *code, const char *label) {
    EraErabModule mod;
    char err[256];
    bool read_ok = era_erab_deserialize(buf->data, buf->len, NULL, &mod, err, sizeof(err));
    TEST_CHECK(read_ok, label);
    if (read_ok) {
        expect_validation_code(&mod, code, label);
        era_erab_module_free(&mod);
    }
}

static void test_header_and_metadata_rules(void) {
    EraValidationResult res;
    era_validation_result_init(&res);
    TEST_CHECK(!era_erab_validate(NULL, NULL, &res), "NULL module rejected");
    TEST_CHECK(has_diag_code(&res, "ERAB_NULL_MODULE"), "ERAB_NULL_MODULE");
    era_validation_result_free(&res);

    /* Direct in-memory module header checks */
    EraErabModule mod;
    era_erab_module_init(&mod);
    mod.magic[0] = 'X';
    expect_validation_code(&mod, "ERAB_BAD_MAGIC", "bad magic");
    era_erab_module_free(&mod);

    era_erab_module_init(&mod);
    mod.minor_version = 7u;
    expect_validation_code(&mod, "ERAB_BAD_VERSION", "version 1.7 rejected");
    era_erab_module_free(&mod);

    era_erab_module_init(&mod);
    mod.flags = 42u;
    expect_validation_code(&mod, "ERAB_BAD_FLAGS", "non-zero flags rejected");
    era_erab_module_free(&mod);

    era_erab_module_init(&mod);
    mod.entry_func_index = 0;
    expect_validation_code(&mod, "ERAB_BAD_ENTRY_INDEX", "entry out of range");
    era_erab_module_free(&mod);

    /* Version-gated sections attached to older versions */
    era_erab_module_init(&mod);
    mod.minor_version = 0u;
    EraTypeDesc td;
    memset(&td, 0, sizeof(td));
    mod.types = &td;
    mod.type_count = 1u;
    expect_validation_code(&mod, "ERAB_BAD_TYPE", "v1.0 with types rejected");
    mod.types = NULL;
    mod.type_count = 0u;

    EraFuncSig sig;
    memset(&sig, 0, sizeof(sig));
    mod.minor_version = 1u;
    mod.signatures = &sig;
    mod.signature_count = 1u;
    expect_validation_code(&mod, "ERAB_BAD_SIGNATURE", "v1.1 with signatures rejected");
    mod.signatures = NULL;
    mod.signature_count = 0u;

    EraExceptionHandler eh;
    memset(&eh, 0, sizeof(eh));
    mod.minor_version = 3u;
    mod.exception_handlers = &eh;
    mod.exception_handler_count = 1u;
    expect_validation_code(&mod, "ERAB_BAD_EXCEPTION_HANDLER", "v1.3 with exception handlers rejected");
    mod.exception_handlers = NULL;
    mod.exception_handler_count = 0u;

    EraSourceFile sf;
    sf.path_sym_idx = 0u;
    sf.line_count = 1u;
    mod.minor_version = 5u;
    mod.source_files = &sf;
    mod.source_file_count = 1u;
    expect_validation_code(&mod, "ERAB_BAD_LINE_TABLE", "v1.5 with source files rejected");
    mod.source_files = NULL;
    mod.source_file_count = 0u;
}

static void test_symbol_const_type_sig_and_func_rules(void) {
    ByteBuf b;

    /* Bad string constant symbol index */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 0u, 1u, 0u, 0u);
    bbuf_const_str(&b, 5u);
    expect_buf_validation_code(&b, "ERAB_BAD_CONST_SYMBOL", "string const invalid sym");
    bbuf_free(&b);

    /* Duplicate type name & duplicate field name & empty type name */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 1u, 0u, -1, 2u, 0u, 0u, 0u);
    bbuf_sym(&b, "Foo");
    bbuf_sym(&b, "x");
    bbuf_u32(&b, 2u); /* 2 types both named Foo */
    bbuf_u32(&b, 0u); bbuf_u16(&b, 0u);
    bbuf_u32(&b, 0u); bbuf_u16(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_DUPLICATE_TYPE_NAME", "duplicate type name");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 1u, 0u, -1, 2u, 0u, 0u, 0u);
    bbuf_sym(&b, "Foo");
    bbuf_sym(&b, "x");
    bbuf_u32(&b, 1u);
    bbuf_u32(&b, 0u); bbuf_u16(&b, 2u);
    bbuf_u32(&b, 1u); bbuf_u8(&b, ERA_VAL_NUMBER);
    bbuf_u32(&b, 1u); bbuf_u8(&b, ERA_VAL_BOOL);
    expect_buf_validation_code(&b, "ERAB_DUPLICATE_FIELD_NAME", "duplicate field name");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 1u, 0u, -1, 1u, 0u, 0u, 0u);
    bbuf_sym(&b, "");
    bbuf_u32(&b, 1u);
    bbuf_u32(&b, 0u); bbuf_u16(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_EMPTY_TYPE_NAME", "empty type name");
    bbuf_free(&b);

    /* Bad signature return kind */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 2u, 0u, -1, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); /* types */
    bbuf_u32(&b, 1u); /* sigs */
    bbuf_u8(&b, ERA_RET_INT32); /* requires v1.3 */
    bbuf_u8(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_SIGNATURE", "v1.2 sig with Int32 return");
    bbuf_free(&b);

    /* Non-entry empty function name rejected; entry empty function name accepted */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_EMPTY_FUNC_NAME", "library empty func name rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    EraErabModule ok_entry_empty;
    TEST_CHECK(parse_and_validate(&b, NULL, &ok_entry_empty), "entry empty func name accepted");
    era_erab_module_free(&ok_entry_empty);
    bbuf_free(&b);

    /* Function arity > 255, reg < arity, entry arity != 0, bad return kind, non-zero reserved */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "f");
    bbuf_func(&b, 0u, 256u, ERA_RET_VOID, 256u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_ARITY", "arity > 255");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "f");
    bbuf_func(&b, 0u, 2u, ERA_RET_VOID, 1u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_REG_LESS_THAN_ARITY", "reg < arity");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 1u, ERA_RET_VOID, 1u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_ENTRY_NONZERO_ARITY", "entry nonzero arity");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_BOOL, 0u, 0u, 1u); /* v1.0 doesn't allow Bool return */
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_RETURN_KIND", "v1.0 Bool return kind rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_u32(&b, 0u);
    bbuf_u16(&b, 0u);
    bbuf_u8(&b, ERA_RET_VOID);
    bbuf_u8(&b, 1u); /* non-zero reserved */
    bbuf_u16(&b, 0u);
    bbuf_u16(&b, 0u);
    bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u);
    bbuf_u32(&b, 0u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_NONZERO_RESERVED", "non-zero reserved field");
    bbuf_free(&b);
}

static void test_slice_rules(void) {
    ByteBuf b;

    /* Empty slice */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_EMPTY_FUNC_SLICE", "empty code slice");
    bbuf_free(&b);

    /* Slice out of bounds (UINT32 overflow) */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0xFFFFFFFEu, 4u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_SLICE_OUT_OF_BOUNDS", "overflowing slice");
    bbuf_free(&b);

    /* Overlapping slices */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 2u, 0u, 2u, 4u);
    bbuf_sym(&b, "f0");
    bbuf_sym(&b, "f1");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 3u);
    bbuf_func(&b, 1u, 0u, ERA_RET_VOID, 0u, 2u, 2u);
    bbuf_instr(&b, ERA_OP_NOP, 0u, 0u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_NOP, 0u, 0u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_SLICE_OVERLAP", "overlapping slices");
    bbuf_free(&b);

    /* Non-adjacent out-of-order disjoint slices valid */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 2u, 0u, 2u, 4u);
    bbuf_sym(&b, "f0");
    bbuf_sym(&b, "f1");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 2u, 2u);
    bbuf_func(&b, 1u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET,  0u, 0u, 0u, 0u); /* f1 */
    bbuf_instr(&b, ERA_OP_NOP,  0u, 0u, 0u, 0u); /* gap */
    bbuf_instr(&b, ERA_OP_CALL, 0u, 0u, 1u, 0u); /* f0 */
    bbuf_instr(&b, ERA_OP_HALT, 0u, 0u, 0u, 0u); /* f0 */
    EraErabModule disjoint;
    TEST_CHECK(parse_and_validate(&b, NULL, &disjoint), "non-adjacent disjoint slices valid");
    era_erab_module_free(&disjoint);
    bbuf_free(&b);
}

static void test_exception_handler_and_line_table_rules(void) {
    ByteBuf b;

    /* Handler bad func index */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 4u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); /* types */
    bbuf_u32(&b, 0u); /* sigs */
    bbuf_u32(&b, 1u);
    bbuf_u32(&b, 99u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_i32(&b, -1); bbuf_u16(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_EXCEPTION_HANDLER", "handler bad func_index");
    bbuf_free(&b);

    /* Handler invalid try range (start >= end) */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 4u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 1u); bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_i32(&b, -1); bbuf_u16(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_EXCEPTION_HANDLER_RANGE", "handler try start >= end");
    bbuf_free(&b);

    /* Handler target OOB */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 4u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u); bbuf_u32(&b, 1u); bbuf_i32(&b, -1); bbuf_u16(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_EXCEPTION_HANDLER_TARGET", "handler target >= code_length");
    bbuf_free(&b);

    /* Handler catch_type_id invalid */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 4u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_i32(&b, 0); bbuf_u16(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_EXCEPTION_HANDLER_TYPE", "handler catch_type_id >= type_count");
    bbuf_free(&b);

    /* Handler catch_reg OOB */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 4u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_i32(&b, -1); bbuf_u16(&b, 1u);
    expect_buf_validation_code(&b, "ERAB_REG_OUT_OF_BOUNDS", "handler catch_reg >= reg_count");
    bbuf_free(&b);

    /* v1.6 Line table rules */
    /* Source symbol OOB */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 6u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 9u); bbuf_u32(&b, 5u);
    bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_SOURCE_SYMBOL", "source path sym OOB");
    bbuf_free(&b);

    /* Source line_count == 0 */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 6u, 0u, 0, 2u, 0u, 1u, 1u);
    bbuf_sym(&b, "main"); bbuf_sym(&b, "a.era");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 1u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_SOURCE_LINE_COUNT", "source line_count == 0");
    bbuf_free(&b);

    /* Line table func_index OOB */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 6u, 0u, 0, 2u, 0u, 1u, 1u);
    bbuf_sym(&b, "main"); bbuf_sym(&b, "a.era");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 1u); bbuf_u32(&b, 5u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 7u); bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_LINE_TABLE_FUNC_OUT_OF_BOUNDS", "line table func_index OOB");
    bbuf_free(&b);

    /* Duplicate line table */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 6u, 0u, 0, 2u, 0u, 1u, 1u);
    bbuf_sym(&b, "main"); bbuf_sym(&b, "a.era");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 1u); bbuf_u32(&b, 5u);
    bbuf_u32(&b, 2u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_DUPLICATE_LINE_TABLE", "duplicate line table");
    bbuf_free(&b);

    /* Line entry ip_offset outside function */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 6u, 0u, 0, 2u, 0u, 1u, 2u);
    bbuf_sym(&b, "main"); bbuf_sym(&b, "a.era");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_NOP, 0u, 0u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 1u); bbuf_u32(&b, 5u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u);
    bbuf_u32(&b, 2u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u);
    expect_buf_validation_code(&b, "ERAB_LINE_IP_OUT_OF_BOUNDS", "line table ip outside function");
    bbuf_free(&b);

    /* Line table unsorted */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 6u, 0u, 0, 2u, 0u, 1u, 2u);
    bbuf_sym(&b, "main"); bbuf_sym(&b, "a.era");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_NOP, 0u, 0u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 1u); bbuf_u32(&b, 5u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_u32(&b, 2u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_u32(&b, 2u);
    expect_buf_validation_code(&b, "ERAB_LINE_TABLE_UNSORTED", "line table non-increasing ip");
    bbuf_free(&b);

    /* Line entry source_index OOB and line == 0 / line > line_count */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 6u, 0u, 0, 2u, 0u, 1u, 1u);
    bbuf_sym(&b, "main"); bbuf_sym(&b, "a.era");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 1u); bbuf_u32(&b, 5u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 3u); bbuf_u32(&b, 1u);
    expect_buf_validation_code(&b, "ERAB_LINE_SOURCE_OUT_OF_BOUNDS", "line source index OOB");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 6u, 0u, 0, 2u, 0u, 1u, 1u);
    bbuf_sym(&b, "main"); bbuf_sym(&b, "a.era");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 1u); bbuf_u32(&b, 5u);
    bbuf_u32(&b, 1u); bbuf_u32(&b, 0u); bbuf_u32(&b, 1u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 6u);
    expect_buf_validation_code(&b, "ERAB_LINE_OUT_OF_SOURCE", "line > source.line_count");
    bbuf_free(&b);
}

static void test_cfg_and_instruction_rules(void) {
    ByteBuf b;

    /* Missing terminator */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&b, ERA_OP_NOP, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_MISSING_TERMINATOR", "fall off end of function");
    bbuf_free(&b);

    /* Jump target outside function (JMP and JMP_IF_FALSE) */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 1u, 0u, 0, 1u, 0u, 1u, 2u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_JMP, 0u, 0u, 2u, 0u); /* target 2 == code_length */
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); /* types */
    expect_buf_validation_code(&b, "ERAB_JUMP_OUT_OF_BOUNDS", "JMP target outside function");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 1u, 0u, 0, 1u, 0u, 1u, 3u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 3u);
    bbuf_instr(&b, ERA_OP_LOADB,        0u, 0u, 1u, 0u);
    bbuf_instr(&b, ERA_OP_JMP_IF_FALSE, 0u, 0u, 0u, 1u); /* target = 65536 */
    bbuf_instr(&b, ERA_OP_RET,          0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_JUMP_OUT_OF_BOUNDS", "JMP_IF_FALSE high-16 target OOB");
    bbuf_free(&b);

    /* CFG merge demotes conflicting register types to Void */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 1u, 0u, 0, 1u, 1u, 1u, 8u);
    bbuf_sym(&b, "main");
    bbuf_const_num(&b, 1.0);
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 2u, 0u, 8u);
    bbuf_instr(&b, ERA_OP_LOADB,        0u, 0u, 1u, 0u); /* ip 0: r0 = Bool */
    bbuf_instr(&b, ERA_OP_JMP_IF_FALSE, 0u, 0u, 4u, 0u); /* ip 1: if !r0 -> ip 4 */
    bbuf_instr(&b, ERA_OP_LOADK,        0u, 1u, 0u, 0u); /* ip 2: r1 = Number */
    bbuf_instr(&b, ERA_OP_JMP,          0u, 0u, 5u, 0u); /* ip 3: -> ip 5 */
    bbuf_instr(&b, ERA_OP_LOADB,        0u, 1u, 0u, 0u); /* ip 4: r1 = Bool */
    bbuf_instr(&b, ERA_OP_PRINT,        0u, 1u, 0u, 0u); /* ip 5: r1 merged to Void! */
    bbuf_instr(&b, ERA_OP_RET,          0u, 0u, 0u, 0u); /* ip 6 */
    bbuf_instr(&b, ERA_OP_RET,          0u, 0u, 0u, 0u); /* ip 7 */
    bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_UNINITIALIZED_REG", "CFG merge conflict demotes reg to Void");
    bbuf_free(&b);

    /* Unreachable dead code with bad opcode is still caught */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 2u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_HALT, 0u, 0u, 0u, 0u);
    bbuf_instr(&b, 0xFEu,       0u, 0u, 0u, 0u); /* unreachable bad opcode */
    expect_buf_validation_code(&b, "ERAB_UNKNOWN_OPCODE", "unreachable bad opcode rejected");
    bbuf_free(&b);

    /* Opcode version gates */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 2u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_LOADB, 0u, 0u, 1u, 0u);
    bbuf_instr(&b, ERA_OP_RET,   0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_UNKNOWN_OPCODE", "v1.1 opcode in v1.0 rejected");
    bbuf_free(&b);

    /* Syscall version gates and arity mismatch (also tests bounds safety when aux < param_count!) */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 2u, 0u, 0, 1u, 0u, 1u, 2u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 2u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_SYSCALL, 0u, 0u, 60u, 0u); /* v1.3 syscall in v1.2 */
    bbuf_instr(&b, ERA_OP_RET,     0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_SYSCALL", "v1.3 syscall in v1.2 rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 4u, 0u, 0, 1u, 0u, 1u, 2u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 2u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_SYSCALL, 1u, 0u, 79u, 0u); /* v1.5 NebulaOpen in v1.4 */
    bbuf_instr(&b, ERA_OP_RET,     0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_SYSCALL", "v1.5 syscall in v1.4 rejected");
    bbuf_free(&b);

    /* SYSCALL arity < param_count at last register: must not OOB-read under ASan! */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 5u, 0u, 0, 1u, 1u, 1u, 3u);
    bbuf_sym(&b, "main");
    bbuf_const_i64(&b, 1LL);
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 3u);
    bbuf_instr(&b, ERA_OP_LOADI64, 0u, 0u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_SYSCALL, 1u, 0u, 81u, 0u); /* NebulaCallBin expects 4 args, aux=1, reg_count=1 */
    bbuf_instr(&b, ERA_OP_RET,     0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_CALL_ARITY_MISMATCH", "SYSCALL arity mismatch safe under ASan");
    bbuf_free(&b);

    /* Non-zero unused operand on NOP */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 1u, 0u, 1u, 2u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_NOP, 0u, 1u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    expect_buf_validation_code(&b, "ERAB_NONZERO_UNUSED_OPERAND", "NOP non-zero A");
    bbuf_free(&b);

    /* LOADB with B > 1 */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 1u, 0u, 0, 1u, 0u, 1u, 2u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_LOADB, 0u, 0u, 2u, 0u);
    bbuf_instr(&b, ERA_OP_RET,   0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_INVALID_OPERAND", "LOADB B=2 rejected");
    bbuf_free(&b);

    /* CONV I2B rejected in v1.3, accepted in v1.4 */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 3u, 0u, 0, 1u, 0u, 1u, 3u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 2u, 0u, 3u);
    bbuf_instr(&b, ERA_OP_LOADI32, 0u, 0u, 65u, 0u);
    bbuf_instr(&b, ERA_OP_CONV,    ERA_CONV_I2B, 1u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_RET,     0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_INVALID_OPERAND", "CONV I2B in v1.3 rejected");
    bbuf_free(&b);

    /* GETFIELD with wrong field kind for known type */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 1u, 0u, 0, 3u, 0u, 1u, 3u);
    bbuf_sym(&b, "main"); bbuf_sym(&b, "Box"); bbuf_sym(&b, "v");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 2u, 0u, 3u);
    bbuf_instr(&b, ERA_OP_NEWOBJ,   0u, 0u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_GETFIELD, ERA_VAL_BOOL, 1u, 0u, 0u); /* field 0 is Number, not Bool */
    bbuf_instr(&b, ERA_OP_RET,      0u, 0u, 0u, 0u);
    bbuf_u32(&b, 1u);
    bbuf_u32(&b, 1u); bbuf_u16(&b, 1u);
    bbuf_u32(&b, 2u); bbuf_u8(&b, ERA_VAL_NUMBER);
    expect_buf_validation_code(&b, "ERAB_TYPE_MISMATCH", "GETFIELD wrong kind for known type");
    bbuf_free(&b);

    /* MKCLOSURE target without ObjectRef param 0 */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 2u, 0u, 0, 2u, 0u, 2u, 3u);
    bbuf_sym(&b, "main"); bbuf_sym(&b, "bad_target");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 2u);
    bbuf_func(&b, 1u, 0u, ERA_RET_VOID, 0u, 2u, 1u);
    bbuf_instr(&b, ERA_OP_MKCLOSURE, 0u, 0u, 1u, 0u);
    bbuf_instr(&b, ERA_OP_RET,       0u, 0u, 0u, 0u);
    bbuf_instr(&b, ERA_OP_RET,       0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_BAD_CLOSURE_TARGET", "MKCLOSURE arity 0 target rejected");
    bbuf_free(&b);

    /* THROW with non-ObjectRef register */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 4u, 0u, 0, 1u, 0u, 1u, 2u);
    bbuf_sym(&b, "main");
    bbuf_func(&b, 0u, 0u, ERA_RET_VOID, 1u, 0u, 2u);
    bbuf_instr(&b, ERA_OP_LOADI32, 0u, 0u, 1u, 0u);
    bbuf_instr(&b, ERA_OP_THROW,   0u, 0u, 0u, 0u);
    bbuf_u32(&b, 0u); bbuf_u32(&b, 0u); bbuf_u32(&b, 0u);
    expect_buf_validation_code(&b, "ERAB_TYPE_MISMATCH", "THROW Int32 rejected");
    bbuf_free(&b);
}

int main(void) {
    test_header_and_metadata_rules();
    test_symbol_const_type_sig_and_func_rules();
    test_slice_rules();
    test_exception_handler_and_line_table_rules();
    test_cfg_and_instruction_rules();

    if (g_test_failures > 0) {
        fprintf(stderr, "test_erab_validator: %d failure(s) out of %d checks\n", g_test_failures, g_test_checks);
        return 1;
    }
    printf("test_erab_validator: all %d checks passed\n", g_test_checks);
    return 0;
}
