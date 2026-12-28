#if defined(ERA_ENABLE_DLOPEN)
#ifndef _POSIX_C_SOURCE
#define _POSIX_C_SOURCE 200809L
#endif
#endif

#include "era/era_nebula.h"

#include <inttypes.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifdef ERA_ENABLE_DLOPEN
#include <dlfcn.h>
#include <sys/stat.h>
#endif

#define ERA_NEBULA_MAX_SLOTS 1048576u

typedef struct RegisteredModule {
    const EraNebulaDescriptor *desc;
    void                      *dl_handle;
} RegisteredModule;

typedef struct DynFnEntry {
    char        *name;
    uint32_t     min_args;
    uint32_t     max_args;
    EraNebulaFn  fn;
} DynFnEntry;

typedef struct InstanceSlot {
    bool                        active;
    uint32_t                    generation;
    const EraNebulaDescriptor  *desc;
    void                       *module_ctx;
    DynFnEntry                 *funcs;
    size_t                      func_count;
    size_t                      func_cap;
} InstanceSlot;

typedef struct ObjectHandleSlot {
    bool                active;
    uint32_t            generation;
    EraNebulaHandle     owner_instance;
    uint32_t            type_tag;
    void               *ptr;
    size_t              external_bytes;
    EraNebulaFinalizer  finalizer;
} ObjectHandleSlot;

struct EraNebulaHost {
    EraNebulaHostApi            api;
    EraNebulaExternalBytesHook  ext_hook;
    EraNebulaExternalStats      ext_stats;

    RegisteredModule           *modules;
    size_t                      module_count;
    size_t                      module_cap;

    InstanceSlot               *instances;
    size_t                      instance_count;
    size_t                      instance_cap;

    ObjectHandleSlot           *handles;
    size_t                      handle_count;
    size_t                      handle_cap;

    EraNebulaHandle             active_instance;
    bool                        in_init;

    EraNebulaStatus             last_status;
    char                        last_error[256];
};

static void copy_cstr(char *dst, size_t dst_cap, const char *src) {
    if (dst == NULL || dst_cap == 0u) {
        return;
    }
    if (src == NULL) {
        dst[0] = '\0';
        return;
    }
    size_t len = strlen(src);
    if (len >= dst_cap) {
        len = dst_cap - 1u;
    }
    if (len > 0u) {
        memcpy(dst, src, len);
    }
    dst[len] = '\0';
}

static char *dup_cstr(const char *src) {
    if (src == NULL) {
        return NULL;
    }
    size_t len = strlen(src);
    if (len == SIZE_MAX) {
        return NULL;
    }
    char *copy = (char *)malloc(len + 1u);
    if (copy == NULL) {
        return NULL;
    }
    if (len > 0u) {
        memcpy(copy, src, len);
    }
    copy[len] = '\0';
    return copy;
}

static void host_set_error(void *host_ctx, EraNebulaStatus status, const char *message) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (host == NULL) {
        return;
    }
    host->last_status = status;
    if (message != NULL && message[0] != '\0') {
        copy_cstr(host->last_error, sizeof(host->last_error), message);
    } else if (status == ERA_NEBULA_OK) {
        host->last_error[0] = '\0';
    } else {
        copy_cstr(host->last_error, sizeof(host->last_error), era_nebula_status_str(status));
    }
}

static void clear_error(EraNebulaHost *host) {
    if (host == NULL) {
        return;
    }
    host->last_status = ERA_NEBULA_OK;
    host->last_error[0] = '\0';
}

static EraNebulaHandle pack_handle(size_t index, uint32_t generation) {
    return ((EraNebulaHandle)generation << 32) | (EraNebulaHandle)(index + 1u);
}

static bool unpack_handle(EraNebulaHandle handle, size_t count, size_t *out_index, uint32_t *out_gen) {
    if (handle == ERA_NEBULA_HANDLE_INVALID || out_index == NULL || out_gen == NULL) {
        return false;
    }
    uint32_t gen = (uint32_t)(handle >> 32);
    uint32_t idx1 = (uint32_t)(handle & 0xFFFFFFFFu);
    if (gen == 0u || idx1 == 0u) {
        return false;
    }
    size_t idx = (size_t)(idx1 - 1u);
    if (idx >= count) {
        return false;
    }
    *out_index = idx;
    *out_gen = gen;
    return true;
}

static uint32_t next_generation(uint32_t current) {
    return (current == UINT32_MAX) ? 1u : (current + 1u);
}

static InstanceSlot *resolve_instance(EraNebulaHost *host, EraNebulaHandle handle) {
    if (host == NULL) {
        return NULL;
    }
    size_t idx = 0u;
    uint32_t gen = 0u;
    if (!unpack_handle(handle, host->instance_count, &idx, &gen)) {
        return NULL;
    }
    InstanceSlot *slot = &host->instances[idx];
    if (!slot->active || slot->generation != gen) {
        return NULL;
    }
    return slot;
}

static ObjectHandleSlot *resolve_object_handle(EraNebulaHost *host, EraNebulaHandle handle) {
    if (host == NULL) {
        return NULL;
    }
    size_t idx = 0u;
    uint32_t gen = 0u;
    if (!unpack_handle(handle, host->handle_count, &idx, &gen)) {
        return NULL;
    }
    ObjectHandleSlot *slot = &host->handles[idx];
    if (!slot->active || slot->generation != gen) {
        return NULL;
    }
    return slot;
}

