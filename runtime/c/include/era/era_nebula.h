#ifndef ERA_NEBULA_H
#define ERA_NEBULA_H

/*
 * ERA Native Nebula C ABI (nebula-abi-1).
 *
 * Pure C11, zero third-party dependencies.
 *
 * ABI versioning policy:
 *   - Modules MUST match ERA_NEBULA_ABI_MAJOR exactly (major != 1 rejected).
 *   - Modules with abi_minor <= ERA_NEBULA_ABI_MINOR are accepted.
 *   - Modules requiring a newer abi_minor than the host supports are rejected.
 *
 * Syscall numbers (preserved from .erab v1.5 / docs/decisions/C_RUNTIME_PROPOSAL_2026-12-20.md):
 *   79: open
 *   80: call
 *   81: call_bin
 *   82: close
 *   83: info
 *   84: available
 *
 * Entry symbol convention for native Nebula modules:
 *   const EraNebulaDescriptor *era_nebula_entry(void);
 */

#include "era/dlpack_lite.h"

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define ERA_NEBULA_ABI_TAG            "nebula-abi-1"
#define ERA_NEBULA_ABI_MAJOR          1u
#define ERA_NEBULA_ABI_MINOR          0u

#define ERA_NEBULA_SYSCALL_OPEN       79u
#define ERA_NEBULA_SYSCALL_CALL       80u
#define ERA_NEBULA_SYSCALL_CALL_BIN   81u
#define ERA_NEBULA_SYSCALL_CLOSE      82u
#define ERA_NEBULA_SYSCALL_INFO       83u
#define ERA_NEBULA_SYSCALL_AVAILABLE  84u

typedef uint64_t EraNebulaHandle;
#define ERA_NEBULA_HANDLE_INVALID     ((EraNebulaHandle)0u)

typedef enum EraNebulaStatus {
    ERA_NEBULA_OK                 = 0,
    ERA_NEBULA_ERR_INVALID_ARG    = 1,
    ERA_NEBULA_ERR_NOT_FOUND      = 2,
    ERA_NEBULA_ERR_ABI_MISMATCH   = 3,
    ERA_NEBULA_ERR_ALREADY_EXISTS = 4,
    ERA_NEBULA_ERR_INVALID_HANDLE = 5,
    ERA_NEBULA_ERR_ARITY          = 6,
    ERA_NEBULA_ERR_TYPE           = 7,
    ERA_NEBULA_ERR_OUT_OF_MEMORY  = 8,
    ERA_NEBULA_ERR_OVERFLOW       = 9,
    ERA_NEBULA_ERR_MODULE_ERROR   = 10,
    ERA_NEBULA_ERR_INTERNAL       = 11
} EraNebulaStatus;

typedef enum EraNebulaValKind {
    ERA_NEBULA_VAL_NULL   = 0,
    ERA_NEBULA_VAL_BOOL   = 1,
    ERA_NEBULA_VAL_I64    = 2,
    ERA_NEBULA_VAL_F64    = 3,
    ERA_NEBULA_VAL_UTF8   = 4,
    ERA_NEBULA_VAL_BYTES  = 5,
    ERA_NEBULA_VAL_HANDLE = 6,
    ERA_NEBULA_VAL_TENSOR = 7
} EraNebulaValKind;

typedef struct EraNebulaVal EraNebulaVal;

struct EraNebulaVal {
    EraNebulaValKind kind;
    union {
        bool            b;
        int64_t         i64;
        double          f64;
        struct {
            const char *data;
            size_t      len;
        } utf8;
        struct {
            const uint8_t *data;
            size_t         len;
        } bytes;
        EraNebulaHandle     handle;
        EraDLManagedTensor *tensor;
    } as;
    /* Optional cleanup callback invoked by era_nebula_val_release(). */
    void (*release)(EraNebulaVal *val);
    void  *release_ctx;
    size_t release_size;
};

typedef struct EraNebulaHost EraNebulaHost;
typedef struct EraNebulaHostApi EraNebulaHostApi;

typedef void (*EraNebulaFinalizer)(
    void *ptr,
    const EraNebulaHostApi *host,
    void *host_ctx);

typedef EraNebulaStatus (*EraNebulaFn)(
    const EraNebulaHostApi *host,
    void *host_ctx,
    void *module_ctx,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result);

typedef struct EraNebulaFnEntry {
    const char  *name;
    uint32_t     min_args;
    uint32_t     max_args;
    EraNebulaFn  fn;
} EraNebulaFnEntry;

struct EraNebulaHostApi {
    uint32_t abi_major;
    uint32_t abi_minor;

    /* Record a structured error status and message on the host. */
    void (*set_error)(void *host_ctx, EraNebulaStatus status, const char *message);

