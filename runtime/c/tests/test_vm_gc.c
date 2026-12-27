#include "era/era_nebula.h"
#include "era/erab.h"
#include "era/gc.h"
#include "era/vm.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

extern const EraNebulaDescriptor *era_nebula_entry(void);

static int g_failures = 0;

static void check(bool cond, const char *label) {
    if (!cond) {
        fprintf(stderr, "FAIL: %s\n", label);
        g_failures++;
    }
}

static bool is_lower_hex_str(const char *s, size_t expected_len) {
    if (s == NULL || strlen(s) != expected_len) {
        return false;
    }
    for (size_t i = 0u; i < expected_len; i++) {
        char ch = s[i];
        bool ok = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f');
        if (!ok) {
            return false;
        }
    }
    return true;
}

static bool is_valid_uuid_v4(const char *s) {
    if (s == NULL || strlen(s) != 36u) {
        return false;
    }
    for (size_t i = 0u; i < 36u; i++) {
        if (i == 8u || i == 13u || i == 18u || i == 23u) {
            if (s[i] != '-') return false;
        } else if (i == 14u) {
            if (s[i] != '4') return false;
        } else if (i == 19u) {
            if (s[i] != '8' && s[i] != '9' && s[i] != 'a' && s[i] != 'b') return false;
        } else {
            char ch = s[i];
            bool ok = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f');
            if (!ok) return false;
        }
    }
    return true;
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

static uint16_t mb_add_num_const(ModBuilder *mb, double v) {
    uint32_t idx = mb->mod.constant_count;
    EraConstantEntry *grown = (EraConstantEntry *)realloc(
        mb->mod.constants,
        (size_t)(idx + 1u) * sizeof(EraConstantEntry));
    if (grown == NULL) {
        fprintf(stderr, "OOM in mb_add_num_const\n");
        abort();
    }
    mb->mod.constants = grown;
    mb->mod.constant_count = idx + 1u;
    memset(&mb->mod.constants[idx], 0, sizeof(EraConstantEntry));
    mb->mod.constants[idx].tag = (uint8_t)ERA_CONST_NUMBER;
    mb->mod.constants[idx].as.number_value = v;
    return (uint16_t)idx;
}

static uint16_t mb_add_i64_const(ModBuilder *mb, int64_t v) {
    uint32_t idx = mb->mod.constant_count;
    EraConstantEntry *grown = (EraConstantEntry *)realloc(
        mb->mod.constants,
        (size_t)(idx + 1u) * sizeof(EraConstantEntry));
    if (grown == NULL) {
        fprintf(stderr, "OOM in mb_add_i64_const\n");
        abort();
    }
    mb->mod.constants = grown;
    mb->mod.constant_count = idx + 1u;
    memset(&mb->mod.constants[idx], 0, sizeof(EraConstantEntry));
    mb->mod.constants[idx].tag = (uint8_t)ERA_CONST_INT64;
    mb->mod.constants[idx].as.int64_value = v;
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

static void test_io_syscalls(void) {
    /* Syscall 9: _io_write_byte writes raw bytes to stdout_file. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
        uint16_t k_a = mb_add_num_const(&mb, 65.0);
        uint16_t k_nl = mb_add_num_const(&mb, 10.0);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 0u, k_a, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 0u, 9u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 1u, k_nl, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 0u, 9u, 1u);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 2u);

        if (mb_validate(&mb, "io write_byte validates")) {
            FILE *out = tmpfile();
            check(out != NULL, "tmpfile for write_byte");
            if (out != NULL) {
                EraVmOptions opts = era_vm_options_default();
                opts.stdout_file = out;
                EraVmResult res;
                check(era_vm_execute(&mb.mod, &opts, &res), "io write_byte executes");
                char buf[64];
                size_t n = read_tmpfile_all(out, buf, sizeof(buf));
                check(n == 2u && buf[0] == 'A' && buf[1] == '\n', "io write_byte output matches A\\n");
                fclose(out);
            }
        }
        mb_free(&mb);
    }

    /* Syscalls 7 (_io_read_line) and 8 (_io_read_byte) against redirected stdin. */
    {
        const char *in_path = "test_vm_gc_stdin.tmp";
        FILE *fp = fopen(in_path, "wb");
        check(fp != NULL, "create temp stdin file");
        if (fp != NULL) {
            static const char kInput[] = "hello\r\nX";
            check(fwrite(kInput, 1u, sizeof(kInput) - 1u, fp) == sizeof(kInput) - 1u, "write temp stdin file");
            fclose(fp);

            FILE *reopened = freopen(in_path, "rb", stdin);
            check(reopened != NULL, "freopen stdin to temp file");
            if (reopened != NULL) {
                ModBuilder mb;
                mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
                mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 0u, 0u, 7u, 0u); /* read_line -> "hello" */
                mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 0u, 0u, 0u);
                mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 0u, 1u, 8u, 0u); /* read_byte -> 88 ('X') */
                mb_emit(&mb, (uint8_t)ERA_OP_PRINT, 0u, 1u, 0u, 0u);
                mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 0u, 2u, 8u, 0u); /* read_byte -> -1 (EOF) */
                mb_emit(&mb, (uint8_t)ERA_OP_PRINT, 0u, 2u, 0u, 0u);
                mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 0u, 3u, 7u, 0u); /* read_line -> null (EOF) */
                mb_emit(&mb, (uint8_t)ERA_OP_PRINT_OBJ, 0u, 3u, 0u, 0u);
                mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
                mb_finish_main(&mb, 4u);

                if (mb_validate(&mb, "io read_line/read_byte validates")) {
                    FILE *out = tmpfile();
                    check(out != NULL, "tmpfile for io read test");
                    if (out != NULL) {
                        EraVmOptions opts = era_vm_options_default();
                        opts.stdout_file = out;
                        EraVmResult res;
                        check(era_vm_execute(&mb.mod, &opts, &res), "io read_line/read_byte executes");
                        char buf[256];
                        read_tmpfile_all(out, buf, sizeof(buf));
                        check(strcmp(buf, "hello\n88\n-1\nnull\n") == 0,
                              "io read_line/read_byte matches expected output");
                        fclose(out);
                    }
                }
                mb_free(&mb);
            }
            remove(in_path);
        }
    }
}

