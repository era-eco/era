#ifndef ERA_TEST_BUILDER_H
#define ERA_TEST_BUILDER_H

#include "era/erab.h"

#include <inttypes.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int g_test_failures = 0;
static int g_test_checks = 0;

#define TEST_CHECK(cond, msg)                                                              \
    do {                                                                                   \
        g_test_checks++;                                                                   \
        if (!(cond)) {                                                                     \
            fprintf(stderr, "FAIL %s:%d: %s\n", __FILE__, __LINE__, (msg));                \
            g_test_failures++;                                                             \
        }                                                                                  \
    } while (0)

typedef struct ByteBuf {
    uint8_t *data;
    size_t   len;
    size_t   cap;
} ByteBuf;

static inline void bbuf_init(ByteBuf *b) {
    b->data = NULL;
    b->len = 0u;
    b->cap = 0u;
}

static inline void bbuf_free(ByteBuf *b) {
    free(b->data);
    b->data = NULL;
    b->len = 0u;
    b->cap = 0u;
}

static inline void bbuf_reserve(ByteBuf *b, size_t extra) {
    if (b->len + extra <= b->cap) {
        return;
    }
    size_t next = (b->cap == 0u) ? 256u : b->cap * 2u;
    while (next < b->len + extra) {
        next *= 2u;
    }
    uint8_t *grown = (uint8_t *)realloc(b->data, next);
    if (grown == NULL) {
        fprintf(stderr, "FATAL: out of memory in test builder\n");
        exit(2);
    }
    b->data = grown;
    b->cap = next;
}

static inline void bbuf_u8(ByteBuf *b, uint8_t v) {
    bbuf_reserve(b, 1u);
    b->data[b->len++] = v;
}

static inline void bbuf_bytes(ByteBuf *b, const void *src, size_t n) {
    if (n == 0u) return;
    bbuf_reserve(b, n);
    memcpy(b->data + b->len, src, n);
    b->len += n;
}

static inline void bbuf_u16(ByteBuf *b, uint16_t v) {
    bbuf_u8(b, (uint8_t)(v & 0xFFu));
    bbuf_u8(b, (uint8_t)((v >> 8) & 0xFFu));
}

static inline void bbuf_u32(ByteBuf *b, uint32_t v) {
    bbuf_u8(b, (uint8_t)(v & 0xFFu));
    bbuf_u8(b, (uint8_t)((v >> 8) & 0xFFu));
    bbuf_u8(b, (uint8_t)((v >> 16) & 0xFFu));
    bbuf_u8(b, (uint8_t)((v >> 24) & 0xFFu));
}

static inline void bbuf_i32(ByteBuf *b, int32_t v) {
    uint32_t u;
    memcpy(&u, &v, sizeof(u));
    bbuf_u32(b, u);
}

static inline void bbuf_u64(ByteBuf *b, uint64_t v) {
    bbuf_u32(b, (uint32_t)(v & 0xFFFFFFFFULL));
    bbuf_u32(b, (uint32_t)((v >> 32) & 0xFFFFFFFFULL));
}

static inline void bbuf_i64(ByteBuf *b, int64_t v) {
    uint64_t u;
    memcpy(&u, &v, sizeof(u));
    bbuf_u64(b, u);
}

static inline void bbuf_f64(ByteBuf *b, double v) {
    uint64_t u;
    memcpy(&u, &v, sizeof(u));
    bbuf_u64(b, u);
}

static inline void bbuf_f32(ByteBuf *b, float v) {
    uint32_t u;
    memcpy(&u, &v, sizeof(u));
    bbuf_u32(b, u);
}

static inline void bbuf_header(
    ByteBuf *b,
    uint16_t major,
    uint16_t minor,
    uint32_t flags,
    int32_t  entry_func_index,
    uint32_t sym_count,
    uint32_t const_count,
    uint32_t func_count,
    uint32_t instr_count)
{
    bbuf_bytes(b, "ERAB", 4u);
    bbuf_u16(b, major);
    bbuf_u16(b, minor);
    bbuf_u32(b, flags);
    bbuf_i32(b, entry_func_index);
    bbuf_u32(b, sym_count);
    bbuf_u32(b, const_count);
    bbuf_u32(b, func_count);
    bbuf_u32(b, instr_count);
}

static inline void bbuf_sym_raw(ByteBuf *b, const void *bytes, uint32_t len) {
    bbuf_u32(b, len);
    bbuf_bytes(b, bytes, (size_t)len);
}

static inline void bbuf_sym(ByteBuf *b, const char *s) {
    bbuf_sym_raw(b, s, (uint32_t)strlen(s));
}

static inline void bbuf_const_num(ByteBuf *b, double v) {
    bbuf_u8(b, (uint8_t)ERA_CONST_NUMBER);
    bbuf_f64(b, v);
}

static inline void bbuf_const_str(ByteBuf *b, uint32_t sym_idx) {
    bbuf_u8(b, (uint8_t)ERA_CONST_UTF8_STRING);
    bbuf_u32(b, sym_idx);
    bbuf_u32(b, 0u);
}

static inline void bbuf_const_i64(ByteBuf *b, int64_t v) {
    bbuf_u8(b, (uint8_t)ERA_CONST_INT64);
    bbuf_i64(b, v);
}

static inline void bbuf_const_f32(ByteBuf *b, float v) {
    bbuf_u8(b, (uint8_t)ERA_CONST_FLOAT32);
    bbuf_f32(b, v);
    bbuf_u32(b, 0u);
}

static inline void bbuf_func(
    ByteBuf *b,
    uint32_t name_sym_idx,
    uint16_t arity,
    uint8_t  return_kind,
    uint16_t register_count,
    uint32_t code_offset,
    uint32_t code_length)
{
    bbuf_u32(b, name_sym_idx);
    bbuf_u16(b, arity);
    bbuf_u8(b, return_kind);
    bbuf_u8(b, 0u); /* reserved */
    bbuf_u16(b, register_count);
    bbuf_u16(b, 0u); /* reserved2 */
    bbuf_u32(b, code_offset);
    bbuf_u32(b, code_length);
    bbuf_u32(b, 0u); /* reserved3 */
}

static inline void bbuf_instr(ByteBuf *b, uint8_t op, uint8_t aux, uint16_t a, uint16_t bv, uint16_t c) {
    bbuf_u8(b, op);
    bbuf_u8(b, aux);
    bbuf_u16(b, a);
    bbuf_u16(b, bv);
    bbuf_u16(b, c);
}

static inline bool has_diag_code(const EraValidationResult *res, const char *code) {
    for (uint32_t i = 0u; i < res->count; i++) {
        if (strcmp(res->diagnostics[i].code, code) == 0) {
            return true;
        }
    }
    return false;
}

static inline bool parse_and_validate(const ByteBuf *buf, const EraLoaderLimits *limits, EraErabModule *out_mod) {
    char err[256];
    if (!era_erab_deserialize(buf->data, buf->len, limits, out_mod, err, sizeof(err))) {
        return false;
    }
    EraValidationResult val;
    era_validation_result_init(&val);
    bool ok = era_erab_validate(out_mod, limits, &val);
    era_validation_result_free(&val);
    return ok;
}

#endif /* ERA_TEST_BUILDER_H */
