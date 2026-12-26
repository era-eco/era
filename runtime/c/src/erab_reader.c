#include "era/erab.h"
#include "erab_limits.h"

#include <inttypes.h>
#include <limits.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

_Static_assert(sizeof(double) == 8, "IEEE-754 64-bit double required");
_Static_assert(sizeof(float) == 4, "IEEE-754 32-bit float required");

static void set_error(char *err_buf, size_t err_cap, const char *fmt, ...) {
    if (err_buf == NULL || err_cap == 0u) {
        return;
    }
    va_list args;
    va_start(args, fmt);
    vsnprintf(err_buf, err_cap, fmt, args);
    va_end(args);
    err_buf[err_cap - 1u] = '\0';
}

EraLoaderLimits era_loader_limits_default(void) {
    EraLoaderLimits lim;
    lim.max_file_bytes             = ERA_LIMIT_DEFAULT_MAX_FILE_BYTES;
    lim.max_symbols                = ERA_LIMIT_DEFAULT_MAX_SYMBOLS;
    lim.max_symbol_bytes           = ERA_LIMIT_DEFAULT_MAX_SYMBOL_BYTES;
    lim.max_constants              = ERA_LIMIT_DEFAULT_MAX_CONSTANTS;
    lim.max_functions              = ERA_LIMIT_DEFAULT_MAX_FUNCTIONS;
    lim.max_instructions           = ERA_LIMIT_DEFAULT_MAX_INSTRUCTIONS;
    lim.max_registers_per_function = ERA_LIMIT_DEFAULT_MAX_REGISTERS_PER_FUNCTION;
    lim.max_source_files           = ERA_LIMIT_DEFAULT_MAX_SOURCE_FILES;
    lim.max_line_entries           = ERA_LIMIT_DEFAULT_MAX_LINE_ENTRIES;
    return lim;
}

bool era_loader_limits_valid(const EraLoaderLimits *limits, char *err_buf, size_t err_cap) {
    if (limits == NULL) {
        set_error(err_buf, err_cap, "LoaderLimits pointer is null.");
        return false;
    }
    if (limits->max_file_bytes == 0u || limits->max_file_bytes > ERA_LIMIT_MAX_FILE_BYTES_UPPER) {
        set_error(err_buf, err_cap, "MaxFileBytes must be between 1 and 16777216.");
        return false;
    }
    if (limits->max_symbols > (uint32_t)INT32_MAX) {
        set_error(err_buf, err_cap, "MaxSymbols exceeds Int32.MaxValue.");
        return false;
    }
    if (limits->max_symbol_bytes > ERA_LIMIT_MAX_SYMBOL_BYTES_UPPER) {
        set_error(err_buf, err_cap, "MaxSymbolBytes must be between 0 and 16777216.");
        return false;
    }
    if (limits->max_constants > ERA_LIMIT_MAX_CONSTANTS_UPPER) {
        set_error(err_buf, err_cap, "MaxConstants must be between 0 and 65536.");
        return false;
    }
    if (limits->max_functions > ERA_LIMIT_MAX_FUNCTIONS_UPPER) {
        set_error(err_buf, err_cap, "MaxFunctions must be between 0 and 65536.");
        return false;
    }
    if (limits->max_instructions > (uint32_t)INT32_MAX) {
        set_error(err_buf, err_cap, "MaxInstructions exceeds Int32.MaxValue.");
        return false;
    }
    if (limits->max_registers_per_function > ERA_LIMIT_MAX_REGISTERS_UPPER) {
        set_error(err_buf, err_cap, "MaxRegistersPerFunction must be between 0 and 65535.");
        return false;
    }
    if (limits->max_source_files > ERA_LIMIT_MAX_SOURCE_FILES_UPPER) {
        set_error(err_buf, err_cap, "MaxSourceFiles must be between 0 and 65536.");
        return false;
    }
    if (limits->max_line_entries > (uint32_t)INT32_MAX) {
        set_error(err_buf, err_cap, "MaxLineEntries exceeds Int32.MaxValue.");
        return false;
    }
    return true;
}

void era_erab_module_init(EraErabModule *module) {
    if (module == NULL) {
        return;
    }
    memset(module, 0, sizeof(*module));
    module->magic[0] = 0x45u;
    module->magic[1] = 0x52u;
    module->magic[2] = 0x41u;
    module->magic[3] = 0x42u;
    module->major_version = ERA_ERAB_MAJOR_VERSION;
    module->minor_version = ERA_ERAB_V10_MINOR_VERSION;
    module->flags = 0u;
    module->entry_func_index = -1;
}

void era_erab_module_free(EraErabModule *module) {
    if (module == NULL) {
        return;
    }

    if (module->symbols != NULL) {
        for (uint32_t i = 0u; i < module->symbol_count; i++) {
            free(module->symbols[i].data);
        }
        free(module->symbols);
    }

    free(module->constants);

    if (module->functions != NULL) {
        for (uint32_t i = 0u; i < module->function_count; i++) {
            free(module->functions[i].param_kinds);
        }
        free(module->functions);
    }

    free(module->instructions);

    if (module->types != NULL) {
        for (uint32_t i = 0u; i < module->type_count; i++) {
            free(module->types[i].fields);
        }
        free(module->types);
    }

    if (module->signatures != NULL) {
        for (uint32_t i = 0u; i < module->signature_count; i++) {
            free(module->signatures[i].param_kinds);
        }
        free(module->signatures);
    }

    free(module->exception_handlers);
    free(module->source_files);

    if (module->line_tables != NULL) {
        for (uint32_t i = 0u; i < module->line_table_count; i++) {
            free(module->line_tables[i].entries);
        }
        free(module->line_tables);
    }

    memset(module, 0, sizeof(*module));
    module->entry_func_index = -1;
}

static uint16_t read_u16_le(const uint8_t *buf, size_t *offset) {
    size_t pos = *offset;
    uint16_t v = (uint16_t)((uint16_t)buf[pos] | ((uint16_t)buf[pos + 1u] << 8));
    *offset = pos + 2u;
    return v;
}

static uint32_t read_u32_le(const uint8_t *buf, size_t *offset) {
    size_t pos = *offset;
    uint32_t v = ((uint32_t)buf[pos])
               | ((uint32_t)buf[pos + 1u] << 8)
               | ((uint32_t)buf[pos + 2u] << 16)
               | ((uint32_t)buf[pos + 3u] << 24);
    *offset = pos + 4u;
    return v;
}

static int32_t read_i32_le(const uint8_t *buf, size_t *offset) {
    uint32_t u = read_u32_le(buf, offset);
    int32_t v;
    memcpy(&v, &u, sizeof(v));
    return v;
}

