/*
 * num.numpy: native C11 OpenBLAS / LAPACKE provider for ERA (nebula-abi-1).
 *
 * Exported functions:
 *   - dot(tensor, [meta]) -> f64 (cblas_ddot over concatenated [a, b])
 *   - scale(tensor, meta) -> 1D float64 tensor (cblas_dscal with meta "scale")
 *   - stats(tensor, [meta]) -> 6-element float64 tensor [n, sum, mean, min, max, variance]
 *   - matmul(tensor, meta) -> 1D float64 tensor (cblas_dgemm with meta "m", "k", "n")
 *   - solve(tensor, meta) -> 1D float64 tensor (LAPACKE_dgesv with meta "n", optional "nrhs")
 */

#include "num_numpy.h"

#include <cblas.h>
#include <lapacke.h>

#include <errno.h>
#include <limits.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>

typedef struct ReadF64Tensor {
    const double *ptr;
    size_t        count;
    double       *temp_copy;
} ReadF64Tensor;

typedef struct OwnedF64Tensor {
    EraDLManagedTensor managed;
    int64_t            shape[1];
    double            *data;
} OwnedF64Tensor;

typedef enum JsonFindStatus {
    JSON_FIND_NOT_FOUND = 0,
    JSON_FIND_FOUND     = 1,
    JSON_FIND_INVALID   = 2
} JsonFindStatus;

static void release_f64_tensor(ReadF64Tensor *rt) {
    if (rt == NULL) {
        return;
    }
    free(rt->temp_copy);
    rt->temp_copy = NULL;
    rt->ptr = NULL;
    rt->count = 0u;
}

static EraNebulaStatus validate_and_read_f64_tensor(
    const EraNebulaHostApi *host,
    void *host_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    const char *op_name,
    ReadF64Tensor *out) {
    out->ptr = NULL;
    out->count = 0u;
    out->temp_copy = NULL;

    if (arg_count < 1u || args[0].kind != ERA_NEBULA_VAL_TENSOR || args[0].as.tensor == NULL) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "num.numpy expects a DLManagedTensor argument");
        return ERA_NEBULA_ERR_TYPE;
    }

    const EraDLTensor *t = &args[0].as.tensor->dl_tensor;
    EraDLStatus dl_st = era_dl_tensor_validate(t, true);
    if (dl_st != ERA_DL_OK) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, era_dl_status_str(dl_st));
        return ERA_NEBULA_ERR_TYPE;
    }
    if (t->device.device_type != ERA_DL_CPU) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "num.numpy requires a CPU tensor");
        return ERA_NEBULA_ERR_TYPE;
    }
    if (t->dtype.code != (uint8_t)ERA_DL_FLOAT || t->dtype.bits != 64u || t->dtype.lanes != 1u) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "num.numpy requires float64 (lanes=1) dtype");
        return ERA_NEBULA_ERR_TYPE;
    }

    size_t count = 0u;
    dl_st = era_dl_tensor_element_count(t, &count);
    if (dl_st != ERA_DL_OK) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, era_dl_status_str(dl_st));
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    out->count = count;

    if (count == 0u) {
        return ERA_NEBULA_OK;
    }

    const uint8_t *base = (const uint8_t *)t->data + (size_t)t->byte_offset;
    if (((uintptr_t)base % _Alignof(double)) == 0u) {
        out->ptr = (const double *)(const void *)base;
        return ERA_NEBULA_OK;
    }

    if (count > SIZE_MAX / sizeof(double)) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, op_name);
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    size_t bytes = count * sizeof(double);
    double *copy = (double *)malloc(bytes);
    if (copy == NULL) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory copying unaligned tensor");
        return ERA_NEBULA_ERR_OUT_OF_MEMORY;
    }
    memcpy(copy, base, bytes);
    out->ptr = copy;
    out->temp_copy = copy;
    return ERA_NEBULA_OK;
}

