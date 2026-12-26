using System;
using System.Collections.Generic;
using System.IO;
using Era.M1.Bytecode;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class AdversarialM2Tests
    {
        private static ErabModule BuildValidNumberProgram(double a, double b)
        {
            ErabModule mod = new ErabModule();
            uint mainName = mod.InternSymbol("main");
            ushort ka = mod.AddNumberConstant(a);
            ushort kb = mod.AddNumberConstant(b);

            mod.Functions.Add(new FunctionEntry(mainName, 0, ReturnKind.Void, 3, 0, 5));
            mod.Instructions.Add(new Instruction(Opcode.LOADK, 0, ka));
            mod.Instructions.Add(new Instruction(Opcode.LOADK, 1, kb));
            mod.Instructions.Add(new Instruction(Opcode.ADD, 2, 0, 1));
            mod.Instructions.Add(new Instruction(Opcode.PRINT, 2));
            mod.Instructions.Add(new Instruction(Opcode.RET));
            mod.EntryFuncIndex = 0;
            return mod;
        }

        private static byte[] BuildRawHeader(
            byte m0,
            byte m1,
            byte m2,
            byte m3,
            ushort major,
            ushort minor,
            uint flags,
            int entryFuncIndex,
            uint symCount,
            uint constCount,
            uint funcCount,
            uint instrCount,
            int totalBytes)
        {
            byte[] buf = new byte[totalBytes];
            buf[0] = m0;
            buf[1] = m1;
            buf[2] = m2;
            buf[3] = m3;
            WriteUInt16LE(buf, 4, major);
            WriteUInt16LE(buf, 6, minor);
            WriteUInt32LE(buf, 8, flags);
            WriteUInt32LE(buf, 12, unchecked((uint)entryFuncIndex));
            WriteUInt32LE(buf, 16, symCount);
            WriteUInt32LE(buf, 20, constCount);
            WriteUInt32LE(buf, 24, funcCount);
            WriteUInt32LE(buf, 28, instrCount);
            return buf;
        }

        private static void WriteUInt16LE(byte[] buf, int offset, ushort value)
        {
            buf[offset] = (byte)(value & 0xFF);
            buf[offset + 1] = (byte)((value >> 8) & 0xFF);
        }

        private static void WriteUInt32LE(byte[] buf, int offset, uint value)
        {
            buf[offset] = (byte)(value & 0xFF);
            buf[offset + 1] = (byte)((value >> 8) & 0xFF);
            buf[offset + 2] = (byte)((value >> 16) & 0xFF);
            buf[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        private static bool HasDiagnosticCode(List<ValidationDiagnostic> diags, string code)
        {
            for (int i = 0; i < diags.Count; i++)
            {
                if (string.Equals(diags[i].Code, code, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static ErabModule BuildSingleInstructionFuncModule(
            ReturnKind returnKind,
            ushort arity,
            ushort regCount,
            params Instruction[] body)
        {
            ErabModule mod = new ErabModule();
            uint fnSym = mod.InternSymbol("f");
            mod.Functions.Add(new FunctionEntry(fnSym, arity, returnKind, regCount, 0, (uint)body.Length));
            for (int i = 0; i < body.Length; i++)
            {
                mod.Instructions.Add(body[i]);
            }
            mod.EntryFuncIndex = arity == 0 ? 0 : -1;
            return mod;
        }

        [Test]
        public void LoaderLimits_DefaultsAndConstructorBounds()
        {
            Assert.Equal(16 * 1024 * 1024, ErabModule.MaxFileBytes, "ErabModule.MaxFileBytes");
            Assert.Equal(ErabModule.MaxFileBytes, ErabWriter.MaxFileBytes, "ErabWriter.MaxFileBytes");
            Assert.Equal(16 * 1024 * 1024, LoaderLimits.DefaultMaxFileBytes, "DefaultMaxFileBytes");
            Assert.Equal(65536, LoaderLimits.DefaultMaxSymbols, "DefaultMaxSymbols");
            Assert.Equal(65536, LoaderLimits.DefaultMaxSymbolBytes, "DefaultMaxSymbolBytes");
            Assert.Equal(65536, LoaderLimits.DefaultMaxConstants, "DefaultMaxConstants");
            Assert.Equal(65536, LoaderLimits.DefaultMaxFunctions, "DefaultMaxFunctions");
            Assert.True(LoaderLimits.DefaultMaxFunctions <= 65536, "MaxFunctions <= 65536");
            Assert.Equal(1048576, LoaderLimits.DefaultMaxInstructions, "DefaultMaxInstructions");
            Assert.Equal(1024, LoaderLimits.DefaultMaxRegistersPerFunction, "DefaultMaxRegistersPerFunction");

            LoaderLimits def = LoaderLimits.Default;
            LoaderLimits fresh = new LoaderLimits();
            Assert.Equal(def.MaxFileBytes, fresh.MaxFileBytes, "Default MaxFileBytes");
            Assert.Equal(def.MaxSymbols, fresh.MaxSymbols, "Default MaxSymbols");
            Assert.Equal(def.MaxSymbolBytes, fresh.MaxSymbolBytes, "Default MaxSymbolBytes");
            Assert.Equal(def.MaxConstants, fresh.MaxConstants, "Default MaxConstants");
            Assert.Equal(def.MaxFunctions, fresh.MaxFunctions, "Default MaxFunctions");
            Assert.Equal(def.MaxInstructions, fresh.MaxInstructions, "Default MaxInstructions");
            Assert.Equal(def.MaxRegistersPerFunction, fresh.MaxRegistersPerFunction, "Default MaxRegistersPerFunction");

            // Valid boundary construction
            LoaderLimits minBounds = new LoaderLimits(1, 0, 0, 0, 0, 0, 0);
            Assert.Equal(1, minBounds.MaxFileBytes, "Min maxFileBytes");
            LoaderLimits maxBounds = new LoaderLimits(ErabModule.MaxFileBytes, 100000, ErabModule.MaxFileBytes, 65536, 65536, 2000000, 65535);
            Assert.Equal(65535, maxBounds.MaxRegistersPerFunction, "Max maxRegistersPerFunction");

            // Invalid bounds
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(0, 1, 1, 1, 1, 1, 1); }, "maxFileBytes == 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(-1, 1, 1, 1, 1, 1, 1); }, "maxFileBytes < 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(ErabModule.MaxFileBytes + 1, 1, 1, 1, 1, 1, 1); }, "maxFileBytes > 16 MiB");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, -1, 1, 1, 1, 1, 1); }, "maxSymbols < 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, 1, -1, 1, 1, 1, 1); }, "maxSymbolBytes < 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, 1, ErabModule.MaxFileBytes + 1, 1, 1, 1, 1); }, "maxSymbolBytes > 16 MiB");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, 1, 1, -1, 1, 1, 1); }, "maxConstants < 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, 1, 1, 65537, 1, 1, 1); }, "maxConstants > 65536");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, 1, 1, 1, -1, 1, 1); }, "maxFunctions < 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, 1, 1, 1, 65537, 1, 1); }, "maxFunctions > 65536");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, 1, 1, 1, 1, -1, 1); }, "maxInstructions < 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, 1, 1, 1, 1, 1, -1); }, "maxRegistersPerFunction < 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new LoaderLimits(1024, 1, 1, 1, 1, 1, 65536); }, "maxRegistersPerFunction > 65535");
        }

        [Test]
        public void WriterAndReader_MaxFileBytes_Enforcement()
        {
            // ErabWriter.Serialize fixed-section pre-check (32 + 2097149 * 8 = 16777224 > 16777216)
            ErabModule hugeFixed = new ErabModule();
            int countForOverflow = ((ErabModule.MaxFileBytes - 32) / 8) + 1;
            hugeFixed.Instructions.Capacity = countForOverflow;
            Instruction nop = new Instruction(Opcode.NOP);
            for (int i = 0; i < countForOverflow; i++)
            {
                hugeFixed.Instructions.Add(nop);
            }
            Assert.Throws<InvalidOperationException>(
                delegate() { ErabWriter.Serialize(hugeFixed); },
                "Writer rejects fixed sections exceeding MaxFileBytes");

            // ErabWriter.Serialize symbol payload size check (32 + 4 + (MaxFileBytes - 35) = MaxFileBytes + 1)
            ErabModule hugeSym = new ErabModule();
            hugeSym.Symbols.Add(new string('a', ErabModule.MaxFileBytes - 35));
            Assert.Throws<InvalidOperationException>(
                delegate() { ErabWriter.Serialize(hugeSym); },
                "Writer rejects symbol payload exceeding MaxFileBytes");

            // ErabReader.Deserialize buffer > MaxFileBytes (16 MiB + 1)
            byte[] overMaxBuf = new byte[ErabModule.MaxFileBytes + 1];
            overMaxBuf[0] = 0x45;
            overMaxBuf[1] = 0x52;
            overMaxBuf[2] = 0x41;
            overMaxBuf[3] = 0x42;
            overMaxBuf[4] = 1;
            Assert.Throws<ErabLoadException>(
                delegate() { ErabReader.Deserialize(overMaxBuf); },
                "Deserialize rejects 16 MiB + 1 buffer");

            // ErabReader.Read file-size pre-check (16 MiB + 1 file on disk, and custom MaxFileBytes)
            string largePath = Path.Combine(Path.GetTempPath(), "era_m2_large_" + Guid.NewGuid().ToString("N") + ".erab");
            string smallPath = Path.Combine(Path.GetTempPath(), "era_m2_small_" + Guid.NewGuid().ToString("N") + ".erab");
            try
            {
                using (FileStream fs = new FileStream(largePath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.SetLength((long)ErabModule.MaxFileBytes + 1L);
                }

                Assert.Throws<ErabLoadException>(
                    delegate() { ErabReader.Read(largePath); },
                    "Read rejects 16 MiB + 1 file via pre-check");

                byte[] validBytes = ErabWriter.Serialize(BuildValidNumberProgram(1.0, 2.0));
                File.WriteAllBytes(smallPath, validBytes);

                LoaderLimits tightFile = new LoaderLimits(validBytes.Length - 1, 100, 100, 100, 100, 100, 16);
                Assert.Throws<ErabLoadException>(
                    delegate() { ErabReader.Read(smallPath, tightFile); },
                    "Read rejects file exceeding custom MaxFileBytes");

                LoaderLimits exactFile = new LoaderLimits(validBytes.Length, 100, 100, 100, 100, 100, 16);
                ErabModule loaded = ErabReader.Read(smallPath, exactFile);
                Assert.Equal(1, loaded.Functions.Count, "Read succeeds at exact custom MaxFileBytes");

                Assert.Throws<ArgumentException>(delegate() { ErabReader.Read(null, LoaderLimits.Default); }, "Read null path");
                Assert.Throws<ArgumentException>(delegate() { ErabReader.Read(string.Empty, LoaderLimits.Default); }, "Read empty path");
                Assert.Throws<ArgumentNullException>(delegate() { ErabReader.Read(smallPath, null); }, "Read null limits");
                Assert.Throws<ArgumentNullException>(delegate() { ErabReader.Deserialize(validBytes, null); }, "Deserialize null limits");
            }
            finally
            {
                if (File.Exists(largePath))
                {
                    File.Delete(largePath);
                }
                if (File.Exists(smallPath))
                {
                    File.Delete(smallPath);
                }
            }
        }

        [Test]
        public void Reader_EarlyHeaderAndCustomLimitsRejection()
        {
            byte[][] badHeaders = new byte[][]
            {
                new byte[0],
                new byte[31],
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'C', 1, 0, 0, -1, 0, 0, 0, 0, 32),
                BuildRawHeader(0, 0, 0, 0, 1, 0, 0, -1, 0, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 2, 0, 0, -1, 0, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 4, 0, -1, 0, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 0, 0, 0, -1, 0, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 1, -1, 0, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0x80000000u, -1, 0, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, -2, 0, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, int.MinValue, 0, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, 0, 0, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, 1, 0, 0, 1, 0, 56),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, -1, 65537u, 0, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, -1, 0, 65537u, 0, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, -1, 0, 0, 65537u, 0, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, -1, 0, 0, 0, 1048577u, 32),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, -1, 0, 0, 0, 100u, 100),
                BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, -1, 0xFFFFFFFFu, 0xFFFFFFFFu, 0, 0, 64)
            };

            for (int i = 0; i < badHeaders.Length; i++)
            {
                byte[] candidate = badHeaders[i];
                Assert.Throws<ErabLoadException>(
                    delegate() { ErabReader.Deserialize(candidate); },
                    "Bad header case #" + i);
            }

            // Custom LoaderLimits enforcement on a valid serialized module
            ErabModule mod = BuildValidNumberProgram(10.0, 20.0);
            mod.Symbols.Add("extra_sym_long_name");
            byte[] bytes = ErabWriter.Serialize(mod);

            // Baseline valid with generous custom limits
            LoaderLimits generous = new LoaderLimits(4096, 2, 32, 2, 1, 5, 3);
            ErabModule ok = ErabReader.Deserialize(bytes, generous);
            Assert.Equal(5, ok.Instructions.Count, "Generous custom limits deserialize");

            LoaderLimits[] tightLimits = new LoaderLimits[]
            {
                new LoaderLimits(bytes.Length - 1, 2, 32, 2, 1, 5, 3), // MaxFileBytes
                new LoaderLimits(4096, 1, 32, 2, 1, 5, 3),             // MaxSymbols
                new LoaderLimits(4096, 2, 5, 2, 1, 5, 3),              // MaxSymbolBytes
                new LoaderLimits(4096, 2, 32, 1, 1, 5, 3),             // MaxConstants
                new LoaderLimits(4096, 2, 32, 2, 0, 5, 3),             // MaxFunctions
                new LoaderLimits(4096, 2, 32, 2, 1, 4, 3),             // MaxInstructions
                new LoaderLimits(4096, 2, 32, 2, 1, 5, 2)              // MaxRegistersPerFunction
            };

            for (int i = 0; i < tightLimits.Length; i++)
            {
                LoaderLimits lim = tightLimits[i];
                Assert.Throws<ErabLoadException>(
                    delegate() { ErabReader.Deserialize(bytes, lim); },
                    "Tight custom limit #" + i);
            }
        }

        [Test]
        public void WriterAndReader_StrictUtf8_Padding_And_ConstTag()
        {
            // Writer rejects lone UTF-16 surrogates
            string[] badSurrogates = new string[] { "\uD800", "\uDC00", "prefix\uD83Dsuffix", "a\uDC01" };
            for (int i = 0; i < badSurrogates.Length; i++)
            {
                ErabModule badMod = new ErabModule();
                badMod.Symbols.Add(badSurrogates[i]);
                Assert.Throws<ArgumentException>(
                    delegate() { ErabWriter.Serialize(badMod); },
                    "Writer rejects surrogate #" + i);
            }

            // Writer rejects null symbol, null function, invalid Magic, invalid ConstTag
            ErabModule nullSymMod = new ErabModule();
            nullSymMod.Symbols.Add(null);
            Assert.Throws<ArgumentException>(delegate() { ErabWriter.Serialize(nullSymMod); }, "Writer rejects null symbol");

            ErabModule nullFnMod = new ErabModule();
            nullFnMod.Functions.Add(null);
            Assert.Throws<ArgumentException>(delegate() { ErabWriter.Serialize(nullFnMod); }, "Writer rejects null function");

            ErabModule badMagicMod = new ErabModule();
            badMagicMod.Magic = new byte[] { 1, 2, 3 };
            Assert.Throws<ArgumentException>(delegate() { ErabWriter.Serialize(badMagicMod); }, "Writer rejects short Magic");

            byte[] invalidTags = new byte[] { 0, 3, 255 };
            for (int i = 0; i < invalidTags.Length; i++)
            {
                ErabModule badTagMod = new ErabModule();
                badTagMod.Constants.Add(new ConstantEntry((ConstTag)invalidTags[i], 0.0, 0u));
                Assert.Throws<ArgumentException>(
                    delegate() { ErabWriter.Serialize(badTagMod); },
                    "Writer rejects invalid ConstTag " + invalidTags[i]);
            }

            // Reader rejects invalid UTF-8 byte sequences
            byte[][] badUtf8Seqs = new byte[][]
            {
                new byte[] { 0x80 },
                new byte[] { 0xFF },
                new byte[] { 0xC0, 0xAF },
                new byte[] { 0xE2, 0x82 },
                new byte[] { 0xED, 0xA0, 0x80 },
                new byte[] { 0xF4, 0x90, 0x80, 0x80 }
            };
            for (int i = 0; i < badUtf8Seqs.Length; i++)
            {
                byte[] seq = badUtf8Seqs[i];
                byte[] raw = BuildRawHeader((byte)'E', (byte)'R', (byte)'A', (byte)'B', 1, 0, 0, -1, 1, 0, 0, 0, 32 + 4 + seq.Length);
                WriteUInt32LE(raw, 32, (uint)seq.Length);
                Buffer.BlockCopy(seq, 0, raw, 36, seq.Length);
                Assert.Throws<ErabLoadException>(
                    delegate() { ErabReader.Deserialize(raw); },
                    "Reader rejects invalid UTF-8 #" + i);
            }

            // Utf8String 4-byte zero-padding: 0u accepted, != 0u rejected; invalid ConstTag in reader rejected
            ErabModule strMod = new ErabModule();
            uint sIdx = strMod.InternSymbol("hello");
            strMod.Constants.Add(ConstantEntry.FromStringSym(sIdx));
            byte[] serialized = ErabWriter.Serialize(strMod);
            // Layout: 32 header + (4 + 5) symbol = 41; constant at 41: [41]=tag(2), [42..45]=symIdx, [46..49]=padding
            Assert.Equal(50, serialized.Length, "Serialized Utf8String module length");
            Assert.Equal((byte)0, serialized[46], "Padding byte 0 == 0");
            Assert.Equal((byte)0, serialized[47], "Padding byte 1 == 0");
            Assert.Equal((byte)0, serialized[48], "Padding byte 2 == 0");
            Assert.Equal((byte)0, serialized[49], "Padding byte 3 == 0");

            ErabModule cleanStr = ErabReader.Deserialize(serialized);
            Assert.Equal(ConstTag.Utf8String, cleanStr.Constants[0].Tag, "Utf8String tag");
            Assert.Equal(0u, cleanStr.Constants[0].StringSymIdx, "Utf8String symIdx");

            for (int bytePos = 46; bytePos <= 49; bytePos++)
            {
                byte[] dirtyPadding = (byte[])serialized.Clone();
                dirtyPadding[bytePos] = 1;
                Assert.Throws<ErabLoadException>(
                    delegate() { ErabReader.Deserialize(dirtyPadding); },
                    "Reader rejects non-zero padding at offset " + bytePos);
            }

            for (int i = 0; i < invalidTags.Length; i++)
            {
                byte[] badTagBytes = (byte[])serialized.Clone();
                badTagBytes[41] = invalidTags[i];
                Assert.Throws<ErabLoadException>(
                    delegate() { ErabReader.Deserialize(badTagBytes); },
                    "Reader rejects invalid ConstTag " + invalidTags[i]);
            }

            // Truncation inside symbol data / constant pool / function table / instruction stream
            byte[] validProgram = ErabWriter.Serialize(BuildValidNumberProgram(1.0, 2.0));
            for (int truncLen = 32; truncLen < validProgram.Length; truncLen++)
            {
                byte[] truncated = new byte[truncLen];
                Buffer.BlockCopy(validProgram, 0, truncated, 0, truncLen);
                Assert.Throws<ErabLoadException>(
                    delegate() { ErabReader.Deserialize(truncated); },
                    "Reader rejects truncated buffer length " + truncLen);
            }
        }

        [Test]
        public void Validator_SymbolsConstantsEmptyLibraryAndEntryNameRules()
        {
            List<ValidationDiagnostic> diags;

            // Empty library: Functions.Count == 0 && EntryFuncIndex == -1 -> valid
            ErabModule emptyLib = new ErabModule();
            emptyLib.EntryFuncIndex = -1;
            Assert.True(ErabValidator.TryValidate(emptyLib, out diags), "Empty library valid");
            Assert.Equal(0, diags.Count, "Empty library 0 diagnostics");

            // Non-empty library: Functions.Count > 0 && EntryFuncIndex == -1 -> valid
            ErabModule nonEmptyLib = new ErabModule();
            uint fnSym = nonEmptyLib.InternSymbol("lib_fn");
            nonEmptyLib.Functions.Add(new FunctionEntry(fnSym, 1, ReturnKind.Number, 1, 0, 1));
            nonEmptyLib.Instructions.Add(new Instruction(Opcode.RET, 1, 0, 0, 0));
            nonEmptyLib.EntryFuncIndex = -1;
            Assert.True(ErabValidator.TryValidate(nonEmptyLib, out diags), "Non-empty library valid");

            // Symbols[i] == null rejected without CLR NullReferenceException
            ErabModule nullSymMod = BuildValidNumberProgram(1.0, 2.0);
            nullSymMod.Symbols.Add(null);
            Assert.False(ErabValidator.TryValidate(nullSymMod, out diags), "Null symbol rejected");
            Assert.True(HasDiagnosticCode(diags, "ERAB_NULL_SYMBOL"), "ERAB_NULL_SYMBOL reported");

            // Function pointing to a null symbol slot must also not throw NullReferenceException
            ErabModule fnNullSym = new ErabModule();
            fnNullSym.Symbols.Add(null);
            fnNullSym.Functions.Add(new FunctionEntry(0u, 0, ReturnKind.Void, 0, 0, 1));
            fnNullSym.Instructions.Add(new Instruction(Opcode.RET));
            fnNullSym.EntryFuncIndex = 0;
            Assert.False(ErabValidator.TryValidate(fnNullSym, out diags), "Null symbol referenced by fn rejected");
            Assert.True(HasDiagnosticCode(diags, "ERAB_NULL_SYMBOL"), "ERAB_NULL_SYMBOL on referenced symbol");

            // NaN / +Infinity / -Infinity numeric constants allowed and round-trip
            ErabModule specialNums = new ErabModule();
            uint mSym = specialNums.InternSymbol("main");
            ushort kNan = specialNums.AddNumberConstant(double.NaN);
            ushort kPInf = specialNums.AddNumberConstant(double.PositiveInfinity);
            ushort kNInf = specialNums.AddNumberConstant(double.NegativeInfinity);
            specialNums.Functions.Add(new FunctionEntry(mSym, 0, ReturnKind.Void, 3, 0, 7));
            specialNums.Instructions.Add(new Instruction(Opcode.LOADK, 0, kNan));
            specialNums.Instructions.Add(new Instruction(Opcode.LOADK, 1, kPInf));
            specialNums.Instructions.Add(new Instruction(Opcode.LOADK, 2, kNInf));
            specialNums.Instructions.Add(new Instruction(Opcode.PRINT, 0));
            specialNums.Instructions.Add(new Instruction(Opcode.PRINT, 1));
            specialNums.Instructions.Add(new Instruction(Opcode.PRINT, 2));
            specialNums.Instructions.Add(new Instruction(Opcode.RET));
            specialNums.EntryFuncIndex = 0;
            Assert.True(ErabValidator.TryValidate(specialNums, out diags), "NaN/+Inf/-Inf constants valid");

            // EntryFuncIndex empty-name exemption vs non-entry empty-name rejection
            ErabModule entryEmptyName = new ErabModule();
            uint emptyIdx = entryEmptyName.InternSymbol(string.Empty);
            uint helperIdx = entryEmptyName.InternSymbol("helper");
            entryEmptyName.Functions.Add(new FunctionEntry(helperIdx, 0, ReturnKind.Void, 0, 0, 1));
            entryEmptyName.Functions.Add(new FunctionEntry(emptyIdx, 0, ReturnKind.Void, 0, 1, 1));
            entryEmptyName.Instructions.Add(new Instruction(Opcode.RET));
            entryEmptyName.Instructions.Add(new Instruction(Opcode.RET));
            entryEmptyName.EntryFuncIndex = 1;
            Assert.True(ErabValidator.TryValidate(entryEmptyName, out diags), "Entry function allowed empty name");

            ErabModule nonEntryEmptyName = new ErabModule();
            uint eIdx = nonEntryEmptyName.InternSymbol(string.Empty);
            uint mainIdx = nonEntryEmptyName.InternSymbol("main");
            nonEntryEmptyName.Functions.Add(new FunctionEntry(eIdx, 0, ReturnKind.Void, 0, 0, 1));
            nonEntryEmptyName.Functions.Add(new FunctionEntry(mainIdx, 0, ReturnKind.Void, 0, 1, 1));
            nonEntryEmptyName.Instructions.Add(new Instruction(Opcode.RET));
            nonEntryEmptyName.Instructions.Add(new Instruction(Opcode.RET));
            nonEntryEmptyName.EntryFuncIndex = 1;
            Assert.False(ErabValidator.TryValidate(nonEntryEmptyName, out diags), "Non-entry empty name rejected");
            Assert.True(HasDiagnosticCode(diags, "ERAB_EMPTY_FUNC_NAME"), "ERAB_EMPTY_FUNC_NAME");
            Assert.Equal(0, diags[0].FunctionIndex, "Empty name diagnostic FunctionIndex");

            // Library function (EntryFuncIndex == -1) with empty name must also be rejected
            ErabModule libEmptyName = new ErabModule();
            uint libE = libEmptyName.InternSymbol(string.Empty);
            libEmptyName.Functions.Add(new FunctionEntry(libE, 0, ReturnKind.Void, 0, 0, 1));
            libEmptyName.Instructions.Add(new Instruction(Opcode.RET));
            libEmptyName.EntryFuncIndex = -1;
            Assert.False(ErabValidator.TryValidate(libEmptyName, out diags), "Library function empty name rejected");
            Assert.True(HasDiagnosticCode(diags, "ERAB_EMPTY_FUNC_NAME"), "Library ERAB_EMPTY_FUNC_NAME");
        }

        [Test]
        public void Validator_SlicesTerminationAndRegisterLimits()
        {
            List<ValidationDiagnostic> diags;

            // CodeLength == 0
            ErabModule zeroSlice = new ErabModule();
            uint fnSym = zeroSlice.InternSymbol("f");
            zeroSlice.Functions.Add(new FunctionEntry(fnSym, 0, ReturnKind.Void, 0, 0, 0));
            zeroSlice.Instructions.Add(new Instruction(Opcode.RET));
            zeroSlice.EntryFuncIndex = 0;
            Assert.False(ErabValidator.TryValidate(zeroSlice, out diags), "CodeLength == 0 rejected");
            Assert.True(HasDiagnosticCode(diags, "ERAB_EMPTY_FUNC_SLICE"), "ERAB_EMPTY_FUNC_SLICE");

            // Out-of-bounds slice (including uint overflow near uint.MaxValue)
            ErabModule oobSlice = new ErabModule();
            uint oobSym = oobSlice.InternSymbol("f");
            oobSlice.Functions.Add(new FunctionEntry(oobSym, 0, ReturnKind.Void, 0, uint.MaxValue - 1u, 4u));
            oobSlice.Instructions.Add(new Instruction(Opcode.RET));
            oobSlice.EntryFuncIndex = 0;
            Assert.False(ErabValidator.TryValidate(oobSlice, out diags), "Overflowing slice rejected");
            Assert.True(HasDiagnosticCode(diags, "ERAB_SLICE_OUT_OF_BOUNDS"), "ERAB_SLICE_OUT_OF_BOUNDS");

            // Overlapping slices: identical, partial, nested, reverse order
            uint[,] overlapCases = new uint[,]
            {
                { 0u, 2u, 0u, 2u },
                { 0u, 3u, 2u, 2u },
                { 0u, 4u, 1u, 2u },
                { 2u, 2u, 0u, 3u }
            };
            for (int i = 0; i < overlapCases.GetLength(0); i++)
            {
                ErabModule ov = new ErabModule();
                uint s0 = ov.InternSymbol("f0");
                uint s1 = ov.InternSymbol("f1");
                ov.Functions.Add(new FunctionEntry(s0, 0, ReturnKind.Void, 0, overlapCases[i, 0], overlapCases[i, 1]));
                ov.Functions.Add(new FunctionEntry(s1, 0, ReturnKind.Void, 0, overlapCases[i, 2], overlapCases[i, 3]));
                for (int k = 0; k < 4; k++)
                {
                    ov.Instructions.Add(new Instruction(Opcode.RET));
                }
                ov.EntryFuncIndex = 0;
                Assert.False(ErabValidator.TryValidate(ov, out diags), "Overlap case #" + i);
                Assert.True(HasDiagnosticCode(diags, "ERAB_SLICE_OVERLAP"), "ERAB_SLICE_OVERLAP case #" + i);
            }

            // Non-adjacent disjoint slices (out-of-order with gap) -> valid
            ErabModule disjoint = new ErabModule();
            uint d0 = disjoint.InternSymbol("first_at_end");
            uint d1 = disjoint.InternSymbol("second_at_start");
            disjoint.Functions.Add(new FunctionEntry(d0, 0, ReturnKind.Void, 1, 3, 2));
            disjoint.Functions.Add(new FunctionEntry(d1, 0, ReturnKind.Void, 0, 0, 1));
            disjoint.Instructions.Add(new Instruction(Opcode.RET)); // ip 0: second_at_start
            disjoint.Instructions.Add(new Instruction(Opcode.NOP)); // ip 1: gap
            disjoint.Instructions.Add(new Instruction(Opcode.NOP)); // ip 2: gap
            disjoint.Instructions.Add(new Instruction(Opcode.CALL, 0, 0, 1, 0)); // ip 3: first_at_end
            disjoint.Instructions.Add(new Instruction(Opcode.HALT)); // ip 4: first_at_end
            disjoint.EntryFuncIndex = 0;
            Assert.True(ErabValidator.TryValidate(disjoint, out diags), "Non-adjacent disjoint slices valid");

            // Static RET/HALT termination enforcement
            Instruction[] nonTerminators = new Instruction[]
            {
                new Instruction(Opcode.NOP),
                new Instruction(Opcode.LOADK, 0, 0),
                new Instruction(Opcode.MOVE, 0, 0),
                new Instruction(Opcode.ADD, 0, 0, 0),
                new Instruction(Opcode.PRINT, 0)
            };
            for (int i = 0; i < nonTerminators.Length; i++)
            {
                ErabModule noTerm = new ErabModule();
                uint ntSym = noTerm.InternSymbol("main");
                noTerm.AddNumberConstant(1.0);
                noTerm.Functions.Add(new FunctionEntry(ntSym, 0, ReturnKind.Void, 1, 0, 2));
                noTerm.Instructions.Add(new Instruction(Opcode.LOADK, 0, 0));
                noTerm.Instructions.Add(nonTerminators[i]);
                noTerm.EntryFuncIndex = 0;
                Assert.False(ErabValidator.TryValidate(noTerm, out diags), "Non-terminator #" + i);
                Assert.True(HasDiagnosticCode(diags, "ERAB_MISSING_TERMINATOR"), "ERAB_MISSING_TERMINATOR #" + i);
            }

            // RegisterCount > MaxRegistersPerFunction (default 1024 and custom)
            ErabModule tooManyRegs = BuildSingleInstructionFuncModule(
                ReturnKind.Void,
                0,
                (ushort)(LoaderLimits.DefaultMaxRegistersPerFunction + 1),
                new Instruction(Opcode.RET));
            Assert.False(ErabValidator.TryValidate(tooManyRegs, out diags), "RegisterCount > 1024 rejected");
            Assert.True(HasDiagnosticCode(diags, "ERAB_REG_LIMIT_EXCEEDED"), "ERAB_REG_LIMIT_EXCEEDED");

            ErabModule exactRegs = BuildSingleInstructionFuncModule(
                ReturnKind.Void,
                0,
                (ushort)LoaderLimits.DefaultMaxRegistersPerFunction,
                new Instruction(Opcode.RET));
            Assert.True(ErabValidator.TryValidate(exactRegs, out diags), "RegisterCount == 1024 allowed");

            // RegisterCount < Arity, Arity > 255, bad ReturnKind, non-zero reserved
            ErabModule regLtArity = BuildSingleInstructionFuncModule(ReturnKind.Void, 2, 1, new Instruction(Opcode.RET));
            Assert.False(ErabValidator.TryValidate(regLtArity, out diags), "RegisterCount < Arity");
            Assert.True(HasDiagnosticCode(diags, "ERAB_REG_LESS_THAN_ARITY"), "ERAB_REG_LESS_THAN_ARITY");

            ErabModule bigArity = BuildSingleInstructionFuncModule(ReturnKind.Void, 256, 256, new Instruction(Opcode.RET));
            Assert.False(ErabValidator.TryValidate(bigArity, out diags), "Arity > 255");
            Assert.True(HasDiagnosticCode(diags, "ERAB_BAD_ARITY"), "ERAB_BAD_ARITY");

            ErabModule badRetKind = BuildSingleInstructionFuncModule((ReturnKind)2, 0, 0, new Instruction(Opcode.RET));
            Assert.False(ErabValidator.TryValidate(badRetKind, out diags), "Invalid ReturnKind");
            Assert.True(HasDiagnosticCode(diags, "ERAB_BAD_RETURN_KIND"), "ERAB_BAD_RETURN_KIND");

            ErabModule badRes1 = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 0, new Instruction(Opcode.RET));
            badRes1.Functions[0].Reserved = 1;
            Assert.False(ErabValidator.TryValidate(badRes1, out diags), "Non-zero Reserved");
            Assert.True(HasDiagnosticCode(diags, "ERAB_NONZERO_RESERVED"), "ERAB_NONZERO_RESERVED 1");

            ErabModule badRes2 = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 0, new Instruction(Opcode.RET));
            badRes2.Functions[0].Reserved2 = 1;
            Assert.False(ErabValidator.TryValidate(badRes2, out diags), "Non-zero Reserved2");
            Assert.True(HasDiagnosticCode(diags, "ERAB_NONZERO_RESERVED"), "ERAB_NONZERO_RESERVED 2");

            ErabModule badRes3 = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 0, new Instruction(Opcode.RET));
            badRes3.Functions[0].Reserved3 = 1;
            Assert.False(ErabValidator.TryValidate(badRes3, out diags), "Non-zero Reserved3");
            Assert.True(HasDiagnosticCode(diags, "ERAB_NONZERO_RESERVED"), "ERAB_NONZERO_RESERVED 3");
        }

        [Test]
        public void Validator_CanonicalZeroUnusedOperands_AllOpcodes()
        {
            List<ValidationDiagnostic> diags;

            // Helper checks: each module has valid initialized r0, r1 (and r2) plus a helper fn if testing CALL
            Instruction[] badUnusedCases = new Instruction[]
            {
                new Instruction(Opcode.NOP, 1, 0, 0, 0),
                new Instruction(Opcode.NOP, 0, 1, 0, 0),
                new Instruction(Opcode.NOP, 0, 0, 1, 0),
                new Instruction(Opcode.NOP, 0, 0, 0, 1),
                new Instruction(Opcode.LOADK, 1, 0, 0, 0),
                new Instruction(Opcode.LOADK, 0, 0, 0, 1),
                new Instruction(Opcode.MOVE, 1, 1, 0, 0),
                new Instruction(Opcode.MOVE, 0, 1, 0, 1),
                new Instruction(Opcode.ADD, 1, 2, 0, 1),
                new Instruction(Opcode.SUB, 1, 2, 0, 1),
                new Instruction(Opcode.MUL, 1, 2, 0, 1),
                new Instruction(Opcode.DIV, 1, 2, 0, 1),
                new Instruction(Opcode.NEG, 1, 2, 0, 0),
                new Instruction(Opcode.NEG, 0, 2, 0, 1),
                new Instruction(Opcode.CALL, 0, 1, 1, 0), // callee 1 is Void -> A must be 0
                new Instruction(Opcode.CALL, 0, 0, 1, 2), // Aux == 0 -> C must be 0
                new Instruction(Opcode.PRINT, 1, 0, 0, 0),
                new Instruction(Opcode.PRINT, 0, 0, 1, 0),
                new Instruction(Opcode.PRINT, 0, 0, 0, 1)
            };

            for (int i = 0; i < badUnusedCases.Length; i++)
            {
                ErabModule mod = new ErabModule();
                uint mSym = mod.InternSymbol("main");
                uint hSym = mod.InternSymbol("helper");
                ushort k = mod.AddNumberConstant(1.0);
                mod.Functions.Add(new FunctionEntry(mSym, 0, ReturnKind.Void, 3, 0, 4)); // fn 0
                mod.Functions.Add(new FunctionEntry(hSym, 0, ReturnKind.Void, 0, 4, 1)); // fn 1
                mod.Instructions.Add(new Instruction(Opcode.LOADK, 0, k));
                mod.Instructions.Add(new Instruction(Opcode.LOADK, 1, k));
                mod.Instructions.Add(badUnusedCases[i]);
                mod.Instructions.Add(new Instruction(Opcode.RET));
                mod.Instructions.Add(new Instruction(Opcode.RET)); // helper
                mod.EntryFuncIndex = 0;

                Assert.False(ErabValidator.TryValidate(mod, out diags), "Non-zero unused operand case #" + i);
                Assert.True(HasDiagnosticCode(diags, "ERAB_NONZERO_UNUSED_OPERAND"), "ERAB_NONZERO_UNUSED_OPERAND case #" + i);
            }

            // RET and HALT non-zero unused operands
            Instruction[] badTerminators = new Instruction[]
            {
                new Instruction(Opcode.RET, 0, 1, 0, 0), // Void RET with A != 0
                new Instruction(Opcode.RET, 0, 0, 1, 0), // RET with B != 0
                new Instruction(Opcode.RET, 0, 0, 0, 1), // RET with C != 0
                new Instruction(Opcode.HALT, 1, 0, 0, 0),
                new Instruction(Opcode.HALT, 0, 1, 0, 0),
                new Instruction(Opcode.HALT, 0, 0, 1, 0),
                new Instruction(Opcode.HALT, 0, 0, 0, 1)
            };

            for (int i = 0; i < badTerminators.Length; i++)
            {
                ErabModule mod = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 2, badTerminators[i]);
                Assert.False(ErabValidator.TryValidate(mod, out diags), "Terminator unused operand #" + i);
                Assert.True(HasDiagnosticCode(diags, "ERAB_NONZERO_UNUSED_OPERAND"), "Terminator ERAB_NONZERO_UNUSED_OPERAND #" + i);
            }

            // Number RET with B != 0 or C != 0
            ErabModule numRetBadB = BuildSingleInstructionFuncModule(
                ReturnKind.Number,
                1,
                1,
                new Instruction(Opcode.RET, 1, 0, 1, 0));
            Assert.False(ErabValidator.TryValidate(numRetBadB, out diags), "Number RET B != 0");
            Assert.True(HasDiagnosticCode(diags, "ERAB_NONZERO_UNUSED_OPERAND"), "Number RET B != 0 code");

            ErabModule numRetBadC = BuildSingleInstructionFuncModule(
                ReturnKind.Number,
                1,
                1,
                new Instruction(Opcode.RET, 1, 0, 0, 1));
            Assert.False(ErabValidator.TryValidate(numRetBadC, out diags), "Number RET C != 0");
            Assert.True(HasDiagnosticCode(diags, "ERAB_NONZERO_UNUSED_OPERAND"), "Number RET C != 0 code");
        }

        [Test]
        public void Validator_LinearDefBeforeUse_And_RegisterBounds()
        {
            List<ValidationDiagnostic> diags;

            // Reading uninitialized r1 across MOVE, ADD, SUB, MUL, DIV, NEG, PRINT, RET, CALL
            Instruction[] uninitUses = new Instruction[]
            {
                new Instruction(Opcode.MOVE, 2, 1),
                new Instruction(Opcode.ADD, 2, 1, 0),
                new Instruction(Opcode.ADD, 2, 0, 1),
                new Instruction(Opcode.SUB, 2, 1, 0),
                new Instruction(Opcode.SUB, 2, 0, 1),
                new Instruction(Opcode.MUL, 2, 1, 0),
                new Instruction(Opcode.MUL, 2, 0, 1),
                new Instruction(Opcode.DIV, 2, 1, 0),
                new Instruction(Opcode.DIV, 2, 0, 1),
                new Instruction(Opcode.NEG, 2, 1),
                new Instruction(Opcode.PRINT, 1),
                new Instruction(Opcode.CALL, 2, 2, 1, 0) // calls fn 1 (arity 2) with args r0 (init), r1 (uninit)
            };

            for (int i = 0; i < uninitUses.Length; i++)
            {
                ErabModule mod = new ErabModule();
                uint mSym = mod.InternSymbol("main");
                uint cSym = mod.InternSymbol("callee");
                ushort k = mod.AddNumberConstant(5.0);
                mod.Functions.Add(new FunctionEntry(mSym, 0, ReturnKind.Void, 3, 0, 3)); // r0 initialized, r1/r2 uninit
                mod.Functions.Add(new FunctionEntry(cSym, 2, ReturnKind.Void, 2, 3, 1));
                mod.Instructions.Add(new Instruction(Opcode.LOADK, 0, k));
                mod.Instructions.Add(uninitUses[i]);
                mod.Instructions.Add(new Instruction(Opcode.RET));
                mod.Instructions.Add(new Instruction(Opcode.RET));
                mod.EntryFuncIndex = 0;

                Assert.False(ErabValidator.TryValidate(mod, out diags), "Uninitialized register case #" + i);
                Assert.True(HasDiagnosticCode(diags, "ERAB_UNINITIALIZED_REG"), "ERAB_UNINITIALIZED_REG case #" + i);
            }

            // RET 1 with uninitialized register
            ErabModule uninitRet = BuildSingleInstructionFuncModule(
                ReturnKind.Number,
                0,
                1,
                new Instruction(Opcode.RET, 1, 0, 0, 0));
            Assert.False(ErabValidator.TryValidate(uninitRet, out diags), "RET with uninitialized register");
            Assert.True(HasDiagnosticCode(diags, "ERAB_UNINITIALIZED_REG"), "RET ERAB_UNINITIALIZED_REG");

            // Calling a Void function does NOT initialize r0
            ErabModule voidCallDoesNotInit = new ErabModule();
            uint vmSym = voidCallDoesNotInit.InternSymbol("main");
            uint vcSym = voidCallDoesNotInit.InternSymbol("v");
            voidCallDoesNotInit.Functions.Add(new FunctionEntry(vmSym, 0, ReturnKind.Void, 1, 0, 3));
            voidCallDoesNotInit.Functions.Add(new FunctionEntry(vcSym, 0, ReturnKind.Void, 0, 3, 1));
            voidCallDoesNotInit.Instructions.Add(new Instruction(Opcode.CALL, 0, 0, 1, 0));
            voidCallDoesNotInit.Instructions.Add(new Instruction(Opcode.PRINT, 0)); // r0 still Void!
            voidCallDoesNotInit.Instructions.Add(new Instruction(Opcode.RET));
            voidCallDoesNotInit.Instructions.Add(new Instruction(Opcode.RET));
            voidCallDoesNotInit.EntryFuncIndex = 0;
            Assert.False(ErabValidator.TryValidate(voidCallDoesNotInit, out diags), "Void CALL does not initialize r0");
            Assert.True(HasDiagnosticCode(diags, "ERAB_UNINITIALIZED_REG"), "Void CALL r0 still Void");

            // Parameter registers 0..Arity-1 start initialized; CALL to Number fn initializes A
            ErabModule validChain = new ErabModule();
            uint pMain = validChain.InternSymbol("main");
            uint pAdd = validChain.InternSymbol("add1");
            ushort k7 = validChain.AddNumberConstant(7.0);
            validChain.Functions.Add(new FunctionEntry(pMain, 0, ReturnKind.Void, 4, 0, 7));
            validChain.Functions.Add(new FunctionEntry(pAdd, 1, ReturnKind.Number, 2, 7, 2));
            validChain.Instructions.Add(new Instruction(Opcode.LOADK, 0, k7));
            validChain.Instructions.Add(new Instruction(Opcode.CALL, 1, 1, 1, 0)); // r1 = add1(r0)
            validChain.Instructions.Add(new Instruction(Opcode.MOVE, 2, 1));
            validChain.Instructions.Add(new Instruction(Opcode.NEG, 3, 2));
            validChain.Instructions.Add(new Instruction(Opcode.ADD, 3, 3, 1));
            validChain.Instructions.Add(new Instruction(Opcode.PRINT, 3));
            validChain.Instructions.Add(new Instruction(Opcode.RET));
            validChain.Instructions.Add(new Instruction(Opcode.ADD, 1, 0, 0)); // param r0 initialized
            validChain.Instructions.Add(new Instruction(Opcode.RET, 1, 1, 0, 0));
            validChain.EntryFuncIndex = 0;
            Assert.True(ErabValidator.TryValidate(validChain, out diags), "Valid def-before-use chain");

            // CALL target OOB and null target, plus arg range OOB and return reg OOB
            ErabModule badCallTarget = BuildSingleInstructionFuncModule(
                ReturnKind.Void,
                0,
                1,
                new Instruction(Opcode.CALL, 0, 0, 99, 0),
                new Instruction(Opcode.RET));
            Assert.False(ErabValidator.TryValidate(badCallTarget, out diags), "CALL target OOB");
            Assert.True(HasDiagnosticCode(diags, "ERAB_CALL_TARGET_OUT_OF_BOUNDS"), "ERAB_CALL_TARGET_OUT_OF_BOUNDS");

            ErabModule badCallNull = BuildSingleInstructionFuncModule(
                ReturnKind.Void,
                0,
                1,
                new Instruction(Opcode.CALL, 0, 0, 1, 0),
                new Instruction(Opcode.RET));
            badCallNull.Functions.Add(null);
            Assert.False(ErabValidator.TryValidate(badCallNull, out diags), "CALL target null");
            Assert.True(HasDiagnosticCode(diags, "ERAB_CALL_TARGET_NULL"), "ERAB_CALL_TARGET_NULL");

            ErabModule badCallArgRange = new ErabModule();
            uint caMain = badCallArgRange.InternSymbol("main");
            uint caCallee = badCallArgRange.InternSymbol("c");
            ushort kc = badCallArgRange.AddNumberConstant(1.0);
            badCallArgRange.Functions.Add(new FunctionEntry(caMain, 0, ReturnKind.Void, 2, 0, 3));
            badCallArgRange.Functions.Add(new FunctionEntry(caCallee, 2, ReturnKind.Void, 2, 3, 1));
            badCallArgRange.Instructions.Add(new Instruction(Opcode.LOADK, 1, kc));
            badCallArgRange.Instructions.Add(new Instruction(Opcode.CALL, 2, 0, 1, 1)); // C=1, Aux=2 -> 3 > 2
            badCallArgRange.Instructions.Add(new Instruction(Opcode.RET));
            badCallArgRange.Instructions.Add(new Instruction(Opcode.RET));
            badCallArgRange.EntryFuncIndex = 0;
            Assert.False(ErabValidator.TryValidate(badCallArgRange, out diags), "CALL arg range OOB");
            Assert.True(HasDiagnosticCode(diags, "ERAB_REG_OUT_OF_BOUNDS"), "CALL arg range ERAB_REG_OUT_OF_BOUNDS");
        }

        [Test]
        public void Validator_TryValidate_StructuredDiagnostics_And_Safety()
        {
            List<ValidationDiagnostic> diags;

            // Null limits throws ArgumentNullException
            Assert.Throws<ArgumentNullException>(
                delegate()
                {
                    List<ValidationDiagnostic> d;
                    ErabValidator.TryValidate(new ErabModule(), null, out d);
                },
                "TryValidate null limits");

            // Null module
            Assert.False(ErabValidator.TryValidate(null, out diags), "TryValidate null module");
            Assert.Equal(1, diags.Count, "Null module 1 diagnostic");
            Assert.Equal("ERAB_NULL_MODULE", diags[0].Code, "ERAB_NULL_MODULE code");
            Assert.Equal(-1, diags[0].FunctionIndex, "Null module func index");
            Assert.Equal(-1, diags[0].InstructionIp, "Null module ip");
            Assert.Contains("ERAB_NULL_MODULE", diags[0].ToString(), "ToString contains code");

            // Multiple errors collected across header, symbols, constants, functions, instructions
            ErabModule multi = new ErabModule();
            multi.MajorVersion = 9; // header error (-1, -1)
            multi.Flags = 2;        // header error (-1, -1)
            multi.Symbols.Add("main");
            multi.Symbols.Add(null); // symbol error (-1, -1)
            multi.Constants.Add(new ConstantEntry((ConstTag)99, 0.0, 0u)); // const error (-1, -1)
            multi.Functions.Add(new FunctionEntry(0u, 0, ReturnKind.Void, 1, 0, 2));
            multi.Functions[0].Reserved = 7; // func error (0, -1)
            multi.Instructions.Add(new Instruction(Opcode.PRINT, 0)); // instr error (0, 0) uninitialized
            multi.Instructions.Add(new Instruction(Opcode.NOP)); // instr error (0, 1) missing terminator
            multi.EntryFuncIndex = 0;

            Assert.False(ErabValidator.TryValidate(multi, out diags), "Multi-error module fails");
            Assert.True(diags.Count >= 6, "Collects multiple diagnostics");
            Assert.True(HasDiagnosticCode(diags, "ERAB_BAD_VERSION"), "Has ERAB_BAD_VERSION");
            Assert.True(HasDiagnosticCode(diags, "ERAB_BAD_FLAGS"), "Has ERAB_BAD_FLAGS");
            Assert.True(HasDiagnosticCode(diags, "ERAB_NULL_SYMBOL"), "Has ERAB_NULL_SYMBOL");
            Assert.True(HasDiagnosticCode(diags, "ERAB_BAD_CONST_TAG"), "Has ERAB_BAD_CONST_TAG");
            Assert.True(HasDiagnosticCode(diags, "ERAB_NONZERO_RESERVED"), "Has ERAB_NONZERO_RESERVED");
            Assert.True(HasDiagnosticCode(diags, "ERAB_UNINITIALIZED_REG"), "Has ERAB_UNINITIALIZED_REG");
            Assert.True(HasDiagnosticCode(diags, "ERAB_MISSING_TERMINATOR"), "Has ERAB_MISSING_TERMINATOR");

            for (int i = 0; i < diags.Count; i++)
            {
                if (diags[i].Code == "ERAB_NONZERO_RESERVED")
                {
                    Assert.Equal(0, diags[i].FunctionIndex, "Reserved diag FunctionIndex");
                    Assert.Equal(-1, diags[i].InstructionIp, "Reserved diag InstructionIp");
                }
                else if (diags[i].Code == "ERAB_UNINITIALIZED_REG")
                {
                    Assert.Equal(0, diags[i].FunctionIndex, "Uninit diag FunctionIndex");
                    Assert.Equal(0, diags[i].InstructionIp, "Uninit diag InstructionIp");
                    Assert.Contains("func 0 ip 0", diags[i].ToString(), "ToString formats func & ip");
                }
                else if (diags[i].Code == "ERAB_MISSING_TERMINATOR")
                {
                    Assert.Equal(0, diags[i].FunctionIndex, "Terminator diag FunctionIndex");
                    Assert.Equal(1, diags[i].InstructionIp, "Terminator diag InstructionIp");
                }
            }

            // Diagnostic cap (<= 256) and zero unhandled CLR exceptions on pathological module
            ErabModule patho = new ErabModule();
            uint pSym = patho.InternSymbol("p");
            patho.Functions.Add(new FunctionEntry(pSym, 0, ReturnKind.Void, 1, 0, 300));
            for (int i = 0; i < 300; i++)
            {
                patho.Instructions.Add(new Instruction((Opcode)0xEE, 1, 2, 3, 4));
            }
            patho.EntryFuncIndex = 0;
            Assert.False(ErabValidator.TryValidate(patho, out diags), "Pathological module fails");
            Assert.True(diags.Count > 0 && diags.Count <= 256, "Diagnostics capped at 256");
        }

        [Test]
        public void VirtualMachine_StepLimit_SpecialNumbers_And_ExecuteUnvalidated()
        {
            Assert.Equal(10000000L, VirtualMachine.DefaultMaxExecutionSteps, "DefaultMaxExecutionSteps == 10000000");

            // Constructor bounds
            ErabModule dummy = BuildValidNumberProgram(1.0, 2.0);
            Assert.Throws<ArgumentNullException>(delegate() { new VirtualMachine(null, new StringWriter(), 10, 10); }, "VM null module");
            Assert.Throws<ArgumentNullException>(delegate() { new VirtualMachine(dummy, null, 10, 10); }, "VM null stdout");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new VirtualMachine(dummy, new StringWriter(), 0, 10); }, "VM maxCallDepth <= 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new VirtualMachine(dummy, new StringWriter(), 10, 0); }, "VM maxExecutionSteps <= 0");
            Assert.Throws<ArgumentOutOfRangeException>(delegate() { new VirtualMachine(dummy, new StringWriter(), 10, -5); }, "VM maxExecutionSteps < 0");

            // Step-limit exact boundary: BuildValidNumberProgram executes exactly 5 instructions
            StringWriter exactOut = new StringWriter();
            new VirtualMachine(dummy, exactOut, VirtualMachine.DefaultMaxCallDepth, 5L).Execute();
            Assert.Equal("3\n", exactOut.ToString().Replace("\r\n", "\n"), "Exact maxExecutionSteps=5 succeeds");

            VmRuntimeException stepEx = Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(dummy, new StringWriter(), VirtualMachine.DefaultMaxCallDepth, 4L).Execute(); },
                "maxExecutionSteps=4 traps");
            Assert.Contains("step limit", stepEx.Message.ToLowerInvariant(), "Step limit message");

            // Infinite recursion hits step limit before call depth when maxExecutionSteps < maxCallDepth
            ErabModule spin = new ErabModule();
            uint spinSym = spin.InternSymbol("spin");
            spin.Functions.Add(new FunctionEntry(spinSym, 0, ReturnKind.Void, 0, 0, 2));
            spin.Instructions.Add(new Instruction(Opcode.CALL, 0, 0, 0, 0));
            spin.Instructions.Add(new Instruction(Opcode.RET));
            spin.EntryFuncIndex = 0;

            VmRuntimeException spinStepEx = Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(spin, new StringWriter(), 100, 10L).Execute(); },
                "Recursion hits step limit at 10 steps");
            Assert.Contains("step limit", spinStepEx.Message.ToLowerInvariant(), "Spin step limit message");

            // Valid ExecuteUnvalidated() + NaN / +Infinity / -Infinity arithmetic & printing
            ErabModule infMod = new ErabModule();
            uint infSym = infMod.InternSymbol("main");
            ushort kPInf = infMod.AddNumberConstant(double.PositiveInfinity);
            ushort kNInf = infMod.AddNumberConstant(double.NegativeInfinity);
            ushort kTwo = infMod.AddNumberConstant(2.0);
            infMod.Functions.Add(new FunctionEntry(infSym, 0, ReturnKind.Void, 5, 0, 10));
            infMod.Instructions.Add(new Instruction(Opcode.LOADK, 0, kPInf));
            infMod.Instructions.Add(new Instruction(Opcode.LOADK, 1, kNInf));
            infMod.Instructions.Add(new Instruction(Opcode.LOADK, 2, kTwo));
            infMod.Instructions.Add(new Instruction(Opcode.ADD, 3, 0, 1)); // +Inf + -Inf = NaN
            infMod.Instructions.Add(new Instruction(Opcode.NEG, 4, 0));    // -(+Inf) = -Inf
            infMod.Instructions.Add(new Instruction(Opcode.MUL, 2, 0, 2)); // +Inf * 2 = +Inf
            infMod.Instructions.Add(new Instruction(Opcode.PRINT, 3));     // NaN
            infMod.Instructions.Add(new Instruction(Opcode.PRINT, 2));     // Infinity
            infMod.Instructions.Add(new Instruction(Opcode.PRINT, 4));     // -Infinity
            infMod.Instructions.Add(new Instruction(Opcode.RET));
            infMod.EntryFuncIndex = 0;

            StringWriter swVal = new StringWriter();
            new VirtualMachine(infMod, swVal).Execute();
            Assert.Equal("NaN\nInfinity\n-Infinity\n", swVal.ToString().Replace("\r\n", "\n"), "Validated NaN/Inf output");

            StringWriter swUnval = new StringWriter();
            new VirtualMachine(infMod, swUnval).ExecuteUnvalidated();
            Assert.Equal("NaN\nInfinity\n-Infinity\n", swUnval.ToString().Replace("\r\n", "\n"), "Unvalidated NaN/Inf output");

            // EntryFuncIndex == -1 via ExecuteUnvalidated()
            ErabModule libMod = new ErabModule();
            libMod.EntryFuncIndex = -1;
            StringWriter swLib = new StringWriter();
            new VirtualMachine(libMod, swLib).ExecuteUnvalidated();
            Assert.Equal(string.Empty, swLib.ToString(), "ExecuteUnvalidated EntryFuncIndex == -1");
        }

        [Test]
        public void VirtualMachine_ExecuteUnvalidated_DefenseInDepthTraps()
        {
            // Bad EntryFuncIndex & bad entry slice
            ErabModule badEntryIdx = new ErabModule();
            badEntryIdx.EntryFuncIndex = -2;
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(badEntryIdx, new StringWriter()).ExecuteUnvalidated(); },
                "Unvalidated EntryFuncIndex -2");

            ErabModule badEntryOob = new ErabModule();
            badEntryOob.EntryFuncIndex = 0;
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(badEntryOob, new StringWriter()).ExecuteUnvalidated(); },
                "Unvalidated EntryFuncIndex >= Functions.Count");

            ErabModule nullEntryFn = new ErabModule();
            nullEntryFn.Functions.Add(null);
            nullEntryFn.EntryFuncIndex = 0;
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(nullEntryFn, new StringWriter()).ExecuteUnvalidated(); },
                "Unvalidated null entry function");

            ErabModule entrySliceOverflow = new ErabModule();
            uint ovSym = entrySliceOverflow.InternSymbol("main");
            entrySliceOverflow.Functions.Add(new FunctionEntry(ovSym, 0, ReturnKind.Void, 0, uint.MaxValue, 2));
            entrySliceOverflow.Instructions.Add(new Instruction(Opcode.RET));
            entrySliceOverflow.EntryFuncIndex = 0;
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(entrySliceOverflow, new StringWriter()).ExecuteUnvalidated(); },
                "Unvalidated entry slice uint overflow");

            // ValueKind.Number / OOB traps on single-function instructions
            Instruction[] singleFnTraps = new Instruction[]
            {
                new Instruction(Opcode.LOADK, 0, 99),          // const OOB
                new Instruction(Opcode.LOADK, 0, 1),           // const tag Utf8String
                new Instruction(Opcode.LOADK, 2, 0),           // dest reg OOB (RegCount == 2)
                new Instruction(Opcode.MOVE, 0, 1),            // src r1 Void
                new Instruction(Opcode.MOVE, 2, 0),            // dest r2 OOB
                new Instruction(Opcode.MOVE, 0, 2),            // src r2 OOB
                new Instruction(Opcode.ADD, 0, 1, 0),          // B r1 Void
                new Instruction(Opcode.ADD, 0, 0, 1),          // C r1 Void
                new Instruction(Opcode.ADD, 2, 0, 0),          // A r2 OOB
                new Instruction(Opcode.SUB, 0, 1, 0),          // B r1 Void
                new Instruction(Opcode.SUB, 0, 0, 1),          // C r1 Void
                new Instruction(Opcode.MUL, 0, 1, 0),          // B r1 Void
                new Instruction(Opcode.MUL, 0, 0, 1),          // C r1 Void
                new Instruction(Opcode.DIV, 0, 1, 0),          // B r1 Void
                new Instruction(Opcode.DIV, 0, 0, 1),          // C r1 Void
                new Instruction(Opcode.NEG, 0, 1),             // B r1 Void
                new Instruction(Opcode.NEG, 2, 0),             // A r2 OOB
                new Instruction(Opcode.PRINT, 1),              // A r1 Void
                new Instruction(Opcode.PRINT, 2),              // A r2 OOB
                new Instruction(Opcode.RET, 2, 0, 0, 0),       // Aux > 1
                new Instruction(Opcode.RET, 1, 1, 0, 0),       // Top-level RET 1 with Void r1 (must trap, not return!)
                new Instruction(Opcode.RET, 1, 5, 0, 0),       // Top-level RET 1 with OOB r5 (must trap, not return!)
                new Instruction((Opcode)0xFE)                  // Unknown opcode
            };

            for (int i = 0; i < singleFnTraps.Length; i++)
            {
                ErabModule m = new ErabModule();
                uint s = m.InternSymbol("main");
                m.AddNumberConstant(10.0); // const 0
                m.Constants.Add(ConstantEntry.FromStringSym(s)); // const 1 = Utf8String
                m.Functions.Add(new FunctionEntry(s, 0, ReturnKind.Void, 2, 0, 3));
                m.Instructions.Add(new Instruction(Opcode.LOADK, 0, 0)); // r0 = Number, r1 = Void
                m.Instructions.Add(singleFnTraps[i]);
                m.Instructions.Add(new Instruction(Opcode.RET));
                m.EntryFuncIndex = 0;

                Assert.Throws<VmRuntimeException>(
                    delegate() { new VirtualMachine(m, new StringWriter()).ExecuteUnvalidated(); },
                    "ExecuteUnvalidated single-fn trap #" + i);
            }

            // CALL defense-in-depth traps
            // 1. Target B OOB
            ErabModule callB = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 1, new Instruction(Opcode.CALL, 0, 0, 5, 0), new Instruction(Opcode.RET));
            Assert.Throws<VmRuntimeException>(delegate() { new VirtualMachine(callB, new StringWriter()).ExecuteUnvalidated(); }, "CALL target B OOB");

            // 2. Target callee == null
            ErabModule callNull = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 1, new Instruction(Opcode.CALL, 0, 0, 1, 0), new Instruction(Opcode.RET));
            callNull.Functions.Add(null);
            Assert.Throws<VmRuntimeException>(delegate() { new VirtualMachine(callNull, new StringWriter()).ExecuteUnvalidated(); }, "CALL target null");

            // 3. Callee slice OOB / overflow
            ErabModule callOobSlice = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 1, new Instruction(Opcode.CALL, 0, 0, 1, 0), new Instruction(Opcode.RET));
            callOobSlice.Functions.Add(new FunctionEntry(0u, 0, ReturnKind.Void, 0, uint.MaxValue, 2));
            Assert.Throws<VmRuntimeException>(delegate() { new VirtualMachine(callOobSlice, new StringWriter()).ExecuteUnvalidated(); }, "CALL callee slice overflow");

            // 4. Aux > callee.RegisterCount
            ErabModule callAuxGtReg = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 2,
                new Instruction(Opcode.LOADK, 0, 0),
                new Instruction(Opcode.CALL, 1, 0, 1, 0),
                new Instruction(Opcode.RET));
            callAuxGtReg.AddNumberConstant(1.0);
            callAuxGtReg.Functions.Add(new FunctionEntry(0u, 1, ReturnKind.Void, 0, 3, 1));
            callAuxGtReg.Instructions.Add(new Instruction(Opcode.RET));
            Assert.Throws<VmRuntimeException>(delegate() { new VirtualMachine(callAuxGtReg, new StringWriter()).ExecuteUnvalidated(); }, "CALL Aux > callee.RegisterCount");

            // 5. C + Aux > caller regs.Length
            ErabModule callArgOob = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 1,
                new Instruction(Opcode.LOADK, 0, 0),
                new Instruction(Opcode.CALL, 2, 0, 1, 0),
                new Instruction(Opcode.RET));
            callArgOob.AddNumberConstant(1.0);
            callArgOob.Functions.Add(new FunctionEntry(0u, 2, ReturnKind.Void, 2, 3, 1));
            callArgOob.Instructions.Add(new Instruction(Opcode.RET));
            Assert.Throws<VmRuntimeException>(delegate() { new VirtualMachine(callArgOob, new StringWriter()).ExecuteUnvalidated(); }, "CALL C + Aux > caller regs");

            // 6. Argument register holds Void
            ErabModule callArgVoid = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 2,
                new Instruction(Opcode.LOADK, 0, 0),
                new Instruction(Opcode.CALL, 2, 0, 1, 0), // r1 is Void
                new Instruction(Opcode.RET));
            callArgVoid.AddNumberConstant(1.0);
            callArgVoid.Functions.Add(new FunctionEntry(0u, 2, ReturnKind.Void, 2, 3, 1));
            callArgVoid.Instructions.Add(new Instruction(Opcode.RET));
            Assert.Throws<VmRuntimeException>(delegate() { new VirtualMachine(callArgVoid, new StringWriter()).ExecuteUnvalidated(); }, "CALL arg Void");

            // 7. Callee RET 1 with Void reg & caller return reg OOB
            ErabModule calleeRetVoid = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 1,
                new Instruction(Opcode.CALL, 0, 0, 1, 0),
                new Instruction(Opcode.RET));
            calleeRetVoid.Functions.Add(new FunctionEntry(0u, 0, ReturnKind.Number, 1, 2, 1));
            calleeRetVoid.Instructions.Add(new Instruction(Opcode.RET, 1, 0, 0, 0)); // callee r0 is Void
            Assert.Throws<VmRuntimeException>(delegate() { new VirtualMachine(calleeRetVoid, new StringWriter()).ExecuteUnvalidated(); }, "Callee RET 1 Void reg");

            ErabModule callerRetOob = BuildSingleInstructionFuncModule(ReturnKind.Void, 0, 1,
                new Instruction(Opcode.CALL, 0, 5, 1, 0), // caller has 1 reg, return reg A=5 OOB
                new Instruction(Opcode.RET));
            callerRetOob.AddNumberConstant(9.0);
            callerRetOob.Functions.Add(new FunctionEntry(0u, 0, ReturnKind.Number, 1, 2, 2));
            callerRetOob.Instructions.Add(new Instruction(Opcode.LOADK, 0, 0));
            callerRetOob.Instructions.Add(new Instruction(Opcode.RET, 1, 0, 0, 0));
            Assert.Throws<VmRuntimeException>(delegate() { new VirtualMachine(callerRetOob, new StringWriter()).ExecuteUnvalidated(); }, "Caller return reg OOB");
        }

        [Test]
        public void Validator_TryValidate_Limits_And_OversizedModuleSafety()
        {
            List<ValidationDiagnostic> diags;

            // Baseline module: 2 symbols, 2 constants, 2 functions (max regCount=3), 6 instructions
            ErabModule baseline = BuildValidNumberProgram(1.0, 2.0);
            uint helperSym = baseline.InternSymbol("helper");
            baseline.Functions.Add(new FunctionEntry(helperSym, 0, ReturnKind.Void, 0, 5, 1));
            baseline.Instructions.Add(new Instruction(Opcode.RET));

            LoaderLimits exactLimits = new LoaderLimits(4096, 2, 32, 2, 2, 6, 3);
            Assert.True(ErabValidator.TryValidate(baseline, exactLimits, out diags), "Exact custom limits pass TryValidate");
            Assert.Equal(0, diags.Count, "Exact custom limits 0 diagnostics");

            // Custom tighter limits for MaxSymbols, MaxConstants, MaxFunctions, MaxInstructions
            LoaderLimits[] overCountLimits = new LoaderLimits[]
            {
                new LoaderLimits(4096, 1, 32, 2, 2, 6, 3), // MaxSymbols
                new LoaderLimits(4096, 2, 32, 1, 2, 6, 3), // MaxConstants
                new LoaderLimits(4096, 2, 32, 2, 1, 6, 3), // MaxFunctions
                new LoaderLimits(4096, 2, 32, 2, 2, 5, 3)  // MaxInstructions
            };
            string[] limitLabels = new string[]
            {
                "MaxSymbols",
                "MaxConstants",
                "MaxFunctions",
                "MaxInstructions"
            };

            for (int i = 0; i < overCountLimits.Length; i++)
            {
                Assert.False(ErabValidator.TryValidate(baseline, overCountLimits[i], out diags), "TryValidate rejects exceeded " + limitLabels[i]);
                Assert.True(HasDiagnosticCode(diags, "ERAB_LIMIT_EXCEEDED"), "ERAB_LIMIT_EXCEEDED for " + limitLabels[i]);
            }

            // Custom tighter MaxRegistersPerFunction
            LoaderLimits tightRegs = new LoaderLimits(4096, 2, 32, 2, 2, 6, 2);
            Assert.False(ErabValidator.TryValidate(baseline, tightRegs, out diags), "TryValidate rejects exceeded custom MaxRegistersPerFunction");
            Assert.True(HasDiagnosticCode(diags, "ERAB_REG_LIMIT_EXCEEDED"), "ERAB_REG_LIMIT_EXCEEDED for custom MaxRegistersPerFunction");

            // Oversized in-memory module: funcCount > DefaultMaxFunctions (no OOM / slow slice loop)
            ErabModule overFuncsDefault = new ErabModule();
            uint overFnSym = overFuncsDefault.InternSymbol("f");
            FunctionEntry sharedFn = new FunctionEntry(overFnSym, 0, ReturnKind.Void, 0, 0, 1);
            int overFuncCount = LoaderLimits.DefaultMaxFunctions + 1;
            overFuncsDefault.Functions.Capacity = overFuncCount;
            for (int i = 0; i < overFuncCount; i++)
            {
                overFuncsDefault.Functions.Add(sharedFn);
            }
            overFuncsDefault.Instructions.Add(new Instruction(Opcode.RET));
            overFuncsDefault.EntryFuncIndex = 0;

            Assert.False(ErabValidator.TryValidate(overFuncsDefault, out diags), "Oversized funcCount fails TryValidate");
            Assert.True(HasDiagnosticCode(diags, "ERAB_LIMIT_EXCEEDED"), "Oversized funcCount emits ERAB_LIMIT_EXCEEDED");
            Assert.False(HasDiagnosticCode(diags, "ERAB_SLICE_OVERLAP"), "Oversized funcCount skips slice loop");

            // Oversized in-memory module: instrCount > DefaultMaxInstructions
            ErabModule overInstrDefault = new ErabModule();
            uint overInstrSym = overInstrDefault.InternSymbol("main");
            int overInstrCount = LoaderLimits.DefaultMaxInstructions + 1;
            overInstrDefault.Functions.Add(new FunctionEntry(overInstrSym, 0, ReturnKind.Void, 0, 0, 1));
            overInstrDefault.Instructions.Capacity = overInstrCount;
            overInstrDefault.Instructions.Add(new Instruction(Opcode.RET));
            Instruction nop = new Instruction(Opcode.NOP);
            for (int i = 1; i < overInstrCount; i++)
            {
                overInstrDefault.Instructions.Add(nop);
            }
            overInstrDefault.EntryFuncIndex = 0;

            Assert.False(ErabValidator.TryValidate(overInstrDefault, out diags), "Oversized instrCount fails TryValidate");
            Assert.True(HasDiagnosticCode(diags, "ERAB_LIMIT_EXCEEDED"), "Oversized instrCount emits ERAB_LIMIT_EXCEEDED");

            // Oversized section body loops skipped cleanly under tight custom limits
            ErabModule badSymsOverLimit = new ErabModule();
            badSymsOverLimit.Symbols.Add("main");
            badSymsOverLimit.Symbols.Add(null);
            badSymsOverLimit.Symbols.Add(null);
            badSymsOverLimit.EntryFuncIndex = -1;
            LoaderLimits tightSymLimit = new LoaderLimits(4096, 1, 32, 16, 16, 64, 16);
            Assert.False(ErabValidator.TryValidate(badSymsOverLimit, tightSymLimit, out diags), "Oversized Symbols fails");
            Assert.True(HasDiagnosticCode(diags, "ERAB_LIMIT_EXCEEDED"), "Oversized Symbols ERAB_LIMIT_EXCEEDED");
            Assert.False(HasDiagnosticCode(diags, "ERAB_NULL_SYMBOL"), "Oversized Symbols skips body loop");

            ErabModule badConstsOverLimit = new ErabModule();
            badConstsOverLimit.Constants.Add(new ConstantEntry((ConstTag)99, 0.0, 0u));
            badConstsOverLimit.Constants.Add(new ConstantEntry((ConstTag)99, 0.0, 0u));
            badConstsOverLimit.EntryFuncIndex = -1;
            LoaderLimits tightConstLimit = new LoaderLimits(4096, 16, 32, 1, 16, 64, 16);
            Assert.False(ErabValidator.TryValidate(badConstsOverLimit, tightConstLimit, out diags), "Oversized Constants fails");
            Assert.True(HasDiagnosticCode(diags, "ERAB_LIMIT_EXCEEDED"), "Oversized Constants ERAB_LIMIT_EXCEEDED");
            Assert.False(HasDiagnosticCode(diags, "ERAB_BAD_CONST_TAG"), "Oversized Constants skips body loop");

            ErabModule badInstrsOverLimit = new ErabModule();
            uint biSym = badInstrsOverLimit.InternSymbol("main");
            badInstrsOverLimit.Functions.Add(new FunctionEntry(biSym, 0, ReturnKind.Void, 0, 0, 500));
            for (int i = 0; i < 500; i++)
            {
                badInstrsOverLimit.Instructions.Add(new Instruction((Opcode)0xEE, 1, 2, 3, 4));
            }
            badInstrsOverLimit.EntryFuncIndex = 0;
            LoaderLimits tightInstrLimit = new LoaderLimits(4096, 16, 32, 16, 16, 10, 16);
            Assert.False(ErabValidator.TryValidate(badInstrsOverLimit, tightInstrLimit, out diags), "Oversized Instructions fails");
            Assert.True(HasDiagnosticCode(diags, "ERAB_LIMIT_EXCEEDED"), "Oversized Instructions ERAB_LIMIT_EXCEEDED");
            Assert.False(HasDiagnosticCode(diags, "ERAB_UNKNOWN_OPCODE"), "Oversized Instructions skips instruction loop");
        }

        [Test]
        public void Validator_LargestFunction_StillChecksRegisters()
        {
            // At the instruction and register limits, the control-flow step guard does not fit in 32 bits.
            // The rest of the function is unreachable, so only two instructions need register state.
            ErabModule mod = new ErabModule();
            uint mainSym = mod.InternSymbol("main");
            ushort k = mod.AddNumberConstant(1.0);
            int len = LoaderLimits.DefaultMaxInstructions;
            mod.Functions.Add(new FunctionEntry(mainSym, 0, ReturnKind.Void, (ushort)LoaderLimits.DefaultMaxRegistersPerFunction, 0, (uint)len));
            mod.Instructions.Capacity = len;
            mod.Instructions.Add(new Instruction(Opcode.ADD, 0, 1, 2));
            mod.Instructions.Add(new Instruction(Opcode.HALT));
            Instruction nop = new Instruction(Opcode.NOP);
            for (int i = 2; i < len; i++)
            {
                mod.Instructions.Add(nop);
            }
            mod.EntryFuncIndex = 0;

            List<ValidationDiagnostic> diags;
            Assert.False(ErabValidator.TryValidate(mod, out diags), "Uninitialized ADD in the largest function is rejected");
            Assert.Equal(1, diags.Count, "Largest function 1 diagnostic");
            Assert.Equal(0, diags[0].InstructionIp, "Largest function diagnostic ip");

            // The same function with a valid first instruction is accepted.
            mod.Instructions[0] = new Instruction(Opcode.LOADK, 0, k);
            Assert.True(ErabValidator.TryValidate(mod, out diags), "Valid largest function is accepted");
        }

        [Test]
        public void Validator_SyscallWithTooFewArguments_AtLastRegister()
        {
            // The syscall needs two or more arguments, but the call passes one, in the function's last register.
            int checkedCount = 0;
            for (int id = 0; id < 65536; id++)
            {
                NativeSyscallDesc desc;
                if (!NativeSyscalls.TryGet((ushort)id, out desc) || desc.ParamKinds.Length < 2)
                {
                    continue;
                }

                ErabModule mod = new ErabModule();
                uint mainSym = mod.InternSymbol("main");
                mod.MinorVersion = ErabModule.V15MinorVersion;
                mod.Functions.Add(new FunctionEntry(mainSym, 0, ReturnKind.Void, 1, 0, 3));
                switch (desc.ParamKinds[0])
                {
                    case ErabValueKind.ObjectRef:
                        mod.Instructions.Add(new Instruction(Opcode.LOADNULL, 0));
                        break;
                    case ErabValueKind.Int64:
                        mod.Constants.Add(ConstantEntry.FromInt64(1));
                        mod.Instructions.Add(new Instruction(Opcode.LOADI64, 0, 0));
                        break;
                    default:
                        mod.Instructions.Add(new Instruction(Opcode.LOADK, 0, mod.AddNumberConstant(1.0)));
                        break;
                }
                mod.Instructions.Add(new Instruction(Opcode.SYSCALL, 1, 0, (ushort)id, 0));
                mod.Instructions.Add(new Instruction(Opcode.HALT));
                mod.EntryFuncIndex = 0;

                string label = "SYSCALL " + id + " with one argument";
                List<ValidationDiagnostic> diags;
                Assert.False(ErabValidator.TryValidate(mod, out diags), label + " is rejected");
                Assert.True(HasDiagnosticCode(diags, "ERAB_CALL_ARITY_MISMATCH"), label + " reports the argument count");
                Assert.True(HasDiagnosticCode(diags, "ERAB_REG_OUT_OF_BOUNDS"), label + " reports the register range");
                Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(mod); }, label + " is a load error");
                checkedCount++;
            }
            Assert.True(checkedCount > 10, "Syscalls with two or more parameters were checked");
        }

        [Test]
        public void VirtualMachine_ExecuteUnvalidated_ReturnKindAndCallTraps()
        {
            // 1. Top-level ReturnKind.Number RET 1: valid Number succeeds; Void or OOB register traps
            ErabModule topNumValid = BuildSingleInstructionFuncModule(
                ReturnKind.Number,
                0,
                1,
                new Instruction(Opcode.LOADK, 0, 0),
                new Instruction(Opcode.RET, 1, 0, 0, 0));
            topNumValid.AddNumberConstant(7.0);
            new VirtualMachine(topNumValid, new StringWriter()).ExecuteUnvalidated();

            ErabModule topNumVoidReg = BuildSingleInstructionFuncModule(
                ReturnKind.Number,
                0,
                1,
                new Instruction(Opcode.RET, 1, 0, 0, 0));
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(topNumVoidReg, new StringWriter()).ExecuteUnvalidated(); },
                "Top-level ReturnKind.Number RET 1 with Void register traps");

            ErabModule topNumOobReg = BuildSingleInstructionFuncModule(
                ReturnKind.Number,
                0,
                1,
                new Instruction(Opcode.RET, 1, 5, 0, 0));
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(topNumOobReg, new StringWriter()).ExecuteUnvalidated(); },
                "Top-level ReturnKind.Number RET 1 with OOB register traps");

            // 2. ReturnKind.Number callee executing RET 0 must trap (not leave caller register stale)
            ErabModule numCalleeRet0 = new ErabModule();
            uint nMain = numCalleeRet0.InternSymbol("main");
            uint nCallee = numCalleeRet0.InternSymbol("num_fn");
            numCalleeRet0.AddNumberConstant(42.0);
            numCalleeRet0.Functions.Add(new FunctionEntry(nMain, 0, ReturnKind.Void, 1, 0, 4));
            numCalleeRet0.Functions.Add(new FunctionEntry(nCallee, 0, ReturnKind.Number, 0, 4, 1));
            numCalleeRet0.Instructions.Add(new Instruction(Opcode.LOADK, 0, 0));       // caller r0 = 42
            numCalleeRet0.Instructions.Add(new Instruction(Opcode.CALL, 0, 0, 1, 0)); // expects Number into r0
            numCalleeRet0.Instructions.Add(new Instruction(Opcode.PRINT, 0));
            numCalleeRet0.Instructions.Add(new Instruction(Opcode.RET));
            numCalleeRet0.Instructions.Add(new Instruction(Opcode.RET));              // callee RET 0 mismatch!
            numCalleeRet0.EntryFuncIndex = 0;

            StringWriter staleOut = new StringWriter();
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(numCalleeRet0, staleOut).ExecuteUnvalidated(); },
                "ReturnKind.Number callee executing RET 0 traps");
            Assert.Equal(string.Empty, staleOut.ToString(), "No output emitted after RET 0 trap");

            // 3. ReturnKind.Void function executing RET 1 with initialized Number register must trap
            ErabModule voidTopRet1 = BuildSingleInstructionFuncModule(
                ReturnKind.Void,
                0,
                1,
                new Instruction(Opcode.LOADK, 0, 0),
                new Instruction(Opcode.RET, 1, 0, 0, 0));
            voidTopRet1.AddNumberConstant(1.0);
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(voidTopRet1, new StringWriter()).ExecuteUnvalidated(); },
                "Top-level ReturnKind.Void RET 1 with initialized Number register traps");

            ErabModule voidCalleeRet1 = new ErabModule();
            uint vMain = voidCalleeRet1.InternSymbol("main");
            uint vCallee = voidCalleeRet1.InternSymbol("void_fn");
            voidCalleeRet1.AddNumberConstant(1.0);
            voidCalleeRet1.Functions.Add(new FunctionEntry(vMain, 0, ReturnKind.Void, 1, 0, 2));
            voidCalleeRet1.Functions.Add(new FunctionEntry(vCallee, 0, ReturnKind.Void, 1, 2, 2));
            voidCalleeRet1.Instructions.Add(new Instruction(Opcode.CALL, 0, 0, 1, 0));
            voidCalleeRet1.Instructions.Add(new Instruction(Opcode.RET));
            voidCalleeRet1.Instructions.Add(new Instruction(Opcode.LOADK, 0, 0));
            voidCalleeRet1.Instructions.Add(new Instruction(Opcode.RET, 1, 0, 0, 0));
            voidCalleeRet1.EntryFuncIndex = 0;
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(voidCalleeRet1, new StringWriter()).ExecuteUnvalidated(); },
                "Callee ReturnKind.Void RET 1 with initialized Number register traps");

            // 4. CALL traps: Aux != callee.Arity (too few and too many)
            ErabModule callTooFewArgs = new ErabModule();
            uint tfMain = callTooFewArgs.InternSymbol("main");
            uint tfCallee = callTooFewArgs.InternSymbol("f");
            callTooFewArgs.Functions.Add(new FunctionEntry(tfMain, 0, ReturnKind.Void, 1, 0, 2));
            callTooFewArgs.Functions.Add(new FunctionEntry(tfCallee, 1, ReturnKind.Void, 1, 2, 1));
            callTooFewArgs.Instructions.Add(new Instruction(Opcode.CALL, 0, 0, 1, 0)); // Aux=0 != Arity=1
            callTooFewArgs.Instructions.Add(new Instruction(Opcode.RET));
            callTooFewArgs.Instructions.Add(new Instruction(Opcode.RET));
            callTooFewArgs.EntryFuncIndex = 0;
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(callTooFewArgs, new StringWriter()).ExecuteUnvalidated(); },
                "CALL Aux < callee.Arity traps");

            ErabModule callTooManyArgs = new ErabModule();
            uint tmMain = callTooManyArgs.InternSymbol("main");
            uint tmCallee = callTooManyArgs.InternSymbol("f");
            callTooManyArgs.AddNumberConstant(5.0);
            callTooManyArgs.Functions.Add(new FunctionEntry(tmMain, 0, ReturnKind.Void, 1, 0, 3));
            callTooManyArgs.Functions.Add(new FunctionEntry(tmCallee, 0, ReturnKind.Void, 1, 3, 1));
            callTooManyArgs.Instructions.Add(new Instruction(Opcode.LOADK, 0, 0));
            callTooManyArgs.Instructions.Add(new Instruction(Opcode.CALL, 1, 0, 1, 0)); // Aux=1 != Arity=0 (even though Aux <= RegisterCount)
            callTooManyArgs.Instructions.Add(new Instruction(Opcode.RET));
            callTooManyArgs.Instructions.Add(new Instruction(Opcode.RET));
            callTooManyArgs.EntryFuncIndex = 0;
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(callTooManyArgs, new StringWriter()).ExecuteUnvalidated(); },
                "CALL Aux > callee.Arity traps");

            // 5. CALL trap: invalid ReturnKind (ReturnKind)2 on callee
            ErabModule callBadRetKind = new ErabModule();
            uint brMain = callBadRetKind.InternSymbol("main");
            uint brCallee = callBadRetKind.InternSymbol("bad");
            callBadRetKind.Functions.Add(new FunctionEntry(brMain, 0, ReturnKind.Void, 1, 0, 2));
            callBadRetKind.Functions.Add(new FunctionEntry(brCallee, 0, (ReturnKind)2, 0, 2, 1));
            callBadRetKind.Instructions.Add(new Instruction(Opcode.CALL, 0, 0, 1, 0));
            callBadRetKind.Instructions.Add(new Instruction(Opcode.RET));
            callBadRetKind.Instructions.Add(new Instruction(Opcode.RET));
            callBadRetKind.EntryFuncIndex = 0;
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(callBadRetKind, new StringWriter()).ExecuteUnvalidated(); },
                "CALL invalid (ReturnKind)2 traps");

            // 6. CALL trap: ReturnKind.Number call with ins.A >= regs.Length where callee executes HALT
            ErabModule callOobRetHalt = new ErabModule();
            uint ohMain = callOobRetHalt.InternSymbol("main");
            uint ohCallee = callOobRetHalt.InternSymbol("halt_num");
            callOobRetHalt.Functions.Add(new FunctionEntry(ohMain, 0, ReturnKind.Void, 1, 0, 2));
            callOobRetHalt.Functions.Add(new FunctionEntry(ohCallee, 0, ReturnKind.Number, 0, 2, 1));
            callOobRetHalt.Instructions.Add(new Instruction(Opcode.CALL, 0, 5, 1, 0)); // A=5 >= caller regs.Length(1)
            callOobRetHalt.Instructions.Add(new Instruction(Opcode.RET));
            callOobRetHalt.Instructions.Add(new Instruction(Opcode.HALT));
            callOobRetHalt.EntryFuncIndex = 0;
            Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(callOobRetHalt, new StringWriter()).ExecuteUnvalidated(); },
                "CALL ReturnKind.Number with OOB A and callee HALT traps eagerly at CALL");
        }
    }
}
