#ifndef ERA_GC_H
#define ERA_GC_H

#include "era/erab.h"

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define ERA_GC_HEADER_MAGIC 0x4552414Fu /* "ERAO" */

typedef enum EraObjKind {
    ERA_OBJ_STRING   = 1,
    ERA_OBJ_LIST     = 2,
    ERA_OBJ_INSTANCE = 3,
    ERA_OBJ_CLOSURE  = 4
} EraObjKind;

typedef struct EraObj EraObj;

struct EraObj {
    uint32_t magic;
    uint8_t  kind;
    uint8_t  marked;
    uint16_t reserved;
    size_t   alloc_bytes;
    EraObj  *next;
};

typedef struct EraValue {
    uint8_t kind; /* EraValueKind */
    union {
        double  number;
        int64_t i64;
        int32_t i32;
        float   f32;
        bool    b;
        EraObj *obj; /* NULL for null ObjectRef */
    } as;
} EraValue;

typedef struct EraStringObj {
    EraObj   header;
    uint32_t byte_len;
    uint32_t hash;
    char     data[]; /* NUL-terminated UTF-8 payload */
} EraStringObj;

typedef struct EraListObj {
    EraObj    header;
    uint8_t   elem_kind;
    uint32_t  len;
    uint32_t  cap;
    EraValue *items;
} EraListObj;

typedef struct EraInstanceObj {
    EraObj    header;
    uint32_t  type_id;
    uint32_t  field_count;
    EraValue *fields;
} EraInstanceObj;

typedef struct EraClosureObj {
    EraObj    header;
    uint32_t  func_index;
    uint32_t  capture_count;
    EraValue *captures;
} EraClosureObj;

typedef void (*EraGcVisitFn)(EraObj *obj, void *ctx);
typedef void (*EraGcRootScannerFn)(EraGcVisitFn visit, void *visit_ctx, void *scanner_ctx);

typedef struct EraGcStats {
    uint64_t total_allocated;
    uint64_t total_freed;
    uint64_t collections;
    uint64_t live_objects;
    size_t   live_bytes;
} EraGcStats;

typedef struct EraGcHeap {
    EraObj    *head;
    size_t     live_bytes;
    size_t     next_gc_bytes;
    size_t     max_bytes;
    uint64_t   total_allocated;
    uint64_t   total_freed;
    uint64_t   collections;
    uint64_t   live_objects;
    bool       stress_mode;
    bool       verify_after_gc;
    bool       oom_triggered;
} EraGcHeap;

/* Value constructors */
EraValue era_val_void(void);
EraValue era_val_null(void);
EraValue era_val_number(double v);
EraValue era_val_bool(bool v);
EraValue era_val_i32(int32_t v);
EraValue era_val_i64(int64_t v);
EraValue era_val_f32(float v);
EraValue era_val_obj(EraObj *obj);

/* Heap lifecycle */
void era_gc_init(EraGcHeap *heap, size_t max_bytes, bool stress_mode, bool verify_after_gc);
void era_gc_free(EraGcHeap *heap);

/* Collection & verification */
void era_gc_collect(EraGcHeap *heap, EraGcRootScannerFn scanner, void *scanner_ctx);
bool era_gc_verify(const EraGcHeap *heap, char *err_buf, size_t err_cap);
EraGcStats era_gc_get_stats(const EraGcHeap *heap);

/* Allocation helpers (trigger GC when needed or in stress mode) */
EraStringObj   *era_gc_alloc_string(EraGcHeap *heap, const char *data, uint32_t byte_len, EraGcRootScannerFn scanner, void *scanner_ctx);
EraStringObj   *era_gc_alloc_cstr(EraGcHeap *heap, const char *cstr, EraGcRootScannerFn scanner, void *scanner_ctx);
EraListObj     *era_gc_alloc_list(EraGcHeap *heap, uint8_t elem_kind, EraGcRootScannerFn scanner, void *scanner_ctx);
EraInstanceObj *era_gc_alloc_instance(EraGcHeap *heap, uint32_t type_id, uint32_t field_count, EraGcRootScannerFn scanner, void *scanner_ctx);
EraClosureObj  *era_gc_alloc_closure(EraGcHeap *heap, uint32_t func_index, uint32_t capture_count, EraGcRootScannerFn scanner, void *scanner_ctx);

/* List growth (updates GC byte tracking) */
bool era_list_push(EraGcHeap *heap, EraListObj *list, EraValue value);
void era_list_clear(EraGcHeap *heap, EraListObj *list);
bool era_list_remove_at(EraGcHeap *heap, EraListObj *list, uint32_t index);

/* Utility */
uint32_t era_str_hash_bytes(const char *data, uint32_t len);
bool era_str_equals(const EraStringObj *a, const EraStringObj *b);

#ifdef __cplusplus
}
#endif

#endif /* ERA_GC_H */