static void owned_f64_tensor_deleter(EraDLManagedTensor *self) {
    if (self == NULL) {
        return;
    }
    OwnedF64Tensor *wrap = (OwnedF64Tensor *)self->manager_ctx;
    if (wrap != NULL) {
        free(wrap->data);
        wrap->data = NULL;
        free(wrap);
    }
}

static EraNebulaStatus owned_f64_tensor_alloc(
    const EraNebulaHostApi *host,
    void *host_ctx,
    size_t count,
    OwnedF64Tensor **out_wrap,
    size_t *out_external_bytes) {
    *out_wrap = NULL;
    *out_external_bytes = 0u;

    if (count > (size_t)INT64_MAX || (count > 0u && count > SIZE_MAX / sizeof(double))) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "output tensor size overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    OwnedF64Tensor *wrap = (OwnedF64Tensor *)malloc(sizeof(OwnedF64Tensor));
    if (wrap == NULL) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory allocating output tensor wrapper");
        return ERA_NEBULA_ERR_OUT_OF_MEMORY;
    }
    memset(wrap, 0, sizeof(*wrap));

    size_t external_bytes = 0u;
    if (count > 0u) {
        external_bytes = count * sizeof(double);
        wrap->data = (double *)malloc(external_bytes);
        if (wrap->data == NULL) {
            free(wrap);
            host->set_error(host_ctx, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory allocating output tensor data");
            return ERA_NEBULA_ERR_OUT_OF_MEMORY;
        }
    }

    wrap->shape[0] = (int64_t)count;
    wrap->managed.dl_tensor.data = wrap->data;
    wrap->managed.dl_tensor.device.device_type = ERA_DL_CPU;
    wrap->managed.dl_tensor.device.device_id = 0;
    wrap->managed.dl_tensor.ndim = 1;
    wrap->managed.dl_tensor.dtype = era_dl_dtype_make((uint8_t)ERA_DL_FLOAT, 64u, 1u);
    wrap->managed.dl_tensor.shape = wrap->shape;
    wrap->managed.dl_tensor.strides = NULL;
    wrap->managed.dl_tensor.byte_offset = 0u;
    wrap->managed.manager_ctx = wrap;
    wrap->managed.deleter = owned_f64_tensor_deleter;

    *out_wrap = wrap;
    *out_external_bytes = external_bytes;
    return ERA_NEBULA_OK;
}

static EraNebulaStatus owned_f64_tensor_commit(
    const EraNebulaHostApi *host,
    void *host_ctx,
    OwnedF64Tensor *wrap,
    size_t external_bytes,
    EraNebulaVal *out_result) {
    EraNebulaStatus st = host->take_tensor(host_ctx, &wrap->managed, external_bytes, out_result);
    if (st != ERA_NEBULA_OK) {
        owned_f64_tensor_deleter(&wrap->managed);
        return st;
    }
    return ERA_NEBULA_OK;
}

static bool is_json_ws(char ch) {
    return ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n';
}

static bool is_ascii_digit(char ch) {
    return ch >= '0' && ch <= '9';
}

static void skip_json_ws(const char **cursor, const char *end) {
    const char *p = *cursor;
    while (p < end && is_json_ws(*p)) {
        p++;
    }
    *cursor = p;
}

static bool skip_json_string(const char **cursor, const char *end) {
    const char *p = *cursor;
    if (p >= end || *p != '"') {
        return false;
    }
    p++;
    while (p < end) {
        unsigned char c = (unsigned char)*p++;
        if (c == '"') {
            *cursor = p;
            return true;
        }
        if (c == '\\') {
            if (p >= end) {
                return false;
            }
            char esc = *p++;
            if (esc == 'u') {
                if ((size_t)(end - p) < 4u) {
                    return false;
                }
                p += 4;
            }
        } else if (c < 0x20u) {
            return false;
        }
    }
    return false;
}