static void test_sec_syscalls(void) {
    static const char kExpectedSha512Abc[] =
        "ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a"
        "2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f";
    static const char kExpectedHmacRfc4231[] =
        "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843";

    ModBuilder mb;
    mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
    uint16_t k_abc = mb_add_str_const(&mb, "abc");
    uint16_t k_key = mb_add_str_const(&mb, "Jefe");
    uint16_t k_data = mb_add_str_const(&mb, "what do ya want for nothing?");

    /* 69: _sec_sha512("abc") */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 0u, k_abc, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 1u, 69u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 1u, 0u, 0u);

    /* 70: _sec_hmac_sha256("Jefe", "what do ya want for nothing?") */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 2u, k_key, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 3u, k_data, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 2u, 4u, 70u, 2u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 4u, 0u, 0u);

    /* 73: _sec_uuid_v4() */
    mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 0u, 5u, 73u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 5u, 0u, 0u);

    /* 74: _sec_random_hex(16) */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADI32, 0u, 6u, 0u, 16u);
    mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 7u, 74u, 6u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 7u, 0u, 0u);

    /* 74: _sec_random_hex(0) */
    mb_emit(&mb, (uint8_t)ERA_OP_LOADI32, 0u, 8u, 0u, 0u);
    mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 9u, 74u, 8u);
    mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 9u, 0u, 0u);

    mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
    mb_finish_main(&mb, 10u);

    if (mb_validate(&mb, "sec syscalls module validates")) {
        FILE *out = tmpfile();
        check(out != NULL, "tmpfile for sec syscalls");
        if (out != NULL) {
            EraVmOptions opts = era_vm_options_default();
            opts.stdout_file = out;
            EraVmResult res;
            check(era_vm_execute(&mb.mod, &opts, &res), "sec syscalls execute cleanly");
            if (!res.ok) {
                fprintf(stderr, "sec syscalls error: %s\n", res.error_message);
            }

            char buf[1024];
            read_tmpfile_all(out, buf, sizeof(buf));
            char *lines[8];
            size_t line_count = split_lines(buf, lines, 8u);
            check(line_count == 5u, "sec syscalls produced 5 lines");
            if (line_count == 5u) {
                check(strcmp(lines[0], kExpectedSha512Abc) == 0, "sec_sha512(\"abc\") matches FIPS 180-4");
                check(strcmp(lines[1], kExpectedHmacRfc4231) == 0, "sec_hmac_sha256 matches RFC 4231 vector #2");
                check(is_valid_uuid_v4(lines[2]), "sec_uuid_v4 format, version 4, variant 8/9/a/b");
                check(is_lower_hex_str(lines[3], 32u), "sec_random_hex(16) -> 32 lowercase hex chars");
                check(strcmp(lines[4], "") == 0, "sec_random_hex(0) -> empty string");
            }
            fclose(out);
        }
    }
    mb_free(&mb);

    /* Negative count must fail cleanly. */
    {
        ModBuilder neg;
        mb_init(&neg, ERA_ERAB_V15_MINOR_VERSION);
        mb_emit(&neg, (uint8_t)ERA_OP_LOADI32, 0u, 0u, 0xFFFFu, 0xFFFFu); /* -1 */
        mb_emit(&neg, (uint8_t)ERA_OP_SYSCALL, 1u, 1u, 74u, 0u);
        mb_emit(&neg, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&neg, 2u);
        if (mb_validate(&neg, "sec_random_hex(-1) module validates")) {
            EraVmOptions opts = era_vm_options_default();
            EraVmResult res;
            check(!era_vm_execute(&neg.mod, &opts, &res) && !res.ok, "sec_random_hex(-1) fails cleanly");
        }
        mb_free(&neg);
    }
}

