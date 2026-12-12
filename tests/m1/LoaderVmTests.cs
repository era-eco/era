using System;
using System.IO;
using Era.M1.Bytecode;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class LoaderVmTests
    {
        private static ErabModule BuildMinimalValidModule()
        {
            ErabModule mod = new ErabModule();
            uint mainName = mod.InternSymbol("main");
            ushort k40 = mod.AddNumberConstant(40.0);
            ushort k2 = mod.AddNumberConstant(2.0);

            mod.Functions.Add(new FunctionEntry(mainName, 0, ReturnKind.Void, 3, 0, 5));
            mod.Instructions.Add(new Instruction(Opcode.LOADK, 0, k40));
            mod.Instructions.Add(new Instruction(Opcode.LOADK, 1, k2));
            mod.Instructions.Add(new Instruction(Opcode.ADD, 2, 0, 1));
            mod.Instructions.Add(new Instruction(Opcode.PRINT, 2));
            mod.Instructions.Add(new Instruction(Opcode.RET));
            mod.EntryFuncIndex = 0;
            return mod;
        }

        [Test]
        public void ErabWriterAndReader_RoundTrip_PreservesAllSections()
        {
            ErabModule mod = BuildMinimalValidModule();
            uint strSym = mod.InternSymbol("hello_utf8_\u03B1");
            mod.Constants.Add(ConstantEntry.FromStringSym(strSym));
            uint emptySym = mod.InternSymbol(string.Empty);
            Assert.True(emptySym < (uint)mod.Symbols.Count, "Empty symbol interned");

            byte[] bytes = ErabWriter.Serialize(mod);
            ErabModule back = ErabReader.Deserialize(bytes);
            ErabValidator.Validate(back);

            Assert.Equal(mod.EntryFuncIndex, back.EntryFuncIndex, "EntryFuncIndex");
            Assert.Equal(mod.Symbols.Count, back.Symbols.Count, "Symbols count");
            Assert.Equal("hello_utf8_\u03B1", back.Symbols[(int)strSym], "UTF-8 symbol");
            Assert.Equal(string.Empty, back.Symbols[(int)emptySym], "Empty symbol");
            Assert.Equal(mod.Constants.Count, back.Constants.Count, "Constants count");
            Assert.Near(40.0, back.Constants[0].NumberValue, 1e-12, "Const 0");
            Assert.Equal(ConstTag.Utf8String, back.Constants[2].Tag, "String const tag");
            Assert.Equal(strSym, back.Constants[2].StringSymIdx, "String const symIdx");
            Assert.Equal(mod.Functions.Count, back.Functions.Count, "Functions count");
            Assert.Equal(mod.Instructions.Count, back.Instructions.Count, "Instructions count");

            string tempPath = Path.Combine(Path.GetTempPath(), "era_m1_rt_" + Guid.NewGuid().ToString("N") + ".erab");
            try
            {
                ErabWriter.Write(tempPath, mod);
                ErabModule fromDisk = ErabReader.Read(tempPath);
                ErabValidator.Validate(fromDisk);
                Assert.Equal(mod.Instructions.Count, fromDisk.Instructions.Count, "Disk round-trip instr count");
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        [Test]
        public void ErabValidator_AllowsZeroRegisterVoidFunction_And_ZeroArgVoidCall()
        {
            ErabModule mod = new ErabModule();
            uint noopName = mod.InternSymbol("noop");
            uint mainName = mod.InternSymbol("main");

            // Function 0: 0 registers, 0 args, void -> RET
            mod.Functions.Add(new FunctionEntry(noopName, 0, ReturnKind.Void, 0, 0, 1));
            mod.Instructions.Add(new Instruction(Opcode.RET));

            // Function 1: 0 registers, calls noop (A=0 ignored for Void, Aux=0), then RET
            mod.Functions.Add(new FunctionEntry(mainName, 0, ReturnKind.Void, 0, 1, 2));
            mod.Instructions.Add(new Instruction(Opcode.CALL, 0, 0, 0, 0));
            mod.Instructions.Add(new Instruction(Opcode.RET));

            mod.EntryFuncIndex = 1;
            ErabValidator.Validate(mod);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(mod, sw);
            vm.Execute();
            Assert.Equal(string.Empty, sw.ToString(), "Zero-register void call output");
        }

        [Test]
        public void ErabValidator_RejectsCorruptModules_And_InvalidOpcodes()
        {
            // Bad magic
            ErabModule badMagic = BuildMinimalValidModule();
            badMagic.Magic = new byte[] { 0x00, 0x01, 0x02, 0x03 };
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badMagic); }, "Bad magic");

            // Bad version
            ErabModule badVer = BuildMinimalValidModule();
            badVer.MajorVersion = 2;
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badVer); }, "Bad version");

            // Non-zero flags
            ErabModule badFlags = BuildMinimalValidModule();
            badFlags.Flags = 1;
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badFlags); }, "Non-zero flags");

            // EntryFuncIndex out of range
            ErabModule badEntry = BuildMinimalValidModule();
            badEntry.EntryFuncIndex = 5;
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badEntry); }, "Entry out of range");

            // Entry function arity != 0
            ErabModule badEntryArity = BuildMinimalValidModule();
            badEntryArity.Functions[0].Arity = 1;
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badEntryArity); }, "Entry arity != 0");

            // RegisterCount < Arity
            ErabModule badRegs = BuildMinimalValidModule();
            badRegs.Functions[0].Arity = 2;
            badRegs.Functions[0].RegisterCount = 1;
            badRegs.EntryFuncIndex = -1;
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badRegs); }, "RegisterCount < Arity");

            // LOADK constant out of bounds
            ErabModule badLoadkConst = BuildMinimalValidModule();
            badLoadkConst.Instructions[0] = new Instruction(Opcode.LOADK, 0, 99);
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badLoadkConst); }, "LOADK const OOB");

            // LOADK referencing Utf8String constant
            ErabModule badLoadkTag = BuildMinimalValidModule();
            badLoadkTag.Constants.Add(ConstantEntry.FromStringSym(0));
            badLoadkTag.Instructions[0] = new Instruction(Opcode.LOADK, 0, 2);
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badLoadkTag); }, "LOADK string tag");

            // LOADK register out of bounds on 0-register function
            ErabModule badLoadkReg = new ErabModule();
            uint fnSym = badLoadkReg.InternSymbol("f");
            ushort k0 = badLoadkReg.AddNumberConstant(1.0);
            badLoadkReg.Functions.Add(new FunctionEntry(fnSym, 0, ReturnKind.Void, 0, 0, 2));
            badLoadkReg.Instructions.Add(new Instruction(Opcode.LOADK, 0, k0));
            badLoadkReg.Instructions.Add(new Instruction(Opcode.RET));
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badLoadkReg); }, "LOADK reg OOB on 0-reg fn");

            // CALL arity mismatch
            ErabModule badCallArity = BuildMinimalValidModule();
            badCallArity.Instructions[0] = new Instruction(Opcode.CALL, 1, 0, 0, 0);
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badCallArity); }, "CALL arity mismatch");

            // RET Aux mismatch
            ErabModule badRetAux = BuildMinimalValidModule();
            badRetAux.Instructions[4] = new Instruction(Opcode.RET, 1, 0, 0, 0);
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badRetAux); }, "RET Aux mismatch");

            // Unknown opcode
            ErabModule badOp = BuildMinimalValidModule();
            badOp.Instructions[0] = new Instruction((Opcode)0xFE);
            Assert.Throws<ErabLoadException>(delegate() { ErabValidator.Validate(badOp); }, "Unknown opcode");
        }

        [Test]
        public void ErabReader_BoundsAndOomProtection()
        {
            Assert.Throws<ErabLoadException>(delegate() { ErabReader.Deserialize(null); }, "Null buffer");
            Assert.Throws<ErabLoadException>(delegate() { ErabReader.Deserialize(new byte[16]); }, "Truncated header");

            // Valid empty module = 32 bytes, test huge section counts in header
            byte[] corruptHeader = new byte[32];
            corruptHeader[0] = (byte)'E';
            corruptHeader[1] = (byte)'R';
            corruptHeader[2] = (byte)'A';
            corruptHeader[3] = (byte)'B';
            corruptHeader[4] = 1; // MajorVersion = 1
            // Set SymCount = 0x7FFFFFFF at offset 0x10
            corruptHeader[0x10] = 0xFF;
            corruptHeader[0x11] = 0xFF;
            corruptHeader[0x12] = 0xFF;
            corruptHeader[0x13] = 0x7F;
            Assert.Throws<ErabLoadException>(delegate() { ErabReader.Deserialize(corruptHeader); }, "Huge SymCount rejected");

            // Corrupt symbol byteLen exceeding remaining bytes
            byte[] corruptSymLen = new byte[36];
            corruptSymLen[0] = (byte)'E';
            corruptSymLen[1] = (byte)'R';
            corruptSymLen[2] = (byte)'A';
            corruptSymLen[3] = (byte)'B';
            corruptSymLen[4] = 1;
            corruptSymLen[0x10] = 1; // SymCount = 1
            corruptSymLen[32] = 0xFF;
            corruptSymLen[33] = 0xFF;
            corruptSymLen[34] = 0xFF;
            corruptSymLen[35] = 0x7F; // byteLen = 0x7FFFFFFF
            Assert.Throws<ErabLoadException>(delegate() { ErabReader.Deserialize(corruptSymLen); }, "Huge symbol byteLen rejected");

            // Trailing bytes after instruction stream
            byte[] valid = ErabWriter.Serialize(BuildMinimalValidModule());
            byte[] withTrailing = new byte[valid.Length + 1];
            Buffer.BlockCopy(valid, 0, withTrailing, 0, valid.Length);
            withTrailing[withTrailing.Length - 1] = 0x99;
            Assert.Throws<ErabLoadException>(delegate() { ErabReader.Deserialize(withTrailing); }, "Trailing bytes rejected");
        }

        [Test]
        public void BuiltinPrint_FormatNumber_Cases()
        {
            Assert.Equal("0", BuiltinPrint.FormatNumber(0.0), "Zero");
            Assert.Equal("0", BuiltinPrint.FormatNumber(-0.0), "Negative zero");
            Assert.Equal("42", BuiltinPrint.FormatNumber(42.0), "Positive int");
            Assert.Equal("-42", BuiltinPrint.FormatNumber(-42.0), "Negative int");
            Assert.Equal("2.5", BuiltinPrint.FormatNumber(2.5), "Decimal");
            Assert.Equal("1E+15", BuiltinPrint.FormatNumber(1e15), "Large number G15");
            Assert.Equal("NaN", BuiltinPrint.FormatNumber(double.NaN), "NaN");
            Assert.Equal("Infinity", BuiltinPrint.FormatNumber(double.PositiveInfinity), "+Inf");
        }

        [Test]
        public void VirtualMachine_Execution_And_AllRuntimeTraps()
        {
            // Normal execution with CALL/RET, arithmetic, NEG, MOVE, PRINT
            ErabModule mod = new ErabModule();
            uint helperSym = mod.InternSymbol("helper");
            uint mainSym = mod.InternSymbol("main");
            ushort k10 = mod.AddNumberConstant(10.0);
            ushort k3 = mod.AddNumberConstant(3.0);

            // helper(r0, r1) -> returns -(r0 * r1)
            mod.Functions.Add(new FunctionEntry(helperSym, 2, ReturnKind.Number, 4, 0, 3));
            mod.Instructions.Add(new Instruction(Opcode.MUL, 2, 0, 1));
            mod.Instructions.Add(new Instruction(Opcode.NEG, 3, 2));
            mod.Instructions.Add(new Instruction(Opcode.RET, 1, 3, 0, 0));

            // main() -> helper(10, 3), move, sub, print
            mod.Functions.Add(new FunctionEntry(mainSym, 0, ReturnKind.Void, 4, 3, 7));
            mod.Instructions.Add(new Instruction(Opcode.LOADK, 0, k10));
            mod.Instructions.Add(new Instruction(Opcode.LOADK, 1, k3));
            mod.Instructions.Add(new Instruction(Opcode.CALL, 2, 2, 0, 0));
            mod.Instructions.Add(new Instruction(Opcode.MOVE, 3, 2));
            mod.Instructions.Add(new Instruction(Opcode.SUB, 3, 3, 1));
            mod.Instructions.Add(new Instruction(Opcode.PRINT, 3));
            mod.Instructions.Add(new Instruction(Opcode.HALT));

            mod.EntryFuncIndex = 1;
            StringWriter sw = new StringWriter();
            new VirtualMachine(mod, sw).Execute();
            Assert.Equal("-33\n", sw.ToString().Replace("\r\n", "\n"), "VM execution result");

            // EntryFuncIndex == -1
            ErabModule libOnly = new ErabModule();
            libOnly.EntryFuncIndex = -1;
            StringWriter libOut = new StringWriter();
            new VirtualMachine(libOnly, libOut).Execute();
            Assert.Equal(string.Empty, libOut.ToString(), "EntryFuncIndex -1 no output");

            // Division by zero trap
            ErabModule divZero = new ErabModule();
            uint dzSym = divZero.InternSymbol("dz");
            ushort c1 = divZero.AddNumberConstant(1.0);
            ushort c0 = divZero.AddNumberConstant(0.0);
            divZero.Functions.Add(new FunctionEntry(dzSym, 0, ReturnKind.Void, 3, 0, 4));
            divZero.Instructions.Add(new Instruction(Opcode.LOADK, 0, c1));
            divZero.Instructions.Add(new Instruction(Opcode.LOADK, 1, c0));
            divZero.Instructions.Add(new Instruction(Opcode.DIV, 2, 0, 1));
            divZero.Instructions.Add(new Instruction(Opcode.RET));
            divZero.EntryFuncIndex = 0;

            VmRuntimeException dzEx = Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(divZero, new StringWriter()).Execute(); },
                "Division by zero trap");
            Assert.Contains("Division by zero", dzEx.Message, "Div zero message");

            // Call stack overflow trap
            ErabModule rec = new ErabModule();
            uint recSym = rec.InternSymbol("spin");
            rec.Functions.Add(new FunctionEntry(recSym, 0, ReturnKind.Void, 0, 0, 2));
            rec.Instructions.Add(new Instruction(Opcode.CALL, 0, 0, 0, 0));
            rec.Instructions.Add(new Instruction(Opcode.RET));
            rec.EntryFuncIndex = 0;

            VmRuntimeException ovEx = Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(rec, new StringWriter(), 16).Execute(); },
                "Call stack overflow trap");
            Assert.Contains("overflow", ovEx.Message.ToLowerInvariant(), "Stack overflow message");

            // Falling off end of function trap
            ErabModule fallOff = new ErabModule();
            uint foSym = fallOff.InternSymbol("falloff");
            fallOff.Functions.Add(new FunctionEntry(foSym, 0, ReturnKind.Void, 0, 0, 1));
            fallOff.Instructions.Add(new Instruction(Opcode.NOP));
            fallOff.EntryFuncIndex = 0;

            Assert.Throws<ErabLoadException>(
                delegate() { ErabValidator.Validate(fallOff); },
                "Fall off end rejected by validator");
            VmRuntimeException foEx = Assert.Throws<VmRuntimeException>(
                delegate() { new VirtualMachine(fallOff, new StringWriter()).ExecuteUnvalidated(); },
                "Fall off end trap");
            Assert.Contains("fell off end", foEx.Message, "Fall off end message");
        }
    }
}
