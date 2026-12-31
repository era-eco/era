#include "era/erab.h"
#include "erab_limits.h"
#include "test_builder.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static void test_limits_defaults_and_bounds(void) {
    EraLoaderLimits def = era_loader_limits_default();
    char err[256];
    TEST_CHECK(era_loader_limits_valid(&def, err, sizeof(err)), "default limits valid");
    TEST_CHECK(def.max_file_bytes == 16u * 1024u * 1024u, "default MaxFileBytes");
    TEST_CHECK(def.max_symbols == 65536u, "default MaxSymbols");
    TEST_CHECK(def.max_symbol_bytes == 65536u, "default MaxSymbolBytes");
    TEST_CHECK(def.max_constants == 65536u, "default MaxConstants");
    TEST_CHECK(def.max_functions == 65536u, "default MaxFunctions");
    TEST_CHECK(def.max_instructions == 1048576u, "default MaxInstructions");
    TEST_CHECK(def.max_registers_per_function == 1024u, "default MaxRegistersPerFunction");
    TEST_CHECK(def.max_source_files == 65536u, "default MaxSourceFiles");
    TEST_CHECK(def.max_line_entries == 1048576u, "default MaxLineEntries");

    EraLoaderLimits bad = def;
    bad.max_file_bytes = 0u;
    TEST_CHECK(!era_loader_limits_valid(&bad, err, sizeof(err)), "max_file_bytes == 0 rejected");

    bad = def;
    bad.max_file_bytes = ERA_ERAB_MAX_FILE_BYTES_CAP + 1u;
    TEST_CHECK(!era_loader_limits_valid(&bad, err, sizeof(err)), "max_file_bytes > 16 MiB rejected");

    bad = def;
    bad.max_constants = 65537u;
    TEST_CHECK(!era_loader_limits_valid(&bad, err, sizeof(err)), "max_constants > 65536 rejected");

    bad = def;
    bad.max_functions = 65537u;
    TEST_CHECK(!era_loader_limits_valid(&bad, err, sizeof(err)), "max_functions > 65536 rejected");

    bad = def;
    bad.max_registers_per_function = 65536u;
    TEST_CHECK(!era_loader_limits_valid(&bad, err, sizeof(err)), "max_registers > 65535 rejected");

    bad = def;
    bad.max_source_files = 65537u;
    TEST_CHECK(!era_loader_limits_valid(&bad, err, sizeof(err)), "max_source_files > 65536 rejected");
}

static void build_valid_v10(ByteBuf *b) {
    bbuf_init(b);
    bbuf_header(b, 1u, 0u, 0u, 0, 2u, 3u, 1u, 5u);
    bbuf_sym(b, "main");
    bbuf_sym(b, "hello_\xCE\xB1"); /* UTF-8 Greek alpha */
    bbuf_const_num(b, 40.0);
    bbuf_const_num(b, -0.0);
    bbuf_const_str(b, 1u);
    bbuf_func(b, 0u, 0u, ERA_RET_VOID, 3u, 0u, 5u);
    bbuf_instr(b, ERA_OP_LOADK, 0u, 0u, 0u, 0u);
    bbuf_instr(b, ERA_OP_LOADK, 0u, 1u, 1u, 0u);
    bbuf_instr(b, ERA_OP_ADD,   0u, 2u, 0u, 1u);
    bbuf_instr(b, ERA_OP_PRINT, 0u, 2u, 0u, 0u);
    bbuf_instr(b, ERA_OP_RET,   0u, 0u, 0u, 0u);
}

