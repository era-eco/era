#include "era/era_nebula.h"

#include <math.h>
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

typedef struct ExtHookState {
    size_t   active;
    uint64_t adds;
    uint64_t releases;
} ExtHookState;

static void hook_add(size_t bytes, void *ctx) {
    ExtHookState *st = (ExtHookState *)ctx;
    st->active += bytes;
    st->adds += (uint64_t)bytes;
}

static void hook_release(size_t bytes, void *ctx) {
    ExtHookState *st = (ExtHookState *)ctx;
    st->active = (bytes <= st->active) ? (st->active - bytes) : 0u;
    st->releases += (uint64_t)bytes;
}

typedef struct TensorTracker {
    void    *expected_data_ptr;
    void    *observed_data_ptr;
    int      deleter_calls;
} TensorTracker;

static void tracked_tensor_deleter(EraDLManagedTensor *self) {
    if (self == NULL) {
        return;
    }
    TensorTracker *tracker = (TensorTracker *)self->manager_ctx;
    if (tracker != NULL) {
        tracker->deleter_calls++;
    }
}

static EraNebulaStatus spy_sum_data_ptr(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    (void)module_ctx;
    if (arg_count != 1u || args[0].kind != ERA_NEBULA_VAL_TENSOR || args[0].as.tensor == NULL) {
        host->set_error(host_ctx, ERA_NEBULA_ERR_TYPE, "expected tensor");
        return ERA_NEBULA_ERR_TYPE;
    }
    EraDLManagedTensor *mt = args[0].as.tensor;
    TensorTracker *tracker = (TensorTracker *)mt->manager_ctx;
    if (tracker != NULL) {
        tracker->observed_data_ptr = mt->dl_tensor.data;
    }
    *out_result = era_nebula_val_bool(tracker != NULL && mt->dl_tensor.data == tracker->expected_data_ptr);
    return ERA_NEBULA_OK;
}

static const EraNebulaFnEntry kSpyFunctions[] = {
    { "check_zero_copy", 1u, 1u, spy_sum_data_ptr }
};

static const EraNebulaDescriptor kSpyDescriptor = {
    "zero_copy_spy",
    "0.1.0",
    ERA_NEBULA_ABI_MAJOR,
    ERA_NEBULA_ABI_MINOR,
    NULL,
    NULL,
    kSpyFunctions,
    sizeof(kSpyFunctions) / sizeof(kSpyFunctions[0])
};

static const EraNebulaDescriptor kBadMajorDescriptor = {
    "bad_major_mod",
    "0.0.1",
    ERA_NEBULA_ABI_MAJOR + 1u,
    0u,
    NULL,
    NULL,
    NULL,
    0u
};

static const EraNebulaDescriptor kBadMinorDescriptor = {
    "bad_minor_mod",
    "0.0.1",
    ERA_NEBULA_ABI_MAJOR,
    ERA_NEBULA_ABI_MINOR + 1u,
    NULL,
    NULL,
    NULL,
    0u
};

static void test_dlpack_validation(void) {
    double buf[6] = { 1.0, 2.0, 3.0, 4.0, 5.0, 6.0 };
    int64_t shape[2] = { 2, 3 };
    int64_t contig_strides[2] = { 3, 1 };
    int64_t noncontig_strides[2] = { 4, 1 };
    int64_t bad_shape[2] = { 2, -1 };

    EraDLTensor t;
    memset(&t, 0, sizeof(t));
    t.data = buf;
    t.device.device_type = ERA_DL_CPU;
    t.device.device_id = 0;
    t.ndim = 2;
    t.dtype = era_dl_dtype_make((uint8_t)ERA_DL_FLOAT, 64u, 1u);
    t.shape = shape;
    t.strides = contig_strides;
    t.byte_offset = 0u;

    check(era_dl_tensor_validate(&t, true) == ERA_DL_OK, "valid contiguous 2x3 f64 tensor");

    size_t nbytes = 0u;
    check(era_dl_tensor_contiguous_bytes(&t, &nbytes) == ERA_DL_OK && nbytes == 48u, "contiguous bytes == 48");

    t.strides = noncontig_strides;
    check(era_dl_tensor_validate(&t, true) == ERA_DL_ERR_NON_CONTIGUOUS, "reject non-contiguous when required");
    check(era_dl_tensor_validate(&t, false) == ERA_DL_OK, "allow non-contiguous when not required");

    t.strides = contig_strides;
    t.shape = bad_shape;
    check(era_dl_tensor_validate(&t, true) == ERA_DL_ERR_SHAPE, "reject negative shape dim");

    t.shape = shape;
    t.ndim = ERA_DL_MAX_NDIM + 1;
    check(era_dl_tensor_validate(&t, true) == ERA_DL_ERR_NDIM, "reject ndim > max");

    t.ndim = 2;
    t.data = NULL;
    check(era_dl_tensor_validate(&t, true) == ERA_DL_ERR_NULL, "reject NULL data for non-empty tensor");

    t.data = buf;
    t.dtype = era_dl_dtype_make((uint8_t)ERA_DL_FLOAT, 0u, 1u);
    check(era_dl_tensor_validate(&t, true) == ERA_DL_ERR_DTYPE, "reject zero-bit dtype");
}

