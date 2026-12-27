#include "num_numpy.h"
#include "era/dlpack_lite.h"
#include "era/era_nebula.h"

#include <math.h>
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

static bool near_f64(double actual, double expected, double tol) {
    return isfinite(actual) && fabs(actual - expected) <= tol;
}

typedef struct TestTensorWrap {
    EraDLManagedTensor managed;
    int64_t            shape[1];
    int                deleter_calls;
} TestTensorWrap;

static void noop_tensor_deleter(EraDLManagedTensor *self) {
    if (self == NULL) {
        return;
    }
    TestTensorWrap *wrap = (TestTensorWrap *)self->manager_ctx;
    if (wrap != NULL) {
        wrap->deleter_calls++;
    }
}

static void init_1d_f64_tensor(TestTensorWrap *wrap, double *data, size_t count) {
    memset(wrap, 0, sizeof(*wrap));
    wrap->shape[0] = (int64_t)count;
    wrap->managed.dl_tensor.data = data;
    wrap->managed.dl_tensor.device.device_type = ERA_DL_CPU;
    wrap->managed.dl_tensor.device.device_id = 0;
    wrap->managed.dl_tensor.ndim = 1;
    wrap->managed.dl_tensor.dtype = era_dl_dtype_make((uint8_t)ERA_DL_FLOAT, 64u, 1u);
    wrap->managed.dl_tensor.shape = wrap->shape;
    wrap->managed.dl_tensor.strides = NULL;
    wrap->managed.dl_tensor.byte_offset = 0u;
    wrap->managed.manager_ctx = wrap;
    wrap->managed.deleter = noop_tensor_deleter;
    wrap->deleter_calls = 0;
}

static EraNebulaStatus call_bin_with_meta(
    EraNebulaHost *host,
    EraNebulaHandle inst,
    const char *op,
    double *data,
    size_t count,
    const char *meta_json,
    EraNebulaVal *out_result) {
    TestTensorWrap wrap;
    init_1d_f64_tensor(&wrap, data, count);

    EraNebulaVal extra[1];
    const EraNebulaVal *extra_ptr = NULL;
    size_t extra_count = 0u;
    if (meta_json != NULL) {
        extra[0] = era_nebula_val_utf8_borrowed(meta_json, strlen(meta_json));
        extra_ptr = extra;
        extra_count = 1u;
    }

    EraNebulaStatus st = era_nebula_call_bin(
        host,
        inst,
        op,
        &wrap.managed,
        extra_ptr,
        extra_count,
        out_result);
    check(wrap.deleter_calls == 1, "input tensor deleter invoked once");
    return st;
}

static bool tensor_has_len(const EraNebulaVal *val, size_t expected_len) {
    if (val == NULL || val->kind != ERA_NEBULA_VAL_TENSOR || val->as.tensor == NULL) {
        return false;
    }
    const EraDLTensor *t = &val->as.tensor->dl_tensor;
    if (era_dl_tensor_validate(t, true) != ERA_DL_OK) {
        return false;
    }
    size_t count = 0u;
    if (era_dl_tensor_element_count(t, &count) != ERA_DL_OK) {
        return false;
    }
    return count == expected_len;
}

static double tensor_get_f64(const EraNebulaVal *val, size_t idx) {
    const EraDLTensor *t = &val->as.tensor->dl_tensor;
    const uint8_t *base = (const uint8_t *)t->data + (size_t)t->byte_offset;
    double elem = 0.0;
    memcpy(&elem, base + idx * sizeof(double), sizeof(double));
    return elem;
}

static void test_registration_and_info(EraNebulaHost *host) {
    const EraNebulaDescriptor *desc = era_nebula_entry();
    check(desc != NULL, "era_nebula_entry returns non-NULL");
    check(strcmp(desc->name, "num.numpy") == 0, "descriptor name is num.numpy");
    check(strcmp(desc->version, "1.0.0-openblas") == 0, "descriptor version is 1.0.0-openblas");
    check(!era_nebula_available(host, "num.numpy"), "not available before register");
    check(era_nebula_register(host, desc) == ERA_NEBULA_OK, "register num.numpy");
    check(era_nebula_available(host, "num.numpy"), "available after register");

    char buf[512];
    check(era_nebula_info(host, "num.numpy", buf, sizeof(buf)) == ERA_NEBULA_OK, "info succeeds");
    check(strstr(buf, "openblas") != NULL, "info contains openblas");
    check(strstr(buf, "\"solve\"") != NULL, "info contains solve");
    check(strstr(buf, "\"matmul\"") != NULL, "info contains matmul");
}

