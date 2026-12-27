#include "era/gc_gen.h"

#include <inttypes.h>
#include <stdalign.h>
#include <stdlib.h>
#include <string.h>

#define ERA_GEN_ALIGN       ERA_GEN_OBJ_ALIGN
#define ERA_GEN_MIN_FLOOR   1024u
#define ERA_GEN_NO_SLOT     SIZE_MAX

static size_t align_up(size_t value, size_t alignment) {
    size_t rem = value % alignment;
    if (rem == 0u) return value;
    size_t pad = alignment - rem;
    if (value > SIZE_MAX - pad) return 0u;
    return value + pad;
}

static size_t gen_header_size(void) {
    return align_up(sizeof(EraGenObj), ERA_GEN_ALIGN);
}

static size_t gen_refs_offset(void) {
    return gen_header_size();
}

static size_t gen_data_offset(uint32_t ref_count) {
    size_t hdr = gen_header_size();
    size_t raw_refs = (size_t)ref_count * sizeof(EraGenObj *);
    if (ref_count != 0u && raw_refs / sizeof(EraGenObj *) != (size_t)ref_count) return 0u;
    size_t aligned_refs = align_up(raw_refs, ERA_GEN_ALIGN);
    if (raw_refs > 0u && aligned_refs == 0u) return 0u;
    if (hdr > SIZE_MAX - aligned_refs) return 0u;
    return hdr + aligned_refs;
}

static bool compute_alloc_bytes(uint32_t ref_count, uint32_t data_bytes, size_t *out_bytes) {
    size_t data_off = gen_data_offset(ref_count);
    if (data_off == 0u) return false;
    if ((size_t)data_bytes > SIZE_MAX - data_off) return false;
    size_t total = align_up(data_off + (size_t)data_bytes, ERA_GEN_ALIGN);
    if (total == 0u) return false;
    *out_bytes = total;
    return true;
}

static bool size_add_overflow(size_t a, size_t b, size_t *out) {
    if (a > SIZE_MAX - b) return true;
    *out = a + b;
    return false;
}

EraGenObj **era_gen_obj_refs(EraGenObj *obj) {
    if (obj == NULL) return NULL;
    uint8_t *base = (uint8_t *)obj;
    return (EraGenObj **)(void *)(base + gen_refs_offset());
}

EraGenObj *const *era_gen_obj_refs_const(const EraGenObj *obj) {
    if (obj == NULL) return NULL;
    const uint8_t *base = (const uint8_t *)obj;
    return (EraGenObj *const *)(const void *)(base + gen_refs_offset());
}

void *era_gen_obj_data(EraGenObj *obj) {
    if (obj == NULL) return NULL;
    uint8_t *base = (uint8_t *)obj;
    return (void *)(base + gen_data_offset(obj->ref_count));
}

const void *era_gen_obj_data_const(const EraGenObj *obj) {
    if (obj == NULL) return NULL;
    const uint8_t *base = (const uint8_t *)obj;
    return (const void *)(base + gen_data_offset(obj->ref_count));
}

EraGenConfig era_gen_config_default(void) {
    EraGenConfig cfg;
    memset(&cfg, 0, sizeof(cfg));
    cfg.nursery_bytes = ERA_GEN_DEFAULT_NURSERY_BYTES;
    cfg.min_nursery_bytes = ERA_GEN_DEFAULT_MIN_NURSERY;
    cfg.max_nursery_bytes = ERA_GEN_DEFAULT_MAX_NURSERY;
    cfg.old_block_bytes = ERA_GEN_DEFAULT_OLD_BLOCK_BYTES;
    cfg.large_obj_threshold = ERA_GEN_DEFAULT_LARGE_THRESHOLD;
    cfg.major_gc_threshold = ERA_GEN_DEFAULT_MAJOR_THRESHOLD;
    cfg.max_heap_bytes = ERA_GEN_DEFAULT_MAX_HEAP_BYTES;
    cfg.promote_age = (uint8_t)ERA_GEN_DEFAULT_PROMOTE_AGE;
    cfg.adaptive_enabled = true;
    cfg.stress_mode = false;
    return cfg;
}

static size_t normalize_nursery_size(size_t value, size_t fallback) {
    size_t v = (value > 0u) ? value : fallback;
    if (v < ERA_GEN_MIN_FLOOR) v = ERA_GEN_MIN_FLOOR;
    size_t aligned = align_up(v, ERA_GEN_ALIGN);
    return (aligned > 0u) ? aligned : ERA_GEN_DEFAULT_NURSERY_BYTES;
}

bool era_gen_init(EraGenHeap *heap, const EraGenConfig *config) {
    if (heap == NULL) return false;
    memset(heap, 0, sizeof(*heap));

    EraGenConfig cfg = (config != NULL) ? *config : era_gen_config_default();
    cfg.min_nursery_bytes = normalize_nursery_size(cfg.min_nursery_bytes, ERA_GEN_DEFAULT_MIN_NURSERY);
    cfg.max_nursery_bytes = normalize_nursery_size(cfg.max_nursery_bytes, ERA_GEN_DEFAULT_MAX_NURSERY);
    if (cfg.max_nursery_bytes < cfg.min_nursery_bytes) {
        cfg.max_nursery_bytes = cfg.min_nursery_bytes;
    }
    cfg.nursery_bytes = normalize_nursery_size(cfg.nursery_bytes, ERA_GEN_DEFAULT_NURSERY_BYTES);
    if (cfg.nursery_bytes < cfg.min_nursery_bytes) {
        cfg.nursery_bytes = cfg.min_nursery_bytes;
    }
    if (cfg.nursery_bytes > cfg.max_nursery_bytes) {
        cfg.nursery_bytes = cfg.max_nursery_bytes;
    }

    size_t old_blk = (cfg.old_block_bytes > 0u) ? cfg.old_block_bytes : ERA_GEN_DEFAULT_OLD_BLOCK_BYTES;
    if (old_blk < ERA_GEN_CARD_BYTES) old_blk = ERA_GEN_CARD_BYTES;
    old_blk = align_up(old_blk, ERA_GEN_CARD_BYTES);
    cfg.old_block_bytes = (old_blk > 0u) ? old_blk : ERA_GEN_DEFAULT_OLD_BLOCK_BYTES;

    if (cfg.large_obj_threshold == 0u) {
        cfg.large_obj_threshold = ERA_GEN_DEFAULT_LARGE_THRESHOLD;
    }
    if (cfg.major_gc_threshold == 0u) {
        cfg.major_gc_threshold = ERA_GEN_DEFAULT_MAJOR_THRESHOLD;
    }
    if (cfg.max_heap_bytes == 0u) {
        cfg.max_heap_bytes = ERA_GEN_DEFAULT_MAX_HEAP_BYTES;
    }
    if (cfg.promote_age == 0u) {
        cfg.promote_age = (uint8_t)ERA_GEN_DEFAULT_PROMOTE_AGE;
    }

    heap->nursery_from = (uint8_t *)malloc(cfg.nursery_bytes);
    if (heap->nursery_from == NULL) {
        heap->oom_triggered = true;
        return false;
    }
    heap->nursery_to = (uint8_t *)malloc(cfg.nursery_bytes);
    if (heap->nursery_to == NULL) {
        free(heap->nursery_from);
        heap->nursery_from = NULL;
        heap->oom_triggered = true;
        return false;
    }

    heap->config = cfg;
    heap->nursery_from_cap = cfg.nursery_bytes;
    heap->nursery_to_cap = cfg.nursery_bytes;
    heap->nursery_limit = cfg.nursery_bytes;
    heap->target_nursery_bytes = cfg.nursery_bytes;
    heap->next_major_gc_bytes = cfg.major_gc_threshold;
    return true;
}

