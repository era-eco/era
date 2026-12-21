using System;
using System.Collections.Generic;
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
    public sealed class Pass4AModuleTests
    {
        private static ErabModule CompileSource(string source, string virtualPath, params string[] extraRoots)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, virtualPath, extraRoots);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            return BytecodeEmitter.Emit(resolved);
        }

        private static string CompileRoundTripAndRun(string source, string virtualPath, params string[] extraRoots)
        {
            ErabModule compiled = CompileSource(source, virtualPath, extraRoots);
            byte[] bytes = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(bytes);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw);
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        private static void AssertHasDiagnosticCode(ErabModule module, string expectedCode)
        {
            List<ValidationDiagnostic> diagnostics;
            bool ok = ErabValidator.TryValidate(module, out diagnostics);
            Assert.False(ok, "Expected validation failure with " + expectedCode);
            for (int i = 0; i < diagnostics.Count; i++)
            {
                if (diagnostics[i].Code == expectedCode) return;
            }
            string found = diagnostics.Count > 0 ? diagnostics[0].ToString() : "<none>";
            Assert.Fail("Expected diagnostic " + expectedCode + ", got: " + found);
        }

        [Test]
        public void UseImports_DiamondDepsAndCycleDetection()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "era_p4a_mod_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string basePath = Path.Combine(tempDir, "BaseUtil.era");
                string helperAPath = Path.Combine(tempDir, "HelperA.era");
                string helperBPath = Path.Combine(tempDir, "HelperB.era");
                string mainPath = Path.Combine(tempDir, "main.era");

                File.WriteAllText(basePath,
                    "type BaseBox<T> {\n" +
                    "    T item;\n" +
                    "    BaseBox using T v { set item = v; }\n" +
                    "    function getVal returns T { return item; }\n" +
                    "}\n",
                    new UTF8Encoding(false));

                File.WriteAllText(helperAPath,
                    "use BaseUtil\n" +
                    "type Alpha {\n" +
                    "    static function wrap using int n returns BaseBox<int> {\n" +
                    "        return new BaseBox<int>(n + 10);\n" +
                    "    }\n" +
                    "}\n",
                    new UTF8Encoding(false));

                File.WriteAllText(helperBPath,
                    "use \"./BaseUtil.era\"\n" +
                    "type Beta {\n" +
                    "    static int BONUS = 5;\n" +
                    "    static function addBonus using BaseBox<int> b returns int {\n" +
                    "        return b.getVal() + Beta.BONUS;\n" +
                    "    }\n" +
                    "}\n",
                    new UTF8Encoding(false));

                string mainSrc =
                    "use HelperA\n" +
                    "use HelperB\n" +
                    "BaseBox<int> box = Alpha.wrap(7);\n" +
                    "print Beta.addBonus(box);\n";
                File.WriteAllText(mainPath, mainSrc, new UTF8Encoding(false));

                string output = CompileRoundTripAndRun(mainSrc, mainPath);
                Assert.Equal("22\n", output, "Diamond use-module compilation");

                // Cycle detection
                string cyc1 = Path.Combine(tempDir, "Cyc1.era");
                string cyc2 = Path.Combine(tempDir, "Cyc2.era");
                File.WriteAllText(cyc1, "use Cyc2\ntype T1 { int x; }\n", new UTF8Encoding(false));
                File.WriteAllText(cyc2, "use Cyc1\ntype T2 { int y; }\n", new UTF8Encoding(false));

                bool cycFailed = false;
                try
                {
                    ModuleLoader.LoadFile(cyc1);
                }
                catch (SemanticException ex)
                {
                    Assert.Contains("circular", ex.Message.ToLowerInvariant(), "Cycle message");
                    cycFailed = true;
                }
                Assert.True(cycFailed, "Expected cycle detection error");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Test]
        public void StaticMethods_AndStaticConstants_WorkWithoutInstantiation()
        {
            string src =
                "type Calc {\n" +
                "    static int BASE = 100;\n" +
                "    const String TAG = \"CALC\";\n" +
                "    static function combine using int a and int b returns int {\n" +
                "        return Calc.BASE + a * b;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "type Util {\n" +
                "    function twice using int n returns int {\n" +
                "        return n * 2;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "print Calc.TAG;\n" +
                "print Calc.combine(3, 4);\n" +
                "print Util.twice(9);\n";

            string output = CompileRoundTripAndRun(src, "static_test.era");
            Assert.Equal("CALC\n112\n18\n", output, "Static members output");
        }

        [Test]
        public void Lambdas_Captures_NestedClosures_LoopSnapshot_AndGcSurvival()
        {
            string src =
                "function makeAdder using int delta returns (int) -> int {\n" +
                "    return (int x) => x + delta;\n" +
                "}\n" +
                "\n" +
                "function apply using List<int> nums, (int) -> bool pred, (int) -> int fn returns int {\n" +
                "    int sum = 0;\n" +
                "    loop int i = 0; i < nums.length; i++ {\n" +
                "        int item = nums.get(i);\n" +
                "        if pred(item) {\n" +
                "            sum = sum + fn(item);\n" +
                "        }\n" +
                "    }\n" +
                "    return sum;\n" +
                "}\n" +
                "\n" +
                "List<int> xs = new List<int>();\n" +
                "xs.add(1); xs.add(5); xs.add(10); xs.add(12);\n" +
                "int threshold = 4;\n" +
                "(int) -> int addTen = makeAdder(10);\n" +
                "print addTen(7);\n" +
                "print makeAdder(3)(4);\n" +
                "print apply(xs, (n) => n > threshold, (n) => {\n" +
                "    if n >= 10 { return n * 2; }\n" +
                "    return n;\n" +
                "});\n" +
                "\n" +
                "// Loop iteration snapshot capture\n" +
                "List<() -> int> thunks = new List<() -> int>();\n" +
                "loop int k = 0; k < 3; k++ {\n" +
                "    thunks.add(() => k);\n" +
                "}\n" +
                "print thunks.get(0)();\n" +
                "print thunks.get(1)();\n" +
                "print thunks.get(2)();\n" +
                "\n" +
                "// Closure capturing string survives GC stress loop\n" +
                "String keptText = \"closure_\" + \"secret\";\n" +
                "() -> String reader = () => keptText;\n" +
                "loop int j = 0; j < 500; j++ {\n" +
                "    String junk = \"junk_\" + \"temp\";\n" +
                "}\n" +
                "print reader();\n";

            ErabModule mod = CompileSource(src, "lambda_test.era");
            Assert.Equal(ErabModule.V16MinorVersion, mod.MinorVersion, "Default emit produces v1.6 with line tables");
            ProgramNode lamAst = ModuleLoader.LoadSource(src, "lambda_test.era");
            ErabModule minMod = BytecodeEmitter.Emit(SemanticAnalyzer.Analyze(lamAst), true, false);
            Assert.Equal(ErabModule.V13MinorVersion, minMod.MinorVersion, "Typed closures emit v1.3 without line tables");
            byte[] raw = ErabWriter.Serialize(mod);
            ErabModule loaded = ErabReader.Deserialize(raw);
            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw, VirtualMachine.DefaultMaxCallDepth, VirtualMachine.DefaultMaxExecutionSteps, 16);
            vm.Execute();

            Assert.Equal("17\n7\n49\n0\n1\n2\nclosure_secret\n", sw.ToString().Replace("\r\n", "\n"), "Lambda execution");
            Assert.True(vm.Heap.TotalCollections >= 10L, "GC ran with live closure captures");

            // Captured variable mutation inside lambda must fail semantic analysis
            bool badMutate = false;
            try
            {
                CompileSource("int x = 1;\n() -> void f = () => { x = 2; };\n", "bad_cap.era");
            }
            catch (SemanticException ex)
            {
                Assert.Contains("read-only", ex.Message.ToLowerInvariant(), "Read-only capture diagnostic");
                badMutate = true;
            }
            Assert.True(badMutate, "Expected SemanticException on captured var assignment");
        }

        [Test]
        public void Generics_Monomorphization_SelfRef_And_MethodTypeInference()
        {
            string src =
                "type Pair<K, V> {\n" +
                "    K key;\n" +
                "    V val;\n" +
                "    Pair using K k and V v {\n" +
                "        set key = k;\n" +
                "        set val = v;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "type Chain<T> {\n" +
                "    T head;\n" +
                "    Chain<T> next;\n" +
                "    Chain using T h and Chain<T> nxt {\n" +
                "        set head = h;\n" +
                "        set next = nxt;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "type Mapper<T> {\n" +
                "    List<T> items;\n" +
                "    Mapper using List<T> xs { set items = xs; }\n" +
                "    static function of<E> using List<E> xs returns Mapper<E> {\n" +
                "        return new Mapper<E>(xs);\n" +
                "    }\n" +
                "    function map<R> using (T) -> R fn returns List<R> {\n" +
                "        List<R> res = new List<R>();\n" +
                "        loop int i = 0; i < items.length; i++ {\n" +
                "            res.add(fn(items.get(i)));\n" +
                "        }\n" +
                "        return res;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "Pair<String, int> p = new Pair<String, int>(\"age\", 42);\n" +
                "print p.key;\n" +
                "print p.val;\n" +
                "\n" +
                "Chain<int> c2 = new Chain<int>(20, null);\n" +
                "Chain<int> c1 = new Chain<int>(10, c2);\n" +
                "print c1.head + c1.next.head;\n" +
                "\n" +
                "List<int> nums = new List<int>();\n" +
                "nums.add(1); nums.add(2); nums.add(3);\n" +
                "List<String> labels = Mapper.of(nums).map((n) => {\n" +
                "    if n == 2 { return \"two\"; }\n" +
                "    return \"n\";\n" +
                "});\n" +
                "print labels.get(0);\n" +
                "print labels.get(1);\n";

            string output = CompileRoundTripAndRun(src, "generics_test.era");
            Assert.Equal("age\n42\n30\nn\ntwo\n", output, "Generic types and method type inference");
        }

        [Test]
        public void Validator_V12AdversarialRejections()
        {
            // 1. Syscall requires v1.2
            ErabModule v11Sys = new ErabModule();
            v11Sys.MinorVersion = 1;
            uint f1 = v11Sys.InternSymbol("f");
            v11Sys.Functions.Add(new FunctionEntry(f1, 0, ReturnKind.Void, 1, 0, 2));
            v11Sys.Instructions.Add(new Instruction(Opcode.SYSCALL, 0, 0, NativeSyscalls.MathRandom, 0));
            v11Sys.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(v11Sys, "ERAB_UNKNOWN_OPCODE");

            // 2. Bad syscall ID in v1.2
            ErabModule badSys = new ErabModule();
            badSys.MinorVersion = 2;
            uint f2 = badSys.InternSymbol("f");
            badSys.Functions.Add(new FunctionEntry(f2, 0, ReturnKind.Void, 1, 0, 2));
            badSys.Instructions.Add(new Instruction(Opcode.SYSCALL, 0, 0, 9999, 0));
            badSys.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badSys, "ERAB_BAD_SYSCALL");

            // 3. CALL_INDIRECT signature out of bounds
            ErabModule badCallInd = new ErabModule();
            badCallInd.MinorVersion = 2;
            uint f3 = badCallInd.InternSymbol("f");
            badCallInd.Functions.Add(new FunctionEntry(f3, 0, ReturnKind.Void, 1, 0, 3));
            badCallInd.Instructions.Add(new Instruction(Opcode.LOADNULL, 0));
            badCallInd.Instructions.Add(new Instruction(Opcode.CALL_INDIRECT, 0, 0, 0, 0));
            badCallInd.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badCallInd, "ERAB_BAD_SIGNATURE");

            // 4. MKCLOSURE target missing env ObjectRef in param 0
            ErabModule badClos = new ErabModule();
            badClos.MinorVersion = 2;
            uint f4 = badClos.InternSymbol("f");
            uint fHelper = badClos.InternSymbol("h");
            badClos.Functions.Add(new FunctionEntry(f4, 0, ReturnKind.Void, 1, 0, 2));
            badClos.Functions.Add(new FunctionEntry(fHelper, 0, ReturnKind.Void, 0, 2, 1));
            badClos.Instructions.Add(new Instruction(Opcode.MKCLOSURE, 0, 0, 1, 0));
            badClos.Instructions.Add(new Instruction(Opcode.RET));
            badClos.Instructions.Add(new Instruction(Opcode.RET));
            AssertHasDiagnosticCode(badClos, "ERAB_BAD_CLOSURE_TARGET");
        }
    }
}
