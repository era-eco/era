using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Controls;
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
                new KeyValuePair<string, TestAction>("LspServer_EndToEndProtocolFlow", LspServer_EndToEndProtocolFlow)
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
                        AssertEqual(1, tree.Items.Count, "Tree root added");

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
                        AssertEqual(1, treeWithIcon.Items.Count, "Tree root added");
                        var rootNode = treeWithIcon.Items[0] as TreeViewItem;
                        AssertTrue(rootNode != null && rootNode.Items.Count == 1, "hello.era child node present");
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
