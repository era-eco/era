#include "era/gc_gen.h"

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

static void check_verify(const EraGenHeap *heap, const char *label) {
    char err[160];
    err[0] = '\0';
    bool ok = era_gen_verify(heap, err, sizeof(err));
    if (!ok) {
        fprintf(stderr, "FAIL: %s (%s)\n", label, err);
        g_failures++;
    }
}

static void noop_scanner(EraGenVisitSlotFn visit, void *visit_ctx, void *scanner_ctx) {
    (void)visit;
    (void)visit_ctx;
    (void)scanner_ctx;
}

typedef struct RootArray {
    EraGenObj **slots;
    size_t      count;
} RootArray;

static void array_scanner(EraGenVisitSlotFn visit, void *visit_ctx, void *scanner_ctx) {
    RootArray *ra = (RootArray *)scanner_ctx;
    for (size_t i = 0u; i < ra->count; i++) {
        if (ra->slots[i] != NULL) {
            visit(&ra->slots[i], visit_ctx);
        }
    }
}

static void write_u64(EraGenObj *obj, uint64_t value) {
    uint64_t *p = (uint64_t *)era_gen_obj_data(obj);
    *p = value;
}

static uint64_t read_u64(const EraGenObj *obj) {
    const uint64_t *p = (const uint64_t *)era_gen_obj_data_const(obj);
    return *p;
}

/* 1. Nursery bump allocation and minor GC preserving rooted objects. */
static void test_nursery_and_minor_gc(void) {
    EraGenConfig cfg = era_gen_config_default();
    cfg.nursery_bytes = 64u * 1024u;
    cfg.min_nursery_bytes = 16u * 1024u;
    cfg.max_nursery_bytes = 256u * 1024u;
    cfg.adaptive_enabled = false;

    EraGenHeap heap;
    check(era_gen_init(&heap, &cfg), "init heap for minor GC test");

    EraGenObj *kept = era_gen_alloc(&heap, 1u, 1u, sizeof(uint64_t), noop_scanner, NULL);
    EraGenObj *child = era_gen_alloc(&heap, 1u, 0u, sizeof(uint64_t), noop_scanner, NULL);
    check(kept != NULL && child != NULL, "alloc kept and child in nursery");
    check(kept->gen == ERA_GEN_NURSERY && child->gen == ERA_GEN_NURSERY, "new objects start in nursery");
    write_u64(kept, 0x1122334455667788ull);
    write_u64(child, 999ull);
    check(era_gen_set_ref(&heap, kept, 0u, child), "link kept->child");

    EraGenObj *roots[1] = { kept };
    RootArray ra = { roots, 1u };

    for (int i = 0; i < 32; i++) {
        EraGenObj *trash = era_gen_alloc(&heap, 1u, 0u, 64u, array_scanner, &ra);
        check(trash != NULL, "alloc nursery garbage");
        (void)trash;
    }

    era_gen_minor_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after minor GC");

    kept = roots[0];
    check(kept != NULL && kept->gen == ERA_GEN_NURSERY, "kept still in nursery after 1 minor GC");
    check(kept->age == 1u, "kept age incremented to 1");
    check(read_u64(kept) == 0x1122334455667788ull, "kept payload preserved");

    EraGenObj *kept_child = era_gen_get_ref(kept, 0u);
    check(kept_child != NULL && kept_child->age == 1u, "child survived with age 1");
    check(read_u64(kept_child) == 999ull, "child payload preserved");

    EraGenStats st = era_gen_get_stats(&heap);
    check(st.nursery_objects == 2u, "only kept and child remain in nursery");
    check(st.total_freed == 32u, "all 32 garbage objects freed");
    check(st.minor_collections == 1u, "one minor collection recorded");

    era_gen_free(&heap);
}