static void old_block_free(EraGenOldBlock *block) {
    if (block == NULL) return;
    free(block->mem);
    free(block->cards);
    free(block->card_first);
    free(block);
}

void era_gen_free(EraGenHeap *heap) {
    if (heap == NULL) return;

    free(heap->nursery_from);
    free(heap->nursery_to);
    heap->nursery_from = NULL;
    heap->nursery_to = NULL;
    heap->nursery_from_cap = 0u;
    heap->nursery_to_cap = 0u;
    heap->nursery_limit = 0u;
    heap->nursery_used = 0u;
    heap->nursery_objects = 0u;

    EraGenOldBlock *blk = heap->old_blocks;
    while (blk != NULL) {
        EraGenOldBlock *next = blk->next;
        old_block_free(blk);
        blk = next;
    }
    heap->old_blocks = NULL;
    heap->old_block_count = 0u;
    heap->old_free_head = NULL;
    heap->old_bytes = 0u;
    heap->old_objects = 0u;

    EraGenObj *lo = heap->large_head;
    while (lo != NULL) {
        EraGenObj *next = lo->next;
        lo->magic = 0u;
        free(lo);
        lo = next;
    }
    heap->large_head = NULL;
    heap->large_bytes = 0u;
    heap->large_objects = 0u;
    heap->any_large_dirty = false;
    heap->external_bytes = 0u;
}

static void old_block_record_slot(EraGenOldBlock *block, size_t off) {
    size_t card = off >> ERA_GEN_CARD_SHIFT;
    if (card < block->card_count && off < block->card_first[card]) {
        block->card_first[card] = off;
    }
}

static EraGenOldBlock *old_block_create(EraGenHeap *heap, size_t min_bytes) {
    size_t cap = heap->config.old_block_bytes;
    if (min_bytes > cap) {
        cap = align_up(min_bytes, ERA_GEN_CARD_BYTES);
        if (cap == 0u) return NULL;
    }
    size_t card_count = cap / ERA_GEN_CARD_BYTES;
    if (card_count == 0u) card_count = 1u;

    EraGenOldBlock *block = (EraGenOldBlock *)calloc(1u, sizeof(EraGenOldBlock));
    if (block == NULL) return NULL;

    block->mem = (uint8_t *)malloc(cap);
    block->cards = (uint8_t *)calloc(card_count, sizeof(uint8_t));
    block->card_first = (size_t *)malloc(card_count * sizeof(size_t));
    if (block->mem == NULL || block->cards == NULL || block->card_first == NULL) {
        old_block_free(block);
        return NULL;
    }

    for (size_t i = 0u; i < card_count; i++) {
        block->card_first[i] = ERA_GEN_NO_SLOT;
    }
    block->capacity = cap;
    block->used = 0u;
    block->card_count = card_count;
    block->any_dirty = false;
    block->next = heap->old_blocks;
    heap->old_blocks = block;
    heap->old_block_count++;
    return block;
}

static EraGenObj *old_alloc_slot(EraGenHeap *heap, size_t alloc_bytes, EraGenOldBlock **out_block) {
    size_t hdr_size = gen_header_size();

    /* First-fit search in the old-gen free list. */
    EraGenObj **link = &heap->old_free_head;
    while (*link != NULL) {
        EraGenObj *slot = *link;
        if (slot->alloc_bytes >= alloc_bytes) {
            size_t remaining = slot->alloc_bytes - alloc_bytes;
            if (remaining == 0u || remaining >= hdr_size) {
                EraGenOldBlock *blk = slot->old_block;
                size_t slot_off = (size_t)((uint8_t *)slot - blk->mem);
                *link = slot->next;

                if (remaining >= hdr_size) {
                    size_t tail_off = slot_off + alloc_bytes;
                    EraGenObj *tail = (EraGenObj *)(void *)(blk->mem + tail_off);
                    memset(tail, 0, sizeof(*tail));
                    tail->magic = ERA_GEN_FREE_MAGIC;
                    tail->kind = 0u;
                    tail->gen = (uint8_t)ERA_GEN_OLD;
                    tail->alloc_bytes = remaining;
                    tail->old_block = blk;
                    tail->next = heap->old_free_head;
                    heap->old_free_head = tail;
                    old_block_record_slot(blk, tail_off);
                }
                old_block_record_slot(blk, slot_off);
                *out_block = blk;
                return slot;
            }
        }
        link = &slot->next;
    }

    /* Bump inside an existing block with room. */
    for (EraGenOldBlock *blk = heap->old_blocks; blk != NULL; blk = blk->next) {
        if (blk->capacity - blk->used >= alloc_bytes) {
            size_t off = blk->used;
            blk->used += alloc_bytes;
            old_block_record_slot(blk, off);
            *out_block = blk;
            return (EraGenObj *)(void *)(blk->mem + off);
        }
    }

    /* Allocate a new old-gen block. */
    EraGenOldBlock *new_blk = old_block_create(heap, alloc_bytes);
    if (new_blk == NULL) {
        return NULL;
    }
    size_t off = new_blk->used;
    new_blk->used += alloc_bytes;
    old_block_record_slot(new_blk, off);
    *out_block = new_blk;
    return (EraGenObj *)(void *)(new_blk->mem + off);
}

static void mark_old_card_dirty(EraGenHeap *heap, EraGenObj *obj) {
    EraGenOldBlock *blk = obj->old_block;
    if (blk == NULL) return;
    size_t off = (size_t)((uint8_t *)obj - blk->mem);
    size_t card = off >> ERA_GEN_CARD_SHIFT;
    if (card < blk->card_count) {
        if (blk->cards[card] == 0u) {
            blk->cards[card] = 1u;
            heap->cards_marked++;
        }
        blk->any_dirty = true;
    }
}

void era_gen_write_barrier(EraGenHeap *heap, EraGenObj *container_obj, const EraGenObj *field_value) {
    if (heap == NULL || container_obj == NULL || field_value == NULL) return;
    if (container_obj->gen == (uint8_t)ERA_GEN_NURSERY) return;
    if (field_value->gen != (uint8_t)ERA_GEN_NURSERY) return;

    if (container_obj->gen == (uint8_t)ERA_GEN_OLD) {
        mark_old_card_dirty(heap, container_obj);
    } else if (container_obj->gen == (uint8_t)ERA_GEN_LARGE) {
        if ((container_obj->flags & (uint8_t)ERA_GEN_FLAG_DIRTY) == 0u) {
            container_obj->flags |= (uint8_t)ERA_GEN_FLAG_DIRTY;
            heap->cards_marked++;
        }
        heap->any_large_dirty = true;
    }
}

bool era_gen_set_ref(EraGenHeap *heap, EraGenObj *container_obj, uint32_t index, EraGenObj *field_value) {
    if (heap == NULL || container_obj == NULL || index >= container_obj->ref_count) {
        return false;
    }
    EraGenObj **refs = era_gen_obj_refs(container_obj);
    refs[index] = field_value;
    era_gen_write_barrier(heap, container_obj, field_value);
    return true;
}

