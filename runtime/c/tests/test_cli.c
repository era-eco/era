#include "era/erab.h"
#include "test_builder.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static bool write_file_bytes(const char *path, const uint8_t *data, size_t len) {
    FILE *fp = fopen(path, "wb");
    if (fp == NULL) return false;
    bool ok = (fwrite(data, 1u, len, fp) == len);
    fclose(fp);
    return ok;
}

static size_t read_file_text(const char *path, char *buf, size_t cap) {
    FILE *fp = fopen(path, "rb");
    if (fp == NULL) return 0u;
    size_t n = fread(buf, 1u, cap - 1u, fp);
    buf[n] = '\0';
    fclose(fp);
    return n;
}

static size_t count_newlines(const char *s, size_t len) {
    size_t count = 0u;
    for (size_t i = 0u; i < len; i++) {
        if (s[i] == '\n') count++;
    }
    return count;
}

int main(int argc, char **argv) {
    if (argc != 2) {
        fprintf(stderr, "usage: test_cli <path-to-era-c>\n");
        return 2;
    }
    const char *era_c = argv[1];

    const char *good_file = "test_cli_good.erab";
    const char *bad_file  = "test_cli_bad.erab";
    const char *out_file  = "test_cli_stdout.txt";
    const char *err_file  = "test_cli_stderr.txt";

    /* Build valid v1.0 module */
    ByteBuf good;
    bbuf_init(&good);
    bbuf_header(&good, 1u, 0u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&good, "main");
    bbuf_func(&good, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&good, ERA_OP_HALT, 0u, 0u, 0u, 0u);
    TEST_CHECK(write_file_bytes(good_file, good.data, good.len), "write good fixture");
    bbuf_free(&good);

    /* Build invalid v1.0 module (missing terminator) */
    ByteBuf bad;
    bbuf_init(&bad);
    bbuf_header(&bad, 1u, 0u, 0u, 0, 1u, 0u, 1u, 1u);
    bbuf_sym(&bad, "main");
    bbuf_func(&bad, 0u, 0u, ERA_RET_VOID, 0u, 0u, 1u);
    bbuf_instr(&bad, ERA_OP_NOP, 0u, 0u, 0u, 0u);
    TEST_CHECK(write_file_bytes(bad_file, bad.data, bad.len), "write bad fixture");
    bbuf_free(&bad);

    char cmd[4096];
    char out_buf[4096];
    char err_buf[4096];

    /* 1. era-c validate good -> exit 0, empty stdout and stderr */
    snprintf(cmd, sizeof(cmd), "\"%s\" validate \"%s\" > \"%s\" 2> \"%s\"", era_c, good_file, out_file, err_file);
    int rc = system(cmd);
    TEST_CHECK(rc == 0, "era-c validate good exits 0");
    TEST_CHECK(read_file_text(out_file, out_buf, sizeof(out_buf)) == 0u, "validate good empty stdout");
    TEST_CHECK(read_file_text(err_file, err_buf, sizeof(err_buf)) == 0u, "validate good empty stderr");

    /* 2. era-c validate bad -> non-zero exit, empty stdout, 1 error line on stderr */
    snprintf(cmd, sizeof(cmd), "\"%s\" validate \"%s\" > \"%s\" 2> \"%s\"", era_c, bad_file, out_file, err_file);
    rc = system(cmd);
    TEST_CHECK(rc != 0, "era-c validate bad exits non-zero");
    TEST_CHECK(read_file_text(out_file, out_buf, sizeof(out_buf)) == 0u, "validate bad empty stdout");
    size_t err_len = read_file_text(err_file, err_buf, sizeof(err_buf));
    TEST_CHECK(err_len > 0u && count_newlines(err_buf, err_len) == 1u, "validate bad prints exactly 1 error line");

    /* 3. era-c dump good -> exit 0, exact dump format, empty stderr */
    snprintf(cmd, sizeof(cmd), "\"%s\" dump \"%s\" > \"%s\" 2> \"%s\"", era_c, good_file, out_file, err_file);
    rc = system(cmd);
    TEST_CHECK(rc == 0, "era-c dump good exits 0");
    size_t out_len = read_file_text(out_file, out_buf, sizeof(out_buf));
    TEST_CHECK(read_file_text(err_file, err_buf, sizeof(err_buf)) == 0u, "dump good empty stderr");
    const char *expected_dump =
        "header.magic=\"ERAB\"\n"
        "header.major_version=1\n"
        "header.minor_version=0\n"
        "header.flags=0\n"
        "header.entry_func_index=0\n"
        "header.symbol_count=1\n"
        "header.constant_count=0\n"
        "header.function_count=1\n"
        "header.instruction_count=1\n"
        "symbol.0.byte_length=4\n"
        "symbol.0.value=\"main\"\n"
        "function.0.name_sym_idx=0\n"
        "function.0.arity=0\n"
        "function.0.return_kind=0\n"
        "function.0.reserved=0\n"
        "function.0.register_count=0\n"
        "function.0.reserved2=0\n"
        "function.0.code_offset=0\n"
        "function.0.code_length=1\n"
        "function.0.reserved3=0\n"
        "instruction.0.op=11\n"
        "instruction.0.aux=0\n"
        "instruction.0.a=0\n"
        "instruction.0.b=0\n"
        "instruction.0.c=0\n";
    TEST_CHECK(out_len == strlen(expected_dump) && memcmp(out_buf, expected_dump, out_len) == 0, "era-c dump matches DUMP_FORMAT.md example");

    /* 4. era-c dump bad -> non-zero exit, empty stdout, 1 error line on stderr */
    snprintf(cmd, sizeof(cmd), "\"%s\" dump \"%s\" > \"%s\" 2> \"%s\"", era_c, bad_file, out_file, err_file);
    rc = system(cmd);
    TEST_CHECK(rc != 0, "era-c dump bad exits non-zero");
    TEST_CHECK(read_file_text(out_file, out_buf, sizeof(out_buf)) == 0u, "dump bad empty stdout");
    err_len = read_file_text(err_file, err_buf, sizeof(err_buf));
    TEST_CHECK(err_len > 0u && count_newlines(err_buf, err_len) == 1u, "dump bad prints exactly 1 error line");

    remove(good_file);
    remove(bad_file);
    remove(out_file);
    remove(err_file);

    if (g_test_failures > 0) {
        fprintf(stderr, "test_cli: %d failure(s) out of %d checks\n", g_test_failures, g_test_checks);
        return 1;
    }
    printf("test_cli: all %d checks passed\n", g_test_checks);
    return 0;
}
