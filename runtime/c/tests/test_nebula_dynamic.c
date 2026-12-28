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

typedef struct InputTracker {
    int deleter_calls;
} InputTracker;

static void input_tensor_deleter(EraDLManagedTensor *self) {
    if (self == NULL) {
        return;
    }
    InputTracker *tr = (InputTracker *)self->manager_ctx;
    if (tr != NULL) {
        tr->deleter_calls++;
    }
}

int main(int argc, char **argv) {
    if (argc < 3) {
        fprintf(stderr, "usage: %s <sample_lib_path> <bad_abi_lib_path>\n", (argc > 0) ? argv[0] : "test_nebula_dynamic");
        return 2;
    }
    const char *sample_lib = argv[1];
    const char *bad_abi_lib = argv[2];

    EraNebulaHost *host = era_nebula_host_create(NULL);
    check(host != NULL, "host created");
    if (host == NULL) {
        return 1;
    }

    /* Safety path validations */
    check(era_nebula_load_library(host, "ext.sample", NULL) == ERA_NEBULA_ERR_INVALID_ARG,
          "reject NULL path");
    check(era_nebula_load_library(host, "ext.sample", "") == ERA_NEBULA_ERR_INVALID_ARG,
          "reject empty path");
    check(era_nebula_load_library(host, "ext.sample", "libext_nebula_sample.so") == ERA_NEBULA_ERR_INVALID_ARG,
          "reject bare filename without '/'");
    check(era_nebula_load_library(host, "ext.sample", "/tmp/../etc/passwd") == ERA_NEBULA_ERR_INVALID_ARG,
          "reject path containing '..' segment");
    check(era_nebula_load_library(host, "ext.sample", "/tmp/..") == ERA_NEBULA_ERR_INVALID_ARG,
          "reject path ending in '..'");
    check(era_nebula_load_library(host, "ext.sample", "../libext_nebula_sample.so") == ERA_NEBULA_ERR_INVALID_ARG,
          "reject path starting with '..'");
    check(era_nebula_load_library(host, "ext.sample", "/tmp/era_definitely_missing_nebula_9f8e.so") == ERA_NEBULA_ERR_NOT_FOUND,
          "reject nonexistent path");

    /* ABI mismatch and expected_id validation */
    check(era_nebula_load_library(host, "ext.bad_abi", bad_abi_lib) == ERA_NEBULA_ERR_ABI_MISMATCH,
          "reject bad ABI major version");
    check(!era_nebula_available(host, "ext.bad_abi"),
          "bad ABI library not registered");

    check(era_nebula_load_library(host, "wrong.id", sample_lib) == ERA_NEBULA_ERR_INVALID_ARG,
          "reject mismatched expected_id");
    check(!era_nebula_available(host, "ext.sample"),
          "mismatched expected_id library not registered");

    /* Valid load */
    EraNebulaStatus st = era_nebula_load_library(host, "ext.sample", sample_lib);
    check(st == ERA_NEBULA_OK, "load ext.sample library");
    check(era_nebula_available(host, "ext.sample"), "ext.sample reported available");

    EraNebulaHandle inst = ERA_NEBULA_HANDLE_INVALID;
    st = era_nebula_open(host, "ext.sample", NULL, &inst);
    check(st == ERA_NEBULA_OK && inst != ERA_NEBULA_HANDLE_INVALID, "open ext.sample instance");

    /* Call ping -> "pong" */
    EraNebulaVal ping_res = era_nebula_val_null();
    st = era_nebula_call(host, inst, "ping", NULL, 0u, &ping_res);
    check(st == ERA_NEBULA_OK, "call ping succeeds");
    check(ping_res.kind == ERA_NEBULA_VAL_UTF8 &&
          ping_res.as.utf8.len == 4u &&
          ping_res.as.utf8.data != NULL &&
          memcmp(ping_res.as.utf8.data, "pong", 4u) == 0,
          "ping returns 'pong'");
    era_nebula_val_release(&ping_res);

    /* Call double_tensor on [1.5, -2.0, 4.0] -> [3.0, -4.0, 8.0] */
    double input_data[3] = { 1.5, -2.0, 4.0 };
    int64_t input_shape[1] = { 3 };
    InputTracker tracker;
    tracker.deleter_calls = 0;

    EraDLManagedTensor in_managed;
    memset(&in_managed, 0, sizeof(in_managed));
    in_managed.dl_tensor.data = input_data;
    in_managed.dl_tensor.device.device_type = ERA_DL_CPU;
    in_managed.dl_tensor.device.device_id = 0;
    in_managed.dl_tensor.ndim = 1;
    in_managed.dl_tensor.dtype = era_dl_dtype_make((uint8_t)ERA_DL_FLOAT, 64u, 1u);
    in_managed.dl_tensor.shape = input_shape;
    in_managed.dl_tensor.strides = NULL;
    in_managed.dl_tensor.byte_offset = 0u;
    in_managed.manager_ctx = &tracker;
    in_managed.deleter = input_tensor_deleter;

    EraNebulaVal dbl_res = era_nebula_val_null();
    st = era_nebula_call_bin(host, inst, "double_tensor", &in_managed, NULL, 0u, &dbl_res);
    check(st == ERA_NEBULA_OK, "call double_tensor succeeds");
    check(tracker.deleter_calls == 1, "input tensor deleter called exactly once");
    check(dbl_res.kind == ERA_NEBULA_VAL_TENSOR && dbl_res.as.tensor != NULL,
          "double_tensor returns tensor");
    if (dbl_res.kind == ERA_NEBULA_VAL_TENSOR && dbl_res.as.tensor != NULL) {
        const EraDLTensor *out = &dbl_res.as.tensor->dl_tensor;
        check(out->ndim == 1 && out->shape != NULL && out->shape[0] == 3,
              "output tensor shape is [3]");
        check(out->data != NULL, "output tensor data non-NULL");
        if (out->ndim == 1 && out->shape != NULL && out->shape[0] == 3 && out->data != NULL) {
            const double *out_vals = (const double *)out->data;
            check(fabs(out_vals[0] - 3.0) < 1e-12 &&
                  fabs(out_vals[1] - (-4.0)) < 1e-12 &&
                  fabs(out_vals[2] - 8.0) < 1e-12,
                  "double_tensor output matches [3.0, -4.0, 8.0]");
        }
    }
    era_nebula_val_release(&dbl_res);

    check(era_nebula_close(host, inst) == ERA_NEBULA_OK, "close ext.sample instance");
    check(era_nebula_get_external_stats(host).active_external_bytes == 0u,
          "active_external_bytes returns to 0");

    era_nebula_host_destroy(host);

    if (g_failures > 0) {
        fprintf(stderr, "test_nebula_dynamic: %d failure(s)\n", g_failures);
        return 1;
    }
    printf("test_nebula_dynamic: all checks passed\n");
    return 0;
}
