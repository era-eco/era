using System;
using System.Collections.Generic;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;

namespace Era.M1.Tests
{
    public sealed class ParserTests
    {
        private static ProgramNode ParseSource(string source)
        {
            Lexer lexer = new Lexer("test.era", source);
            List<Token> tokens = lexer.Tokenize();
            Parser parser = new Parser(tokens);
            return parser.ParseProgram();
        }

        [Test]
        public void DotTerminatedFunction_ParsesCorrectly()
        {
            ProgramNode prog = ParseSource("function add using A and B returns number. return A + B.");

            Assert.Equal(1, prog.Functions.Count, "Function count");
            Assert.Equal(0, prog.TopLevelStatements.Count, "Top-level count");

            FunctionDeclNode fn = prog.Functions[0];
            Assert.Equal("add", fn.Name, "Function name");
            Assert.False(fn.IsBraced, "Dot function is not braced");
            Assert.True(fn.HasExplicitReturnType, "Has explicit return type");
            Assert.Equal("number", fn.ReturnTypeName, "Return type");
            Assert.Equal(2, fn.Params.Count, "Param count");
            Assert.Equal("A", fn.Params[0].Name, "Param 0");
            Assert.False(fn.Params[0].HasExplicitType, "Param 0 implicit type");
            Assert.Equal("B", fn.Params[1].Name, "Param 1");
            Assert.Equal(1, fn.Body.Count, "Body stmt count");

            ReturnStmt ret = fn.Body[0] as ReturnStmt;
            Assert.NotNull(ret, "Expected ReturnStmt");
            BinaryExpr bin = ret.Value as BinaryExpr;
            Assert.NotNull(bin, "Expected BinaryExpr");
            Assert.Equal(BinaryOp.Add, bin.Op, "Expected Add");
        }

        [Test]
        public void BracedFunction_WithTypedParamsAndStatements()
        {
            string validBraced =
                "function calc using number a, number b returns number {\n" +
                "    number c = a * b;\n" +
                "    c = c + 1\n" +
                "    return c;\n" +
                "}\n";

            ProgramNode prog = ParseSource(validBraced);
            Assert.Equal(1, prog.Functions.Count, "Function count");
            FunctionDeclNode fn = prog.Functions[0];
            Assert.True(fn.IsBraced, "Braced body");
            Assert.Equal(2, fn.Params.Count, "Param count");
            Assert.True(fn.Params[0].HasExplicitType, "Param 0 explicit type");
            Assert.Equal("number", fn.Params[0].TypeName, "Param 0 type");
            Assert.Equal(3, fn.Body.Count, "Body stmt count");

            VarAssignStmt decl = fn.Body[0] as VarAssignStmt;
            Assert.NotNull(decl, "Stmt 0 typed decl");
            Assert.True(decl.IsTypedDeclaration, "IsTypedDeclaration");
            Assert.Equal("c", decl.Name, "Var name");

            VarAssignStmt reassign = fn.Body[1] as VarAssignStmt;
            Assert.NotNull(reassign, "Stmt 1 reassign");
            Assert.False(reassign.IsTypedDeclaration, "Reassign not typed decl");

            Assert.NotNull(fn.Body[2] as ReturnStmt, "Stmt 2 return");
        }

        [Test]
        public void BracelessVoid_EndKeyword_And_IndentationTermination()
        {
            string src =
                "function noop.\n" +
                "function first.\n" +
                "    print 1.\n" +
                "    print 2.\n" +
                "end.\n" +
                "function second.\n" +
                "    print 3\n" +
                "    print 4\n" +
                "print 5.\n";

            ProgramNode prog = ParseSource(src);
            Assert.Equal(3, prog.Functions.Count, "3 functions");
            Assert.Equal(0, prog.Functions[0].Body.Count, "noop empty");
            Assert.Equal(2, prog.Functions[1].Body.Count, "first has 2 stmts");
            Assert.Equal(2, prog.Functions[2].Body.Count, "second terminated by col <= func col");
            Assert.Equal(1, prog.TopLevelStatements.Count, "print 5 is top-level");
        }