EraGenObj *era_gen_get_ref(const EraGenObj *container_obj, uint32_t index) {
    if (container_obj == NULL || index >= container_obj->ref_count) {
        return NULL;
    }
    EraGenObj *const *refs = era_gen_obj_refs_const(container_obj);
    return refs[index];
}

typedef struct ObjStack {
    EraGenObj **data;
    size_t      count;
    size_t      cap;
    bool        oom;
} ObjStack;

static bool obj_stack_push(ObjStack *stack, EraGenObj *obj) {
    if (stack->count == stack->cap) {
        size_t new_cap = (stack->cap == 0u) ? 64u : stack->cap * 2u;
        if (new_cap < stack->cap || new_cap > SIZE_MAX / sizeof(EraGenObj *)) {
            stack->oom = true;
            return false;
        }
        EraGenObj **new_data = (EraGenObj **)realloc(stack->data, new_cap * sizeof(EraGenObj *));
        if (new_data == NULL) {
            stack->oom = true;
            return false;
        }
        stack->data = new_data;
        stack->cap = new_cap;
    }
    stack->data[stack->count++] = obj;
    return true;
}

typedef struct MinorGcCtx {
    EraGenHeap *heap;
    size_t      to_used;
    uint64_t    to_objects;
    uint64_t    survived_count;
    size_t      survived_bytes;
    uint64_t    promoted_count;
    size_t      promoted_bytes;
    uint64_t    cards_scanned;
    uint64_t    dirty_old_scanned;
    ObjStack    promoted_stack;
} MinorGcCtx;

static void minor_evacuate_slot(MinorGcCtx *ctx, EraGenObj **slot) {
    EraGenObj *obj = *slot;
    if (obj == NULL || obj->gen != (uint8_t)ERA_GEN_NURSERY) {
        return;
    }
    EraGenHeap *heap = ctx->heap;
    /* Only evacuate objects residing in from-space; skip objects already in
       to-space (e.g. if a slot is revisited after promotion into a dirty card). */
    uintptr_t obj_addr = (uintptr_t)obj;
    uintptr_t from_addr = (uintptr_t)heap->nursery_from;
    if (obj_addr - from_addr >= heap->nursery_used) {
        return;
    }
    if ((obj->flags & (uint8_t)ERA_GEN_FLAG_FORWARDED) != 0u) {
        *slot = obj->forwarding;
        return;
    }

    size_t sz = obj->alloc_bytes;
    uint8_t next_age = (obj->age < UINT8_MAX) ? (uint8_t)(obj->age + 1u) : obj->age;
    bool should_promote = (next_age >= heap->config.promote_age);

    if (should_promote) {
        /* Reserve promoted stack entry before allocating old-gen slot so we never
           leave a promoted object unscanned on OOM. */
        if (ctx->promoted_stack.count == ctx->promoted_stack.cap) {
            size_t new_cap = (ctx->promoted_stack.cap == 0u) ? 64u : ctx->promoted_stack.cap * 2u;
            EraGenObj **new_data = NULL;
            if (new_cap > ctx->promoted_stack.cap && new_cap <= SIZE_MAX / sizeof(EraGenObj *)) {
                new_data = (EraGenObj **)realloc(ctx->promoted_stack.data, new_cap * sizeof(EraGenObj *));
            }
            if (new_data != NULL) {
                ctx->promoted_stack.data = new_data;
                ctx->promoted_stack.cap = new_cap;
            } else {
                should_promote = false;
            }
        }
    }

    if (should_promote) {
        EraGenOldBlock *blk = NULL;
        EraGenObj *dst = old_alloc_slot(heap, sz, &blk);
        if (dst != NULL) {
            memcpy(dst, obj, sz);
            dst->gen = (uint8_t)ERA_GEN_OLD;
            dst->age = next_age;
            dst->flags = 0u;
            dst->forwarding = NULL;
            dst->next = NULL;
            dst->old_block = blk;

            obj->flags |= (uint8_t)ERA_GEN_FLAG_FORWARDED;
            obj->forwarding = dst;
            *slot = dst;

            heap->old_objects++;
            heap->old_bytes += sz;
            heap->promotions++;
            ctx->promoted_count++;
            ctx->promoted_bytes += sz;
            ctx->survived_count++;
            ctx->survived_bytes += sz;
            ctx->promoted_stack.data[ctx->promoted_stack.count++] = dst;
            return;
        }
    }

    /* Keep in nursery to-space. */
    if (ctx->to_used + sz > heap->nursery_to_cap) {
        /* Defensive fallback: promote if to-space cannot fit due to prior OOM. */
        EraGenOldBlock *blk = NULL;
        EraGenObj *dst = old_alloc_slot(heap, sz, &blk);
        if (dst == NULL) {
            heap->oom_triggered = true;
            return;
        }
        memcpy(dst, obj, sz);
        dst->gen = (uint8_t)ERA_GEN_OLD;
        dst->age = next_age;
        dst->flags = 0u;
        dst->forwarding = NULL;
        dst->next = NULL;
        dst->old_block = blk;
        obj->flags |= (uint8_t)ERA_GEN_FLAG_FORWARDED;
        obj->forwarding = dst;
        *slot = dst;
        heap->old_objects++;
        heap->old_bytes += sz;
        heap->promotions++;
        ctx->promoted_count++;
        ctx->promoted_bytes += sz;
        ctx->survived_count++;
        ctx->survived_bytes += sz;
        (void)obj_stack_push(&ctx->promoted_stack, dst);
        return;
    }

    EraGenObj *dst = (EraGenObj *)(void *)(heap->nursery_to + ctx->to_used);
    memcpy(dst, obj, sz);
    dst->gen = (uint8_t)ERA_GEN_NURSERY;
    dst->age = next_age;
    dst->flags = 0u;
    dst->forwarding = NULL;
    dst->next = NULL;
    dst->old_block = NULL;

    obj->flags |= (uint8_t)ERA_GEN_FLAG_FORWARDED;
    obj->forwarding = dst;
    *slot = dst;

    ctx->to_used += sz;
    ctx->to_objects++;
    ctx->survived_count++;
    ctx->survived_bytes += sz;
}

static void minor_visit_root(EraGenObj **slot, void *ctx) {
    minor_evacuate_slot((MinorGcCtx *)ctx, slot);
}

static bool resize_empty_buffer(uint8_t **buf, size_t *cap, size_t new_bytes) {
    if (*cap == new_bytes) return true;
    uint8_t *new_buf = (uint8_t *)malloc(new_bytes);
    if (new_buf == NULL) return false;
    free(*buf);
    *buf = new_buf;
    *cap = new_bytes;
    return true;
}

