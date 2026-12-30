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
    public sealed class MlCosmosWave2Tests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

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

        private static string LoadFacadeCompileZeroWarningsAndRun(
            string nebulaDir,
            string facadeFileName,
            string driverSource,
            string context)
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string facadePath = Path.Combine(repoRoot, "nebulae", nebulaDir, "facades", facadeFileName);
            string facadeSource = File.ReadAllText(facadePath, Utf8NoBom);

            // Check the facade itself directly for zero Guardian warnings
            ProgramNode facadeAst = ModuleLoader.LoadSource(facadeSource, facadePath);
            ResolvedProgram facadeResolved = SemanticAnalyzer.Analyze(facadeAst);
            AssertZeroGuardianWarnings(facadeResolved, facadePath, facadeSource, context + " (facade)");

            // Load driver referencing the facade directly by path
            string driverPath = Path.Combine(repoRoot, "nebulae", nebulaDir, "facades", "_wave2_driver.era");
            string fullDriverSource = "use \"./" + facadeFileName + "\"\n" + driverSource;

            ProgramNode ast = ModuleLoader.LoadSource(fullDriverSource, driverPath);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            AssertZeroGuardianWarnings(resolved, driverPath, fullDriverSource, context + " (driver)");

            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);

            CosmosRuntimePolicy policy = new CosmosRuntimePolicy();
            policy.WorkingDirectory = Path.GetDirectoryName(facadePath);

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
        public void MlCosmos_SkLearn_ScalersLinearKnnForestMetrics_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    static function absD using double v returns double {\n" +
                "        if v < 0.0 { return 0.0 - v; }\n" +
                "        return v;\n" +
                "    }\n" +
                "    function main {\n" +
                "        StandardScaler ss = SkLearn.standardScaler();\n" +
                "        List of double vals = [10.0, 20.0, 30.0];\n" +
                "        List of double z = ss.fitTransform(vals);\n" +
                "        List of double inv = ss.inverseTransform(z);\n" +
                "        print \"std_mean_ok:\", Main.absD(ss.getMean() - 20.0) < 0.001;\n" +
                "        print \"std_inv_ok:\", Main.absD(inv.get(0) - 10.0) < 0.001 && Main.absD(inv.get(2) - 30.0) < 0.001;\n" +
                "        MinMaxScaler mm = ScikitLearn.minMaxScaler();\n" +
                "        List of double scaled = mm.fitTransform(vals);\n" +
                "        print \"mm_ok:\", Main.absD(scaled.get(0)) < 0.001 && Main.absD(scaled.get(1) - 0.5) < 0.001 && Main.absD(scaled.get(2) - 1.0) < 0.001;\n" +
                "        LinearRegression1D lr = SkLearn.linearRegression1D();\n" +
                "        List of double xs = [1.0, 2.0, 3.0, 4.0];\n" +
                "        List of double ys = [3.0, 5.0, 7.0, 9.0];\n" +
                "        lr.fit(xs, ys);\n" +
                "        print \"lr_ok:\", Main.absD(lr.getSlope() - 2.0) < 0.001 && Main.absD(lr.getIntercept() - 1.0) < 0.001 && Main.absD(lr.predict(5.0) - 11.0) < 0.001;\n" +
                "        List of List of double kx = new List of List of double();\n" +
                "        kx.add([0.0, 0.0]); kx.add([0.2, 0.1]); kx.add([5.0, 5.0]); kx.add([5.2, 4.8]);\n" +
                "        List of int ky = [0, 0, 1, 1];\n" +
                "        KnnClassifier knn = SkLearn.knn(3);\n" +
                "        knn.fit(kx, ky);\n" +
                "        List of int kpreds = knn.predictAll([[0.1, 0.1], [5.1, 5.1]]);\n" +
                "        print \"knn_ok:\", kpreds.get(0) == 0 && kpreds.get(1) == 1;\n" +
                "        List of List of double rfx = new List of List of double();\n" +
                "        rfx.add([1.0, 0.0]); rfx.add([2.0, 0.0]); rfx.add([8.0, 0.0]); rfx.add([9.0, 0.0]);\n" +
                "        List of double rfy = [2.0, 2.0, 10.0, 10.0];\n" +
                "        RandomForestRegressor rf = RandomForest.regressor(7, 1337);\n" +
                "        rf.fit(rfx, rfy);\n" +
                "        print \"rf_trees:\", rf.treeCount(), \"rf_ok:\", rf.predict([1.5, 0.0]) < rf.predict([8.5, 0.0]);\n" +
                "        print \"acc:\", Metrics.accuracy([1, 0, 1, 1], [1, 0, 0, 1]);\n" +
                "        print \"mse_ok:\", Main.absD(Metrics.mse([1.0, 2.0], [1.0, 4.0]) - 2.0) < 0.001;\n" +
                "        print \"mae_ok:\", Main.absD(Metrics.mae([1.0, 2.0], [1.0, 4.0]) - 1.0) < 0.001;\n" +
                "        print \"r2_ok:\", Main.absD(Metrics.r2(ys, lr.predictAll(xs)) - 1.0) < 0.001;\n" +
                "        print \"f1_ok:\", Main.absD(Metrics.f1Binary([1, 1, 0, 0], [1, 0, 0, 0]) - 0.666666) < 0.001;\n" +
                "    }\n" +
                "}\n";

            string output = LoadFacadeCompileZeroWarningsAndRun("ml.sklearn", "sklearn.era", src, "ml.sklearn");
            Assert.Contains("std_mean_ok: true\n", output, "StandardScaler mean");
            Assert.Contains("std_inv_ok: true\n", output, "StandardScaler inverseTransform");
            Assert.Contains("mm_ok: true\n", output, "MinMaxScaler transform");
            Assert.Contains("lr_ok: true\n", output, "LinearRegression1D fit & predict");
            Assert.Contains("knn_ok: true\n", output, "KnnClassifier predictions");
            Assert.Contains("rf_trees: 7 rf_ok: true\n", output, "RandomForestRegressor separates low vs high");
            Assert.Contains("acc: 0.75\n", output, "Metrics.accuracy");
            Assert.Contains("mse_ok: true\n", output, "Metrics.mse");
            Assert.Contains("mae_ok: true\n", output, "Metrics.mae");
            Assert.Contains("r2_ok: true\n", output, "Metrics.r2");
            Assert.Contains("f1_ok: true\n", output, "Metrics.f1Binary");
        }

        [Test]
        public void MlCosmos_XGBoost_BoostingAndImportance_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        List of List of double xs = new List of List of double();\n" +
                "        xs.add([1.0, 5.0]); xs.add([2.0, 5.0]); xs.add([3.0, 5.0]);\n" +
                "        xs.add([7.0, 5.0]); xs.add([8.0, 5.0]); xs.add([9.0, 5.0]);\n" +
                "        List of double ys = [1.0, 1.0, 1.0, 9.0, 9.0, 9.0];\n" +
                "        XgbBooster m = XGBoost.regressor(10, 0.5, 0.1);\n" +
                "        m.fit(xs, ys);\n" +
                "        double lo = m.predict([1.5, 5.0]);\n" +
                "        double hi = m.predict([8.5, 5.0]);\n" +
                "        List of double preds = m.predictAll([[2.0, 5.0], [8.0, 5.0]]);\n" +
                "        List of double imp = m.featureImportance();\n" +
                "        print \"xgb_trees_ok:\", m.treeCount() > 0;\n" +
                "        print \"xgb_pred_ok:\", lo < 2.0 && hi > 8.0 && preds.length == 2;\n" +
                "        print \"xgb_imp_ok:\", imp.get(0) > 0.99 && imp.get(1) < 0.01;\n" +
                "    }\n" +
                "}\n";

            string output = LoadFacadeCompileZeroWarningsAndRun("ml.xgboost", "xgboost.era", src, "ml.xgboost");
            Assert.Contains("xgb_trees_ok: true\n", output, "XGBoost built trees");
            Assert.Contains("xgb_pred_ok: true\n", output, "XGBoost predicts low vs high accurately");
            Assert.Contains("xgb_imp_ok: true\n", output, "XGBoost identifies informative feature 0");
        }

        [Test]
        public void MlCosmos_LightGBM_HistogramBoosting_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        List of List of double xs = new List of List of double();\n" +
                "        xs.add([0.0, 1.0]); xs.add([1.0, 1.0]); xs.add([2.0, 1.0]);\n" +
                "        xs.add([8.0, 1.0]); xs.add([9.0, 1.0]); xs.add([10.0, 1.0]);\n" +
                "        List of double ys = [2.0, 2.0, 2.0, 12.0, 12.0, 12.0];\n" +
                "        LgbmBooster m = LightGBM.regressor(8, 0.5, 12);\n" +
                "        m.fit(xs, ys);\n" +
                "        double lo = m.predict([1.0, 1.0]);\n" +
                "        double hi = m.predict([9.0, 1.0]);\n" +
                "        print \"lgbm_bins:\", m.getMaxBins(), \"trees_ok:\", m.treeCount() > 0;\n" +
                "        print \"lgbm_pred_ok:\", lo < 3.0 && hi > 11.0;\n" +
                "    }\n" +
                "}\n";

            string output = LoadFacadeCompileZeroWarningsAndRun("ml.lightgbm", "lightgbm.era", src, "ml.lightgbm");
            Assert.Contains("lgbm_bins: 8 trees_ok: true\n", output, "LightGBM maxBins and trees");
            Assert.Contains("lgbm_pred_ok: true\n", output, "LightGBM histogram booster predictions");
        }

        [Test]
        public void MlCosmos_CatBoost_ObliviousTrees_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        List of List of double xs = new List of List of double();\n" +
                "        xs.add([0.0, 0.0]); xs.add([0.0, 10.0]);\n" +
                "        xs.add([10.0, 0.0]); xs.add([10.0, 10.0]);\n" +
                "        List of double ys = [1.0, 5.0, 5.0, 15.0];\n" +
                "        CatBoostModel m = CatBoost.regressor(2, 0.5, 10);\n" +
                "        m.fit(xs, ys);\n" +
                "        double p00 = m.predict([0.0, 0.0]);\n" +
                "        double p11 = m.predict([10.0, 10.0]);\n" +
                "        print \"cb_meta:\", m.getDepth(), m.treeCount();\n" +
                "        print \"cb_order_ok:\", p00 < 3.0 && p11 > 12.0 && p00 < p11;\n" +
                "    }\n" +
                "}\n";

            string output = LoadFacadeCompileZeroWarningsAndRun("ml.catboost", "catboost.era", src, "ml.catboost");
            Assert.Contains("cb_meta: 2 10\n", output, "CatBoost depth and iterations");
            Assert.Contains("cb_order_ok: true\n", output, "CatBoost oblivious tree fits 2D interaction");
        }

        [Test]
        public void MlCosmos_Optuna_TrialsAndGridSearch_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        OptunaStudy s = Optuna.minimizeStudy();\n" +
                "        s.addTrial(0.1, 0.42).addTrial(0.05, 0.19).addTrial(0.2, 0.55);\n" +
                "        print \"opt_min:\", s.trialCount(), s.bestParam(), s.bestValue();\n" +
                "        OptunaStudy g = Optuna.createStudy(true);\n" +
                "        double bestX = g.gridSearch1D(0.0, 4.0, [16.0, 9.0, 1.0, 4.0, 12.0]);\n" +
                "        print \"opt_grid:\", g.trialCount(), bestX, g.bestValue();\n" +
                "        OptunaStudy mx = Optuna.maximizeStudy();\n" +
                "        mx.addTrial(1.0, 0.80).addTrial(2.0, 0.94).addTrial(3.0, 0.88);\n" +
                "        print \"opt_max:\", mx.bestParam(), mx.bestValue();\n" +
                "    }\n" +
                "}\n";

            string output = LoadFacadeCompileZeroWarningsAndRun("ml.optuna", "optuna.era", src, "ml.optuna");
            Assert.Contains("opt_min: 3 0.05 0.19\n", output, "Optuna minimize study tracks best trial");
            Assert.Contains("opt_grid: 5 2 1\n", output, "Optuna 1D grid search picks minimum at x=2");
            Assert.Contains("opt_max: 2 0.94\n", output, "Optuna maximize study tracks highest score");
        }

        [Test]
        public void MlCosmos_Shap_LinearAttributionsAndImportance_ZeroWarnings()
        {
            string src =
                "type Main {\n" +
                "    function main {\n" +
                "        List of double weights = [2.0, -3.0, 0.5];\n" +
                "        List of double row = [5.0, 4.0, 6.0];\n" +
                "        List of double baseline = [1.0, 2.0, 2.0];\n" +
                "        List of double phi = Shap.linearAttributions(weights, row, baseline);\n" +
                "        double delta = Shap.baselineDelta(weights, row, baseline);\n" +
                "        print \"phi_ok:\", phi.get(0) == 8.0 && phi.get(1) == -6.0 && phi.get(2) == 2.0;\n" +
                "        print \"delta_ok:\", delta == 4.0 && (phi.get(0) + phi.get(1) + phi.get(2)) == delta;\n" +
                "        List of List of double mat = new List of List of double();\n" +
                "        mat.add(phi);\n" +
                "        mat.add([-4.0, 2.0, 0.0]);\n" +
                "        List of double imp = Shap.meanAbsImportance(mat);\n" +
                "        print \"imp_ok:\", imp.get(0) == 6.0 && imp.get(1) == 4.0 && imp.get(2) == 1.0;\n" +
                "        print \"top_feat:\", Shap.topFeatureIndex(imp);\n" +
                "        List of double norm = Shap.normalizeImportances(imp);\n" +
                "        double nSum = norm.get(0) + norm.get(1) + norm.get(2);\n" +
                "        double diff = nSum - 1.0;\n" +
                "        if diff < 0.0 { diff = 0.0 - diff; }\n" +
                "        print \"norm_ok:\", diff < 0.001;\n" +
                "    }\n" +
                "}\n";

            string output = LoadFacadeCompileZeroWarningsAndRun("ml.shap", "shap.era", src, "ml.shap");
            Assert.Contains("phi_ok: true\n", output, "Shap.linearAttributions exact values");
            Assert.Contains("delta_ok: true\n", output, "Shap.baselineDelta efficiency axiom");
            Assert.Contains("imp_ok: true\n", output, "Shap.meanAbsImportance exact values");
            Assert.Contains("top_feat: 0\n", output, "Shap.topFeatureIndex identifies feature 0");
            Assert.Contains("norm_ok: true\n", output, "Shap.normalizeImportances sums to 1");
        }
    }
}
