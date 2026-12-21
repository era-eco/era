using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Era.M1.Tests
{
    public sealed class EndToEndTests
    {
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

        private static ToolResult RunTool(string exeName, string workingDir, params string[] args)
        {
            return TestToolRunner.RunTool(exeName, workingDir, args);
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

            ToolResult compileRes = RunTool("erac.exe", ws.Root, eraPath);
            Assert.Equal(0, compileRes.ExitCode, "erac failed: " + compileRes.StdErr);
            Assert.Equal(string.Empty, compileRes.StdOut, "erac stdout should be silent on success");
            Assert.True(File.Exists(erabPath), "Expected compiled file at " + erabPath);

            byte[] header = File.ReadAllBytes(erabPath);
            Assert.True(header.Length >= 32, "Expected at least 32-byte ERAB header");
            Assert.Equal((byte)'E', header[0], "ERAB magic byte 0");
            Assert.Equal((byte)'R', header[1], "ERAB magic byte 1");
            Assert.Equal((byte)'A', header[2], "ERAB magic byte 2");
            Assert.Equal((byte)'B', header[3], "ERAB magic byte 3");

            ToolResult runRes = RunTool("era.exe", ws.Root, erabPath);
            Assert.Equal(0, runRes.ExitCode, "era failed: " + runRes.StdErr);
            Assert.Equal(expectedNormalizedStdOut, NormalizeLines(runRes.StdOut), "Program stdout mismatch");
        }

        [Test]
        public void ReadableDotSyntax_AddFunction_PrintsSum()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "function add using A and B returns int.\n" +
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
                    "function mul using int a, int b returns int {\n" +
                    "    return a * b;\n" +
                    "}\n" +
                    "\n" +
                    "function sub using a, b returns int {\n" +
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
                    "print (1.0 + 2.0) * (3.0 - 4.0) / 2.0.\n" +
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
                    "print -0.0.\n" +
                    "print -1.0 * 0.0.\n" +
                    "print -42.\n" +
                    "print 5.0 / 2.0.\n" +
                    "print 1000000000000L.\n" +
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
                    "function sum3 using a, b and c returns int.\n" +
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
                    "function first using x returns int.\n" +
                    "    return second(x) + 1.\n" +
                    "\n" +
                    "function second using y returns int.\n" +
                    "    return third using y and 2.\n" +
                    "\n" +
                    "function third using a and b returns int.\n" +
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
                    "function helper using x returns int.\n" +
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
                    "function combine using a, b and c returns int {\n" +
                    "    int local = a * 100 + b * 10 + c;\n" +
                    "    local = local + 1;\n" +
                    "    return local;\n" +
                    "}\n" +
                    "\n" +
                    "function dbl using x returns int.\n" +
                    "    return x * 2.\n" +
                    "\n" +
                    "x = 1\n" +
                    "int y = x + 1\n" +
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
                    "function f using double a returns double.\n" +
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
                ToolResult defaultCompile = RunTool("erac.exe", ws.Root, txtSrc);
                Assert.Equal(0, defaultCompile.ExitCode, "erac failed on .txt source: " + defaultCompile.StdErr);
                Assert.True(File.Exists(ws.PathOf("sample.erab")), "Expected sample.erab next to sample.txt");

                string customOut = ws.PathOf(Path.Combine(Path.Combine("nested", "dir"), "custom.erab"));
                ToolResult customCompile = RunTool("erac.exe", ws.Root, txtSrc, "-o", customOut);
                Assert.Equal(0, customCompile.ExitCode, "erac -o failed: " + customCompile.StdErr);
                Assert.True(File.Exists(customOut), "Expected custom.erab at " + customOut);

                ToolResult runWithExt = RunTool("era.exe", ws.Root, customOut);
                Assert.Equal(0, runWithExt.ExitCode, "era with .erab failed: " + runWithExt.StdErr);
                Assert.Equal("77\n", NormalizeLines(runWithExt.StdOut), "stdout mismatch with .erab");

                string customWithoutExt = ws.PathOf(Path.Combine(Path.Combine("nested", "dir"), "custom"));
                ToolResult runWithoutExt = RunTool("era.exe", ws.Root, customWithoutExt);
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
                new string[] { "arity_mismatch", "function f using a returns int.\n    return a.\nprint f(1, 2).\n" },
                new string[] { "void_in_assignment", "function v.\n    print 1.\nend.\nx = v().\n" },
                new string[] { "void_in_print", "function v.\n    print 1.\nend.\nprint v().\n" },
                new string[] { "return_top_level", "return 1.\n" },
                new string[] { "return_value_in_void", "function v.\n    return 1.\n" },
                new string[] { "bare_return_in_int_func", "function f returns int.\n    return.\n" },
                new string[] { "missing_return_in_braced_int_func", "function f returns int {\n    x = 1;\n}\n" },
                new string[] { "undefined_variable", "print unknownVar.\n" },
                new string[] { "self_referential_first_assign", "x = x + 1.\n" },
                new string[] { "self_referential_typed_decl", "int x = x + 1.\n" },
                new string[] { "redeclare_local_int", "int x = 1.\nint x = 2.\n" },
                new string[] { "param_shadows_function", "function f using f returns int.\n    return f.\n" },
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

                    ToolResult res = RunTool("erac.exe", ws.Root, eraPath);
                    Assert.Equal(1, res.ExitCode, caseName + ": expected exit code 1, stderr=" + res.StdErr);
                    Assert.False(File.Exists(erabPath), caseName + ": invalid compile must not produce .erab");
                    Assert.Contains(fileName, res.StdErr, caseName + ": diagnostic should include filename");
                    Assert.Contains("error:", res.StdErr.ToLowerInvariant(), caseName + ": diagnostic should include 'error:'");
                }
            }

            // Unreachable code after return is a Guardian warning by default and an error under --strict.
            using (TempWorkspace ws = new TempWorkspace())
            {
                string fileName = "unreachable_after_return_braced.era";
                string eraPath = ws.WriteFile(fileName, "function f returns int {\n    return 1;\n    print 2;\n}\n");
                string erabPath = ws.PathOf("unreachable_after_return_braced.erab");

                ToolResult warnRes = RunTool("erac.exe", ws.Root, eraPath);
                Assert.Equal(0, warnRes.ExitCode, "unreachable_after_return_braced default compile should exit 0, stderr=" + warnRes.StdErr);
                Assert.True(File.Exists(erabPath), "unreachable_after_return_braced default compile should produce .erab");
                Assert.Contains(fileName, warnRes.StdErr, "unreachable_after_return_braced warning should include filename");
                Assert.Contains("warning:", warnRes.StdErr.ToLowerInvariant(), "unreachable_after_return_braced warning should include 'warning:'");

                ToolResult strictRes = RunTool("erac.exe", ws.Root, "--strict", eraPath);
                Assert.Equal(1, strictRes.ExitCode, "unreachable_after_return_braced --strict should exit 1, stderr=" + strictRes.StdErr);
                Assert.False(File.Exists(erabPath), "unreachable_after_return_braced --strict must delete stale .erab");
                Assert.Contains(fileName, strictRes.StdErr, "unreachable_after_return_braced --strict should include filename");
                Assert.Contains("error:", strictRes.StdErr.ToLowerInvariant(), "unreachable_after_return_braced --strict should include 'error:'");
            }
        }

        [Test]
        public void StaleErabDeleted_OnCompileError_DefaultAndCustomOutput()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string eraPath = ws.WriteFile("prog.era", "print 1.\n");
                string erabPath = ws.PathOf("prog.erab");

                ToolResult ok = RunTool("erac.exe", ws.Root, eraPath);
                Assert.Equal(0, ok.ExitCode, "Initial compile should succeed: " + ok.StdErr);
                Assert.True(File.Exists(erabPath), "Initial .erab should exist");

                ws.WriteFile("prog.era", "print missingVar.\n");
                ToolResult fail = RunTool("erac.exe", ws.Root, eraPath);
                Assert.Equal(1, fail.ExitCode, "Invalid compile should exit 1");
                Assert.False(File.Exists(erabPath), "Stale default .erab must be deleted on compile error");
            }

            using (TempWorkspace ws = new TempWorkspace())
            {
                string eraPath = ws.WriteFile("prog.era", "print 1.\n");
                string customErab = ws.PathOf(Path.Combine("out", "custom.erab"));

                ToolResult ok = RunTool("erac.exe", ws.Root, eraPath, "-o", customErab);
                Assert.Equal(0, ok.ExitCode, "Initial -o compile should succeed: " + ok.StdErr);
                Assert.True(File.Exists(customErab), "Initial custom .erab should exist");

                ws.WriteFile("prog.era", "function (\n");
                ToolResult fail = RunTool("erac.exe", ws.Root, eraPath, "-o", customErab);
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
                ToolResult comp = RunTool("erac.exe", ws.Root, eraPath);
                Assert.Equal(0, comp.ExitCode, "divzero compile should succeed: " + comp.StdErr);

                ToolResult run = RunTool("era.exe", ws.Root, ws.PathOf("divzero.erab"));
                Assert.Equal(1, run.ExitCode, "divzero runtime trap should exit 1");
                Assert.Contains("era: runtime error in ", run.StdErr, "divzero readable header");
                Assert.Contains("divzero.era:3", run.StdErr, "divzero file and line");
                Assert.Contains("print 10 / b.", run.StdErr, "divzero source line");
                Assert.Contains("Division by zero (10 / 0).", run.StdErr, "divzero message with values");
                Assert.Contains("Call stack:", run.StdErr, "divzero call stack");
                Assert.Contains("Hint:", run.StdErr, "divzero hint");
            }

            using (TempWorkspace ws = new TempWorkspace())
            {
                string eraPath = ws.WriteFile("recurse.era", "function spin.\n    spin.\nend.\nspin.\n");
                ToolResult comp = RunTool("erac.exe", ws.Root, eraPath);
                Assert.Equal(0, comp.ExitCode, "recurse compile should succeed: " + comp.StdErr);

                ToolResult run = RunTool("era.exe", ws.Root, ws.PathOf("recurse.erab"));
                Assert.Equal(1, run.ExitCode, "stack overflow runtime trap should exit 1");
                Assert.Contains("era: runtime error in ", run.StdErr, "stack overflow readable header");
                Assert.Contains("recurse.era:2", run.StdErr, "stack overflow file and line");
                Assert.Contains("spin.", run.StdErr, "stack overflow source line");
                Assert.Contains("Call stack overflow", run.StdErr, "stack overflow message");
                Assert.Contains("Call stack:", run.StdErr, "stack overflow call stack");
                Assert.Contains("more frames", run.StdErr, "stack overflow collapsed frames");
                Assert.Contains("Hint:", run.StdErr, "stack overflow hint");
            }

            using (TempWorkspace ws = new TempWorkspace())
            {
                string badErab = ws.PathOf("corrupt.erab");
                File.WriteAllBytes(badErab, new byte[] { 0x4E, 0x4F, 0x54, 0x45, 0x52, 0x41, 0x42, 0x00 });
                ToolResult run = RunTool("era.exe", ws.Root, badErab);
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

                ToolResult eracNoArgs = RunTool("erac.exe", ws.Root);
                Assert.Equal(2, eracNoArgs.ExitCode, "erac with 0 args should exit 2");
                Assert.True(eracNoArgs.StdErr.Trim().Length > 0, "erac 0 args stderr");

                ToolResult eracMissing = RunTool("erac.exe", ws.Root, ws.PathOf("missing.era"));
                Assert.Equal(2, eracMissing.ExitCode, "erac missing file should exit 2");
                Assert.True(eracMissing.StdErr.Trim().Length > 0, "erac missing file stderr");

                ToolResult eracMissingOut = RunTool("erac.exe", ws.Root, validEra, "-o");
                Assert.Equal(2, eracMissingOut.ExitCode, "erac -o without path should exit 2");

                ToolResult eracUnknownFlag = RunTool("erac.exe", ws.Root, validEra, "--badflag");
                Assert.Equal(2, eracUnknownFlag.ExitCode, "erac unknown flag should exit 2");

                ToolResult eraNoArgs = RunTool("era.exe", ws.Root);
                Assert.Equal(2, eraNoArgs.ExitCode, "era with 0 args should exit 2");
                Assert.True(eraNoArgs.StdErr.Trim().Length > 0, "era 0 args stderr");

                ToolResult eraTooManyArgs = RunTool("era.exe", ws.Root, "a.erab", "b.erab");
                Assert.Equal(2, eraTooManyArgs.ExitCode, "era with 2 args should exit 2");

                ToolResult eraMissing = RunTool("era.exe", ws.Root, ws.PathOf("does_not_exist"));
                Assert.Equal(2, eraMissing.ExitCode, "era missing file should exit 2");
                Assert.True(eraMissing.StdErr.Trim().Length > 0, "era missing file stderr");
            }
        }

        [Test]
        public void Cli_EraMaxSteps_ValidOverride_ExceededTrap_And_InvalidFlags()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            Assert.True(Directory.Exists(Path.Combine(repoRoot, "stdlib")), "Repo root should contain stdlib");

            using (TempWorkspace ws = new TempWorkspace())
            {
                string smallSrc = ws.WriteFile(
                    "small.era",
                    "int s = 0;\nloop int i = 0; i < 10; i++ {\n    s = s + i;\n}\nprint s;\n");
                ToolResult compSmall = TestToolRunner.RunTool("erac", ws.Root, smallSrc);
                Assert.Equal(0, compSmall.ExitCode, "small compile should succeed: " + compSmall.StdErr);
                string smallErab = ws.PathOf("small.erab");

                ToolResult okSpace = TestToolRunner.RunTool("era", ws.Root, "--max-steps", "5000", smallErab);
                Assert.Equal(0, okSpace.ExitCode, "era --max-steps 5000 failed: " + okSpace.StdErr);
                Assert.Equal("45\n", NormalizeLines(okSpace.StdOut), "era --max-steps 5000 stdout");

                ToolResult okEquals = TestToolRunner.RunTool("era", ws.Root, "--max-steps=5000", smallErab);
                Assert.Equal(0, okEquals.ExitCode, "era --max-steps=5000 failed: " + okEquals.StdErr);
                Assert.Equal("45\n", NormalizeLines(okEquals.StdOut), "era --max-steps=5000 stdout");

                string spinSrc = ws.WriteFile("spin.era", "loop true {\n}\n");
                ToolResult compSpin = TestToolRunner.RunTool("erac", ws.Root, spinSrc);
                Assert.Equal(0, compSpin.ExitCode, "spin compile should succeed: " + compSpin.StdErr);
                string spinErab = ws.PathOf("spin.erab");

                ToolResult exceeded = TestToolRunner.RunTool("era", ws.Root, "--max-steps", "20", spinErab);
                Assert.Equal(1, exceeded.ExitCode, "exceeded --max-steps should exit 1");
                Assert.Contains("step limit", exceeded.StdErr.ToLowerInvariant(), "exceeded step limit stderr");

                ToolResult exceededProfile = TestToolRunner.RunTool("era", ws.Root, "--profile", "--max-steps=25", spinErab);
                Assert.Equal(1, exceededProfile.ExitCode, "exceeded --max-steps=25 with --profile should exit 1");
                Assert.Contains("step limit", exceededProfile.StdErr.ToLowerInvariant(), "exceeded step limit with profile stderr");
                Assert.Contains("[era profile] steps=", exceededProfile.StdErr, "--profile should still print summary on trap");

                ToolResult missingVal = TestToolRunner.RunTool("era", ws.Root, "--max-steps");
                Assert.Equal(2, missingVal.ExitCode, "missing --max-steps value should exit 2");
                Assert.Contains("Usage: era [--profile] [--max-steps <N>] <file>", missingVal.StdErr, "usage on missing --max-steps value");

                ToolResult zeroVal = TestToolRunner.RunTool("era", ws.Root, "--max-steps", "0", smallErab);
                Assert.Equal(2, zeroVal.ExitCode, "--max-steps 0 should exit 2");

                ToolResult negVal = TestToolRunner.RunTool("era", ws.Root, "--max-steps", "-5", smallErab);
                Assert.Equal(2, negVal.ExitCode, "--max-steps -5 should exit 2");

                ToolResult nonIntVal = TestToolRunner.RunTool("era", ws.Root, "--max-steps", "abc", smallErab);
                Assert.Equal(2, nonIntVal.ExitCode, "--max-steps abc should exit 2");

                ToolResult eqZeroVal = TestToolRunner.RunTool("era", ws.Root, "--max-steps=0", smallErab);
                Assert.Equal(2, eqZeroVal.ExitCode, "--max-steps=0 should exit 2");

                ToolResult eqEmptyVal = TestToolRunner.RunTool("era", ws.Root, "--max-steps=", smallErab);
                Assert.Equal(2, eqEmptyVal.ExitCode, "--max-steps= should exit 2");

                ToolResult dupMaxSteps = TestToolRunner.RunTool("era", ws.Root, "--max-steps", "10", "--max-steps", "20", smallErab);
                Assert.Equal(2, dupMaxSteps.ExitCode, "duplicate --max-steps should exit 2");

                ToolResult dupProfile = TestToolRunner.RunTool("era", ws.Root, "--profile", "--profile", smallErab);
                Assert.Equal(2, dupProfile.ExitCode, "duplicate --profile should exit 2");
            }
        }
    }
}