static bool skip_json_value(const char **cursor, const char *end) {
    const char *p = *cursor;
    skip_json_ws(&p, end);
    if (p >= end) {
        return false;
    }

    if (*p == '"') {
        if (!skip_json_string(&p, end)) {
            return false;
        }
        *cursor = p;
        return true;
    }

    if (*p == '{' || *p == '[') {
        size_t depth = 1u;
        p++;
        while (p < end && depth > 0u) {
            char ch = *p;
            if (ch == '"') {
                if (!skip_json_string(&p, end)) {
                    return false;
                }
                continue;
            }
            if (ch == '{' || ch == '[') {
                depth++;
            } else if (ch == '}' || ch == ']') {
                depth--;
            }
            p++;
        }
        if (depth != 0u) {
            return false;
        }
        *cursor = p;
        return true;
    }

    while (p < end && !is_json_ws(*p) && *p != ',' && *p != '}' && *p != ']') {
        p++;
    }
    if (p == *cursor) {
        return false;
    }
    *cursor = p;
    return true;
}

static JsonFindStatus json_find_value(
    const char *json,
    size_t len,
    const char *key,
    const char **out_start,
    const char **out_end) {
    if (json == NULL || key == NULL) {
        return JSON_FIND_INVALID;
    }
    size_t key_len = strlen(key);
    const char *p = json;
    const char *end = json + len;

    skip_json_ws(&p, end);
    if (p >= end || *p != '{') {
        return JSON_FIND_INVALID;
    }
    p++;
    skip_json_ws(&p, end);
    if (p < end && *p == '}') {
        return JSON_FIND_NOT_FOUND;
    }

    while (p < end) {
        skip_json_ws(&p, end);
        if (p >= end || *p != '"') {
            return JSON_FIND_INVALID;
        }
        const char *k_start = p + 1;
        if (!skip_json_string(&p, end)) {
            return JSON_FIND_INVALID;
        }
        const char *k_end = p - 1;
        bool has_escape = (memchr(k_start, '\\', (size_t)(k_end - k_start)) != NULL);
        bool key_match = (!has_escape && (size_t)(k_end - k_start) == key_len &&
                          memcmp(k_start, key, key_len) == 0);

        skip_json_ws(&p, end);
        if (p >= end || *p != ':') {
            return JSON_FIND_INVALID;
        }
        p++;
        skip_json_ws(&p, end);
        if (p >= end) {
            return JSON_FIND_INVALID;
        }

        const char *v_start = p;
        if (!skip_json_value(&p, end)) {
            return JSON_FIND_INVALID;
        }
        const char *v_end = p;

        if (key_match) {
            *out_start = v_start;
            *out_end = v_end;
            return JSON_FIND_FOUND;
        }

        skip_json_ws(&p, end);
        if (p >= end) {
            return JSON_FIND_INVALID;
        }
        if (*p == ',') {
            p++;
            continue;
        }
        if (*p == '}') {
            return JSON_FIND_NOT_FOUND;
        }
        return JSON_FIND_INVALID;
    }

    return JSON_FIND_INVALID;
}

static bool copy_token_cstr(
    const char *start,
    const char *end,
    char *stack_buf,
    size_t stack_cap,
    char **out_cstr,
    char **out_heap) {
    *out_cstr = NULL;
    *out_heap = NULL;
    if (end < start) {
        return false;
    }
    size_t nlen = (size_t)(end - start);
    if (nlen == 0u || nlen == SIZE_MAX) {
        return false;
    }
    if (nlen < stack_cap) {
        memcpy(stack_buf, start, nlen);
        stack_buf[nlen] = '\0';
        *out_cstr = stack_buf;
        return true;
    }
    char *heap = (char *)malloc(nlen + 1u);
    if (heap == NULL) {
        return false;
    }
    memcpy(heap, start, nlen);
    heap[nlen] = '\0';
    *out_cstr = heap;
    *out_heap = heap;
    return true;
}

