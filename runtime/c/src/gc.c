#include "era/gc.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define ERA_GC_INITIAL_THRESHOLD (64u * 1024u)
#define ERA_GC_DEFAULT_MAX_BYTES (256u * 1024u * 1024u)

EraValue era_val_void(void) {
    EraValue v;
    memset(&v, 0, sizeof(v));
    v.kind = (uint8_t)ERA_VAL_VOID;
    return v;
}

EraValue era_val_null(void) {
    EraValue v;
    memset(&v, 0, sizeof(v));
    v.kind = (uint8_t)ERA_VAL_OBJECT_REF;
    v.as.obj = NULL;
    return v;
}

EraValue era_val_number(double x) {
    EraValue v;
    memset(&v, 0, sizeof(v));
    v.kind = (uint8_t)ERA_VAL_NUMBER;
    v.as.number = x;
    return v;
}

EraValue era_val_bool(bool x) {
    EraValue v;
    memset(&v, 0, sizeof(v));
    v.kind = (uint8_t)ERA_VAL_BOOL;
    v.as.b = x;
    return v;
}

EraValue era_val_i32(int32_t x) {
    EraValue v;
    memset(&v, 0, sizeof(v));
    v.kind = (uint8_t)ERA_VAL_INT32;
    v.as.i32 = x;
    return v;
}

EraValue era_val_i64(int64_t x) {
    EraValue v;
    memset(&v, 0, sizeof(v));
    v.kind = (uint8_t)ERA_VAL_INT64;
    v.as.i64 = x;
    return v;
}

EraValue era_val_f32(float x) {
    EraValue v;
    memset(&v, 0, sizeof(v));
    v.kind = (uint8_t)ERA_VAL_FLOAT32;
    v.as.f32 = x;
    return v;
}

EraValue era_val_obj(EraObj *obj) {
    EraValue v;
    memset(&v, 0, sizeof(v));
    v.kind = (uint8_t)ERA_VAL_OBJECT_REF;
    v.as.obj = obj;
    return v;
}

uint32_t era_str_hash_bytes(const char *data, uint32_t len) {
    /* FNV-1a 32-bit hash */
    uint32_t h = 2166136261u;
    for (uint32_t i = 0u; i < len; i++) {
        h ^= (uint8_t)data[i];
        h *= 16777619u;
    }
    return h;
}

bool era_str_equals(const EraStringObj *a, const EraStringObj *b) {
    if (a == b) return true;
    if (a == NULL || b == NULL) return false;
    if (a->byte_len != b->byte_len || a->hash != b->hash) return false;
    if (a->byte_len == 0u) return true;
    return memcmp(a->data, b->data, a->byte_len) == 0;
}

void era_gc_init(EraGcHeap *heap, size_t max_bytes, bool stress_mode, bool verify_after_gc) {
    memset(heap, 0, sizeof(*heap));
    heap->max_bytes = (max_bytes > 0u) ? max_bytes : ERA_GC_DEFAULT_MAX_BYTES;
    heap->next_gc_bytes = ERA_GC_INITIAL_THRESHOLD;
    heap->stress_mode = stress_mode;
    heap->verify_after_gc = verify_after_gc;
}

static void free_single_obj(EraObj *obj) {
    if (obj->kind == (uint8_t)ERA_OBJ_LIST) {
        EraListObj *list = (EraListObj *)obj;
        free(list->items);
        list->items = NULL;
    } else if (obj->kind == (uint8_t)ERA_OBJ_INSTANCE) {
        EraInstanceObj *inst = (EraInstanceObj *)obj;
        free(inst->fields);
        inst->fields = NULL;
    } else if (obj->kind == (uint8_t)ERA_OBJ_CLOSURE) {
        EraClosureObj *cl = (EraClosureObj *)obj;
        free(cl->captures);
        cl->captures = NULL;
    }
    obj->magic = 0u;
    free(obj);
}