static void build_valid_v11(ByteBuf *b) {
    bbuf_init(b);
    bbuf_header(b, 1u, 1u, 0u, 0, 4u, 1u, 2u, 7u);
    bbuf_sym(b, "main");
    bbuf_sym(b, "helper");
    bbuf_sym(b, "Point");
    bbuf_sym(b, "x");
    bbuf_const_num(b, 3.5);
    /* fn 0: main() -> void, 3 regs, code [0..5) */
    bbuf_func(b, 0u, 0u, ERA_RET_VOID, 3u, 0u, 5u);
    /* fn 1: helper(obj) -> number, 2 regs, code [5..7) */
    bbuf_func(b, 1u, 1u, ERA_RET_NUMBER, 2u, 5u, 2u);
    /* main instructions */
    bbuf_instr(b, ERA_OP_NEWOBJ,   0u, 0u, 0u, 0u);
    bbuf_instr(b, ERA_OP_LOADK,    0u, 1u, 0u, 0u);
    bbuf_instr(b, ERA_OP_SETFIELD, ERA_VAL_NUMBER, 0u, 0u, 1u);
    bbuf_instr(b, ERA_OP_CALL,     1u, 2u, 1u, 0u);
    bbuf_instr(b, ERA_OP_RET,      0u, 0u, 0u, 0u);
    /* helper instructions */
    bbuf_instr(b, ERA_OP_GETFIELD, ERA_VAL_NUMBER, 1u, 0u, 0u);
    bbuf_instr(b, ERA_OP_RET,      1u, 1u, 0u, 0u);
    /* v1.1 ParamKinds: fn 0 has 0 params; fn 1 has 1 param (ObjectRef) */
    bbuf_u8(b, ERA_VAL_OBJECT_REF);
    /* v1.1 Type table: 1 type Point with 1 field x: Number */
    bbuf_u32(b, 1u);
    bbuf_u32(b, 2u); /* "Point" */
    bbuf_u16(b, 1u);
    bbuf_u32(b, 3u); /* "x" */
    bbuf_u8(b, ERA_VAL_NUMBER);
}

static void build_valid_v12(ByteBuf *b) {
    bbuf_init(b);
    bbuf_header(b, 1u, 2u, 0u, 0, 2u, 0u, 2u, 6u);
    bbuf_sym(b, "main");
    bbuf_sym(b, "lam");
    bbuf_func(b, 0u, 0u, ERA_RET_VOID, 2u, 0u, 4u);
    bbuf_func(b, 1u, 1u, ERA_RET_NUMBER, 2u, 4u, 2u);
    /* main */
    bbuf_instr(b, ERA_OP_MKCLOSURE,     0u, 0u, 1u, 0u);
    bbuf_instr(b, ERA_OP_CALL_INDIRECT, 0u, 1u, 0u, 0u);
    bbuf_instr(b, ERA_OP_PRINT,         0u, 1u, 0u, 0u);
    bbuf_instr(b, ERA_OP_RET,           0u, 0u, 0u, 0u);
    /* lam */
    bbuf_instr(b, ERA_OP_SYSCALL, 0u, 1u, 1u, 0u); /* SysClockMillis -> Number */
    bbuf_instr(b, ERA_OP_RET,     1u, 1u, 0u, 0u);
    /* v1.1 ParamKinds */
    bbuf_u8(b, ERA_VAL_OBJECT_REF);
    /* v1.1 Types */
    bbuf_u32(b, 0u);
    /* v1.2 Signatures: 1 sig () -> Number */
    bbuf_u32(b, 1u);
    bbuf_u8(b, ERA_RET_NUMBER);
    bbuf_u8(b, 0u);
}

