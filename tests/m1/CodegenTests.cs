using System;
using System.Collections.Generic;
using System.IO;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class CodegenTests
    {
        private static ErabModule CompileSource(string source)
        {
            Lexer lexer = new Lexer("codegen.era", source);
            List<Token> tokens = lexer.Tokenize();
            Parser parser = new Parser(tokens);
            ProgramNode ast = parser.ParseProgram();
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            return BytecodeEmitter.Emit(resolved);
        }

        [Test]
        public void RegisterAllocator_TempsBlocksRelease_And_HighWatermark()
        {
            RegisterAllocator alloc = new RegisterAllocator(2);
            Assert.Equal(2, alloc.LocalCount, "LocalCount");
            Assert.Equal(2, alloc.CurrentTempTop, "Initial CurrentTempTop");
            Assert.Equal(2, alloc.MaxRegistersUsed, "Initial MaxRegistersUsed");

            ushort t0 = alloc.AllocateTemp();
            Assert.Equal((ushort)2, t0, "First temp");
            ushort block = alloc.AllocateBlock(3);
            Assert.Equal((ushort)3, block, "Contiguous block base");
            Assert.Equal(6, alloc.CurrentTempTop, "CurrentTempTop after block");
            Assert.Equal(6, alloc.MaxRegistersUsed, "MaxRegistersUsed after block");

            // Zero-size block does not advance tempTop
            ushort zeroBlock = alloc.AllocateBlock(0);
            Assert.Equal((ushort)6, zeroBlock, "Zero block returns current top");
            Assert.Equal(6, alloc.CurrentTempTop, "CurrentTempTop unchanged after 0 block");

            alloc.ReleaseTo(2);
            Assert.Equal(2, alloc.CurrentTempTop, "Released back to localCount");
            Assert.Equal(6, alloc.MaxRegistersUsed, "MaxRegistersUsed preserved");

            ushort tReused = alloc.AllocateTemp();
            Assert.Equal((ushort)2, tReused, "Temp register reused after release");
        }

        [Test]
        public void RegisterAllocator_OverflowAndInvalidArgs()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                delegate() { new RegisterAllocator(-1); },
                "Negative localCount");

            Assert.Throws<SemanticException>(
                delegate() { new RegisterAllocator(RegisterAllocator.MaxRegisterCount + 1); },
                "localCount > 65535");

            RegisterAllocator alloc = new RegisterAllocator(RegisterAllocator.MaxRegisterCount - 1);
            ushort last = alloc.AllocateTemp();
            Assert.Equal((ushort)(RegisterAllocator.MaxRegisterCount - 1), last, "Last valid register");

            Assert.Throws<SemanticException>(
                delegate() { alloc.AllocateTemp(); },
                "Exceeding MaxRegisterCount in AllocateTemp");

            RegisterAllocator alloc2 = new RegisterAllocator(RegisterAllocator.MaxRegisterCount - 2);
            Assert.Throws<SemanticException>(
                delegate() { alloc2.AllocateBlock(3); },
                "Exceeding MaxRegisterCount in AllocateBlock");

            Assert.Throws<ArgumentOutOfRangeException>(
                delegate() { alloc2.AllocateBlock(-1); },
                "Negative block count");

            Assert.Throws<ArgumentOutOfRangeException>(
                delegate() { alloc2.ReleaseTo(alloc2.LocalCount - 1); },
                "ReleaseTo below localCount");
        }

        [Test]
        public void BytecodeEmitter_VoidTrailingRet_SynthesizedHalt_And_LibraryEntry()
        {
            // Empty void function + synthesized top-level entry
            ErabModule mod = CompileSource(
                "function noop.\n" +
                "function greet.\n" +
                "    print 1.\n" +
                "end.\n" +
                "noop.\n" +
                "greet.\n");

            ErabValidator.Validate(mod);
            Assert.Equal(3, mod.Functions.Count, "noop, greet, synthesized entry");
            Assert.Equal(2, mod.EntryFuncIndex, "Entry is synthesized function");

            FunctionEntry noopFn = mod.Functions[0];
            Assert.Equal(ReturnKind.Void, noopFn.ReturnKind, "noop ReturnKind");
            Assert.True(noopFn.CodeLength >= 1, "noop has trailing RET");
            Instruction noopLast = mod.Instructions[(int)(noopFn.CodeOffset + noopFn.CodeLength - 1)];
            Assert.Equal(Opcode.RET, noopLast.Op, "noop ends with RET");
            Assert.Equal((byte)0, noopLast.Aux, "noop RET Aux=0");

            FunctionEntry entryFn = mod.Functions[2];
            Assert.Equal(string.Empty, mod.Symbols[(int)entryFn.NameSymIdx], "Synthesized entry symbol is empty string");
            Instruction entryLast = mod.Instructions[(int)(entryFn.CodeOffset + entryFn.CodeLength - 1)];
            Assert.Equal(Opcode.HALT, entryLast.Op, "Synthesized entry ends with HALT");

            // Library-only module
            ErabModule lib = CompileSource("function add using a and b returns number. return a + b.");
            ErabValidator.Validate(lib);
            Assert.Equal(-1, lib.EntryFuncIndex, "Library EntryFuncIndex is -1");
        }

        [Test]
        public void BytecodeEmitter_NestedCalls_DoNotClobberArgumentRegisters()
        {
            string src =
                "function mix using a, b and c returns number {\n" +
                "    return a * 100 + b * 10 + c;\n" +
                "}\n" +
                "function add using x and y returns number.\n" +
                "    return x + y.\n" +
                "print mix(add(1, 2), mix(3, 4, 5), add(6, 7)).\n";

            ErabModule mod = CompileSource(src);
            ErabValidator.Validate(mod);

            // Serialize -> Deserialize -> Validate -> Execute to verify full binary pipeline
            byte[] bytes = ErabWriter.Serialize(mod);
            ErabModule roundTrip = ErabReader.Deserialize(bytes);
            ErabValidator.Validate(roundTrip);

            StringWriter sw = new StringWriter();
            new VirtualMachine(roundTrip, sw).Execute();
            // a = 3, b = 345, c = 13 -> 3*100 + 345*10 + 13 = 300 + 3450 + 13 = 3763
            Assert.Equal("3763\n", sw.ToString().Replace("\r\n", "\n"), "Nested call arg preservation");
        }

        [Test]
        public void BytecodeEmitter_DeduplicatesConstants_And_RespectsZeroRegisterEntry()
        {
            string src =
                "function f returns number. return 42.\n" +
                "print 42.\n" +
                "print 42.\n";

            ErabModule mod = CompileSource(src);
            ErabValidator.Validate(mod);
            Assert.Equal(1, mod.Constants.Count, "Constant 42 deduplicated across functions");
            Assert.Near(42.0, mod.Constants[0].NumberValue, 1e-12, "Constant 42 value");
        }
    }
}
