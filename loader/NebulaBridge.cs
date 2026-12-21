using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
#if NET5_0_OR_GREATER
using System.Net.Http;
using System.Net.Http.Headers;
#endif
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Era.M1.Loader
{
    // ------------------------------------------------------------------------------------------------
    // Nebula runtime bridge (nebula-abi-1; accepts legacy space-abi-1).
    //
    // This file is compiled into Era.Loader and is only touched by the VM when a program actually
    // executes one of the Nebula syscalls (79..84). Nothing in here runs at VM startup: the registry is
    // created lazily by the VM on first use, so programs that never use Nebulae pay zero cost.
    // ------------------------------------------------------------------------------------------------

    /// <summary>Runtime policy applied by the Nebula bridge (set from CLI flags or by tests).</summary>
    public sealed class CosmosRuntimePolicy
    {
        public const int DefaultTimeoutMillis = 30000;

        public CosmosRuntimePolicy()
        {
            AllowedNebulae = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DefaultTimeoutMs = DefaultTimeoutMillis;
        }

        /// <summary>Production lock mode (<c>--frozen</c>): resolvers must only use lock-verified installs.</summary>
        public bool Frozen { get; set; }

        /// <summary>Strict production mode (<c>--no-experimental</c>): reject adapters flagged experimental.</summary>
        public bool NoExperimental { get; set; }

        /// <summary>Allow-list of Nebula ids / aliases. An empty set means "no restriction".</summary>
        public HashSet<string> AllowedNebulae { get; set; }

        /// <summary>Timeout applied to worker/service operations when the adapter does not set its own.</summary>
        public int DefaultTimeoutMs { get; set; }

        /// <summary>Project working directory (null = process current directory).</summary>
        public string WorkingDirectory { get; set; }

        public bool IsAllowed(string nebulaId)
        {
            if (AllowedNebulae == null || AllowedNebulae.Count == 0)
            {
                return true;
            }
            return !string.IsNullOrEmpty(nebulaId) && AllowedNebulae.Contains(nebulaId);
        }

        public static HashSet<string> ParseAllowList(string csv)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(csv))
            {
                string[] parts = csv.Split(new char[] { ',', ';' });
                for (int i = 0; i < parts.Length; i++)
                {
                    string t = parts[i].Trim();
                    if (t.Length > 0)
                    {
                        set.Add(t);
                    }
                }
            }
            return set;
        }
    }

    /// <summary>Error raised by the Nebula bridge. <see cref="ErrorKind"/> maps to an ERA error type name.</summary>
    public class NebulaBridgeException : Exception
    {
        public const string KindNebulaError = "NebulaError";
        public const string LegacyKindSpaceError = "SpaceError";
        public const string KindTimeoutError = "TimeoutError";
        public const string KindNotFoundError = "NotFoundError";
        public const string KindInvalidArgumentError = "InvalidArgumentError";
        public const string KindIOError = "IOError";

        private readonly string _errorKind;

        public NebulaBridgeException(string errorKind, string message)
            : base(message)
        {
            _errorKind = NormalizeKind(errorKind);
        }

        public NebulaBridgeException(string errorKind, string message, Exception inner)
            : base(message, inner)
        {
            _errorKind = NormalizeKind(errorKind);
        }

        public string ErrorKind
        {
            get { return _errorKind; }
        }

        public static string NormalizeKind(string kind)
        {
            switch (kind)
            {
                case KindTimeoutError:
                case KindNotFoundError:
                case KindInvalidArgumentError:
                case KindIOError:
                    return kind;
                default:
                    return KindNebulaError;
            }
        }

        public static NebulaBridgeException Nebula(string message)
        {
            return new NebulaBridgeException(KindNebulaError, message);
        }

        public static NebulaBridgeException Timeout(string message)
        {
            return new NebulaBridgeException(KindTimeoutError, message);
        }

        public static NebulaBridgeException NotFound(string message)
        {
            return new NebulaBridgeException(KindNotFoundError, message);
        }

        public static NebulaBridgeException InvalidArgument(string message)
        {
            return new NebulaBridgeException(KindInvalidArgumentError, message);
        }

        public static NebulaBridgeException IO(string message)
        {
            return new NebulaBridgeException(KindIOError, message);
        }
    }

    /// <summary>
    /// Everything the bridge needs to know to open a Nebula, independent of how the manifest was stored.
    /// Produced by a <see cref="NebulaAdapterResolver"/> (installed manifests) or by the built-in reference Nebula.
    /// </summary>
    public sealed class NebulaBridgeAdapterSpec
    {
        public const string AbiVersion = "nebula-abi-1";

        public NebulaBridgeAdapterSpec()
        {
            Capabilities = new List<string>();
            NativeBinaries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Arguments = new List<string>();
            Environment = new Dictionary<string, string>();
            AbiVersionText = AbiVersion;
        }

        public string NebulaId { get; set; }
        public string Version { get; set; }
        public string AbiVersionText { get; set; }
        /// <summary>inproc_reference | local_runtime | service | native_ffi.</summary>
        public string Kind { get; set; }
        /// <summary>Install directory of the Nebula (used to resolve relative commands and binaries).</summary>
        public string RootDirectory { get; set; }
        public bool Experimental { get; set; }
        /// <summary>0 = use the adapter/policy default.</summary>
        public int TimeoutMs { get; set; }
        public List<string> Capabilities { get; private set; }

        // local_runtime
        public string Command { get; set; }
        public string Protocol { get; set; }
        public List<string> Arguments { get; private set; }
        public Dictionary<string, string> Environment { get; private set; }

        // service
        public string Url { get; set; }

        // native_ffi
        public string Library { get; set; }
        public Dictionary<string, string> NativeBinaries { get; private set; }
        public string NativeSha256 { get; set; }

        public static NebulaBridgeAdapterSpec FromManifest(NebulaManifest manifest, NebulaAdapterSpec adapter)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException("manifest");
            }
            NebulaAdapterSpec chosen = adapter ?? manifest.SelectAdapter(null) ?? manifest.Adapter;
            NebulaBridgeAdapterSpec spec = new NebulaBridgeAdapterSpec();
            spec.NebulaId = manifest.Id;
            spec.Version = manifest.Version;
            spec.AbiVersionText = string.IsNullOrEmpty(manifest.AbiVersion) ? AbiVersion : manifest.AbiVersion;
            spec.RootDirectory = manifest.RootDirectory;
            spec.Experimental = manifest.IsExperimental(chosen);
            if (manifest.Capabilities != null)
            {
                for (int i = 0; i < manifest.Capabilities.Count; i++)
                {
                    if (!string.IsNullOrEmpty(manifest.Capabilities[i]))
                    {
                        spec.Capabilities.Add(manifest.Capabilities[i]);
                    }
                }
            }
            if (chosen != null)
            {
                spec.Kind = chosen.Kind;
                spec.TimeoutMs = chosen.TimeoutMs;
                spec.Protocol = chosen.Protocol;
                spec.Command = !string.IsNullOrEmpty(chosen.Command) ? chosen.Command : chosen.Entry;
                if (chosen.Args != null)
                {
                    for (int i = 0; i < chosen.Args.Count; i++)
                    {
                        spec.Arguments.Add(chosen.Args[i]);
                    }
                }
                if (chosen.Env != null)
                {
                    foreach (KeyValuePair<string, string> kv in chosen.Env)
                    {
                        spec.Environment[kv.Key] = kv.Value;
                    }
                }
                spec.Url = chosen.Url;
                spec.Library = chosen.Library;
                if (chosen.Platforms != null)
                {
                    for (int i = 0; i < chosen.Platforms.Count; i++)
                    {
                        NebulaPlatformArtifact art = chosen.Platforms[i];
                        if (art != null && !string.IsNullOrEmpty(art.Platform) && !string.IsNullOrEmpty(art.Path))
                        {
                            spec.NativeBinaries[art.Platform] = art.Path;
                        }
                    }
                    NebulaPlatformArtifact cur = chosen.FindArtifactForCurrentPlatform();
                    if (cur != null && !string.IsNullOrEmpty(cur.Sha256))
                    {
                        spec.NativeSha256 = cur.Sha256;
                    }
                }
            }
            return spec;
        }
    }

    public delegate NebulaBridgeAdapterSpec NebulaAdapterResolver(string nebulaId, CosmosRuntimePolicy policy);

    public interface INebulaSession : IDisposable
    {
        string Call(string method, string argsJson);
        double[] CallBin(string method, double[] payload, string metaJson);
        string Info();
    }

    public interface INebulaAdapter
    {
        string Kind { get; }
        bool IsAvailable(NebulaBridgeAdapterSpec spec);
        INebulaSession Open(NebulaBridgeAdapterSpec spec, CosmosRuntimePolicy policy, string optionsJson);
    }

    // ------------------------------------------------------------------------------------------------
    // Registry
    // ------------------------------------------------------------------------------------------------

    public sealed class NebulaBridgeRegistry : IDisposable
    {
        public const string EchoNebulaId = "space.echo";

        /// <summary>
        /// High 32 bits of every handle issued by the bridge. Handles are Era <c>long</c> values; the tag makes
        /// them recognisable (the VM binds a handle stored in an object field to that object's lifetime).
        /// </summary>
        public const long HandleTag = 0x5350414300000000L;

        public static bool IsHandleValue(long value)
        {
            return (value & unchecked((long)0xFFFFFFFF00000000UL)) == HandleTag;
        }

        private sealed class SessionEntry
        {
            public long Handle;
            public string NebulaId;
            public INebulaSession Session;
        }

        private readonly object _gate = new object();
        private readonly CosmosRuntimePolicy _policy;
        private readonly NebulaAdapterResolver _resolver;
        private readonly Dictionary<string, INebulaAdapter> _adapters;
        private readonly Dictionary<long, SessionEntry> _sessions;
        private long _nextHandle;
        private bool _disposed;

        public NebulaBridgeRegistry(CosmosRuntimePolicy policy)
            : this(policy, null)
        {
        }

        public NebulaBridgeRegistry(CosmosRuntimePolicy policy, NebulaAdapterResolver resolver)
        {
            _policy = policy ?? new CosmosRuntimePolicy();
            _resolver = resolver;
            _adapters = new Dictionary<string, INebulaAdapter>(StringComparer.Ordinal);
            _sessions = new Dictionary<long, SessionEntry>();
            _nextHandle = HandleTag;
            RegisterAdapter(new InprocReferenceAdapter());
            RegisterAdapter(new LocalRuntimeAdapter());
            RegisterAdapter(new ServiceAdapter());
            RegisterAdapter(new NativeFfiAdapter());
        }

        public CosmosRuntimePolicy Policy
        {
            get { return _policy; }
        }

        public int OpenSessionCount
        {
            get
            {
                lock (_gate)
                {
                    return _sessions.Count;
                }
            }
        }

        public void RegisterAdapter(INebulaAdapter adapter)
        {
            if (adapter == null)
            {
                throw new ArgumentNullException("adapter");
            }
            lock (_gate)
            {
                _adapters[adapter.Kind] = adapter;
            }
        }

        /// <summary>True when the Nebula resolves, its adapter can run here, and policy allows it. Never throws.</summary>
        public bool IsAvailable(string nebulaId)
        {
            try
            {
                NebulaBridgeAdapterSpec spec = ResolveSpec(nebulaId);
                INebulaAdapter adapter;
                if (!_adapters.TryGetValue(spec.Kind ?? string.Empty, out adapter))
                {
                    return false;
                }
                if (!_policy.IsAllowed(nebulaId) && !_policy.IsAllowed(spec.NebulaId))
                {
                    return false;
                }
                if (_policy.NoExperimental && spec.Experimental)
                {
                    return false;
                }
                return adapter.IsAvailable(spec);
            }
            catch (NebulaBridgeException)
            {
                return false;
            }
        }

        public long Open(string nebulaId, string optionsJson)
        {
            ThrowIfDisposed();
            NebulaBridgeAdapterSpec spec = ResolveSpec(nebulaId);
            EnforcePolicy(nebulaId, spec);

            INebulaAdapter adapter;
            if (!_adapters.TryGetValue(spec.Kind ?? string.Empty, out adapter))
            {
                throw NebulaBridgeException.Nebula("Nebula '" + spec.NebulaId + "' uses unsupported adapter kind '" + spec.Kind + "'.");
            }

            INebulaSession session;
            try
            {
                session = adapter.Open(spec, _policy, optionsJson);
            }
            catch (NebulaBridgeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new NebulaBridgeException(NebulaBridgeException.KindNebulaError, "Failed to open Nebula '" + spec.NebulaId + "': " + ex.Message, ex);
            }

            lock (_gate)
            {
                _nextHandle++;
                SessionEntry entry = new SessionEntry();
                entry.Handle = _nextHandle;
                entry.NebulaId = spec.NebulaId;
                entry.Session = session;
                _sessions[entry.Handle] = entry;
                return entry.Handle;
            }
        }

        public string Call(long handle, string method, string argsJson)
        {
            INebulaSession session = RequireSession(handle);
            RequireMethod(method);
            try
            {
                return session.Call(method, argsJson);
            }
            catch (NebulaBridgeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new NebulaBridgeException(NebulaBridgeException.KindNebulaError, "Nebula call '" + method + "' failed: " + ex.Message, ex);
            }
        }

        public double[] CallBin(long handle, string method, double[] payload, string metaJson)
        {
            INebulaSession session = RequireSession(handle);
            RequireMethod(method);
            try
            {
                return session.CallBin(method, payload ?? new double[0], metaJson);
            }
            catch (NebulaBridgeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new NebulaBridgeException(NebulaBridgeException.KindNebulaError, "Nebula binary call '" + method + "' failed: " + ex.Message, ex);
            }
        }

        /// <summary>Closes a session. Idempotent: closing an unknown/already-closed handle returns false.</summary>
        public bool Close(long handle)
        {
            SessionEntry entry;
            lock (_gate)
            {
                if (!_sessions.TryGetValue(handle, out entry))
                {
                    return false;
                }
                _sessions.Remove(handle);
            }
            DisposeSessionSafely(entry.Session);
            return true;
        }

        public bool IsOpen(long handle)
        {
            lock (_gate)
            {
                return _sessions.ContainsKey(handle);
            }
        }

        public string InfoForHandle(long handle)
        {
            INebulaSession session = RequireSession(handle);
            return session.Info();
        }

        /// <summary>JSON description of a Nebula (id, adapter, capabilities, availability). Does not open it.</summary>
        public string Info(string nebulaId)
        {
            NebulaBridgeAdapterSpec spec = ResolveSpec(nebulaId);
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"id\":").Append(NebulaBridgeJson.Quote(spec.NebulaId));
            sb.Append(",\"version\":").Append(NebulaBridgeJson.Quote(spec.Version ?? string.Empty));
            sb.Append(",\"abi\":").Append(NebulaBridgeJson.Quote(spec.AbiVersionText ?? NebulaBridgeAdapterSpec.AbiVersion));
            sb.Append(",\"adapter\":").Append(NebulaBridgeJson.Quote(spec.Kind ?? string.Empty));
            sb.Append(",\"experimental\":").Append(spec.Experimental ? "true" : "false");
            sb.Append(",\"available\":").Append(IsAvailable(nebulaId) ? "true" : "false");
            sb.Append(",\"capabilities\":[");
            for (int i = 0; i < spec.Capabilities.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(NebulaBridgeJson.Quote(spec.Capabilities[i]));
            }
            sb.Append("]}");
            return sb.ToString();
        }

        public void Dispose()
        {
            List<SessionEntry> pending;
            lock (_gate)
            {
                _disposed = true;
                pending = new List<SessionEntry>(_sessions.Values);
                _sessions.Clear();
            }
            for (int i = 0; i < pending.Count; i++)
            {
                DisposeSessionSafely(pending[i].Session);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw NebulaBridgeException.Nebula("Nebula bridge has been shut down.");
            }
        }

        private static void DisposeSessionSafely(INebulaSession session)
        {
            try
            {
                session.Dispose();
            }
            catch (Exception)
            {
                // Best-effort cleanup; a crashing worker must not break VM teardown.
            }
        }

        private static void RequireMethod(string method)
        {
            if (string.IsNullOrEmpty(method))
            {
                throw NebulaBridgeException.InvalidArgument("Nebula method name must not be empty.");
            }
        }

        private INebulaSession RequireSession(long handle)
        {
            lock (_gate)
            {
                SessionEntry entry;
                if (_sessions.TryGetValue(handle, out entry))
                {
                    return entry.Session;
                }
            }
            throw NebulaBridgeException.Nebula("Nebula handle " + handle + " is closed or invalid.");
        }

        private NebulaBridgeAdapterSpec ResolveSpec(string nebulaId)
        {
            if (string.IsNullOrEmpty(nebulaId))
            {
                throw NebulaBridgeException.InvalidArgument("Nebula id must not be empty.");
            }

            NebulaBridgeAdapterSpec spec = null;
            if (_resolver != null)
            {
                spec = _resolver(nebulaId, _policy);
            }
            else
            {
                spec = ResolveInstalledSpec(nebulaId, _policy);
            }

            if (spec == null && !_policy.Frozen && IsEchoAlias(nebulaId))
            {
                spec = CreateEchoSpec();
            }
            if (spec == null)
            {
                if (_policy.Frozen)
                {
                    throw NebulaBridgeException.Nebula("Nebula '" + nebulaId + "' (package) is not loaded and verified in era.cosmos.lock (--frozen).");
                }
                string alias = NebulaCatalog.GetPreferredAlias(nebulaId);
                throw NebulaBridgeException.NotFound("Nebula '" + alias + "' (package) is not loaded. Run: " + NebulaCatalog.GetLoadHint(nebulaId));
            }
            if (string.IsNullOrEmpty(spec.NebulaId))
            {
                spec.NebulaId = nebulaId;
            }
            return spec;
        }

        public static NebulaBridgeAdapterSpec ResolveInstalledSpec(string nebulaId, CosmosRuntimePolicy policy)
        {
            string workDir = (policy != null && !string.IsNullOrEmpty(policy.WorkingDirectory))
                ? policy.WorkingDirectory
                : Environment.CurrentDirectory;

            CosmosIndexEntry entry;
            if (!CosmosPathResolver.TryFindInstalledNebula(nebulaId, workDir, out entry) || entry == null)
            {
                return null;
            }

            NebulaManifest manifest;
            try
            {
                manifest = entry.LoadManifest();
            }
            catch (NebulaManifestException ex)
            {
                throw new NebulaBridgeException(NebulaBridgeException.KindNebulaError, "Failed to load manifest for Nebula '" + nebulaId + "': " + ex.Message, ex);
            }
            catch (NebulaJsonException ex)
            {
                throw new NebulaBridgeException(NebulaBridgeException.KindNebulaError, "Failed to parse manifest for Nebula '" + nebulaId + "': " + ex.Message, ex);
            }

            if (policy != null && policy.Frozen)
            {
                VerifyFrozenLock(manifest, workDir);
            }

            NebulaAdapterSpec adapter = manifest.SelectAdapter(entry.Adapter) ?? manifest.Adapter;
            return NebulaBridgeAdapterSpec.FromManifest(manifest, adapter);
        }

        private static void VerifyFrozenLock(NebulaManifest manifest, string workDir)
        {
            string projectRoot = CosmosPathResolver.FindProjectRoot(workDir) ?? workDir;
            string lockPath = CosmosPathResolver.ResolveLockfilePath(projectRoot);
            if (!File.Exists(lockPath))
            {
                throw NebulaBridgeException.Nebula("Frozen mode requires era.cosmos.lock in '" + projectRoot + "'. Run 'era cosmos sync' first.");
            }
            CosmosLockfile lockfile;
            try
            {
                lockfile = CosmosLockfile.Load(lockPath);
            }
            catch (NebulaManifestException ex)
            {
                throw new NebulaBridgeException(NebulaBridgeException.KindNebulaError, "Invalid era.cosmos.lock under --frozen: " + ex.Message, ex);
            }
            CosmosLockEntry lockEntry = lockfile.Find(manifest.Id);
            if (lockEntry == null)
            {
                throw NebulaBridgeException.Nebula("Nebula '" + manifest.Id + "' is not pinned in era.cosmos.lock (--frozen).");
            }
            if (!string.IsNullOrEmpty(lockEntry.Version) &&
                !string.Equals(lockEntry.Version, manifest.Version, StringComparison.Ordinal))
            {
                throw NebulaBridgeException.Nebula("Nebula '" + manifest.Id + "' version mismatch: installed " + manifest.Version + ", locked " + lockEntry.Version + " (--frozen).");
            }
            if (!string.IsNullOrEmpty(lockEntry.Sha256) &&
                !string.IsNullOrEmpty(manifest.RootDirectory) &&
                Directory.Exists(manifest.RootDirectory))
            {
                string actualSha = CosmosManager.ComputeDirectorySha256(manifest.RootDirectory);
                if (!string.Equals(actualSha, lockEntry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw NebulaBridgeException.Nebula("Nebula '" + manifest.Id + "' failed SHA-256 integrity verification against era.cosmos.lock (--frozen).");
                }
            }
        }

        private static bool IsEchoAlias(string id)
        {
            return string.Equals(id, EchoNebulaId, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(id, "nebula.echo", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(id, "echo", StringComparison.OrdinalIgnoreCase);
        }

        private static NebulaBridgeAdapterSpec CreateEchoSpec()
        {
            NebulaBridgeAdapterSpec spec = new NebulaBridgeAdapterSpec();
            spec.NebulaId = EchoNebulaId;
            spec.Version = "1.0.0";
            spec.Kind = InprocReferenceAdapter.AdapterKind;
            spec.Capabilities.Add("cpu");
            return spec;
        }

        private void EnforcePolicy(string requestedId, NebulaBridgeAdapterSpec spec)
        {
            if (!_policy.IsAllowed(requestedId) && !_policy.IsAllowed(spec.NebulaId))
            {
                throw NebulaBridgeException.Nebula("Nebula '" + spec.NebulaId + "' (package) is not permitted by --allow-nebulae.");
            }
            if (_policy.NoExperimental && spec.Experimental)
            {
                throw NebulaBridgeException.Nebula("Nebula '" + spec.NebulaId + "' uses an experimental adapter, which is rejected by --no-experimental.");
            }
            for (int i = 0; i < spec.Capabilities.Count; i++)
            {
                if (!IsKnownCapability(spec.Capabilities[i]))
                {
                    throw NebulaBridgeException.InvalidArgument("Nebula '" + spec.NebulaId + "' declares unknown capability '" + spec.Capabilities[i] + "'.");
                }
            }
        }

        private static bool IsKnownCapability(string capability)
        {
            switch (capability)
            {
                case "cpu":
                case "gpu":
                case "fs:read":
                case "fs:write":
                case "net":
                    return true;
                default:
                    return false;
            }
        }
    }

    // ------------------------------------------------------------------------------------------------
    // Shared adapter helpers
    // ------------------------------------------------------------------------------------------------

    internal static class NebulaBridgeCommon
    {
        public static int ResolveTimeout(NebulaBridgeAdapterSpec spec, CosmosRuntimePolicy policy, string optionsJson)
        {
            int timeout = spec.TimeoutMs;
            int fromOptions;
            if (NebulaBridgeJson.TryGetOptionInt(optionsJson, "timeoutMs", out fromOptions) && fromOptions > 0)
            {
                timeout = fromOptions;
            }
            if (timeout <= 0)
            {
                timeout = (policy != null && policy.DefaultTimeoutMs > 0) ? policy.DefaultTimeoutMs : CosmosRuntimePolicy.DefaultTimeoutMillis;
            }
            return timeout;
        }

        public static void GuardExperimental(NebulaBridgeAdapterSpec spec, CosmosRuntimePolicy policy)
        {
            if (spec.Experimental && policy != null && policy.NoExperimental)
            {
                throw NebulaBridgeException.Nebula("Nebula '" + spec.NebulaId + "' is an experimental adapter and --no-experimental is active.");
            }
        }

        public static string BuildInfoJson(NebulaBridgeAdapterSpec spec)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"id\":").Append(NebulaBridgeJson.Quote(spec.NebulaId));
            sb.Append(",\"version\":").Append(NebulaBridgeJson.Quote(spec.Version ?? string.Empty));
            sb.Append(",\"abi\":").Append(NebulaBridgeJson.Quote(spec.AbiVersionText ?? NebulaBridgeAdapterSpec.AbiVersion));
            sb.Append(",\"adapter\":").Append(NebulaBridgeJson.Quote(spec.Kind ?? string.Empty));
            sb.Append(",\"experimental\":").Append(spec.Experimental ? "true" : "false");
            sb.Append('}');
            return sb.ToString();
        }

        public static byte[] DoublesToBytes(double[] values)
        {
            byte[] bytes = new byte[values.Length * 8];
            for (int i = 0; i < values.Length; i++)
            {
                byte[] one = BitConverter.GetBytes(values[i]);
                if (!BitConverter.IsLittleEndian)
                {
                    Array.Reverse(one);
                }
                Buffer.BlockCopy(one, 0, bytes, i * 8, 8);
            }
            return bytes;
        }

        public static double[] BytesToDoubles(byte[] bytes, int count)
        {
            if (count % 8 != 0)
            {
                throw NebulaBridgeException.Nebula("Binary response length " + count + " is not a multiple of 8.");
            }
            double[] values = new double[count / 8];
            byte[] one = new byte[8];
            for (int i = 0; i < values.Length; i++)
            {
                Buffer.BlockCopy(bytes, i * 8, one, 0, 8);
                if (!BitConverter.IsLittleEndian)
                {
                    Array.Reverse(one);
                }
                values[i] = BitConverter.ToDouble(one, 0);
            }
            return values;
        }

        public static string QuoteWindowsArgument(string arg)
        {
            if (arg == null)
            {
                return "\"\"";
            }
            if (arg.Length > 0 && arg.IndexOfAny(new char[] { ' ', '\t', '"' }) < 0)
            {
                return arg;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                    sb.Append(c);
                }
            }
            sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------------------------------------
    // inproc_reference: deterministic built-in reference adapter (space.echo)
    // ------------------------------------------------------------------------------------------------

    public sealed class InprocReferenceAdapter : INebulaAdapter
    {
        public const string AdapterKind = "inproc_reference";

        public string Kind
        {
            get { return AdapterKind; }
        }

        public bool IsAvailable(NebulaBridgeAdapterSpec spec)
        {
            return true;
        }

        public INebulaSession Open(NebulaBridgeAdapterSpec spec, CosmosRuntimePolicy policy, string optionsJson)
        {
            NebulaBridgeCommon.GuardExperimental(spec, policy);
            return new InprocSession(spec);
        }

        private sealed class InprocSession : INebulaSession
        {
            private readonly NebulaBridgeAdapterSpec _spec;
            private bool _closed;

            public InprocSession(NebulaBridgeAdapterSpec spec)
            {
                _spec = spec;
            }

            public string Info()
            {
                return NebulaBridgeCommon.BuildInfoJson(_spec);
            }

            public string Call(string method, string argsJson)
            {
                RequireOpen();
                switch (method)
                {
                    case "echo":
                        if (string.IsNullOrEmpty(argsJson))
                        {
                            return string.Empty;
                        }
                        try
                        {
                            return NebulaBridgeJson.Serialize(NebulaBridgeJson.Parse(argsJson));
                        }
                        catch (NebulaBridgeException)
                        {
                            return argsJson;
                        }
                    case "add_scaled":
                        {
                            Dictionary<string, object> args = RequireObject(argsJson);
                            double[] a = NebulaBridgeJson.RequireDoubleArray(args, "a");
                            double[] b = NebulaBridgeJson.RequireDoubleArray(args, "b");
                            double scale = NebulaBridgeJson.RequireDouble(args, "scale");
                            return "{\"result\":" + NebulaBridgeJson.SerializeDoubles(AddScaled(a, b, scale)) + "}";
                        }
                    case "dot":
                        {
                            Dictionary<string, object> args = RequireObject(argsJson);
                            double[] a = NebulaBridgeJson.RequireDoubleArray(args, "a");
                            double[] b = NebulaBridgeJson.RequireDoubleArray(args, "b");
                            return "{\"result\":" + NebulaBridgeJson.FormatDouble(Dot(a, b)) + "}";
                        }
                    case "stats":
                        {
                            Dictionary<string, object> args = RequireObject(argsJson);
                            double[] values = NebulaBridgeJson.RequireDoubleArray(args, "values");
                            double[] s = Stats(values);
                            return "{\"count\":" + NebulaBridgeJson.FormatDouble(s[0]) +
                                   ",\"sum\":" + NebulaBridgeJson.FormatDouble(s[1]) +
                                   ",\"mean\":" + NebulaBridgeJson.FormatDouble(s[2]) +
                                   ",\"min\":" + NebulaBridgeJson.FormatDouble(s[3]) +
                                   ",\"max\":" + NebulaBridgeJson.FormatDouble(s[4]) +
                                   ",\"variance\":" + NebulaBridgeJson.FormatDouble(s[5]) + "}";
                        }
                    case "fail":
                        {
                            string message = null;
                            if (!string.IsNullOrEmpty(argsJson))
                            {
                                try
                                {
                                    Dictionary<string, object> args = NebulaBridgeJson.Parse(argsJson) as Dictionary<string, object>;
                                    if (args != null)
                                    {
                                        object raw;
                                        if (args.TryGetValue("message", out raw))
                                        {
                                            message = raw as string;
                                        }
                                    }
                                    else
                                    {
                                        message = argsJson;
                                    }
                                }
                                catch (NebulaBridgeException)
                                {
                                    message = argsJson;
                                }
                            }
                            throw NebulaBridgeException.Nebula(string.IsNullOrEmpty(message) ? "space.echo fail requested" : message);
                        }
                    default:
                        throw NebulaBridgeException.NotFound("space.echo has no method '" + method + "'.");
                }
            }

            public double[] CallBin(string method, double[] payload, string metaJson)
            {
                RequireOpen();
                switch (method)
                {
                    case "echo":
                        return (double[])payload.Clone();
                    case "scale":
                        {
                            double factor = RequireMetaScale(metaJson);
                            double[] r = new double[payload.Length];
                            for (int i = 0; i < r.Length; i++)
                            {
                                r[i] = payload[i] * factor;
                            }
                            return r;
                        }
                    case "add_scaled":
                        {
                            // meta {"scale":s}: payload = [a0..an-1, b0..bn-1]; otherwise payload = [scale, a0.., b0..].
                            double scale;
                            int offset;
                            if (TryGetMetaScale(metaJson, out scale))
                            {
                                offset = 0;
                            }
                            else
                            {
                                if (payload.Length < 1)
                                {
                                    throw NebulaBridgeException.InvalidArgument("add_scaled expects meta {\"scale\":s} or a leading scale element.");
                                }
                                scale = payload[0];
                                offset = 1;
                            }
                            if ((payload.Length - offset) % 2 != 0)
                            {
                                throw NebulaBridgeException.InvalidArgument("add_scaled expects two equal-length vectors.");
                            }
                            int n = (payload.Length - offset) / 2;
                            double[] a = new double[n];
                            double[] b = new double[n];
                            Array.Copy(payload, offset, a, 0, n);
                            Array.Copy(payload, offset + n, b, 0, n);
                            return AddScaled(a, b, scale);
                        }
                    case "dot":
                        {
                            if (payload.Length % 2 != 0)
                            {
                                throw NebulaBridgeException.InvalidArgument("dot expects [a0..an-1, b0..bn-1].");
                            }
                            int n = payload.Length / 2;
                            double[] a = new double[n];
                            double[] b = new double[n];
                            Array.Copy(payload, 0, a, 0, n);
                            Array.Copy(payload, n, b, 0, n);
                            return new double[] { Dot(a, b) };
                        }
                    case "stats":
                        return Stats(payload);
                    case "fail":
                        throw NebulaBridgeException.Nebula("space.echo fail requested");
                    default:
                        throw NebulaBridgeException.NotFound("space.echo has no binary method '" + method + "'.");
                }
            }

            public void Dispose()
            {
                _closed = true;
            }

            private void RequireOpen()
            {
                if (_closed)
                {
                    throw NebulaBridgeException.Nebula("Nebula session is closed.");
                }
            }

            private static bool TryGetMetaScale(string metaJson, out double scale)
            {
                scale = 0.0;
                if (string.IsNullOrEmpty(metaJson))
                {
                    return false;
                }
                Dictionary<string, object> meta = NebulaBridgeJson.Parse(metaJson) as Dictionary<string, object>;
                object raw;
                if (meta == null || !meta.TryGetValue("scale", out raw) || !(raw is double))
                {
                    return false;
                }
                scale = (double)raw;
                return true;
            }

            private static double RequireMetaScale(string metaJson)
            {
                double scale;
                if (!TryGetMetaScale(metaJson, out scale))
                {
                    throw NebulaBridgeException.InvalidArgument("scale requires meta {\"scale\":s}.");
                }
                return scale;
            }

            private static Dictionary<string, object> RequireObject(string argsJson)
            {
                Dictionary<string, object> args = NebulaBridgeJson.Parse(argsJson) as Dictionary<string, object>;
                if (args == null)
                {
                    throw NebulaBridgeException.InvalidArgument("Expected a JSON object for arguments.");
                }
                return args;
            }

            private static double[] AddScaled(double[] a, double[] b, double scale)
            {
                if (a.Length != b.Length)
                {
                    throw NebulaBridgeException.InvalidArgument("add_scaled requires vectors of equal length (" + a.Length + " vs " + b.Length + ").");
                }
                double[] r = new double[a.Length];
                for (int i = 0; i < r.Length; i++)
                {
                    r[i] = a[i] + scale * b[i];
                }
                return r;
            }

            private static double Dot(double[] a, double[] b)
            {
                if (a.Length != b.Length)
                {
                    throw NebulaBridgeException.InvalidArgument("dot requires vectors of equal length (" + a.Length + " vs " + b.Length + ").");
                }
                double sum = 0.0;
                for (int i = 0; i < a.Length; i++)
                {
                    sum += a[i] * b[i];
                }
                return sum;
            }

            private static double[] Stats(double[] values)
            {
                if (values.Length == 0)
                {
                    throw NebulaBridgeException.InvalidArgument("stats requires at least one value.");
                }
                double sum = 0.0;
                double min = values[0];
                double max = values[0];
                for (int i = 0; i < values.Length; i++)
                {
                    sum += values[i];
                    if (values[i] < min) min = values[i];
                    if (values[i] > max) max = values[i];
                }
                double mean = sum / values.Length;
                double sq = 0.0;
                for (int i = 0; i < values.Length; i++)
                {
                    double d = values[i] - mean;
                    sq += d * d;
                }
                return new double[] { values.Length, sum, mean, min, max, sq / values.Length };
            }
        }
    }

    // ------------------------------------------------------------------------------------------------
    // local_runtime: managed out-of-process worker, newline-delimited JSON-RPC over stdio
    // ------------------------------------------------------------------------------------------------

    public sealed class LocalRuntimeAdapter : INebulaAdapter
    {
        public const string AdapterKind = "local_runtime";

        public string Kind
        {
            get { return AdapterKind; }
        }

        public bool IsAvailable(NebulaBridgeAdapterSpec spec)
        {
            if (string.IsNullOrEmpty(spec.Command))
            {
                return false;
            }
            string resolved = ResolveCommand(spec);
            if (Path.IsPathRooted(resolved) || resolved.IndexOfAny(new char[] { '/', '\\' }) >= 0)
            {
                return File.Exists(resolved);
            }
            return true;
        }

        public INebulaSession Open(NebulaBridgeAdapterSpec spec, CosmosRuntimePolicy policy, string optionsJson)
        {
            NebulaBridgeCommon.GuardExperimental(spec, policy);
            if (string.IsNullOrEmpty(spec.Command))
            {
                throw NebulaBridgeException.Nebula("Nebula '" + spec.NebulaId + "' declares no local_runtime command.");
            }
            int timeout = NebulaBridgeCommon.ResolveTimeout(spec, policy, optionsJson);
            WorkerSession session = new WorkerSession(spec, policy, timeout);
            try
            {
                session.Start(optionsJson);
            }
            catch (Exception)
            {
                session.Dispose();
                throw;
            }
            return session;
        }

        internal static string ResolveCommand(NebulaBridgeAdapterSpec spec)
        {
            string command = spec.Command;
            if (!Path.IsPathRooted(command) && !string.IsNullOrEmpty(spec.RootDirectory))
            {
                string candidate = Path.Combine(spec.RootDirectory, command);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            return command;
        }

        private sealed class WorkerSession : INebulaSession
        {
            private const int MaxStderrChars = 8192;

            private readonly NebulaBridgeAdapterSpec _spec;
            private readonly CosmosRuntimePolicy _policy;
            private readonly int _timeoutMs;
            private readonly object _ioGate = new object();
            private readonly StringBuilder _stderr = new StringBuilder();
            private readonly BlockingCollection<string> _lines = new BlockingCollection<string>();
            private Process _process;
            private Thread _stdoutThread;
            private long _nextId;
            private bool _dead;
            private bool _disposed;

            public WorkerSession(NebulaBridgeAdapterSpec spec, CosmosRuntimePolicy policy, int timeoutMs)
            {
                _spec = spec;
                _policy = policy;
                _timeoutMs = timeoutMs;
            }

            public void Start(string optionsJson)
            {
                string command = ResolveCommand(_spec);
                string arguments = BuildArguments(ref command);

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = command;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = new UTF8Encoding(false);
                psi.StandardErrorEncoding = new UTF8Encoding(false);
                string cwd = _policy != null ? _policy.WorkingDirectory : null;
                if (string.IsNullOrEmpty(cwd) || !Directory.Exists(cwd))
                {
                    cwd = !string.IsNullOrEmpty(_spec.RootDirectory) && Directory.Exists(_spec.RootDirectory) ? _spec.RootDirectory : null;
                }
                if (cwd != null)
                {
                    psi.WorkingDirectory = cwd;
                }
                foreach (KeyValuePair<string, string> kv in _spec.Environment)
                {
                    psi.EnvironmentVariables[kv.Key] = kv.Value;
                }

                try
                {
                    _process = Process.Start(psi);
                }
                catch (Win32Exception ex)
                {
                    throw new NebulaBridgeException(NebulaBridgeException.KindNebulaError, "Could not launch worker for Nebula '" + _spec.NebulaId + "' (" + command + "): " + ex.Message, ex);
                }
                catch (InvalidOperationException ex)
                {
                    throw new NebulaBridgeException(NebulaBridgeException.KindNebulaError, "Could not launch worker for Nebula '" + _spec.NebulaId + "' (" + command + "): " + ex.Message, ex);
                }
                if (_process == null)
                {
                    throw NebulaBridgeException.Nebula("Could not launch worker for Nebula '" + _spec.NebulaId + "'.");
                }

                _process.ErrorDataReceived += OnStderrData;
                _process.BeginErrorReadLine();

                StreamReader stdout = _process.StandardOutput;
                _stdoutThread = new Thread(delegate() { PumpStdout(stdout); });
                _stdoutThread.IsBackground = true;
                _stdoutThread.Name = "era-nebula-stdout";
                _stdoutThread.Start();

                StringBuilder open = new StringBuilder();
                open.Append("{\"nebula\":").Append(NebulaBridgeJson.Quote(_spec.NebulaId));
                open.Append(",\"space\":").Append(NebulaBridgeJson.Quote(_spec.NebulaId));
                open.Append(",\"abi\":").Append(NebulaBridgeJson.Quote(NebulaBridgeAdapterSpec.AbiVersion));
                open.Append(",\"options\":").Append(NormalizeJsonOrNull(optionsJson)).Append('}');
                RoundTrip("open", open.ToString());
            }

            public string Info()
            {
                return NebulaBridgeCommon.BuildInfoJson(_spec);
            }

            public string Call(string method, string argsJson)
            {
                string p = "{\"method\":" + NebulaBridgeJson.Quote(method) + ",\"args\":" + NormalizeJsonOrNull(argsJson) + "}";
                object result = RoundTrip("call", p);
                return NebulaBridgeJson.Serialize(result);
            }

            public double[] CallBin(string method, double[] payload, string metaJson)
            {
                string p = "{\"method\":" + NebulaBridgeJson.Quote(method) + ",\"data\":" + NebulaBridgeJson.SerializeDoubles(payload) +
                           ",\"meta\":" + NormalizeJsonOrNull(metaJson) + "}";
                object result = RoundTrip("call_bin", p);
                List<object> list = result as List<object>;
                if (list == null)
                {
                    throw NebulaBridgeException.Nebula("Worker returned a non-array result for binary call '" + method + "'.");
                }
                double[] values = new double[list.Count];
                for (int i = 0; i < values.Length; i++)
                {
                    if (!(list[i] is double))
                    {
                        throw NebulaBridgeException.Nebula("Worker returned a non-numeric element in binary call '" + method + "'.");
                    }
                    values[i] = (double)list[i];
                }
                return values;
            }

            public void Dispose()
            {
                lock (_ioGate)
                {
                    if (_disposed)
                    {
                        return;
                    }
                    _disposed = true;
                    if (!_dead && _process != null)
                    {
                        try
                        {
                            _process.StandardInput.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"close\",\"params\":null}");
                            _process.StandardInput.Flush();
                            _process.StandardInput.Close();
                            _process.WaitForExit(500);
                        }
                        catch (IOException)
                        {
                            // Worker already gone.
                        }
                        catch (InvalidOperationException)
                        {
                            // Worker already gone.
                        }
                    }
                    Terminate();
                    _lines.Dispose();
                }
            }

            private string BuildArguments(ref string command)
            {
                List<string> parts = new List<string>();
                if (command.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    parts.Add(NebulaBridgeCommon.QuoteWindowsArgument(command));
                    command = "dotnet";
                }
                for (int i = 0; i < _spec.Arguments.Count; i++)
                {
                    parts.Add(NebulaBridgeCommon.QuoteWindowsArgument(_spec.Arguments[i]));
                }
                return string.Join(" ", parts.ToArray());
            }

            private static string NormalizeJsonOrNull(string json)
            {
                if (string.IsNullOrEmpty(json))
                {
                    return "null";
                }
                return NebulaBridgeJson.Serialize(NebulaBridgeJson.Parse(json));
            }

            private void OnStderrData(object sender, DataReceivedEventArgs e)
            {
                if (e.Data == null)
                {
                    return;
                }
                lock (_stderr)
                {
                    _stderr.Append(e.Data).Append('\n');
                    if (_stderr.Length > MaxStderrChars)
                    {
                        _stderr.Remove(0, _stderr.Length - MaxStderrChars);
                    }
                }
            }

            private string StderrTail()
            {
                lock (_stderr)
                {
                    return _stderr.ToString().Trim();
                }
            }

            private void PumpStdout(StreamReader reader)
            {
                try
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        {
                            string lenText = line.Substring("Content-Length:".Length).Trim();
                            int contentLength;
                            if (int.TryParse(lenText, NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength) &&
                                contentLength >= 0 && contentLength <= 16 * 1024 * 1024)
                            {
                                // Consume remaining header lines until blank separator line
                                string hdr;
                                while ((hdr = reader.ReadLine()) != null && hdr.Length > 0)
                                {
                                }
                                char[] chars = new char[contentLength];
                                int read = 0;
                                while (read < contentLength)
                                {
                                    int n = reader.Read(chars, read, contentLength - read);
                                    if (n <= 0)
                                    {
                                        break;
                                    }
                                    read += n;
                                }
                                if (read > 0)
                                {
                                    _lines.Add(new string(chars, 0, read));
                                }
                                continue;
                            }
                        }
                        if (line.Length > 0)
                        {
                            _lines.Add(line);
                        }
                    }
                }
                catch (IOException)
                {
                    // Pipe closed (worker exit / kill).
                }
                catch (ObjectDisposedException)
                {
                    // Session torn down.
                }
                catch (InvalidOperationException)
                {
                    // Collection completed/disposed during shutdown.
                }
                finally
                {
                    try
                    {
                        _lines.CompleteAdding();
                    }
                    catch (ObjectDisposedException)
                    {
                        // Disposed already.
                    }
                }
            }

            private object RoundTrip(string rpcMethod, string paramsJson)
            {
                lock (_ioGate)
                {
                    if (_disposed)
                    {
                        throw NebulaBridgeException.Nebula("Nebula session is closed.");
                    }
                    if (_dead)
                    {
                        throw NebulaBridgeException.Nebula("Nebula worker for '" + _spec.NebulaId + "' has terminated.");
                    }

                    long id = ++_nextId;
                    string request = "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture) +
                                     ",\"method\":" + NebulaBridgeJson.Quote(rpcMethod) + ",\"params\":" + paramsJson + "}";
                    try
                    {
                        _process.StandardInput.WriteLine(request);
                        _process.StandardInput.Flush();
                    }
                    catch (IOException ex)
                    {
                        throw FailWorker("worker stdin closed", ex);
                    }
                    catch (ObjectDisposedException ex)
                    {
                        throw FailWorker("worker stdin closed", ex);
                    }

                    Stopwatch clock = Stopwatch.StartNew();
                    while (true)
                    {
                        int remaining = _timeoutMs - (int)clock.ElapsedMilliseconds;
                        if (remaining <= 0)
                        {
                            Terminate();
                            throw NebulaBridgeException.Timeout("Nebula '" + _spec.NebulaId + "' call '" + rpcMethod + "' timed out after " + _timeoutMs + " ms." + StderrSuffix());
                        }

                        string line;
                        bool got;
                        try
                        {
                            got = _lines.TryTake(out line, remaining);
                        }
                        catch (ObjectDisposedException)
                        {
                            throw NebulaBridgeException.Nebula("Nebula session is closed.");
                        }
                        if (!got)
                        {
                            if (_lines.IsCompleted)
                            {
                                throw FailWorker("worker exited unexpectedly", null);
                            }
                            continue;
                        }

                        object parsed;
                        try
                        {
                            parsed = NebulaBridgeJson.Parse(line);
                        }
                        catch (NebulaBridgeException)
                        {
                            continue; // stray non-JSON stdout noise from the worker
                        }
                        Dictionary<string, object> response = parsed as Dictionary<string, object>;
                        if (response == null)
                        {
                            continue;
                        }
                        object idValue;
                        if (!response.TryGetValue("id", out idValue) || !(idValue is double) || (long)(double)idValue != id)
                        {
                            continue;
                        }

                        object errorValue;
                        if (response.TryGetValue("error", out errorValue) && errorValue != null)
                        {
                            throw MapRpcError(errorValue);
                        }
                        object result;
                        response.TryGetValue("result", out result);
                        return result;
                    }
                }
            }

            private NebulaBridgeException MapRpcError(object errorValue)
            {
                string kind = NebulaBridgeException.KindNebulaError;
                string message = "worker reported an error";
                Dictionary<string, object> map = errorValue as Dictionary<string, object>;
                if (map != null)
                {
                    object k;
                    object m;
                    if (map.TryGetValue("kind", out k) && k is string)
                    {
                        kind = (string)k;
                    }
                    if (map.TryGetValue("message", out m) && m is string)
                    {
                        message = (string)m;
                    }
                }
                else if (errorValue is string)
                {
                    message = (string)errorValue;
                }
                return new NebulaBridgeException(kind, message);
            }

            private NebulaBridgeException FailWorker(string reason, Exception inner)
            {
                int exitCode = 0;
                bool exited = false;
                try
                {
                    if (_process != null && _process.WaitForExit(250))
                    {
                        exited = true;
                        exitCode = _process.ExitCode;
                    }
                }
                catch (InvalidOperationException)
                {
                    // Process object unusable; fall through with generic message.
                }
                Terminate();
                string detail = exited ? (" (exit code " + exitCode + ")") : string.Empty;
                string message = "Nebula worker for '" + _spec.NebulaId + "' failed: " + reason + detail + "." + StderrSuffix();
                return inner == null
                    ? NebulaBridgeException.Nebula(message)
                    : new NebulaBridgeException(NebulaBridgeException.KindNebulaError, message, inner);
            }

            private string StderrSuffix()
            {
                string tail = StderrTail();
                return tail.Length == 0 ? string.Empty : (" Worker stderr: " + tail);
            }

            private void Terminate()
            {
                _dead = true;
                Process process = _process;
                if (process == null)
                {
                    return;
                }
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                        process.WaitForExit(2000);
                    }
                }
                catch (InvalidOperationException)
                {
                    // Already exited.
                }
                catch (Win32Exception)
                {
                    // Access denied / already exiting; nothing more we can do.
                }
                try
                {
                    process.Dispose();
                }
                catch (InvalidOperationException)
                {
                    // Already released.
                }
                _process = null;
            }
        }
    }

    // ------------------------------------------------------------------------------------------------
    // service: HTTP client adapter
    // ------------------------------------------------------------------------------------------------

    public sealed class ServiceAdapter : INebulaAdapter
    {
        public const string AdapterKind = "service";

        public string Kind
        {
            get { return AdapterKind; }
        }

        public bool IsAvailable(NebulaBridgeAdapterSpec spec)
        {
            Uri uri;
            return TryParseBase(spec.Url, out uri);
        }

        public INebulaSession Open(NebulaBridgeAdapterSpec spec, CosmosRuntimePolicy policy, string optionsJson)
        {
            NebulaBridgeCommon.GuardExperimental(spec, policy);
            Uri uri;
            if (!TryParseBase(spec.Url, out uri))
            {
                throw NebulaBridgeException.InvalidArgument("Nebula '" + spec.NebulaId + "' declares an invalid service url '" + spec.Url + "'.");
            }
            if (spec.Capabilities.Count > 0 && !spec.Capabilities.Contains("net"))
            {
                throw NebulaBridgeException.Nebula("Nebula '" + spec.NebulaId + "' uses a service adapter but does not declare the 'net' capability.");
            }
            return new ServiceSession(spec, uri, NebulaBridgeCommon.ResolveTimeout(spec, policy, optionsJson));
        }

        private static bool TryParseBase(string url, out Uri uri)
        {
            uri = null;
            if (string.IsNullOrEmpty(url))
            {
                return false;
            }
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                return false;
            }
            return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;
        }

        private sealed class ServiceSession : INebulaSession
        {
            private readonly NebulaBridgeAdapterSpec _spec;
            private readonly Uri _baseUri;
            private readonly int _timeoutMs;
            private bool _closed;

            public ServiceSession(NebulaBridgeAdapterSpec spec, Uri baseUri, int timeoutMs)
            {
                _spec = spec;
                _baseUri = baseUri;
                _timeoutMs = timeoutMs;
            }

            public string Info()
            {
                return NebulaBridgeCommon.BuildInfoJson(_spec);
            }

            public string Call(string method, string argsJson)
            {
                RequireOpen();
                string body = string.IsNullOrEmpty(argsJson) ? "null" : NebulaBridgeJson.Serialize(NebulaBridgeJson.Parse(argsJson));
                byte[] response = Post("call", method, Encoding.UTF8.GetBytes(body), "application/json", null);
                return Encoding.UTF8.GetString(response);
            }

            public double[] CallBin(string method, double[] payload, string metaJson)
            {
                RequireOpen();
                string meta = string.IsNullOrEmpty(metaJson) ? null : NebulaBridgeJson.Serialize(NebulaBridgeJson.Parse(metaJson));
                byte[] response = Post("call_bin", method, NebulaBridgeCommon.DoublesToBytes(payload), "application/octet-stream", meta);
                return NebulaBridgeCommon.BytesToDoubles(response, response.Length);
            }

            public void Dispose()
            {
                _closed = true;
            }

            private void RequireOpen()
            {
                if (_closed)
                {
                    throw NebulaBridgeException.Nebula("Nebula session is closed.");
                }
            }

            private Uri BuildTarget(string verb, string method)
            {
                string baseText = _baseUri.AbsoluteUri;
                if (!baseText.EndsWith("/", StringComparison.Ordinal))
                {
                    baseText += "/";
                }
                return new Uri(baseText + verb + "/" + Uri.EscapeDataString(method));
            }

            private string Who()
            {
                return "Nebula '" + _spec.NebulaId + "' service";
            }

            private NebulaBridgeException MapStatus(int code, string detail, string method)
            {
                string who = Who();
                string text = detail ?? string.Empty;
                if (text.Length > 300)
                {
                    text = text.Substring(0, 300);
                }
                string suffix = text.Trim().Length > 0 ? (": " + text.Trim()) : string.Empty;
                if (code == 404)
                {
                    return NebulaBridgeException.NotFound(who + " has no method '" + method + "' (HTTP 404)" + suffix);
                }
                if (code == 400 || code == 422)
                {
                    return NebulaBridgeException.InvalidArgument(who + " rejected the request (HTTP " + code + ")" + suffix);
                }
                if (code == 408 || code == 504)
                {
                    return NebulaBridgeException.Timeout(who + " timed out (HTTP " + code + ")" + suffix);
                }
                if (code == 401 || code == 403)
                {
                    return NebulaBridgeException.Nebula(who + " denied access (HTTP " + code + ")" + suffix);
                }
                return NebulaBridgeException.Nebula(who + " failed (HTTP " + code + ")" + suffix);
            }

#if NET5_0_OR_GREATER
            private byte[] Post(string verb, string method, byte[] body, string contentType, string meta)
            {
                Uri target = BuildTarget(verb, method);
                try
                {
                    using (HttpClient client = new HttpClient())
                    {
                        client.Timeout = TimeSpan.FromMilliseconds(_timeoutMs);
                        using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, target))
                        {
                            request.Content = new ByteArrayContent(body);
                            request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
                            request.Headers.TryAddWithoutValidation("User-Agent", "era-nebula/1");
                            if (meta != null)
                            {
                                string escapedMeta = Uri.EscapeDataString(meta);
                                request.Headers.TryAddWithoutValidation("X-Era-Nebula-Meta", escapedMeta);
                                request.Headers.TryAddWithoutValidation("X-Era-Space-Meta", escapedMeta);
                            }
                            using (HttpResponseMessage response = client.Send(request))
                            {
                                byte[] payload = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                                int code = (int)response.StatusCode;
                                if (code < 200 || code > 299)
                                {
                                    throw MapStatus(code, Encoding.UTF8.GetString(payload), method);
                                }
                                return payload;
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw NebulaBridgeException.Timeout(Who() + " call '" + method + "' timed out after " + _timeoutMs + " ms.");
                }
                catch (HttpRequestException ex)
                {
                    throw new NebulaBridgeException(NebulaBridgeException.KindIOError, Who() + " is unreachable: " + ex.Message, ex);
                }
                catch (IOException ex)
                {
                    throw new NebulaBridgeException(NebulaBridgeException.KindIOError, "Service I/O error for Nebula '" + _spec.NebulaId + "': " + ex.Message, ex);
                }
            }
#else
            private byte[] Post(string verb, string method, byte[] body, string contentType, string meta)
            {
                Uri target = BuildTarget(verb, method);
                try
                {
                    HttpWebRequest request = (HttpWebRequest)WebRequest.Create(target);
                    request.Method = "POST";
                    request.Timeout = _timeoutMs;
                    request.ReadWriteTimeout = _timeoutMs;
                    request.ContentType = contentType;
                    request.ContentLength = body.Length;
                    request.UserAgent = "era-nebula/1";
                    if (meta != null)
                    {
                        string escapedMeta = Uri.EscapeDataString(meta);
                        request.Headers["X-Era-Nebula-Meta"] = escapedMeta;
                        request.Headers["X-Era-Space-Meta"] = escapedMeta;
                    }
                    using (Stream requestStream = request.GetRequestStream())
                    {
                        requestStream.Write(body, 0, body.Length);
                    }
                    using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                    {
                        return ReadAll(response);
                    }
                }
                catch (WebException ex)
                {
                    throw MapWebException(ex, method);
                }
                catch (IOException ex)
                {
                    throw new NebulaBridgeException(NebulaBridgeException.KindIOError, "Service I/O error for Nebula '" + _spec.NebulaId + "': " + ex.Message, ex);
                }
            }

            private static byte[] ReadAll(WebResponse response)
            {
                using (Stream stream = response.GetResponseStream())
                {
                    if (stream == null)
                    {
                        return new byte[0];
                    }
                    using (MemoryStream buffer = new MemoryStream())
                    {
                        stream.CopyTo(buffer);
                        return buffer.ToArray();
                    }
                }
            }

            private NebulaBridgeException MapWebException(WebException ex, string method)
            {
                string who = Who();
                switch (ex.Status)
                {
                    case WebExceptionStatus.Timeout:
                        return NebulaBridgeException.Timeout(who + " call '" + method + "' timed out after " + _timeoutMs + " ms.");
                    case WebExceptionStatus.ProtocolError:
                        {
                            HttpWebResponse response = ex.Response as HttpWebResponse;
                            int code = response != null ? (int)response.StatusCode : 0;
                            string detail = string.Empty;
                            if (response != null)
                            {
                                try
                                {
                                    detail = Encoding.UTF8.GetString(ReadAll(response));
                                }
                                catch (IOException)
                                {
                                    detail = string.Empty;
                                }
                                response.Close();
                            }
                            return MapStatus(code, detail, method);
                        }
                    case WebExceptionStatus.ConnectFailure:
                    case WebExceptionStatus.NameResolutionFailure:
                    case WebExceptionStatus.ConnectionClosed:
                    case WebExceptionStatus.ReceiveFailure:
                    case WebExceptionStatus.SendFailure:
                        return new NebulaBridgeException(NebulaBridgeException.KindIOError, who + " is unreachable: " + ex.Message, ex);
                    default:
                        return new NebulaBridgeException(NebulaBridgeException.KindNebulaError, who + " request failed: " + ex.Message, ex);
                }
            }
#endif
        }
    }

    // ------------------------------------------------------------------------------------------------
    // native_ffi: skeleton (Phase 2 native C-ABI binaries)
    // ------------------------------------------------------------------------------------------------

    public sealed class NativeFfiAdapter : INebulaAdapter
    {
        public const string AdapterKind = "native_ffi";

        // Native invocation is wired in Phase 2. Until then a present, verified binary still yields a
        // clean NebulaError rather than loading unvetted code.
        private static readonly bool NativeCallsEnabled = false;

        public string Kind
        {
            get { return AdapterKind; }
        }

        public static string CurrentPlatformKey()
        {
            return NebulaPlatformArtifact.CurrentPlatformId();
        }

        public bool IsAvailable(NebulaBridgeAdapterSpec spec)
        {
            return NativeCallsEnabled && FindBinary(spec) != null;
        }

        public INebulaSession Open(NebulaBridgeAdapterSpec spec, CosmosRuntimePolicy policy, string optionsJson)
        {
            NebulaBridgeCommon.GuardExperimental(spec, policy);
            string platform = CurrentPlatformKey();
            string binary = FindBinary(spec);
            if (binary == null)
            {
                throw NebulaBridgeException.Nebula("Nebula '" + spec.NebulaId + "' has no native binary for platform '" + platform + "'. Reinstall a build that ships this platform.");
            }
            if (!string.IsNullOrEmpty(spec.NativeSha256))
            {
                string actual = ComputeSha256(binary);
                if (!string.Equals(actual, spec.NativeSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw NebulaBridgeException.Nebula("Native binary for Nebula '" + spec.NebulaId + "' failed SHA-256 verification.");
                }
            }
            if (!NativeCallsEnabled)
            {
                throw NebulaBridgeException.Nebula("native_ffi invocation for Nebula '" + spec.NebulaId + "' is not enabled in this ERA runtime (planned for Nebula Phase 2).");
            }
            throw NebulaBridgeException.Nebula("native_ffi invocation is unavailable.");
        }

        private static string FindBinary(NebulaBridgeAdapterSpec spec)
        {
            string relative;
            if (!spec.NativeBinaries.TryGetValue(CurrentPlatformKey(), out relative))
            {
                relative = spec.Library;
            }
            if (string.IsNullOrEmpty(relative))
            {
                return null;
            }
            string path = Path.IsPathRooted(relative) || string.IsNullOrEmpty(spec.RootDirectory)
                ? relative
                : Path.Combine(spec.RootDirectory, relative);
            return File.Exists(path) ? path : null;
        }

        private static string ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }
    }

    // ------------------------------------------------------------------------------------------------
    // Minimal JSON reader/writer (no external dependencies)
    // ------------------------------------------------------------------------------------------------

    internal static class NebulaBridgeJson
    {
        private const int MaxDepth = 64;

        public static string Quote(string value)
        {
            StringBuilder sb = new StringBuilder();
            AppendString(sb, value ?? string.Empty);
            return sb.ToString();
        }

        public static string FormatDouble(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return "null";
            }
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        public static string SerializeDoubles(double[] values)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(FormatDouble(values[i]));
            }
            sb.Append(']');
            return sb.ToString();
        }

        public static string Serialize(object value)
        {
            StringBuilder sb = new StringBuilder();
            Write(sb, value, 0);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object value, int depth)
        {
            if (depth > MaxDepth)
            {
                throw NebulaBridgeException.InvalidArgument("JSON nesting is too deep.");
            }
            if (value == null)
            {
                sb.Append("null");
            }
            else if (value is string)
            {
                AppendString(sb, (string)value);
            }
            else if (value is bool)
            {
                sb.Append((bool)value ? "true" : "false");
            }
            else if (value is double)
            {
                sb.Append(FormatDouble((double)value));
            }
            else if (value is List<object>)
            {
                List<object> list = (List<object>)value;
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    Write(sb, list[i], depth + 1);
                }
                sb.Append(']');
            }
            else if (value is Dictionary<string, object>)
            {
                Dictionary<string, object> map = (Dictionary<string, object>)value;
                sb.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in map)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    AppendString(sb, kv.Key);
                    sb.Append(':');
                    Write(sb, kv.Value, depth + 1);
                }
                sb.Append('}');
            }
            else
            {
                throw NebulaBridgeException.InvalidArgument("Unsupported JSON value type '" + value.GetType().Name + "'.");
            }
        }

        private static void AppendString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < ' ')
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        public static object Parse(string text)
        {
            if (text == null)
            {
                throw NebulaBridgeException.InvalidArgument("JSON text is null.");
            }
            int pos = 0;
            SkipWhitespace(text, ref pos);
            object value = ReadValue(text, ref pos, 0);
            SkipWhitespace(text, ref pos);
            if (pos != text.Length)
            {
                throw Fail(text, pos, "unexpected trailing characters");
            }
            return value;
        }

        public static bool TryGetOptionInt(string optionsJson, string key, out int value)
        {
            value = 0;
            if (string.IsNullOrEmpty(optionsJson))
            {
                return false;
            }
            Dictionary<string, object> map = Parse(optionsJson) as Dictionary<string, object>;
            object raw;
            if (map == null || !map.TryGetValue(key, out raw) || !(raw is double))
            {
                return false;
            }
            double d = (double)raw;
            if (d < 0.0 || d > int.MaxValue || Math.Floor(d) != d)
            {
                return false;
            }
            value = (int)d;
            return true;
        }

        public static double RequireDouble(Dictionary<string, object> map, string key)
        {
            object raw;
            if (!map.TryGetValue(key, out raw) || !(raw is double))
            {
                throw NebulaBridgeException.InvalidArgument("Missing or non-numeric argument '" + key + "'.");
            }
            return (double)raw;
        }

        public static double[] RequireDoubleArray(Dictionary<string, object> map, string key)
        {
            object raw;
            List<object> list;
            if (!map.TryGetValue(key, out raw) || (list = raw as List<object>) == null)
            {
                throw NebulaBridgeException.InvalidArgument("Missing or non-array argument '" + key + "'.");
            }
            double[] values = new double[list.Count];
            for (int i = 0; i < values.Length; i++)
            {
                if (!(list[i] is double))
                {
                    throw NebulaBridgeException.InvalidArgument("Argument '" + key + "' must contain only numbers.");
                }
                values[i] = (double)list[i];
            }
            return values;
        }

        private static NebulaBridgeException Fail(string text, int pos, string what)
        {
            return NebulaBridgeException.InvalidArgument("Invalid JSON at offset " + pos + ": " + what + ".");
        }

        private static void SkipWhitespace(string text, ref int pos)
        {
            while (pos < text.Length)
            {
                char c = text[pos];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                {
                    pos++;
                }
                else
                {
                    break;
                }
            }
        }

        private static object ReadValue(string text, ref int pos, int depth)
        {
            if (depth > MaxDepth)
            {
                throw Fail(text, pos, "nesting too deep");
            }
            if (pos >= text.Length)
            {
                throw Fail(text, pos, "unexpected end of input");
            }
            char c = text[pos];
            switch (c)
            {
                case '{':
                    return ReadObject(text, ref pos, depth);
                case '[':
                    return ReadArray(text, ref pos, depth);
                case '"':
                    return ReadString(text, ref pos);
                case 't':
                    ExpectLiteral(text, ref pos, "true");
                    return true;
                case 'f':
                    ExpectLiteral(text, ref pos, "false");
                    return false;
                case 'n':
                    ExpectLiteral(text, ref pos, "null");
                    return null;
                default:
                    if (c == '-' || (c >= '0' && c <= '9'))
                    {
                        return ReadNumber(text, ref pos);
                    }
                    throw Fail(text, pos, "unexpected character '" + c + "'");
            }
        }

        private static void ExpectLiteral(string text, ref int pos, string literal)
        {
            if (string.CompareOrdinal(text, pos, literal, 0, literal.Length) != 0)
            {
                throw Fail(text, pos, "invalid literal");
            }
            pos += literal.Length;
        }

        private static object ReadNumber(string text, ref int pos)
        {
            int start = pos;
            if (text[pos] == '-') pos++;
            while (pos < text.Length)
            {
                char c = text[pos];
                if ((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-')
                {
                    pos++;
                }
                else
                {
                    break;
                }
            }
            double value;
            if (!double.TryParse(text.Substring(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                throw Fail(text, start, "invalid number");
            }
            return value;
        }

        private static string ReadString(string text, ref int pos)
        {
            pos++; // opening quote
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                if (pos >= text.Length)
                {
                    throw Fail(text, pos, "unterminated string");
                }
                char c = text[pos++];
                if (c == '"')
                {
                    return sb.ToString();
                }
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (pos >= text.Length)
                {
                    throw Fail(text, pos, "unterminated escape");
                }
                char e = text[pos++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        {
                            int code;
                            if (pos + 4 > text.Length ||
                                !int.TryParse(text.Substring(pos, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                            {
                                throw Fail(text, pos, "invalid unicode escape");
                            }
                            sb.Append((char)code);
                            pos += 4;
                        }
                        break;
                    default:
                        throw Fail(text, pos, "invalid escape");
                }
            }
        }

        private static List<object> ReadArray(string text, ref int pos, int depth)
        {
            List<object> list = new List<object>();
            pos++; // [
            SkipWhitespace(text, ref pos);
            if (pos < text.Length && text[pos] == ']')
            {
                pos++;
                return list;
            }
            while (true)
            {
                SkipWhitespace(text, ref pos);
                list.Add(ReadValue(text, ref pos, depth + 1));
                SkipWhitespace(text, ref pos);
                if (pos >= text.Length)
                {
                    throw Fail(text, pos, "unterminated array");
                }
                char c = text[pos++];
                if (c == ']')
                {
                    return list;
                }
                if (c != ',')
                {
                    throw Fail(text, pos, "expected ',' or ']'");
                }
            }
        }

        private static Dictionary<string, object> ReadObject(string text, ref int pos, int depth)
        {
            Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.Ordinal);
            pos++; // {
            SkipWhitespace(text, ref pos);
            if (pos < text.Length && text[pos] == '}')
            {
                pos++;
                return map;
            }
            while (true)
            {
                SkipWhitespace(text, ref pos);
                if (pos >= text.Length || text[pos] != '"')
                {
                    throw Fail(text, pos, "expected object key");
                }
                string key = ReadString(text, ref pos);
                SkipWhitespace(text, ref pos);
                if (pos >= text.Length || text[pos] != ':')
                {
                    throw Fail(text, pos, "expected ':'");
                }
                pos++;
                SkipWhitespace(text, ref pos);
                map[key] = ReadValue(text, ref pos, depth + 1);
                SkipWhitespace(text, ref pos);
                if (pos >= text.Length)
                {
                    throw Fail(text, pos, "unterminated object");
                }
                char c = text[pos++];
                if (c == '}')
                {
                    return map;
                }
                if (c != ',')
                {
                    throw Fail(text, pos, "expected ',' or '}'");
                }
            }
        }
    }
}
