using System.IO;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class StdlibWave1ExtraTests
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
        public void Graph_Undirected_Bfs_Dfs_Dijkstra_And_Cycles()
        {
            string src =
                "use Graph\n" +
                "Graph g = new Graph(5);\n" +
                "g.addWeightedEdge(0, 1, 2.0);\n" +
                "g.addWeightedEdge(0, 2, 5.0);\n" +
                "g.addWeightedEdge(1, 2, 1.0);\n" +
                "g.addEdge(2, 3);\n" +
                "print g.size(), g.edgeCount(), g.hasEdge(1, 0), g.hasEdge(0, 4);\n" +
                "print g.neighbors(2).length;\n" +
                "List of int bfsOrder = g.bfs(0);\n" +
                "print bfsOrder.length, bfsOrder.get(0), bfsOrder.get(1), bfsOrder.get(2), bfsOrder.get(3);\n" +
                "List of int dfsOrder = g.dfs(0);\n" +
                "print dfsOrder.length, dfsOrder.get(0), dfsOrder.get(1), dfsOrder.get(2), dfsOrder.get(3);\n" +
                "List of double dist = g.shortestDistances(0);\n" +
                "print dist.get(0), dist.get(1), dist.get(2), dist.get(3), dist.get(4);\n" +
                "print g.hasCycle();\n" +
                "\n" +
                "Graph tree = new Graph(4);\n" +
                "tree.addEdge(0, 1);\n" +
                "tree.addEdge(0, 2);\n" +
                "tree.addEdge(2, 3);\n" +
                "print tree.hasCycle();\n" +
                "\n" +
                "Graph selfLoop = new Graph(2);\n" +
                "selfLoop.addEdge(1, 1);\n" +
                "print selfLoop.hasCycle();\n" +
                "\n" +
                "bool caughtNegCount = false;\n" +
                "try {\n" +
                "    Graph bad = new Graph(-1);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtNegCount = true;\n" +
                "}\n" +
                "bool caughtBounds = false;\n" +
                "try {\n" +
                "    tree.addEdge(0, 9);\n" +
                "} catch IndexOutOfBoundsError as err {\n" +
                "    caughtBounds = true;\n" +
                "}\n" +
                "bool caughtNegWeight = false;\n" +
                "try {\n" +
                "    Graph neg = new Graph(2);\n" +
                "    neg.addWeightedEdge(0, 1, -2.0);\n" +
                "    neg.shortestDistances(0);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtNegWeight = true;\n" +
                "}\n" +
                "print caughtNegCount, caughtBounds, caughtNegWeight;\n";

            string expected =
                "5 4 true false\n" +
                "3\n" +
                "4 0 1 2 3\n" +
                "4 0 1 2 3\n" +
                "0 2 3 4 -1\n" +
                "true\n" +
                "false\n" +
                "true\n" +
                "true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_extra_graph.era"), "Graph undirected");
        }

        [Test]
        public void DiGraph_Traversals_Dijkstra_Cycles_And_TopoSort()
        {
            string src =
                "use Graph\n" +
                "DiGraph dag = new DiGraph(5);\n" +
                "dag.addWeightedEdge(0, 1, 2.0);\n" +
                "dag.addWeightedEdge(0, 2, 10.0);\n" +
                "dag.addWeightedEdge(1, 2, 3.0);\n" +
                "dag.addWeightedEdge(1, 3, 4.0);\n" +
                "dag.addWeightedEdge(2, 3, 1.0);\n" +
                "print dag.size(), dag.edgeCount(), dag.hasEdge(0, 1), dag.hasEdge(1, 0);\n" +
                "List of int bfsOrder = dag.bfs(0);\n" +
                "print bfsOrder.length, bfsOrder.get(0), bfsOrder.get(1), bfsOrder.get(2), bfsOrder.get(3);\n" +
                "List of int dfsOrder = dag.dfs(0);\n" +
                "print dfsOrder.length, dfsOrder.get(0), dfsOrder.get(1), dfsOrder.get(2), dfsOrder.get(3);\n" +
                "List of double dist = dag.shortestDistances(0);\n" +
                "print dist.get(0), dist.get(1), dist.get(2), dist.get(3), dist.get(4);\n" +
                "print dag.hasCycle();\n" +
                "List of int order = dag.topoSort();\n" +
                "print order.length;\n" +
                "List of int pos = new List of int();\n" +
                "loop int i = 0; i < 5; i++ { pos.add(-1); }\n" +
                "loop int i = 0; i < order.length; i++ { pos.set(order.get(i), i); }\n" +
                "bool validTopo = pos.get(0) < pos.get(1) && pos.get(0) < pos.get(2) && pos.get(1) < pos.get(2) && pos.get(1) < pos.get(3) && pos.get(2) < pos.get(3);\n" +
                "print validTopo;\n" +
                "\n" +
                "DiGraph cyc = new DiGraph(3);\n" +
                "cyc.addEdge(0, 1);\n" +
                "cyc.addEdge(1, 2);\n" +
                "cyc.addEdge(2, 0);\n" +
                "print cyc.hasCycle();\n" +
                "bool caughtCycle = false;\n" +
                "try {\n" +
                "    cyc.topoSort();\n" +
                "} catch StateError as err {\n" +
                "    caughtCycle = true;\n" +
                "}\n" +
                "bool caughtNegWeight = false;\n" +
                "try {\n" +
                "    DiGraph neg = new DiGraph(2);\n" +
                "    neg.addWeightedEdge(0, 1, -1.5);\n" +
                "    neg.shortestDistances(0);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtNegWeight = true;\n" +
                "}\n" +
                "bool caughtNegCount = false;\n" +
                "try {\n" +
                "    DiGraph bad = new DiGraph(-2);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtNegCount = true;\n" +
                "}\n" +
                "print caughtCycle, caughtNegWeight, caughtNegCount;\n";

            string expected =
                "5 5 true false\n" +
                "4 0 1 2 3\n" +
                "4 0 1 2 3\n" +
                "0 2 5 6 -1\n" +
                "false\n" +
                "5\n" +
                "true\n" +
                "true\n" +
                "true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_extra_digraph.era"), "DiGraph");
        }

        [Test]
        public void Cli_Flags_Options_Positionals_HelpText_And_Errors()
        {
            string src =
                "use Cli\n" +
                "CliParser parser = new CliParser(\"era-tool\");\n" +
                "parser.setDescription(\"Demo CLI tool\")\n" +
                "    .addFlag(\"verbose\", \"Enable verbose output\")\n" +
                "    .addFlag(\"--dry-run\", \"Preview without writing\")\n" +
                "    .addOption(\"out\", \"dist\", \"Output directory\")\n" +
                "    .addOption(\"--mode\", \"fast\", \"Execution mode\");\n" +
                "\n" +
                "List of String argv = new List of String();\n" +
                "argv.add(\"--verbose\");\n" +
                "argv.add(\"--out\"); argv.add(\"build\");\n" +
                "argv.add(\"--mode=strict\");\n" +
                "argv.add(\"input.era\");\n" +
                "argv.add(\"--\");\n" +
                "argv.add(\"--literal\");\n" +
                "CliArgs parsed = parser.parse(argv);\n" +
                "print parsed.hasFlag(\"verbose\"), parsed.hasFlag(\"dry-run\");\n" +
                "print parsed.hasOption(\"out\"), parsed.getOption(\"out\", \"?\");\n" +
                "print parsed.getOption(\"mode\", \"?\"), parsed.getOption(\"missing\", \"none\");\n" +
                "print parsed.positionalCount(), parsed.positionalAt(0), parsed.positionalAt(1);\n" +
                "\n" +
                "List of String defArgv = new List of String();\n" +
                "defArgv.add(\"--dry-run=true\");\n" +
                "defArgv.add(\"--dry-run=false\");\n" +
                "CliArgs defParsed = parser.parse(defArgv);\n" +
                "print defParsed.hasFlag(\"dry-run\"), defParsed.getOption(\"out\", \"?\");\n" +
                "\n" +
                "String help = parser.helpText();\n" +
                "print help.contains(\"era-tool\"), help.contains(\"Demo CLI tool\"), help.contains(\"--verbose\"), help.contains(\"--out <value>\"), help.contains(\"default: dist\");\n" +
                "\n" +
                "bool caughtUnknown = false;\n" +
                "try {\n" +
                "    List of String u = new List of String(); u.add(\"--nope\");\n" +
                "    parser.parse(u);\n" +
                "} catch InvalidArgumentError as err { caughtUnknown = true; }\n" +
                "\n" +
                "bool caughtMissingVal = false;\n" +
                "try {\n" +
                "    List of String m = new List of String(); m.add(\"--out\");\n" +
                "    parser.parse(m);\n" +
                "} catch InvalidArgumentError as err { caughtMissingVal = true; }\n" +
                "\n" +
                "bool caughtBadBool = false;\n" +
                "try {\n" +
                "    List of String b = new List of String(); b.add(\"--verbose=maybe\");\n" +
                "    parser.parse(b);\n" +
                "} catch InvalidArgumentError as err { caughtBadBool = true; }\n" +
                "\n" +
                "bool caughtClash = false;\n" +
                "try {\n" +
                "    parser.addOption(\"verbose\", \"x\", \"clash\");\n" +
                "} catch InvalidArgumentError as err { caughtClash = true; }\n" +
                "\n" +
                "bool caughtPosOob = false;\n" +
                "try {\n" +
                "    parsed.positionalAt(5);\n" +
                "} catch IndexOutOfBoundsError as err { caughtPosOob = true; }\n" +
                "print caughtUnknown, caughtMissingVal, caughtBadBool, caughtClash, caughtPosOob;\n";

            string expected =
                "true false\n" +
                "true build\n" +
                "strict none\n" +
                "2 input.era --literal\n" +
                "false dist\n" +
                "true true true true true\n" +
                "true true true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_extra_cli.era"), "Cli module");
        }

        [Test]
        public void Validate_Require_And_Predicates()
        {
            string src =
                "use Validate\n" +
                "print Validate.requireNotBlank(\"era\", \"name\");\n" +
                "print Validate.requireRangeInt(1, 1, 10, \"count\");\n" +
                "print Validate.requireRangeInt(10, 1, 10, \"count\");\n" +
                "print Validate.requireRangeDouble(2.5, 0.0, 5.0, \"ratio\");\n" +
                "print Validate.requireMinLength(\"abcd\", 4, \"code\");\n" +
                "\n" +
                "print Validate.isEmail(\"alice@example.com\"), Validate.isEmail(\"a.b+c@sub.domain.org\");\n" +
                "print Validate.isEmail(\"\"), Validate.isEmail(\"alice@localhost\"), Validate.isEmail(\"a@@b.com\"), Validate.isEmail(\".a@b.com\"), Validate.isEmail(\"a@b..com\"), Validate.isEmail(\"a@b.1\");\n" +
                "\n" +
                "print Validate.isUrl(\"https://era.aisdop.tech\"), Validate.isUrl(\"http://localhost:8080/api?x=1\");\n" +
                "print Validate.isUrl(\"ftp://example.com\"), Validate.isUrl(\"https://\"), Validate.isUrl(\"http://bad host.com\"), Validate.isUrl(\"http://example.com:99999\");\n" +
                "\n" +
                "print Validate.isNumeric(\"42\"), Validate.isNumeric(\"-3.14\"), Validate.isNumeric(\" 1e5 \"), Validate.isNumeric(\".5\"), Validate.isNumeric(\"2.5E-3\");\n" +
                "print Validate.isNumeric(\"\"), Validate.isNumeric(\"abc\"), Validate.isNumeric(\"NaN\"), Validate.isNumeric(\"Infinity\"), Validate.isNumeric(\"-\"), Validate.isNumeric(\"1e\");\n" +
                "\n" +
                "bool e1 = false; try { Validate.requireNotBlank(\"  \\t \", \"name\"); } catch InvalidArgumentError as err { e1 = true; }\n" +
                "bool e2 = false; try { Validate.requireRangeInt(11, 1, 10, \"count\"); } catch InvalidArgumentError as err { e2 = true; }\n" +
                "bool e3 = false; try { Validate.requireRangeDouble(-0.1, 0.0, 1.0, \"ratio\"); } catch InvalidArgumentError as err { e3 = true; }\n" +
                "bool e4 = false; try { Validate.requireRangeInt(5, 10, 1, \"range\"); } catch InvalidArgumentError as err { e4 = true; }\n" +
                "bool e5 = false; try { Validate.requireMinLength(\"ab\", 3, \"code\"); } catch InvalidArgumentError as err { e5 = true; }\n" +
                "bool e6 = false; try { Validate.requireMinLength(\"ab\", -1, \"code\"); } catch InvalidArgumentError as err { e6 = true; }\n" +
                "print e1, e2, e3, e4, e5, e6;\n";

            string expected =
                "era\n" +
                "1\n" +
                "10\n" +
                "2.5\n" +
                "abcd\n" +
                "true true\n" +
                "false false false false false false\n" +
                "true true\n" +
                "false false false false\n" +
                "true true true true true\n" +
                "false false false false false false\n" +
                "true true true true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_extra_validate.era"), "Validate module");
        }

        [Test]
        public void Xml_Parse_FindChild_Stringify_And_Errors()
        {
            string src =
                "use era.data.xml\n" +
                "String doc = \"<?xml version=\\\"1.0\\\" encoding=\\\"UTF-8\\\"?>\\n\" +\n" +
                "    \"<!-- top comment -->\\n\" +\n" +
                "    \"<config env=\\\"prod\\\" active='true'>\\n\" +\n" +
                "    \"  <!-- nested comment -->\\n\" +\n" +
                "    \"  <title>ERA &amp; Co &lt;1&gt;</title>\\n\" +\n" +
                "    \"  <item id=\\\"1\\\"/>\\n\" +\n" +
                "    \"  <item id=\\\"2\\\">two</item>\\n\" +\n" +
                "    \"</config>\\n\" +\n" +
                "    \"<!-- trailing -->\";\n" +
                "XmlNode root = Xml.parse(doc);\n" +
                "print root.getTag(), root.getAttr(\"env\", \"?\"), root.getAttr(\"active\", \"?\"), root.getAttr(\"missing\", \"none\");\n" +
                "print root.getText().length, root.getChildren().length;\n" +
                "XmlNode title = root.findChild(\"title\");\n" +
                "print title.getText();\n" +
                "print root.findChild(\"absent\") == null;\n" +
                "List of XmlNode items = root.findChildren(\"item\");\n" +
                "print items.length, items.get(0).getAttr(\"id\", \"?\"), items.get(0).getText().length, items.get(1).getText();\n" +
                "String compact = Xml.stringify(root);\n" +
                "print compact;\n" +
                "XmlNode reparsed = Xml.parse(compact);\n" +
                "print reparsed.findChild(\"title\").getText();\n" +
                "\n" +
                "bool p1 = false; try { Xml.parse(\"   \"); } catch ParseError as err { p1 = true; }\n" +
                "bool p2 = false; try { Xml.parse(\"<a></b>\"); } catch ParseError as err { p2 = true; }\n" +
                "bool p3 = false; try { Xml.parse(\"<a><b>\"); } catch ParseError as err { p3 = true; }\n" +
                "bool p4 = false; try { Xml.parse(\"<a/><b/>\"); } catch ParseError as err { p4 = true; }\n" +
                "bool p5 = false; try { Xml.parse(\"<a x=\\\"1\\\" x=\\\"2\\\"/>\"); } catch ParseError as err { p5 = true; }\n" +
                "bool p6 = false; try { Xml.parse(\"<!-- oops <a/>\"); } catch ParseError as err { p6 = true; }\n" +
                "bool p7 = false; try { Xml.parse(\"<a>&bogus;</a>\"); } catch ParseError as err { p7 = true; }\n" +
                "bool p8 = false; try { Xml.parse(\"<a x=\\\"unterminated/>\"); } catch ParseError as err { p8 = true; }\n" +
                "print p1, p2, p3, p4, p5, p6, p7, p8;\n";

            string expected =
                "config prod true none\n" +
                "0 3\n" +
                "ERA & Co <1>\n" +
                "true\n" +
                "2 1 0 two\n" +
                "<config env=\"prod\" active=\"true\"><title>ERA &amp; Co &lt;1&gt;</title><item id=\"1\"/><item id=\"2\">two</item></config>\n" +
                "ERA & Co <1>\n" +
                "true true true true true true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_extra_xml.era"), "era.data.xml module");
        }
    }
}
