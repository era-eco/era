using System;
using System.Collections.Generic;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;

namespace Era.M1.Tests
{
    public sealed class GuardianV2Tests
    {
        private static List<Diagnostic> Analyze(string source, string filePath)
        {
            List<Token> tokens = new Lexer(filePath, source).Tokenize();
            ProgramNode ast = new Parser(tokens).ParseProgram();
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            return GuardianAnalyzer.ApplySuppressions(resolved.Diagnostics, filePath, source);
        }

        private static bool HasCode(List<Diagnostic> diags, string code, DiagnosticSeverity severity)
        {
            for (int i = 0; i < diags.Count; i++)
            {
                if (string.Equals(diags[i].Code, code, StringComparison.Ordinal) && diags[i].Severity == severity)
                {
                    return true;
                }
            }
            return false;
        }

        [Test]
        public void GuardianV2_PossiblyNull_WarnsAndNarrowsOnNullCheck()
        {
            string bad =
                "type Box { int val = 1; }\n" +
                "Box b = null;\n" +
                "print b.val;\n";
            List<Diagnostic> badDiags = Analyze(bad, "null_bad.era");
            Assert.True(HasCode(badDiags, GuardianAnalyzer.CodePossiblyNull, DiagnosticSeverity.Warning), "Warns on possibly-null field access");

            string safe =
                "type Box { int val = 1; }\n" +
                "Box b = null;\n" +
                "if b != null {\n" +
                "    print b.val;\n" +
                "}\n";
            List<Diagnostic> safeDiags = Analyze(safe, "null_safe.era");
            Assert.False(HasCode(safeDiags, GuardianAnalyzer.CodePossiblyNull, DiagnosticSeverity.Warning), "No warning after b != null guard");
        }

        [Test]
        public void GuardianV2_PossibleDivisionByZero_WarnsAndNarrows()
        {
            string bad =
                "int d = 0;\n" +
                "int x = 10 / d;\n" +
                "print x;\n";
            List<Diagnostic> badDiags = Analyze(bad, "div0_bad.era");
            Assert.True(HasCode(badDiags, GuardianAnalyzer.CodePossibleDivisionByZero, DiagnosticSeverity.Warning), "Warns on possible division by zero variable");

            string safe =
                "int d = 0;\n" +
                "if d != 0 {\n" +
                "    int x = 10 / d;\n" +
                "    print x;\n" +
                "}\n";
            List<Diagnostic> safeDiags = Analyze(safe, "div0_safe.era");
            Assert.False(HasCode(safeDiags, GuardianAnalyzer.CodePossibleDivisionByZero, DiagnosticSeverity.Warning), "No warning after d != 0 guard");
        }

        [Test]
        public void GuardianV2_PossibleListOutOfRange_WarnsOnKnownLength()
        {
            string bad =
                "List of int nums = [1, 2, 3];\n" +
                "print nums[5];\n";
            List<Diagnostic> badDiags = Analyze(bad, "oob_bad.era");
            Assert.True(HasCode(badDiags, GuardianAnalyzer.CodePossibleListOutOfRange, DiagnosticSeverity.Warning), "Warns when literal index exceeds known list length");

            string ok =
                "List of int nums = [1, 2, 3];\n" +
                "print nums[2];\n";
            List<Diagnostic> okDiags = Analyze(ok, "oob_ok.era");
            Assert.False(HasCode(okDiags, GuardianAnalyzer.CodePossibleListOutOfRange, DiagnosticSeverity.Warning), "No warning when index is within known length");
        }

        [Test]
        public void GuardianV2_InlineSuppression_SuppressesWarningsOnly()
        {
            string suppressed =
                "int unused = 1; // guardian: ignore unused-variable intentional example\n" +
                "// guardian: ignore possible-division-by-zero demo\n" +
                "int d = 0;\n" +
                "int x = 10 / d; // guardian: ignore possible-division-by-zero demo\n" +
                "print x;\n";
            List<Diagnostic> diags = Analyze(suppressed, "suppress.era");
            Assert.False(HasCode(diags, GuardianAnalyzer.CodeUnusedVariable, DiagnosticSeverity.Warning), "Inline ignore suppresses unused-variable warning");
            Assert.False(HasCode(diags, GuardianAnalyzer.CodePossibleDivisionByZero, DiagnosticSeverity.Warning), "Ignore comment suppresses possible-division-by-zero warning");

            string errorNotSuppressed =
                "int x = 10 / 0; // guardian: ignore division-by-zero cannot silence errors\n" +
                "print x;\n";
            SemanticException errEx = Assert.Throws<SemanticException>(
                delegate() { Analyze(errorNotSuppressed, "suppress_err.era"); },
                "Errors are never suppressed by guardian: ignore");
            Assert.True(HasCode(errEx.Diagnostics, GuardianAnalyzer.CodeDivisionByZero, DiagnosticSeverity.Error), "division-by-zero error diagnostic preserved");
        }

        [Test]
        public void GuardianV2_ImportedModuleSuppression_SilencesCollectionsTraps()
        {
            string source =
                "StringMap<int> sm = new StringMap<int>();\n" +
                "sm.put(\"a\", 1);\n" +
                "print sm.get(\"a\");\n" +
                "Stack<int> st = new Stack<int>();\n" +
                "st.push(2);\n" +
                "print st.peek(), st.pop();\n" +
                "Deque<int> dq = new Deque<int>();\n" +
                "dq.addLast(3);\n" +
                "print dq.peekFirst(), dq.peekLast(), dq.removeFirst();\n" +
                "dq.addFirst(4);\n" +
                "print dq.removeLast();\n" +
                "Map<String, int> mp = new Map<String, int>();\n" +
                "mp.put(\"k\", 5);\n" +
                "print mp.get(\"k\");\n";
            string filePath = "imported_collections_check.era";
            ProgramNode ast = ModuleLoader.LoadSource(source, filePath);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            List<Diagnostic> diags = GuardianAnalyzer.ApplySuppressions(resolved.Diagnostics, filePath, source);
            Assert.Equal(0, diags.Count, "Annotated intentional traps in imported collections.era must be suppressed");

            string userBad =
                "List of int a = [];\n" +
                "print a.get(0);\n";
            List<Diagnostic> userDiags = Analyze(userBad, "user_oob_not_suppressed.era");
            Assert.True(HasCode(userDiags, GuardianAnalyzer.CodePossibleListOutOfRange, DiagnosticSeverity.Warning), "Unannotated user empty-list get(0) must still warn");
        }
    }
}