static bool parse_strict_json_double_token(const char *start, const char *end, double *out) {
    const char *p = start;
    if (p >= end) {
        return false;
    }
    if (*p == '-') {
        p++;
        if (p >= end) {
            return false;
        }
    }
    if (*p == '0') {
        p++;
    } else if (*p >= '1' && *p <= '9') {
        while (p < end && is_ascii_digit(*p)) {
            p++;
        }
    } else {
        return false;
    }
    if (p < end && *p == '.') {
        p++;
        if (p >= end || !is_ascii_digit(*p)) {
            return false;
        }
        while (p < end && is_ascii_digit(*p)) {
            p++;
        }
    }
    if (p < end && (*p == 'e' || *p == 'E')) {
        p++;
        if (p < end && (*p == '+' || *p == '-')) {
            p++;
        }
        if (p >= end || !is_ascii_digit(*p)) {
            return false;
        }
        while (p < end && is_ascii_digit(*p)) {
            p++;
        }
    }
    if (p != end) {
        return false;
    }

    char stack_buf[128];
    char *cstr = NULL;
    char *heap_buf = NULL;
    if (!copy_token_cstr(start, end, stack_buf, sizeof(stack_buf), &cstr, &heap_buf)) {
        return false;
    }

    errno = 0;
    char *parse_end = NULL;
    double val = strtod(cstr, &parse_end);
    size_t nlen = (size_t)(end - start);
    bool ok = (parse_end == cstr + nlen) && isfinite(val) &&
              !(errno == ERANGE && fabs(val) >= HUGE_VAL);
    free(heap_buf);
    if (!ok) {
        return false;
    }
    *out = val;
    return true;
}

static bool parse_strict_json_int_token(const char *start, const char *end, int64_t *out) {
    const char *p = start;
    if (p >= end) {
        return false;
    }
    if (*p == '-') {
        p++;
        if (p >= end) {
            return false;
        }
    }
    if (*p == '0') {
        p++;
    } else if (*p >= '1' && *p <= '9') {
        while (p < end && is_ascii_digit(*p)) {
            p++;
        }
    } else {
        return false;
    }
    if (p != end) {
        return false;
    }

    char stack_buf[64];
    char *cstr = NULL;
    char *heap_buf = NULL;
    if (!copy_token_cstr(start, end, stack_buf, sizeof(stack_buf), &cstr, &heap_buf)) {
        return false;
    }

    errno = 0;
    char *parse_end = NULL;
    long long val = strtoll(cstr, &parse_end, 10);
    size_t nlen = (size_t)(end - start);
    bool ok = (parse_end == cstr + nlen) && (errno != ERANGE) &&
              (val >= (long long)INT64_MIN) && (val <= (long long)INT64_MAX);
    free(heap_buf);
    if (!ok) {
        return false;
    }
    *out = (int64_t)val;
    return true;
}

static bool parse_json_double(const char *json, size_t len, const char *key, double *out) {
    const char *v_start = NULL;
    const char *v_end = NULL;
    if (json_find_value(json, len, key, &v_start, &v_end) != JSON_FIND_FOUND) {
        return false;
    }
    return parse_strict_json_double_token(v_start, v_end, out);
}

static JsonFindStatus parse_json_int_status(const char *json, size_t len, const char *key, int64_t *out) {
    const char *v_start = NULL;
    const char *v_end = NULL;
    JsonFindStatus st = json_find_value(json, len, key, &v_start, &v_end);
    if (st != JSON_FIND_FOUND) {
        return st;
    }
    return parse_strict_json_int_token(v_start, v_end, out) ? JSON_FIND_FOUND : JSON_FIND_INVALID;
}

static bool parse_json_int(const char *json, size_t len, const char *key, int64_t *out) {
    return parse_json_int_status(json, len, key, out) == JSON_FIND_FOUND;
}

static EraNebulaStatus get_meta_utf8(
    const EraNebulaHostApi *host,
    void *host_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    const char **out_json,
    size_t *out_len) {
    if (arg_count != 2u || args[1].kind != ERA_NEBULA_VAL_UTF8) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "expected UTF-8 metadata JSON argument");
        return ERA_NEBULA_ERR_TYPE;
    }
    if (args[1].as.utf8.len > 0u && args[1].as.utf8.data == NULL) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "metadata JSON pointer is null");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    *out_json = args[1].as.utf8.data;
    *out_len = args[1].as.utf8.len;
    return ERA_NEBULA_OK;
}

