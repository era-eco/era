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
    // Loop forms from docs/decisions/LOOP_SYNTAX_DECISION_2026-12-16.md.
    public sealed class LoopSyntaxTests
    {
        private static string Run(string source)
        {
            List<Token> tokens = new Lexer("loops.era", source).Tokenize();
            ProgramNode ast = new Parser(tokens).ParseProgram();
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw);
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        private static string WrapInMain(string body)
        {
            return "type Main {\n    function main {\n" + body + "    }\n}\n";
        }

        private static void ExpectParseError(string body, string expectedFragment, string message)
        {
            ParseException ex = Assert.Throws<ParseException>(delegate() { Run(WrapInMain(body)); }, message);
            Assert.Contains(expectedFragment, ex.Message, message + " (error text)");
        }

        [Test]
        public void CountingLoops_FromTo_FromUntil_BothWordOrders_AndStep()
        {
            string src = WrapInMain(
                "        int n = 3;\n" +
                "        String a = \"\";\n" +
                "        loop i from 1 to 5 { a = a + i + \" \"; }\n" +
                "        print a;\n" +
                "        String b = \"\";\n" +
                "        loop int i from 0 until n { b = b + i + \" \"; }\n" +
                "        print b;\n" +
                "        String c = \"\";\n" +
                "        loop from i = 0 to 10 step 2 { c = c + i + \" \"; }\n" +
                "        print c;\n" +
                "        String d = \"\";\n" +
                "        loop from int i = 10 to 1 step -3 { d = d + i + \" \"; }\n" +
                "        print d;\n" +
                "        String e = \"\";\n" +
                "        loop long i from 0 until 3 { e = e + i + \" \"; }\n" +
                "        print e;\n");

            string expected =
                "1 2 3 4 5 \n" +
                "0 1 2 \n" +
                "0 2 4 6 8 10 \n" +
                "10 7 4 1 \n" +
                "0 1 2 \n";
            Assert.Equal(expected, Run(src), "from/to, from/until, 'loop from i =', and step");
        }

        [Test]
        public void CountingLoops_EndAndStepEvaluatedOnce_RuntimeStepSign_AndStepAsVariableName()
        {
            string src = WrapInMain(
                "        int limit = 3;\n" +
                "        String a = \"\";\n" +
                "        loop i from 0 to limit { limit = limit + 1; a = a + i + \" \"; }\n" +
                "        print a;\n" +
                "        int step = -2;\n" +
                "        String b = \"\";\n" +
                "        loop i from 6 to 0 step step { b = b + i + \" \"; }\n" +
                "        print b;\n" +
                "        int up = 3;\n" +
                "        String c = \"\";\n" +
                "        loop i from 0 until 9 step up { c = c + i + \" \"; }\n" +
                "        print c;\n");

            string expected =
                "0 1 2 3 \n" +
                "6 4 2 0 \n" +
                "0 3 6 \n";
            Assert.Equal(expected, Run(src), "End and step are fixed before the loop starts");
        }

        [Test]
        public void EachLoops_Untyped_Typed_Nested_ContinueAndBreak()
        {
            string src = WrapInMain(
                "        List of String names = new List;\n" +
                "        names.add \"Ada\";\n" +
                "        names.add \"Linus\";\n" +
                "        names.add \"Grace\";\n" +
                "        String a = \"\";\n" +
                "        loop each name in names { a = a + name + \" \"; }\n" +
                "        print a;\n" +
                "        String b = \"\";\n" +
                "        loop each String name in names {\n" +
                "            if name == \"Linus\" { continue; }\n" +
                "            b = b + name + \" \";\n" +
                "        }\n" +
                "        print b;\n" +
                "        int pairs = 0;\n" +
                "        loop each x in names {\n" +
                "            loop each y in names { pairs++; }\n" +
                "        }\n" +
                "        print pairs;\n" +
                "        String c = \"\";\n" +
                "        loop i from 0 until names.size {\n" +
                "            if i == 2 { break; }\n" +
                "            c = c + names[i] + \" \";\n" +
                "        }\n" +
                "        print c;\n");

            string expected =
                "Ada Linus Grace \n" +
                "Ada Grace \n" +
                "9\n" +
                "Ada Linus \n";
            Assert.Equal(expected, Run(src), "loop each, nested each, continue, break, and until list.size");
        }

        [Test]
        public void ConditionAndCStyleLoops_While_LoopWhile_For_ForWithParens()
        {
            string src = WrapInMain(
                "        int w = 0;\n" +
                "        while w < 3 { w++; }\n" +
                "        print w;\n" +
                "        int x = 10;\n" +
                "        loop while x > 5 { x = x - 2; }\n" +
                "        print x;\n" +
                "        int y = 0;\n" +
                "        loop y < 4 { y++; }\n" +
                "        print y;\n" +
                "        String p = \"\";\n" +
                "        for int i = 0; i < 3; i++ { p = p + i + \" \"; }\n" +
                "        print p;\n" +
                "        String q = \"\";\n" +
                "        for (int i = 0; i < 3; i++) { q = q + i + \" \"; }\n" +
                "        print q;\n" +
                "        String r = \"\";\n" +
                "        loop int i = 0; i < 3; i++ { r = r + i + \" \"; }\n" +
                "        print r;\n");

            string expected =
                "3\n" +
                "4\n" +
                "4\n" +
                "0 1 2 \n" +
                "0 1 2 \n" +
                "0 1 2 \n";
            Assert.Equal(expected, Run(src), "while, loop while, loop cond, for, for (...), and C-style loop");
        }

        [Test]
        public void LoopErrors_GiveBeginnerFriendlyMessages()
        {
            ExpectParseError("        loop i from 0 to 10 step 0 { print i; }\n", "cannot be 0", "step 0");
            ExpectParseError("        loop i from 10 to 1 { print i; }\n", "add 'step -1'", "Literal countdown without step");
            ExpectParseError("        int n = 5;\n        loop int i = 0 until n { print i; }\n", "loop int i from <start> until <end>", "C-style initializer mixed with until");
            ExpectParseError("        int n = 5;\n        for n > 2 { n--; }\n", "use 'while cond { }'", "for without three parts");
            ExpectParseError("        loop i from 0 { print i; }\n", "Expected 'to' (includes the end) or 'until'", "Missing to/until");
            ExpectParseError("        int for = 1;\n", "for", "'for' is reserved");
            ExpectParseError("        int while = 1;\n", "while", "'while' is reserved");
        }
    }
}