static void test_abi_and_registry(void) {
    ExtHookState hook_state;
    memset(&hook_state, 0, sizeof(hook_state));
    EraNebulaExternalBytesHook hook = { hook_add, hook_release, &hook_state };

    EraNebulaHost *host = era_nebula_host_create(&hook);
    check(host != NULL, "create host");

    const EraNebulaDescriptor *echo_desc = era_nebula_entry();
    check(echo_desc != NULL, "era_nebula_entry returns non-NULL");
    check(strcmp(echo_desc->name, "echo_native") == 0, "echo_native name");
    check(!era_nebula_available(host, "echo_native"), "not available before register");

    check(era_nebula_register(host, echo_desc) == ERA_NEBULA_OK, "register echo_native");
    check(era_nebula_available(host, "echo_native"), "available after register");
    check(era_nebula_register(host, echo_desc) == ERA_NEBULA_ERR_ALREADY_EXISTS, "reject duplicate register");

    check(era_nebula_register(host, &kBadMajorDescriptor) == ERA_NEBULA_ERR_ABI_MISMATCH, "reject major ABI mismatch");
    check(!era_nebula_available(host, "bad_major_mod"), "bad_major_mod not registered");

    check(era_nebula_register(host, &kBadMinorDescriptor) == ERA_NEBULA_ERR_ABI_MISMATCH, "reject newer minor ABI");
    check(!era_nebula_available(host, "bad_minor_mod"), "bad_minor_mod not registered");

    char info[512];
    check(era_nebula_info(host, "echo_native", info, sizeof(info)) == ERA_NEBULA_OK, "info succeeds");
    check(strstr(info, "\"abi\":\"nebula-abi-1\"") != NULL, "info contains abi tag");
    check(strstr(info, "\"ping\"") != NULL, "info lists ping");
    check(strstr(info, "\"sum_f64_tensor\"") != NULL, "info lists sum_f64_tensor");
    check(era_nebula_info(host, "missing", info, sizeof(info)) == ERA_NEBULA_ERR_NOT_FOUND, "info missing returns not found");

    EraNebulaHandle inst = ERA_NEBULA_HANDLE_INVALID;
    check(era_nebula_open(host, "echo_native", "{}", &inst) == ERA_NEBULA_OK, "open echo_native");
    check(inst != ERA_NEBULA_HANDLE_INVALID, "opened instance handle is valid");

    /* ping() -> "pong" */
    EraNebulaVal res = era_nebula_val_null();
    check(era_nebula_call(host, inst, "ping", NULL, 0u, &res) == ERA_NEBULA_OK, "call ping");
    check(res.kind == ERA_NEBULA_VAL_UTF8 && res.as.utf8.len == 4u &&
          memcmp(res.as.utf8.data, "pong", 4u) == 0, "ping returns pong");
    era_nebula_val_release(&res);

    /* echo_text(msg) -> owned UTF-8 copy tracked by external bytes */
    const char *msg = "hello era nebula";
    EraNebulaVal echo_args[1] = { era_nebula_val_utf8_borrowed(msg, strlen(msg)) };
    check(era_nebula_call(host, inst, "echo_text", echo_args, 1u, &res) == ERA_NEBULA_OK, "call echo_text");
    check(res.kind == ERA_NEBULA_VAL_UTF8 && res.as.utf8.len == strlen(msg) &&
          strcmp(res.as.utf8.data, msg) == 0, "echo_text matches input");
    check(res.as.utf8.data != msg, "echo_text returns a copy");

    EraNebulaExternalStats mid_stats = era_nebula_get_external_stats(host);
    check(mid_stats.active_external_bytes == strlen(msg) + 1u, "echo_text copy tracked in active external bytes");
    check(hook_state.active == mid_stats.active_external_bytes, "external bytes hook matches host active count");
    era_nebula_val_release(&res);

    EraNebulaExternalStats after_echo = era_nebula_get_external_stats(host);
    check(after_echo.active_external_bytes == 0u, "external bytes return to 0 after releasing echo_text");

    /* Arity mismatch check */
    check(era_nebula_call(host, inst, "ping", echo_args, 1u, &res) == ERA_NEBULA_ERR_ARITY, "reject wrong arity");

    /* Double close / use-after-close on instance */
    check(era_nebula_close(host, inst) == ERA_NEBULA_OK, "close echo_native instance");
    check(era_nebula_close(host, inst) == ERA_NEBULA_ERR_INVALID_HANDLE, "reject double close on instance");
    check(era_nebula_call(host, inst, "ping", NULL, 0u, &res) == ERA_NEBULA_ERR_INVALID_HANDLE, "reject call on closed instance");

    era_nebula_host_destroy(host);
    check(hook_state.active == 0u, "hook active bytes == 0 after destroy");
}