static void add_external_bytes(EraNebulaHost *host, size_t bytes) {
    if (host == NULL || bytes == 0u) {
        return;
    }
    if (host->ext_stats.active_external_bytes > SIZE_MAX - bytes) {
        host->ext_stats.active_external_bytes = SIZE_MAX;
    } else {
        host->ext_stats.active_external_bytes += bytes;
    }
    if (host->ext_stats.total_allocated_external_bytes > UINT64_MAX - (uint64_t)bytes) {
        host->ext_stats.total_allocated_external_bytes = UINT64_MAX;
    } else {
        host->ext_stats.total_allocated_external_bytes += (uint64_t)bytes;
    }
    if (host->ext_hook.on_add != NULL) {
        host->ext_hook.on_add(bytes, host->ext_hook.ctx);
    }
}

static void release_external_bytes(EraNebulaHost *host, size_t bytes) {
    if (host == NULL || bytes == 0u) {
        return;
    }
    size_t actual = bytes;
    if (actual > host->ext_stats.active_external_bytes) {
        actual = host->ext_stats.active_external_bytes;
    }
    host->ext_stats.active_external_bytes -= actual;
    if (host->ext_stats.total_freed_external_bytes > UINT64_MAX - (uint64_t)actual) {
        host->ext_stats.total_freed_external_bytes = UINT64_MAX;
    } else {
        host->ext_stats.total_freed_external_bytes += (uint64_t)actual;
    }
    if (host->ext_hook.on_release != NULL) {
        host->ext_hook.on_release(actual, host->ext_hook.ctx);
    }
}

static void *host_alloc_bytes(void *host_ctx, size_t bytes) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (host == NULL || bytes == 0u) {
        return NULL;
    }
    void *ptr = calloc(1u, bytes);
    if (ptr == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory in nebula alloc_bytes");
        return NULL;
    }
    add_external_bytes(host, bytes);
    return ptr;
}

static void host_free_bytes(void *host_ctx, void *ptr, size_t bytes) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (ptr == NULL) {
        return;
    }
    free(ptr);
    if (host != NULL) {
        release_external_bytes(host, bytes);
    }
}

static void host_track_external_bytes(void *host_ctx, size_t bytes) {
    add_external_bytes((EraNebulaHost *)host_ctx, bytes);
}

static void host_untrack_external_bytes(void *host_ctx, size_t bytes) {
    release_external_bytes((EraNebulaHost *)host_ctx, bytes);
}

static void owned_utf8_release(EraNebulaVal *val) {
    if (val == NULL) {
        return;
    }
    EraNebulaHost *host = (EraNebulaHost *)val->release_ctx;
    void *ptr = (void *)(uintptr_t)val->as.utf8.data;
    size_t sz = val->release_size;
    val->as.utf8.data = NULL;
    val->as.utf8.len = 0u;
    val->release_ctx = NULL;
    val->release_size = 0u;
    if (ptr != NULL) {
        host_free_bytes(host, ptr, sz);
    }
}

static void owned_bytes_release(EraNebulaVal *val) {
    if (val == NULL) {
        return;
    }
    EraNebulaHost *host = (EraNebulaHost *)val->release_ctx;
    void *ptr = (void *)(uintptr_t)val->as.bytes.data;
    size_t sz = val->release_size;
    val->as.bytes.data = NULL;
    val->as.bytes.len = 0u;
    val->release_ctx = NULL;
    val->release_size = 0u;
    if (ptr != NULL) {
        host_free_bytes(host, ptr, sz);
    }
}

static void owned_tensor_release(EraNebulaVal *val) {
    if (val == NULL) {
        return;
    }
    EraNebulaHost *host = (EraNebulaHost *)val->release_ctx;
    size_t sz = val->release_size;
    val->release_ctx = NULL;
    val->release_size = 0u;
    era_dl_managed_tensor_release(&val->as.tensor);
    if (host != NULL && sz > 0u) {
        release_external_bytes(host, sz);
    }
}

static EraNebulaStatus host_make_owned_utf8(
    void *host_ctx,
    const char *data,
    size_t len,
    EraNebulaVal *out_val) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (host == NULL || out_val == NULL || (data == NULL && len > 0u)) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to make_owned_utf8");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    if (len == SIZE_MAX) {
        host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "utf8 length overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    size_t alloc_size = len + 1u;
    char *buf = (char *)host_alloc_bytes(host, alloc_size);
    if (buf == NULL) {
        return ERA_NEBULA_ERR_OUT_OF_MEMORY;
    }
    if (len > 0u) {
        memcpy(buf, data, len);
    }
    buf[len] = '\0';

    *out_val = era_nebula_val_utf8_borrowed(buf, len);
    out_val->release = owned_utf8_release;
    out_val->release_ctx = host;
    out_val->release_size = alloc_size;
    return ERA_NEBULA_OK;
}

static EraNebulaStatus host_make_owned_bytes(
    void *host_ctx,
    const uint8_t *data,
    size_t len,
    EraNebulaVal *out_val) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (host == NULL || out_val == NULL || (data == NULL && len > 0u)) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to make_owned_bytes");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    if (len == 0u) {
        *out_val = era_nebula_val_bytes_borrowed(NULL, 0u);
        return ERA_NEBULA_OK;
    }
    uint8_t *buf = (uint8_t *)host_alloc_bytes(host, len);
    if (buf == NULL) {
        return ERA_NEBULA_ERR_OUT_OF_MEMORY;
    }
    memcpy(buf, data, len);

    *out_val = era_nebula_val_bytes_borrowed(buf, len);
    out_val->release = owned_bytes_release;
    out_val->release_ctx = host;
    out_val->release_size = len;
    return ERA_NEBULA_OK;
}

static EraNebulaStatus host_take_tensor(
    void *host_ctx,
    EraDLManagedTensor *managed,
    size_t external_bytes,
    EraNebulaVal *out_val) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (host == NULL || managed == NULL || out_val == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to take_tensor");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    add_external_bytes(host, external_bytes);
    *out_val = era_nebula_val_tensor_borrowed(managed);
    out_val->release = owned_tensor_release;
    out_val->release_ctx = host;
    out_val->release_size = external_bytes;
    return ERA_NEBULA_OK;
}