static EraNebulaStatus num_numpy_dot(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;

    ReadF64Tensor input;
    EraNebulaStatus st = validate_and_read_f64_tensor(host, host_ctx, args, arg_count, "num.numpy.dot", &input);
    if (st != ERA_NEBULA_OK) {
        return st;
    }
    if ((input.count % 2u) != 0u) {
        release_f64_tensor(&input);
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "dot input length must be even");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    size_t n = input.count / 2u;
    if (n > (size_t)INT_MAX) {
        release_f64_tensor(&input);
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "dot vector length exceeds INT_MAX");
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    double result = 0.0;
    if (n > 0u) {
        result = cblas_ddot((int)n, input.ptr, 1, input.ptr + n, 1);
    }
    release_f64_tensor(&input);
    *out_result = era_nebula_val_f64(result);
    return ERA_NEBULA_OK;
}

static EraNebulaStatus num_numpy_scale(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;

    const char *meta_json = NULL;
    size_t meta_len = 0u;
    EraNebulaStatus st = get_meta_utf8(host, host_ctx, args, arg_count, &meta_json, &meta_len);
    if (st != ERA_NEBULA_OK) {
        return st;
    }

    double factor = 0.0;
    if (!parse_json_double(meta_json, meta_len, "scale", &factor)) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "scale requires finite numeric \"scale\" in metadata JSON");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }

    ReadF64Tensor input;
    st = validate_and_read_f64_tensor(host, host_ctx, args, arg_count, "num.numpy.scale", &input);
    if (st != ERA_NEBULA_OK) {
        return st;
    }
    if (input.count > (size_t)INT_MAX) {
        release_f64_tensor(&input);
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "scale vector length exceeds INT_MAX");
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    OwnedF64Tensor *out_wrap = NULL;
    size_t ext_bytes = 0u;
    st = owned_f64_tensor_alloc(host, host_ctx, input.count, &out_wrap, &ext_bytes);
    if (st != ERA_NEBULA_OK) {
        release_f64_tensor(&input);
        return st;
    }

    if (input.count > 0u) {
        memcpy(out_wrap->data, input.ptr, input.count * sizeof(double));
        cblas_dscal((int)input.count, factor, out_wrap->data, 1);
    }
    release_f64_tensor(&input);
    return owned_f64_tensor_commit(host, host_ctx, out_wrap, ext_bytes, out_result);
}

static EraNebulaStatus num_numpy_stats(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;

    ReadF64Tensor input;
    EraNebulaStatus st = validate_and_read_f64_tensor(host, host_ctx, args, arg_count, "num.numpy.stats", &input);
    if (st != ERA_NEBULA_OK) {
        return st;
    }
    if (input.count == 0u) {
        release_f64_tensor(&input);
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "stats requires a non-empty tensor");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }

    double sum = 0.0;
    double min_val = input.ptr[0];
    double max_val = input.ptr[0];
    for (size_t idx = 0u; idx < input.count; idx++) {
        double v = input.ptr[idx];
        sum += v;
        if (v < min_val) {
            min_val = v;
        }
        if (v > max_val) {
            max_val = v;
        }
    }
    double n_f64 = (double)input.count;
    double mean = sum / n_f64;
    double sq_sum = 0.0;
    for (size_t idx = 0u; idx < input.count; idx++) {
        double diff = input.ptr[idx] - mean;
        sq_sum += diff * diff;
    }
    double variance = sq_sum / n_f64;
    release_f64_tensor(&input);

    OwnedF64Tensor *out_wrap = NULL;
    size_t ext_bytes = 0u;
    st = owned_f64_tensor_alloc(host, host_ctx, 6u, &out_wrap, &ext_bytes);
    if (st != ERA_NEBULA_OK) {
        return st;
    }
    out_wrap->data[0] = n_f64;
    out_wrap->data[1] = sum;
    out_wrap->data[2] = mean;
    out_wrap->data[3] = min_val;
    out_wrap->data[4] = max_val;
    out_wrap->data[5] = variance;
    return owned_f64_tensor_commit(host, host_ctx, out_wrap, ext_bytes, out_result);
}