    /* Allocate zeroed memory and increment external bytes accounting. */
    void *(*alloc_bytes)(void *host_ctx, size_t bytes);

    /* Free memory previously allocated by alloc_bytes and decrement accounting. */
    void (*free_bytes)(void *host_ctx, void *ptr, size_t bytes);

    /* Manually track/untrack external memory (e.g., third-party tensor buffers). */
    void (*track_external_bytes)(void *host_ctx, size_t bytes);
    void (*untrack_external_bytes)(void *host_ctx, size_t bytes);

    /* Dynamically register a named function on the currently opening instance. */
    EraNebulaStatus (*register_function)(
        void *host_ctx,
        const char *name,
        uint32_t min_args,
        uint32_t max_args,
        EraNebulaFn fn);

    /*
     * Create an opaque handle owned by the active module instance.
     * external_bytes is added to host external bytes accounting on creation
     * and subtracted automatically when the finalizer runs (pass 0 if the
     * backing memory was already allocated via alloc_bytes).
     */
    EraNebulaStatus (*create_handle)(
        void *host_ctx,
        uint32_t type_tag,
        void *ptr,
        size_t external_bytes,
        EraNebulaFinalizer finalizer,
        EraNebulaHandle *out_handle);

    /* Resolve an active opaque handle, validating type_tag (0 matches any). */
    EraNebulaStatus (*get_handle)(
        void *host_ctx,
        EraNebulaHandle handle,
        uint32_t expected_type_tag,
        void **out_ptr);

    /* Explicitly close an opaque handle and invoke its finalizer immediately. */
    EraNebulaStatus (*close_handle)(
        void *host_ctx,
        EraNebulaHandle handle);

    /* Convenience constructors for host-owned values (tracked in external bytes). */
    EraNebulaStatus (*make_owned_utf8)(
        void *host_ctx,
        const char *data,
        size_t len,
        EraNebulaVal *out_val);

    EraNebulaStatus (*make_owned_bytes)(
        void *host_ctx,
        const uint8_t *data,
        size_t len,
        EraNebulaVal *out_val);

    /*
     * Wrap a DLManagedTensor in an EraNebulaVal transferring ownership to the
     * value. era_nebula_val_release() guarantees deleter() runs once and
     * external_bytes (if > 0) is untracked.
     */
    EraNebulaStatus (*take_tensor)(
        void *host_ctx,
        EraDLManagedTensor *managed,
        size_t external_bytes,
        EraNebulaVal *out_val);
};

typedef struct EraNebulaDescriptor {
    const char *name;
    const char *version;
    uint32_t    abi_major;
    uint32_t    abi_minor;
    EraNebulaStatus (*init)(
        const EraNebulaHostApi *host,
        void *host_ctx,
        const char *config_json,
        void **out_module_ctx);
    void (*shutdown)(
        const EraNebulaHostApi *host,
        void *host_ctx,
        void *module_ctx);
    const EraNebulaFnEntry *functions;
    size_t                  function_count;
} EraNebulaDescriptor;

/* Standard module entry symbol signature. */
typedef const EraNebulaDescriptor *(*EraNebulaEntryFn)(void);

/*
 * Optional bridge hooks to connect external bytes accounting to a generational
 * GC heap (e.g., era_gen_add_external_bytes / era_gen_release_external_bytes).
 */
typedef struct EraNebulaExternalBytesHook {
    void (*on_add)(size_t bytes, void *ctx);
    void (*on_release)(size_t bytes, void *ctx);
    void  *ctx;
} EraNebulaExternalBytesHook;

typedef struct EraNebulaExternalStats {
    size_t   active_external_bytes;
    uint64_t total_allocated_external_bytes;
    uint64_t total_freed_external_bytes;
} EraNebulaExternalStats;

/* Value helpers */
static inline EraNebulaVal era_nebula_val_null(void) {
    EraNebulaVal v;
    v.kind = ERA_NEBULA_VAL_NULL;
    v.as.i64 = 0;
    v.release = NULL;
    v.release_ctx = NULL;
    v.release_size = 0u;
    return v;
}

static inline EraNebulaVal era_nebula_val_bool(bool b) {
    EraNebulaVal v = era_nebula_val_null();
    v.kind = ERA_NEBULA_VAL_BOOL;
    v.as.b = b;
    return v;
}

static inline EraNebulaVal era_nebula_val_i64(int64_t i) {
    EraNebulaVal v = era_nebula_val_null();
    v.kind = ERA_NEBULA_VAL_I64;
    v.as.i64 = i;
    return v;
}

