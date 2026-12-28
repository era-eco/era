/*
 * Independent sample native Nebula shared library (nebula-abi-1).
 * Pure C11 with zero dependency on era-c or era_erab.
 */

#include "era/era_nebula.h"

#include <stdlib.h>
#include <string.h>

#if defined(__GNUC__) || defined(__clang__)
#define ERA_EXPORT __attribute__((visibility("default")))
#else
#define ERA_EXPORT
#endif

typedef struct OwnedDoubleTensor {
    EraDLManagedTensor managed;
    int64_t            shape[1];
    double            *data;
} OwnedDoubleTensor;

static void owned_double_tensor_deleter(EraDLManagedTensor *self) {
    if (self == NULL) {
        return;
    }
    OwnedDoubleTensor *wrap = (OwnedDoubleTensor *)self->manager_ctx;
    if (wrap != NULL) {
        free(wrap->data);
        wrap->data = NULL;
        free(wrap);
    }
}

static EraNebulaStatus sample_ping(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)host;
    (void)host_ctx;
    (void)module_ctx;
    (void)args;
    (void)arg_count;
    *out_result = era_nebula_val_utf8_borrowed("pong", 4u);
    return ERA_NEBULA_OK;
}

static EraNebulaStatus sample_double_tensor(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;
    if (arg_count != 1u || args[0].kind != ERA_NEBULA_VAL_TENSOR || args[0].as.tensor == NULL) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "ext.sample.double_tensor expects a tensor");
        return ERA_NEBULA_ERR_TYPE;
    }

    const EraDLTensor *t = &args[0].as.tensor->dl_tensor;
    EraDLStatus dl_st = era_dl_tensor_validate(t, true);
    if (dl_st != ERA_DL_OK) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, era_dl_status_str(dl_st));
        return ERA_NEBULA_ERR_TYPE;
    }
    if (t->device.device_type != ERA_DL_CPU) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "ext.sample.double_tensor requires a CPU tensor");
        return ERA_NEBULA_ERR_TYPE;
    }
    if (t->dtype.code != (uint8_t)ERA_DL_FLOAT || t->dtype.bits != 64u || t->dtype.lanes != 1u) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "ext.sample.double_tensor requires float64 (lanes=1)");
        return ERA_NEBULA_ERR_TYPE;
    }

    size_t count = 0u;
    dl_st = era_dl_tensor_element_count(t, &count);
    if (dl_st != ERA_DL_OK) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, era_dl_status_str(dl_st));
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    if (count > SIZE_MAX / sizeof(double)) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "output tensor size overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    size_t bytes = count * sizeof(double);

    OwnedDoubleTensor *wrap = (OwnedDoubleTensor *)calloc(1u, sizeof(OwnedDoubleTensor));
    if (wrap == NULL) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory allocating tensor wrapper");
        return ERA_NEBULA_ERR_OUT_OF_MEMORY;
    }

    if (count > 0u) {
        wrap->data = (double *)malloc(bytes);
        if (wrap->data == NULL) {
            free(wrap);
            host->set_error(host_ctx, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory allocating tensor buffer");
            return ERA_NEBULA_ERR_OUT_OF_MEMORY;
        }
        const uint8_t *base = (const uint8_t *)t->data + (size_t)t->byte_offset;
        for (size_t i = 0u; i < count; i++) {
            double v = 0.0;
            memcpy(&v, base + (i * sizeof(double)), sizeof(double));
            wrap->data[i] = v * 2.0;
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
    wrap->managed.deleter = owned_double_tensor_deleter;

    EraNebulaStatus st = host->take_tensor(host_ctx, &wrap->managed, bytes, out_result);
    if (st != ERA_NEBULA_OK) {
        owned_double_tensor_deleter(&wrap->managed);
        return st;
    }
    return ERA_NEBULA_OK;
}

static const EraNebulaFnEntry kSampleFunctions[] = {
    { "ping",          0u, 0u, sample_ping },
    { "double_tensor", 1u, 1u, sample_double_tensor }
};

static const EraNebulaDescriptor kSampleDescriptor = {
    "ext.sample",
    "1.0.0",
    ERA_NEBULA_ABI_MAJOR,
    ERA_NEBULA_ABI_MINOR,
    NULL,
    NULL,
    kSampleFunctions,
    sizeof(kSampleFunctions) / sizeof(kSampleFunctions[0])
};

ERA_EXPORT const EraNebulaDescriptor *era_nebula_entry(void) {
    return &kSampleDescriptor;
}
