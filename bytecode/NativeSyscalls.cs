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

        // v1.3 expanded syscalls (32..63)
        public const ushort StrFromInt = 32;
        public const ushort StrFromLong = 33;
        public const ushort StrFromFloat = 34;
        public const ushort StrFromBool = 35;
        public const ushort StrUpper = 36;
        public const ushort StrLower = 37;
        public const ushort StrTrim = 38;
        public const ushort StrReplace = 39;
        public const ushort StrIndexOf = 40;
        public const ushort StrLastIndexOf = 41;
        public const ushort StrSplit = 42;
        public const ushort StrToI64 = 43;
        public const ushort StrIsF64 = 44;
        public const ushort StrToF64 = 45;
        public const ushort StrIsI64 = 46;
        public const ushort ListRemoveAt = 47;
        public const ushort ListClear = 48;
        public const ushort SysSleepMs = 49;
        public const ushort TimeFormatIso = 50;
        public const ushort TimeUtcPart = 51;
        public const ushort FileIsDir = 52;
        public const ushort FileListDir = 53;
        public const ushort FileMakeDirs = 54;
        public const ushort MathCbrt = 55;
        public const ushort MathHypot = 56;
        public const ushort MathAsin = 57;
        public const ushort MathAcos = 58;
        public const ushort MathAtan = 59;
        public const ushort SysNowMillisI64 = 60;
        public const ushort SysNowNanosI64 = 61;
        public const ushort StrHashCode = 62;
        public const ushort StrToHex = 63;

        // v0.3.0 EDK core syscalls (64..77)
        public const ushort RegexIsMatch = 64;
        public const ushort RegexFindAll = 65;
        public const ushort RegexReplace = 66;
        public const ushort RegexSplit = 67;
        public const ushort SecSha256 = 68;
        public const ushort SecSha512 = 69;
        public const ushort SecHmacSha256 = 70;
        public const ushort SecBase64Encode = 71;
        public const ushort SecBase64Decode = 72;
        public const ushort SecUuidV4 = 73;
        public const ushort SecRandomHex = 74;
        public const ushort CompilerCheckSource = 75;
        public const ushort CompilerBuildFile = 76;
        public const ushort CompilerRunFile = 77;

        // v1.4 char and error support syscalls (78+)
        public const ushort StrFromChar = 78;

        // v1.5 generic Nebula bridge syscalls (79..84)
        public const ushort NebulaOpen = 79;
        public const ushort NebulaCall = 80;
        public const ushort NebulaCallBin = 81;
        public const ushort NebulaClose = 82;
        public const ushort NebulaInfo = 83;
        public const ushort NebulaAvailable = 84;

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
                new NativeSyscallDesc(StrJoin, "_str_join", ReturnKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),

                // v1.3 expanded syscalls (32..63)
                new NativeSyscallDesc(StrFromInt, "_str_from_int", ReturnKind.ObjectRef, ErabValueKind.Int32),
                new NativeSyscallDesc(StrFromLong, "_str_from_long", ReturnKind.ObjectRef, ErabValueKind.Int64),
                new NativeSyscallDesc(StrFromFloat, "_str_from_float", ReturnKind.ObjectRef, ErabValueKind.Float32),
                new NativeSyscallDesc(StrFromBool, "_str_from_bool", ReturnKind.ObjectRef, ErabValueKind.Bool),
                new NativeSyscallDesc(StrUpper, "_str_upper", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrLower, "_str_lower", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrTrim, "_str_trim", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrReplace, "_str_replace", ReturnKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrIndexOf, "_str_index_of", ReturnKind.Int32, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrLastIndexOf, "_str_last_index_of", ReturnKind.Int32, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrSplit, "_str_split", ReturnKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrToI64, "_str_to_i64", ReturnKind.Int64, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrIsF64, "_str_is_f64", ReturnKind.Bool, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrToF64, "_str_to_f64", ReturnKind.Number, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrIsI64, "_str_is_i64", ReturnKind.Bool, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(ListRemoveAt, "_list_remove_at", ReturnKind.Void, ErabValueKind.ObjectRef, ErabValueKind.Int32),
                new NativeSyscallDesc(ListClear, "_list_clear", ReturnKind.Void, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(SysSleepMs, "_sys_sleep_ms", ReturnKind.Void, ErabValueKind.Int64),
                new NativeSyscallDesc(TimeFormatIso, "_time_format_iso", ReturnKind.ObjectRef, ErabValueKind.Int64),
                new NativeSyscallDesc(TimeUtcPart, "_time_utc_part", ReturnKind.Int32, ErabValueKind.Int64, ErabValueKind.Int32),
                new NativeSyscallDesc(FileIsDir, "_file_is_dir", ReturnKind.Bool, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(FileListDir, "_file_list_dir", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(FileMakeDirs, "_file_make_dirs", ReturnKind.Void, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(MathCbrt, "_math_cbrt", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathHypot, "_math_hypot", ReturnKind.Number, ErabValueKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathAsin, "_math_asin", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathAcos, "_math_acos", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(MathAtan, "_math_atan", ReturnKind.Number, ErabValueKind.Number),
                new NativeSyscallDesc(SysNowMillisI64, "_sys_now_millis_i64", ReturnKind.Int64),
                new NativeSyscallDesc(SysNowNanosI64, "_sys_now_nanos_i64", ReturnKind.Int64),
                new NativeSyscallDesc(StrHashCode, "_str_hash_code", ReturnKind.Int32, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(StrToHex, "_str_to_hex", ReturnKind.ObjectRef, ErabValueKind.Int64),

                // v0.3.0 EDK core syscalls (64..77)
                new NativeSyscallDesc(RegexIsMatch, "_regex_is_match", ReturnKind.Bool, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(RegexFindAll, "_regex_find_all", ReturnKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(RegexReplace, "_regex_replace", ReturnKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(RegexSplit, "_regex_split", ReturnKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(SecSha256, "_sec_sha256", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(SecSha512, "_sec_sha512", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(SecHmacSha256, "_sec_hmac_sha256", ReturnKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(SecBase64Encode, "_sec_base64_encode", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(SecBase64Decode, "_sec_base64_decode", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(SecUuidV4, "_sec_uuid_v4", ReturnKind.ObjectRef),
                new NativeSyscallDesc(SecRandomHex, "_sec_random_hex", ReturnKind.ObjectRef, ErabValueKind.Int32),
                new NativeSyscallDesc(CompilerCheckSource, "_compiler_check_source", ReturnKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(CompilerBuildFile, "_compiler_build_file", ReturnKind.Int32, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(CompilerRunFile, "_compiler_run_file", ReturnKind.Int32, ErabValueKind.ObjectRef),

                // v1.4 char and error support syscalls (78+)
                new NativeSyscallDesc(StrFromChar, "_str_from_char", ReturnKind.ObjectRef, ErabValueKind.Int32),

                // v1.5 generic Nebula bridge syscalls (79..84)
                new NativeSyscallDesc(NebulaOpen, "_nebula_open", ReturnKind.Int64, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(NebulaCall, "_nebula_call", ReturnKind.ObjectRef, ErabValueKind.Int64, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(NebulaCallBin, "_nebula_call_bin", ReturnKind.ObjectRef, ErabValueKind.Int64, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(NebulaClose, "_nebula_close", ReturnKind.Void, ErabValueKind.Int64),
                new NativeSyscallDesc(NebulaInfo, "_nebula_info", ReturnKind.ObjectRef, ErabValueKind.ObjectRef),
                new NativeSyscallDesc(NebulaAvailable, "_nebula_available", ReturnKind.Bool, ErabValueKind.ObjectRef)
            };
        }

        private static Dictionary<string, NativeSyscallDesc> BuildByName(NativeSyscallDesc[] entries)
        {
            var dict = new Dictionary<string, NativeSyscallDesc>(entries.Length + 6, StringComparer.Ordinal);
            for (int i = 0; i < entries.Length; i++)
            {
                dict.Add(entries[i].Name, entries[i]);
            }
            // One-release compatibility aliases for legacy Space bridge syscall names (same IDs 79..84).
            dict.Add("_space_open", entries[NebulaOpen]);
            dict.Add("_space_call", entries[NebulaCall]);
            dict.Add("_space_call_bin", entries[NebulaCallBin]);
            dict.Add("_space_close", entries[NebulaClose]);
            dict.Add("_space_info", entries[NebulaInfo]);
            dict.Add("_space_available", entries[NebulaAvailable]);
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
