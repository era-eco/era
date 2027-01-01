using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Gc;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class ServeForgeIcaTests
    {
        private static string FindRepoRoot()
        {
            string envRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
            if (!string.IsNullOrEmpty(envRoot) && Directory.Exists(Path.Combine(envRoot, "examples")))
            {
                return Path.GetFullPath(envRoot);
            }
            string dir = Directory.GetCurrentDirectory();
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "Era.sln")))
                {
                    return dir;
                }
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("Could not locate ERA repository root.");
        }

        private static string SendRawHttp(int port, string method, string path, string body, string extraHeaders = "")
        {
            byte[] bodyBytes = Encoding.UTF8.GetBytes(body ?? string.Empty);
            string req =
                method + " " + path + " HTTP/1.1\r\n" +
                "Host: 127.0.0.1:" + port + "\r\n" +
                "Content-Type: application/json\r\n" +
                extraHeaders +
                "Content-Length: " + bodyBytes.Length + "\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headBytes = Encoding.ASCII.GetBytes(req);

            using (TcpClient client = new TcpClient("127.0.0.1", port))
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                using (NetworkStream stream = client.GetStream())
                {
                    stream.Write(headBytes, 0, headBytes.Length);
                    if (bodyBytes.Length > 0)
                    {
                        stream.Write(bodyBytes, 0, bodyBytes.Length);
                    }
                    stream.Flush();
                    using (MemoryStream ms = new MemoryStream())
                    {
                        byte[] buf = new byte[4096];
                        int n;
                        while ((n = stream.Read(buf, 0, buf.Length)) > 0)
                        {
                            ms.Write(buf, 0, n);
                        }
                        return Encoding.UTF8.GetString(ms.ToArray());
                    }
                }
            }
        }

        private static int ParseHttpStatus(string response)
        {
            int firstSpace = response.IndexOf(' ');
            Assert.True(firstSpace > 0, "Expected HTTP status line, got: " + response);
            int secondSpace = response.IndexOf(' ', firstSpace + 1);
            string codeStr = secondSpace > firstSpace
                ? response.Substring(firstSpace + 1, secondSpace - firstSpace - 1)
                : response.Substring(firstSpace + 1, 3);
            return int.Parse(codeStr);
        }

        private static string ParseHttpBody(string response)
        {
            int sep = response.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            return sep >= 0 ? response.Substring(sep + 4) : string.Empty;
        }

        [Test]
        public void IcaServer_HttpLifecycle_Conformance_OverLocalTcp()
        {
            string root = FindRepoRoot();
            string tempProject = Path.Combine(Path.GetTempPath(), "era-ica-http-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempProject);
            string oldCosmosHome = Environment.GetEnvironmentVariable("ERA_COSMOS_HOME");
            string oldEdkDir = Environment.GetEnvironmentVariable("ERA_EDK_DIR");
            string oldStdlibDir = Environment.GetEnvironmentVariable("ERA_STDLIB_DIR");

            try
            {
                Environment.SetEnvironmentVariable("ERA_COSMOS_HOME", Path.Combine(tempProject, "cosmos"));
                Environment.SetEnvironmentVariable("ERA_EDK_DIR", Path.Combine(root, "edk"));
                Environment.SetEnvironmentVariable("ERA_STDLIB_DIR", Path.Combine(root, "stdlib"));

                StringWriter cliOut = new StringWriter();
                StringWriter cliErr = new StringWriter();
                int loadExit = CosmosCli.Run(new string[] { "load", "router", "--offline" }, cliOut, cliErr, tempProject);
                Assert.Equal(0, loadExit, "load router failed: " + cliErr.ToString());

                string srcPath = Path.Combine(tempProject, "ica_server.era");
                File.Copy(Path.Combine(root, "examples", "ica_server.era"), srcPath, true);

                string oldCwd = Environment.CurrentDirectory;
                ErabModule loaded;
                try
                {
                    Environment.CurrentDirectory = tempProject;
                    string source = File.ReadAllText(srcPath, Encoding.UTF8);
                    ProgramNode ast = ModuleLoader.LoadSource(source, srcPath);
                    ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
                    ErabModule compiled = BytecodeEmitter.Emit(resolved);
                    byte[] bytes = ErabWriter.Serialize(compiled);
                    loaded = ErabReader.Deserialize(bytes);
                    ErabValidator.Validate(loaded);
                }
                finally
                {
                    Environment.CurrentDirectory = oldCwd;
                }

                CosmosRuntimePolicy policy = new CosmosRuntimePolicy();
                policy.WorkingDirectory = tempProject;

                StringWriter serverLog = new StringWriter();
                StringWriter serverErr = new StringWriter();
                VirtualMachine vm = new VirtualMachine(
                    loaded,
                    serverLog,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps,
                    GcHeap.DefaultCollectionThreshold,
                    new DefaultVmHost(),
                    policy);
                vm.SourceSearchDirectory = tempProject;

                EraHttpServerOptions opts = new EraHttpServerOptions();
                opts.Host = "127.0.0.1";
                opts.Port = 0;
                opts.LogRequests = true;

                using (EraHttpServer server = new EraHttpServer(vm, opts, serverLog, serverErr))
                {
                    server.Start();
                    Thread serverThread = new Thread(delegate() { server.RunLoop(); });
                    serverThread.IsBackground = true;
                    serverThread.Start();

                    try
                    {
                        int port = server.BoundPort;
                        Assert.Equal(501, ParseHttpStatus(SendRawHttp(port, "POST", "/ica/preview", "",
                            "Transfer-Encoding: gzip\r\n")), "Unsupported transfer encoding must not reach the VM");
                        SendRawHttp(port, "GET", "/health?trace=private_test_value", "");

                        string health = SendRawHttp(port, "GET", "/health", "");
                        Assert.True(!serverLog.ToString().Contains("private_test_value"), "Request logs omit queries");
                        Assert.Equal(200, ParseHttpStatus(health), "GET /health");
                        Assert.Contains("\"status\":\"ok\"", ParseHttpBody(health), "health body");

                        string intents = SendRawHttp(port, "GET", "/ica/intents", "");
                        Assert.Equal(200, ParseHttpStatus(intents), "GET /ica/intents");
                        Assert.Contains("\"cancel_latest_order\"", ParseHttpBody(intents), "intents body");

                        string pv1 = SendRawHttp(port, "POST", "/ica/preview", "{}");
                        Assert.Equal(200, ParseHttpStatus(pv1), "POST /ica/preview");
                        Assert.Contains("\"preview_id\":\"pv_1\"", ParseHttpBody(pv1), "pv_1 id");
                        string ordersAfterPv = SendRawHttp(port, "GET", "/orders", "");
                        Assert.Contains("\"cancelled\":false", ParseHttpBody(ordersAfterPv), "preview has zero side effect");

                        string unapproved = SendRawHttp(port, "POST", "/ica/commit", "{\"preview_id\":\"pv_1\",\"idempotency_key\":\"idem_bad\"}");
                        Assert.Equal(403, ParseHttpStatus(unapproved), "commit without approval");
                        Assert.Contains("approval_required", ParseHttpBody(unapproved), "approval_required error");

                        string ap1 = SendRawHttp(port, "POST", "/ica/approve", "{\"preview_id\":\"pv_1\"}");
                        Assert.Equal(200, ParseHttpStatus(ap1), "approve pv_1");

                        string newOrder = SendRawHttp(port, "POST", "/orders", "{\"id\":\"ord_1043\",\"paid\":false,\"shipped\":false}");
                        Assert.Equal(201, ParseHttpStatus(newOrder), "create ord_1043");
                        string stale = SendRawHttp(port, "POST", "/ica/commit", "{\"preview_id\":\"pv_1\",\"idempotency_key\":\"idem_stale\"}");
                        Assert.Equal(409, ParseHttpStatus(stale), "stale preview rejected");
                        Assert.Contains("stale_preview", ParseHttpBody(stale), "stale_preview error");

                        string pv2 = SendRawHttp(port, "POST", "/ica/preview", "{}");
                        Assert.Equal(200, ParseHttpStatus(pv2), "fresh preview");
                        Assert.Contains("\"preview_id\":\"pv_2\"", ParseHttpBody(pv2), "pv_2 id");
                        Assert.Equal(200, ParseHttpStatus(SendRawHttp(port, "POST", "/ica/approve", "{\"preview_id\":\"pv_2\"}")), "approve pv_2");
                        string committed = SendRawHttp(port, "POST", "/ica/commit", "{\"preview_id\":\"pv_2\",\"idempotency_key\":\"idem_2\"}");
                        Assert.Equal(200, ParseHttpStatus(committed), "commit pv_2");
                        Assert.Contains("\"cancelled_order\":\"ord_1043\"", ParseHttpBody(committed), "ord_1043 cancelled");

                        string retry = SendRawHttp(port, "POST", "/ica/commit", "{\"preview_id\":\"pv_2\",\"idempotency_key\":\"idem_2\"}");
                        Assert.Equal(200, ParseHttpStatus(retry), "idempotent retry");
                        Assert.Equal(ParseHttpBody(committed), ParseHttpBody(retry), "exact same receipt");

                        string lookup = SendRawHttp(port, "GET", "/ica/receipts/idem_2", "");
                        Assert.Equal(200, ParseHttpStatus(lookup), "lookup idem_2");
                        Assert.Equal(ParseHttpBody(committed), ParseHttpBody(lookup), "lookup matches receipt");
                        Assert.Equal(404, ParseHttpStatus(SendRawHttp(port, "GET", "/ica/receipts/missing", "")), "missing receipt 404");

                        Assert.Equal(400, ParseHttpStatus(SendRawHttp(port, "POST", "/ica/approve", "{bad")), "malformed JSON 400");
                        Assert.Equal(404, ParseHttpStatus(SendRawHttp(port, "GET", "/nope", "")), "unknown route 404");
                        Assert.Equal(405, ParseHttpStatus(SendRawHttp(port, "DELETE", "/health", "")), "wrong method 405");
                    }
                    finally
                    {
                        server.Stop();
                        serverThread.Join(2000);
                    }
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("ERA_COSMOS_HOME", oldCosmosHome);
                Environment.SetEnvironmentVariable("ERA_EDK_DIR", oldEdkDir);
                Environment.SetEnvironmentVariable("ERA_STDLIB_DIR", oldStdlibDir);
                if (Directory.Exists(tempProject))
                {
                    try { Directory.Delete(tempProject, true); } catch (IOException) { }
                }
            }
        }

        [Test]
        public void ForgeCli_InitValidateDiffGenerateCheck_AndDriftGuard()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "era-forge-cli-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                StringWriter stdout = new StringWriter();
                StringWriter stderr = new StringWriter();

                Assert.Equal(0, EraForgeCli.Run(new string[] { "forge", "init", tempDir, "--name", "orders", "--ica" }, stdout, stderr, tempDir), stderr.ToString());
                Assert.True(File.Exists(Path.Combine(tempDir, "forge.json")), "forge.json created");
                Assert.True(File.Exists(Path.Combine(tempDir, "Dockerfile")), "Dockerfile created");
                Assert.True(File.Exists(Path.Combine(tempDir, "compose.yaml")), "compose.yaml created");
                Assert.True(File.Exists(Path.Combine(tempDir, ".dockerignore")), ".dockerignore created");
                Assert.True(File.Exists(Path.Combine(tempDir, "src", "hooks", "canCancel.era")), "hook stub created");
                string dockerfile = File.ReadAllText(Path.Combine(tempDir, "Dockerfile"), Encoding.UTF8);
                Assert.Contains("ENTRYPOINT [\"era\"]", dockerfile, "ERA launcher");
                Assert.Contains("CMD [\"serve\",", dockerfile, "serve arguments must not repeat the entrypoint");
                Assert.True(!dockerfile.Contains("|| true"), "Router installation errors must fail the build");

                stderr.GetStringBuilder().Clear();
                Assert.Equal(1, EraForgeCli.Run(new string[] { "forge", "init", tempDir, "--name", "orders" }, stdout, stderr, tempDir), "refuse overwrite on second init");

                stdout.GetStringBuilder().Clear();
                stderr.GetStringBuilder().Clear();
                Assert.Equal(0, EraForgeCli.Run(new string[] { "forge", "validate" }, stdout, stderr, tempDir), stderr.ToString());

                stdout.GetStringBuilder().Clear();
                Assert.Equal(0, EraForgeCli.Run(new string[] { "forge", "diff" }, stdout, stderr, tempDir), "diff exit 0");
                Assert.Contains("+ generated/models/service_models.era", stdout.ToString(), "diff models");
                Assert.Contains("+ generated/routes/service_routes.era", stdout.ToString(), "diff routes");
                Assert.Contains("+ generated/contracts/ica.cancel_latest_order.json", stdout.ToString(), "diff ica contract");

                Assert.Equal(0, EraForgeCli.Run(new string[] { "forge", "generate" }, stdout, stderr, tempDir), stderr.ToString());
                Assert.Equal(0, EraForgeCli.Run(new string[] { "forge", "check" }, stdout, stderr, tempDir), stderr.ToString());

                string hookPath = Path.Combine(tempDir, "src", "hooks", "canCancel.era");
                string customHook = File.ReadAllText(hookPath, Encoding.UTF8) + "\n// custom note\n";
                File.WriteAllText(hookPath, customHook, new UTF8Encoding(false));

                string modelPath = Path.Combine(tempDir, "generated", "models", "service_models.era");
                File.AppendAllText(modelPath, "\n// hand edit\n", new UTF8Encoding(false));
                Assert.Equal(1, EraForgeCli.Run(new string[] { "forge", "check" }, stdout, stderr, tempDir), "check detects drift");
                Assert.Equal(1, EraForgeCli.Run(new string[] { "forge", "generate" }, stdout, stderr, tempDir), "generate refuses overwrite");

                Assert.Equal(0, EraForgeCli.Run(new string[] { "forge", "generate", "--force" }, stdout, stderr, tempDir), "force regenerate");
                Assert.Equal(0, EraForgeCli.Run(new string[] { "forge", "check" }, stdout, stderr, tempDir), "check clean after force");
                Assert.Contains("// custom note", File.ReadAllText(hookPath, Encoding.UTF8), "developer hook preserved");

                string badSpec = Path.Combine(tempDir, "bad.json");
                File.WriteAllText(badSpec,
                    "{ \"schemaVersion\": 1, \"service\": \"bad\", \"target\": \"era\", \"entities\": [ { \"name\": \"return\", \"fields\": [] } ] }",
                    new UTF8Encoding(false));
                Assert.Equal(1, EraForgeCli.Run(new string[] { "forge", "validate", badSpec }, stdout, stderr, tempDir), "reserved keyword rejected");
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    try { Directory.Delete(tempDir, true); } catch (IOException) { }
                }
            }
        }
    }
}
