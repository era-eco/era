using System.IO;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class StdlibWave1CollectionsTests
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
        public void Counter_Basic_IncrementBy_MostCommon_And_Clear()
        {
            string src =
                "use Collections\n" +
                "Counter<String> c = new Counter<String>();\n" +
                "print c.size(), c.total(), c.count(\"missing\"), c.contains(\"missing\");\n" +
                "List of String emptyTop = c.mostCommon(3);\n" +
                "print emptyTop.length;\n" +
                "c.increment(\"apple\");\n" +
                "c.increment(\"banana\");\n" +
                "c.increment(\"apple\");\n" +
                "c.incrementBy(\"cherry\", 5);\n" +
                "c.incrementBy(\"banana\", 2);\n" +
                "c.increment(\"apple\");\n" +
                "c.incrementBy(\"date\", 1);\n" +
                "print c.size(), c.total();\n" +
                "print c.count(\"apple\"), c.count(\"banana\"), c.count(\"cherry\"), c.count(\"date\");\n" +
                "print c.contains(\"cherry\"), c.contains(\"fig\");\n" +
                "List of String top2 = c.mostCommon(2);\n" +
                "print top2.length, top2.get(0), top2.get(1);\n" +
                "List of String topAll = c.mostCommon(10);\n" +
                "print topAll.length, topAll.get(0), topAll.get(1), topAll.get(2), topAll.get(3);\n" +
                "List of String topZero = c.mostCommon(0);\n" +
                "List of String topNeg = c.mostCommon(-2);\n" +
                "print topZero.length, topNeg.length;\n" +
                "List of String ks = c.keys();\n" +
                "print ks.length, ks.get(0), ks.get(1), ks.get(2), ks.get(3);\n" +
                "c.incrementBy(\"cherry\", -4);\n" +
                "print c.count(\"cherry\"), c.total();\n" +
                "c.clear();\n" +
                "print c.size(), c.total(), c.contains(\"apple\"), c.count(\"apple\");\n";

            string expected =
                "0 0 0 false\n" +
                "0\n" +
                "4 12\n" +
                "3 3 5 1\n" +
                "true false\n" +
                "2 cherry apple\n" +
                "4 cherry apple banana date\n" +
                "0 0\n" +
                "4 apple banana cherry date\n" +
                "1 8\n" +
                "0 0 false 0\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_counter.era"), "Counter<String>");
        }

        [Test]
        public void Counter_IntKeys_And_TieStability()
        {
            string src =
                "use Collections\n" +
                "Counter<int> c = new Counter<int>();\n" +
                "c.incrementBy(10, 2);\n" +
                "c.incrementBy(20, 2);\n" +
                "c.incrementBy(30, 4);\n" +
                "c.incrementBy(40, 2);\n" +
                "List of int top = c.mostCommon(4);\n" +
                "print top.get(0), top.get(1), top.get(2), top.get(3);\n" +
                "print c.count(10), c.count(99), c.total();\n";

            string expected =
                "30 10 20 40\n" +
                "2 0 10\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_counter_int.era"), "Counter<int>");
        }

        [Test]
        public void PriorityQueue_MinHeap_And_MaxHeap()
        {
            string src =
                "use Collections\n" +
                "PriorityQueue<String> minQ = new PriorityQueue<String>(true);\n" +
                "print minQ.isEmpty(), minQ.size();\n" +
                "minQ.push(\"low\", 10);\n" +
                "minQ.push(\"urgent\", 1);\n" +
                "minQ.push(\"medium\", 5);\n" +
                "minQ.push(\"neg\", -3);\n" +
                "minQ.push(\"high\", 2);\n" +
                "print minQ.isEmpty(), minQ.size(), minQ.peek(), minQ.peekPriority();\n" +
                "print minQ.pop(), minQ.pop(), minQ.pop(), minQ.pop(), minQ.pop();\n" +
                "print minQ.isEmpty(), minQ.size();\n" +
                "\n" +
                "PriorityQueue<String> minFactory = PriorityQueue.minQueue<String>();\n" +
                "minFactory.push(\"b\", 2);\n" +
                "minFactory.push(\"a\", 1);\n" +
                "print minFactory.peek(), minFactory.peekPriority(), minFactory.pop(), minFactory.pop();\n" +
                "\n" +
                "PriorityQueue<String> maxQ = new PriorityQueue<String>(false);\n" +
                "maxQ.push(\"small\", 1);\n" +
                "maxQ.push(\"big\", 100);\n" +
                "maxQ.push(\"mid\", 42);\n" +
                "maxQ.push(\"tiny\", -5);\n" +
                "print maxQ.size(), maxQ.peek(), maxQ.peekPriority();\n" +
                "print maxQ.pop(), maxQ.pop(), maxQ.pop(), maxQ.pop();\n" +
                "\n" +
                "PriorityQueue<int> maxFactory = PriorityQueue.maxQueue<int>();\n" +
                "maxFactory.push(7, 7);\n" +
                "maxFactory.push(9, 9);\n" +
                "maxFactory.push(3, 3);\n" +
                "print maxFactory.peek(), maxFactory.size();\n" +
                "maxFactory.clear();\n" +
                "print maxFactory.isEmpty(), maxFactory.size();\n";

            string expected =
                "true 0\n" +
                "false 5 neg -3\n" +
                "neg urgent high medium low\n" +
                "true 0\n" +
                "a 1 a b\n" +
                "4 big 100\n" +
                "big mid small tiny\n" +
                "9 3\n" +
                "true 0\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_pq.era"), "PriorityQueue min/max");
        }

        [Test]
        public void PriorityQueue_EmptyErrors_ThrowStateError()
        {
            string src =
                "use Collections\n" +
                "PriorityQueue<String> q = new PriorityQueue<String>(true);\n" +
                "bool caughtPop = false;\n" +
                "try {\n" +
                "    q.pop();\n" +
                "} catch StateError as err {\n" +
                "    caughtPop = true;\n" +
                "}\n" +
                "bool caughtPeek = false;\n" +
                "try {\n" +
                "    q.peek();\n" +
                "} catch StateError as err {\n" +
                "    caughtPeek = true;\n" +
                "}\n" +
                "bool caughtPeekPrio = false;\n" +
                "try {\n" +
                "    q.peekPriority();\n" +
                "} catch StateError as err {\n" +
                "    caughtPeekPrio = true;\n" +
                "}\n" +
                "q.push(\"only\", 5);\n" +
                "print q.pop();\n" +
                "bool caughtAfterDrain = false;\n" +
                "try {\n" +
                "    q.pop();\n" +
                "} catch StateError as err {\n" +
                "    caughtAfterDrain = true;\n" +
                "}\n" +
                "print caughtPop, caughtPeek, caughtPeekPrio, caughtAfterDrain;\n";

            string expected =
                "only\n" +
                "true true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_pq_errors.era"), "PriorityQueue StateError");
        }

        [Test]
        public void OrderedMap_PreservesInsertionOrder_AcrossUpdatesAndRemoves()
        {
            string src =
                "use Collections\n" +
                "OrderedMap<String, int> m = new OrderedMap<String, int>();\n" +
                "print m.isEmpty(), m.size(), m.containsKey(\"a\"), m.getOrDefault(\"a\", -1);\n" +
                "m.put(\"first\", 1);\n" +
                "m.put(\"second\", 2);\n" +
                "m.put(\"third\", 3);\n" +
                "m.put(\"fourth\", 4);\n" +
                "print m.isEmpty(), m.size(), m.get(\"second\"), m.getOrDefault(\"third\", -1), m.getOrDefault(\"nope\", 99);\n" +
                "\n" +
                "m.put(\"second\", 20);\n" +
                "List of String ks1 = m.keys();\n" +
                "List of int vs1 = m.values();\n" +
                "print ks1.get(0), ks1.get(1), ks1.get(2), ks1.get(3);\n" +
                "print vs1.get(0), vs1.get(1), vs1.get(2), vs1.get(3);\n" +
                "\n" +
                "print m.remove(\"second\"), m.remove(\"missing\");\n" +
                "List of String ks2 = m.keys();\n" +
                "List of int vs2 = m.values();\n" +
                "print m.size(), ks2.get(0), ks2.get(1), ks2.get(2);\n" +
                "print vs2.get(0), vs2.get(1), vs2.get(2);\n" +
                "print m.get(\"third\"), m.get(\"fourth\"), m.containsKey(\"second\");\n" +
                "\n" +
                "m.put(\"second\", 200);\n" +
                "List of String ks3 = m.keys();\n" +
                "print ks3.get(0), ks3.get(1), ks3.get(2), ks3.get(3), m.get(\"second\");\n" +
                "\n" +
                "ks3.set(0, \"mutated\");\n" +
                "print m.keys().get(0);\n" +
                "\n" +
                "m.clear();\n" +
                "print m.isEmpty(), m.size(), m.keys().length, m.values().length;\n";

            string expected =
                "true 0 false -1\n" +
                "false 4 2 3 99\n" +
                "first second third fourth\n" +
                "1 20 3 4\n" +
                "true false\n" +
                "3 first third fourth\n" +
                "1 3 4\n" +
                "3 4 false\n" +
                "first third fourth second 200\n" +
                "first\n" +
                "true 0 0 0\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_orderedmap.era"), "OrderedMap<String, int>");
        }

        [Test]
        public void EraBase_Sync_Includes_IoCharHelpers_And_Types()
        {
            string src =
                "use era.base.io\n" +
                "use era.base.types\n" +
                "use era.base.collections\n" +
                "StringBuilder sb = new StringBuilder();\n" +
                "sb.append(\"A\").appendChar('B');\n" +
                "print sb.toString();\n" +
                "Io.printChar('Z');\n" +
                "print \"\";\n" +
                "Fraction f1 = new Fraction(1L, 2L);\n" +
                "Fraction f2 = new Fraction(1L, 3L);\n" +
                "print f1.add(f2).toString();\n" +
                "Complex z = new Complex(3.0, 4.0);\n" +
                "print z.magnitude();\n" +
                "BigInt bi = BigInt.of(\"1000000000000\").add(BigInt.of(\"1\"));\n" +
                "print bi.toString();\n" +
                "OrderedMap<String, int> om = new OrderedMap<String, int>();\n" +
                "om.put(\"x\", 7);\n" +
                "print om.get(\"x\");\n";

            string expected =
                "AB\n" +
                "Z\n" +
                "5/6\n" +
                "5\n" +
                "1000000000001\n" +
                "7\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_erabase_sync.era"), "era.base sync");
        }
    }
}
