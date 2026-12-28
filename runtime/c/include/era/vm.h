#ifndef ERA_VM_H
#define ERA_VM_H

#include "era/era_nebula.h"
#include "era/erab.h"
#include "era/gc_gen.h"

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>

#ifdef __cplusplus
extern "C" {
#endif

#define ERA_VM_DEFAULT_MAX_STEPS    10000000ULL
#define ERA_VM_MAX_STACK_DEPTH      1024u

typedef struct EraVmOptions {
    uint64_t max_steps;
    size_t   max_heap_bytes;
    size_t   gc_nursery_bytes;
    bool     gc_adaptive_set;
    bool     gc_adaptive;
    bool     gc_stress;
    bool     verify_heap;
    bool     gc_stats;
    FILE    *stdout_file;
    FILE    *stderr_file;
    int            argc;
    char         **argv;
    EraNebulaHost *nebula_host;
    const char    *source_search_dir;
} EraVmOptions;

typedef struct EraVmResult {
    bool     ok;
    bool     exited_explicitly;
    int      exit_code;
    uint64_t steps_executed;
    bool     has_source_location;
    bool     is_uncaught_exception;
    char     error_message[4096];
} EraVmResult;

EraVmOptions era_vm_options_default(void);
bool era_vm_execute(const EraErabModule *module, const EraVmOptions *options, EraVmResult *out_result);

#ifdef __cplusplus
}
#endif

#endif /* ERA_VM_H */
