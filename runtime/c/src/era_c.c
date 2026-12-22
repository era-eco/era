#include "era/erab.h"

#include <stdio.h>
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
    if (argc != 3) {
        print_error_line("usage: era-c <validate|dump> <file.erab>");
        return 1;
    }

    const char *cmd = argv[1];
    const char *path = argv[2];
    bool is_validate = (strcmp(cmd, "validate") == 0);
    bool is_dump = (strcmp(cmd, "dump") == 0);

    if (!is_validate && !is_dump) {
        print_error_line("unknown command (expected 'validate' or 'dump')");
        return 1;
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
    }

    era_erab_module_free(&mod);
    return 0;
}