void era_gc_free(EraGcHeap *heap) {
    if (heap == NULL) return;
    EraObj *cur = heap->head;
    while (cur != NULL) {
        EraObj *next = cur->next;
        free_single_obj(cur);
        cur = next;
    }
    heap->head = NULL;
    heap->live_bytes = 0u;
    heap->live_objects = 0u;
}

typedef struct MarkStack {
    EraObj **data;
    size_t   count;
    size_t   cap;
    bool     oom;
} MarkStack;

static void mark_stack_push(MarkStack *stack, EraObj *obj) {
    if (obj == NULL || obj->marked) return;
    obj->marked = 1u;
    if (stack->count == stack->cap) {
        size_t new_cap = (stack->cap == 0u) ? 64u : stack->cap * 2u;
        EraObj **new_data = (EraObj **)realloc(stack->data, new_cap * sizeof(EraObj *));
        if (new_data == NULL) {
            stack->oom = true;
            return;
        }
        stack->data = new_data;
        stack->cap = new_cap;
    }
    stack->data[stack->count++] = obj;
}

static void gc_visit_root(EraObj *obj, void *ctx) {
    mark_stack_push((MarkStack *)ctx, obj);
}

static bool heap_contains_ptr(const EraGcHeap *heap, const EraObj *target) {
    for (const EraObj *cur = heap->head; cur != NULL; cur = cur->next) {
        if (cur == target) return true;
    }
    return false;
}

bool era_gc_verify(const EraGcHeap *heap, char *err_buf, size_t err_cap) {
    uint64_t count = 0u;
    size_t bytes = 0u;
    for (const EraObj *cur = heap->head; cur != NULL; cur = cur->next) {
        if (cur->magic != ERA_GC_HEADER_MAGIC) {
            if (err_buf != NULL && err_cap > 0u) {
                snprintf(err_buf, err_cap, "GC verify: corrupted object magic");
            }
            return false;
        }
        if (cur->kind < (uint8_t)ERA_OBJ_STRING || cur->kind > (uint8_t)ERA_OBJ_CLOSURE) {
            if (err_buf != NULL && err_cap > 0u) {
                snprintf(err_buf, err_cap, "GC verify: invalid object kind %u", (unsigned int)cur->kind);
            }
            return false;
        }
        if (cur->kind == (uint8_t)ERA_OBJ_LIST) {
            const EraListObj *list = (const EraListObj *)cur;
            if (list->len > list->cap) {
                if (err_buf != NULL && err_cap > 0u) {
                    snprintf(err_buf, err_cap, "GC verify: list length exceeds capacity");
                }
                return false;
            }
            for (uint32_t i = 0u; i < list->len; i++) {
                if (list->items[i].kind == (uint8_t)ERA_VAL_OBJECT_REF && list->items[i].as.obj != NULL) {
                    if (!heap_contains_ptr(heap, list->items[i].as.obj)) {
                        if (err_buf != NULL && err_cap > 0u) {
                            snprintf(err_buf, err_cap, "GC verify: dangling pointer inside list");
                        }
                        return false;
                    }
                }
            }
        } else if (cur->kind == (uint8_t)ERA_OBJ_INSTANCE) {
            const EraInstanceObj *inst = (const EraInstanceObj *)cur;
            for (uint32_t i = 0u; i < inst->field_count; i++) {
                if (inst->fields[i].kind == (uint8_t)ERA_VAL_OBJECT_REF && inst->fields[i].as.obj != NULL) {
                    if (!heap_contains_ptr(heap, inst->fields[i].as.obj)) {
                        if (err_buf != NULL && err_cap > 0u) {
                            snprintf(err_buf, err_cap, "GC verify: dangling pointer inside instance");
                        }
                        return false;
                    }
                }
            }
        } else if (cur->kind == (uint8_t)ERA_OBJ_CLOSURE) {
            const EraClosureObj *cl = (const EraClosureObj *)cur;
            for (uint32_t i = 0u; i < cl->capture_count; i++) {
                if (cl->captures[i].kind == (uint8_t)ERA_VAL_OBJECT_REF && cl->captures[i].as.obj != NULL) {
                    if (!heap_contains_ptr(heap, cl->captures[i].as.obj)) {
                        if (err_buf != NULL && err_cap > 0u) {
                            snprintf(err_buf, err_cap, "GC verify: dangling pointer inside closure");
                        }
                        return false;
                    }
                }
            }
        }
        count++;
        bytes += cur->alloc_bytes;
    }
    if (count != heap->live_objects || bytes != heap->live_bytes) {
        if (err_buf != NULL && err_cap > 0u) {
            snprintf(err_buf, err_cap, "GC verify: accounting mismatch");
        }
        return false;
    }
    return true;
}

