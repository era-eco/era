using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class Pass3ATests
    {
        private static ErabModule CompileToModule(string source)
        {
            return CompileToModule(source, true);
        }

        private static ErabModule CompileToModule(string source, bool includeLineTable)
        {
            List<Token> tokens = new Lexer("pass3a.era", source).Tokenize();
            ProgramNode ast = new Parser(tokens).ParseProgram();
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            return BytecodeEmitter.Emit(resolved, true, includeLineTable);
        }

        private static string CompileRoundTripAndExecute(string source, long maxSteps)
        {
            ErabModule compiled = CompileToModule(source);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);

            StringWriter stdout = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, stdout, VirtualMachine.DefaultMaxCallDepth, maxSteps);
            vm.Execute();
            return stdout.ToString().Replace("\r\n", "\n");
        }

        private static string CompileRoundTripAndExecute(string source)
        {
            return CompileRoundTripAndExecute(source, VirtualMachine.DefaultMaxExecutionSteps);
        }

        private static void AssertHasDiagnosticCode(ErabModule module, string expectedCode)
        {
            List<ValidationDiagnostic> diagnostics;
            bool ok = ErabValidator.TryValidate(module, out diagnostics);
            Assert.False(ok, "Expected validation to fail with " + expectedCode);
            for (int i = 0; i < diagnostics.Count; i++)
            {
                if (diagnostics[i].Code == expectedCode)
                {
                    return;
                }
            }
            string found = diagnostics.Count > 0 ? diagnostics[0].ToString() : "<none>";
            Assert.Fail("Expected diagnostic code " + expectedCode + ", got: " + found);
        }

        [Test]
        public void BooleanAndRelationalOperators_ExecuteCorrectly()
        {
            string src =
                "function isEven using int n returns bool {\n" +
                "    return n % 2 == 0;\n" +
                "}\n" +
                "\n" +
                "bool t = true;\n" +
                "bool f = false;\n" +
                "print t;\n" +
                "print f;\n" +
                "print !t;\n" +
                "print !f;\n" +
                "print 7 % 4;\n" +
                "print 3 < 5 && 5 <= 5 && 9 > 2 && 9 >= 9;\n" +
                "print 3 == 4 || 3 != 4;\n" +
                "print isEven(10);\n" +
                "print isEven(11);\n";

            string output = CompileRoundTripAndExecute(src);
            Assert.Equal("true\nfalse\nfalse\ntrue\n3\ntrue\ntrue\ntrue\nfalse\n", output, "Boolean and relational execution");
        }

        [Test]
        public void ShortCircuit_LogicalAndOr_SkipsRightHandSide()
        {
            string src =
                "function boom using int x returns bool {\n" +
                "    print 999;\n" +
                "    return x > 0;\n" +
                "}\n" +
                "\n" +
                "bool a = false && boom(1);\n" +
                "bool b = true || boom(1);\n" +
                "bool c = false && (10 / 0 == 1);\n" +
                "bool d = true || (10 / 0 == 1);\n" +
                "bool e = true && boom(2);\n" +
                "bool g = false || boom(0);\n" +
                "print a; print b; print c; print d; print e; print g;\n";

            string output = CompileRoundTripAndExecute(src);
            Assert.Equal("999\n999\nfalse\ntrue\nfalse\ntrue\ntrue\nfalse\n", output, "Short-circuit evaluation");
        }

        [Test]
        public void IfElseIfElse_AndBlockScoping_AndIncDec()
        {
            string src =
                "function classify using int n returns int {\n" +
                "    if n < 0 {\n" +
                "        int localTag = 100;\n" +
                "        return -1 * localTag;\n" +
                "    } else if n == 0 {\n" +
                "        int localTag = 0;\n" +
                "        return localTag;\n" +
                "    } else {\n" +
                "        int localTag = 1;\n" +
                "        localTag++;\n" +
                "        localTag++;\n" +
                "        localTag--;\n" +
                "        return localTag;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "print classify(-5);\n" +
                "print classify(0);\n" +
                "print classify(7);\n";

            string output = CompileRoundTripAndExecute(src);
            Assert.Equal("-100\n0\n2\n", output, "If/else if/else and inc/dec");
        }

        [Test]
        public void Loops_ConditionAndThreePart_WithBreakAndContinue()
        {
            string src =
                "int sum = 0;\n" +
                "loop int i = 0; i < 10; i++ {\n" +
                "    if i % 2 == 0 {\n" +
                "        continue;\n" +
                "    }\n" +
                "    if i > 7 {\n" +
                "        break;\n" +
                "    }\n" +
                "    sum = sum + i;\n" +
                "}\n" +
                "print sum;\n" +
                "\n" +
                "int countdown = 4;\n" +
                "int whileSum = 0;\n" +
                "loop countdown > 0 {\n" +
                "    countdown--;\n" +
                "    if countdown == 1 {\n" +
                "        continue;\n" +
                "    }\n" +
                "    whileSum = whileSum + countdown;\n" +
                "}\n" +
                "print whileSum;\n" +
                "\n" +
                "// Nested loop break only breaks inner loop\n" +
                "int outerHits = 0;\n" +
                "loop int a = 0; a < 3; a++ {\n" +
                "    loop int b = 0; b < 5; b++ {\n" +
                "        if b == 2 {\n" +
                "            break;\n" +
                "        }\n" +
                "        outerHits++;\n" +
                "    }\n" +
                "}\n" +
                "print outerHits;\n";

            // sum = 1 + 3 + 5 + 7 = 16
            // countdown loop adds: 3, 2, (skip 1), 0 => 5
            // nested: 3 * 2 = 6
            string output = CompileRoundTripAndExecute(src);
            Assert.Equal("16\n5\n6\n", output, "Loop forms with break and continue");
        }

        [Test]
        public void RuntimeTraps_ModuloByZero_And_InfiniteLoopStepLimit()
        {
            bool modTrapped = false;
            try
            {
                CompileRoundTripAndExecute("int z = 0; print 10 % z;\n");
            }
            catch (VmRuntimeException ex)
            {
                Assert.Contains("Modulo by zero", ex.Message, "Expected modulo by zero message");
                modTrapped = true;
            }
            Assert.True(modTrapped, "Expected 10 % 0 to trap.");

            bool loopTrapped = false;
            try
            {
                CompileRoundTripAndExecute("loop true {\n}\n", 500);
            }
            catch (VmRuntimeException ex)
            {
                Assert.Contains("step limit", ex.Message.ToLowerInvariant(), "Expected step limit trap");
                loopTrapped = true;
            }
            Assert.True(loopTrapped, "Expected infinite loop to hit VM step limit.");
        }

        [Test]
        public void SemanticAnalyzer_RejectsInvalidM3Constructs()
        {
            string[] badPrograms = new string[]
            {
                "if 1 { print 1. }\n",
                "bool b = 1.\n",
                "int n = true.\n",
                "print !5.\n",
                "print true + false.\n",
                "print 1 < true.\n",
                "print 1 && true.\n",
                "break.\n",
                "continue.\n",
                "bool b = true. b++.\n",
                "function f using int x returns int { if x > 0 { return 1. } }\n",
                "if true { int inside = 5. }\nprint inside.\n",
                "int a = 1.\nint a = 2.\n"
            };
            string[] expectedFragments = new string[]
            {
                "bool",
                "bool",
                "int",
                "bool",
                "numeric",
                "numeric",
                "bool",
                "break",
                "continue",
                "++",
                "return",
                "inside",
                "already"
            };

            for (int i = 0; i < badPrograms.Length; i++)
            {
                string message = null;
                try
                {
                    CompileToModule(badPrograms[i]);
                }
                catch (SemanticException ex)
                {
                    message = ex.Message;
                }
                Assert.True(message != null, "Expected SemanticException for case " + i + ": " + badPrograms[i]);
                Assert.Contains(
                    expectedFragments[i],
                    message.ToLowerInvariant(),
                    "Unexpected diagnostic message for case " + i + ": " + message);
            }
        }

        [Test]
        public void Versioning_M1StaysV10_And_M3EmitsV11WithParamKinds()
        {
            // Default emission produces v1.6 with line tables
            ErabModule defaultV16 = CompileToModule("function add using double a and double b returns double. return a + b.\nprint add(2.0, 3.0).\n");
            Assert.Equal((ushort)1, defaultV16.MajorVersion, "Default major");
            Assert.Equal(ErabModule.V16MinorVersion, defaultV16.MinorVersion, "Default emit produces v1.6 with line tables");
            Assert.True(defaultV16.LineTables.Count > 0, "Default v1.6 emit populates line tables");

            // Without line tables, minimum feature version gating is preserved (v1.0, v1.1, v1.3)
            ErabModule m1Mod = CompileToModule("function add using double a and double b returns double. return a + b.\nprint add(2.0, 3.0).\n", false);
            Assert.Equal((ushort)1, m1Mod.MajorVersion, "M1 major");
            Assert.Equal((ushort)0, m1Mod.MinorVersion, "Pure double M1 stays v1.0 without line table");

            ErabModule v11Mod = CompileToModule("function neg using bool b returns bool { return !b; }\nprint neg(false).\n", false);
            Assert.Equal((ushort)1, v11Mod.MajorVersion, "M3 major");
            Assert.Equal((ushort)1, v11Mod.MinorVersion, "M3 emits v1.1 without line table");

            byte[] serialized = ErabWriter.Serialize(v11Mod);
            ErabModule roundTripped = ErabReader.Deserialize(serialized);
            Assert.Equal((ushort)1, roundTripped.MinorVersion, "Round-trip MinorVersion");
            Assert.Equal(ErabValueKind.Bool, roundTripped.Functions[0].ParamKinds[0], "Round-trip ParamKind");

            ErabModule v13Mod = CompileToModule("function add using int a and int b returns int { return a + b; }\nprint add(2, 3);\n", false);
            Assert.Equal((ushort)3, v13Mod.MinorVersion, "v0.2.0 int emits v1.3 without line table");
        }

        [Test]
        public void Validator_CfgAdversarialRejections()
        {
            // 1. Version 1.7 rejected vs 1.0..1.6 accepted
            ErabModule badVer = new ErabModule();
            badVer.MajorVersion = 1;
            badVer.MinorVersion = 7;
            uint fnSym = badVer.InternSymbol("f");
            badVer.Functions.Add(new FunctionEntry(fnSym, 0, ReturnKind.Void, 0, 0, 1));
            badVer.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badVer, "ERAB_BAD_VERSION");

            // 2. Jump out of bounds
            ErabModule badJmp = new ErabModule();
            badJmp.MinorVersion = 1;
            uint f2 = badJmp.InternSymbol("f");
            badJmp.Functions.Add(new FunctionEntry(f2, 0, ReturnKind.Void, 0, 0, 2));
            badJmp.Instructions.Add(new Instruction(Opcode.JMP, 0, 5));
            badJmp.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badJmp, "ERAB_JUMP_OUT_OF_BOUNDS");

            // 3. JMP_IF_FALSE on Number register -> ERAB_TYPE_MISMATCH
            ErabModule badCond = new ErabModule();
            badCond.MinorVersion = 1;
            uint f3 = badCond.InternSymbol("f");
            ushort k1 = badCond.AddNumberConstant(1);
            badCond.Functions.Add(new FunctionEntry(f3, 0, ReturnKind.Void, 1, 0, 3));
            badCond.Instructions.Add(new Instruction(Opcode.LOADK, 0, k1));
            badCond.Instructions.Add(new Instruction(Opcode.JMP_IF_FALSE, 0, 2));
            badCond.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badCond, "ERAB_TYPE_MISMATCH");

            // 4. Branch missing terminator (if returns, else falls off end)
            ErabModule fallthrough = new ErabModule();
            fallthrough.MinorVersion = 1;
            uint f4 = fallthrough.InternSymbol("f");
            ushort kZero = fallthrough.AddNumberConstant(0);
            fallthrough.Functions.Add(new FunctionEntry(f4, 0, ReturnKind.Void, 2, 0, 4));
            fallthrough.Instructions.Add(new Instruction(Opcode.LOADB, 0, 1));
            fallthrough.Instructions.Add(new Instruction(Opcode.JMP_IF_FALSE, 0, 3));
            fallthrough.Instructions.Add(new Instruction(Opcode.RET));
            fallthrough.Instructions.Add(new Instruction(Opcode.LOADK, 1, kZero)); // falls off end!
            AssertHasDiagnosticCode(fallthrough, "ERAB_MISSING_TERMINATOR");

            // 5. Diamond CFG type conflict drops register to uninitialized (Void) at merge point
            ErabModule conflict = new ErabModule();
            conflict.MinorVersion = 1;
            uint f5 = conflict.InternSymbol("f");
            ushort kNine = conflict.AddNumberConstant(9);
            conflict.Functions.Add(new FunctionEntry(f5, 0, ReturnKind.Void, 2, 0, 7));
            conflict.Instructions.Add(new Instruction(Opcode.LOADB, 0, 1));         // 0: r0 = bool
            conflict.Instructions.Add(new Instruction(Opcode.JMP_IF_FALSE, 0, 4)); // 1: if false -> 4
            conflict.Instructions.Add(new Instruction(Opcode.LOADK, 1, kNine));    // 2: r1 = number
            conflict.Instructions.Add(new Instruction(Opcode.JMP, 0, 5));             // 3: -> 5
            conflict.Instructions.Add(new Instruction(Opcode.LOADB, 1, 0));        // 4: r1 = bool
            conflict.Instructions.Add(new Instruction(Opcode.PRINT, 1));           // 5: r1 is Void -> ERAB_UNINITIALIZED_REG
            conflict.Instructions.Add(new Instruction(Opcode.RET));                // 6
            AssertHasDiagnosticCode(conflict, "ERAB_UNINITIALIZED_REG");

            // 6. Dead unreachable instruction still validated
            ErabModule deadBad = new ErabModule();
            deadBad.MinorVersion = 1;
            uint f6 = deadBad.InternSymbol("f");
            deadBad.Functions.Add(new FunctionEntry(f6, 0, ReturnKind.Void, 1, 0, 2));
            deadBad.Instructions.Add(new Instruction(Opcode.RET));
            deadBad.Instructions.Add(new Instruction((Opcode)0xFE)); // unreachable junk opcode
            AssertHasDiagnosticCode(deadBad, "ERAB_UNKNOWN_OPCODE");

            // 7. Invalid ParamKind (Void param) in v1.1
            ErabModule badParam = new ErabModule();
            badParam.MinorVersion = 1;
            uint f7 = badParam.InternSymbol("f");
            badParam.Functions.Add(new FunctionEntry(
                f7,
                1,
                ReturnKind.Void,
                1,
                0,
                1,
                new ErabValueKind[] { ErabValueKind.Void }));
            badParam.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badParam, "ERAB_BAD_PARAM_KIND");
        }

        [Test]
        public void Cli_EndToEnd_ControlFlowAndBooleanProgram()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "era_p3a_cli_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string srcPath = Path.Combine(tempDir, "fib_bool.era");
                string erabPath = Path.Combine(tempDir, "fib_bool.erab");
                string src =
                    "function fib using int n returns int {\n" +
                    "    if n <= 1 {\n" +
                    "        return n;\n" +
                    "    }\n" +
                    "    return fib(n - 1) + fib(n - 2);\n" +
                    "}\n" +
                    "\n" +
                    "print fib(7) == 13;\n" +
                    "print fib(7);\n";

                File.WriteAllText(srcPath, src, new UTF8Encoding(false));

                ToolResult cRes = TestToolRunner.RunTool("erac.cmd", tempDir, srcPath);
                Assert.Equal(0, cRes.ExitCode, "erac failed: " + cRes.StdErr);
                Assert.True(File.Exists(erabPath), "Expected .erab output");

                ToolResult rRes = TestToolRunner.RunTool("era.cmd", tempDir, erabPath);
                Assert.Equal(0, rRes.ExitCode, "era failed: " + rRes.StdErr);
                Assert.Equal("true\n13\n", rRes.StdOut.Replace("\r\n", "\n"), "CLI execution output");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }
                }
                catch
                {
                }
            }
        }
    }
}
