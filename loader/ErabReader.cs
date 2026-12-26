using System;
using System.Globalization;
using System.IO;
using System.Text;
using Era.M1.Bytecode;

namespace Era.M1.Loader
{
    public class ErabLoadException : Exception
    {
        public ErabLoadException(string message)
            : base(message)
        {
        }

        public ErabLoadException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public static class ErabReader
    {
        private const int HeaderSize = 32;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static ErabModule Read(string path)
        {
            return Read(path, LoaderLimits.Default);
        }

        public static ErabModule Read(string path, LoaderLimits limits)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("Input path must not be null or empty.", "path");
            }
            if (limits == null)
            {
                throw new ArgumentNullException("limits");
            }

            FileInfo fileInfo = new FileInfo(path);
            if (fileInfo.Length > (long)limits.MaxFileBytes)
            {
                throw new ErabLoadException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Input .erab file size ({0} bytes) exceeds MaxFileBytes ({1}).",
                        fileInfo.Length,
                        limits.MaxFileBytes));
            }

            byte[] data = File.ReadAllBytes(path);
            return Deserialize(data, limits);
        }

        public static ErabModule Deserialize(byte[] data)
        {
            return Deserialize(data, LoaderLimits.Default);
        }

        public static ErabModule Deserialize(byte[] data, LoaderLimits limits)
        {
            if (limits == null)
            {
                throw new ArgumentNullException("limits");
            }
            if (data == null)
            {
                throw new ErabLoadException("Bytecode buffer is null.");
            }
            if (data.Length > limits.MaxFileBytes)
            {
                throw new ErabLoadException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Bytecode buffer size ({0} bytes) exceeds MaxFileBytes ({1}).",
                        data.Length,
                        limits.MaxFileBytes));
            }
            if (data.Length < HeaderSize)
            {
                throw new ErabLoadException("Truncated .erab header: expected at least 32 bytes.");
            }

            // Early header checks before any ErabModule / List / array allocation
            byte m0 = data[0];
            byte m1 = data[1];
            byte m2 = data[2];
            byte m3 = data[3];
            if (m0 != 0x45 || m1 != 0x52 || m2 != 0x41 || m3 != 0x42)
            {
                throw new ErabLoadException("Invalid .erab magic header.");
            }

            int offset = 4;
            ushort majorVersion = ReadUInt16LE(data, ref offset);
            ushort minorVersion = ReadUInt16LE(data, ref offset);
            if (majorVersion != ErabModule.CurrentMajorVersion ||
                minorVersion > ErabModule.V17MinorVersion)
            {
                throw new ErabLoadException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Unsupported .erab version {0}.{1}.",
                        majorVersion,
                        minorVersion));
            }
            bool isV13 = minorVersion >= ErabModule.V13MinorVersion;
            bool isV14 = minorVersion >= ErabModule.V14MinorVersion;
            bool isV16 = minorVersion >= ErabModule.V16MinorVersion;

            uint flags = ReadUInt32LE(data, ref offset);
            if (flags != 0u)
            {
                throw new ErabLoadException(
                    string.Format(CultureInfo.InvariantCulture, "Unsupported .erab flags: {0}.", flags));
            }

            int entryFuncIndex = ReadInt32LE(data, ref offset);
            uint symCount = ReadUInt32LE(data, ref offset);
            uint constCount = ReadUInt32LE(data, ref offset);
            uint funcCount = ReadUInt32LE(data, ref offset);
            uint instrCount = ReadUInt32LE(data, ref offset);

            if (symCount > (uint)limits.MaxSymbols)
            {
                throw new ErabLoadException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Symbol count ({0}) exceeds MaxSymbols ({1}).",
                        symCount,
                        limits.MaxSymbols));
            }
            if (constCount > (uint)limits.MaxConstants)
            {
                throw new ErabLoadException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Constant count ({0}) exceeds MaxConstants ({1}).",
                        constCount,
                        limits.MaxConstants));
            }
            if (funcCount > (uint)limits.MaxFunctions)
            {
                throw new ErabLoadException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Function count ({0}) exceeds MaxFunctions ({1}).",
                        funcCount,
                        limits.MaxFunctions));
            }
            if (instrCount > (uint)limits.MaxInstructions)
            {
                throw new ErabLoadException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Instruction count ({0}) exceeds MaxInstructions ({1}).",
                        instrCount,
                        limits.MaxInstructions));
            }
            if (entryFuncIndex < -1 || (entryFuncIndex != -1 && (uint)entryFuncIndex >= funcCount))
            {
                throw new ErabLoadException("EntryFuncIndex is out of range.");
            }

            ulong remainingBytes = (ulong)(data.Length - offset);
            ulong minSymBytes = (ulong)symCount * 4UL;
            ulong minConstBytes = (ulong)constCount * 9UL;
            ulong minFuncBytes = (ulong)funcCount * 24UL;
            ulong minInstrBytes = (ulong)instrCount * 8UL;
            ulong minRequired = minSymBytes + minConstBytes + minFuncBytes + minInstrBytes;

            if (minRequired > remainingBytes)
            {
                throw new ErabLoadException("Truncated .erab file: header section counts exceed available bytes.");
            }

            ErabModule module = new ErabModule();
            module.Magic = new byte[] { m0, m1, m2, m3 };
            module.MajorVersion = majorVersion;
            module.MinorVersion = minorVersion;
            module.Flags = flags;
            module.EntryFuncIndex = entryFuncIndex;

            ulong minAfterSymbols = minConstBytes + minFuncBytes + minInstrBytes;

            // Symbol Table
            module.Symbols.Capacity = (int)symCount;
            for (uint i = 0; i < symCount; i++)
            {
                if ((ulong)(data.Length - offset) < 4UL)
                {
                    throw new ErabLoadException("Truncated symbol table entry length.");
                }

                uint byteLen = ReadUInt32LE(data, ref offset);
                ulong rem = (ulong)(data.Length - offset);

                if (byteLen > (uint)limits.MaxSymbolBytes)
                {
                    throw new ErabLoadException(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Symbol entry length ({0}) exceeds MaxSymbolBytes ({1}).",
                            byteLen,
                            limits.MaxSymbolBytes));
                }
                if ((ulong)byteLen > rem)
                {
                    throw new ErabLoadException("Symbol entry length exceeds remaining file bytes.");
                }

                ulong minAfterThisSym = (ulong)(symCount - 1u - i) * 4UL + minAfterSymbols;
                if ((ulong)byteLen + minAfterThisSym > rem)
                {
                    throw new ErabLoadException("Truncated .erab file: symbol data leaves insufficient bytes for remaining sections.");
                }

                string sym;
                if (byteLen == 0)
                {
                    sym = string.Empty;
                }
                else
                {
                    try
                    {
                        sym = StrictUtf8.GetString(data, offset, (int)byteLen);
                    }
                    catch (DecoderFallbackException ex)
                    {
                        throw new ErabLoadException("Invalid UTF-8 byte sequence in symbol table.", ex);
                    }
                    catch (ArgumentException ex)
                    {
                        throw new ErabLoadException("Invalid UTF-8 byte sequence in symbol table.", ex);
                    }
                }

                offset += (int)byteLen;
                module.Symbols.Add(sym);
            }

            // Constant Pool (9 bytes each)
            if ((ulong)(data.Length - offset) < minConstBytes)
            {
                throw new ErabLoadException("Truncated constant pool.");
            }
            module.Constants.Capacity = (int)constCount;
            for (uint i = 0; i < constCount; i++)
            {
                byte rawTag = data[offset++];
                ConstTag tag = (ConstTag)rawTag;
                if (tag == ConstTag.Number)
                {
                    double value = ReadDoubleLE(data, ref offset);
                    module.Constants.Add(ConstantEntry.FromNumber(value));
                }
                else if (tag == ConstTag.Utf8String)
                {
                    uint symIdx = ReadUInt32LE(data, ref offset);
                    uint padding = ReadUInt32LE(data, ref offset);
                    if (padding != 0u)
                    {
                        throw new ErabLoadException("Non-zero padding in Utf8String constant entry.");
                    }
                    module.Constants.Add(ConstantEntry.FromStringSym(symIdx));
                }
                else if (isV13 && tag == ConstTag.Int64)
                {
                    long value = ReadInt64LE(data, ref offset);
                    module.Constants.Add(ConstantEntry.FromInt64(value));
                }
                else if (isV13 && tag == ConstTag.Float32)
                {
                    float value = ReadFloat32LE(data, ref offset);
                    uint padding = ReadUInt32LE(data, ref offset);
                    if (padding != 0u)
                    {
                        throw new ErabLoadException("Non-zero padding in Float32 constant entry.");
                    }
                    module.Constants.Add(ConstantEntry.FromFloat32(value));
                }
                else
                {
                    throw new ErabLoadException(
                        string.Format(CultureInfo.InvariantCulture, "Invalid constant tag {0} at index {1}.", rawTag, i));
                }
            }

            // Function Table (24 bytes each)
            if ((ulong)(data.Length - offset) < minFuncBytes)
            {
                throw new ErabLoadException("Truncated function table.");
            }
            module.Functions.Capacity = (int)funcCount;
            for (uint i = 0; i < funcCount; i++)
            {
                FunctionEntry fn = new FunctionEntry();
                fn.NameSymIdx = ReadUInt32LE(data, ref offset);
                fn.Arity = ReadUInt16LE(data, ref offset);
                fn.ReturnKind = (ReturnKind)data[offset++];
                fn.Reserved = data[offset++];
                fn.RegisterCount = ReadUInt16LE(data, ref offset);
                fn.Reserved2 = ReadUInt16LE(data, ref offset);
                fn.CodeOffset = ReadUInt32LE(data, ref offset);
                fn.CodeLength = ReadUInt32LE(data, ref offset);
                fn.Reserved3 = ReadUInt32LE(data, ref offset);

                if (fn.RegisterCount > limits.MaxRegistersPerFunction)
                {
                    throw new ErabLoadException(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Function {0} RegisterCount ({1}) exceeds MaxRegistersPerFunction ({2}).",
                            i,
                            fn.RegisterCount,
                            limits.MaxRegistersPerFunction));
                }

                module.Functions.Add(fn);
            }

            // Instruction Stream (8 bytes each)
            if ((ulong)(data.Length - offset) < minInstrBytes)
            {
                throw new ErabLoadException("Truncated instruction stream.");
            }
            module.Instructions.Capacity = (int)instrCount;
            for (uint i = 0; i < instrCount; i++)
            {
                Opcode op = (Opcode)data[offset++];
                byte aux = data[offset++];
                ushort a = ReadUInt16LE(data, ref offset);
                ushort b = ReadUInt16LE(data, ref offset);
                ushort c = ReadUInt16LE(data, ref offset);
                module.Instructions.Add(new Instruction(op, aux, a, b, c));
            }

            if (minorVersion >= ErabModule.V11MinorVersion)
            {
                ulong expectedParamBytes = 0UL;
                for (int i = 0; i < module.Functions.Count; i++)
                {
                    expectedParamBytes += module.Functions[i].Arity;
                }

                ulong remaining = (ulong)(data.Length - offset);
                if (remaining < expectedParamBytes + 4UL)
                {
                    throw new ErabLoadException("Truncated v1.1 parameter or type metadata section.");
                }

                for (int i = 0; i < module.Functions.Count; i++)
                {
                    FunctionEntry fn = module.Functions[i];
                    if (fn.Arity > 0)
                    {
                        var pKinds = new ErabValueKind[fn.Arity];
                        for (int p = 0; p < fn.Arity; p++)
                        {
                            byte rawKind = data[offset++];
                            if (!IsValidReaderValueKind(rawKind, isV13))
                            {
                                throw new ErabLoadException(
                                    string.Format(CultureInfo.InvariantCulture, "Invalid parameter kind {0} in function {1}.", rawKind, i));
                            }
                            pKinds[p] = (ErabValueKind)rawKind;
                        }
                        fn.ParamKinds = pKinds;
                    }
                }

                uint typeCount = ReadUInt32LE(data, ref offset);
                if (typeCount > (uint)limits.MaxFunctions)
                {
                    throw new ErabLoadException(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Type count ({0}) exceeds limit ({1}).",
                            typeCount,
                            limits.MaxFunctions));
                }

                ulong remForTypes = (ulong)(data.Length - offset);
                if (remForTypes < (ulong)typeCount * 6UL)
                {
                    throw new ErabLoadException("Truncated v1.1 type descriptor table.");
                }

                module.Types.Capacity = (int)typeCount;
                for (uint t = 0; t < typeCount; t++)
                {
                    if ((ulong)(data.Length - offset) < 6UL)
                    {
                        throw new ErabLoadException("Truncated v1.1 type descriptor header.");
                    }

                    uint typeNameSymIdx = ReadUInt32LE(data, ref offset);
                    ushort fieldCount = ReadUInt16LE(data, ref offset);
                    if ((ulong)(data.Length - offset) < (ulong)fieldCount * 5UL)
                    {
                        throw new ErabLoadException("Truncated v1.1 type descriptor fields.");
                    }

                    ErabTypeDesc typeDesc = new ErabTypeDesc(typeNameSymIdx);
                    typeDesc.Fields.Capacity = fieldCount;
                    for (int k = 0; k < fieldCount; k++)
                    {
                        uint fieldNameSymIdx = ReadUInt32LE(data, ref offset);
                        byte rawKind = data[offset++];
                        if (!IsValidReaderValueKind(rawKind, isV13))
                        {
                            throw new ErabLoadException(
                                string.Format(CultureInfo.InvariantCulture, "Invalid field kind {0} in type {1}.", rawKind, t));
                        }
                        typeDesc.Fields.Add(new ErabFieldDesc(fieldNameSymIdx, (ErabValueKind)rawKind));
                    }

                    module.Types.Add(typeDesc);
                }

                if (minorVersion >= ErabModule.V12MinorVersion)
                {
                    if ((ulong)(data.Length - offset) < 4UL)
                    {
                        throw new ErabLoadException("Truncated v1.2 signature table count.");
                    }
                    uint sigCount = ReadUInt32LE(data, ref offset);
                    if (sigCount > 256u)
                    {
                        throw new ErabLoadException("Signature count exceeds limit (256).");
                    }
                    if ((ulong)(data.Length - offset) < (ulong)sigCount * 2UL)
                    {
                        throw new ErabLoadException("Truncated v1.2 signature table.");
                    }

                    module.Signatures.Capacity = (int)sigCount;
                    for (uint s = 0; s < sigCount; s++)
                    {
                        if ((ulong)(data.Length - offset) < 2UL)
                        {
                            throw new ErabLoadException("Truncated v1.2 signature header.");
                        }
                        ReturnKind retKind = (ReturnKind)data[offset++];
                        byte pCount = data[offset++];
                        if (pCount > 254 || (ulong)(data.Length - offset) < (ulong)pCount)
                        {
                            throw new ErabLoadException("Truncated or oversized v1.2 signature parameters.");
                        }
                        var pKinds = new ErabValueKind[pCount];
                        for (int p = 0; p < pCount; p++)
                        {
                            byte rawKind = data[offset++];
                            if (!IsValidReaderValueKind(rawKind, isV13))
                            {
                                throw new ErabLoadException(
                                    string.Format(CultureInfo.InvariantCulture, "Invalid signature parameter kind {0}.", rawKind));
                            }
                            pKinds[p] = (ErabValueKind)rawKind;
                        }
                        module.Signatures.Add(new ErabFuncSig(retKind, pKinds));
                    }

                    if (isV14)
                    {
                        if ((ulong)(data.Length - offset) < 4UL)
                        {
                            throw new ErabLoadException("Truncated v1.4 exception handler table count.");
                        }
                        uint handlerCount = ReadUInt32LE(data, ref offset);
                        if (handlerCount > (uint)limits.MaxInstructions)
                        {
                            throw new ErabLoadException(
                                string.Format(
                                    CultureInfo.InvariantCulture,
                                    "Exception handler count ({0}) exceeds limit ({1}).",
                                    handlerCount,
                                    limits.MaxInstructions));
                        }
                        if ((ulong)(data.Length - offset) < (ulong)handlerCount * 22UL)
                        {
                            throw new ErabLoadException("Truncated v1.4 exception handler table.");
                        }

                        module.ExceptionHandlers.Capacity = (int)handlerCount;
                        for (uint h = 0; h < handlerCount; h++)
                        {
                            uint hFuncIndex = ReadUInt32LE(data, ref offset);
                            uint tryStartOffset = ReadUInt32LE(data, ref offset);
                            uint tryEndOffset = ReadUInt32LE(data, ref offset);
                            uint handlerOffset = ReadUInt32LE(data, ref offset);
                            int catchTypeId = ReadInt32LE(data, ref offset);
                            ushort catchReg = ReadUInt16LE(data, ref offset);
                            module.ExceptionHandlers.Add(new ErabExceptionHandler(
                                hFuncIndex,
                                tryStartOffset,
                                tryEndOffset,
                                handlerOffset,
                                catchTypeId,
                                catchReg));
                        }

                        if (isV16)
                        {
                            if ((ulong)(data.Length - offset) < 4UL)
                            {
                                throw new ErabLoadException("Truncated v1.6 source file table count.");
                            }
                            uint sourceCount = ReadUInt32LE(data, ref offset);
                            if (sourceCount > (uint)limits.MaxSourceFiles)
                            {
                                throw new ErabLoadException(
                                    string.Format(
                                        CultureInfo.InvariantCulture,
                                        "Source file count ({0}) exceeds MaxSourceFiles ({1}).",
                                        sourceCount,
                                        limits.MaxSourceFiles));
                            }
                            if ((ulong)(data.Length - offset) < (ulong)sourceCount * 8UL)
                            {
                                throw new ErabLoadException("Truncated v1.6 source file table.");
                            }

                            module.SourceFiles.Capacity = (int)sourceCount;
                            for (uint s = 0; s < sourceCount; s++)
                            {
                                uint pathSymIdx = ReadUInt32LE(data, ref offset);
                                uint lineCount = ReadUInt32LE(data, ref offset);
                                module.SourceFiles.Add(new ErabSourceFile(pathSymIdx, lineCount));
                            }

                            if ((ulong)(data.Length - offset) < 4UL)
                            {
                                throw new ErabLoadException("Truncated v1.6 line table count.");
                            }
                            uint lineTableCount = ReadUInt32LE(data, ref offset);
                            if (lineTableCount > (uint)limits.MaxFunctions)
                            {
                                throw new ErabLoadException(
                                    string.Format(
                                        CultureInfo.InvariantCulture,
                                        "Line table count ({0}) exceeds MaxFunctions ({1}).",
                                        lineTableCount,
                                        limits.MaxFunctions));
                            }
                            if ((ulong)(data.Length - offset) < (ulong)lineTableCount * 8UL)
                            {
                                throw new ErabLoadException("Truncated v1.6 line table headers.");
                            }

                            module.LineTables.Capacity = (int)lineTableCount;
                            ulong totalLineEntries = 0UL;
                            for (uint t = 0; t < lineTableCount; t++)
                            {
                                if ((ulong)(data.Length - offset) < 8UL)
                                {
                                    throw new ErabLoadException("Truncated v1.6 line table header.");
                                }
                                uint ltFuncIndex = ReadUInt32LE(data, ref offset);
                                uint entryCount = ReadUInt32LE(data, ref offset);
                                if (entryCount > (uint)limits.MaxLineEntries ||
                                    totalLineEntries + (ulong)entryCount > (ulong)limits.MaxLineEntries)
                                {
                                    throw new ErabLoadException(
                                        string.Format(
                                            CultureInfo.InvariantCulture,
                                            "Line entry count exceeds MaxLineEntries ({0}).",
                                            limits.MaxLineEntries));
                                }
                                if ((ulong)(data.Length - offset) < (ulong)entryCount * 12UL)
                                {
                                    throw new ErabLoadException("Truncated v1.6 line table entries.");
                                }

                                ErabFunctionLineTable lt = new ErabFunctionLineTable(ltFuncIndex);
                                lt.Entries.Capacity = (int)entryCount;
                                for (uint e = 0; e < entryCount; e++)
                                {
                                    uint ipOffset = ReadUInt32LE(data, ref offset);
                                    uint sourceIndex = ReadUInt32LE(data, ref offset);
                                    uint line = ReadUInt32LE(data, ref offset);
                                    lt.Entries.Add(new ErabLineEntry(ipOffset, sourceIndex, line));
                                }
                                totalLineEntries += (ulong)entryCount;
                                module.LineTables.Add(lt);
                            }
                        }
                    }
                }

                if (offset != data.Length)
                {
                    throw new ErabLoadException("Trailing bytes found after metadata section.");
                }
            }
            else if (offset != data.Length)
            {
                throw new ErabLoadException("Trailing bytes found after instruction stream.");
            }

            return module;
        }

        private static ushort ReadUInt16LE(byte[] buf, ref int offset)
        {
            int b0 = buf[offset++];
            int b1 = buf[offset++];
            return (ushort)(b0 | (b1 << 8));
        }

        private static uint ReadUInt32LE(byte[] buf, ref int offset)
        {
            uint b0 = buf[offset++];
            uint b1 = buf[offset++];
            uint b2 = buf[offset++];
            uint b3 = buf[offset++];
            return b0 | (b1 << 8) | (b2 << 16) | (b3 << 24);
        }

        private static int ReadInt32LE(byte[] buf, ref int offset)
        {
            return unchecked((int)ReadUInt32LE(buf, ref offset));
        }

        private static bool IsValidReaderValueKind(byte rawKind, bool isV13)
        {
            if (rawKind == (byte)ErabValueKind.Number ||
                rawKind == (byte)ErabValueKind.ObjectRef ||
                rawKind == (byte)ErabValueKind.Bool)
            {
                return true;
            }
            if (isV13 &&
                (rawKind == (byte)ErabValueKind.Int32 ||
                 rawKind == (byte)ErabValueKind.Int64 ||
                 rawKind == (byte)ErabValueKind.Float32))
            {
                return true;
            }
            return false;
        }

        private static double ReadDoubleLE(byte[] buf, ref int offset)
        {
            return BitConverter.Int64BitsToDouble(ReadInt64LE(buf, ref offset));
        }

        private static long ReadInt64LE(byte[] buf, ref int offset)
        {
            ulong lo = ReadUInt32LE(buf, ref offset);
            ulong hi = ReadUInt32LE(buf, ref offset);
            return unchecked((long)(lo | (hi << 32)));
        }

        private static float ReadFloat32LE(byte[] buf, ref int offset)
        {
            byte[] b = new byte[4];
            b[0] = buf[offset++];
            b[1] = buf[offset++];
            b[2] = buf[offset++];
            b[3] = buf[offset++];
            if (!BitConverter.IsLittleEndian)
            {
                Array.Reverse(b);
            }
            return BitConverter.ToSingle(b, 0);
        }
    }
}
