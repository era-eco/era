using System;
using System.Collections.Generic;

namespace Era.M1.Bytecode
{
    public struct ConstantEntry
    {
        public readonly ConstTag Tag;
        public readonly double NumberValue;
        public readonly uint StringSymIdx;

        public ConstantEntry(ConstTag tag, double numberValue, uint stringSymIdx)
        {
            Tag = tag;
            NumberValue = numberValue;
            StringSymIdx = stringSymIdx;
        }

        public static ConstantEntry FromNumber(double value)
        {
            return new ConstantEntry(ConstTag.Number, value, 0);
        }

        public static ConstantEntry FromStringSym(uint symIdx)
        {
            return new ConstantEntry(ConstTag.Utf8String, 0.0, symIdx);
        }
    }

    public sealed class FunctionEntry
    {
        public uint NameSymIdx;
        public ushort Arity;
        public ReturnKind ReturnKind;
        public byte Reserved;
        public ushort RegisterCount;
        public ushort Reserved2;
        public uint CodeOffset;
        public uint CodeLength;
        public uint Reserved3;
        public ErabValueKind[] ParamKinds;

        public FunctionEntry()
        {
        }

        public FunctionEntry(
            uint nameSymIdx,
            ushort arity,
            ReturnKind returnKind,
            ushort registerCount,
            uint codeOffset,
            uint codeLength)
            : this(nameSymIdx, arity, returnKind, registerCount, codeOffset, codeLength, null)
        {
        }

        public FunctionEntry(
            uint nameSymIdx,
            ushort arity,
            ReturnKind returnKind,
            ushort registerCount,
            uint codeOffset,
            uint codeLength,
            ErabValueKind[] paramKinds)
        {
            NameSymIdx = nameSymIdx;
            Arity = arity;
            ReturnKind = returnKind;
            Reserved = 0;
            RegisterCount = registerCount;
            Reserved2 = 0;
            CodeOffset = codeOffset;
            CodeLength = codeLength;
            Reserved3 = 0;
            ParamKinds = paramKinds;
        }
    }

    public sealed class ErabFieldDesc
    {
        public uint NameSymIdx;
        public ErabValueKind Kind;

        public ErabFieldDesc()
        {
        }

        public ErabFieldDesc(uint nameSymIdx, ErabValueKind kind)
        {
            NameSymIdx = nameSymIdx;
            Kind = kind;
        }
    }

    public sealed class ErabTypeDesc
    {
        public uint NameSymIdx;
        public readonly List<ErabFieldDesc> Fields;

        public ErabTypeDesc()
        {
            Fields = new List<ErabFieldDesc>();
        }

        public ErabTypeDesc(uint nameSymIdx)
        {
            NameSymIdx = nameSymIdx;
            Fields = new List<ErabFieldDesc>();
        }
    }

    public sealed class ErabFuncSig
    {
        public ReturnKind ReturnKind;
        public ErabValueKind[] ParamKinds;

        public ErabFuncSig()
        {
            ParamKinds = new ErabValueKind[0];
        }

        public ErabFuncSig(ReturnKind returnKind, ErabValueKind[] paramKinds)
        {
            ReturnKind = returnKind;
            ParamKinds = paramKinds ?? new ErabValueKind[0];
        }
    }

    public sealed class ErabModule
    {
        public const ushort CurrentMajorVersion = 1;
        public const ushort CurrentMinorVersion = 0;
        public const ushort V11MinorVersion = 1;
        public const ushort V12MinorVersion = 2;
        public const int MaxFileBytes = 16 * 1024 * 1024;

        public byte[] Magic;
        public ushort MajorVersion;
        public ushort MinorVersion;
        public uint Flags;
        public int EntryFuncIndex;

        public readonly List<string> Symbols;
        public readonly List<ConstantEntry> Constants;
        public readonly List<FunctionEntry> Functions;
        public readonly List<Instruction> Instructions;
        public readonly List<ErabTypeDesc> Types;
        public readonly List<ErabFuncSig> Signatures;

        private readonly Dictionary<string, uint> _symbolLookup;
        private readonly Dictionary<long, ushort> _numberConstLookup;
        private readonly Dictionary<uint, ushort> _stringConstLookup;
        private readonly Dictionary<string, byte> _sigLookup;

        public ErabModule()
        {
            Magic = new byte[] { 0x45, 0x52, 0x41, 0x42 };
            MajorVersion = CurrentMajorVersion;
            MinorVersion = CurrentMinorVersion;
            Flags = 0;
            EntryFuncIndex = -1;

            Symbols = new List<string>();
            Constants = new List<ConstantEntry>();
            Functions = new List<FunctionEntry>();
            Instructions = new List<Instruction>();
            Types = new List<ErabTypeDesc>();
            Signatures = new List<ErabFuncSig>();

            _symbolLookup = new Dictionary<string, uint>(StringComparer.Ordinal);
            _numberConstLookup = new Dictionary<long, ushort>();
            _stringConstLookup = new Dictionary<uint, ushort>();
            _sigLookup = new Dictionary<string, byte>(StringComparer.Ordinal);
        }

        public uint InternSymbol(string value)
        {
            if (value == null)
            {
                value = string.Empty;
            }

            uint existing;
            if (_symbolLookup.TryGetValue(value, out existing))
            {
                return existing;
            }

            uint idx = (uint)Symbols.Count;
            Symbols.Add(value);
            _symbolLookup[value] = idx;
            return idx;
        }

        public ushort AddNumberConstant(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            ushort existing;
            if (_numberConstLookup.TryGetValue(bits, out existing))
            {
                return existing;
            }

            if (Constants.Count >= ushort.MaxValue + 1)
            {
                throw new InvalidOperationException("Constant pool exceeds 65536 entries.");
            }

            ushort idx = (ushort)Constants.Count;
            Constants.Add(ConstantEntry.FromNumber(value));
            _numberConstLookup[bits] = idx;
            return idx;
        }

        public ushort AddStringConstant(string value)
        {
            uint symIdx = InternSymbol(value);
            ushort existing;
            if (_stringConstLookup.TryGetValue(symIdx, out existing))
            {
                return existing;
            }

            if (Constants.Count >= ushort.MaxValue + 1)
            {
                throw new InvalidOperationException("Constant pool exceeds 65536 entries.");
            }

            ushort idx = (ushort)Constants.Count;
            Constants.Add(ConstantEntry.FromStringSym(symIdx));
            _stringConstLookup[symIdx] = idx;
            return idx;
        }

        public byte AddSignature(ReturnKind returnKind, ErabValueKind[] paramKinds)
        {
            ErabValueKind[] safeParams = paramKinds ?? new ErabValueKind[0];
            char[] keyChars = new char[2 + safeParams.Length];
            keyChars[0] = (char)('0' + (int)returnKind);
            keyChars[1] = ':';
            for (int i = 0; i < safeParams.Length; i++)
            {
                keyChars[2 + i] = (char)('0' + (int)safeParams[i]);
            }
            string key = new string(keyChars);

            byte existing;
            if (_sigLookup.TryGetValue(key, out existing))
            {
                return existing;
            }

            if (Signatures.Count >= 256)
            {
                throw new InvalidOperationException("Closure signature table exceeds 256 entries.");
            }

            byte idx = (byte)Signatures.Count;
            ErabValueKind[] copy = new ErabValueKind[safeParams.Length];
            Array.Copy(safeParams, copy, safeParams.Length);
            Signatures.Add(new ErabFuncSig(returnKind, copy));
            _sigLookup[key] = idx;
            return idx;
        }
    }
}