        [Test]
        public void Calls_UsingAndComma_Parens_And_BareIdentStmt()
        {
            string src =
                "greet.\n" +
                "foo()\n" +
                "print add using 1, 2 and 3.\n" +
                "print add(4, 5 and 6).\n";

            ProgramNode prog = ParseSource(src);
            Assert.Equal(4, prog.TopLevelStatements.Count, "4 top-level statements");

            ExprStmt bare = prog.TopLevelStatements[0] as ExprStmt;
            Assert.NotNull(bare, "Bare stmt");
            IdentExpr bareId = bare.Expr as IdentExpr;
            Assert.NotNull(bareId, "Bare ident expr");
            Assert.Equal("greet", bareId.Name, "greet name");

            ExprStmt emptyCallStmt = prog.TopLevelStatements[1] as ExprStmt;
            Assert.NotNull(emptyCallStmt, "foo() stmt");
            CallExpr emptyCall = emptyCallStmt.Expr as CallExpr;
            Assert.NotNull(emptyCall, "foo() CallExpr");
            Assert.False(emptyCall.IsUsingCall, "foo() not using call");
            Assert.Equal(0, emptyCall.Arguments.Count, "0 args");

            PrintStmt usingPrint = prog.TopLevelStatements[2] as PrintStmt;
            Assert.NotNull(usingPrint, "using print");
            CallExpr usingCall = usingPrint.Expr as CallExpr;
            Assert.NotNull(usingCall, "using CallExpr");
            Assert.True(usingCall.IsUsingCall, "IsUsingCall true");
            Assert.Equal(3, usingCall.Arguments.Count, "3 args");

            PrintStmt parenPrint = prog.TopLevelStatements[3] as PrintStmt;
            Assert.NotNull(parenPrint, "paren print");
            CallExpr parenCall = parenPrint.Expr as CallExpr;
            Assert.NotNull(parenCall, "paren CallExpr");
            Assert.False(parenCall.IsUsingCall, "IsUsingCall false");
            Assert.Equal(3, parenCall.Arguments.Count, "3 args");
        }

        [Test]
        public void Precedence_Associativity_And_UnaryOperators()
        {
            ProgramNode prog = ParseSource("print 10 - 3 - 2 * -4 + +5.");
            PrintStmt p = prog.TopLevelStatements[0] as PrintStmt;
            Assert.NotNull(p, "PrintStmt");

            // ((10 - 3) - (2 * (-4))) + (+5)
            BinaryExpr topAdd = p.Expr as BinaryExpr;
            Assert.NotNull(topAdd, "Top add");
            Assert.Equal(BinaryOp.Add, topAdd.Op, "Top op Add");

            UnaryExpr rightPlus = topAdd.Right as UnaryExpr;
            Assert.NotNull(rightPlus, "Right unary +");
            Assert.Equal(UnaryOp.Plus, rightPlus.Op, "Unary Plus");

            BinaryExpr subOuter = topAdd.Left as BinaryExpr;
            Assert.NotNull(subOuter, "Outer sub");
            Assert.Equal(BinaryOp.Sub, subOuter.Op, "Outer op Sub");

            BinaryExpr subLeft = subOuter.Left as BinaryExpr;
            Assert.NotNull(subLeft, "Left-associative sub");
            Assert.Equal(BinaryOp.Sub, subLeft.Op, "Inner op Sub");

            BinaryExpr mul = subOuter.Right as BinaryExpr;
            Assert.NotNull(mul, "Mul precedence");
            Assert.Equal(BinaryOp.Mul, mul.Op, "Mul op");
            UnaryExpr neg4 = mul.Right as UnaryExpr;
            Assert.NotNull(neg4, "Unary minus on 4");
            Assert.Equal(UnaryOp.Minus, neg4.Op, "Unary Minus");
        }

        [Test]
        public void LineContinuations_And_VoidReturnNewline()
        {
            string src =
                "function f {\n" +
                "    x =\n" +
                "        (1 +\n" +
                "        2)\n" +
                "    return\n" +
                "}\n";

            ProgramNode prog = ParseSource(src);
            Assert.Equal(1, prog.Functions.Count, "1 function");
            List<StmtNode> body = prog.Functions[0].Body;
            Assert.Equal(2, body.Count, "2 statements");
            Assert.NotNull(body[0] as VarAssignStmt, "Assign across newlines");
            ReturnStmt ret = body[1] as ReturnStmt;
            Assert.NotNull(ret, "Void return");
            Assert.True(ret.Value == null, "Void return has null value");
        }

        [Test]
        public void SyntaxErrors_ThrowParseExceptionWithSpan()
        {
            string[] badInputs = new string[]
            {
                "function {\n}",
                "function f { print 1.",
                "print (1 + 2.",
                "number x 5.",
                "print 1 2.",
                "function f returns badtype. return 1."
            };

            for (int i = 0; i < badInputs.Length; i++)
            {
                string src = badInputs[i];
                ParseException ex = Assert.Throws<ParseException>(
                    delegate() { ParseSource(src); },
                    "Expected ParseException for case " + i);
                Assert.True(ex.Span.Line >= 1 && ex.Span.Column >= 1, "Valid error span for case " + i);
            }
        }
    }
}