void era_gc_collect(EraGcHeap *heap, EraGcRootScannerFn scanner, void *scanner_ctx) {
    if (heap == NULL || scanner == NULL) return;

    MarkStack stack;
    memset(&stack, 0, sizeof(stack));

    scanner(gc_visit_root, &stack, scanner_ctx);
    while (stack.count > 0u && !stack.oom) {
        EraObj *obj = stack.data[--stack.count];
        if (obj->kind == (uint8_t)ERA_OBJ_LIST) {
            EraListObj *list = (EraListObj *)obj;
            for (uint32_t i = 0u; i < list->len; i++) {
                if (list->items[i].kind == (uint8_t)ERA_VAL_OBJECT_REF && list->items[i].as.obj != NULL) {
                    mark_stack_push(&stack, list->items[i].as.obj);
                }
            }
        } else if (obj->kind == (uint8_t)ERA_OBJ_INSTANCE) {
            EraInstanceObj *inst = (EraInstanceObj *)obj;
            for (uint32_t i = 0u; i < inst->field_count; i++) {
                if (inst->fields[i].kind == (uint8_t)ERA_VAL_OBJECT_REF && inst->fields[i].as.obj != NULL) {
                    mark_stack_push(&stack, inst->fields[i].as.obj);
                }
            }
        } else if (obj->kind == (uint8_t)ERA_OBJ_CLOSURE) {
            EraClosureObj *cl = (EraClosureObj *)obj;
            for (uint32_t i = 0u; i < cl->capture_count; i++) {
                if (cl->captures[i].kind == (uint8_t)ERA_VAL_OBJECT_REF && cl->captures[i].as.obj != NULL) {
                    mark_stack_push(&stack, cl->captures[i].as.obj);
                }
            }
        }
    }

    free(stack.data);
    if (stack.oom) {
        /* Clear partial marks safely and abort this cycle without freeing live data. */
        for (EraObj *cur = heap->head; cur != NULL; cur = cur->next) {
            cur->marked = 0u;
        }
        return;
    }

    EraObj **link = &heap->head;
    while (*link != NULL) {
        EraObj *cur = *link;
        if (cur->marked) {
            cur->marked = 0u;
            link = &cur->next;
        } else {
            *link = cur->next;
            if (heap->live_bytes >= cur->alloc_bytes) {
                heap->live_bytes -= cur->alloc_bytes;
            } else {
                heap->live_bytes = 0u;
            }
            if (heap->live_objects > 0u) {
                heap->live_objects--;
            }
            heap->total_freed++;
            free_single_obj(cur);
        }
    }

    heap->collections++;
    size_t doubled = heap->live_bytes * 2u;
    if (doubled < ERA_GC_INITIAL_THRESHOLD) {
        doubled = ERA_GC_INITIAL_THRESHOLD;
    }
    heap->next_gc_bytes = doubled;
}

static void maybe_collect(EraGcHeap *heap, size_t extra_bytes, EraGcRootScannerFn scanner, void *scanner_ctx) {
    if (scanner == NULL) return;
    if (heap->stress_mode || (heap->live_bytes + extra_bytes > heap->next_gc_bytes)) {
        era_gc_collect(heap, scanner, scanner_ctx);
    }
}