static EraNebulaStatus num_numpy_matmul(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;

    const char *meta_json = NULL;
    size_t meta_len = 0u;
    EraNebulaStatus st = get_meta_utf8(host, host_ctx, args, arg_count, &meta_json, &meta_len);
    if (st != ERA_NEBULA_OK) {
        return st;
    }

    int64_t m = 0;
    int64_t k = 0;
    int64_t n = 0;
    if (!parse_json_int(meta_json, meta_len, "m", &m) ||
        !parse_json_int(meta_json, meta_len, "k", &k) ||
        !parse_json_int(meta_json, meta_len, "n", &n)) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "matmul requires integer \"m\", \"k\", and \"n\" in metadata JSON");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    if (m <= 0 || k <= 0 || n <= 0) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "matmul dimensions m, k, n must be positive");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    if (m > (int64_t)INT_MAX || k > (int64_t)INT_MAX || n > (int64_t)INT_MAX) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "matmul dimension exceeds INT_MAX");
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    size_t ms = (size_t)m;
    size_t ks = (size_t)k;
    size_t ns = (size_t)n;
    if (ms > SIZE_MAX / ks || ks > SIZE_MAX / ns || ms > SIZE_MAX / ns) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "matmul element count overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    size_t a_elems = ms * ks;
    size_t b_elems = ks * ns;
    size_t c_elems = ms * ns;
    if (a_elems > SIZE_MAX - b_elems) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "matmul input size overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    size_t expected = a_elems + b_elems;

    ReadF64Tensor input;
    st = validate_and_read_f64_tensor(host, host_ctx, args, arg_count, "num.numpy.matmul", &input);
    if (st != ERA_NEBULA_OK) {
        return st;
    }
    if (input.count != expected) {
        release_f64_tensor(&input);
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "matmul input length does not match m*k + k*n");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }

    OwnedF64Tensor *out_wrap = NULL;
    size_t ext_bytes = 0u;
    st = owned_f64_tensor_alloc(host, host_ctx, c_elems, &out_wrap, &ext_bytes);
    if (st != ERA_NEBULA_OK) {
        release_f64_tensor(&input);
        return st;
    }

    cblas_dgemm(
        CblasRowMajor,
        CblasNoTrans,
        CblasNoTrans,
        (int)m,
        (int)n,
        (int)k,
        1.0,
        input.ptr,
        (int)k,
        input.ptr + a_elems,
        (int)n,
        0.0,
        out_wrap->data,
        (int)n);

    release_f64_tensor(&input);
    return owned_f64_tensor_commit(host, host_ctx, out_wrap, ext_bytes, out_result);
}

