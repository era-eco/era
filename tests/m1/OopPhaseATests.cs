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
    public sealed class OopPhaseATests
    {
        private static ErabModule CompileSource(string source)
        {
            List<Token> tokens = new Lexer("oop.era", source).Tokenize();
            ProgramNode ast = new Parser(tokens).ParseProgram();
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);
            return loaded;
        }

        private static string RunSource(string source)
        {
            ErabModule loaded = CompileSource(source);
            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw);
            vm.Execute();
            return sw.ToString();
        }

        [Test]
        public void Oop_Visibility_PrivateAndProtectedAccessRules()
        {
            string good =
                "type Account {\n" +
                "    private double balance = 0.0;\n" +
                "    protected int version = 1;\n" +
                "    private function bumpVersion {\n" +
                "        set version = version + 1;\n" +
                "    }\n" +
                "    public function deposit using double amount {\n" +
                "        if amount > 0.0 {\n" +
                "            set balance = balance + amount;\n" +
                "            bumpVersion();\n" +
                "        }\n" +
                "    }\n" +
                "    public function getBalance returns double { return balance; }\n" +
                "    public function getVersion returns int { return version; }\n" +
                "}\n" +
                "Account acc = new Account;\n" +
                "acc.deposit(25.5);\n" +
                "print acc.getBalance(), acc.getVersion();\n";

            string output = RunSource(good);
            Assert.Equal("25.5 2\n", output.Replace("\r\n", "\n"), "Account visibility valid access");

            string badField =
                "type Secret {\n" +
                "    private int code = 42;\n" +
                "}\n" +
                "Secret s = new Secret;\n" +
                "print s.code;\n";
            SemanticException fieldEx = Assert.Throws<SemanticException>(
                delegate() { CompileSource(badField); },
                "Private field access outside type is rejected");
            Assert.Contains("private", fieldEx.Message, "Mentions private visibility");

            string badMethod =
                "type Secret {\n" +
                "    private function reveal returns int { return 7; }\n" +
                "}\n" +
                "Secret s = new Secret;\n" +
                "print s.reveal();\n";
            Assert.Throws<SemanticException>(
                delegate() { CompileSource(badMethod); },
                "Private method call outside type is rejected");

            string badProtected =
                "type Secret {\n" +
                "    protected int pin = 9;\n" +
                "}\n" +
                "Secret s = new Secret;\n" +
                "print s.pin;\n";
            SemanticException protEx = Assert.Throws<SemanticException>(
                delegate() { CompileSource(badProtected); },
                "Protected field access outside type is rejected");
            Assert.Contains("protected", protEx.Message, "Mentions protected visibility");

            string badCtor =
                "type Singleton {\n" +
                "    private Singleton { }\n" +
                "    static function create returns Singleton { return new Singleton; }\n" +
                "}\n" +
                "Singleton x = new Singleton;\n";
            Assert.Throws<SemanticException>(
                delegate() { CompileSource(badCtor); },
                "Private constructor outside type is rejected");
        }

        [Test]
        public void Oop_Interfaces_DispatchAndMissingMethodDiagnostics()
        {
            string source =
                "interface Shape {\n" +
                "    function area returns double;\n" +
                "    function name returns String;\n" +
                "}\n" +
                "interface Labelled {\n" +
                "    function label returns String;\n" +
                "}\n" +
                "type Circle implements Shape, Labelled {\n" +
                "    double radius;\n" +
                "    Circle using double radius { set radius = radius; }\n" +
                "    function area returns double { return 3.0 * radius * radius; }\n" +
                "    function name returns String { return \"circle\"; }\n" +
                "    function label returns String { return \"C:\" + name(); }\n" +
                "}\n" +
                "type Square implements Shape {\n" +
                "    double side;\n" +
                "    Square using double side { set side = side; }\n" +
                "    function area returns double { return side * side; }\n" +
                "    function name returns String { return \"square\"; }\n" +
                "}\n" +
                "function describe using Shape s returns String {\n" +
                "    return s.name() + \"=\" + s.area();\n" +
                "}\n" +
                "Shape c = new Circle using 2.0;\n" +
                "Shape q = new Square using 3.0;\n" +
                "print describe(c);\n" +
                "print describe(q);\n" +
                "Labelled lbl = new Circle using 1.0;\n" +
                "print lbl.label();\n";

            string output = RunSource(source);
            Assert.Equal("circle=12\nsquare=9\nC:circle\n", output.Replace("\r\n", "\n"), "Interface dispatch across multiple implementors");

            string missingMethod =
                "interface Greeter {\n" +
                "    function greet using String who returns String;\n" +
                "}\n" +
                "type Broken implements Greeter {\n" +
                "    int x = 0;\n" +
                "}\n";
            SemanticException ex = Assert.Throws<SemanticException>(
                delegate() { CompileSource(missingMethod); },
                "Missing interface method is rejected");
            Assert.Contains("Greeter", ex.Message, "Error names interface");
            Assert.Contains("greet", ex.Message, "Error names missing method");

            string mismatchRet =
                "interface Greeter {\n" +
                "    function greet returns String;\n" +
                "}\n" +
                "type Broken implements Greeter {\n" +
                "    function greet returns int { return 1; }\n" +
                "}\n";
            Assert.Throws<SemanticException>(
                delegate() { CompileSource(mismatchRet); },
                "Interface method return type mismatch is rejected");

            string newIface =
                "interface Empty { }\n" +
                "Empty e = new Empty;\n";
            Assert.Throws<SemanticException>(
                delegate() { CompileSource(newIface); },
                "Instantiating an interface directly is rejected");
        }

        [Test]
        public void Oop_Enums_ValuesNameOrdinalEqualityAndPrint()
        {
            string source =
                "enum Color { Red, Green, Blue }\n" +
                "Color c = Color.Green;\n" +
                "print c.name, c.ordinal;\n" +
                "print c;\n" +
                "print c == Color.Green, c != Color.Red;\n" +
                "loop each Color k in Color.values() {\n" +
                "    print k.name;\n" +
                "}\n";

            string output = RunSource(source);
            Assert.Equal(
                "Green 1\nGreen\ntrue true\nRed\nGreen\nBlue\n",
                output.Replace("\r\n", "\n"),
                "Enum members, properties, equality, values(), and print");
        }

        [Test]
        public void Oop_IsAndAs_TypeCheckAndCheckedCast()
        {
            string source =
                "interface Shape {\n" +
                "    function kind returns String;\n" +
                "}\n" +
                "type Circle implements Shape {\n" +
                "    double radius;\n" +
                "    Circle using double radius { set radius = radius; }\n" +
                "    function kind returns String { return \"circle\"; }\n" +
                "}\n" +
                "type Box implements Shape {\n" +
                "    double side;\n" +
                "    Box using double side { set side = side; }\n" +
                "    function kind returns String { return \"box\"; }\n" +
                "}\n" +
                "Shape s = new Circle using 4.0;\n" +
                "print s is Circle, s is Box, s is Shape;\n" +
                "if s is Circle {\n" +
                "    Circle c = s as Circle;\n" +
                "    print c.radius;\n" +
                "}\n" +
                "Shape empty = null;\n" +
                "print empty is Circle;\n";

            string output = RunSource(source);
            Assert.Equal("true false true\n4\nfalse\n", output.Replace("\r\n", "\n"), "is and as checks on interface values and null");

            string badCast =
                "interface Shape { function kind returns String; }\n" +
                "type Circle implements Shape { function kind returns String { return \"c\"; } }\n" +
                "type Box implements Shape { function kind returns String { return \"b\"; } }\n" +
                "Shape s = new Box;\n" +
                "Circle c = s as Circle;\n" +
                "print c.kind();\n";
            Assert.Throws<Exception>(
                delegate() { RunSource(badCast); },
                "Invalid cast fails at runtime");
        }

        [Test]
        public void Oop_DefaultObjectMethods_ToStringEqualsHash()
        {
            string source =
                "type Point {\n" +
                "    int x;\n" +
                "    int y;\n" +
                "    Point using int x and int y {\n" +
                "        set x = x;\n" +
                "        set y = y;\n" +
                "    }\n" +
                "}\n" +
                "Point p = new Point using 1 and 2;\n" +
                "Point q = new Point using 1 and 2;\n" +
                "print p.toString();\n" +
                "print p.equals(p), p.equals(q);\n" +
                "print p.hash() == q.hash();\n";

            string output = RunSource(source);
            Assert.Equal("Point\ntrue false\ntrue\n", output.Replace("\r\n", "\n"), "Default toString, equals, and hash");

            string custom =
                "type User {\n" +
                "    String name;\n" +
                "    User using String name { set name = name; }\n" +
                "    function toString returns String { return \"User(\" + name + \")\"; }\n" +
                "}\n" +
                "User u = new User using \"Ada\";\n" +
                "print u;\n" +
                "print \"hi \" + u;\n";
            string customOut = RunSource(custom);
            Assert.Equal("User(Ada)\nhi User(Ada)\n", customOut.Replace("\r\n", "\n"), "Custom toString used by print and concatenation");
        }

        [Test]
        public void Validator_V17Opcodes_AcceptedOnV17AndRejectedOnV16()
        {
            ErabModule mod = new ErabModule();
            mod.MinorVersion = ErabModule.V16MinorVersion;
            uint mainSym = mod.InternSymbol("main");
            uint typeSym = mod.InternSymbol("Foo");
            mod.Types.Add(new ErabTypeDesc(typeSym));
            mod.Functions.Add(new FunctionEntry(mainSym, 0, ReturnKind.Void, 2, 0, 3));
            mod.Instructions.Add(new Instruction(Opcode.NEWOBJ, 0, 0, 0, 0));
            mod.Instructions.Add(new Instruction(Opcode.ISTYPE, 0, 1, 0, 0));
            mod.Instructions.Add(new Instruction(Opcode.HALT));
            mod.EntryFuncIndex = 0;

            List<ValidationDiagnostic> diags;
            Assert.False(ErabValidator.TryValidate(mod, out diags), "ISTYPE rejected on .erab v1.6");

            mod.MinorVersion = ErabModule.V17MinorVersion;
            Assert.True(ErabValidator.TryValidate(mod, out diags), "ISTYPE accepted on .erab v1.7");
        }
    }
}
