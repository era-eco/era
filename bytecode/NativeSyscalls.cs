using System;
using System.Collections.Generic;

namespace Era.M1.Bytecode
{
    public sealed class NativeSyscallDesc
    {
        public readonly ushort Id;
        public readonly string Name;
        public readonly ReturnKind ReturnKind;
        public readonly ErabValueKind[] ParamKinds;

        public NativeSyscallDesc(ushort id, string name, ReturnKind returnKind, params ErabValueKind[] paramKinds)
        {
            Id = id;
            Name = name;
            ReturnKind = returnKind;
            ParamKinds = paramKinds ?? new ErabValueKind[0];
        }
    }

    /// <summary>
    /// Immutable catalog of Milestone 4+ VM native syscalls verified identically by
    /// the compiler, bytecode validator, and virtual machine.
    /// </summary>
    public static class NativeSyscalls
    {
        public const ushort SysExit = 0;
        public const ushort SysClockMillis = 1;
        public const ushort SysClockNanos = 2;
        public const ushort SysGetenv = 3;
        public const ushort SysArgCount = 4;
        public const ushort SysArgGet = 5;
        public const ushort IoPrint = 6;
        public const ushort IoReadLine = 7;
        public const ushort IoReadByte = 8;
        public const ushort IoWriteByte = 9;
        public const ushort FileExists = 10;
        public const ushort FileReadText = 11;
        public const ushort FileWriteText = 12;
        public const ushort FileAppendText = 13;
        public const ushort FileDelete = 14;
        public const ushort FileReadBytes = 15;
        public const ushort FileWriteBytes = 16;
        public const ushort MathSqrt = 17;
        public const ushort MathPow = 18;
        public const ushort MathSin = 19;
        public const ushort MathCos = 20;
        public const ushort MathTan = 21;
        public const ushort MathAtan2 = 22;
        public const ushort MathLog = 23;
        public const ushort MathExp = 24;
        public const ushort MathFloor = 25;
        public const ushort MathCeil = 26;
        public const ushort MathRound = 27;
        public const ushort MathRandom = 28;
        public const ushort StrFromNumber = 29;
        public const ushort StrFromByte = 30;
        public const ushort StrJoin = 31;

        private static readonly NativeSyscallDesc[] Table = BuildTable();
        private static readonly Dictionary<string, NativeSyscallDesc> ByName = BuildByName(Table);

        private static NativeSyscallDesc[] BuildTable()
        {
            return new NativeSyscallDesc[]
            {
                new NativeSyscallDesc(SysExit, "_sys_exit", ReturnKind.Void, ErabValueKind.Number),
                new NativeSyscallDesc(SysClockMillis, "_sys_clock_millis", ReturnKind.Number),
                new NativeSyscallDesc(SysClockNanos, "_sys_clock_nanos", ReturnKind.Number),
                new NativeSyscallDesc(SysGetenv, "_sys_getenv", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(SysArgCount, "_sys_arg_count", ReturnKind.Number),
                new NativeSyscallDesc(SysArgGet, "_sys_arg_get", ReturnKind.ObjectRef, ErabValueKind.Number),
                new NativeSyscallDesc(IoPrint, "_io_print", ReturnKind.Void, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(IoReadLine, "_io_read_line", ReturnKind.ObjectRef),
                new NativeSyscallDesc(IoReadByte, "_io_read_byte", ReturnKind.Number),
                new NativeSyscallDesc(IoWriteByte, "_io_write_byte", ReturnKind.Void, ErabValueKind.Number),
                new NativeSyscallDesc(FileExists, "_file_exists", ReturnKind.Bool, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(FileReadText, "_file_read_text", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(FileWriteText, "_file_write_text", ReturnKind.Void, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(FileAppendText, "_file_append_text", ReturnKind.Void, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(FileDelete, "_file_delete", ReturnKind.Bool, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(FileReadBytes, "_file_read_bytes", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(FileWriteBytes, "_file_write_bytes", ReturnKind.Void, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(MathSqrt, "_math_sqrt", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathPow, "_math_pow", ReturnKind.Number, ErabValueKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathSin, "_math_sin", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathCos, "_math_cos", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathTan, "_math_tan", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathAtan2, "_math_atan2", ReturnKind.Number, ErabValueKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathLog, "_math_log", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathExp, "_math_exp", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathFloor, "_math_floor", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathCeil, "_math_ceil", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathRound, "_math_round", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathRandom, "_math_random", ReturnKind.Number),
                new NativeSyscallDesc(StrFromNumber, "_str_from_number", ReturnKind.ObjectRef, ErabValueKind.Number),
                new NativeSyscallDesc(StrFromByte, "_str_from_byte", ReturnKind.ObjectRef, ErabValueKind.Number),
                new NativeSyscallDesc(StrJoin, "_str_join", ReturnKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef)
            };
        }

        private static Dictionary<string, NativeSyscallDesc> BuildByName(NativeSyscallDesc[] entries)
        {
            var dict = new Dictionary<string, NativeSyscallDesc>(entries.Length, StringComparer.Ordinal);
            for (int i = 0; i < entries.Length; i++)
            {
                dict.Add(entries[i].Name, entries[i]);
            }
            return dict;
        }

        public static bool TryGet(ushort id, out NativeSyscallDesc desc)
        {
            if (id < Table.Length)
            {
                desc = Table[id];
                return true;
            }
            desc = null;
            return false;
        }

        public static bool TryGetByName(string name, out NativeSyscallDesc desc)
        {
            if (string.IsNullOrEmpty(name))
            {
                desc = null;
                return false;
            }
            return ByName.TryGetValue(name, out desc);
        }
    }
}
