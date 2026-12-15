using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
#if !NET5_0_OR_GREATER
using System.Net;
#endif
using System.Text;

namespace Era.M1.Loader
{
    public class SpaceManagerException : Exception
    {
        public SpaceManagerException(string message)
            : base(message)
        {
        }

        public SpaceManagerException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public class SpaceUsageException : Exception
    {
        public SpaceUsageException(string message)
            : base(message)
        {
        }

        public SpaceUsageException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public sealed class SpaceInstallOptions
    {
        public bool Frozen;
        public bool Offline;
        public bool NoExperimental;
        public bool Global;
        public bool DryRun;
        public string Adapter;
        public string ExpectedSha256;
        public string SpaceHomeOverride;
        public List<string> ExtraSourceDirs = new List<string>();
    }

    public sealed class SpaceInstallResult
    {
        public SpaceManifest Manifest;
        public SpaceLockEntry LockEntry;
        public SpaceIndexEntry IndexEntry;
        public string InstalledPath;
        public bool WasAlreadyInstalled;
        public bool DryRun;
        public List<SpaceInstallResult> Dependencies = new List<SpaceInstallResult>();
    }

    public sealed class SpaceUnloadOptions
    {
        public bool Purge;
        public bool Global;
        public bool DryRun;
        public string SpaceHomeOverride;
    }

    public sealed class SpaceUnloadResult
    {
        public string Id;
        public string Version;
        public bool RemovedFromManifest;
        public bool RemovedFromIndex;
        public bool PurgedFromStore;
        public List<string> PrunedDependencies = new List<string>();
    }

    public sealed class SpaceSyncOptions
    {
        public bool Frozen;
        public bool Offline;
        public bool NoExperimental;
        public bool DryRun;
        public string SourceDirectory;
        public string SpaceHomeOverride;
    }

    public sealed class SpaceSyncResult
    {
        public int VerifiedCount;
        public int InstalledCount;
        public List<string> SyncedIds = new List<string>();
        public List<string> Warnings = new List<string>();
    }

    public sealed class SpaceDoctorSpaceReport
    {
        public string Id;
        public string Version;
        public string AbiVersion;
        public string Adapter;
        public string Path;
        public bool Experimental;
        public bool Ok;
        public List<string> Issues = new List<string>();

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
            o.Set("id", Id ?? string.Empty);
            o.Set("version", Version ?? string.Empty);
            o.Set("abiVersion", AbiVersion ?? string.Empty);
            o.Set("adapter", Adapter ?? string.Empty);
            o.Set("path", Path ?? string.Empty);
            o.Set("experimental", Experimental);
            o.Set("ok", Ok);
            o.Set("issues", new List<string>(Issues ?? new List<string>()));
            return o;
        }
    }

    public sealed class SpaceDoctorReport
    {
        public bool Ok;
        public string AbiVersion = SpaceManifest.CurrentAbiVersion;
        public string SpaceHome;
        public string ProjectRoot;
        public int CheckedCount;
        public List<string> Errors = new List<string>();
        public List<string> Warnings = new List<string>();
        public List<SpaceDoctorSpaceReport> Spaces = new List<SpaceDoctorSpaceReport>();

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
            o.Set("ok", Ok);
            o.Set("abiVersion", AbiVersion ?? SpaceManifest.CurrentAbiVersion);
            o.Set("spaceHome", SpaceHome ?? string.Empty);
            o.Set("projectRoot", ProjectRoot ?? string.Empty);
            o.Set("checked", (long)CheckedCount);
            o.Set("errors", new List<string>(Errors ?? new List<string>()));
            o.Set("warnings", new List<string>(Warnings ?? new List<string>()));
            var list = new List<object>();
            for (int i = 0; i < Spaces.Count; i++)
            {
                list.Add(Spaces[i].ToJsonObject());
            }
            o.Set("spaces", list);
            return o;
        }

        public string ToJson()
        {
            return SpaceJson.Serialize(ToJsonObject());
        }
    }

    public sealed class SpaceCleanResult
    {
        public int StagingRemoved;
        public int CacheRemoved;
        public int StoreRemoved;
        public List<string> RemovedPaths = new List<string>();
    }

    public sealed class SpaceInitResult
    {
        public string TargetDirectory;
        public string SpaceId;
        public bool IsProjectManifest;
        public List<string> CreatedFiles = new List<string>();
    }

