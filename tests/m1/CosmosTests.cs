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
    public sealed class CosmosTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private sealed class TempScope : IDisposable
        {
            public readonly string Root;
            public readonly string ProjectDir;
            public readonly string CosmosHome;
            private readonly string _prevCosmosHome;
            private readonly string _prevLegacySpaceHome;

            public TempScope(string prefix)
            {
                Root = Path.Combine(
                    Path.GetTempPath(),
                    "era_cosmos_test_" + prefix + "_" + Guid.NewGuid().ToString("N"));
                ProjectDir = Path.Combine(Root, "project");
                CosmosHome = Path.Combine(Root, "cosmos_home");
                Directory.CreateDirectory(ProjectDir);
                Directory.CreateDirectory(CosmosHome);
                _prevCosmosHome = Environment.GetEnvironmentVariable(CosmosPathResolver.CosmosHomeEnvVar);
                _prevLegacySpaceHome = Environment.GetEnvironmentVariable(CosmosPathResolver.LegacySpaceHomeEnvVar);
                Environment.SetEnvironmentVariable(CosmosPathResolver.CosmosHomeEnvVar, CosmosHome);
                Environment.SetEnvironmentVariable(CosmosPathResolver.LegacySpaceHomeEnvVar, null);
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

        private sealed class SpyAdapter : INebulaAdapter
        {
            private readonly string _kind;
            private readonly INebulaAdapter _inner;
            public int OpenedCount;
            public int DisposedCount;
            public int DisposedAtSecondOpen = -1;

            public SpyAdapter(string kind, INebulaAdapter inner)
            {
                _kind = kind;
                _inner = inner;
            }

            public string Kind
            {
                get { return _kind; }
            }

            public bool IsAvailable(NebulaBridgeAdapterSpec spec)
            {
                return _inner.IsAvailable(spec);
            }

            public INebulaSession Open(NebulaBridgeAdapterSpec spec, CosmosRuntimePolicy policy, string optionsJson)
            {
                OpenedCount++;
                if (OpenedCount == 2)
                {
                    DisposedAtSecondOpen = DisposedCount;
                }
                INebulaSession innerSession = _inner.Open(spec, policy, optionsJson);
                return new SpySession(this, innerSession);
            }
        }

        private sealed class SpySession : INebulaSession
        {
            private readonly SpyAdapter _owner;
            private readonly INebulaSession _inner;
            private bool _disposed;

            public SpySession(SpyAdapter owner, INebulaSession inner)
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

        // Old names that 'era cosmos migrate' can fix are reported together on one note line.
        private static void AssertSingleMigrateNote(string stderr, string label, params string[] oldNames)
        {
            string[] lines = (stderr ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            string noteLine = null;
            int count = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("note: older Space names found (", StringComparison.Ordinal))
                {
                    noteLine = lines[i];
                    count++;
                }
            }
            Assert.Equal(1, count, label + ": expected exactly one combined migrate note line in: " + stderr);
            Assert.True(noteLine.EndsWith("); run 'era cosmos migrate' to update them", StringComparison.Ordinal), label + ": migrate note ending: " + noteLine);
            for (int i = 0; i < oldNames.Length; i++)
            {
                Assert.Contains(oldNames[i], noteLine, label + ": migrate note names " + oldNames[i]);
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
            CosmosRuntimePolicy policy,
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
                    uint crc = NebulaZipArchive.ComputeCrc32(raw, 0, raw.Length);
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

        private static string CreateNebulaPackageDir(
            string root,
            string id,
            string alias,
            string starName,
            string facadeFileName,
            bool experimental)
        {
            string dir = Path.Combine(root, id);
            string facadesDir = Path.Combine(dir, "facades");
            Directory.CreateDirectory(facadesDir);

            string facadeRel = "facades/" + facadeFileName;
            string facadeText =
                "type " + starName + " {\n" +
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
                "  \"abiVersion\": \"nebula-abi-1\",\n" +
                "  \"experimental\": " + (experimental ? "true" : "false") + ",\n" +
                "  \"aliases\": [\"" + alias + "\"],\n" +
                "  \"capabilities\": [\"cpu\"],\n" +
                "  \"adapter\": { \"kind\": \"inproc_reference\", \"experimental\": " + (experimental ? "true" : "false") + " },\n" +
                "  \"stars\": { \"" + starName + "\": \"" + facadeRel + "\" }\n" +
                "}\n";
            File.WriteAllText(Path.Combine(dir, NebulaManifest.FileName), manifestJson, Utf8NoBom);
            return dir;
        }

        [Test]
        public void NebulaCatalog_Aliases_Bundles_And_LevenshteinSuggestions()
        {
            NebulaCatalogEntry matplot;
            Assert.True(NebulaCatalog.TryResolve("matplot", out matplot), "matplot alias should resolve");
            Assert.Equal("viz.matplotlib", matplot.Id, "matplot canonical id");

            NebulaCatalogEntry scipy;
            Assert.True(NebulaCatalog.TryResolve("scipy", out scipy), "scipy alias should resolve");
            Assert.Equal("num.scipy", scipy.Id, "scipy canonical id");

            NebulaCatalogEntry lgbm;
            Assert.True(NebulaCatalog.TryResolve("lightgbm", out lgbm), "lightgbm alias should resolve");
            Assert.Equal("ml.lightgbm", lgbm.Id, "lightgbm canonical id");

            NebulaCatalogEntry echo;
            Assert.True(NebulaCatalog.TryResolve("echo", out echo), "echo alias should resolve");
            Assert.Equal("space.echo", echo.Id, "echo canonical id");
            Assert.False(echo.Experimental, "space.echo is non-experimental");

            NebulaBundle ds;
            Assert.True(NebulaCatalog.TryGetBundle("DataScience", out ds), "DataScience bundle");
            Assert.True(ds.NebulaIds.Length >= 4, "DataScience bundle entries");

            NebulaBundle dl;
            Assert.True(NebulaCatalog.TryGetBundle("DeepLearning", out dl), "DeepLearning bundle");
            Assert.True(dl.NebulaIds.Length >= 3, "DeepLearning bundle entries");

            NebulaBundle genai;
            Assert.True(NebulaCatalog.TryGetBundle("GenAI", out genai), "GenAI bundle");
            Assert.True(genai.NebulaIds.Length >= 4, "GenAI bundle entries");

            Assert.Equal(1, NebulaCatalog.Levenshtein("numpy", "numpi"), "Levenshtein distance");
            string unknownMsg = NebulaCatalog.FormatUnknownNebulaMessage("numpi");
            Assert.Contains("Nebula 'numpi' (package)", unknownMsg, "Beginner-friendly package explanation");
            Assert.Contains("Did you mean", unknownMsg, "Levenshtein Did you mean prefix");
            Assert.Contains("numpy", unknownMsg, "Levenshtein numpy suggestion");
            Assert.Contains("era cosmos search", unknownMsg, "Updated search command hint");

            string missingMsg = NebulaCatalog.FormatMissingNebulaMessage("numpy");
            Assert.Equal("Nebula 'numpy' (package) is not loaded. Run: era load numpy", missingMsg, "Beginner-friendly missing Nebula message");

            string stdOut;
            string stdErr;
            int badCode = RunCosmosCli(TestToolRunner.FindRepoRoot(), out stdOut, out stdErr, "load", "numpi");
            Assert.Equal(2, badCode, "Unknown nebula CLI should exit 2");
            Assert.Contains("Did you mean", stdErr, "CLI unknown nebula suggests correction");
            Assert.Contains("numpy", stdErr, "CLI unknown nebula suggests numpy");
        }

        [Test]
        public void CosmosCli_And_CosmosManager_InstallZip_Sha256_SyncFrozen_NoExperimental_Doctor_Init_Unload_Clean()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "space.echo");
            Assert.True(Directory.Exists(echoSourceDir), "Expected reference nebula at " + echoSourceDir);

            using (TempScope scope = new TempScope("cli"))
            {
                string stdout;
                string stderr;

                // 1. era cosmos init (project) and scaffolded Nebula package
                int initProj = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "init");
                Assert.Equal(0, initProj, "cosmos init project failed: " + stderr);
                Assert.True(File.Exists(CosmosPathResolver.GetProjectManifestPath(scope.ProjectDir)), ".space/cosmos/cosmos.json created");
                Assert.False(File.Exists(CosmosPathResolver.GetPreviousProjectManifestPath(scope.ProjectDir)), "no loose root era.cosmos.json created");

                string scaffoldDir = Path.Combine(scope.Root, "scaffold_nebula");
                int initNebula = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "init", "nebula.custom", "--dir", scaffoldDir);
                Assert.Equal(0, initNebula, "cosmos init custom failed: " + stderr);
                Assert.True(
                    File.Exists(Path.Combine(Path.Combine(scaffoldDir, "nebula.custom"), NebulaManifest.FileName)),
                    "scaffold nebula.json created");

                // 2. era load echo --from nebulae/space.echo (short form)
                int loadEcho = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "--from", echoSourceDir);
                Assert.Equal(0, loadEcho, "era load echo failed: " + stderr);
                Assert.Equal(string.Empty, stderr, "Canonical load command should not emit deprecation notes");
                Assert.True(File.Exists(CosmosPathResolver.GetProjectIndexPath(scope.ProjectDir)), ".space/cosmos/index.json created");
                Assert.True(File.Exists(CosmosPathResolver.GetLockfilePath(scope.ProjectDir)), ".space/cosmos/cosmos.lock created");
                Assert.True(
                    File.Exists(Path.Combine(CosmosPathResolver.GetProjectNebulaInstallDirectory(scope.ProjectDir, "space.echo", "1.0.0"), NebulaManifest.FileName)),
                    ".space/cosmos/nebulae/space.echo/1.0.0/nebula.json mirrored");

                // 3. Stored & Deflated .zip install + SHA-256 verify + mismatch failure
                string pkgStaging = Path.Combine(scope.Root, "pkg_src");
                string storedPkgDir = CreateNebulaPackageDir(pkgStaging, "nebula.zipstore", "zipstore", "ZipStoreStar", "zipstore.era", false);
                Dictionary<string, byte[]> zipEntries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                zipEntries["nebula.json"] = File.ReadAllBytes(Path.Combine(storedPkgDir, "nebula.json"));
                zipEntries["facades/zipstore.era"] = File.ReadAllBytes(Path.Combine(storedPkgDir, Path.Combine("facades", "zipstore.era")));

                string storedZip = Path.Combine(scope.Root, "nebula.zipstore.stored.zip");
                CreateZipFromFiles(storedZip, zipEntries, false);
                string wrongHash = new string('0', 64);

                int badShaCode = RunCosmosCli(
                    scope.ProjectDir,
                    out stdout,
                    out stderr,
                    "load", "nebula.zipstore", "--from", storedZip, "--sha256", wrongHash);
                Assert.Equal(1, badShaCode, "SHA-256 mismatch must exit 1");

                string goodStoredHash = NebulaJson.Sha256HexOfFile(storedZip);
                int goodStoredCode = RunCosmosCli(
                    scope.ProjectDir,
                    out stdout,
                    out stderr,
                    "load", "nebula.zipstore", "--from", storedZip, "--sha256", goodStoredHash);
                Assert.Equal(0, goodStoredCode, "Stored zip load with valid SHA-256 failed: " + stderr);

                string deflPkgDir = CreateNebulaPackageDir(pkgStaging, "nebula.zipdefl", "zipdefl", "ZipDeflStar", "zipdefl.era", false);
                Dictionary<string, byte[]> deflEntries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                deflEntries["nebula.json"] = File.ReadAllBytes(Path.Combine(deflPkgDir, "nebula.json"));
                deflEntries["facades/zipdefl.era"] = File.ReadAllBytes(Path.Combine(deflPkgDir, Path.Combine("facades", "zipdefl.era")));

                string deflatedZip = Path.Combine(scope.Root, "nebula.zipdefl.deflated.zip");
                CreateZipFromFiles(deflatedZip, deflEntries, true);
                string goodDeflHash = NebulaJson.Sha256HexOfFile(deflatedZip);

                int goodDeflCode = RunCosmosCli(
                    scope.ProjectDir,
                    out stdout,
                    out stderr,
                    "load", "nebula.zipdefl", "--from", deflatedZip, "--sha256", goodDeflHash);
                Assert.Equal(0, goodDeflCode, "Deflated zip load with valid SHA-256 failed: " + stderr);

                // 4. era cosmos doctor --json (healthy)
                int docOk = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "doctor", "--json");
                Assert.Equal(0, docOk, "cosmos doctor --json failed: " + stderr + "\n" + stdout);
                NebulaJsonObject docObj = NebulaJson.ParseObject(stdout);
                Assert.True(docObj.GetBool("ok", false), "doctor ok should be true");
                Assert.Equal("nebula-abi-1", docObj.GetString("abiVersion"), "doctor abiVersion");
                Assert.True(docObj.GetArray("nebulae") != null, "doctor json contains nebulae array");

                // 5. era cosmos sync --frozen pass, then tamper fail
                int syncOk = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "sync", "--frozen");
                Assert.Equal(0, syncOk, "cosmos sync --frozen should pass: " + stderr);

                string echoInstalledFacade = Path.Combine(
                    CosmosPathResolver.GetInstallDirectory(scope.CosmosHome, "space.echo", "1.0.0"),
                    Path.Combine("facades", "echo.era"));
                string originalFacade = File.ReadAllText(echoInstalledFacade, Utf8NoBom);
                File.WriteAllText(echoInstalledFacade, originalFacade + "\n// tampered\n", Utf8NoBom);

                int syncTampered = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "sync", "--frozen");
                Assert.Equal(1, syncTampered, "cosmos sync --frozen must fail after store tampering");

                // Restore clean file for remaining checks
                File.WriteAllText(echoInstalledFacade, originalFacade, Utf8NoBom);

                // 6. --no-experimental enforcement
                string expPkgDir = CreateNebulaPackageDir(pkgStaging, "nebula.exp", "exp", "ExpStar", "exp.era", true);
                int expBlocked = RunCosmosCli(
                    scope.ProjectDir,
                    out stdout,
                    out stderr,
                    "load", "nebula.exp", "--from", expPkgDir, "--no-experimental");
                Assert.Equal(1, expBlocked, "--no-experimental must reject experimental Nebula with exit 1");

                // 7. era unload echo --purge + era cosmos clean
                int unloadEcho = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "unload", "echo", "--purge");
                Assert.Equal(0, unloadEcho, "unload echo failed: " + stderr);
                Assert.False(
                    Directory.Exists(CosmosPathResolver.GetInstallDirectory(scope.CosmosHome, "space.echo", "1.0.0")),
                    "Purged space.echo install directory should be deleted");
                Assert.False(
                    Directory.Exists(Path.Combine(CosmosPathResolver.GetProjectNebulaeDirectory(scope.ProjectDir), "space.echo")),
                    "Mirrored .space/cosmos/nebulae/space.echo should be deleted on unload");

                // Create stale staging/cache files and verify cosmos clean removes them
                string stagingTrash = Path.Combine(CosmosPathResolver.GetStagingDirectory(scope.CosmosHome), "stale_tmp");
                Directory.CreateDirectory(stagingTrash);
                File.WriteAllText(Path.Combine(stagingTrash, "tmp.txt"), "trash", Utf8NoBom);
                int cleanCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "clean");
                Assert.Equal(0, cleanCode, "cosmos clean failed: " + stderr);
                Assert.False(Directory.Exists(stagingTrash), "cosmos clean should remove staging directories");
            }
        }

        [Test]
        public void ModuleLoader_NebulaResolution_And_MissingNebulaHint()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "space.echo");

            // 1. Missing Nebula produces beginner-friendly compile hint ("Nebula '...' (package) is not loaded... Run: era load ...")
            using (TempScope emptyScope = new TempScope("missing_hint"))
            {
                string appPath = emptyScope.WriteProjectFile("app.era", "use MatPlot\nprint 1;\n");
                SemanticException matEx = Assert.Throws<SemanticException>(
                    delegate() { CompileViaLoader("use MatPlot\nprint 1;\n", appPath); },
                    "Unloaded MatPlot should throw SemanticException");
                Assert.Contains("Nebula 'matplotlib' (package) is not loaded", matEx.Message, "Beginner-friendly missing Nebula message for MatPlot");
                Assert.Contains("era load matplotlib", matEx.Message, "Short load hint for MatPlot");

                SemanticException echoEx = Assert.Throws<SemanticException>(
                    delegate() { CompileViaLoader("use EchoSpace\nprint 1;\n", appPath); },
                    "Unloaded EchoSpace should throw SemanticException");
                Assert.Contains("Nebula 'echo' (package) is not loaded", echoEx.Message, "Beginner-friendly missing Nebula message for EchoSpace");
                Assert.Contains("era load echo", echoEx.Message, "Short load hint for EchoSpace");
            }

            // 2. Loaded Nebula resolves via .era/cosmos/index.json
            using (TempScope loadedScope = new TempScope("loaded_resolve"))
            {
                string stdout;
                string stderr;
                int loadCode = RunCosmosCli(loadedScope.ProjectDir, out stdout, out stderr, "load", "echo", "--from", echoSourceDir);
                Assert.Equal(0, loadCode, "load echo failed: " + stderr);

                string mainPath = loadedScope.WriteProjectFile(
                    "check_echo.era",
                    "use EchoSpace\nprint EchoSpace.isAvailable();\n");
                ErabModule mod = CompileViaLoader("use EchoSpace\nprint EchoSpace.isAvailable();\n", mainPath);
                Assert.Equal(ErabModule.V16MinorVersion, mod.MinorVersion, "Default Nebula program emits v1.6 with line tables");
                ErabModule minMod = CompileViaLoaderNoLines("use EchoSpace\nprint EchoSpace.isAvailable();\n", mainPath);
                Assert.Equal(ErabModule.V15MinorVersion, minMod.MinorVersion, "Resolved Nebula program emits v1.5 without line tables");
            }
        }

        [Test]
        public void EndToEnd_EchoNebula_Syscalls_Versioning_ErrorUnwinding_And_DemoExample()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "space.echo");
            string demoPath = Path.Combine(Path.Combine(repoRoot, "examples"), "nebula_echo_demo.era");
            Assert.True(File.Exists(demoPath), "Expected demo example at " + demoPath);

            using (TempScope scope = new TempScope("e2e"))
            {
                string stdout;
                string stderr;
                int loadCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "--from", echoSourceDir);
                Assert.Equal(0, loadCode, "load echo failed: " + stderr);

                // 1. Compile and execute examples/nebula_echo_demo.era inside project context
                string demoSource = File.ReadAllText(demoPath, Utf8NoBom);
                string projectDemoPath = scope.WriteProjectFile("nebula_echo_demo.era", demoSource);
                ErabModule demoMod;
                string demoOut = CompileRoundTripAndRun(demoSource, projectDemoPath, null, out demoMod);

                Assert.Equal(ErabModule.V16MinorVersion, demoMod.MinorVersion, "nebula_echo_demo.era emits v1.6 with line tables");
                Assert.Equal(ErabModule.V15MinorVersion, CompileViaLoaderNoLines(demoSource, projectDemoPath).MinorVersion, "nebula_echo_demo.era emits v1.5 without line tables");
                Assert.Contains("EchoSpace available: true", demoOut, "Demo EchoSpace.isAvailable()");
                Assert.Contains("EchoSpace info:", demoOut, "Demo EchoSpace.info()");
                Assert.Contains("hello-era-nebula", demoOut, "Demo Echo JSON call");
                Assert.Contains("Scaled vector: 2.5 5 7.5", demoOut, "Demo scaleVector");
                Assert.Contains("Stats count/sum/mean: 3 15 5", demoOut, "Demo statsBin");
                Assert.Contains("Caught NebulaError: simulated-bridge-error", demoOut, "Demo catch NebulaError");
                Assert.Contains("Session open after close: false", demoOut, "Demo close()");

                // 2. Comprehensive Nebula syscalls (dotProduct, call add_scaled, closed-session NebulaError)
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
                    "        } catch NebulaError as closedErr {\n" +
                    "            print \"closedErr:\", closedErr.getKind();\n" +
                    "        }\n" +
                    "    }\n" +
                    "}\n";
                string compPath = scope.WriteProjectFile("comprehensive.era", comprehensiveSrc);
                ErabModule compMod;
                string compOut = CompileRoundTripAndRun(comprehensiveSrc, compPath, null, out compMod);
                Assert.Equal(ErabModule.V16MinorVersion, compMod.MinorVersion, "Comprehensive Nebula program emits v1.6 with line tables");
                Assert.Equal(ErabModule.V15MinorVersion, CompileViaLoaderNoLines(comprehensiveSrc, compPath).MinorVersion, "Comprehensive Nebula program emits v1.5 without line tables");
                Assert.Equal(
                    "jsonDot: {\"result\":32}\nbinDot: 23\nclosedErr: NebulaError\n",
                    compOut,
                    "Comprehensive EchoSpace syscalls and closed-handle error");

                // 3. Policy enforcement: --allow-nebulae blocks space.echo
                CosmosRuntimePolicy denyPolicy = new CosmosRuntimePolicy();
                denyPolicy.AllowedNebulae.Add("num.numpy");
                string policySrc =
                    "use EchoSpace\n" +
                    "use Errors\n" +
                    "print \"avail:\", EchoSpace.isAvailable();\n" +
                    "try {\n" +
                    "    EchoSpace s = new EchoSpace();\n" +
                    "} catch NebulaError as e {\n" +
                    "    print \"blocked:\", e.getKind();\n" +
                    "}\n";
                ErabModule polMod;
                string polOut = CompileRoundTripAndRun(policySrc, scope.WriteProjectFile("pol.era", policySrc), denyPolicy, out polMod);
                Assert.Equal("avail: false\nblocked: NebulaError\n", polOut, "AllowedNebulae policy blocks space.echo");

                // 4. Non-Nebula programs preserve v1.0..v1.4 minimum minor versions without line tables, and emit v1.6 by default
                string v10Path = scope.WriteProjectFile("v10.era", "print 1.0 + 2.0;\n");
                Assert.Equal(ErabModule.V16MinorVersion, CompileViaLoader("print 1.0 + 2.0;\n", v10Path).MinorVersion, "Pure double program emits v1.6 by default");
                ErabModule v10Mod = CompileViaLoaderNoLines("print 1.0 + 2.0;\n", v10Path);
                Assert.Equal((ushort)0, v10Mod.MinorVersion, "Pure double program stays v1.0 without line tables");

                string v14Path = scope.WriteProjectFile("v14.era", "try { char c = 'A'; print c; } catch Error as e { print e.getMessage(); }\n");
                Assert.Equal(ErabModule.V16MinorVersion, CompileViaLoader("try { char c = 'A'; print c; } catch Error as e { print e.getMessage(); }\n", v14Path).MinorVersion, "Non-Nebula try/catch emits v1.6 by default");
                ErabModule v14Mod = CompileViaLoaderNoLines(
                    "try { char c = 'A'; print c; } catch Error as e { print e.getMessage(); }\n",
                    v14Path);
                Assert.Equal(ErabModule.V14MinorVersion, v14Mod.MinorVersion, "Non-Nebula try/catch program stays v1.4 without line tables");

                // 5. Validator rejects v1.5 Nebula syscall inside v1.4 module
                ErabModule badV14 = new ErabModule();
                badV14.MajorVersion = 1;
                badV14.MinorVersion = ErabModule.V14MinorVersion;
                uint fnSym = badV14.InternSymbol("bad_nebula");
                ushort kEcho = badV14.AddStringConstant("space.echo");
                badV14.Functions.Add(new FunctionEntry(fnSym, 0, ReturnKind.Void, 2, 0, 3));
                badV14.Instructions.Add(new Instruction(Opcode.LOADS, 0, kEcho));
                badV14.Instructions.Add(new Instruction(Opcode.SYSCALL, 1, 0, NativeSyscalls.NebulaAvailable, 1));
                badV14.Instructions.Add(new Instruction(Opcode.RET));
                badV14.EntryFuncIndex = 0;

                List<ValidationDiagnostic> diags;
                Assert.False(ErabValidator.TryValidate(badV14, out diags), "v1.4 module using NebulaAvailable must fail validation");
                bool foundBadSyscall = false;
                for (int i = 0; i < diags.Count; i++)
                {
                    if (diags[i].Code == "ERAB_BAD_SYSCALL")
                    {
                        foundBadSyscall = true;
                        break;
                    }
                }
                Assert.True(foundBadSyscall, "Expected ERAB_BAD_SYSCALL when v1.4 uses Nebula syscall");
            }
        }

        [Test]
        public void GcHeap_ExternalHandleFinalization_ReleasesUnclosedNebulaSession()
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
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "space.echo");

            using (TempScope scope = new TempScope("gc_finalizer"))
            {
                string stdout;
                string stderr;
                int loadCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "--from", echoSourceDir);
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

                CosmosRuntimePolicy policy = new CosmosRuntimePolicy();
                policy.WorkingDirectory = scope.ProjectDir;
                NebulaBridgeRegistry registry = new NebulaBridgeRegistry(policy);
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
                vm.NebulaBridge = registry;
                vm.Execute();

                Assert.Equal("opened: true\nafter-gc\n", NormalizeLines(sw.ToString()), "GC leak test output");
                Assert.True(vm.Heap.TotalCollections >= 1L, "Expected GC collection during allocation loop");
                Assert.Equal(2, spy.OpenedCount, "SpyAdapter should have opened 2 sessions");
                Assert.Equal(1, spy.DisposedAtSecondOpen, "Unclosed EchoSpace handle must be finalized by GcHeap.Sweep before second open");
                Assert.Equal(2, spy.DisposedCount, "Both EchoSpace sessions must be disposed");
                Assert.Equal(0, registry.OpenSessionCount, "No open Nebula sessions may remain");
            }
        }

        [Test]
        public void Cli_EndToEnd_NebulaLoad_And_EraRun_NebulaEchoDemo()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "space.echo");
            string demoSourcePath = Path.Combine(Path.Combine(repoRoot, "examples"), "nebula_echo_demo.era");

            using (TempScope scope = new TempScope("cli_e2e"))
            {
                ToolResult loadRes = TestToolRunner.RunTool(
                    "era",
                    scope.ProjectDir,
                    "load", "echo", "--from", echoSourceDir);
                Assert.Equal(0, loadRes.ExitCode, "era load echo failed: " + loadRes.StdErr);

                ToolResult doctorRes = TestToolRunner.RunTool("era", scope.ProjectDir, "cosmos", "doctor", "--json");
                Assert.Equal(0, doctorRes.ExitCode, "era cosmos doctor --json failed: " + doctorRes.StdErr);
                NebulaJsonObject docObj = NebulaJson.ParseObject(doctorRes.StdOut);
                Assert.True(docObj.GetBool("ok", false), "CLI doctor ok");

                string localDemo = scope.WriteProjectFile("nebula_echo_demo.era", File.ReadAllText(demoSourcePath, Utf8NoBom));
                ToolResult runRes = TestToolRunner.RunTool("era", scope.ProjectDir, "run", localDemo);
                Assert.Equal(0, runRes.ExitCode, "era run nebula_echo_demo.era failed: " + runRes.StdErr);
                string normOut = NormalizeLines(runRes.StdOut);
                Assert.Contains("EchoSpace available: true", normOut, "CLI demo EchoSpace.isAvailable()");
                Assert.Contains("Scaled vector: 2.5 5 7.5", normOut, "CLI demo scaleVector");
                Assert.Contains("Caught NebulaError: simulated-bridge-error", normOut, "CLI demo NebulaError catch");
                Assert.Contains("Session open after close: false", normOut, "CLI demo close()");

                // Verify --allow-nebulae and --allow-nebulas (N2 plural tolerance) block space.echo without legacy notes
                string blockedSrc = scope.WriteProjectFile(
                    "blocked.era",
                    "use EchoSpace\nuse Errors\nprint EchoSpace.isAvailable();\n");
                ToolResult blockedRes = TestToolRunner.RunTool(
                    "era",
                    scope.ProjectDir,
                    "run", "--allow-nebulae=num.numpy", blockedSrc);
                Assert.Equal(0, blockedRes.ExitCode, "era run --allow-nebulae failed: " + blockedRes.StdErr);
                Assert.Equal("false\n", NormalizeLines(blockedRes.StdOut), "--allow-nebulae=num.numpy blocks space.echo");

                ToolResult blockedAltPluralRes = TestToolRunner.RunTool(
                    "era",
                    scope.ProjectDir,
                    "run", "--allow-nebulas=num.numpy", blockedSrc);
                Assert.Equal(0, blockedAltPluralRes.ExitCode, "era run --allow-nebulas failed: " + blockedAltPluralRes.StdErr);
                Assert.Equal("false\n", NormalizeLines(blockedAltPluralRes.StdOut), "--allow-nebulas=num.numpy blocks space.echo");

                ToolResult unloadRes = TestToolRunner.RunTool(
                    "era",
                    scope.ProjectDir,
                    "unload", "echo", "--purge");
                Assert.Equal(0, unloadRes.ExitCode, "era unload echo failed: " + unloadRes.StdErr);
            }
        }

        [Test]
        public void Cosmos_LegacyAliases_And_OneLineNotes()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "space.echo");

            using (TempScope scope = new TempScope("legacy_aliases"))
            {
                string stdout;
                string stderr;

                // 1. Optional readable forms 'into Cosmos' and 'from Cosmos' work with NO deprecation note
                int loadInto = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "into", "Cosmos", "--from", echoSourceDir);
                Assert.Equal(0, loadInto, "era load echo into Cosmos failed: " + stderr);
                Assert.Equal(string.Empty, stderr, "'into Cosmos' must not emit a deprecation note");

                int unloadFrom = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "unload", "echo", "from", "Cosmos");
                Assert.Equal(0, unloadFrom, "era unload echo from Cosmos failed: " + stderr);
                Assert.Equal(string.Empty, stderr, "'from Cosmos' must not emit a deprecation note");

                // 2. First-class 'era load ... to Space' and 'era unload ... from Space' work with NO deprecation note
                int loadLegacy = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "to", "Space", "--from", echoSourceDir);
                Assert.Equal(0, loadLegacy, "era load to Space failed: " + stderr);
                Assert.Equal(string.Empty, stderr, "'to Space' must not emit a deprecation note");

                // 3. Legacy 'era space ...' subcommands work and print note to stderr while keeping --json stdout clean
                int spaceList = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "space", "list");
                Assert.Equal(0, spaceList, "legacy era space list failed: " + stderr);
                Assert.Contains("note: 'era space' is now 'era cosmos'", stderr, "Legacy era space note on list");

                int spaceDocJson = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "space", "doctor", "--json");
                Assert.Equal(0, spaceDocJson, "legacy era space doctor --json failed: " + stderr);
                Assert.Contains("note: 'era space' is now 'era cosmos'", stderr, "Legacy era space note on doctor");
                NebulaJsonObject docObj = NebulaJson.ParseObject(stdout);
                Assert.True(docObj.GetBool("ok", false), "Legacy era space doctor --json stdout remains valid JSON");

                int unloadLegacy = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "unload", "echo", "from", "Space");
                Assert.Equal(0, unloadLegacy, "era unload from Space failed: " + stderr);
                Assert.Equal(string.Empty, stderr, "'from Space' must not emit a deprecation note");

                // 4. Legacy space.json with "abiVersion": "space-abi-1" and "exports" is accepted with notes
                string legacyPkgDir = Path.Combine(scope.Root, "legacy_pkg");
                Directory.CreateDirectory(Path.Combine(legacyPkgDir, "facades"));
                File.WriteAllText(
                    Path.Combine(Path.Combine(legacyPkgDir, "facades"), "legacy.era"),
                    "type LegacyStar {\n    static function tag returns String {\n        return \"legacy-ok\";\n    }\n}\n",
                    Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(legacyPkgDir, "space.json"),
                    "{\n" +
                    "  \"schemaVersion\": 1,\n" +
                    "  \"id\": \"space.legacy\",\n" +
                    "  \"version\": \"1.0.0\",\n" +
                    "  \"abiVersion\": \"space-abi-1\",\n" +
                    "  \"aliases\": [\"legacy\"],\n" +
                    "  \"capabilities\": [\"cpu\"],\n" +
                    "  \"adapter\": { \"kind\": \"inproc_reference\", \"protocol\": \"space-abi-1\" },\n" +
                    "  \"exports\": { \"LegacyStar\": \"facades/legacy.era\" }\n" +
                    "}\n",
                    Utf8NoBom);

                int loadLegacyPkg = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "space.legacy", "--from", legacyPkgDir);
                Assert.Equal(0, loadLegacyPkg, "Loading legacy space.json package failed: " + stderr);
                AssertSingleMigrateNote(stderr, "Legacy package", "'space.json'", "'space-abi-1'", "'\"exports\"'");

                // 5. Legacy project files (era.space.json, era.space.lock, .era/space/index.json) are read with notes
                string legacyProjDir = Path.Combine(scope.Root, "legacy_proj");
                Directory.CreateDirectory(legacyProjDir);
                string installedLegacyPath = CosmosPathResolver.GetInstallDirectory(scope.CosmosHome, "space.legacy", "1.0.0");
                string legacyTreeSha = CosmosManager.ComputeDirectorySha256(installedLegacyPath);

                File.WriteAllText(
                    Path.Combine(legacyProjDir, "era.space.json"),
                    "{\n  \"schemaVersion\": 1,\n  \"name\": \"legacy-proj\",\n  \"spaces\": { \"space.legacy\": \"*\" }\n}\n",
                    Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(legacyProjDir, "era.space.lock"),
                    "{\n  \"lockfileVersion\": 1,\n  \"abiVersion\": \"space-abi-1\",\n  \"spaces\": [\n" +
                    "    { \"id\": \"space.legacy\", \"version\": \"1.0.0\", \"requested\": \"*\", \"source\": \"local\", \"sha256\": \"" + legacyTreeSha + "\", \"adapter\": \"inproc_reference\", \"abiVersion\": \"space-abi-1\", \"experimental\": false, \"direct\": true, \"dependencies\": [] }\n" +
                    "  ]\n}\n",
                    Utf8NoBom);
                string oldIdxDir = Path.Combine(Path.Combine(legacyProjDir, ".era"), "space");
                Directory.CreateDirectory(oldIdxDir);
                File.WriteAllText(
                    Path.Combine(oldIdxDir, "index.json"),
                    "{\n  \"indexVersion\": 1,\n  \"abiVersion\": \"space-abi-1\",\n  \"spaces\": [\n" +
                    "    { \"id\": \"space.legacy\", \"version\": \"1.0.0\", \"path\": \"" + NebulaJson.Escape(installedLegacyPath) + "\", \"adapter\": \"inproc_reference\", \"experimental\": false, \"aliases\": [\"legacy\"], \"exports\": { \"LegacyStar\": \"facades/legacy.era\" } }\n" +
                    "  ]\n}\n",
                    Utf8NoBom);

                int legacyDoc = RunCosmosCli(legacyProjDir, out stdout, out stderr, "cosmos", "doctor");
                Assert.Equal(0, legacyDoc, "cosmos doctor on legacy project failed: " + stderr + "\n" + stdout);
                AssertSingleMigrateNote(stderr, "Legacy project", "'era.space.json'", "'era.space.lock'", "'.era/space/index.json'");

                // ModuleLoader resolves Star from legacy .era/space/index.json
                string legacyAppPath = Path.Combine(legacyProjDir, "app.era");
                string legacyAppSrc = "use LegacyStar\nprint LegacyStar.tag();\n";
                File.WriteAllText(legacyAppPath, legacyAppSrc, Utf8NoBom);
                ErabModule legacyAppMod;
                StringWriter loaderErr = new StringWriter();
                string legacyAppOut;
                using (CosmosDeprecation.BeginScope(loaderErr))
                {
                    legacyAppOut = CompileRoundTripAndRun(legacyAppSrc, legacyAppPath, null, out legacyAppMod);
                }
                Assert.Equal("legacy-ok\n", legacyAppOut, "Legacy project index resolves Star");
                AssertSingleMigrateNote(NormalizeLines(loaderErr.ToString()), "ModuleLoader legacy index", "'.era/space/index.json'");

                // 6. Legacy ERA_SPACE_HOME env var fallback with note vs ERA_COSMOS_HOME precedence
                string legacyHomeDir = Path.Combine(scope.Root, "legacy_home");
                Directory.CreateDirectory(legacyHomeDir);
                Environment.SetEnvironmentVariable(CosmosPathResolver.CosmosHomeEnvVar, null);
                Environment.SetEnvironmentVariable(CosmosPathResolver.LegacySpaceHomeEnvVar, legacyHomeDir);
                StringWriter envNoteWriter = new StringWriter();
                string resolvedLegacyHome;
                using (CosmosDeprecation.BeginScope(envNoteWriter))
                {
                    resolvedLegacyHome = CosmosPathResolver.GetCosmosHome();
                }
                Assert.Equal(Path.GetFullPath(legacyHomeDir), resolvedLegacyHome, "ERA_SPACE_HOME fallback resolves when ERA_COSMOS_HOME unset");
                Assert.Contains("note: 'ERA_SPACE_HOME' is now 'ERA_COSMOS_HOME'", NormalizeLines(envNoteWriter.ToString()), "ERA_SPACE_HOME note");

                // When ERA_COSMOS_HOME is set, it takes precedence over ERA_SPACE_HOME with no note
                Environment.SetEnvironmentVariable(CosmosPathResolver.CosmosHomeEnvVar, scope.CosmosHome);
                StringWriter envNewWriter = new StringWriter();
                string resolvedNewHome;
                using (CosmosDeprecation.BeginScope(envNewWriter))
                {
                    resolvedNewHome = CosmosPathResolver.GetCosmosHome();
                }
                Assert.Equal(Path.GetFullPath(scope.CosmosHome), resolvedNewHome, "ERA_COSMOS_HOME overrides ERA_SPACE_HOME");
                Assert.Equal(string.Empty, NormalizeLines(envNewWriter.ToString()), "No note when ERA_COSMOS_HOME is set");
                Environment.SetEnvironmentVariable(CosmosPathResolver.LegacySpaceHomeEnvVar, null);

                // 7. Legacy --allow-spaces CLI flag still works and prints note
                int loadEchoForFlag = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "--from", echoSourceDir);
                Assert.Equal(0, loadEchoForFlag, "load echo for --allow-spaces test failed: " + stderr);
                string flagSrcPath = scope.WriteProjectFile("flag_check.era", "use EchoSpace\nprint EchoSpace.isAvailable();\n");
                ToolResult legacyFlagRes = TestToolRunner.RunTool(
                    "era",
                    scope.ProjectDir,
                    "run", "--allow-spaces=num.numpy", flagSrcPath);
                Assert.Equal(0, legacyFlagRes.ExitCode, "era run --allow-spaces failed: " + legacyFlagRes.StdErr);
                Assert.Equal("false\n", NormalizeLines(legacyFlagRes.StdOut), "--allow-spaces blocks space.echo");
                Assert.Contains("note: '--allow-spaces' is now '--allow-nebulae'", NormalizeLines(legacyFlagRes.StdErr), "--allow-spaces prints deprecation note");

                // 8. Legacy _space_* intrinsic names still compile and run
                string legacyIntrinsicSrc =
                    "bool avail = _space_available(\"space.echo\");\n" +
                    "long h = _space_open(\"space.echo\", \"{}\");\n" +
                    "String res = _space_call(h, \"echo\", \"{\\\"ok\\\":true}\");\n" +
                    "_space_close(h);\n" +
                    "print avail, res;\n";
                ErabModule legacyIntMod;
                string legacyIntOut = CompileRoundTripAndRun(
                    legacyIntrinsicSrc,
                    scope.WriteProjectFile("legacy_intrinsics.era", legacyIntrinsicSrc),
                    null,
                    out legacyIntMod);
                Assert.Equal("true {\"ok\":true}\n", legacyIntOut, "Legacy _space_* intrinsics still compile and run");
            }
        }

        [Test]
        public void Cosmos_Migrate_RenamesFiles_RewritesKeys_And_RefusesOverwrite()
        {
            using (TempScope scope = new TempScope("migrate"))
            {
                string migDir = Path.Combine(scope.Root, "old_project");
                string oldIdxDir = Path.Combine(Path.Combine(migDir, ".era"), "space");
                string pkgDir = Path.Combine(Path.Combine(migDir, "packages"), "acme.demo");
                Directory.CreateDirectory(oldIdxDir);
                Directory.CreateDirectory(pkgDir);

                File.WriteAllText(
                    Path.Combine(migDir, "era.space.json"),
                    "{\n  \"schemaVersion\": 1,\n  \"name\": \"old-proj\",\n  \"spaces\": { \"space.echo\": \"*\" }\n}\n",
                    Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(migDir, "era.space.lock"),
                    "{\n  \"lockfileVersion\": 1,\n  \"abiVersion\": \"space-abi-1\",\n  \"spaces\": [\n" +
                    "    { \"id\": \"space.echo\", \"version\": \"1.0.0\", \"abiVersion\": \"space-abi-1\" }\n" +
                    "  ]\n}\n",
                    Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(oldIdxDir, "index.json"),
                    "{\n  \"indexVersion\": 1,\n  \"abiVersion\": \"space-abi-1\",\n  \"spaces\": [\n" +
                    "    { \"id\": \"space.echo\", \"version\": \"1.0.0\", \"path\": \"/tmp/echo\", \"adapter\": \"inproc_reference\", \"exports\": { \"EchoSpace\": \"facades/echo.era\" } }\n" +
                    "  ]\n}\n",
                    Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(pkgDir, "space.json"),
                    "{\n" +
                    "  \"schemaVersion\": 1,\n" +
                    "  \"id\": \"acme.demo\",\n" +
                    "  \"version\": \"1.0.0\",\n" +
                    "  \"abiVersion\": \"space-abi-1\",\n" +
                    "  \"adapter\": { \"kind\": \"inproc_reference\", \"protocol\": \"space-abi-1\" },\n" +
                    "  \"exports\": { \"AcmeDemo\": \"facades/demo.era\" }\n" +
                    "}\n",
                    Utf8NoBom);

                string stdout;
                string stderr;

                // 1. --dry-run reports planned changes without touching disk
                int dryCode = RunCosmosCli(migDir, out stdout, out stderr, "cosmos", "migrate", "--dry-run");
                Assert.Equal(0, dryCode, "migrate --dry-run failed: " + stderr);
                Assert.Contains("Would migrate", stdout, "dry-run output mentions Would migrate");
                Assert.True(File.Exists(Path.Combine(migDir, "era.space.json")), "dry-run must preserve era.space.json");
                Assert.False(File.Exists(CosmosPathResolver.GetProjectManifestPath(migDir)), "dry-run must not create .space/cosmos/cosmos.json");

                // 2. Full migration moves files into .space/cosmos/ and rewrites keys
                int migCode = RunCosmosCli(migDir, out stdout, out stderr, "cosmos", "migrate");
                Assert.Equal(0, migCode, "era cosmos migrate failed: " + stderr);

                Assert.False(File.Exists(Path.Combine(migDir, "era.space.json")), "era.space.json removed");
                Assert.False(File.Exists(Path.Combine(migDir, "era.space.lock")), "era.space.lock removed");
                Assert.False(File.Exists(Path.Combine(oldIdxDir, "index.json")), ".era/space/index.json removed");
                Assert.False(Directory.Exists(Path.Combine(migDir, ".era")), "empty .era directory removed");
                Assert.False(File.Exists(Path.Combine(pkgDir, "space.json")), "space.json removed");

                string newProjPath = CosmosPathResolver.GetProjectManifestPath(migDir);
                string newLockPath = CosmosPathResolver.GetLockfilePath(migDir);
                string newIdxPath = CosmosPathResolver.GetProjectIndexPath(migDir);
                string newPkgPath = Path.Combine(pkgDir, "nebula.json");

                Assert.True(File.Exists(newProjPath), ".space/cosmos/cosmos.json created");
                Assert.True(File.Exists(newLockPath), ".space/cosmos/cosmos.lock created");
                Assert.True(File.Exists(newIdxPath), ".space/cosmos/index.json created");
                Assert.True(File.Exists(newPkgPath), "nebula.json created");

                NebulaJsonObject projJson = NebulaJson.ReadObjectFile(newProjPath);
                Assert.True(projJson.ContainsKey("nebulae"), "cosmos.json has 'nebulae'");
                Assert.False(projJson.ContainsKey("spaces"), "cosmos.json removed 'spaces'");

                NebulaJsonObject lockJson = NebulaJson.ReadObjectFile(newLockPath);
                Assert.Equal("nebula-abi-1", lockJson.GetString("abiVersion"), "lockfile abiVersion rewritten");
                Assert.True(lockJson.ContainsKey("nebulae"), "lockfile has 'nebulae'");
                Assert.False(lockJson.ContainsKey("spaces"), "lockfile removed 'spaces'");

                NebulaJsonObject idxJson = NebulaJson.ReadObjectFile(newIdxPath);
                Assert.Equal("nebula-abi-1", idxJson.GetString("abiVersion"), "index abiVersion rewritten");
                List<object> idxArr = idxJson.GetArray("nebulae");
                Assert.True(idxArr != null && idxArr.Count == 1, "index has nebulae array");
                NebulaJsonObject idxEntryObj = idxArr[0] as NebulaJsonObject;
                Assert.True(idxEntryObj != null && idxEntryObj.ContainsKey("stars"), "index entry has 'stars'");
                Assert.False(idxEntryObj.ContainsKey("exports"), "index entry removed 'exports'");

                NebulaJsonObject pkgJson = NebulaJson.ReadObjectFile(newPkgPath);
                Assert.Equal("nebula-abi-1", pkgJson.GetString("abiVersion"), "nebula.json abiVersion rewritten");
                Assert.True(pkgJson.ContainsKey("stars"), "nebula.json has 'stars'");
                Assert.False(pkgJson.ContainsKey("exports"), "nebula.json removed 'exports'");
                Assert.Equal("nebula-abi-1", pkgJson.GetObject("adapter").GetString("protocol"), "adapter protocol rewritten");

                // 3. Re-running migrate on already-migrated project is a clean no-op
                int noopCode = RunCosmosCli(migDir, out stdout, out stderr, "cosmos", "migrate");
                Assert.Equal(0, noopCode, "second migrate should exit 0");
                Assert.Contains("Nothing to migrate", stdout, "already-migrated message");

                // 4. Refuse-to-overwrite case: existing destination file blocks migration atomically
                string conflictDir = Path.Combine(scope.Root, "conflict_project");
                Directory.CreateDirectory(conflictDir);
                string existingContent = "{\n  \"schemaVersion\": 1,\n  \"name\": \"keep-me\",\n  \"nebulae\": {}\n}\n";
                File.WriteAllText(
                    Path.Combine(conflictDir, "era.space.json"),
                    "{\n  \"schemaVersion\": 1,\n  \"name\": \"old-one\",\n  \"spaces\": { \"space.echo\": \"*\" }\n}\n",
                    Utf8NoBom);
                File.WriteAllText(Path.Combine(conflictDir, "era.cosmos.json"), existingContent, Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(conflictDir, "space.json"),
                    "{\n  \"schemaVersion\": 1,\n  \"id\": \"acme.c\",\n  \"version\": \"1.0.0\",\n  \"abiVersion\": \"space-abi-1\",\n  \"adapter\": { \"kind\": \"inproc_reference\" },\n  \"exports\": {}\n}\n",
                    Utf8NoBom);

                int conflictCode = RunCosmosCli(conflictDir, out stdout, out stderr, "cosmos", "migrate");
                Assert.Equal(1, conflictCode, "migrate must refuse to overwrite existing file and exit 1");
                Assert.Contains("Refusing to overwrite", stderr, "Error explains refuse-to-overwrite");
                Assert.Contains("era.cosmos.json", stderr, "Error names conflicting destination file");
                Assert.Equal(existingContent, File.ReadAllText(Path.Combine(conflictDir, "era.cosmos.json"), Utf8NoBom), "Existing era.cosmos.json must be untouched");
                Assert.True(File.Exists(Path.Combine(conflictDir, "era.space.json")), "Source era.space.json must be untouched");
                Assert.False(File.Exists(Path.Combine(conflictDir, "nebula.json")), "Unrelated space.json must not be migrated when conflict aborts");
            }
        }

        [Test]
        public void Cosmos_NebulaError_And_SpaceError_Compatibility()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "space.echo");

            using (TempScope scope = new TempScope("error_compat"))
            {
                string stdout;
                string stderr;
                int loadCode = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "--from", echoSourceDir);
                Assert.Equal(0, loadCode, "load echo failed: " + stderr);

                string src =
                    "use EchoSpace\n" +
                    "use Errors\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        try {\n" +
                    "            throw new NebulaError(\"thrown-nebula\");\n" +
                    "        } catch SpaceError as e1 {\n" +
                    "            print \"c1:\", e1.getKind(), e1.getMessage();\n" +
                    "        }\n" +
                    "        try {\n" +
                    "            throw new SpaceError(\"thrown-space\");\n" +
                    "        } catch NebulaError as e2 {\n" +
                    "            print \"c2:\", e2.getKind(), e2.getMessage();\n" +
                    "        }\n" +
                    "        EchoSpace sp = new EchoSpace();\n" +
                    "        try {\n" +
                    "            sp.triggerFail(\"bridge-fail-1\");\n" +
                    "        } catch SpaceError as e3 {\n" +
                    "            print \"c3:\", e3.getKind(), e3.getMessage();\n" +
                    "        }\n" +
                    "        try {\n" +
                    "            sp.triggerFail(\"bridge-fail-2\");\n" +
                    "        } catch NebulaError as e4 {\n" +
                    "            print \"c4:\", e4.getKind(), e4.getMessage();\n" +
                    "        }\n" +
                    "        sp.close();\n" +
                    "        try {\n" +
                    "            sp.echo(\"{\\\"a\\\":1}\");\n" +
                    "        } catch SpaceError as e5 {\n" +
                    "            print \"c5:\", e5.getKind();\n" +
                    "        }\n" +
                    "    }\n" +
                    "}\n";

                string path = scope.WriteProjectFile("error_compat.era", src);
                ErabModule mod;
                string output = CompileRoundTripAndRun(src, path, null, out mod);

                Assert.Equal(
                    "c1: NebulaError thrown-nebula\n" +
                    "c2: SpaceError thrown-space\n" +
                    "c3: NebulaError bridge-fail-1\n" +
                    "c4: NebulaError bridge-fail-2\n" +
                    "c5: NebulaError\n",
                    output,
                    "NebulaError and SpaceError must catch each other cleanly");
            }
        }

        [Test]
        public void Cosmos_OldErab_Syscalls79To84_And_LegacySpaceError_KeepRunning()
        {
            // Construct a raw .erab v1.5 module simulating a pre-rename binary:
            // - Invokes raw numeric syscall IDs 79, 80, 81, 82, 83, 84 directly
            // - Declares ONLY SpaceError (typeId 0) with NO NebulaError in the type table
            // - Catches a bridge failure using CatchTypeId = 0 (SpaceError)
            ErabModule mod = new ErabModule();
            mod.MajorVersion = 1;
            mod.MinorVersion = ErabModule.V15MinorVersion;

            ErabTypeDesc spaceErrType = new ErabTypeDesc(mod.InternSymbol("SpaceError"));
            spaceErrType.Fields.Add(new ErabFieldDesc(mod.InternSymbol("message"), ErabValueKind.ObjectRef));
            spaceErrType.Fields.Add(new ErabFieldDesc(mod.InternSymbol("kind"), ErabValueKind.ObjectRef));
            spaceErrType.Fields.Add(new ErabFieldDesc(mod.InternSymbol("stackTrace"), ErabValueKind.ObjectRef));
            mod.Types.Add(spaceErrType);

            ushort kEchoId = mod.AddStringConstant("space.echo");
            ushort kEmptyObj = mod.AddStringConstant("{}");
            ushort kEchoOp = mod.AddStringConstant("echo");
            ushort kEchoArg = mod.AddStringConstant("{\"v\":42}");
            ushort kScaleOp = mod.AddStringConstant("scale");
            ushort kScaleMeta = mod.AddStringConstant("{\"scale\":2}");
            ushort kFailOp = mod.AddStringConstant("fail");
            ushort kFailArg = mod.AddStringConstant("{\"message\":\"legacy-erab-trap\"}");
            ushort kNum3 = mod.AddNumberConstant(3.0);
            ushort kNum0 = mod.AddNumberConstant(0.0);

            List<Instruction> code = mod.Instructions;
            // 0..2: syscall 84 (NebulaAvailable)
            code.Add(new Instruction(Opcode.LOADS, 1, kEchoId));
            code.Add(new Instruction(Opcode.SYSCALL, 1, 0, 84, 1));
            code.Add(new Instruction(Opcode.PRINT_BOOL, 0));
            // 3..4: syscall 83 (NebulaInfo)
            code.Add(new Instruction(Opcode.SYSCALL, 1, 2, 83, 1));
            code.Add(new Instruction(Opcode.PRINT_STR, 2));
            // 5..6: syscall 79 (NebulaOpen) -> r3 = handle
            code.Add(new Instruction(Opcode.LOADS, 2, kEmptyObj));
            code.Add(new Instruction(Opcode.SYSCALL, 2, 3, 79, 1));
            // 7..10: syscall 80 (NebulaCall "echo")
            code.Add(new Instruction(Opcode.LOADS, 4, kEchoOp));
            code.Add(new Instruction(Opcode.LOADS, 5, kEchoArg));
            code.Add(new Instruction(Opcode.SYSCALL, 3, 6, 80, 3));
            code.Add(new Instruction(Opcode.PRINT_STR, 6));
            // 11..19: syscall 81 (NebulaCallBin "scale")
            code.Add(new Instruction(Opcode.LOADS, 4, kScaleOp));
            code.Add(new Instruction(Opcode.NEWLIST, (byte)ErabValueKind.Number, 5, 0, 0));
            code.Add(new Instruction(Opcode.LOADK, 7, kNum3));
            code.Add(new Instruction(Opcode.LISTADD, (byte)ErabValueKind.Number, 5, 7, 0));
            code.Add(new Instruction(Opcode.LOADS, 6, kScaleMeta));
            code.Add(new Instruction(Opcode.SYSCALL, 4, 8, 81, 3));
            code.Add(new Instruction(Opcode.LOADK, 9, kNum0));
            code.Add(new Instruction(Opcode.LISTGET, (byte)ErabValueKind.Number, 10, 8, 9));
            code.Add(new Instruction(Opcode.PRINT, 10));
            // 20..23: try block triggering bridge fail via syscall 80, caught by legacy SpaceError (typeId=0)
            code.Add(new Instruction(Opcode.LOADS, 4, kFailOp));
            code.Add(new Instruction(Opcode.LOADS, 5, kFailArg));
            code.Add(new Instruction(Opcode.SYSCALL, 3, 6, 80, 3));
            code.Add(new Instruction(Opcode.JMP, 0, 29, 0));
            // 24..28: catch SpaceError as r11
            code.Add(new Instruction(Opcode.GETFIELD, (byte)ErabValueKind.ObjectRef, 12, 11, 1));
            code.Add(new Instruction(Opcode.PRINT_STR, 12));
            code.Add(new Instruction(Opcode.GETFIELD, (byte)ErabValueKind.ObjectRef, 13, 11, 0));
            code.Add(new Instruction(Opcode.PRINT_STR, 13));
            code.Add(new Instruction(Opcode.NOP));
            // 29..30: syscall 82 (NebulaClose) + RET
            code.Add(new Instruction(Opcode.SYSCALL, 1, 0, 82, 3));
            code.Add(new Instruction(Opcode.RET));

            uint entrySym = mod.InternSymbol("legacy_main");
            mod.Functions.Add(new FunctionEntry(entrySym, 0, ReturnKind.Void, 16, 0, (uint)code.Count));
            mod.EntryFuncIndex = 0;
            mod.ExceptionHandlers.Add(new ErabExceptionHandler(0, 20, 24, 24, 0, 11));

            byte[] serialized = ErabWriter.Serialize(mod);
            ErabModule reloaded = ErabReader.Deserialize(serialized);
            ErabValidator.Validate(reloaded);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(reloaded, sw);
            vm.Execute();

            string output = NormalizeLines(sw.ToString());
            Assert.Contains("true\n", output, "Raw syscall 84 (NebulaAvailable) returned true");
            Assert.Contains("\"id\":\"space.echo\"", output, "Raw syscall 83 (NebulaInfo) returned JSON");
            Assert.Contains("{\"v\":42}\n", output, "Raw syscalls 79+80 (NebulaOpen+NebulaCall) succeeded");
            Assert.Contains("6\n", output, "Raw syscall 81 (NebulaCallBin) scaled 3.0 * 2 = 6");
            Assert.Contains("SpaceError\nlegacy-erab-trap\n", output, "Pre-rename .erab without NebulaError caught bridge error as SpaceError");
        }

        [Test]
        public void Cosmos_SpaceCosmosLayout_FirstLoad_Reuse_And_Unload_CleanRoot()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "space.echo");
            string numpySourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "num.numpy");

            using (TempScope scope = new TempScope("space_cosmos_layout"))
            {
                string stdout;
                string stderr;

                // 1. First load creates .space/cosmos/ with zero loose root clutter and zero deprecation notes
                int loadEcho = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "echo", "to", "space", "--from", echoSourceDir);
                Assert.Equal(0, loadEcho, "era load echo to space failed: " + stderr);
                Assert.Equal(string.Empty, stderr, "era load echo to space should produce clean stderr");

                string cosmosJson = CosmosPathResolver.GetProjectManifestPath(scope.ProjectDir);
                string cosmosLock = CosmosPathResolver.GetLockfilePath(scope.ProjectDir);
                string cosmosIndex = CosmosPathResolver.GetProjectIndexPath(scope.ProjectDir);
                string echoMirror = CosmosPathResolver.GetProjectNebulaInstallDirectory(scope.ProjectDir, "space.echo", "1.0.0");

                Assert.True(File.Exists(cosmosJson), ".space/cosmos/cosmos.json created");
                Assert.True(File.Exists(cosmosLock), ".space/cosmos/cosmos.lock created");
                Assert.True(File.Exists(cosmosIndex), ".space/cosmos/index.json created");
                Assert.True(File.Exists(Path.Combine(echoMirror, NebulaManifest.FileName)), "echo nebula.json mirrored");
                Assert.True(File.Exists(Path.Combine(Path.Combine(echoMirror, "facades"), "echo.era")), "echo facade mirrored");

                Assert.False(File.Exists(Path.Combine(scope.ProjectDir, "era.cosmos.json")), "no loose era.cosmos.json at project root");
                Assert.False(File.Exists(Path.Combine(scope.ProjectDir, "era.cosmos.lock")), "no loose era.cosmos.lock at project root");
                Assert.False(Directory.Exists(Path.Combine(scope.ProjectDir, ".era")), "no loose .era directory at project root");

                // 2. Second load reuses .space/cosmos/ and populates num.numpy
                int loadNumpy = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "numpy", "to", "space", "--from", numpySourceDir);
                Assert.Equal(0, loadNumpy, "era load numpy to space failed: " + stderr);
                Assert.Equal(string.Empty, stderr, "era load numpy to space should produce clean stderr");

                string numpyMirror = CosmosPathResolver.GetProjectNebulaInstallDirectory(scope.ProjectDir, "num.numpy", "1.0.0");
                Assert.True(File.Exists(Path.Combine(numpyMirror, NebulaManifest.FileName)), "numpy nebula.json mirrored");
                Assert.False(File.Exists(Path.Combine(scope.ProjectDir, "era.cosmos.json")), "still no loose era.cosmos.json after second load");
                Assert.False(File.Exists(Path.Combine(scope.ProjectDir, "era.cosmos.lock")), "still no loose era.cosmos.lock after second load");
                Assert.False(Directory.Exists(Path.Combine(scope.ProjectDir, ".era")), "still no loose .era directory after second load");

                // 3. Index entry Path MUST continue pointing to global store (for native FFI SHA-256 tamper checks)
                CosmosProjectIndex idx = CosmosManager.LoadProjectIndex(scope.ProjectDir);
                CosmosIndexEntry numpyIdxEntry;
                Assert.True(idx.TryFindNebula("numpy", out numpyIdxEntry), "numpy entry present in index.json");
                string expectedStorePath = CosmosPathResolver.GetInstallDirectory(scope.CosmosHome, "num.numpy", "1.0.0");
                Assert.Equal(Path.GetFullPath(expectedStorePath), Path.GetFullPath(numpyIdxEntry.Path), "index Path must point at global store");

                // 4. Package with native/ skips copying native binaries into .space/cosmos/nebulae/
                string pkgRoot = Path.Combine(scope.Root, "native_pkg_src");
                string nativePkgDir = CreateNebulaPackageDir(pkgRoot, "nebula.natcheck", "natcheck", "NatCheckStar", "natcheck.era", false);
                string nativeSub = Path.Combine(nativePkgDir, "native");
                Directory.CreateDirectory(nativeSub);
                File.WriteAllBytes(Path.Combine(nativeSub, "libdummy.so"), new byte[] { 1, 2, 3, 4 });

                int loadNative = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "nebula.natcheck", "to", "space", "--from", nativePkgDir);
                Assert.Equal(0, loadNative, "load nebula.natcheck failed: " + stderr);
                string natMirror = CosmosPathResolver.GetProjectNebulaInstallDirectory(scope.ProjectDir, "nebula.natcheck", "1.0.0");
                Assert.True(File.Exists(Path.Combine(natMirror, NebulaManifest.FileName)), "natcheck nebula.json mirrored");
                Assert.False(Directory.Exists(Path.Combine(natMirror, "native")), "native/ directory must not be mirrored into .space/cosmos/nebulae/");
                Assert.True(
                    File.Exists(Path.Combine(Path.Combine(CosmosPathResolver.GetInstallDirectory(scope.CosmosHome, "nebula.natcheck", "1.0.0"), "native"), "libdummy.so")),
                    "native/ binary remains in global store");

                // 5. Unload echo from space cleans up .space/cosmos/nebulae/space.echo while keeping num.numpy
                int unloadEcho = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "unload", "echo", "from", "space");
                Assert.Equal(0, unloadEcho, "era unload echo from space failed: " + stderr);
                Assert.Equal(string.Empty, stderr, "era unload echo from space should produce clean stderr");
                Assert.False(
                    Directory.Exists(Path.Combine(CosmosPathResolver.GetProjectNebulaeDirectory(scope.ProjectDir), "space.echo")),
                    ".space/cosmos/nebulae/space.echo deleted on unload");
                Assert.True(File.Exists(Path.Combine(numpyMirror, NebulaManifest.FileName)), "num.numpy mirror preserved after unloading echo");
            }
        }

        [Test]
        public void Cosmos_LegacyRootEraCosmos_Resolves_And_Migrates_ToSpaceCosmos()
        {
            string repoRoot = TestToolRunner.FindRepoRoot();
            string echoSourceDir = Path.Combine(Path.Combine(repoRoot, "nebulae"), "space.echo");

            using (TempScope scope = new TempScope("prev_root_migrate"))
            {
                string stdout;
                string stderr;

                // Seed the global store by loading echo in a separate helper project
                string seedProj = Path.Combine(scope.Root, "seed");
                Directory.CreateDirectory(seedProj);
                int seedLoad = RunCosmosCli(seedProj, out stdout, out stderr, "load", "echo", "--from", echoSourceDir);
                Assert.Equal(0, seedLoad, "seed load echo failed: " + stderr);

                string echoStoreDir = CosmosPathResolver.GetInstallDirectory(scope.CosmosHome, "space.echo", "1.0.0");
                string echoSha = CosmosManager.ComputeDirectorySha256(echoStoreDir);

                // Create a project using the previous root era.cosmos.json / era.cosmos.lock / .era/cosmos/index.json layout
                string oldProj = Path.Combine(scope.Root, "prev_root_proj");
                string oldIdxDir = Path.Combine(Path.Combine(oldProj, ".era"), "cosmos");
                Directory.CreateDirectory(oldIdxDir);

                File.WriteAllText(
                    Path.Combine(oldProj, "era.cosmos.json"),
                    "{\n  \"schemaVersion\": 1,\n  \"name\": \"prev-root\",\n  \"nebulae\": { \"space.echo\": \"*\" }\n}\n",
                    Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(oldProj, "era.cosmos.lock"),
                    "{\n  \"lockfileVersion\": 1,\n  \"abiVersion\": \"nebula-abi-1\",\n  \"nebulae\": [\n" +
                    "    { \"id\": \"space.echo\", \"version\": \"1.0.0\", \"requested\": \"*\", \"source\": \"local\", \"sha256\": \"" + echoSha + "\", \"adapter\": \"inproc_reference\", \"abiVersion\": \"nebula-abi-1\", \"experimental\": false, \"direct\": true, \"dependencies\": [] }\n" +
                    "  ]\n}\n",
                    Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(oldIdxDir, "index.json"),
                    "{\n  \"indexVersion\": 1,\n  \"abiVersion\": \"nebula-abi-1\",\n  \"nebulae\": [\n" +
                    "    { \"id\": \"space.echo\", \"version\": \"1.0.0\", \"path\": \"" + NebulaJson.Escape(echoStoreDir) + "\", \"adapter\": \"inproc_reference\", \"experimental\": false, \"aliases\": [\"echo\"], \"stars\": { \"EchoSpace\": \"facades/echo.era\" } }\n" +
                    "  ]\n}\n",
                    Utf8NoBom);

                Assert.False(CosmosPathResolver.UsesSpaceCosmosLayout(oldProj), "Previous root project should keep old layout until migrated");
                Assert.Equal(
                    Path.Combine(oldProj, "era.cosmos.json"),
                    CosmosPathResolver.ResolveProjectManifestPath(oldProj),
                    "ResolveProjectManifestPath falls back to root era.cosmos.json");

                int docBefore = RunCosmosCli(oldProj, out stdout, out stderr, "cosmos", "doctor");
                Assert.Equal(0, docBefore, "doctor should pass on previous root layout: " + stderr + "\n" + stdout);

                // Migrate previous root layout into .space/cosmos/
                int migCode = RunCosmosCli(oldProj, out stdout, out stderr, "cosmos", "migrate");
                Assert.Equal(0, migCode, "migrate on previous root project failed: " + stderr);

                Assert.False(File.Exists(Path.Combine(oldProj, "era.cosmos.json")), "root era.cosmos.json moved");
                Assert.False(File.Exists(Path.Combine(oldProj, "era.cosmos.lock")), "root era.cosmos.lock moved");
                Assert.False(Directory.Exists(Path.Combine(oldProj, ".era")), "empty .era directory removed");

                Assert.True(File.Exists(CosmosPathResolver.GetProjectManifestPath(oldProj)), ".space/cosmos/cosmos.json created");
                Assert.True(File.Exists(CosmosPathResolver.GetLockfilePath(oldProj)), ".space/cosmos/cosmos.lock created");
                Assert.True(File.Exists(CosmosPathResolver.GetProjectIndexPath(oldProj)), ".space/cosmos/index.json created");
                Assert.True(CosmosPathResolver.UsesSpaceCosmosLayout(oldProj), "Migrated project now uses .space/cosmos/ layout");

                int docAfter = RunCosmosCli(oldProj, out stdout, out stderr, "cosmos", "doctor");
                Assert.Equal(0, docAfter, "doctor should pass after migrate: " + stderr + "\n" + stdout);

                // Refuse-to-overwrite when .space/cosmos/cosmos.json already exists
                string conflictProj = Path.Combine(scope.Root, "space_conflict_proj");
                Directory.CreateDirectory(conflictProj);
                string keepContent = "{\n  \"schemaVersion\": 1,\n  \"name\": \"keep-space\",\n  \"nebulae\": {}\n}\n";
                NebulaJson.WriteTextAtomic(CosmosPathResolver.GetProjectManifestPath(conflictProj), keepContent);
                File.WriteAllText(
                    Path.Combine(conflictProj, "era.cosmos.json"),
                    "{\n  \"schemaVersion\": 1,\n  \"name\": \"root-old\",\n  \"nebulae\": {}\n}\n",
                    Utf8NoBom);

                int conflictCode = RunCosmosCli(conflictProj, out stdout, out stderr, "cosmos", "migrate");
                Assert.Equal(1, conflictCode, "migrate must refuse to overwrite existing .space/cosmos/cosmos.json");
                Assert.Contains("Refusing to overwrite", stderr, "Refuse-to-overwrite diagnostic");
                Assert.Equal(keepContent, File.ReadAllText(CosmosPathResolver.GetProjectManifestPath(conflictProj), Utf8NoBom), "Existing .space/cosmos/cosmos.json untouched");
            }
        }

        [Test]
        public void ProjectAlias_LoadUseSyncAndUnloadAcrossNestedSourceFiles()
        {
            using (var scope = new TempScope("import_alias"))
            {
                string dir = scope.ProjectDir;
                string stdout, stderr;
                ToolResult load = TestToolRunner.RunTool("era", dir, "load", "pandas", "as", "pd", "--offline");
                Assert.Equal(0, load.ExitCode, load.StdErr);
                Assert.Contains("use pd", load.StdOut, load.StdOut);
                Assert.Equal(0, RunCosmosCli(dir, out stdout, out stderr,
                    "load", "data.pandas@1.0.0", "as", "sales", "to", "space", "--offline", "--json"), stderr);
                Assert.Contains("\"projectAlias\"", stdout, stdout);
                Assert.Equal(0, RunCosmosCli(dir, out stdout, out stderr, "load", "router", "as", "api", "--offline"), stderr);
                string manifestPath = CosmosPathResolver.GetProjectManifestPath(dir);
                string indexPath = CosmosPathResolver.GetProjectIndexPath(dir);
                CosmosProjectManifest manifest = CosmosProjectManifest.Load(manifestPath);
                Assert.Equal("data.pandas", manifest.Aliases["pd"], "Built-in alias explicitly requested");
                Assert.Equal("data.pandas", manifest.Aliases["sales"], "Custom alias");
                Assert.Equal("web.router", manifest.Aliases["api"], "Router alias");
                string source = scope.WriteProjectFile("src/report.era",
                    "use pd\nuse sales\nuse Pandas\nuse api\nuse Router\n" +
                    "function main {\n" +
                    "    print Pandas.parseCsvRows(\"name\\nERA\").size;\n" +
                    "    RouterApp app = Router.app(\"Demo\", \"1\");\n" +
                    "    app.getFn(\"/ping\", (req) => Router.okJson(\"{}\"));\n" +
                    "    print app.dispatch(\"GET\", \"/ping\", \"\").status();\n" +
                    "}\n");
                foreach (bool frozen in new bool[] { true, false })
                {
                    File.Delete(indexPath);
                    string[] args = frozen ? new string[] { "cosmos", "sync", "--frozen", "--offline" }
                                           : new string[] { "cosmos", "sync", "--offline" };
                    Assert.Equal(0, RunCosmosCli(dir, out stdout, out stderr, args), stderr);
                    Assert.Equal("data.pandas", CosmosProjectIndex.Load(indexPath).ProjectAliases["sales"], "Rebuilt index");
                    ToolResult run = TestToolRunner.RunTool("era", Path.GetDirectoryName(source), "run", "report.era");
                    Assert.Equal(0, run.ExitCode, run.StdErr);
                    Assert.Equal("2\n200\n", NormalizeLines(run.StdOut), run.StdOut);
                }
                string other = Directory.CreateDirectory(Path.Combine(scope.Root, "other")).FullName;
                Assert.Equal(0, RunCosmosCli(other, out stdout, out stderr, "load", "pandas", "--offline"), stderr);
                CosmosIndexEntry found;
                Assert.False(CosmosProjectIndex.LoadForProject(other).TryFindNebula("sales", out found), "No cross-project leak");
                Assert.Equal(0, RunCosmosCli(dir, out stdout, out stderr, "unload", "sales"), stderr);
                Assert.Equal(1, CosmosProjectManifest.Load(manifestPath).Aliases.Count, "Only api survives");
                Assert.False(CosmosProjectIndex.Load(indexPath).TryFindNebula("sales", out found), "Alias removed");
                Assert.True(CosmosProjectIndex.Load(indexPath).TryFindNebula("api", out found), "Unrelated alias intact");
            }
        }

        [Test]
        public void ProjectAlias_RejectsShadowingAndInvalidSyntaxWithoutChangingProject()
        {
            using (var scope = new TempScope("alias_conflicts"))
            {
                string dir = scope.ProjectDir;
                string stdout, stderr;
                Assert.Equal(0, RunCosmosCli(dir, out stdout, out stderr, "load", "pandas", "as", "sales", "--offline"), stderr);
                string[] files = { CosmosPathResolver.GetProjectManifestPath(dir), CosmosPathResolver.GetLockfilePath(dir),
                    CosmosPathResolver.GetProjectIndexPath(dir) };
                string[] before = Array.ConvertAll<string, string>(files, File.ReadAllText);
                foreach (string args in new string[] {
                    "load router as SALES", "load pandas as System", "load pandas as np", "load pandas as 42",
                    "load pandas as bad-name", "load pandas as use", "load pandas as", "load pandas as one two",
                    "load pandas,router as both", "load router as api --global", "load pandas as tables --frozen"
                })
                {
                    int rc = RunCosmosCli(dir, out stdout, out stderr, (args + " --offline").Split(' '));
                    Assert.True(rc != 0 && stderr.Length > 0, "Expected rejection of " + args);
                }
                Assert.Equal(0, RunCosmosCli(dir, out stdout, out stderr, "load", "router", "as", "api", "--dry-run", "--offline"), stderr);
                for (int i = 0; i < files.Length; i++)
                    Assert.Equal(before[i], File.ReadAllText(files[i]), "Unchanged " + files[i]);
            }
        }

        [Test]
        public void Catalog_AllManifestAliasesResolveAndLoadOffline()
        {
            string root = Path.Combine(TestToolRunner.FindRepoRoot(), "nebulae");
            int count = 0;
            foreach (string dir in Directory.GetDirectories(root))
            {
                if (!File.Exists(Path.Combine(dir, "nebula.json"))) continue;
                NebulaManifest manifest = NebulaManifest.LoadFromDirectory(dir);
                NebulaCatalogEntry entry = NebulaCatalog.Find(manifest.Id);
                Assert.NotNull(entry, manifest.Id);
                Assert.False(entry.Planned, manifest.Id);
                Assert.Equal(manifest.Aliases[0], entry.PreferredAlias, manifest.Id);
                Assert.Equal(manifest.Experimental, entry.Experimental, manifest.Id);
                Assert.Equal(manifest.Adapter.Kind, entry.DefaultAdapterKind, manifest.Id);
                Assert.Equal(manifest.Aliases.Count, entry.Aliases.Length, manifest.Id);
                Assert.Equal(manifest.Stars.Count, entry.Stars.Length, manifest.Id);
                foreach (string alias in manifest.Aliases)
                    Assert.True(NebulaCatalog.Find(alias) == entry, "Alias " + alias);
                foreach (string star in manifest.Stars.Keys)
                    Assert.True(NebulaCatalog.Find(star) == entry, "Star " + star);
                using (var scope = new TempScope("aliases"))
                {
                    string stdout, stderr;
                    int rc = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", entry.PreferredAlias, "--offline");
                    Assert.Equal(0, rc, manifest.Id + ": " + stderr);
                    Assert.Contains("Loaded " + manifest.Id + "@" + manifest.Version, stdout, stdout);
                    rc = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "sync", "--offline", "--frozen");
                    Assert.Equal(0, rc, manifest.Id + ": " + stderr);
                }
                count++;
            }
            int available = 0;
            foreach (NebulaCatalogEntry entry in NebulaCatalog.Entries)
                if (!entry.Planned) available++;
            Assert.Equal(count, available, "Catalog and local manifest counts");
        }

        [Test]
        public void Catalog_InstalledAliasesExposeTheirStarsToRealPrograms()
        {
            using (var scope = new TempScope("import"))
            {
                ToolResult load = TestToolRunner.RunTool("era", scope.ProjectDir, "load",
                    "statsmodels", "catboost", "optuna", "shap", "sympy", "--offline");
                Assert.Equal(0, load.ExitCode, load.StdErr);
                scope.WriteProjectFile("model.era",
                    "use Statsmodels\nuse CatBoost\nuse Optuna\nuse Shap\nuse SymPy\n" +
                    "function main {\n" +
                    "    print Statsmodels.movingAverage([2.0, 4.0], 2).get(0) == 3.0;\n" +
                    "    print CatBoost.regressor(2, 0.1, 3).getDepth();\n" +
                    "    print Optuna.minimizeStudy().trialCount();\n" +
                    "    print Shap.topFeatureIndex([0.1, 0.9]);\n" +
                    "    print SymPy.linear(1.0, 3.0).degree();\n" +
                    "}\n");
                ToolResult run = TestToolRunner.RunTool("era", scope.ProjectDir, "run", "model.era");
                Assert.Equal(0, run.ExitCode, run.StdErr);
                Assert.Equal("true\n2\n0\n1\n1\n", NormalizeLines(run.StdOut), run.StdOut);
            }
        }

        [Test]
        public void Catalog_ReportsPlannedAndExperimentalWithoutAdvertisingMissingDownloads()
        {
            using (var scope = new TempScope("status"))
            {
                string stdout, stderr;
                int rc = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "info", "torch", "--json");
                Assert.Equal(0, rc, stderr);
                Assert.Contains("\"planned\":true", stdout.Replace(" ", ""), stdout);
                Assert.False(stdout.Contains("loadCommand"), stdout);
                rc = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "cosmos", "search", "catboost");
                Assert.Equal(0, rc, stderr);
                Assert.Contains("[experimental]", stdout, stdout);
                rc = RunCosmosCli(scope.ProjectDir, out stdout, out stderr, "load", "catboost", "--no-experimental", "--offline");
                Assert.Equal(1, rc, stderr);
                Assert.Contains("experimental", stderr.ToLowerInvariant(), stderr);
            }
        }

        [Test]
        public void NebulaCatalog_NewWavePureEraEntries_Registered()
        {
            string[] ids = new string[]
            {
                "data.validate",
                "graph.networkx",
                "test.pytest",
                "web.router",
                "bundle.datascience"
            };
            string[] aliases = new string[]
            {
                "validate",
                "networkx",
                "pytest",
                "router",
                "datascience"
            };

            for (int i = 0; i < ids.Length; i++)
            {
                NebulaCatalogEntry entry;
                Assert.True(NebulaCatalog.TryResolve(aliases[i], out entry), "Alias should resolve: " + aliases[i]);
                Assert.Equal(ids[i], entry.Id, "Canonical id for alias " + aliases[i]);
                Assert.False(entry.Experimental, ids[i] + " should be non-experimental");
                Assert.Equal(NebulaAdapterSpec.KindInprocReference, entry.DefaultAdapterKind, ids[i] + " default adapter");
            }

            NebulaCatalogEntry pydantic;
            Assert.True(NebulaCatalog.TryResolve("pydantic", out pydantic), "pydantic alias");
            Assert.Equal("data.validate", pydantic.Id, "pydantic -> data.validate");

            NebulaCatalogEntry nx;
            Assert.True(NebulaCatalog.TryResolve("nx", out nx), "nx alias");
            Assert.Equal("graph.networkx", nx.Id, "nx -> graph.networkx");

            NebulaBundle dsBundle;
            Assert.True(NebulaCatalog.TryGetBundle("DataScience", out dsBundle), "DataScience bundle preserved");
            Assert.True(dsBundle.NebulaIds.Length >= 4, "DataScience bundle still lists >= 4 nebulae");
        }

        private static string WriteMinimalNebulaDir(string parentDir, string id, string version, string starName, string depJson)
        {
            string dir = Path.Combine(parentDir, id);
            string facades = Path.Combine(dir, "facades");
            Directory.CreateDirectory(facades);
            string eraFile = "facades/" + starName.ToLowerInvariant() + ".era";
            File.WriteAllText(Path.Combine(dir, eraFile),
                "type " + starName + " { static function ok returns int { return 1; } }\n", Utf8NoBom);
            string manifest = "{\n" +
                "  \"id\": \"" + id + "\",\n" +
                "  \"version\": \"" + version + "\",\n" +
                "  \"abiVersion\": \"nebula-abi-1\",\n" +
                "  \"name\": \"" + id + "\",\n" +
                "  \"aliases\": [\"" + starName.ToLowerInvariant() + "\"],\n" +
                "  \"description\": \"Test fixture\",\n" +
                "  \"license\": \"MIT\",\n" +
                "  \"stars\": { \"" + starName + "\": \"" + eraFile + "\" },\n" +
                "  \"adapter\": { \"kind\": \"inproc_reference\", \"experimental\": false },\n" +
                "  \"dependencies\": " + depJson + "\n" +
                "}\n";
            File.WriteAllText(Path.Combine(dir, "nebula.json"), manifest, Utf8NoBom);
            return dir;
        }

        private static void WriteStoredZip(string sourceDir, string zipPath)
        {
            string parent = Path.GetDirectoryName(zipPath);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
            {
                Directory.CreateDirectory(parent);
            }
            var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            string rootFull = Path.GetFullPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string[] files = Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                string full = Path.GetFullPath(files[i]);
                string rel = full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)
                    ? full.Substring(rootFull.Length)
                    : Path.GetFileName(full);
                entries[rel.Replace('\\', '/')] = File.ReadAllBytes(full);
            }
            CreateZipFromFiles(zipPath, entries, false);
        }

        private sealed class LoopbackHttpServer : IDisposable
        {
            private readonly System.Net.Sockets.TcpListener _listener;
            private readonly System.Threading.Thread _thread;
            private readonly Dictionary<string, byte[]> _routes;
            private volatile bool _stopped;
            public readonly string BaseUrl;
            private int _zipRequests;
            public int ZipRequests { get { return _zipRequests; } }

            public LoopbackHttpServer(Dictionary<string, byte[]> routes)
            {
                _routes = routes;
                _listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
                _listener.Start();
                int port = ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = "http://127.0.0.1:" + port;
                _thread = new System.Threading.Thread(ServeLoop);
                _thread.IsBackground = true;
                _thread.Start();
            }

            private void ServeLoop()
            {
                while (!_stopped)
                {
                    System.Net.Sockets.TcpClient client = null;
                    try
                    {
                        client = _listener.AcceptTcpClient();
                        using (client)
                        using (System.Net.Sockets.NetworkStream stream = client.GetStream())
                        {
                            stream.ReadTimeout = 5000;
                            byte[] reqBuf = new byte[4096];
                            int n = stream.Read(reqBuf, 0, reqBuf.Length);
                            if (n <= 0) continue;
                            string reqText = Encoding.ASCII.GetString(reqBuf, 0, n);
                            int lineEnd = reqText.IndexOf('\n');
                            string firstLine = lineEnd > 0 ? reqText.Substring(0, lineEnd).Trim() : reqText.Trim();
                            string[] parts = firstLine.Split(' ');
                            string path = parts.Length >= 2 ? parts[1] : "/";
                            if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                                System.Threading.Interlocked.Increment(ref _zipRequests);
                            byte[] body;
                            if (_routes.TryGetValue(path, out body))
                            {
                                string ctype = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                                    ? "application/json" : "application/zip";
                                string hdr = "HTTP/1.1 200 OK\r\nContent-Type: " + ctype +
                                    "\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n";
                                byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
                                stream.Write(hdrBytes, 0, hdrBytes.Length);
                                stream.Write(body, 0, body.Length);
                            }
                            else
                            {
                                byte[] notFound = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                                stream.Write(notFound, 0, notFound.Length);
                            }
                        }
                    }
                    catch
                    {
                        if (_stopped) break;
                    }
                }
            }

            public void Dispose()
            {
                _stopped = true;
                try { _listener.Stop(); } catch { }
            }
        }

        [Test]
        public void Cosmos_RemoteCatalog_SkipsNewerIncompatibleVersion()
        {
            CheckCatalogSelection("test.sample", ">=1.0.0 <2.0.0", null, 1,
                CatalogRelease("1.0.0", "any"), CatalogRelease("1.1.0", "other-os"));
        }

        [Test]
        public void Cosmos_RemoteCatalog_RejectsIncompatiblePinWithoutGuessingZipUrl()
        {
            CheckCatalogSelection("test.sample", "1.0.0", "No compatible catalog artifact", 0,
                CatalogRelease("1.0.0", "other-os"));
        }

        [Test]
        public void Cosmos_RemoteCatalog_RejectsUnpublishedArtifact()
        {
            CheckCatalogSelection("test.sample", "*", "No compatible catalog artifact", 0,
                CatalogRelease("1.0.0", null));
        }

        [Test]
        public void Cosmos_RemoteCatalog_RejectsWrongVersionEvenWhenRangeAndDigestMatch()
        {
            CheckCatalogSelection("test.sample", "*", "expected 'test.sample@1.1.0', got 'test.sample@1.0.0'", 1,
                CatalogRelease("1.1.0", "any"));
        }

        [Test]
        public void Cosmos_RemoteCatalog_RejectsWrongIdEvenWhenAliasMatches()
        {
            CheckCatalogSelection("test.different", "*", "expected 'test.sample@1.0.0', got 'test.different@1.0.0'", 1,
                CatalogRelease("1.0.0", "any"));
        }

        private static NebulaJsonObject CatalogRelease(string version, string platform)
        {
            var release = new NebulaJsonObject();
            release.Set("id", "test.sample");
            release.Set("version", version);
            release.Set("aliases", new List<string> { "sample" });
            var artifacts = new List<object>();
            if (platform != null)
            {
                var artifact = new NebulaJsonObject();
                artifact.Set("platform", platform);
                artifacts.Add(artifact);
            }
            release.Set("artifacts", artifacts);
            return release;
        }

        private static void CheckCatalogSelection(string archiveId, string constraint,
            string expectedError, int zipRequests, params NebulaJsonObject[] releases)
        {
            using (var scope = new TempScope("catalog_selection"))
            {
                string src = WriteMinimalNebulaDir(Path.Combine(scope.Root, "src"), archiveId, "1.0.0", "Sample", "{}");
                string zip = Path.Combine(scope.Root, "sample.zip");
                WriteStoredZip(src, zip);
                byte[] bytes = File.ReadAllBytes(zip);
                var routes = new Dictionary<string, byte[]>();
                routes["/sample.zip"] = bytes;
                // A guessed release URL would work, but must never override the listing.
                routes["/test.sample-v1.0.0/test.sample-1.0.0.zip"] = bytes;
                using (var server = new LoopbackHttpServer(routes))
                {
                    foreach (var release in releases)
                    {
                        foreach (NebulaJsonObject artifact in release.GetArray("artifacts"))
                        {
                            artifact.Set("url", server.BaseUrl + "/sample.zip");
                            artifact.Set("sha256", NebulaJson.Sha256Hex(bytes));
                        }
                    }
                    var catalog = new NebulaJsonObject();
                    catalog.Set("schemaVersion", 2);
                    catalog.Set("nebulae", new List<object>(releases));
                    routes["/catalog.v2.json"] = Utf8NoBom.GetBytes(NebulaJson.Serialize(catalog));
                    string previous = Environment.GetEnvironmentVariable(CosmosManager.RegistryUrlEnvVar);
                    try
                    {
                        Environment.SetEnvironmentVariable(CosmosManager.RegistryUrlEnvVar, server.BaseUrl);
                        var result = CosmosManager.InstallFromSource("sample", constraint, null, scope.ProjectDir,
                            new CosmosInstallOptions { CosmosHomeOverride = scope.CosmosHome });
                        Assert.True(expectedError == null, "Unexpected success, expected " + expectedError);
                        Assert.Equal("1.0.0", result.Manifest.Version, "Highest compatible release");
                    }
                    catch (CosmosManagerException ex)
                    {
                        if (expectedError == null) throw;
                        Assert.Contains(expectedError, ex.Message, ex.Message);
                        Assert.False(File.Exists(CosmosPathResolver.GetProjectManifestPath(scope.ProjectDir)), "No manifest");
                        Assert.False(File.Exists(CosmosPathResolver.GetLockfilePath(scope.ProjectDir)), "No lockfile");
                        Assert.False(File.Exists(CosmosPathResolver.GetProjectIndexPath(scope.ProjectDir)), "No index");
                        string store = CosmosPathResolver.GetStoreDirectory(scope.CosmosHome);
                        Assert.True(!Directory.Exists(store) || Directory.GetFileSystemEntries(store).Length == 0, "Store stays empty");
                    }
                    finally
                    {
                        Environment.SetEnvironmentVariable(CosmosManager.RegistryUrlEnvVar, previous);
                    }
                    Assert.Equal(zipRequests, server.ZipRequests, "Unexpected artifact download");
                }
            }
        }

        [Test]
        public void Cosmos_CircularDependency_IsRejected_AndLeavesStoreClean()
        {
            using (var scope = new TempScope("cycle"))
            {
                string srcDir = Path.Combine(scope.Root, "src");
                WriteMinimalNebulaDir(srcDir, "test.cyca", "1.0.0", "CycA", "{\"test.cycb\": \"1.0.0\"}");
                WriteMinimalNebulaDir(srcDir, "test.cycb", "1.0.0", "CycB", "{\"test.cyca\": \"1.0.0\"}");

                var opts = new CosmosInstallOptions();
                opts.CosmosHomeOverride = scope.CosmosHome;
                opts.ExtraSourceDirs.Add(srcDir);

                bool threw = false;
                try
                {
                    CosmosManager.InstallFromSource("test.cyca", "1.0.0", null, scope.ProjectDir, opts);
                }
                catch (CosmosManagerException ex)
                {
                    threw = ex.Message.Contains("Circular Nebula dependency") && ex.Message.Contains("test.cyca -> test.cycb -> test.cyca");
                }
                Assert.True(threw, "Expected circular dependency error with full cycle chain");
                Assert.False(Directory.Exists(Path.Combine(scope.CosmosHome, "store", "test.cyca", "1.0.0")),
                    "Failed cyclic root must not be promoted to store");
                Assert.False(Directory.Exists(Path.Combine(scope.CosmosHome, "store", "test.cycb", "1.0.0")),
                    "Failed cyclic dep must not be promoted to store");
            }
        }

        [Test]
        public void Cosmos_MissingDependency_DoesNotPromoteParentToStore()
        {
            using (var scope = new TempScope("atomic"))
            {
                string srcDir = Path.Combine(scope.Root, "src");
                WriteMinimalNebulaDir(srcDir, "test.parent", "1.0.0", "ParentStar", "{\"test.absent\": \"1.0.0\"}");

                var opts = new CosmosInstallOptions();
                opts.CosmosHomeOverride = scope.CosmosHome;
                opts.Offline = true;
                opts.ExtraSourceDirs.Add(srcDir);

                bool threw = false;
                try
                {
                    CosmosManager.InstallFromSource("test.parent", "1.0.0", null, scope.ProjectDir, opts);
                }
                catch (CosmosManagerException)
                {
                    threw = true;
                }
                Assert.True(threw, "Expected missing dependency failure");
                Assert.False(Directory.Exists(Path.Combine(scope.CosmosHome, "store", "test.parent", "1.0.0")),
                    "Parent must not be left in global store when dependency fails");
                Assert.False(File.Exists(CosmosPathResolver.ResolveProjectManifestPath(scope.ProjectDir)),
                    "Project manifest must not be created on failed install");
            }
        }

        [Test]
        public void Cosmos_PlannedPackage_ReportsPlannedError()
        {
            using (var scope = new TempScope("planned"))
            {
                var opts = new CosmosInstallOptions();
                opts.CosmosHomeOverride = scope.CosmosHome;
                opts.Offline = true;

                string msg = string.Empty;
                try
                {
                    CosmosManager.InstallFromSource("torch", "*", null, scope.ProjectDir, opts);
                }
                catch (CosmosManagerException ex)
                {
                    msg = ex.Message;
                }
                Assert.Contains("planned", msg, "Planned package error should clearly state it is planned");
            }
        }

        [Test]
        public void Cosmos_ProbePackedReleasesLayout_InstallsFromZip()
        {
            using (var scope = new TempScope("packlayout"))
            {
                string srcDir = Path.Combine(scope.Root, "src");
                string pkgDir = WriteMinimalNebulaDir(srcDir, "test.packed", "1.2.0", "PackedStar", "{}");
                string packRoot = Path.Combine(scope.Root, "pack");
                string zipPath = Path.Combine(packRoot, "releases", "test.packed-v1.2.0", "test.packed-1.2.0.zip");
                WriteStoredZip(pkgDir, zipPath);

                var opts = new CosmosInstallOptions();
                opts.CosmosHomeOverride = scope.CosmosHome;
                opts.Offline = true;

                CosmosInstallResult res = CosmosManager.InstallFromSource("test.packed", ">=1.0.0 <2.0.0", packRoot, scope.ProjectDir, opts);
                Assert.Equal("test.packed", res.Manifest.Id, "Installed id from packed layout");
                Assert.Equal("1.2.0", res.Manifest.Version, "Installed version from packed layout");
            }
        }

        [Test]
        public void Cosmos_RemoteCatalogV2_ResolvesRangeTransitiveDep_AndCustomId()
        {
            using (var scope = new TempScope("catv2"))
            {
                string srcDir = Path.Combine(scope.Root, "src");
                string leafDir = WriteMinimalNebulaDir(srcDir, "test.regleaf", "1.4.0", "RegLeaf", "{}");
                string appDir = WriteMinimalNebulaDir(srcDir, "test.regapp", "1.0.0", "RegApp", "{\"test.regleaf\": \">=1.0.0 <2.0.0\"}");

                string leafZip = Path.Combine(scope.Root, "leaf.zip");
                string appZip = Path.Combine(scope.Root, "app.zip");
                WriteStoredZip(leafDir, leafZip);
                WriteStoredZip(appDir, appZip);

                byte[] leafBytes = File.ReadAllBytes(leafZip);
                byte[] appBytes = File.ReadAllBytes(appZip);
                string leafSha = NebulaJson.Sha256HexOfFile(leafZip);
                string appSha = NebulaJson.Sha256HexOfFile(appZip);

                var routes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                routes["/releases/test.regleaf-v1.4.0/test.regleaf-1.4.0.zip"] = leafBytes;
                routes["/releases/test.regapp-v1.0.0/test.regapp-1.0.0.zip"] = appBytes;

                string prevReg = Environment.GetEnvironmentVariable(CosmosManager.RegistryUrlEnvVar);
                using (var srv = new LoopbackHttpServer(routes))
                {
                    string catJson = "{\n" +
                        "  \"schemaVersion\": 2,\n" +
                        "  \"nebulae\": [\n" +
                        "    {\"id\":\"test.regleaf\",\"version\":\"1.4.0\",\"aliases\":[\"regleaf\"],\"artifacts\":[{\"platform\":\"any\",\"url\":\"" + srv.BaseUrl + "/releases/test.regleaf-v1.4.0/test.regleaf-1.4.0.zip\",\"sha256\":\"" + leafSha + "\"}]},\n" +
                        "    {\"id\":\"test.regapp\",\"version\":\"1.0.0\",\"aliases\":[\"regapp\"],\"artifacts\":[{\"platform\":\"any\",\"url\":\"" + srv.BaseUrl + "/releases/test.regapp-v1.0.0/test.regapp-1.0.0.zip\",\"sha256\":\"" + appSha + "\"}]}\n" +
                        "  ]\n" +
                        "}\n";
                    routes["/catalog.v2.json"] = Utf8NoBom.GetBytes(catJson);
                    Environment.SetEnvironmentVariable(CosmosManager.RegistryUrlEnvVar, srv.BaseUrl);
                    try
                    {
                        var opts = new CosmosInstallOptions();
                        opts.CosmosHomeOverride = scope.CosmosHome;
                        CosmosInstallResult res = CosmosManager.InstallFromSource("regapp", "*", null, scope.ProjectDir, opts);
                        Assert.Equal("test.regapp", res.Manifest.Id, "Resolved custom id via catalog alias");
                        Assert.Equal(1, res.Dependencies.Count, "Resolved range transitive dependency over HTTP");
                        Assert.Equal("1.4.0", res.Dependencies[0].Manifest.Version, "Picked matching dependency version from catalog.v2.json");
                    }
                    finally
                    {
                        Environment.SetEnvironmentVariable(CosmosManager.RegistryUrlEnvVar, prevReg);
                    }
                }
            }
        }
    }
}