static void sync_nursery_capacities(EraGenHeap *heap) {
    size_t target = heap->target_nursery_bytes;

    if (heap->nursery_used == 0u) {
        (void)resize_empty_buffer(&heap->nursery_from, &heap->nursery_from_cap, target);
        (void)resize_empty_buffer(&heap->nursery_to, &heap->nursery_to_cap, target);
        heap->nursery_limit = heap->nursery_from_cap;
        return;
    }

    if (target > heap->nursery_from_cap) {
        /* Growing: expand empty to-space now; next minor GC swaps into it. */
        (void)resize_empty_buffer(&heap->nursery_to, &heap->nursery_to_cap, target);
        heap->nursery_limit = heap->nursery_from_cap;
    } else if (target < heap->nursery_from_cap) {
        /* Shrinking: only shrink empty to-space when live bytes already fit. */
        if (heap->nursery_used <= target) {
            if (resize_empty_buffer(&heap->nursery_to, &heap->nursery_to_cap, target)) {
                heap->nursery_limit = target;
            }
        } else {
            heap->nursery_limit = heap->nursery_from_cap;
        }
    } else {
        /* Target matches active from-space; keep to-space matched too. */
        (void)resize_empty_buffer(&heap->nursery_to, &heap->nursery_to_cap, target);
        heap->nursery_limit = heap->nursery_from_cap;
    }
}

void era_gen_minor_gc(EraGenHeap *heap, EraGenRootScannerFn scanner, void *scanner_ctx) {
    if (heap == NULL || scanner == NULL) return;

    size_t live_before_bytes = heap->nursery_used;
    uint64_t live_before_objs = heap->nursery_objects;

    MinorGcCtx ctx;
    memset(&ctx, 0, sizeof(ctx));
    ctx.heap = heap;

    /* 1. Evacuate root slots. */
    scanner(minor_visit_root, &ctx, scanner_ctx);

    /* 2. Scan dirty cards in old-generation blocks. */
    for (EraGenOldBlock *blk = heap->old_blocks; blk != NULL; blk = blk->next) {
        if (!blk->any_dirty) continue;
        blk->any_dirty = false;

        for (size_t c = 0u; c < blk->card_count; c++) {
            if (blk->cards[c] == 0u) continue;
            blk->cards[c] = 0u;
            ctx.cards_scanned++;

            size_t off = blk->card_first[c];
            if (off == ERA_GEN_NO_SLOT) continue;

            size_t card_end = (c + 1u) * ERA_GEN_CARD_BYTES;
            while (off < blk->used && off < card_end) {
                EraGenObj *slot = (EraGenObj *)(void *)(blk->mem + off);
                if (slot->magic == ERA_GEN_HEADER_MAGIC && slot->gen == (uint8_t)ERA_GEN_OLD) {
                    ctx.dirty_old_scanned++;
                    EraGenObj **refs = era_gen_obj_refs(slot);
                    bool still_points_young = false;
                    for (uint32_t i = 0u; i < slot->ref_count; i++) {
                        minor_evacuate_slot(&ctx, &refs[i]);
                        if (refs[i] != NULL && refs[i]->gen == (uint8_t)ERA_GEN_NURSERY) {
                            still_points_young = true;
                        }
                    }
                    if (still_points_young) {
                        blk->cards[c] = 1u;
                        blk->any_dirty = true;
                    }
                }
                if (slot->alloc_bytes == 0u) break;
                off += slot->alloc_bytes;
            }
        }
    }

    /* 3. Scan dirty large objects. */
    if (heap->any_large_dirty) {
        heap->any_large_dirty = false;
        for (EraGenObj *lo = heap->large_head; lo != NULL; lo = lo->next) {
            if ((lo->flags & (uint8_t)ERA_GEN_FLAG_DIRTY) == 0u) continue;
            lo->flags &= (uint8_t)~ERA_GEN_FLAG_DIRTY;

            EraGenObj **refs = era_gen_obj_refs(lo);
            bool still_points_young = false;
            for (uint32_t i = 0u; i < lo->ref_count; i++) {
                minor_evacuate_slot(&ctx, &refs[i]);
                if (refs[i] != NULL && refs[i]->gen == (uint8_t)ERA_GEN_NURSERY) {
                    still_points_young = true;
                }
            }
            if (still_points_young) {
                lo->flags |= (uint8_t)ERA_GEN_FLAG_DIRTY;
                heap->any_large_dirty = true;
            }
        }
    }

    /* 4. Cheney BFS scan across to-space and promoted objects. */
    size_t scan_off = 0u;
    while (scan_off < ctx.to_used || ctx.promoted_stack.count > 0u) {
        while (scan_off < ctx.to_used) {
            EraGenObj *obj = (EraGenObj *)(void *)(heap->nursery_to + scan_off);
            EraGenObj **refs = era_gen_obj_refs(obj);
            for (uint32_t i = 0u; i < obj->ref_count; i++) {
                minor_evacuate_slot(&ctx, &refs[i]);
            }
            scan_off += obj->alloc_bytes;
        }
        while (ctx.promoted_stack.count > 0u) {
            EraGenObj *pobj = ctx.promoted_stack.data[--ctx.promoted_stack.count];
            EraGenObj **refs = era_gen_obj_refs(pobj);
            bool still_points_young = false;
            for (uint32_t i = 0u; i < pobj->ref_count; i++) {
                minor_evacuate_slot(&ctx, &refs[i]);
                if (refs[i] != NULL && refs[i]->gen == (uint8_t)ERA_GEN_NURSERY) {
                    still_points_young = true;
                }
            }
            if (still_points_young) {
                mark_old_card_dirty(heap, pobj);
            }
        }
    }

    free(ctx.promoted_stack.data);

    /* 5. Flip semi-spaces and reset nursery bump cursor in O(1). */
    uint8_t *tmp_buf = heap->nursery_from;
    size_t tmp_cap = heap->nursery_from_cap;
    heap->nursery_from = heap->nursery_to;
    heap->nursery_from_cap = heap->nursery_to_cap;
    heap->nursery_to = tmp_buf;
    heap->nursery_to_cap = tmp_cap;
    heap->nursery_used = ctx.to_used;
    heap->nursery_objects = ctx.to_objects;

    uint64_t freed_objs = (live_before_objs >= ctx.survived_count)
        ? (live_before_objs - ctx.survived_count) : 0u;
    size_t freed_bytes = (live_before_bytes >= ctx.survived_bytes)
        ? (live_before_bytes - ctx.survived_bytes) : 0u;

    heap->total_freed += freed_objs;
    heap->total_freed_bytes += (uint64_t)freed_bytes;
    heap->minor_collections++;
    heap->cards_scanned += ctx.cards_scanned;
    heap->dirty_old_scanned += ctx.dirty_old_scanned;

    /* 6. Deterministic adaptive nursery tuning. */
    double survival_rate = (live_before_bytes > 0u)
        ? ((double)ctx.survived_bytes / (double)live_before_bytes)
        : 0.0;
    heap->last_survival_rate = survival_rate;

    if (heap->config.adaptive_enabled && live_before_bytes > 0u) {
        size_t cur_target = heap->target_nursery_bytes;
        size_t next_target = cur_target;

        if (survival_rate > ERA_GEN_GROW_SURVIVAL_RATE) {
            if (cur_target <= heap->config.max_nursery_bytes / 2u) {
                next_target = cur_target * 2u;
            } else {
                next_target = heap->config.max_nursery_bytes;
            }
            next_target = normalize_nursery_size(next_target, cur_target);
            if (next_target > heap->config.max_nursery_bytes) {
                next_target = heap->config.max_nursery_bytes;
            }
        } else if (survival_rate < ERA_GEN_SHRINK_SURVIVAL_RATE) {
            next_target = cur_target / 2u;
            next_target = normalize_nursery_size(next_target, heap->config.min_nursery_bytes);
            if (next_target < heap->config.min_nursery_bytes) {
                next_target = heap->config.min_nursery_bytes;
            }
        }

        if (next_target != cur_target) {
            heap->target_nursery_bytes = next_target;
            heap->nursery_resizes++;
        }
    }

    sync_nursery_capacities(heap);
}

