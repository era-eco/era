#include "era/erab.h"

#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static void run_validate_buffer(const uint8_t *buf, size_t len) {
    EraLoaderLimits limits = era_loader_limits_default();
    EraErabModule mod;
    era_erab_module_init(&mod);

    char err_buf[256];
    err_buf[0] = '\0';

    if (era_erab_deserialize(buf, len, &limits, &mod, err_buf, sizeof(err_buf))) {
        EraValidationResult val;
        era_validation_result_init(&val);
        (void)era_erab_validate(&mod, &limits, &val);
        era_validation_result_free(&val);
        era_erab_module_free(&mod);
    }
}

static void run_validate_file(const char *path) {
    EraLoaderLimits limits = era_loader_limits_default();
    EraErabModule mod;
    era_erab_module_init(&mod);

    char err_buf[256];
    err_buf[0] = '\0';

    if (era_erab_read_file(path, &limits, &mod, err_buf, sizeof(err_buf))) {
        EraValidationResult val;
        era_validation_result_init(&val);
        (void)era_erab_validate(&mod, &limits, &val);
        era_validation_result_free(&val);
        era_erab_module_free(&mod);
    }
}

#if defined(ERA_AFL_PERSISTENT) && defined(__AFL_FUZZ_INIT) && defined(__AFL_LOOP)
__AFL_FUZZ_INIT();

int main(int argc, char **argv) {
    if (argc == 2 && strcmp(argv[1], "--mode") == 0) {
        puts("persistent");
        return 0;
    }
    if (argc >= 2) {
        for (int i = 1; i < argc; i++) {
            run_validate_file(argv[i]);
        }
        return 0;
    }

#ifdef __AFL_INIT
    __AFL_INIT();
#endif

    unsigned char *buf = __AFL_FUZZ_TESTCASE_BUF;
    while (__AFL_LOOP(10000)) {
        int len = __AFL_FUZZ_TESTCASE_LEN;
        if (len < 0) {
            continue;
        }
        run_validate_buffer((const uint8_t *)buf, (size_t)len);
    }
    return 0;
}
#else
int main(int argc, char **argv) {
    if (argc == 2 && strcmp(argv[1], "--mode") == 0) {
        puts("file");
        return 0;
    }
    if (argc < 2) {
        fprintf(stderr, "usage: fuzz_validate <file.erab> [...]\n");
        return 2;
    }
    for (int i = 1; i < argc; i++) {
        run_validate_file(argv[i]);
    }
    (void)run_validate_buffer;
    return 0;
}
#endif
