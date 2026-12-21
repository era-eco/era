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
    public sealed class GuardianTests
    {
        private sealed class TempWorkspace : IDisposable
        {
            public readonly string Root;

            public TempWorkspace()
            {
                Root = Path.Combine(
                    Path.GetTempPath(),
                    "era_guardian_tests_" + Guid.NewGuid().ToString("N"));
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
                }
            }
        }

        private static ResolvedProgram Analyze(string source, string fileName)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, fileName);
            return SemanticAnalyzer.Analyze(ast);
        }

        private static ResolvedProgram Analyze(string source)
        {
            return Analyze(source, "guardian_test.era");
        }

        private static string RunResolved(ResolvedProgram resolved)
        {
            ErabModule mod = BytecodeEmitter.Emit(resolved);
            byte[] raw = ErabWriter.Serialize(mod);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);

            var sw = new StringWriter();
            var vm = new VirtualMachine(loaded, sw);
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        private static List<Diagnostic> WarningsWithCode(List<Diagnostic> diagnostics, string code)
        {
            var result = new List<Diagnostic>();
            for (int i = 0; i < diagnostics.Count; i++)
            {
                Diagnostic d = diagnostics[i];
                if (d.Severity == DiagnosticSeverity.Warning &&
                    string.Equals(d.Code, code, StringComparison.Ordinal))
                {
                    result.Add(d);
                }
            }
            return result;
        }

        private static SemanticException ExpectGuardianError(string source, string expectedCode, string expectedFragment, string caseName)
        {
            SemanticException ex = Assert.Throws<SemanticException>(
                delegate() { Analyze(source); },
                caseName + " should throw SemanticException");
            Assert.NotNull(ex.Diagnostic, caseName + " diagnostic");
            Assert.Equal(DiagnosticSeverity.Error, ex.Diagnostic.Severity, caseName + " severity");
            Assert.Equal(expectedCode, ex.Diagnostic.Code, caseName + " code");
            Assert.Contains(expectedFragment, ex.Diagnostic.Message, caseName + " message");
            Assert.True(!string.IsNullOrEmpty(ex.Diagnostic.Hint), caseName + " hint should be present");
            return ex;
        }

        [Test]
        public void UnreachableCode_TriggersWarningAfterReturnBreakContinueThrow_AndQuietWhenReachable()
        {
            string afterReturn =
                "function f returns int {\n" +
                "    return 42;\n" +
                "    print 99;\n" +
                "}\n" +
                "print f();\n";
            ResolvedProgram rRet = Analyze(afterReturn);
            List<Diagnostic> retWarns = WarningsWithCode(rRet.Diagnostics, GuardianAnalyzer.CodeUnreachableCode);
            Assert.Equal(1, retWarns.Count, "unreachable after return count");
            Assert.Equal(3, retWarns[0].Span.Line, "unreachable after return line");
            Assert.Contains("return", retWarns[0].Message, "unreachable after return message");
            Assert.Equal("42\n", RunResolved(rRet), "program with unreachable code still runs");

            string afterBreak =
                "loop int i = 0; i < 3; i++ {\n" +
                "    break;\n" +
                "    print i;\n" +
                "}\n";
            ResolvedProgram rBreak = Analyze(afterBreak);
            List<Diagnostic> breakWarns = WarningsWithCode(rBreak.Diagnostics, GuardianAnalyzer.CodeUnreachableCode);
            Assert.Equal(1, breakWarns.Count, "unreachable after break count");
            Assert.Contains("break", breakWarns[0].Message, "unreachable after break message");
            Assert.Equal(string.Empty, RunResolved(rBreak), "program with unreachable after break runs");

            string afterContinue =
                "int hits = 0;\n" +
                "loop int i = 0; i < 3; i++ {\n" +
                "    continue;\n" +
                "    hits++;\n" +
                "}\n" +
                "print hits;\n";
            ResolvedProgram rCont = Analyze(afterContinue);
            List<Diagnostic> contWarns = WarningsWithCode(rCont.Diagnostics, GuardianAnalyzer.CodeUnreachableCode);
            Assert.Equal(1, contWarns.Count, "unreachable after continue count");
            Assert.Contains("continue", contWarns[0].Message, "unreachable after continue message");
            Assert.Equal("0\n", RunResolved(rCont), "program with unreachable after continue runs");

            string afterThrow =
                "function boom {\n" +
                "    throw \"stop\";\n" +
                "    print \"never\";\n" +
                "}\n";
            ResolvedProgram rThrow = Analyze(afterThrow);
            List<Diagnostic> throwWarns = WarningsWithCode(rThrow.Diagnostics, GuardianAnalyzer.CodeUnreachableCode);
            Assert.Equal(1, throwWarns.Count, "unreachable after throw count");
            Assert.Contains("throw", throwWarns[0].Message, "unreachable after throw message");

            string afterBothBranches =
                "function pick using bool flag returns int {\n" +
                "    if flag {\n" +
                "        return 1;\n" +
                "    } else {\n" +
                "        return 2;\n" +
                "    }\n" +
                "    print 3;\n" +
                "}\n" +
                "print pick(true);\n";
            ResolvedProgram rBranches = Analyze(afterBothBranches);
            List<Diagnostic> branchWarns = WarningsWithCode(rBranches.Diagnostics, GuardianAnalyzer.CodeUnreachableCode);
            Assert.Equal(1, branchWarns.Count, "unreachable after terminating if/else count");
            Assert.Equal("1\n", RunResolved(rBranches), "program with unreachable after if/else runs");

            string clean =
                "function classify using int n returns int {\n" +
                "    if n < 0 {\n" +
                "        return -1;\n" +
                "    }\n" +
                "    int total = 0;\n" +
                "    loop int i = 0; i < n; i++ {\n" +
                "        if i == 1 {\n" +
                "            continue;\n" +
                "        }\n" +
                "        if i == 4 {\n" +
                "            break;\n" +
                "        }\n" +
                "        total = total + i;\n" +
                "    }\n" +
                "    try {\n" +
                "        if total < 0 {\n" +
                "            throw \"bad\";\n" +
                "        }\n" +
                "    } catch Error as e {\n" +
                "        print e.message;\n" +
                "    }\n" +
                "    return total;\n" +
                "}\n" +
                "print classify(6);\n";
            ResolvedProgram rClean = Analyze(clean);
            Assert.Equal(0, rClean.Diagnostics.Count, "reachable control flow produces zero diagnostics");
            Assert.Equal("5\n", RunResolved(rClean), "clean control flow runs");
        }

        [Test]
        public void InfiniteLoop_TriggersWarningWithoutExit_AndQuietWithExitOrVariableCondition()
        {
            ResolvedProgram rWhileTrue = Analyze("while true {\n    print 1;\n}\n");
            List<Diagnostic> w1 = WarningsWithCode(rWhileTrue.Diagnostics, GuardianAnalyzer.CodeInfiniteLoop);
            Assert.Equal(1, w1.Count, "while true without exit warns");
            Assert.Equal(1, w1[0].Span.Line, "while true warning line");

            ResolvedProgram rLoopWhileTrue = Analyze("loop while true {\n    continue;\n}\n");
            Assert.Equal(1, WarningsWithCode(rLoopWhileTrue.Diagnostics, GuardianAnalyzer.CodeInfiniteLoop).Count, "loop while true with only continue warns");

            ResolvedProgram rLoopTrue = Analyze("loop true {\n}\n");
            Assert.Equal(1, WarningsWithCode(rLoopTrue.Diagnostics, GuardianAnalyzer.CodeInfiniteLoop).Count, "empty loop true warns");

            ResolvedProgram rForTrue = Analyze("for int i = 0; true; i++ {\n    print i;\n}\n");
            Assert.Equal(1, WarningsWithCode(rForTrue.Diagnostics, GuardianAnalyzer.CodeInfiniteLoop).Count, "for with literal true warns");

            // Break inside an inner loop does NOT exit the outer while true.
            string nestedBreak =
                "while true {\n" +
                "    loop i from 0 to 3 {\n" +
                "        if i == 1 {\n" +
                "            break;\n" +
                "        }\n" +
                "    }\n" +
                "}\n";
            ResolvedProgram rNested = Analyze(nestedBreak);
            Assert.Equal(1, WarningsWithCode(rNested.Diagnostics, GuardianAnalyzer.CodeInfiniteLoop).Count, "inner break does not exit outer while true");

            // Quiet cases: break, return, throw, return from inner loop, non-literal condition.
            string quietLoops =
                "function check using int limit returns int {\n" +
                "    int x = 0;\n" +
                "    while true {\n" +
                "        x++;\n" +
                "        if x >= limit {\n" +
                "            break;\n" +
                "        }\n" +
                "    }\n" +
                "    loop while true {\n" +
                "        if x > 0 {\n" +
                "            return x;\n" +
                "        }\n" +
                "        throw \"unexpected\";\n" +
                "    }\n" +
                "    return 0;\n" +
                "}\n" +
                "function innerReturn returns int {\n" +
                "    while true {\n" +
                "        loop i from 0 to 2 {\n" +
                "            if i == 1 {\n" +
                "                return i;\n" +
                "            }\n" +
                "        }\n" +
                "    }\n" +
                "    return 0;\n" +
                "}\n" +
                "bool keepGoing = true;\n" +
                "while keepGoing {\n" +
                "    keepGoing = false;\n" +
                "}\n" +
                "print check(3), innerReturn();\n";
            ResolvedProgram rQuiet = Analyze(quietLoops);
            Assert.Equal(0, rQuiet.Diagnostics.Count, "loops with exit or variable condition stay quiet");
            Assert.Equal("3 1\n", RunResolved(rQuiet), "quiet loops run cleanly");
        }

        [Test]
        public void UnusedLocalVariable_TriggersWarningWhenNeverRead_AndQuietWhenUsedOrCaptured()
        {
            string unusedSrc =
                "function f returns int {\n" +
                "    int dead = 10;\n" +
                "    int reassigned = 1;\n" +
                "    reassigned = 2;\n" +
                "    return 5;\n" +
                "}\n" +
                "int topUnused = 99;\n" +
                "print f();\n";
            ResolvedProgram rUnused = Analyze(unusedSrc);
            List<Diagnostic> warns = WarningsWithCode(rUnused.Diagnostics, GuardianAnalyzer.CodeUnusedVariable);
            Assert.Equal(3, warns.Count, "three unused local variables reported");
            Assert.Contains("'dead'", warns[0].Message, "first unused var");
            Assert.Contains("'reassigned'", warns[1].Message, "second unused var");
            Assert.Contains("'topUnused'", warns[2].Message, "third unused var");

            // Shadowing: inner x is read, outer x is never read.
            string shadowSrc =
                "function shadow using bool flag {\n" +
                "    int x = 1;\n" +
                "    if flag {\n" +
                "        int x = 2;\n" +
                "        print x;\n" +
                "    }\n" +
                "}\n" +
                "shadow(true);\n";
            ResolvedProgram rShadow = Analyze(shadowSrc);
            List<Diagnostic> shadowWarns = WarningsWithCode(rShadow.Diagnostics, GuardianAnalyzer.CodeUnusedVariable);
            Assert.Equal(1, shadowWarns.Count, "outer shadowed unused local reported");
            Assert.Equal(2, shadowWarns[0].Span.Line, "outer x line");

            // Quiet cases: read local, lambda capture, list/object mutation, unused parameter, loop temps, discard '_'.
            string quietSrc =
                "type Box {\n" +
                "    int value;\n" +
                "}\n" +
                "function ignoreParam using int unusedParam returns int {\n" +
                "    int baseVal = 10;\n" +
                "    (int) -> int adder = (n) => n + baseVal;\n" +
                "    Box b = new Box();\n" +
                "    b.value = adder(5);\n" +
                "    List<int> items = new List<int>();\n" +
                "    items.add(b.value);\n" +
                "    int sum = 0;\n" +
                "    loop each item in items {\n" +
                "        sum = sum + item;\n" +
                "    }\n" +
                "    int limit = 2;\n" +
                "    loop i from 0 until limit {\n" +
                "        sum = sum + i;\n" +
                "    }\n" +
                "    int _ = 123;\n" +
                "    return sum;\n" +
                "}\n" +
                "print ignoreParam(7);\n";
            ResolvedProgram rQuiet = Analyze(quietSrc);
            Assert.Equal(0, rQuiet.Diagnostics.Count, "all read/captured/param/discard locals stay quiet");
            Assert.Equal("16\n", RunResolved(rQuiet), "quiet variable program runs");
        }

        [Test]
        public void DivisionAndModuloByLiteralZero_TriggersError_AndQuietOnNonZeroOrVariableOrDeadShortCircuit()
        {
            ExpectGuardianError("print 10 / 0;\n", GuardianAnalyzer.CodeDivisionByZero, "Division by zero", "int div 0");
            ExpectGuardianError("print 10 % 0;\n", GuardianAnalyzer.CodeDivisionByZero, "Modulo by zero", "int mod 0");
            ExpectGuardianError("print 10L / 0L;\n", GuardianAnalyzer.CodeDivisionByZero, "Division by zero", "long div 0L");
            ExpectGuardianError("print 10L / 0;\n", GuardianAnalyzer.CodeDivisionByZero, "Division by zero", "long div widened 0");
            ExpectGuardianError("print 10.0 / 0.0;\n", GuardianAnalyzer.CodeDivisionByZero, "Division by zero", "double div 0.0");
            ExpectGuardianError("print 10.0 / 0;\n", GuardianAnalyzer.CodeDivisionByZero, "Division by zero", "double div widened 0");
            ExpectGuardianError("print 10.0f / 0.0f;\n", GuardianAnalyzer.CodeDivisionByZero, "Division by zero", "float div 0.0f");
            ExpectGuardianError("print 10 / -0;\n", GuardianAnalyzer.CodeDivisionByZero, "Division by zero", "int div -0");

            string quietSrc =
                "int a = 10 / 2;\n" +
                "int b = 10 % 3;\n" +
                "bool c = false && (10 / 0 == 1);\n" +
                "bool d = true || (10 % 0 == 0);\n" +
                "function safeDiv using int x and int y returns int {\n" +
                "    if y == 0 {\n" +
                "        return 0;\n" +
                "    }\n" +
                "    return x / y;\n" +
                "}\n" +
                "int zeroVar = 0;\n" +
                "print a, b, c, d, safeDiv(10, zeroVar);\n";
            ResolvedProgram rQuiet = Analyze(quietSrc);
            Assert.Equal(0, rQuiet.Diagnostics.Count, "non-zero, variable divisor, and dead short-circuit stay quiet");
            Assert.Equal("5 1 false true 0\n", RunResolved(rQuiet), "quiet division program runs");
        }

        [Test]
        public void ListGetNegativeLiteral_TriggersError_AndQuietOnNonNegativeOrVariable()
        {
            string negCall =
                "List<String> names = [\"Ada\", \"Grace\"];\n" +
                "print names.get(-1);\n";
            ExpectGuardianError(negCall, GuardianAnalyzer.CodeNegativeListIndex, "-1", "list.get(-1)");

            string negUsing =
                "List<String> names = [\"Ada\", \"Grace\"];\n" +
                "print names.get using -3;\n";
            ExpectGuardianError(negUsing, GuardianAnalyzer.CodeNegativeListIndex, "-3", "list.get using -3");

            string negBracket =
                "List<int> nums = [10, 20];\n" +
                "print nums[-2];\n";
            ExpectGuardianError(negBracket, GuardianAnalyzer.CodeNegativeListIndex, "-2", "nums[-2]");

            string quietSrc =
                "List<String> names = [\"Ada\", \"Grace\"];\n" +
                "int idx = 1;\n" +
                "print names.get(0), names.get(-0), names[idx];\n";
            ResolvedProgram rQuiet = Analyze(quietSrc);
            Assert.Equal(0, rQuiet.Diagnostics.Count, "non-negative literals and variable indices stay quiet");
            Assert.Equal("Ada Ada Grace\n", RunResolved(rQuiet), "quiet list get program runs");
        }

        [Test]
        public void GuardianFormatter_IncludesFileLineColLevelSentenceSourceLineAndHint()
        {
            string src =
                "function main {\n" +
                "    int unused = 5;\n" +
                "    print 1;\n" +
                "}\n";
            ResolvedProgram resolved = Analyze(src, "Main.era");
            Assert.Equal(1, resolved.Diagnostics.Count, "expected one warning");

            string formattedWarn = GuardianFormatter.Format(resolved.Diagnostics[0], "Main.era", src, DiagnosticSeverity.Warning);
            string normWarn = formattedWarn.Replace("\r\n", "\n");
            Assert.Contains("Main.era:2:5  warning: Local variable 'unused' is never read.\n", normWarn, "header line");
            Assert.Contains("    2 |      int unused = 5;\n", normWarn, "source line");
            Assert.Contains("Remove 'unused'", normWarn, "hint text");

            string formattedStrict = GuardianFormatter.Format(resolved.Diagnostics[0], "Main.era", src, DiagnosticSeverity.Error);
            Assert.Contains("Main.era:2:5  error: Local variable 'unused' is never read.", formattedStrict.Replace("\r\n", "\n"), "strict promotion header");
        }

        [Test]
        public void Cli_EracWarningsSucceed_StrictFails_AndCheckWritesNoOutput()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                // 1. Warning-only file: default erac prints warning and succeeds; --strict fails; --check writes no output.
                string warnPath = ws.WriteFile(
                    "warn_sample.era",
                    "int unused = 42;\nprint 7;\n");
                string warnErab = ws.PathOf("warn_sample.erab");

                ToolResult checkWarn = TestToolRunner.RunTool("erac", ws.Root, "--check", warnPath);
                Assert.Equal(0, checkWarn.ExitCode, "erac --check on warning file should exit 0. StdErr: " + checkWarn.StdErr);
                Assert.False(File.Exists(warnErab), "erac --check must not write .erab");
                Assert.Contains("warn_sample.era:1:1  warning:", checkWarn.StdErr, "--check warning header");
                Assert.Contains("1 |  int unused = 42;", checkWarn.StdErr, "--check source line");
                Assert.Contains("Remove 'unused'", checkWarn.StdErr, "--check hint");

                ToolResult checkStrictWarn = TestToolRunner.RunTool("erac", ws.Root, "--check", "--strict", warnPath);
                Assert.Equal(1, checkStrictWarn.ExitCode, "erac --check --strict on warning file should exit 1");
                Assert.False(File.Exists(warnErab), "erac --check --strict must not write .erab");
                Assert.Contains("warn_sample.era:1:1  error:", checkStrictWarn.StdErr, "--check --strict promoted header");

                ToolResult compileWarn = TestToolRunner.RunTool("erac", ws.Root, warnPath);
                Assert.Equal(0, compileWarn.ExitCode, "erac on warning file should exit 0. StdErr: " + compileWarn.StdErr);
                Assert.True(File.Exists(warnErab), "erac on warning file should write .erab");
                Assert.Contains("warn_sample.era:1:1  warning:", compileWarn.StdErr, "erac warning header");

                ToolResult runWarn = TestToolRunner.RunTool("era", ws.Root, warnErab);
                Assert.Equal(0, runWarn.ExitCode, "compiled warning .erab should run cleanly: " + runWarn.StdErr);
                Assert.Equal("7\n", runWarn.StdOut.Replace("\r\n", "\n"), "compiled warning .erab stdout");

                // --check --strict must NOT delete an already-existing .erab file!
                ToolResult checkDoesNotDelete = TestToolRunner.RunTool("erac", ws.Root, "--strict", "--check", warnPath);
                Assert.Equal(1, checkDoesNotDelete.ExitCode, "erac --strict --check should exit 1");
                Assert.True(File.Exists(warnErab), "erac --check must not delete existing .erab");

                // --strict without --check must fail and delete stale .erab.
                ToolResult strictWarn = TestToolRunner.RunTool("erac", ws.Root, "--strict", warnPath);
                Assert.Equal(1, strictWarn.ExitCode, "erac --strict on warning file should exit 1");
                Assert.False(File.Exists(warnErab), "erac --strict must delete stale .erab");
                Assert.Contains("warn_sample.era:1:1  error:", strictWarn.StdErr, "erac --strict error header");

                // 2. Clean file: --check exits 0 with no .erab; --strict exits 0 and writes .erab.
                string cleanPath = ws.WriteFile(
                    "clean_sample.era",
                    "int value = 21;\nprint value * 2;\n");
                string cleanErab = ws.PathOf("clean_sample.erab");

                ToolResult checkClean = TestToolRunner.RunTool("erac", ws.Root, "--check", cleanPath);
                Assert.Equal(0, checkClean.ExitCode, "erac --check clean file should exit 0. StdErr: " + checkClean.StdErr);
                Assert.False(File.Exists(cleanErab), "erac --check clean must not write .erab");
                Assert.Equal(string.Empty, checkClean.StdErr.Trim(), "clean file should produce no stderr");

                ToolResult strictClean = TestToolRunner.RunTool("erac", ws.Root, "--strict", cleanPath);
                Assert.Equal(0, strictClean.ExitCode, "erac --strict clean file should exit 0. StdErr: " + strictClean.StdErr);
                Assert.True(File.Exists(cleanErab), "erac --strict clean should write .erab");

                // 3. Guardian error files (div by 0 and negative list index): exit 1 with formatted decision output.
                string div0Path = ws.WriteFile("div0_sample.era", "print 10 / 0;\n");
                ToolResult div0Res = TestToolRunner.RunTool("erac", ws.Root, div0Path);
                Assert.Equal(1, div0Res.ExitCode, "erac div by 0 should exit 1");
                Assert.False(File.Exists(ws.PathOf("div0_sample.erab")), "div by 0 must not write .erab");
                Assert.Contains("div0_sample.era:1:", div0Res.StdErr, "div0 location");
                Assert.Contains("error: Division by zero", div0Res.StdErr, "div0 message");
                Assert.Contains("1 |  print 10 / 0;", div0Res.StdErr, "div0 source line");
                Assert.Contains("divisor", div0Res.StdErr, "div0 hint");

                string negIdxPath = ws.WriteFile(
                    "neg_idx_sample.era",
                    "List<String> names = [\"Ada\"];\nprint names.get(-1);\n");
                ToolResult negIdxRes = TestToolRunner.RunTool("erac", ws.Root, negIdxPath);
                Assert.Equal(1, negIdxRes.ExitCode, "erac negative list index should exit 1");
                Assert.False(File.Exists(ws.PathOf("neg_idx_sample.erab")), "negative list index must not write .erab");
                Assert.Contains("neg_idx_sample.era:2:", negIdxRes.StdErr, "neg index location");
                Assert.Contains("error: List index -1 on 'names'", negIdxRes.StdErr, "neg index message");
                Assert.Contains("2 |  print names.get(-1);", negIdxRes.StdErr, "neg index source line");
                Assert.Contains("Positions in a list start at 0.", negIdxRes.StdErr, "neg index hint");

                // 4. Invalid CLI flag combinations and help text.
                ToolResult checkWithOut = TestToolRunner.RunTool("erac", ws.Root, "--check", cleanPath, "-o", cleanErab);
                Assert.Equal(2, checkWithOut.ExitCode, "erac --check with -o should exit 2");

                ToolResult dupStrict = TestToolRunner.RunTool("erac", ws.Root, "--strict", "--strict", cleanPath);
                Assert.Equal(2, dupStrict.ExitCode, "duplicate --strict should exit 2");

                ToolResult dupCheck = TestToolRunner.RunTool("erac", ws.Root, "--check", "--check", cleanPath);
                Assert.Equal(2, dupCheck.ExitCode, "duplicate --check should exit 2");

                ToolResult helpRes = TestToolRunner.RunTool("erac", ws.Root, "--help");
                Assert.Equal(0, helpRes.ExitCode, "erac --help should exit 0");
                Assert.Contains("--check", helpRes.StdOut, "erac --help mentions --check");
                Assert.Contains("--strict", helpRes.StdOut, "erac --help mentions --strict");
            }
        }
    }
}
