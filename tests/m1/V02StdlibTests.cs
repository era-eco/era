using System;
using System.IO;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class V02StdlibTests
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

        private static string EscapeEraString(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        [Test]
        public void Stdlib_Convert_And_MathAdvanced()
        {
            string src =
                "use System\n" +
                "use Math\n" +
                "print Convert.parseInt(\"42\") + 1;\n" +
                "print Convert.parseLong(\"9007199254740994\");\n" +
                "print Convert.parseDouble(\"3.5\") + 0.5;\n" +
                "print Convert.isInt(\"123\"), Convert.isInt(\"abc\"), Convert.isDouble(\"2.5\");\n" +
                "print Convert.tryParseInt(\"-7\", 0), Convert.tryParseInt(\"bad\", 99);\n" +
                "print Convert.toHexString(255L);\n" +
                "print Math.round(Math.cbrt(27));\n" +
                "print Math.round(Math.hypot(3, 4));\n" +
                "print Math.round(Math.log2(1024));\n" +
                "print Math.abs(Math.sin(Math.asin(0.5)) - 0.5) < 0.0001;\n" +
                "print Math.abs(Math.cos(Math.acos(0.5)) - 0.5) < 0.0001;\n" +
                "print Math.abs(Math.tan(Math.atan(1.0)) - 1.0) < 0.0001;\n";

            string expected =
                "43\n" +
                "9007199254740994\n" +
                "4\n" +
                "true false true\n" +
                "-7 99\n" +
                "ff\n" +
                "3\n" +
                "5\n" +
                "10\n" +
                "true\n" +
                "true\n" +
                "true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "v02_conv_math.era"), "Convert & advanced Math");
        }

        [Test]
        public void Stdlib_Scanner_StringBuilderTyped_And_FileDirs()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "era_v02_io_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string subDir = EscapeEraString(Path.Combine(tempDir, "nested"));
                string listFile = EscapeEraString(Path.Combine(Path.Combine(tempDir, "nested"), "lines.txt"));

                string src =
                    "use Io\n" +
                    "Scanner sc = Scanner.fromText(\"42 9007199254740994 2.25 hello\\nworld line\");\n" +
                    "print sc.hasNext();\n" +
                    "print sc.nextInt();\n" +
                    "print sc.nextLong();\n" +
                    "print sc.nextDouble();\n" +
                    "print sc.next();\n" +
                    "sc.nextLine();\n" +
                    "print sc.nextLine();\n" +
                    "sc.close();\n" +
                    "\n" +
                    "StringBuilder sb = new StringBuilder;\n" +
                    "sb.appendInt(7).append(\":\").appendLong(9000000000L).append(\":\").appendFloat(1.5f).append(\":\").appendDouble(2.5);\n" +
                    "print sb.toString();\n" +
                    "\n" +
                    "String d = \"" + subDir + "\";\n" +
                    "File.makeDirs(d);\n" +
                    "print File.isDirectory(d);\n" +
                    "List of String outLines = new List;\n" +
                    "outLines.add using \"alpha\";\n" +
                    "outLines.add using \"beta\";\n" +
                    "String f = \"" + listFile + "\";\n" +
                    "File.writeLines(f, outLines);\n" +
                    "List of String entries = File.listDir(d);\n" +
                    "print entries.size, entries.get(0);\n" +
                    "List of String readBack = File.readLines(f);\n" +
                    "print readBack.size, readBack.get(0), readBack.get(1);\n";

                string expected =
                    "true\n" +
                    "42\n" +
                    "9007199254740994\n" +
                    "2.25\n" +
                    "hello\n" +
                    "world line\n" +
                    "7:9000000000:1.5:2.5\n" +
                    "true\n" +
                    "1 lines.txt\n" +
                    "2 alpha beta\n";

                Assert.Equal(expected, CompileRoundTripAndRun(src, "v02_io_scanner.era"), "Scanner, typed StringBuilder, File dir ops");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Test]
        public void Stdlib_CollectionsAutoImport_MapSetDequeRandom_And_StreamNewOps()
        {
            string src =
                "use Stream\n" +
                "\n" +
                "function isEven using int n returns bool {\n" +
                "    return n % 2 == 0;\n" +
                "}\n" +
                "\n" +
                "type App {\n" +
                "    function main {\n" +
                "        Collections names = new List of String;\n" +
                "        names.add using \"charlie\";\n" +
                "        names.add using \"alice\";\n" +
                "        names.add using \"bob\";\n" +
                "        Collections.sortStrings(names);\n" +
                "        print names[0], names[1], names[2], Collections.binarySearchString(names, \"bob\");\n" +
                "\n" +
                "        Collections map = new Map of Integer and String;\n" +
                "        map.put(1, \"one\");\n" +
                "        map.put(2, \"two\");\n" +
                "        print map.size(), map.get(1), map.getOrDefault(9, \"none\"), map.containsKey(2);\n" +
                "\n" +
                "        Collections unique = new Set of String;\n" +
                "        unique.add(\"a\");\n" +
                "        unique.add(\"b\");\n" +
                "        unique.add(\"a\");\n" +
                "        print unique.size(), unique.contains(\"b\");\n" +
                "\n" +
                "        Deque of String dq = new Deque of String;\n" +
                "        dq.addLast(\"mid\");\n" +
                "        dq.addFirst(\"head\");\n" +
                "        dq.addLast(\"tail\");\n" +
                "        print dq.removeFirst(), dq.removeLast(), dq.size();\n" +
                "\n" +
                "        Random rng = Random.withSeed(42L);\n" +
                "        int r = rng.nextIntBound(100);\n" +
                "        print r >= 0 && r < 100;\n" +
                "\n" +
                "        List of int evens = Stream.rangeClosed(1, 6)\n" +
                "            .filter(isEven)\n" +
                "            .toList();\n" +
                "        print Collections.sumInts(evens), Collections.minInt(evens), Collections.maxInt(evens);\n" +
                "\n" +
                "        List of String words = new List;\n" +
                "        words.add(\"x\"); words.add(\"y\"); words.add(\"x\");\n" +
                "        print Stream.of(words).distinct().joining(\"-\");\n" +
                "        print Stream.of(evens).noneMatch((v) => v < 0);\n" +
                "    }\n" +
                "}\n";

            string expected =
                "alice bob charlie 1\n" +
                "2 one none true\n" +
                "2 true\n" +
                "head tail 1\n" +
                "true\n" +
                "12 2 6\n" +
                "x-y\n" +
                "true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "v02_collections_stream.era"), "Collections Map/Set/Deque/Random + Stream");
        }

        [Test]
        public void Stdlib_Time_And_DateTime()
        {
            string src =
                "use Time\n" +
                "long nowMs = Time.nowMillis();\n" +
                "long nowNs = Time.nowNanos();\n" +
                "print nowMs > 0L, nowNs > 0L;\n" +
                "long fixedMs = 1700000000123L;\n" +
                "print Time.formatIso(fixedMs);\n" +
                "DateTime dt = DateTime.fromMillis(fixedMs);\n" +
                "print dt.year(), dt.month(), dt.day(), dt.hour(), dt.minute(), dt.second();\n" +
                "print dt.toIsoString();\n";

            string expected =
                "true true\n" +
                "2023-11-14T22:13:20.123Z\n" +
                "2023 11 14 22 13 20\n" +
                "2023-11-14T22:13:20.123Z\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "v02_time.era"), "Time & DateTime");
        }
    }
}
