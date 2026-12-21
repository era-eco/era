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
    public sealed class NebulaPhase2Tests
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
                    "era_nebula_p2_" + prefix + "_" + Guid.NewGuid().ToString("N"));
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

        private static ErabModule CompileViaLoader(string source, string virtualPath, params string[] extraRoots)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, virtualPath, extraRoots);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            return BytecodeEmitter.Emit(resolved);
        }

        private static ErabModule CompileViaLoaderNoLines(string source, string virtualPath, params string[] extraRoots)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, virtualPath, extraRoots);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            return BytecodeEmitter.Emit(resolved, true, false);
        }

        private static string CompileRoundTripAndRun(
            string source,
            string virtualPath,
            string workingDirectory,
            out ErabModule compiledOut)
        {
            compiledOut = CompileViaLoader(source, virtualPath);
            byte[] raw = ErabWriter.Serialize(compiledOut);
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

        private static void LoadPhase2Nebulae(string projectDir, string repoRoot)
        {
            string nebulaeDir = Path.Combine(repoRoot, "nebulae");
            string numpyDir = Path.Combine(nebulaeDir, "num.numpy");
            string pandasDir = Path.Combine(nebulaeDir, "data.pandas");
            string matplotDir = Path.Combine(nebulaeDir, "viz.matplotlib");

            string stdout;
            string stderr;
            int c1 = RunCosmosCli(projectDir, out stdout, out stderr, "load", "numpy", "--from", numpyDir);
            Assert.Equal(0, c1, "load numpy failed: " + stderr);

            int c2 = RunCosmosCli(projectDir, out stdout, out stderr, "load", "pandas", "--from", pandasDir);
            Assert.Equal(0, c2, "load pandas failed: " + stderr);

            int c3 = RunCosmosCli(projectDir, out stdout, out stderr, "load", "matplot", "--from", matplotDir);
            Assert.Equal(0, c3, "load matplot failed: " + stderr);
        }

        [Test]
        public void NebulaPhase2_Cli_InstallNumpyPandasMatplot_TransitiveDeps_LockAndDoctor()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            using (TempScope scope = new TempScope("cli_deps", repoRoot))
            {
                string stdout;
                string stderr;

                // Installing pandas without --from resolves local repo nebulae/data.pandas AND transitive num.numpy
                int loadPandas = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "pandas");
                Assert.Equal(0, loadPandas, "era load pandas failed: " + stderr);

                string indexPath = CosmosPathResolver.GetProjectIndexPath(scope.ProjectDir);
                string lockPath = CosmosPathResolver.GetLockfilePath(scope.ProjectDir);
                Assert.True(File.Exists(indexPath), ".era/cosmos/index.json should exist after load pandas");
                Assert.True(File.Exists(lockPath), "era.cosmos.lock should exist after load pandas");

                CosmosProjectIndex idxAfterPandas = CosmosProjectIndex.Load(indexPath);
                CosmosIndexEntry pandasIdxEntry;
                CosmosIndexEntry numpyIdxEntry;
                Assert.True(idxAfterPandas.TryFindNebula("data.pandas", out pandasIdxEntry), "index must contain data.pandas");
                Assert.True(idxAfterPandas.TryFindNebula("num.numpy", out numpyIdxEntry), "index must contain transitive dependency num.numpy");

                CosmosLockfile lockAfterPandas = CosmosLockfile.Load(lockPath);
                CosmosLockEntry pandasLock = lockAfterPandas.Find("data.pandas");
                CosmosLockEntry numpyLock = lockAfterPandas.Find("num.numpy");
                Assert.True(pandasLock != null, "lockfile must contain data.pandas");
                Assert.True(numpyLock != null, "lockfile must contain transitive num.numpy");
                Assert.True(pandasLock.Direct, "data.pandas should be marked direct");
                Assert.False(numpyLock.Direct, "num.numpy should initially be marked transitive (Direct=false)");

                // Now load numpy explicitly + matplot
                int loadNumpyMatplot = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "numpy", "matplot");
                Assert.Equal(0, loadNumpyMatplot, "era load numpy matplot failed: " + stderr);

                CosmosProjectIndex idxFinal = CosmosProjectIndex.Load(indexPath);
                CosmosIndexEntry finalNumpy;
                CosmosIndexEntry finalPandas;
                CosmosIndexEntry finalMatplot;
                Assert.True(idxFinal.TryFindNebula("num.numpy", out finalNumpy), "final index contains num.numpy");
                Assert.True(idxFinal.TryFindNebula("data.pandas", out finalPandas), "final index contains data.pandas");
                Assert.True(idxFinal.TryFindNebula("viz.matplotlib", out finalMatplot), "final index contains viz.matplotlib");

                CosmosLockfile lockFinal = CosmosLockfile.Load(lockPath);
                Assert.True(lockFinal.Find("viz.matplotlib") != null, "final lockfile contains viz.matplotlib");

                int syncFrozen = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "sync", "--frozen");
                Assert.Equal(0, syncFrozen, "cosmos sync --frozen failed: " + stderr);

                int doctorCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "doctor", "--json");
                Assert.Equal(0, doctorCode, "cosmos doctor --json failed: " + stderr + "\n" + stdout);
                NebulaJsonObject docObj = NebulaJson.ParseObject(stdout);
                Assert.True(docObj.GetBool("ok", false), "doctor ok should be true");
                Assert.Equal("nebula-abi-1", docObj.GetString("abiVersion"), "doctor abiVersion");
            }
        }

        [Test]
        public void NebulaPhase2_NumPy_And_LinAlg_EndToEnd()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            using (TempScope scope = new TempScope("numpy_e2e", repoRoot))
            {
                LoadPhase2Nebulae(scope.ProjectDir, repoRoot);

                string src =
                    "use NumPy\n" +
                    "use Errors\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        NDArray z = NumPy.zeros(3);\n" +
                    "        NDArray o = NumPy.ones(3);\n" +
                    "        NDArray lin = NumPy.linspace(0.0, 4.0, 5);\n" +
                    "        print \"z_sum:\", z.sum(), \"o_sum:\", o.sum();\n" +
                    "        print \"lin_stats:\", lin.sum(), lin.mean(), lin.std();\n" +
                    "        double d = o.dot(NumPy.full(3, 2.0));\n" +
                    "        print \"dot:\", d;\n" +
                    "        List<double> aVals = [4.0, 7.0, 2.0, 6.0];\n" +
                    "        NDArray a = NDArray.of2d(2, 2, aVals);\n" +
                    "        NDArray aT = a.transpose();\n" +
                    "        print \"aT_01:\", aT.at(0, 1);\n" +
                    "        double detA = LinAlg.det(a);\n" +
                    "        NDArray aInv = LinAlg.inv(a);\n" +
                    "        NDArray prod = a.matmul(aInv);\n" +
                    "        print \"det:\", detA, \"prod00:\", prod.at(0, 0), \"prod01:\", prod.at(0, 1), \"prod11:\", prod.at(1, 1);\n" +
                    "        List<double> bVals = [1.0, 0.0];\n" +
                    "        NDArray b = NDArray.of1d(bVals);\n" +
                    "        NDArray sol = LinAlg.solve(a, b);\n" +
                    "        print \"solve:\", sol.get(0), sol.get(1);\n" +
                    "        try {\n" +
                    "            NDArray bad = NDArray.of2d(2, 2, [1.0, 2.0, 2.0, 4.0]);\n" +
                    "            LinAlg.inv(bad);\n" +
                    "        } catch ArithmeticError as err {\n" +
                    "            print \"singular_caught:\", err.getKind();\n" +
                    "        }\n" +
                    "        try {\n" +
                    "            o.dot(lin);\n" +
                    "        } catch InvalidArgumentError as argErr {\n" +
                    "            print \"shape_caught:\", argErr.getKind();\n" +
                    "        }\n" +
                    "    }\n" +
                    "}\n";

                string path = scope.WriteProjectFile("numpy_test.era", src);
                ErabModule mod;
                string output = CompileRoundTripAndRun(src, path, scope.ProjectDir, out mod);

                Assert.Equal(ErabModule.V16MinorVersion, mod.MinorVersion, "NumPy test emits v1.6 with line tables");
                Assert.Equal(ErabModule.V15MinorVersion, CompileViaLoaderNoLines(src, path).MinorVersion, "NumPy test emits v1.5 without line tables");
                Assert.Contains("z_sum: 0 o_sum: 3\n", output, "zeros and ones sum");
                Assert.Contains("lin_stats: 10 2 ", output, "linspace sum and mean");
                Assert.Contains("dot: 6\n", output, "dot product");
                Assert.Contains("aT_01: 2\n", output, "transpose element (0,1)");
                Assert.Contains("det: 10 prod00: 1 prod01: 0 prod11: 1\n", output, "det and a*inv(a)=I");
                Assert.Contains("solve: 0.6 -0.2\n", output, "LinAlg.solve(a, [1,0])");
                Assert.Contains("singular_caught: ArithmeticError\n", output, "singular matrix throws ArithmeticError");
                Assert.Contains("shape_caught: InvalidArgumentError\n", output, "dot shape mismatch throws InvalidArgumentError");
            }
        }

        [Test]
        public void NebulaPhase2_Pandas_DataFrame_Operations_And_Errors()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            using (TempScope scope = new TempScope("pandas_e2e", repoRoot))
            {
                LoadPhase2Nebulae(scope.ProjectDir, repoRoot);

                string src =
                    "use Pandas\n" +
                    "use Errors\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        String csv1 = \"dept,emp,salary\\nEng,Alice,120.0\\nSales,Bob,90.0\\nEng,Cara,150.0\\nSales,Dan,110.0\\n\";\n" +
                    "        DataFrame df = Pandas.fromCsv(csv1);\n" +
                    "        DataFrame sub = df.select([\"dept\", \"salary\"]).filterGt(\"salary\", 100.0).sortBy(\"salary\", false);\n" +
                    "        print \"sub_rows:\", sub.rowCount();\n" +
                    "        List<double> bonus = [12.0, 9.0, 15.0, 11.0];\n" +
                    "        DataFrame withBonus = df.addNumericColumn(\"bonus\", bonus);\n" +
                    "        print \"bonus_cols:\", withBonus.colCount();\n" +
                    "        DataFrame grp = df.groupMean(\"dept\", \"salary\");\n" +
                    "        print \"grp_md:\\n\" + grp.toMarkdown();\n" +
                    "        String csv2 = \"dept,lead\\nEng,Eve\\nSales,Frank\\n\";\n" +
                    "        DataFrame deptLeads = Pandas.fromCsv(csv2);\n" +
                    "        DataFrame joined = df.innerJoin(deptLeads, \"dept\");\n" +
                    "        print \"joined_rows:\", joined.rowCount(), \"joined_cols:\", joined.colCount();\n" +
                    "        DataFrame desc = df.describe();\n" +
                    "        print \"desc_rows:\", desc.rowCount();\n" +
                    "        String outCsv = grp.toCsv();\n" +
                    "        print \"csv_has_header:\", outCsv;\n" +
                    "        try {\n" +
                    "            df.column(\"nonexistent\");\n" +
                    "        } catch InvalidArgumentError as colErr {\n" +
                    "            print \"missing_col:\", colErr.getKind();\n" +
                    "        }\n" +
                    "        df.close();\n" +
                    "        try {\n" +
                    "            df.toMarkdown();\n" +
                    "        } catch NebulaError as nebErr {\n" +
                    "            print \"closed_err:\", nebErr.getKind();\n" +
                    "        }\n" +
                    "    }\n" +
                    "}\n";

                string path = scope.WriteProjectFile("pandas_test.era", src);
                ErabModule mod;
                string output = CompileRoundTripAndRun(src, path, scope.ProjectDir, out mod);

                Assert.Equal(ErabModule.V16MinorVersion, mod.MinorVersion, "Pandas test emits v1.6 with line tables");
                Assert.Equal(ErabModule.V15MinorVersion, CompileViaLoaderNoLines(src, path).MinorVersion, "Pandas test emits v1.5 without line tables");
                Assert.Contains("sub_rows: 3\n", output, "select/filterGt/sortBy row count");
                Assert.Contains("bonus_cols: 4\n", output, "addNumericColumn adds 4th column");
                Assert.Contains("| dept  | salary_mean |", output, "groupMean markdown header");
                Assert.Contains("135", output, "Eng mean salary 135");
                Assert.Contains("100", output, "Sales mean salary 100");
                Assert.Contains("joined_rows: 4 joined_cols: 4\n", output, "innerJoin dimensions");
                Assert.Contains("desc_rows: 1\n", output, "describe row count for 1 numeric column");
                Assert.Contains("dept,salary_mean", output, "toCsv header");
                Assert.Contains("missing_col: InvalidArgumentError\n", output, "missing column throws InvalidArgumentError");
                Assert.Contains("closed_err: NebulaError\n", output, "closed DataFrame throws NebulaError");
            }
        }

        [Test]
        public void NebulaPhase2_MatPlot_SvgAndHtml_Generation_And_Save()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            using (TempScope scope = new TempScope("matplot_e2e", repoRoot))
            {
                LoadPhase2Nebulae(scope.ProjectDir, repoRoot);

                string svgOutPath = Path.Combine(scope.ProjectDir, "chart.svg").Replace('\\', '/');
                string htmlOutPath = Path.Combine(scope.ProjectDir, "chart.html").Replace('\\', '/');

                string src =
                    "use MatPlot\n" +
                    "use Errors\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        Figure f1 = MatPlot.figure();\n" +
                    "        f1.setTitle(\"Line & Scatter\");\n" +
                    "        f1.setXLabel(\"X\");\n" +
                    "        f1.setYLabel(\"Y\");\n" +
                    "        f1.line([1.0, 2.0, 3.0], [2.0, 4.0, 6.0], \"Linear\");\n" +
                    "        f1.scatter([1.0, 2.0, 3.0], [2.5, 3.8, 6.2], \"Obs\");\n" +
                    "        String svg1 = f1.toSvg();\n" +
                    "        String html1 = f1.toHtml();\n" +
                    "        f1.saveSvg(\"" + svgOutPath + "\");\n" +
                    "        f1.saveHtml(\"" + htmlOutPath + "\");\n" +
                    "        print \"f1_series:\", f1.seriesCount(), \"svg_len:\", svg1.length, \"html_len:\", html1.length;\n" +
                    "        f1.close();\n" +
                    "        Figure f2 = MatPlot.figureWithSize(640, 360);\n" +
                    "        f2.bar([\"A\", \"B\", \"C\"], [10.0, 25.0, 15.0], \"Counts\");\n" +
                    "        f2.hist([1.0, 1.5, 2.0, 2.5, 3.0, 3.5], 3, \"Dist\");\n" +
                    "        String svg2 = f2.toSvg();\n" +
                    "        print \"f2_has_rect:\", svg2.contains(\"<rect\");\n" +
                    "        f2.close();\n" +
                    "    }\n" +
                    "}\n";

                string path = scope.WriteProjectFile("matplot_test.era", src);
                ErabModule mod;
                string output = CompileRoundTripAndRun(src, path, scope.ProjectDir, out mod);

                Assert.Equal(ErabModule.V16MinorVersion, mod.MinorVersion, "MatPlot test emits v1.6 with line tables");
                Assert.Equal(ErabModule.V15MinorVersion, CompileViaLoaderNoLines(src, path).MinorVersion, "MatPlot test emits v1.5 without line tables");
                Assert.Contains("f1_series: 2 ", output, "Figure 1 series count");
                Assert.Contains("f2_has_rect: true\n", output, "Bar/hist SVG contains rect elements");

                Assert.True(File.Exists(svgOutPath), "saveSvg should write file");
                Assert.True(File.Exists(htmlOutPath), "saveHtml should write file");

                string svgContent = File.ReadAllText(svgOutPath, Utf8NoBom);
                Assert.Contains("<svg", svgContent, "SVG starts/contains <svg");
                Assert.Contains("</svg>", svgContent, "SVG ends/contains </svg>");
                Assert.Contains("Line &amp; Scatter", svgContent, "SVG XML-escapes title");

                string htmlContent = File.ReadAllText(htmlOutPath, Utf8NoBom);
                Assert.Contains("<!DOCTYPE html>", htmlContent, "HTML contains doctype");
                Assert.Contains("<svg", htmlContent, "HTML embeds SVG");
                Assert.Contains("</svg>", htmlContent, "HTML closes embedded SVG");
            }
        }

        [Test]
        public void NebulaPhase2_DataScienceDemo_CompilesAndRunsCleanly()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string demoPath = Path.Combine(Path.Combine(repoRoot, "examples"), "nebula_datascience_demo.era");
            Assert.True(File.Exists(demoPath), "Expected demo example at " + demoPath);

            using (TempScope scope = new TempScope("demo_e2e", repoRoot))
            {
                LoadPhase2Nebulae(scope.ProjectDir, repoRoot);

                string demoSource = File.ReadAllText(demoPath, Utf8NoBom);
                string projectDemoPath = scope.WriteProjectFile("nebula_datascience_demo.era", demoSource);
                ErabModule demoMod;
                string demoOut = CompileRoundTripAndRun(demoSource, projectDemoPath, scope.ProjectDir, out demoMod);

                Assert.Equal(ErabModule.V16MinorVersion, demoMod.MinorVersion, "nebula_datascience_demo.era emits v1.6 with line tables");
                Assert.Equal(ErabModule.V15MinorVersion, CompileViaLoaderNoLines(demoSource, projectDemoPath).MinorVersion, "nebula_datascience_demo.era emits v1.5 without line tables");
                Assert.Contains("Nebulae available: true true true\n", demoOut, "Demo Nebulae available");
                Assert.Contains("dot(x, y): 40\n", demoOut, "Demo dot(x, y)");
                Assert.Contains("matmul(0,0): 2 det(A): 5 solve(A,b): 1 3\n", demoOut, "Demo matmul/det/solve");
                Assert.Contains("| region | revenue_mean |", demoOut, "Demo groupMean markdown");
                Assert.Contains("Caught NebulaError after close:", demoOut, "Demo NebulaError catch");
                Assert.Contains("DataFrame open after close: false\n", demoOut, "Demo DataFrame close");
            }
        }
    }
}