static uint64_t read_u64_le(const uint8_t *buf, size_t *offset) {
    uint64_t lo = (uint64_t)read_u32_le(buf, offset);
    uint64_t hi = (uint64_t)read_u32_le(buf, offset);
    return lo | (hi << 32);
}

static int64_t read_i64_le(const uint8_t *buf, size_t *offset) {
    uint64_t u = read_u64_le(buf, offset);
    int64_t v;
    memcpy(&v, &u, sizeof(v));
    return v;
}

static double read_f64_le(const uint8_t *buf, size_t *offset) {
    uint64_t bits = read_u64_le(buf, offset);
    double v;
    memcpy(&v, &bits, sizeof(v));
    return v;
}

static float read_f32_le(const uint8_t *buf, size_t *offset) {
    uint32_t bits = read_u32_le(buf, offset);
    float v;
    memcpy(&v, &bits, sizeof(v));
    return v;
}

/* Matches .NET new UTF8Encoding(false, true) strict RFC 3629 UTF-8 validation. */
static bool is_valid_strict_utf8(const uint8_t *bytes, size_t len) {
    size_t i = 0u;
    while (i < len) {
        uint8_t b0 = bytes[i];
        if (b0 <= 0x7Fu) {
            i += 1u;
        } else if (b0 >= 0xC2u && b0 <= 0xDFu) {
            if (i + 1u >= len || (bytes[i + 1u] & 0xC0u) != 0x80u) {
                return false;
            }
            i += 2u;
        } else if (b0 == 0xE0u) {
            if (i + 2u >= len ||
                bytes[i + 1u] < 0xA0u || bytes[i + 1u] > 0xBFu ||
                (bytes[i + 2u] & 0xC0u) != 0x80u) {
                return false;
            }
            i += 3u;
        } else if ((b0 >= 0xE1u && b0 <= 0xECu) || (b0 >= 0xEEu && b0 <= 0xEFu)) {
            if (i + 2u >= len ||
                (bytes[i + 1u] & 0xC0u) != 0x80u ||
                (bytes[i + 2u] & 0xC0u) != 0x80u) {
                return false;
            }
            i += 3u;
        } else if (b0 == 0xEDu) {
            /* Reject UTF-16 surrogates U+D800..U+DFFF (0xED 0xA0..0xBF). */
            if (i + 2u >= len ||
                bytes[i + 1u] < 0x80u || bytes[i + 1u] > 0x9Fu ||
                (bytes[i + 2u] & 0xC0u) != 0x80u) {
                return false;
            }
            i += 3u;
        } else if (b0 == 0xF0u) {
            if (i + 3u >= len ||
                bytes[i + 1u] < 0x90u || bytes[i + 1u] > 0xBFu ||
                (bytes[i + 2u] & 0xC0u) != 0x80u ||
                (bytes[i + 3u] & 0xC0u) != 0x80u) {
                return false;
            }
            i += 4u;
        } else if (b0 >= 0xF1u && b0 <= 0xF3u) {
            if (i + 3u >= len ||
                (bytes[i + 1u] & 0xC0u) != 0x80u ||
                (bytes[i + 2u] & 0xC0u) != 0x80u ||
                (bytes[i + 3u] & 0xC0u) != 0x80u) {
                return false;
            }
            i += 4u;
        } else if (b0 == 0xF4u) {
            /* Reject > U+10FFFF (0xF4 0x90..0xBF). */
            if (i + 3u >= len ||
                bytes[i + 1u] < 0x80u || bytes[i + 1u] > 0x8Fu ||
                (bytes[i + 2u] & 0xC0u) != 0x80u ||
                (bytes[i + 3u] & 0xC0u) != 0x80u) {
                return false;
            }
            i += 4u;
        } else {
            return false;
        }
    }
    return true;
}

static bool is_valid_reader_value_kind(uint8_t raw_kind, bool is_v13) {
    if (raw_kind == (uint8_t)ERA_VAL_NUMBER ||
        raw_kind == (uint8_t)ERA_VAL_OBJECT_REF ||
        raw_kind == (uint8_t)ERA_VAL_BOOL) {
        return true;
    }
    if (is_v13 &&
        (raw_kind == (uint8_t)ERA_VAL_INT32 ||
         raw_kind == (uint8_t)ERA_VAL_INT64 ||
         raw_kind == (uint8_t)ERA_VAL_FLOAT32)) {
        return true;
    }
    return false;
}

