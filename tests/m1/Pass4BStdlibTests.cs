using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class Pass4BStdlibTests
    {
        private sealed class RecordingVmHost : IVmHost
        {
            private readonly string[] _args;
            private readonly TextReader _stdin;
            private readonly Dictionary<string, string> _env;
            private readonly Random _rng = new Random(12345);
            public readonly List<int> WrittenBytes = new List<int>();

            public RecordingVmHost(string[] args, string stdinText, Dictionary<string, string> env)
            {
                _args = args ?? new string[0];
                _stdin = new StringReader(stdinText ?? string.Empty);
                _env = env ?? new Dictionary<string, string>(StringComparer.Ordinal);
            }

            public double ClockMillis()
            {
                return 1730000000123.0;
            }

            public double ClockNanos()
            {
                return 987654321.0;
            }

            public string GetEnv(string name)
            {
                string val;
                return _env.TryGetValue(name, out val) ? val : null;
            }

            public int ArgCount { get { return _args.Length; } }

            public string GetArg(int index)
            {
                if (index < 0 || index >= _args.Length)
                {
                    throw new VmRuntimeException("Arg index out of range");
                }
                return _args[index];
            }

            public string ReadLine()
            {
                return _stdin.ReadLine();
            }

            public int ReadByte()
            {
                return _stdin.Read();
            }

            public void WriteByte(int value)
            {
                WrittenBytes.Add(value & 0xFF);
            }

            public bool FileExists(string path)
            {
                return File.Exists(path);
            }

            public string ReadFileText(string path)
            {
                return File.ReadAllText(path, Encoding.UTF8);
            }

            public void WriteFileText(string path, string content)
            {
                File.WriteAllText(path, content, new UTF8Encoding(false));
            }

            public void AppendFileText(string path, string content)
            {
                File.AppendAllText(path, content, new UTF8Encoding(false));
            }

            public bool DeleteFile(string path)
            {
                if (!File.Exists(path)) return false;
                File.Delete(path);
                return true;
            }

            public byte[] ReadFileBytes(string path)
            {
                return File.ReadAllBytes(path);
            }

            public void WriteFileBytes(string path, byte[] bytes)
            {
                File.WriteAllBytes(path, bytes);
            }

            public double NextRandom()
            {
                return _rng.NextDouble();
            }
        }

        private static string CompileRoundTripAndRun(string source, string virtualPath)
        {
            return CompileRoundTripAndRun(source, virtualPath, new DefaultVmHost());
        }

        private static string CompileRoundTripAndRun(string source, string virtualPath, IVmHost host)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, virtualPath);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] bytes = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(bytes);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw, host);
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        private static string EscapeEraString(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        [Test]
        public void Stdlib_System_ArgsEnvClockAndExit()
        {
            Dictionary<string, string> env = new Dictionary<string, string>(StringComparer.Ordinal);
            env["ERA_TEST_ENV"] = "era-ready";
            RecordingVmHost host = new RecordingVmHost(new string[] { "alpha", "beta" }, string.Empty, env);

            string src =
                "use System\n" +
                "print System.currentTimeMillis();\n" +
                "print System.nanoTime();\n" +
                "print System.getenv(\"ERA_TEST_ENV\");\n" +
                "print System.argCount();\n" +
                "print System.arg(0) + \":\" + System.arg(1);\n" +
                "print \"line1\" + System.lineSeparator() + \"line2\";\n";

            string output = CompileRoundTripAndRun(src, "sys_test.era", host);
            Assert.Equal("1730000000123\n987654321\nera-ready\n2\nalpha:beta\nline1\nline2\n", output, "System stdlib");

            string exitSrc =
                "use System\n" +
                "print \"before\";\n" +
                "System.exit(42);\n" +
                "print \"after\";\n";

            ProgramNode ast = ModuleLoader.LoadSource(exitSrc, "sys_exit.era");
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule mod = ErabReader.Deserialize(ErabWriter.Serialize(BytecodeEmitter.Emit(resolved)));
            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(mod, sw, new DefaultVmHost());
            int? exitCode = null;
            try
            {
                vm.Execute();
            }
            catch (VmExitException ex)
            {
                exitCode = ex.ExitCode;
            }
            Assert.True(exitCode.HasValue, "Expected VmExitException from System.exit");
            Assert.Equal(42, exitCode.Value, "Exit code from System.exit");
            Assert.Equal("before\n", sw.ToString().Replace("\r\n", "\n"), "Output before System.exit");
        }

        [Test]
        public void Stdlib_Math_CoreAndTrigFunctions()
        {
            string src =
                "use Math\n" +
                "print Math.min(9, 4);\n" +
                "print Math.max(9, 4);\n" +
                "print Math.abs(-12);\n" +
                "print Math.sign(-7);\n" +
                "print Math.sign(0);\n" +
                "print Math.sign(8);\n" +
                "print Math.clamp(15, 0, 10);\n" +
                "print Math.isEven(14);\n" +
                "print Math.isOdd(15);\n" +
                "print Math.gcd(48, 18);\n" +
                "print Math.lcm(12, 18);\n" +
                "print Math.factorial(5);\n" +
                "print Math.sqrt(81);\n" +
                "print Math.pow(2, 10);\n" +
                "print Math.floor(3.9);\n" +
                "print Math.ceil(3.1);\n" +
                "print Math.round(3.6);\n" +
                "print Math.round(Math.log10(1000));\n" +
                "print Math.round(Math.sin(Math.toRadians(90)) * 100);\n" +
                "print Math.round(Math.cos(0) * 100);\n" +
                "print Math.round(Math.toDegrees(Math.atan2(1, 0)));\n" +
                "print Math.abs(Math.exp(0) - 1) < 0.0001;\n" +
                "print Math.abs(Math.log(Math.E) - 1) < 0.0001;\n" +
                "print Math.abs(Math.tan(0)) < 0.0001;\n" +
                "number r = Math.random();\n" +
                "print r >= 0 && r < 1;\n";

            string expected =
                "4\n9\n12\n-1\n0\n1\n10\ntrue\ntrue\n6\n36\n120\n9\n1024\n3\n4\n4\n3\n100\n100\n90\ntrue\ntrue\ntrue\ntrue\n";

            string output = CompileRoundTripAndRun(src, "math_test.era");
            Assert.Equal(expected, output, "Math stdlib");
        }

        [Test]
        public void Stdlib_Io_StringBuilder_Stdin_And_File()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "era_p4b_io_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string txtPath = EscapeEraString(Path.Combine(tempDir, "notes.txt"));
                string binPath = EscapeEraString(Path.Combine(tempDir, "raw.bin"));

                RecordingVmHost host = new RecordingVmHost(
                    new string[0],
                    "hello world\n  -42  +19\nA",
                    new Dictionary<string, string>());

                string src =
                    "use Io\n" +
                    "StringBuilder sb = new StringBuilder();\n" +
                    "sb.append(\"a\").append(null).appendLine(\"!\").appendNumber(42).appendBool(true).appendByte(90);\n" +
                    "print sb.count();\n" +
                    "print sb.toString();\n" +
                    "sb.clear();\n" +
                    "print sb.count();\n" +
                    "\n" +
                    "Io.print(\"X\");\n" +
                    "Io.printNumber(7);\n" +
                    "Io.println(\"\");\n" +
                    "Io.writeByte(65);\n" +
                    "print Io.readLine();\n" +
                    "print Io.readInt();\n" +
                    "print Io.readInt();\n" +
                    "print Io.readByte();\n" +
                    "\n" +
                    "string p = \"" + txtPath + "\";\n" +
                    "File.writeText(p, \"one\\r\\ntwo\\n\");\n" +
                    "File.appendText(p, \"three\");\n" +
                    "print File.exists(p);\n" +
                    "List<string> lines = File.readLines(p);\n" +
                    "print lines.length;\n" +
                    "print lines.get(0) + \"|\" + lines.get(1) + \"|\" + lines.get(2);\n" +
                    "print File.delete(p);\n" +
                    "print File.exists(p);\n" +
                    "\n" +
                    "string bp = \"" + binPath + "\";\n" +
                    "List<number> raw = new List<number>();\n" +
                    "raw.add(10); raw.add(200); raw.add(255);\n" +
                    "File.writeBytes(bp, raw);\n" +
                    "List<number> back = File.readBytes(bp);\n" +
                    "print back.length;\n" +
                    "print _str_from_number(back.get(0)) + \",\" + _str_from_number(back.get(1)) + \",\" + _str_from_number(back.get(2));\n" +
                    "File.delete(bp);\n";

                string output = CompileRoundTripAndRun(src, "io_test.era", host);
                string expected =
                    "7\n" +
                    "anull!\n" +
                    "42trueZ\n" +
                    "0\n" +
                    "X7\n" +
                    "hello world\n" +
                    "-42\n" +
                    "19\n" +
                    "65\n" +
                    "true\n" +
                    "3\n" +
                    "one|two|three\n" +
                    "true\n" +
                    "false\n" +
                    "3\n" +
                    "10,200,255\n";

                Assert.Equal(expected, output, "Io/StringBuilder/File output");
                Assert.Equal(1, host.WrittenBytes.Count, "Io.writeByte recorded count");
                Assert.Equal(65, host.WrittenBytes[0], "Io.writeByte byte value");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Test]
        public void Stdlib_Collections_Containers_Sorting_And_Search()
        {
            string src =
                "use Collections\n" +
                "\n" +
                "Optional<number> p = Optional.of(99);\n" +
                "Optional<number> e = Optional.empty<number>();\n" +
                "print p.isPresent();\n" +
                "print p.get();\n" +
                "print e.isPresent();\n" +
                "print e.orElse(7);\n" +
                "\n" +
                "Stack<number> st = new Stack<number>();\n" +
                "print st.isEmpty();\n" +
                "st.push(10); st.push(20); st.push(30);\n" +
                "print st.size();\n" +
                "print st.peek();\n" +
                "print st.pop();\n" +
                "print st.pop();\n" +
                "\n" +
                "Queue<string> q = new Queue<string>();\n" +
                "q.enqueue(\"a\"); q.enqueue(\"b\");\n" +
                "print q.dequeue();\n" +
                "q.enqueue(\"c\");\n" +
                "print q.peek();\n" +
                "print q.dequeue();\n" +
                "print q.dequeue();\n" +
                "print q.isEmpty();\n" +
                "\n" +
                "StringMap<number> map = new StringMap<number>();\n" +
                "loop number i = 0; i < 30; i++ {\n" +
                "    map.put(\"k\" + _str_from_number(i), i * 10);\n" +
                "}\n" +
                "map.put(\"k5\", 555);\n" +
                "print map.size();\n" +
                "print map.get(\"k5\");\n" +
                "print map.getOrDefault(\"nope\", -1);\n" +
                "print map.remove(\"k7\");\n" +
                "print map.remove(\"k7\");\n" +
                "print map.containsKey(\"k7\");\n" +
                "print map.size();\n" +
                "print map.keys().length;\n" +
                "\n" +
                "StringSet tagSet = new StringSet();\n" +
                "print tagSet.add(\"red\");\n" +
                "print tagSet.add(\"blue\");\n" +
                "print tagSet.add(\"red\");\n" +
                "print tagSet.size();\n" +
                "print tagSet.remove(\"blue\");\n" +
                "print tagSet.contains(\"blue\");\n" +
                "\n" +
                "List<number> nums = new List<number>();\n" +
                "nums.add(40); nums.add(10); nums.add(30); nums.add(20); nums.add(30);\n" +
                "Collections.sort(nums);\n" +
                "print _str_from_number(nums.get(0)) + \",\" + _str_from_number(nums.get(1)) + \",\" + _str_from_number(nums.get(4));\n" +
                "print Collections.binarySearch(nums, 30) >= 0;\n" +
                "print Collections.binarySearch(nums, 25);\n" +
                "print Collections.indexOf(nums, 30);\n" +
                "print Collections.lastIndexOf(nums, 30);\n" +
                "print Collections.contains(nums, 20);\n" +
                "print Collections.sum(nums);\n" +
                "print Collections.min(nums);\n" +
                "print Collections.max(nums);\n" +
                "Collections.sortWith(nums, (a, b) => b - a);\n" +
                "print _str_from_number(nums.get(0)) + \",\" + _str_from_number(nums.get(4));\n" +
                "Collections.reverse(nums);\n" +
                "print _str_from_number(nums.get(0)) + \",\" + _str_from_number(nums.get(4));\n" +
                "List<number> cp = Collections.copy(nums);\n" +
                "Collections.fill(cp, 9);\n" +
                "print Collections.sum(cp);\n" +
                "print Collections.sum(nums);\n";

            string expected =
                "true\n99\nfalse\n7\n" +
                "true\n3\n30\n30\n20\n" +
                "a\nb\nb\nc\ntrue\n" +
                "30\n555\n-1\ntrue\nfalse\nfalse\n29\n29\n" +
                "true\ntrue\nfalse\n2\ntrue\nfalse\n" +
                "10,20,40\ntrue\n-1\n2\n3\ntrue\n130\n10\n40\n" +
                "40,10\n10,40\n45\n130\n";

            string output = CompileRoundTripAndRun(src, "collections_test.era");
            Assert.Equal(expected, output, "Collections stdlib");

            // Empty stack pop traps at runtime
            string emptyPopSrc =
                "use Collections\n" +
                "Stack<number> s = new Stack<number>();\n" +
                "print s.pop();\n";
            bool trapped = false;
            try
            {
                CompileRoundTripAndRun(emptyPopSrc, "stack_trap.era");
            }
            catch (VmRuntimeException)
            {
                trapped = true;
            }
            Assert.True(trapped, "Expected VmRuntimeException on empty Stack.pop");
        }

        [Test]
        public void Stdlib_Stream_PipelineAndTerminalOps()
        {
            string src =
                "use Stream\n" +
                "use Collections\n" +
                "\n" +
                "List<number> squared = Stream.range(1, 11)\n" +
                "    .filter((n) => n % 2 == 0)\n" +
                "    .map<number>((n) => n * n)\n" +
                "    .skip(1)\n" +
                "    .take(3)\n" +
                "    .toList();\n" +
                "print squared.length;\n" +
                "print _str_from_number(squared.get(0)) + \",\" + _str_from_number(squared.get(1)) + \",\" + _str_from_number(squared.get(2));\n" +
                "\n" +
                "number total = Stream.of(squared).reduce<number>(100, (acc, x) => acc + x);\n" +
                "print total;\n" +
                "print Stream.of(squared).count();\n" +
                "print Stream.of(squared).anyMatch((x) => x > 50);\n" +
                "print Stream.of(squared).allMatch((x) => x > 10);\n" +
                "\n" +
                "Optional<number> first = Stream.of(squared).findFirst();\n" +
                "Optional<number> none = Stream.empty<number>().findFirst();\n" +
                "print first.get();\n" +
                "print none.isPresent();\n" +
                "\n" +
                "List<number> seeds = new List<number>();\n" +
                "seeds.add(1); seeds.add(3);\n" +
                "List<number> expanded = Stream.of(seeds)\n" +
                "    .flatMap<number>((x) => Stream.range(x, x + 2))\n" +
                "    .toList();\n" +
                "print _str_from_number(expanded.get(0)) + \",\" + _str_from_number(expanded.get(1)) + \",\" + _str_from_number(expanded.get(2)) + \",\" + _str_from_number(expanded.get(3));\n" +
                "\n" +
                "List<number> seen = new List<number>();\n" +
                "Stream.of(expanded).forEach((v) => {\n" +
                "    seen.add(v);\n" +
                "});\n" +
                "print Collections.sum(seen);\n";

            string expected =
                "3\n16,36,64\n216\n3\ntrue\ntrue\n16\nfalse\n1,2,3,4\n10\n";

            string output = CompileRoundTripAndRun(src, "stream_test.era");
            Assert.Equal(expected, output, "Stream stdlib");
        }

        [Test]
        public void Cli_EndToEnd_StdlibUseImports()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "era_p4b_cli_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string srcPath = Path.Combine(tempDir, "app.era");
                string erabPath = Path.Combine(tempDir, "app.erab");
                string src =
                    "use Math\n" +
                    "use Collections\n" +
                    "use Stream\n" +
                    "use Io\n" +
                    "\n" +
                    "List<number> xs = Stream.range(1, 6)\n" +
                    "    .map<number>((n) => Math.pow(n, 2))\n" +
                    "    .toList();\n" +
                    "Collections.reverse(xs);\n" +
                    "StringBuilder outSb = new StringBuilder();\n" +
                    "outSb.append(\"sum=\").appendNumber(Collections.sum(xs)).append(\",top=\").appendNumber(xs.get(0));\n" +
                    "Io.println(outSb.toString());\n";
                File.WriteAllText(srcPath, src, new UTF8Encoding(false));

                string eracCmd = Path.Combine(@"E:\Era", "erac.cmd");
                string eraCmd = Path.Combine(@"E:\Era", "era.cmd");

                int compCode;
                string compOut, compErr;
                RunCmdTool(eracCmd, tempDir, "\"" + srcPath + "\" -o \"" + erabPath + "\"", out compCode, out compOut, out compErr);
                Assert.Equal(0, compCode, "CLI erac stdlib exit code. StdErr: " + compErr);
                Assert.True(File.Exists(erabPath), "CLI erac wrote .erab");

                int runCode;
                string runOut, runErr;
                RunCmdTool(eraCmd, tempDir, "\"" + erabPath + "\"", out runCode, out runOut, out runErr);
                Assert.Equal(0, runCode, "CLI era stdlib exit code. StdErr: " + runErr);
                Assert.Equal("sum=55,top=25\n", runOut.Replace("\r\n", "\n"), "CLI stdlib stdout");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void RunCmdTool(string cmdPath, string workingDir, string argTail, out int exitCode, out string stdout, out string stderr)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            string comspec = Environment.GetEnvironmentVariable("ComSpec");
            psi.FileName = string.IsNullOrEmpty(comspec) ? "cmd.exe" : comspec;
            psi.Arguments = "/c \"\"" + cmdPath + "\" " + argTail + "\"";
            psi.WorkingDirectory = workingDir;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            using (Process proc = Process.Start(psi))
            {
                string o = string.Empty;
                string e = string.Empty;
                Thread t1 = new Thread(delegate() { o = proc.StandardOutput.ReadToEnd(); });
                Thread t2 = new Thread(delegate() { e = proc.StandardError.ReadToEnd(); });
                t1.Start();
                t2.Start();
                proc.WaitForExit();
                t1.Join();
                t2.Join();
                exitCode = proc.ExitCode;
                stdout = o;
                stderr = e;
            }
        }
    }
}