static void major_visit_root(EraGenObj **slot, void *ctx) {
    if (slot == NULL || *slot == NULL) return;
    EraGenObj *obj = *slot;
    if ((obj->flags & (uint8_t)ERA_GEN_FLAG_MARKED) != 0u) return;
    obj->flags |= (uint8_t)ERA_GEN_FLAG_MARKED;
    (void)obj_stack_push((ObjStack *)ctx, obj);
}

static void clear_all_marks(EraGenHeap *heap) {
    size_t off = 0u;
    while (off < heap->nursery_used) {
        EraGenObj *obj = (EraGenObj *)(void *)(heap->nursery_from + off);
        obj->flags &= (uint8_t)~ERA_GEN_FLAG_MARKED;
        if (obj->alloc_bytes == 0u) break;
        off += obj->alloc_bytes;
    }
    for (EraGenOldBlock *blk = heap->old_blocks; blk != NULL; blk = blk->next) {
        size_t boff = 0u;
        while (boff < blk->used) {
            EraGenObj *slot = (EraGenObj *)(void *)(blk->mem + boff);
            slot->flags &= (uint8_t)~ERA_GEN_FLAG_MARKED;
            if (slot->alloc_bytes == 0u) break;
            boff += slot->alloc_bytes;
        }
    }
    for (EraGenObj *lo = heap->large_head; lo != NULL; lo = lo->next) {
        lo->flags &= (uint8_t)~ERA_GEN_FLAG_MARKED;
    }
}

static void update_next_major_threshold(EraGenHeap *heap) {
    size_t live = 0u;
    if (size_add_overflow(heap->old_bytes, heap->large_bytes, &live) ||
        size_add_overflow(live, heap->external_bytes, &live)) {
        heap->next_major_gc_bytes = heap->config.max_heap_bytes;
        return;
    }
    size_t doubled = (live <= SIZE_MAX / 2u) ? (live * 2u) : SIZE_MAX;
    if (doubled < heap->config.major_gc_threshold) {
        doubled = heap->config.major_gc_threshold;
    }
    heap->next_major_gc_bytes = doubled;
}

void era_gen_major_gc(EraGenHeap *heap, EraGenRootScannerFn scanner, void *scanner_ctx) {
    if (heap == NULL || scanner == NULL) return;

    /* 1. Iterative BFS mark from roots across nursery, old, and large spaces. */
    ObjStack queue;
    memset(&queue, 0, sizeof(queue));

    scanner(major_visit_root, &queue, scanner_ctx);
    size_t head = 0u;
    while (head < queue.count && !queue.oom) {
        EraGenObj *obj = queue.data[head++];
        EraGenObj **refs = era_gen_obj_refs(obj);
        for (uint32_t i = 0u; i < obj->ref_count; i++) {
            EraGenObj *child = refs[i];
            if (child != NULL && (child->flags & (uint8_t)ERA_GEN_FLAG_MARKED) == 0u) {
                child->flags |= (uint8_t)ERA_GEN_FLAG_MARKED;
                (void)obj_stack_push(&queue, child);
            }
        }
    }

    free(queue.data);
    if (queue.oom) {
        clear_all_marks(heap);
        return;
    }

    /* 2. Clear marks on nursery objects; wipe ref slots on unreachable nursery
          objects so they cannot retain dangling pointers to swept old/large objects. */
    size_t noff = 0u;
    while (noff < heap->nursery_used) {
        EraGenObj *obj = (EraGenObj *)(void *)(heap->nursery_from + noff);
        if ((obj->flags & (uint8_t)ERA_GEN_FLAG_MARKED) != 0u) {
            obj->flags &= (uint8_t)~ERA_GEN_FLAG_MARKED;
        } else if (obj->ref_count > 0u) {
            EraGenObj **refs = era_gen_obj_refs(obj);
            memset(refs, 0, (size_t)obj->ref_count * sizeof(EraGenObj *));
        }
        if (obj->alloc_bytes == 0u) break;
        noff += obj->alloc_bytes;
    }

    /* 3. Sweep old generation blocks: rebuild free list, coalesce adjacent free slots,
          recompute card_first offsets, and refresh dirty cards for surviving objects. */
    heap->old_free_head = NULL;
    for (EraGenOldBlock *blk = heap->old_blocks; blk != NULL; blk = blk->next) {
        memset(blk->cards, 0, blk->card_count);
        for (size_t c = 0u; c < blk->card_count; c++) {
            blk->card_first[c] = ERA_GEN_NO_SLOT;
        }
        blk->any_dirty = false;

        size_t boff = 0u;
        EraGenObj *prev_free = NULL;
        size_t prev_free_off = 0u;

        while (boff < blk->used) {
            EraGenObj *slot = (EraGenObj *)(void *)(blk->mem + boff);
            size_t slot_size = slot->alloc_bytes;
            if (slot_size == 0u) break;

            if (slot->magic == ERA_GEN_HEADER_MAGIC && (slot->flags & (uint8_t)ERA_GEN_FLAG_MARKED) != 0u) {
                /* Surviving old object. */
                slot->flags &= (uint8_t)~ERA_GEN_FLAG_MARKED;
                prev_free = NULL;
                old_block_record_slot(blk, boff);

                EraGenObj **refs = era_gen_obj_refs(slot);
                for (uint32_t i = 0u; i < slot->ref_count; i++) {
                    if (refs[i] != NULL && refs[i]->gen == (uint8_t)ERA_GEN_NURSERY) {
                        size_t card = boff >> ERA_GEN_CARD_SHIFT;
                        if (card < blk->card_count) {
                            blk->cards[card] = 1u;
                            blk->any_dirty = true;
                        }
                        break;
                    }
                }
            } else {
                /* Dead old object or existing free slot. */
                if (slot->magic == ERA_GEN_HEADER_MAGIC) {
                    if (heap->old_bytes >= slot_size) {
                        heap->old_bytes -= slot_size;
                    } else {
                        heap->old_bytes = 0u;
                    }
                    if (heap->old_objects > 0u) {
                        heap->old_objects--;
                    }
                    heap->total_freed++;
                    heap->total_freed_bytes += (uint64_t)slot_size;
                }

                if (prev_free != NULL) {
                    /* Coalesce into previous free slot. */
                    prev_free->alloc_bytes += slot_size;
                    old_block_record_slot(blk, prev_free_off);
                } else {
                    memset(slot, 0, sizeof(*slot));
                    slot->magic = ERA_GEN_FREE_MAGIC;
                    slot->kind = 0u;
                    slot->gen = (uint8_t)ERA_GEN_OLD;
                    slot->alloc_bytes = slot_size;
                    slot->old_block = blk;
                    slot->next = heap->old_free_head;
                    heap->old_free_head = slot;
                    prev_free = slot;
                    prev_free_off = boff;
                    old_block_record_slot(blk, boff);
                }
            }

            boff += slot_size;
        }
    }

    /* 4. Sweep large-object space. */
    heap->any_large_dirty = false;
    EraGenObj **lo_link = &heap->large_head;
    while (*lo_link != NULL) {
        EraGenObj *lo = *lo_link;
        if ((lo->flags & (uint8_t)ERA_GEN_FLAG_MARKED) != 0u) {
            lo->flags &= (uint8_t)~(ERA_GEN_FLAG_MARKED | ERA_GEN_FLAG_DIRTY);
            EraGenObj **refs = era_gen_obj_refs(lo);
            for (uint32_t i = 0u; i < lo->ref_count; i++) {
                if (refs[i] != NULL && refs[i]->gen == (uint8_t)ERA_GEN_NURSERY) {
                    lo->flags |= (uint8_t)ERA_GEN_FLAG_DIRTY;
                    heap->any_large_dirty = true;
                    break;
                }
            }
            lo_link = &lo->next;
        } else {
            *lo_link = lo->next;
            if (heap->large_bytes >= lo->alloc_bytes) {
                heap->large_bytes -= lo->alloc_bytes;
            } else {
                heap->large_bytes = 0u;
            }
            if (heap->large_objects > 0u) {
                heap->large_objects--;
            }
            heap->total_freed++;
            heap->total_freed_bytes += (uint64_t)lo->alloc_bytes;
            lo->magic = 0u;
            free(lo);
        }
    }

    heap->major_collections++;
    update_next_major_threshold(heap);
}

