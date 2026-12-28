#ifndef ERA_NUM_NUMPY_H
#define ERA_NUM_NUMPY_H

#include "era/era_nebula.h"

#if defined(__GNUC__) || defined(__clang__)
#define ERA_NUMPY_EXPORT __attribute__((visibility("default")))
#else
#define ERA_NUMPY_EXPORT
#endif

ERA_NUMPY_EXPORT const EraNebulaDescriptor *era_nebula_entry(void);

#endif