static void test_dot(EraNebulaHost *host, EraNebulaHandle inst) {
    double vecs[6] = { 1.0, 2.0, 3.0, 4.0, 5.0, 6.0 };
    EraNebulaVal res = era_nebula_val_null();
    check(call_bin_with_meta(host, inst, "dot", vecs, 6u, NULL, &res) == ERA_NEBULA_OK, "dot succeeds");
    check(res.kind == ERA_NEBULA_VAL_F64 && near_f64(res.as.f64, 32.0, 1e-12), "dot([1,2,3],[4,5,6]) == 32.0");
    era_nebula_val_release(&res);

    check(call_bin_with_meta(host, inst, "dot", NULL, 0u, NULL, &res) == ERA_NEBULA_OK, "dot empty succeeds");
    check(res.kind == ERA_NEBULA_VAL_F64 && near_f64(res.as.f64, 0.0, 1e-12), "dot empty == 0.0");
    era_nebula_val_release(&res);

    double odd[3] = { 1.0, 2.0, 3.0 };
    check(call_bin_with_meta(host, inst, "dot", odd, 3u, NULL, &res) == ERA_NEBULA_ERR_INVALID_ARG, "dot odd length rejected");
    era_nebula_val_release(&res);
}

static void test_scale(EraNebulaHost *host, EraNebulaHandle inst) {
    double vec[3] = { 1.0, 2.0, 3.0 };
    EraNebulaVal res = era_nebula_val_null();
    check(call_bin_with_meta(host, inst, "scale", vec, 3u, "{\"scale\":2.0}", &res) == ERA_NEBULA_OK, "scale succeeds");
    check(tensor_has_len(&res, 3u), "scale returns length 3 tensor");
    if (tensor_has_len(&res, 3u)) {
        check(near_f64(tensor_get_f64(&res, 0u), 2.0, 1e-12), "scale[0] == 2.0");
        check(near_f64(tensor_get_f64(&res, 1u), 4.0, 1e-12), "scale[1] == 4.0");
        check(near_f64(tensor_get_f64(&res, 2u), 6.0, 1e-12), "scale[2] == 6.0");
    }
    era_nebula_val_release(&res);

    check(call_bin_with_meta(host, inst, "scale", vec, 3u, "{}", &res) == ERA_NEBULA_ERR_INVALID_ARG, "scale missing key rejected");
    era_nebula_val_release(&res);
}

static void test_stats(EraNebulaHost *host, EraNebulaHandle inst) {
    double vec[5] = { 1.0, 2.0, 3.0, 4.0, 5.0 };
    EraNebulaVal res = era_nebula_val_null();
    check(call_bin_with_meta(host, inst, "stats", vec, 5u, NULL, &res) == ERA_NEBULA_OK, "stats succeeds");
    check(tensor_has_len(&res, 6u), "stats returns length 6 tensor");
    if (tensor_has_len(&res, 6u)) {
        check(near_f64(tensor_get_f64(&res, 0u), 5.0, 1e-12), "stats n == 5");
        check(near_f64(tensor_get_f64(&res, 1u), 15.0, 1e-12), "stats sum == 15");
        check(near_f64(tensor_get_f64(&res, 2u), 3.0, 1e-12), "stats mean == 3");
        check(near_f64(tensor_get_f64(&res, 3u), 1.0, 1e-12), "stats min == 1");
        check(near_f64(tensor_get_f64(&res, 4u), 5.0, 1e-12), "stats max == 5");
        check(near_f64(tensor_get_f64(&res, 5u), 2.0, 1e-12), "stats variance == 2");
    }
    era_nebula_val_release(&res);

    check(call_bin_with_meta(host, inst, "stats", NULL, 0u, NULL, &res) == ERA_NEBULA_ERR_INVALID_ARG, "stats empty rejected");
    era_nebula_val_release(&res);
}

static void test_matmul(EraNebulaHost *host, EraNebulaHandle inst) {
    /* A (2x3) = [[1,2,3],[4,5,6]], B (3x2) = [[7,8],[9,10],[11,12]] -> [[58,64],[139,154]] */
    double data[12] = {
        1.0, 2.0, 3.0,
        4.0, 5.0, 6.0,
        7.0, 8.0,
        9.0, 10.0,
        11.0, 12.0
    };
    EraNebulaVal res = era_nebula_val_null();
    check(call_bin_with_meta(host, inst, "matmul", data, 12u, "{\"m\":2,\"k\":3,\"n\":2}", &res) == ERA_NEBULA_OK, "matmul 2x3 * 3x2 succeeds");
    check(tensor_has_len(&res, 4u), "matmul returns length 4 tensor");
    if (tensor_has_len(&res, 4u)) {
        check(near_f64(tensor_get_f64(&res, 0u), 58.0, 1e-12), "matmul[0,0] == 58");
        check(near_f64(tensor_get_f64(&res, 1u), 64.0, 1e-12), "matmul[0,1] == 64");
        check(near_f64(tensor_get_f64(&res, 2u), 139.0, 1e-12), "matmul[1,0] == 139");
        check(near_f64(tensor_get_f64(&res, 3u), 154.0, 1e-12), "matmul[1,1] == 154");
    }
    era_nebula_val_release(&res);

    check(call_bin_with_meta(host, inst, "matmul", data, 12u, "{\"m\":2,\"k\":2,\"n\":2}", &res) == ERA_NEBULA_ERR_INVALID_ARG, "matmul mismatched dims rejected");
    era_nebula_val_release(&res);
}

