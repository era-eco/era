using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Era.M1.Bytecode
{
    public static class ErabWriter
    {
        public const int MaxFileBytes = ErabModule.MaxFileBytes;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static void Write(string path, ErabModule module)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("Output path must not be null or empty.", "path");
            }

            byte[] data = Serialize(module);
            File.WriteAllBytes(path, data);
        }

        public static byte[] Serialize(ErabModule module)
        {
            if (module == null)
            {
                throw new ArgumentNullException("module");
            }
            if (module.Magic == null || module.Magic.Length != 4)
            {
                throw new ArgumentException("Module Magic must be exactly 4 bytes.", "module");
            }
            if (module.Symbols == null ||
                module.Constants == null ||
                module.Functions == null ||
                module.Instructions == null ||
                module.Types == null ||
                module.Signatures == null ||
                module.ExceptionHandlers == null ||
                module.SourceFiles == null ||
                module.LineTables == null)
            {
                throw new ArgumentException("Module contains uninitialized section list.", "module");
            }

            int symCount = module.Symbols.Count;
            int constCount = module.Constants.Count;
            int funcCount = module.Functions.Count;
            int instrCount = module.Instructions.Count;

            long totalSize = 32L
                + (long)symCount * 4L
                + (long)constCount * 9L
                + (long)funcCount * 24L
                + (long)instrCount * 8L;

            if (totalSize > MaxFileBytes)
            {
                throw new InvalidOperationException("Serialized .erab module exceeds MaxFileBytes (16 MiB).");
            }

            long paramMetaSize = 0L;
            long typeMetaSize = 0L;
            long sigMetaSize = 0L;
            long handlerMetaSize = 0L;
            long lineMetaSize = 0L;
            bool includeV11Meta = (module.MajorVersion == ErabModule.CurrentMajorVersion && module.MinorVersion >= ErabModule.V11MinorVersion);
            bool includeV12Meta = (module.MajorVersion == ErabModule.CurrentMajorVersion && module.MinorVersion >= ErabModule.V12MinorVersion);
            bool isV13 = (module.MajorVersion == ErabModule.CurrentMajorVersion && module.MinorVersion >= ErabModule.V13MinorVersion);
            bool includeV14Meta = (module.MajorVersion == ErabModule.CurrentMajorVersion && module.MinorVersion >= ErabModule.V14MinorVersion);
            bool includeV16Meta = (module.MajorVersion == ErabModule.CurrentMajorVersion && module.MinorVersion >= ErabModule.V16MinorVersion);

            for (int i = 0; i < constCount; i++)
            {
                ConstTag tag = module.Constants[i].Tag;
                bool validTag = (tag == ConstTag.Number || tag == ConstTag.Utf8String) ||
                    (isV13 && (tag == ConstTag.Int64 || tag == ConstTag.Float32));
                if (!validTag)
                {
                    throw new ArgumentException(
                        string.Format(CultureInfo.InvariantCulture, "Invalid constant tag {0} at index {1}.", (byte)tag, i),
                        "module");
                }
            }
            for (int i = 0; i < funcCount; i++)
            {
                FunctionEntry fn = module.Functions[i];
                if (fn == null)
                {
                    throw new ArgumentException("Module contains a null FunctionEntry.", "module");
                }
                if (includeV11Meta)
                {
                    if (fn.ParamKinds != null && fn.ParamKinds.Length != fn.Arity)
                    {
                        throw new ArgumentException("FunctionEntry.ParamKinds length must match Arity.", "module");
                    }
                    paramMetaSize += fn.Arity;
                }
            }

            if (includeV11Meta)
            {
                if (module.Types.Count > ushort.MaxValue + 1)
                {
                    throw new ArgumentException("Module Types table exceeds maximum supported count.", "module");
                }
                typeMetaSize += 4L;
                for (int i = 0; i < module.Types.Count; i++)
                {
                    ErabTypeDesc td = module.Types[i];
                    if (td == null || td.Fields == null)
                    {
                        throw new ArgumentException("Module contains a null ErabTypeDesc or null Fields list.", "module");
                    }
                    if (td.Fields.Count > ushort.MaxValue)
                    {
                        throw new ArgumentException("ErabTypeDesc.Fields exceeds ushort.MaxValue.", "module");
                    }
                    for (int k = 0; k < td.Fields.Count; k++)
                    {
                        if (td.Fields[k] == null)
                        {
                            throw new ArgumentException("ErabTypeDesc contains a null ErabFieldDesc.", "module");
                        }
                    }
                    typeMetaSize += 6L + (long)td.Fields.Count * 5L;
                }
            }

            if (includeV12Meta)
            {
                if (module.Signatures.Count > 256)
                {
                    throw new ArgumentException("Module Signatures table exceeds maximum count (256).", "module");
                }
                sigMetaSize += 4L;
                for (int i = 0; i < module.Signatures.Count; i++)
                {
                    ErabFuncSig sig = module.Signatures[i];
                    if (sig == null || sig.ParamKinds == null)
                    {
                        throw new ArgumentException("Module contains a null ErabFuncSig or null ParamKinds.", "module");
                    }
                    if (sig.ParamKinds.Length > 254)
                    {
                        throw new ArgumentException("ErabFuncSig.ParamKinds exceeds 254 parameters.", "module");
                    }
                    sigMetaSize += 2L + (long)sig.ParamKinds.Length;
                }
            }

            if (includeV14Meta)
            {
                for (int i = 0; i < module.ExceptionHandlers.Count; i++)
                {
                    if (module.ExceptionHandlers[i] == null)
                    {
                        throw new ArgumentException("Module contains a null ErabExceptionHandler.", "module");
                    }
                }
                handlerMetaSize += 4L + (long)module.ExceptionHandlers.Count * 22L;
            }

            if (includeV16Meta)
            {
                for (int i = 0; i < module.SourceFiles.Count; i++)
                {
                    if (module.SourceFiles[i] == null)
                    {
                        throw new ArgumentException("Module contains a null ErabSourceFile.", "module");
                    }
                }
                lineMetaSize += 4L + (long)module.SourceFiles.Count * 8L;
                lineMetaSize += 4L;
                for (int i = 0; i < module.LineTables.Count; i++)
                {
                    ErabFunctionLineTable lt = module.LineTables[i];
                    if (lt == null || lt.Entries == null)
                    {
                        throw new ArgumentException("Module contains a null ErabFunctionLineTable or null Entries list.", "module");
                    }
                    for (int e = 0; e < lt.Entries.Count; e++)
                    {
                        if (lt.Entries[e] == null)
                        {
                            throw new ArgumentException("ErabFunctionLineTable contains a null ErabLineEntry.", "module");
                        }
                    }
                    lineMetaSize += 8L + (long)lt.Entries.Count * 12L;
                    if (totalSize + paramMetaSize + typeMetaSize + sigMetaSize + handlerMetaSize + lineMetaSize > MaxFileBytes)
                    {
                        throw new InvalidOperationException("Serialized .erab module exceeds MaxFileBytes (16 MiB).");
                    }
                }
            }

            totalSize += paramMetaSize + typeMetaSize + sigMetaSize + handlerMetaSize + lineMetaSize;
            if (totalSize > MaxFileBytes)
            {
                throw new InvalidOperationException("Serialized .erab module exceeds MaxFileBytes (16 MiB).");
            }

            int[] symByteLengths = new int[symCount];
            for (int i = 0; i < symCount; i++)
            {
                string sym = module.Symbols[i];
                if (sym == null)
                {
                    throw new ArgumentException("Module contains a null symbol.", "module");
                }

                int byteLen;
                try
                {
                    byteLen = StrictUtf8.GetByteCount(sym);
                }
                catch (EncoderFallbackException ex)
                {
                    throw new ArgumentException("Module symbol contains an invalid UTF-16 surrogate sequence.", "module", ex);
                }

                symByteLengths[i] = byteLen;
                totalSize += byteLen;
                if (totalSize > MaxFileBytes)
                {
                    throw new InvalidOperationException("Serialized .erab module exceeds MaxFileBytes (16 MiB).");
                }
            }

            byte[] buffer = new byte[(int)totalSize];
            int offset = 0;

            // Header (32 bytes)
            buffer[offset++] = module.Magic[0];
            buffer[offset++] = module.Magic[1];
            buffer[offset++] = module.Magic[2];
            buffer[offset++] = module.Magic[3];
            WriteUInt16LE(buffer, ref offset, module.MajorVersion);
            WriteUInt16LE(buffer, ref offset, module.MinorVersion);
            WriteUInt32LE(buffer, ref offset, module.Flags);
            WriteInt32LE(buffer, ref offset, module.EntryFuncIndex);
            WriteUInt32LE(buffer, ref offset, (uint)symCount);
            WriteUInt32LE(buffer, ref offset, (uint)constCount);
            WriteUInt32LE(buffer, ref offset, (uint)funcCount);
            WriteUInt32LE(buffer, ref offset, (uint)instrCount);

            // String/Symbol Table
            for (int i = 0; i < symCount; i++)
            {
                int byteLen = symByteLengths[i];
                WriteUInt32LE(buffer, ref offset, (uint)byteLen);
                if (byteLen > 0)
                {
                    string sym = module.Symbols[i];
                    try
                    {
                        int written = StrictUtf8.GetBytes(sym, 0, sym.Length, buffer, offset);
                        if (written != byteLen)
                        {
                            throw new InvalidOperationException("Module symbols were modified during serialization.");
                        }
                        offset += written;
                    }
                    catch (EncoderFallbackException ex)
                    {
                        throw new ArgumentException("Module symbol contains an invalid UTF-16 surrogate sequence.", "module", ex);
                    }
                }
            }

            // Constant Pool (9 bytes each)
            for (int i = 0; i < constCount; i++)
            {
                ConstantEntry c = module.Constants[i];
                buffer[offset++] = (byte)c.Tag;
                if (c.Tag == ConstTag.Number)
                {
                    WriteDoubleLE(buffer, ref offset, c.NumberValue);
                }
                else if (c.Tag == ConstTag.Utf8String)
                {
                    WriteUInt32LE(buffer, ref offset, c.StringSymIdx);
                    WriteUInt32LE(buffer, ref offset, 0u);
                }
                else if (isV13 && c.Tag == ConstTag.Int64)
                {
                    WriteInt64LE(buffer, ref offset, c.Int64Value);
                }
                else if (isV13 && c.Tag == ConstTag.Float32)
                {
                    WriteFloat32LE(buffer, ref offset, c.Float32Value);
                    WriteUInt32LE(buffer, ref offset, 0u);
                }
                else
                {
                    throw new ArgumentException(
                        string.Format(CultureInfo.InvariantCulture, "Invalid constant tag {0} at index {1}.", (byte)c.Tag, i),
                        "module");
                }
            }

            // Function Table (24 bytes each)
            for (int i = 0; i < funcCount; i++)
            {
                FunctionEntry f = module.Functions[i];
                if (f == null)
                {
                    throw new ArgumentException("Module contains a null FunctionEntry.", "module");
                }
                WriteUInt32LE(buffer, ref offset, f.NameSymIdx);
                WriteUInt16LE(buffer, ref offset, f.Arity);
                buffer[offset++] = (byte)f.ReturnKind;
                buffer[offset++] = f.Reserved;
                WriteUInt16LE(buffer, ref offset, f.RegisterCount);
                WriteUInt16LE(buffer, ref offset, f.Reserved2);
                WriteUInt32LE(buffer, ref offset, f.CodeOffset);
                WriteUInt32LE(buffer, ref offset, f.CodeLength);
                WriteUInt32LE(buffer, ref offset, f.Reserved3);
            }

            // Instruction Stream (8 bytes each)
            for (int i = 0; i < instrCount; i++)
            {
                Instruction ins = module.Instructions[i];
                buffer[offset++] = (byte)ins.Op;
                buffer[offset++] = ins.Aux;
                WriteUInt16LE(buffer, ref offset, ins.A);
                WriteUInt16LE(buffer, ref offset, ins.B);
                WriteUInt16LE(buffer, ref offset, ins.C);
            }

            // Optional v1.1 parameter kind metadata and type descriptors
            if (includeV11Meta)
            {
                for (int i = 0; i < funcCount; i++)
                {
                    FunctionEntry f = module.Functions[i];
                    for (int p = 0; p < f.Arity; p++)
                    {
                        ErabValueKind kind = (f.ParamKinds != null) ? f.ParamKinds[p] : ErabValueKind.Number;
                        buffer[offset++] = (byte)kind;
                    }
                }

                WriteUInt32LE(buffer, ref offset, (uint)module.Types.Count);
                for (int i = 0; i < module.Types.Count; i++)
                {
                    ErabTypeDesc td = module.Types[i];
                    WriteUInt32LE(buffer, ref offset, td.NameSymIdx);
                    WriteUInt16LE(buffer, ref offset, (ushort)td.Fields.Count);
                    for (int k = 0; k < td.Fields.Count; k++)
                    {
                        ErabFieldDesc fd = td.Fields[k];
                        WriteUInt32LE(buffer, ref offset, fd.NameSymIdx);
                        buffer[offset++] = (byte)fd.Kind;
                    }
                }

                if (includeV12Meta)
                {
                    WriteUInt32LE(buffer, ref offset, (uint)module.Signatures.Count);
                    for (int i = 0; i < module.Signatures.Count; i++)
                    {
                        ErabFuncSig sig = module.Signatures[i];
                        buffer[offset++] = (byte)sig.ReturnKind;
                        buffer[offset++] = (byte)sig.ParamKinds.Length;
                        for (int p = 0; p < sig.ParamKinds.Length; p++)
                        {
                            buffer[offset++] = (byte)sig.ParamKinds[p];
                        }
                    }

                    if (includeV14Meta)
                    {
                        WriteUInt32LE(buffer, ref offset, (uint)module.ExceptionHandlers.Count);
                        for (int i = 0; i < module.ExceptionHandlers.Count; i++)
                        {
                            ErabExceptionHandler h = module.ExceptionHandlers[i];
                            WriteUInt32LE(buffer, ref offset, h.FuncIndex);
                            WriteUInt32LE(buffer, ref offset, h.TryStartOffset);
                            WriteUInt32LE(buffer, ref offset, h.TryEndOffset);
                            WriteUInt32LE(buffer, ref offset, h.HandlerOffset);
                            WriteInt32LE(buffer, ref offset, h.CatchTypeId);
                            WriteUInt16LE(buffer, ref offset, h.CatchReg);
                        }

                        if (includeV16Meta)
                        {
                            WriteUInt32LE(buffer, ref offset, (uint)module.SourceFiles.Count);
                            for (int i = 0; i < module.SourceFiles.Count; i++)
                            {
                                ErabSourceFile sf = module.SourceFiles[i];
                                WriteUInt32LE(buffer, ref offset, sf.PathSymIdx);
                                WriteUInt32LE(buffer, ref offset, sf.LineCount);
                            }

                            WriteUInt32LE(buffer, ref offset, (uint)module.LineTables.Count);
                            for (int i = 0; i < module.LineTables.Count; i++)
                            {
                                ErabFunctionLineTable lt = module.LineTables[i];
                                WriteUInt32LE(buffer, ref offset, lt.FuncIndex);
                                WriteUInt32LE(buffer, ref offset, (uint)lt.Entries.Count);
                                for (int e = 0; e < lt.Entries.Count; e++)
                                {
                                    ErabLineEntry entry = lt.Entries[e];
                                    WriteUInt32LE(buffer, ref offset, entry.IpOffset);
                                    WriteUInt32LE(buffer, ref offset, entry.SourceIndex);
                                    WriteUInt32LE(buffer, ref offset, entry.Line);
                                }
                            }
                        }
                    }
                }
            }

            return buffer;
        }

        private static void WriteUInt16LE(byte[] buf, ref int offset, ushort value)
        {
            buf[offset++] = (byte)(value & 0xFF);
            buf[offset++] = (byte)((value >> 8) & 0xFF);
        }

        private static void WriteUInt32LE(byte[] buf, ref int offset, uint value)
        {
            buf[offset++] = (byte)(value & 0xFF);
            buf[offset++] = (byte)((value >> 8) & 0xFF);
            buf[offset++] = (byte)((value >> 16) & 0xFF);
            buf[offset++] = (byte)((value >> 24) & 0xFF);
        }

        private static void WriteInt32LE(byte[] buf, ref int offset, int value)
        {
            WriteUInt32LE(buf, ref offset, unchecked((uint)value));
        }

        private static void WriteDoubleLE(byte[] buf, ref int offset, double value)
        {
            WriteInt64LE(buf, ref offset, BitConverter.DoubleToInt64Bits(value));
        }

        private static void WriteInt64LE(byte[] buf, ref int offset, long value)
        {
            ulong bits = unchecked((ulong)value);
            buf[offset++] = (byte)(bits & 0xFF);
            buf[offset++] = (byte)((bits >> 8) & 0xFF);
            buf[offset++] = (byte)((bits >> 16) & 0xFF);
            buf[offset++] = (byte)((bits >> 24) & 0xFF);
            buf[offset++] = (byte)((bits >> 32) & 0xFF);
            buf[offset++] = (byte)((bits >> 40) & 0xFF);
            buf[offset++] = (byte)((bits >> 48) & 0xFF);
            buf[offset++] = (byte)((bits >> 56) & 0xFF);
        }

        private static void WriteFloat32LE(byte[] buf, ref int offset, float value)
        {
            byte[] b = BitConverter.GetBytes(value);
            if (!BitConverter.IsLittleEndian)
            {
                Array.Reverse(b);
            }
            buf[offset++] = b[0];
            buf[offset++] = b[1];
            buf[offset++] = b[2];
            buf[offset++] = b[3];
        }
    }
}
