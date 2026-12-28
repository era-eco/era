#include "era/erab.h"
#include "era/era_nebula.h"
#include "era/gc_gen.h"
#include "era/vm.h"
#ifdef ERA_NUMPY_OPENBLAS
#include "num_numpy.h"
#endif

#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define ERA_CLI_MAX_NEBULA_LIBS 64u

typedef struct NebulaLibArg {
    const char *id;
    size_t      id_len;
    const char *path;
} NebulaLibArg;

static bool parse_size_bytes(const char *s, size_t *out_bytes) {
    if (s == NULL || s[0] == '\0' || out_bytes == NULL) {
        return false;
    }
    if (s[0] == '-' || s[0] == '+') {
        return false;
    }
    errno = 0;
    char *end = NULL;
    unsigned long long val = strtoull(s, &end, 10);
    if (errno == ERANGE || end == s || val == 0ULL) {
        return false;
    }
    size_t mult = 1u;
    if (*end != '\0') {
        char u = *end++;
        if (u == 'k' || u == 'K') {
            mult = 1024u;
        } else if (u == 'm' || u == 'M') {
            mult = 1024u * 1024u;
        } else if (u == 'g' || u == 'G') {
            mult = 1024u * 1024u * 1024u;
        } else if (u == 'b' || u == 'B') {
            mult = 1u;
        } else {
            return false;
        }
        if (*end == 'b' || *end == 'B') {
            if (u == 'b' || u == 'B') {
                return false;
            }
            end++;
        }
        if (*end != '\0') {
            return false;
        }
    }
    if (val > (unsigned long long)(SIZE_MAX / mult)) {
        return false;
    }
    *out_bytes = (size_t)val * mult;
    return true;
}

static void print_error_line(const char *msg) {
    if (msg == NULL || msg[0] == '\0') {
        fputs("error: invalid .erab file\n", stderr);
        return;
    }
    fputs("error: ", stderr);
    for (const char *p = msg; *p != '\0'; p++) {
        if (*p == '\r' || *p == '\n') {
            fputc(' ', stderr);
        } else {
            fputc((unsigned char)*p, stderr);
        }
    }
    fputc('\n', stderr);
}

static bool load_and_validate(const char *path, EraErabModule *mod, char *err_buf, size_t err_cap) {
    EraLoaderLimits limits = era_loader_limits_default();
    if (!era_erab_read_file(path, &limits, mod, err_buf, err_cap)) {
        return false;
    }

    EraValidationResult val;
    era_validation_result_init(&val);
    bool ok = era_erab_validate(mod, &limits, &val);
    if (!ok) {
        if (val.count > 0u) {
            snprintf(err_buf, err_cap, "[%s] %s", val.diagnostics[0].code, val.diagnostics[0].message);
        } else {
            snprintf(err_buf, err_cap, "Validation failed.");
        }
        era_validation_result_free(&val);
        era_erab_module_free(mod);
        return false;
    }

    era_validation_result_free(&val);
    return true;
}

typedef struct BenchRoots {
    EraGenObj *survivor;
    EraGenObj *container;
} BenchRoots;

static void scan_bench_roots(EraGenVisitSlotFn visit, void *visit_ctx, void *scanner_ctx) {
    BenchRoots *r = (BenchRoots *)scanner_ctx;
    if (r->survivor != NULL) visit(&r->survivor, visit_ctx);
    if (r->container != NULL) visit(&r->container, visit_ctx);
}