static void test_solve(EraNebulaHost *host, EraNebulaHandle inst) {
    /* [[2,1],[1,3]] x = [5,10] -> [1,3] */
    double sys1[6] = {
        2.0, 1.0,
        1.0, 3.0,
        5.0, 10.0
    };
    EraNebulaVal res = era_nebula_val_null();
    check(call_bin_with_meta(host, inst, "solve", sys1, 6u, "{\"n\":2,\"nrhs\":1}", &res) == ERA_NEBULA_OK, "solve 1D RHS succeeds");
    check(tensor_has_len(&res, 2u), "solve 1D RHS returns length 2 tensor");
    if (tensor_has_len(&res, 2u)) {
        check(near_f64(tensor_get_f64(&res, 0u), 1.0, 1e-12), "solve x[0] == 1");
        check(near_f64(tensor_get_f64(&res, 1u), 3.0, 1e-12), "solve x[1] == 3");
    }
    era_nebula_val_release(&res);

    /* Omit nrhs -> defaults to 1 */
    check(call_bin_with_meta(host, inst, "solve", sys1, 6u, "{\"n\":2}", &res) == ERA_NEBULA_OK, "solve default nrhs=1 succeeds");
    check(tensor_has_len(&res, 2u), "solve default nrhs=1 returns length 2 tensor");
    if (tensor_has_len(&res, 2u)) {
        check(near_f64(tensor_get_f64(&res, 0u), 1.0, 1e-12), "solve default x[0] == 1");
        check(near_f64(tensor_get_f64(&res, 1u), 3.0, 1e-12), "solve default x[1] == 3");
    }
    era_nebula_val_release(&res);

    /* Multi-RHS: [[2,1],[1,3]] * [[1,2],[3,1]] = [[5,5],[10,5]] */
    double sys2[8] = {
        2.0, 1.0,
        1.0, 3.0,
        5.0, 5.0,
        10.0, 5.0
    };
    check(call_bin_with_meta(host, inst, "solve", sys2, 8u, "{\"n\":2,\"nrhs\":2}", &res) == ERA_NEBULA_OK, "solve multi-RHS succeeds");
    check(tensor_has_len(&res, 4u), "solve multi-RHS returns length 4 tensor");
    if (tensor_has_len(&res, 4u)) {
        check(near_f64(tensor_get_f64(&res, 0u), 1.0, 1e-12), "solve2 x[0,0] == 1");
        check(near_f64(tensor_get_f64(&res, 1u), 2.0, 1e-12), "solve2 x[0,1] == 2");
        check(near_f64(tensor_get_f64(&res, 2u), 3.0, 1e-12), "solve2 x[1,0] == 3");
        check(near_f64(tensor_get_f64(&res, 3u), 1.0, 1e-12), "solve2 x[1,1] == 1");
    }
    era_nebula_val_release(&res);

    /* Singular matrix [[1,2],[2,4]] */
    double singular[6] = {
        1.0, 2.0,
        2.0, 4.0,
        1.0, 2.0
    };
    EraNebulaStatus st = call_bin_with_meta(host, inst, "solve", singular, 6u, "{\"n\":2,\"nrhs\":1}", &res);
    check(st == ERA_NEBULA_ERR_MODULE_ERROR, "solve singular returns ERA_NEBULA_ERR_MODULE_ERROR");
    check(strstr(era_nebula_last_error(host), "singular") != NULL, "solve singular error mentions singular");
    era_nebula_val_release(&res);
}

int main(void) {
    EraNebulaHost *host = era_nebula_host_create(NULL);
    check(host != NULL, "create host");
    if (host == NULL) {
        return 1;
    }

    test_registration_and_info(host);

    EraNebulaHandle inst = ERA_NEBULA_HANDLE_INVALID;
    check(era_nebula_open(host, "num.numpy", "{}", &inst) == ERA_NEBULA_OK, "open num.numpy");

    test_dot(host, inst);
    test_scale(host, inst);
    test_stats(host, inst);
    test_matmul(host, inst);
    test_solve(host, inst);

    check(era_nebula_close(host, inst) == ERA_NEBULA_OK, "close num.numpy");
    check(era_nebula_get_external_stats(host).active_external_bytes == 0u,
          "active_external_bytes == 0 after releasing values and closing handle");

    era_nebula_host_destroy(host);

    if (g_failures > 0) {
        fprintf(stderr, "test_num_numpy: %d failure(s)\n", g_failures);
        return 1;
    }
    printf("test_num_numpy: all checks passed\n");
    return 0;
}
