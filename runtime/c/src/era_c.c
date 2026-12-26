#include "era/erab.h"
#include "era/vm.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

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

int main(int argc, char **argv) {
    if (argc < 3) {
        print_error_line("usage: era-c <validate|dump|run> [options] <file.erab>");
        return 1;
    }

    const char *cmd = argv[1];
    bool is_validate = (strcmp(cmd, "validate") == 0);
    bool is_dump = (strcmp(cmd, "dump") == 0);
    bool is_run = (strcmp(cmd, "run") == 0);

    if (!is_validate && !is_dump && !is_run) {
        print_error_line("unknown command (expected 'validate', 'dump', or 'run')");
        return 1;
    }

    EraVmOptions vm_opts = era_vm_options_default();
    const char *path = NULL;
    if (is_run) {
        for (int i = 2; i < argc; i++) {
            if (strcmp(argv[i], "--gc-stress") == 0) {
                vm_opts.gc_stress = true;
            } else if (strcmp(argv[i], "--verify-heap") == 0) {
                vm_opts.verify_heap = true;
            } else if (strcmp(argv[i], "--max-steps") == 0 && i + 1 < argc) {
                vm_opts.max_steps = (uint64_t)strtoull(argv[++i], NULL, 10);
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
        EraVmResult res;
        bool ok = era_vm_execute(&mod, &vm_opts, &res);
        era_erab_module_free(&mod);
        if (!ok) {
            print_error_line(res.error_message);
            return 1;
        }
        return res.exit_code;
    }

    era_erab_module_free(&mod);
    return 0;
}
