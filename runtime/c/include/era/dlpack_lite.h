#ifndef ERA_DLPACK_LITE_H
#define ERA_DLPACK_LITE_H

/*
 * Self-contained, minimal ABI-compatible subset of the DLPack C ABI (pure C11,
 * zero third-party dependencies).
 *
 * Field order, integer widths, and struct layout match the standard DLPack
 * DLDevice, DLDataType, DLTensor, and DLManagedTensor definitions so native
 * Nebulae can pass tensors zero-copy to/from external libraries.
 */

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define ERA_DL_MAX_NDIM   32
#define ERA_DL_MAX_LANES  1024u

typedef enum EraDLDeviceType {
    ERA_DL_CPU          = 1,
    ERA_DL_CUDA         = 2,
    ERA_DL_CUDA_HOST    = 3,
    ERA_DL_OPENCL       = 4,
    ERA_DL_VULKAN       = 7,
    ERA_DL_METAL        = 8,
    ERA_DL_VPI          = 9,
    ERA_DL_ROCM         = 10,
    ERA_DL_ROCM_HOST    = 11,
    ERA_DL_EXT_DEV      = 12,
    ERA_DL_CUDA_MANAGED = 13,
    ERA_DL_ONEAPI       = 14,
    ERA_DL_WEBGPU       = 15,
    ERA_DL_HEXAGON      = 16
} EraDLDeviceType;

typedef struct EraDLDevice {
    int32_t device_type; /* EraDLDeviceType */
    int32_t device_id;
} EraDLDevice;

typedef enum EraDLDataTypeCode {
    ERA_DL_INT           = 0u,
    ERA_DL_UINT          = 1u,
    ERA_DL_FLOAT         = 2u,
    ERA_DL_OPAQUE_HANDLE = 3u,
    ERA_DL_BFLOAT        = 4u,
    ERA_DL_COMPLEX       = 5u,
    ERA_DL_BOOL          = 6u
} EraDLDataTypeCode;

typedef struct EraDLDataType {
    uint8_t  code;  /* EraDLDataTypeCode */
    uint8_t  bits;
    uint16_t lanes;
} EraDLDataType;

typedef struct EraDLTensor {
    void         *data;
    EraDLDevice   device;
    int32_t       ndim;
    EraDLDataType dtype;
    int64_t      *shape;
    int64_t      *strides;
    uint64_t      byte_offset;
} EraDLTensor;

typedef struct EraDLManagedTensor EraDLManagedTensor;

struct EraDLManagedTensor {
    EraDLTensor dl_tensor;
    void       *manager_ctx;
    void      (*deleter)(EraDLManagedTensor *self);
};

typedef enum EraDLStatus {
    ERA_DL_OK                 = 0,
    ERA_DL_ERR_NULL           = 1,
    ERA_DL_ERR_NDIM           = 2,
    ERA_DL_ERR_SHAPE          = 3,
    ERA_DL_ERR_DTYPE          = 4,
    ERA_DL_ERR_STRIDES        = 5,
    ERA_DL_ERR_OFFSET         = 6,
    ERA_DL_ERR_OVERFLOW       = 7,
    ERA_DL_ERR_NON_CONTIGUOUS = 8
} EraDLStatus;

static inline const char *era_dl_status_str(EraDLStatus status) {
    switch (status) {
        case ERA_DL_OK:                 return "ok";
        case ERA_DL_ERR_NULL:           return "null pointer";
        case ERA_DL_ERR_NDIM:           return "ndim out of bounds";
        case ERA_DL_ERR_SHAPE:          return "invalid shape";
        case ERA_DL_ERR_DTYPE:          return "invalid dtype";
        case ERA_DL_ERR_STRIDES:        return "invalid strides";
        case ERA_DL_ERR_OFFSET:         return "invalid byte_offset";
        case ERA_DL_ERR_OVERFLOW:       return "size overflow";
        case ERA_DL_ERR_NON_CONTIGUOUS: return "tensor is not C-contiguous";
    }
    return "unknown dlpack error";
}

static inline EraDLDataType era_dl_dtype_make(uint8_t code, uint8_t bits, uint16_t lanes) {
    EraDLDataType dt;
    dt.code = code;
    dt.bits = bits;
    dt.lanes = lanes;
    return dt;
}

static inline bool era_dl_dtype_bytes(EraDLDataType dtype, size_t *out_bytes) {
    if (out_bytes == NULL) {
        return false;
    }
    if (dtype.code > (uint8_t)ERA_DL_BOOL) {
        return false;
    }
    if (dtype.bits == 0u || dtype.lanes == 0u || dtype.lanes > ERA_DL_MAX_LANES) {
        return false;
    }
    /* Max product: 255 * 1024 = 261,120 bits (32,640 bytes), safe in size_t. */
    size_t total_bits = (size_t)dtype.bits * (size_t)dtype.lanes;
    if ((total_bits % 8u) != 0u) {
        return false;
    }
    *out_bytes = total_bits / 8u;
    return true;
}