static size_t total_accounted_bytes(const EraGenHeap *heap) {
    size_t sum = heap->nursery_used;
    if (size_add_overflow(sum, heap->old_bytes, &sum)) return SIZE_MAX;
    if (size_add_overflow(sum, heap->large_bytes, &sum)) return SIZE_MAX;
    if (size_add_overflow(sum, heap->external_bytes, &sum)) return SIZE_MAX;
    return sum;
}

static size_t major_pressure_bytes(const EraGenHeap *heap) {
    size_t sum = heap->old_bytes;
    if (size_add_overflow(sum, heap->large_bytes, &sum)) return SIZE_MAX;
    if (size_add_overflow(sum, heap->external_bytes, &sum)) return SIZE_MAX;
    return sum;
}

static void init_new_obj(EraGenObj *obj, uint8_t kind, uint8_t gen, uint32_t ref_count, uint32_t data_bytes, size_t alloc_bytes, EraGenOldBlock *old_block) {
    memset(obj, 0, alloc_bytes);
    obj->magic = ERA_GEN_HEADER_MAGIC;
    obj->kind = kind;
    obj->gen = gen;
    obj->age = 0u;
    obj->flags = 0u;
    obj->ref_count = ref_count;
    obj->data_bytes = data_bytes;
    obj->alloc_bytes = alloc_bytes;
    obj->forwarding = NULL;
    obj->next = NULL;
    obj->old_block = old_block;
}

EraGenObj *era_gen_alloc(
    EraGenHeap *heap,
    uint8_t kind,
    uint32_t ref_count,
    uint32_t data_bytes,
    EraGenRootScannerFn scanner,
    void *scanner_ctx)
{
    if (heap == NULL || kind == 0u) return NULL;

    size_t alloc_bytes = 0u;
    if (!compute_alloc_bytes(ref_count, data_bytes, &alloc_bytes)) {
        heap->oom_triggered = true;
        return NULL;
    }

    /* Stress mode: minor GC every alloc, major GC every 4th alloc. */
    if (heap->config.stress_mode && scanner != NULL) {
        if (((heap->alloc_count + 1u) % 4u) == 0u) {
            era_gen_major_gc(heap, scanner, scanner_ctx);
        } else {
            era_gen_minor_gc(heap, scanner, scanner_ctx);
        }
    }

    /* Major GC trigger check (includes external memory pressure). */
    size_t pressure = major_pressure_bytes(heap);
    if (scanner != NULL && (pressure >= heap->next_major_gc_bytes ||
        (alloc_bytes >= heap->config.large_obj_threshold &&
         (pressure > SIZE_MAX - alloc_bytes || pressure + alloc_bytes >= heap->next_major_gc_bytes)))) {
        era_gen_major_gc(heap, scanner, scanner_ctx);
    }

    /* Hard heap cap check before allocating. */
    size_t cur_total = total_accounted_bytes(heap);
    if (cur_total > SIZE_MAX - alloc_bytes || cur_total + alloc_bytes > heap->config.max_heap_bytes) {
        if (scanner != NULL) {
            era_gen_minor_gc(heap, scanner, scanner_ctx);
            era_gen_major_gc(heap, scanner, scanner_ctx);
        }
        cur_total = total_accounted_bytes(heap);
        if (cur_total > SIZE_MAX - alloc_bytes || cur_total + alloc_bytes > heap->config.max_heap_bytes) {
            heap->oom_triggered = true;
            return NULL;
        }
    }

    heap->alloc_count++;

    /* Large-object space path (never copied, swept on major GC). */
    if (alloc_bytes >= heap->config.large_obj_threshold || alloc_bytes > heap->nursery_limit) {
        EraGenObj *lo = (EraGenObj *)malloc(alloc_bytes);
        if (lo == NULL) {
            heap->oom_triggered = true;
            return NULL;
        }
        init_new_obj(lo, kind, (uint8_t)ERA_GEN_LARGE, ref_count, data_bytes, alloc_bytes, NULL);
        lo->next = heap->large_head;
        heap->large_head = lo;
        heap->large_bytes += alloc_bytes;
        heap->large_objects++;
        heap->total_allocated++;
        heap->total_allocated_bytes += (uint64_t)alloc_bytes;
        return lo;
    }

    /* Nursery bump-pointer fast path. */
    if (heap->nursery_used + alloc_bytes > heap->nursery_limit) {
        if (scanner != NULL) {
            era_gen_minor_gc(heap, scanner, scanner_ctx);
        }
    }

    if (heap->nursery_used + alloc_bytes <= heap->nursery_limit) {
        EraGenObj *obj = (EraGenObj *)(void *)(heap->nursery_from + heap->nursery_used);
        heap->nursery_used += alloc_bytes;
        heap->nursery_objects++;
        heap->total_allocated++;
        heap->total_allocated_bytes += (uint64_t)alloc_bytes;
        init_new_obj(obj, kind, (uint8_t)ERA_GEN_NURSERY, ref_count, data_bytes, alloc_bytes, NULL);
        return obj;
    }

    /* If nursery is genuinely full even after minor GC (e.g. scanner == NULL),
       fall back to old-gen so we stay safe without corrupting memory. */
    EraGenOldBlock *blk = NULL;
    EraGenObj *old_obj = old_alloc_slot(heap, alloc_bytes, &blk);
    if (old_obj == NULL) {
        heap->oom_triggered = true;
        return NULL;
    }
    init_new_obj(old_obj, kind, (uint8_t)ERA_GEN_OLD, ref_count, data_bytes, alloc_bytes, blk);
    heap->old_bytes += alloc_bytes;
    heap->old_objects++;
    heap->total_allocated++;
    heap->total_allocated_bytes += (uint64_t)alloc_bytes;
    return old_obj;
}

void era_gen_add_external_bytes(EraGenHeap *heap, size_t bytes, EraGenRootScannerFn scanner, void *scanner_ctx) {
    if (heap == NULL || bytes == 0u) return;
    if (size_add_overflow(heap->external_bytes, bytes, &heap->external_bytes)) {
        heap->external_bytes = SIZE_MAX;
    }
    if (scanner != NULL && major_pressure_bytes(heap) >= heap->next_major_gc_bytes) {
        era_gen_major_gc(heap, scanner, scanner_ctx);
    }
}