static void build_valid_v13(ByteBuf *b) {
    bbuf_init(b);
    bbuf_header(b, 1u, 3u, 0u, 0, 1u, 2u, 1u, 8u);
    bbuf_sym(b, "main");
    bbuf_const_i64(b, -9000000000000LL);
    bbuf_const_f32(b, 1.5f);
    bbuf_func(b, 0u, 0u, ERA_RET_VOID, 5u, 0u, 8u);
    bbuf_instr(b, ERA_OP_LOADI32, 0u, 0u, 42u, 0u);
    bbuf_instr(b, ERA_OP_LOADI64, 0u, 1u, 0u, 0u);
    bbuf_instr(b, ERA_OP_LOADF32, 0u, 2u, 1u, 0u);
    bbuf_instr(b, ERA_OP_CONV,    ERA_CONV_I2L, 3u, 0u, 0u);
    bbuf_instr(b, ERA_OP_ADDL,    0u, 4u, 1u, 3u);
    bbuf_instr(b, ERA_OP_PRINT_I64, 0u, 4u, 0u, 0u);
    bbuf_instr(b, ERA_OP_PRINT_F32, 0u, 2u, 0u, 0u);
    bbuf_instr(b, ERA_OP_RET,     0u, 0u, 0u, 0u);
    /* v1.1 Types */
    bbuf_u32(b, 0u);
    /* v1.2 Signatures */
    bbuf_u32(b, 0u);
}

static void build_valid_v14(ByteBuf *b) {
    bbuf_init(b);
    bbuf_header(b, 1u, 4u, 0u, 0, 3u, 0u, 1u, 6u);
    bbuf_sym(b, "main");
    bbuf_sym(b, "MyErr");
    bbuf_sym(b, "code");
    bbuf_func(b, 0u, 0u, ERA_RET_VOID, 3u, 0u, 6u);
    /* try [0..2): r0 = new MyErr; throw r0 */
    bbuf_instr(b, ERA_OP_NEWOBJ,     0u, 0u, 0u, 0u);
    bbuf_instr(b, ERA_OP_THROW,      0u, 0u, 0u, 0u);
    /* handler at ip 2: r1 is caught MyErr, read field 0 (Int32), print char, conv i2c, ret */
    bbuf_instr(b, ERA_OP_GETFIELD,   ERA_VAL_INT32, 2u, 1u, 0u);
    bbuf_instr(b, ERA_OP_CONV,       ERA_CONV_I2C, 2u, 2u, 0u);
    bbuf_instr(b, ERA_OP_PRINT_CHAR, 0u, 2u, 0u, 0u);
    bbuf_instr(b, ERA_OP_RET,        0u, 0u, 0u, 0u);
    /* v1.1 Types: MyErr { code: Int32 } */
    bbuf_u32(b, 1u);
    bbuf_u32(b, 1u);
    bbuf_u16(b, 1u);
    bbuf_u32(b, 2u);
    bbuf_u8(b, ERA_VAL_INT32);
    /* v1.2 Signatures */
    bbuf_u32(b, 0u);
    /* v1.4 ExceptionHandlers: 1 handler */
    bbuf_u32(b, 1u);
    bbuf_u32(b, 0u); /* func_index */
    bbuf_u32(b, 0u); /* try_start */
    bbuf_u32(b, 2u); /* try_end */
    bbuf_u32(b, 2u); /* handler_offset */
    bbuf_i32(b, 0);  /* catch_type_id = MyErr */
    bbuf_u16(b, 1u); /* catch_reg = r1 */
}

static void build_valid_v15(ByteBuf *b) {
    bbuf_init(b);
    bbuf_header(b, 1u, 5u, 0u, 0, 2u, 1u, 1u, 4u);
    bbuf_sym(b, "main");
    bbuf_sym(b, "echo");
    bbuf_const_str(b, 1u);
    bbuf_func(b, 0u, 0u, ERA_RET_VOID, 2u, 0u, 4u);
    bbuf_instr(b, ERA_OP_LOADS,      0u, 0u, 0u, 0u);
    bbuf_instr(b, ERA_OP_SYSCALL,    1u, 1u, 84u, 0u); /* NebulaAvailable(r0) -> r1: Bool */
    bbuf_instr(b, ERA_OP_PRINT_BOOL, 0u, 1u, 0u, 0u);
    bbuf_instr(b, ERA_OP_RET,        0u, 0u, 0u, 0u);
    bbuf_u32(b, 0u); /* types */
    bbuf_u32(b, 0u); /* sigs */
    bbuf_u32(b, 0u); /* exception handlers */
}