static int run_gc_bench(int argc, char **argv) {
    EraGenConfig cfg = era_gen_config_default();
    unsigned long iters = 200000ul;
    bool print_stats = true;

    for (int i = 2; i < argc; i++) {
        if (strncmp(argv[i], "--gc-nursery=", 13) == 0) {
            size_t parsed = 0u;
            if (!parse_size_bytes(argv[i] + 13, &parsed)) {
                print_error_line("invalid value for --gc-nursery");
                return 1;
            }
            cfg.nursery_bytes = parsed;
            if (cfg.nursery_bytes < cfg.min_nursery_bytes) {
                cfg.min_nursery_bytes = cfg.nursery_bytes;
            }
            if (cfg.nursery_bytes > cfg.max_nursery_bytes) {
                cfg.max_nursery_bytes = cfg.nursery_bytes;
            }
        } else if (strcmp(argv[i], "--gc-adaptive=off") == 0) {
            cfg.adaptive_enabled = false;
        } else if (strcmp(argv[i], "--gc-adaptive=on") == 0) {
            cfg.adaptive_enabled = true;
        } else if (strcmp(argv[i], "--gc-stress") == 0) {
            cfg.stress_mode = true;
        } else if (strcmp(argv[i], "--gc-stats") == 0) {
            print_stats = true;
        } else if (strncmp(argv[i], "--iters=", 8) == 0) {
            iters = strtoul(argv[i] + 8, NULL, 10);
        } else {
            print_error_line("unexpected argument to 'era-c gc-bench'");
            return 1;
        }
    }

    EraGenHeap heap;
    if (!era_gen_init(&heap, &cfg)) {
        print_error_line("failed to initialize generational heap");
        return 1;
    }

    BenchRoots roots = { NULL, NULL };
    roots.container = era_gen_alloc(&heap, 1u, 1u, 16u, scan_bench_roots, &roots);
    if (roots.container == NULL) {
        era_gen_free(&heap);
        print_error_line("out of memory in gc-bench");
        return 1;
    }

    for (unsigned long i = 0; i < iters; i++) {
        EraGenObj *tmp = era_gen_alloc(&heap, 2u, 0u, 32u, scan_bench_roots, &roots);
        if (tmp == NULL) {
            era_gen_free(&heap);
            print_error_line("out of memory during gc-bench loop");
            return 1;
        }
        if ((i % 1024ul) == 0ul) {
            roots.survivor = tmp;
            era_gen_set_ref(&heap, roots.container, 0u, tmp);
        }
    }

    char verify_err[128];
    if (!era_gen_verify(&heap, verify_err, sizeof(verify_err))) {
        era_gen_free(&heap);
        print_error_line(verify_err);
        return 1;
    }
    if (print_stats) {
        era_gen_print_stats(&heap, stdout);
    }
    era_gen_free(&heap);
    return 0;
}

