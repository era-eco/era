using System;
using System.Collections.Generic;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;

namespace Era.M1.Tests
{
    public sealed class SemaTests
    {
        private static ResolvedProgram AnalyzeSource(string source)
        {
            Lexer lexer = new Lexer("sema.era", source);
            List<Token> tokens = lexer.Tokenize();
            Parser parser = new Parser(tokens);
            ProgramNode program = parser.ParseProgram();
            return SemanticAnalyzer.Analyze(program);
        }

        private static void ExpectSemanticError(string source, string caseName)
        {
            SemanticException ex = Assert.Throws<SemanticException>(
                delegate() { AnalyzeSource(source); },
                caseName + " should throw SemanticException");
            Assert.NotNull(ex.Diagnostic, caseName + " diagnostic");
            Assert.Contains("semantic error:", ex.Diagnostic.ToString(), caseName + " diagnostic format");
        }

        [Test]
        public void ForwardReferences_And_MutualRecursion_Pass1()
        {
            string src =
                "function a using x returns int.\n" +
                "    return b(x) + 1.\n" +
                "function b using y returns int.\n" +
                "    return a(y - 1).\n" +
                "print a(5).\n";

            ResolvedProgram resolved = AnalyzeSource(src);
            Assert.Equal(3, resolved.Functions.Count, "2 functions + synthesized entry");
            Assert.Equal(2, resolved.EntryFuncIndex, "Synthesized entry index");
            Assert.True(resolved.Functions[2].IsSynthesizedEntry, "IsSynthesizedEntry");
            Assert.Equal(string.Empty, resolved.Functions[2].Name, "Synthesized entry name");
        }

        [Test]
        public void Locals_ImplicitAndExplicit_RhsAnalyzedBeforeLhs()
        {
            string valid =
                "x = 10.\n" +
                "int y = x + 5.\n" +
                "x = x + y.\n";
            ResolvedProgram ok = AnalyzeSource(valid);
            ResolvedFunction entry = ok.Functions[ok.EntryFuncIndex];
            Assert.Equal(2, entry.LocalCount, "2 local slots (x, y)");

            ExpectSemanticError("x = x + 1.", "self-referential implicit assign");
            ExpectSemanticError("int x = x + 1.", "self-referential typed decl");
            ExpectSemanticError("int x = 1. int x = 2.", "duplicate typed decl");
        }

        [Test]
        public void ShadowingFunctions_Rejected_EvenForwardDeclared()
        {
            ExpectSemanticError(
                "function helper using x returns int. return x.\n" +
                "helper = 5.",
                "local shadows earlier function");

            ExpectSemanticError(
                "foo = 5.\n" +
                "function foo returns int. return 1.",
                "local shadows forward function");

            ExpectSemanticError(
                "function f using g returns int. return g.\n" +
                "function g returns int. return 2.",
                "param shadows forward function");

            ExpectSemanticError(
                "function f returns int. return 1.\n" +
                "x = f.",
                "function used as value");
        }

        [Test]
        public void VoidInValuePosition_And_ArityAndUndefinedChecks()
        {
            ExpectSemanticError("function v. print 1.\nend.\nx = v().", "void in assign");
            ExpectSemanticError("function v. print 1.\nend.\nprint v().", "void in print");
            ExpectSemanticError("function v. print 1.\nend.\nx = 1 + v().", "void in binary expr");
            ExpectSemanticError("function v. print 1.\nend.\nx = -v().", "void in unary expr");
            ExpectSemanticError("function v. print 1.\nend.\nfunction f using a returns int. return a.\nprint f(v()).", "void as call arg");
            ExpectSemanticError("function v. print 1.\nend.\nfunction f returns int. return v().", "void in return");

            ExpectSemanticError("print nope(1).", "undefined function");
            ExpectSemanticError("print undefVar.", "undefined variable");
            ExpectSemanticError("function f using a returns int. return a.\nprint f(1, 2).", "arity mismatch");
        }