static void build_valid_v16(ByteBuf *b) {
    bbuf_init(b);
    bbuf_header(b, 1u, 6u, 0u, 0, 3u, 0u, 1u, 2u);
    bbuf_sym(b, "main");
    bbuf_sym(b, "app/main.era");
    /* Symbol with embedded NUL and JSON escape chars */
    const uint8_t special_sym[] = { 'a', '"', '\\', '\b', '\f', '\n', '\r', '\t', 0x00u, 0x1Fu, '/', 0xC3u, 0xA9u };
    bbuf_sym_raw(b, special_sym, (uint32_t)sizeof(special_sym));
    bbuf_func(b, 0u, 0u, ERA_RET_VOID, 0u, 0u, 2u);
    bbuf_instr(b, ERA_OP_NOP, 0u, 0u, 0u, 0u);
    bbuf_instr(b, ERA_OP_RET, 0u, 0u, 0u, 0u);
    bbuf_u32(b, 0u); /* types */
    bbuf_u32(b, 0u); /* sigs */
    bbuf_u32(b, 0u); /* handlers */
    /* v1.6 SourceFiles: 1 file */
    bbuf_u32(b, 1u);
    bbuf_u32(b, 1u);  /* "app/main.era" */
    bbuf_u32(b, 10u); /* line_count */
    /* v1.6 LineTables: 1 table for func 0 with 2 strictly increasing entries */
    bbuf_u32(b, 1u);
    bbuf_u32(b, 0u); /* func_index */
    bbuf_u32(b, 2u); /* entry_count */
    bbuf_u32(b, 0u); bbuf_u32(b, 0u); bbuf_u32(b, 2u);
    bbuf_u32(b, 1u); bbuf_u32(b, 0u); bbuf_u32(b, 3u);
}

static void build_valid_v17(ByteBuf *b) {
    bbuf_init(b);
    bbuf_header(b, 1u, 7u, 0u, 0, 2u, 0u, 1u, 4u);
    bbuf_sym(b, "main");
    bbuf_sym(b, "Item");
    bbuf_func(b, 0u, 0u, ERA_RET_VOID, 3u, 0u, 4u);
    bbuf_instr(b, ERA_OP_NEWOBJ,   0u, 0u, 0u, 0u);
    bbuf_instr(b, ERA_OP_ISTYPE,   0u, 1u, 0u, 0u);
    bbuf_instr(b, ERA_OP_CASTTYPE, 0u, 2u, 0u, 0u);
    bbuf_instr(b, ERA_OP_RET,      0u, 0u, 0u, 0u);
    bbuf_u32(b, 1u); /* one type */
    bbuf_u32(b, 1u); /* Item */
    bbuf_u16(b, 0u); /* no fields */
    bbuf_u32(b, 0u); /* signatures */
    bbuf_u32(b, 0u); /* handlers */
    bbuf_u32(b, 0u); /* source files */
    bbuf_u32(b, 0u); /* line tables */
}

