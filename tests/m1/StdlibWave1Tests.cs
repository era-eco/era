using System.IO;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class StdlibWave1Tests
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
        public void Stats_Descriptive_And_ErrorHandling()
        {
            string src =
                "use Stats\n" +
                "List of double vals = new List of double();\n" +
                "vals.add(10.0); vals.add(2.0); vals.add(8.0); vals.add(4.0); vals.add(6.0);\n" +
                "print Stats.mean(vals);\n" +
                "print Stats.median(vals);\n" +
                "print vals.get(0);\n" +
                "print Stats.variance(vals);\n" +
                "print Stats.stdev(vals) > 3.16 && Stats.stdev(vals) < 3.17;\n" +
                "print Stats.minVal(vals), Stats.maxVal(vals), Stats.rangeVal(vals);\n" +
                "print Stats.percentile(vals, 0.0), Stats.percentile(vals, 50.0), Stats.percentile(vals, 100.0);\n" +
                "print Stats.percentile(vals, 25.0), Stats.percentile(vals, 75.0);\n" +
                "\n" +
                "List of double evenVals = new List of double();\n" +
                "evenVals.add(1.0); evenVals.add(2.0); evenVals.add(3.0); evenVals.add(4.0);\n" +
                "print Stats.median(evenVals);\n" +
                "\n" +
                "List of double xs = new List of double();\n" +
                "xs.add(1.0); xs.add(2.0); xs.add(3.0); xs.add(4.0);\n" +
                "List of double ys = new List of double();\n" +
                "ys.add(2.0); ys.add(4.0); ys.add(6.0); ys.add(8.0);\n" +
                "print Stats.covariance(xs, ys) > 3.333 && Stats.covariance(xs, ys) < 3.334;\n" +
                "print Stats.correlation(xs, ys) > 0.9999 && Stats.correlation(xs, ys) < 1.0001;\n" +
                "\n" +
                "bool caughtEmpty = false;\n" +
                "List of double emptyVals = new List of double();\n" +
                "try {\n" +
                "    Stats.mean(emptyVals);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtEmpty = true;\n" +
                "}\n" +
                "print caughtEmpty;\n";

            string expected =
                "6\n" +
                "6\n" +
                "10\n" +
                "10\n" +
                "true\n" +
                "2 10 8\n" +
                "2 6 10\n" +
                "4 8\n" +
                "2.5\n" +
                "true\n" +
                "true\n" +
                "true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_stats.era"), "Stats module");
        }

        [Test]
        public void Text_Helpers_And_Levenshtein()
        {
            string src =
                "use Text\n" +
                "print Text.isBlank(\"\"), Text.isBlank(\"  \\t\\r\\n \"), Text.isBlank(\"hi\");\n" +
                "print Text.capitalize(\"hELLO\");\n" +
                "print Text.titleCase(\"hELLO   wORLD\\tERA\");\n" +
                "print Text.padLeft(\"7\", 4, \"0\");\n" +
                "print Text.padRight(\"hi\", 5, \".\");\n" +
                "print Text.repeat(\"ab\", 3);\n" +
                "print Text.countOccurrences(\"abababa\", \"aba\");\n" +
                "print Text.truncate(\"hello world\", 8, \"...\");\n" +
                "print Text.truncate(\"short\", 10, \"...\");\n" +
                "List of String ls = Text.lines(\"a\\r\\nb\\nc\\n\");\n" +
                "print ls.length, ls.get(0), ls.get(1), ls.get(2);\n" +
                "List of String ws = Text.words(\"  one\\ttwo   three\\nfour \");\n" +
                "print ws.length, ws.get(0), ws.get(1), ws.get(2), ws.get(3);\n" +
                "print Text.levenshtein(\"kitten\", \"sitting\"), Text.levenshtein(\"\", \"abc\");\n" +
                "\n" +
                "bool caughtNeg = false;\n" +
                "try {\n" +
                "    Text.repeat(\"x\", -1);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtNeg = true;\n" +
                "}\n" +
                "print caughtNeg;\n";

            string expected =
                "true true false\n" +
                "Hello\n" +
                "Hello   World\tEra\n" +
                "0007\n" +
                "hi...\n" +
                "ababab\n" +
                "2\n" +
                "hello...\n" +
                "short\n" +
                "3 a b c\n" +
                "4 one two three four\n" +
                "3 3\n" +
                "true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_text.era"), "Text module");
        }

        [Test]
        public void Paths_Normalize_Join_And_Inspect()
        {
            string src =
                "use Path\n" +
                "print Paths.normalize(\"a//b/./c/../d\\\\e\");\n" +
                "print Paths.normalize(\"/a/b/../c\");\n" +
                "print Paths.normalize(\"../a/../b\");\n" +
                "print Paths.normalize(\"C:\\\\Users\\\\dev\\\\..\\\\era\");\n" +
                "print Paths.join(\"src/lib\", \"../core/main.era\");\n" +
                "print Paths.join(\"src/lib\", \"/etc/config\");\n" +
                "print Paths.basename(\"/var/log/app.log\");\n" +
                "print Paths.basename(\"a/b/\");\n" +
                "print Paths.dirname(\"/var/log/app.log\");\n" +
                "print Paths.dirname(\"file.txt\");\n" +
                "print Paths.dirname(\"/root\");\n" +
                "print Paths.stem(\"/tmp/archive.tar.gz\"), Paths.extension(\"/tmp/archive.tar.gz\");\n" +
                "print Paths.stem(\".gitignore\"), \"[\" + Paths.extension(\".gitignore\") + \"]\";\n" +
                "print Paths.isAbsolute(\"/a\"), Paths.isAbsolute(\"C:\\\\a\"), Paths.isAbsolute(\"a/b\");\n";

            string expected =
                "a/b/d/e\n" +
                "/a/c\n" +
                "../b\n" +
                "C:/Users/era\n" +
                "src/core/main.era\n" +
                "/etc/config\n" +
                "app.log\n" +
                "b\n" +
                "/var/log\n" +
                ".\n" +
                "/\n" +
                "archive.tar .gz\n" +
                ".gitignore []\n" +
                "true true false\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_paths.era"), "Paths module");
        }

        [Test]
        public void IterTools_Sequences()
        {
            string src =
                "use IterTools\n" +
                "List of int up = IterTools.rangeStep(0, 10, 3);\n" +
                "print up.length, up.get(0), up.get(1), up.get(2), up.get(3);\n" +
                "List of int down = IterTools.rangeStep(5, -1, -2);\n" +
                "print down.length, down.get(0), down.get(1), down.get(2);\n" +
                "\n" +
                "List of int nums = IterTools.rangeStep(1, 6, 1);\n" +
                "List of List of int chunks = IterTools.chunkedInts(nums, 2);\n" +
                "print chunks.length, chunks.get(0).length, chunks.get(2).length, chunks.get(2).get(0);\n" +
                "List of int taken = IterTools.takeInts(nums, 3);\n" +
                "print taken.length, taken.get(0), taken.get(2);\n" +
                "List of int dropped = IterTools.dropInts(nums, 3);\n" +
                "print dropped.length, dropped.get(0), dropped.get(1);\n" +
                "List of int acc = IterTools.accumulateInts(nums);\n" +
                "print acc.get(0), acc.get(1), acc.get(2), acc.get(3), acc.get(4);\n" +
                "List of int rev = IterTools.reverseInts(nums);\n" +
                "print rev.get(0), rev.get(4), nums.get(0);\n" +
                "\n" +
                "List of String left = new List of String();\n" +
                "left.add(\"a\"); left.add(\"b\"); left.add(\"c\");\n" +
                "List of String right = new List of String();\n" +
                "right.add(\"1\"); right.add(\"2\");\n" +
                "List of List of String zipped = IterTools.zipPairsStr(left, right);\n" +
                "print zipped.length, zipped.get(0).get(0) + zipped.get(0).get(1), zipped.get(1).get(0) + zipped.get(1).get(1);\n" +
                "\n" +
                "bool caughtZero = false;\n" +
                "try {\n" +
                "    IterTools.rangeStep(0, 5, 0);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtZero = true;\n" +
                "}\n" +
                "print caughtZero;\n";

            string expected =
                "4 0 3 6 9\n" +
                "3 5 3 1\n" +
                "3 2 1 5\n" +
                "3 1 3\n" +
                "2 4 5\n" +
                "1 3 6 10 15\n" +
                "5 1 1\n" +
                "2 a1 b2\n" +
                "true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_itertools.era"), "IterTools module");
        }

        [Test]
        public void Test_Report_And_Assertions()
        {
            string src =
                "use Test\n" +
                "TestReport r = new TestReport();\n" +
                "print Assertions.assertEqualInt(r, 42, 42, \"intEq\");\n" +
                "print Assertions.assertEqualStr(r, \"era\", \"era\", \"strEq\");\n" +
                "print Assertions.assertTrue(r, true, \"isTrue\");\n" +
                "print Assertions.assertFalse(r, false, \"isFalse\");\n" +
                "print Assertions.assertApprox(r, 3.1415, 3.1416, 0.001, \"pi\");\n" +
                "print r.allPassed(), r.passedCount(), r.failedCount(), r.totalCount();\n" +
                "print r.summary();\n" +
                "print Assertions.assertEqualInt(r, 1, 2, \"mismatch\");\n" +
                "print r.allPassed(), r.failedCount(), r.getFailures().length;\n" +
                "r.reset();\n" +
                "print r.totalCount(), r.allPassed();\n";

            string expected =
                "true\n" +
                "true\n" +
                "true\n" +
                "true\n" +
                "true\n" +
                "true 5 0 5\n" +
                "Passed: 5, Failed: 0\n" +
                "false\n" +
                "false 1 1\n" +
                "0 true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_test.era"), "Test module");
        }

        [Test]
        public void Ini_Parse_Lookup_And_Errors()
        {
            string src =
                "use era.data.ini\n" +
                "String doc = \"; top comment\\n\" +\n" +
                "    \"name = era\\n\" +\n" +
                "    \"# hash comment\\n\" +\n" +
                "    \"[server]\\n\" +\n" +
                "    \"host = localhost ; inline\\n\" +\n" +
                "    \"port = 8080 # default\\n\" +\n" +
                "    \"color = #ff0000\\n\" +\n" +
                "    \"title = \\\"Hello # World\\\"\\n\";\n" +
                "StringMap<String> cfg = Ini.parse(doc);\n" +
                "print Ini.get(cfg, \"\", \"name\", \"?\");\n" +
                "print Ini.get(cfg, \"server\", \"host\", \"?\");\n" +
                "print Ini.get(cfg, \"server\", \"port\", \"?\");\n" +
                "print Ini.get(cfg, \"server\", \"color\", \"?\");\n" +
                "print Ini.get(cfg, \"server\", \"title\", \"?\");\n" +
                "print Ini.hasKey(cfg, \"server\", \"port\"), Ini.hasKey(cfg, \"server\", \"missing\");\n" +
                "print Ini.get(cfg, \"server\", \"missing\", \"fallback\");\n" +
                "\n" +
                "bool caughtBadSec = false;\n" +
                "try {\n" +
                "    Ini.parse(\"[unclosed\\nk=v\");\n" +
                "} catch ParseError as err {\n" +
                "    caughtBadSec = true;\n" +
                "}\n" +
                "print caughtBadSec;\n";

            string expected =
                "era\n" +
                "localhost\n" +
                "8080\n" +
                "#ff0000\n" +
                "Hello # World\n" +
                "true false\n" +
                "fallback\n" +
                "true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_ini.era"), "era.data.ini module");
        }

        [Test]
        public void Toml_Parse_TypedGetters_And_Errors()
        {
            string src =
                "use era.data.toml\n" +
                "String doc = \"# config\\n\" +\n" +
                "    \"title = \\\"ERA Demo\\\" # header\\n\" +\n" +
                "    \"[db]\\n\" +\n" +
                "    \"host = '127.0.0.1'\\n\" +\n" +
                "    \"port = 5_432\\n\" +\n" +
                "    \"ratio = 1.5\\n\" +\n" +
                "    \"enabled = true\\n\" +\n" +
                "    \"debug = false\\n\";\n" +
                "StringMap<String> cfg = Toml.parse(doc);\n" +
                "print Toml.getString(cfg, \"\", \"title\", \"?\");\n" +
                "print Toml.getString(cfg, \"db\", \"host\", \"?\");\n" +
                "print Toml.getInt(cfg, \"db\", \"port\", 0);\n" +
                "print Toml.getDouble(cfg, \"db\", \"ratio\", 0.0);\n" +
                "print Toml.getBool(cfg, \"db\", \"enabled\", false);\n" +
                "print Toml.getBool(cfg, \"db\", \"debug\", true);\n" +
                "print Toml.hasKey(cfg, \"db\", \"port\"), Toml.hasKey(cfg, \"db\", \"missing\");\n" +
                "print Toml.getInt(cfg, \"db\", \"missing\", 99);\n" +
                "\n" +
                "bool caughtBadVal = false;\n" +
                "try {\n" +
                "    Toml.parse(\"x = notavalue\");\n" +
                "} catch ParseError as err {\n" +
                "    caughtBadVal = true;\n" +
                "}\n" +
                "print caughtBadVal;\n";

            string expected =
                "ERA Demo\n" +
                "127.0.0.1\n" +
                "5432\n" +
                "1.5\n" +
                "true\n" +
                "false\n" +
                "true false\n" +
                "99\n" +
                "true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_toml.era"), "era.data.toml module");
        }
    }
}
