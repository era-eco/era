#ifndef ERA_ISOLATE_H
#define ERA_ISOLATE_H

#if defined(__cplusplus)
#error "era/isolate.h requires a C11 compiler (<stdatomic.h>)."
#endif

#include "era/gc_gen.h"

#include <stdatomic.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#if defined(__unix__) || defined(__APPLE__)
#define ERA_ISOLATE_POSIX 1
#include <pthread.h>
#else
#define ERA_ISOLATE_POSIX 0
#endif

/*
 * Phase P4 foundation: isolates and message passing.
 *
 * Each EraIsolate owns a private EraGenHeap (zero shared mutable GC state
 * across isolates) and an inbox EraMailbox. Small values are copied through
 * mailboxes; large immutable buffers move zero-copy via refcounted
 * EraSharedBuffer handles.
 *
 * Ownership rules:
 * - On successful era_mailbox_push / era_isolate_send / era_isolate_reply,
 *   payload ownership transfers to the mailbox and *msg is cleared.
 * - On failure (full, closed, OOM, invalid argument), *msg is left intact and
 *   the caller retains ownership (may retry or call era_msg_free).
 * - era_mailbox_destroy / era_isolate_destroy must be called only after no
 *   other thread can push to or pop from the mailbox (join worker threads
 *   first; era_isolate_destroy closes the inbox and joins if still running).
 */

/* --- Shared immutable refcounted byte buffer --- */

typedef void (*EraSharedBufDeleterFn)(uint8_t *data, size_t len, void *ctx);

typedef struct EraSharedBuffer {
    _Atomic uint64_t      refcount;
    size_t                len;
    uint8_t              *data;
    EraSharedBufDeleterFn deleter;     /* If non-NULL, called on final release instead of free(). */
    void                 *deleter_ctx;
    bool                  owns_data;   /* When deleter == NULL, free(data) on final release. */
} EraSharedBuffer;

/* Allocates a new owned buffer copying src (or zero-filling if src == NULL). */
EraSharedBuffer *era_shared_buf_create(const void *src, size_t len);

/*
 * Wraps an existing byte buffer in an EraSharedBuffer with refcount 1.
 * If deleter is non-NULL, deleter(data, len, deleter_ctx) is called when the
 * refcount reaches 0. If deleter is NULL, free(data) is called on release.
 * On allocation failure (NULL return), the caller retains ownership of data.
 */
EraSharedBuffer *era_shared_buf_wrap(
    uint8_t *data,
    size_t len,
    EraSharedBufDeleterFn deleter,
    void *deleter_ctx);

EraSharedBuffer *era_shared_buf_retain(EraSharedBuffer *buf);
void era_shared_buf_release(EraSharedBuffer *buf);
uint64_t era_shared_buf_refcount(EraSharedBuffer *buf);
const uint8_t *era_shared_buf_data(const EraSharedBuffer *buf);

/* --- Messages --- */

typedef enum EraMsgKind {
    ERA_MSG_I64        = 0,
    ERA_MSG_F64        = 1,
    ERA_MSG_BOOL       = 2,
    ERA_MSG_BYTES      = 3, /* Copied owned heap buffer */
    ERA_MSG_SHARED_BUF = 4, /* Zero-copy refcounted EraSharedBuffer */
    ERA_MSG_CLOSE      = 5
} EraMsgKind;

typedef struct EraMsgBytes {
    uint8_t *data;
    size_t   len;
} EraMsgBytes;

typedef struct EraMsg {
    EraMsgKind kind;
    uint32_t   tag; /* Optional caller-defined tag */
    union {
        int64_t          i64;
        double           f64;
        bool             b;
        EraMsgBytes      bytes;
        EraSharedBuffer *shared_buf;
    } as;
} EraMsg;

EraMsg era_msg_i64(int64_t value);
EraMsg era_msg_f64(double value);
EraMsg era_msg_bool(bool value);
EraMsg era_msg_close(void);
bool era_msg_bytes_copy(EraMsg *out, const void *src, size_t len);
EraMsg era_msg_shared_buf(EraSharedBuffer *buf, bool retain);
void era_msg_free(EraMsg *msg);

/* --- MPSC Mailbox --- */