bool era_erab_deserialize(
    const uint8_t         *data,
    size_t                 len,
    const EraLoaderLimits *limits,
    EraErabModule         *out_module,
    char                  *err_buf,
    size_t                 err_cap)
{
    if (out_module == NULL) {
        set_error(err_buf, err_cap, "Output module pointer is null.");
        return false;
    }
    era_erab_module_init(out_module);

    EraLoaderLimits effective_limits;
    if (limits == NULL) {
        effective_limits = era_loader_limits_default();
        limits = &effective_limits;
    } else if (!era_loader_limits_valid(limits, err_buf, err_cap)) {
        return false;
    }

    if (data == NULL) {
        set_error(err_buf, err_cap, "Bytecode buffer is null.");
        return false;
    }
    if (len > (size_t)limits->max_file_bytes) {
        set_error(
            err_buf,
            err_cap,
            "Bytecode buffer size (%zu bytes) exceeds MaxFileBytes (%" PRIu32 ").",
            len,
            limits->max_file_bytes);
        return false;
    }
    if (len < ERA_ERAB_HEADER_SIZE) {
        set_error(err_buf, err_cap, "Truncated .erab header: expected at least 32 bytes.");
        return false;
    }

    /* Early header checks before any allocation. */
    uint8_t m0 = data[0];
    uint8_t m1 = data[1];
    uint8_t m2 = data[2];
    uint8_t m3 = data[3];
    if (m0 != 0x45u || m1 != 0x52u || m2 != 0x41u || m3 != 0x42u) {
        set_error(err_buf, err_cap, "Invalid .erab magic header.");
        return false;
    }

    size_t offset = 4u;
    uint16_t major_version = read_u16_le(data, &offset);
    uint16_t minor_version = read_u16_le(data, &offset);
    if (major_version != ERA_ERAB_MAJOR_VERSION ||
        minor_version > ERA_ERAB_V17_MINOR_VERSION) {
        set_error(
            err_buf,
            err_cap,
            "Unsupported .erab version %" PRIu16 ".%" PRIu16 ".",
            major_version,
            minor_version);
        return false;
    }

    bool is_v11 = (minor_version >= ERA_ERAB_V11_MINOR_VERSION);
    bool is_v12 = (minor_version >= ERA_ERAB_V12_MINOR_VERSION);
    bool is_v13 = (minor_version >= ERA_ERAB_V13_MINOR_VERSION);
    bool is_v14 = (minor_version >= ERA_ERAB_V14_MINOR_VERSION);
    bool is_v16 = (minor_version >= ERA_ERAB_V16_MINOR_VERSION);

    uint32_t flags = read_u32_le(data, &offset);
    if (flags != 0u) {
        set_error(err_buf, err_cap, "Unsupported .erab flags: %" PRIu32 ".", flags);
        return false;
    }

    int32_t entry_func_index = read_i32_le(data, &offset);
    uint32_t sym_count = read_u32_le(data, &offset);
    uint32_t const_count = read_u32_le(data, &offset);
    uint32_t func_count = read_u32_le(data, &offset);
    uint32_t instr_count = read_u32_le(data, &offset);

    if (sym_count > limits->max_symbols) {
        set_error(
            err_buf,
            err_cap,
            "Symbol count (%" PRIu32 ") exceeds MaxSymbols (%" PRIu32 ").",
            sym_count,
            limits->max_symbols);
        return false;
    }
    if (const_count > limits->max_constants) {
        set_error(
            err_buf,
            err_cap,
            "Constant count (%" PRIu32 ") exceeds MaxConstants (%" PRIu32 ").",
            const_count,
            limits->max_constants);
        return false;
    }
    if (func_count > limits->max_functions) {
        set_error(
            err_buf,
            err_cap,
            "Function count (%" PRIu32 ") exceeds MaxFunctions (%" PRIu32 ").",
            func_count,
            limits->max_functions);
        return false;
    }
    if (instr_count > limits->max_instructions) {
        set_error(
            err_buf,
            err_cap,
            "Instruction count (%" PRIu32 ") exceeds MaxInstructions (%" PRIu32 ").",
            instr_count,
            limits->max_instructions);
        return false;
    }
    if (entry_func_index < -1 || (entry_func_index != -1 && (uint32_t)entry_func_index >= func_count)) {
        set_error(err_buf, err_cap, "EntryFuncIndex is out of range.");
        return false;
    }

    uint64_t remaining_bytes = (uint64_t)(len - offset);
    uint64_t min_sym_bytes = (uint64_t)sym_count * 4ULL;
    uint64_t min_const_bytes = (uint64_t)const_count * 9ULL;
    uint64_t min_func_bytes = (uint64_t)func_count * 24ULL;
    uint64_t min_instr_bytes = (uint64_t)instr_count * 8ULL;
    uint64_t min_required = min_sym_bytes + min_const_bytes + min_func_bytes + min_instr_bytes;

    if (min_required > remaining_bytes) {
        set_error(err_buf, err_cap, "Truncated .erab file: header section counts exceed available bytes.");
        return false;
    }

    EraErabModule mod;
    era_erab_module_init(&mod);
    mod.magic[0] = m0;
    mod.magic[1] = m1;
    mod.magic[2] = m2;
    mod.magic[3] = m3;
    mod.major_version = major_version;
    mod.minor_version = minor_version;
    mod.flags = flags;
    mod.entry_func_index = entry_func_index;

    uint64_t min_after_symbols = min_const_bytes + min_func_bytes + min_instr_bytes;

    /* Symbol Table */
    if (sym_count > 0u) {
        mod.symbols = (EraSymbol *)calloc((size_t)sym_count, sizeof(EraSymbol));
        if (mod.symbols == NULL) {
            set_error(err_buf, err_cap, "Out of memory allocating symbol table.");
            goto fail;
        }
        mod.symbol_count = sym_count;
    }
    for (uint32_t i = 0u; i < sym_count; i++) {
        if ((uint64_t)(len - offset) < 4ULL) {
            set_error(err_buf, err_cap, "Truncated symbol table entry length.");
            goto fail;
        }
        uint32_t byte_len = read_u32_le(data, &offset);
        uint64_t rem = (uint64_t)(len - offset);

        if (byte_len > limits->max_symbol_bytes) {
            set_error(
                err_buf,
                err_cap,
                "Symbol entry length (%" PRIu32 ") exceeds MaxSymbolBytes (%" PRIu32 ").",
                byte_len,
                limits->max_symbol_bytes);
            goto fail;
        }
        if ((uint64_t)byte_len > rem) {
            set_error(err_buf, err_cap, "Symbol entry length exceeds remaining file bytes.");
            goto fail;
        }

        uint64_t min_after_this_sym = (uint64_t)(sym_count - 1u - i) * 4ULL + min_after_symbols;
        if ((uint64_t)byte_len + min_after_this_sym > rem) {
            set_error(err_buf, err_cap, "Truncated .erab file: symbol data leaves insufficient bytes for remaining sections.");
            goto fail;
        }

        if (byte_len > 0u && !is_valid_strict_utf8(data + offset, (size_t)byte_len)) {
            set_error(err_buf, err_cap, "Invalid UTF-8 byte sequence in symbol table.");
            goto fail;
        }

        char *copy = (char *)malloc((size_t)byte_len + 1u);
        if (copy == NULL) {
            set_error(err_buf, err_cap, "Out of memory allocating symbol entry.");
            goto fail;
        }
        if (byte_len > 0u) {
            memcpy(copy, data + offset, (size_t)byte_len);
        }
        copy[byte_len] = '\0';

        mod.symbols[i].data = copy;
        mod.symbols[i].byte_len = byte_len;
        offset += (size_t)byte_len;
    }

    /* Constant Pool (9 bytes each) */
    if ((uint64_t)(len - offset) < min_const_bytes) {
        set_error(err_buf, err_cap, "Truncated constant pool.");
        goto fail;
    }
    if (const_count > 0u) {
        mod.constants = (EraConstantEntry *)calloc((size_t)const_count, sizeof(EraConstantEntry));
        if (mod.constants == NULL) {
            set_error(err_buf, err_cap, "Out of memory allocating constant pool.");
            goto fail;
        }
        mod.constant_count = const_count;
    }
    for (uint32_t i = 0u; i < const_count; i++) {
        uint8_t raw_tag = data[offset++];
        mod.constants[i].tag = raw_tag;
        if (raw_tag == (uint8_t)ERA_CONST_NUMBER) {
            mod.constants[i].as.number_value = read_f64_le(data, &offset);
        } else if (raw_tag == (uint8_t)ERA_CONST_UTF8_STRING) {
            uint32_t sym_idx = read_u32_le(data, &offset);
            uint32_t padding = read_u32_le(data, &offset);
            if (padding != 0u) {
                set_error(err_buf, err_cap, "Non-zero padding in Utf8String constant entry.");
                goto fail;
            }
            mod.constants[i].as.string_sym_idx = sym_idx;
        } else if (is_v13 && raw_tag == (uint8_t)ERA_CONST_INT64) {
            mod.constants[i].as.int64_value = read_i64_le(data, &offset);
        } else if (is_v13 && raw_tag == (uint8_t)ERA_CONST_FLOAT32) {
            float fval = read_f32_le(data, &offset);
            uint32_t padding = read_u32_le(data, &offset);
            if (padding != 0u) {
                set_error(err_buf, err_cap, "Non-zero padding in Float32 constant entry.");
                goto fail;
            }
            mod.constants[i].as.float32_value = fval;
        } else {
            set_error(err_buf, err_cap, "Invalid constant tag %" PRIu8 " at index %" PRIu32 ".", raw_tag, i);
            goto fail;
        }
    }

    /* Function Table (24 bytes each) */
    if ((uint64_t)(len - offset) < min_func_bytes) {
        set_error(err_buf, err_cap, "Truncated function table.");
        goto fail;
    }
    if (func_count > 0u) {
        mod.functions = (EraFunctionEntry *)calloc((size_t)func_count, sizeof(EraFunctionEntry));
        if (mod.functions == NULL) {
            set_error(err_buf, err_cap, "Out of memory allocating function table.");
            goto fail;
        }
        mod.function_count = func_count;
    }
    for (uint32_t i = 0u; i < func_count; i++) {
        EraFunctionEntry *fn = &mod.functions[i];
        fn->name_sym_idx   = read_u32_le(data, &offset);
        fn->arity          = read_u16_le(data, &offset);
        fn->return_kind    = data[offset++];
        fn->reserved       = data[offset++];
        fn->register_count = read_u16_le(data, &offset);
        fn->reserved2      = read_u16_le(data, &offset);
        fn->code_offset    = read_u32_le(data, &offset);
        fn->code_length    = read_u32_le(data, &offset);
        fn->reserved3      = read_u32_le(data, &offset);
        fn->param_kinds    = NULL;
        fn->param_kinds_count = 0u;

        if ((uint32_t)fn->register_count > limits->max_registers_per_function) {
            set_error(
                err_buf,
                err_cap,
                "Function %" PRIu32 " RegisterCount (%" PRIu16 ") exceeds MaxRegistersPerFunction (%" PRIu32 ").",
                i,
                fn->register_count,
                limits->max_registers_per_function);
            goto fail;
        }
    }

    /* Instruction Stream (8 bytes each) */
    if ((uint64_t)(len - offset) < min_instr_bytes) {
        set_error(err_buf, err_cap, "Truncated instruction stream.");
        goto fail;
    }
    if (instr_count > 0u) {
        mod.instructions = (EraInstruction *)calloc((size_t)instr_count, sizeof(EraInstruction));
        if (mod.instructions == NULL) {
            set_error(err_buf, err_cap, "Out of memory allocating instruction stream.");
            goto fail;
        }
        mod.instruction_count = instr_count;
    }
    for (uint32_t i = 0u; i < instr_count; i++) {
        EraInstruction *ins = &mod.instructions[i];
        ins->op  = data[offset++];
        ins->aux = data[offset++];
        ins->a   = read_u16_le(data, &offset);
        ins->b   = read_u16_le(data, &offset);
        ins->c   = read_u16_le(data, &offset);
    }

    if (is_v11) {
        uint64_t expected_param_bytes = 0ULL;
        for (uint32_t i = 0u; i < func_count; i++) {
            expected_param_bytes += (uint64_t)mod.functions[i].arity;
        }

        uint64_t remaining = (uint64_t)(len - offset);
        if (remaining < expected_param_bytes + 4ULL) {
            set_error(err_buf, err_cap, "Truncated v1.1 parameter or type metadata section.");
            goto fail;
        }

        for (uint32_t i = 0u; i < func_count; i++) {
            EraFunctionEntry *fn = &mod.functions[i];
            if (fn->arity > 0u) {
                uint8_t *pkinds = (uint8_t *)malloc((size_t)fn->arity);
                if (pkinds == NULL) {
                    set_error(err_buf, err_cap, "Out of memory allocating parameter kinds.");
                    goto fail;
                }
                fn->param_kinds = pkinds;
                fn->param_kinds_count = (uint32_t)fn->arity;
                for (uint16_t p = 0u; p < fn->arity; p++) {
                    uint8_t raw_kind = data[offset++];
                    if (!is_valid_reader_value_kind(raw_kind, is_v13)) {
                        set_error(
                            err_buf,
                            err_cap,
                            "Invalid parameter kind %" PRIu8 " in function %" PRIu32 ".",
                            raw_kind,
                            i);
                        goto fail;
                    }
                    pkinds[p] = raw_kind;
                }
            }
        }

        uint32_t type_count = read_u32_le(data, &offset);
        if (type_count > limits->max_functions) {
            set_error(
                err_buf,
                err_cap,
                "Type count (%" PRIu32 ") exceeds limit (%" PRIu32 ").",
                type_count,
                limits->max_functions);
            goto fail;
        }
        if ((uint64_t)(len - offset) < (uint64_t)type_count * 6ULL) {
            set_error(err_buf, err_cap, "Truncated v1.1 type descriptor table.");
            goto fail;
        }
        if (type_count > 0u) {
            mod.types = (EraTypeDesc *)calloc((size_t)type_count, sizeof(EraTypeDesc));
            if (mod.types == NULL) {
                set_error(err_buf, err_cap, "Out of memory allocating type descriptor table.");
                goto fail;
            }
            mod.type_count = type_count;
        }
        for (uint32_t t = 0u; t < type_count; t++) {
            if ((uint64_t)(len - offset) < 6ULL) {
                set_error(err_buf, err_cap, "Truncated v1.1 type descriptor header.");
                goto fail;
            }
            uint32_t type_name_sym_idx = read_u32_le(data, &offset);
            uint16_t field_count = read_u16_le(data, &offset);
            if ((uint64_t)(len - offset) < (uint64_t)field_count * 5ULL) {
                set_error(err_buf, err_cap, "Truncated v1.1 type descriptor fields.");
                goto fail;
            }

            mod.types[t].name_sym_idx = type_name_sym_idx;
            mod.types[t].field_count = (uint32_t)field_count;
            if (field_count > 0u) {
                mod.types[t].fields = (EraFieldDesc *)calloc((size_t)field_count, sizeof(EraFieldDesc));
                if (mod.types[t].fields == NULL) {
                    set_error(err_buf, err_cap, "Out of memory allocating type fields.");
                    goto fail;
                }
            }
            for (uint16_t k = 0u; k < field_count; k++) {
                uint32_t field_name_sym_idx = read_u32_le(data, &offset);
                uint8_t raw_kind = data[offset++];
                if (!is_valid_reader_value_kind(raw_kind, is_v13)) {
                    set_error(
                        err_buf,
                        err_cap,
                        "Invalid field kind %" PRIu8 " in type %" PRIu32 ".",
                        raw_kind,
                        t);
                    goto fail;
                }
                mod.types[t].fields[k].name_sym_idx = field_name_sym_idx;
                mod.types[t].fields[k].kind = raw_kind;
            }
        }

        if (is_v12) {
            if ((uint64_t)(len - offset) < 4ULL) {
                set_error(err_buf, err_cap, "Truncated v1.2 signature table count.");
                goto fail;
            }
            uint32_t sig_count = read_u32_le(data, &offset);
            if (sig_count > ERA_LIMIT_MAX_SIGNATURES) {
                set_error(err_buf, err_cap, "Signature count exceeds limit (256).");
                goto fail;
            }
            if ((uint64_t)(len - offset) < (uint64_t)sig_count * 2ULL) {
                set_error(err_buf, err_cap, "Truncated v1.2 signature table.");
                goto fail;
            }
            if (sig_count > 0u) {
                mod.signatures = (EraFuncSig *)calloc((size_t)sig_count, sizeof(EraFuncSig));
                if (mod.signatures == NULL) {
                    set_error(err_buf, err_cap, "Out of memory allocating signature table.");
                    goto fail;
                }
                mod.signature_count = sig_count;
            }
            for (uint32_t s = 0u; s < sig_count; s++) {
                if ((uint64_t)(len - offset) < 2ULL) {
                    set_error(err_buf, err_cap, "Truncated v1.2 signature header.");
                    goto fail;
                }
                uint8_t ret_kind = data[offset++];
                uint8_t p_count = data[offset++];
                if (p_count > ERA_LIMIT_MAX_SIGNATURE_PARAMS ||
                    (uint64_t)(len - offset) < (uint64_t)p_count) {
                    set_error(err_buf, err_cap, "Truncated or oversized v1.2 signature parameters.");
                    goto fail;
                }
                mod.signatures[s].return_kind = ret_kind;
                mod.signatures[s].param_count = (uint32_t)p_count;
                if (p_count > 0u) {
                    mod.signatures[s].param_kinds = (uint8_t *)malloc((size_t)p_count);
                    if (mod.signatures[s].param_kinds == NULL) {
                        set_error(err_buf, err_cap, "Out of memory allocating signature parameters.");
                        goto fail;
                    }
                    for (uint8_t p = 0u; p < p_count; p++) {
                        uint8_t raw_kind = data[offset++];
                        if (!is_valid_reader_value_kind(raw_kind, is_v13)) {
                            set_error(err_buf, err_cap, "Invalid signature parameter kind %" PRIu8 ".", raw_kind);
                            goto fail;
                        }
                        mod.signatures[s].param_kinds[p] = raw_kind;
                    }
                }
            }

            if (is_v14) {
                if ((uint64_t)(len - offset) < 4ULL) {
                    set_error(err_buf, err_cap, "Truncated v1.4 exception handler table count.");
                    goto fail;
                }
                uint32_t handler_count = read_u32_le(data, &offset);
                if (handler_count > limits->max_instructions) {
                    set_error(
                        err_buf,
                        err_cap,
                        "Exception handler count (%" PRIu32 ") exceeds limit (%" PRIu32 ").",
                        handler_count,
                        limits->max_instructions);
                    goto fail;
                }
                if ((uint64_t)(len - offset) < (uint64_t)handler_count * 22ULL) {
                    set_error(err_buf, err_cap, "Truncated v1.4 exception handler table.");
                    goto fail;
                }
                if (handler_count > 0u) {
                    mod.exception_handlers = (EraExceptionHandler *)calloc((size_t)handler_count, sizeof(EraExceptionHandler));
                    if (mod.exception_handlers == NULL) {
                        set_error(err_buf, err_cap, "Out of memory allocating exception handler table.");
                        goto fail;
                    }
                    mod.exception_handler_count = handler_count;
                }
                for (uint32_t h = 0u; h < handler_count; h++) {
                    EraExceptionHandler *eh = &mod.exception_handlers[h];
                    eh->func_index       = read_u32_le(data, &offset);
                    eh->try_start_offset = read_u32_le(data, &offset);
                    eh->try_end_offset   = read_u32_le(data, &offset);
                    eh->handler_offset   = read_u32_le(data, &offset);
                    eh->catch_type_id    = read_i32_le(data, &offset);
                    eh->catch_reg        = read_u16_le(data, &offset);
                }

                if (is_v16) {
                    if ((uint64_t)(len - offset) < 4ULL) {
                        set_error(err_buf, err_cap, "Truncated v1.6 source file table count.");
                        goto fail;
                    }
                    uint32_t source_count = read_u32_le(data, &offset);
                    if (source_count > limits->max_source_files) {
                        set_error(
                            err_buf,
                            err_cap,
                            "Source file count (%" PRIu32 ") exceeds MaxSourceFiles (%" PRIu32 ").",
                            source_count,
                            limits->max_source_files);
                        goto fail;
                    }
                    if ((uint64_t)(len - offset) < (uint64_t)source_count * 8ULL) {
                        set_error(err_buf, err_cap, "Truncated v1.6 source file table.");
                        goto fail;
                    }
                    if (source_count > 0u) {
                        mod.source_files = (EraSourceFile *)calloc((size_t)source_count, sizeof(EraSourceFile));
                        if (mod.source_files == NULL) {
                            set_error(err_buf, err_cap, "Out of memory allocating source file table.");
                            goto fail;
                        }
                        mod.source_file_count = source_count;
                    }
                    for (uint32_t s = 0u; s < source_count; s++) {
                        mod.source_files[s].path_sym_idx = read_u32_le(data, &offset);
                        mod.source_files[s].line_count   = read_u32_le(data, &offset);
                    }

                    if ((uint64_t)(len - offset) < 4ULL) {
                        set_error(err_buf, err_cap, "Truncated v1.6 line table count.");
                        goto fail;
                    }
                    uint32_t line_table_count = read_u32_le(data, &offset);
                    if (line_table_count > limits->max_functions) {
                        set_error(
                            err_buf,
                            err_cap,
                            "Line table count (%" PRIu32 ") exceeds MaxFunctions (%" PRIu32 ").",
                            line_table_count,
                            limits->max_functions);
                        goto fail;
                    }
                    if ((uint64_t)(len - offset) < (uint64_t)line_table_count * 8ULL) {
                        set_error(err_buf, err_cap, "Truncated v1.6 line table headers.");
                        goto fail;
                    }
                    if (line_table_count > 0u) {
                        mod.line_tables = (EraFunctionLineTable *)calloc((size_t)line_table_count, sizeof(EraFunctionLineTable));
                        if (mod.line_tables == NULL) {
                            set_error(err_buf, err_cap, "Out of memory allocating line tables.");
                            goto fail;
                        }
                        mod.line_table_count = line_table_count;
                    }

                    uint64_t total_line_entries = 0ULL;
                    for (uint32_t t = 0u; t < line_table_count; t++) {
                        if ((uint64_t)(len - offset) < 8ULL) {
                            set_error(err_buf, err_cap, "Truncated v1.6 line table header.");
                            goto fail;
                        }
                        uint32_t lt_func_index = read_u32_le(data, &offset);
                        uint32_t entry_count = read_u32_le(data, &offset);
                        if (entry_count > limits->max_line_entries ||
                            total_line_entries + (uint64_t)entry_count > (uint64_t)limits->max_line_entries) {
                            set_error(
                                err_buf,
                                err_cap,
                                "Line entry count exceeds MaxLineEntries (%" PRIu32 ").",
                                limits->max_line_entries);
                            goto fail;
                        }
                        if ((uint64_t)(len - offset) < (uint64_t)entry_count * 12ULL) {
                            set_error(err_buf, err_cap, "Truncated v1.6 line table entries.");
                            goto fail;
                        }

                        mod.line_tables[t].func_index = lt_func_index;
                        mod.line_tables[t].entry_count = entry_count;
                        if (entry_count > 0u) {
                            mod.line_tables[t].entries = (EraLineEntry *)calloc((size_t)entry_count, sizeof(EraLineEntry));
                            if (mod.line_tables[t].entries == NULL) {
                                set_error(err_buf, err_cap, "Out of memory allocating line table entries.");
                                goto fail;
                            }
                        }
                        for (uint32_t e = 0u; e < entry_count; e++) {
                            mod.line_tables[t].entries[e].ip_offset    = read_u32_le(data, &offset);
                            mod.line_tables[t].entries[e].source_index = read_u32_le(data, &offset);
                            mod.line_tables[t].entries[e].line         = read_u32_le(data, &offset);
                        }
                        total_line_entries += (uint64_t)entry_count;
                    }
                }
            }
        }

        if (offset != len) {
            set_error(err_buf, err_cap, "Trailing bytes found after metadata section.");
            goto fail;
        }
    } else if (offset != len) {
        set_error(err_buf, err_cap, "Trailing bytes found after instruction stream.");
        goto fail;
    }

    *out_module = mod;
    return true;

fail:
    era_erab_module_free(&mod);
    return false;
}