    public sealed class SpaceListItem
    {
        public string Id;
        public string Version;
        public string Adapter;
        public string Path;
        public bool Experimental;
        public bool Direct;
        public bool Global;
        public List<string> Aliases = new List<string>();

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
            o.Set("id", Id ?? string.Empty);
            o.Set("version", Version ?? string.Empty);
            o.Set("adapter", Adapter ?? string.Empty);
            o.Set("path", Path ?? string.Empty);
            o.Set("experimental", Experimental);
            o.Set("direct", Direct);
            o.Set("global", Global);
            o.Set("aliases", new List<string>(Aliases ?? new List<string>()));
            return o;
        }
    }

    public sealed class SpaceInfoReport
    {
        public string Query;
        public string Id;
        public bool Installed;
        public SpaceIndexEntry IndexEntry;
        public SpaceManifest Manifest;
        public SpaceCatalogEntry CatalogEntry;

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
            o.Set("query", Query ?? string.Empty);
            o.Set("id", Id ?? string.Empty);
            o.Set("installed", Installed);
            if (Manifest != null)
            {
                o.Set("version", Manifest.Version ?? string.Empty);
                o.Set("abiVersion", Manifest.AbiVersion ?? string.Empty);
                o.Set("description", Manifest.Description ?? string.Empty);
                o.Set("experimental", Manifest.Experimental);
                o.Set("aliases", new List<string>(Manifest.Aliases ?? new List<string>()));
                o.Set("exports", Manifest.Exports);
                if (Manifest.Adapter != null)
                {
                    o.Set("adapter", Manifest.Adapter.Kind ?? string.Empty);
                }
                if (Manifest.Capabilities != null && Manifest.Capabilities.Count > 0)
                {
                    o.Set("capabilities", new List<string>(Manifest.Capabilities));
                }
            }
            else if (CatalogEntry != null)
            {
                o.Set("description", CatalogEntry.Description ?? string.Empty);
                o.Set("category", CatalogEntry.Category ?? string.Empty);
                o.Set("experimental", CatalogEntry.Experimental);
                o.Set("builtin", CatalogEntry.Builtin);
                o.Set("aliases", new List<string>(CatalogEntry.Aliases));
                o.Set("exports", new List<string>(CatalogEntry.Exports));
                o.Set("defaultAdapter", CatalogEntry.DefaultAdapterKind ?? string.Empty);
            }
            if (IndexEntry != null)
            {
                o.Set("path", IndexEntry.Path ?? string.Empty);
                o.Set("activeAdapter", IndexEntry.Adapter ?? string.Empty);
            }
            o.Set("loadCommand", SpaceCatalog.GetLoadHint(Id ?? Query));
            return o;
        }
    }

    /// <summary>
    /// Pure-BCL ZIP extractor supporting Stored (0) and Deflate (8) entries,
    /// Central Directory parsing (compatible with data-descriptor streams),
    /// IEEE CRC-32 validation, and Zip-Slip path hardening.
    /// Zero references beyond System / System.IO.Compression.
    /// </summary>
    public static class SpaceZipArchive
    {
        private const uint LocalFileHeaderSig = 0x04034B50u;
        private const uint CentralDirHeaderSig = 0x02014B50u;
        private const uint EndOfCentralDirSig = 0x06054B50u;
        private const long MaxTotalUncompressedBytes = 256L * 1024L * 1024L;
        private const int MaxEntryCount = 16384;

        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                {
                    if ((c & 1u) != 0u)
                    {
                        c = 0xEDB88320u ^ (c >> 1);
                    }
                    else
                    {
                        c = c >> 1;
                    }
                }
                table[i] = c;
            }
            return table;
        }

        public static uint ComputeCrc32(byte[] data, int offset, int count)
        {
            uint crc = 0xFFFFFFFFu;
            int end = offset + count;
            for (int i = offset; i < end; i++)
            {
                crc = CrcTable[(crc ^ data[i]) & 0xFFu] ^ (crc >> 8);
            }
            return crc ^ 0xFFFFFFFFu;
        }

        public static void Extract(string zipPath, string destinationDirectory)
        {
            if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath))
            {
                throw new SpaceManagerException("ZIP archive not found: " + (zipPath ?? "<null>"));
            }
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(zipPath);
            }
            catch (IOException ex)
            {
                throw new SpaceManagerException("Cannot read ZIP archive '" + zipPath + "': " + ex.Message, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new SpaceManagerException("Cannot read ZIP archive '" + zipPath + "': " + ex.Message, ex);
            }
            ExtractBytes(bytes, destinationDirectory, zipPath);
        }

        public static void ExtractBytes(byte[] zipBytes, string destinationDirectory, string sourceLabel)
        {
            if (zipBytes == null || zipBytes.Length < 22)
            {
                throw new SpaceManagerException("Invalid or truncated ZIP archive '" + (sourceLabel ?? "<memory>") + "'.");
            }
            string destFull = Path.GetFullPath(destinationDirectory);
            if (!Directory.Exists(destFull))
            {
                Directory.CreateDirectory(destFull);
            }
            string destPrefix = destFull.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? destFull
                : destFull + Path.DirectorySeparatorChar;

            int eocdOffset = FindEndOfCentralDirectory(zipBytes);
            if (eocdOffset < 0)
            {
                throw new SpaceManagerException("Not a valid ZIP archive (End of Central Directory missing): " + (sourceLabel ?? "<memory>"));
            }

            ushort diskNum = ReadUInt16LE(zipBytes, eocdOffset + 4);
            ushort cdDisk = ReadUInt16LE(zipBytes, eocdOffset + 6);
            ushort entryCount = ReadUInt16LE(zipBytes, eocdOffset + 10);
            uint cdSize = ReadUInt32LE(zipBytes, eocdOffset + 12);
            uint cdOffset = ReadUInt32LE(zipBytes, eocdOffset + 16);

            if (diskNum != 0 || cdDisk != 0)
            {
                throw new SpaceManagerException("Multi-disk ZIP archives are not supported.");
            }
            if (entryCount == 0xFFFF || cdSize == 0xFFFFFFFFu || cdOffset == 0xFFFFFFFFu)
            {
                throw new SpaceManagerException("ZIP64 archives are not supported.");
            }
            if (entryCount > MaxEntryCount)
            {
                throw new SpaceManagerException("ZIP archive exceeds maximum allowed entry count.");
            }
            if ((long)cdOffset + (long)cdSize > zipBytes.Length)
            {
                throw new SpaceManagerException("ZIP Central Directory extends past end of file.");
            }

            long totalUncompressed = 0;
            int pos = (int)cdOffset;
            int cdEnd = (int)(cdOffset + cdSize);

            for (int i = 0; i < entryCount; i++)
            {
                if (pos + 46 > cdEnd)
                {
                    throw new SpaceManagerException("Truncated ZIP Central Directory entry.");
                }
                uint sig = ReadUInt32LE(zipBytes, pos);
                if (sig != CentralDirHeaderSig)
                {
                    throw new SpaceManagerException("Corrupt ZIP Central Directory header signature.");
                }

                ushort flags = ReadUInt16LE(zipBytes, pos + 8);
                ushort method = ReadUInt16LE(zipBytes, pos + 10);
                uint expectedCrc = ReadUInt32LE(zipBytes, pos + 16);
                uint compSize = ReadUInt32LE(zipBytes, pos + 20);
                uint uncompSize = ReadUInt32LE(zipBytes, pos + 24);
                ushort nameLen = ReadUInt16LE(zipBytes, pos + 28);
                ushort extraLen = ReadUInt16LE(zipBytes, pos + 30);
                ushort commentLen = ReadUInt16LE(zipBytes, pos + 32);
                uint localHeaderOffset = ReadUInt32LE(zipBytes, pos + 42);

                if ((flags & 0x0001) != 0)
                {
                    throw new SpaceManagerException("Encrypted ZIP entries are not supported.");
                }
                if (pos + 46 + nameLen + extraLen + commentLen > cdEnd)
                {
                    throw new SpaceManagerException("Truncated ZIP Central Directory entry metadata.");
                }

                string rawName = Encoding.UTF8.GetString(zipBytes, pos + 46, nameLen);
                pos += 46 + nameLen + extraLen + commentLen;

                string normalized = rawName.Replace('\\', '/');
                bool isDir = normalized.EndsWith("/", StringComparison.Ordinal);
                string trimmed = isDir ? normalized.TrimEnd('/') : normalized;
                if (trimmed.Length == 0)
                {
                    continue;
                }
                if (!SpacePathResolver.IsSafeRelativePath(trimmed))
                {
                    throw new SpaceManagerException("Unsafe path in ZIP archive: '" + rawName + "'.");
                }
                string outPath = SpacePathResolver.CombineRelative(destFull, trimmed);
                if (outPath == null || !outPath.StartsWith(destPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    throw new SpaceManagerException("ZIP entry escapes destination directory: '" + rawName + "'.");
                }

                if (isDir)
                {
                    if (!Directory.Exists(outPath))
                    {
                        Directory.CreateDirectory(outPath);
                    }
                    continue;
                }

                if ((long)localHeaderOffset + 30 > zipBytes.Length)
                {
                    throw new SpaceManagerException("ZIP Local File Header out of bounds for '" + rawName + "'.");
                }
                if (ReadUInt32LE(zipBytes, (int)localHeaderOffset) != LocalFileHeaderSig)
                {
                    throw new SpaceManagerException("Invalid ZIP Local File Header signature for '" + rawName + "'.");
                }
                ushort lfhNameLen = ReadUInt16LE(zipBytes, (int)localHeaderOffset + 26);
                ushort lfhExtraLen = ReadUInt16LE(zipBytes, (int)localHeaderOffset + 28);
                long dataOffset = (long)localHeaderOffset + 30 + lfhNameLen + lfhExtraLen;
                if (dataOffset + compSize > zipBytes.Length)
                {
                    throw new SpaceManagerException("ZIP entry payload out of bounds for '" + rawName + "'.");
                }

                totalUncompressed += uncompSize;
                if (totalUncompressed > MaxTotalUncompressedBytes)
                {
                    throw new SpaceManagerException("ZIP archive exceeds maximum allowed uncompressed size.");
                }

                byte[] content;
                if (method == 0)
                {
                    if (compSize != uncompSize)
                    {
                        throw new SpaceManagerException("Stored ZIP entry size mismatch for '" + rawName + "'.");
                    }
                    content = new byte[uncompSize];
                    if (uncompSize > 0)
                    {
                        Buffer.BlockCopy(zipBytes, (int)dataOffset, content, 0, (int)uncompSize);
                    }
                }
                else if (method == 8)
                {
                    content = InflateEntry(zipBytes, (int)dataOffset, (int)compSize, (int)uncompSize, rawName);
                }
                else
                {
                    throw new SpaceManagerException(
                        string.Format(CultureInfo.InvariantCulture, "Unsupported ZIP compression method {0} for '{1}' (only Stored=0 and Deflate=8 are supported).", method, rawName));
                }

                uint actualCrc = ComputeCrc32(content, 0, content.Length);
                if (actualCrc != expectedCrc)
                {
                    throw new SpaceManagerException("CRC-32 mismatch while extracting '" + rawName + "' from ZIP archive.");
                }

                string parentDir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                {
                    Directory.CreateDirectory(parentDir);
                }
                File.WriteAllBytes(outPath, content);
            }
        }

        private static byte[] InflateEntry(byte[] zipBytes, int offset, int compSize, int expectedUncompSize, string entryName)
        {
            using (var input = new MemoryStream(zipBytes, offset, compSize, false))
            using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream(expectedUncompSize > 0 ? expectedUncompSize : 0))
            {
                byte[] buffer = new byte[16384];
                long written = 0;
                int read;
                try
                {
                    while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        written += read;
                        if (written > MaxTotalUncompressedBytes)
                        {
                            throw new SpaceManagerException("Decompressed ZIP entry '" + entryName + "' exceeds maximum size limit.");
                        }
                        output.Write(buffer, 0, read);
                    }
                }
                catch (InvalidDataException ex)
                {
                    throw new SpaceManagerException("Corrupt deflate stream for ZIP entry '" + entryName + "': " + ex.Message, ex);
                }
                byte[] result = output.ToArray();
                if (result.Length != expectedUncompSize)
                {
                    throw new SpaceManagerException("Uncompressed size mismatch for ZIP entry '" + entryName + "'.");
                }
                return result;
            }
        }

        private static int FindEndOfCentralDirectory(byte[] data)
        {
            int minOffset = Math.Max(0, data.Length - 22 - 65535);
            for (int i = data.Length - 22; i >= minOffset; i--)
            {
                if (ReadUInt32LE(data, i) == EndOfCentralDirSig)
                {
                    ushort commentLen = ReadUInt16LE(data, i + 20);
                    if (i + 22 + commentLen == data.Length)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        private static ushort ReadUInt16LE(byte[] data, int offset)
        {
            return (ushort)(data[offset] | (data[offset + 1] << 8));
        }

        private static uint ReadUInt32LE(byte[] data, int offset)
        {
            return (uint)data[offset]
                | ((uint)data[offset + 1] << 8)
                | ((uint)data[offset + 2] << 16)
                | ((uint)data[offset + 3] << 24);
        }
    }

    /// <summary>
    /// Package, lockfile, store, verification, and lifecycle manager for Era Spaces.
    /// </summary>
    public static class SpaceManager
    {
        public const string RegistryUrlEnvVar = "ERA_SPACE_REGISTRY_URL";
        public const string ExtraSourcesEnvVar = "ERA_SPACE_SOURCES";
        private const string DefaultGitHubReleaseBase = "https://github.com/aisdop/era-spaces/releases/download";

        private sealed class ResolvedSource
        {
            public string SourceDisplay;
            public string LocalDirectory;
            public string LocalZipPath;
            public string RemoteUrl;
        }

        public static string ResolveSpaceHome(string spaceHomeOverride)
        {
            if (!string.IsNullOrEmpty(spaceHomeOverride))
            {
                return Path.GetFullPath(spaceHomeOverride);
            }
            return SpacePathResolver.GetSpaceHome();
        }

        public static string ResolveProjectRoot(string projectDir, bool createIfMissing)
        {
            string baseDir = string.IsNullOrEmpty(projectDir) ? Directory.GetCurrentDirectory() : Path.GetFullPath(projectDir);
            if (File.Exists(SpacePathResolver.GetProjectManifestPath(baseDir)) ||
                File.Exists(SpacePathResolver.GetProjectIndexPath(baseDir)))
            {
                return baseDir;
            }
            string found = SpacePathResolver.FindProjectRoot(baseDir);
            if (found != null)
            {
                return found;
            }
            return createIfMissing ? baseDir : null;
        }

        public static SpaceProjectManifest LoadOrCreateProjectManifest(string projectRoot)
        {
            string path = SpacePathResolver.GetProjectManifestPath(projectRoot);
            if (File.Exists(path))
            {
                return SpaceProjectManifest.Load(path);
            }
            var manifest = new SpaceProjectManifest();
            manifest.Name = Path.GetFileName(projectRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(manifest.Name))
            {
                manifest.Name = "era-project";
            }
            return manifest;
        }

        public static SpaceLockfile LoadLockfile(string projectRoot)
        {
            return SpaceLockfile.LoadOrEmpty(SpacePathResolver.GetLockfilePath(projectRoot));
        }

        public static SpaceProjectIndex LoadProjectIndex(string projectRoot)
        {
            return SpaceProjectIndex.LoadForProject(projectRoot);
        }

        public static SpaceProjectIndex LoadGlobalActiveIndex(string spaceHome)
        {
            return SpaceProjectIndex.Load(SpacePathResolver.GetActiveIndexPath(spaceHome));
        }

        /// <summary>
        /// Computes a deterministic SHA-256 hash over every file in a Space directory
        /// (paths sorted ordinally with '/' separators, paired with each file's SHA-256).
        /// </summary>
        public static string ComputeDirectorySha256(string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                throw new SpaceManagerException("Directory does not exist: " + (directory ?? "<null>"));
            }
            string rootFull = Path.GetFullPath(directory);
            var relPaths = new List<string>();
            CollectRelativeFiles(rootFull, rootFull, relPaths);
            relPaths.Sort(StringComparer.Ordinal);

            var sb = new StringBuilder();
            for (int i = 0; i < relPaths.Count; i++)
            {
                string rel = relPaths[i];
                string full = SpacePathResolver.CombineRelative(rootFull, rel);
                string fileHash = SpaceJson.Sha256HexOfFile(full);
                sb.Append(rel).Append('\n').Append(fileHash).Append('\n');
            }
            return SpaceJson.Sha256HexOfString(sb.ToString());
        }

        private static void CollectRelativeFiles(string rootFull, string currentDir, List<string> relPaths)
        {
            string[] files = Directory.GetFiles(currentDir);
            for (int i = 0; i < files.Length; i++)
            {
                string rel = MakeRelativePath(rootFull, files[i]);
                relPaths.Add(rel);
            }
            string[] dirs = Directory.GetDirectories(currentDir);
            for (int i = 0; i < dirs.Length; i++)
            {
                CollectRelativeFiles(rootFull, dirs[i], relPaths);
            }
        }

        private static string MakeRelativePath(string rootFull, string fullPath)
        {
            string prefix = rootFull.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? rootFull
                : rootFull + Path.DirectorySeparatorChar;
            string rel = fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? fullPath.Substring(prefix.Length)
                : fullPath;
            return rel.Replace('\\', '/');
        }

        public static SpaceInstallResult InstallFromSource(
            string aliasOrId,
            string versionConstraint,
            string sourceOverride,
            string projectDir,
            SpaceInstallOptions options)
        {
            SpaceInstallOptions opts = options ?? new SpaceInstallOptions();
            if (string.IsNullOrEmpty(aliasOrId) || aliasOrId.Trim().Length == 0)
            {
                throw new SpaceUsageException("Space name is required.");
            }
            string requestedName = aliasOrId.Trim();
            string constraint = string.IsNullOrEmpty(versionConstraint) ? "*" : versionConstraint.Trim();
            if (!SpaceVersionConstraint.IsValid(constraint))
            {
                throw new SpaceUsageException("Invalid version constraint '" + constraint + "' for Space '" + requestedName + "'.");
            }
            if (!string.IsNullOrEmpty(opts.ExpectedSha256) && !SpaceJson.IsSha256Hex(opts.ExpectedSha256))
            {
                throw new SpaceUsageException("Invalid --sha256 digest (expected 64 hex characters).");
            }

            string spaceHome = ResolveSpaceHome(opts.SpaceHomeOverride);
            string projectRoot = opts.Global ? null : ResolveProjectRoot(projectDir, true);

            SpaceProjectManifest projectManifest = null;
            SpaceLockfile lockfile = null;
            SpaceProjectIndex index = null;
            bool effectiveNoExperimental = opts.NoExperimental;

            if (!opts.Global)
            {
                projectManifest = LoadOrCreateProjectManifest(projectRoot);
                if (!projectManifest.AllowExperimental)
                {
                    effectiveNoExperimental = true;
                }
                lockfile = LoadLockfile(projectRoot);
                index = LoadProjectIndex(projectRoot);
            }
            else
            {
                index = LoadGlobalActiveIndex(spaceHome);
            }

            string canonicalId = ResolveCanonicalOrCustomId(requestedName, sourceOverride, projectRoot, spaceHome, opts.ExtraSourceDirs);

            if (opts.Frozen)
            {
                if (opts.Global)
                {
                    throw new SpaceManagerException("--frozen requires a project lockfile (era.space.lock) and cannot be combined with --global.");
                }
                string lockPath = SpacePathResolver.GetLockfilePath(projectRoot);
                if (!File.Exists(lockPath))
                {
                    throw new SpaceManagerException("Frozen mode requires '" + lockPath + "', which does not exist.");
                }
                SpaceLockEntry locked = lockfile.Find(canonicalId);
                if (locked == null)
                {
                    throw new SpaceManagerException("Space '" + canonicalId + "' is not present in era.space.lock (frozen mode forbids modifying the lockfile).");
                }
                if (!SpaceVersionConstraint.Satisfies(locked.Version, constraint))
                {
                    throw new SpaceManagerException("Locked version '" + locked.Version + "' for '" + canonicalId + "' does not satisfy constraint '" + constraint + "'.");
                }
            }

            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var installedMap = new Dictionary<string, SpaceInstallResult>(StringComparer.Ordinal);
            var extraDirs = new List<string>(opts.ExtraSourceDirs ?? new List<string>());
            if (!string.IsNullOrEmpty(sourceOverride))
            {
                string parent = TryGetLocalParentDirectory(sourceOverride, projectDir);
                if (!string.IsNullOrEmpty(parent))
                {
                    extraDirs.Add(parent);
                }
            }

            SpaceInstallResult rootResult = InstallRecursive(
                canonicalId,
                requestedName,
                constraint,
                sourceOverride,
                true,
                projectRoot,
                projectDir,
                spaceHome,
                opts,
                effectiveNoExperimental,
                projectManifest,
                lockfile,
                index,
                extraDirs,
                visiting,
                installedMap);

            if (!opts.DryRun)
            {
                if (opts.Global)
                {
                    index.Save(SpacePathResolver.GetActiveIndexPath(spaceHome));
                }
                else if (!opts.Frozen)
                {
                    projectManifest.Spaces[rootResult.Manifest.Id] = constraint;
                    if (!string.IsNullOrEmpty(opts.Adapter))
                    {
                        projectManifest.Adapters[rootResult.Manifest.Id] = opts.Adapter;
                    }
                    if (!string.IsNullOrEmpty(sourceOverride))
                    {
                        projectManifest.Sources[rootResult.Manifest.Id] = sourceOverride;
                    }
                    projectManifest.Save(SpacePathResolver.GetProjectManifestPath(projectRoot));
                    lockfile.Save(SpacePathResolver.GetLockfilePath(projectRoot));
                    index.Save(SpacePathResolver.GetProjectIndexPath(projectRoot));
                }
                else
                {
                    index.Save(SpacePathResolver.GetProjectIndexPath(projectRoot));
                }
            }

            return rootResult;
        }

        private static SpaceInstallResult InstallRecursive(
            string canonicalId,
            string requestedName,
            string constraint,
            string sourceOverride,
            bool isDirect,
            string projectRoot,
            string workingDir,
            string spaceHome,
            SpaceInstallOptions opts,
            bool effectiveNoExperimental,
            SpaceProjectManifest projectManifest,
            SpaceLockfile lockfile,
            SpaceProjectIndex index,
            List<string> extraSourceDirs,
            HashSet<string> visiting,
            Dictionary<string, SpaceInstallResult> installedMap)
        {
            SpaceInstallResult existing;
            if (installedMap.TryGetValue(canonicalId, out existing))
            {
                if (!SpaceVersionConstraint.Satisfies(existing.Manifest.Version, constraint))
                {
                    throw new SpaceManagerException("Version conflict for Space '" + canonicalId + "': installed '" + existing.Manifest.Version + "' does not satisfy '" + constraint + "'.");
                }
                return existing;
            }
            if (!visiting.Add(canonicalId))
            {
                throw new SpaceManagerException("Circular Space dependency detected involving '" + canonicalId + "'.");
            }

            string stagingDir = null;
            try
            {
                string effectiveSource = sourceOverride;
                if (string.IsNullOrEmpty(effectiveSource) && projectManifest != null && projectManifest.Sources != null)
                {
                    string mapped;
                    if (projectManifest.Sources.TryGetValue(canonicalId, out mapped))
                    {
                        effectiveSource = mapped;
                    }
                }

                SpaceLockEntry lockedEntry = (lockfile != null) ? lockfile.Find(canonicalId) : null;
                if (opts.Frozen && lockedEntry != null)
                {
                    string frozenDir = SpacePathResolver.GetInstallDirectory(spaceHome, lockedEntry.Id, lockedEntry.Version);
                    if (Directory.Exists(frozenDir))
                    {
                        SpaceManifest frozenManifest = SpaceManifest.LoadFromDirectory(frozenDir);
                        ValidateManifestForInstall(frozenManifest, canonicalId, requestedName, constraint, opts.Adapter, effectiveNoExperimental);
                        VerifyManifestFileHashes(frozenManifest, frozenDir);
                        string actualTreeHash = ComputeDirectorySha256(frozenDir);
                        if (!string.IsNullOrEmpty(lockedEntry.Sha256) &&
                            !string.Equals(actualTreeHash, lockedEntry.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new SpaceManagerException("Integrity failure (tamper detected) for locked Space '" + lockedEntry.Id + "@" + lockedEntry.Version + "': expected SHA-256 " + lockedEntry.Sha256 + ", got " + actualTreeHash + ".");
                        }
                        if (!string.IsNullOrEmpty(opts.ExpectedSha256) &&
                            !string.Equals(actualTreeHash, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(lockedEntry.ArchiveSha256, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new SpaceManagerException("SHA-256 mismatch for Space '" + lockedEntry.Id + "'.");
                        }
                        SpaceIndexEntry frozenIndex = SpaceIndexEntry.FromManifest(frozenManifest, frozenDir, lockedEntry.Adapter);
                        if (!opts.DryRun)
                        {
                            index.Upsert(frozenIndex);
                        }
                        var frozenResult = new SpaceInstallResult();
                        frozenResult.Manifest = frozenManifest;
                        frozenResult.LockEntry = lockedEntry;
                        frozenResult.IndexEntry = frozenIndex;
                        frozenResult.InstalledPath = frozenDir;
                        frozenResult.WasAlreadyInstalled = true;
                        frozenResult.DryRun = opts.DryRun;
                        installedMap[frozenManifest.Id] = frozenResult;
                        foreach (KeyValuePair<string, string> dep in frozenManifest.Dependencies)
                        {
                            SpaceInstallResult depRes = InstallRecursive(
                                dep.Key, dep.Key, dep.Value, null, false,
                                projectRoot, workingDir, spaceHome, opts, effectiveNoExperimental,
                                projectManifest, lockfile, index, extraSourceDirs, visiting, installedMap);
                            frozenResult.Dependencies.Add(depRes);
                        }
                        return frozenResult;
                    }
                    if (string.IsNullOrEmpty(effectiveSource) && !string.IsNullOrEmpty(lockedEntry.Source) &&
                        !lockedEntry.Source.StartsWith("store:", StringComparison.Ordinal))
                    {
                        effectiveSource = lockedEntry.Source;
                    }
                }

                ResolvedSource resolved = ResolveSource(canonicalId, requestedName, constraint, effectiveSource, projectRoot, workingDir, spaceHome, extraSourceDirs, opts.Offline);

                string stagingRoot = SpacePathResolver.GetStagingDirectory(spaceHome);
                if (!Directory.Exists(stagingRoot))
                {
                    Directory.CreateDirectory(stagingRoot);
                }
                stagingDir = Path.Combine(stagingRoot, SanitizePathSegment(canonicalId) + "-" + Guid.NewGuid().ToString("N").Substring(0, 12));
                Directory.CreateDirectory(stagingDir);

                string archiveSha256 = null;
                string stagedSpaceRoot;

                if (!string.IsNullOrEmpty(resolved.LocalDirectory))
                {
                    CopyDirectory(resolved.LocalDirectory, stagingDir);
                    stagedSpaceRoot = LocateSpaceRootInDirectory(stagingDir, resolved.LocalDirectory);
                }
                else if (!string.IsNullOrEmpty(resolved.LocalZipPath))
                {
                    archiveSha256 = SpaceJson.Sha256HexOfFile(resolved.LocalZipPath);
                    if (isDirect && !string.IsNullOrEmpty(opts.ExpectedSha256) &&
                        !string.Equals(archiveSha256, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new SpaceManagerException(
                            "SHA-256 checksum mismatch for archive '" + resolved.LocalZipPath + "': expected " + opts.ExpectedSha256 + ", got " + archiveSha256 + ".");
                    }
                    SpaceZipArchive.Extract(resolved.LocalZipPath, stagingDir);
                    stagedSpaceRoot = LocateSpaceRootInDirectory(stagingDir, resolved.LocalZipPath);
                }
                else if (!string.IsNullOrEmpty(resolved.RemoteUrl))
                {
                    if (opts.Offline)
                    {
                        throw new SpaceManagerException("Cannot download Space '" + canonicalId + "' from '" + resolved.RemoteUrl + "' while --offline is active.");
                    }
                    string cacheDir = SpacePathResolver.GetCacheDirectory(spaceHome);
                    if (!Directory.Exists(cacheDir))
                    {
                        Directory.CreateDirectory(cacheDir);
                    }
                    string cacheFile = Path.Combine(cacheDir, SanitizePathSegment(canonicalId) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".zip");
                    try
                    {
                        DownloadFile(resolved.RemoteUrl, cacheFile);
                        archiveSha256 = SpaceJson.Sha256HexOfFile(cacheFile);
                        if (isDirect && !string.IsNullOrEmpty(opts.ExpectedSha256) &&
                            !string.Equals(archiveSha256, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new SpaceManagerException(
                                "SHA-256 checksum mismatch for downloaded archive '" + resolved.RemoteUrl + "': expected " + opts.ExpectedSha256 + ", got " + archiveSha256 + ".");
                        }
                        SpaceZipArchive.Extract(cacheFile, stagingDir);
                        stagedSpaceRoot = LocateSpaceRootInDirectory(stagingDir, resolved.RemoteUrl);
                    }
                    finally
                    {
                        TryDeleteFile(cacheFile);
                    }
                }
                else
                {
                    throw new SpaceManagerException("No source could be resolved for Space '" + canonicalId + "'.");
                }

                SpaceManifest manifest = SpaceManifest.LoadFromDirectory(stagedSpaceRoot);
                string preferredAdapter = opts.Adapter;
                if (string.IsNullOrEmpty(preferredAdapter) && projectManifest != null && projectManifest.Adapters != null)
                {
                    string mappedAdapter;
                    if (projectManifest.Adapters.TryGetValue(manifest.Id, out mappedAdapter))
                    {
                        preferredAdapter = mappedAdapter;
                    }
                }

                SpaceAdapterSpec selectedAdapter = ValidateManifestForInstall(manifest, canonicalId, requestedName, constraint, preferredAdapter, effectiveNoExperimental);
                VerifyManifestFileHashes(manifest, stagedSpaceRoot);

                string treeSha256 = ComputeDirectorySha256(stagedSpaceRoot);
                if (isDirect && string.IsNullOrEmpty(archiveSha256) && !string.IsNullOrEmpty(opts.ExpectedSha256) &&
                    !string.Equals(treeSha256, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new SpaceManagerException(
                        "SHA-256 checksum mismatch for Space '" + manifest.Id + "': expected " + opts.ExpectedSha256 + ", got " + treeSha256 + ".");
                }
                if (opts.Frozen && lockedEntry != null)
                {
                    if (!string.Equals(manifest.Version, lockedEntry.Version, StringComparison.Ordinal))
                    {
                        throw new SpaceManagerException("Frozen mode version mismatch for '" + manifest.Id + "': locked " + lockedEntry.Version + ", source has " + manifest.Version + ".");
                    }
                    if (!string.IsNullOrEmpty(lockedEntry.Sha256) &&
                        !string.Equals(treeSha256, lockedEntry.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new SpaceManagerException("Frozen mode SHA-256 mismatch for '" + manifest.Id + "': locked " + lockedEntry.Sha256 + ", got " + treeSha256 + ".");
                    }
                }

                string targetDir = SpacePathResolver.GetInstallDirectory(spaceHome, manifest.Id, manifest.Version);
                bool alreadyInstalled = false;

                if (!opts.DryRun)
                {
                    alreadyInstalled = PromoteStagedDirectory(stagedSpaceRoot, targetDir, treeSha256);
                    manifest.RootDirectory = targetDir;
                }

                var depIds = new List<string>();
                foreach (KeyValuePair<string, string> dep in manifest.Dependencies)
                {
                    depIds.Add(dep.Key);
                }
                depIds.Sort(StringComparer.Ordinal);

                var lockEntry = new SpaceLockEntry();
                lockEntry.Id = manifest.Id;
                lockEntry.Version = manifest.Version;
                lockEntry.Requested = constraint;
                lockEntry.Source = resolved.SourceDisplay;
                lockEntry.Sha256 = treeSha256;
                lockEntry.ArchiveSha256 = archiveSha256;
                lockEntry.Adapter = selectedAdapter.Kind;
                lockEntry.AbiVersion = manifest.AbiVersion;
                lockEntry.Experimental = manifest.IsExperimental(selectedAdapter);
                lockEntry.Direct = isDirect || (projectManifest != null && projectManifest.Spaces.ContainsKey(manifest.Id));
                lockEntry.Dependencies = depIds;

                SpaceIndexEntry indexEntry = SpaceIndexEntry.FromManifest(manifest, targetDir, selectedAdapter.Kind);

                if (!opts.DryRun)
                {
                    if (lockfile != null && !opts.Frozen)
                    {
                        lockfile.Upsert(lockEntry);
                    }
                    index.Upsert(indexEntry);
                }

                var result = new SpaceInstallResult();
                result.Manifest = manifest;
                result.LockEntry = lockEntry;
                result.IndexEntry = indexEntry;
                result.InstalledPath = targetDir;
                result.WasAlreadyInstalled = alreadyInstalled;
                result.DryRun = opts.DryRun;
                installedMap[manifest.Id] = result;

                foreach (KeyValuePair<string, string> dep in manifest.Dependencies)
                {
                    SpaceInstallResult depRes = InstallRecursive(
                        dep.Key, dep.Key, dep.Value, null, false,
                        projectRoot, workingDir, spaceHome, opts, effectiveNoExperimental,
                        projectManifest, lockfile, index, extraSourceDirs, visiting, installedMap);
                    result.Dependencies.Add(depRes);
                }

                return result;
            }
            finally
            {
                visiting.Remove(canonicalId);
                if (!string.IsNullOrEmpty(stagingDir))
                {
                    TryDeleteDirectory(stagingDir);
                }
            }
        }

        private static SpaceAdapterSpec ValidateManifestForInstall(
            SpaceManifest manifest,
            string expectedId,
            string requestedName,
            string constraint,
            string preferredAdapter,
            bool noExperimental)
        {
            List<string> errors = manifest.Validate();
            if (errors.Count > 0)
            {
                throw new SpaceManagerException("Invalid space.json for '" + (manifest.Id ?? requestedName) + "': " + string.Join("; ", errors.ToArray()));
            }
            if (!string.Equals(manifest.AbiVersion, SpaceManifest.CurrentAbiVersion, StringComparison.Ordinal))
            {
                throw new SpaceManagerException("Incompatible Space ABI '" + manifest.AbiVersion + "' (expected '" + SpaceManifest.CurrentAbiVersion + "').");
            }
            if (!string.IsNullOrEmpty(expectedId) &&
                !string.Equals(manifest.Id, expectedId, StringComparison.OrdinalIgnoreCase) &&
                !manifest.MatchesName(requestedName))
            {
                throw new SpaceManagerException("Manifest id '" + manifest.Id + "' does not match requested Space '" + requestedName + "'.");
            }
            if (!SpaceVersionConstraint.Satisfies(manifest.Version, constraint))
            {
                throw new SpaceManagerException("Space '" + manifest.Id + "' version '" + manifest.Version + "' does not satisfy constraint '" + constraint + "'.");
            }

            SpaceAdapterSpec selected;
            if (!string.IsNullOrEmpty(preferredAdapter))
            {
                selected = manifest.SelectAdapter(preferredAdapter);
                if (selected == null)
                {
                    throw new SpaceManagerException("Space '" + manifest.Id + "' does not provide adapter '" + preferredAdapter + "'.");
                }
            }
            else
            {
                selected = manifest.Adapter;
            }
            if (selected == null)
            {
                throw new SpaceManagerException("Space '" + manifest.Id + "' has no adapter configured.");
            }
            if (noExperimental && manifest.IsExperimental(selected))
            {
                throw new SpaceManagerException("Space '" + manifest.Id + "' (adapter '" + selected.Kind + "') is experimental and blocked by --no-experimental.");
            }
            foreach (KeyValuePair<string, string> export in manifest.Exports)
            {
                string facadePath = SpacePathResolver.CombineRelative(manifest.RootDirectory, export.Value);
                if (facadePath == null || !File.Exists(facadePath))
                {
                    throw new SpaceManagerException("Space '" + manifest.Id + "' export '" + export.Key + "' references missing facade '" + export.Value + "'.");
                }
            }
            return selected;
        }

        private static void VerifyManifestFileHashes(SpaceManifest manifest, string rootDir)
        {
            if (manifest.Files != null)
            {
                foreach (KeyValuePair<string, string> kv in manifest.Files)
                {
                    string filePath = SpacePathResolver.CombineRelative(rootDir, kv.Key);
                    if (filePath == null || !File.Exists(filePath))
                    {
                        throw new SpaceManagerException("Space '" + manifest.Id + "' is missing integrity-tracked file '" + kv.Key + "'.");
                    }
                    string actual = SpaceJson.Sha256HexOfFile(filePath);
                    if (!string.Equals(actual, kv.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new SpaceManagerException(
                            "SHA-256 mismatch for file '" + kv.Key + "' in Space '" + manifest.Id + "': expected " + kv.Value + ", got " + actual + ".");
                    }
                }
            }
            List<SpaceAdapterSpec> adapters = manifest.AllAdapters();
            for (int i = 0; i < adapters.Count; i++)
            {
                if (adapters[i].Platforms == null)
                {
                    continue;
                }
                for (int p = 0; p < adapters[i].Platforms.Count; p++)
                {
                    SpacePlatformArtifact art = adapters[i].Platforms[p];
                    if (string.IsNullOrEmpty(art.Path) || string.IsNullOrEmpty(art.Sha256))
                    {
                        continue;
                    }
                    string artPath = SpacePathResolver.CombineRelative(rootDir, art.Path);
                    if (artPath != null && File.Exists(artPath))
                    {
                        string actual = SpaceJson.Sha256HexOfFile(artPath);
                        if (!string.Equals(actual, art.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new SpaceManagerException(
                                "SHA-256 mismatch for platform artifact '" + art.Path + "' in Space '" + manifest.Id + "': expected " + art.Sha256 + ", got " + actual + ".");
                        }
                    }
                }
            }
        }

        private static bool PromoteStagedDirectory(string stagedSpaceRoot, string targetDir, string newTreeSha256)
        {
            string parentDir = Path.GetDirectoryName(targetDir);
            if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }
            if (Directory.Exists(targetDir))
            {
                try
                {
                    string existingHash = ComputeDirectorySha256(targetDir);
                    if (string.Equals(existingHash, newTreeSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch (IOException)
                {
                }
                catch (SpaceManagerException)
                {
                }

                string backupDir = targetDir + ".old-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                Directory.Move(targetDir, backupDir);
                try
                {
                    Directory.Move(stagedSpaceRoot, targetDir);
                }
                catch
                {
                    if (!Directory.Exists(targetDir) && Directory.Exists(backupDir))
                    {
                        Directory.Move(backupDir, targetDir);
                    }
                    throw;
                }
                TryDeleteDirectory(backupDir);
                return false;
            }
            Directory.Move(stagedSpaceRoot, targetDir);
            return false;
        }

        private static string LocateSpaceRootInDirectory(string extractDir, string sourceLabel)
        {
            if (File.Exists(Path.Combine(extractDir, SpaceManifest.FileName)))
            {
                return extractDir;
            }
            string[] files = Directory.GetFiles(extractDir);
            string[] subdirs = Directory.GetDirectories(extractDir);
            if (files.Length == 0 && subdirs.Length == 1 &&
                File.Exists(Path.Combine(subdirs[0], SpaceManifest.FileName)))
            {
                return subdirs[0];
            }
            throw new SpaceManagerException("Source '" + sourceLabel + "' does not contain a '" + SpaceManifest.FileName + "' manifest.");
        }

        private static string ResolveCanonicalOrCustomId(
            string requestedName,
            string sourceOverride,
            string projectRoot,
            string spaceHome,
            List<string> extraSourceDirs)
        {
            SpaceCatalogEntry cat;
            if (SpaceCatalog.TryResolve(requestedName, out cat))
            {
                return cat.Id;
            }
            if (!string.IsNullOrEmpty(sourceOverride))
            {
                return requestedName;
            }
            string localProbe = FindLocalSpacePath(requestedName, requestedName, "*", projectRoot, projectRoot, spaceHome, extraSourceDirs);
            if (localProbe != null)
            {
                return requestedName;
            }
            string storeProbe = FindInstalledVersionInStore(spaceHome, requestedName, "*");
            if (storeProbe != null)
            {
                return requestedName;
            }
            throw new SpaceUsageException(SpaceCatalog.FormatUnknownSpaceMessage(requestedName));
        }

        private static ResolvedSource ResolveSource(
            string canonicalId,
            string requestedName,
            string constraint,
            string sourceOverride,
            string projectRoot,
            string workingDir,
            string spaceHome,
            List<string> extraSourceDirs,
            bool offline)
        {
            if (!string.IsNullOrEmpty(sourceOverride))
            {
                if (IsHttpUrl(sourceOverride))
                {
                    var remote = new ResolvedSource();
                    remote.SourceDisplay = sourceOverride;
                    remote.RemoteUrl = sourceOverride;
                    return remote;
                }
                string fullSource = ResolveLocalPath(sourceOverride, workingDir ?? projectRoot);
                if (Directory.Exists(fullSource))
                {
                    if (File.Exists(Path.Combine(fullSource, SpaceManifest.FileName)))
                    {
                        var dirRes = new ResolvedSource();
                        dirRes.SourceDisplay = fullSource;
                        dirRes.LocalDirectory = fullSource;
                        return dirRes;
                    }
                    // Also allow --from <spaces-parent-dir> containing <id>/ or <id>.zip
                    string nested = ProbeDirectoryForSpace(fullSource, canonicalId, requestedName, constraint);
                    if (nested != null)
                    {
                        return BuildLocalResolvedSource(nested);
                    }
                    throw new SpaceManagerException("Directory '" + fullSource + "' does not contain '" + SpaceManifest.FileName + "' or Space '" + canonicalId + "'.");
                }
                if (File.Exists(fullSource))
                {
                    var zipRes = new ResolvedSource();
                    zipRes.SourceDisplay = fullSource;
                    zipRes.LocalZipPath = fullSource;
                    return zipRes;
                }
                throw new SpaceManagerException("Specified source path does not exist: " + sourceOverride);
            }

            string localPath = FindLocalSpacePath(canonicalId, requestedName, constraint, projectRoot, workingDir, spaceHome, extraSourceDirs);
            if (localPath != null)
            {
                return BuildLocalResolvedSource(localPath);
            }

            string existingInStore = FindInstalledVersionInStore(spaceHome, canonicalId, constraint);
            if (existingInStore != null)
            {
                var storeRes = new ResolvedSource();
                storeRes.SourceDisplay = "store:" + canonicalId;
                storeRes.LocalDirectory = existingInStore;
                return storeRes;
            }

            if (offline)
            {
                throw new SpaceManagerException(
                    "Space '" + canonicalId + "' was not found in local sources or store while --offline is active. Provide --from <dir|zip> or install it first.");
            }

            string remoteUrl = BuildRemoteReleaseUrl(canonicalId, constraint);
            if (!string.IsNullOrEmpty(remoteUrl))
            {
                var remote = new ResolvedSource();
                remote.SourceDisplay = remoteUrl;
                remote.RemoteUrl = remoteUrl;
                return remote;
            }

            throw new SpaceManagerException(
                "No local source found for Space '" + canonicalId + "' (version '" + constraint + "'). Provide --from <dir|zip|url> or pin an exact version for GitHub Releases.");
        }

        private static ResolvedSource BuildLocalResolvedSource(string path)
        {
            var r = new ResolvedSource();
            r.SourceDisplay = path;
            if (Directory.Exists(path))
            {
                r.LocalDirectory = path;
            }
            else
            {
                r.LocalZipPath = path;
            }
            return r;
        }

        private static string BuildRemoteReleaseUrl(string canonicalId, string constraint)
        {
            SpaceVersion pinned;
            if (!SpaceVersion.TryParse(constraint, out pinned))
            {
                return null;
            }
            string registryBase = Environment.GetEnvironmentVariable(RegistryUrlEnvVar);
            string baseUrl = (!string.IsNullOrEmpty(registryBase) && registryBase.Trim().Length > 0)
                ? registryBase.Trim().TrimEnd('/')
                : DefaultGitHubReleaseBase;
            return baseUrl + "/" + canonicalId + "-v" + pinned.Original + "/" + canonicalId + "-" + pinned.Original + ".zip";
        }

        private static string FindLocalSpacePath(
            string canonicalId,
            string requestedName,
            string constraint,
            string projectRoot,
            string workingDir,
            string spaceHome,
            List<string> extraSourceDirs)
        {
            var searchRoots = new List<string>();
            if (extraSourceDirs != null)
            {
                for (int i = 0; i < extraSourceDirs.Count; i++)
                {
                    AddSearchRoot(searchRoots, extraSourceDirs[i]);
                }
            }
            string envSources = Environment.GetEnvironmentVariable(ExtraSourcesEnvVar);
            if (!string.IsNullOrEmpty(envSources))
            {
                string[] parts = envSources.Split(new char[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    AddSearchRoot(searchRoots, parts[i]);
                }
            }
            AddAncestorSpacesDirs(searchRoots, workingDir);
            AddAncestorSpacesDirs(searchRoots, projectRoot);
            string eraRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
            if (!string.IsNullOrEmpty(eraRoot))
            {
                AddSearchRoot(searchRoots, Path.Combine(eraRoot, "spaces"));
            }
            AddAncestorSpacesDirs(searchRoots, Directory.GetCurrentDirectory());
            AddAncestorSpacesDirs(searchRoots, AppDomain.CurrentDomain.BaseDirectory);
            if (!string.IsNullOrEmpty(spaceHome))
            {
                AddSearchRoot(searchRoots, Path.Combine(spaceHome, "sources"));
            }

            for (int i = 0; i < searchRoots.Count; i++)
            {
                string found = ProbeDirectoryForSpace(searchRoots[i], canonicalId, requestedName, constraint);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        private static void AddAncestorSpacesDirs(List<string> roots, string startDir)
        {
            if (string.IsNullOrEmpty(startDir))
            {
                return;
            }
            string dir;
            try
            {
                dir = Path.GetFullPath(startDir);
            }
            catch (ArgumentException)
            {
                return;
            }
            int guard = 0;
            while (!string.IsNullOrEmpty(dir) && guard++ < 16)
            {
                string candidate = Path.Combine(dir, "spaces");
                if (Directory.Exists(candidate))
                {
                    AddSearchRoot(roots, candidate);
                }
                DirectoryInfo parent = Directory.GetParent(dir);
                if (parent == null)
                {
                    break;
                }
                dir = parent.FullName;
            }
        }

        private static void AddSearchRoot(List<string> roots, string dir)
        {
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }
            string full;
            try
            {
                full = Path.GetFullPath(dir);
            }
            catch (ArgumentException)
            {
                return;
            }
            if (!Directory.Exists(full))
            {
                return;
            }
            for (int i = 0; i < roots.Count; i++)
            {
                if (string.Equals(roots[i], full, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            roots.Add(full);
        }

        private static string ProbeDirectoryForSpace(string dir, string canonicalId, string requestedName, string constraint)
        {
            string[] names = string.Equals(canonicalId, requestedName, StringComparison.OrdinalIgnoreCase)
                ? new string[] { canonicalId }
                : new string[] { canonicalId, requestedName };

            for (int i = 0; i < names.Length; i++)
            {
                string sub = Path.Combine(dir, names[i]);
                if (Directory.Exists(sub) && File.Exists(Path.Combine(sub, SpaceManifest.FileName)))
                {
                    if (DirectoryMatchesConstraint(sub, canonicalId, constraint))
                    {
                        return sub;
                    }
                }
                string zip = Path.Combine(dir, names[i] + ".zip");
                if (File.Exists(zip))
                {
                    return zip;
                }
            }
            return null;
        }

        private static bool DirectoryMatchesConstraint(string spaceDir, string canonicalId, string constraint)
        {
            try
            {
                SpaceManifest m = SpaceManifest.LoadFromDirectory(spaceDir);
                return string.Equals(m.Id, canonicalId, StringComparison.OrdinalIgnoreCase) &&
                    SpaceVersionConstraint.Satisfies(m.Version, constraint);
            }
            catch (SpaceManifestException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        private static string FindInstalledVersionInStore(string spaceHome, string canonicalId, string constraint)
        {
            string idDir = Path.Combine(SpacePathResolver.GetStoreDirectory(spaceHome), canonicalId);
            if (!Directory.Exists(idDir))
            {
                return null;
            }
            string[] versionDirs = Directory.GetDirectories(idDir);
            string bestDir = null;
            string bestVersion = null;
            for (int i = 0; i < versionDirs.Length; i++)
            {
                string ver = Path.GetFileName(versionDirs[i]);
                if (!File.Exists(Path.Combine(versionDirs[i], SpaceManifest.FileName)))
                {
                    continue;
                }
                if (!SpaceVersionConstraint.Satisfies(ver, constraint))
                {
                    continue;
                }
                if (bestVersion == null || SpaceVersion.Compare(ver, bestVersion) > 0)
                {
                    bestVersion = ver;
                    bestDir = versionDirs[i];
                }
            }
            return bestDir;
        }

        public static SpaceUnloadResult Unload(string aliasOrId, string projectDir, SpaceUnloadOptions options)
        {
            SpaceUnloadOptions opts = options ?? new SpaceUnloadOptions();
            if (string.IsNullOrEmpty(aliasOrId) || aliasOrId.Trim().Length == 0)
            {
                throw new SpaceUsageException("Space name is required.");
            }
            string spaceHome = ResolveSpaceHome(opts.SpaceHomeOverride);
            string name = aliasOrId.Trim();

            var result = new SpaceUnloadResult();

            if (opts.Global)
            {
                SpaceProjectIndex active = LoadGlobalActiveIndex(spaceHome);
                SpaceIndexEntry entry;
                if (!active.TryFindSpace(name, out entry))
                {
                    if (!SpaceCatalog.IsKnownName(name))
                    {
                        throw new SpaceUsageException(SpaceCatalog.FormatUnknownSpaceMessage(name));
                    }
                    throw new SpaceManagerException("Space '" + name + "' is not loaded globally.");
                }
                result.Id = entry.Id;
                result.Version = entry.Version;
                result.RemovedFromIndex = true;
                if (!opts.DryRun)
                {
                    active.Remove(entry.Id);
                    active.Save(SpacePathResolver.GetActiveIndexPath(spaceHome));
                    if (opts.Purge && !string.IsNullOrEmpty(entry.Path) && Directory.Exists(entry.Path))
                    {
                        TryDeleteDirectory(entry.Path);
                        result.PurgedFromStore = !Directory.Exists(entry.Path);
                    }
                }
                return result;
            }

            string projectRoot = ResolveProjectRoot(projectDir, false);
            if (projectRoot == null)
            {
                if (!SpaceCatalog.IsKnownName(name))
                {
                    throw new SpaceUsageException(SpaceCatalog.FormatUnknownSpaceMessage(name));
                }
                throw new SpaceManagerException("No Space project (era.space.json) found in '" + (projectDir ?? Directory.GetCurrentDirectory()) + "'.");
            }

            SpaceProjectManifest manifest = LoadOrCreateProjectManifest(projectRoot);
            SpaceLockfile lockfile = LoadLockfile(projectRoot);
            SpaceProjectIndex index = LoadProjectIndex(projectRoot);

            string targetId = null;
            SpaceIndexEntry idxEntry;
            if (index.TryFindSpace(name, out idxEntry))
            {
                targetId = idxEntry.Id;
                result.Version = idxEntry.Version;
            }
            else
            {
                SpaceCatalogEntry cat;
                string probe = SpaceCatalog.TryResolve(name, out cat) ? cat.Id : name;
                if (manifest.Spaces.ContainsKey(probe) || lockfile.Find(probe) != null)
                {
                    targetId = probe;
                }
            }

            if (targetId == null)
            {
                if (!SpaceCatalog.IsKnownName(name))
                {
                    throw new SpaceUsageException(SpaceCatalog.FormatUnknownSpaceMessage(name));
                }
                throw new SpaceManagerException("Space '" + name + "' is not loaded in this project.");
            }

            result.Id = targetId;
            if (result.Version == null)
            {
                SpaceLockEntry le = lockfile.Find(targetId);
                if (le != null)
                {
                    result.Version = le.Version;
                }
            }

            bool inManifest = manifest.Spaces.ContainsKey(targetId);
            result.RemovedFromManifest = inManifest;
            result.RemovedFromIndex = idxEntry != null;

            // Determine reachable Spaces from remaining direct dependencies.
            var remainingDirect = new List<string>();
            foreach (KeyValuePair<string, string> kv in manifest.Spaces)
            {
                if (!string.Equals(kv.Key, targetId, StringComparison.Ordinal))
                {
                    remainingDirect.Add(kv.Key);
                }
            }
            var reachable = ComputeReachableLockIds(lockfile, remainingDirect);

            var toRemove = new List<string>();
            for (int i = 0; i < lockfile.Entries.Count; i++)
            {
                string id = lockfile.Entries[i].Id;
                if (!reachable.Contains(id))
                {
                    toRemove.Add(id);
                }
            }
            if (!toRemove.Contains(targetId))
            {
                toRemove.Add(targetId);
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                if (!string.Equals(toRemove[i], targetId, StringComparison.Ordinal))
                {
                    result.PrunedDependencies.Add(toRemove[i]);
                }
            }

            if (!opts.DryRun)
            {
                manifest.Spaces.Remove(targetId);
                manifest.Adapters.Remove(targetId);
                manifest.Sources.Remove(targetId);

                var purgePaths = new List<string>();
                for (int i = 0; i < toRemove.Count; i++)
                {
                    string remId = toRemove[i];
                    SpaceLockEntry le = lockfile.Find(remId);
                    if (le != null)
                    {
                        purgePaths.Add(SpacePathResolver.GetInstallDirectory(spaceHome, le.Id, le.Version));
                    }
                    lockfile.Remove(remId);
                    index.Remove(remId);
                }

                manifest.Save(SpacePathResolver.GetProjectManifestPath(projectRoot));
                lockfile.Save(SpacePathResolver.GetLockfilePath(projectRoot));
                index.Save(SpacePathResolver.GetProjectIndexPath(projectRoot));

                if (opts.Purge)
                {
                    SpaceProjectIndex globalActive = LoadGlobalActiveIndex(spaceHome);
                    var protectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < globalActive.Spaces.Count; i++)
                    {
                        if (!string.IsNullOrEmpty(globalActive.Spaces[i].Path))
                        {
                            protectedPaths.Add(Path.GetFullPath(globalActive.Spaces[i].Path));
                        }
                    }
                    for (int i = 0; i < purgePaths.Count; i++)
                    {
                        string p = Path.GetFullPath(purgePaths[i]);
                        if (!protectedPaths.Contains(p) && Directory.Exists(p))
                        {
                            TryDeleteDirectory(p);
                            if (string.Equals(p, Path.GetFullPath(SpacePathResolver.GetInstallDirectory(spaceHome, result.Id, result.Version ?? string.Empty)), StringComparison.OrdinalIgnoreCase))
                            {
                                result.PurgedFromStore = !Directory.Exists(p);
                            }
                        }
                    }
                }
            }

            return result;
        }

        private static HashSet<string> ComputeReachableLockIds(SpaceLockfile lockfile, List<string> roots)
        {
            var reachable = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            for (int i = 0; i < roots.Count; i++)
            {
                if (reachable.Add(roots[i]))
                {
                    queue.Enqueue(roots[i]);
                }
            }
            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                SpaceLockEntry e = lockfile.Find(id);
                if (e != null && e.Dependencies != null)
                {
                    for (int i = 0; i < e.Dependencies.Count; i++)
                    {
                        if (reachable.Add(e.Dependencies[i]))
                        {
                            queue.Enqueue(e.Dependencies[i]);
                        }
                    }
                }
            }
            return reachable;
        }

        public static SpaceSyncResult Sync(string projectDir, SpaceSyncOptions options)
        {
            SpaceSyncOptions opts = options ?? new SpaceSyncOptions();
            string spaceHome = ResolveSpaceHome(opts.SpaceHomeOverride);
            string projectRoot = ResolveProjectRoot(projectDir, false);
            if (projectRoot == null)
            {
                throw new SpaceManagerException("No Space project (era.space.json) found in '" + (projectDir ?? Directory.GetCurrentDirectory()) + "'.");
            }

            string manifestPath = SpacePathResolver.GetProjectManifestPath(projectRoot);
            if (!File.Exists(manifestPath))
            {
                throw new SpaceManagerException("Project manifest not found: " + manifestPath);
            }
            SpaceProjectManifest projectManifest = SpaceProjectManifest.Load(manifestPath);
            bool effectiveNoExperimental = opts.NoExperimental || !projectManifest.AllowExperimental;

            var syncResult = new SpaceSyncResult();
            string lockPath = SpacePathResolver.GetLockfilePath(projectRoot);

            if (opts.Frozen)
            {
                if (!File.Exists(lockPath))
                {
                    throw new SpaceManagerException("era space sync --frozen requires '" + lockPath + "', which does not exist.");
                }
                SpaceLockfile lockfile = SpaceLockfile.Load(lockPath);
                var index = new SpaceProjectIndex();

                // Verify era.space.json matches era.space.lock without drift.
                foreach (KeyValuePair<string, string> kv in projectManifest.Spaces)
                {
                    SpaceLockEntry locked = lockfile.Find(kv.Key);
                    if (locked == null)
                    {
                        throw new SpaceManagerException("Frozen sync failed: Space '" + kv.Key + "' in era.space.json is missing from era.space.lock.");
                    }
                    if (!SpaceVersionConstraint.Satisfies(locked.Version, kv.Value))
                    {
                        throw new SpaceManagerException("Frozen sync failed: locked '" + kv.Key + "@" + locked.Version + "' does not satisfy '" + kv.Value + "' in era.space.json.");
                    }
                }
                for (int i = 0; i < lockfile.Entries.Count; i++)
                {
                    SpaceLockEntry entry = lockfile.Entries[i];
                    if (entry.Direct && !projectManifest.Spaces.ContainsKey(entry.Id))
                    {
                        throw new SpaceManagerException("Frozen sync failed: direct lockfile entry '" + entry.Id + "' is no longer listed in era.space.json.");
                    }
                }

                // Verify every locked entry's store directory and hashes.
                for (int i = 0; i < lockfile.Entries.Count; i++)
                {
                    SpaceLockEntry entry = lockfile.Entries[i];
                    string installDir = SpacePathResolver.GetInstallDirectory(spaceHome, entry.Id, entry.Version);
                    if (!Directory.Exists(installDir))
                    {
                        var installOpts = new SpaceInstallOptions();
                        installOpts.Frozen = true;
                        installOpts.Offline = opts.Offline;
                        installOpts.NoExperimental = effectiveNoExperimental;
                        installOpts.DryRun = opts.DryRun;
                        installOpts.Adapter = entry.Adapter;
                        installOpts.SpaceHomeOverride = spaceHome;
                        if (!string.IsNullOrEmpty(opts.SourceDirectory))
                        {
                            installOpts.ExtraSourceDirs.Add(opts.SourceDirectory);
                        }
                        string syncSrc = (!string.IsNullOrEmpty(entry.Source) && !entry.Source.StartsWith("store:", StringComparison.Ordinal))
                            ? entry.Source
                            : null;
                        InstallFromSource(entry.Id, entry.Version, syncSrc, projectRoot, installOpts);
                        syncResult.InstalledCount++;
                    }
                    if (!opts.DryRun || Directory.Exists(installDir))
                    {
                        SpaceManifest m = SpaceManifest.LoadFromDirectory(installDir);
                        SpaceAdapterSpec adapter = ValidateManifestForInstall(m, entry.Id, entry.Id, entry.Version, entry.Adapter, effectiveNoExperimental);
                        VerifyManifestFileHashes(m, installDir);
                        string actualHash = ComputeDirectorySha256(installDir);
                        if (string.IsNullOrEmpty(entry.Sha256) ||
                            !string.Equals(actualHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new SpaceManagerException(
                                "Frozen sync failed: SHA-256 tamper/mismatch for '" + entry.Id + "@" + entry.Version + "': expected " + (entry.Sha256 ?? "<missing>") + ", got " + actualHash + ".");
                        }
                        index.Upsert(SpaceIndexEntry.FromManifest(m, installDir, adapter.Kind));
                    }
                    syncResult.VerifiedCount++;
                    syncResult.SyncedIds.Add(entry.Id);
                }

                if (!opts.DryRun)
                {
                    index.Save(SpacePathResolver.GetProjectIndexPath(projectRoot));
                }
                return syncResult;
            }

            // Non-frozen sync: install/verify all Spaces declared in era.space.json.
            var newLockfile = new SpaceLockfile();
            var newIndex = new SpaceProjectIndex();
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var installedMap = new Dictionary<string, SpaceInstallResult>(StringComparer.Ordinal);
            var extraDirs = new List<string>();
            if (!string.IsNullOrEmpty(opts.SourceDirectory))
            {
                extraDirs.Add(opts.SourceDirectory);
            }

            foreach (KeyValuePair<string, string> kv in projectManifest.Spaces)
            {
                var installOpts = new SpaceInstallOptions();
                installOpts.Frozen = false;
                installOpts.Offline = opts.Offline;
                installOpts.NoExperimental = effectiveNoExperimental;
                installOpts.DryRun = opts.DryRun;
                installOpts.SpaceHomeOverride = spaceHome;
                string preferredAdapter;
                if (projectManifest.Adapters.TryGetValue(kv.Key, out preferredAdapter))
                {
                    installOpts.Adapter = preferredAdapter;
                }
                string sourceOverride;
                projectManifest.Sources.TryGetValue(kv.Key, out sourceOverride);

                SpaceInstallResult res = InstallRecursive(
                    kv.Key, kv.Key, kv.Value, sourceOverride, true,
                    projectRoot, projectRoot, spaceHome, installOpts, effectiveNoExperimental,
                    projectManifest, newLockfile, newIndex, extraDirs, visiting, installedMap);
                if (res.WasAlreadyInstalled)
                {
                    syncResult.VerifiedCount++;
                }
                else
                {
                    syncResult.InstalledCount++;
                }
            }

            foreach (string id in installedMap.Keys)
            {
                syncResult.SyncedIds.Add(id);
            }
            syncResult.SyncedIds.Sort(StringComparer.Ordinal);

            if (!opts.DryRun)
            {
                newLockfile.Save(lockPath);
                newIndex.Save(SpacePathResolver.GetProjectIndexPath(projectRoot));
            }
            return syncResult;
        }

        public static List<SpaceInstallResult> Update(IList<string> names, string projectDir, SpaceInstallOptions options)
        {
            SpaceInstallOptions opts = options ?? new SpaceInstallOptions();
            if (opts.Frozen)
            {
                throw new SpaceManagerException("era space update cannot be run with --frozen.");
            }
            string projectRoot = ResolveProjectRoot(projectDir, false);
            if (projectRoot == null)
            {
                throw new SpaceManagerException("No Space project (era.space.json) found in '" + (projectDir ?? Directory.GetCurrentDirectory()) + "'.");
            }
            SpaceProjectManifest manifest = LoadOrCreateProjectManifest(projectRoot);
            var targets = new List<string>();
            if (names == null || names.Count == 0)
            {
                foreach (KeyValuePair<string, string> kv in manifest.Spaces)
                {
                    targets.Add(kv.Key);
                }
            }
            else
            {
                for (int i = 0; i < names.Count; i++)
                {
                    SpaceCatalogEntry cat;
                    string id = SpaceCatalog.TryResolve(names[i], out cat) ? cat.Id : names[i];
                    if (!manifest.Spaces.ContainsKey(id))
                    {
                        if (!SpaceCatalog.IsKnownName(names[i]))
                        {
                            throw new SpaceUsageException(SpaceCatalog.FormatUnknownSpaceMessage(names[i]));
                        }
                        throw new SpaceManagerException("Space '" + names[i] + "' is not listed in era.space.json.");
                    }
                    targets.Add(id);
                }
            }

            var results = new List<SpaceInstallResult>();
            for (int i = 0; i < targets.Count; i++)
            {
                string id = targets[i];
                string constraint = manifest.Spaces[id];
                string src;
                manifest.Sources.TryGetValue(id, out src);
                results.Add(InstallFromSource(id, constraint, src, projectRoot, opts));
            }
            return results;
        }

        public static List<SpaceListItem> List(string projectDir, bool includeGlobal, string spaceHomeOverride)
        {
            string spaceHome = ResolveSpaceHome(spaceHomeOverride);
            var items = new List<SpaceListItem>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            if (!includeGlobal)
            {
                string projectRoot = ResolveProjectRoot(projectDir, false);
                if (projectRoot != null)
                {
                    SpaceProjectManifest manifest = File.Exists(SpacePathResolver.GetProjectManifestPath(projectRoot))
                        ? SpaceProjectManifest.Load(SpacePathResolver.GetProjectManifestPath(projectRoot))
                        : new SpaceProjectManifest();
                    SpaceProjectIndex idx = LoadProjectIndex(projectRoot);
                    for (int i = 0; i < idx.Spaces.Count; i++)
                    {
                        SpaceIndexEntry e = idx.Spaces[i];
                        var item = new SpaceListItem();
                        item.Id = e.Id;
                        item.Version = e.Version;
                        item.Adapter = e.Adapter;
                        item.Path = e.Path;
                        item.Experimental = e.Experimental;
                        item.Direct = manifest.Spaces.ContainsKey(e.Id);
                        item.Global = false;
                        item.Aliases = new List<string>(e.Aliases ?? new List<string>());
                        items.Add(item);
                        seen.Add(e.Id);
                    }
                }
            }

            if (includeGlobal || items.Count == 0)
            {
                SpaceProjectIndex globalIdx = LoadGlobalActiveIndex(spaceHome);
                for (int i = 0; i < globalIdx.Spaces.Count; i++)
                {
                    SpaceIndexEntry e = globalIdx.Spaces[i];
                    if (seen.Contains(e.Id))
                    {
                        continue;
                    }
                    var item = new SpaceListItem();
                    item.Id = e.Id;
                    item.Version = e.Version;
                    item.Adapter = e.Adapter;
                    item.Path = e.Path;
                    item.Experimental = e.Experimental;
                    item.Direct = true;
                    item.Global = true;
                    item.Aliases = new List<string>(e.Aliases ?? new List<string>());
                    items.Add(item);
                }
            }

            items.Sort(CompareListItems);
            return items;
        }

        private static int CompareListItems(SpaceListItem a, SpaceListItem b)
        {
            return string.CompareOrdinal(a.Id, b.Id);
        }

        public static List<SpaceCatalogEntry> Search(string query)
        {
            return SpaceCatalog.Search(query);
        }

        public static SpaceInfoReport Info(string aliasOrId, string projectDir, string spaceHomeOverride)
        {
            if (string.IsNullOrEmpty(aliasOrId) || aliasOrId.Trim().Length == 0)
            {
                throw new SpaceUsageException("Space name is required for 'space info'.");
            }
            string query = aliasOrId.Trim();
            string spaceHome = ResolveSpaceHome(spaceHomeOverride);

            SpaceIndexEntry idxEntry = null;
            string projectRoot = ResolveProjectRoot(projectDir, false);
            if (projectRoot != null)
            {
                SpaceProjectIndex projIdx = LoadProjectIndex(projectRoot);
                projIdx.TryFindSpace(query, out idxEntry);
            }
            if (idxEntry == null)
            {
                SpaceProjectIndex globalIdx = LoadGlobalActiveIndex(spaceHome);
                globalIdx.TryFindSpace(query, out idxEntry);
            }

            SpaceCatalogEntry catEntry;
            SpaceCatalog.TryResolve(query, out catEntry);
            if (catEntry == null && idxEntry != null)
            {
                SpaceCatalog.TryResolve(idxEntry.Id, out catEntry);
            }

            if (idxEntry == null && catEntry == null)
            {
                throw new SpaceUsageException(SpaceCatalog.FormatUnknownSpaceMessage(query));
            }

            var report = new SpaceInfoReport();
            report.Query = query;
            report.Id = idxEntry != null ? idxEntry.Id : catEntry.Id;
            report.Installed = idxEntry != null;
            report.IndexEntry = idxEntry;
            report.CatalogEntry = catEntry;

            if (idxEntry != null && !string.IsNullOrEmpty(idxEntry.Path) &&
                File.Exists(Path.Combine(idxEntry.Path, SpaceManifest.FileName)))
            {
                try
                {
                    report.Manifest = idxEntry.LoadManifest();
                }
                catch (SpaceManifestException)
                {
                }
            }
            return report;
        }

        public static SpaceDoctorReport Doctor(string projectDir, bool includeGlobal, bool noExperimental, string spaceHomeOverride)
        {
            string spaceHome = ResolveSpaceHome(spaceHomeOverride);
            string projectRoot = includeGlobal ? null : ResolveProjectRoot(projectDir, false);

            var report = new SpaceDoctorReport();
            report.SpaceHome = spaceHome;
            report.ProjectRoot = projectRoot ?? string.Empty;

            SpaceProjectManifest projectManifest = null;
            SpaceLockfile lockfile = null;
            SpaceProjectIndex activeIndex = null;

            if (!includeGlobal && projectRoot != null)
            {
                string manifestPath = SpacePathResolver.GetProjectManifestPath(projectRoot);
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        projectManifest = SpaceProjectManifest.Load(manifestPath);
                        if (projectManifest.SchemaVersion != SpaceProjectManifest.CurrentSchemaVersion)
                        {
                            report.Errors.Add("era.space.json has unsupported schemaVersion " + projectManifest.SchemaVersion.ToString(CultureInfo.InvariantCulture) + ".");
                        }
                        if (!projectManifest.AllowExperimental)
                        {
                            noExperimental = true;
                        }
                    }
                    catch (SpaceManifestException ex)
                    {
                        report.Errors.Add("era.space.json error: " + ex.Message);
                    }
                }
                string lockPath = SpacePathResolver.GetLockfilePath(projectRoot);
                if (File.Exists(lockPath))
                {
                    try
                    {
                        lockfile = SpaceLockfile.Load(lockPath);
                    }
                    catch (SpaceManifestException ex)
                    {
                        report.Errors.Add("era.space.lock error: " + ex.Message);
                    }
                }
                string idxPath = SpacePathResolver.GetProjectIndexPath(projectRoot);
                if (File.Exists(idxPath))
                {
                    try
                    {
                        activeIndex = SpaceProjectIndex.Load(idxPath);
                    }
                    catch (SpaceManifestException ex)
                    {
                        report.Errors.Add(".era/space/index.json error: " + ex.Message);
                    }
                }
                else
                {
                    activeIndex = new SpaceProjectIndex();
                    if (projectManifest != null && projectManifest.Spaces.Count > 0)
                    {
                        report.Errors.Add("Project has Spaces declared in era.space.json but .era/space/index.json is missing. Run 'era space sync'.");
                    }
                }

                if (projectManifest != null && lockfile != null)
                {
                    foreach (KeyValuePair<string, string> kv in projectManifest.Spaces)
                    {
                        SpaceLockEntry le = lockfile.Find(kv.Key);
                        if (le == null)
                        {
                            report.Errors.Add("Space '" + kv.Key + "' in era.space.json is missing from era.space.lock.");
                        }
                        else if (!SpaceVersionConstraint.Satisfies(le.Version, kv.Value))
                        {
                            report.Errors.Add("Locked Space '" + kv.Key + "@" + le.Version + "' does not satisfy '" + kv.Value + "' in era.space.json.");
                        }
                    }
                }
            }
            else
            {
                string activePath = SpacePathResolver.GetActiveIndexPath(spaceHome);
                if (File.Exists(activePath))
                {
                    try
                    {
                        activeIndex = SpaceProjectIndex.Load(activePath);
                    }
                    catch (SpaceManifestException ex)
                    {
                        report.Errors.Add("active.json error: " + ex.Message);
                    }
                }
                else
                {
                    activeIndex = new SpaceProjectIndex();
                }
            }

            if (activeIndex != null)
            {
                for (int i = 0; i < activeIndex.Spaces.Count; i++)
                {
                    SpaceIndexEntry entry = activeIndex.Spaces[i];
                    SpaceLockEntry lockEntry = lockfile != null ? lockfile.Find(entry.Id) : null;
                    SpaceDoctorSpaceReport sr = CheckInstalledSpace(entry, lockEntry, noExperimental, report.Warnings);
                    report.Spaces.Add(sr);
                    report.CheckedCount++;
                    if (!sr.Ok)
                    {
                        for (int j = 0; j < sr.Issues.Count; j++)
                        {
                            report.Errors.Add(entry.Id + ": " + sr.Issues[j]);
                        }
                    }
                }
            }

            report.Ok = report.Errors.Count == 0;
            return report;
        }

        private static SpaceDoctorSpaceReport CheckInstalledSpace(
            SpaceIndexEntry entry,
            SpaceLockEntry lockEntry,
            bool noExperimental,
            List<string> warnings)
        {
            var sr = new SpaceDoctorSpaceReport();
            sr.Id = entry.Id;
            sr.Version = entry.Version;
            sr.Adapter = entry.Adapter;
            sr.Path = entry.Path;
            sr.Experimental = entry.Experimental;

            if (string.IsNullOrEmpty(entry.Path) || !Directory.Exists(entry.Path))
            {
                sr.Issues.Add("Installed directory does not exist: " + (entry.Path ?? "<empty>"));
                sr.Ok = false;
                return sr;
            }

            SpaceManifest manifest;
            try
            {
                manifest = entry.LoadManifest();
            }
            catch (SpaceManifestException ex)
            {
                sr.Issues.Add("Cannot load space.json: " + ex.Message);
                sr.Ok = false;
                return sr;
            }

            sr.AbiVersion = manifest.AbiVersion;
            List<string> validationErrors = manifest.Validate();
            for (int i = 0; i < validationErrors.Count; i++)
            {
                sr.Issues.Add(validationErrors[i]);
            }
            if (!string.Equals(manifest.AbiVersion, SpaceManifest.CurrentAbiVersion, StringComparison.Ordinal))
            {
                sr.Issues.Add("Incompatible abiVersion '" + manifest.AbiVersion + "' (expected '" + SpaceManifest.CurrentAbiVersion + "').");
            }

            SpaceAdapterSpec adapter = manifest.SelectAdapter(entry.Adapter) ?? manifest.Adapter;
            if (adapter == null)
            {
                sr.Issues.Add("Selected adapter '" + entry.Adapter + "' is not defined in space.json.");
            }
            else
            {
                sr.Experimental = manifest.IsExperimental(adapter);
                if (noExperimental && sr.Experimental)
                {
                    sr.Issues.Add("Experimental Space/adapter blocked by --no-experimental.");
                }
                if (adapter.Kind == SpaceAdapterSpec.KindLocalRuntime && !string.IsNullOrEmpty(adapter.Entry))
                {
                    string entryPath = SpacePathResolver.CombineRelative(entry.Path, adapter.Entry);
                    if (entryPath == null || !File.Exists(entryPath))
                    {
                        sr.Issues.Add("Adapter entry script not found: " + adapter.Entry);
                    }
                }
                else if (adapter.Kind == SpaceAdapterSpec.KindNativeFfi)
                {
                    SpacePlatformArtifact art = adapter.FindArtifactForCurrentPlatform();
                    if (art == null && string.IsNullOrEmpty(adapter.Library))
                    {
                        warnings.Add(entry.Id + ": no native_ffi artifact declared for platform '" + SpacePlatformArtifact.CurrentPlatformId() + "'.");
                    }
                    else
                    {
                        string libRel = (art != null && !string.IsNullOrEmpty(art.Path)) ? art.Path : adapter.Library;
                        string libPath = SpacePathResolver.CombineRelative(entry.Path, libRel);
                        if (libPath == null || !File.Exists(libPath))
                        {
                            warnings.Add(entry.Id + ": native_ffi binary not present at '" + libRel + "'.");
                        }
                    }
                }
            }

            foreach (KeyValuePair<string, string> export in manifest.Exports)
            {
                string fp = SpacePathResolver.CombineRelative(entry.Path, export.Value);
                if (fp == null || !File.Exists(fp))
                {
                    sr.Issues.Add("Missing exported facade '" + export.Key + "' -> '" + export.Value + "'.");
                }
            }

            try
            {
                VerifyManifestFileHashes(manifest, entry.Path);
            }
            catch (SpaceManagerException ex)
            {
                sr.Issues.Add(ex.Message);
            }

            if (lockEntry != null && !string.IsNullOrEmpty(lockEntry.Sha256))
            {
                string actualHash = ComputeDirectorySha256(entry.Path);
                if (!string.Equals(actualHash, lockEntry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    sr.Issues.Add("Directory SHA-256 mismatch against era.space.lock (expected " + lockEntry.Sha256 + ", got " + actualHash + ").");
                }
            }

            sr.Ok = sr.Issues.Count == 0;
            return sr;
        }

        public static SpaceCleanResult Clean(string projectDir, bool cleanAllStore, bool dryRun, string spaceHomeOverride)
        {
            string spaceHome = ResolveSpaceHome(spaceHomeOverride);
            var result = new SpaceCleanResult();

            string stagingDir = SpacePathResolver.GetStagingDirectory(spaceHome);
            if (Directory.Exists(stagingDir))
            {
                string[] entries = Directory.GetFileSystemEntries(stagingDir);
                for (int i = 0; i < entries.Length; i++)
                {
                    result.StagingRemoved++;
                    result.RemovedPaths.Add(entries[i]);
                    if (!dryRun)
                    {
                        DeletePath(entries[i]);
                    }
                }
            }

            string cacheDir = SpacePathResolver.GetCacheDirectory(spaceHome);
            if (Directory.Exists(cacheDir))
            {
                string[] entries = Directory.GetFileSystemEntries(cacheDir);
                for (int i = 0; i < entries.Length; i++)
                {
                    result.CacheRemoved++;
                    result.RemovedPaths.Add(entries[i]);
                    if (!dryRun)
                    {
                        DeletePath(entries[i]);
                    }
                }
            }

            string storeDir = SpacePathResolver.GetStoreDirectory(spaceHome);
            if (Directory.Exists(storeDir))
            {
                var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!cleanAllStore)
                {
                    string projectRoot = ResolveProjectRoot(projectDir, false);
                    if (projectRoot != null)
                    {
                        CollectReferencedPaths(LoadProjectIndex(projectRoot), referenced);
                        SpaceLockfile lf = LoadLockfile(projectRoot);
                        for (int i = 0; i < lf.Entries.Count; i++)
                        {
                            referenced.Add(Path.GetFullPath(SpacePathResolver.GetInstallDirectory(spaceHome, lf.Entries[i].Id, lf.Entries[i].Version)));
                        }
                    }
                    CollectReferencedPaths(LoadGlobalActiveIndex(spaceHome), referenced);
                }

                string[] idDirs = Directory.GetDirectories(storeDir);
                for (int i = 0; i < idDirs.Length; i++)
                {
                    string[] verDirs = Directory.GetDirectories(idDirs[i]);
                    int remaining = 0;
                    for (int j = 0; j < verDirs.Length; j++)
                    {
                        string fullVer = Path.GetFullPath(verDirs[j]);
                        if (cleanAllStore || !referenced.Contains(fullVer))
                        {
                            result.StoreRemoved++;
                            result.RemovedPaths.Add(fullVer);
                            if (!dryRun)
                            {
                                TryDeleteDirectory(fullVer);
                            }
                        }
                        else
                        {
                            remaining++;
                        }
                    }
                    if (!dryRun && remaining == 0 && Directory.Exists(idDirs[i]) &&
                        Directory.GetFileSystemEntries(idDirs[i]).Length == 0)
                    {
                        TryDeleteDirectory(idDirs[i]);
                    }
                }
            }

            return result;
        }

        private static void CollectReferencedPaths(SpaceProjectIndex index, HashSet<string> referenced)
        {
            if (index == null)
            {
                return;
            }
            for (int i = 0; i < index.Spaces.Count; i++)
            {
                if (!string.IsNullOrEmpty(index.Spaces[i].Path))
                {
                    referenced.Add(Path.GetFullPath(index.Spaces[i].Path));
                }
            }
        }

        public static SpaceInitResult Init(string name, string targetDirectory, string adapterKind, bool force)
        {
            string baseDir = string.IsNullOrEmpty(targetDirectory)
                ? Directory.GetCurrentDirectory()
                : Path.GetFullPath(targetDirectory);

            var result = new SpaceInitResult();

            if (string.IsNullOrEmpty(name))
            {
                // Initialize project manifest (era.space.json) in baseDir.
                result.IsProjectManifest = true;
                result.TargetDirectory = baseDir;
                if (!Directory.Exists(baseDir))
                {
                    Directory.CreateDirectory(baseDir);
                }
                string manifestPath = SpacePathResolver.GetProjectManifestPath(baseDir);
                if (File.Exists(manifestPath) && !force)
                {
                    throw new SpaceManagerException("Project manifest already exists: " + manifestPath + " (use --force to overwrite).");
                }
                var proj = new SpaceProjectManifest();
                proj.Name = Path.GetFileName(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(proj.Name))
                {
                    proj.Name = "era-project";
                }
                proj.Save(manifestPath);
                result.CreatedFiles.Add(manifestPath);

                string idxPath = SpacePathResolver.GetProjectIndexPath(baseDir);
                if (!File.Exists(idxPath))
                {
                    var emptyIdx = new SpaceProjectIndex();
                    emptyIdx.Save(idxPath);
                    result.CreatedFiles.Add(idxPath);
                }
                return result;
            }

            string spaceId = NormalizeInitSpaceId(name);
            if (!SpaceCatalog.IsValidSpaceId(spaceId))
            {
                throw new SpaceUsageException("Invalid Space name '" + name + "'. Use lowercase letters, digits, '.', '-', '_' (e.g. 'acme.math').");
            }
            string kind = string.IsNullOrEmpty(adapterKind) ? SpaceAdapterSpec.KindInprocReference : adapterKind.Trim();
            if (!SpaceAdapterSpec.IsKnownKind(kind))
            {
                throw new SpaceUsageException("Unknown adapter kind '" + kind + "'. Expected: " + string.Join(", ", new List<string>(SpaceAdapterSpec.KnownKinds).ToArray()));
            }

            string pkgDir = Path.Combine(baseDir, spaceId);
            if (Directory.Exists(pkgDir) && File.Exists(Path.Combine(pkgDir, SpaceManifest.FileName)) && !force)
            {
                throw new SpaceManagerException("Space already exists at '" + pkgDir + "' (use --force to overwrite).");
            }

            string shortName = ShortSegment(spaceId);
            string typeName = ToPascalCase(shortName) + "Space";
            string facadeRel = "facades/" + shortName + ".era";

            var adapter = new SpaceAdapterSpec();
            adapter.Kind = kind;
            if (kind == SpaceAdapterSpec.KindLocalRuntime)
            {
                adapter.Command = "python3";
                adapter.Entry = "worker.py";
                adapter.Args.Add("worker.py");
                adapter.TimeoutMs = 30000;
                adapter.Experimental = true;
            }
            else if (kind == SpaceAdapterSpec.KindService)
            {
                adapter.Url = "http://127.0.0.1:8080/rpc";
                adapter.TimeoutMs = 15000;
            }
            else if (kind == SpaceAdapterSpec.KindNativeFfi)
            {
                adapter.Library = "native/" + shortName + ".dll";
                adapter.Symbol = "era_space_invoke";
            }

            var manifest = new SpaceManifest();
            manifest.Id = spaceId;
            manifest.Version = "0.1.0";
            manifest.AbiVersion = SpaceManifest.CurrentAbiVersion;
            manifest.DisplayName = typeName;
            manifest.Description = "Era Space package '" + spaceId + "'.";
            manifest.Experimental = (kind == SpaceAdapterSpec.KindLocalRuntime);
            manifest.Aliases.Add(shortName);
            manifest.Capabilities.Add("echo");
            manifest.Adapter = adapter;
            manifest.Exports[typeName] = facadeRel;
            manifest.Exports[SpaceProjectIndex.ModulePrefix + spaceId] = facadeRel;

            string facadeText =
                "// Generated Era Space facade for " + spaceId + "\n" +
                "type " + typeName + " {\n" +
                "    long handle;\n\n" +
                "    " + typeName + " {\n" +
                "        set handle = _space_open(\"" + SpaceJson.Escape(spaceId) + "\", \"{}\");\n" +
                "    }\n\n" +
                "    static function isAvailable returns bool {\n" +
                "        return _space_available(\"" + SpaceJson.Escape(spaceId) + "\");\n" +
                "    }\n\n" +
                "    static function info returns String {\n" +
                "        return _space_info(\"" + SpaceJson.Escape(spaceId) + "\");\n" +
                "    }\n\n" +
                "    function call using String op, String argsJson returns String {\n" +
                "        return _space_call(handle, op, argsJson);\n" +
                "    }\n\n" +
                "    function close returns void {\n" +
                "        if handle != 0L {\n" +
                "            _space_close(handle);\n" +
                "            set handle = 0L;\n" +
                "        }\n" +
                "    }\n" +
                "}\n";

            Directory.CreateDirectory(pkgDir);
            string facadePath = SpacePathResolver.CombineRelative(pkgDir, facadeRel);
            SpaceJson.WriteTextAtomic(facadePath, facadeText);
            result.CreatedFiles.Add(facadePath);

            manifest.Files[facadeRel] = SpaceJson.Sha256HexOfFile(facadePath);
            if (kind == SpaceAdapterSpec.KindLocalRuntime)
            {
                string workerPath = Path.Combine(pkgDir, "worker.py");
                string workerText =
                    "import json, sys\n" +
                    "for line in sys.stdin:\n" +
                    "    req = json.loads(line)\n" +
                    "    sys.stdout.write(json.dumps({\"ok\": True, \"result\": req.get(\"args\", {})}) + \"\\n\")\n" +
                    "    sys.stdout.flush()\n";
                SpaceJson.WriteTextAtomic(workerPath, workerText);
                result.CreatedFiles.Add(workerPath);
                manifest.Files["worker.py"] = SpaceJson.Sha256HexOfFile(workerPath);
            }

            string spaceJsonPath = Path.Combine(pkgDir, SpaceManifest.FileName);
            SpaceJson.WriteFileAtomic(spaceJsonPath, manifest.ToJsonObject());
            result.CreatedFiles.Add(spaceJsonPath);

            result.IsProjectManifest = false;
            result.TargetDirectory = pkgDir;
            result.SpaceId = spaceId;
            return result;
        }

        private static string NormalizeInitSpaceId(string name)
        {
            return (name ?? string.Empty).Trim().ToLowerInvariant();
        }

        private static string ShortSegment(string spaceId)
        {
            int dot = spaceId.LastIndexOf('.');
            return dot >= 0 && dot + 1 < spaceId.Length ? spaceId.Substring(dot + 1) : spaceId;
        }

        private static string ToPascalCase(string text)
        {
            var sb = new StringBuilder();
            bool upperNext = true;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '-' || c == '_' || c == '.')
                {
                    upperNext = true;
                    continue;
                }
                sb.Append(upperNext ? char.ToUpperInvariant(c) : c);
                upperNext = false;
            }
            return sb.Length > 0 ? sb.ToString() : "Custom";
        }

        private static bool IsHttpUrl(string value)
        {
            return value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveLocalPath(string path, string baseDir)
        {
            if (Path.IsPathRooted(path))
            {
                return Path.GetFullPath(path);
            }
            string root = string.IsNullOrEmpty(baseDir) ? Directory.GetCurrentDirectory() : baseDir;
            return Path.GetFullPath(Path.Combine(root, path));
        }

        private static string TryGetLocalParentDirectory(string sourceOverride, string baseDir)
        {
            if (string.IsNullOrEmpty(sourceOverride) || IsHttpUrl(sourceOverride))
            {
                return null;
            }
            try
            {
                string full = ResolveLocalPath(sourceOverride, baseDir);
                return Path.GetDirectoryName(full);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static void DownloadFile(string url, string destinationPath)
        {
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase))
            {
                throw new SpaceManagerException("Refusing insecure HTTP URL '" + url + "'. Use HTTPS (or localhost for local development).");
            }
#if NET5_0_OR_GREATER
            try
            {
                using (var client = new System.Net.Http.HttpClient())
                {
                    client.Timeout = TimeSpan.FromSeconds(60);
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("EraSpaceManager/1.0");
                    using (System.Net.Http.HttpResponseMessage resp = client.GetAsync(url).GetAwaiter().GetResult())
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            throw new SpaceManagerException(
                                string.Format(CultureInfo.InvariantCulture, "HTTP {0} downloading '{1}'.", (int)resp.StatusCode, url));
                        }
                        byte[] data = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                        File.WriteAllBytes(destinationPath, data);
                    }
                }
            }
            catch (SpaceManagerException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new SpaceManagerException("Failed to download '" + url + "': " + ex.Message, ex);
            }
#else
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = "EraSpaceManager/1.0";
                req.Timeout = 60000;
                req.ReadWriteTimeout = 60000;
                req.AllowAutoRedirect = true;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode < 200 || (int)resp.StatusCode >= 300)
                    {
                        throw new SpaceManagerException(
                            string.Format(CultureInfo.InvariantCulture, "HTTP {0} downloading '{1}'.", (int)resp.StatusCode, url));
                    }
                    using (Stream rs = resp.GetResponseStream())
                    using (FileStream fs = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buf = new byte[16384];
                        int n;
                        while (rs != null && (n = rs.Read(buf, 0, buf.Length)) > 0)
                        {
                            fs.Write(buf, 0, n);
                        }
                    }
                }
            }
            catch (SpaceManagerException)
            {
                throw;
            }
            catch (WebException ex)
            {
                throw new SpaceManagerException("Failed to download '" + url + "': " + ex.Message, ex);
            }
            catch (IOException ex)
            {
                throw new SpaceManagerException("Failed to write downloaded archive '" + url + "': " + ex.Message, ex);
            }
#endif
        }

        private static void CopyDirectory(string sourceDir, string destinationDir)
        {
            if (!Directory.Exists(destinationDir))
            {
                Directory.CreateDirectory(destinationDir);
            }
            string[] files = Directory.GetFiles(sourceDir);
            for (int i = 0; i < files.Length; i++)
            {
                string name = Path.GetFileName(files[i]);
                File.Copy(files[i], Path.Combine(destinationDir, name), true);
            }
            string[] dirs = Directory.GetDirectories(sourceDir);
            for (int i = 0; i < dirs.Length; i++)
            {
                string name = Path.GetFileName(dirs[i]);
                CopyDirectory(dirs[i], Path.Combine(destinationDir, name));
            }
        }

        private static string SanitizePathSegment(string value)
        {
            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }
            return sb.Length > 0 ? sb.ToString() : "space";
        }

        private static void DeletePath(string path)
        {
            if (Directory.Exists(path))
            {
                TryDeleteDirectory(path);
            }
            else if (File.Exists(path))
            {
                TryDeleteFile(path);
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
