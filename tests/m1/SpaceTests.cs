using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
    public sealed class SpaceTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private sealed class TempScope : IDisposable
        {
            public readonly string Root;
            public readonly string ProjectDir;
            public readonly string SpaceHome;
            private readonly string _prevSpaceHome;

            public TempScope(string prefix)
            {
                Root = Path.Combine(
                    Path.GetTempPath(),
                    "era_space_test_" + prefix + "_" + Guid.NewGuid().ToString("N"));
                ProjectDir = Path.Combine(Root, "project");
                SpaceHome = Path.Combine(Root, "space_home");
                Directory.CreateDirectory(ProjectDir);
                Directory.CreateDirectory(SpaceHome);
                _prevSpaceHome = Environment.GetEnvironmentVariable(SpacePathResolver.SpaceHomeEnvVar);
                Environment.SetEnvironmentVariable(SpacePathResolver.SpaceHomeEnvVar, SpaceHome);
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
                Environment.SetEnvironmentVariable(SpacePathResolver.SpaceHomeEnvVar, _prevSpaceHome);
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

        private sealed class SpyAdapter : ISpaceAdapter
        {
            private readonly string _kind;
            private readonly ISpaceAdapter _inner;
            public int OpenedCount;
            public int DisposedCount;
            public int DisposedAtSecondOpen = -1;

            public SpyAdapter(string kind, ISpaceAdapter inner)
            {
                _kind = kind;
                _inner = inner;
            }

            public string Kind
            {
                get { return _kind; }
            }

            public bool IsAvailable(SpaceBridgeAdapterSpec spec)
            {
                return _inner.IsAvailable(spec);
            }

            public ISpaceSession Open(SpaceBridgeAdapterSpec spec, SpaceRuntimePolicy policy, string optionsJson)
            {
                OpenedCount++;
                if (OpenedCount == 2)
                {
                    DisposedAtSecondOpen = DisposedCount;
                }
                ISpaceSession innerSession = _inner.Open(spec, policy, optionsJson);
                return new SpySession(this, innerSession);
            }
        }

        private sealed class SpySession : ISpaceSession
        {
            private readonly SpyAdapter _owner;
            private readonly ISpaceSession _inner;
            private bool _disposed;

            public SpySession(SpyAdapter owner, ISpaceSession inner)
            {
                _owner = owner;
                _inner = inner;
            }

            public string Call(string method, string argsJson)
            {
                return _inner.Call(method, argsJson);
            }

            public double[] CallBin(string method, double[] payload, string metaJson)
            {
                return _inner.CallBin(method, payload, metaJson);
            }

            public string Info()
            {
                return _inner.Info();
            }

            public void Dispose()
            {
                if (!_disposed)
                {
                    _disposed = true;
                    _owner.DisposedCount++;
                }
                _inner.Dispose();
            }
        }

        private static string NormalizeLines(string text)
        {
            return text == null ? string.Empty : text.Replace("\r\n", "\n");
        }

        private static int RunSpaceCli(string workDir, out string stdOut, out string stdErr, params string[] args)
        {
            StringWriter outSw = new StringWriter();
            StringWriter errSw = new StringWriter();
            int code = SpaceCli.Run(args, outSw, errSw, workDir);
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
            SpaceRuntimePolicy policy,
            out ErabModule compiledOut)
        {
            compiledOut = CompileViaLoader(source, virtualPath);
            byte[] raw = ErabWriter.Serialize(compiledOut);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);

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

        private static byte[] DeflateRaw(byte[] data)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Compress, true))
                {
                    ds.Write(data, 0, data.Length);
                }
                return ms.ToArray();
            }
        }

        private static void WriteU16(BinaryWriter bw, ushort value)
        {
            bw.Write((byte)(value & 0xFF));
            bw.Write((byte)((value >> 8) & 0xFF));
        }

        private static void WriteU32(BinaryWriter bw, uint value)
        {
            bw.Write((byte)(value & 0xFF));
            bw.Write((byte)((value >> 8) & 0xFF));
            bw.Write((byte)((value >> 16) & 0xFF));
            bw.Write((byte)((value >> 24) & 0xFF));
        }

        /// <summary>Builds a valid Stored (method 0) or Deflated (method 8) ZIP archive in pure BCL.</summary>
        private static void CreateZipFromFiles(string zipPath, Dictionary<string, byte[]> entries, bool deflate)
        {
            List<string> names = new List<string>(entries.Keys);
            names.Sort(StringComparer.Ordinal);

            List<byte[]> centralHeaders = new List<byte[]>();
            using (FileStream fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                for (int i = 0; i < names.Count; i++)
                {
                    string name = names[i].Replace('\\', '/');
                    byte[] nameBytes = Utf8NoBom.GetBytes(name);
                    byte[] raw = entries[names[i]];
                    uint crc = SpaceZipArchive.ComputeCrc32(raw, 0, raw.Length);
                    ushort method = deflate ? (ushort)8 : (ushort)0;
                    byte[] payload = deflate ? DeflateRaw(raw) : raw;
                    uint localOffset = (uint)fs.Position;

                    // Local file header
                    WriteU32(bw, 0x04034B50u);
                    WriteU16(bw, 20);
                    WriteU16(bw, 0);
                    WriteU16(bw, method);
                    WriteU16(bw, 0);
                    WriteU16(bw, 0);
                    WriteU32(bw, crc);
                    WriteU32(bw, (uint)payload.Length);
                    WriteU32(bw, (uint)raw.Length);
                    WriteU16(bw, (ushort)nameBytes.Length);
                    WriteU16(bw, 0);
                    bw.Write(nameBytes);
                    bw.Write(payload);

                    using (MemoryStream cms = new MemoryStream())
                    using (BinaryWriter cbw = new BinaryWriter(cms))
                    {
                        WriteU32(cbw, 0x02014B50u);
                        WriteU16(cbw, 20);
                        WriteU16(cbw, 20);
                        WriteU16(cbw, 0);
                        WriteU16(cbw, method);
                        WriteU16(cbw, 0);
                        WriteU16(cbw, 0);
                        WriteU32(cbw, crc);
                        WriteU32(cbw, (uint)payload.Length);
                        WriteU32(cbw, (uint)raw.Length);
                        WriteU16(cbw, (ushort)nameBytes.Length);
                        WriteU16(cbw, 0);
                        WriteU16(cbw, 0);
                        WriteU16(cbw, 0);
                        WriteU16(cbw, 0);
                        WriteU32(cbw, 0);
                        WriteU32(cbw, localOffset);
                        cbw.Write(nameBytes);
                        centralHeaders.Add(cms.ToArray());
                    }
                }

                uint cdOffset = (uint)fs.Position;
                for (int i = 0; i < centralHeaders.Count; i++)
                {
                    bw.Write(centralHeaders[i]);
                }
                uint cdSize = (uint)fs.Position - cdOffset;

                // End of central directory
                WriteU32(bw, 0x06054B50u);
                WriteU16(bw, 0);
                WriteU16(bw, 0);
                WriteU16(bw, (ushort)names.Count);
                WriteU16(bw, (ushort)names.Count);
                WriteU32(bw, cdSize);
                WriteU32(bw, cdOffset);
                WriteU16(bw, 0);
            }
        }

        private static string CreateSpacePackageDir(
            string root,
            string id,
            string alias,
            string exportName,
            string facadeFileName,
            bool experimental)
        {
            string dir = Path.Combine(root, id);
            string facadesDir = Path.Combine(dir, "facades");
            Directory.CreateDirectory(facadesDir);

            string facadeRel = "facades/" + facadeFileName;
            string facadeText =
                "type " + exportName + " {\n" +
                "    static function ping returns String {\n" +
                "        return \"" + id + ":ok\";\n" +
                "    }\n" +
                "}\n";
            File.WriteAllText(Path.Combine(facadesDir, facadeFileName), facadeText, Utf8NoBom);

            string manifestJson =
                "{\n" +
                "  \"schemaVersion\": 1,\n" +
                "  \"id\": \"" + id + "\",\n" +
                "  \"version\": \"1.0.0\",\n" +
                "  \"abiVersion\": \"space-abi-1\",\n" +
                "  \"experimental\": " + (experimental ? "true" : "false") + ",\n" +
                "  \"aliases\": [\"" + alias + "\"],\n" +
                "  \"capabilities\": [\"cpu\"],\n" +
                "  \"adapter\": { \"kind\": \"inproc_reference\", \"experimental\": " + (experimental ? "true" : "false") + " },\n" +
                "  \"exports\": { \"" + exportName + "\": \"" + facadeRel + "\" }\n" +
                "}\n";
            File.WriteAllText(Path.Combine(dir, SpaceManifest.FileName), manifestJson, Utf8NoBom);
            return dir;
        }

        [Test]
        public void SpaceCatalog_Aliases_Bundles_And_LevenshteinSuggestions()
        {
            SpaceCatalogEntry matplot;
            Assert.True(SpaceCatalog.TryResolve("matplot", out matplot), "matplot alias should resolve");
            Assert.Equal("viz.matplotlib", matplot.Id, "matplot canonical id");

            SpaceCatalogEntry scipy;
            Assert.True(SpaceCatalog.TryResolve("scipy", out scipy), "scipy alias should resolve");
            Assert.Equal("num.scipy", scipy.Id, "scipy canonical id");

            SpaceCatalogEntry lgbm;
            Assert.True(SpaceCatalog.TryResolve("lightgbm", out lgbm), "lightgbm alias should resolve");
            Assert.Equal("ml.lightgbm", lgbm.Id, "lightgbm canonical id");

            SpaceCatalogEntry echo;
            Assert.True(SpaceCatalog.TryResolve("echo", out echo), "echo alias should resolve");
            Assert.Equal("space.echo", echo.Id, "echo canonical id");
            Assert.False(echo.Experimental, "space.echo is non-experimental");

            SpaceBundle ds;
            Assert.True(SpaceCatalog.TryGetBundle("DataScience", out ds), "DataScience bundle");
            Assert.True(ds.SpaceIds.Length >= 4, "DataScience bundle entries");

            SpaceBundle dl;
            Assert.True(SpaceCatalog.TryGetBundle("DeepLearning", out dl), "DeepLearning bundle");
            Assert.True(dl.SpaceIds.Length >= 3, "DeepLearning bundle entries");

            SpaceBundle genai;
            Assert.True(SpaceCatalog.TryGetBundle("GenAI", out genai), "GenAI bundle");
            Assert.True(genai.SpaceIds.Length >= 4, "GenAI bundle entries");

            Assert.Equal(1, SpaceCatalog.Levenshtein("numpy", "numpi"), "Levenshtein distance");
            string unknownMsg = SpaceCatalog.FormatUnknownSpaceMessage("numpi");
            Assert.Contains("Did you mean", unknownMsg, "Levenshtein Did you mean prefix");
            Assert.Contains("numpy", unknownMsg, "Levenshtein numpy suggestion");

            string stdOut;
            string stdErr;
            int badCode = RunSpaceCli(TestToolRunner.FindRepoRoot(), out stdOut, out stdErr, "load", "numpi", "to", "Space");
            Assert.Equal(2, badCode, "Unknown space CLI should exit 2");
            Assert.Contains("Did you mean", stdErr, "CLI unknown space suggests correction");
            Assert.Contains("numpy", stdErr, "CLI unknown space suggests numpy");
        }

        [Test]
        public void SpaceCli_And_SpaceManager_InstallZip_Sha256_SyncFrozen_NoExperimental_Doctor_Init_Unload_Clean()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "spaces"), "space.echo");
            Assert.True(Directory.Exists(echoSourceDir), "Expected reference space at " + echoSourceDir);

            using (TempScope scope = new TempScope("cli"))
            {
                string stdout;
                string stderr;

                // 1. era space init (project) and scaffolded Space package
                int initProj = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "space", "init");
                Assert.Equal(0, initProj, "space init project failed: " + stderr);
                Assert.True(File.Exists(SpacePathResolver.GetProjectManifestPath(scope.ProjectDir)), "era.space.json created");

                string scaffoldDir = Path.Combine(scope.Root, "scaffold_space");
                int initSpace = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "space", "init", "space.custom", "--dir", scaffoldDir);
                Assert.Equal(0, initSpace, "space init custom failed: " + stderr);
                Assert.True(
                    File.Exists(Path.Combine(Path.Combine(scaffoldDir, "space.custom"), SpaceManifest.FileName)),
                    "scaffold space.json created");

                // 2. era load echo to Space (auto-discovers repo spaces/space.echo or explicit --from)
                int loadEcho = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "to", "Space", "--from", echoSourceDir);
                Assert.Equal(0, loadEcho, "era load echo failed: " + stderr);
                Assert.True(File.Exists(SpacePathResolver.GetProjectIndexPath(scope.ProjectDir)), ".era/space/index.json created");
                Assert.True(File.Exists(SpacePathResolver.GetLockfilePath(scope.ProjectDir)), "era.space.lock created");

                // 3. Stored & Deflated .zip install + SHA-256 verify + mismatch failure
                string pkgStaging = Path.Combine(scope.Root, "pkg_src");
                string storedPkgDir = CreateSpacePackageDir(pkgStaging, "space.zipstore", "zipstore", "ZipStoreSpace", "zipstore.era", false);
                Dictionary<string, byte[]> zipEntries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                zipEntries["space.json"] = File.ReadAllBytes(Path.Combine(storedPkgDir, "space.json"));
                zipEntries["facades/zipstore.era"] = File.ReadAllBytes(Path.Combine(storedPkgDir, Path.Combine("facades", "zipstore.era")));

                string storedZip = Path.Combine(scope.Root, "space.zipstore.stored.zip");
                CreateZipFromFiles(storedZip, zipEntries, false);
                string wrongHash = new string('0', 64);

                int badShaCode = RunSpaceCli(
                    scope.ProjectDir,
                    out stdout,
                    out stderr,
                    "load", "space.zipstore", "to", "Space", "--from", storedZip, "--sha256", wrongHash);
                Assert.Equal(1, badShaCode, "SHA-256 mismatch must exit 1");

                string goodStoredHash = SpaceJson.Sha256HexOfFile(storedZip);
                int goodStoredCode = RunSpaceCli(
                    scope.ProjectDir,
                    out stdout,
                    out stderr,
                    "load", "space.zipstore", "to", "Space", "--from", storedZip, "--sha256", goodStoredHash);
                Assert.Equal(0, goodStoredCode, "Stored zip load with valid SHA-256 failed: " + stderr);

                string deflPkgDir = CreateSpacePackageDir(pkgStaging, "space.zipdefl", "zipdefl", "ZipDeflSpace", "zipdefl.era", false);
                Dictionary<string, byte[]> deflEntries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                deflEntries["space.json"] = File.ReadAllBytes(Path.Combine(deflPkgDir, "space.json"));
                deflEntries["facades/zipdefl.era"] = File.ReadAllBytes(Path.Combine(deflPkgDir, Path.Combine("facades", "zipdefl.era")));

                string deflatedZip = Path.Combine(scope.Root, "space.zipdefl.deflated.zip");
                CreateZipFromFiles(deflatedZip, deflEntries, true);
                string goodDeflHash = SpaceJson.Sha256HexOfFile(deflatedZip);

                int goodDeflCode = RunSpaceCli(
                    scope.ProjectDir,
                    out stdout,
                    out stderr,
                    "load", "space.zipdefl", "to", "Space", "--from", deflatedZip, "--sha256", goodDeflHash);
                Assert.Equal(0, goodDeflCode, "Deflated zip load with valid SHA-256 failed: " + stderr);

                // 4. era space doctor --json (healthy)
                int docOk = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "space", "doctor", "--json");
                Assert.Equal(0, docOk, "space doctor --json failed: " + stderr + "\n" + stdout);
                SpaceJsonObject docObj = SpaceJson.ParseObject(stdout);
                Assert.True(docObj.GetBool("ok", false), "doctor ok should be true");
                Assert.Equal("space-abi-1", docObj.GetString("abiVersion"), "doctor abiVersion");

                // 5. era space sync --frozen pass, then tamper fail
                int syncOk = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "space", "sync", "--frozen");
                Assert.Equal(0, syncOk, "space sync --frozen should pass: " + stderr);

                string echoInstalledFacade = Path.Combine(
                    SpacePathResolver.GetInstallDirectory(scope.SpaceHome, "space.echo", "1.0.0"),
                    Path.Combine("facades", "echo.era"));
                string originalFacade = File.ReadAllText(echoInstalledFacade, Utf8NoBom);
                File.WriteAllText(echoInstalledFacade, originalFacade + "\n// tampered\n", Utf8NoBom);

                int syncTampered = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "space", "sync", "--frozen");
                Assert.Equal(1, syncTampered, "space sync --frozen must fail after store tampering");

                // Restore clean file for remaining checks
                File.WriteAllText(echoInstalledFacade, originalFacade, Utf8NoBom);

                // 6. --no-experimental enforcement
                string expPkgDir = CreateSpacePackageDir(pkgStaging, "space.exp", "exp", "ExpSpace", "exp.era", true);
                int expBlocked = RunSpaceCli(
                    scope.ProjectDir,
                    out stdout,
                    out stderr,
                    "load", "space.exp", "to", "Space", "--from", expPkgDir, "--no-experimental");
                Assert.Equal(1, expBlocked, "--no-experimental must reject experimental Space with exit 1");

                // 7. era unload echo from Space --purge + era space clean
                int unloadEcho = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "unload", "echo", "from", "Space", "--purge");
                Assert.Equal(0, unloadEcho, "unload echo failed: " + stderr);
                Assert.False(
                    Directory.Exists(SpacePathResolver.GetInstallDirectory(scope.SpaceHome, "space.echo", "1.0.0")),
                    "Purged space.echo install directory should be deleted");

                // Create stale staging/cache files and verify space clean removes them
                string stagingTrash = Path.Combine(SpacePathResolver.GetStagingDirectory(scope.SpaceHome), "stale_tmp");
                Directory.CreateDirectory(stagingTrash);
                File.WriteAllText(Path.Combine(stagingTrash, "tmp.txt"), "trash", Utf8NoBom);
                int cleanCode = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "space", "clean");
                Assert.Equal(0, cleanCode, "space clean failed: " + stderr);
                Assert.False(Directory.Exists(stagingTrash), "space clean should remove staging directories");
            }
        }

        [Test]
        public void ModuleLoader_SpaceResolution_And_MissingSpaceHint()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "spaces"), "space.echo");

            // 1. Missing Space produces actionable compile hint ("era load ... to Space")
            using (TempScope emptyScope = new TempScope("missing_hint"))
            {
                string appPath = emptyScope.WriteProjectFile("app.era", "use MatPlot\nprint 1;\n");
                SemanticException matEx = Assert.Throws<SemanticException>(
                    delegate() { CompileViaLoader("use MatPlot\nprint 1;\n", appPath); },
                    "Unloaded MatPlot should throw SemanticException");
                Assert.Contains("era load matplotlib to Space", matEx.Message, "Missing Space compile hint for MatPlot");

                SemanticException echoEx = Assert.Throws<SemanticException>(
                    delegate() { CompileViaLoader("use EchoSpace\nprint 1;\n", appPath); },
                    "Unloaded EchoSpace should throw SemanticException");
                Assert.Contains("era load echo to Space", echoEx.Message, "Missing Space compile hint for EchoSpace");
            }

            // 2. Loaded Space resolves via .era/space/index.json
            using (TempScope loadedScope = new TempScope("loaded_resolve"))
            {
                string stdout;
                string stderr;
                int loadCode = RunSpaceCli(loadedScope.ProjectDir, out stdout, out stderr, "load", "echo", "to", "Space", "--from", echoSourceDir);
                Assert.Equal(0, loadCode, "load echo failed: " + stderr);

                string mainPath = loadedScope.WriteProjectFile(
                    "check_echo.era",
                    "use EchoSpace\nprint EchoSpace.isAvailable();\n");
                ErabModule mod = CompileViaLoader("use EchoSpace\nprint EchoSpace.isAvailable();\n", mainPath);
                Assert.Equal(ErabModule.V16MinorVersion, mod.MinorVersion, "Default Space program emits v1.6 with line tables");
                ErabModule minMod = CompileViaLoaderNoLines("use EchoSpace\nprint EchoSpace.isAvailable();\n", mainPath);
                Assert.Equal(ErabModule.V15MinorVersion, minMod.MinorVersion, "Resolved Space program emits v1.5 without line tables");
            }
        }

        [Test]
        public void EndToEnd_EchoSpace_Syscalls_Versioning_ErrorUnwinding_And_DemoExample()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "spaces"), "space.echo");
            string demoPath = Path.Combine(Path.Combine(repoRoot, "examples"), "space_echo_demo.era");
            Assert.True(File.Exists(demoPath), "Expected demo example at " + demoPath);

            using (TempScope scope = new TempScope("e2e"))
            {
                string stdout;
                string stderr;
                int loadCode = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "to", "Space", "--from", echoSourceDir);
                Assert.Equal(0, loadCode, "load echo failed: " + stderr);

                // 1. Compile and execute examples/space_echo_demo.era inside project context
                string demoSource = File.ReadAllText(demoPath, Utf8NoBom);
                string projectDemoPath = scope.WriteProjectFile("space_echo_demo.era", demoSource);
                ErabModule demoMod;
                string demoOut = CompileRoundTripAndRun(demoSource, projectDemoPath, null, out demoMod);

                Assert.Equal(ErabModule.V16MinorVersion, demoMod.MinorVersion, "space_echo_demo.era emits v1.6 with line tables");
                Assert.Equal(ErabModule.V15MinorVersion, CompileViaLoaderNoLines(demoSource, projectDemoPath).MinorVersion, "space_echo_demo.era emits v1.5 without line tables");
                Assert.Contains("EchoSpace available: true", demoOut, "Demo EchoSpace.isAvailable()");
                Assert.Contains("EchoSpace info:", demoOut, "Demo EchoSpace.info()");
                Assert.Contains("hello-era-space", demoOut, "Demo Echo JSON call");
                Assert.Contains("Scaled vector: 2.5 5 7.5", demoOut, "Demo scaleVector");
                Assert.Contains("Stats count/sum/mean: 3 15 5", demoOut, "Demo statsBin");
                Assert.Contains("Caught SpaceError: simulated-bridge-error", demoOut, "Demo catch SpaceError");
                Assert.Contains("Session open after close: false", demoOut, "Demo close()");

                // 2. Comprehensive Space syscalls (dotProduct, call add_scaled, closed-session SpaceError)
                string comprehensiveSrc =
                    "use EchoSpace\n" +
                    "use Errors\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        EchoSpace sp = new EchoSpace();\n" +
                    "        String jsonDot = sp.call(\"dot\", \"{\\\"a\\\":[1,2,3],\\\"b\\\":[4,5,6]}\");\n" +
                    "        print \"jsonDot:\", jsonDot;\n" +
                    "        List<double> a = [2.0, 3.0];\n" +
                    "        List<double> b = [4.0, 5.0];\n" +
                    "        List<double> binDot = sp.dotProduct(a, b);\n" +
                    "        print \"binDot:\", binDot.get(0);\n" +
                    "        sp.close();\n" +
                    "        try {\n" +
                    "            sp.echo(\"{\\\"x\\\":1}\");\n" +
                    "        } catch SpaceError as closedErr {\n" +
                    "            print \"closedErr:\", closedErr.getKind();\n" +
                    "        }\n" +
                    "    }\n" +
                    "}\n";
                string compPath = scope.WriteProjectFile("comprehensive.era", comprehensiveSrc);
                ErabModule compMod;
                string compOut = CompileRoundTripAndRun(comprehensiveSrc, compPath, null, out compMod);
                Assert.Equal(ErabModule.V16MinorVersion, compMod.MinorVersion, "Comprehensive Space program emits v1.6 with line tables");
                Assert.Equal(ErabModule.V15MinorVersion, CompileViaLoaderNoLines(comprehensiveSrc, compPath).MinorVersion, "Comprehensive Space program emits v1.5 without line tables");
                Assert.Equal(
                    "jsonDot: {\"result\":32}\nbinDot: 23\nclosedErr: SpaceError\n",
                    compOut,
                    "Comprehensive EchoSpace syscalls and closed-handle error");

                // 3. Policy enforcement: --allow-spaces blocks space.echo
                SpaceRuntimePolicy denyPolicy = new SpaceRuntimePolicy();
                denyPolicy.AllowedSpaces.Add("num.numpy");
                string policySrc =
                    "use EchoSpace\n" +
                    "use Errors\n" +
                    "print \"avail:\", EchoSpace.isAvailable();\n" +
                    "try {\n" +
                    "    EchoSpace s = new EchoSpace();\n" +
                    "} catch SpaceError as e {\n" +
                    "    print \"blocked:\", e.getKind();\n" +
                    "}\n";
                ErabModule polMod;
                string polOut = CompileRoundTripAndRun(policySrc, scope.WriteProjectFile("pol.era", policySrc), denyPolicy, out polMod);
                Assert.Equal("avail: false\nblocked: SpaceError\n", polOut, "AllowedSpaces policy blocks space.echo");

                // 4. Non-Space programs preserve v1.0..v1.4 minimum minor versions without line tables, and emit v1.6 by default
                string v10Path = scope.WriteProjectFile("v10.era", "print 1.0 + 2.0;\n");
                Assert.Equal(ErabModule.V16MinorVersion, CompileViaLoader("print 1.0 + 2.0;\n", v10Path).MinorVersion, "Pure double program emits v1.6 by default");
                ErabModule v10Mod = CompileViaLoaderNoLines("print 1.0 + 2.0;\n", v10Path);
                Assert.Equal((ushort)0, v10Mod.MinorVersion, "Pure double program stays v1.0 without line tables");

                string v14Path = scope.WriteProjectFile("v14.era", "try { char c = 'A'; print c; } catch Error as e { print e.getMessage(); }\n");
                Assert.Equal(ErabModule.V16MinorVersion, CompileViaLoader("try { char c = 'A'; print c; } catch Error as e { print e.getMessage(); }\n", v14Path).MinorVersion, "Non-Space try/catch emits v1.6 by default");
                ErabModule v14Mod = CompileViaLoaderNoLines(
                    "try { char c = 'A'; print c; } catch Error as e { print e.getMessage(); }\n",
                    v14Path);
                Assert.Equal(ErabModule.V14MinorVersion, v14Mod.MinorVersion, "Non-Space try/catch program stays v1.4 without line tables");

                // 5. Validator rejects v1.5 Space syscall inside v1.4 module
                ErabModule badV14 = new ErabModule();
                badV14.MajorVersion = 1;
                badV14.MinorVersion = ErabModule.V14MinorVersion;
                uint fnSym = badV14.InternSymbol("bad_space");
                ushort kEcho = badV14.AddStringConstant("space.echo");
                badV14.Functions.Add(new FunctionEntry(fnSym, 0, ReturnKind.Void, 2, 0, 3));
                badV14.Instructions.Add(new Instruction(Opcode.LOADK, 0, kEcho));
                badV14.Instructions.Add(new Instruction(Opcode.SYSCALL, 1, 0, NativeSyscalls.SpaceAvailable, 1));
                badV14.Instructions.Add(new Instruction(Opcode.RET));
                badV14.EntryFuncIndex = 0;

                List<ValidationDiagnostic> diags;
                Assert.False(ErabValidator.TryValidate(badV14, out diags), "v1.4 module using SpaceAvailable must fail validation");
                bool foundBadSyscall = false;
                for (int i = 0; i < diags.Count; i++)
                {
                    if (diags[i].Code == "ERAB_BAD_SYSCALL")
                    {
                        foundBadSyscall = true;
                        break;
                    }
                }
                Assert.True(foundBadSyscall, "Expected ERAB_BAD_SYSCALL when v1.4 uses Space syscall");
            }
        }

        [Test]
        public void GcHeap_ExternalHandleFinalization_ReleasesUnclosedSpaceSession()
        {
            // 1. Direct GcHeap external handle finalization unit check
            GcHeap heap = new GcHeap(64);
            List<long> released = new List<long>();
            int objId = heap.AllocateString("ephemeral", null);
            heap.RegisterExternalHandle(objId, 777L, delegate(long h) { released.Add(h); });
            Assert.Equal(1, heap.ExternalHandleCount, "External handle registered");

            heap.Collect((RootScanner)null);
            Assert.Equal(0, heap.ExternalHandleCount, "External handle removed on sweep");
            Assert.Equal(1, released.Count, "External releaser invoked once");
            Assert.Equal(777L, released[0], "Released handle matches");

            // 2. End-to-end VM execution: unclosed EchoSpace handle is finalized during GC sweep
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "spaces"), "space.echo");

            using (TempScope scope = new TempScope("gc_finalizer"))
            {
                string stdout;
                string stderr;
                int loadCode = RunSpaceCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "to", "Space", "--from", echoSourceDir);
                Assert.Equal(0, loadCode, "load echo failed: " + stderr);

                string leakSrc =
                    "use EchoSpace\n" +
                    "function openAndDrop returns void {\n" +
                    "    EchoSpace temp = new EchoSpace();\n" +
                    "    print \"opened:\", temp.isOpen();\n" +
                    "}\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        openAndDrop();\n" +
                    "        loop int i = 0; i < 200; i++ {\n" +
                    "            String junk = \"gc_junk_\" + i;\n" +
                    "        }\n" +
                    "        EchoSpace second = new EchoSpace();\n" +
                    "        second.close();\n" +
                    "        print \"after-gc\";\n" +
                    "    }\n" +
                    "}\n";
                string leakPath = scope.WriteProjectFile("gc_leak.era", leakSrc);
                ErabModule mod = CompileViaLoader(leakSrc, leakPath);
                byte[] bytes = ErabWriter.Serialize(mod);
                ErabModule loaded = ErabReader.Deserialize(bytes);

                SpaceRuntimePolicy policy = new SpaceRuntimePolicy();
                policy.WorkingDirectory = scope.ProjectDir;
                SpaceBridgeRegistry registry = new SpaceBridgeRegistry(policy);
                SpyAdapter spy = new SpyAdapter(InprocReferenceAdapter.AdapterKind, new InprocReferenceAdapter());
                registry.RegisterAdapter(spy);

                StringWriter sw = new StringWriter();
                VirtualMachine vm = new VirtualMachine(
                    loaded,
                    sw,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps,
                    16,
                    new DefaultVmHost(),
                    policy);
                vm.SpaceBridge = registry;
                vm.Execute();

                Assert.Equal("opened: true\nafter-gc\n", NormalizeLines(sw.ToString()), "GC leak test output");
                Assert.True(vm.Heap.TotalCollections >= 1L, "Expected GC collection during allocation loop");
                Assert.Equal(2, spy.OpenedCount, "SpyAdapter should have opened 2 sessions");
                Assert.Equal(1, spy.DisposedAtSecondOpen, "Unclosed EchoSpace handle must be finalized by GcHeap.Sweep before second open");
                Assert.Equal(2, spy.DisposedCount, "Both EchoSpace sessions must be disposed");
                Assert.Equal(0, registry.OpenSessionCount, "No open Space sessions may remain");
            }
        }

        [Test]
        public void Cli_EndToEnd_SpaceLoad_And_EraRun_SpaceEchoDemo()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "spaces"), "space.echo");
            string demoSourcePath = Path.Combine(Path.Combine(repoRoot, "examples"), "space_echo_demo.era");

            using (TempScope scope = new TempScope("cli_e2e"))
            {
                ToolResult loadRes = TestToolRunner.RunTool(
                    "era",
                    scope.ProjectDir,
                    "load", "echo", "to", "Space", "--from", echoSourceDir);
                Assert.Equal(0, loadRes.ExitCode, "era load echo failed: " + loadRes.StdErr);

                ToolResult doctorRes = TestToolRunner.RunTool("era", scope.ProjectDir, "space", "doctor", "--json");
                Assert.Equal(0, doctorRes.ExitCode, "era space doctor --json failed: " + doctorRes.StdErr);
                SpaceJsonObject docObj = SpaceJson.ParseObject(doctorRes.StdOut);
                Assert.True(docObj.GetBool("ok", false), "CLI doctor ok");

                string localDemo = scope.WriteProjectFile("space_echo_demo.era", File.ReadAllText(demoSourcePath, Utf8NoBom));
                ToolResult runRes = TestToolRunner.RunTool("era", scope.ProjectDir, "run", localDemo);
                Assert.Equal(0, runRes.ExitCode, "era run space_echo_demo.era failed: " + runRes.StdErr);
                string normOut = NormalizeLines(runRes.StdOut);
                Assert.Contains("EchoSpace available: true", normOut, "CLI demo EchoSpace.isAvailable()");
                Assert.Contains("Scaled vector: 2.5 5 7.5", normOut, "CLI demo scaleVector");
                Assert.Contains("Caught SpaceError: simulated-bridge-error", normOut, "CLI demo SpaceError catch");
                Assert.Contains("Session open after close: false", normOut, "CLI demo close()");

                // Verify --allow-spaces CLI flag blocks space.echo
                string blockedSrc = scope.WriteProjectFile(
                    "blocked.era",
                    "use EchoSpace\nuse Errors\nprint EchoSpace.isAvailable();\n");
                ToolResult blockedRes = TestToolRunner.RunTool(
                    "era",
                    scope.ProjectDir,
                    "run", "--allow-spaces=num.numpy", blockedSrc);
                Assert.Equal(0, blockedRes.ExitCode, "era run --allow-spaces failed: " + blockedRes.StdErr);
                Assert.Equal("false\n", NormalizeLines(blockedRes.StdOut), "--allow-spaces=num.numpy blocks space.echo");

                ToolResult unloadRes = TestToolRunner.RunTool(
                    "era",
                    scope.ProjectDir,
                    "unload", "echo", "from", "Space", "--purge");
                Assert.Equal(0, unloadRes.ExitCode, "era unload echo failed: " + unloadRes.StdErr);
            }
        }
    }
}