static inline EraNebulaVal era_nebula_val_f64(double d) {
    EraNebulaVal v = era_nebula_val_null();
    v.kind = ERA_NEBULA_VAL_F64;
    v.as.f64 = d;
    return v;
}

static inline EraNebulaVal era_nebula_val_utf8_borrowed(const char *data, size_t len) {
    EraNebulaVal v = era_nebula_val_null();
    v.kind = ERA_NEBULA_VAL_UTF8;
    v.as.utf8.data = data;
    v.as.utf8.len = len;
    return v;
}

static inline EraNebulaVal era_nebula_val_bytes_borrowed(const uint8_t *data, size_t len) {
    EraNebulaVal v = era_nebula_val_null();
    v.kind = ERA_NEBULA_VAL_BYTES;
    v.as.bytes.data = data;
    v.as.bytes.len = len;
    return v;
}

static inline EraNebulaVal era_nebula_val_handle(EraNebulaHandle handle) {
    EraNebulaVal v = era_nebula_val_null();
    v.kind = ERA_NEBULA_VAL_HANDLE;
    v.as.handle = handle;
    return v;
}

static inline EraNebulaVal era_nebula_val_tensor_borrowed(EraDLManagedTensor *tensor) {
    EraNebulaVal v = era_nebula_val_null();
    v.kind = ERA_NEBULA_VAL_TENSOR;
    v.as.tensor = tensor;
    return v;
}

static inline void era_nebula_val_release(EraNebulaVal *val) {
    if (val == NULL) {
        return;
    }
    if (val->release != NULL) {
        void (*fn)(EraNebulaVal *) = val->release;
        val->release = NULL;
        fn(val);
    }
    *val = era_nebula_val_null();
}

/* Host lifecycle & module registry */
EraNebulaHost *era_nebula_host_create(const EraNebulaExternalBytesHook *ext_hook);
void era_nebula_host_destroy(EraNebulaHost *host);

EraNebulaStatus era_nebula_register(
    EraNebulaHost *host,
    const EraNebulaDescriptor *descriptor);

/*
 * Dynamically load a native Nebula shared library (.so / .dylib) from an
 * explicit, caller-verified filesystem path.
 *
 * Safety rules:
 *   - library_path MUST contain '/' (no implicit LD_LIBRARY_PATH/system lookup)
 *     and MUST NOT contain ".." path segments.
 *   - Path must refer to a regular file.
 *   - Exports symbol "era_nebula_entry" returning const EraNebulaDescriptor *.
 *   - If expected_id is non-NULL and non-empty, descriptor->name must match exactly.
 *   - Loaded native code runs in-process (unsandboxed).
 */
EraNebulaStatus era_nebula_load_library(
    EraNebulaHost *host,
    const char *expected_id,
    const char *library_path);

/* Generic Nebula syscall operations (79..84) */
EraNebulaStatus era_nebula_open(
    EraNebulaHost *host,
    const char *nebula_id,
    const char *config_json,
    EraNebulaHandle *out_instance);

EraNebulaStatus era_nebula_call(
    EraNebulaHost *host,
    EraNebulaHandle instance,
    const char *op,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result);

/*
 * Binary/tensor fast path (syscall 81).
 *
 * Takes ownership of input_tensor (if non-NULL): validates it, tracks its
 * contiguous byte size as external memory during the call, passes it as
 * args[0] (zero-copy) ahead of extra_args, and guarantees input_tensor->deleter
 * is invoked once and its external bytes are released when ownership ends.
 */
EraNebulaStatus era_nebula_call_bin(
    EraNebulaHost *host,
    EraNebulaHandle instance,
    const char *op,
    EraDLManagedTensor *input_tensor,
    const EraNebulaVal *extra_args,
    size_t extra_arg_count,
    EraNebulaVal *out_result);

EraNebulaStatus era_nebula_close(
    EraNebulaHost *host,
    EraNebulaHandle instance);

EraNebulaStatus era_nebula_info(
    EraNebulaHost *host,
    const char *nebula_id,
    char *out_buf,
    size_t out_cap);

bool era_nebula_available(
    const EraNebulaHost *host,
    const char *nebula_id);

/* Opaque handle helper for host callers */
EraNebulaStatus era_nebula_close_handle(
    EraNebulaHost *host,
    EraNebulaHandle handle);

/* Diagnostics & accounting */
EraNebulaExternalStats era_nebula_get_external_stats(const EraNebulaHost *host);
EraNebulaStatus era_nebula_last_error_status(const EraNebulaHost *host);
const char *era_nebula_last_error(const EraNebulaHost *host);
const char *era_nebula_status_str(EraNebulaStatus status);

#ifdef __cplusplus
}
#endif

#endif /* ERA_NEBULA_H */
