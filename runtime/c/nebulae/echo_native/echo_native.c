/*
 * echo_native: first pure-C11 reference native Nebula implementing nebula-abi-1.
 *
 * Exported functions:
 *   - ping() -> "pong"
 *   - echo_text(msg) -> owned UTF-8 copy of msg
 *   - sum_f64_tensor(tensor) -> zero-copy sum over contiguous float64 CPU tensor
 *   - make_counter_handle(start) -> opaque counter handle with finalizer cleanup
 *   - counter_next(handle) -> returns current counter value and increments by 1
 */

#include "era/era_nebula.h"

#include <limits.h>
#include <stdint.h>
#include <string.h>

#define ECHO_HANDLE_COUNTER_TAG 0x4543484Fu /* "ECHO" */

typedef struct EchoCounter {
    int64_t next;
} EchoCounter;

static void echo_counter_finalizer(
    void *ptr,
    const EraNebulaHostApi *host,
    void *host_ctx) {
    if (ptr != NULL && host != NULL && host->free_bytes != NULL) {
        host->free_bytes(host_ctx, ptr, sizeof(EchoCounter));
    }
}

static EraNebulaStatus echo_ping(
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

    static const char kPong[] = "pong";
    *out_result = era_nebula_val_utf8_borrowed(kPong, sizeof(kPong) - 1u);
    return ERA_NEBULA_OK;
}

static EraNebulaStatus echo_text(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;
    if (arg_count != 1u || args[0].kind != ERA_NEBULA_VAL_UTF8) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "echo_text expects a UTF-8 string");
        return ERA_NEBULA_ERR_TYPE;
    }
    return host->make_owned_utf8(
        host_ctx,
        args[0].as.utf8.data,
        args[0].as.utf8.len,
        out_result);
}

static EraNebulaStatus echo_sum_f64_tensor(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;
    if (arg_count != 1u || args[0].kind != ERA_NEBULA_VAL_TENSOR || args[0].as.tensor == NULL) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "sum_f64_tensor expects a DLManagedTensor");
        return ERA_NEBULA_ERR_TYPE;
    }

    const EraDLTensor *t = &args[0].as.tensor->dl_tensor;
    EraDLStatus dl_st = era_dl_tensor_validate(t, true);
    if (dl_st != ERA_DL_OK) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, era_dl_status_str(dl_st));
        return ERA_NEBULA_ERR_TYPE;
    }
    if (t->device.device_type != ERA_DL_CPU) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "sum_f64_tensor requires a CPU tensor");
        return ERA_NEBULA_ERR_TYPE;
    }
    if (t->dtype.code != (uint8_t)ERA_DL_FLOAT || t->dtype.bits != 64u || t->dtype.lanes != 1u) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "sum_f64_tensor requires float64 (lanes=1) dtype");
        return ERA_NEBULA_ERR_TYPE;
    }

    size_t count = 0u;
    dl_st = era_dl_tensor_element_count(t, &count);
    if (dl_st != ERA_DL_OK) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, era_dl_status_str(dl_st));
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    double sum = 0.0;
    if (count > 0u) {
        const uint8_t *base = (const uint8_t *)t->data;
        base += (size_t)t->byte_offset;
        /* Read elements directly from caller buffer (zero-copy, alignment-safe). */
        for (size_t i = 0u; i < count; i++) {
            double elem = 0.0;
            memcpy(&elem, base + i * sizeof(double), sizeof(double));
            sum += elem;
        }
    }

    *out_result = era_nebula_val_f64(sum);
    return ERA_NEBULA_OK;
}

static EraNebulaStatus echo_make_counter_handle(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;
    if (arg_count != 1u || args[0].kind != ERA_NEBULA_VAL_I64) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "make_counter_handle expects an i64 start value");
        return ERA_NEBULA_ERR_TYPE;
    }

    EchoCounter *counter = (EchoCounter *)host->alloc_bytes(host_ctx, sizeof(EchoCounter));
    if (counter == NULL) {
        return ERA_NEBULA_ERR_OUT_OF_MEMORY;
    }
    counter->next = args[0].as.i64;

    /* Pass external_bytes=0 here because alloc_bytes already tracks sizeof(EchoCounter). */
    EraNebulaHandle handle = ERA_NEBULA_HANDLE_INVALID;
    EraNebulaStatus st = host->create_handle(
        host_ctx,
        ECHO_HANDLE_COUNTER_TAG,
        counter,
        0u,
        echo_counter_finalizer,
        &handle);
    if (st != ERA_NEBULA_OK) {
        host->free_bytes(host_ctx, counter, sizeof(EchoCounter));
        return st;
    }

    *out_result = era_nebula_val_handle(handle);
    return ERA_NEBULA_OK;
}

static EraNebulaStatus echo_counter_next(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;
    if (arg_count != 1u || args[0].kind != ERA_NEBULA_VAL_HANDLE) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "counter_next expects a handle");
        return ERA_NEBULA_ERR_TYPE;
    }

    void *raw = NULL;
    EraNebulaStatus st = host->get_handle(
        host_ctx,
        args[0].as.handle,
        ECHO_HANDLE_COUNTER_TAG,
        &raw);
    if (st != ERA_NEBULA_OK) {
        return st;
    }

    EchoCounter *counter = (EchoCounter *)raw;
    int64_t current = counter->next;
    if (counter->next == INT64_MAX) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_OVERFLOW, "counter overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    counter->next += 1;

    *out_result = era_nebula_val_i64(current);
    return ERA_NEBULA_OK;
}

static const EraNebulaFnEntry kEchoFunctions[] = {
    { "ping",                0u, 0u, echo_ping },
    { "echo_text",           1u, 1u, echo_text },
    { "sum_f64_tensor",      1u, 1u, echo_sum_f64_tensor },
    { "make_counter_handle", 1u, 1u, echo_make_counter_handle },
    { "counter_next",        1u, 1u, echo_counter_next }
};

static const EraNebulaDescriptor kEchoDescriptor = {
    "echo_native",
    "0.1.0",
    ERA_NEBULA_ABI_MAJOR,
    ERA_NEBULA_ABI_MINOR,
    NULL,
    NULL,
    kEchoFunctions,
    sizeof(kEchoFunctions) / sizeof(kEchoFunctions[0])
};

const EraNebulaDescriptor *era_nebula_entry(void) {
    return &kEchoDescriptor;
}