bool era_erab_read_file(
    const char            *path,
    const EraLoaderLimits *limits,
    EraErabModule         *out_module,
    char                  *err_buf,
    size_t                 err_cap)
{
    if (out_module == NULL) {
        set_error(err_buf, err_cap, "Output module pointer is null.");
        return false;
    }
    era_erab_module_init(out_module);

    EraLoaderLimits effective_limits;
    if (limits == NULL) {
        effective_limits = era_loader_limits_default();
        limits = &effective_limits;
    } else if (!era_loader_limits_valid(limits, err_buf, err_cap)) {
        return false;
    }

    if (path == NULL || path[0] == '\0') {
        set_error(err_buf, err_cap, "Input path must not be null or empty.");
        return false;
    }

    FILE *fp = fopen(path, "rb");
    if (fp == NULL) {
        set_error(err_buf, err_cap, "Failed to open input file: %s", path);
        return false;
    }

    /* Fast pre-check for oversized regular files before reading into memory. */
    if (fseek(fp, 0L, SEEK_END) == 0) {
        long sz = ftell(fp);
        if (sz >= 0L && (unsigned long)sz > (unsigned long)limits->max_file_bytes) {
            fclose(fp);
            set_error(
                err_buf,
                err_cap,
                "Input .erab file size (%ld bytes) exceeds MaxFileBytes (%" PRIu32 ").",
                sz,
                limits->max_file_bytes);
            return false;
        }
        if (fseek(fp, 0L, SEEK_SET) != 0) {
            fclose(fp);
            set_error(err_buf, err_cap, "Failed to seek input file: %s", path);
            return false;
        }
    }

    size_t max_bytes = (size_t)limits->max_file_bytes;
    size_t cap = 4096u;
    if (cap > max_bytes + 1u) {
        cap = max_bytes + 1u;
    }
    uint8_t *buf = (uint8_t *)malloc(cap);
    if (buf == NULL) {
        fclose(fp);
        set_error(err_buf, err_cap, "Out of memory allocating read buffer.");
        return false;
    }

    size_t total = 0u;
    for (;;) {
        if (total == cap) {
            if (total > max_bytes) {
                free(buf);
                fclose(fp);
                set_error(
                    err_buf,
                    err_cap,
                    "Input .erab file size exceeds MaxFileBytes (%" PRIu32 ").",
                    limits->max_file_bytes);
                return false;
            }
            size_t next_cap = cap * 2u;
            if (next_cap < cap || next_cap > max_bytes + 1u) {
                next_cap = max_bytes + 1u;
            }
            uint8_t *grown = (uint8_t *)realloc(buf, next_cap);
            if (grown == NULL) {
                free(buf);
                fclose(fp);
                set_error(err_buf, err_cap, "Out of memory growing read buffer.");
                return false;
            }
            buf = grown;
            cap = next_cap;
        }

        size_t n = fread(buf + total, 1u, cap - total, fp);
        total += n;
        if (total > max_bytes) {
            free(buf);
            fclose(fp);
            set_error(
                err_buf,
                err_cap,
                "Input .erab file size exceeds MaxFileBytes (%" PRIu32 ").",
                limits->max_file_bytes);
            return false;
        }
        if (n == 0u) {
            if (ferror(fp)) {
                free(buf);
                fclose(fp);
                set_error(err_buf, err_cap, "Failed to read input file: %s", path);
                return false;
            }
            break;
        }
    }

    fclose(fp);

    bool ok = era_erab_deserialize(buf, total, limits, out_module, err_buf, err_cap);
    free(buf);
    return ok;
}