static void test_tensor_zero_copy_and_deleter(void) {
    ExtHookState hook_state;
    memset(&hook_state, 0, sizeof(hook_state));
    EraNebulaExternalBytesHook hook = { hook_add, hook_release, &hook_state };

    EraNebulaHost *host = era_nebula_host_create(&hook);
    check(host != NULL, "create host for tensor test");
    check(era_nebula_register(host, era_nebula_entry()) == ERA_NEBULA_OK, "register echo_native");
    check(era_nebula_register(host, &kSpyDescriptor) == ERA_NEBULA_OK, "register zero_copy_spy");

    EraNebulaHandle echo_inst = ERA_NEBULA_HANDLE_INVALID;
    EraNebulaHandle spy_inst = ERA_NEBULA_HANDLE_INVALID;
    check(era_nebula_open(host, "echo_native", NULL, &echo_inst) == ERA_NEBULA_OK, "open echo_native");
    check(era_nebula_open(host, "zero_copy_spy", NULL, &spy_inst) == ERA_NEBULA_OK, "open zero_copy_spy");

    /* 2x3 contiguous float64 tensor: 1.5 + 2.5 + 3.0 + 4.0 + 5.0 + 6.0 = 22.0 */
    double data[6] = { 1.5, 2.5, 3.0, 4.0, 5.0, 6.0 };
    int64_t shape[2] = { 2, 3 };
    TensorTracker tracker = { data, NULL, 0 };

    EraDLManagedTensor managed;
    memset(&managed, 0, sizeof(managed));
    managed.dl_tensor.data = data;
    managed.dl_tensor.device.device_type = ERA_DL_CPU;
    managed.dl_tensor.device.device_id = 0;
    managed.dl_tensor.ndim = 2;
    managed.dl_tensor.dtype = era_dl_dtype_make((uint8_t)ERA_DL_FLOAT, 64u, 1u);
    managed.dl_tensor.shape = shape;
    managed.dl_tensor.strides = NULL;
    managed.dl_tensor.byte_offset = 0u;
    managed.manager_ctx = &tracker;
    managed.deleter = tracked_tensor_deleter;

    EraNebulaVal res = era_nebula_val_null();
    check(era_nebula_call_bin(host, echo_inst, "sum_f64_tensor", &managed, NULL, 0u, &res) == ERA_NEBULA_OK,
          "call_bin sum_f64_tensor succeeds");
    check(res.kind == ERA_NEBULA_VAL_F64 && fabs(res.as.f64 - 22.0) < 1e-12, "sum_f64_tensor == 22.0");
    check(tracker.deleter_calls == 1, "tensor deleter called exactly once after call_bin");
    era_nebula_val_release(&res);

    EraNebulaExternalStats st = era_nebula_get_external_stats(host);
    check(st.active_external_bytes == 0u, "tensor external bytes released after call_bin");
    check(st.total_allocated_external_bytes >= sizeof(data), "tensor bytes were tracked during call_bin");

    /* Verify exact same data pointer passes into callee (zero-copy). */
    tracker.observed_data_ptr = NULL;
    tracker.deleter_calls = 0;
    check(era_nebula_call_bin(host, spy_inst, "check_zero_copy", &managed, NULL, 0u, &res) == ERA_NEBULA_OK,
          "call_bin check_zero_copy succeeds");
    check(res.kind == ERA_NEBULA_VAL_BOOL && res.as.b, "zero_copy_spy saw exact same data pointer");
    check(tracker.observed_data_ptr == (void *)data, "observed_data_ptr matches caller buffer");
    check(tracker.deleter_calls == 1, "spy tensor deleter called exactly once");
    era_nebula_val_release(&res);

    /* Ensure deleter still fires once even when target op does not exist. */
    tracker.deleter_calls = 0;
    check(era_nebula_call_bin(host, echo_inst, "nonexistent_op", &managed, NULL, 0u, &res) == ERA_NEBULA_ERR_NOT_FOUND,
          "call_bin nonexistent op returns NOT_FOUND");
    check(tracker.deleter_calls == 1, "tensor deleter called once even on call failure");

    check(era_nebula_close(host, spy_inst) == ERA_NEBULA_OK, "close spy");
    check(era_nebula_close(host, echo_inst) == ERA_NEBULA_OK, "close echo");

    st = era_nebula_get_external_stats(host);
    check(st.active_external_bytes == 0u, "active external bytes == 0 at end of tensor test");
    check(st.total_allocated_external_bytes == st.total_freed_external_bytes, "alloc == freed bytes");
    era_nebula_host_destroy(host);
    check(hook_state.active == 0u, "hook active == 0 after tensor test destroy");
}