void era_gen_release_external_bytes(EraGenHeap *heap, size_t bytes) {
    if (heap == NULL) return;
    if (bytes >= heap->external_bytes) {
        heap->external_bytes = 0u;
    } else {
        heap->external_bytes -= bytes;
    }
}

static bool ptr_is_live_obj(const EraGenHeap *heap, const EraGenObj *target) {
    if (target == NULL) return false;

    if (target->gen == (uint8_t)ERA_GEN_NURSERY) {
        size_t off = 0u;
        while (off < heap->nursery_used) {
            const EraGenObj *obj = (const EraGenObj *)(const void *)(heap->nursery_from + off);
            if (obj == target) return obj->magic == ERA_GEN_HEADER_MAGIC;
            if (obj->alloc_bytes == 0u) break;
            off += obj->alloc_bytes;
        }
        return false;
    }

    if (target->gen == (uint8_t)ERA_GEN_OLD) {
        for (const EraGenOldBlock *blk = heap->old_blocks; blk != NULL; blk = blk->next) {
            size_t off = 0u;
            while (off < blk->used) {
                const EraGenObj *slot = (const EraGenObj *)(const void *)(blk->mem + off);
                if (slot == target) return slot->magic == ERA_GEN_HEADER_MAGIC;
                if (slot->alloc_bytes == 0u) break;
                off += slot->alloc_bytes;
            }
        }
        return false;
    }

    if (target->gen == (uint8_t)ERA_GEN_LARGE) {
        for (const EraGenObj *lo = heap->large_head; lo != NULL; lo = lo->next) {
            if (lo == target) return lo->magic == ERA_GEN_HEADER_MAGIC;
        }
        return false;
    }

    return false;
}

static void set_err(char *err_buf, size_t err_cap, const char *msg) {
    if (err_buf != NULL && err_cap > 0u) {
        snprintf(err_buf, err_cap, "%s", msg);
    }
}

bool era_gen_verify(const EraGenHeap *heap, char *err_buf, size_t err_cap) {
    if (heap == NULL) {
        set_err(err_buf, err_cap, "gen verify: heap is NULL");
        return false;
    }
    if (heap->nursery_from == NULL || heap->nursery_to == NULL) {
        set_err(err_buf, err_cap, "gen verify: nursery buffers are NULL");
        return false;
    }
    if (heap->nursery_used > heap->nursery_from_cap || heap->nursery_used > heap->nursery_limit) {
        set_err(err_buf, err_cap, "gen verify: nursery_used exceeds capacity or limit");
        return false;
    }

    size_t hdr_size = gen_header_size();

    /* 1. Verify nursery. */
    uint64_t n_count = 0u;
    size_t n_bytes = 0u;
    size_t noff = 0u;
    while (noff < heap->nursery_used) {
        const EraGenObj *obj = (const EraGenObj *)(const void *)(heap->nursery_from + noff);
        if (obj->magic != ERA_GEN_HEADER_MAGIC) {
            set_err(err_buf, err_cap, "gen verify: corrupted nursery object magic");
            return false;
        }
        if (obj->kind == 0u) {
            set_err(err_buf, err_cap, "gen verify: nursery object has reserved kind 0");
            return false;
        }
        if (obj->gen != (uint8_t)ERA_GEN_NURSERY) {
            set_err(err_buf, err_cap, "gen verify: invalid generation tag in nursery");
            return false;
        }
        if ((obj->flags & (uint8_t)ERA_GEN_FLAG_FORWARDED) != 0u || obj->forwarding != NULL) {
            set_err(err_buf, err_cap, "gen verify: dangling forwarding pointer in nursery");
            return false;
        }
        if ((obj->flags & (uint8_t)ERA_GEN_FLAG_MARKED) != 0u) {
            set_err(err_buf, err_cap, "gen verify: stale mark bit in nursery");
            return false;
        }
        size_t expected_sz = 0u;
        if (!compute_alloc_bytes(obj->ref_count, obj->data_bytes, &expected_sz) ||
            obj->alloc_bytes != expected_sz || obj->alloc_bytes < hdr_size ||
            obj->alloc_bytes > heap->nursery_used - noff) {
            set_err(err_buf, err_cap, "gen verify: invalid nursery object size");
            return false;
        }
        EraGenObj *const *refs = era_gen_obj_refs_const(obj);
        for (uint32_t i = 0u; i < obj->ref_count; i++) {
            if (refs[i] != NULL && !ptr_is_live_obj(heap, refs[i])) {
                set_err(err_buf, err_cap, "gen verify: dangling child pointer in nursery");
                return false;
            }
        }
        n_count++;
        n_bytes += obj->alloc_bytes;
        noff += obj->alloc_bytes;
    }
    if (n_count != heap->nursery_objects || n_bytes != heap->nursery_used) {
        set_err(err_buf, err_cap, "gen verify: nursery accounting mismatch");
        return false;
    }

    /* 2. Verify old generation blocks and card tables. */
    uint64_t o_count = 0u;
    size_t o_bytes = 0u;
    for (const EraGenOldBlock *blk = heap->old_blocks; blk != NULL; blk = blk->next) {
        if (blk->used > blk->capacity) {
            set_err(err_buf, err_cap, "gen verify: old block used exceeds capacity");
            return false;
        }
        for (size_t c = 0u; c < blk->card_count; c++) {
            size_t first = blk->card_first[c];
            if (first != ERA_GEN_NO_SLOT) {
                size_t card_start = c * ERA_GEN_CARD_BYTES;
                size_t card_end = card_start + ERA_GEN_CARD_BYTES;
                if (first >= blk->used || first < card_start || first >= card_end) {
                    set_err(err_buf, err_cap, "gen verify: invalid card_first offset");
                    return false;
                }
            }
        }

        size_t boff = 0u;
        while (boff < blk->used) {
            const EraGenObj *slot = (const EraGenObj *)(const void *)(blk->mem + boff);
            if (slot->magic == ERA_GEN_FREE_MAGIC) {
                if (slot->kind != 0u || slot->alloc_bytes < hdr_size ||
                    (slot->alloc_bytes % ERA_GEN_ALIGN) != 0u ||
                    slot->alloc_bytes > blk->used - boff) {
                    set_err(err_buf, err_cap, "gen verify: corrupted old-gen free slot");
                    return false;
                }
            } else if (slot->magic == ERA_GEN_HEADER_MAGIC) {
                if (slot->kind == 0u || slot->gen != (uint8_t)ERA_GEN_OLD || slot->old_block != blk) {
                    set_err(err_buf, err_cap, "gen verify: invalid old-gen object header");
                    return false;
                }
                if ((slot->flags & (uint8_t)ERA_GEN_FLAG_FORWARDED) != 0u || slot->forwarding != NULL) {
                    set_err(err_buf, err_cap, "gen verify: dangling forwarding pointer in old-gen");
                    return false;
                }
                if ((slot->flags & (uint8_t)ERA_GEN_FLAG_MARKED) != 0u) {
                    set_err(err_buf, err_cap, "gen verify: stale mark bit in old-gen");
                    return false;
                }
                size_t expected_sz = 0u;
                if (!compute_alloc_bytes(slot->ref_count, slot->data_bytes, &expected_sz) ||
                    slot->alloc_bytes != expected_sz || slot->alloc_bytes > blk->used - boff) {
                    set_err(err_buf, err_cap, "gen verify: invalid old-gen object size");
                    return false;
                }
                EraGenObj *const *refs = era_gen_obj_refs_const(slot);
                for (uint32_t i = 0u; i < slot->ref_count; i++) {
                    if (refs[i] == NULL) continue;
                    if (!ptr_is_live_obj(heap, refs[i])) {
                        set_err(err_buf, err_cap, "gen verify: dangling child pointer in old-gen");
                        return false;
                    }
                    if (refs[i]->gen == (uint8_t)ERA_GEN_NURSERY) {
                        size_t card = boff >> ERA_GEN_CARD_SHIFT;
                        if (!blk->any_dirty || card >= blk->card_count || blk->cards[card] == 0u) {
                            set_err(err_buf, err_cap, "gen verify: missing dirty card for old->nursery edge");
                            return false;
                        }
                    }
                }
                o_count++;
                o_bytes += slot->alloc_bytes;
            } else {
                set_err(err_buf, err_cap, "gen verify: corrupted old-gen slot magic");
                return false;
            }
            boff += slot->alloc_bytes;
        }
    }
    if (o_count != heap->old_objects || o_bytes != heap->old_bytes) {
        set_err(err_buf, err_cap, "gen verify: old-gen accounting mismatch");
        return false;
    }

    /* 3. Verify large-object space. */
    uint64_t l_count = 0u;
    size_t l_bytes = 0u;
    for (const EraGenObj *lo = heap->large_head; lo != NULL; lo = lo->next) {
        if (lo->magic != ERA_GEN_HEADER_MAGIC) {
            set_err(err_buf, err_cap, "gen verify: corrupted large-object magic");
            return false;
        }
        if (lo->kind == 0u || lo->gen != (uint8_t)ERA_GEN_LARGE) {
            set_err(err_buf, err_cap, "gen verify: invalid large-object header");
            return false;
        }
        if ((lo->flags & (uint8_t)ERA_GEN_FLAG_FORWARDED) != 0u || lo->forwarding != NULL) {
            set_err(err_buf, err_cap, "gen verify: dangling forwarding pointer in large-object space");
            return false;
        }
        if ((lo->flags & (uint8_t)ERA_GEN_FLAG_MARKED) != 0u) {
            set_err(err_buf, err_cap, "gen verify: stale mark bit in large-object space");
            return false;
        }
        size_t expected_sz = 0u;
        if (!compute_alloc_bytes(lo->ref_count, lo->data_bytes, &expected_sz) || lo->alloc_bytes != expected_sz) {
            set_err(err_buf, err_cap, "gen verify: invalid large-object size");
            return false;
        }
        EraGenObj *const *refs = era_gen_obj_refs_const(lo);
        for (uint32_t i = 0u; i < lo->ref_count; i++) {
            if (refs[i] == NULL) continue;
            if (!ptr_is_live_obj(heap, refs[i])) {
                set_err(err_buf, err_cap, "gen verify: dangling child pointer in large object");
                return false;
            }
            if (refs[i]->gen == (uint8_t)ERA_GEN_NURSERY) {
                if (!heap->any_large_dirty || (lo->flags & (uint8_t)ERA_GEN_FLAG_DIRTY) == 0u) {
                    set_err(err_buf, err_cap, "gen verify: missing dirty flag for large->nursery edge");
                    return false;
                }
            }
        }
        l_count++;
        l_bytes += lo->alloc_bytes;
    }
    if (l_count != heap->large_objects || l_bytes != heap->large_bytes) {
        set_err(err_buf, err_cap, "gen verify: large-object accounting mismatch");
        return false;
    }

    return true;
}

