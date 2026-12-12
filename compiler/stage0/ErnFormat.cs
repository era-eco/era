using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Era.Stage0
{
    public enum ErnConstKind : byte
    {
        Int64 = 1,
        Utf8String = 2,
        Bool = 3
    }

    public sealed class ErnConst
    {
        public ErnConstKind Kind;
        public long IntValue;
        public string StringValue;
        public bool BoolValue;
    }

    public sealed class ErnFieldDesc
    {
        public int NameConstIdx;
        public int TypeId;
        public int ByteOffset;
    }

    public sealed class ErnMethodDesc
    {
        public int NameConstIdx;
        public int IrFuncId;
        public bool IsStatic;
        public int ReturnTypeId;
        public List<int> ParamTypeIds = new List<int>();
        public List<int> ParamNameConstIds = new List<int>();
    }

    public sealed class ErnTypeDesc
    {
        public int TypeId;
        public int NameConstIdx;
        public int PackageConstIdx;
        public byte Flags; // bit 0: IsApplication, bit 1: IsService, bit 2: IsStdlib
        public int DefaultCtorFuncId = -1;
        public List<ErnFieldDesc> Fields = new List<ErnFieldDesc>();
        public List<ErnMethodDesc> Methods = new List<ErnMethodDesc>();
    }

    public enum ErnOp : byte
    {
        Nop = 0,
        ConstI64 = 1,      // dst, constIdx
        ConstStr = 2,      // dst, constIdx
        ConstBool = 3,     // dst, imm (0 or 1)
        ConstNull = 4,     // dst
        Mov = 5,           // dst, src

        AddI64 = 10,       // dst, a, b
        SubI64 = 11,       // dst, a, b
        MulI64 = 12,       // dst, a, b
        DivI64 = 13,       // dst, a, b
        ModI64 = 14,       // dst, a, b
        NegI64 = 15,       // dst, a

        CmpEq = 20,        // dst, a, b
        CmpNe = 21,        // dst, a, b
        CmpLt = 22,        // dst, a, b
        CmpLe = 23,        // dst, a, b
        CmpGt = 24,        // dst, a, b
        CmpGe = 25,        // dst, a, b
        NotBool = 26,      // dst, a

        ConcatStr = 30,    // dst, a, b
        EqStr = 31,        // dst, a, b
        NeStr = 32,        // dst, a, b
        IntToStr = 33,     // dst, a
        BoolToStr = 34,    // dst, a
        StrLen = 35,       // dst, s
        StrByteAt = 36,    // dst, s, idx
        StrSlice = 37,     // dst, s, start, len
        StrFromByte = 38,  // dst, code
        StrIndexOf = 39,   // dst, s, sub

        NewObj = 40,       // dst, typeId
        GetField = 41,     // dst, obj, byteOffset
        SetField = 42,     // obj, byteOffset, val
        ObjTypeId = 43,    // dst, obj

        NewList = 50,      // dst, elemTypeId
        ListAdd = 51,      // dst (newLen or -1), list, val
        ListGet = 52,      // dst, list, idx
        ListSet = 53,      // dst, list, idx, val
        ListLen = 54,      // dst, list

        PrintI64 = 60,     // src
        PrintStr = 61,     // src
        PrintBool = 62,    // src
        PrintObj = 63,     // src

        Label = 70,        // imm = labelId
        Jmp = 71,          // imm = labelId
        JmpIfFalse = 72,   // src, imm = labelId
        Call = 73,         // dst (-1 for void), fnId, args...
        CallIntrinsic = 74,// dst (-1 for void), intrinsicId, args...
        Ret = 75,          // src (-1 for void)
    }

    public enum ErnIntrinsic : int
    {
        IoReadByte = 1,
        IoWriteByte = 2,
        IoWriteStr = 3,
        SystemExit = 4,
        SystemClockMicros = 5,
        SystemReadFileText = 6,
        SystemWriteFileBytes = 7,
        SystemArgCount = 8,
        SystemArgGet = 9,
        SystemGetEnv = 10,

        NetListen = 20,
        NetAccept = 21,
        NetRecvStr = 22,
        NetSendStr = 23,
        NetClose = 24,

        TypeCount = 30,
        TypeName = 31,
        TypeIsService = 32,
        TypeNewDefault = 33,
        TypeMethodCount = 34,
        TypeMethodName = 35,
        TypeMethodParamCount = 36,
        TypeMethodParamName = 37,
        TypeMethodParamType = 38,
        TypeMethodReturnType = 39,
        TypeMethodInvoke = 40,
        TypeFieldCount = 41,
        TypeFieldName = 42,
        TypeFieldType = 43,
        ObjReadFieldByIndex = 44,
        StrToInt = 45,
        RawAsStr = 46,
        SystemFileExists = 47,
        ObjTypeId = 48,
        StrAsRaw = 49
    }

    public sealed class ErnInstr
    {
        public ErnOp Op;
        public int Dst;
        public int A;
        public int B;
        public int C;
        public List<int> Args = new List<int>();
        public int FileConstIdx = -1;
        public int Line;
        public int Column;
    }

    public sealed class ErnFunc
    {
        public int FuncId;
        public int NameConstIdx;
        public int OwnerTypeId; // -1 if top-level
        public int ReturnTypeId;
        public List<int> ParamTypeIds = new List<int>();
        public int LocalSlotCount;
        public List<ErnInstr> Instructions = new List<ErnInstr>();
    }

    public sealed class ErnModule
    {
        public const uint Magic = 0x4E415245; // "ERAN"
        public const int FormatVersion = 1;

        public uint Flags; // 1 = Application mode
        public int EntryFuncId = -1;
        public List<ErnConst> Constants = new List<ErnConst>();
        public List<ErnTypeDesc> Types = new List<ErnTypeDesc>();
        public List<ErnFunc> Functions = new List<ErnFunc>();

        private readonly Dictionary<string, int> _strPool = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<long, int> _intPool = new Dictionary<long, int>();

        public int AddStringConst(string value)
        {
            if (value == null) value = "";
            int idx;
            if (_strPool.TryGetValue(value, out idx)) return idx;
            idx = Constants.Count;
            Constants.Add(new ErnConst { Kind = ErnConstKind.Utf8String, StringValue = value });
            _strPool[value] = idx;
            return idx;
        }

        public int AddIntConst(long value)
        {
            int idx;
            if (_intPool.TryGetValue(value, out idx)) return idx;
            idx = Constants.Count;
            Constants.Add(new ErnConst { Kind = ErnConstKind.Int64, IntValue = value });
            _intPool[value] = idx;
            return idx;
        }

        public string GetString(int idx)
        {
            if (idx < 0 || idx >= Constants.Count) return "";
            return Constants[idx].StringValue ?? "";
        }

        public void WriteToFile(string path)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            using (FileStream fs = File.Create(path))
            using (BinaryWriter bw = new BinaryWriter(fs, Encoding.UTF8))
            {
                bw.Write(Magic);
                bw.Write(FormatVersion);
                bw.Write(Flags);
                bw.Write(EntryFuncId);
                long patchPos = fs.Position;
                bw.Write((uint)0); // ConstPoolOffset
                bw.Write((uint)0); // TypeTableOffset
                bw.Write((uint)0); // FuncTableOffset
                bw.Write((uint)0); // SourceMapOffset (embedded per-instruction here + marker)

                uint constOff = (uint)fs.Position;
                bw.Write(Constants.Count);
                for (int i = 0; i < Constants.Count; i++)
                {
                    ErnConst c = Constants[i];
                    bw.Write((byte)c.Kind);
                    if (c.Kind == ErnConstKind.Int64) bw.Write(c.IntValue);
                    else if (c.Kind == ErnConstKind.Utf8String)
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(c.StringValue ?? "");
                        bw.Write(bytes.Length);
                        bw.Write(bytes);
                    }
                    else bw.Write(c.BoolValue ? (byte)1 : (byte)0);
                }

                uint typeOff = (uint)fs.Position;
                bw.Write(Types.Count);
                for (int i = 0; i < Types.Count; i++)
                {
                    ErnTypeDesc t = Types[i];
                    bw.Write(t.TypeId);
                    bw.Write(t.NameConstIdx);
                    bw.Write(t.PackageConstIdx);
                    bw.Write(t.Flags);
                    bw.Write(t.DefaultCtorFuncId);
                    bw.Write(t.Fields.Count);
                    for (int f = 0; f < t.Fields.Count; f++)
                    {
                        bw.Write(t.Fields[f].NameConstIdx);
                        bw.Write(t.Fields[f].TypeId);
                        bw.Write(t.Fields[f].ByteOffset);
                    }
                    bw.Write(t.Methods.Count);
                    for (int m = 0; m < t.Methods.Count; m++)
                    {
                        ErnMethodDesc md = t.Methods[m];
                        bw.Write(md.NameConstIdx);
                        bw.Write(md.IrFuncId);
                        bw.Write(md.IsStatic ? (byte)1 : (byte)0);
                        bw.Write(md.ReturnTypeId);
                        bw.Write(md.ParamTypeIds.Count);
                        for (int p = 0; p < md.ParamTypeIds.Count; p++)
                        {
                            bw.Write(md.ParamTypeIds[p]);
                            bw.Write(p < md.ParamNameConstIds.Count ? md.ParamNameConstIds[p] : -1);
                        }
                    }
                }

                uint funcOff = (uint)fs.Position;
                bw.Write(Functions.Count);
                for (int i = 0; i < Functions.Count; i++)
                {
                    ErnFunc fn = Functions[i];
                    bw.Write(fn.FuncId);
                    bw.Write(fn.NameConstIdx);
                    bw.Write(fn.OwnerTypeId);
                    bw.Write(fn.ReturnTypeId);
                    bw.Write(fn.ParamTypeIds.Count);
                    for (int p = 0; p < fn.ParamTypeIds.Count; p++) bw.Write(fn.ParamTypeIds[p]);
                    bw.Write(fn.LocalSlotCount);
                    bw.Write(fn.Instructions.Count);
                    for (int k = 0; k < fn.Instructions.Count; k++)
                    {
                        ErnInstr ins = fn.Instructions[k];
                        bw.Write((byte)ins.Op);
                        bw.Write(ins.Dst);
                        bw.Write(ins.A);
                        bw.Write(ins.B);
                        bw.Write(ins.C);
                        bw.Write(ins.Args.Count);
                        for (int a = 0; a < ins.Args.Count; a++) bw.Write(ins.Args[a]);
                    }
                }

                uint srcMapOff = (uint)fs.Position;
                bw.Write(Functions.Count);
                for (int i = 0; i < Functions.Count; i++)
                {
                    ErnFunc fn = Functions[i];
                    bw.Write(fn.Instructions.Count);
                    for (int k = 0; k < fn.Instructions.Count; k++)
                    {
                        ErnInstr ins = fn.Instructions[k];
                        bw.Write(ins.FileConstIdx);
                        bw.Write(ins.Line);
                        bw.Write(ins.Column);
                    }
                }

                fs.Position = patchPos;
                bw.Write(constOff);
                bw.Write(typeOff);
                bw.Write(funcOff);
                bw.Write(srcMapOff);
            }
        }

        public static ErnModule ReadFromFile(string path)
        {
            ErnModule mod = new ErnModule();
            using (FileStream fs = File.OpenRead(path))
            using (BinaryReader br = new BinaryReader(fs, Encoding.UTF8))
            {
                uint magic = br.ReadUInt32();
                if (magic != Magic) throw new Exception("Invalid ERA Native Code (.ern) file: bad magic");
                int ver = br.ReadInt32();
                if (ver != FormatVersion) throw new Exception("Unsupported .ern version: " + ver);
                mod.Flags = br.ReadUInt32();
                mod.EntryFuncId = br.ReadInt32();
                uint constOff = br.ReadUInt32();
                uint typeOff = br.ReadUInt32();
                uint funcOff = br.ReadUInt32();
                uint srcMapOff = br.ReadUInt32();

                fs.Position = constOff;
                int constCount = br.ReadInt32();
                for (int i = 0; i < constCount; i++)
                {
                    ErnConstKind kind = (ErnConstKind)br.ReadByte();
                    ErnConst c = new ErnConst { Kind = kind };
                    if (kind == ErnConstKind.Int64) c.IntValue = br.ReadInt64();
                    else if (kind == ErnConstKind.Utf8String)
                    {
                        int len = br.ReadInt32();
                        byte[] bytes = br.ReadBytes(len);
                        c.StringValue = Encoding.UTF8.GetString(bytes);
                    }
                    else c.BoolValue = br.ReadByte() != 0;
                    mod.Constants.Add(c);
                }

                fs.Position = typeOff;
                int typeCount = br.ReadInt32();
                for (int i = 0; i < typeCount; i++)
                {
                    ErnTypeDesc t = new ErnTypeDesc();
                    t.TypeId = br.ReadInt32();
                    t.NameConstIdx = br.ReadInt32();
                    t.PackageConstIdx = br.ReadInt32();
                    t.Flags = br.ReadByte();
                    t.DefaultCtorFuncId = br.ReadInt32();
                    int fc = br.ReadInt32();
                    for (int f = 0; f < fc; f++)
                    {
                        t.Fields.Add(new ErnFieldDesc
                        {
                            NameConstIdx = br.ReadInt32(),
                            TypeId = br.ReadInt32(),
                            ByteOffset = br.ReadInt32()
                        });
                    }
                    int mc = br.ReadInt32();
                    for (int m = 0; m < mc; m++)
                    {
                        ErnMethodDesc md = new ErnMethodDesc();
                        md.NameConstIdx = br.ReadInt32();
                        md.IrFuncId = br.ReadInt32();
                        md.IsStatic = br.ReadByte() != 0;
                        md.ReturnTypeId = br.ReadInt32();
                        int pc = br.ReadInt32();
                        for (int p = 0; p < pc; p++)
                        {
                            md.ParamTypeIds.Add(br.ReadInt32());
                            md.ParamNameConstIds.Add(br.ReadInt32());
                        }
                        t.Methods.Add(md);
                    }
                    mod.Types.Add(t);
                }

                fs.Position = funcOff;
                int fnCount = br.ReadInt32();
                for (int i = 0; i < fnCount; i++)
                {
                    ErnFunc fn = new ErnFunc();
                    fn.FuncId = br.ReadInt32();
                    fn.NameConstIdx = br.ReadInt32();
                    fn.OwnerTypeId = br.ReadInt32();
                    fn.ReturnTypeId = br.ReadInt32();
                    int pc = br.ReadInt32();
                    for (int p = 0; p < pc; p++) fn.ParamTypeIds.Add(br.ReadInt32());
                    fn.LocalSlotCount = br.ReadInt32();
                    int ic = br.ReadInt32();
                    for (int k = 0; k < ic; k++)
                    {
                        ErnInstr ins = new ErnInstr();
                        ins.Op = (ErnOp)br.ReadByte();
                        ins.Dst = br.ReadInt32();
                        ins.A = br.ReadInt32();
                        ins.B = br.ReadInt32();
                        ins.C = br.ReadInt32();
                        int ac = br.ReadInt32();
                        for (int a = 0; a < ac; a++) ins.Args.Add(br.ReadInt32());
                        fn.Instructions.Add(ins);
                    }
                    mod.Functions.Add(fn);
                }

                if (srcMapOff < fs.Length)
                {
                    fs.Position = srcMapOff;
                    int smFnCount = br.ReadInt32();
                    for (int i = 0; i < smFnCount && i < mod.Functions.Count; i++)
                    {
                        int ic = br.ReadInt32();
                        for (int k = 0; k < ic && k < mod.Functions[i].Instructions.Count; k++)
                        {
                            ErnInstr ins = mod.Functions[i].Instructions[k];
                            ins.FileConstIdx = br.ReadInt32();
                            ins.Line = br.ReadInt32();
                            ins.Column = br.ReadInt32();
                        }
                    }
                }
            }
            return mod;
        }

        public string DumpSummary()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("ERA Native Code (.ern) v" + FormatVersion);
            sb.AppendLine("EntryFuncId: " + EntryFuncId + " | Flags: " + Flags);
            sb.AppendLine("Constants: " + Constants.Count + " | Types: " + Types.Count + " | Functions: " + Functions.Count);
            sb.AppendLine("--- Loaded Types ---");
            for (int i = 0; i < Types.Count; i++)
            {
                ErnTypeDesc t = Types[i];
                sb.AppendLine("  [" + t.TypeId + "] " + GetString(t.NameConstIdx) + " (pkg=" + GetString(t.PackageConstIdx) + ", flags=" + t.Flags + ", fields=" + t.Fields.Count + ", methods=" + t.Methods.Count + ")");
            }
            sb.AppendLine("--- Functions ---");
            for (int i = 0; i < Functions.Count; i++)
            {
                ErnFunc f = Functions[i];
                sb.AppendLine("  [" + f.FuncId + "] " + GetString(f.NameConstIdx) + " (params=" + f.ParamTypeIds.Count + ", ret=" + f.ReturnTypeId + ", slots=" + f.LocalSlotCount + ", ops=" + f.Instructions.Count + ")");
            }
            return sb.ToString();
        }
    }
}