/* 2. Promotion to old generation after promote_age minor GCs. */
static void test_promotion_to_old_gen(void) {
    EraGenConfig cfg = era_gen_config_default();
    cfg.nursery_bytes = 64u * 1024u;
    cfg.min_nursery_bytes = 16u * 1024u;
    cfg.max_nursery_bytes = 256u * 1024u;
    cfg.promote_age = 2u;
    cfg.adaptive_enabled = false;

    EraGenHeap heap;
    check(era_gen_init(&heap, &cfg), "init heap for promotion test");

    EraGenObj *obj = era_gen_alloc(&heap, 2u, 0u, sizeof(uint64_t), noop_scanner, NULL);
    check(obj != NULL, "alloc object to promote");
    write_u64(obj, 424242ull);

    EraGenObj *roots[1] = { obj };
    RootArray ra = { roots, 1u };

    era_gen_minor_gc(&heap, array_scanner, &ra);
    check(roots[0]->gen == ERA_GEN_NURSERY && roots[0]->age == 1u, "stays in nursery at age 1");
    check_verify(&heap, "verify after minor GC 1");

    era_gen_minor_gc(&heap, array_scanner, &ra);
    check(roots[0]->gen == ERA_GEN_OLD && roots[0]->age == 2u, "promoted to old-gen at age 2");
    check(read_u64(roots[0]) == 424242ull, "promoted payload intact");
    check_verify(&heap, "verify after promotion");

    EraGenStats st = era_gen_get_stats(&heap);
    check(st.nursery_objects == 0u, "nursery empty after promotion");
    check(st.old_objects == 1u, "one object in old-gen");
    check(st.promotions == 1u, "one promotion recorded");

    era_gen_free(&heap);
}

/* 3. Card-table write barrier keeps a young object alive via old->young edge
      and scans only dirty card(s), not the entire old generation. */
static void test_card_table_write_barrier(void) {
    EraGenConfig cfg = era_gen_config_default();
    cfg.nursery_bytes = 64u * 1024u;
    cfg.min_nursery_bytes = 16u * 1024u;
    cfg.max_nursery_bytes = 256u * 1024u;
    cfg.promote_age = 2u;
    cfg.adaptive_enabled = false;

    EraGenHeap heap;
    check(era_gen_init(&heap, &cfg), "init heap for card-table test");

    /* Allocate 8 objects spaced across multiple 512-byte cards and promote them. */
    EraGenObj *roots[8];
    for (size_t i = 0u; i < 8u; i++) {
        roots[i] = era_gen_alloc(&heap, 3u, 1u, 512u, noop_scanner, NULL);
        check(roots[i] != NULL, "alloc old container candidate");
        write_u64(roots[i], (uint64_t)(100u + i));
    }
    RootArray ra = { roots, 8u };

    era_gen_minor_gc(&heap, array_scanner, &ra);
    era_gen_minor_gc(&heap, array_scanner, &ra);
    for (size_t i = 0u; i < 8u; i++) {
        check(roots[i]->gen == ERA_GEN_OLD, "container promoted to old-gen");
    }

    /* Create a brand-new nursery object referenced ONLY by roots[0] (in old-gen). */
    EraGenObj *young = era_gen_alloc(&heap, 4u, 0u, sizeof(uint64_t), array_scanner, &ra);
    check(young != NULL && young->gen == ERA_GEN_NURSERY, "alloc young child");
    write_u64(young, 0xCAFEBABEull);
    check(era_gen_set_ref(&heap, roots[0], 0u, young), "old->young write with barrier");

    /* Also allocate unreachable nursery garbage. */
    for (int i = 0; i < 10; i++) {
        (void)era_gen_alloc(&heap, 4u, 0u, 32u, array_scanner, &ra);
    }

    EraGenStats before = era_gen_get_stats(&heap);
    era_gen_minor_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after minor GC with old->young edge");
    EraGenStats after = era_gen_get_stats(&heap);

    EraGenObj *survived_young = era_gen_get_ref(roots[0], 0u);
    check(survived_young != NULL, "young object kept alive by old->young card");
    check(survived_young->gen == ERA_GEN_NURSERY && survived_young->age == 1u, "young object aged in nursery");
    check(read_u64(survived_young) == 0xCAFEBABEull, "young payload intact after relocation");
    check(after.cards_scanned - before.cards_scanned == 1u, "only 1 dirty card scanned");
    check(after.dirty_old_scanned - before.dirty_old_scanned < 8u, "did not scan all 8 old objects");

    /* Second minor GC must still find it because the card was re-dirtied! */
    era_gen_minor_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after young object promoted via re-dirtied card");
    EraGenObj *promoted_young = era_gen_get_ref(roots[0], 0u);
    check(promoted_young != NULL && promoted_young->gen == ERA_GEN_OLD, "young promoted to old on 2nd GC");
    check(read_u64(promoted_young) == 0xCAFEBABEull, "promoted young payload intact");

    era_gen_free(&heap);
}

