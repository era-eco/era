using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Documents;
using Era.Ude.Core;
using Era.Ude.Desktop;
using Era.Ude.Lsp;

namespace Era.Ude.Tests
{
    public static class UdeTestRunner
    {
        private delegate void TestAction();

        public static int Main(string[] args)
        {
            var tests = new List<KeyValuePair<string, TestAction>>
            {
                new KeyValuePair<string, TestAction>("Analyze_ValidSample_ReturnsSymbolsAndDisassembly", Analyze_ValidSample_ReturnsSymbolsAndDisassembly),
                new KeyValuePair<string, TestAction>("Analyze_Errors_ReturnPhaseAndExactSpan", Analyze_Errors_ReturnPhaseAndExactSpan),
                new KeyValuePair<string, TestAction>("CompileAndRun_ExecutesAndCapturesStdout_AndHandlesTraps", CompileAndRun_ExecutesAndCapturesStdout_AndHandlesTraps),
                new KeyValuePair<string, TestAction>("WorkspaceScan_And_PathTraversalGuard", WorkspaceScan_And_PathTraversalGuard),
                new KeyValuePair<string, TestAction>("EditorHelper_LineNumbersAndCoordinates", EditorHelper_LineNumbersAndCoordinates),
                new KeyValuePair<string, TestAction>("Desktop_WindowAndTree_InitializeOnSta", Desktop_WindowAndTree_InitializeOnSta),
                new KeyValuePair<string, TestAction>("JsonCodec_RoundTrip_AndEscapes", JsonCodec_RoundTrip_AndEscapes),
                new KeyValuePair<string, TestAction>("LspServer_EndToEndProtocolFlow", LspServer_EndToEndProtocolFlow),
                new KeyValuePair<string, TestAction>("ExternalLibraries_Scan_And_LspDefinition_IntoEdk", ExternalLibraries_Scan_And_LspDefinition_IntoEdk),
                new KeyValuePair<string, TestAction>("Desktop_Themes_Tabs_EdkDock_And_Logos_OnSta", Desktop_Themes_Tabs_EdkDock_And_Logos_OnSta),
                new KeyValuePair<string, TestAction>("Enterprise_SyntaxOverlay_And_MenuActions_OnSta", Enterprise_SyntaxOverlay_And_MenuActions_OnSta),
                new KeyValuePair<string, TestAction>("CleanShell_Rail_CollapsibleDock_Find_And_QuickPalette_OnSta", CleanShell_Rail_CollapsibleDock_Find_And_QuickPalette_OnSta),
                new KeyValuePair<string, TestAction>("HoverMenu_And_SmartBraceIndent_WorkCleanly_OnSta", HoverMenu_And_SmartBraceIndent_WorkCleanly_OnSta)
            };

            int passed = 0;
            int failed = 0;

            for (int i = 0; i < tests.Count; i++)
            {
                string name = tests[i].Key;
                try
                {
                    tests[i].Value();
                    Console.WriteLine("[PASS] " + name);
                    passed++;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[FAIL] " + name + ": " + ex.Message);
                    failed++;
                }
            }

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "UDE Summary: {0} passed, {1} failed, {2} total",
                passed,
                failed,
                tests.Count));

