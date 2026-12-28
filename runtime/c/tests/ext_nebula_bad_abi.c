/*
 * Independent native Nebula shared library declaring an incompatible ABI major
 * version to test dynamic loader ABI mismatch rejection.
 */

#include "era/era_nebula.h"

#if defined(__GNUC__) || defined(__clang__)
#define ERA_EXPORT __attribute__((visibility("default")))
#else
#define ERA_EXPORT
#endif

static const EraNebulaDescriptor kBadAbiDescriptor = {
    "ext.bad_abi",
    "99.0.0",
    99u,
    0u,
    NULL,
    NULL,
    NULL,
    0u
};

ERA_EXPORT const EraNebulaDescriptor *era_nebula_entry(void) {
    return &kBadAbiDescriptor;
}
