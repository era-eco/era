using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Era.M1.Bytecode;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class NativeNebulaRoutingTests
    {
#if NET5_0_OR_GREATER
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
                    "era_native_route_test_" + prefix + "_" + Guid.NewGuid().ToString("N"));
                ProjectDir = Path.Combine(Root, "project");
                CosmosHome = Path.Combine(Root, "cosmos_home");
                Directory.CreateDirectory(ProjectDir);
                Directory.CreateDirectory(CosmosHome);
                _prevCosmosHome = Environment.GetEnvironmentVariable(CosmosPathResolver.CosmosHomeEnvVar);
                _prevLegacySpaceHome = Environment.GetEnvironmentVariable(CosmosPathResolver.LegacySpaceHomeEnvVar);
                Environment.SetEnvironmentVariable(CosmosPathResolver.CosmosHomeEnvVar, CosmosHome);
                Environment.SetEnvironmentVariable(CosmosPathResolver.LegacySpaceHomeEnvVar, null);
            }

            public CosmosIndexEntry InstallNativeNebula(
                string id,
                string version,
                string platformId,
                string relativeLibPath,
                byte[] libBytes,
                bool experimental,
                CosmosLockfile lockfile,
                out string fullLibPath)
            {
                string installDir = CosmosPathResolver.GetInstallDirectory(CosmosHome, id, version);
                fullLibPath = CosmosPathResolver.CombineRelative(installDir, relativeLibPath);
                string libDir = Path.GetDirectoryName(fullLibPath);
                if (!string.IsNullOrEmpty(libDir) && !Directory.Exists(libDir))
                {
                    Directory.CreateDirectory(libDir);
                }
                File.WriteAllBytes(fullLibPath, libBytes);
                string libSha = NebulaJson.Sha256HexOfFile(fullLibPath);

                NebulaPlatformArtifact artifact = new NebulaPlatformArtifact();
                artifact.Platform = platformId;
                artifact.Path = relativeLibPath;
                artifact.Sha256 = libSha;

                NebulaAdapterSpec adapter = new NebulaAdapterSpec();
                adapter.Kind = NebulaAdapterSpec.KindNativeFfi;
                adapter.Experimental = experimental;
                adapter.Platforms.Add(artifact);

                NebulaManifest manifest = new NebulaManifest();
                manifest.Id = id;
                manifest.Version = version;
                manifest.AbiVersion = NebulaManifest.CurrentAbiVersion;
                manifest.Experimental = experimental;
                manifest.Adapter = adapter;

                string manifestPath = Path.Combine(installDir, NebulaManifest.FileName);
                File.WriteAllText(manifestPath, manifest.ToJson() + "\n", Utf8NoBom);

                CosmosIndexEntry entry = CosmosIndexEntry.FromManifest(manifest, installDir, NebulaAdapterSpec.KindNativeFfi);

                if (lockfile != null)
                {
                    CosmosLockEntry lockEntry = new CosmosLockEntry();
                    lockEntry.Id = id;
                    lockEntry.Version = version;
                    lockEntry.AbiVersion = NebulaManifest.CurrentAbiVersion;
                    lockEntry.Sha256 = CosmosManager.ComputeDirectorySha256(installDir);
                    lockfile.Upsert(lockEntry);
                }

                return entry;
            }

            public CosmosIndexEntry InstallInprocNebula(string id, string version)
            {
                string installDir = CosmosPathResolver.GetInstallDirectory(CosmosHome, id, version);
                Directory.CreateDirectory(installDir);

                NebulaAdapterSpec adapter = new NebulaAdapterSpec();
                adapter.Kind = NebulaAdapterSpec.KindInprocReference;
                adapter.Entry = "builtin:" + id;

                NebulaManifest manifest = new NebulaManifest();
                manifest.Id = id;
                manifest.Version = version;
                manifest.AbiVersion = NebulaManifest.CurrentAbiVersion;
                manifest.Adapter = adapter;

                string manifestPath = Path.Combine(installDir, NebulaManifest.FileName);
                File.WriteAllText(manifestPath, manifest.ToJson() + "\n", Utf8NoBom);

                return CosmosIndexEntry.FromManifest(manifest, installDir, NebulaAdapterSpec.KindInprocReference);
            }

            public void SaveProjectState(CosmosProjectIndex index, CosmosLockfile lockfile)
            {
                index.Save(CosmosPathResolver.GetProjectIndexPath(ProjectDir));
                if (lockfile != null)
                {
                    lockfile.Save(CosmosPathResolver.GetLockfilePath(ProjectDir));
                }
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

        private static ErabModule BuildNebulaModule(params string[] nebulaIds)
        {
            ErabModule module = new ErabModule();
            for (int i = 0; i < nebulaIds.Length; i++)
            {
                module.AddStringConstant(nebulaIds[i]);
            }
            module.Instructions.Add(new Instruction(Opcode.SYSCALL, 0, NativeSyscalls.NebulaOpen, 0));
            return module;
        }

        private static CosmosRuntimePolicy CreatePolicy(string workingDirectory)
        {
            CosmosRuntimePolicy policy = new CosmosRuntimePolicy();
            policy.WorkingDirectory = workingDirectory;
            return policy;
        }

        [Test]
        public void ValidNativeFfiArtifactAndLockfileRouteToNative()
        {
            using (TempScope scope = new TempScope("valid"))
            {
                CosmosProjectIndex index = new CosmosProjectIndex();
                CosmosLockfile lockfile = new CosmosLockfile();
                string fullLibPath;
                byte[] fakeSo = Encoding.ASCII.GetBytes("ELF-fake-native-numpy-binary");
                CosmosIndexEntry numpyEntry = scope.InstallNativeNebula(
                    "num.numpy",
                    "1.0.0",
                    "linux-x64",
                    "native/linux-x64/libera_numpy.so",
                    fakeSo,
                    false,
                    lockfile,
                    out fullLibPath);
                index.Upsert(numpyEntry);
                scope.SaveProjectState(index, lockfile);

                ErabModule module = BuildNebulaModule("num.numpy");
                CosmosRuntimePolicy policy = CreatePolicy(scope.ProjectDir);

                EraMain.NativeNebulaRouteResult route = EraMain.ResolveNativeNebulaRoute(module, policy, "linux-x64");
                Assert.False(route.HasError, "Expected no error, got: " + (route.ErrorMessage ?? "<null>"));
                Assert.True(route.RouteToNative, "Expected RouteToNative == true");
                Assert.Equal(1, route.NativeLibSpecs.Count, "Expected one --nebula-lib spec");
                Assert.Equal("num.numpy=" + Path.GetFullPath(fullLibPath), route.NativeLibSpecs[0], "Exact native lib spec");
            }
        }

        [Test]
        public void TamperedNativeFfiArtifactFailsHard()
        {
            using (TempScope scope = new TempScope("tampered"))
            {
                CosmosProjectIndex index = new CosmosProjectIndex();
                CosmosLockfile lockfile = new CosmosLockfile();
                string fullLibPath;
                byte[] fakeSo = Encoding.ASCII.GetBytes("ELF-fake-native-numpy-binary");
                CosmosIndexEntry numpyEntry = scope.InstallNativeNebula(
                    "num.numpy",
                    "1.0.0",
                    "linux-x64",
                    "native/linux-x64/libera_numpy.so",
                    fakeSo,
                    false,
                    lockfile,
                    out fullLibPath);
                index.Upsert(numpyEntry);
                scope.SaveProjectState(index, lockfile);

                byte[] tampered = (byte[])fakeSo.Clone();
                tampered[0] = (byte)(tampered[0] ^ 0xFF);
                File.WriteAllBytes(fullLibPath, tampered);

                ErabModule module = BuildNebulaModule("num.numpy");
                CosmosRuntimePolicy policy = CreatePolicy(scope.ProjectDir);

                EraMain.NativeNebulaRouteResult route = EraMain.ResolveNativeNebulaRoute(module, policy, "linux-x64");
                Assert.True(route.HasError, "Expected HasError == true for tampered binary");
                Assert.False(route.RouteToNative, "Expected RouteToNative == false for tampered binary");
                Assert.Contains("SHA-256 mismatch", route.ErrorMessage, "Expected SHA-256 mismatch error message");
            }
        }

        [Test]
        public void MixedNativeAndManagedNebulaeFallBackToManagedVm()
        {
            using (TempScope scope = new TempScope("mixed"))
            {
                CosmosProjectIndex index = new CosmosProjectIndex();
                CosmosLockfile lockfile = new CosmosLockfile();
                string fullLibPath;
                byte[] fakeSo = Encoding.ASCII.GetBytes("ELF-fake-native-numpy-binary");
                CosmosIndexEntry numpyEntry = scope.InstallNativeNebula(
                    "num.numpy",
                    "1.0.0",
                    "linux-x64",
                    "native/linux-x64/libera_numpy.so",
                    fakeSo,
                    false,
                    lockfile,
                    out fullLibPath);
                CosmosIndexEntry pandasEntry = scope.InstallInprocNebula("data.pandas", "1.0.0");
                index.Upsert(numpyEntry);
                index.Upsert(pandasEntry);
                scope.SaveProjectState(index, lockfile);

                ErabModule module = BuildNebulaModule("num.numpy", "data.pandas");
                CosmosRuntimePolicy policy = CreatePolicy(scope.ProjectDir);

                EraMain.NativeNebulaRouteResult route = EraMain.ResolveNativeNebulaRoute(module, policy, "linux-x64");
                Assert.False(route.HasError, "Expected no error for mixed module, got: " + (route.ErrorMessage ?? "<null>"));
                Assert.False(route.RouteToNative, "Expected RouteToNative == false for mixed module");
            }
        }

        [Test]
        public void PolicyFlagsRejectDisallowedAndExperimentalNativeNebulae()
        {
            using (TempScope scope = new TempScope("policy"))
            {
                CosmosProjectIndex index = new CosmosProjectIndex();
                CosmosLockfile lockfile = new CosmosLockfile();
                string fullLibPath;
                byte[] fakeSo = Encoding.ASCII.GetBytes("ELF-fake-native-numpy-binary");
                CosmosIndexEntry numpyEntry = scope.InstallNativeNebula(
                    "num.numpy",
                    "1.0.0",
                    "linux-x64",
                    "native/linux-x64/libera_numpy.so",
                    fakeSo,
                    true,
                    lockfile,
                    out fullLibPath);
                index.Upsert(numpyEntry);
                scope.SaveProjectState(index, lockfile);

                ErabModule module = BuildNebulaModule("num.numpy");

                CosmosRuntimePolicy noExpPolicy = CreatePolicy(scope.ProjectDir);
                noExpPolicy.NoExperimental = true;
                EraMain.NativeNebulaRouteResult noExpRoute = EraMain.ResolveNativeNebulaRoute(module, noExpPolicy, "linux-x64");
                Assert.True(noExpRoute.HasError, "Expected --no-experimental to fail hard");
                Assert.False(noExpRoute.RouteToNative, "Expected RouteToNative == false when blocked by --no-experimental");

                CosmosRuntimePolicy allowPolicy = CreatePolicy(scope.ProjectDir);
                allowPolicy.AllowedNebulae.Add("space.echo");
                EraMain.NativeNebulaRouteResult allowRoute = EraMain.ResolveNativeNebulaRoute(module, allowPolicy, "linux-x64");
                Assert.True(allowRoute.HasError, "Expected --allow-nebulae excluding num.numpy to fail hard");
                Assert.False(allowRoute.RouteToNative, "Expected RouteToNative == false when blocked by --allow-nebulae");
            }
        }
#endif
    }
}