static bool instance_add_fn(
    InstanceSlot *inst,
    const char *name,
    uint32_t min_args,
    uint32_t max_args,
    EraNebulaFn fn,
    EraNebulaStatus *out_status) {
    if (inst == NULL || name == NULL || name[0] == '\0' || fn == NULL || min_args > max_args) {
        if (out_status != NULL) *out_status = ERA_NEBULA_ERR_INVALID_ARG;
        return false;
    }
    for (size_t i = 0u; i < inst->func_count; i++) {
        if (strcmp(inst->funcs[i].name, name) == 0) {
            if (out_status != NULL) *out_status = ERA_NEBULA_ERR_ALREADY_EXISTS;
            return false;
        }
    }
    if (inst->func_count == inst->func_cap) {
        size_t new_cap = (inst->func_cap == 0u) ? 8u : inst->func_cap * 2u;
        if (new_cap < inst->func_cap || new_cap > SIZE_MAX / sizeof(DynFnEntry)) {
            if (out_status != NULL) *out_status = ERA_NEBULA_ERR_OVERFLOW;
            return false;
        }
        DynFnEntry *grown = (DynFnEntry *)realloc(inst->funcs, new_cap * sizeof(DynFnEntry));
        if (grown == NULL) {
            if (out_status != NULL) *out_status = ERA_NEBULA_ERR_OUT_OF_MEMORY;
            return false;
        }
        inst->funcs = grown;
        inst->func_cap = new_cap;
    }
    char *name_copy = dup_cstr(name);
    if (name_copy == NULL) {
        if (out_status != NULL) *out_status = ERA_NEBULA_ERR_OUT_OF_MEMORY;
        return false;
    }
    DynFnEntry *entry = &inst->funcs[inst->func_count++];
    entry->name = name_copy;
    entry->min_args = min_args;
    entry->max_args = max_args;
    entry->fn = fn;
    if (out_status != NULL) *out_status = ERA_NEBULA_OK;
    return true;
}

static void instance_free_funcs(InstanceSlot *inst) {
    if (inst == NULL) {
        return;
    }
    for (size_t i = 0u; i < inst->func_count; i++) {
        free(inst->funcs[i].name);
    }
    free(inst->funcs);
    inst->funcs = NULL;
    inst->func_count = 0u;
    inst->func_cap = 0u;
}

static EraNebulaStatus host_register_function(
    void *host_ctx,
    const char *name,
    uint32_t min_args,
    uint32_t max_args,
    EraNebulaFn fn) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (host == NULL || !host->in_init) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "register_function is only valid during module init");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    InstanceSlot *inst = resolve_instance(host, host->active_instance);
    if (inst == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_HANDLE, "no active module instance");
        return ERA_NEBULA_ERR_INVALID_HANDLE;
    }
    EraNebulaStatus st = ERA_NEBULA_OK;
    if (!instance_add_fn(inst, name, min_args, max_args, fn, &st)) {
        host_set_error(host, st, "failed to register nebula function");
    }
    return st;
}

static EraNebulaStatus host_create_handle(
    void *host_ctx,
    uint32_t type_tag,
    void *ptr,
    size_t external_bytes,
    EraNebulaFinalizer finalizer,
    EraNebulaHandle *out_handle) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (host == NULL || out_handle == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to create_handle");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    *out_handle = ERA_NEBULA_HANDLE_INVALID;

    size_t idx = host->handle_count;
    for (size_t i = 0u; i < host->handle_count; i++) {
        if (!host->handles[i].active) {
            idx = i;
            break;
        }
    }
    if (idx == host->handle_count) {
        if (host->handle_count >= ERA_NEBULA_MAX_SLOTS) {
            host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "handle table limit reached");
            return ERA_NEBULA_ERR_OVERFLOW;
        }
        if (host->handle_count == host->handle_cap) {
            size_t new_cap = (host->handle_cap == 0u) ? 16u : host->handle_cap * 2u;
            if (new_cap > ERA_NEBULA_MAX_SLOTS) {
                new_cap = ERA_NEBULA_MAX_SLOTS;
            }
            if (new_cap > SIZE_MAX / sizeof(ObjectHandleSlot)) {
                host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "handle table size overflow");
                return ERA_NEBULA_ERR_OVERFLOW;
            }
            ObjectHandleSlot *grown = (ObjectHandleSlot *)realloc(
                host->handles,
                new_cap * sizeof(ObjectHandleSlot));
            if (grown == NULL) {
                host_set_error(host, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory growing handle table");
                return ERA_NEBULA_ERR_OUT_OF_MEMORY;
            }
            host->handles = grown;
            host->handle_cap = new_cap;
        }
        ObjectHandleSlot *fresh = &host->handles[host->handle_count++];
        memset(fresh, 0, sizeof(*fresh));
        fresh->generation = 1u;
    }

    ObjectHandleSlot *slot = &host->handles[idx];
    if (slot->generation == 0u) {
        slot->generation = 1u;
    }
    slot->active = true;
    slot->owner_instance = host->active_instance;
    slot->type_tag = type_tag;
    slot->ptr = ptr;
    slot->external_bytes = external_bytes;
    slot->finalizer = finalizer;

    add_external_bytes(host, external_bytes);
    *out_handle = pack_handle(idx, slot->generation);
    return ERA_NEBULA_OK;
}

static EraNebulaStatus host_get_handle(
    void *host_ctx,
    EraNebulaHandle handle,
    uint32_t expected_type_tag,
    void **out_ptr) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (host == NULL || out_ptr == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to get_handle");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    ObjectHandleSlot *slot = resolve_object_handle(host, handle);
    if (slot == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_HANDLE, "invalid or closed handle");
        return ERA_NEBULA_ERR_INVALID_HANDLE;
    }
    if (expected_type_tag != 0u && slot->type_tag != expected_type_tag) {
        host_set_error(host, ERA_NEBULA_ERR_TYPE, "handle type tag mismatch");
        return ERA_NEBULA_ERR_TYPE;
    }
    *out_ptr = slot->ptr;
    return ERA_NEBULA_OK;
}

