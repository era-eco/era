#ifndef ERA_GC_GEN_H
#define ERA_GC_GEN_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#ifndef __cplusplus
#include <stdalign.h>
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define ERA_GEN_HEADER_MAGIC            0x45524147u /* "ERAG" */
#define ERA_GEN_FREE_MAGIC              0x46524545u /* "FREE" */

#define ERA_GEN_CARD_SHIFT              9u          /* 512 bytes per card */
#define ERA_GEN_CARD_BYTES              (1u << ERA_GEN_CARD_SHIFT)

#define ERA_GEN_DEFAULT_NURSERY_BYTES   (2u * 1024u * 1024u)
#define ERA_GEN_DEFAULT_MIN_NURSERY     (256u * 1024u)
#define ERA_GEN_DEFAULT_MAX_NURSERY     (16u * 1024u * 1024u)
#define ERA_GEN_DEFAULT_OLD_BLOCK_BYTES (256u * 1024u)
#define ERA_GEN_DEFAULT_LARGE_THRESHOLD (8u * 1024u)
#define ERA_GEN_DEFAULT_PROMOTE_AGE     2u
#define ERA_GEN_DEFAULT_MAJOR_THRESHOLD (1024u * 1024u)
#define ERA_GEN_DEFAULT_MAX_HEAP_BYTES  (256u * 1024u * 1024u)

#define ERA_GEN_GROW_SURVIVAL_RATE      0.40
#define ERA_GEN_SHRINK_SURVIVAL_RATE    0.10

typedef enum EraGenSpace {
    ERA_GEN_NURSERY = 0,
    ERA_GEN_OLD     = 1,
    ERA_GEN_LARGE   = 2
} EraGenSpace;

typedef enum EraGenFlags {
    ERA_GEN_FLAG_MARKED    = 1u << 0,
    ERA_GEN_FLAG_FORWARDED = 1u << 1,
    ERA_GEN_FLAG_DIRTY     = 1u << 2
} EraGenFlags;

typedef struct EraGenObj EraGenObj;
typedef struct EraGenOldBlock EraGenOldBlock;

struct EraGenObj {
    uint32_t        magic;
    uint8_t         kind;        /* caller-defined kind tag (>= 1); 0 reserved for free slots */
    uint8_t         gen;         /* EraGenSpace */
    uint8_t         age;         /* minor GCs survived (saturates at 255) */
    uint8_t         flags;       /* EraGenFlags bitmask */
    uint32_t        ref_count;   /* number of EraGenObj* child slots at start of payload */
    uint32_t        data_bytes;  /* opaque non-pointer payload bytes after ref slots */
    size_t          alloc_bytes; /* total aligned size including header and payload */
    EraGenObj      *forwarding;  /* valid only while ERA_GEN_FLAG_FORWARDED is set */
    EraGenObj      *next;        /* link for large-object list or old-gen free list */
    EraGenOldBlock *old_block;   /* owning old-gen block for O(1) card-table lookup */
};

struct EraGenOldBlock {
    uint8_t        *mem;
    size_t          capacity;
    size_t          used;
    size_t          card_count;
    uint8_t        *cards;       /* 1 byte per ERA_GEN_CARD_BYTES card */
    size_t         *card_first;  /* byte offset of first slot header in card, or SIZE_MAX */
    bool            any_dirty;
    EraGenOldBlock *next;
};

/* Root slot visitor: receives pointer-to-slot so copying GC can relocate roots. */
typedef void (*EraGenVisitSlotFn)(EraGenObj **slot, void *ctx);
typedef void (*EraGenRootScannerFn)(EraGenVisitSlotFn visit, void *visit_ctx, void *scanner_ctx);

