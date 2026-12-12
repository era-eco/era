using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Era.M1.Tests
{
    public sealed class EndToEndTests
    {
        private sealed class ProcessResult
        {
            public readonly int ExitCode;
            public readonly string StdOut;
            public readonly string StdErr;

            public ProcessResult(int exitCode, string stdOut, string stdErr)
            {
                ExitCode = exitCode;
                StdOut = stdOut;
                StdErr = stdErr;
            }
        }

        private sealed class TempWorkspace : IDisposable
        {
            public readonly string Root;

            public TempWorkspace()
            {
                Root = Path.Combine(
                    Path.GetTempPath(),
                    "era_m1_e2e_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Root);
            }

            public string PathOf(string relativePath)
            {
                return Path.Combine(Root, relativePath);
            }

            public string WriteFile(string relativePath, string content)
            {
                string full = PathOf(relativePath);
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(full, content, new UTF8Encoding(false));
                return full;
            }

            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(Root))
                    {
                        Directory.Delete(Root, true);
                    }
                }
                catch
                {
                    // Best-effort temp cleanup.
                }
            }
        }

        private static string ResolveToolPath(string exeOrToolName)
        {
            string baseName = exeOrToolName;
            if (baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                baseName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            {
                baseName = baseName.Substring(0, baseName.Length - 4);
            }

            string cmdName = baseName + ".cmd";
            string exeName = baseName + ".exe";

            string envDir = Environment.GetEnvironmentVariable("ERA_M1_BIN_DIR");
            if (!string.IsNullOrEmpty(envDir))
            {
                string envCmd = Path.Combine(envDir, cmdName);
                if (File.Exists(envCmd))
                {
                    return envCmd;
                }
                string envExe = Path.Combine(envDir, exeName);
                if (File.Exists(envExe))
                {
                    return envExe;
                }
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] roots = new string[] { Environment.CurrentDirectory, baseDir, @"E:\Era" };

            for (int r = 0; r < roots.Length; r++)
            {
                string current = roots[r];
                for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(current); depth++)
                {
                    string directCmd = Path.Combine(current, cmdName);
                    if (File.Exists(directCmd))
                    {
                        return directCmd;
                    }
                    DirectoryInfo parent = Directory.GetParent(current);
                    current = parent != null ? parent.FullName : null;
                }
            }

            for (int r = 0; r < roots.Length; r++)
            {
                string current = roots[r];
                for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(current); depth++)
                {
                    string buildM1 = Path.Combine(Path.Combine(Path.Combine(current, "build"), "m1"), exeName);
                    if (File.Exists(buildM1))
                    {
                        return buildM1;
                    }
                    string directExe = Path.Combine(current, exeName);
                    if (File.Exists(directExe))
                    {
                        return directExe;
                    }
                    DirectoryInfo parent = Directory.GetParent(current);
                    current = parent != null ? parent.FullName : null;
                }
            }

            Assert.Fail("Could not locate " + cmdName + " or " + exeName + " near " + Environment.CurrentDirectory);
            return null;
        }

        private static string QuoteArg(string arg)
        {
            if (arg == null)
            {
                return "\"\"";
            }
            if (arg.Length > 0 && arg.IndexOfAny(new char[] { ' ', '\t', '\n', '\v', '"' }) < 0)
            {
                return arg;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char ch = arg[i];
                if (ch == '\\')
                {
                    backslashes++;
                }
                else if (ch == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(ch);
                }
            }
            if (backslashes > 0)
            {
                sb.Append('\\', backslashes * 2);
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static string JoinArgs(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                return string.Empty;
            }
            string[] quoted = new string[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                quoted[i] = QuoteArg(args[i]);
            }
            return string.Join(" ", quoted);
        }

        private static ProcessResult RunTool(string exeName, string workingDir, params string[] args)
        {
            string toolPath = ResolveToolPath(exeName);
            ProcessStartInfo psi = new ProcessStartInfo();
            if (toolPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                toolPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            {
                string comspec = Environment.GetEnvironmentVariable("ComSpec");
                psi.FileName = string.IsNullOrEmpty(comspec) ? "cmd.exe" : comspec;
                string inner = "\"" + toolPath + "\"";
                if (args != null && args.Length > 0)
                {
                    inner = inner + " " + JoinArgs(args);
                }
                psi.Arguments = "/c \"" + inner + "\"";
            }
            else
            {
                psi.FileName = toolPath;
                psi.Arguments = JoinArgs(args);
            }
            psi.WorkingDirectory = workingDir;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            using (Process proc = Process.Start(psi))
            {
                Assert.NotNull(proc, "Failed to start " + toolPath);

                string stdOut = string.Empty;
                Exception outEx = null;
                Thread outThread = new Thread(delegate()
                {
                    try
                    {
                        stdOut = proc.StandardOutput.ReadToEnd();
                    }
                    catch (Exception ex)
                    {
                        outEx = ex;
                    }
                });
                outThread.Start();

                string stdErr = proc.StandardError.ReadToEnd();
                bool exited = proc.WaitForExit(60000);
                if (!exited)
                {
                    try
                    {
                        proc.Kill();
                    }
                    catch
                    {
                    }
                    Assert.Fail(exeName + " timed out after 60s");
                }
                outThread.Join();
                if (outEx != null)
                {
                    throw outEx;
                }

                return new ProcessResult(proc.ExitCode, stdOut, stdErr);
            }
        }

        private static string NormalizeLines(string text)
        {
            if (text == null)
            {
                return string.Empty;
            }
            return text.Replace("\r\n", "\n");
        }

        private static void CompileAndRunSuccess(
            TempWorkspace ws,
            string sourceCode,
            string expectedNormalizedStdOut)
        {
            string eraPath = ws.WriteFile("prog.era", sourceCode);
            string erabPath = ws.PathOf("prog.erab");

            ProcessResult compileRes = RunTool("erac.exe", ws.Root, eraPath);
            Assert.Equal(0, compileRes.ExitCode, "erac failed: " + compileRes.StdErr);
            Assert.Equal(string.Empty, compileRes.StdOut, "erac stdout should be silent on success");
            Assert.True(File.Exists(erabPath), "Expected compiled file at " + erabPath);

            byte[] header = File.ReadAllBytes(erabPath);
            Assert.True(header.Length >= 32, "Expected at least 32-byte ERAB header");
            Assert.Equal((byte)'E', header[0], "ERAB magic byte 0");
            Assert.Equal((byte)'R', header[1], "ERAB magic byte 1");
            Assert.Equal((byte)'A', header[2], "ERAB magic byte 2");
            Assert.Equal((byte)'B', header[3], "ERAB magic byte 3");

            ProcessResult runRes = RunTool("era.exe", ws.Root, erabPath);
            Assert.Equal(0, runRes.ExitCode, "era failed: " + runRes.StdErr);
            Assert.Equal(expectedNormalizedStdOut, NormalizeLines(runRes.StdOut), "Program stdout mismatch");
        }

        [Test]
        public void ReadableDotSyntax_AddFunction_PrintsSum()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "function add using A and B returns number.\n" +
                    "    return A + B.\n" +
                    "\n" +
                    "print add using 2 and 3.\n";

                CompileAndRunSuccess(ws, src, "5\n");
            }
        }

        [Test]
        public void BracedAndMixedFunctionSyntax_ExecutesCorrectly()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "function mul using number a, number b returns number {\n" +
                    "    return a * b;\n" +
                    "}\n" +
                    "\n" +
                    "function sub using a, b returns number {\n" +
                    "    return a - b\n" +
                    "}\n" +
                    "\n" +
                    "print mul(4, 5).\n" +
                    "print sub using 10 and 3;\n";

                CompileAndRunSuccess(ws, src, "20\n7\n");
            }
        }

        [Test]
        public void Arithmetic_Precedence_Parentheses_And_UnaryOperators()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "print 1 + 2 * 3 - 4 / 2.\n" +
                    "print (1 + 2) * (3 - 4) / 2.\n" +
                    "print -5 + +3.\n" +
                    "print --4.\n" +
                    "print -(2 + 3) * 4.\n";

                CompileAndRunSuccess(ws, src, "5\n-1.5\n-2\n4\n-20\n");
            }
        }

        [Test]
        public void Print_NumberFormatting_IntegersNegativeZeroAndDecimals()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "print 0.\n" +
                    "print -0.\n" +
                    "print -1 * 0.\n" +
                    "print -42.\n" +
                    "print 5 / 2.\n" +
                    "print 1000000000000.\n" +
                    "print 3.14159.\n";

                CompileAndRunSuccess(ws, src, "0\n0\n0\n-42\n2.5\n1000000000000\n3.14159\n");
            }
        }

        [Test]
        public void FunctionCalls_UsingCommaParens_NestedAndZeroArg()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "function sum3 using a, b and c returns number.\n" +
                    "    return a + b + c.\n" +
                    "\n" +
                    "function greet.\n" +
                    "    print 111.\n" +
                    "end.\n" +
                    "\n" +
                    "function main.\n" +
                    "    greet.\n" +
                    "    greet()\n" +
                    "    print sum3 using 1, 2 and 3.\n" +
                    "    print sum3(10, 20, 30).\n" +
                    "    print (sum3 using 1, 2 and 3) + 4.\n" +
                    "    print sum3 using (sum3 using 1, 2 and 3), 4 and 5.\n" +
                    "end.\n";

                CompileAndRunSuccess(ws, src, "111\n111\n6\n60\n10\n15\n");
            }
        }

        [Test]
        public void BracelessVoidFunctions_IndentationAndEmptyNoop()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "function noop.\n" +
                    "function sayTwo.\n" +
                    "    print 10\n" +
                    "    print 20\n" +
                    "noop\n" +
                    "sayTwo\n" +
                    "print 30.\n";

                CompileAndRunSuccess(ws, src, "10\n20\n30\n");
            }
        }

        [Test]
        public void ForwardReferences_And_MultiLevelCalls()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "function first using x returns number.\n" +
                    "    return second(x) + 1.\n" +
                    "\n" +
                    "function second using y returns number.\n" +
                    "    return third using y and 2.\n" +
                    "\n" +
                    "function third using a and b returns number.\n" +
                    "    return a * b.\n" +
                    "\n" +
                    "print first(5).\n";

                CompileAndRunSuccess(ws, src, "11\n");
            }
        }

        [Test]
        public void TopLevelStatements_And_MainExecutionOrder()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "print 1.\n" +
                    "function main.\n" +
                    "    print 2.\n" +
                    "end.\n" +
                    "print 3.\n";

                CompileAndRunSuccess(ws, src, "1\n3\n2\n");
            }
        }

        [Test]
        public void MainOnly_And_LibraryOnlyModules()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string mainOnly =
                    "function main returns void {\n" +
                    "    print 42;\n" +
                    "    return;\n" +
                    "}\n";
                CompileAndRunSuccess(ws, mainOnly, "42\n");
            }

            using (TempWorkspace ws = new TempWorkspace())
            {
                string libOnly =
                    "function helper using x returns number.\n" +
                    "    return x + 1.\n";
                CompileAndRunSuccess(ws, libOnly, string.Empty);
            }
        }

        [Test]
        public void Variables_Scoping_And_NestedArgumentEvaluation()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "function combine using a, b and c returns number {\n" +
                    "    number local = a * 100 + b * 10 + c;\n" +
                    "    local = local + 1;\n" +
                    "    return local;\n" +
                    "}\n" +
                    "\n" +
                    "function dbl using x returns number.\n" +
                    "    return x * 2.\n" +
                    "\n" +
                    "x = 1\n" +
                    "number y = x + 1\n" +
                    "x = x + 2\n" +
                    "print combine(dbl(x), y + 1, combine(1, 2, 3)).\n" +
                    "print x.\n";

                CompileAndRunSuccess(ws, src, "755\n3\n");
            }
        }

        [Test]
        public void Comments_LineContinuation_And_DotDisambiguation()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "// Line comment\n" +
                    "/* Multi-line\n" +
                    "   block comment */\n" +
                    "function f using a returns number.\n" +
                    "    return a +\n" +
                    "        42.\n" +
                    "\n" +
                    "print f(3.14).\n" +
                    "print f(8).\n";

                CompileAndRunSuccess(ws, src, "45.14\n50\n");
            }
        }

        [Test]
        public void Cli_EracOutputOption_NonEraExtension_And_EraWithOrWithoutExtension()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string txtSrc = ws.WriteFile("sample.txt", "print 77.\n");
                ProcessResult defaultCompile = RunTool("erac.exe", ws.Root, txtSrc);
                Assert.Equal(0, defaultCompile.ExitCode, "erac failed on .txt source: " + defaultCompile.StdErr);
                Assert.True(File.Exists(ws.PathOf("sample.erab")), "Expected sample.erab next to sample.txt");

                string customOut = ws.PathOf(Path.Combine(Path.Combine("nested", "dir"), "custom.erab"));
                ProcessResult customCompile = RunTool("erac.exe", ws.Root, txtSrc, "-o", customOut);
                Assert.Equal(0, customCompile.ExitCode, "erac -o failed: " + customCompile.StdErr);
                Assert.True(File.Exists(customOut), "Expected custom.erab at " + customOut);

                ProcessResult runWithExt = RunTool("era.exe", ws.Root, customOut);
                Assert.Equal(0, runWithExt.ExitCode, "era with .erab failed: " + runWithExt.StdErr);
                Assert.Equal("77\n", NormalizeLines(runWithExt.StdOut), "stdout mismatch with .erab");

                string customWithoutExt = ws.PathOf(Path.Combine(Path.Combine("nested", "dir"), "custom"));
                ProcessResult runWithoutExt = RunTool("era.exe", ws.Root, customWithoutExt);
                Assert.Equal(0, runWithoutExt.ExitCode, "era without .erab failed: " + runWithoutExt.StdErr);
                Assert.Equal("77\n", NormalizeLines(runWithoutExt.StdOut), "stdout mismatch without .erab");
            }
        }

        [Test]
        public void CompileErrors_LexSyntaxSemantic_Exit1_WithFormattedDiagnostics()
        {
            string[][] cases = new string[][]
            {
                new string[] { "unknown_char", "print 1 @ 2.\n" },
                new string[] { "unterminated_block_comment", "/* never closed\nprint 1.\n" },
                new string[] { "syntax_missing_expr", "x = .\n" },
                new string[] { "syntax_bad_function_header", "function 123.\n" },
                new string[] { "undefined_function", "print nope(1).\n" },
                new string[] { "arity_mismatch", "function f using a returns number.\n    return a.\nprint f(1, 2).\n" },
                new string[] { "void_in_assignment", "function v.\n    print 1.\nend.\nx = v().\n" },
                new string[] { "void_in_print", "function v.\n    print 1.\nend.\nprint v().\n" },
                new string[] { "return_top_level", "return 1.\n" },
                new string[] { "return_value_in_void", "function v.\n    return 1.\n" },
                new string[] { "bare_return_in_number_func", "function f returns number.\n    return.\n" },
                new string[] { "missing_return_in_braced_number_func", "function f returns number {\n    x = 1;\n}\n" },
                new string[] { "unreachable_after_return_braced", "function f returns number {\n    return 1;\n    print 2;\n}\n" },
                new string[] { "undefined_variable", "print unknownVar.\n" },
                new string[] { "self_referential_first_assign", "x = x + 1.\n" },
                new string[] { "self_referential_typed_decl", "number x = x + 1.\n" },
                new string[] { "redeclare_local_number", "number x = 1.\nnumber x = 2.\n" },
                new string[] { "param_shadows_function", "function f using f returns number.\n    return f.\n" },
                new string[] { "duplicate_function", "function f.\n    print 1.\nend.\nfunction f.\n    print 2.\nend.\n" },
                new string[] { "main_with_params", "function main using x.\n    print x.\n" }
            };

            for (int i = 0; i < cases.Length; i++)
            {
                string caseName = cases[i][0];
                string source = cases[i][1];

                using (TempWorkspace ws = new TempWorkspace())
                {
                    string fileName = caseName + ".era";
                    string eraPath = ws.WriteFile(fileName, source);
                    string erabPath = ws.PathOf(caseName + ".erab");

                    ProcessResult res = RunTool("erac.exe", ws.Root, eraPath);
                    Assert.Equal(1, res.ExitCode, caseName + ": expected exit code 1, stderr=" + res.StdErr);
                    Assert.False(File.Exists(erabPath), caseName + ": invalid compile must not produce .erab");
                    Assert.Contains(fileName, res.StdErr, caseName + ": diagnostic should include filename");
                    Assert.Contains("error:", res.StdErr.ToLowerInvariant(), caseName + ": diagnostic should include 'error:'");
                }
            }
        }

        [Test]
        public void StaleErabDeleted_OnCompileError_DefaultAndCustomOutput()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string eraPath = ws.WriteFile("prog.era", "print 1.\n");
                string erabPath = ws.PathOf("prog.erab");

                ProcessResult ok = RunTool("erac.exe", ws.Root, eraPath);
                Assert.Equal(0, ok.ExitCode, "Initial compile should succeed: " + ok.StdErr);
                Assert.True(File.Exists(erabPath), "Initial .erab should exist");

                ws.WriteFile("prog.era", "print missingVar.\n");
                ProcessResult fail = RunTool("erac.exe", ws.Root, eraPath);
                Assert.Equal(1, fail.ExitCode, "Invalid compile should exit 1");
                Assert.False(File.Exists(erabPath), "Stale default .erab must be deleted on compile error");
            }

            using (TempWorkspace ws = new TempWorkspace())
            {
                string eraPath = ws.WriteFile("prog.era", "print 1.\n");
                string customErab = ws.PathOf(Path.Combine("out", "custom.erab"));

                ProcessResult ok = RunTool("erac.exe", ws.Root, eraPath, "-o", customErab);
                Assert.Equal(0, ok.ExitCode, "Initial -o compile should succeed: " + ok.StdErr);
                Assert.True(File.Exists(customErab), "Initial custom .erab should exist");

                ws.WriteFile("prog.era", "function (\n");
                ProcessResult fail = RunTool("erac.exe", ws.Root, eraPath, "-o", customErab);
                Assert.Equal(1, fail.ExitCode, "Syntax error compile should exit 1");
                Assert.False(File.Exists(customErab), "Stale custom .erab must be deleted on compile error");
            }
        }

        [Test]
        public void RuntimeTraps_DivisionByZero_StackOverflow_And_CorruptErab()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string eraPath = ws.WriteFile("divzero.era", "a = 5\nb = a - 5\nprint 10 / b.\n");
                ProcessResult comp = RunTool("erac.exe", ws.Root, eraPath);
                Assert.Equal(0, comp.ExitCode, "divzero compile should succeed: " + comp.StdErr);

                ProcessResult run = RunTool("era.exe", ws.Root, ws.PathOf("divzero.erab"));
                Assert.Equal(1, run.ExitCode, "divzero runtime trap should exit 1");
                Assert.Contains("division by zero", run.StdErr.ToLowerInvariant(), "divzero stderr");
            }

            using (TempWorkspace ws = new TempWorkspace())
            {
                string eraPath = ws.WriteFile("recurse.era", "function spin.\n    spin.\nend.\nspin.\n");
                ProcessResult comp = RunTool("erac.exe", ws.Root, eraPath);
                Assert.Equal(0, comp.ExitCode, "recurse compile should succeed: " + comp.StdErr);

                ProcessResult run = RunTool("era.exe", ws.Root, ws.PathOf("recurse.erab"));
                Assert.Equal(1, run.ExitCode, "stack overflow runtime trap should exit 1");
                Assert.Contains("overflow", run.StdErr.ToLowerInvariant(), "stack overflow stderr");
            }

            using (TempWorkspace ws = new TempWorkspace())
            {
                string badErab = ws.PathOf("corrupt.erab");
                File.WriteAllBytes(badErab, new byte[] { 0x4E, 0x4F, 0x54, 0x45, 0x52, 0x41, 0x42, 0x00 });
                ProcessResult run = RunTool("era.exe", ws.Root, badErab);
                Assert.Equal(1, run.ExitCode, "corrupt .erab should exit 1");
                Assert.True(run.StdErr.Trim().Length > 0, "corrupt .erab should write error to stderr");
            }
        }

        [Test]
        public void Cli_InvalidArgsAndMissingFiles_Exit2()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string validEra = ws.WriteFile("ok.era", "print 1.\n");

                ProcessResult eracNoArgs = RunTool("erac.exe", ws.Root);
                Assert.Equal(2, eracNoArgs.ExitCode, "erac with 0 args should exit 2");
                Assert.True(eracNoArgs.StdErr.Trim().Length > 0, "erac 0 args stderr");

                ProcessResult eracMissing = RunTool("erac.exe", ws.Root, ws.PathOf("missing.era"));
                Assert.Equal(2, eracMissing.ExitCode, "erac missing file should exit 2");
                Assert.True(eracMissing.StdErr.Trim().Length > 0, "erac missing file stderr");

                ProcessResult eracMissingOut = RunTool("erac.exe", ws.Root, validEra, "-o");
                Assert.Equal(2, eracMissingOut.ExitCode, "erac -o without path should exit 2");

                ProcessResult eracUnknownFlag = RunTool("erac.exe", ws.Root, validEra, "--badflag");
                Assert.Equal(2, eracUnknownFlag.ExitCode, "erac unknown flag should exit 2");

                ProcessResult eraNoArgs = RunTool("era.exe", ws.Root);
                Assert.Equal(2, eraNoArgs.ExitCode, "era with 0 args should exit 2");
                Assert.True(eraNoArgs.StdErr.Trim().Length > 0, "era 0 args stderr");

                ProcessResult eraTooManyArgs = RunTool("era.exe", ws.Root, "a.erab", "b.erab");
                Assert.Equal(2, eraTooManyArgs.ExitCode, "era with 2 args should exit 2");

                ProcessResult eraMissing = RunTool("era.exe", ws.Root, ws.PathOf("does_not_exist"));
                Assert.Equal(2, eraMissing.ExitCode, "era missing file should exit 2");
                Assert.True(eraMissing.StdErr.Trim().Length > 0, "era missing file stderr");
            }
        }
    }
}