static void finalize_handle_slot(EraNebulaHost *host, ObjectHandleSlot *slot) {
    if (host == NULL || slot == NULL || !slot->active) {
        return;
    }
    void *ptr = slot->ptr;
    size_t ext = slot->external_bytes;
    EraNebulaFinalizer fin = slot->finalizer;

    /* Mark inactive and bump generation before running finalizer (re-entrancy safety). */
    slot->active = false;
    slot->generation = next_generation(slot->generation);
    slot->owner_instance = ERA_NEBULA_HANDLE_INVALID;
    slot->type_tag = 0u;
    slot->ptr = NULL;
    slot->external_bytes = 0u;
    slot->finalizer = NULL;

    if (fin != NULL) {
        fin(ptr, &host->api, host);
    }
    if (ext > 0u) {
        release_external_bytes(host, ext);
    }
}

static EraNebulaStatus host_close_handle(void *host_ctx, EraNebulaHandle handle) {
    EraNebulaHost *host = (EraNebulaHost *)host_ctx;
    if (host == NULL) {
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    ObjectHandleSlot *slot = resolve_object_handle(host, handle);
    if (slot == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_HANDLE, "invalid or already closed handle");
        return ERA_NEBULA_ERR_INVALID_HANDLE;
    }
    finalize_handle_slot(host, slot);
    return ERA_NEBULA_OK;
}