static void register_obj(EraGcHeap *heap, EraObj *obj, uint8_t kind, size_t alloc_bytes) {
    obj->magic = ERA_GC_HEADER_MAGIC;
    obj->kind = kind;
    obj->marked = 0u;
    obj->reserved = 0u;
    obj->alloc_bytes = alloc_bytes;
    obj->next = heap->head;
    heap->head = obj;
    heap->live_bytes += alloc_bytes;
    heap->live_objects++;
    heap->total_allocated++;
}

EraStringObj *era_gc_alloc_string(
    EraGcHeap *heap,
    const char *data,
    uint32_t byte_len,
    EraGcRootScannerFn scanner,
    void *scanner_ctx)
{
    size_t alloc_bytes = sizeof(EraStringObj) + (size_t)byte_len + 1u;
    maybe_collect(heap, alloc_bytes, scanner, scanner_ctx);
    if (heap->live_bytes + alloc_bytes > heap->max_bytes) {
        era_gc_collect(heap, scanner, scanner_ctx);
        if (heap->live_bytes + alloc_bytes > heap->max_bytes) {
            heap->oom_triggered = true;
            return NULL;
        }
    }
    EraStringObj *s = (EraStringObj *)malloc(alloc_bytes);
    if (s == NULL) {
        heap->oom_triggered = true;
        return NULL;
    }
    s->byte_len = byte_len;
    if (byte_len > 0u && data != NULL) {
        memcpy(s->data, data, byte_len);
    }
    s->data[byte_len] = '\0';
    s->hash = era_str_hash_bytes(s->data, byte_len);
    register_obj(heap, &s->header, (uint8_t)ERA_OBJ_STRING, alloc_bytes);
    return s;
}

EraStringObj *era_gc_alloc_cstr(
    EraGcHeap *heap,
    const char *cstr,
    EraGcRootScannerFn scanner,
    void *scanner_ctx)
{
    if (cstr == NULL) cstr = "";
    size_t len = strlen(cstr);
    if (len > UINT32_MAX) {
        heap->oom_triggered = true;
        return NULL;
    }
    return era_gc_alloc_string(heap, cstr, (uint32_t)len, scanner, scanner_ctx);
}

EraListObj *era_gc_alloc_list(
    EraGcHeap *heap,
    uint8_t elem_kind,
    EraGcRootScannerFn scanner,
    void *scanner_ctx)
{
    size_t alloc_bytes = sizeof(EraListObj);
    maybe_collect(heap, alloc_bytes, scanner, scanner_ctx);
    if (heap->live_bytes + alloc_bytes > heap->max_bytes) {
        era_gc_collect(heap, scanner, scanner_ctx);
        if (heap->live_bytes + alloc_bytes > heap->max_bytes) {
            heap->oom_triggered = true;
            return NULL;
        }
    }
    EraListObj *list = (EraListObj *)malloc(alloc_bytes);
    if (list == NULL) {
        heap->oom_triggered = true;
        return NULL;
    }
    list->elem_kind = elem_kind;
    list->len = 0u;
    list->cap = 0u;
    list->items = NULL;
    register_obj(heap, &list->header, (uint8_t)ERA_OBJ_LIST, alloc_bytes);
    return list;
}