            return failed == 0 ? 0 : 1;
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new Exception(msg);
        }

        private static void AssertEqual(object expected, object actual, string msg)
        {
            if (!Equals(expected, actual))
            {
                throw new Exception(string.Format(CultureInfo.InvariantCulture, "{0}: expected '{1}', got '{2}'", msg, expected, actual));
            }
        }

        private static void Analyze_ValidSample_ReturnsSymbolsAndDisassembly()
        {
            AnalyzeResult res = EraWorkspaceService.Analyze("sample.era", EditorHelper.DefaultSampleCode);
            AssertTrue(res.Success, "Valid sample must succeed");
            AssertEqual(0, res.Diagnostics.Count, "Diagnostic count");
            AssertEqual(2, res.Symbols.Count, "Function symbol count");
            AssertEqual("add", res.Symbols[0].Name, "First symbol name");
            AssertEqual("add(int a, int b) -> int", res.Symbols[0].Signature, "First symbol signature");
            AssertTrue(res.Disassembly.Contains(".constants"), "Disassembly has constants section");
            AssertTrue(res.Disassembly.Contains("LOADK"), "Disassembly has LOADK");
            AssertTrue(res.Disassembly.Contains("ADD"), "Disassembly has ADD");
            AssertTrue(res.Disassembly.Contains("CALL"), "Disassembly has CALL");
            AssertTrue(res.Disassembly.Contains("PRINT"), "Disassembly has PRINT");
            AssertTrue(res.Disassembly.Contains("RET"), "Disassembly has RET");

            AnalyzeResult topLevel = EraWorkspaceService.Analyze("top.era", "print 1 + 2.");
            AssertTrue(topLevel.Success, "Top-level program succeeds");
            AssertTrue(topLevel.Disassembly.Contains("HALT"), "Top-level synthesized entry has HALT");
        }

        private static void Analyze_Errors_ReturnPhaseAndExactSpan()
        {
            AnalyzeResult lex = EraWorkspaceService.Analyze("bad.era", "function main.\n    x = @.");
            AssertTrue(!lex.Success, "Lex error must fail");
            AssertEqual(1, lex.Diagnostics.Count, "Lex diag count");
            AssertEqual("lexical", lex.Diagnostics[0].Phase, "Lex phase");
            AssertEqual(2, lex.Diagnostics[0].Line, "Lex line");
            AssertEqual(9, lex.Diagnostics[0].Column, "Lex col");

            AnalyzeResult parse = EraWorkspaceService.Analyze("bad.era", "function main.\n    print 1 + .");
            AssertTrue(!parse.Success, "Syntax error must fail");
            AssertEqual("syntax", parse.Diagnostics[0].Phase, "Syntax phase");

            AnalyzeResult sema = EraWorkspaceService.Analyze("bad.era", "function main.\n    print missingVar.");
            AssertTrue(!sema.Success, "Semantic error must fail");
            AssertEqual("semantic", sema.Diagnostics[0].Phase, "Semantic phase");
            AssertEqual(2, sema.Diagnostics[0].Line, "Semantic line");
            AssertEqual(1, sema.Symbols.Count, "Outline preserved on semantic error");
        }

        private static void CompileAndRun_ExecutesAndCapturesStdout_AndHandlesTraps()
        {
            string dir = Path.Combine(Path.GetTempPath(), "era_ude_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string eraPath = Path.Combine(dir, "prog.era");
                string erabPath = Path.Combine(dir, "prog.erab");

                RunResult run = EraWorkspaceService.CompileAndRun(eraPath, EditorHelper.DefaultSampleCode, erabPath);
                AssertTrue(run.Success, "Run must succeed");
                AssertEqual(0, run.ExitCode, "ExitCode");
                AssertEqual("ERA 42", run.Stdout.Trim(), "Stdout output");
                AssertTrue(File.Exists(erabPath), ".erab file written");
                AssertTrue(run.BytecodeSize >= 32, ".erab header size");

                string dis = ErabDisassembler.DisassembleFile(erabPath);
                AssertTrue(dis.Contains("ERA Bytecode (.erab)"), "File disassembler output");

                // Stale .erab must be removed on compile error
                RunResult failedCompile = EraWorkspaceService.CompileAndRun(eraPath, "print unknown.", erabPath);
                AssertTrue(!failedCompile.Success, "Compile error fails");
                AssertEqual(1, failedCompile.ExitCode, "Compile error exit 1");
                AssertTrue(!File.Exists(erabPath), "Stale .erab deleted on error");

                // Division by zero trap
                RunResult divZero = EraWorkspaceService.CompileAndRun(eraPath, "function main.\n    print 10 / 0.", erabPath);
                AssertTrue(!divZero.Success, "Division by zero fails");
                AssertEqual(1, divZero.ExitCode, "Div0 exit 1");
                AssertTrue(divZero.ErrorText.Contains("Division by zero"), "Div0 message");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void WorkspaceScan_And_PathTraversalGuard()
        {
            string dir = Path.Combine(Path.GetTempPath(), "era_ude_scan_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string sub = Path.Combine(dir, "sub");
                Directory.CreateDirectory(sub);
                File.WriteAllText(Path.Combine(dir, "a.era"), "print 1.");
                File.WriteAllText(Path.Combine(dir, "ignore.txt"), "text");
                File.WriteAllText(Path.Combine(sub, "b.erab"), "stub");

                WorkspaceEntry root = EraWorkspaceService.ScanWorkspace(dir);
                AssertEqual(2, root.Children.Count, "Root children count (sub dir + a.era)");

                string safe = EraWorkspaceService.ResolveSafeChildPath(dir, "sub/b.erab");
                AssertTrue(safe.EndsWith("b.erab", StringComparison.OrdinalIgnoreCase), "Safe child resolved");

                bool blocked = false;
                try
                {
                    EraWorkspaceService.ResolveSafeChildPath(dir, "..\\outside.era");
                }
                catch (UnauthorizedAccessException)
                {
                    blocked = true;
                }
                AssertTrue(blocked, "Traversal must throw UnauthorizedAccessException");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void EditorHelper_LineNumbersAndCoordinates()
        {
            AssertEqual("1\n2\n3", EditorHelper.BuildLineNumbersText("a\r\nb\nc"), "Line numbers");
            AssertEqual(0, EditorHelper.ComputeCharOffset("abc\ndef", 1, 1), "Line 1 Col 1");
            AssertEqual(5, EditorHelper.ComputeCharOffset("abc\ndef", 2, 2), "Line 2 Col 2");

            int line;
            int col;
            EditorHelper.GetLineColumn("abc\r\nde", 6, out line, out col);
            AssertEqual(2, line, "Cursor line");
            AssertEqual(2, col, "Cursor col");
        }

        private static void Desktop_WindowAndTree_InitializeOnSta()
        {
            Exception threadEx = null;
            var thread = new Thread(delegate()
            {
                try
                {
                    string dir = Path.Combine(Path.GetTempPath(), "era_ude_wpf_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(dir);
                    try
                    {
                        File.WriteAllText(Path.Combine(dir, "hello.era"), EditorHelper.DefaultSampleCode);
                        var tree = new TreeView();
                        ProjectTreeHelper.PopulateTree(tree, dir);
                        AssertTrue(tree.Items.Count >= 1 && tree.Items.Count <= 2, "Workspace root (+ optional External Libraries root) added");

                        string assetSource32 = FindRepoAsset("era-logo-32.png");
                        string assetSource128 = FindRepoAsset("era-logo-128.png");
                        string assetSourceIco = FindRepoAsset("era-file.ico");
                        AssertTrue(!string.IsNullOrEmpty(assetSource32) && File.Exists(assetSource32), "Repo era-logo-32.png exists");
                        AssertTrue(!string.IsNullOrEmpty(assetSource128) && File.Exists(assetSource128), "Repo era-logo-128.png exists");
                        AssertTrue(!string.IsNullOrEmpty(assetSourceIco) && File.Exists(assetSourceIco), "Repo era-file.ico exists");

                        string assetsIcons = Path.Combine(dir, Path.Combine("assets", "icons"));
                        Directory.CreateDirectory(assetsIcons);
                        File.Copy(assetSource32, Path.Combine(assetsIcons, "era-logo-32.png"), true);
                        File.Copy(assetSource128, Path.Combine(assetsIcons, "era-logo-128.png"), true);

                        var treeWithIcon = new TreeView();
                        ProjectTreeHelper.PopulateTree(treeWithIcon, dir);
                        AssertTrue(treeWithIcon.Items.Count >= 1 && treeWithIcon.Items.Count <= 2, "Workspace root (+ optional External Libraries root) added");
                        var rootNode = treeWithIcon.Items[0] as TreeViewItem;
                        AssertTrue(rootNode != null && rootNode.Items.Count == 1, "hello.era child node present");
                        if (treeWithIcon.Items.Count == 2)
                        {
                            var edkNode = treeWithIcon.Items[1] as TreeViewItem;
                            AssertTrue(edkNode != null && string.Equals(edkNode.Header as string, "External Libraries", StringComparison.Ordinal), "External Libraries sibling root added");
                        }
                        var fileNode = rootNode.Items[0] as TreeViewItem;
                        var headerPanel = fileNode.Header as StackPanel;
                        AssertTrue(headerPanel != null && headerPanel.Children.Count == 2, ".era node renders icon + text StackPanel");
                        AssertTrue(headerPanel.Children[0] is System.Windows.Controls.Image, ".era node first child is Image");

                        var win = new EraIdeWindow(dir);
                        AssertTrue(win.Title.Contains("ERA UDE"), "Window title set");
                        AssertTrue(win.Icon != null, "Window Icon loaded");
                        win.Close();
                    }
                    finally
                    {
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                }
                catch (Exception ex)
                {
                    threadEx = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadEx != null)
            {
                throw new Exception("STA desktop test failed: " + threadEx.Message, threadEx);
            }
        }

        private static void JsonCodec_RoundTrip_AndEscapes()
        {
            var inner = new Dictionary<string, object>();
            inner["text"] = "line1\n\"q\"\t\u03B1";
            inner["num"] = 42;
            inner["flag"] = true;
            inner["none"] = null;

            string json = JsonCodec.Stringify(inner);
            var parsed = JsonCodec.Parse(json) as Dictionary<string, object>;
            AssertTrue(parsed != null, "Parsed JSON object");
            AssertEqual("line1\n\"q\"\t\u03B1", parsed["text"], "String escape round-trip");
            AssertEqual(42.0, parsed["num"], "Number round-trip");
            AssertEqual(true, parsed["flag"], "Bool round-trip");
            AssertTrue(parsed["none"] == null, "Null round-trip");
        }

        private static void LspServer_EndToEndProtocolFlow()
        {
            var inputStream = new MemoryStream();
            var outputStream = new MemoryStream();

            string uri = "file:///workspace/ude_lsp_sample.era";
            WriteLspFrame(inputStream, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}");
            WriteLspFrame(inputStream, "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}");
            WriteLspFrame(inputStream, JsonCodec.Stringify(new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "method", "textDocument/didOpen" },
                { "params", new Dictionary<string, object>
                    {
                        { "textDocument", new Dictionary<string, object>
                            {
                                { "uri", uri },
                                { "languageId", "era" },
                                { "version", 1 },
                                { "text", EditorHelper.DefaultSampleCode }
                            }
                        }
                    }
                }
            }));
            WriteLspFrame(inputStream, JsonCodec.Stringify(new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", 2 },
                { "method", "textDocument/documentSymbol" },
                { "params", new Dictionary<string, object>
                    {
                        { "textDocument", new Dictionary<string, object> { { "uri", uri } } }
                    }
                }
            }));
            WriteLspFrame(inputStream, JsonCodec.Stringify(new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "method", "textDocument/didChange" },
                { "params", new Dictionary<string, object>
                    {
                        { "textDocument", new Dictionary<string, object> { { "uri", uri }, { "version", 2 } } },
                        { "contentChanges", new List<object>
                            {
                                new Dictionary<string, object> { { "text", "function main.\n    print missing." } }
                            }
                        }
                    }
                }
            }));
            WriteLspFrame(inputStream, "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"shutdown\",\"params\":null}");
            WriteLspFrame(inputStream, "{\"jsonrpc\":\"2.0\",\"method\":\"exit\",\"params\":null}");

            inputStream.Position = 0;
            var server = new LspServer(inputStream, outputStream);
            int code = server.Run();
            AssertEqual(0, code, "LSP clean exit code");

            outputStream.Position = 0;
            var messages = new List<Dictionary<string, object>>();
            while (true)
            {
                string frame = LspServer.ReadMessage(outputStream);
                if (frame == null) break;
                messages.Add(JsonCodec.Parse(frame) as Dictionary<string, object>);
            }

            AssertEqual(5, messages.Count, "Expected init + diag1 + symbols + diag2 + shutdown");
            AssertTrue(messages[0].ContainsKey("result"), "Init result present");

            var diag1Params = messages[1]["params"] as Dictionary<string, object>;
            var diag1List = diag1Params["diagnostics"] as List<object>;
            AssertEqual(0, diag1List.Count, "Valid code has 0 diagnostics");

            var symResult = messages[2]["result"] as List<object>;
            AssertEqual(2, symResult.Count, "Two function symbols returned");

            var diag2Params = messages[3]["params"] as Dictionary<string, object>;
            var diag2List = diag2Params["diagnostics"] as List<object>;
            AssertEqual(1, diag2List.Count, "Broken code emits 1 diagnostic");

            AssertTrue(messages[4].ContainsKey("result"), "Shutdown ack present");
        }

        private static void ExternalLibraries_Scan_And_LspDefinition_IntoEdk()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "era_ude_edk_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                string docPath = Path.Combine(tempRoot, "app.era");
                File.WriteAllText(docPath, "use era.data.json\nJsonValue node = Json.parse(\"{}\");\n", new UTF8Encoding(false));

                string repoRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
                string oldEdkEnv = Environment.GetEnvironmentVariable("ERA_EDK_DIR");
                if (!string.IsNullOrEmpty(repoRoot) && Directory.Exists(Path.Combine(repoRoot, "edk")))
                {
                    Environment.SetEnvironmentVariable("ERA_EDK_DIR", Path.Combine(repoRoot, "edk"));
                }

                try
                {
                    WorkspaceEntry edkRoot = EraWorkspaceService.ScanExternalEdk(tempRoot);
                    AssertTrue(edkRoot != null, "ScanExternalEdk returns External Libraries root");
                    AssertEqual("External Libraries", edkRoot.Name, "External Libraries root label");
                    AssertTrue(edkRoot.IsReadOnly, "External Libraries marked read-only");
                    AssertTrue(edkRoot.Children.Count == 1 && edkRoot.Children[0].Name == "< ERA EDK 0.3 >", "EDK version container node present");
                    AssertTrue(edkRoot.Children[0].Children.Count >= 5, "All 5 EDK modules discovered");

                    string targetPath;
                    int targetLine;
                    int targetCol;
                    bool found = EraWorkspaceService.ResolveDefinition(
                        docPath,
                        "use era.data.json\nJsonValue node = Json.parse(\"{}\");\n",
                        1,
                        2,
                        out targetPath,
                        out targetLine,
                        out targetCol);
                    AssertTrue(found, "LSP definition resolves JsonValue into EDK");
                    AssertTrue(!string.IsNullOrEmpty(targetPath) && targetPath.EndsWith("json.era", StringComparison.OrdinalIgnoreCase), "Definition targets json.era");
                    AssertTrue(targetLine >= 1, "Definition line valid");
                }
                finally
                {
                    Environment.SetEnvironmentVariable("ERA_EDK_DIR", oldEdkEnv);
                }
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }

        private static void Desktop_Themes_Tabs_EdkDock_And_Logos_OnSta()
        {
            Exception threadEx = null;
            var thread = new Thread(delegate()
            {
                try
                {
                    string repoRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
                    string oldEdkEnv = Environment.GetEnvironmentVariable("ERA_EDK_DIR");
                    if (!string.IsNullOrEmpty(repoRoot) && Directory.Exists(Path.Combine(repoRoot, "edk")))
                    {
                        Environment.SetEnvironmentVariable("ERA_EDK_DIR", Path.Combine(repoRoot, "edk"));
                    }

                    string dir = Path.Combine(Path.GetTempPath(), "era_ude_stitch_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(dir);
                    try
                    {
                        // 1. Verify era-logo-16/32/128.png exist and load cleanly
                        string asset16 = FindRepoAsset("era-logo-16.png");
                        string asset32 = FindRepoAsset("era-logo-32.png");
                        string asset128 = FindRepoAsset("era-logo-128.png");
                        AssertTrue(!string.IsNullOrEmpty(asset16) && File.Exists(asset16), "Repo era-logo-16.png exists");
                        AssertTrue(!string.IsNullOrEmpty(asset32) && File.Exists(asset32), "Repo era-logo-32.png exists");
                        AssertTrue(!string.IsNullOrEmpty(asset128) && File.Exists(asset128), "Repo era-logo-128.png exists");

                        string assetsIcons = Path.Combine(dir, Path.Combine("assets", "icons"));
                        Directory.CreateDirectory(assetsIcons);
                        File.Copy(asset16, Path.Combine(assetsIcons, "era-logo-16.png"), true);
                        File.Copy(asset32, Path.Combine(assetsIcons, "era-logo-32.png"), true);
                        File.Copy(asset128, Path.Combine(assetsIcons, "era-logo-128.png"), true);

                        AssertTrue(ProjectTreeHelper.TryLoadIcon(dir, "era-logo-16.png") != null, "Load era-logo-16.png");
                        AssertTrue(ProjectTreeHelper.TryLoadIcon(dir, "era-logo-32.png") != null, "Load era-logo-32.png");
                        AssertTrue(ProjectTreeHelper.TryLoadIcon(dir, "era-logo-128.png") != null, "Load era-logo-128.png");

                        string appFile = Path.Combine(dir, "showcase.era");
                        File.WriteAllText(appFile, EditorHelper.DefaultSampleCode, new UTF8Encoding(false));

                        // Verify tree uses 16px logo for both workspace .era and External Libraries [RO] .era files
                        var tree = new TreeView();
                        ProjectTreeHelper.PopulateTree(tree, dir, ThemeManager.GetUiPalette(UiColorMode.Dark));
                        AssertEqual(2, tree.Items.Count, "Tree has workspace + External Libraries roots");
                        var edkTreeRoot = tree.Items[1] as TreeViewItem;
                        AssertTrue(edkTreeRoot != null && edkTreeRoot.Items.Count == 1, "EDK version node present");
                        var sdkNode = edkTreeRoot.Items[0] as TreeViewItem;
                        AssertTrue(sdkNode != null && sdkNode.Items.Count >= 5, "EDK module nodes present in tree");
                        var firstModNode = sdkNode.Items[0] as TreeViewItem;
                        var firstEdkFileNode = firstModNode.Items[0] as TreeViewItem;
                        var edkFileHeader = firstEdkFileNode.Header as StackPanel;
                        AssertTrue(edkFileHeader != null && edkFileHeader.Children.Count == 2, "EDK .era node renders icon + text");
                        var edkFileLabel = edkFileHeader.Children[1] as TextBlock;
                        AssertTrue(edkFileLabel != null && edkFileLabel.Text.EndsWith(" [RO]", StringComparison.Ordinal), "EDK .era label retains [RO]");

                        // 2. Initialize window and verify default Dark + ERA Neon tokens
                        var win = new EraIdeWindow(dir);
                        try
                        {
                            AssertTrue(win.Icon != null, "Window icon loaded");
                            AssertEqual(UiColorMode.Dark, win.CurrentColorMode, "Default UI mode is Dark");
                            AssertEqual(SyntaxThemeKind.EraNeon, win.CurrentSyntaxTheme, "Default syntax theme is ERA Neon");
                            AssertEqual("#0E141E", ThemeManager.BrushToHex(win.EditorBackgroundBrush), "Dark editor hex");
                            AssertEqual("#63E5DA", ThemeManager.BrushToHex(win.RunButtonBackgroundBrush), "Dark Run accent hex");
                            AssertEqual("#F26522", ThemeManager.BrushToHex(win.KeywordLegendBrush), "ERA Neon keyword hex");
                            AssertTrue(win.StatusBarRightText.Contains("Theme: ERA Neon (Dark)"), "Status bar shows ERA Neon (Dark)");

                            // 3. Light <-> Dark toggle & auto syntax theme switch
                            win.SetColorMode(UiColorMode.Light);
                            AssertEqual(UiColorMode.Light, win.CurrentColorMode, "Switched to Light mode");
                            AssertEqual(SyntaxThemeKind.CleanDaylight, win.CurrentSyntaxTheme, "Light mode auto-selects Clean Daylight");
                            AssertEqual("#FAFBFD", ThemeManager.BrushToHex(win.EditorBackgroundBrush), "Light editor hex");
                            AssertEqual("#0D9488", ThemeManager.BrushToHex(win.RunButtonBackgroundBrush), "Light Run accent hex");
                            AssertEqual("#4338CA", ThemeManager.BrushToHex(win.KeywordLegendBrush), "Clean Daylight keyword hex");
                            AssertTrue(win.StatusBarRightText.Contains("Theme: Clean Daylight (Light)"), "Status bar shows Clean Daylight (Light)");

                            win.SetColorMode(UiColorMode.Dark);
                            AssertEqual(UiColorMode.Dark, win.CurrentColorMode, "Switched back to Dark mode");
                            AssertEqual(SyntaxThemeKind.EraNeon, win.CurrentSyntaxTheme, "Dark mode auto-restores ERA Neon from Clean Daylight");
                            AssertEqual("#0E141E", ThemeManager.BrushToHex(win.EditorBackgroundBrush), "Restored Dark editor hex");

                            // 4. All 4 Syntax Themes
                            win.SetSyntaxTheme(SyntaxThemeKind.MonokaiShrimp);
                            AssertEqual("#FF6E67", ThemeManager.BrushToHex(win.KeywordLegendBrush), "Monokai Shrimp keyword hex");
                            AssertTrue(win.StatusBarRightText.Contains("Theme: Monokai Shrimp (Dark)"), "Status bar shows Monokai Shrimp");

                            win.SetSyntaxTheme(SyntaxThemeKind.NordFrost);
                            AssertEqual("#81A1C1", ThemeManager.BrushToHex(win.KeywordLegendBrush), "Nord Frost keyword hex");
                            AssertTrue(win.StatusBarRightText.Contains("Theme: Nord Frost (Dark)"), "Status bar shows Nord Frost");

                            // Dark mode preserves NordFrost (only auto-switches away from CleanDaylight)
                            win.SetColorMode(UiColorMode.Dark);
                            AssertEqual(SyntaxThemeKind.NordFrost, win.CurrentSyntaxTheme, "Dark mode preserves Nord Frost");

                            win.SetSyntaxTheme(SyntaxThemeKind.CleanDaylight);
                            AssertEqual("#4338CA", ThemeManager.BrushToHex(win.KeywordLegendBrush), "Clean Daylight keyword hex");

                            win.SetSyntaxTheme(SyntaxThemeKind.EraNeon);
                            AssertEqual("#F26522", ThemeManager.BrushToHex(win.KeywordLegendBrush), "ERA Neon keyword hex");

                            // 5. Font Size A- / A+ (clamped 11..18) and Wrap toggle
                            AssertEqual(14.0, win.EditorFontSize, "Default editor font size 14");
                            for (int i = 0; i < 10; i++)
                            {
                                win.IncreaseFontSize();
                            }
                            AssertEqual(18.0, win.EditorFontSize, "Max editor font size clamped to 18");
                            for (int i = 0; i < 15; i++)
                            {
                                win.DecreaseFontSize();
                            }
                            AssertEqual(11.0, win.EditorFontSize, "Min editor font size clamped to 11");

                            AssertTrue(!win.WordWrapEnabled, "Word wrap starts Off");
                            win.ToggleWordWrap();
                            AssertTrue(win.WordWrapEnabled, "Word wrap toggled On");
                            win.ToggleWordWrap();
                            AssertTrue(!win.WordWrapEnabled, "Word wrap toggled Off");

                            // 6. Open File Tabs + Reader Mode + Breadcrumb
                            AssertEqual(1, win.OpenFileTabCount, "Initial sample tab count");
                            win.OpenFileInEditor(appFile, false);
                            AssertEqual(2, win.OpenFileTabCount, "Second tab opened for workspace file");
                            AssertEqual("showcase.era", win.ActiveFileTabTitle, "Active tab title is showcase.era");

                            var edkFirstEntry = firstEdkFileNode.Tag as WorkspaceEntry;
                            AssertTrue(edkFirstEntry != null && File.Exists(edkFirstEntry.FullPath), "EDK file path valid");
                            win.OpenFileInEditor(edkFirstEntry.FullPath, true);
                            AssertEqual(3, win.OpenFileTabCount, "Third tab opened for read-only EDK file");
                            AssertEqual("READER MODE", win.StatusBadgeText, "Read-only EDK file sets READER MODE badge");
                            AssertTrue(win.BreadcrumbText.Contains("[RO]"), "Breadcrumb indicates [RO] EDK file");

                            // 7. 4th Dock Tab: EDK Modules
                            AssertEqual(4, win.DockTabCount, "Inspector dock has 4 tabs");
                            win.SelectDockTab(3);
                            AssertEqual(3, win.SelectedDockTabIndex, "Selected 4th dock tab (EDK Modules)");
                            IList<string> discovered = win.GetDiscoveredEdkModuleNames();
                            AssertTrue(win.EdkModuleCount >= 5, "At least 5 EDK modules discovered");
                            AssertTrue(discovered.Contains("era.base"), "EDK dock lists era.base");
                            AssertTrue(discovered.Contains("era.data"), "EDK dock lists era.data");
                            AssertTrue(discovered.Contains("era.logging"), "EDK dock lists era.logging");
                            AssertTrue(discovered.Contains("era.security"), "EDK dock lists era.security");
                            AssertTrue(discovered.Contains("era.compiler"), "EDK dock lists era.compiler");
                        }
                        finally
                        {
                            win.Close();
                        }
                    }
                    finally
                    {
                        Environment.SetEnvironmentVariable("ERA_EDK_DIR", oldEdkEnv);
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                }
                catch (Exception ex)
                {
                    threadEx = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadEx != null)
            {
                throw new Exception("STA Stitch theme/UI test failed: " + threadEx.Message, threadEx);
            }
        }

        private static void Enterprise_SyntaxOverlay_And_MenuActions_OnSta()
        {
            Exception threadEx = null;
            var thread = new Thread(delegate()
            {
                try
                {
                    // 1. Verify SyntaxHighlighter spans & styled Run generation across all 7 categories
                    List<HighlightedSpan> spans = SyntaxHighlighter.HighlightToSpans(EditorHelper.DefaultSampleCode);
                    AssertTrue(spans.Count > 20, "HighlightToSpans returns rich spans");

                    var seenCategories = new HashSet<HighlightCategory>();
                    for (int i = 0; i < spans.Count; i++)
                    {
                        seenCategories.Add(spans[i].Category);
                    }
                    AssertTrue(seenCategories.Contains(HighlightCategory.Keyword), "Keyword category detected");
                    AssertTrue(seenCategories.Contains(HighlightCategory.Type), "Type category detected");
                    AssertTrue(seenCategories.Contains(HighlightCategory.String), "String category detected");
                    AssertTrue(seenCategories.Contains(HighlightCategory.Number), "Number category detected");
                    AssertTrue(seenCategories.Contains(HighlightCategory.Function), "Function category detected");
                    AssertTrue(seenCategories.Contains(HighlightCategory.Comment), "Comment category detected");
                    AssertTrue(seenCategories.Contains(HighlightCategory.Operator), "Operator category detected");

                    SyntaxPalette neon = ThemeManager.GetSyntaxPalette(SyntaxThemeKind.EraNeon);
                    UiPalette darkUi = ThemeManager.GetUiPalette(UiColorMode.Dark);
                    var previewBlock = new TextBlock();
                    SyntaxHighlighter.ApplyHighlighting(previewBlock, EditorHelper.DefaultSampleCode, neon, darkUi);
                    AssertTrue(previewBlock.Inlines.Count > 10, "ApplyHighlighting populates styled Run inlines");

                    var rebuilt = new StringBuilder();
                    var seenHexColors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (Inline inline in previewBlock.Inlines)
                    {
                        var run = inline as Run;
                        AssertTrue(run != null, "Every inline is a Run");
                        rebuilt.Append(run.Text);
                        string hex = ThemeManager.BrushToHex(run.Foreground);
                        if (!string.IsNullOrEmpty(hex))
                        {
                            seenHexColors.Add(hex);
                        }
                    }
                    AssertEqual(EditorHelper.DefaultSampleCode, rebuilt.ToString(), "Highlighted Runs preserve exact source text");
                    AssertTrue(seenHexColors.Contains(ThemeManager.BrushToHex(neon.Keyword)), "Keyword brush applied");
                    AssertTrue(seenHexColors.Contains(ThemeManager.BrushToHex(neon.Type)), "Type brush applied");
                    AssertTrue(seenHexColors.Contains(ThemeManager.BrushToHex(neon.String)), "String brush applied");
                    AssertTrue(seenHexColors.Contains(ThemeManager.BrushToHex(neon.Number)), "Number brush applied");
                    AssertTrue(seenHexColors.Contains(ThemeManager.BrushToHex(neon.Function)), "Function brush applied");
                    AssertTrue(seenHexColors.Contains(ThemeManager.BrushToHex(neon.Comment)), "Comment brush applied");
                    AssertTrue(seenHexColors.Contains(ThemeManager.BrushToHex(neon.Operator)), "Operator brush applied");

                    // 2. Verify EnterpriseTemplates catalog & recent-file dedupe helper
                    IList<StarterTemplate> allTemplates = EnterpriseTemplates.GetAll();
                    AssertTrue(allTemplates.Count >= 5, "At least 5 starter templates available");
                    StarterTemplate edkTemplate = EnterpriseTemplates.FindById("edk_showcase");
                    AssertTrue(edkTemplate != null && string.Equals(edkTemplate.SuggestedFileName, "edk_demo.era", StringComparison.Ordinal), "edk_showcase template resolves");

                    var recentDemo = new List<string>();
                    EnterpriseTemplates.RecordRecentFile(recentDemo, "C:\\a.era", 2);
                    EnterpriseTemplates.RecordRecentFile(recentDemo, "C:\\b.era", 2);
                    EnterpriseTemplates.RecordRecentFile(recentDemo, "C:\\a.era", 2);
                    AssertEqual(2, recentDemo.Count, "Recent list dedupes case-insensitively");
                    AssertEqual("C:\\a.era", recentDemo[0], "Most recently used entry moves to index 0");

                    // 3. Verify EraIdeWindow enterprise menu, syntax overlay, tabs, templates, save, workspace & clear console
                    string dir1 = Path.Combine(Path.GetTempPath(), "era_ude_ent1_" + Guid.NewGuid().ToString("N"));
                    string dir2 = Path.Combine(Path.GetTempPath(), "era_ude_ent2_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(dir1);
                    Directory.CreateDirectory(dir2);
                    try
                    {
                        File.WriteAllText(Path.Combine(dir2, "workspace_two.era"), "function main {\r\n    print 7;\r\n}\r\n", new UTF8Encoding(false));

                        var win = new EraIdeWindow(dir1);
                        try
                        {
                            AssertTrue(win.MenuCount >= 5, "Enterprise menu bar has at least 5 top-level menus");
                            AssertTrue(win.IsEditorSyntaxHighlighted, "Editor syntax overlay is active");
                            AssertTrue(win.ActiveHighlightRunCount > 5, "Active editor has > 5 highlighted runs");

                            // Editor background stays #0E141E in Dark and #FAFBFD in Light despite transparent overlay TextBox
                            AssertEqual("#0E141E", ThemeManager.BrushToHex(win.EditorBackgroundBrush), "Dark backdrop editor hex");
                            win.SetColorMode(UiColorMode.Light);
                            AssertEqual("#FAFBFD", ThemeManager.BrushToHex(win.EditorBackgroundBrush), "Light backdrop editor hex");
                            AssertTrue(win.ActiveHighlightRunCount > 5, "Syntax runs remain populated in Light mode");
                            win.SetColorMode(UiColorMode.Dark);
                            AssertEqual("#0E141E", ThemeManager.BrushToHex(win.EditorBackgroundBrush), "Restored Dark backdrop editor hex");

                            // CreateNewUntitledFile opens separate numbered untitled tabs without overwriting
                            AssertEqual(1, win.OpenFileTabCount, "Initial sample tab");
                            win.CreateNewUntitledFile();
                            AssertEqual(2, win.OpenFileTabCount, "First untitled tab opened");
                            AssertEqual("<untitled-1.era>", win.ActiveFileTabTitle, "First untitled tab title");
                            win.CreateNewUntitledFile();
                            AssertEqual(3, win.OpenFileTabCount, "Second untitled tab opened separately");
                            AssertEqual("<untitled-2.era>", win.ActiveFileTabTitle, "Second untitled tab title");

                            // LoadTemplateById("edk_showcase") loads edk_demo.era with EditorHelper.EdkSampleCode
                            bool loaded = win.LoadTemplateById("edk_showcase");
                            AssertTrue(loaded, "LoadTemplateById(edk_showcase) succeeds");
                            AssertEqual("edk_demo.era", win.ActiveFileTabTitle, "EDK showcase tab title");
                            AssertEqual(EditorHelper.EdkSampleCode, win.EditorText, "EDK showcase source loaded");
                            AssertTrue(win.ActiveHighlightRunCount > 5, "EDK showcase syntax runs populated");

                            // SaveFileToPath writes to disk and updates recent files
                            string savedPath = Path.Combine(dir1, "saved_edk.era");
                            bool saved = win.SaveFileToPath(savedPath);
                            AssertTrue(saved, "SaveFileToPath returns true");
                            AssertTrue(File.Exists(savedPath), "Saved file exists on disk");
                            AssertEqual(EditorHelper.EdkSampleCode, File.ReadAllText(savedPath, Encoding.UTF8), "Saved file content matches");
                            AssertTrue(win.RecentFileCount >= 1, "RecentFileCount incremented after save");
                            AssertEqual("saved_edk.era", win.ActiveFileTabTitle, "Active tab renamed to saved file name");

                            // SetWorkspaceFolder switches workspace cleanly
                            win.SetWorkspaceFolder(dir2);
                            AssertEqual(Path.GetFullPath(dir2), win.WorkspaceRootPath, "WorkspaceRootPath updated");

                            // RunProgram populates console and ClearConsole clears it cleanly
                            AssertTrue(win.LoadTemplateById("core_arithmetic"), "Core arithmetic template loaded");
                            win.RunProgram();
                            AssertTrue(!string.IsNullOrEmpty(win.ConsoleText) && win.ConsoleText.Contains("ERA 42"), "RunProgram writes expected stdout to console");
                            win.ClearConsole();
                            AssertEqual(string.Empty, win.ConsoleText, "ClearConsole empties console text");
                        }
                        finally
                        {
                            win.Close();
                        }
                    }
                    finally
                    {
                        if (Directory.Exists(dir1)) Directory.Delete(dir1, true);
                        if (Directory.Exists(dir2)) Directory.Delete(dir2, true);
                    }
                }
                catch (Exception ex)
                {
                    threadEx = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadEx != null)
            {
                throw new Exception("STA enterprise syntax/menu test failed: " + threadEx.Message, threadEx);
            }
        }

        private static void CleanShell_Rail_CollapsibleDock_Find_And_QuickPalette_OnSta()
        {
            Exception threadEx = null;
            var thread = new Thread(delegate()
            {
                try
                {
                    string repoRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
                    string oldEdkEnv = Environment.GetEnvironmentVariable("ERA_EDK_DIR");
                    if (!string.IsNullOrEmpty(repoRoot) && Directory.Exists(Path.Combine(repoRoot, "edk")))
                    {
                        Environment.SetEnvironmentVariable("ERA_EDK_DIR", Path.Combine(repoRoot, "edk"));
                    }

                    string dir = Path.Combine(Path.GetTempPath(), "era_ude_clean_shell_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(dir);
                    try
                    {
                        File.WriteAllText(Path.Combine(dir, "main.era"), EditorHelper.DefaultSampleCode, new UTF8Encoding(false));

                        var win = new EraIdeWindow(dir);
                        try
                        {
                            // 1. Bottom dock defaults collapsed on launch, auto-opens on RunProgram / SelectDockTab
                            AssertTrue(!win.IsDockOpen, "Bottom dock starts collapsed on launch");
                            win.RunProgram();
                            AssertTrue(win.IsDockOpen, "RunProgram auto-opens bottom dock");
                            win.SetDockOpen(false);
                            AssertTrue(!win.IsDockOpen, "SetDockOpen(false) collapses bottom dock");
                            win.SelectDockTab(2);
                            AssertTrue(win.IsDockOpen, "SelectDockTab auto-opens bottom dock");
                            AssertEqual(2, win.SelectedDockTabIndex, "SelectDockTab selects requested tab");
                            win.SetDockOpen(false);
                            AssertTrue(!win.IsDockOpen, "Bottom dock collapses cleanly again");

                            // 2. Activity Rail panel switching & sidebar collapse/toggle
                            AssertTrue(win.IsSidebarOpen, "Sidebar starts open on launch");
                            AssertEqual(SidebarPanelKind.Explorer, win.ActiveSidebarPanel, "Default sidebar panel is Explorer");
                            win.SelectSidebarPanel(SidebarPanelKind.Outline);
                            AssertEqual(SidebarPanelKind.Outline, win.ActiveSidebarPanel, "Switched sidebar to Outline");
                            win.SelectSidebarPanel(SidebarPanelKind.Edk);
                            AssertEqual(SidebarPanelKind.Edk, win.ActiveSidebarPanel, "Switched sidebar to Edk");
                            win.SelectSidebarPanel(SidebarPanelKind.Templates);
                            AssertEqual(SidebarPanelKind.Templates, win.ActiveSidebarPanel, "Switched sidebar to Templates");
                            win.SelectSidebarPanel(SidebarPanelKind.Explorer);
                            AssertEqual(SidebarPanelKind.Explorer, win.ActiveSidebarPanel, "Switched sidebar back to Explorer");

                            win.SetSidebarOpen(false);
                            AssertTrue(!win.IsSidebarOpen, "SetSidebarOpen(false) collapses sidebar");
                            win.ToggleSidebar();
                            AssertTrue(win.IsSidebarOpen, "ToggleSidebar restores sidebar");

                            // 3. Inline Find moves caret/selection cleanly
                            win.OpenFindBar();
                            AssertTrue(win.IsFindBarOpen, "OpenFindBar sets IsFindBarOpen");
                            bool found = win.FindTextInEditor("add");
                            AssertTrue(found, "FindTextInEditor locates 'add' in sample code");
                            AssertTrue(win.CaretIndex > 0, "FindTextInEditor moves CaretIndex > 0");
                            win.CloseFindBar();
                            AssertTrue(!win.IsFindBarOpen, "CloseFindBar hides find bar");

                            // 4. Quick Switcher search returns matching templates & EDK entries
                            IList<string> edkMatches = win.SearchQuickItems("edk");
                            AssertTrue(edkMatches != null && edkMatches.Count >= 2, "SearchQuickItems('edk') returns matching EDK & template items");
                            bool hasEdkOrTemplate = false;
                            for (int i = 0; i < edkMatches.Count; i++)
                            {
                                if (edkMatches[i].IndexOf("EDK", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    hasEdkOrTemplate = true;
                                    break;
                                }
                            }
                            AssertTrue(hasEdkOrTemplate, "SearchQuickItems('edk') includes EDK matches");
                        }
                        finally
                        {
                            win.Close();
                        }
                    }
                    finally
                    {
                        Environment.SetEnvironmentVariable("ERA_EDK_DIR", oldEdkEnv);
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                }
                catch (Exception ex)
                {
                    threadEx = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadEx != null)
            {
                throw new Exception("STA clean shell test failed: " + threadEx.Message, threadEx);
            }
        }

        private static void HoverMenu_And_SmartBraceIndent_WorkCleanly_OnSta()
        {
            // 1. Unit-test EditorHelper smart '{' pair, Enter block indent, 4-space Tab / Shift+Tab, and Backspace
            EditorEditResult openBrace = EditorHelper.ComputeBraceInputEdit("function main ", 14, 0, '{');
            AssertTrue(openBrace.Handled, "{ auto-pairs into {}");
            AssertEqual("function main {}", openBrace.Text, "Auto-paired brace text");
            AssertEqual(15, openBrace.CaretIndex, "Caret placed inside {}");

            EditorEditResult enterBlock = EditorHelper.ComputeEnterEdit(openBrace.Text, openBrace.CaretIndex, 0);
            AssertTrue(enterBlock.Handled, "Enter inside {} expands cleanly");
            AssertEqual("function main {\r\n    \r\n}", enterBlock.Text, "Expanded brace block uses 4-space indent");
            AssertEqual(21, enterBlock.CaretIndex, "Caret placed on indented inner line");

            EditorEditResult tabAdd = EditorHelper.ComputeTabEdit("    x = 1;", 10, 0, false);
            AssertEqual("    x = 1;    ", tabAdd.Text, "Tab inserts 4 spaces at caret");
            EditorEditResult shiftTab = EditorHelper.ComputeTabEdit("    x = 1;", 6, 0, true);
            AssertEqual("x = 1;", shiftTab.Text, "Shift+Tab unindents 4 spaces cleanly");

            EditorEditResult skipClose = EditorHelper.ComputeBraceInputEdit("function main {}", 15, 0, '}');
            AssertTrue(skipClose.Handled, "} skips over auto-closed brace");
            AssertEqual(16, skipClose.CaretIndex, "Caret advances past }");

            EditorEditResult pairDel = EditorHelper.ComputePairBackspaceEdit("function main {}", 15, 0);
            AssertTrue(pairDel.Handled, "Backspace inside empty {} removes both braces");
            AssertEqual("function main ", pairDel.Text, "Both braces removed");

            // 2. STA window test for hover-expanded horizontal menu strip & smart editor commands
            Exception threadEx = null;
            var thread = new Thread(delegate()
            {
                try
                {
                    string dir = Path.Combine(Path.GetTempPath(), "era_ude_hover_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(dir);
                    try
                    {
                        var win = new EraIdeWindow(dir);
                        try
                        {
                            AssertTrue(!win.IsHeaderMenuExpanded, "Header menu strip starts collapsed");
                            win.ExpandHeaderMenu(true);
                            AssertTrue(win.IsHeaderMenuExpanded, "ExpandHeaderMenu(true) reveals inline top menu strip");
                            AssertEqual(5, win.MenuCount, "Header menu strip exposes 5 menus");
                            win.ExpandHeaderMenu(false);
                            AssertTrue(!win.IsHeaderMenuExpanded, "ExpandHeaderMenu(false) collapses back to clean header");

                            win.CreateNewUntitledFile();
                            win.HandleTabInEditor(false);
                            AssertTrue(win.EditorText.Contains("    "), "Tab inserts 4 spaces in editor");
                            win.HandleTabInEditor(true);
                        }
                        finally
                        {
                            win.Close();
                        }
                    }
                    finally
                    {
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                }
                catch (Exception ex)
                {
                    threadEx = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadEx != null)
            {
                throw new Exception("STA hover-menu/indent test failed: " + threadEx.Message, threadEx);
            }
        }

        private static string FindRepoAsset(string fileName)
        {
            List<string> starts = new List<string>();
            string eraRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
            if (!string.IsNullOrEmpty(eraRoot) && Directory.Exists(eraRoot))
            {
                starts.Add(Path.GetFullPath(eraRoot));
            }
            try
            {
                string loc = typeof(UdeTestRunner).Assembly.Location;
                if (!string.IsNullOrEmpty(loc))
                {
                    string asmDir = Path.GetDirectoryName(loc);
                    if (!string.IsNullOrEmpty(asmDir))
                    {
                        starts.Add(asmDir);
                    }
                }
            }
            catch
            {
            }
            if (!string.IsNullOrEmpty(AppDomain.CurrentDomain.BaseDirectory))
            {
                starts.Add(AppDomain.CurrentDomain.BaseDirectory);
            }
            if (!string.IsNullOrEmpty(Environment.CurrentDirectory))
            {
                starts.Add(Environment.CurrentDirectory);
            }

            for (int s = 0; s < starts.Count; s++)
            {
                string current = starts[s];
                for (int depth = 0; depth <= 8 && !string.IsNullOrEmpty(current); depth++)
                {
                    string found = ProjectTreeHelper.ResolveAssetPath(current, fileName);
                    if (!string.IsNullOrEmpty(found))
                    {
                        return found;
                    }
                    DirectoryInfo parent = Directory.GetParent(current);
                    current = parent != null ? parent.FullName : null;
                }
            }
            return null;
        }

        private static void WriteLspFrame(Stream stream, string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            byte[] hdr = Encoding.ASCII.GetBytes("Content-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n");
            stream.Write(hdr, 0, hdr.Length);
            stream.Write(body, 0, body.Length);
        }
    }
}