static EraNebulaStatus check_abi_compat(const EraNebulaDescriptor *desc) {
    if (desc == NULL) {
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    if (desc->abi_major != ERA_NEBULA_ABI_MAJOR) {
        return ERA_NEBULA_ERR_ABI_MISMATCH;
    }
    if (desc->abi_minor > ERA_NEBULA_ABI_MINOR) {
        return ERA_NEBULA_ERR_ABI_MISMATCH;
    }
    return ERA_NEBULA_OK;
}

static const EraNebulaDescriptor *find_module(const EraNebulaHost *host, const char *nebula_id) {
    if (host == NULL || nebula_id == NULL || nebula_id[0] == '\0') {
        return NULL;
    }
    for (size_t i = 0u; i < host->module_count; i++) {
        if (strcmp(host->modules[i].desc->name, nebula_id) == 0) {
            return host->modules[i].desc;
        }
    }
    return NULL;
}

static void close_instance_slot(EraNebulaHost *host, size_t idx) {
    if (host == NULL || idx >= host->instance_count) {
        return;
    }
    InstanceSlot *slot = &host->instances[idx];
    if (!slot->active) {
        return;
    }
    EraNebulaHandle inst_handle = pack_handle(idx, slot->generation);
    const EraNebulaDescriptor *desc = slot->desc;
    void *module_ctx = slot->module_ctx;
    DynFnEntry *funcs = slot->funcs;
    size_t func_count = slot->func_count;

    /* Finalize all live object handles owned by this instance before shutdown. */
    for (size_t i = 0u; i < host->handle_count; i++) {
        if (host->handles[i].active && host->handles[i].owner_instance == inst_handle) {
            finalize_handle_slot(host, &host->handles[i]);
        }
    }

    slot->active = false;
    slot->generation = next_generation(slot->generation);
    slot->desc = NULL;
    slot->module_ctx = NULL;
    slot->funcs = NULL;
    slot->func_count = 0u;
    slot->func_cap = 0u;

    if (desc != NULL && desc->shutdown != NULL) {
        EraNebulaHandle prev_active = host->active_instance;
        host->active_instance = inst_handle;
        desc->shutdown(&host->api, host, module_ctx);
        host->active_instance = prev_active;
    }

    for (size_t i = 0u; i < func_count; i++) {
        free(funcs[i].name);
    }
    free(funcs);
}

EraNebulaHost *era_nebula_host_create(const EraNebulaExternalBytesHook *ext_hook) {
    EraNebulaHost *host = (EraNebulaHost *)calloc(1u, sizeof(EraNebulaHost));
    if (host == NULL) {
        return NULL;
    }
    if (ext_hook != NULL) {
        host->ext_hook = *ext_hook;
    }
    host->api.abi_major = ERA_NEBULA_ABI_MAJOR;
    host->api.abi_minor = ERA_NEBULA_ABI_MINOR;
    host->api.set_error = host_set_error;
    host->api.alloc_bytes = host_alloc_bytes;
    host->api.free_bytes = host_free_bytes;
    host->api.track_external_bytes = host_track_external_bytes;
    host->api.untrack_external_bytes = host_untrack_external_bytes;
    host->api.register_function = host_register_function;
    host->api.create_handle = host_create_handle;
    host->api.get_handle = host_get_handle;
    host->api.close_handle = host_close_handle;
    host->api.make_owned_utf8 = host_make_owned_utf8;
    host->api.make_owned_bytes = host_make_owned_bytes;
    host->api.take_tensor = host_take_tensor;
    return host;
}

void era_nebula_host_destroy(EraNebulaHost *host) {
    if (host == NULL) {
        return;
    }
    for (size_t i = 0u; i < host->instance_count; i++) {
        if (host->instances[i].active) {
            close_instance_slot(host, i);
        }
    }
    /* Finalize any handles created outside an active instance. */
    for (size_t i = 0u; i < host->handle_count; i++) {
        if (host->handles[i].active) {
            finalize_handle_slot(host, &host->handles[i]);
        }
    }
    free(host->handles);
    free(host->instances);
#ifdef ERA_ENABLE_DLOPEN
    for (size_t i = host->module_count; i > 0u; i--) {
        if (host->modules[i - 1u].dl_handle != NULL) {
            (void)dlclose(host->modules[i - 1u].dl_handle);
            host->modules[i - 1u].dl_handle = NULL;
        }
    }
#endif
    free(host->modules);
    free(host);
}

EraNebulaStatus era_nebula_register(
    EraNebulaHost *host,
    const EraNebulaDescriptor *descriptor) {
    if (host == NULL || descriptor == NULL || descriptor->name == NULL || descriptor->name[0] == '\0') {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid nebula descriptor");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    clear_error(host);

    EraNebulaStatus abi_st = check_abi_compat(descriptor);
    if (abi_st != ERA_NEBULA_OK) {
        char msg[160];
        snprintf(
            msg,
            sizeof(msg),
            "nebula ABI mismatch: module '%s' declares %u.%u, host requires major %u (minor <= %u)",
            descriptor->name,
            descriptor->abi_major,
            descriptor->abi_minor,
            ERA_NEBULA_ABI_MAJOR,
            ERA_NEBULA_ABI_MINOR);
        host_set_error(host, abi_st, msg);
        return abi_st;
    }

    if (descriptor->function_count > 0u && descriptor->functions == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "descriptor functions table is NULL");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    for (size_t i = 0u; i < descriptor->function_count; i++) {
        const EraNebulaFnEntry *e = &descriptor->functions[i];
        if (e->name == NULL || e->name[0] == '\0' || e->fn == NULL || e->min_args > e->max_args) {
            host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid function entry in descriptor");
            return ERA_NEBULA_ERR_INVALID_ARG;
        }
        for (size_t j = 0u; j < i; j++) {
            if (strcmp(descriptor->functions[j].name, e->name) == 0) {
                host_set_error(host, ERA_NEBULA_ERR_ALREADY_EXISTS, "duplicate function name in descriptor");
                return ERA_NEBULA_ERR_ALREADY_EXISTS;
            }
        }
    }

    if (find_module(host, descriptor->name) != NULL) {
        host_set_error(host, ERA_NEBULA_ERR_ALREADY_EXISTS, "nebula module already registered");
        return ERA_NEBULA_ERR_ALREADY_EXISTS;
    }

    if (host->module_count == host->module_cap) {
        size_t new_cap = (host->module_cap == 0u) ? 8u : host->module_cap * 2u;
        if (new_cap < host->module_cap || new_cap > SIZE_MAX / sizeof(RegisteredModule)) {
            host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "module registry overflow");
            return ERA_NEBULA_ERR_OVERFLOW;
        }
        RegisteredModule *grown = (RegisteredModule *)realloc(
            host->modules,
            new_cap * sizeof(RegisteredModule));
        if (grown == NULL) {
            host_set_error(host, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory registering nebula");
            return ERA_NEBULA_ERR_OUT_OF_MEMORY;
        }
        host->modules = grown;
        host->module_cap = new_cap;
    }

    RegisteredModule *slot = &host->modules[host->module_count++];
    slot->desc = descriptor;
    slot->dl_handle = NULL;
    return ERA_NEBULA_OK;
}

#ifdef ERA_ENABLE_DLOPEN
static bool has_dotdot_segment(const char *path) {
    const char *p = path;
    while (*p != '\0') {
        while (*p == '/') {
            p++;
        }
        if (*p == '\0') {
            break;
        }
        const char *seg_start = p;
        while (*p != '\0' && *p != '/') {
            p++;
        }
        size_t seg_len = (size_t)(p - seg_start);
        if (seg_len == 2u && seg_start[0] == '.' && seg_start[1] == '.') {
            return true;
        }
    }
    return false;
}
#endif

EraNebulaStatus era_nebula_load_library(
    EraNebulaHost *host,
    const char *expected_id,
    const char *library_path) {
    if (host == NULL || library_path == NULL || library_path[0] == '\0') {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to era_nebula_load_library");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    clear_error(host);

#ifdef ERA_ENABLE_DLOPEN
    if (strchr(library_path, '/') == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "nebula library path must contain '/'");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    if (has_dotdot_segment(library_path)) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "nebula library path must not contain '..' segments");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }

    struct stat st;
    if (stat(library_path, &st) != 0 || !S_ISREG(st.st_mode)) {
        host_set_error(host, ERA_NEBULA_ERR_NOT_FOUND, "nebula library path does not refer to a regular file");
        return ERA_NEBULA_ERR_NOT_FOUND;
    }

    (void)dlerror();
    void *handle = dlopen(library_path, RTLD_NOW | RTLD_LOCAL);
    if (handle == NULL) {
        const char *err = dlerror();
        host_set_error(
            host,
            ERA_NEBULA_ERR_MODULE_ERROR,
            (err != NULL && err[0] != '\0') ? err : "dlopen failed");
        return ERA_NEBULA_ERR_MODULE_ERROR;
    }

    (void)dlerror();
    void *sym = dlsym(handle, "era_nebula_entry");
    const char *sym_err = dlerror();
    if (sym_err != NULL || sym == NULL) {
        (void)dlclose(handle);
        host_set_error(
            host,
            ERA_NEBULA_ERR_MODULE_ERROR,
            (sym_err != NULL && sym_err[0] != '\0') ? sym_err : "missing era_nebula_entry symbol");
        return ERA_NEBULA_ERR_MODULE_ERROR;
    }

    EraNebulaEntryFn entry_fn = NULL;
    memcpy(&entry_fn, &sym, sizeof(entry_fn));
    const EraNebulaDescriptor *desc = entry_fn();
    if (desc == NULL) {
        (void)dlclose(handle);
        host_set_error(host, ERA_NEBULA_ERR_MODULE_ERROR, "era_nebula_entry returned NULL");
        return ERA_NEBULA_ERR_MODULE_ERROR;
    }

    if (expected_id != NULL && expected_id[0] != '\0') {
        if (desc->name == NULL || strcmp(desc->name, expected_id) != 0) {
            (void)dlclose(handle);
            host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "loaded nebula id does not match expected_id");
            return ERA_NEBULA_ERR_INVALID_ARG;
        }
    }

    EraNebulaStatus reg_st = era_nebula_register(host, desc);
    if (reg_st != ERA_NEBULA_OK) {
        (void)dlclose(handle);
        return reg_st;
    }

    for (size_t i = host->module_count; i > 0u; i--) {
        if (host->modules[i - 1u].desc == desc) {
            host->modules[i - 1u].dl_handle = handle;
            break;
        }
    }
    return ERA_NEBULA_OK;
#else
    (void)expected_id;
    host_set_error(host, ERA_NEBULA_ERR_MODULE_ERROR, "dynamic native nebula loading is not enabled on this platform");
    return ERA_NEBULA_ERR_MODULE_ERROR;
#endif
}