static void test_all_valid_versions(void) {
    ByteBuf b;
    EraErabModule mod;

    /* Empty v1.0 library (entry = -1) */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 0u, 0u, 0u, 0u);
    TEST_CHECK(parse_and_validate(&b, NULL, &mod), "v1.0 empty library valid");
    era_erab_module_free(&mod);
    bbuf_free(&b);

    build_valid_v10(&b);
    TEST_CHECK(parse_and_validate(&b, NULL, &mod), "v1.0 program valid");
    TEST_CHECK(mod.minor_version == 0u && mod.constant_count == 3u, "v1.0 fields");
    era_erab_module_free(&mod);
    bbuf_free(&b);

    build_valid_v11(&b);
    TEST_CHECK(parse_and_validate(&b, NULL, &mod), "v1.1 program valid");
    TEST_CHECK(mod.minor_version == 1u && mod.type_count == 1u, "v1.1 fields");
    era_erab_module_free(&mod);
    bbuf_free(&b);

    build_valid_v12(&b);
    TEST_CHECK(parse_and_validate(&b, NULL, &mod), "v1.2 program valid");
    TEST_CHECK(mod.minor_version == 2u && mod.signature_count == 1u, "v1.2 fields");
    era_erab_module_free(&mod);
    bbuf_free(&b);

    build_valid_v13(&b);
    TEST_CHECK(parse_and_validate(&b, NULL, &mod), "v1.3 program valid");
    TEST_CHECK(mod.minor_version == 3u && mod.constants[0].as.int64_value == -9000000000000LL, "v1.3 fields");
    era_erab_module_free(&mod);
    bbuf_free(&b);

    build_valid_v14(&b);
    TEST_CHECK(parse_and_validate(&b, NULL, &mod), "v1.4 program valid");
    TEST_CHECK(mod.minor_version == 4u && mod.exception_handler_count == 1u, "v1.4 fields");
    era_erab_module_free(&mod);
    bbuf_free(&b);

    build_valid_v15(&b);
    TEST_CHECK(parse_and_validate(&b, NULL, &mod), "v1.5 program valid");
    TEST_CHECK(mod.minor_version == 5u, "v1.5 fields");
    era_erab_module_free(&mod);
    bbuf_free(&b);

    build_valid_v16(&b);
    TEST_CHECK(parse_and_validate(&b, NULL, &mod), "v1.6 program valid");
    TEST_CHECK(mod.minor_version == 6u && mod.source_file_count == 1u && mod.line_table_count == 1u, "v1.6 fields");
    era_erab_module_free(&mod);
    bbuf_free(&b);

    build_valid_v17(&b);
    TEST_CHECK(parse_and_validate(&b, NULL, &mod), "v1.7 program valid");
    TEST_CHECK(mod.minor_version == 7u && mod.instruction_count == 4u &&
               mod.instructions[1].op == 0x59u && mod.instructions[2].op == 0x5Au,
               "v1.7 ISTYPE and CASTTYPE wire values");
    era_erab_module_free(&mod);
    bbuf_free(&b);
}