static void test_opaque_handles_and_accounting(void) {
    ExtHookState hook_state;
    memset(&hook_state, 0, sizeof(hook_state));
    EraNebulaExternalBytesHook hook = { hook_add, hook_release, &hook_state };

    EraNebulaHost *host = era_nebula_host_create(&hook);
    check(host != NULL, "create host for handle test");
    check(era_nebula_register(host, era_nebula_entry()) == ERA_NEBULA_OK, "register echo_native");

    EraNebulaHandle inst = ERA_NEBULA_HANDLE_INVALID;
    check(era_nebula_open(host, "echo_native", NULL, &inst) == ERA_NEBULA_OK, "open echo_native");

    EraNebulaVal start_args[1] = { era_nebula_val_i64(10) };
    EraNebulaVal h_val = era_nebula_val_null();
    check(era_nebula_call(host, inst, "make_counter_handle", start_args, 1u, &h_val) == ERA_NEBULA_OK,
          "make_counter_handle(10)");
    check(h_val.kind == ERA_NEBULA_VAL_HANDLE && h_val.as.handle != ERA_NEBULA_HANDLE_INVALID,
          "counter handle is valid");

    EraNebulaExternalStats st = era_nebula_get_external_stats(host);
    check(st.active_external_bytes > 0u, "counter handle memory tracked in external bytes");

    EraNebulaVal h_args[1] = { h_val };
    EraNebulaVal out = era_nebula_val_null();
    check(era_nebula_call(host, inst, "counter_next", h_args, 1u, &out) == ERA_NEBULA_OK &&
          out.kind == ERA_NEBULA_VAL_I64 && out.as.i64 == 10, "counter_next #1 == 10");
    check(era_nebula_call(host, inst, "counter_next", h_args, 1u, &out) == ERA_NEBULA_OK &&
          out.kind == ERA_NEBULA_VAL_I64 && out.as.i64 == 11, "counter_next #2 == 11");

    /* Explicit close runs finalizer and prevents use-after-close / double-close. */
    check(era_nebula_close_handle(host, h_val.as.handle) == ERA_NEBULA_OK, "close counter handle");
    check(era_nebula_close_handle(host, h_val.as.handle) == ERA_NEBULA_ERR_INVALID_HANDLE, "reject double close handle");
    check(era_nebula_call(host, inst, "counter_next", h_args, 1u, &out) == ERA_NEBULA_ERR_INVALID_HANDLE,
          "reject use-after-close on counter handle");

    st = era_nebula_get_external_stats(host);
    check(st.active_external_bytes == 0u, "external bytes == 0 after closing handle");

    /* Create a second handle and leave it open; closing instance must finalize it automatically. */
    EraNebulaVal start_args2[1] = { era_nebula_val_i64(99) };
    EraNebulaVal h_val2 = era_nebula_val_null();
    check(era_nebula_call(host, inst, "make_counter_handle", start_args2, 1u, &h_val2) == ERA_NEBULA_OK,
          "make second counter handle");
    check(era_nebula_get_external_stats(host).active_external_bytes > 0u, "second handle tracked");

    check(era_nebula_close(host, inst) == ERA_NEBULA_OK, "close instance auto-finalizes leaked handle");
    st = era_nebula_get_external_stats(host);
    check(st.active_external_bytes == 0u, "external bytes == 0 after instance shutdown");
    check(st.total_allocated_external_bytes == st.total_freed_external_bytes, "alloc == freed bytes at shutdown");

    era_nebula_host_destroy(host);
    check(hook_state.active == 0u, "hook active bytes == 0 after destroy");
    check(hook_state.adds == hook_state.releases, "hook adds == releases");
}

int main(void) {
    test_dlpack_validation();
    test_abi_and_registry();
    test_tensor_zero_copy_and_deleter();
    test_opaque_handles_and_accounting();

    if (g_failures > 0) {
        fprintf(stderr, "test_nebula_abi: %d failure(s)\n", g_failures);
        return 1;
    }
    printf("test_nebula_abi: all checks passed\n");
    return 0;
}
