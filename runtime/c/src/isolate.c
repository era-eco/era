#if !defined(_POSIX_C_SOURCE) && (defined(__unix__) || defined(__APPLE__))
#define _POSIX_C_SOURCE 200809L
#endif

#include "era/isolate.h"

#include <errno.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

static _Atomic uint64_t g_next_isolate_id = 1u;

/* --- EraSharedBuffer --- */

EraSharedBuffer *era_shared_buf_create(const void *src, size_t len) {
    EraSharedBuffer *buf = (EraSharedBuffer *)calloc(1u, sizeof(EraSharedBuffer));
    if (buf == NULL) {
        return NULL;
    }

    if (len > 0u) {
        buf->data = (uint8_t *)malloc(len);
        if (buf->data == NULL) {
            free(buf);
            return NULL;
        }
        if (src != NULL) {
            memcpy(buf->data, src, len);
        } else {
            memset(buf->data, 0, len);
        }
    } else {
        buf->data = NULL;
    }

    atomic_init(&buf->refcount, 1u);
    buf->len = len;
    buf->deleter = NULL;
    buf->deleter_ctx = NULL;
    buf->owns_data = (buf->data != NULL);
    return buf;
}

EraSharedBuffer *era_shared_buf_wrap(
    uint8_t *data,
    size_t len,
    EraSharedBufDeleterFn deleter,
    void *deleter_ctx) {
    if (len > 0u && data == NULL) {
        return NULL;
    }

    EraSharedBuffer *buf = (EraSharedBuffer *)calloc(1u, sizeof(EraSharedBuffer));
    if (buf == NULL) {
        return NULL;
    }

    atomic_init(&buf->refcount, 1u);
    buf->len = len;
    buf->data = data;
    buf->deleter = deleter;
    buf->deleter_ctx = deleter_ctx;
    buf->owns_data = (deleter == NULL && data != NULL);
    return buf;
}

EraSharedBuffer *era_shared_buf_retain(EraSharedBuffer *buf) {
    if (buf == NULL) {
        return NULL;
    }
    uint64_t prev = atomic_fetch_add_explicit(&buf->refcount, 1u, memory_order_relaxed);
    if (prev == 0u || prev == UINT64_MAX) {
        /* Defensive guard: avoid returning a buffer whose count was invalid/overflowing. */
        return NULL;
    }
    return buf;
}

void era_shared_buf_release(EraSharedBuffer *buf) {
    if (buf == NULL) {
        return;
    }
    uint64_t prev = atomic_fetch_sub_explicit(&buf->refcount, 1u, memory_order_acq_rel);
    if (prev == 1u) {
        if (buf->deleter != NULL) {
            buf->deleter(buf->data, buf->len, buf->deleter_ctx);
        } else if (buf->owns_data && buf->data != NULL) {
            free(buf->data);
        }
        free(buf);
    }
}

uint64_t era_shared_buf_refcount(EraSharedBuffer *buf) {
    if (buf == NULL) {
        return 0u;
    }
    return atomic_load_explicit(&buf->refcount, memory_order_acquire);
}

const uint8_t *era_shared_buf_data(const EraSharedBuffer *buf) {
    if (buf == NULL) {
        return NULL;
    }
    return buf->data;
}

/* --- EraMsg --- */

EraMsg era_msg_i64(int64_t value) {
    EraMsg msg;
    memset(&msg, 0, sizeof(msg));
    msg.kind = ERA_MSG_I64;
    msg.as.i64 = value;
    return msg;
}

EraMsg era_msg_f64(double value) {
    EraMsg msg;
    memset(&msg, 0, sizeof(msg));
    msg.kind = ERA_MSG_F64;
    msg.as.f64 = value;
    return msg;
}

EraMsg era_msg_bool(bool value) {
    EraMsg msg;
    memset(&msg, 0, sizeof(msg));
    msg.kind = ERA_MSG_BOOL;
    msg.as.b = value;
    return msg;
}

EraMsg era_msg_close(void) {
    EraMsg msg;
    memset(&msg, 0, sizeof(msg));
    msg.kind = ERA_MSG_CLOSE;
    return msg;
}