/* 4. Large-object space allocation, direct old->large / large->young refs, and sweep. */
static void test_large_object_space(void) {
    EraGenConfig cfg = era_gen_config_default();
    cfg.large_obj_threshold = 4u * 1024u;
    cfg.nursery_bytes = 64u * 1024u;
    cfg.min_nursery_bytes = 16u * 1024u;
    cfg.max_nursery_bytes = 256u * 1024u;
    cfg.adaptive_enabled = false;

    EraGenHeap heap;
    check(era_gen_init(&heap, &cfg), "init heap for large-object test");

    EraGenObj *kept_lo = era_gen_alloc(&heap, 5u, 1u, 8u * 1024u, noop_scanner, NULL);
    EraGenObj *dead_lo = era_gen_alloc(&heap, 5u, 0u, 8u * 1024u, noop_scanner, NULL);
    check(kept_lo != NULL && dead_lo != NULL, "alloc large objects");
    check(kept_lo->gen == ERA_GEN_LARGE && dead_lo->gen == ERA_GEN_LARGE, "large objects placed in large space");
    write_u64(kept_lo, 777777ull);

    /* Large -> nursery edge must keep the young object alive across minor GC. */
    EraGenObj *young = era_gen_alloc(&heap, 1u, 0u, sizeof(uint64_t), noop_scanner, NULL);
    check(young != NULL && young->gen == ERA_GEN_NURSERY, "alloc young object referenced by large");
    write_u64(young, 555555ull);
    check(era_gen_set_ref(&heap, kept_lo, 0u, young), "large->young write with barrier");

    EraGenObj *roots[1] = { kept_lo };
    RootArray ra = { roots, 1u };

    era_gen_minor_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after minor GC with large->young edge");
    check(roots[0] == kept_lo, "large object was never moved");
    EraGenObj *child = era_gen_get_ref(kept_lo, 0u);
    check(child != NULL && read_u64(child) == 555555ull, "young child kept alive by large object");

    era_gen_major_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after major GC sweeps dead large object");
    EraGenStats st = era_gen_get_stats(&heap);
    check(st.large_objects == 1u, "only rooted large object remains");
    check(read_u64(kept_lo) == 777777ull, "kept large object payload intact");

    era_gen_free(&heap);
}

