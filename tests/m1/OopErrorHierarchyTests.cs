using System.IO;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class OopErrorHierarchyTests
    {
        private static string RunSource(string source, string virtualPath)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, virtualPath);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] bytes = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(bytes);
            ErabValidator.Validate(loaded);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw, new DefaultVmHost());
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        [Test]
        public void ErrorHierarchy_InheritanceAndIsChecks()
        {
            string src =
                "use Errors\n" +
                "IndexOutOfBoundsError e = new IndexOutOfBoundsError using \"bad idx\";\n" +
                "print e.getKind(), e.getMessage(), e.toString();\n" +
                "print e is IndexOutOfBoundsError, e is RuntimeError, e is Exception, e is Error;\n" +
                "IOError io = new IOError using \"disk\";\n" +
                "print io is IOError, io is Exception, io is Error, io is RuntimeError;\n" +
                "print io.toString();\n";

            string expected =
                "IndexOutOfBoundsError bad idx IndexOutOfBoundsError: bad idx\n" +
                "true true true true\n" +
                "true true true false\n" +
                "IOError: disk\n";

            Assert.Equal(expected, RunSource(src, "oop_error_hierarchy.era"), "OOP error hierarchy inheritance and is checks");
        }

        [Test]
        public void ErrorHierarchy_PolymorphicCatchAndVmSynthesizedError()
        {
            string src =
                "use Errors\n" +
                "List of int nums = new List of int();\n" +
                "bool caughtRuntime = false;\n" +
                "bool isError = false;\n" +
                "bool isException = false;\n" +
                "String kind = \"\";\n" +
                "bool hasMsg = false;\n" +
                "try {\n" +
                "    int x = nums.get(5);\n" +
                "} catch RuntimeError as err {\n" +
                "    caughtRuntime = true;\n" +
                "    isError = err is Error;\n" +
                "    isException = err is Exception;\n" +
                "    kind = err.getKind();\n" +
                "    hasMsg = err.getMessage() != \"\";\n" +
                "}\n" +
                "print caughtRuntime, isError, isException, kind, hasMsg;\n" +
                "\n" +
                "bool caughtBase = false;\n" +
                "String thrownKind = \"\";\n" +
                "try {\n" +
                "    throw new ParseError using \"unexpected token\";\n" +
                "} catch Error as err {\n" +
                "    caughtBase = true;\n" +
                "    thrownKind = err.getKind();\n" +
                "}\n" +
                "print caughtBase, thrownKind;\n";

            string expected =
                "true true true IndexOutOfBoundsError true\n" +
                "true ParseError\n";

            Assert.Equal(expected, RunSource(src, "oop_error_catch.era"), "Polymorphic catch across inherited error hierarchy");
        }
    }
}