static EraNebulaStatus num_numpy_solve(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;

    const char *meta_json = NULL;
    size_t meta_len = 0u;
    EraNebulaStatus st = get_meta_utf8(host, host_ctx, args, arg_count, &meta_json, &meta_len);
    if (st != ERA_NEBULA_OK) {
        return st;
    }

    int64_t n = 0;
    if (!parse_json_int(meta_json, meta_len, "n", &n)) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "solve requires integer \"n\" in metadata JSON");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }

    int64_t nrhs = 1;
    JsonFindStatus nrhs_st = parse_json_int_status(meta_json, meta_len, "nrhs", &nrhs);
    if (nrhs_st == JSON_FIND_INVALID) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "solve \"nrhs\" must be an integer");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }

    if (n <= 0 || nrhs <= 0) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "solve dimensions n and nrhs must be positive");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    if (n > (int64_t)INT_MAX || nrhs > (int64_t)INT_MAX) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "solve dimension exceeds INT_MAX");
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    size_t ns = (size_t)n;
    size_t rs = (size_t)nrhs;
    if (ns > SIZE_MAX / ns || ns > SIZE_MAX / rs) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "solve element count overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    size_t a_elems = ns * ns;
    size_t b_elems = ns * rs;
    if (a_elems > SIZE_MAX - b_elems) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "solve input size overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    size_t expected = a_elems + b_elems;
    if (a_elems > SIZE_MAX / sizeof(double) || ns > SIZE_MAX / sizeof(lapack_int)) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "solve workspace size overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    ReadF64Tensor input;
    st = validate_and_read_f64_tensor(host, host_ctx, args, arg_count, "num.numpy.solve", &input);
    if (st != ERA_NEBULA_OK) {
        return st;
    }
    if (input.count != expected) {
        release_f64_tensor(&input);
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "solve input length does not match n*n + n*nrhs");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }

    double *a_work = (double *)malloc(a_elems * sizeof(double));
    if (a_work == NULL) {
        release_f64_tensor(&input);
        host->set_error(host_ctx, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory allocating solve matrix A workspace");
        return ERA_NEBULA_ERR_OUT_OF_MEMORY;
    }
    lapack_int *ipiv = (lapack_int *)malloc(ns * sizeof(lapack_int));
    if (ipiv == NULL) {
        free(a_work);
        release_f64_tensor(&input);
        host->set_error(host_ctx, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory allocating solve pivot workspace");
        return ERA_NEBULA_ERR_OUT_OF_MEMORY;
    }

    OwnedF64Tensor *out_wrap = NULL;
    size_t ext_bytes = 0u;
    st = owned_f64_tensor_alloc(host, host_ctx, b_elems, &out_wrap, &ext_bytes);
    if (st != ERA_NEBULA_OK) {
        free(ipiv);
        free(a_work);
        release_f64_tensor(&input);
        return st;
    }

    memcpy(a_work, input.ptr, a_elems * sizeof(double));
    memcpy(out_wrap->data, input.ptr + a_elems, b_elems * sizeof(double));
    release_f64_tensor(&input);

    lapack_int info = LAPACKE_dgesv(
        LAPACK_ROW_MAJOR,
        (lapack_int)n,
        (lapack_int)nrhs,
        a_work,
        (lapack_int)n,
        ipiv,
        out_wrap->data,
        (lapack_int)nrhs);

    free(ipiv);
    free(a_work);

    if (info > 0) {
        owned_f64_tensor_deleter(&out_wrap->managed);
        host->set_error(host_ctx, ERA_NEBULA_ERR_MODULE_ERROR, "LinAlg.solve: singular matrix");
        return ERA_NEBULA_ERR_MODULE_ERROR;
    }
    if (info < 0) {
        owned_f64_tensor_deleter(&out_wrap->managed);
        host->set_error(host_ctx, ERA_NEBULA_ERR_INVALID_ARG, "LinAlg.solve: invalid argument to LAPACKE_dgesv");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }

    return owned_f64_tensor_commit(host, host_ctx, out_wrap, ext_bytes, out_result);
}

static const EraNebulaFnEntry kNumNumpyFunctions[] = {
    { "dot",    1u, 2u, num_numpy_dot },
    { "scale",  2u, 2u, num_numpy_scale },
    { "stats",  1u, 2u, num_numpy_stats },
    { "matmul", 2u, 2u, num_numpy_matmul },
    { "solve",  2u, 2u, num_numpy_solve }
};

static const EraNebulaDescriptor kNumNumpyDescriptor = {
    "num.numpy",
    "1.0.0-openblas",
    ERA_NEBULA_ABI_MAJOR,
    ERA_NEBULA_ABI_MINOR,
    NULL,
    NULL,
    kNumNumpyFunctions,
    sizeof(kNumNumpyFunctions) / sizeof(kNumNumpyFunctions[0])
};

const EraNebulaDescriptor *era_nebula_entry(void) {
    return &kNumNumpyDescriptor;
}