typedef enum EraMailboxStatus {
    ERA_MB_OK      = 0,
    ERA_MB_EMPTY   = 1,
    ERA_MB_FULL    = 2,
    ERA_MB_CLOSED  = 3,
    ERA_MB_TIMEOUT = 4,
    ERA_MB_ERR     = 5
} EraMailboxStatus;

typedef struct EraMailboxNode {
    EraMsg                 msg;
    struct EraMailboxNode *next;
} EraMailboxNode;

typedef struct EraMailbox {
#if ERA_ISOLATE_POSIX
    pthread_mutex_t  mutex;
    pthread_cond_t   not_empty;
#endif
    /* Bounded ring storage (used when capacity > 0). */
    EraMsg          *ring;
    size_t           ring_head;
    size_t           ring_tail;
    /* Unbounded FIFO storage (used when capacity == 0). */
    EraMailboxNode  *list_head;
    EraMailboxNode  *list_tail;
    size_t           count;
    size_t           capacity;    /* 0 = unbounded */
    bool             closed;
    bool             initialized;
} EraMailbox;

/* capacity == 0 creates an unbounded mailbox; capacity > 0 creates a bounded ring. */
bool era_mailbox_init(EraMailbox *mb, size_t capacity);
void era_mailbox_destroy(EraMailbox *mb);
EraMailboxStatus era_mailbox_push(EraMailbox *mb, EraMsg *msg);
EraMailboxStatus era_mailbox_try_pop(EraMailbox *mb, EraMsg *out);
/*
 * timeout_ms < 0  : wait indefinitely until a message arrives or mailbox closes.
 * timeout_ms == 0 : non-blocking; returns ERA_MB_TIMEOUT if empty and open.
 * timeout_ms > 0  : wait up to timeout_ms milliseconds.
 */
EraMailboxStatus era_mailbox_pop_blocking(EraMailbox *mb, EraMsg *out, int64_t timeout_ms);
void era_mailbox_close(EraMailbox *mb);
bool era_mailbox_is_closed(EraMailbox *mb);
size_t era_mailbox_pending(EraMailbox *mb);

/* --- Isolate --- */

typedef enum EraIsolateState {
    ERA_ISOLATE_CREATED = 0,
    ERA_ISOLATE_RUNNING = 1,
    ERA_ISOLATE_STOPPED = 2
} EraIsolateState;

typedef struct EraIsolate EraIsolate;

typedef void (*EraIsolateEntryFn)(EraIsolate *self, void *arg);

typedef struct EraIsolateConfig {
    uint64_t     id;              /* 0 = auto-assign monotonic non-zero ID */
    size_t       inbox_capacity;  /* 0 = unbounded */
    EraMailbox  *reply_box;       /* Optional borrowed mailbox pointer */
    EraGenConfig heap_config;     /* Used when use_heap_config is true */
    bool         use_heap_config;
} EraIsolateConfig;

struct EraIsolate {
    uint64_t          id;
    EraGenHeap        heap;         /* Private per-isolate generational GC heap */
    EraMailbox        inbox;        /* Private inbound MPSC mailbox */
    EraMailbox       *reply_box;    /* Optional borrowed reply mailbox */
    _Atomic int       state;        /* EraIsolateState */
    EraIsolateEntryFn entry;
    void             *entry_arg;
#if ERA_ISOLATE_POSIX
    pthread_t         thread;
#endif
    bool              thread_started;
    bool              thread_joined;
    bool              initialized;
};

EraIsolateConfig era_isolate_config_default(void);
bool era_isolate_init(EraIsolate *iso, const EraIsolateConfig *config);
bool era_isolate_spawn(EraIsolate *iso, EraIsolateEntryFn entry, void *arg);
bool era_isolate_join(EraIsolate *iso);
EraMailboxStatus era_isolate_send(EraIsolate *target, EraMsg *msg);
EraMailboxStatus era_isolate_recv(EraIsolate *self, EraMsg *out, int64_t timeout_ms);
EraMailboxStatus era_isolate_try_recv(EraIsolate *self, EraMsg *out);
EraMailboxStatus era_isolate_reply(EraIsolate *self, EraMsg *msg);
void era_isolate_close(EraIsolate *iso);
void era_isolate_destroy(EraIsolate *iso);
EraIsolateState era_isolate_state(EraIsolate *iso);

#endif /* ERA_ISOLATE_H */
