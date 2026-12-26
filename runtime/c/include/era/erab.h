#ifndef ERA_ERAB_H
#define ERA_ERAB_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>

#ifdef __cplusplus
extern "C" {
#endif

/* Format versions supported by the C# loader (v1.0 through v1.7). */
#define ERA_ERAB_MAJOR_VERSION      1u
#define ERA_ERAB_V10_MINOR_VERSION  0u
#define ERA_ERAB_V11_MINOR_VERSION  1u
#define ERA_ERAB_V12_MINOR_VERSION  2u
#define ERA_ERAB_V13_MINOR_VERSION  3u
#define ERA_ERAB_V14_MINOR_VERSION  4u
#define ERA_ERAB_V15_MINOR_VERSION  5u
#define ERA_ERAB_V16_MINOR_VERSION  6u
#define ERA_ERAB_V17_MINOR_VERSION  7u

#define ERA_ERAB_HEADER_SIZE        32u
#define ERA_ERAB_MAX_FILE_BYTES_CAP (16u * 1024u * 1024u)

typedef enum EraOpcode {
    ERA_OP_NOP           = 0x00,
    ERA_OP_LOADK         = 0x01,
    ERA_OP_MOVE          = 0x02,
    ERA_OP_ADD           = 0x03,
    ERA_OP_SUB           = 0x04,
    ERA_OP_MUL           = 0x05,
    ERA_OP_DIV           = 0x06,
    ERA_OP_NEG           = 0x07,
    ERA_OP_CALL          = 0x08,
    ERA_OP_RET           = 0x09,
    ERA_OP_PRINT         = 0x0A,
    ERA_OP_HALT          = 0x0B,

    /* v1.1 control flow and booleans */
    ERA_OP_MOD           = 0x0C,
    ERA_OP_LOADB         = 0x0D,
    ERA_OP_NOT           = 0x0E,
    ERA_OP_CMPEQ         = 0x0F,
    ERA_OP_CMPNE         = 0x10,
    ERA_OP_CMPLT         = 0x11,
    ERA_OP_CMPLE         = 0x12,
    ERA_OP_CMPGT         = 0x13,
    ERA_OP_CMPGE         = 0x14,
    ERA_OP_JMP           = 0x15,
    ERA_OP_JMP_IF_FALSE  = 0x16,
    ERA_OP_PRINT_BOOL    = 0x17,

    /* v1.1 strings, lists, objects, and heap references */
    ERA_OP_LOADNULL      = 0x18,
    ERA_OP_LOADS         = 0x19,
    ERA_OP_STRCONCAT     = 0x1A,
    ERA_OP_STRLEN        = 0x1B,
    ERA_OP_STRBYTE       = 0x1C,
    ERA_OP_STRSLICE      = 0x1D,
    ERA_OP_NEWLIST       = 0x1E,
    ERA_OP_LISTADD       = 0x1F,
    ERA_OP_LISTGET       = 0x20,
    ERA_OP_LISTSET       = 0x21,
    ERA_OP_LISTLEN       = 0x22,
    ERA_OP_NEWOBJ        = 0x23,
    ERA_OP_GETFIELD      = 0x24,
    ERA_OP_SETFIELD      = 0x25,
    ERA_OP_PRINT_STR     = 0x26,
    ERA_OP_PRINT_OBJ     = 0x27,

    /* v1.2 native syscalls and closures */
    ERA_OP_SYSCALL       = 0x28,
    ERA_OP_MKCLOSURE     = 0x29,
    ERA_OP_CALL_INDIRECT = 0x2A,
    ERA_OP_GETCAPTURE    = 0x2B,

    /* v1.3 typed 32/64-bit integer and 32-bit float instructions */
    ERA_OP_LOADI32       = 0x2C,
    ERA_OP_LOADI64       = 0x2D,
    ERA_OP_LOADF32       = 0x2E,
    ERA_OP_ADDI          = 0x2F,
    ERA_OP_SUBI          = 0x30,
    ERA_OP_MULI          = 0x31,
    ERA_OP_DIVI          = 0x32,
    ERA_OP_MODI          = 0x33,
    ERA_OP_NEGI          = 0x34,
    ERA_OP_ADDL          = 0x35,
    ERA_OP_SUBL          = 0x36,
    ERA_OP_MULL          = 0x37,
    ERA_OP_DIVL          = 0x38,
    ERA_OP_MODL          = 0x39,
    ERA_OP_NEGL          = 0x3A,
    ERA_OP_ADDF          = 0x3B,
    ERA_OP_SUBF          = 0x3C,
    ERA_OP_MULF          = 0x3D,
    ERA_OP_DIVF          = 0x3E,
    ERA_OP_MODF          = 0x3F,
    ERA_OP_NEGF          = 0x40,
    ERA_OP_CMPEQ_I       = 0x41,
    ERA_OP_CMPNE_I       = 0x42,
    ERA_OP_CMPLT_I       = 0x43,
    ERA_OP_CMPLE_I       = 0x44,
    ERA_OP_CMPGT_I       = 0x45,
    ERA_OP_CMPGE_I       = 0x46,
    ERA_OP_CMPEQ_L       = 0x47,
    ERA_OP_CMPNE_L       = 0x48,
    ERA_OP_CMPLT_L       = 0x49,
    ERA_OP_CMPLE_L       = 0x4A,
    ERA_OP_CMPGT_L       = 0x4B,
    ERA_OP_CMPGE_L       = 0x4C,
    ERA_OP_CMPEQ_F       = 0x4D,
    ERA_OP_CMPNE_F       = 0x4E,
    ERA_OP_CMPLT_F       = 0x4F,
    ERA_OP_CMPLE_F       = 0x50,
    ERA_OP_CMPGT_F       = 0x51,
    ERA_OP_CMPGE_F       = 0x52,
    ERA_OP_CONV          = 0x53,
    ERA_OP_PRINT_I32     = 0x54,
    ERA_OP_PRINT_I64     = 0x55,
    ERA_OP_PRINT_F32     = 0x56,

    /* v1.4 exception handling and char output */
    ERA_OP_THROW         = 0x57,
    ERA_OP_PRINT_CHAR    = 0x58,

    /* v1.7 OOP Phase A runtime type check and checked cast */
    ERA_OP_ISTYPE        = 0x59,
    ERA_OP_CASTTYPE      = 0x5A
} EraOpcode;

typedef enum EraConstTag {
    ERA_CONST_NUMBER      = 1,
    ERA_CONST_UTF8_STRING = 2,
    ERA_CONST_INT64       = 3,
    ERA_CONST_FLOAT32     = 4
} EraConstTag;

/* Note: ReturnKind has Bool=2, ObjectRef=3 (matches bytecode/Opcodes.cs). */
typedef enum EraReturnKind {
    ERA_RET_VOID       = 0,
    ERA_RET_NUMBER     = 1,
    ERA_RET_BOOL       = 2,
    ERA_RET_OBJECT_REF = 3,
    ERA_RET_INT32      = 4,
    ERA_RET_INT64      = 5,
    ERA_RET_FLOAT32    = 6
} EraReturnKind;

/* Note: ValueKind has ObjectRef=2, Bool=3 (matches bytecode/Opcodes.cs). */
typedef enum EraValueKind {
    ERA_VAL_VOID       = 0,
    ERA_VAL_NUMBER     = 1,
    ERA_VAL_OBJECT_REF = 2,
    ERA_VAL_BOOL       = 3,
    ERA_VAL_INT32      = 4,
    ERA_VAL_INT64      = 5,
    ERA_VAL_FLOAT32    = 6
} EraValueKind;

typedef enum EraConvKind {
    ERA_CONV_I2L = 1,
    ERA_CONV_I2F = 2,
    ERA_CONV_I2D = 3,
    ERA_CONV_L2I = 4,
    ERA_CONV_L2F = 5,
    ERA_CONV_L2D = 6,
    ERA_CONV_F2I = 7,
    ERA_CONV_F2L = 8,
    ERA_CONV_F2D = 9,
    ERA_CONV_D2I = 10,
    ERA_CONV_D2L = 11,
    ERA_CONV_D2F = 12,
    ERA_CONV_I2B = 13,
    ERA_CONV_I2S = 14,
    ERA_CONV_I2C = 15
} EraConvKind;

typedef struct EraLoaderLimits {
    uint32_t max_file_bytes;
    uint32_t max_symbols;
    uint32_t max_symbol_bytes;
    uint32_t max_constants;
    uint32_t max_functions;
    uint32_t max_instructions;
    uint32_t max_registers_per_function;
    uint32_t max_source_files;
    uint32_t max_line_entries;
} EraLoaderLimits;

typedef struct EraSymbol {
    char    *data;      /* UTF-8 bytes, NUL-terminated; may contain embedded NULs. */
    uint32_t byte_len;  /* Exact UTF-8 byte length (excluding trailing NUL). */
} EraSymbol;

typedef struct EraConstantEntry {
    uint8_t tag;
    union {
        double   number_value;
        uint32_t string_sym_idx;
        int64_t  int64_value;
        float    float32_value;
    } as;
} EraConstantEntry;

typedef struct EraFunctionEntry {
    uint32_t name_sym_idx;
    uint16_t arity;
    uint8_t  return_kind;
    uint8_t  reserved;
    uint16_t register_count;
    uint16_t reserved2;
    uint32_t code_offset;
    uint32_t code_length;
    uint32_t reserved3;
    uint8_t *param_kinds;       /* NULL if absent (v1.0 or arity == 0). */
    uint32_t param_kinds_count; /* Number of entries in param_kinds when non-NULL. */
} EraFunctionEntry;

typedef struct EraInstruction {
    uint8_t  op;
    uint8_t  aux;
    uint16_t a;
    uint16_t b;
    uint16_t c;
} EraInstruction;

typedef struct EraFieldDesc {
    uint32_t name_sym_idx;
    uint8_t  kind;
} EraFieldDesc;

typedef struct EraTypeDesc {
    uint32_t      name_sym_idx;
    EraFieldDesc *fields;
    uint32_t      field_count;
} EraTypeDesc;

typedef struct EraFuncSig {
    uint8_t  return_kind;
    uint8_t *param_kinds;
    uint32_t param_count;
} EraFuncSig;

typedef struct EraExceptionHandler {
    uint32_t func_index;
    uint32_t try_start_offset;
    uint32_t try_end_offset;
    uint32_t handler_offset;
    int32_t  catch_type_id;
    uint16_t catch_reg;
} EraExceptionHandler;

typedef struct EraSourceFile {
    uint32_t path_sym_idx;
    uint32_t line_count;
} EraSourceFile;

typedef struct EraLineEntry {
    uint32_t ip_offset;
    uint32_t source_index;
    uint32_t line;
} EraLineEntry;

typedef struct EraFunctionLineTable {
    uint32_t      func_index;
    EraLineEntry *entries;
    uint32_t      entry_count;
} EraFunctionLineTable;

typedef struct EraErabModule {
    uint8_t  magic[4];
    uint16_t major_version;
    uint16_t minor_version;
    uint32_t flags;
    int32_t  entry_func_index;

    EraSymbol            *symbols;
    uint32_t              symbol_count;

    EraConstantEntry     *constants;
    uint32_t              constant_count;

    EraFunctionEntry     *functions;
    uint32_t              function_count;

    EraInstruction       *instructions;
    uint32_t              instruction_count;

    EraTypeDesc          *types;
    uint32_t              type_count;

    EraFuncSig           *signatures;
    uint32_t              signature_count;

    EraExceptionHandler  *exception_handlers;
    uint32_t              exception_handler_count;

    EraSourceFile        *source_files;
    uint32_t              source_file_count;

    EraFunctionLineTable *line_tables;
    uint32_t              line_table_count;
} EraErabModule;

#define ERA_DIAG_CODE_MAX    64u
#define ERA_DIAG_MESSAGE_MAX 256u

typedef struct EraValidationDiagnostic {
    char    code[ERA_DIAG_CODE_MAX];
    char    message[ERA_DIAG_MESSAGE_MAX];
    int32_t function_index;
    int32_t instruction_ip;
} EraValidationDiagnostic;

typedef struct EraValidationResult {
    EraValidationDiagnostic *diagnostics;
    uint32_t                 count;
    uint32_t                 capacity;
} EraValidationResult;

/* Limits helpers */
EraLoaderLimits era_loader_limits_default(void);
bool era_loader_limits_valid(const EraLoaderLimits *limits, char *err_buf, size_t err_cap);

/* Module lifecycle */
void era_erab_module_init(EraErabModule *module);
void era_erab_module_free(EraErabModule *module);

/* Reader API */
bool era_erab_deserialize(
    const uint8_t         *data,
    size_t                 len,
    const EraLoaderLimits *limits,
    EraErabModule         *out_module,
    char                  *err_buf,
    size_t                 err_cap);

bool era_erab_read_file(
    const char            *path,
    const EraLoaderLimits *limits,
    EraErabModule         *out_module,
    char                  *err_buf,
    size_t                 err_cap);

/* Validator API */
void era_validation_result_init(EraValidationResult *res);
void era_validation_result_free(EraValidationResult *res);

bool era_erab_validate(
    const EraErabModule   *module,
    const EraLoaderLimits *limits,
    EraValidationResult   *out_result);

/* Canonical dump API (see runtime/c/DUMP_FORMAT.md). */
bool era_erab_dump(const EraErabModule *module, FILE *out);

#ifdef __cplusplus
}
#endif

#endif /* ERA_ERAB_H */