static void expect_nebula_no_host_error(const ModBuilder *mb, const char *label) {
    if (!mb_validate(mb, label)) {
        return;
    }
    EraVmOptions opts = era_vm_options_default();
    check(opts.nebula_host == NULL, "default nebula_host is NULL");
    EraVmResult res;
    bool ok = era_vm_execute(&mb->mod, &opts, &res);
    check(!ok && !res.ok, label);
    check(strstr(res.error_message, "No native Nebula host") != NULL,
          "no-host error mentions missing native Nebula host");
}

static void test_nebula_syscalls_without_host(void) {
    /* 84: _nebula_available returns false when nebula_host == NULL. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
        uint16_t k_name = mb_add_str_const(&mb, "echo_native");
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 0u, k_name, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 1u, 84u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 1u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 2u);
        if (mb_validate(&mb, "nebula_available no-host validates")) {
            FILE *out = tmpfile();
            check(out != NULL, "tmpfile for nebula_available no-host");
            if (out != NULL) {
                EraVmOptions opts = era_vm_options_default();
                opts.stdout_file = out;
                EraVmResult res;
                check(era_vm_execute(&mb.mod, &opts, &res), "nebula_available no-host succeeds");
                char buf[64];
                read_tmpfile_all(out, buf, sizeof(buf));
                check(strcmp(buf, "false\n") == 0, "nebula_available returns false without host");
                fclose(out);
            }
        }
        mb_free(&mb);
    }

    /* 79: _nebula_open */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
        uint16_t k_name = mb_add_str_const(&mb, "echo_native");
        uint16_t k_cfg = mb_add_str_const(&mb, "{}");
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 0u, k_name, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 1u, k_cfg, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 2u, 2u, 79u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 3u);
        expect_nebula_no_host_error(&mb, "nebula_open without host reports clean error");
        mb_free(&mb);
    }

    /* 80: _nebula_call */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
        uint16_t k_h = mb_add_i64_const(&mb, 1);
        uint16_t k_op = mb_add_str_const(&mb, "ping");
        uint16_t k_args = mb_add_str_const(&mb, "");
        mb_emit(&mb, (uint8_t)ERA_OP_LOADI64, 0u, 0u, k_h, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 1u, k_op, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 2u, k_args, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 3u, 3u, 80u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 4u);
        expect_nebula_no_host_error(&mb, "nebula_call without host reports clean error");
        mb_free(&mb);
    }

    /* 81: _nebula_call_bin */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
        uint16_t k_h = mb_add_i64_const(&mb, 1);
        uint16_t k_op = mb_add_str_const(&mb, "sum_f64_tensor");
        uint16_t k_meta = mb_add_str_const(&mb, "");
        mb_emit(&mb, (uint8_t)ERA_OP_LOADI64, 0u, 0u, k_h, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 1u, k_op, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_NEWLIST, (uint8_t)ERA_VAL_NUMBER, 2u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 3u, k_meta, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 4u, 4u, 81u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 5u);
        expect_nebula_no_host_error(&mb, "nebula_call_bin without host reports clean error");
        mb_free(&mb);
    }

    /* 82: _nebula_close */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
        uint16_t k_h = mb_add_i64_const(&mb, 1);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADI64, 0u, 0u, k_h, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 0u, 82u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 1u);
        expect_nebula_no_host_error(&mb, "nebula_close without host reports clean error");
        mb_free(&mb);
    }

    /* 83: _nebula_info */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
        uint16_t k_name = mb_add_str_const(&mb, "echo_native");
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 0u, k_name, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 1u, 83u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 2u);
        expect_nebula_no_host_error(&mb, "nebula_info without host reports clean error");
        mb_free(&mb);
    }
}

