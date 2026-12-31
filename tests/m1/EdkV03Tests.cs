using System;
using System.IO;
using System.Text;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class EdkV03Tests
    {
        private static string CompileRoundTripAndRun(string source, string virtualPath)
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
        public void Edk_ModularImports_And_BackwardAliases_CompileAndRun()
        {
            string src =
                "use era.base.*\n" +
                "use Math\n" +
                "use era.data.json\n" +
                "use era.security\n" +
                "print Math.round(Math.sqrt(81));\n" +
                "print Regex.isMatch(\"era-0.3.0\", \"^era-[0-9]+\\\\.[0-9]+\\\\.[0-9]+$\");\n" +
                "print Base64.decode(Base64.encode(\"ERA EDK\"));\n";

            string actual = CompileRoundTripAndRun(src, "edk_imports_test.era");
            Assert.Equal("9\ntrue\nERA EDK\n", actual, "Modular + wildcard + short alias EDK imports");
        }

        [Test]
        public void Edk_Regex_Json_Csv_Security_Logger_Execution()
        {
            string src =
                "use era.base.regex\n" +
                "use era.data\n" +
                "use era.security\n" +
                "use era.logging\n" +
                "\n" +
                "List of String nums = Regex.findAll(\"a12 b345 c6\", \"[0-9]+\");\n" +
                "print nums.length, nums[1];\n" +
                "print Regex.replaceAll(\"hi   era\", \"\\\\s+\", \"-\");\n" +
                "\n" +
                "JsonValue root = Json.parse(\"{\\\"lang\\\":\\\"ERA\\\",\\\"ver\\\":3,\\\"ok\\\":true,\\\"tags\\\":[\\\"vm\\\",\\\"edk\\\"]}\");\n" +
                "print root.get(\"lang\").asString(), root.get(\"ver\").asInt(), root.get(\"ok\").asBool(), root.get(\"tags\").at(1).asString();\n" +
                "\n" +
                "List of List of String rows = Csv.parse(\"name,note\\nERA,\\\"fast,clean\\\"\");\n" +
                "print rows.length, rows[1][0], rows[1][1];\n" +
                "\n" +
                "print Hash.sha256(\"abc\");\n" +
                "print HmacCheck();\n" +
                "print Uuid.randomV4().length == 36, SecureRandom.nextHex(8).length == 16;\n" +
                "\n" +
                "Logger log = Logger.getLogger(\"test\").setLevel(20);\n" +
                "log.debug(\"ignored\");\n" +
                "log.info(\"ready\");\n" +
                "\n" +
                "function HmacCheck returns bool {\n" +
                "    return Hash.hmacSha256(\"k\", \"msg\").length == 64;\n" +
                "}\n";

            string actual = CompileRoundTripAndRun(src, "edk_modules_exec.era");
            string[] lines = actual.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(8, lines.Length, "Expected 8 output lines from EDK showcase test");
            Assert.Equal("3 345", lines[0], "Regex.findAll");
            Assert.Equal("hi-era", lines[1], "Regex.replaceAll");
            Assert.Equal("ERA 3 true edk", lines[2], "Json.parse fields");
            Assert.Equal("2 ERA fast,clean", lines[3], "Csv.parse quoted cell");
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", lines[4], "NIST SHA-256 vector for abc");
            Assert.Equal("true", lines[5], "HMAC-SHA256 hex length");
            Assert.Equal("true true", lines[6], "UUID v4 and SecureRandom hex length");
            Assert.Contains("[INFO] [test] ready", lines[7], "Logger info line format");
        }

        [Test]
        public void Edk_Compiler_SimpleEraFileObject_And_Check()
        {
            CompilerCheckCallback prev = EdkToolBridge.InProcessCheck;
            EdkToolBridge.InProcessCheck = delegate(string fileName, string sourceCode)
            {
                try
                {
                    ProgramNode ast = ModuleLoader.LoadSource(sourceCode, fileName);
                    ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
                    ErabModule mod = BytecodeEmitter.Emit(resolved);
                    ErabValidator.Validate(mod);
                    return string.Empty;
                }
                catch (Exception ex)
                {
                    return ex.Message;
                }
            };

            try
            {
                string src =
                    "use era.compiler\n" +
                    "SimpleEraFileObject good = SimpleEraFileObject.fromSource(\"Good.era\", \"int x = 1 + 2;\\nprint x;\");\n" +
                    "SimpleEraFileObject bad = SimpleEraFileObject.fromSource(\"Bad.era\", \"int x = \\\"oops\\\";\");\n" +
                    "print good.getName(), good.getKind(), good.lineCount();\n" +
                    "print EraCompilerTool.checkSource(good).length == 0;\n" +
                    "print EraCompilerTool.checkSource(bad).length > 0;\n";

                string actual = CompileRoundTripAndRun(src, "edk_compiler_api.era");
                Assert.Equal("Good.era SOURCE 2\ntrue\ntrue\n", actual, "SimpleEraFileObject & EraCompilerTool.checkSource");
            }
            finally
            {
                EdkToolBridge.InProcessCheck = prev;
            }
        }

        [Test]
        public void Edk_SdkCommand_ListsModulesAndVersion()
        {
            string repoRoot = Environment.GetEnvironmentVariable("ERA_ROOT") ?? Environment.CurrentDirectory;
            ToolResult sdkRes = TestToolRunner.RunTool("era", repoRoot, "sdk");
            Assert.Equal(0, sdkRes.ExitCode, "era sdk exit code. StdErr: " + sdkRes.StdErr);
            Assert.Contains("ERA Development Kit (EDK) 0.3.0", sdkRes.StdOut, "era sdk banner");
            Assert.Contains("era.base", sdkRes.StdOut, "era sdk lists era.base");
            Assert.Contains("era.compiler", sdkRes.StdOut, "era sdk lists era.compiler");
            Assert.Contains("era.security", sdkRes.StdOut, "era sdk lists era.security");
            Assert.Contains("Bytecode ABI: .erab v1.7", sdkRes.StdOut, "era sdk reports the current ABI");
            Assert.Contains("Standard Library (stdlib):", sdkRes.StdOut, "era sdk lists standalone modules");
            Assert.Contains("  - graph", sdkRes.StdOut, "era sdk lists graph");
        }
    }
}