/* 5. Adaptive nursery growth/shrink and reproducible fixed mode. */
static void test_adaptive_and_fixed_mode(void) {
    /* Adaptive grow: > 40% survival rate. */
    EraGenConfig grow_cfg = era_gen_config_default();
    grow_cfg.nursery_bytes = 32u * 1024u;
    grow_cfg.min_nursery_bytes = 16u * 1024u;
    grow_cfg.max_nursery_bytes = 128u * 1024u;
    grow_cfg.promote_age = 10u; /* keep survivors in nursery */
    grow_cfg.adaptive_enabled = true;

    EraGenHeap grow_heap;
    check(era_gen_init(&grow_heap, &grow_cfg), "init adaptive grow heap");

    EraGenObj *survivors[8];
    for (size_t i = 0u; i < 8u; i++) {
        survivors[i] = era_gen_alloc(&grow_heap, 1u, 0u, 1024u, noop_scanner, NULL);
        check(survivors[i] != NULL, "alloc survivor for growth test");
    }
    RootArray grow_ra = { survivors, 8u };
    /* 100% survival rate (> 40%) -> target doubles from 32 KB to 64 KB. */
    era_gen_minor_gc(&grow_heap, array_scanner, &grow_ra);
    EraGenStats gst = era_gen_get_stats(&grow_heap);
    check(gst.last_survival_rate > 0.40, "high survival rate observed");
    check(gst.target_nursery_bytes == 64u * 1024u, "nursery target grew from 32 KB to 64 KB");
    check(gst.nursery_resizes == 1u, "nursery resize count incremented");

    /* Next minor GC swaps into the 64 KB semi-space. */
    era_gen_minor_gc(&grow_heap, array_scanner, &grow_ra);
    gst = era_gen_get_stats(&grow_heap);
    check(gst.nursery_bytes >= 64u * 1024u, "active nursery grew to at least 64 KB");
    check_verify(&grow_heap, "verify after adaptive grow");

    /* Now drop all roots -> 0% survival rate (< 10%) -> shrink! */
    size_t size_before_shrink = gst.target_nursery_bytes;
    era_gen_minor_gc(&grow_heap, noop_scanner, NULL);
    gst = era_gen_get_stats(&grow_heap);
    check(gst.last_survival_rate < 0.10, "low survival rate observed");
    check(gst.target_nursery_bytes < size_before_shrink, "nursery shrank after low survival");
    check(gst.nursery_bytes == gst.target_nursery_bytes, "empty nursery resized immediately");
    check_verify(&grow_heap, "verify after adaptive shrink");
    era_gen_free(&grow_heap);

    /* Fixed mode: nursery never changes size. */
    EraGenConfig fixed_cfg = grow_cfg;
    fixed_cfg.adaptive_enabled = false;
    EraGenHeap fixed_heap;
    check(era_gen_init(&fixed_heap, &fixed_cfg), "init fixed-mode heap");

    EraGenObj *fixed_roots[4];
    for (size_t i = 0u; i < 4u; i++) {
        fixed_roots[i] = era_gen_alloc(&fixed_heap, 1u, 0u, 1024u, noop_scanner, NULL);
    }
    RootArray fixed_ra = { fixed_roots, 4u };
    era_gen_minor_gc(&fixed_heap, array_scanner, &fixed_ra);
    era_gen_minor_gc(&fixed_heap, noop_scanner, NULL);
    EraGenStats fst = era_gen_get_stats(&fixed_heap);
    check(fst.nursery_bytes == 32u * 1024u, "fixed nursery unchanged");
    check(fst.target_nursery_bytes == 32u * 1024u, "fixed target unchanged");
    check(fst.nursery_resizes == 0u, "zero resizes in fixed mode");
    era_gen_free(&fixed_heap);
}