bool era_msg_bytes_copy(EraMsg *out, const void *src, size_t len) {
    if (out == NULL) {
        return false;
    }
    memset(out, 0, sizeof(*out));
    if (len > 0u && src == NULL) {
        return false;
    }

    uint8_t *copy = NULL;
    if (len > 0u) {
        copy = (uint8_t *)malloc(len);
        if (copy == NULL) {
            return false;
        }
        memcpy(copy, src, len);
    }

    out->kind = ERA_MSG_BYTES;
    out->as.bytes.data = copy;
    out->as.bytes.len = len;
    return true;
}

EraMsg era_msg_shared_buf(EraSharedBuffer *buf, bool retain) {
    EraMsg msg;
    memset(&msg, 0, sizeof(msg));
    msg.kind = ERA_MSG_SHARED_BUF;
    msg.as.shared_buf = retain ? era_shared_buf_retain(buf) : buf;
    return msg;
}

void era_msg_free(EraMsg *msg) {
    if (msg == NULL) {
        return;
    }
    switch (msg->kind) {
        case ERA_MSG_BYTES:
            free(msg->as.bytes.data);
            break;
        case ERA_MSG_SHARED_BUF:
            era_shared_buf_release(msg->as.shared_buf);
            break;
        case ERA_MSG_I64:
        case ERA_MSG_F64:
        case ERA_MSG_BOOL:
        case ERA_MSG_CLOSE:
        default:
            break;
    }
    memset(msg, 0, sizeof(*msg));
}

/* --- EraMailbox --- */

#if ERA_ISOLATE_POSIX

static void mailbox_pop_locked(EraMailbox *mb, EraMsg *out) {
    if (mb->capacity > 0u) {
        *out = mb->ring[mb->ring_head];
        memset(&mb->ring[mb->ring_head], 0, sizeof(EraMsg));
        mb->ring_head = (mb->ring_head + 1u) % mb->capacity;
        mb->count--;
    } else {
        EraMailboxNode *node = mb->list_head;
        *out = node->msg;
        mb->list_head = node->next;
        if (mb->list_head == NULL) {
            mb->list_tail = NULL;
        }
        mb->count--;
        free(node);
    }
}

static bool compute_realtime_deadline(int64_t timeout_ms, struct timespec *out_ts) {
    if (clock_gettime(CLOCK_REALTIME, out_ts) != 0) {
        return false;
    }

    int64_t add_sec = timeout_ms / 1000;
    long add_nsec = (long)((timeout_ms % 1000) * 1000000);
    long nsec = out_ts->tv_nsec + add_nsec;
    if (nsec >= 1000000000L) {
        nsec -= 1000000000L;
        if (add_sec < INT64_MAX) {
            add_sec += 1;
        }
    }
    /* Clamp extreme waits to one year to avoid signed time_t overflow. */
    if (add_sec > 365 * 24 * 3600) {
        add_sec = 365 * 24 * 3600;
    }
    out_ts->tv_nsec = nsec;
    out_ts->tv_sec += (time_t)add_sec;
    return true;
}

bool era_mailbox_init(EraMailbox *mb, size_t capacity) {
    if (mb == NULL) {
        return false;
    }
    memset(mb, 0, sizeof(*mb));

    if (capacity > 0u) {
        if (capacity > SIZE_MAX / sizeof(EraMsg)) {
            return false;
        }
        mb->ring = (EraMsg *)calloc(capacity, sizeof(EraMsg));
        if (mb->ring == NULL) {
            return false;
        }
    }

    if (pthread_mutex_init(&mb->mutex, NULL) != 0) {
        free(mb->ring);
        mb->ring = NULL;
        return false;
    }

    if (pthread_cond_init(&mb->not_empty, NULL) != 0) {
        pthread_mutex_destroy(&mb->mutex);
        free(mb->ring);
        mb->ring = NULL;
        return false;
    }

    mb->capacity = capacity;
    mb->initialized = true;
    return true;
}