/* Syscall 79: open */
EraNebulaStatus era_nebula_open(
    EraNebulaHost *host,
    const char *nebula_id,
    const char *config_json,
    EraNebulaHandle *out_instance) {
    if (host == NULL || nebula_id == NULL || out_instance == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to era_nebula_open");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    clear_error(host);
    *out_instance = ERA_NEBULA_HANDLE_INVALID;

    const EraNebulaDescriptor *desc = find_module(host, nebula_id);
    if (desc == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_NOT_FOUND, "nebula module not registered");
        return ERA_NEBULA_ERR_NOT_FOUND;
    }
    EraNebulaStatus abi_st = check_abi_compat(desc);
    if (abi_st != ERA_NEBULA_OK) {
        host_set_error(host, abi_st, "nebula ABI mismatch");
        return abi_st;
    }

    size_t idx = host->instance_count;
    for (size_t i = 0u; i < host->instance_count; i++) {
        if (!host->instances[i].active) {
            idx = i;
            break;
        }
    }
    if (idx == host->instance_count) {
        if (host->instance_count >= ERA_NEBULA_MAX_SLOTS) {
            host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "instance table limit reached");
            return ERA_NEBULA_ERR_OVERFLOW;
        }
        if (host->instance_count == host->instance_cap) {
            size_t new_cap = (host->instance_cap == 0u) ? 8u : host->instance_cap * 2u;
            if (new_cap > ERA_NEBULA_MAX_SLOTS) {
                new_cap = ERA_NEBULA_MAX_SLOTS;
            }
            if (new_cap > SIZE_MAX / sizeof(InstanceSlot)) {
                host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "instance table size overflow");
                return ERA_NEBULA_ERR_OVERFLOW;
            }
            InstanceSlot *grown = (InstanceSlot *)realloc(
                host->instances,
                new_cap * sizeof(InstanceSlot));
            if (grown == NULL) {
                host_set_error(host, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory allocating instance");
                return ERA_NEBULA_ERR_OUT_OF_MEMORY;
            }
            host->instances = grown;
            host->instance_cap = new_cap;
        }
        InstanceSlot *fresh = &host->instances[host->instance_count++];
        memset(fresh, 0, sizeof(*fresh));
        fresh->generation = 1u;
    }

    InstanceSlot *slot = &host->instances[idx];
    if (slot->generation == 0u) {
        slot->generation = 1u;
    }
    slot->active = true;
    slot->desc = desc;
    slot->module_ctx = NULL;
    slot->funcs = NULL;
    slot->func_count = 0u;
    slot->func_cap = 0u;

    EraNebulaHandle inst_handle = pack_handle(idx, slot->generation);

    for (size_t i = 0u; i < desc->function_count; i++) {
        const EraNebulaFnEntry *e = &desc->functions[i];
        EraNebulaStatus add_st = ERA_NEBULA_OK;
        if (!instance_add_fn(slot, e->name, e->min_args, e->max_args, e->fn, &add_st)) {
            instance_free_funcs(slot);
            slot->active = false;
            slot->generation = next_generation(slot->generation);
            slot->desc = NULL;
            host_set_error(host, add_st, "failed to load descriptor functions");
            return add_st;
        }
    }

    if (desc->init != NULL) {
        EraNebulaHandle prev_active = host->active_instance;
        bool prev_init = host->in_init;
        host->active_instance = inst_handle;
        host->in_init = true;

        void *module_ctx = NULL;
        EraNebulaStatus init_st = desc->init(&host->api, host, config_json, &module_ctx);

        host->in_init = prev_init;
        host->active_instance = prev_active;

        if (init_st != ERA_NEBULA_OK) {
            for (size_t i = 0u; i < host->handle_count; i++) {
                if (host->handles[i].active && host->handles[i].owner_instance == inst_handle) {
                    finalize_handle_slot(host, &host->handles[i]);
                }
            }
            instance_free_funcs(slot);
            slot->active = false;
            slot->generation = next_generation(slot->generation);
            slot->desc = NULL;
            if (host->last_status == ERA_NEBULA_OK) {
                host_set_error(host, init_st, "nebula module init failed");
            }
            return init_st;
        }
        slot->module_ctx = module_ctx;
    }

    *out_instance = inst_handle;
    return ERA_NEBULA_OK;
}

