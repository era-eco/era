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
    public sealed class OopPhaseBTests
    {
        private static string RunSource(string source)
        {
            List<Token> tokens = new Lexer("oop_b.era", source).Tokenize();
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
        public void OopB_Inheritance_Override_Super_ProtectedAndVirtualDispatch()
        {
            string source =
                "type Animal {\n" +
                "    protected String name;\n" +
                "    Animal using String name { set name = name; }\n" +
                "    function speak returns String { return name + \" makes a sound\"; }\n" +
                "}\n" +
                "type Dog extends Animal {\n" +
                "    Dog using String name { super using name; }\n" +
                "    override function speak returns String { return name + \" barks\"; }\n" +
                "    function describe returns String { return super.speak() + \" / \" + speak(); }\n" +
                "}\n" +
                "Animal a = new Animal using \"Pat\";\n" +
                "Animal b = new Dog using \"Rex\";\n" +
                "Dog d = new Dog using \"Max\";\n" +
                "print a.speak();\n" +
                "print b.speak();\n" +
                "print d.describe();\n" +
                "print b is Animal, b is Dog, a is Dog;\n";

            string output = RunSource(source);
            Assert.Equal(
                "Pat makes a sound\nRex barks\nMax makes a sound / Max barks\ntrue true false\n",
                output,
                "Inheritance, override, super, protected visibility, virtual dispatch, and subclass is");
        }

        [Test]
        public void OopB_AbstractType_And_FinalRules()
        {
            string source =
                "abstract type Vehicle {\n" +
                "    abstract function wheels returns int;\n" +
                "    final function describe returns String { return \"Has \" + wheels() + \" wheels\"; }\n" +
                "}\n" +
                "final type Bike extends Vehicle {\n" +
                "    override function wheels returns int { return 2; }\n" +
                "}\n" +
                "Vehicle v = new Bike;\n" +
                "print v.wheels(), v.describe();\n";

            string output = RunSource(source);
            Assert.Equal("2 Has 2 wheels\n", output, "Abstract type with concrete subclass and final method");

            Assert.Throws<SemanticException>(
                delegate() { RunSource("abstract type A { abstract function f; }\nA x = new A;\n"); },
                "Cannot instantiate abstract type");

            Assert.Throws<SemanticException>(
                delegate() { RunSource("abstract type A { abstract function f; }\ntype B extends A { int x = 1; }\n"); },
                "Concrete subclass must implement abstract method");

            Assert.Throws<SemanticException>(
                delegate() { RunSource("final type Sealed { int x = 1; }\ntype Child extends Sealed { int y = 2; }\n"); },
                "Cannot extend final type");

            Assert.Throws<SemanticException>(
                delegate() { RunSource("type Base { final function f returns int { return 1; } }\ntype Sub extends Base { override function f returns int { return 2; } }\n"); },
                "Cannot override final method");

            Assert.Throws<SemanticException>(
                delegate() { RunSource("type Base { function f returns int { return 1; } }\ntype Sub extends Base { function f returns int { return 2; } }\n"); },
                "Overriding without 'override' keyword is rejected");

            Assert.Throws<SemanticException>(
                delegate() { RunSource("type Base { int x = 1; }\ntype Sub extends Base { override function nope returns int { return 2; } }\n"); },
                "Spurious 'override' keyword is rejected");

            Assert.Throws<SemanticException>(
                delegate() { RunSource("type A extends B { int x = 1; }\ntype B extends A { int y = 2; }\n"); },
                "Circular inheritance is rejected");
        }
    }
}