        [Test]
        public void ReturnRules_And_UnreachableStatements()
        {
            ExpectSemanticError("return 1.", "top-level return with value");
            ExpectSemanticError("return.", "top-level bare return");
            ExpectSemanticError("function v. return 1.", "return value in void");
            ExpectSemanticError("function f returns int. return.", "bare return in int func");
            ExpectSemanticError("function f returns int { x = 1; }", "missing return in int func");

            ResolvedProgram unreachableInt = AnalyzeSource("function f returns int { return 1; x = 2; }");
            Assert.Equal(1, unreachableInt.Diagnostics.Count, "unreachable after return in int func warning count");
            Assert.Equal(DiagnosticSeverity.Warning, unreachableInt.Diagnostics[0].Severity, "unreachable after return in int func severity");
            Assert.Equal(GuardianAnalyzer.CodeUnreachableCode, unreachableInt.Diagnostics[0].Code, "unreachable after return in int func code");

            ResolvedProgram unreachableVoid = AnalyzeSource("function v { return; print 1; }");
            Assert.Equal(1, unreachableVoid.Diagnostics.Count, "unreachable after return in void func warning count");
            Assert.Equal(DiagnosticSeverity.Warning, unreachableVoid.Diagnostics[0].Severity, "unreachable after return in void func severity");
            Assert.Equal(GuardianAnalyzer.CodeUnreachableCode, unreachableVoid.Diagnostics[0].Code, "unreachable after return in void func code");
        }

        [Test]
        public void BareIdentStmt_Resolution_And_DuplicateAndArityLimits()
        {
            string okSrc =
                "function greet. print 1.\nend.\n" +
                "x = 5.\n" +
                "greet.\n" +
                "x.\n";
            ResolvedProgram ok = AnalyzeSource(okSrc);
            ResolvedFunction entry = ok.Functions[ok.EntryFuncIndex];
            Assert.Equal(3, entry.Body.Count, "3 top-level statements");
            ResolvedExprStmt greetStmt = entry.Body[1] as ResolvedExprStmt;
            Assert.NotNull(greetStmt, "greet expr stmt");
            Assert.NotNull(greetStmt.Expr as ResolvedCallExpr, "greet resolved as call");

            ResolvedExprStmt varStmt = entry.Body[2] as ResolvedExprStmt;
            Assert.NotNull(varStmt, "x expr stmt");
            Assert.NotNull(varStmt.Expr as ResolvedVarExpr, "x resolved as var");

            ExpectSemanticError("function need1 using a. print a.\nend.\nneed1.", "bare ident call to non-zero arity");
            ExpectSemanticError("unknownStmt.", "bare undefined ident");
            ExpectSemanticError("function dup. print 1.\nend.\nfunction dup. print 2.\nend.", "duplicate function");
            ExpectSemanticError("function f using a and a returns int. return a.", "duplicate param");

            // Arity > 255
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("function tooMany using ");
            for (int i = 0; i < 256; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }
                sb.Append("p" + i);
            }
            sb.Append(". print 1.");
            ExpectSemanticError(sb.ToString(), "arity > 255");
        }

        [Test]
        public void EntryPointResolution_TopLevelVsMainVsLibraryOnly()
        {
            // Case 1: top-level + main -> synthesized entry calls main at end
            ResolvedProgram p1 = AnalyzeSource("print 1.\nfunction main. print 2.");
            Assert.Equal(1, p1.EntryFuncIndex, "Entry is synthesized index 1");
            ResolvedFunction synth = p1.Functions[1];
            Assert.True(synth.IsSynthesizedEntry, "IsSynthesizedEntry");
            Assert.Equal(2, synth.Body.Count, "print 1 + call main()");
            ResolvedExprStmt mainCallStmt = synth.Body[1] as ResolvedExprStmt;
            Assert.NotNull(mainCallStmt, "Synthesized call stmt");
            ResolvedCallExpr mainCall = mainCallStmt.Expr as ResolvedCallExpr;
            Assert.NotNull(mainCall, "Synthesized main call");
            Assert.Equal("main", mainCall.Callee, "Calls main");

            // Case 2: main only -> EntryFuncIndex points directly to main
            ResolvedProgram p2 = AnalyzeSource("function helper. print 1.\nend.\nfunction main. helper.");
            Assert.Equal(1, p2.EntryFuncIndex, "Entry is main at index 1");
            Assert.False(p2.Functions[1].IsSynthesizedEntry, "main is not synthesized");

            // Case 3: library only -> EntryFuncIndex == -1
            ResolvedProgram p3 = AnalyzeSource("function helper using x returns int. return x + 1.");
            Assert.Equal(-1, p3.EntryFuncIndex, "Library-only EntryFuncIndex is -1");

            // Case 4: main with arity > 0 rejected
            ExpectSemanticError("function main using x. print x.", "main with parameters");
        }
    }
}
