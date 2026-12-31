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
    public sealed class StdlibDesignBatchTests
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
        public void IterTools_RangeStep_HandlesIntLimitsWithoutOverflow()
        {
            string src =
                "use IterTools\n" +
                "List of int hi = IterTools.rangeStep(2147483640, 2147483647, 10);\n" +
                "List of int lo = IterTools.rangeStep(-2147483640, -2147483647, -10);\n" +
                "print hi.length, hi.get 0;\n" +
                "print lo.length, lo.get 0;\n";

            string expected = "1 2147483640\n1 -2147483640\n";
            Assert.Equal(expected, CompileRoundTripAndRun(src, "batch_rangestep.era"), "rangeStep near int limits");
        }

        [Test]
        public void Stream_RangeClosed_HandlesIntMaxValueWithoutOverflow()
        {
            string src =
                "List of int xs = Stream.rangeClosed(2147483646, 2147483647).toList();\n" +
                "print xs.length, xs.get 0, xs.get 1;\n";

            string expected = "2 2147483646 2147483647\n";
            Assert.Equal(expected, CompileRoundTripAndRun(src, "batch_rangeclosed.era"), "Stream.rangeClosed at int.MaxValue");
        }

        [Test]
        public void Csv_Parse_RejectsUnclosedQuotedField()
        {
            string src =
                "use era.data.csv\n" +
                "bool caught = false;\n" +
                "try {\n" +
                "    List of List of String rows = Csv.parse \"a,\\\"unclosed\";\n" +
                "} catch ParseError as err {\n" +
                "    caught = true;\n" +
                "}\n" +
                "print caught;\n";

            Assert.Equal("true\n", CompileRoundTripAndRun(src, "batch_csv_unclosed.era"), "Csv.parse rejects unclosed quote");
        }

        [Test]
        public void Stats_SampleAndPopulationVarianceAndStdev()
        {
            string src =
                "use Stats\n" +
                "List of double xs = new List of double();\n" +
                "xs.add 2.0;\n" +
                "xs.add 4.0;\n" +
                "xs.add 6.0;\n" +
                "print Stats.variance xs, Stats.sampleVariance xs;\n" +
                "print Stats.populationVariance xs > 2.66 && Stats.populationVariance xs < 2.67;\n" +
                "print Stats.stdev xs == Stats.sampleStdev xs;\n" +
                "print Stats.populationStdev xs > 1.63 && Stats.populationStdev xs < 1.64;\n" +
                "List of double single = new List of double();\n" +
                "single.add 5.0;\n" +
                "print Stats.populationVariance single, Stats.populationStdev single;\n" +
                "bool caught = false;\n" +
                "try {\n" +
                "    double bad = Stats.sampleVariance single;\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caught = true;\n" +
                "}\n" +
                "print caught;\n";

            string expected =
                "4 4\n" +
                "true\n" +
                "true\n" +
                "true\n" +
                "0 0\n" +
                "true\n";
            Assert.Equal(expected, CompileRoundTripAndRun(src, "batch_stats.era"), "Stats sample vs population");
        }

        [Test]
        public void Collections_EmptyAndMissingErrors_ThrowTypedExceptions()
        {
            string src =
                "use Collections\n" +
                "Stack<int> st = new Stack<int>();\n" +
                "Deque<int> dq = new Deque<int>();\n" +
                "StringMap<int> sm = new StringMap<int>();\n" +
                "Map<String, int> mp = new Map<String, int>();\n" +
                "OrderedMap<String, int> om = new OrderedMap<String, int>();\n" +
                "int stateErrs = 0;\n" +
                "int notFoundErrs = 0;\n" +
                "try { st.pop(); } catch StateError as e { stateErrs++; }\n" +
                "try { st.peek(); } catch StateError as e { stateErrs++; }\n" +
                "try { dq.removeFirst(); } catch StateError as e { stateErrs++; }\n" +
                "try { dq.removeLast(); } catch StateError as e { stateErrs++; }\n" +
                "try { dq.peekFirst(); } catch StateError as e { stateErrs++; }\n" +
                "try { dq.peekLast(); } catch StateError as e { stateErrs++; }\n" +
                "try { sm.get \"missing\"; } catch NotFoundError as e { notFoundErrs++; }\n" +
                "try { mp.get \"missing\"; } catch NotFoundError as e { notFoundErrs++; }\n" +
                "try { om.get \"missing\"; } catch NotFoundError as e { notFoundErrs++; }\n" +
                "print stateErrs, notFoundErrs;\n";

            Assert.Equal("6 3\n", CompileRoundTripAndRun(src, "batch_collections_errs.era"), "Typed container errors");
        }

        [Test]
        public void TestReport_GetFailures_ReturnsDefensiveCopy()
        {
            string src =
                "use Test\n" +
                "TestReport r = new TestReport();\n" +
                "r.recordFail \"boom\";\n" +
                "List of String snap = r.getFailures();\n" +
                "snap.clear();\n" +
                "print r.failedCount(), r.getFailures().length;\n";

            Assert.Equal("1 1\n", CompileRoundTripAndRun(src, "batch_testreport_copy.era"), "TestReport defensive copy");
        }

        [Test]
        public void Paths_WithExtension_And_JoinWithin()
        {
            string src =
                "use Path\n" +
                "print Paths.withExtension(\"src/app.era\", \"erab\");\n" +
                "print Paths.withExtension(\"README\", \".md\");\n" +
                "print Paths.withExtension(\"a/b.tar.gz\", \"\");\n" +
                "print Paths.joinWithin(\"C:/proj\", \"src/main.era\");\n" +
                "bool caughtEscape = false;\n" +
                "try { String x = Paths.joinWithin(\"/var/data\", \"../secret\"); } catch InvalidArgumentError as e { caughtEscape = true; }\n" +
                "bool caughtAbs = false;\n" +
                "try { String y = Paths.joinWithin(\"/var/data\", \"/etc/passwd\"); } catch InvalidArgumentError as e { caughtAbs = true; }\n" +
                "print caughtEscape, caughtAbs;\n";

            string expected =
                "src/app.erab\n" +
                "README.md\n" +
                "a/b.tar\n" +
                "C:/proj/src/main.era\n" +
                "true true\n";
            Assert.Equal(expected, CompileRoundTripAndRun(src, "batch_paths.era"), "Paths helpers");
        }

        [Test]
        public void GraphView_SharedConformance_ParallelCycle_And_UnreachableNegativeWeight()
        {
            string src =
                "use Graph\n" +
                "function runTraversal using GraphView view returns int {\n" +
                "    List of int b = GraphAlgorithms.bfs(view, 0);\n" +
                "    List of int d = GraphAlgorithms.dfs(view, 0);\n" +
                "    List of double dist = GraphAlgorithms.shortestDistances(view, 0);\n" +
                "    return b.length + d.length + dist.length;\n" +
                "}\n" +
                "Graph ug = new Graph(3);\n" +
                "ug.addWeightedEdge(0, 1, 2.0);\n" +
                "ug.addWeightedEdge(1, 2, 3.0);\n" +
                "DiGraph dg = new DiGraph(3);\n" +
                "dg.addWeightedEdge(0, 1, 2.0);\n" +
                "dg.addWeightedEdge(1, 2, 3.0);\n" +
                "print runTraversal(ug), runTraversal(dg);\n" +
                "Graph parallel = new Graph(2);\n" +
                "parallel.addEdge(0, 1);\n" +
                "parallel.addEdge(0, 1);\n" +
                "print parallel.hasCycle();\n" +
                "bool caughtUgNeg = false;\n" +
                "try {\n" +
                "    Graph uNeg = new Graph(4);\n" +
                "    uNeg.addEdge(0, 1);\n" +
                "    uNeg.addWeightedEdge(2, 3, -1.0);\n" +
                "    List of double d1 = uNeg.shortestDistances 0;\n" +
                "} catch InvalidArgumentError as e {\n" +
                "    caughtUgNeg = true;\n" +
                "}\n" +
                "bool caughtDgNeg = false;\n" +
                "try {\n" +
                "    DiGraph dNeg = new DiGraph(4);\n" +
                "    dNeg.addEdge(0, 1);\n" +
                "    dNeg.addWeightedEdge(2, 3, -1.0);\n" +
                "    List of double d2 = dNeg.shortestDistances 0;\n" +
                "} catch InvalidArgumentError as e {\n" +
                "    caughtDgNeg = true;\n" +
                "}\n" +
                "print caughtUgNeg, caughtDgNeg;\n";

            string expected =
                "9 9\n" +
                "true\n" +
                "true true\n";
            Assert.Equal(expected, CompileRoundTripAndRun(src, "batch_graphview.era"), "GraphView conformance & fixes");
        }

        [Test]
        public void GraphView_NegativeCompile_IncompleteImplementerRejected()
        {
            string src =
                "use Graph\n" +
                "type BrokenGraph implements GraphView {\n" +
                "    function size returns int { return 0; }\n" +
                "    function neighbors using int vertex returns List of int { return new List of int(); }\n" +
                "}\n" +
                "print 0;\n";

            bool failed = false;
            try
            {
                ProgramNode ast = ModuleLoader.LoadSource(src, "batch_graphview_bad.era");
                SemanticAnalyzer.Analyze(ast);
            }
            catch (Exception ex)
            {
                failed = ex.Message.Contains("weightOf");
            }
            Assert.True(failed, "Expected semantic error when GraphView implementer omits weightOf");
        }

        [Test]
        public void Paths_EdgeCases_DotAndDriveRoot()
        {
            string src =
                "use Path\n" +
                "print Paths.joinWithin(\".\", \"src/main.era\");\n" +
                "print Paths.joinWithin(\"C:/\", \"proj/app.era\");\n" +
                "bool caughtDotEscape = false;\n" +
                "try { String a = Paths.joinWithin(\".\", \"../out\"); } catch InvalidArgumentError as e { caughtDotEscape = true; }\n" +
                "bool caughtDriveRoot = false;\n" +
                "try { String b = Paths.withExtension(\"C:/\", \"txt\"); } catch InvalidArgumentError as e { caughtDriveRoot = true; }\n" +
                "bool caughtDriveBare = false;\n" +
                "try { String c = Paths.withExtension(\"C:\", \"txt\"); } catch InvalidArgumentError as e { caughtDriveBare = true; }\n" +
                "print caughtDotEscape, caughtDriveRoot, caughtDriveBare;\n";

            string expected =
                "src/main.era\n" +
                "C:/proj/app.era\n" +
                "true true true\n";
            Assert.Equal(expected, CompileRoundTripAndRun(src, "batch_paths_edge.era"), "Paths dot and drive-root edge cases");
        }

        [Test]
        public void Paths_RejectEscapesBeforeJoiningAtFilesystemRoot()
        {
            string src =
                "use Path\n" +
                "print Paths.joinWithin(\"C:/\", \"src/../app.era\");\n" +
                "try { print Paths.joinWithin(\"/\", \"../x\"); } catch InvalidArgumentError as e { print \"root\"; }\n" +
                "try { print Paths.joinWithin(\"C:/\", \"a/../../x\"); } catch InvalidArgumentError as e { print \"drive\"; }\n" +
                "try { print Paths.joinWithin(\".\", \"C:foo\"); } catch InvalidArgumentError as e { print \"relative drive\"; }\n" +
                "try { print Paths.withExtension(\"app.era\", \"x/y\"); } catch InvalidArgumentError as e { print \"separator\"; }\n";
            Assert.Equal("C:/app.era\nroot\ndrive\nrelative drive\nseparator\n",
                CompileRoundTripAndRun(src, "batch_paths_roots.era"), "Lexical root handling");
        }

        [Test]
        public void Csv_Parse_PreservesFinalQuotedEmptyRecord_And_RoundTrips()
        {
            string src =
                "use era.data.csv\n" +
                "List of List of String rows = Csv.parse \"\\\"\\\"\";\n" +
                "print rows.length, rows.get(0).length, rows.get(0).get(0).length;\n" +
                "List of List of String one = Csv.parse(Csv.stringify(rows));\n" +
                "List of List of String last = Csv.parse \"value\\r\\n\\\"\\\"\";\n" +
                "List of List of String again = Csv.parse(Csv.stringify(last));\n" +
                "print one.length, again.length, again.get(1).get(0).length;\n" +
                "List of List of String two = Csv.parse \"a,b\\n\\\"\\\",\\\"\\\"\";\n" +
                "String encoded = Csv.stringify two;\n" +
                "List of List of String reparsed = Csv.parse encoded;\n" +
                "print reparsed.length, reparsed.get(1).length, reparsed.get(1).get(0).length, reparsed.get(1).get(1).length;\n";

            string expected =
                "1 1 0\n" +
                "1 2 0\n" +
                "2 2 0 0\n";
            Assert.Equal(expected, CompileRoundTripAndRun(src, "batch_csv_empty_quote.era"), "Csv final quoted empty record");
        }
    }
}
