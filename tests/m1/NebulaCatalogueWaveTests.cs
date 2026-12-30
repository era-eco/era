using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Gc;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class NebulaCatalogueWaveTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private sealed class TempScope : IDisposable
        {
            public readonly string Root;
            public readonly string ProjectDir;
            public readonly string CosmosHome;
            private readonly string _prevCosmosHome;
            private readonly string _prevLegacySpaceHome;
            private readonly string _prevEraRoot;

            public TempScope(string prefix, string repoRoot)
            {
                Root = Path.Combine(
                    Path.GetTempPath(),
                    "era_nebula_wave_" + prefix + "_" + Guid.NewGuid().ToString("N"));
                ProjectDir = Path.Combine(Root, "project");
                CosmosHome = Path.Combine(Root, "cosmos_home");
                Directory.CreateDirectory(ProjectDir);
                Directory.CreateDirectory(CosmosHome);
                _prevCosmosHome = Environment.GetEnvironmentVariable(CosmosPathResolver.CosmosHomeEnvVar);
                _prevLegacySpaceHome = Environment.GetEnvironmentVariable(CosmosPathResolver.LegacySpaceHomeEnvVar);
                _prevEraRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
                Environment.SetEnvironmentVariable(CosmosPathResolver.CosmosHomeEnvVar, CosmosHome);
                Environment.SetEnvironmentVariable(CosmosPathResolver.LegacySpaceHomeEnvVar, null);
                if (!string.IsNullOrEmpty(repoRoot))
                {
                    Environment.SetEnvironmentVariable("ERA_ROOT", repoRoot);
                }
            }

            public string WriteProjectFile(string relativePath, string content)
            {
                string full = Path.Combine(ProjectDir, relativePath);
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(full, content, Utf8NoBom);
                return full;
            }

            public void Dispose()
            {
                Environment.SetEnvironmentVariable(CosmosPathResolver.CosmosHomeEnvVar, _prevCosmosHome);
                Environment.SetEnvironmentVariable(CosmosPathResolver.LegacySpaceHomeEnvVar, _prevLegacySpaceHome);
                Environment.SetEnvironmentVariable("ERA_ROOT", _prevEraRoot);
                try
                {
                    if (Directory.Exists(Root))
                    {
                        Directory.Delete(Root, true);
                    }
                }
                catch
                {
                }
            }
        }

        private static string NormalizeLines(string text)
        {
            return text == null ? string.Empty : text.Replace("\r\n", "\n");
        }

        private static int RunCosmosCli(string workDir, out string stdOut, out string stdErr, params string[] args)
        {
            StringWriter outSw = new StringWriter();
            StringWriter errSw = new StringWriter();
            int code = CosmosCli.Run(args, outSw, errSw, workDir);
            stdOut = NormalizeLines(outSw.ToString());
            stdErr = NormalizeLines(errSw.ToString());
            return code;
        }

        private static void AssertZeroGuardianWarnings(ResolvedProgram resolved, string filePath, string source, string context)
        {
            List<Diagnostic> effective = GuardianAnalyzer.ApplySuppressions(resolved.Diagnostics, filePath, source);
            List<string> warnings = new List<string>();
            for (int i = 0; i < effective.Count; i++)
            {
                Diagnostic d = effective[i];
                if (d != null && d.Severity == DiagnosticSeverity.Warning)
                {
                    warnings.Add(d.Span.File + ":" + d.Span.Line + ":" + d.Span.Column + " [" + d.Code + "] " + d.Message);
                }
            }
            Assert.Equal(0, warnings.Count, context + " produced Guardian warnings: " + string.Join(" | ", warnings.ToArray()));
        }

        private static string CompileZeroWarningsRoundTripAndRun(
            string source,
            string virtualPath,
            string workingDirectory,
            string context)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, virtualPath);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            AssertZeroGuardianWarnings(resolved, virtualPath, source, context);

            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);

            CosmosRuntimePolicy policy = new CosmosRuntimePolicy();
            policy.WorkingDirectory = workingDirectory;

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(
                loaded,
                sw,
                VirtualMachine.DefaultMaxCallDepth,
                VirtualMachine.DefaultMaxExecutionSteps,
                GcHeap.DefaultCollectionThreshold,
                new DefaultVmHost(),
                policy);
            vm.Execute();
            return NormalizeLines(sw.ToString());
        }

        [Test]
        public void NebulaWave_DataValidate_RecordAndCsvValidation_ZeroWarnings()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            using (TempScope scope = new TempScope("data_validate", repoRoot))
            {
                string stdout;
                string stderr;
                int loadCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "validate");
                Assert.Equal(0, loadCode, "era load validate failed: " + stderr);

                string src =
                    "use DataValidate\n" +
                    "use Collections\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        Schema userSchema = DataValidate.schema(\"User\");\n" +
                    "        userSchema.requireNonEmpty(\"name\").requireString(\"name\", 3).requireIntRange(\"age\", 18, 120).requireEmail(\"email\");\n" +
                    "        StringMap<String> okRec = new StringMap<String>();\n" +
                    "        okRec.put(\"name\", \"Ada\");\n" +
                    "        okRec.put(\"age\", \"36\");\n" +
                    "        okRec.put(\"email\", \"ada@example.org\");\n" +
                    "        ValidationResult r1 = userSchema.validateRecord(okRec);\n" +
                    "        print \"r1:\", r1.isValid(), r1.errorCount(), r1.summary();\n" +
                    "        StringMap<String> badRec = new StringMap<String>();\n" +
                    "        badRec.put(\"name\", \"Al\");\n" +
                    "        badRec.put(\"age\", \"12\");\n" +
                    "        badRec.put(\"email\", \"bad-email\");\n" +
                    "        ValidationResult r2 = userSchema.validateRecord(badRec);\n" +
                    "        print \"r2:\", r2.isValid(), r2.errorCount();\n" +
                    "        print \"r2_has_errors:\", r2.errors().length == 3;\n" +
                    "        List of String headers = [\"name\", \"age\", \"email\"];\n" +
                    "        List of List of String rows = new List of List of String();\n" +
                    "        rows.add([\"Grace\", \"45\", \"grace@navy.mil\"]);\n" +
                    "        rows.add([\"\", \"200\", \"no-at-sign\"]);\n" +
                    "        ValidationResult r3 = userSchema.validateCsvRows(headers, rows);\n" +
                    "        print \"r3:\", r3.isValid(), r3.errorCount();\n" +
                    "    }\n" +
                    "}\n";

                string path = scope.WriteProjectFile("validate_test.era", src);
                string output = CompileZeroWarningsRoundTripAndRun(src, path, scope.ProjectDir, "data.validate");

                Assert.Contains("r1: true 0 VALID (0 errors)\n", output, "valid record passes");
                Assert.Contains("r2: false 3\n", output, "invalid record reports 3 errors");
                Assert.Contains("r2_has_errors: true\n", output, "errors list length is 3");
                Assert.Contains("r3: false 4\n", output, "CSV validation catches empty+short name, out-of-range age, invalid email");
            }
        }

        [Test]
        public void NebulaWave_GraphNetworkX_BfsDijkstraComponentsPageRank_ZeroWarnings()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            using (TempScope scope = new TempScope("graph_networkx", repoRoot))
            {
                string stdout;
                string stderr;
                int loadCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "networkx");
                Assert.Equal(0, loadCode, "era load networkx failed: " + stderr);

                string src =
                    "use NetworkX\n" +
                    "use Collections\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        NxGraph g = NetworkX.graph();\n" +
                    "        g.addNode(\"Z\");\n" +
                    "        g.addEdge(\"A\", \"B\", 2.0);\n" +
                    "        g.addEdge(\"B\", \"C\", 3.0);\n" +
                    "        g.addEdge(\"A\", \"C\", 10.0);\n" +
                    "        print \"counts:\", g.nodeCount(), g.edgeCount(), g.hasEdge(\"A\", \"B\"), g.degree(\"B\");\n" +
                    "        print \"nbrs_a:\", g.neighbors(\"A\").length;\n" +
                    "        List of String bfs = g.bfsOrder(\"A\");\n" +
                    "        print \"bfs_len:\", bfs.length, \"first:\", bfs.get(0);\n" +
                    "        print \"shortest_ac:\", g.shortestPathCost(\"A\", \"C\");\n" +
                    "        print \"shortest_az:\", g.shortestPathCost(\"A\", \"Z\");\n" +
                    "        print \"components:\", g.connectedComponentsCount();\n" +
                    "        NxGraph dg = NetworkX.diGraph();\n" +
                    "        dg.addUnweightedEdge(\"P\", \"Q\");\n" +
                    "        dg.addUnweightedEdge(\"Q\", \"R\");\n" +
                    "        dg.addUnweightedEdge(\"R\", \"P\");\n" +
                    "        StringMap<double> pr = dg.pageRank(20, 0.85);\n" +
                    "        double totalPr = pr.get(\"P\") + pr.get(\"Q\") + pr.get(\"R\");\n" +
                    "        double diff = totalPr - 1.0;\n" +
                    "        if diff < 0.0 { diff = 0.0 - diff; }\n" +
                    "        print \"pr_sum_ok:\", diff < 0.001, \"dg_comp:\", dg.connectedComponentsCount();\n" +
                    "    }\n" +
                    "}\n";

                string path = scope.WriteProjectFile("networkx_test.era", src);
                string output = CompileZeroWarningsRoundTripAndRun(src, path, scope.ProjectDir, "graph.networkx");

                Assert.Contains("counts: 4 3 true 2\n", output, "node/edge counts, hasEdge, degree");
                Assert.Contains("nbrs_a: 2\n", output, "neighbors count for A");
                Assert.Contains("bfs_len: 3 first: A\n", output, "BFS traversal from A");
                Assert.Contains("shortest_ac: 5\n", output, "Dijkstra shortest path A->B->C = 5");
                Assert.Contains("shortest_az: -1\n", output, "Unreachable node returns -1");
                Assert.Contains("components: 2\n", output, "Undirected connected components = 2");
                Assert.Contains("pr_sum_ok: true dg_comp: 1\n", output, "PageRank sums to 1 and directed cycle has 1 component");
            }
        }

        [Test]
        public void NebulaWave_TestPyTest_SuiteAndApprox_ZeroWarnings()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            using (TempScope scope = new TempScope("test_pytest", repoRoot))
            {
                string stdout;
                string stderr;
                int loadCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "pytest");
                Assert.Equal(0, loadCode, "era load pytest failed: " + stderr);

                string src =
                    "use PyTest\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        PyTestSuite s = PyTest.suite(\"math\");\n" +
                    "        s.checkTrue(\"truth\", 2 + 2 == 4);\n" +
                    "        s.checkEqualStr(\"str_ok\", \"era\", \"era\");\n" +
                    "        s.checkEqualInt(\"int_ok\", 42, 42);\n" +
                    "        s.checkApprox(\"approx_ok\", 3.14159, 3.1416, 0.001);\n" +
                    "        s.checkEqualInt(\"int_fail\", 10, 11);\n" +
                    "        print \"counts:\", s.passedCount(), s.failedCount(), s.totalCount(), s.allPassed();\n" +
                    "        print \"approx_fn:\", PyTest.approx(1.0, 1.005, 0.01), PyTest.approx(1.0, 2.0, 0.01);\n" +
                    "        print \"summary:\", s.summary();\n" +
                    "        print \"fail_count_list:\", s.failures().length;\n" +
                    "    }\n" +
                    "}\n";

                string path = scope.WriteProjectFile("pytest_test.era", src);
                string output = CompileZeroWarningsRoundTripAndRun(src, path, scope.ProjectDir, "test.pytest");

                Assert.Contains("counts: 4 1 5 false\n", output, "suite counts and allPassed");
                Assert.Contains("approx_fn: true false\n", output, "PyTest.approx helper");
                Assert.Contains("summary: [math] 4 passed, 1 failed (total 5)\n", output, "suite summary");
                Assert.Contains("fail_count_list: 1\n", output, "failure list length");
            }
        }

        [Test]
        public void NebulaWave_WebRouter_RoutingParamsAndOpenApi_ZeroWarnings()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            using (TempScope scope = new TempScope("web_router", repoRoot))
            {
                string stdout;
                string stderr;
                int loadCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "router");
                Assert.Equal(0, loadCode, "era load router failed: " + stderr);

                string src =
                    "use Router\n" +
                    "type PingHandler implements RouteHandler {\n" +
                    "    function handle using HttpReq req returns HttpRes {\n" +
                    "        return Router.okJson(\"{\\\"method\\\":\\\"\" + req.method() + \"\\\",\\\"path\\\":\\\"\" + req.path() + \"\\\"}\");\n" +
                    "    }\n" +
                    "}\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        RouterApp app = Router.app(\"DemoAPI\", \"0.1.0\");\n" +
                    "        app.get(\"/ping\", new PingHandler());\n" +
                    "        app.getFn(\"/users/{id}\", (req) => Router.okJson(\"{\\\"id\\\":\\\"\" + req.pathParam(\"id\") + \"\\\",\\\"q\\\":\\\"\" + req.queryParam(\"q\") + \"\\\"}\"));\n" +
                    "        app.postFn(\"/echo\", (req) => Router.json(201, req.body()));\n" +
                    "        HttpRes r1 = app.dispatch(\"GET\", \"/ping\", \"\");\n" +
                    "        HttpRes r2 = app.dispatch(\"GET\", \"/users/42?q=hello\", \"\");\n" +
                    "        HttpRes r3 = app.dispatch(\"POST\", \"/echo\", \"{\\\"ok\\\":true}\");\n" +
                    "        HttpRes r4 = app.dispatch(\"DELETE\", \"/ping\", \"\");\n" +
                    "        HttpRes r5 = app.dispatch(\"GET\", \"/missing\", \"\");\n" +
                    "        print \"r1:\", r1.status(), r1.contentType(), r1.body();\n" +
                    "        print \"r2:\", r2.status(), r2.body();\n" +
                    "        print \"r3:\", r3.status(), r3.body();\n" +
                    "        print \"r4:\", r4.status(), r4.body();\n" +
                    "        print \"r5:\", r5.status(), r5.body().contains(\"Not Found\");\n" +
                    "        print \"http11_ok:\", r1.toHttp11().startsWith(\"HTTP/1.1 200 OK\");\n" +
                    "        print \"openapi:\", app.openApiSummaryJson();\n" +
                    "    }\n" +
                    "}\n";

                string path = scope.WriteProjectFile("router_test.era", src);
                string output = CompileZeroWarningsRoundTripAndRun(src, path, scope.ProjectDir, "web.router");

                Assert.Contains("r1: 200 application/json {\"method\":\"GET\",\"path\":\"/ping\"}\n", output, "interface RouteHandler GET /ping");
                Assert.Contains("r2: 200 {\"id\":\"42\",\"q\":\"hello\"}\n", output, "path and query param extraction");
                Assert.Contains("r3: 201 {\"ok\":true}\n", output, "POST /echo returns 201 with body");
                Assert.Contains("r4: 405 {\"detail\":\"Method Not Allowed\"}\n", output, "wrong method returns 405");
                Assert.Contains("r5: 404 true\n", output, "unknown route returns 404");
                Assert.Contains("http11_ok: true\n", output, "toHttp11 formats HTTP/1.1 response");
                Assert.Contains("\"title\":\"DemoAPI\"", output, "openApiSummaryJson title");
                Assert.Contains("\"path\":\"/users/{id}\"", output, "openApiSummaryJson route template");
            }
        }

        [Test]
        public void NebulaWave_BundleDataScience_TransitiveInstallAndQuickDescribe_ZeroWarnings()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            using (TempScope scope = new TempScope("bundle_ds", repoRoot))
            {
                string stdout;
                string stderr;
                int loadCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "datascience");
                Assert.Equal(0, loadCode, "era load datascience failed: " + stderr);

                string indexPath = CosmosPathResolver.GetProjectIndexPath(scope.ProjectDir);
                CosmosProjectIndex index = CosmosProjectIndex.Load(indexPath);
                CosmosIndexEntry bundleEntry;
                CosmosIndexEntry numpyEntry;
                CosmosIndexEntry pandasEntry;
                CosmosIndexEntry matplotEntry;
                Assert.True(index.TryFindNebula("bundle.datascience", out bundleEntry), "index contains bundle.datascience");
                Assert.True(index.TryFindNebula("num.numpy", out numpyEntry), "index contains transitive num.numpy");
                Assert.True(index.TryFindNebula("data.pandas", out pandasEntry), "index contains transitive data.pandas");
                Assert.True(index.TryFindNebula("viz.matplotlib", out matplotEntry), "index contains transitive viz.matplotlib");

                CosmosLockfile lockfile = CosmosLockfile.Load(CosmosPathResolver.GetLockfilePath(scope.ProjectDir));
                CosmosLockEntry bundleLock = lockfile.Find("bundle.datascience");
                Assert.True(bundleLock != null && bundleLock.Direct, "bundle.datascience marked direct in lockfile");
                Assert.True(lockfile.Find("num.numpy") != null, "num.numpy in lockfile");
                Assert.True(lockfile.Find("data.pandas") != null, "data.pandas in lockfile");
                Assert.True(lockfile.Find("viz.matplotlib") != null, "viz.matplotlib in lockfile");

                string src =
                    "use DataScience\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        print \"ver:\", DataScience.version(), \"comps:\", DataScience.components();\n" +
                    "        print \"avail:\", DataScience.allComponentsAvailable();\n" +
                    "        print \"desc:\", DataScience.quickDescribe([2.0, 4.0, 6.0, 8.0]);\n" +
                    "    }\n" +
                    "}\n";

                string path = scope.WriteProjectFile("datascience_bundle_test.era", src);
                string output = CompileZeroWarningsRoundTripAndRun(src, path, scope.ProjectDir, "bundle.datascience");

                Assert.Contains("ver: 1.0.0 comps: num.numpy,data.pandas,viz.matplotlib\n", output, "bundle metadata");
                Assert.Contains("avail: true\n", output, "all bundled nebulae available");
                Assert.Contains("desc: count=4,sum=20,mean=5\n", output, "quickDescribe via NumPy");
            }
        }
    }
}
