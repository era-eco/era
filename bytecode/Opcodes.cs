namespace Era.M1.Bytecode
{
    public enum Opcode : byte
    {
        NOP = 0x00,
        LOADK = 0x01,
        MOVE = 0x02,
        ADD = 0x03,
        SUB = 0x04,
        MUL = 0x05,
        DIV = 0x06,
        NEG = 0x07,
        CALL = 0x08,
        RET = 0x09,
        PRINT = 0x0A,
        HALT = 0x0B,

        // Milestone 3 (v1.1) control flow and boolean instructions
        MOD = 0x0C,
        LOADB = 0x0D,
        NOT = 0x0E,
        CMPEQ = 0x0F,
        CMPNE = 0x10,
        CMPLT = 0x11,
        CMPLE = 0x12,
        CMPGT = 0x13,
        CMPGE = 0x14,
        JMP = 0x15,
        JMP_IF_FALSE = 0x16,
        PRINT_BOOL = 0x17,

        // Milestone 3 (v1.1) strings, lists, objects, and heap references
        LOADNULL = 0x18,
        LOADS = 0x19,
        STRCONCAT = 0x1A,
        STRLEN = 0x1B,
        STRBYTE = 0x1C,
        STRSLICE = 0x1D,
        NEWLIST = 0x1E,
        LISTADD = 0x1F,
        LISTGET = 0x20,
        LISTSET = 0x21,
        LISTLEN = 0x22,
        NEWOBJ = 0x23,
        GETFIELD = 0x24,
        SETFIELD = 0x25,
        PRINT_STR = 0x26,
        PRINT_OBJ = 0x27,

        // Milestone 4 (v1.2) native syscalls and first-class closures
        SYSCALL = 0x28,
        MKCLOSURE = 0x29,
        CALL_INDIRECT = 0x2A,
        GETCAPTURE = 0x2B,

        // v1.3 typed 32/64-bit integer and 32-bit float instructions
        LOADI32 = 0x2C,
        LOADI64 = 0x2D,
        LOADF32 = 0x2E,
        ADDI = 0x2F,
        SUBI = 0x30,
        MULI = 0x31,
        DIVI = 0x32,
        MODI = 0x33,
        NEGI = 0x34,
        ADDL = 0x35,
        SUBL = 0x36,
        MULL = 0x37,
        DIVL = 0x38,
        MODL = 0x39,
        NEGL = 0x3A,
        ADDF = 0x3B,
        SUBF = 0x3C,
        MULF = 0x3D,
        DIVF = 0x3E,
        MODF = 0x3F,
        NEGF = 0x40,
        CMPEQ_I = 0x41,
        CMPNE_I = 0x42,
        CMPLT_I = 0x43,
        CMPLE_I = 0x44,
        CMPGT_I = 0x45,
        CMPGE_I = 0x46,
        CMPEQ_L = 0x47,
        CMPNE_L = 0x48,
        CMPLT_L = 0x49,
        CMPLE_L = 0x4A,
        CMPGT_L = 0x4B,
        CMPGE_L = 0x4C,
        CMPEQ_F = 0x4D,
        CMPNE_F = 0x4E,
        CMPLT_F = 0x4F,
        CMPLE_F = 0x50,
        CMPGT_F = 0x51,
        CMPGE_F = 0x52,
        CONV = 0x53,
        PRINT_I32 = 0x54,
        PRINT_I64 = 0x55,
        PRINT_F32 = 0x56,

        // v1.4 exception handling and char output
        THROW = 0x57,
        PRINT_CHAR = 0x58,

        // v1.7 OOP Phase A runtime type check and checked cast
        ISTYPE = 0x59,
        CASTTYPE = 0x5A
    }

    public enum ConstTag : byte
    {
        Number = 1,
        Utf8String = 2,
        Int64 = 3,
        Float32 = 4
    }

    public enum ReturnKind : byte
    {
        Void = 0,
        Number = 1,
        Bool = 2,
        ObjectRef = 3,
        Int32 = 4,
        Int64 = 5,
        Float32 = 6
    }

    public enum ErabValueKind : byte
    {
        Void = 0,
        Number = 1,
        ObjectRef = 2,
        Bool = 3,
        Int32 = 4,
        Int64 = 5,
        Float32 = 6
    }

    public enum ConvKind : byte
    {
        I2L = 1,
        I2F = 2,
        I2D = 3,
        L2I = 4,
        L2F = 5,
        L2D = 6,
        F2I = 7,
        F2L = 8,
        F2D = 9,
        D2I = 10,
        D2L = 11,
        D2F = 12,
        I2B = 13,
        I2S = 14,
        I2C = 15
    }
}