static inline EraDLStatus era_dl_tensor_element_count(const EraDLTensor *tensor, size_t *out_count) {
    if (tensor == NULL || out_count == NULL) {
        return ERA_DL_ERR_NULL;
    }
    if (tensor->ndim < 0 || tensor->ndim > ERA_DL_MAX_NDIM) {
        return ERA_DL_ERR_NDIM;
    }
    if (tensor->ndim == 0) {
        *out_count = 1u;
        return ERA_DL_OK;
    }
    if (tensor->shape == NULL) {
        return ERA_DL_ERR_NULL;
    }

    size_t count = 1u;
    bool has_zero = false;
    for (int32_t i = 0; i < tensor->ndim; i++) {
        int64_t dim = tensor->shape[i];
        if (dim < 0) {
            return ERA_DL_ERR_SHAPE;
        }
        if (dim == 0) {
            has_zero = true;
            continue;
        }
#if SIZE_MAX < UINT64_MAX
        if ((uint64_t)dim > (uint64_t)SIZE_MAX) {
            return ERA_DL_ERR_OVERFLOW;
        }
#endif
        size_t d = (size_t)dim;
        if (!has_zero) {
            if (count > SIZE_MAX / d) {
                return ERA_DL_ERR_OVERFLOW;
            }
            count *= d;
        }
    }

    *out_count = has_zero ? 0u : count;
    return ERA_DL_OK;
}

static inline EraDLStatus era_dl_tensor_contiguous_bytes(const EraDLTensor *tensor, size_t *out_bytes) {
    if (tensor == NULL || out_bytes == NULL) {
        return ERA_DL_ERR_NULL;
    }
    size_t elem_bytes = 0u;
    if (!era_dl_dtype_bytes(tensor->dtype, &elem_bytes)) {
        return ERA_DL_ERR_DTYPE;
    }
    size_t elem_count = 0u;
    EraDLStatus st = era_dl_tensor_element_count(tensor, &elem_count);
    if (st != ERA_DL_OK) {
        return st;
    }
    if (elem_count > 0u && elem_count > SIZE_MAX / elem_bytes) {
        return ERA_DL_ERR_OVERFLOW;
    }
    *out_bytes = elem_count * elem_bytes;
    return ERA_DL_OK;
}

static inline EraDLStatus era_dl_tensor_validate(const EraDLTensor *tensor, bool require_contiguous) {
    if (tensor == NULL) {
        return ERA_DL_ERR_NULL;
    }
    if (tensor->ndim < 0 || tensor->ndim > ERA_DL_MAX_NDIM) {
        return ERA_DL_ERR_NDIM;
    }

    size_t elem_bytes = 0u;
    if (!era_dl_dtype_bytes(tensor->dtype, &elem_bytes)) {
        return ERA_DL_ERR_DTYPE;
    }

    size_t elem_count = 0u;
    EraDLStatus st = era_dl_tensor_element_count(tensor, &elem_count);
    if (st != ERA_DL_OK) {
        return st;
    }

    if (elem_count > SIZE_MAX / elem_bytes) {
        return ERA_DL_ERR_OVERFLOW;
    }
    size_t payload_bytes = elem_count * elem_bytes;

    if (elem_count > 0u && tensor->data == NULL) {
        return ERA_DL_ERR_NULL;
    }
    if (tensor->data == NULL && tensor->byte_offset != 0u) {
        return ERA_DL_ERR_OFFSET;
    }

#if SIZE_MAX < UINT64_MAX
    if (tensor->byte_offset > (uint64_t)SIZE_MAX) {
        return ERA_DL_ERR_OVERFLOW;
    }
#endif
    size_t byte_off = (size_t)tensor->byte_offset;
    if (byte_off > SIZE_MAX - payload_bytes) {
        return ERA_DL_ERR_OVERFLOW;
    }

    if (tensor->strides != NULL) {
        for (int32_t i = 0; i < tensor->ndim; i++) {
            if (tensor->strides[i] < 0) {
                return ERA_DL_ERR_STRIDES;
            }
        }
        if (require_contiguous && tensor->ndim > 0 && elem_count > 0u) {
            size_t expected_stride = 1u;
            for (int32_t i = tensor->ndim - 1; i >= 0; i--) {
                int64_t dim = tensor->shape[i];
                if (dim > 1) {
#if SIZE_MAX < UINT64_MAX
                    if ((uint64_t)tensor->strides[i] > (uint64_t)SIZE_MAX) {
                        return ERA_DL_ERR_NON_CONTIGUOUS;
                    }
#endif
                    if ((size_t)tensor->strides[i] != expected_stride) {
                        return ERA_DL_ERR_NON_CONTIGUOUS;
                    }
                    size_t d = (size_t)dim;
                    if (expected_stride > SIZE_MAX / d) {
                        return ERA_DL_ERR_OVERFLOW;
                    }
                    expected_stride *= d;
                }
            }
        }
    }

    return ERA_DL_OK;
}

static inline void era_dl_managed_tensor_release(EraDLManagedTensor **slot) {
    if (slot == NULL || *slot == NULL) {
        return;
    }
    EraDLManagedTensor *managed = *slot;
    *slot = NULL;
    if (managed->deleter != NULL) {
        managed->deleter(managed);
    }
}

#ifdef __cplusplus
}
#endif

#endif /* ERA_DLPACK_LITE_H */