/* 6. GC stress mode (minor GC every alloc, major GC every 4th alloc) + verifier. */
static void test_stress_mode(void) {
    EraGenConfig cfg = era_gen_config_default();
    cfg.nursery_bytes = 64u * 1024u;
    cfg.min_nursery_bytes = 16u * 1024u;
    cfg.max_nursery_bytes = 256u * 1024u;
    cfg.promote_age = 2u;
    cfg.stress_mode = true;

    EraGenHeap heap;
    check(era_gen_init(&heap, &cfg), "init stress-mode heap");

    EraGenObj *roots[4] = { NULL, NULL, NULL, NULL };
    RootArray ra = { roots, 4u };

    for (uint64_t i = 0u; i < 20u; i++) {
        EraGenObj *prev = roots[i % 4u];
        EraGenObj *n = era_gen_alloc(&heap, 1u, 1u, sizeof(uint64_t), array_scanner, &ra);
        check(n != NULL, "alloc under stress mode");
        write_u64(n, i + 1u);
        if (prev != NULL) {
            check(era_gen_set_ref(&heap, n, 0u, prev), "link stress chain");
        }
        roots[i % 4u] = n;
        check_verify(&heap, "verify after stress alloc");
    }

    EraGenStats st = era_gen_get_stats(&heap);
    check(st.minor_collections >= 15u, "stress mode ran minor GC on most allocs");
    check(st.major_collections >= 5u, "stress mode ran major GC on every 4th alloc");

    /* Drop all roots and run a major GC; confirm everything is collected. */
    for (size_t i = 0u; i < 4u; i++) roots[i] = NULL;
    era_gen_minor_gc(&heap, array_scanner, &ra);
    era_gen_major_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after full cleanup in stress mode");
    st = era_gen_get_stats(&heap);
    check(st.nursery_objects == 0u && st.old_objects == 0u && st.large_objects == 0u, "all objects reclaimed");

    era_gen_free(&heap);
}

/* 7. External memory accounting triggers major GC. */
static void test_external_memory_accounting(void) {
    EraGenConfig cfg = era_gen_config_default();
    cfg.nursery_bytes = 64u * 1024u;
    cfg.major_gc_threshold = 64u * 1024u;
    cfg.adaptive_enabled = false;

    EraGenHeap heap;
    check(era_gen_init(&heap, &cfg), "init heap for external memory test");

    EraGenObj *kept = era_gen_alloc(&heap, 1u, 0u, sizeof(uint64_t), noop_scanner, NULL);
    check(kept != NULL, "alloc kept object");
    write_u64(kept, 12345ull);
    EraGenObj *roots[1] = { kept };
    RootArray ra = { roots, 1u };

    /* Register external tensor bytes exceeding major_gc_threshold. */
    era_gen_add_external_bytes(&heap, 128u * 1024u, array_scanner, &ra);
    EraGenStats st = era_gen_get_stats(&heap);
    check(st.external_bytes == 128u * 1024u, "external bytes tracked");
    check(st.major_collections == 1u, "external memory pressure triggered major GC");
    check_verify(&heap, "verify after external-pressure major GC");

    era_gen_release_external_bytes(&heap, 100u * 1024u);
    st = era_gen_get_stats(&heap);
    check(st.external_bytes == 28u * 1024u, "partial external byte release tracked");

    era_gen_release_external_bytes(&heap, 1000u * 1024u);
    st = era_gen_get_stats(&heap);
    check(st.external_bytes == 0u, "external byte release clamps to 0");

    /* Verify stats printing executes cleanly without errors. */
    FILE *sink = tmpfile();
    if (sink != NULL) {
        era_gen_print_stats(&heap, sink);
        fclose(sink);
    }

    era_gen_free(&heap);
}