static void test_nebula_syscalls_with_echo_native(void) {
    EraNebulaHost *host = era_nebula_host_create(NULL);
    check(host != NULL, "create nebula host for VM test");
    if (host == NULL) {
        return;
    }
    check(era_nebula_register(host, era_nebula_entry()) == ERA_NEBULA_OK, "register echo_native");

    /* End-to-end 84 -> 83 -> 79 -> 80 (ping & echo_text) -> 81 (sum_f64_tensor) -> 82 */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
        uint16_t k_echo = mb_add_str_const(&mb, "echo_native");
        uint16_t k_missing = mb_add_str_const(&mb, "missing_mod");
        uint16_t k_cfg = mb_add_str_const(&mb, "{}");
        uint16_t k_ping = mb_add_str_const(&mb, "ping");
        uint16_t k_empty = mb_add_str_const(&mb, "");
        uint16_t k_echo_text = mb_add_str_const(&mb, "echo_text");
        uint16_t k_hello = mb_add_str_const(&mb, "hello nebula");
        uint16_t k_sum = mb_add_str_const(&mb, "sum_f64_tensor");
        uint16_t k_1_5 = mb_add_num_const(&mb, 1.5);
        uint16_t k_2_5 = mb_add_num_const(&mb, 2.5);
        uint16_t k_6_0 = mb_add_num_const(&mb, 6.0);
        uint16_t k_zero = mb_add_num_const(&mb, 0.0);

        /* 84: available("echo_native") -> r15 */
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 0u, k_echo, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 15u, 84u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 15u, 0u, 0u);

        /* 84: available("missing_mod") -> r17 */
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 1u, k_missing, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 17u, 84u, 1u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_BOOL, 0u, 17u, 0u, 0u);

        /* 83: info("echo_native") -> r16 */
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 16u, 83u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 16u, 0u, 0u);

        /* 79: open("echo_native", "{}") -> r18 (i64 handle) */
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 2u, k_echo, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 3u, k_cfg, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 2u, 18u, 79u, 2u);

        /* 80: call(r18, "ping", "") -> r19 */
        mb_emit(&mb, (uint8_t)ERA_OP_MOVE, 0u, 4u, 18u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 5u, k_ping, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 6u, k_empty, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 3u, 19u, 80u, 4u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 19u, 0u, 0u);

        /* 80: call(r18, "echo_text", "hello nebula") -> r20 */
        mb_emit(&mb, (uint8_t)ERA_OP_MOVE, 0u, 7u, 18u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 8u, k_echo_text, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 9u, k_hello, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 3u, 20u, 80u, 7u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT_STR, 0u, 20u, 0u, 0u);

        /* 81: call_bin(r18, "sum_f64_tensor", [1.5, 2.5, 6.0], "") -> r21 */
        mb_emit(&mb, (uint8_t)ERA_OP_MOVE, 0u, 10u, 18u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 11u, k_sum, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_NEWLIST, (uint8_t)ERA_VAL_NUMBER, 12u, 0u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 24u, k_1_5, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTADD, (uint8_t)ERA_VAL_NUMBER, 12u, 24u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 24u, k_2_5, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTADD, (uint8_t)ERA_VAL_NUMBER, 12u, 24u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 24u, k_6_0, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTADD, (uint8_t)ERA_VAL_NUMBER, 12u, 24u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 13u, k_empty, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 4u, 21u, 81u, 10u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADK, 0u, 22u, k_zero, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LISTGET, (uint8_t)ERA_VAL_NUMBER, 23u, 21u, 22u);
        mb_emit(&mb, (uint8_t)ERA_OP_PRINT, 0u, 23u, 0u, 0u);

        /* 82: close(r18) */
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 0u, 82u, 18u);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 25u);

        if (mb_validate(&mb, "nebula echo_native module validates")) {
            FILE *out = tmpfile();
            check(out != NULL, "tmpfile for nebula echo_native test");
            if (out != NULL) {
                EraVmOptions opts = era_vm_options_default();
                opts.nebula_host = host;
                opts.gc_stress = true;
                opts.verify_heap = true;
                opts.stdout_file = out;
                EraVmResult res;
                check(era_vm_execute(&mb.mod, &opts, &res), "nebula echo_native executes cleanly");
                if (!res.ok) {
                    fprintf(stderr, "nebula echo_native error: %s\n", res.error_message);
                }

                char buf[1024];
                read_tmpfile_all(out, buf, sizeof(buf));
                char *lines[10];
                size_t line_count = split_lines(buf, lines, 10u);
                check(line_count == 6u, "nebula echo_native produced 6 output lines");
                if (line_count == 6u) {
                    check(strcmp(lines[0], "true") == 0, "nebula_available(echo_native) == true");
                    check(strcmp(lines[1], "false") == 0, "nebula_available(missing_mod) == false");
                    check(strstr(lines[2], "\"name\":\"echo_native\"") != NULL, "nebula_info contains name");
                    check(strstr(lines[2], "\"abi\":\"nebula-abi-1\"") != NULL, "nebula_info contains abi tag");
                    check(strstr(lines[2], "\"ping\"") != NULL, "nebula_info lists ping");
                    check(strstr(lines[2], "\"sum_f64_tensor\"") != NULL, "nebula_info lists sum_f64_tensor");
                    check(strcmp(lines[3], "pong") == 0, "nebula_call(ping) == pong");
                    check(strcmp(lines[4], "hello nebula") == 0, "nebula_call(echo_text) round-trips string");
                    check(strcmp(lines[5], "10") == 0, "nebula_call_bin(sum_f64_tensor) == 10");
                }
                fclose(out);
            }
        }
        mb_free(&mb);
    }

    /* Use-after-close on an instance handle must report a clean Nebula error. */
    {
        ModBuilder mb;
        mb_init(&mb, ERA_ERAB_V15_MINOR_VERSION);
        uint16_t k_echo = mb_add_str_const(&mb, "echo_native");
        uint16_t k_cfg = mb_add_str_const(&mb, "{}");
        uint16_t k_ping = mb_add_str_const(&mb, "ping");
        uint16_t k_empty = mb_add_str_const(&mb, "");

        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 0u, k_echo, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 1u, k_cfg, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 2u, 2u, 79u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 1u, 0u, 82u, 2u);
        mb_emit(&mb, (uint8_t)ERA_OP_MOVE, 0u, 3u, 2u, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 4u, k_ping, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_LOADS, 0u, 5u, k_empty, 0u);
        mb_emit(&mb, (uint8_t)ERA_OP_SYSCALL, 3u, 6u, 80u, 3u);
        mb_emit(&mb, (uint8_t)ERA_OP_HALT, 0u, 0u, 0u, 0u);
        mb_finish_main(&mb, 7u);

        if (mb_validate(&mb, "nebula use-after-close module validates")) {
            EraVmOptions opts = era_vm_options_default();
            opts.nebula_host = host;
            EraVmResult res;
            check(!era_vm_execute(&mb.mod, &opts, &res) && !res.ok,
                  "nebula_call after close fails cleanly");
        }
        mb_free(&mb);
    }

    EraNebulaExternalStats stats = era_nebula_get_external_stats(host);
    check(stats.active_external_bytes == 0u, "external bytes return to 0 after VM nebula tests");
    era_nebula_host_destroy(host);
}

int main(void) {
    test_gc_collect_and_verify();
    test_vm_arithmetic_and_istype();
    test_sec_syscalls();
    test_nebula_syscalls_without_host();
    test_nebula_syscalls_with_echo_native();
    test_io_syscalls();
    if (g_failures > 0) {
        fprintf(stderr, "test_vm_gc: %d failure(s)\n", g_failures);
        return 1;
    }
    printf("test_vm_gc: all tests passed\n");
    return 0;
}