EraGenStats era_gen_get_stats(const EraGenHeap *heap) {
    EraGenStats st;
    memset(&st, 0, sizeof(st));
    if (heap == NULL) return st;

    st.nursery_bytes = heap->nursery_from_cap;
    st.target_nursery_bytes = heap->target_nursery_bytes;
    st.nursery_used = heap->nursery_used;
    st.nursery_objects = heap->nursery_objects;
    st.old_bytes = heap->old_bytes;
    st.old_objects = heap->old_objects;
    st.old_blocks = heap->old_block_count;
    st.large_bytes = heap->large_bytes;
    st.large_objects = heap->large_objects;
    st.external_bytes = heap->external_bytes;
    st.next_major_gc_bytes = heap->next_major_gc_bytes;
    st.total_allocated = heap->total_allocated;
    st.total_freed = heap->total_freed;
    st.total_allocated_bytes = heap->total_allocated_bytes;
    st.total_freed_bytes = heap->total_freed_bytes;
    st.minor_collections = heap->minor_collections;
    st.major_collections = heap->major_collections;
    st.promotions = heap->promotions;
    st.nursery_resizes = heap->nursery_resizes;
    st.cards_marked = heap->cards_marked;
    st.cards_scanned = heap->cards_scanned;
    st.dirty_old_scanned = heap->dirty_old_scanned;
    st.last_survival_rate = heap->last_survival_rate;
    st.adaptive_enabled = heap->config.adaptive_enabled;
    st.stress_mode = heap->config.stress_mode;
    st.oom_triggered = heap->oom_triggered;
    return st;
}

void era_gen_print_stats(const EraGenHeap *heap, FILE *out) {
    if (heap == NULL || out == NULL) return;
    EraGenStats st = era_gen_get_stats(heap);

    fprintf(out, "ERA Generational GC Stats\n");
    fprintf(out, "  mode:               adaptive=%s stress=%s\n",
            st.adaptive_enabled ? "on" : "off",
            st.stress_mode ? "on" : "off");
    fprintf(out, "  nursery:            %zu / %zu bytes (target %zu bytes, %" PRIu64 " live objects)\n",
            st.nursery_used, st.nursery_bytes, st.target_nursery_bytes, st.nursery_objects);
    fprintf(out, "  old generation:     %zu bytes (%" PRIu64 " live objects, %zu blocks)\n",
            st.old_bytes, st.old_objects, st.old_blocks);
    fprintf(out, "  large-object space: %zu bytes (%" PRIu64 " live objects)\n",
            st.large_bytes, st.large_objects);
    fprintf(out, "  external memory:    %zu bytes (next major trigger: %zu bytes)\n",
            st.external_bytes, st.next_major_gc_bytes);
    fprintf(out, "  collections:        minor=%" PRIu64 " major=%" PRIu64 " promotions=%" PRIu64 " resizes=%" PRIu64 "\n",
            st.minor_collections, st.major_collections, st.promotions, st.nursery_resizes);
    fprintf(out, "  allocated/freed:    alloc=%" PRIu64 " (%" PRIu64 " B) freed=%" PRIu64 " (%" PRIu64 " B)\n",
            st.total_allocated, st.total_allocated_bytes, st.total_freed, st.total_freed_bytes);
    fprintf(out, "  card table:         marked=%" PRIu64 " scanned=%" PRIu64 " dirty_old_scanned=%" PRIu64 "\n",
            st.cards_marked, st.cards_scanned, st.dirty_old_scanned);
    fprintf(out, "  last survival rate: %.1f%%\n", st.last_survival_rate * 100.0);
}
