#if !defined(_POSIX_C_SOURCE) && (defined(__unix__) || defined(__APPLE__))
#define _POSIX_C_SOURCE 200809L
#endif

#include "era/isolate.h"

#include <inttypes.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#if ERA_ISOLATE_POSIX

static _Atomic int g_failures = 0;

static void check(bool cond, const char *label) {
    if (!cond) {
        fprintf(stderr, "FAIL: %s\n", label);
        atomic_fetch_add_explicit(&g_failures, 1, memory_order_relaxed);
    }
}

static void check_verify(const EraGenHeap *heap, const char *label) {
    char err[160];
    err[0] = '\0';
    if (!era_gen_verify(heap, err, sizeof(err))) {
        fprintf(stderr, "FAIL: %s (%s)\n", label, err);
        atomic_fetch_add_explicit(&g_failures, 1, memory_order_relaxed);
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

static EraGenConfig small_heap_config(void) {
    EraGenConfig cfg = era_gen_config_default();
    cfg.nursery_bytes = 64u * 1024u;
    cfg.min_nursery_bytes = 16u * 1024u;
    cfg.max_nursery_bytes = 256u * 1024u;
    cfg.adaptive_enabled = false;
    return cfg;
}

static void sleep_ms(uint32_t ms) {
    struct timespec req;
    req.tv_sec = (time_t)(ms / 1000u);
    req.tv_nsec = (long)((ms % 1000u) * 1000000u);
    (void)nanosleep(&req, NULL);
}

/* 1. Single-isolate init, private EraGenHeap alloc/GC/verify, msg helpers, destroy. */
static void test_single_isolate_heap_and_msgs(void) {
    EraIsolateConfig cfg = era_isolate_config_default();
    cfg.heap_config = small_heap_config();
    cfg.use_heap_config = true;

    EraIsolate iso;
    check(era_isolate_init(&iso, &cfg), "single isolate init");
    check(iso.id > 0u, "auto-assigned isolate id > 0");
    check(era_isolate_state(&iso) == ERA_ISOLATE_CREATED, "initial state is CREATED");
    check(era_mailbox_pending(&iso.inbox) == 0u, "initial inbox empty");

    EraGenObj *parent = era_gen_alloc(&iso.heap, 1u, 1u, sizeof(uint64_t), noop_scanner, NULL);
    EraGenObj *child = era_gen_alloc(&iso.heap, 1u, 0u, sizeof(uint64_t), noop_scanner, NULL);
    check(parent != NULL && child != NULL, "alloc objects in private EraGenHeap");
    *(uint64_t *)era_gen_obj_data(parent) = 0xAABBCCDDull;
    *(uint64_t *)era_gen_obj_data(child) = 123456789ull;
    check(era_gen_set_ref(&iso.heap, parent, 0u, child), "link parent->child");

    EraGenObj *roots[1] = { parent };
    RootArray ra = { roots, 1u };

    for (uint32_t i = 0u; i < 16u; i++) {
        EraGenObj *garbage = era_gen_alloc(&iso.heap, 1u, 0u, 32u, array_scanner, &ra);
        check(garbage != NULL, "alloc nursery garbage in isolate");
    }

    era_gen_minor_gc(&iso.heap, array_scanner, &ra);
    check_verify(&iso.heap, "verify isolate heap after minor GC");
    era_gen_major_gc(&iso.heap, array_scanner, &ra);
    check_verify(&iso.heap, "verify isolate heap after major GC");

    parent = roots[0];
    EraGenObj *kept_child = era_gen_get_ref(parent, 0u);
    check(*(const uint64_t *)era_gen_obj_data_const(parent) == 0xAABBCCDDull, "parent payload intact");
    check(kept_child != NULL && *(const uint64_t *)era_gen_obj_data_const(kept_child) == 123456789ull,
          "child payload intact");

    /* Queue an owned BYTES message and leave it queued so destroy frees it cleanly. */
    const char *text = "queued-until-destroy";
    EraMsg bmsg;
    check(era_msg_bytes_copy(&bmsg, text, strlen(text) + 1u), "copy bytes msg");
    check(era_isolate_send(&iso, &bmsg) == ERA_MB_OK, "enqueue bytes msg");
    check(era_mailbox_pending(&iso.inbox) == 1u, "inbox has 1 pending msg");
    /* Double-free after move must be a safe no-op. */
    era_msg_free(&bmsg);

    /* Quick checks on scalar msg constructors. */
    EraMsg m_i = era_msg_i64(-42);
    EraMsg m_f = era_msg_f64(3.5);
    EraMsg m_b = era_msg_bool(true);
    EraMsg m_c = era_msg_close();
    check(m_i.kind == ERA_MSG_I64 && m_i.as.i64 == -42, "i64 msg value");
    check(m_f.kind == ERA_MSG_F64 && m_f.as.f64 == 3.5, "f64 msg value");
    check(m_b.kind == ERA_MSG_BOOL && m_b.as.b, "bool msg value");
    check(m_c.kind == ERA_MSG_CLOSE, "close msg kind");
    era_msg_free(&m_i);
    era_msg_free(&m_f);
    era_msg_free(&m_b);
    era_msg_free(&m_c);

    /* Owned EraSharedBuffer create/release path. */
    const uint8_t sample[8] = { 1u, 2u, 3u, 4u, 5u, 6u, 7u, 8u };
    EraSharedBuffer *owned = era_shared_buf_create(sample, sizeof(sample));
    check(owned != NULL && era_shared_buf_refcount(owned) == 1u, "shared buf create refcount 1");
    check(memcmp(era_shared_buf_data(owned), sample, sizeof(sample)) == 0, "shared buf copied data");
    era_shared_buf_release(owned);

    era_isolate_destroy(&iso);
    check(era_isolate_state(&iso) == ERA_ISOLATE_STOPPED, "destroyed isolate reports STOPPED");
}

/* 2. Multi-thread ping-pong between 2 isolates (1200 round trips). */
#define PING_PONG_ROUNDS 1200

typedef struct PingPongCtx {
    EraIsolate *peer;
    int         rounds;
    bool        ok;
    bool        verify_ok;
} PingPongCtx;

static void ping_pong_a_entry(EraIsolate *self, void *arg) {
    PingPongCtx *ctx = (PingPongCtx *)arg;
    bool ok = true;
    EraGenObj *root = era_gen_alloc(&self->heap, 1u, 0u, sizeof(uint64_t), noop_scanner, NULL);
    if (root == NULL) {
        ctx->ok = false;
        return;
    }
    *(uint64_t *)era_gen_obj_data(root) = 0u;
    EraGenObj *roots[1] = { root };
    RootArray ra = { roots, 1u };

    for (int i = 0; i < ctx->rounds; i++) {
        EraMsg out = era_msg_i64((int64_t)i);
        if (era_isolate_send(ctx->peer, &out) != ERA_MB_OK) {
            era_msg_free(&out);
            ok = false;
            break;
        }
        EraMsg in;
        if (era_isolate_recv(self, &in, 5000) != ERA_MB_OK) {
            ok = false;
            break;
        }
        int64_t expected = (int64_t)i * 2 + 1;
        if (in.kind != ERA_MSG_I64 || in.as.i64 != expected) {
            ok = false;
            era_msg_free(&in);
            break;
        }
        era_msg_free(&in);

        /* Exercise private nursery allocation + periodic minor GC concurrently. */
        EraGenObj *tmp = era_gen_alloc(&self->heap, 2u, 0u, sizeof(uint64_t), array_scanner, &ra);
        if (tmp == NULL) {
            ok = false;
            break;
        }
        *(uint64_t *)era_gen_obj_data(tmp) = (uint64_t)i;
        if ((i % 64) == 0) {
            era_gen_minor_gc(&self->heap, array_scanner, &ra);
            *(uint64_t *)era_gen_obj_data(roots[0]) = (uint64_t)(i + 1);
        }
    }

    char err[128];
    ctx->verify_ok = era_gen_verify(&self->heap, err, sizeof(err));
    ctx->ok = ok;
}

static void ping_pong_b_entry(EraIsolate *self, void *arg) {
    PingPongCtx *ctx = (PingPongCtx *)arg;
    bool ok = true;
    EraGenObj *root = era_gen_alloc(&self->heap, 1u, 0u, sizeof(uint64_t), noop_scanner, NULL);
    if (root == NULL) {
        ctx->ok = false;
        return;
    }
    *(uint64_t *)era_gen_obj_data(root) = 0u;
    EraGenObj *roots[1] = { root };
    RootArray ra = { roots, 1u };

    for (int i = 0; i < ctx->rounds; i++) {
        EraMsg in;
        if (era_isolate_recv(self, &in, 5000) != ERA_MB_OK) {
            ok = false;
            break;
        }
        if (in.kind != ERA_MSG_I64 || in.as.i64 != (int64_t)i) {
            ok = false;
            era_msg_free(&in);
            break;
        }
        int64_t reply_val = in.as.i64 * 2 + 1;
        era_msg_free(&in);

        EraGenObj *tmp = era_gen_alloc(&self->heap, 3u, 0u, sizeof(uint64_t), array_scanner, &ra);
        if (tmp == NULL) {
            ok = false;
            break;
        }
        *(uint64_t *)era_gen_obj_data(tmp) = (uint64_t)reply_val;
        if ((i % 64) == 0) {
            era_gen_minor_gc(&self->heap, array_scanner, &ra);
            *(uint64_t *)era_gen_obj_data(roots[0]) = (uint64_t)reply_val;
        }

        EraMsg out = era_msg_i64(reply_val);
        if (era_isolate_send(ctx->peer, &out) != ERA_MB_OK) {
            era_msg_free(&out);
            ok = false;
            break;
        }
    }

    char err[128];
    ctx->verify_ok = era_gen_verify(&self->heap, err, sizeof(err));
    ctx->ok = ok;
}

static void test_ping_pong_two_isolates(void) {
    EraIsolateConfig cfg_a = era_isolate_config_default();
    cfg_a.heap_config = small_heap_config();
    cfg_a.use_heap_config = true;
    cfg_a.inbox_capacity = 8u;

    EraIsolateConfig cfg_b = cfg_a;

    EraIsolate iso_a;
    EraIsolate iso_b;
    check(era_isolate_init(&iso_a, &cfg_a), "ping-pong init A");
    check(era_isolate_init(&iso_b, &cfg_b), "ping-pong init B");

    PingPongCtx ctx_a = { &iso_b, PING_PONG_ROUNDS, false, false };
    PingPongCtx ctx_b = { &iso_a, PING_PONG_ROUNDS, false, false };

    check(era_isolate_spawn(&iso_b, ping_pong_b_entry, &ctx_b), "ping-pong spawn B");
    check(era_isolate_spawn(&iso_a, ping_pong_a_entry, &ctx_a), "ping-pong spawn A");

    check(era_isolate_join(&iso_a), "ping-pong join A");
    check(era_isolate_join(&iso_b), "ping-pong join B");

    check(ctx_a.ok && ctx_a.verify_ok, "ping-pong isolate A completed with valid heap");
    check(ctx_b.ok && ctx_b.verify_ok, "ping-pong isolate B completed with valid heap");
    check(era_isolate_state(&iso_a) == ERA_ISOLATE_STOPPED, "ping-pong A state STOPPED");
    check(era_isolate_state(&iso_b) == ERA_ISOLATE_STOPPED, "ping-pong B state STOPPED");

    era_isolate_destroy(&iso_a);
    era_isolate_destroy(&iso_b);
}

/* 3. Fan-out/fan-in worker pool (4 worker isolates). */
#define POOL_WORKERS 4
#define TASKS_PER_WORKER 100

typedef struct WorkerCtx {
    uint64_t worker_idx;
    bool     ok;
    bool     verify_ok;
} WorkerCtx;

static void pool_worker_entry(EraIsolate *self, void *arg) {
    WorkerCtx *ctx = (WorkerCtx *)arg;
    bool ok = true;

    for (;;) {
        EraMsg task;
        EraMailboxStatus st = era_isolate_recv(self, &task, 5000);
        if (st == ERA_MB_CLOSED) {
            break;
        }
        if (st != ERA_MB_OK) {
            ok = false;
            break;
        }
        if (task.kind == ERA_MSG_CLOSE) {
            era_msg_free(&task);
            break;
        }
        if (task.kind != ERA_MSG_I64) {
            era_msg_free(&task);
            ok = false;
            break;
        }

        int64_t v = task.as.i64;
        era_msg_free(&task);

        EraGenObj *node = era_gen_alloc(&self->heap, 1u, 0u, sizeof(int64_t), noop_scanner, NULL);
        if (node == NULL) {
            ok = false;
            break;
        }
        int64_t res = v * v + (int64_t)ctx->worker_idx;
        *(int64_t *)era_gen_obj_data(node) = res;

        EraMsg reply = era_msg_i64(*(const int64_t *)era_gen_obj_data_const(node));
        if (era_isolate_reply(self, &reply) != ERA_MB_OK) {
            era_msg_free(&reply);
            ok = false;
            break;
        }
    }

    char err[128];
    ctx->verify_ok = era_gen_verify(&self->heap, err, sizeof(err));
    ctx->ok = ok;
}

static void test_fan_out_fan_in_pool(void) {
    EraMailbox reply_box;
    check(era_mailbox_init(&reply_box, 0u), "pool reply_box init");

    EraIsolate workers[POOL_WORKERS];
    WorkerCtx ctxs[POOL_WORKERS];

    for (size_t w = 0u; w < POOL_WORKERS; w++) {
        EraIsolateConfig cfg = era_isolate_config_default();
        cfg.reply_box = &reply_box;
        cfg.heap_config = small_heap_config();
        cfg.use_heap_config = true;
        check(era_isolate_init(&workers[w], &cfg), "pool worker init");
        ctxs[w].worker_idx = (uint64_t)w;
        ctxs[w].ok = false;
        ctxs[w].verify_ok = false;
        check(era_isolate_spawn(&workers[w], pool_worker_entry, &ctxs[w]), "pool worker spawn");
    }

    int64_t expected_sum = 0;
    for (int t = 1; t <= TASKS_PER_WORKER; t++) {
        for (size_t w = 0u; w < POOL_WORKERS; w++) {
            int64_t val = (int64_t)(t * 10 + (int)w);
            expected_sum += val * val + (int64_t)w;
            EraMsg msg = era_msg_i64(val);
            check(era_isolate_send(&workers[w], &msg) == ERA_MB_OK, "pool send task");
        }
    }

    for (size_t w = 0u; w < POOL_WORKERS; w++) {
        EraMsg stop = era_msg_close();
        check(era_isolate_send(&workers[w], &stop) == ERA_MB_OK, "pool send close sentinel");
    }

    int64_t actual_sum = 0;
    size_t received = 0u;
    const size_t total_expected = (size_t)POOL_WORKERS * (size_t)TASKS_PER_WORKER;
    while (received < total_expected) {
        EraMsg res;
        EraMailboxStatus st = era_mailbox_pop_blocking(&reply_box, &res, 5000);
        check(st == ERA_MB_OK && res.kind == ERA_MSG_I64, "pool receive result");
        if (st == ERA_MB_OK && res.kind == ERA_MSG_I64) {
            actual_sum += res.as.i64;
        }
        era_msg_free(&res);
        received++;
    }

    check(actual_sum == expected_sum, "pool aggregated sum matches expected");

    for (size_t w = 0u; w < POOL_WORKERS; w++) {
        check(era_isolate_join(&workers[w]), "pool worker join");
        check(ctxs[w].ok && ctxs[w].verify_ok, "pool worker succeeded with valid heap");
        era_isolate_destroy(&workers[w]);
    }
    era_mailbox_destroy(&reply_box);
}

/* 4. Zero-copy EraSharedBuffer transfer + exact pointer identity + single deleter call. */
typedef struct DeleterTracker {
    _Atomic uint64_t calls;
    uint8_t         *expected_ptr;
    size_t           expected_len;
    bool             ptr_matched;
    bool             len_matched;
} DeleterTracker;

static void tracking_deleter(uint8_t *data, size_t len, void *ctx) {
    DeleterTracker *tr = (DeleterTracker *)ctx;
    tr->ptr_matched = (data == tr->expected_ptr);
    tr->len_matched = (len == tr->expected_len);
    atomic_fetch_add_explicit(&tr->calls, 1u, memory_order_release);
}

typedef struct RelayCtx {
    EraIsolate    *next;
    const uint8_t *expected_ptr;
    size_t         expected_len;
    bool           ok;
} RelayCtx;

static void relay_entry(EraIsolate *self, void *arg) {
    RelayCtx *ctx = (RelayCtx *)arg;
    EraMsg msg;
    if (era_isolate_recv(self, &msg, 5000) != ERA_MB_OK) {
        ctx->ok = false;
        return;
    }
    if (msg.kind != ERA_MSG_SHARED_BUF || msg.as.shared_buf == NULL) {
        era_msg_free(&msg);
        ctx->ok = false;
        return;
    }

    bool match = (msg.as.shared_buf->data == ctx->expected_ptr) &&
                 (msg.as.shared_buf->len == ctx->expected_len) &&
                 (msg.as.shared_buf->data[0] == 0x5Au) &&
                 (msg.as.shared_buf->data[ctx->expected_len - 1u] == 0xA5u);

    EraMailboxStatus st;
    if (ctx->next != NULL) {
        st = era_isolate_send(ctx->next, &msg);
    } else {
        st = era_isolate_reply(self, &msg);
    }
    if (st != ERA_MB_OK) {
        era_msg_free(&msg);
        ctx->ok = false;
        return;
    }
    ctx->ok = match;
}

static void test_shared_buffer_zero_copy(void) {
    const size_t buf_len = 4096u;
    uint8_t *backing = (uint8_t *)malloc(buf_len);
    check(backing != NULL, "alloc backing buffer for zero-copy test");
    if (backing == NULL) {
        return;
    }
    for (size_t i = 0u; i < buf_len; i++) {
        backing[i] = (uint8_t)(i & 0xFFu);
    }
    backing[0] = 0x5Au;
    backing[buf_len - 1u] = 0xA5u;

    DeleterTracker tracker;
    atomic_init(&tracker.calls, 0u);
    tracker.expected_ptr = backing;
    tracker.expected_len = buf_len;
    tracker.ptr_matched = false;
    tracker.len_matched = false;

    EraSharedBuffer *shared = era_shared_buf_wrap(backing, buf_len, tracking_deleter, &tracker);
    check(shared != NULL, "wrap shared buffer");
    check(era_shared_buf_refcount(shared) == 1u, "wrapped refcount is 1");

    EraMailbox reply_box;
    check(era_mailbox_init(&reply_box, 0u), "zero-copy reply_box init");

    EraIsolateConfig cfg_a = era_isolate_config_default();
    cfg_a.heap_config = small_heap_config();
    cfg_a.use_heap_config = true;
    EraIsolateConfig cfg_b = cfg_a;
    cfg_b.reply_box = &reply_box;

    EraIsolate iso_a;
    EraIsolate iso_b;
    check(era_isolate_init(&iso_a, &cfg_a), "zero-copy init A");
    check(era_isolate_init(&iso_b, &cfg_b), "zero-copy init B");

    RelayCtx ctx_a = { &iso_b, backing, buf_len, false };
    RelayCtx ctx_b = { NULL, backing, buf_len, false };
    check(era_isolate_spawn(&iso_b, relay_entry, &ctx_b), "zero-copy spawn B");
    check(era_isolate_spawn(&iso_a, relay_entry, &ctx_a), "zero-copy spawn A");

    /* Send with retain=true so coordinator holds ref #1 and chain holds ref #2. */
    EraMsg msg = era_msg_shared_buf(shared, true);
    check(era_shared_buf_refcount(shared) == 2u, "refcount incremented to 2 on retain");
    check(era_isolate_send(&iso_a, &msg) == ERA_MB_OK, "send shared buf to A");

    EraMsg echoed;
    check(era_mailbox_pop_blocking(&reply_box, &echoed, 5000) == ERA_MB_OK, "receive echoed shared buf");
    check(echoed.kind == ERA_MSG_SHARED_BUF && echoed.as.shared_buf != NULL, "echoed msg is SHARED_BUF");
    if (echoed.kind == ERA_MSG_SHARED_BUF && echoed.as.shared_buf != NULL) {
        check(echoed.as.shared_buf->data == backing, "zero-copy pointer identity preserved across isolates");
    }

    era_msg_free(&echoed);
    check(era_shared_buf_refcount(shared) == 1u, "refcount back to 1 after freeing echo");
    check(atomic_load_explicit(&tracker.calls, memory_order_acquire) == 0u,
          "deleter not called while coordinator still holds ref");

    era_shared_buf_release(shared);
    check(atomic_load_explicit(&tracker.calls, memory_order_acquire) == 1u,
          "deleter called exactly once when refcount reaches 0");
    check(tracker.ptr_matched && tracker.len_matched, "deleter received exact pointer and length");

    check(era_isolate_join(&iso_a) && era_isolate_join(&iso_b), "zero-copy join isolates");
    check(ctx_a.ok && ctx_b.ok, "relay isolates verified identical pointer and contents");

    era_isolate_destroy(&iso_a);
    era_isolate_destroy(&iso_b);
    era_mailbox_destroy(&reply_box);
    free(backing);
}

/* 5. Closed-mailbox rejection, timeout, and wake-up of blocking receiver. */
typedef struct BlockerCtx {
    EraMailboxStatus status;
    bool             returned;
} BlockerCtx;

static void blocking_receiver_entry(EraIsolate *self, void *arg) {
    BlockerCtx *ctx = (BlockerCtx *)arg;
    EraMsg msg;
    ctx->status = era_isolate_recv(self, &msg, -1);
    if (ctx->status == ERA_MB_OK) {
        era_msg_free(&msg);
    }
    ctx->returned = true;
}

static void test_closed_mailbox_and_wakeup(void) {
    /* 5a. Pre-queued drain + rejection after close + timeout checks. */
    EraMailbox mb;
    check(era_mailbox_init(&mb, 0u), "closed test mailbox init");

    EraMsg tmp;
    check(era_mailbox_pop_blocking(&mb, &tmp, 0) == ERA_MB_TIMEOUT, "0ms timeout returns TIMEOUT on empty");
    check(era_mailbox_pop_blocking(&mb, &tmp, 25) == ERA_MB_TIMEOUT, "25ms timeout returns TIMEOUT on empty");

    EraMsg m1 = era_msg_i64(101);
    EraMsg m2 = era_msg_i64(202);
    check(era_mailbox_push(&mb, &m1) == ERA_MB_OK, "push m1 before close");
    check(era_mailbox_push(&mb, &m2) == ERA_MB_OK, "push m2 before close");

    era_mailbox_close(&mb);
    check(era_mailbox_is_closed(&mb), "mailbox reports closed");

    /* Rejection leaves caller owning payload (must free safely with zero leak). */
    const char *rejected = "rejected-after-close";
    EraMsg rb;
    check(era_msg_bytes_copy(&rb, rejected, strlen(rejected) + 1u), "build rejected bytes msg");
    check(era_mailbox_push(&mb, &rb) == ERA_MB_CLOSED, "push rejected after close");
    check(rb.kind == ERA_MSG_BYTES && rb.as.bytes.data != NULL, "caller retains ownership on CLOSED");
    era_msg_free(&rb);

    /* Drain pre-queued items then observe CLOSED. */
    EraMsg out;
    check(era_mailbox_try_pop(&mb, &out) == ERA_MB_OK && out.as.i64 == 101, "drain m1 after close");
    era_msg_free(&out);
    check(era_mailbox_pop_blocking(&mb, &out, 100) == ERA_MB_OK && out.as.i64 == 202, "drain m2 after close");
    era_msg_free(&out);
    check(era_mailbox_try_pop(&mb, &out) == ERA_MB_CLOSED, "try_pop returns CLOSED when drained");
    check(era_mailbox_pop_blocking(&mb, &out, 0) == ERA_MB_CLOSED, "0ms pop returns CLOSED when drained");
    check(era_mailbox_pop_blocking(&mb, &out, -1) == ERA_MB_CLOSED, "blocking pop returns CLOSED when drained");
    era_mailbox_destroy(&mb);

    /* 5b. Wake up an isolate blocked indefinitely in era_isolate_recv. */
    EraIsolateConfig cfg = era_isolate_config_default();
    cfg.heap_config = small_heap_config();
    cfg.use_heap_config = true;

    EraIsolate iso;
    check(era_isolate_init(&iso, &cfg), "blocker isolate init");
    BlockerCtx bctx = { ERA_MB_ERR, false };
    check(era_isolate_spawn(&iso, blocking_receiver_entry, &bctx), "blocker isolate spawn");

    sleep_ms(25u);
    era_isolate_close(&iso);

    check(era_isolate_join(&iso), "blocker isolate joined after close wakeup");
    check(bctx.returned && bctx.status == ERA_MB_CLOSED, "blocking receiver woke with ERA_MB_CLOSED");
    era_isolate_destroy(&iso);
}

/* 6. Bounded mailbox backpressure / FULL return without losing ownership. */
static void test_bounded_mailbox_backpressure(void) {
    EraMailbox mb;
    check(era_mailbox_init(&mb, 4u), "bounded mailbox init (cap=4)");

    for (int64_t i = 0; i < 4; i++) {
        EraMsg m = era_msg_i64(i * 10);
        check(era_mailbox_push(&mb, &m) == ERA_MB_OK, "bounded push within capacity");
    }
    check(era_mailbox_pending(&mb) == 4u, "bounded pending == 4");

    /* 5th message must return FULL and preserve caller ownership. */
    const char *overflow_str = "overflow-bytes";
    EraMsg full_bytes;
    check(era_msg_bytes_copy(&full_bytes, overflow_str, strlen(overflow_str) + 1u), "build overflow bytes msg");
    check(era_mailbox_push(&mb, &full_bytes) == ERA_MB_FULL, "5th bytes push returns FULL");
    check(full_bytes.kind == ERA_MSG_BYTES && full_bytes.as.bytes.data != NULL,
          "caller retains bytes msg on FULL");
    era_msg_free(&full_bytes);

    EraSharedBuffer *sbuf = era_shared_buf_create("abcd", 4u);
    check(sbuf != NULL && era_shared_buf_refcount(sbuf) == 1u, "create shared buf for FULL check");
    EraMsg full_shared = era_msg_shared_buf(sbuf, false);
    check(era_mailbox_push(&mb, &full_shared) == ERA_MB_FULL, "5th shared buf push returns FULL");
    check(era_shared_buf_refcount(sbuf) == 1u, "shared buf refcount intact on FULL");
    era_msg_free(&full_shared);

    /* Pop one to relieve backpressure, then push succeeds. */
    EraMsg popped;
    check(era_mailbox_try_pop(&mb, &popped) == ERA_MB_OK && popped.as.i64 == 0, "pop 0 relieves backpressure");
    era_msg_free(&popped);
    check(era_mailbox_pending(&mb) == 3u, "pending dropped to 3");

    EraMsg replacement = era_msg_i64(40);
    check(era_mailbox_push(&mb, &replacement) == ERA_MB_OK, "push after pop succeeds");
    check(era_mailbox_pending(&mb) == 4u, "pending back to 4");

    /* Drain remaining in strict FIFO order. */
    for (int64_t expected = 10; expected <= 40; expected += 10) {
        EraMsg out;
        check(era_mailbox_try_pop(&mb, &out) == ERA_MB_OK && out.as.i64 == expected,
              "bounded FIFO order intact");
        era_msg_free(&out);
    }
    check(era_mailbox_pending(&mb) == 0u, "bounded mailbox empty after drain");
    check(era_mailbox_try_pop(&mb, &popped) == ERA_MB_EMPTY, "try_pop returns EMPTY when open and empty");

    era_mailbox_destroy(&mb);
}

int main(void) {
    test_single_isolate_heap_and_msgs();
    test_ping_pong_two_isolates();
    test_fan_out_fan_in_pool();
    test_shared_buffer_zero_copy();
    test_closed_mailbox_and_wakeup();
    test_bounded_mailbox_backpressure();

    int failures = atomic_load_explicit(&g_failures, memory_order_acquire);
    if (failures > 0) {
        fprintf(stderr, "test_isolate: %d failure(s)\n", failures);
        return 1;
    }
    printf("test_isolate: all tests passed\n");
    return 0;
}

#else /* !ERA_ISOLATE_POSIX */

int main(void) {
    fprintf(stderr, "test_isolate: skipped (POSIX pthreads required)\n");
    return 0;
}

#endif /* ERA_ISOLATE_POSIX */