static bool write_json_string(FILE *out, const uint8_t *bytes, size_t len) {
    static const char hex_digits[] = "0123456789abcdef";
    if (fputc('"', out) == EOF) {
        return false;
    }
    for (size_t i = 0u; i < len; i++) {
        uint8_t b = bytes[i];
        switch (b) {
            case 0x22u:
                if (fputs("\\\"", out) == EOF) return false;
                break;
            case 0x5Cu:
                if (fputs("\\\\", out) == EOF) return false;
                break;
            case 0x08u:
                if (fputs("\\b", out) == EOF) return false;
                break;
            case 0x0Cu:
                if (fputs("\\f", out) == EOF) return false;
                break;
            case 0x0Au:
                if (fputs("\\n", out) == EOF) return false;
                break;
            case 0x0Du:
                if (fputs("\\r", out) == EOF) return false;
                break;
            case 0x09u:
                if (fputs("\\t", out) == EOF) return false;
                break;
            default:
                if (b < 0x20u) {
                    char esc[7];
                    esc[0] = '\\';
                    esc[1] = 'u';
                    esc[2] = '0';
                    esc[3] = '0';
                    esc[4] = hex_digits[(b >> 4) & 0x0Fu];
                    esc[5] = hex_digits[b & 0x0Fu];
                    esc[6] = '\0';
                    if (fputs(esc, out) == EOF) return false;
                } else {
                    if (fputc((int)b, out) == EOF) return false;
                }
                break;
        }
    }
    if (fputc('"', out) == EOF) {
        return false;
    }
    return true;
}