int main(int argc, char **argv) {
    if (argc < 2) {
        print_error_line("usage: era-c <validate|dump|run|gc-bench> [options] <file.erab>");
        return 1;
    }

    const char *cmd = argv[1];
    if (strcmp(cmd, "gc-bench") == 0) {
        return run_gc_bench(argc, argv);
    }

    if (argc < 3) {
        print_error_line("usage: era-c <validate|dump|run|gc-bench> [options] <file.erab>");
        return 1;
    }

    bool is_validate = (strcmp(cmd, "validate") == 0);
    bool is_dump = (strcmp(cmd, "dump") == 0);
    bool is_run = (strcmp(cmd, "run") == 0);

    if (!is_validate && !is_dump && !is_run) {
        print_error_line("unknown command (expected 'validate', 'dump', 'run', or 'gc-bench')");
        return 1;
    }

    EraVmOptions vm_opts = era_vm_options_default();
    NebulaLibArg nebula_libs[ERA_CLI_MAX_NEBULA_LIBS];
    size_t nebula_lib_count = 0u;
    const char *path = NULL;
    if (is_run) {
        for (int i = 2; i < argc; i++) {
            if (strcmp(argv[i], "--gc-stress") == 0) {
                vm_opts.gc_stress = true;
            } else if (strcmp(argv[i], "--verify-heap") == 0) {
                vm_opts.verify_heap = true;
            } else if (strcmp(argv[i], "--gc-stats") == 0) {
                vm_opts.gc_stats = true;
            } else if (strcmp(argv[i], "--gc-gen") == 0) {
                /* Generational GC is always active; accepted as a compatibility flag. */
            } else if (strncmp(argv[i], "--gc-nursery=", 13) == 0) {
                size_t parsed = 0u;
                if (!parse_size_bytes(argv[i] + 13, &parsed)) {
                    print_error_line("invalid value for --gc-nursery");
                    return 1;
                }
                vm_opts.gc_nursery_bytes = parsed;
            } else if (strcmp(argv[i], "--gc-adaptive=on") == 0) {
                vm_opts.gc_adaptive_set = true;
                vm_opts.gc_adaptive = true;
            } else if (strcmp(argv[i], "--gc-adaptive=off") == 0) {
                vm_opts.gc_adaptive_set = true;
                vm_opts.gc_adaptive = false;
            } else if (strncmp(argv[i], "--gc-adaptive=", 14) == 0) {
                print_error_line("invalid value for --gc-adaptive (expected 'on' or 'off')");
                return 1;
            } else if (strncmp(argv[i], "--source-dir=", 13) == 0) {
                if (argv[i][13] == '\0') {
                    print_error_line("invalid empty value for --source-dir");
                    return 1;
                }
                vm_opts.source_search_dir = argv[i] + 13;
            } else if (strncmp(argv[i], "--nebula-lib=", 13) == 0) {
                const char *spec = argv[i] + 13;
                const char *eq = strchr(spec, '=');
                if (eq == NULL || eq == spec || eq[1] == '\0') {
                    print_error_line("invalid value for --nebula-lib (expected '<id>=<path>')");
                    return 1;
                }
                if (nebula_lib_count >= ERA_CLI_MAX_NEBULA_LIBS) {
                    print_error_line("too many --nebula-lib arguments (limit 64)");
                    return 1;
                }
                nebula_libs[nebula_lib_count].id = spec;
                nebula_libs[nebula_lib_count].id_len = (size_t)(eq - spec);
                nebula_libs[nebula_lib_count].path = eq + 1;
                nebula_lib_count++;
            } else if (strcmp(argv[i], "--max-steps") == 0 && i + 1 < argc) {
                vm_opts.max_steps = (uint64_t)strtoull(argv[++i], NULL, 10);
            } else if (strncmp(argv[i], "--max-steps=", 12) == 0) {
                vm_opts.max_steps = (uint64_t)strtoull(argv[i] + 12, NULL, 10);
            } else if (path == NULL) {
                path = argv[i];
            } else {
                print_error_line("unexpected argument to 'era-c run'");
                return 1;
            }
        }
        if (path == NULL) {
            print_error_line("missing .erab file for 'era-c run'");
            return 1;
        }
    } else {
        if (argc != 3) {
            print_error_line("usage: era-c <validate|dump> <file.erab>");
            return 1;
        }
        path = argv[2];
    }

    EraErabModule mod;
    era_erab_module_init(&mod);
    char err_buf[512];
    err_buf[0] = '\0';

    if (!load_and_validate(path, &mod, err_buf, sizeof(err_buf))) {
        print_error_line(err_buf);
        return 1;
    }

    if (is_dump) {
        if (!era_erab_dump(&mod, stdout) || fflush(stdout) != 0) {
            era_erab_module_free(&mod);
            print_error_line("failed to write dump output");
            return 1;
        }
    } else if (is_run) {
        EraNebulaHost *nebula_host = NULL;
        bool need_nebula_host = (nebula_lib_count > 0u);
#ifdef ERA_NUMPY_OPENBLAS
        need_nebula_host = true;
#endif
        if (need_nebula_host) {
            nebula_host = era_nebula_host_create(NULL);
            if (nebula_host == NULL) {
                era_erab_module_free(&mod);
                print_error_line("failed to create Nebula host");
                return 1;
            }
            for (size_t i = 0u; i < nebula_lib_count; i++) {
                char id_buf[256];
                if (nebula_libs[i].id_len >= sizeof(id_buf)) {
                    print_error_line("Nebula id in --nebula-lib is too long");
                    era_nebula_host_destroy(nebula_host);
                    era_erab_module_free(&mod);
                    return 1;
                }
                memcpy(id_buf, nebula_libs[i].id, nebula_libs[i].id_len);
                id_buf[nebula_libs[i].id_len] = '\0';
                EraNebulaStatus load_st = era_nebula_load_library(nebula_host, id_buf, nebula_libs[i].path);
                if (load_st != ERA_NEBULA_OK) {
                    const char *load_err = era_nebula_last_error(nebula_host);
                    print_error_line((load_err != NULL && load_err[0] != '\0') ? load_err : era_nebula_status_str(load_st));
                    era_nebula_host_destroy(nebula_host);
                    era_erab_module_free(&mod);
                    return 1;
                }
            }
#ifdef ERA_NUMPY_OPENBLAS
            if (!era_nebula_available(nebula_host, "num.numpy")) {
                EraNebulaStatus reg_status = era_nebula_register(nebula_host, era_nebula_entry());
                if (reg_status != ERA_NEBULA_OK) {
                    const char *reg_err = era_nebula_last_error(nebula_host);
                    print_error_line((reg_err != NULL && reg_err[0] != '\0') ? reg_err : era_nebula_status_str(reg_status));
                    era_nebula_host_destroy(nebula_host);
                    era_erab_module_free(&mod);
                    return 1;
                }
            }
#endif
            vm_opts.nebula_host = nebula_host;
        }
        EraVmResult res;
        bool ok = era_vm_execute(&mod, &vm_opts, &res);
        if (nebula_host != NULL) {
            era_nebula_host_destroy(nebula_host);
        }
        era_erab_module_free(&mod);
        if (!ok) {
            if (res.has_source_location) {
                fprintf(stderr, "era: runtime error %s\n", res.error_message);
            } else if (res.is_uncaught_exception) {
                fprintf(stderr, "era: %s\n", res.error_message);
            } else {
                fprintf(stderr, "era: runtime error: %s\n", res.error_message);
            }
            return 1;
        }
        return res.exit_code;
    }

    era_erab_module_free(&mod);
    return 0;
}