void era_mailbox_destroy(EraMailbox *mb) {
    if (mb == NULL || !mb->initialized) {
        return;
    }

    if (mb->capacity > 0u) {
        while (mb->count > 0u) {
            EraMsg pending;
            mailbox_pop_locked(mb, &pending);
            era_msg_free(&pending);
        }
        free(mb->ring);
    } else {
        EraMailboxNode *node = mb->list_head;
        while (node != NULL) {
            EraMailboxNode *next = node->next;
            era_msg_free(&node->msg);
            free(node);
            node = next;
        }
    }

    pthread_cond_destroy(&mb->not_empty);
    pthread_mutex_destroy(&mb->mutex);
    memset(mb, 0, sizeof(*mb));
}

EraMailboxStatus era_mailbox_push(EraMailbox *mb, EraMsg *msg) {
    if (mb == NULL || msg == NULL || !mb->initialized) {
        return ERA_MB_ERR;
    }

    if (mb->capacity == 0u) {
        EraMailboxNode *node = (EraMailboxNode *)malloc(sizeof(EraMailboxNode));
        if (node == NULL) {
            return ERA_MB_ERR;
        }
        node->msg = *msg;
        node->next = NULL;

        pthread_mutex_lock(&mb->mutex);
        if (mb->closed) {
            pthread_mutex_unlock(&mb->mutex);
            free(node);
            return ERA_MB_CLOSED;
        }

        if (mb->list_tail != NULL) {
            mb->list_tail->next = node;
        } else {
            mb->list_head = node;
        }
        mb->list_tail = node;
        mb->count++;
        memset(msg, 0, sizeof(*msg));
        pthread_cond_signal(&mb->not_empty);
        pthread_mutex_unlock(&mb->mutex);
        return ERA_MB_OK;
    }

    pthread_mutex_lock(&mb->mutex);
    if (mb->closed) {
        pthread_mutex_unlock(&mb->mutex);
        return ERA_MB_CLOSED;
    }
    if (mb->count >= mb->capacity) {
        pthread_mutex_unlock(&mb->mutex);
        return ERA_MB_FULL;
    }

    mb->ring[mb->ring_tail] = *msg;
    mb->ring_tail = (mb->ring_tail + 1u) % mb->capacity;
    mb->count++;
    memset(msg, 0, sizeof(*msg));
    pthread_cond_signal(&mb->not_empty);
    pthread_mutex_unlock(&mb->mutex);
    return ERA_MB_OK;
}

EraMailboxStatus era_mailbox_try_pop(EraMailbox *mb, EraMsg *out) {
    if (mb == NULL || out == NULL || !mb->initialized) {
        return ERA_MB_ERR;
    }

    pthread_mutex_lock(&mb->mutex);
    if (mb->count == 0u) {
        EraMailboxStatus st = mb->closed ? ERA_MB_CLOSED : ERA_MB_EMPTY;
        pthread_mutex_unlock(&mb->mutex);
        return st;
    }

    mailbox_pop_locked(mb, out);
    pthread_mutex_unlock(&mb->mutex);
    return ERA_MB_OK;
}

EraMailboxStatus era_mailbox_pop_blocking(EraMailbox *mb, EraMsg *out, int64_t timeout_ms) {
    if (mb == NULL || out == NULL || !mb->initialized) {
        return ERA_MB_ERR;
    }

    struct timespec deadline;
    memset(&deadline, 0, sizeof(deadline));
    if (timeout_ms > 0) {
        if (!compute_realtime_deadline(timeout_ms, &deadline)) {
            return ERA_MB_ERR;
        }
    }

    pthread_mutex_lock(&mb->mutex);
    while (mb->count == 0u && !mb->closed) {
        if (timeout_ms == 0) {
            pthread_mutex_unlock(&mb->mutex);
            return ERA_MB_TIMEOUT;
        }
        if (timeout_ms < 0) {
            int rc = pthread_cond_wait(&mb->not_empty, &mb->mutex);
            if (rc != 0) {
                pthread_mutex_unlock(&mb->mutex);
                return ERA_MB_ERR;
            }
        } else {
            int rc = pthread_cond_timedwait(&mb->not_empty, &mb->mutex, &deadline);
            if (rc == ETIMEDOUT) {
                if (mb->count == 0u) {
                    EraMailboxStatus st = mb->closed ? ERA_MB_CLOSED : ERA_MB_TIMEOUT;
                    pthread_mutex_unlock(&mb->mutex);
                    return st;
                }
                break;
            }
            if (rc != 0) {
                pthread_mutex_unlock(&mb->mutex);
                return ERA_MB_ERR;
            }
        }
    }

    if (mb->count == 0u) {
        pthread_mutex_unlock(&mb->mutex);
        return ERA_MB_CLOSED;
    }

    mailbox_pop_locked(mb, out);
    pthread_mutex_unlock(&mb->mutex);
    return ERA_MB_OK;
}

