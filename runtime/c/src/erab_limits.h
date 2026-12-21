#ifndef ERA_ERAB_LIMITS_H
#define ERA_ERAB_LIMITS_H

/* Default limits matching loader/LoaderLimits.cs exactly. */
#define ERA_LIMIT_DEFAULT_MAX_FILE_BYTES             (16u * 1024u * 1024u)
#define ERA_LIMIT_DEFAULT_MAX_SYMBOLS                65536u
#define ERA_LIMIT_DEFAULT_MAX_SYMBOL_BYTES           65536u
#define ERA_LIMIT_DEFAULT_MAX_CONSTANTS              65536u
#define ERA_LIMIT_DEFAULT_MAX_FUNCTIONS              65536u
#define ERA_LIMIT_DEFAULT_MAX_INSTRUCTIONS           1048576u
#define ERA_LIMIT_DEFAULT_MAX_REGISTERS_PER_FUNCTION 1024u
#define ERA_LIMIT_DEFAULT_MAX_SOURCE_FILES           65536u
#define ERA_LIMIT_DEFAULT_MAX_LINE_ENTRIES           1048576u

/* Upper bounds enforced by LoaderLimits constructor. */
#define ERA_LIMIT_MAX_FILE_BYTES_UPPER               (16u * 1024u * 1024u)
#define ERA_LIMIT_MAX_SYMBOL_BYTES_UPPER             (16u * 1024u * 1024u)
#define ERA_LIMIT_MAX_CONSTANTS_UPPER                65536u
#define ERA_LIMIT_MAX_FUNCTIONS_UPPER                65536u
#define ERA_LIMIT_MAX_REGISTERS_UPPER                65535u
#define ERA_LIMIT_MAX_SOURCE_FILES_UPPER             65536u

/* Hard format limits from ErabReader.cs and ErabValidator.cs. */
#define ERA_LIMIT_MAX_SIGNATURES                     256u
#define ERA_LIMIT_MAX_SIGNATURE_PARAMS               254u
#define ERA_LIMIT_MAX_FUNCTION_ARITY                 255u
#define ERA_LIMIT_MAX_TYPE_FIELDS                    65535u
#define ERA_LIMIT_MAX_DIAGNOSTICS                    256u

#endif /* ERA_ERAB_LIMITS_H */