/* Syscall 80: call */
EraNebulaStatus era_nebula_call(
    EraNebulaHost *host,
    EraNebulaHandle instance,
    const char *op,
    const EraNebulaVal *args,
    size_t arg_count,
    EraNebulaVal *out_result) {
    if (host == NULL || op == NULL || op[0] == '\0' || out_result == NULL || (arg_count > 0u && args == NULL)) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to era_nebula_call");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    clear_error(host);
    *out_result = era_nebula_val_null();

    InstanceSlot *slot = resolve_instance(host, instance);
    if (slot == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_HANDLE, "invalid or closed nebula instance");
        return ERA_NEBULA_ERR_INVALID_HANDLE;
    }

    DynFnEntry *entry = NULL;
    for (size_t i = 0u; i < slot->func_count; i++) {
        if (strcmp(slot->funcs[i].name, op) == 0) {
            entry = &slot->funcs[i];
            break;
        }
    }
    if (entry == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_NOT_FOUND, "nebula function not found");
        return ERA_NEBULA_ERR_NOT_FOUND;
    }
    if (arg_count < (size_t)entry->min_args || arg_count > (size_t)entry->max_args) {
        host_set_error(host, ERA_NEBULA_ERR_ARITY, "nebula function arity mismatch");
        return ERA_NEBULA_ERR_ARITY;
    }

    EraNebulaHandle prev_active = host->active_instance;
    host->active_instance = instance;
    EraNebulaStatus st = entry->fn(&host->api, host, slot->module_ctx, args, arg_count, out_result);
    host->active_instance = prev_active;

    if (st != ERA_NEBULA_OK) {
        era_nebula_val_release(out_result);
        if (host->last_status == ERA_NEBULA_OK) {
            host_set_error(host, st, era_nebula_status_str(st));
        }
    }
    return st;
}

/* Syscall 81: call_bin */
EraNebulaStatus era_nebula_call_bin(
    EraNebulaHost *host,
    EraNebulaHandle instance,
    const char *op,
    EraDLManagedTensor *input_tensor,
    const EraNebulaVal *extra_args,
    size_t extra_arg_count,
    EraNebulaVal *out_result) {
    if (host == NULL || op == NULL || op[0] == '\0' || out_result == NULL ||
        (extra_arg_count > 0u && extra_args == NULL)) {
        era_dl_managed_tensor_release(&input_tensor);
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to era_nebula_call_bin");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    clear_error(host);
    *out_result = era_nebula_val_null();

    if (input_tensor == NULL) {
        return era_nebula_call(host, instance, op, extra_args, extra_arg_count, out_result);
    }

    EraDLStatus dl_st = era_dl_tensor_validate(&input_tensor->dl_tensor, true);
    if (dl_st != ERA_DL_OK) {
        era_dl_managed_tensor_release(&input_tensor);
        host_set_error(host, ERA_NEBULA_ERR_TYPE, era_dl_status_str(dl_st));
        return ERA_NEBULA_ERR_TYPE;
    }

    size_t tensor_bytes = 0u;
    dl_st = era_dl_tensor_contiguous_bytes(&input_tensor->dl_tensor, &tensor_bytes);
    if (dl_st != ERA_DL_OK) {
        era_dl_managed_tensor_release(&input_tensor);
        host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, era_dl_status_str(dl_st));
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    if (extra_arg_count == SIZE_MAX) {
        era_dl_managed_tensor_release(&input_tensor);
        host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "call_bin argument count overflow");
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    size_t total_args = 1u + extra_arg_count;

    EraNebulaVal tensor_val = era_nebula_val_null();
    EraNebulaStatus wrap_st = host_take_tensor(host, input_tensor, tensor_bytes, &tensor_val);
    if (wrap_st != ERA_NEBULA_OK) {
        era_dl_managed_tensor_release(&input_tensor);
        return wrap_st;
    }

    EraNebulaVal stack_args[8];
    EraNebulaVal *call_args = stack_args;
    if (total_args > 8u) {
        if (total_args > SIZE_MAX / sizeof(EraNebulaVal)) {
            era_nebula_val_release(&tensor_val);
            host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "call_bin argument buffer overflow");
            return ERA_NEBULA_ERR_OVERFLOW;
        }
        call_args = (EraNebulaVal *)malloc(total_args * sizeof(EraNebulaVal));
        if (call_args == NULL) {
            era_nebula_val_release(&tensor_val);
            host_set_error(host, ERA_NEBULA_ERR_OUT_OF_MEMORY, "out of memory allocating call_bin args");
            return ERA_NEBULA_ERR_OUT_OF_MEMORY;
        }
    }

    call_args[0] = tensor_val;
    if (extra_arg_count > 0u) {
        memcpy(&call_args[1], extra_args, extra_arg_count * sizeof(EraNebulaVal));
    }

    EraNebulaStatus call_st = era_nebula_call(host, instance, op, call_args, total_args, out_result);

    /* Guarantee deleter runs once and tracked tensor bytes are released. */
    era_nebula_val_release(&call_args[0]);
    if (call_args != stack_args) {
        free(call_args);
    }
    return call_st;
}

/* Syscall 82: close */
EraNebulaStatus era_nebula_close(EraNebulaHost *host, EraNebulaHandle instance) {
    if (host == NULL) {
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    clear_error(host);

    size_t idx = 0u;
    uint32_t gen = 0u;
    if (!unpack_handle(instance, host->instance_count, &idx, &gen)) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_HANDLE, "invalid nebula instance handle");
        return ERA_NEBULA_ERR_INVALID_HANDLE;
    }
    InstanceSlot *slot = &host->instances[idx];
    if (!slot->active || slot->generation != gen) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_HANDLE, "nebula instance already closed");
        return ERA_NEBULA_ERR_INVALID_HANDLE;
    }
    close_instance_slot(host, idx);
    return ERA_NEBULA_OK;
}

static bool buf_append_char(char *buf, size_t cap, size_t *pos, char ch) {
    if (*pos + 1u >= cap) {
        return false;
    }
    buf[*pos] = ch;
    *pos += 1u;
    buf[*pos] = '\0';
    return true;
}

static bool buf_append_raw(char *buf, size_t cap, size_t *pos, const char *s) {
    size_t len = strlen(s);
    if (len >= cap || *pos > cap - 1u - len) {
        return false;
    }
    if (len > 0u) {
        memcpy(buf + *pos, s, len);
    }
    *pos += len;
    buf[*pos] = '\0';
    return true;
}