bool era_erab_dump(const EraErabModule *module, FILE *out) {
    if (module == NULL || out == NULL) {
        return false;
    }

    /* 2.1 Header */
    if (fputs("header.magic=", out) == EOF) return false;
    if (!write_json_string(out, module->magic, 4u)) return false;
    if (fputc('\n', out) == EOF) return false;

    if (fprintf(out, "header.major_version=%" PRIu16 "\n", module->major_version) < 0) return false;
    if (fprintf(out, "header.minor_version=%" PRIu16 "\n", module->minor_version) < 0) return false;
    if (fprintf(out, "header.flags=%" PRIu32 "\n", module->flags) < 0) return false;
    if (fprintf(out, "header.entry_func_index=%" PRId32 "\n", module->entry_func_index) < 0) return false;
    if (fprintf(out, "header.symbol_count=%" PRIu32 "\n", module->symbol_count) < 0) return false;
    if (fprintf(out, "header.constant_count=%" PRIu32 "\n", module->constant_count) < 0) return false;
    if (fprintf(out, "header.function_count=%" PRIu32 "\n", module->function_count) < 0) return false;
    if (fprintf(out, "header.instruction_count=%" PRIu32 "\n", module->instruction_count) < 0) return false;

    /* 2.2 Symbol Table */
    for (uint32_t i = 0u; i < module->symbol_count; i++) {
        const EraSymbol *sym = &module->symbols[i];
        if (fprintf(out, "symbol.%" PRIu32 ".byte_length=%" PRIu32 "\n", i, sym->byte_len) < 0) return false;
        if (fprintf(out, "symbol.%" PRIu32 ".value=", i) < 0) return false;
        if (!write_json_string(out, (const uint8_t *)(sym->data != NULL ? sym->data : ""), (size_t)sym->byte_len)) {
            return false;
        }
        if (fputc('\n', out) == EOF) return false;
    }

    /* 2.3 Constant Pool */
    for (uint32_t i = 0u; i < module->constant_count; i++) {
        const EraConstantEntry *c = &module->constants[i];
        if (fprintf(out, "constant.%" PRIu32 ".tag=%" PRIu8 "\n", i, c->tag) < 0) return false;
        if (c->tag == (uint8_t)ERA_CONST_NUMBER) {
            uint64_t bits = 0ULL;
            memcpy(&bits, &c->as.number_value, sizeof(bits));
            if (fprintf(out, "constant.%" PRIu32 ".number_bits=%" PRIu64 "\n", i, bits) < 0) return false;
        } else if (c->tag == (uint8_t)ERA_CONST_UTF8_STRING) {
            if (fprintf(out, "constant.%" PRIu32 ".string_sym_idx=%" PRIu32 "\n", i, c->as.string_sym_idx) < 0) return false;
        } else if (c->tag == (uint8_t)ERA_CONST_INT64) {
            if (fprintf(out, "constant.%" PRIu32 ".int64=%" PRId64 "\n", i, c->as.int64_value) < 0) return false;
        } else if (c->tag == (uint8_t)ERA_CONST_FLOAT32) {
            uint32_t bits = 0u;
            memcpy(&bits, &c->as.float32_value, sizeof(bits));
            if (fprintf(out, "constant.%" PRIu32 ".float32_bits=%" PRIu32 "\n", i, bits) < 0) return false;
        } else {
            return false;
        }
    }

    /* 2.4 Function Table */
    for (uint32_t i = 0u; i < module->function_count; i++) {
        const EraFunctionEntry *fn = &module->functions[i];
        if (fprintf(out, "function.%" PRIu32 ".name_sym_idx=%" PRIu32 "\n", i, fn->name_sym_idx) < 0) return false;
        if (fprintf(out, "function.%" PRIu32 ".arity=%" PRIu16 "\n", i, fn->arity) < 0) return false;
        if (fprintf(out, "function.%" PRIu32 ".return_kind=%" PRIu8 "\n", i, fn->return_kind) < 0) return false;
        if (fprintf(out, "function.%" PRIu32 ".reserved=%" PRIu8 "\n", i, fn->reserved) < 0) return false;
        if (fprintf(out, "function.%" PRIu32 ".register_count=%" PRIu16 "\n", i, fn->register_count) < 0) return false;
        if (fprintf(out, "function.%" PRIu32 ".reserved2=%" PRIu16 "\n", i, fn->reserved2) < 0) return false;
        if (fprintf(out, "function.%" PRIu32 ".code_offset=%" PRIu32 "\n", i, fn->code_offset) < 0) return false;
        if (fprintf(out, "function.%" PRIu32 ".code_length=%" PRIu32 "\n", i, fn->code_length) < 0) return false;
        if (fprintf(out, "function.%" PRIu32 ".reserved3=%" PRIu32 "\n", i, fn->reserved3) < 0) return false;
    }

    /* 2.5 Instruction Stream */
    for (uint32_t i = 0u; i < module->instruction_count; i++) {
        const EraInstruction *ins = &module->instructions[i];
        if (fprintf(out, "instruction.%" PRIu32 ".op=%" PRIu8 "\n", i, ins->op) < 0) return false;
        if (fprintf(out, "instruction.%" PRIu32 ".aux=%" PRIu8 "\n", i, ins->aux) < 0) return false;
        if (fprintf(out, "instruction.%" PRIu32 ".a=%" PRIu16 "\n", i, ins->a) < 0) return false;
        if (fprintf(out, "instruction.%" PRIu32 ".b=%" PRIu16 "\n", i, ins->b) < 0) return false;
        if (fprintf(out, "instruction.%" PRIu32 ".c=%" PRIu16 "\n", i, ins->c) < 0) return false;
    }

    /* 2.6 v1.1+ Parameter Kinds and Type Descriptors */
    if (module->major_version == ERA_ERAB_MAJOR_VERSION &&
        module->minor_version >= ERA_ERAB_V11_MINOR_VERSION) {
        for (uint32_t i = 0u; i < module->function_count; i++) {
            const EraFunctionEntry *fn = &module->functions[i];
            for (uint16_t p = 0u; p < fn->arity; p++) {
                uint8_t pk = (fn->param_kinds != NULL && (uint32_t)p < fn->param_kinds_count)
                    ? fn->param_kinds[p]
                    : (uint8_t)ERA_VAL_NUMBER;
                if (fprintf(out, "function.%" PRIu32 ".param_kind.%" PRIu16 "=%" PRIu8 "\n", i, p, pk) < 0) {
                    return false;
                }
            }
        }

        if (fprintf(out, "type_count=%" PRIu32 "\n", module->type_count) < 0) return false;
        for (uint32_t t = 0u; t < module->type_count; t++) {
            const EraTypeDesc *td = &module->types[t];
            if (fprintf(out, "type.%" PRIu32 ".name_sym_idx=%" PRIu32 "\n", t, td->name_sym_idx) < 0) return false;
            if (fprintf(out, "type.%" PRIu32 ".field_count=%" PRIu32 "\n", t, td->field_count) < 0) return false;
            for (uint32_t k = 0u; k < td->field_count; k++) {
                const EraFieldDesc *fd = &td->fields[k];
                if (fprintf(out, "type.%" PRIu32 ".field.%" PRIu32 ".name_sym_idx=%" PRIu32 "\n", t, k, fd->name_sym_idx) < 0) {
                    return false;
                }
                if (fprintf(out, "type.%" PRIu32 ".field.%" PRIu32 ".kind=%" PRIu8 "\n", t, k, fd->kind) < 0) {
                    return false;
                }
            }
        }

        /* 2.7 v1.2+ Signature Table */
        if (module->minor_version >= ERA_ERAB_V12_MINOR_VERSION) {
            if (fprintf(out, "signature_count=%" PRIu32 "\n", module->signature_count) < 0) return false;
            for (uint32_t s = 0u; s < module->signature_count; s++) {
                const EraFuncSig *sig = &module->signatures[s];
                if (fprintf(out, "signature.%" PRIu32 ".return_kind=%" PRIu8 "\n", s, sig->return_kind) < 0) return false;
                if (fprintf(out, "signature.%" PRIu32 ".param_count=%" PRIu32 "\n", s, sig->param_count) < 0) return false;
                for (uint32_t p = 0u; p < sig->param_count; p++) {
                    if (fprintf(out, "signature.%" PRIu32 ".param_kind.%" PRIu32 "=%" PRIu8 "\n", s, p, sig->param_kinds[p]) < 0) {
                        return false;
                    }
                }
            }

            /* 2.8 v1.4+ Exception Handler Table */
            if (module->minor_version >= ERA_ERAB_V14_MINOR_VERSION) {
                if (fprintf(out, "exception_handler_count=%" PRIu32 "\n", module->exception_handler_count) < 0) {
                    return false;
                }
                for (uint32_t h = 0u; h < module->exception_handler_count; h++) {
                    const EraExceptionHandler *eh = &module->exception_handlers[h];
                    if (fprintf(out, "exception_handler.%" PRIu32 ".func_index=%" PRIu32 "\n", h, eh->func_index) < 0) return false;
                    if (fprintf(out, "exception_handler.%" PRIu32 ".try_start_offset=%" PRIu32 "\n", h, eh->try_start_offset) < 0) return false;
                    if (fprintf(out, "exception_handler.%" PRIu32 ".try_end_offset=%" PRIu32 "\n", h, eh->try_end_offset) < 0) return false;
                    if (fprintf(out, "exception_handler.%" PRIu32 ".handler_offset=%" PRIu32 "\n", h, eh->handler_offset) < 0) return false;
                    if (fprintf(out, "exception_handler.%" PRIu32 ".catch_type_id=%" PRId32 "\n", h, eh->catch_type_id) < 0) return false;
                    if (fprintf(out, "exception_handler.%" PRIu32 ".catch_reg=%" PRIu16 "\n", h, eh->catch_reg) < 0) return false;
                }

                /* 2.9 v1.6+ Source Files and Line Tables */
                if (module->minor_version >= ERA_ERAB_V16_MINOR_VERSION) {
                    if (fprintf(out, "source_file_count=%" PRIu32 "\n", module->source_file_count) < 0) return false;
                    for (uint32_t s = 0u; s < module->source_file_count; s++) {
                        const EraSourceFile *sf = &module->source_files[s];
                        if (fprintf(out, "source_file.%" PRIu32 ".path_sym_idx=%" PRIu32 "\n", s, sf->path_sym_idx) < 0) return false;
                        if (fprintf(out, "source_file.%" PRIu32 ".line_count=%" PRIu32 "\n", s, sf->line_count) < 0) return false;
                    }

                    if (fprintf(out, "line_table_count=%" PRIu32 "\n", module->line_table_count) < 0) return false;
                    for (uint32_t t = 0u; t < module->line_table_count; t++) {
                        const EraFunctionLineTable *lt = &module->line_tables[t];
                        if (fprintf(out, "line_table.%" PRIu32 ".func_index=%" PRIu32 "\n", t, lt->func_index) < 0) return false;
                        if (fprintf(out, "line_table.%" PRIu32 ".entry_count=%" PRIu32 "\n", t, lt->entry_count) < 0) return false;
                        for (uint32_t e = 0u; e < lt->entry_count; e++) {
                            const EraLineEntry *entry = &lt->entries[e];
                            if (fprintf(out, "line_table.%" PRIu32 ".entry.%" PRIu32 ".ip_offset=%" PRIu32 "\n", t, e, entry->ip_offset) < 0) {
                                return false;
                            }
                            if (fprintf(out, "line_table.%" PRIu32 ".entry.%" PRIu32 ".source_index=%" PRIu32 "\n", t, e, entry->source_index) < 0) {
                                return false;
                            }
                            if (fprintf(out, "line_table.%" PRIu32 ".entry.%" PRIu32 ".line=%" PRIu32 "\n", t, e, entry->line) < 0) {
                                return false;
                            }
                        }
                    }
                }
            }
        }
    }

    return !ferror(out);
}