typedef struct EraGenConfig {
    size_t   nursery_bytes;       /* initial nursery semi-space size */
    size_t   min_nursery_bytes;   /* lower bound for adaptive shrinking */
    size_t   max_nursery_bytes;   /* upper bound for adaptive growing */
    size_t   old_block_bytes;     /* default block size for old-gen slabs */
    size_t   large_obj_threshold; /* objects >= this size go to large-object space */
    size_t   major_gc_threshold;  /* initial major GC trigger threshold */
    size_t   max_heap_bytes;      /* hard cap on total managed + external bytes */
    uint8_t  promote_age;         /* minor GCs survived before promotion to old-gen */
    bool     adaptive_enabled;    /* enable deterministic nursery growth/shrink */
    bool     stress_mode;         /* minor GC every alloc; major GC every 4th alloc */
} EraGenConfig;

typedef struct EraGenStats {
    size_t   nursery_bytes;
    size_t   target_nursery_bytes;
    size_t   nursery_used;
    uint64_t nursery_objects;
    size_t   old_bytes;
    uint64_t old_objects;
    size_t   old_blocks;
    size_t   large_bytes;
    uint64_t large_objects;
    size_t   external_bytes;
    size_t   next_major_gc_bytes;
    uint64_t total_allocated;
    uint64_t total_freed;
    uint64_t total_allocated_bytes;
    uint64_t total_freed_bytes;
    uint64_t minor_collections;
    uint64_t major_collections;
    uint64_t promotions;
    uint64_t nursery_resizes;
    uint64_t cards_marked;
    uint64_t cards_scanned;
    uint64_t dirty_old_scanned;
    double   last_survival_rate;
    bool     adaptive_enabled;
    bool     stress_mode;
    bool     oom_triggered;
} EraGenStats;

typedef struct EraGenHeap {
    EraGenConfig    config;

    /* Nursery semi-spaces */
    uint8_t        *nursery_from;
    uint8_t        *nursery_to;
    size_t          nursery_from_cap;
    size_t          nursery_to_cap;
    size_t          nursery_limit;
    size_t          target_nursery_bytes;
    size_t          nursery_used;
    uint64_t        nursery_objects;

    /* Old generation (non-moving blocks with card tables + free list) */
    EraGenOldBlock *old_blocks;
    size_t          old_block_count;
    EraGenObj      *old_free_head;
    size_t          old_bytes;
    uint64_t        old_objects;

    /* Large-object space */
    EraGenObj      *large_head;
    size_t          large_bytes;
    uint64_t        large_objects;
    bool            any_large_dirty;

    /* External memory pressure */
    size_t          external_bytes;
    size_t          next_major_gc_bytes;

    /* Accounting & diagnostics */
    uint64_t        alloc_count;
    uint64_t        total_allocated;
    uint64_t        total_freed;
    uint64_t        total_allocated_bytes;
    uint64_t        total_freed_bytes;
    uint64_t        minor_collections;
    uint64_t        major_collections;
    uint64_t        promotions;
    uint64_t        nursery_resizes;
    uint64_t        cards_marked;
    uint64_t        cards_scanned;
    uint64_t        dirty_old_scanned;
    double          last_survival_rate;
    bool            oom_triggered;
} EraGenHeap;

/* Configuration & lifecycle */
EraGenConfig era_gen_config_default(void);
bool era_gen_init(EraGenHeap *heap, const EraGenConfig *config);
void era_gen_free(EraGenHeap *heap);

/* Allocation */
EraGenObj *era_gen_alloc(
    EraGenHeap *heap,
    uint8_t kind,
    uint32_t ref_count,
    uint32_t data_bytes,
    EraGenRootScannerFn scanner,
    void *scanner_ctx);

/* Payload accessors */
EraGenObj **era_gen_obj_refs(EraGenObj *obj);
EraGenObj *const *era_gen_obj_refs_const(const EraGenObj *obj);
void *era_gen_obj_data(EraGenObj *obj);
const void *era_gen_obj_data_const(const EraGenObj *obj);

