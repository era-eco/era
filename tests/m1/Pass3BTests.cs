using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Gc;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class Pass3BTests
    {
        private static ErabModule CompileToModule(string source)
        {
            List<Token> tokens = new Lexer("pass3b.era", source).Tokenize();
            ProgramNode ast = new Parser(tokens).ParseProgram();
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            return BytecodeEmitter.Emit(resolved);
        }

        private static VirtualMachine CompileRoundTripAndExecute(
            string source,
            out string normalizedStdout,
            int gcThreshold)
        {
            ErabModule compiled = CompileToModule(source);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(
                loaded,
                sw,
                VirtualMachine.DefaultMaxCallDepth,
                VirtualMachine.DefaultMaxExecutionSteps,
                gcThreshold);
            vm.Execute();
            normalizedStdout = sw.ToString().Replace("\r\n", "\n");
            return vm;
        }

        private static string CompileRoundTripAndExecute(string source)
        {
            string stdout;
            CompileRoundTripAndExecute(source, out stdout, GcHeap.DefaultCollectionThreshold);
            return stdout;
        }

        private static void AssertHasDiagnosticCode(ErabModule module, string expectedCode)
        {
            List<ValidationDiagnostic> diagnostics;
            bool ok = ErabValidator.TryValidate(module, out diagnostics);
            Assert.False(ok, "Expected validation failure with " + expectedCode);
            for (int i = 0; i < diagnostics.Count; i++)
            {
                if (diagnostics[i].Code == expectedCode)
                {
                    return;
                }
            }
            string found = diagnostics.Count > 0 ? diagnostics[0].ToString() : "<none>";
            Assert.Fail("Expected diagnostic code " + expectedCode + ", got: " + found);
        }

        private static void AssertVmTraps(string source, string expectedSubstring)
        {
            bool trapped = false;
            try
            {
                CompileRoundTripAndExecute(source);
            }
            catch (VmRuntimeException ex)
            {
                Assert.Contains(expectedSubstring.ToLowerInvariant(), ex.Message.ToLowerInvariant(), "Unexpected VM trap message: " + ex.Message);
                trapped = true;
            }
            Assert.True(trapped, "Expected VmRuntimeException for source:\n" + source);
        }

        private static string FindRepoRoot()
        {
            string dir = Environment.CurrentDirectory;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "erac.cmd")) &&
                    File.Exists(Path.Combine(dir, "era.cmd")))
                {
                    return dir;
                }
                DirectoryInfo parent = Directory.GetParent(dir);
                dir = parent != null ? parent.FullName : null;
            }
            Assert.Fail("Could not locate ERA repository root containing erac.cmd and era.cmd.");
            return null;
        }

        private static int RunCmdTool(string cmdName, string workingDir, string arg1, out string stdOut, out string stdErr)
        {
            string cmdPath = Path.Combine(FindRepoRoot(), cmdName);
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = cmdPath;
            psi.Arguments = "\"" + arg1 + "\"";
            psi.WorkingDirectory = workingDir;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;

            using (Process proc = Process.Start(psi))
            {
                string capturedOut = string.Empty;
                System.Threading.Thread t = new System.Threading.Thread(delegate()
                {
                    capturedOut = proc.StandardOutput.ReadToEnd();
                });
                t.Start();
                stdErr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(60000), cmdName + " timed out.");
                t.Join();
                stdOut = capturedOut;
                return proc.ExitCode;
            }
        }

        [Test]
        public void Strings_LiteralsEscapesConcatEqualityLenByteAtSlice()
        {
            string src =
                "function greet using string name returns string {\n" +
                "    return \"Hello, \" + name + \"!\";\n" +
                "}\n" +
                "\n" +
                "string msg = greet(\"ERA\");\n" +
                "print msg;\n" +
                "print msg == \"Hello, \" + \"ERA!\";\n" +
                "print msg != \"other\";\n" +
                "print msg.length;\n" +
                "print \"ABC\".byteAt(0);\n" +
                "print msg.slice(7, 3);\n" +
                "print \"line1\\t\\\"ok\\\"\\\\done\";\n" +
                "string emptyRef = null;\n" +
                "print emptyRef == null;\n" +
                "print null == emptyRef;\n" +
                "print msg == null;\n" +
                "print emptyRef;\n";

            string expected =
                "Hello, ERA!\n" +
                "true\n" +
                "true\n" +
                "11\n" +
                "65\n" +
                "ERA\n" +
                "line1\t\"ok\"\\done\n" +
                "true\n" +
                "true\n" +
                "false\n" +
                "null\n";

            string actual = CompileRoundTripAndExecute(src);
            Assert.Equal(expected, actual, "String operations output mismatch");
        }

        [Test]
        public void Lists_AddGetSetLengthAndNestedLists()
        {
            string src =
                "function sumList using List<number> nums returns number {\n" +
                "    number total = 0;\n" +
                "    loop number i = 0; i < nums.length; i++ {\n" +
                "        total = total + nums.get(i);\n" +
                "    }\n" +
                "    return total;\n" +
                "}\n" +
                "\n" +
                "List<number> xs = new List<number>();\n" +
                "xs.add(10);\n" +
                "xs.add(20);\n" +
                "xs.add(30);\n" +
                "xs.set(1, 25);\n" +
                "print xs.length;\n" +
                "print sumList(xs);\n" +
                "\n" +
                "List<string> words = new List<string>();\n" +
                "words.add(\"alpha\");\n" +
                "words.add(\"beta\");\n" +
                "print words.get(0) + \"-\" + words.get(1);\n" +
                "\n" +
                "List<List<number>> matrix = new List<List<number>>();\n" +
                "matrix.add(xs);\n" +
                "print matrix.get(0).get(2);\n";

            string actual = CompileRoundTripAndExecute(src);
            Assert.Equal("3\n65\nalpha-beta\n30\n", actual, "List operations output mismatch");
        }

        [Test]
        public void Types_FieldsConstructorsMethodsSelfRefAndDefaultCtor()
        {
            string src =
                "type Point {\n" +
                "    number x;\n" +
                "    number y;\n" +
                "}\n" +
                "\n" +
                "type Car {\n" +
                "    string brand;\n" +
                "    number speed;\n" +
                "\n" +
                "    Car using string b and number s {\n" +
                "        set brand = b;\n" +
                "        set speed = s;\n" +
                "    }\n" +
                "\n" +
                "    function boost returns number {\n" +
                "        return 10;\n" +
                "    }\n" +
                "\n" +
                "    function accelerate using number delta returns void {\n" +
                "        set speed = speed + delta + boost();\n" +
                "    }\n" +
                "\n" +
                "    function summary returns string {\n" +
                "        return this.brand;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "type Node {\n" +
                "    number val;\n" +
                "    Node next;\n" +
                "\n" +
                "    Node using number v {\n" +
                "        set val = v;\n" +
                "        set next = null;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "Point p = new Point();\n" +
                "p.x = 7;\n" +
                "p.y = 8;\n" +
                "print p.x + p.y;\n" +
                "\n" +
                "Car c = new Car(\"Apex\", 50);\n" +
                "c.accelerate(20);\n" +
                "print c.summary();\n" +
                "print c.speed;\n" +
                "c.speed = 99;\n" +
                "print c.speed;\n" +
                "\n" +
                "Node n1 = new Node(1);\n" +
                "Node n2 = new Node(2);\n" +
                "n1.next = n2;\n" +
                "n2.next = n1;\n" +
                "print n1.next.next.val;\n";

            string actual = CompileRoundTripAndExecute(src);
            Assert.Equal("15\nApex\n80\n99\n1\n", actual, "Type fields/constructors/methods mismatch");
        }

        [Test]
        public void GcHeap_MarkAndSweep_HandlesCyclesAndSlotReuse()
        {
            var heap = new GcHeap(4);
            var n1 = new EraInstanceObj(0, 1);
            var n2 = new EraInstanceObj(0, 1);
            int id1 = heap.AllocateManaged(n1, null);
            int id2 = heap.AllocateManaged(n2, null);
            n1.Fields[0] = EraValue.FromObject(id2);
            n2.Fields[0] = EraValue.FromObject(id1); // live cycle reachable from id1

            // Allocate dead cyclic pair + string
            var g1 = new EraInstanceObj(0, 1);
            var g2 = new EraInstanceObj(0, 1);
            int gid1 = heap.AllocateManaged(g1, null);
            int gid2 = heap.AllocateManaged(g2, null);
            g1.Fields[0] = EraValue.FromObject(gid2);
            g2.Fields[0] = EraValue.FromObject(gid1);
            heap.AllocateString("garbage", null);

            Assert.Equal(5, heap.LiveObjectCount, "Initial live count before sweep");

            heap.Collect(new EraValue[] { EraValue.FromObject(id1) });
            Assert.Equal(2, heap.LiveObjectCount, "Reachable cycle survives collection");
            Assert.Equal(3L, heap.TotalFreed, "Dead cycle and garbage string reclaimed");
            Assert.Equal(3, heap.FreeSlotCount, "Reclaimed slots queued for reuse");

            int reusedId = heap.AllocateString("reused", null);
            Assert.True(reusedId < 5, "New allocation reuses a reclaimed slot");
            Assert.Equal(3, heap.LiveObjectCount, "Live count incremented after reuse");
        }

        [Test]
        public void MarkAndSweepGc_StressTest_10000Allocations_ReclaimsAndPreservesLiveObjects()
        {
            string src =
                "type Item {\n" +
                "    number id;\n" +
                "    string label;\n" +
                "\n" +
                "    Item using number n and string lbl {\n" +
                "        set id = n;\n" +
                "        set label = lbl;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "List<Item> kept = new List<Item>();\n" +
                "loop number k = 0; k < 5; k++ {\n" +
                "    kept.add(new Item(k, \"live\"));\n" +
                "}\n" +
                "\n" +
                "string sink = \"init\";\n" +
                "loop number i = 0; i < 10000; i++ {\n" +
                "    string s1 = \"temp_\";\n" +
                "    string s2 = s1 + \"work\";\n" +
                "    Item tempItem = new Item(i, s2);\n" +
                "    sink = tempItem.label;\n" +
                "}\n" +
                "\n" +
                "print sink;\n" +
                "print kept.length;\n" +
                "print kept.get(4).id;\n" +
                "print kept.get(4).label;\n";

            string stdout;
            VirtualMachine vm = CompileRoundTripAndExecute(src, out stdout, GcHeap.DefaultCollectionThreshold);
            Assert.Equal("temp_work\n5\n4\nlive\n", stdout, "Live objects must survive GC stress loop");
            Assert.True(vm.Heap.TotalAllocated > 10000L, "Expected >10000 allocations, actual " + vm.Heap.TotalAllocated);
            Assert.True(vm.Heap.TotalCollections >= 10L, "Expected multiple automatic GC collections, actual " + vm.Heap.TotalCollections);
            Assert.True(vm.Heap.TotalFreed >= 9000L, "Expected >=9000 freed garbage objects, actual " + vm.Heap.TotalFreed);
            Assert.True(vm.Heap.ObjectCount < 600, "Expected bounded heap slot growth via free-slot reuse, actual " + vm.Heap.ObjectCount);
        }

        [Test]
        public void RuntimeTraps_NullAndBounds()
        {
            AssertVmTraps(
                "type Box { number v; }\nBox b = null;\nprint b.v;\n",
                "null");
            AssertVmTraps(
                "string s = null;\nprint s.length;\n",
                "null");
            AssertVmTraps(
                "List<number> xs = new List<number>();\nprint xs.get(0);\n",
                "bounds");
            AssertVmTraps(
                "List<number> xs = new List<number>();\nxs.add(1);\nxs.set(1, 2);\n",
                "bounds");
            AssertVmTraps(
                "print \"abc\".byteAt(3);\n",
                "bounds");
            AssertVmTraps(
                "print \"abc\".slice(2, 5);\n",
                "bounds");
            AssertVmTraps(
                "List<number> xs = new List<number>();\nxs.add(10);\nprint xs.get(0.5);\n",
                "bounds");
        }

        [Test]
        public void LexParseSema_RejectInvalidM3ReferenceConstructs()
        {
            string[] lexBad = new string[]
            {
                "string s = \"unterminated\n",
                "string s = \"bad\\q\";\n"
            };
            for (int i = 0; i < lexBad.Length; i++)
            {
                bool threw = false;
                try
                {
                    new Lexer("lexbad.era", lexBad[i]).Tokenize();
                }
                catch (LexerException)
                {
                    threw = true;
                }
                Assert.True(threw, "Expected LexerException for case " + i);
            }

            string[] semaBad = new string[]
            {
                "string s = 123;\n",
                "number n = \"hi\";\n",
                "string bad = \"a\" + 1;\n",
                "x = null;\n",
                "List<number> xs = new List<number>();\nxs.add(\"nope\");\n",
                "type A { number x; }\nA a = new A();\nprint a.missing;\n",
                "type A { number x; }\nA a = new A(1);\n",
                "set x = 1;\n"
            };
            for (int i = 0; i < semaBad.Length; i++)
            {
                bool threw = false;
                try
                {
                    CompileToModule(semaBad[i]);
                }
                catch (SemanticException)
                {
                    threw = true;
                }
                Assert.True(threw, "Expected SemanticException for case " + i + ": " + semaBad[i]);
            }
        }

        [Test]
        public void ErabV11_TypeMetadataRoundTrip_And_AdversarialValidatorRejections()
        {
            string src =
                "type Widget {\n" +
                "    number count;\n" +
                "    string tag;\n" +
                "    Widget using number c and string t {\n" +
                "        set count = c;\n" +
                "        set tag = t;\n" +
                "    }\n" +
                "}\n" +
                "Widget w = new Widget(3, \"ok\");\n" +
                "print w.tag;\n";

            ErabModule mod = CompileToModule(src);
            Assert.Equal(1, mod.Types.Count, "Compiled module type count");
            byte[] bytes = ErabWriter.Serialize(mod);
            ErabModule loaded = ErabReader.Deserialize(bytes);
            Assert.Equal(1, loaded.Types.Count, "Round-tripped type count");
            Assert.Equal(2, loaded.Types[0].Fields.Count, "Round-tripped field count");

            bool hasNewObj = false;
            bool hasLoads = false;
            bool hasGetField = false;
            for (int i = 0; i < loaded.Instructions.Count; i++)
            {
                if (loaded.Instructions[i].Op == Opcode.NEWOBJ) hasNewObj = true;
                if (loaded.Instructions[i].Op == Opcode.LOADS) hasLoads = true;
                if (loaded.Instructions[i].Op == Opcode.GETFIELD) hasGetField = true;
            }
            Assert.True(hasNewObj, "Expected NEWOBJ opcode in compiled module");
            Assert.True(hasLoads, "Expected LOADS opcode in compiled module");
            Assert.True(hasGetField, "Expected GETFIELD opcode in compiled module");

            // 1. NEWOBJ type out of bounds
            ErabModule badNewObj = new ErabModule();
            badNewObj.MinorVersion = 1;
            uint fnSym = badNewObj.InternSymbol("f");
            badNewObj.Functions.Add(new FunctionEntry(fnSym, 0, ReturnKind.Void, 1, 0, 2));
            badNewObj.Instructions.Add(new Instruction(Opcode.NEWOBJ, 0, 0));
            badNewObj.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badNewObj, "ERAB_TYPE_OUT_OF_BOUNDS");

            // 2. LOADS pointing to numeric constant
            ErabModule badLoads = new ErabModule();
            badLoads.MinorVersion = 1;
            uint f2 = badLoads.InternSymbol("f");
            ushort numConst = badLoads.AddNumberConstant(5);
            badLoads.Functions.Add(new FunctionEntry(f2, 0, ReturnKind.Void, 1, 0, 2));
            badLoads.Instructions.Add(new Instruction(Opcode.LOADS, 0, numConst));
            badLoads.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badLoads, "ERAB_CONST_NOT_STRING");

            // 3. Duplicate type name
            ErabModule dupType = new ErabModule();
            dupType.MinorVersion = 1;
            uint tSym = dupType.InternSymbol("Dup");
            dupType.Types.Add(new ErabTypeDesc(tSym));
            dupType.Types.Add(new ErabTypeDesc(tSym));
            AssertHasDiagnosticCode(dupType, "ERAB_DUPLICATE_TYPE_NAME");

            // 4. GETFIELD on wrong known type field
            ErabModule badField = new ErabModule();
            badField.MinorVersion = 1;
            uint tName = badField.InternSymbol("OnlyNum");
            uint fName = badField.InternSymbol("n");
            var td = new ErabTypeDesc(tName);
            td.Fields.Add(new ErabFieldDesc(fName, ErabValueKind.Number));
            badField.Types.Add(td);
            uint f4 = badField.InternSymbol("f");
            badField.Functions.Add(new FunctionEntry(f4, 0, ReturnKind.Void, 2, 0, 3));
            badField.Instructions.Add(new Instruction(Opcode.NEWOBJ, 0, 0));
            badField.Instructions.Add(new Instruction(Opcode.GETFIELD, (byte)ErabValueKind.Bool, 1, 0, 0));
            badField.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badField, "ERAB_TYPE_MISMATCH");

            // 5. Invalid NEWLIST Aux kind (Void)
            ErabModule badList = new ErabModule();
            badList.MinorVersion = 1;
            uint f5 = badList.InternSymbol("f");
            badList.Functions.Add(new FunctionEntry(f5, 0, ReturnKind.Void, 1, 0, 2));
            badList.Instructions.Add(new Instruction(Opcode.NEWLIST, (byte)ErabValueKind.Void, 0, 0, 0));
            badList.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badList, "ERAB_INVALID_OPERAND");
        }

        [Test]
        public void Cli_EndToEnd_FullM3Showcase()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "era_p3b_cli_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string srcPath = Path.Combine(tempDir, "showcase.era");
                string erabPath = Path.Combine(tempDir, "showcase.erab");
                string src =
                    "type TaskItem {\n" +
                    "    string title;\n" +
                    "    boolean done;\n" +
                    "    TaskItem using string t {\n" +
                    "        set title = t;\n" +
                    "        set done = false;\n" +
                    "    }\n" +
                    "    function complete returns void {\n" +
                    "        set done = true;\n" +
                    "    }\n" +
                    "}\n" +
                    "\n" +
                    "List<TaskItem> tasks = new List<TaskItem>();\n" +
                    "tasks.add(new TaskItem(\"Lexer\"));\n" +
                    "tasks.add(new TaskItem(\"VM GC\"));\n" +
                    "tasks.get(1).complete();\n" +
                    "\n" +
                    "loop number i = 0; i < tasks.length; i++ {\n" +
                    "    TaskItem item = tasks.get(i);\n" +
                    "    if item.done {\n" +
                    "        print item.title + \":done\";\n" +
                    "    } else {\n" +
                    "        print item.title + \":todo\";\n" +
                    "    }\n" +
                    "}\n";

                File.WriteAllText(srcPath, src, new UTF8Encoding(false));

                string cOut;
                string cErr;
                int cExit = RunCmdTool("erac.cmd", tempDir, srcPath, out cOut, out cErr);
                Assert.Equal(0, cExit, "erac failed: " + cErr);
                Assert.True(File.Exists(erabPath), "Expected .erab output");

                string rOut;
                string rErr;
                int rExit = RunCmdTool("era.cmd", tempDir, erabPath, out rOut, out rErr);
                Assert.Equal(0, rExit, "era failed: " + rErr);
                Assert.Equal("Lexer:todo\nVM GC:done\n", rOut.Replace("\r\n", "\n"), "CLI M3 showcase output");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }
                }
                catch
                {
                }
            }
        }
    }
}