static void test_reader_rejections(void) {
    char err[256];
    EraErabModule mod;

    /* NULL / empty / short headers */
    TEST_CHECK(!era_erab_deserialize(NULL, 0u, NULL, &mod, err, sizeof(err)), "NULL buffer rejected");
    uint8_t short31[31];
    memset(short31, 0, sizeof(short31));
    TEST_CHECK(!era_erab_deserialize(short31, 0u, NULL, &mod, err, sizeof(err)), "0-byte buffer rejected");
    TEST_CHECK(!era_erab_deserialize(short31, 31u, NULL, &mod, err, sizeof(err)), "31-byte header rejected");

    /* Bad magic, version, flags, entry */
    ByteBuf b;
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 0u, 0u, 0u, 0u);
    b.data[3] = 'C';
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "bad magic ERAC rejected");
    bbuf_free(&b);

    const uint16_t bad_vers[][2] = { {0u, 0u}, {2u, 0u}, {1u, 8u}, {1u, 99u} };
    for (size_t i = 0u; i < sizeof(bad_vers) / sizeof(bad_vers[0]); i++) {
        bbuf_init(&b);
        bbuf_header(&b, bad_vers[i][0], bad_vers[i][1], 0u, -1, 0u, 0u, 0u, 0u);
        TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "unsupported version rejected");
        TEST_CHECK(strstr(err, "Unsupported .erab version") != NULL, "version rejected before body parsing");
        bbuf_free(&b);
    }

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 1u, -1, 0u, 0u, 0u, 0u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "non-zero flags rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -2, 0u, 0u, 0u, 0u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "entry -2 rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, 0, 0u, 0u, 0u, 0u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "entry 0 with 0 funcs rejected");
    bbuf_free(&b);

    /* Huge header counts / overflow protection */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 65537u, 0u, 0u, 0u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "symCount > MaxSymbols rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 0u, 65537u, 0u, 0u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "constCount > MaxConstants rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 0u, 0u, 65537u, 0u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "funcCount > MaxFunctions rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 0u, 0u, 0u, 1048577u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "instrCount > MaxInstructions rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 0xFFFFFFFFu, 0xFFFFFFFFu, 0u, 0u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "0xFFFFFFFF counts rejected");
    bbuf_free(&b);

    /* Invalid UTF-8 sequences */
    const struct { uint8_t bytes[4]; uint32_t len; } bad_utf8[] = {
        { {0x80u, 0u, 0u, 0u}, 1u },
        { {0xFFu, 0u, 0u, 0u}, 1u },
        { {0xC0u, 0xAFu, 0u, 0u}, 2u },
        { {0xE0u, 0x80u, 0xAFu, 0u}, 3u },
        { {0xE2u, 0x82u, 0u, 0u}, 2u },
        { {0xEDu, 0xA0u, 0x80u, 0u}, 3u },
        { {0xF0u, 0x80u, 0x80u, 0x80u}, 4u },
        { {0xF4u, 0x90u, 0x80u, 0x80u}, 4u }
    };
    for (size_t i = 0u; i < sizeof(bad_utf8) / sizeof(bad_utf8[0]); i++) {
        bbuf_init(&b);
        bbuf_header(&b, 1u, 0u, 0u, -1, 1u, 0u, 0u, 0u);
        bbuf_sym_raw(&b, bad_utf8[i].bytes, bad_utf8[i].len);
        TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "invalid UTF-8 rejected");
        bbuf_free(&b);
    }

    /* Non-zero padding in Utf8String and Float32 constants */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 0u, 0u, -1, 1u, 1u, 0u, 0u);
    bbuf_sym(&b, "hi");
    bbuf_u8(&b, ERA_CONST_UTF8_STRING);
    bbuf_u32(&b, 0u);
    bbuf_u32(&b, 1u); /* non-zero padding */
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "Utf8String non-zero padding rejected");
    bbuf_free(&b);

    bbuf_init(&b);
    bbuf_header(&b, 1u, 3u, 0u, -1, 0u, 1u, 0u, 0u);
    bbuf_u8(&b, ERA_CONST_FLOAT32);
    bbuf_f32(&b, 1.0f);
    bbuf_u32(&b, 1u); /* non-zero padding */
    bbuf_u32(&b, 0u);
    bbuf_u32(&b, 0u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "Float32 non-zero padding rejected");
    bbuf_free(&b);

    /* v1.3 constant tags rejected in v1.2 */
    bbuf_init(&b);
    bbuf_header(&b, 1u, 2u, 0u, -1, 0u, 1u, 0u, 0u);
    bbuf_const_i64(&b, 123LL);
    bbuf_u32(&b, 0u);
    bbuf_u32(&b, 0u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "Int64 const in v1.2 rejected");
    bbuf_free(&b);

    /* Truncation at every byte offset and trailing bytes for every supported version. */
    void (*builders[])(ByteBuf *) = {
        build_valid_v10, build_valid_v11, build_valid_v12, build_valid_v13,
        build_valid_v14, build_valid_v15, build_valid_v16, build_valid_v17
    };
    for (size_t k = 0u; k < sizeof(builders) / sizeof(builders[0]); k++) {
        builders[k](&b);
        for (size_t trunc = 0u; trunc < b.len; trunc++) {
            TEST_CHECK(!era_erab_deserialize(b.data, trunc, NULL, &mod, err, sizeof(err)), "truncated module rejected");
        }
        bbuf_u8(&b, 0xAAu);
        TEST_CHECK(!era_erab_deserialize(b.data, b.len, NULL, &mod, err, sizeof(err)), "trailing byte rejected");
        bbuf_free(&b);
    }

    /* Custom limits enforcement */
    build_valid_v16(&b);
    EraLoaderLimits lim = era_loader_limits_default();
    lim.max_file_bytes = (uint32_t)(b.len - 1u);
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, &lim, &mod, err, sizeof(err)), "custom MaxFileBytes enforced");

    lim = era_loader_limits_default();
    lim.max_symbol_bytes = 2u;
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, &lim, &mod, err, sizeof(err)), "custom MaxSymbolBytes enforced");

    lim = era_loader_limits_default();
    lim.max_source_files = 0u;
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, &lim, &mod, err, sizeof(err)), "custom MaxSourceFiles enforced");

    lim = era_loader_limits_default();
    lim.max_line_entries = 1u;
    TEST_CHECK(!era_erab_deserialize(b.data, b.len, &lim, &mod, err, sizeof(err)), "custom MaxLineEntries enforced");
    bbuf_free(&b);
}

