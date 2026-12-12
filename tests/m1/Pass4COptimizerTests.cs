using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class Pass4COptimizerTests
    {
        private static string RunModule(ErabModule module, out VmProfiler profiler)
        {
            byte[] bytes = ErabWriter.Serialize(module);
            ErabModule loaded = ErabReader.Deserialize(bytes);
            ErabValidator.Validate(loaded);
            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw);
            vm.Execute();
            profiler = vm.Profiler;
            return sw.ToString().Replace("\r\n", "\n");
        }

        [Test]
        public void AstOptimizer_ConstantFolding_AlgebraicSimplification_And_DeadBranches()
        {
            string src =
                "function bump using List<number> hits returns boolean {\n" +
                "    hits.add(1);\n" +
                "    return true;\n" +
                "}\n" +
                "\n" +
                "function compute using number x returns number {\n" +
                "    if true {\n" +
                "        return (x + 0) * 1 - 0 + (2 + 3 * 4);\n" +
                "    } else {\n" +
                "        print \"UNREACHABLE_RET_MSG\";\n" +
                "        return -1;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "List<number> hits = new List<number>();\n" +
                "print compute(6);\n" +
                "print -(5) + +8;\n" +
                "print \"alpha\" + \"-\" + \"beta\";\n" +
                "print !(\"a\" == \"b\") && (10 < 20);\n" +
                "\n" +
                "boolean a = false && bump(hits);\n" +
                "boolean b = true || bump(hits);\n" +
                "boolean c = !(!true) && (true && a);\n" +
                "print a;\n" +
                "print b;\n" +
                "print c;\n" +
                "print hits.length;\n" +
                "\n" +
                "if false {\n" +
                "    print \"PRUNED_DEAD_BRANCH\";\n" +
                "} else {\n" +
                "    print \"kept_else\";\n" +
                "}\n" +
                "\n" +
                "if true {\n" +
                "    print \"kept_then\";\n" +
                "} else {\n" +
                "    print \"PRUNED_ELSE_BRANCH\";\n" +
                "}\n" +
                "\n" +
                "loop number k = 0; false; k++ {\n" +
                "    print \"PRUNED_LOOP_BODY\";\n" +
                "}\n";

            ProgramNode ast = ModuleLoader.LoadSource(src, "opt_test.era");
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);

            ErabModule unopt = BytecodeEmitter.Emit(resolved, false);
            ErabModule opt = BytecodeEmitter.Emit(resolved, true);

            VmProfiler pUnopt;
            VmProfiler pOpt;
            string outUnopt = RunModule(unopt, out pUnopt);
            string outOpt = RunModule(opt, out pOpt);

            Assert.Equal(outUnopt, outOpt, "Optimized output must match unoptimized output");
            Assert.Equal("20\n3\nalpha-beta\ntrue\nfalse\ntrue\nfalse\n0\nkept_else\nkept_then\n", outOpt, "Expected folded output");

            Assert.True(
                opt.Instructions.Count < unopt.Instructions.Count,
                string.Format("Expected fewer instructions ({0} < {1})", opt.Instructions.Count, unopt.Instructions.Count));
            Assert.True(
                opt.Constants.Count < unopt.Constants.Count,
                string.Format("Expected fewer constants ({0} < {1})", opt.Constants.Count, unopt.Constants.Count));
            Assert.True(
                pOpt.TotalSteps < pUnopt.TotalSteps,
                string.Format("Expected fewer executed VM steps ({0} < {1})", pOpt.TotalSteps, pUnopt.TotalSteps));

            // Dead-branch string literals must be stripped from the symbol table too.
            for (int i = 0; i < opt.Symbols.Count; i++)
            {
                string sym = opt.Symbols[i];
                Assert.False(sym == "UNREACHABLE_RET_MSG", "Unreachable return tail stripped");
                Assert.False(sym == "PRUNED_DEAD_BRANCH", "Pruned then-branch stripped");
                Assert.False(sym == "PRUNED_ELSE_BRANCH", "Pruned else-branch stripped");
                Assert.False(sym == "PRUNED_LOOP_BODY", "Pruned loop-body stripped");
            }
        }

        [Test]
        public void Optimizer_PreservesMinorVersion_And_RuntimeDivideByZeroTrap()
        {
            string verSrc =
                "if true {\n" +
                "    print 1.\n" +
                "}\n";
            ProgramNode verAst = ModuleLoader.LoadSource(verSrc, "ver_preserve.era");
            ResolvedProgram verResolved = SemanticAnalyzer.Analyze(verAst);
            ErabModule verMod = BytecodeEmitter.Emit(verResolved, true);
            Assert.Equal((ushort)1, verMod.MinorVersion, "MinorVersion stays v1.1 even when if-true folds");

            string divSrc = "print 10 / (3 - 3).\n";
            ProgramNode divAst = ModuleLoader.LoadSource(divSrc, "div0_fold.era");
            ResolvedProgram divResolved = SemanticAnalyzer.Analyze(divAst);
            ErabModule divMod = BytecodeEmitter.Emit(divResolved, true);
            bool trapped = false;
            try
            {
                VmProfiler dummy;
                RunModule(divMod, out dummy);
            }
            catch (VmRuntimeException ex)
            {
                Assert.Contains("division by zero", ex.Message.ToLowerInvariant(), "Runtime div-zero preserved");
                trapped = true;
            }
            Assert.True(trapped, "Expected division by zero not to be unsafely folded");
        }

        [Test]
        public void PeepholeOptimizer_ThreadsJumps_DropsNopAndSelfMove_And_RemapsTargets()
        {
            // Verify both branch directions on hand-crafted module containing NOP, MOVE r0, r0, JMP->JMP, and fallthrough JMP.
            for (int branchFlag = 0; branchFlag <= 1; branchFlag++)
            {
                var mod = new ErabModule();
                mod.MinorVersion = ErabModule.V11MinorVersion;
                mod.EntryFuncIndex = 0;
                uint symEntry = mod.InternSymbol(string.Empty);
                mod.Constants.Add(ConstantEntry.FromNumber(9.0));

                // 0: LOADB r0, branchFlag
                // 1: NOP
                // 2: MOVE r0, r0
                // 3: JMP_IF_FALSE r0, 5
                // 4: JMP 6
                // 5: JMP 8
                // 6: NOP
                // 7: JMP 10
                // 8: LOADK r1, 0
                // 9: PRINT r1
                // 10: HALT
                mod.Instructions.Add(new Instruction(Opcode.LOADB, 0, 0, (ushort)branchFlag, 0));
                mod.Instructions.Add(new Instruction(Opcode.NOP));
                mod.Instructions.Add(new Instruction(Opcode.MOVE, 0, 0, 0, 0));
                mod.Instructions.Add(new Instruction(Opcode.JMP_IF_FALSE, 0, 0, 5, 0));
                mod.Instructions.Add(new Instruction(Opcode.JMP, 0, 0, 6, 0));
                mod.Instructions.Add(new Instruction(Opcode.JMP, 0, 0, 8, 0));
                mod.Instructions.Add(new Instruction(Opcode.NOP));
                mod.Instructions.Add(new Instruction(Opcode.JMP, 0, 0, 10, 0));
                mod.Instructions.Add(new Instruction(Opcode.LOADK, 0, 1, 0, 0));
                mod.Instructions.Add(new Instruction(Opcode.PRINT, 1));
                mod.Instructions.Add(new Instruction(Opcode.HALT));

                mod.Functions.Add(new FunctionEntry(symEntry, 0, ReturnKind.Void, 2, 0, 11, new ErabValueKind[0]));
                ErabValidator.Validate(mod);

                int beforeCount = mod.Instructions.Count;
                BytecodeOptimizer.OptimizeModule(mod);
                ErabValidator.Validate(mod);

                Assert.True(mod.Instructions.Count < beforeCount, "Peephole reduced instruction count");
                for (int i = 0; i < mod.Instructions.Count; i++)
                {
                    Instruction ins = mod.Instructions[i];
                    Assert.False(ins.Op == Opcode.NOP, "NOP removed");
                    Assert.False(ins.Op == Opcode.MOVE && ins.A == ins.B, "Self-MOVE removed");
                }

                VmProfiler prof;
                string output = RunModule(mod, out prof);
                string expected = branchFlag == 0 ? "9\n" : string.Empty;
                Assert.Equal(expected, output, "Peephole preserved behavior for flag=" + branchFlag);
            }
        }

        [Test]
        public void VmProfiler_RecordsHotLoops_FunctionCalls_Syscalls_And_IndirectCalls()
        {
            string src =
                "use Math\n" +
                "function work using number n returns number {\n" +
                "    return n + 1;\n" +
                "}\n" +
                "(number) -> number fn = (x) => work(x) * 2;\n" +
                "number acc = 0;\n" +
                "loop number i = 0; i < 60; i++ {\n" +
                "    acc = acc + fn(i);\n" +
                "}\n" +
                "print Math.floor(acc);\n";

            ProgramNode ast = ModuleLoader.LoadSource(src, "prof_test.era");
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule mod = BytecodeEmitter.Emit(resolved, true);

            VmProfiler prof;
            string output = RunModule(mod, out prof);
            Assert.Equal("3660\n", output, "Profiler test output");
            Assert.True(prof.TotalSteps > 200, "Expected TotalSteps > 200");
            Assert.True(prof.LoopBackEdges >= 60, "Expected LoopBackEdges >= 60, got " + prof.LoopBackEdges);
            Assert.True(prof.IndirectCallCount >= 60, "Expected IndirectCallCount >= 60, got " + prof.IndirectCallCount);
            Assert.True(prof.SyscallCount >= 1, "Expected SyscallCount >= 1 (Math.floor)");

            int workIdx = -1;
            for (int i = 0; i < mod.Functions.Count; i++)
            {
                uint sym = mod.Functions[i].NameSymIdx;
                if (sym < (uint)mod.Symbols.Count && mod.Symbols[(int)sym] == "work")
                {
                    workIdx = i;
                    break;
                }
            }
            Assert.True(workIdx >= 0, "Found 'work' function index");
            Assert.Equal(60L, prof.FunctionCalls[workIdx], "Hot call count on 'work'");
        }

        [Test]
        public void Cli_EraProfileFlag_PrintsTelemetryAndRejectsUnknownFlags()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "era_p4c_cli_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string srcPath = Path.Combine(tempDir, "prof_cli.era");
                string erabPath = Path.Combine(tempDir, "prof_cli.erab");
                string src =
                    "use Collections\n" +
                    "use Stream\n" +
                    "List<number> xs = Stream.range(1, 21).filter((n) => n % 2 == 0).toList();\n" +
                    "print Collections.sum(xs);\n";
                File.WriteAllText(srcPath, src, new UTF8Encoding(false));

                string eracCmd = Path.Combine(@"E:\Era", "erac.cmd");
                string eraCmd = Path.Combine(@"E:\Era", "era.cmd");

                int compCode;
                string compOut, compErr;
                RunCmdTool(eracCmd, tempDir, "\"" + srcPath + "\" -o \"" + erabPath + "\"", out compCode, out compOut, out compErr);
                Assert.Equal(0, compCode, "Compile for profile CLI test: " + compErr);

                int runCode;
                string runOut, runErr;
                RunCmdTool(eraCmd, tempDir, "--profile \"" + erabPath + "\"", out runCode, out runOut, out runErr);
                Assert.Equal(0, runCode, "era --profile exit code. StdErr: " + runErr);
                Assert.Equal("110\n", runOut.Replace("\r\n", "\n"), "era --profile stdout");
                Assert.Contains("[era profile] steps=", runErr, "Profile stderr summary");
                Assert.Contains("loops=", runErr, "Profile stderr loop counter");
                Assert.Contains("indirect_calls=", runErr, "Profile stderr indirect calls");

                int badFlagCode;
                string badOut, badErr;
                RunCmdTool(eraCmd, tempDir, "--bogus-flag \"" + erabPath + "\"", out badFlagCode, out badOut, out badErr);
                Assert.Equal(2, badFlagCode, "Unknown flag should exit 2");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void RunCmdTool(string cmdPath, string workingDir, string argTail, out int exitCode, out string stdout, out string stderr)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            string comspec = Environment.GetEnvironmentVariable("ComSpec");
            psi.FileName = string.IsNullOrEmpty(comspec) ? "cmd.exe" : comspec;
            psi.Arguments = "/c \"\"" + cmdPath + "\" " + argTail + "\"";
            psi.WorkingDirectory = workingDir;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            using (Process proc = Process.Start(psi))
            {
                string o = string.Empty;
                string e = string.Empty;
                Thread t1 = new Thread(delegate() { o = proc.StandardOutput.ReadToEnd(); });
                Thread t2 = new Thread(delegate() { e = proc.StandardError.ReadToEnd(); });
                t1.Start();
                t2.Start();
                proc.WaitForExit();
                t1.Join();
                t2.Join();
                exitCode = proc.ExitCode;
                stdout = o;
                stderr = e;
            }
        }
    }
}
