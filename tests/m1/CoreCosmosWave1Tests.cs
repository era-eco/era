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
    public sealed class CoreCosmosWave1Tests
    {
        private static string NormalizeLines(string text)
        {
            return text == null ? string.Empty : text.Replace("\r\n", "\n");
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

        private static string CompileFacadeProgramAndRun(
            string nebulaDirName,
            string facadeFileName,
            string mainSource,
            string context)
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string nebulaDir = Path.Combine(repoRoot, "nebulae", nebulaDirName);
            string facadePath = Path.Combine(nebulaDir, "facades", facadeFileName);
            Assert.True(File.Exists(facadePath), context + " facade missing: " + facadePath);

            // Also analyze the facade source directly for zero Guardian warnings.
            string facadeSource = File.ReadAllText(facadePath, Encoding.UTF8);
            ProgramNode facadeAst = ModuleLoader.LoadSource(facadeSource, facadePath);
            ResolvedProgram facadeResolved = SemanticAnalyzer.Analyze(facadeAst);
            AssertZeroGuardianWarnings(facadeResolved, facadePath, facadeSource, context + " (facade)");

            // Load and execute an entry program referencing the facade directly via relative path.
            string virtualEntry = Path.Combine(nebulaDir, "__wave1_test_entry.era");
            string fullSource = "use \"facades/" + facadeFileName + "\"\n" + mainSource;

            ProgramNode ast = ModuleLoader.LoadSource(fullSource, virtualEntry);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            AssertZeroGuardianWarnings(resolved, virtualEntry, fullSource, context);

            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);

            CosmosRuntimePolicy policy = new CosmosRuntimePolicy();
            policy.WorkingDirectory = nebulaDir;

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
        public void Wave1_NumSciPy_IntegrationStatsRootNorm_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        List of double ys = [0.0, 1.0, 4.0, 9.0, 16.0];\n" +
                "        double trap = SciPy.trapezoid(ys, 1.0);\n" +
                "        double simp = SciPy.simpson(ys, 1.0);\n" +
                "        double deriv = SciPy.derivative((x) => x * x, 3.0, 0.0001);\n" +
                "        double root = Sci.bisectRoot((x) => x * x - 4.0, 0.0, 5.0, 0.00001, 100);\n" +
                "        double lp = SciPy.lerp(10.0, 20.0, 0.25);\n" +
                "        List of double s = [2.0, 4.0, 4.0, 4.0, 5.0, 5.0, 7.0, 9.0];\n" +
                "        double m = SciPy.mean(s);\n" +
                "        double v = SciPy.variance(s);\n" +
                "        double sd = SciPy.std(s);\n" +
                "        double med = SciPy.median(s);\n" +
                "        List of double xs = [1.0, 2.0, 3.0, 4.0];\n" +
                "        List of double y2 = [2.0, 4.0, 6.0, 8.0];\n" +
                "        double r = SciPy.pearsonCorr(xs, y2);\n" +
                "        double pdf0 = SciPy.normPdf(0.0, 0.0, 1.0);\n" +
                "        double cdf0 = SciPy.normCdf(0.0, 0.0, 1.0);\n" +
                "        print \"trap_ok:\", trap == 22.0;\n" +
                "        print \"simp_ok:\", _math_round(simp * 1000.0) == 21333.0;\n" +
                "        print \"deriv_ok:\", _math_round(deriv * 100.0) == 600.0;\n" +
                "        print \"root_ok:\", _math_round(root * 1000.0) == 2000.0;\n" +
                "        print \"lerp_ok:\", lp == 12.5;\n" +
                "        print \"stats_ok:\", m == 5.0 && v == 4.0 && sd == 2.0 && med == 4.5;\n" +
                "        print \"corr_ok:\", _math_round(r * 1000.0) == 1000.0;\n" +
                "        print \"pdf_ok:\", pdf0 > 0.398 && pdf0 < 0.4;\n" +
                "        print \"cdf_ok:\", cdf0 > 0.499 && cdf0 < 0.501;\n" +
                "    }\n" +
                "}\n";

            string output = CompileFacadeProgramAndRun("num.scipy", "scipy.era", src, "num.scipy");
            Assert.Contains("trap_ok: true\n", output, "trapezoid integral");
            Assert.Contains("simp_ok: true\n", output, "simpson integral");
            Assert.Contains("deriv_ok: true\n", output, "central difference derivative");
            Assert.Contains("root_ok: true\n", output, "bisection root");
            Assert.Contains("lerp_ok: true\n", output, "linear interpolation");
            Assert.Contains("stats_ok: true\n", output, "mean/variance/std/median");
            Assert.Contains("corr_ok: true\n", output, "pearson correlation");
            Assert.Contains("pdf_ok: true\n", output, "normal PDF at 0");
            Assert.Contains("cdf_ok: true\n", output, "normal CDF at 0");
        }

        [Test]
        public void Wave1_NumSymPy_PolynomialAlgebra_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        Polynomial p = SymPy.poly([1.0, 2.0, 3.0]);\n" +
                "        Polynomial dp = p.derivative();\n" +
                "        Polynomial q = Sym.poly([-1.0, 0.0, 1.0]);\n" +
                "        Polynomial sum = p.add(q);\n" +
                "        Polynomial scaled = p.scale(2.0);\n" +
                "        print \"deg:\", p.degree(), \"eval2:\", p.eval(2.0);\n" +
                "        print \"dp_eval2:\", dp.eval(2.0);\n" +
                "        print \"sum_eval2:\", sum.eval(2.0);\n" +
                "        print \"scaled_eval1:\", scaled.eval(1.0);\n" +
                "        print \"str:\", p.toString();\n" +
                "        print \"dp_str:\", dp.toString();\n" +
                "    }\n" +
                "}\n";

            string output = CompileFacadeProgramAndRun("num.sympy", "sympy.era", src, "num.sympy");
            Assert.Contains("deg: 2 eval2: 17\n", output, "polynomial degree and evaluation");
            Assert.Contains("dp_eval2: 14\n", output, "polynomial derivative evaluation");
            Assert.Contains("sum_eval2: 20\n", output, "polynomial addition evaluation");
            Assert.Contains("scaled_eval1: 12\n", output, "polynomial scaling");
            Assert.Contains("str: 3*x^2 + 2*x + 1\n", output, "polynomial toString");
            Assert.Contains("dp_str: 6*x + 2\n", output, "derivative toString");
        }

        [Test]
        public void Wave1_DataPolars_SeriesAndFrame_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        PlSeries s = Polars.series(\"nums\", [10.0, 20.0, 30.0, 40.0]);\n" +
                "        print \"series:\", s.size(), s.sum(), s.mean(), s.min(), s.max();\n" +
                "        PlFrame df = Pl.frame();\n" +
                "        df.addColumn(\"x\", [1.0, 2.0, 3.0, 4.0]);\n" +
                "        df.addColumn(\"score\", [50.0, 80.0, 65.0, 95.0]);\n" +
                "        print \"dims:\", df.rowCount(), df.colCount();\n" +
                "        print \"sums:\", df.sumColumn(\"score\"), df.meanColumn(\"score\");\n" +
                "        PlFrame filtered = df.filterGreaterThan(\"score\", 70.0);\n" +
                "        print \"filtered:\", filtered.rowCount(), filtered.column(\"x\").sum();\n" +
                "        PlFrame top2 = df.head(2);\n" +
                "        print \"head:\", top2.rowCount(), top2.sumColumn(\"x\");\n" +
                "    }\n" +
                "}\n";

            string output = CompileFacadeProgramAndRun("data.polars", "polars.era", src, "data.polars");
            Assert.Contains("series: 4 100 25 10 40\n", output, "PlSeries aggregates");
            Assert.Contains("dims: 4 2\n", output, "PlFrame dimensions");
            Assert.Contains("sums: 290 72.5\n", output, "PlFrame column sum/mean");
            Assert.Contains("filtered: 2 6\n", output, "PlFrame filterGreaterThan");
            Assert.Contains("head: 2 3\n", output, "PlFrame head");
        }

        [Test]
        public void Wave1_DataStatsmodels_OlsAndMovingAverage_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        List of double xs = [1.0, 2.0, 3.0, 4.0, 5.0];\n" +
                "        List of double ys = [3.0, 5.0, 7.0, 9.0, 11.0];\n" +
                "        OlsResult res = Statsmodels.ols(xs, ys);\n" +
                "        print \"slope:\", res.slope, \"intercept:\", res.intercept, \"r2:\", res.rSquared;\n" +
                "        print \"pred10:\", res.predict(10.0), \"resid_len:\", res.residuals().length;\n" +
                "        List of double ma = StatsModel.movingAverage([1.0, 2.0, 3.0, 4.0, 5.0], 3);\n" +
                "        print \"ma:\", ma.length, ma.get(0), ma.get(1), ma.get(2);\n" +
                "    }\n" +
                "}\n";

            string output = CompileFacadeProgramAndRun("data.statsmodels", "statsmodels.era", src, "data.statsmodels");
            Assert.Contains("slope: 2 intercept: 1 r2: 1\n", output, "perfect linear OLS fit");
            Assert.Contains("pred10: 21 resid_len: 5\n", output, "OLS prediction and residuals");
            Assert.Contains("ma: 3 2 3 4\n", output, "moving average window 3");
        }

        [Test]
        public void Wave1_VizSeaborn_StatisticalSvgCharts_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        String hist = Seaborn.histogramSvg([1.0, 2.0, 2.0, 3.0, 5.0], 4, \"Dist <1>\");\n" +
                "        String scat = Sns.scatterTrendSvg([1.0, 2.0, 3.0], [2.0, 4.0, 6.0], \"Trend\");\n" +
                "        List of String lbls = [\"A\", \"B\"];\n" +
                "        List of List of double grps = new List of List of double();\n" +
                "        grps.add([1.0, 3.0]);\n" +
                "        grps.add([4.0, 6.0]);\n" +
                "        String bar = Seaborn.barMeanSvg(lbls, grps, \"Means\");\n" +
                "        List of List of double mat = new List of List of double();\n" +
                "        mat.add([0.0, 1.0]);\n" +
                "        mat.add([0.5, 0.8]);\n" +
                "        String hm = Seaborn.heatmapSvg(mat, [\"R1\", \"R2\"], [\"C1\", \"C2\"], \"Heat\");\n" +
                "        print \"hist_ok:\", hist.contains(\"<svg\") && hist.contains(\"&lt;1&gt;\") && hist.contains(\"</svg>\");\n" +
                "        print \"scat_ok:\", scat.contains(\"<line\") && scat.contains(\"<circle\");\n" +
                "        print \"bar_ok:\", bar.contains(\"<rect\") && bar.contains(\"Means\");\n" +
                "        print \"hm_ok:\", hm.contains(\"rgb(\") && hm.contains(\"R1\") && hm.contains(\"C2\");\n" +
                "    }\n" +
                "}\n";

            string output = CompileFacadeProgramAndRun("viz.seaborn", "seaborn.era", src, "viz.seaborn");
            Assert.Contains("hist_ok: true\n", output, "histogram SVG with XML escaping");
            Assert.Contains("scat_ok: true\n", output, "scatter trend SVG");
            Assert.Contains("bar_ok: true\n", output, "bar mean SVG");
            Assert.Contains("hm_ok: true\n", output, "heatmap SVG");
        }

        [Test]
        public void Wave1_VizPlotly_InteractiveHtmlCharts_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        String line = Plotly.lineHtml([1.0, 2.0, 3.0], [10.0, 20.0, 15.0], \"Sales\");\n" +
                "        String bar = Plotly.barHtml([\"Q1\", \"Q2\"], [12.0, 19.0], \"Revenue\");\n" +
                "        String scat = Plotly.scatterHtml([1.0, 2.0], [3.0, 4.0], \"Points\");\n" +
                "        print \"line_ok:\", line.contains(\"<!DOCTYPE html>\") && line.contains(\"<polyline\") && line.contains(\"data-tip=\");\n" +
                "        print \"bar_ok:\", bar.contains(\"<title>Revenue</title>\") && bar.contains(\"Q1: 12\") && bar.contains(\"era-tip\");\n" +
                "        print \"scat_ok:\", scat.contains(\"<circle\") && scat.contains(\"(2, 4)\") && scat.contains(\"</html>\");\n" +
                "    }\n" +
                "}\n";

            string output = CompileFacadeProgramAndRun("viz.plotly", "plotly.era", src, "viz.plotly");
            Assert.Contains("line_ok: true\n", output, "Plotly interactive line HTML");
            Assert.Contains("bar_ok: true\n", output, "Plotly interactive bar HTML");
            Assert.Contains("scat_ok: true\n", output, "Plotly interactive scatter HTML");
        }
    }
}