void era_mailbox_close(EraMailbox *mb) {
    if (mb == NULL || !mb->initialized) {
        return;
    }
    pthread_mutex_lock(&mb->mutex);
    mb->closed = true;
    pthread_cond_broadcast(&mb->not_empty);
    pthread_mutex_unlock(&mb->mutex);
}

bool era_mailbox_is_closed(EraMailbox *mb) {
    if (mb == NULL || !mb->initialized) {
        return true;
    }
    pthread_mutex_lock(&mb->mutex);
    bool closed = mb->closed;
    pthread_mutex_unlock(&mb->mutex);
    return closed;
}

size_t era_mailbox_pending(EraMailbox *mb) {
    if (mb == NULL || !mb->initialized) {
        return 0u;
    }
    pthread_mutex_lock(&mb->mutex);
    size_t count = mb->count;
    pthread_mutex_unlock(&mb->mutex);
    return count;
}

#else /* !ERA_ISOLATE_POSIX */

bool era_mailbox_init(EraMailbox *mb, size_t capacity) {
    (void)mb;
    (void)capacity;
    return false;
}

void era_mailbox_destroy(EraMailbox *mb) {
    (void)mb;
}

EraMailboxStatus era_mailbox_push(EraMailbox *mb, EraMsg *msg) {
    (void)mb;
    (void)msg;
    return ERA_MB_ERR;
}

EraMailboxStatus era_mailbox_try_pop(EraMailbox *mb, EraMsg *out) {
    (void)mb;
    (void)out;
    return ERA_MB_ERR;
}

EraMailboxStatus era_mailbox_pop_blocking(EraMailbox *mb, EraMsg *out, int64_t timeout_ms) {
    (void)mb;
    (void)out;
    (void)timeout_ms;
    return ERA_MB_ERR;
}

void era_mailbox_close(EraMailbox *mb) {
    (void)mb;
}

bool era_mailbox_is_closed(EraMailbox *mb) {
    (void)mb;
    return true;
}

size_t era_mailbox_pending(EraMailbox *mb) {
    (void)mb;
    return 0u;
}

#endif /* ERA_ISOLATE_POSIX */

/* --- EraIsolate --- */

EraIsolateConfig era_isolate_config_default(void) {
    EraIsolateConfig cfg;
    memset(&cfg, 0, sizeof(cfg));
    cfg.id = 0u;
    cfg.inbox_capacity = 0u;
    cfg.reply_box = NULL;
    cfg.heap_config = era_gen_config_default();
    cfg.use_heap_config = false;
    return cfg;
}

bool era_isolate_init(EraIsolate *iso, const EraIsolateConfig *config) {
    if (iso == NULL) {
        return false;
    }
    memset(iso, 0, sizeof(*iso));

    EraIsolateConfig cfg = (config != NULL) ? *config : era_isolate_config_default();
    EraGenConfig heap_cfg = cfg.use_heap_config ? cfg.heap_config : era_gen_config_default();

    if (!era_gen_init(&iso->heap, &heap_cfg)) {
        memset(iso, 0, sizeof(*iso));
        return false;
    }

    if (!era_mailbox_init(&iso->inbox, cfg.inbox_capacity)) {
        era_gen_free(&iso->heap);
        memset(iso, 0, sizeof(*iso));
        return false;
    }

    if (cfg.id != 0u) {
        iso->id = cfg.id;
    } else {
        iso->id = atomic_fetch_add_explicit(&g_next_isolate_id, 1u, memory_order_relaxed);
    }
    iso->reply_box = cfg.reply_box;
    atomic_init(&iso->state, (int)ERA_ISOLATE_CREATED);
    iso->entry = NULL;
    iso->entry_arg = NULL;
    iso->thread_started = false;
    iso->thread_joined = false;
    iso->initialized = true;
    return true;
}