/* Write barrier & checked reference helpers */
void era_gen_write_barrier(EraGenHeap *heap, EraGenObj *container_obj, const EraGenObj *field_value);
bool era_gen_set_ref(EraGenHeap *heap, EraGenObj *container_obj, uint32_t index, EraGenObj *field_value);
EraGenObj *era_gen_get_ref(const EraGenObj *container_obj, uint32_t index);

/* Fast inline payload and write-barrier helpers for hot VM paths */
#define ERA_GEN_OBJ_ALIGN ((alignof(max_align_t) > 8u) ? alignof(max_align_t) : 8u)

static inline size_t era_gen_align_up_inline(size_t value, size_t alignment) {
    size_t rem = value % alignment;
    return (rem == 0u) ? value : (value + (alignment - rem));
}

static inline EraGenObj **era_gen_obj_refs_inline(EraGenObj *obj) {
    size_t off = era_gen_align_up_inline(sizeof(EraGenObj), ERA_GEN_OBJ_ALIGN);
    return (EraGenObj **)(void *)((uint8_t *)obj + off);
}

static inline EraGenObj *const *era_gen_obj_refs_const_inline(const EraGenObj *obj) {
    size_t off = era_gen_align_up_inline(sizeof(EraGenObj), ERA_GEN_OBJ_ALIGN);
    return (EraGenObj *const *)(const void *)((const uint8_t *)obj + off);
}

static inline void *era_gen_obj_data_inline(EraGenObj *obj) {
    size_t hdr = era_gen_align_up_inline(sizeof(EraGenObj), ERA_GEN_OBJ_ALIGN);
    size_t refs_bytes = era_gen_align_up_inline((size_t)obj->ref_count * sizeof(EraGenObj *), ERA_GEN_OBJ_ALIGN);
    return (void *)((uint8_t *)obj + hdr + refs_bytes);
}

static inline const void *era_gen_obj_data_const_inline(const EraGenObj *obj) {
    size_t hdr = era_gen_align_up_inline(sizeof(EraGenObj), ERA_GEN_OBJ_ALIGN);
    size_t refs_bytes = era_gen_align_up_inline((size_t)obj->ref_count * sizeof(EraGenObj *), ERA_GEN_OBJ_ALIGN);
    return (const void *)((const uint8_t *)obj + hdr + refs_bytes);
}

static inline void era_gen_set_ref_fast(EraGenHeap *heap, EraGenObj *container_obj, uint32_t index, EraGenObj *field_value) {
    EraGenObj **refs = era_gen_obj_refs_inline(container_obj);
    refs[index] = field_value;
    if (container_obj->gen != (uint8_t)ERA_GEN_NURSERY &&
        field_value != NULL &&
        field_value->gen == (uint8_t)ERA_GEN_NURSERY) {
        era_gen_write_barrier(heap, container_obj, field_value);
    }
}

static inline EraGenObj *era_gen_get_ref_fast(const EraGenObj *container_obj, uint32_t index) {
    return era_gen_obj_refs_const_inline(container_obj)[index];
}

/* Collection */
void era_gen_minor_gc(EraGenHeap *heap, EraGenRootScannerFn scanner, void *scanner_ctx);
void era_gen_major_gc(EraGenHeap *heap, EraGenRootScannerFn scanner, void *scanner_ctx);

/* External memory accounting (e.g. tensors / native buffers) */
void era_gen_add_external_bytes(EraGenHeap *heap, size_t bytes, EraGenRootScannerFn scanner, void *scanner_ctx);
void era_gen_release_external_bytes(EraGenHeap *heap, size_t bytes);

/* Verification & stats */
bool era_gen_verify(const EraGenHeap *heap, char *err_buf, size_t err_cap);
EraGenStats era_gen_get_stats(const EraGenHeap *heap);
void era_gen_print_stats(const EraGenHeap *heap, FILE *out);

#ifdef __cplusplus
}
#endif

#endif /* ERA_GC_GEN_H */