static void test_dump_exact_format_and_file_read(void) {
    ByteBuf b;
    build_valid_v16(&b);

    const char *erab_path = "test_reader_fixture_v16.erab";
    const char *dump_path = "test_reader_fixture_v16.dump";

    FILE *fp = fopen(erab_path, "wb");
    TEST_CHECK(fp != NULL, "open fixture for writing");
    if (fp != NULL) {
        TEST_CHECK(fwrite(b.data, 1u, b.len, fp) == b.len, "write fixture bytes");
        fclose(fp);
    }

    EraErabModule mod;
    char err[256];
    TEST_CHECK(era_erab_read_file(erab_path, NULL, &mod, err, sizeof(err)), "era_erab_read_file succeeds");

    /* Custom tight file limit check */
    EraErabModule mod2;
    EraLoaderLimits tight = era_loader_limits_default();
    tight.max_file_bytes = (uint32_t)(b.len - 1u);
    TEST_CHECK(!era_erab_read_file(erab_path, &tight, &mod2, err, sizeof(err)), "read_file tight MaxFileBytes rejected");
    TEST_CHECK(!era_erab_read_file("definitely_missing_file_xyz.erab", NULL, &mod2, err, sizeof(err)), "missing file rejected");

    FILE *dfp = fopen(dump_path, "wb");
    TEST_CHECK(dfp != NULL, "open dump file");
    if (dfp != NULL) {
        TEST_CHECK(era_erab_dump(&mod, dfp), "era_erab_dump succeeds");
        fclose(dfp);
    }

    FILE *rfp = fopen(dump_path, "rb");
    TEST_CHECK(rfp != NULL, "reopen dump file");
    if (rfp != NULL) {
        char got[4096];
        size_t n = fread(got, 1u, sizeof(got) - 1u, rfp);
        got[n] = '\0';
        fclose(rfp);

        const char *expected =
            "header.magic=\"ERAB\"\n"
            "header.major_version=1\n"
            "header.minor_version=6\n"
            "header.flags=0\n"
            "header.entry_func_index=0\n"
            "header.symbol_count=3\n"
            "header.constant_count=0\n"
            "header.function_count=1\n"
            "header.instruction_count=2\n"
            "symbol.0.byte_length=4\n"
            "symbol.0.value=\"main\"\n"
            "symbol.1.byte_length=12\n"
            "symbol.1.value=\"app/main.era\"\n"
            "symbol.2.byte_length=13\n"
            "symbol.2.value=\"a\\\"\\\\\\b\\f\\n\\r\\t\\u0000\\u001f/\xC3\xA9\"\n"
            "function.0.name_sym_idx=0\n"
            "function.0.arity=0\n"
            "function.0.return_kind=0\n"
            "function.0.reserved=0\n"
            "function.0.register_count=0\n"
            "function.0.reserved2=0\n"
            "function.0.code_offset=0\n"
            "function.0.code_length=2\n"
            "function.0.reserved3=0\n"
            "instruction.0.op=0\n"
            "instruction.0.aux=0\n"
            "instruction.0.a=0\n"
            "instruction.0.b=0\n"
            "instruction.0.c=0\n"
            "instruction.1.op=9\n"
            "instruction.1.aux=0\n"
            "instruction.1.a=0\n"
            "instruction.1.b=0\n"
            "instruction.1.c=0\n"
            "type_count=0\n"
            "signature_count=0\n"
            "exception_handler_count=0\n"
            "source_file_count=1\n"
            "source_file.0.path_sym_idx=1\n"
            "source_file.0.line_count=10\n"
            "line_table_count=1\n"
            "line_table.0.func_index=0\n"
            "line_table.0.entry_count=2\n"
            "line_table.0.entry.0.ip_offset=0\n"
            "line_table.0.entry.0.source_index=0\n"
            "line_table.0.entry.0.line=2\n"
            "line_table.0.entry.1.ip_offset=1\n"
            "line_table.0.entry.1.source_index=0\n"
            "line_table.0.entry.1.line=3\n";

        TEST_CHECK(n == strlen(expected) && memcmp(got, expected, n) == 0, "v1.6 canonical dump matches DUMP_FORMAT.md byte-for-byte");
    }

    era_erab_module_free(&mod);
    bbuf_free(&b);
    remove(erab_path);
    remove(dump_path);

    /* Also verify raw IEEE-754 bit-pattern dumping for -0.0 (f64), int64, and 1.5f (f32). */
    ByteBuf b13;
    bbuf_init(&b13);
    bbuf_header(&b13, 1u, 3u, 0u, -1, 0u, 3u, 0u, 0u);
    bbuf_const_num(&b13, -0.0);           /* 0x8000000000000000 = 9223372036854775808 */
    bbuf_const_i64(&b13, -9000000000000LL);
    bbuf_const_f32(&b13, 1.5f);           /* 0x3FC00000 = 1069547520 */
    bbuf_u32(&b13, 0u);                   /* types */
    bbuf_u32(&b13, 0u);                   /* sigs */

    EraErabModule mod13;
    TEST_CHECK(parse_and_validate(&b13, NULL, &mod13), "v1.3 constant dump module valid");
    FILE *dfp13 = fopen(dump_path, "wb");
    TEST_CHECK(dfp13 != NULL, "open v1.3 dump file");
    if (dfp13 != NULL) {
        TEST_CHECK(era_erab_dump(&mod13, dfp13), "dump v1.3 constants");
        fclose(dfp13);
    }
    FILE *rfp13 = fopen(dump_path, "rb");
    TEST_CHECK(rfp13 != NULL, "reopen v1.3 dump file");
    if (rfp13 != NULL) {
        char got13[2048];
        size_t n13 = fread(got13, 1u, sizeof(got13) - 1u, rfp13);
        got13[n13] = '\0';
        fclose(rfp13);
        const char *expected13 =
            "header.magic=\"ERAB\"\n"
            "header.major_version=1\n"
            "header.minor_version=3\n"
            "header.flags=0\n"
            "header.entry_func_index=-1\n"
            "header.symbol_count=0\n"
            "header.constant_count=3\n"
            "header.function_count=0\n"
            "header.instruction_count=0\n"
            "constant.0.tag=1\n"
            "constant.0.number_bits=9223372036854775808\n"
            "constant.1.tag=3\n"
            "constant.1.int64=-9000000000000\n"
            "constant.2.tag=4\n"
            "constant.2.float32_bits=1069547520\n"
            "type_count=0\n"
            "signature_count=0\n";
        TEST_CHECK(n13 == strlen(expected13) && memcmp(got13, expected13, n13) == 0, "v1.3 float/int64 bits dump exact");
    }
    era_erab_module_free(&mod13);
    bbuf_free(&b13);
    remove(dump_path);
}

int main(void) {
    test_limits_defaults_and_bounds();
    test_all_valid_versions();
    test_reader_rejections();
    test_dump_exact_format_and_file_read();

    if (g_test_failures > 0) {
        fprintf(stderr, "test_erab_reader: %d failure(s) out of %d checks\n", g_test_failures, g_test_checks);
        return 1;
    }
    printf("test_erab_reader: all %d checks passed\n", g_test_checks);
    return 0;
}