#if ERA_ISOLATE_POSIX

static void *isolate_thread_main(void *ctx) {
    EraIsolate *iso = (EraIsolate *)ctx;
    iso->entry(iso, iso->entry_arg);
    atomic_store_explicit(&iso->state, (int)ERA_ISOLATE_STOPPED, memory_order_release);
    return NULL;
}

bool era_isolate_spawn(EraIsolate *iso, EraIsolateEntryFn entry, void *arg) {
    if (iso == NULL || entry == NULL || !iso->initialized || iso->thread_started) {
        return false;
    }
    if (atomic_load_explicit(&iso->state, memory_order_acquire) != (int)ERA_ISOLATE_CREATED) {
        return false;
    }

    iso->entry = entry;
    iso->entry_arg = arg;
    atomic_store_explicit(&iso->state, (int)ERA_ISOLATE_RUNNING, memory_order_release);

    if (pthread_create(&iso->thread, NULL, isolate_thread_main, iso) != 0) {
        iso->entry = NULL;
        iso->entry_arg = NULL;
        atomic_store_explicit(&iso->state, (int)ERA_ISOLATE_CREATED, memory_order_release);
        return false;
    }

    iso->thread_started = true;
    return true;
}

bool era_isolate_join(EraIsolate *iso) {
    if (iso == NULL || !iso->initialized) {
        return false;
    }
    if (!iso->thread_started) {
        return true;
    }
    if (iso->thread_joined) {
        return true;
    }
    if (pthread_join(iso->thread, NULL) != 0) {
        return false;
    }
    iso->thread_joined = true;
    atomic_store_explicit(&iso->state, (int)ERA_ISOLATE_STOPPED, memory_order_release);
    return true;
}

#else /* !ERA_ISOLATE_POSIX */

bool era_isolate_spawn(EraIsolate *iso, EraIsolateEntryFn entry, void *arg) {
    (void)iso;
    (void)entry;
    (void)arg;
    return false;
}

bool era_isolate_join(EraIsolate *iso) {
    (void)iso;
    return false;
}

#endif /* ERA_ISOLATE_POSIX */

EraMailboxStatus era_isolate_send(EraIsolate *target, EraMsg *msg) {
    if (target == NULL || !target->initialized) {
        return ERA_MB_ERR;
    }
    return era_mailbox_push(&target->inbox, msg);
}

EraMailboxStatus era_isolate_recv(EraIsolate *self, EraMsg *out, int64_t timeout_ms) {
    if (self == NULL || !self->initialized) {
        return ERA_MB_ERR;
    }
    return era_mailbox_pop_blocking(&self->inbox, out, timeout_ms);
}

EraMailboxStatus era_isolate_try_recv(EraIsolate *self, EraMsg *out) {
    if (self == NULL || !self->initialized) {
        return ERA_MB_ERR;
    }
    return era_mailbox_try_pop(&self->inbox, out);
}

EraMailboxStatus era_isolate_reply(EraIsolate *self, EraMsg *msg) {
    if (self == NULL || !self->initialized || self->reply_box == NULL) {
        return ERA_MB_ERR;
    }
    return era_mailbox_push(self->reply_box, msg);
}

void era_isolate_close(EraIsolate *iso) {
    if (iso == NULL || !iso->initialized) {
        return;
    }
    era_mailbox_close(&iso->inbox);
}

void era_isolate_destroy(EraIsolate *iso) {
    if (iso == NULL || !iso->initialized) {
        return;
    }
    era_mailbox_close(&iso->inbox);
    if (iso->thread_started && !iso->thread_joined) {
        (void)era_isolate_join(iso);
    }
    era_mailbox_destroy(&iso->inbox);
    era_gen_free(&iso->heap);
    memset(iso, 0, sizeof(*iso));
}

EraIsolateState era_isolate_state(EraIsolate *iso) {
    if (iso == NULL || !iso->initialized) {
        return ERA_ISOLATE_STOPPED;
    }
    return (EraIsolateState)atomic_load_explicit(&iso->state, memory_order_acquire);
}