/* 8. Promotion into a freed old-gen slot inside a dirty card must never double-evacuate. */
static void test_promotion_into_dirty_card_free_slot(void) {
    EraGenConfig cfg = era_gen_config_default();
    cfg.nursery_bytes = 64u * 1024u;
    cfg.min_nursery_bytes = 16u * 1024u;
    cfg.max_nursery_bytes = 256u * 1024u;
    cfg.promote_age = 2u;
    cfg.adaptive_enabled = false;

    EraGenHeap heap;
    check(era_gen_init(&heap, &cfg), "init heap for dirty-card free-slot promotion test");

    /* Allocate two small containers that will share card 0 once promoted to old-gen. */
    EraGenObj *o0 = era_gen_alloc(&heap, 1u, 1u, sizeof(uint64_t), noop_scanner, NULL);
    EraGenObj *o_dead = era_gen_alloc(&heap, 1u, 1u, sizeof(uint64_t), noop_scanner, NULL);
    check(o0 != NULL && o_dead != NULL, "alloc o0 and o_dead");
    write_u64(o0, 111ull);
    write_u64(o_dead, 222ull);

    EraGenObj *roots[2] = { o0, o_dead };
    RootArray ra = { roots, 2u };
    era_gen_minor_gc(&heap, array_scanner, &ra);
    era_gen_minor_gc(&heap, array_scanner, &ra);
    check(roots[0]->gen == ERA_GEN_OLD && roots[1]->gen == ERA_GEN_OLD, "o0 and o_dead promoted to old-gen");

    /* Drop o_dead and run major GC to leave a free slot inside card 0 right after o0. */
    roots[1] = NULL;
    era_gen_major_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after major GC creates free slot in card 0");

    /* Allocate nursery parent P (same size as o_dead) and age it to 1 via minor GC. */
    EraGenObj *parent = era_gen_alloc(&heap, 1u, 1u, sizeof(uint64_t), array_scanner, &ra);
    check(parent != NULL && parent->gen == ERA_GEN_NURSERY, "alloc nursery parent P");
    write_u64(parent, 333ull);
    check(era_gen_set_ref(&heap, roots[0], 0u, parent), "link o0->P (dirty card 0)");

    era_gen_minor_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after aging P to 1");
    parent = era_gen_get_ref(roots[0], 0u);
    check(parent != NULL && parent->gen == ERA_GEN_NURSERY && parent->age == 1u, "P aged to 1 in nursery");

    /* Attach a brand-new age-0 nursery child C to P. */
    EraGenObj *child = era_gen_alloc(&heap, 2u, 0u, sizeof(uint64_t), array_scanner, &ra);
    check(child != NULL && child->gen == ERA_GEN_NURSERY, "alloc nursery child C");
    write_u64(child, 0xDEADBEEFull);
    parent = era_gen_get_ref(roots[0], 0u);
    check(era_gen_set_ref(&heap, parent, 0u, child), "link P->C");

    /* Next minor GC scans o0 in card 0, promotes P into the free slot in card 0 right
       after o0, and must NOT double-evacuate C when scanning both card 0 and promoted_stack. */
    era_gen_minor_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after promoting P into dirty card 0 free slot");

    EraGenObj *promoted_p = era_gen_get_ref(roots[0], 0u);
    check(promoted_p != NULL && promoted_p->gen == ERA_GEN_OLD && read_u64(promoted_p) == 333ull,
          "P promoted to old-gen with payload intact");
    EraGenObj *survived_c = era_gen_get_ref(promoted_p, 0u);
    check(survived_c != NULL && survived_c->gen == ERA_GEN_NURSERY && survived_c->age == 1u,
          "C survived in nursery with age 1 (not double-evacuated)");
    check(read_u64(survived_c) == 0xDEADBEEFull, "C payload intact");

    /* One more minor GC promotes C cleanly as well. */
    era_gen_minor_gc(&heap, array_scanner, &ra);
    check_verify(&heap, "verify after promoting C");
    EraGenObj *promoted_c = era_gen_get_ref(promoted_p, 0u);
    check(promoted_c != NULL && promoted_c->gen == ERA_GEN_OLD && read_u64(promoted_c) == 0xDEADBEEFull,
          "C promoted to old-gen cleanly");

    era_gen_free(&heap);
}

int main(void) {
    test_nursery_and_minor_gc();
    test_promotion_to_old_gen();
    test_card_table_write_barrier();
    test_large_object_space();
    test_adaptive_and_fixed_mode();
    test_stress_mode();
    test_external_memory_accounting();
    test_promotion_into_dirty_card_free_slot();

    if (g_failures > 0) {
        fprintf(stderr, "test_gc_gen: %d failure(s)\n", g_failures);
        return 1;
    }
    printf("test_gc_gen: all tests passed\n");
    return 0;
}
