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
        GETCAPTURE = 0x2B
    }

    public enum ConstTag : byte
    {
        Number = 1,
        Utf8String = 2
    }

    public enum ReturnKind : byte
    {
        Void = 0,
        Number = 1,
        Bool = 2,
        ObjectRef = 3
    }

    public enum ErabValueKind : byte
    {
        Void = 0,
        Number = 1,
        ObjectRef = 2,
        Bool = 3
    }
}