static bool buf_append_json_str(char *buf, size_t cap, size_t *pos, const char *s) {
    if (!buf_append_char(buf, cap, pos, '"')) {
        return false;
    }
    const char *p = (s != NULL) ? s : "";
    while (*p != '\0') {
        unsigned char c = (unsigned char)*p;
        if (c == '"' || c == '\\') {
            if (!buf_append_char(buf, cap, pos, '\\') ||
                !buf_append_char(buf, cap, pos, (char)c)) {
                return false;
            }
        } else if (c < 0x20u) {
            char esc[8];
            snprintf(esc, sizeof(esc), "\\u%04x", (unsigned int)c);
            if (!buf_append_raw(buf, cap, pos, esc)) {
                return false;
            }
        } else {
            if (!buf_append_char(buf, cap, pos, (char)c)) {
                return false;
            }
        }
        p++;
    }
    return buf_append_char(buf, cap, pos, '"');
}

/* Syscall 83: info */
EraNebulaStatus era_nebula_info(
    EraNebulaHost *host,
    const char *nebula_id,
    char *out_buf,
    size_t out_cap) {
    if (host == NULL || nebula_id == NULL || out_buf == NULL || out_cap == 0u) {
        host_set_error(host, ERA_NEBULA_ERR_INVALID_ARG, "invalid argument to era_nebula_info");
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    clear_error(host);
    out_buf[0] = '\0';

    const EraNebulaDescriptor *desc = find_module(host, nebula_id);
    if (desc == NULL) {
        host_set_error(host, ERA_NEBULA_ERR_NOT_FOUND, "nebula module not registered");
        return ERA_NEBULA_ERR_NOT_FOUND;
    }

    size_t pos = 0u;
    char tmp[128];

    if (!buf_append_raw(out_buf, out_cap, &pos, "{\"name\":") ||
        !buf_append_json_str(out_buf, out_cap, &pos, desc->name) ||
        !buf_append_raw(out_buf, out_cap, &pos, ",\"version\":") ||
        !buf_append_json_str(out_buf, out_cap, &pos, (desc->version != NULL) ? desc->version : "0.0.0") ||
        !buf_append_raw(out_buf, out_cap, &pos, ",\"abi\":") ||
        !buf_append_json_str(out_buf, out_cap, &pos, ERA_NEBULA_ABI_TAG)) {
        host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "info buffer too small");
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    snprintf(
        tmp,
        sizeof(tmp),
        ",\"abi_major\":%u,\"abi_minor\":%u,\"function_count\":%zu,\"functions\":[",
        desc->abi_major,
        desc->abi_minor,
        desc->function_count);
    if (!buf_append_raw(out_buf, out_cap, &pos, tmp)) {
        host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "info buffer too small");
        return ERA_NEBULA_ERR_OVERFLOW;
    }

    for (size_t i = 0u; i < desc->function_count; i++) {
        if (i > 0u && !buf_append_char(out_buf, out_cap, &pos, ',')) {
            host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "info buffer too small");
            return ERA_NEBULA_ERR_OVERFLOW;
        }
        if (!buf_append_json_str(out_buf, out_cap, &pos, desc->functions[i].name)) {
            host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "info buffer too small");
            return ERA_NEBULA_ERR_OVERFLOW;
        }
    }

    if (!buf_append_raw(out_buf, out_cap, &pos, "]}")) {
        host_set_error(host, ERA_NEBULA_ERR_OVERFLOW, "info buffer too small");
        return ERA_NEBULA_ERR_OVERFLOW;
    }
    return ERA_NEBULA_OK;
}

/* Syscall 84: available */
bool era_nebula_available(const EraNebulaHost *host, const char *nebula_id) {
    return find_module(host, nebula_id) != NULL;
}

EraNebulaStatus era_nebula_close_handle(EraNebulaHost *host, EraNebulaHandle handle) {
    if (host == NULL) {
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    clear_error(host);
    return host_close_handle(host, handle);
}

EraNebulaExternalStats era_nebula_get_external_stats(const EraNebulaHost *host) {
    EraNebulaExternalStats zero;
    memset(&zero, 0, sizeof(zero));
    if (host == NULL) {
        return zero;
    }
    return host->ext_stats;
}

EraNebulaStatus era_nebula_last_error_status(const EraNebulaHost *host) {
    if (host == NULL) {
        return ERA_NEBULA_ERR_INVALID_ARG;
    }
    return host->last_status;
}

const char *era_nebula_last_error(const EraNebulaHost *host) {
    if (host == NULL) {
        return "null host";
    }
    return host->last_error;
}

const char *era_nebula_status_str(EraNebulaStatus status) {
    switch (status) {
        case ERA_NEBULA_OK:                 return "ok";
        case ERA_NEBULA_ERR_INVALID_ARG:    return "invalid argument";
        case ERA_NEBULA_ERR_NOT_FOUND:      return "not found";
        case ERA_NEBULA_ERR_ABI_MISMATCH:   return "ABI version mismatch";
        case ERA_NEBULA_ERR_ALREADY_EXISTS: return "already exists";
        case ERA_NEBULA_ERR_INVALID_HANDLE: return "invalid or closed handle";
        case ERA_NEBULA_ERR_ARITY:          return "arity mismatch";
        case ERA_NEBULA_ERR_TYPE:           return "type mismatch";
        case ERA_NEBULA_ERR_OUT_OF_MEMORY:  return "out of memory";
        case ERA_NEBULA_ERR_OVERFLOW:       return "overflow";
        case ERA_NEBULA_ERR_MODULE_ERROR:   return "module error";
        case ERA_NEBULA_ERR_INTERNAL:       return "internal error";
    }
    return "unknown nebula error";
}
