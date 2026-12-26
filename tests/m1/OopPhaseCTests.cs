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
    public sealed class OopPhaseCTests
    {
        private static string RunSource(string source)
        {
            List<Token> tokens = new Lexer("oop_c.era", source).Tokenize();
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

        [Test]
        public void OopC_MatchOnEnum_ExhaustiveAndMissingCaseError()
        {
            string source =
                "enum Light { Red, Yellow, Green }\n" +
                "function action using Light l returns String {\n" +
                "    return match l {\n" +
                "        Red -> \"stop\",\n" +
                "        Yellow -> \"slow\",\n" +
                "        Green -> \"go\"\n" +
                "    };\n" +
                "}\n" +
                "print action(Light.Red), action(Light.Yellow), action(Light.Green);\n" +
                "String shortLabel = match Light.Green {\n" +
                "    Light.Green -> \"ok\",\n" +
                "    _ -> \"wait\"\n" +
                "};\n" +
                "print shortLabel;\n";

            string output = RunSource(source);
            Assert.Equal("stop slow go\nok\n", output, "Exhaustive enum match and qualified/wildcard arms");

            string missing =
                "enum Light { Red, Yellow, Green }\n" +
                "String s = match Light.Red {\n" +
                "    Red -> \"stop\",\n" +
                "    Green -> \"go\"\n" +
                "};\n" +
                "print s;\n";
            SemanticException ex = Assert.Throws<SemanticException>(
                delegate() { RunSource(missing); },
                "Non-exhaustive enum match is rejected");
            Assert.Contains("Yellow", ex.Message, "Names missing enum case");
        }

        [Test]
        public void OopC_MatchOnTypes_And_Literals()
        {
            string source =
                "interface Shape { function kind returns String; }\n" +
                "type Circle implements Shape {\n" +
                "    double r;\n" +
                "    Circle using double r { set r = r; }\n" +
                "    function kind returns String { return \"circle\"; }\n" +
                "}\n" +
                "type Box implements Shape {\n" +
                "    double side;\n" +
                "    Box using double side { set side = side; }\n" +
                "    function kind returns String { return \"box\"; }\n" +
                "}\n" +
                "double scale = 2.0;\n" +
                "function measure using Shape s and double factor returns double {\n" +
                "    return match s {\n" +
                "        Circle c -> c.r * c.r * factor,\n" +
                "        Box b -> b.side * b.side * factor,\n" +
                "        _ -> 0.0\n" +
                "    };\n" +
                "}\n" +
                "print measure(new Circle(3.0), scale);\n" +
                "print measure(new Box(4.0), scale);\n" +
                "int n = 2;\n" +
                "String word = match n { 1 -> \"one\", 2 -> \"two\", _ -> \"other\" };\n" +
                "print word;\n";

            string output = RunSource(source);
            Assert.Equal("18\n32\ntwo\n", output, "Type-binding match with enclosing scope and literal match");
        }

        [Test]
        public void OopC_GenericConstraints_WhereTIsConstraint()
        {
            string source =
                "interface Scorable {\n" +
                "    function score returns int;\n" +
                "}\n" +
                "type Player implements Scorable {\n" +
                "    int pts;\n" +
                "    Player using int pts { set pts = pts; }\n" +
                "    function score returns int { return pts; }\n" +
                "}\n" +
                "type Plain { int x = 1; }\n" +
                "type ScoreBox of T where T is Scorable {\n" +
                "    T item;\n" +
                "    ScoreBox using T item { set item = item; }\n" +
                "    function get returns T { return item; }\n" +
                "}\n" +
                "ScoreBox of Player box = new ScoreBox of Player using (new Player using 99);\n" +
                "print box.get().score();\n";

            string output = RunSource(source);
            Assert.Equal("99\n", output, "Generic constraint satisfied by implementing type");

            string violated =
                "interface Scorable { function score returns int; }\n" +
                "type Plain { int x = 1; }\n" +
                "type ScoreBox of T where T is Scorable {\n" +
                "    T item;\n" +
                "    ScoreBox using T item { set item = item; }\n" +
                "}\n" +
                "ScoreBox of Plain bad = new ScoreBox of Plain using new Plain;\n";
            SemanticException ex = Assert.Throws<SemanticException>(
                delegate() { RunSource(violated); },
                "Violated generic constraint is rejected");
            Assert.Contains("Scorable", ex.Message, "Constraint error names required interface");
        }
    }
}