EraInstanceObj *era_gc_alloc_instance(
    EraGcHeap *heap,
    uint32_t type_id,
    uint32_t field_count,
    EraGcRootScannerFn scanner,
    void *scanner_ctx)
{
    size_t fields_bytes = (size_t)field_count * sizeof(EraValue);
    size_t alloc_bytes = sizeof(EraInstanceObj) + fields_bytes;
    maybe_collect(heap, alloc_bytes, scanner, scanner_ctx);
    if (heap->live_bytes + alloc_bytes > heap->max_bytes) {
        era_gc_collect(heap, scanner, scanner_ctx);
        if (heap->live_bytes + alloc_bytes > heap->max_bytes) {
            heap->oom_triggered = true;
            return NULL;
        }
    }
    EraInstanceObj *inst = (EraInstanceObj *)malloc(sizeof(EraInstanceObj));
    if (inst == NULL) {
        heap->oom_triggered = true;
        return NULL;
    }
    inst->fields = NULL;
    if (field_count > 0u) {
        inst->fields = (EraValue *)calloc(field_count, sizeof(EraValue));
        if (inst->fields == NULL) {
            free(inst);
            heap->oom_triggered = true;
            return NULL;
        }
    }
    inst->type_id = type_id;
    inst->field_count = field_count;
    register_obj(heap, &inst->header, (uint8_t)ERA_OBJ_INSTANCE, alloc_bytes);
    return inst;
}

EraClosureObj *era_gc_alloc_closure(
    EraGcHeap *heap,
    uint32_t func_index,
    uint32_t capture_count,
    EraGcRootScannerFn scanner,
    void *scanner_ctx)
{
    size_t cap_bytes = (size_t)capture_count * sizeof(EraValue);
    size_t alloc_bytes = sizeof(EraClosureObj) + cap_bytes;
    maybe_collect(heap, alloc_bytes, scanner, scanner_ctx);
    if (heap->live_bytes + alloc_bytes > heap->max_bytes) {
        era_gc_collect(heap, scanner, scanner_ctx);
        if (heap->live_bytes + alloc_bytes > heap->max_bytes) {
            heap->oom_triggered = true;
            return NULL;
        }
    }
    EraClosureObj *cl = (EraClosureObj *)malloc(sizeof(EraClosureObj));
    if (cl == NULL) {
        heap->oom_triggered = true;
        return NULL;
    }
    cl->captures = NULL;
    if (capture_count > 0u) {
        cl->captures = (EraValue *)calloc(capture_count, sizeof(EraValue));
        if (cl->captures == NULL) {
            free(cl);
            heap->oom_triggered = true;
            return NULL;
        }
    }
    cl->func_index = func_index;
    cl->capture_count = capture_count;
    register_obj(heap, &cl->header, (uint8_t)ERA_OBJ_CLOSURE, alloc_bytes);
    return cl;
}

bool era_list_push(EraGcHeap *heap, EraListObj *list, EraValue value) {
    if (list == NULL) return false;
    if (list->len == list->cap) {
        uint32_t new_cap = (list->cap == 0u) ? 8u : list->cap * 2u;
        if (new_cap < list->cap) return false;
        size_t old_bytes = (size_t)list->cap * sizeof(EraValue);
        size_t new_bytes = (size_t)new_cap * sizeof(EraValue);
        EraValue *new_items = (EraValue *)realloc(list->items, new_bytes);
        if (new_items == NULL) {
            heap->oom_triggered = true;
            return false;
        }
        list->items = new_items;
        list->cap = new_cap;
        list->header.alloc_bytes += (new_bytes - old_bytes);
        heap->live_bytes += (new_bytes - old_bytes);
    }
    list->items[list->len++] = value;
    return true;
}

void era_list_clear(EraGcHeap *heap, EraListObj *list) {
    (void)heap;
    if (list == NULL) return;
    list->len = 0u;
}

bool era_list_remove_at(EraGcHeap *heap, EraListObj *list, uint32_t index) {
    (void)heap;
    if (list == NULL || index >= list->len) return false;
    for (uint32_t i = index; i + 1u < list->len; i++) {
        list->items[i] = list->items[i + 1u];
    }
    list->len--;
    return true;
}

EraGcStats era_gc_get_stats(const EraGcHeap *heap) {
    EraGcStats st;
    st.total_allocated = heap->total_allocated;
    st.total_freed = heap->total_freed;
    st.collections = heap->collections;
    st.live_objects = heap->live_objects;
    st.live_bytes = heap->live_bytes;
    return st;
}
