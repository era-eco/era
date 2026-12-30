using System;
using System.IO;
using System.Text;

namespace Era.M1.Tests
{
    public sealed class ReleaseCliTests
    {
        private sealed class TempWorkspace : IDisposable
        {
            public readonly string Root;

            public TempWorkspace()
            {
                Root = Path.Combine(
                    Path.GetTempPath(),
                    "era_m1_release_cli_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Root);
            }

            public string PathOf(string relativePath)
            {
                return Path.Combine(Root, relativePath);
            }

            public string WriteFile(string relativePath, string content)
            {
                string full = PathOf(relativePath);
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(full, content, new UTF8Encoding(false));
                return full;
            }

            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(Root))
                    {
                        Directory.Delete(Root, true);
                    }
                }
                catch
                {
                    // Best-effort temp cleanup.
                }
            }
        }

        private static string NormalizeLines(string text)
        {
            if (text == null)
            {
                return string.Empty;
            }
            return text.Replace("\r\n", "\n");
        }

        [Test]
        public void TrialReport_ValidatesRowsAndComputesExactProductTotals()
        {
            using (var ws = new TempWorkspace())
            {
                string trial = Path.Combine(TestToolRunner.FindRepoRoot(), "examples", "trial");
                File.Copy(Path.Combine(trial, "csv_report.era"), ws.PathOf("csv_report.era"));
                ToolResult check = TestToolRunner.RunTool("era", ws.Root, "check", "--strict", "csv_report.era");
                Assert.Equal(0, check.ExitCode, check.StdErr);
                ToolResult build = TestToolRunner.RunTool("era", ws.Root, "build", "csv_report.era", "-o", "report.erab");
                Assert.Equal(0, build.ExitCode, build.StdErr);

                const string header = "product,units,price_cents\n";
                CheckReport(ws, File.ReadAllText(Path.Combine(trial, "orders.csv")), 5, "58", "$450.00 (45000 cents)", "Backpack ($135.00)");
                CheckReport(ws, File.ReadAllText(Path.Combine(trial, "orders_week2.csv")), 5, "58", "$673.50 (67350 cents)", "Headphones ($178.00)");
                CheckReport(ws, header, 0, "0", "$0.00 (0 cents)", "none");
                CheckReport(ws, header + "Sample,50000,50000", 1, "50000", "$25000000.00 (2500000000 cents)", "Sample ($25000000.00)");
                CheckReport(ws, header + "Pen,1,600\nBook,1,1000\nPen,1,600", 3, "3", "$22.00 (2200 cents)", "Pen ($12.00)");
                CheckReport(ws, header + "\"A,B\",0,1\nZero,2,0", 2, "2", "$0.00 (0 cents)", "A,B ($0.00)");
                CheckReport(ws, header + "Max,1,9223372036854775807", 1, "1", "$92233720368547758.07 (9223372036854775807 cents)", "Max ($92233720368547758.07)");

                CheckRejected(ws, "", "row 1: missing header");
                CheckRejected(ws, "product,price_cents,units\nPen,12,2", "row 1: expected header");
                CheckRejected(ws, header + "Pen,1,200\nMug,3", "row 3: expected product,units,price_cents");
                CheckRejected(ws, header + "Mug,1,20,extra", "row 2: expected product,units,price_cents");
                CheckRejected(ws, header + "  ,1,5", "row 2: missing product");
                CheckRejected(ws, header + "Mug,1,", "row 2: price_cents");
                CheckRejected(ws, header + "Mug,abc,2", "row 2: units");
                CheckRejected(ws, header + "Return,-1,750", "row 2: units cannot be negative");
                CheckRejected(ws, header + "Item,1,-50", "row 2: price_cents cannot be negative");
                CheckRejected(ws, header + "Item,9223372036854775808,0", "row 2: units");
                CheckRejected(ws, header + "Item,2,9223372036854775807", "row 2: total revenue");
                CheckRejected(ws, header + "Item,1,9223372036854775807\nItem,1,1", "row 3: total revenue");
                CheckRejected(ws, header + "Item,9223372036854775807,0\nItem,1,0", "row 3: total units");
            }
        }

        private static void CheckReport(TempWorkspace ws, string csv, int count, string units, string revenue, string top)
        {
            ws.WriteFile("orders.csv", csv);
            ToolResult run = TestToolRunner.RunTool("era", ws.Root, "report.erab");
            Assert.Equal(0, run.ExitCode, run.StdErr);
            Assert.Equal("=== Order Report: orders.csv ===\nRows:          " + count +
                "\nTotal units:   " + units + "\nTotal revenue: " + revenue +
                "\nTop product:   " + top + "\n", NormalizeLines(run.StdOut), csv);
        }

        private static void CheckRejected(TempWorkspace ws, string csv, string reason)
        {
            ws.WriteFile("orders.csv", csv);
            ToolResult run = TestToolRunner.RunTool("era", ws.Root, "report.erab");
            Assert.True(run.ExitCode != 0, "Expected failure for " + csv);
            Assert.Equal("", run.StdOut, "No partial report on failure");
            Assert.Contains("orders.csv " + reason, run.StdErr, run.StdErr);
        }

        private static void AssertValidErabFile(string erabPath)
        {
            Assert.True(File.Exists(erabPath), "Expected .erab file at " + erabPath);
            byte[] bytes = File.ReadAllBytes(erabPath);
            Assert.True(bytes.Length >= 32, "Expected at least 32-byte ERAB header");
            Assert.Equal((byte)'E', bytes[0], "ERAB magic byte 0");
            Assert.Equal((byte)'R', bytes[1], "ERAB magic byte 1");
            Assert.Equal((byte)'A', bytes[2], "ERAB magic byte 2");
            Assert.Equal((byte)'B', bytes[3], "ERAB magic byte 3");
        }

        [Test]
        public void Cli_VersionAndHelp_Flags_ExitZero()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                ToolResult eraVersion = TestToolRunner.RunTool("era", ws.Root, "--version");
                Assert.Equal(0, eraVersion.ExitCode, "era --version exit code. StdErr: " + eraVersion.StdErr);
                Assert.Contains("era 0.3.0", eraVersion.StdOut, "era --version stdout");

                ToolResult eraShortVersion = TestToolRunner.RunTool("era", ws.Root, "-v");
                Assert.Equal(0, eraShortVersion.ExitCode, "era -v exit code. StdErr: " + eraShortVersion.StdErr);
                Assert.Contains("era 0.3.0", eraShortVersion.StdOut, "era -v stdout");

                ToolResult eracVersion = TestToolRunner.RunTool("erac", ws.Root, "--version");
                Assert.Equal(0, eracVersion.ExitCode, "erac --version exit code. StdErr: " + eracVersion.StdErr);
                Assert.Contains("erac 0.3.0", eracVersion.StdOut, "erac --version stdout");

                ToolResult eracShortVersion = TestToolRunner.RunTool("erac", ws.Root, "-v");
                Assert.Equal(0, eracShortVersion.ExitCode, "erac -v exit code. StdErr: " + eracShortVersion.StdErr);
                Assert.Contains("erac 0.3.0", eracShortVersion.StdOut, "erac -v stdout");

                ToolResult eraHelp = TestToolRunner.RunTool("era", ws.Root, "--help");
                Assert.Equal(0, eraHelp.ExitCode, "era --help exit code. StdErr: " + eraHelp.StdErr);
                Assert.True(eraHelp.StdOut.Trim().Length > 0, "era --help should produce non-empty output");
                Assert.Contains("usage:", eraHelp.StdOut.ToLowerInvariant(), "era --help usage text");

                ToolResult eraShortHelp = TestToolRunner.RunTool("era", ws.Root, "-h");
                Assert.Equal(0, eraShortHelp.ExitCode, "era -h exit code. StdErr: " + eraShortHelp.StdErr);
                Assert.True(eraShortHelp.StdOut.Trim().Length > 0, "era -h should produce non-empty output");
                Assert.Contains("usage:", eraShortHelp.StdOut.ToLowerInvariant(), "era -h usage text");

                ToolResult eracHelp = TestToolRunner.RunTool("erac", ws.Root, "--help");
                Assert.Equal(0, eracHelp.ExitCode, "erac --help exit code. StdErr: " + eracHelp.StdErr);
                Assert.True(eracHelp.StdOut.Trim().Length > 0, "erac --help should produce non-empty output");
                Assert.Contains("usage:", eracHelp.StdOut.ToLowerInvariant(), "erac --help usage text");

                ToolResult eracShortHelp = TestToolRunner.RunTool("erac", ws.Root, "-h");
                Assert.Equal(0, eracShortHelp.ExitCode, "erac -h exit code. StdErr: " + eracShortHelp.StdErr);
                Assert.True(eracShortHelp.StdOut.Trim().Length > 0, "erac -h should produce non-empty output");
                Assert.Contains("usage:", eracShortHelp.StdOut.ToLowerInvariant(), "erac -h usage text");
            }
        }

        [Test]
        public void Cli_EraBuild_DefaultAndCustomOutput_EmitsValidErab()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string srcPath = ws.WriteFile(
                    "build_sample.era",
                    "use Io\nIo.println(\"build-ok\");\n");
                string defaultErab = ws.PathOf("build_sample.erab");
                string customErab = ws.PathOf(Path.Combine("out", "custom.erab"));

                ToolResult customBuild = TestToolRunner.RunTool("era", ws.Root, "build", srcPath, "-o", customErab);
                Assert.Equal(0, customBuild.ExitCode, "era build -o exit code. StdErr: " + customBuild.StdErr);
                AssertValidErabFile(customErab);

                ToolResult runCustom = TestToolRunner.RunTool("era", ws.Root, customErab);
                Assert.Equal(0, runCustom.ExitCode, "era run custom .erab exit code. StdErr: " + runCustom.StdErr);
                Assert.Equal("build-ok\n", NormalizeLines(runCustom.StdOut), "era custom .erab stdout");

                ToolResult defaultBuild = TestToolRunner.RunTool("era", ws.Root, "build", srcPath);
                Assert.Equal(0, defaultBuild.ExitCode, "era build default exit code. StdErr: " + defaultBuild.StdErr);
                AssertValidErabFile(defaultErab);

                ToolResult runDefault = TestToolRunner.RunTool("era", ws.Root, defaultErab);
                Assert.Equal(0, runDefault.ExitCode, "era run default .erab exit code. StdErr: " + runDefault.StdErr);
                Assert.Equal("build-ok\n", NormalizeLines(runDefault.StdOut), "era default .erab stdout");
            }
        }

        [Test]
        public void Cli_EraRun_StdlibSource_CleansTempErab_And_PropagatesExitCode()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string stdlibSrcPath = ws.WriteFile(
                    "stdlib_probe.era",
                    "use Math\n" +
                    "use Collections\n" +
                    "use Io\n" +
                    "\n" +
                    "List<double> xs = new List<double>();\n" +
                    "xs.add(Math.pow(2, 3));\n" +
                    "xs.add(Math.sqrt(81));\n" +
                    "Collections.sort(xs);\n" +
                    "Io.printNumber(Collections.sum(xs));\n" +
                    "Io.println(\"\");\n");

                ToolResult runRes = TestToolRunner.RunTool("era", ws.Root, "run", stdlibSrcPath);
                Assert.Equal(0, runRes.ExitCode, "era run stdlib exit code. StdErr: " + runRes.StdErr);
                Assert.Equal("17\n", NormalizeLines(runRes.StdOut), "era run stdlib stdout");

                string[] leftoverErab = Directory.GetFiles(ws.Root, "*.erab", SearchOption.AllDirectories);
                Assert.Equal(0, leftoverErab.Length, "era run must not leave temporary .erab files in workspace");

                string exitSrcPath = ws.WriteFile(
                    "exit_code.era",
                    "use System\n" +
                    "use Io\n" +
                    "Io.println(\"before-exit\");\n" +
                    "System.exit(7);\n");

                ToolResult exitRes = TestToolRunner.RunTool("era", ws.Root, "run", exitSrcPath);
                Assert.Equal(7, exitRes.ExitCode, "era run should propagate System.exit(7)");
                Assert.Equal("before-exit\n", NormalizeLines(exitRes.StdOut), "era run exit stdout");

                string[] leftoverAfterExit = Directory.GetFiles(ws.Root, "*.erab", SearchOption.AllDirectories);
                Assert.Equal(0, leftoverAfterExit.Length, "era run must clean temporary .erab even on non-zero exit");
            }
        }

        [Test]
        public void Cli_NegativeCases_ReturnExitCode2()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                ToolResult noArgs = TestToolRunner.RunTool("era", ws.Root);
                Assert.Equal(2, noArgs.ExitCode, "era with 0 args should exit 2");
                Assert.True(noArgs.StdErr.Trim().Length > 0, "era 0 args stderr should be non-empty");

                ToolResult bogusFlag = TestToolRunner.RunTool("era", ws.Root, "--bogus-flag", "x.erab");
                Assert.Equal(2, bogusFlag.ExitCode, "era --bogus-flag should exit 2");
                Assert.True(bogusFlag.StdErr.Trim().Length > 0, "era --bogus-flag stderr should be non-empty");

                ToolResult buildMissing = TestToolRunner.RunTool("era", ws.Root, "build", ws.PathOf("missing.era"));
                Assert.Equal(2, buildMissing.ExitCode, "era build missing.era should exit 2");
                Assert.True(buildMissing.StdErr.Trim().Length > 0, "era build missing.era stderr should be non-empty");

                ToolResult runMissing = TestToolRunner.RunTool("era", ws.Root, "run", ws.PathOf("missing.era"));
                Assert.Equal(2, runMissing.ExitCode, "era run missing.era should exit 2");
                Assert.True(runMissing.StdErr.Trim().Length > 0, "era run missing.era stderr should be non-empty");
            }
        }

        [Test]
        public void Examples_HelloEra_And_StdlibShowcase_CompileAndRunCleanly()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string examplesDir = Path.Combine(repoRoot, "examples");
            string helloSrc = Path.Combine(examplesDir, "hello_era.era");
            string showcaseSrc = Path.Combine(examplesDir, "stdlib_showcase.era");
            string programSrc = Path.Combine(examplesDir, "program.era");

            Assert.True(File.Exists(helloSrc), "Expected example file at " + helloSrc);
            Assert.True(File.Exists(showcaseSrc), "Expected example file at " + showcaseSrc);
            Assert.True(File.Exists(programSrc), "Expected example file at " + programSrc);

            using (TempWorkspace ws = new TempWorkspace())
            {
                string programErab = ws.PathOf("program.erab");
                ToolResult programComp = TestToolRunner.RunTool("erac", ws.Root, programSrc, "-o", programErab);
                Assert.Equal(0, programComp.ExitCode, "erac program.era failed: " + programComp.StdErr);
                AssertValidErabFile(programErab);

                ToolResult programRun = TestToolRunner.RunTool("era", ws.Root, programErab);
                Assert.Equal(0, programRun.ExitCode, "era program.erab failed: " + programRun.StdErr);
                Assert.Equal(
                    "Gokulprasath 10\n",
                    NormalizeLines(programRun.StdOut),
                    "program.era stdout");

                string helloErab = ws.PathOf("hello_era.erab");
                ToolResult helloComp = TestToolRunner.RunTool("erac", ws.Root, helloSrc, "-o", helloErab);
                Assert.Equal(0, helloComp.ExitCode, "erac hello_era.era failed: " + helloComp.StdErr);
                AssertValidErabFile(helloErab);

                ToolResult helloRun = TestToolRunner.RunTool("era", ws.Root, helloErab);
                Assert.Equal(0, helloRun.ExitCode, "era hello_era.erab failed: " + helloRun.StdErr);
                Assert.Equal(
                    "Hello, ERA v0.2.0!\nadd(20, 22) = 42, sum(1..10) = 55\nTeam: ERA v0.2.0\n",
                    NormalizeLines(helloRun.StdOut),
                    "hello_era.era stdout");

                string showcaseErab = ws.PathOf("stdlib_showcase.erab");
                ToolResult showcaseComp = TestToolRunner.RunTool("erac", ws.Root, showcaseSrc, "-o", showcaseErab);
                Assert.Equal(0, showcaseComp.ExitCode, "erac stdlib_showcase.era failed: " + showcaseComp.StdErr);
                AssertValidErabFile(showcaseErab);

                ToolResult showcaseRun = TestToolRunner.RunTool("era", ws.Root, showcaseErab);
                Assert.Equal(0, showcaseRun.ExitCode, "era stdlib_showcase.erab failed: " + showcaseRun.StdErr);
                Assert.Equal(
                    "ERA v0.2.0 Stdlib Showcase\n" +
                    "Math: sqrt(144)=12, pow(2,8)=256, gcd(48,18)=6\n" +
                    "Stream even squares sorted: [4, 16, 36, 64, 100] (reversed: [100, 64, 36, 16, 4])\n" +
                    "Collections: sum=220, min=4, max=100, first>30=36\n",
                    NormalizeLines(showcaseRun.StdOut),
                    "stdlib_showcase.era stdout");
            }
        }
    }
}
