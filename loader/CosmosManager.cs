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
    public class CosmosManagerException : Exception
    {
        public CosmosManagerException(string message)
            : base(message)
        {
        }

        public CosmosManagerException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public class CosmosUsageException : Exception
    {
        public CosmosUsageException(string message)
            : base(message)
        {
        }

        public CosmosUsageException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public sealed class CosmosInstallOptions
    {
        public string ProjectAlias;
        public bool Frozen;
        public bool Offline;
        public bool NoExperimental;
        public bool Global;
        public bool DryRun;
        public string Adapter;
        public string ExpectedSha256;
        public string CosmosHomeOverride;
        public List<string> ExtraSourceDirs = new List<string>();
    }

    public sealed class CosmosInstallResult
    {
        public NebulaManifest Manifest;
        public CosmosLockEntry LockEntry;
        public CosmosIndexEntry IndexEntry;
        public string InstalledPath;
        public bool WasAlreadyInstalled;
        public bool DryRun;
        public List<CosmosInstallResult> Dependencies = new List<CosmosInstallResult>();
    }

    public sealed class CosmosUnloadOptions
    {
        public bool Purge;
        public bool Global;
        public bool DryRun;
        public string CosmosHomeOverride;
    }

    public sealed class CosmosUnloadResult
    {
        public string Id;
        public string Version;
        public bool RemovedFromManifest;
        public bool RemovedFromIndex;
        public bool PurgedFromStore;
        public List<string> PrunedDependencies = new List<string>();
    }

    public sealed class CosmosSyncOptions
    {
        public bool Frozen;
        public bool Offline;
        public bool NoExperimental;
        public bool DryRun;
        public string SourceDirectory;
        public string CosmosHomeOverride;
    }

    public sealed class CosmosSyncResult
    {
        public int VerifiedCount;
        public int InstalledCount;
        public List<string> SyncedIds = new List<string>();
        public List<string> Warnings = new List<string>();
    }

    public sealed class CosmosDoctorNebulaReport
    {
        public string Id;
        public string Version;
        public string AbiVersion;
        public string Adapter;
        public string Path;
        public bool Experimental;
        public bool Ok;
        public List<string> Issues = new List<string>();

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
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

    public sealed class CosmosDoctorReport
    {
        public bool Ok;
        public string AbiVersion = NebulaManifest.CurrentAbiVersion;
        public string CosmosHome;
        public string ProjectRoot;
        public int CheckedCount;
        public List<string> Errors = new List<string>();
        public List<string> Warnings = new List<string>();
        public List<CosmosDoctorNebulaReport> Nebulae = new List<CosmosDoctorNebulaReport>();

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
            o.Set("ok", Ok);
            o.Set("abiVersion", AbiVersion ?? NebulaManifest.CurrentAbiVersion);
            o.Set("cosmosHome", CosmosHome ?? string.Empty);
            o.Set("projectRoot", ProjectRoot ?? string.Empty);
            o.Set("checked", (long)CheckedCount);
            o.Set("errors", new List<string>(Errors ?? new List<string>()));
            o.Set("warnings", new List<string>(Warnings ?? new List<string>()));
            var list = new List<object>();
            for (int i = 0; i < Nebulae.Count; i++)
            {
                list.Add(Nebulae[i].ToJsonObject());
            }
            o.Set("nebulae", list);
            return o;
        }

        public string ToJson()
        {
            return NebulaJson.Serialize(ToJsonObject());
        }
    }

    public sealed class CosmosCleanResult
    {
        public int StagingRemoved;
        public int CacheRemoved;
        public int StoreRemoved;
        public List<string> RemovedPaths = new List<string>();
    }

    public sealed class CosmosInitResult
    {
        public string TargetDirectory;
        public string NebulaId;
        public bool IsProjectManifest;
        public List<string> CreatedFiles = new List<string>();
    }

    public sealed class CosmosListItem
    {
        public string Id;
        public string Version;
        public string Adapter;
        public string Path;
        public bool Experimental;
        public bool Direct;
        public bool Global;
        public List<string> Aliases = new List<string>();

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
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

    public sealed class CosmosInfoReport
    {
        public string Query;
        public string Id;
        public bool Installed;
        public CosmosIndexEntry IndexEntry;
        public NebulaManifest Manifest;
        public NebulaCatalogEntry CatalogEntry;

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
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
                o.Set("stars", Manifest.Stars);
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
                o.Set("stars", new List<string>(CatalogEntry.Stars));
                o.Set("defaultAdapter", CatalogEntry.DefaultAdapterKind ?? string.Empty);
            }
            if (IndexEntry != null)
            {
                o.Set("path", IndexEntry.Path ?? string.Empty);
                o.Set("activeAdapter", IndexEntry.Adapter ?? string.Empty);
            }
            bool planned = !Installed && CatalogEntry != null && CatalogEntry.Planned;
            o.Set("planned", planned);
            if (!planned) o.Set("loadCommand", NebulaCatalog.GetLoadHint(Id ?? Query));
            return o;
        }
    }

    public sealed class CosmosMigratedFile
    {
        public string FromPath;
        public string ToPath;
        public List<string> Rewrites = new List<string>();
    }

    public sealed class CosmosMigrateResult
    {
        public string TargetDirectory;
        public bool DryRun;
        public List<CosmosMigratedFile> MigratedFiles = new List<CosmosMigratedFile>();
    }

    /// <summary>
    /// Pure-BCL ZIP extractor supporting Stored (0) and Deflate (8) entries,
    /// Central Directory parsing (compatible with data-descriptor streams),
    /// IEEE CRC-32 validation, and Zip-Slip path hardening.
    /// Zero references beyond System / System.IO.Compression.
    /// </summary>
    public static class NebulaZipArchive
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
                throw new CosmosManagerException("ZIP archive not found: " + (zipPath ?? "<null>"));
            }
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(zipPath);
            }
            catch (IOException ex)
            {
                throw new CosmosManagerException("Cannot read ZIP archive '" + zipPath + "': " + ex.Message, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new CosmosManagerException("Cannot read ZIP archive '" + zipPath + "': " + ex.Message, ex);
            }
            ExtractBytes(bytes, destinationDirectory, zipPath);
        }

        public static void ExtractBytes(byte[] zipBytes, string destinationDirectory, string sourceLabel)
        {
            if (zipBytes == null || zipBytes.Length < 22)
            {
                throw new CosmosManagerException("Invalid or truncated ZIP archive '" + (sourceLabel ?? "<memory>") + "'.");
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
                throw new CosmosManagerException("Not a valid ZIP archive (End of Central Directory missing): " + (sourceLabel ?? "<memory>"));
            }

            ushort diskNum = ReadUInt16LE(zipBytes, eocdOffset + 4);
            ushort cdDisk = ReadUInt16LE(zipBytes, eocdOffset + 6);
            ushort entryCount = ReadUInt16LE(zipBytes, eocdOffset + 10);
            uint cdSize = ReadUInt32LE(zipBytes, eocdOffset + 12);
            uint cdOffset = ReadUInt32LE(zipBytes, eocdOffset + 16);

            if (diskNum != 0 || cdDisk != 0)
            {
                throw new CosmosManagerException("Multi-disk ZIP archives are not supported.");
            }
            if (entryCount == 0xFFFF || cdSize == 0xFFFFFFFFu || cdOffset == 0xFFFFFFFFu)
            {
                throw new CosmosManagerException("ZIP64 archives are not supported.");
            }
            if (entryCount > MaxEntryCount)
            {
                throw new CosmosManagerException("ZIP archive exceeds maximum allowed entry count.");
            }
            if ((long)cdOffset + (long)cdSize > zipBytes.Length)
            {
                throw new CosmosManagerException("ZIP Central Directory extends past end of file.");
            }

            long totalUncompressed = 0;
            int pos = (int)cdOffset;
            int cdEnd = (int)(cdOffset + cdSize);

            for (int i = 0; i < entryCount; i++)
            {
                if (pos + 46 > cdEnd)
                {
                    throw new CosmosManagerException("Truncated ZIP Central Directory entry.");
                }
                uint sig = ReadUInt32LE(zipBytes, pos);
                if (sig != CentralDirHeaderSig)
                {
                    throw new CosmosManagerException("Corrupt ZIP Central Directory header signature.");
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
                    throw new CosmosManagerException("Encrypted ZIP entries are not supported.");
                }
                if (pos + 46 + nameLen + extraLen + commentLen > cdEnd)
                {
                    throw new CosmosManagerException("Truncated ZIP Central Directory entry metadata.");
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
                if (!CosmosPathResolver.IsSafeRelativePath(trimmed))
                {
                    throw new CosmosManagerException("Unsafe path in ZIP archive: '" + rawName + "'.");
                }
                string outPath = CosmosPathResolver.CombineRelative(destFull, trimmed);
                if (outPath == null || !outPath.StartsWith(destPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    throw new CosmosManagerException("ZIP entry escapes destination directory: '" + rawName + "'.");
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
                    throw new CosmosManagerException("ZIP Local File Header out of bounds for '" + rawName + "'.");
                }
                if (ReadUInt32LE(zipBytes, (int)localHeaderOffset) != LocalFileHeaderSig)
                {
                    throw new CosmosManagerException("Invalid ZIP Local File Header signature for '" + rawName + "'.");
                }
                ushort lfhNameLen = ReadUInt16LE(zipBytes, (int)localHeaderOffset + 26);
                ushort lfhExtraLen = ReadUInt16LE(zipBytes, (int)localHeaderOffset + 28);
                long dataOffset = (long)localHeaderOffset + 30 + lfhNameLen + lfhExtraLen;
                if (dataOffset + compSize > zipBytes.Length)
                {
                    throw new CosmosManagerException("ZIP entry payload out of bounds for '" + rawName + "'.");
                }

                totalUncompressed += uncompSize;
                if (totalUncompressed > MaxTotalUncompressedBytes)
                {
                    throw new CosmosManagerException("ZIP archive exceeds maximum allowed uncompressed size.");
                }

                byte[] content;
                if (method == 0)
                {
                    if (compSize != uncompSize)
                    {
                        throw new CosmosManagerException("Stored ZIP entry size mismatch for '" + rawName + "'.");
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
                    throw new CosmosManagerException(
                        string.Format(CultureInfo.InvariantCulture, "Unsupported ZIP compression method {0} for '{1}' (only Stored=0 and Deflate=8 are supported).", method, rawName));
                }

                uint actualCrc = ComputeCrc32(content, 0, content.Length);
                if (actualCrc != expectedCrc)
                {
                    throw new CosmosManagerException("CRC-32 mismatch while extracting '" + rawName + "' from ZIP archive.");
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
                            throw new CosmosManagerException("Decompressed ZIP entry '" + entryName + "' exceeds maximum size limit.");
                        }
                        output.Write(buffer, 0, read);
                    }
                }
                catch (InvalidDataException ex)
                {
                    throw new CosmosManagerException("Corrupt deflate stream for ZIP entry '" + entryName + "': " + ex.Message, ex);
                }
                byte[] result = output.ToArray();
                if (result.Length != expectedUncompSize)
                {
                    throw new CosmosManagerException("Uncompressed size mismatch for ZIP entry '" + entryName + "'.");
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
    /// Package, lockfile, store, verification, migration, and lifecycle manager for Era Cosmos / Nebulae.
    /// </summary>
    public static class CosmosManager
    {
        public const string RegistryUrlEnvVar = "ERA_COSMOS_REGISTRY_URL";
        public const string LegacyRegistryUrlEnvVar = "ERA_SPACE_REGISTRY_URL";
        public const string ExtraSourcesEnvVar = "ERA_COSMOS_SOURCES";
        public const string LegacyExtraSourcesEnvVar = "ERA_SPACE_SOURCES";
        private const string DefaultGitHubReleaseBase = "https://github.com/aisdop/era-nebulae/releases/download";

        private sealed class RemoteCatalogArtifact
        {
            public string Platform;
            public string Url;
            public string Sha256;
        }

        private sealed class RemoteCatalogPackage
        {
            public string Id;
            public string Version;
            public List<string> Aliases = new List<string>();
            public List<RemoteCatalogArtifact> Artifacts = new List<RemoteCatalogArtifact>();
        }

        private sealed class RemoteCatalogContext
        {
            public List<RemoteCatalogPackage> Packages = new List<RemoteCatalogPackage>();

            public bool TryResolveId(string name, out string id)
            {
                id = null;
                if (string.IsNullOrEmpty(name))
                {
                    return false;
                }
                for (int i = 0; i < Packages.Count; i++)
                {
                    RemoteCatalogPackage p = Packages[i];
                    if (string.Equals(p.Id, name, StringComparison.OrdinalIgnoreCase))
                    {
                        id = p.Id;
                        return true;
                    }
                    for (int j = 0; j < p.Aliases.Count; j++)
                    {
                        if (string.Equals(p.Aliases[j], name, StringComparison.OrdinalIgnoreCase))
                        {
                            id = p.Id;
                            return true;
                        }
                    }
                }
                return false;
            }

            public ResolvedSource Resolve(string canonicalId, string constraint)
            {
                string platform = DetectCurrentPlatform();
                bool listed = false;
                ResolvedSource best = null;
                for (int i = 0; i < Packages.Count; i++)
                {
                    RemoteCatalogPackage p = Packages[i];
                    if (!string.Equals(p.Id, canonicalId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    listed = true;
                    if (!NebulaVersionConstraint.Satisfies(p.Version, constraint))
                    {
                        continue;
                    }
                    // A newer release for another platform must not hide a usable one.
                    RemoteCatalogArtifact artifact = SelectArtifact(p, platform);
                    if (artifact != null && (best == null || NebulaVersion.Compare(p.Version, best.CatalogVersion) > 0))
                    {
                        best = new ResolvedSource {
                            SourceDisplay = artifact.Url,
                            RemoteUrl = artifact.Url,
                            ExpectedArchiveSha256 = artifact.Sha256,
                            CatalogVersion = p.Version
                        };
                    }
                }
                // An explicit catalog listing is authoritative, even for an exact pin.
                if (listed && best == null)
                {
                    throw new CosmosManagerException("No compatible catalog artifact for Nebula '" + canonicalId +
                        "' (version '" + constraint + "', platform '" + platform + "').");
                }
                return best;
            }

            private static RemoteCatalogArtifact SelectArtifact(RemoteCatalogPackage pkg, string currentPlatform)
            {
                RemoteCatalogArtifact anyMatch = null;
                for (int i = 0; i < pkg.Artifacts.Count; i++)
                {
                    RemoteCatalogArtifact art = pkg.Artifacts[i];
                    if (art == null || string.IsNullOrEmpty(art.Url))
                    {
                        continue;
                    }
                    if (string.IsNullOrEmpty(art.Platform) ||
                        string.Equals(art.Platform, "any", StringComparison.OrdinalIgnoreCase))
                    {
                        if (anyMatch == null)
                        {
                            anyMatch = art;
                        }
                    }
                    else if (string.Equals(art.Platform, currentPlatform, StringComparison.OrdinalIgnoreCase))
                    {
                        return art;
                    }
                }
                return anyMatch;
            }
        }

        private sealed class PendingPromotion
        {
            public string StagingDir;
            public string StagedSpaceRoot;
            public string TargetDir;
            public string TreeSha256;
            public CosmosInstallResult Result;
        }

        private sealed class ResolvedSource
        {
            public string SourceDisplay;
            public string LocalDirectory;
            public string LocalZipPath;
            public string RemoteUrl;
            public string ExpectedArchiveSha256;
            public string CatalogVersion;
        }

        public static string ResolveCosmosHome(string cosmosHomeOverride)
        {
            if (!string.IsNullOrEmpty(cosmosHomeOverride))
            {
                return Path.GetFullPath(cosmosHomeOverride);
            }
            return CosmosPathResolver.GetCosmosHome();
        }

        public static string ResolveProjectRoot(string projectDir, bool createIfMissing)
        {
            string baseDir = string.IsNullOrEmpty(projectDir) ? Directory.GetCurrentDirectory() : Path.GetFullPath(projectDir);
            if (CosmosPathResolver.HasProjectMarker(baseDir))
            {
                return baseDir;
            }
            string found = CosmosPathResolver.FindProjectRoot(baseDir);
            if (found != null)
            {
                return found;
            }
            return createIfMissing ? baseDir : null;
        }

        public static CosmosProjectManifest LoadOrCreateProjectManifest(string projectRoot)
        {
            string path = CosmosPathResolver.ResolveProjectManifestPath(projectRoot);
            if (File.Exists(path))
            {
                return CosmosProjectManifest.Load(path);
            }
            var manifest = new CosmosProjectManifest();
            manifest.Name = Path.GetFileName(projectRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(manifest.Name))
            {
                manifest.Name = "era-project";
            }
            return manifest;
        }

        // The loader must work without a compiler assembly. Exclude language keywords and
        // standard modules that would be consumed before the project index is consulted.
        private static readonly HashSet<string> ReservedImports = new HashSet<string>((
            "as function using and returns return print int long float double bool byte short char void end true false " +
            "if else loop for while break continue list type set new null use static const try catch finally throw " +
            "throws fail public private protected interface implements enum extends abstract override super final match " +
            "class async await package import own move borrow with era system io collections errors math stream time " +
            "types regex logging security compiler csv json xml ini toml http_codec cli graph itertools matrix path " +
            "stats test text validate").Split(' '), StringComparer.OrdinalIgnoreCase);

        private static void ValidateAlias(string alias, string id, CosmosProjectIndex index)
        {
            if (string.IsNullOrEmpty(alias) || !System.Text.RegularExpressions.Regex.IsMatch(alias, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
                throw new CosmosUsageException("Invalid project alias '" + alias + "'. Use a single ERA identifier.");
            if (ReservedImports.Contains(alias))
                throw new CosmosUsageException("Project alias '" + alias + "' is reserved by ERA.");
            NebulaCatalogEntry known;
            NebulaBundle group;
            if ((NebulaCatalog.TryResolve(alias, out known) && known.Id != id) ||
                (known == null && NebulaCatalog.TryGetBundle(alias, out group)))
                throw new CosmosUsageException("Project alias '" + alias + "' conflicts with a catalog name.");
            foreach (CosmosIndexEntry entry in index.Nebulae)
            {
                if (entry.Id == id) continue;
                if (entry.MatchesName(alias) || entry.ResolveStarPath(alias) != null)
                    throw new CosmosUsageException("Project alias '" + alias + "' conflicts with '" + entry.Id + "'.");
            }
        }

        private static void BindAliases(CosmosProjectManifest manifest, CosmosProjectIndex index)
        {
            index.ProjectAliases.Clear();
            foreach (var pair in manifest.Aliases)
            {
                if (!manifest.Nebulae.ContainsKey(pair.Value))
                    throw new CosmosUsageException("Project alias '" + pair.Key + "' refers to an undeclared package.");
                ValidateAlias(pair.Key, pair.Value, index);
                index.ProjectAliases.Add(pair.Key, pair.Value);
            }
        }

        public static CosmosLockfile LoadLockfile(string projectRoot)
        {
            return CosmosLockfile.LoadOrEmpty(CosmosPathResolver.ResolveLockfilePath(projectRoot));
        }

        public static CosmosProjectIndex LoadProjectIndex(string projectRoot)
        {
            return CosmosProjectIndex.LoadForProject(projectRoot);
        }

        public static CosmosProjectIndex LoadGlobalActiveIndex(string cosmosHome)
        {
            return CosmosProjectIndex.Load(CosmosPathResolver.GetActiveIndexPath(cosmosHome));
        }

        /// <summary>
        /// Computes a deterministic SHA-256 hash over every file in a Nebula directory
        /// (paths sorted ordinally with '/' separators, paired with each file's SHA-256).
        /// </summary>
        public static string ComputeDirectorySha256(string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                throw new CosmosManagerException("Directory does not exist: " + (directory ?? "<null>"));
            }
            string rootFull = Path.GetFullPath(directory);
            var relPaths = new List<string>();
            CollectRelativeFiles(rootFull, rootFull, relPaths);
            relPaths.Sort(StringComparer.Ordinal);

            var sb = new StringBuilder();
            for (int i = 0; i < relPaths.Count; i++)
            {
                string rel = relPaths[i];
                string full = CosmosPathResolver.CombineRelative(rootFull, rel);
                string fileHash = NebulaJson.Sha256HexOfFile(full);
                sb.Append(rel).Append('\n').Append(fileHash).Append('\n');
            }
            return NebulaJson.Sha256HexOfString(sb.ToString());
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

        public static CosmosInstallResult InstallFromSource(
            string aliasOrId,
            string versionConstraint,
            string sourceOverride,
            string projectDir,
            CosmosInstallOptions options)
        {
            CosmosInstallOptions opts = options ?? new CosmosInstallOptions();
            if (string.IsNullOrEmpty(aliasOrId) || aliasOrId.Trim().Length == 0)
            {
                throw new CosmosUsageException("Nebula (package) name is required.");
            }
            string requestedName = aliasOrId.Trim();
            string constraint = string.IsNullOrEmpty(versionConstraint) ? "*" : versionConstraint.Trim();
            if (!NebulaVersionConstraint.IsValid(constraint))
            {
                throw new CosmosUsageException("Invalid version constraint '" + constraint + "' for Nebula '" + requestedName + "'.");
            }
            if (!string.IsNullOrEmpty(opts.ExpectedSha256) && !NebulaJson.IsSha256Hex(opts.ExpectedSha256))
            {
                throw new CosmosUsageException("Invalid --sha256 digest (expected 64 hex characters).");
            }

            string spaceHome = ResolveCosmosHome(opts.CosmosHomeOverride);
            string projectRoot = opts.Global ? null : ResolveProjectRoot(projectDir, true);

            CosmosProjectManifest projectManifest = null;
            CosmosLockfile lockfile = null;
            CosmosProjectIndex index = null;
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

            RemoteCatalogContext remoteCatalog = opts.Offline ? new RemoteCatalogContext() : LoadRemoteCatalogContext();
            string canonicalId = ResolveCanonicalOrCustomId(requestedName, sourceOverride, projectRoot, spaceHome, opts.ExtraSourceDirs, remoteCatalog);
            if (opts.ProjectAlias != null)
            {
                if (opts.Global) throw new CosmosUsageException("'as' is project-local and cannot be combined with --global.");
                ValidateAlias(opts.ProjectAlias, canonicalId, index);
                string bound;
                if (projectManifest.Aliases.TryGetValue(opts.ProjectAlias, out bound) && bound != canonicalId)
                    throw new CosmosUsageException("Project alias '" + opts.ProjectAlias + "' already refers to '" + bound + "'.");
                if (opts.Frozen && bound == null)
                    throw new CosmosUsageException("--frozen cannot add a new project alias.");
            }

            if (opts.Frozen)
            {
                if (opts.Global)
                {
                    throw new CosmosManagerException("--frozen requires a project lockfile (era.cosmos.lock) and cannot be combined with --global.");
                }
                string lockPath = CosmosPathResolver.ResolveLockfilePath(projectRoot);
                if (!File.Exists(lockPath))
                {
                    throw new CosmosManagerException("Frozen mode requires '" + lockPath + "', which does not exist.");
                }
                CosmosLockEntry locked = lockfile.Find(canonicalId);
                if (locked == null)
                {
                    throw new CosmosManagerException("Nebula '" + canonicalId + "' is not present in era.cosmos.lock (frozen mode forbids modifying the lockfile).");
                }
                if (!NebulaVersionConstraint.Satisfies(locked.Version, constraint))
                {
                    throw new CosmosManagerException("Locked version '" + locked.Version + "' for '" + canonicalId + "' does not satisfy constraint '" + constraint + "'.");
                }
            }

            var visiting = new List<string>();
            var installedMap = new Dictionary<string, CosmosInstallResult>(StringComparer.Ordinal);
            var pendingPromotions = new List<PendingPromotion>();
            var extraDirs = new List<string>(opts.ExtraSourceDirs ?? new List<string>());
            if (!string.IsNullOrEmpty(sourceOverride))
            {
                string parent = TryGetLocalParentDirectory(sourceOverride, projectDir);
                if (!string.IsNullOrEmpty(parent))
                {
                    extraDirs.Add(parent);
                }
            }

            CosmosInstallResult rootResult;
            try
            {
                rootResult = InstallRecursive(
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
                    installedMap,
                    pendingPromotions,
                    remoteCatalog);

                if (!opts.DryRun)
                {
                    CommitPendingPromotions(pendingPromotions);
                }
            }
            finally
            {
                CleanupPendingStaging(pendingPromotions);
            }

            if (!opts.DryRun)
            {
                if (opts.Global)
                {
                    index.Save(CosmosPathResolver.GetActiveIndexPath(spaceHome));
                }
                else
                {
                    if (!opts.Frozen)
                    {
                        projectManifest.Nebulae[rootResult.Manifest.Id] = constraint;
                        if (opts.ProjectAlias != null)
                            projectManifest.Aliases[opts.ProjectAlias] = rootResult.Manifest.Id;
                    }
                    BindAliases(projectManifest, index);
                    if (CosmosPathResolver.UsesSpaceCosmosLayout(projectRoot))
                    {
                        foreach (CosmosInstallResult installed in installedMap.Values)
                        {
                            string storeDir = CosmosPathResolver.GetInstallDirectory(spaceHome, installed.Manifest.Id, installed.Manifest.Version);
                            MirrorNebulaToProjectSpace(storeDir, projectRoot, installed.Manifest.Id, installed.Manifest.Version);
                        }
                    }
                    if (!opts.Frozen)
                    {
                        if (!string.IsNullOrEmpty(opts.Adapter))
                        {
                            projectManifest.Adapters[rootResult.Manifest.Id] = opts.Adapter;
                        }
                        if (!string.IsNullOrEmpty(sourceOverride))
                        {
                            projectManifest.Sources[rootResult.Manifest.Id] = sourceOverride;
                        }
                        projectManifest.Save(CosmosPathResolver.GetWriteProjectManifestPath(projectRoot));
                        lockfile.Save(CosmosPathResolver.GetWriteLockfilePath(projectRoot));
                        index.Save(CosmosPathResolver.GetWriteProjectIndexPath(projectRoot));
                    }
                    else
                    {
                        index.Save(CosmosPathResolver.GetWriteProjectIndexPath(projectRoot));
                    }
                }
            }

            return rootResult;
        }

        private static CosmosInstallResult InstallRecursive(
            string canonicalId,
            string requestedName,
            string constraint,
            string sourceOverride,
            bool isDirect,
            string projectRoot,
            string workingDir,
            string spaceHome,
            CosmosInstallOptions opts,
            bool effectiveNoExperimental,
            CosmosProjectManifest projectManifest,
            CosmosLockfile lockfile,
            CosmosProjectIndex index,
            List<string> extraSourceDirs,
            List<string> visiting,
            Dictionary<string, CosmosInstallResult> installedMap,
            List<PendingPromotion> pendingPromotions,
            RemoteCatalogContext remoteCatalog)
        {
            // Check active call stack BEFORE installedMap so cycles like A -> B -> A are always rejected.
            int cycleStart = visiting.IndexOf(canonicalId);
            if (cycleStart >= 0)
            {
                var chain = new StringBuilder();
                for (int i = cycleStart; i < visiting.Count; i++)
                {
                    chain.Append(visiting[i]).Append(" -> ");
                }
                chain.Append(canonicalId);
                throw new CosmosManagerException("Circular Nebula dependency detected: " + chain.ToString() + ".");
            }

            CosmosInstallResult existing;
            if (installedMap.TryGetValue(canonicalId, out existing))
            {
                if (!NebulaVersionConstraint.Satisfies(existing.Manifest.Version, constraint))
                {
                    throw new CosmosManagerException("Version conflict for Nebula '" + canonicalId + "': installed '" + existing.Manifest.Version + "' does not satisfy '" + constraint + "'.");
                }
                return existing;
            }
            visiting.Add(canonicalId);

            string stagingDir = null;
            bool stagedForPromotion = false;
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

                CosmosLockEntry lockedEntry = (lockfile != null) ? lockfile.Find(canonicalId) : null;
                if (opts.Frozen && lockedEntry != null)
                {
                    string frozenDir = CosmosPathResolver.GetInstallDirectory(spaceHome, lockedEntry.Id, lockedEntry.Version);
                    if (Directory.Exists(frozenDir))
                    {
                        NebulaManifest frozenManifest = NebulaManifest.LoadFromDirectory(frozenDir);
                        ValidateManifestForInstall(frozenManifest, canonicalId, requestedName, constraint, opts.Adapter, effectiveNoExperimental);
                        VerifyManifestFileHashes(frozenManifest, frozenDir);
                        string actualTreeHash = ComputeDirectorySha256(frozenDir);
                        if (!string.IsNullOrEmpty(lockedEntry.Sha256) &&
                            !string.Equals(actualTreeHash, lockedEntry.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CosmosManagerException("Integrity failure (tamper detected) for locked Nebula '" + lockedEntry.Id + "@" + lockedEntry.Version + "': expected SHA-256 " + lockedEntry.Sha256 + ", got " + actualTreeHash + ".");
                        }
                        if (!string.IsNullOrEmpty(opts.ExpectedSha256) &&
                            !string.Equals(actualTreeHash, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(lockedEntry.ArchiveSha256, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CosmosManagerException("SHA-256 mismatch for Nebula '" + lockedEntry.Id + "'.");
                        }
                        CosmosIndexEntry frozenIndex = CosmosIndexEntry.FromManifest(frozenManifest, frozenDir, lockedEntry.Adapter);
                        if (!opts.DryRun)
                        {
                            index.Upsert(frozenIndex);
                        }
                        var frozenResult = new CosmosInstallResult();
                        frozenResult.Manifest = frozenManifest;
                        frozenResult.LockEntry = lockedEntry;
                        frozenResult.IndexEntry = frozenIndex;
                        frozenResult.InstalledPath = frozenDir;
                        frozenResult.WasAlreadyInstalled = true;
                        frozenResult.DryRun = opts.DryRun;
                        installedMap[frozenManifest.Id] = frozenResult;
                        foreach (KeyValuePair<string, string> dep in frozenManifest.Dependencies)
                        {
                            CosmosInstallResult depRes = InstallRecursive(
                                dep.Key, dep.Key, dep.Value, null, false,
                                projectRoot, workingDir, spaceHome, opts, effectiveNoExperimental,
                                projectManifest, lockfile, index, extraSourceDirs, visiting, installedMap, pendingPromotions, remoteCatalog);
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

                ResolvedSource resolved = ResolveSource(canonicalId, requestedName, constraint, effectiveSource, projectRoot, workingDir, spaceHome, extraSourceDirs, opts.Offline, remoteCatalog);

                string stagingRoot = CosmosPathResolver.GetStagingDirectory(spaceHome);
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
                    stagedSpaceRoot = LocateNebulaRootInDirectory(stagingDir, resolved.LocalDirectory);
                }
                else if (!string.IsNullOrEmpty(resolved.LocalZipPath))
                {
                    archiveSha256 = NebulaJson.Sha256HexOfFile(resolved.LocalZipPath);
                    if (isDirect && !string.IsNullOrEmpty(opts.ExpectedSha256) &&
                        !string.Equals(archiveSha256, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new CosmosManagerException(
                            "SHA-256 checksum mismatch for archive '" + resolved.LocalZipPath + "': expected " + opts.ExpectedSha256 + ", got " + archiveSha256 + ".");
                    }
                    NebulaZipArchive.Extract(resolved.LocalZipPath, stagingDir);
                    stagedSpaceRoot = LocateNebulaRootInDirectory(stagingDir, resolved.LocalZipPath);
                }
                else if (!string.IsNullOrEmpty(resolved.RemoteUrl))
                {
                    if (opts.Offline)
                    {
                        throw new CosmosManagerException("Cannot download Nebula '" + canonicalId + "' from '" + resolved.RemoteUrl + "' while --offline is active.");
                    }
                    string cacheDir = CosmosPathResolver.GetCacheDirectory(spaceHome);
                    if (!Directory.Exists(cacheDir))
                    {
                        Directory.CreateDirectory(cacheDir);
                    }
                    string cacheFile = Path.Combine(cacheDir, SanitizePathSegment(canonicalId) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".zip");
                    try
                    {
                        DownloadFile(resolved.RemoteUrl, cacheFile);
                        archiveSha256 = NebulaJson.Sha256HexOfFile(cacheFile);
                        if (!string.IsNullOrEmpty(resolved.ExpectedArchiveSha256) &&
                            !string.Equals(archiveSha256, resolved.ExpectedArchiveSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CosmosManagerException(
                                "SHA-256 checksum mismatch for catalog archive '" + resolved.RemoteUrl + "': expected " + resolved.ExpectedArchiveSha256 + ", got " + archiveSha256 + ".");
                        }
                        if (isDirect && !string.IsNullOrEmpty(opts.ExpectedSha256) &&
                            !string.Equals(archiveSha256, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CosmosManagerException(
                                "SHA-256 checksum mismatch for downloaded archive '" + resolved.RemoteUrl + "': expected " + opts.ExpectedSha256 + ", got " + archiveSha256 + ".");
                        }
                        NebulaZipArchive.Extract(cacheFile, stagingDir);
                        stagedSpaceRoot = LocateNebulaRootInDirectory(stagingDir, resolved.RemoteUrl);
                    }
                    finally
                    {
                        TryDeleteFile(cacheFile);
                    }
                }
                else
                {
                    throw new CosmosManagerException("No source could be resolved for Nebula '" + canonicalId + "'.");
                }

                NebulaManifest manifest = NebulaManifest.LoadFromDirectory(stagedSpaceRoot);
                // A matching ZIP digest and a satisfied range do not establish release identity.
                if (resolved.CatalogVersion != null &&
                    (!string.Equals(manifest.Id, canonicalId, StringComparison.OrdinalIgnoreCase) ||
                     !string.Equals(manifest.Version, resolved.CatalogVersion, StringComparison.Ordinal)))
                {
                    throw new CosmosManagerException("Catalog archive mismatch: expected '" + canonicalId + "@" +
                        resolved.CatalogVersion + "', got '" + manifest.Id + "@" + manifest.Version + "'.");
                }
                string preferredAdapter = opts.Adapter;
                if (string.IsNullOrEmpty(preferredAdapter) && projectManifest != null && projectManifest.Adapters != null)
                {
                    string mappedAdapter;
                    if (projectManifest.Adapters.TryGetValue(manifest.Id, out mappedAdapter))
                    {
                        preferredAdapter = mappedAdapter;
                    }
                }

                NebulaAdapterSpec selectedAdapter = ValidateManifestForInstall(manifest, canonicalId, requestedName, constraint, preferredAdapter, effectiveNoExperimental);
                VerifyManifestFileHashes(manifest, stagedSpaceRoot);

                string treeSha256 = ComputeDirectorySha256(stagedSpaceRoot);
                if (isDirect && string.IsNullOrEmpty(archiveSha256) && !string.IsNullOrEmpty(opts.ExpectedSha256) &&
                    !string.Equals(treeSha256, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new CosmosManagerException(
                        "SHA-256 checksum mismatch for Nebula '" + manifest.Id + "': expected " + opts.ExpectedSha256 + ", got " + treeSha256 + ".");
                }
                if (opts.Frozen && lockedEntry != null)
                {
                    if (!string.Equals(manifest.Version, lockedEntry.Version, StringComparison.Ordinal))
                    {
                        throw new CosmosManagerException("Frozen mode version mismatch for '" + manifest.Id + "': locked " + lockedEntry.Version + ", source has " + manifest.Version + ".");
                    }
                    if (!string.IsNullOrEmpty(lockedEntry.Sha256) &&
                        !string.Equals(treeSha256, lockedEntry.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new CosmosManagerException("Frozen mode SHA-256 mismatch for '" + manifest.Id + "': locked " + lockedEntry.Sha256 + ", got " + treeSha256 + ".");
                    }
                }

                string targetDir = CosmosPathResolver.GetInstallDirectory(spaceHome, manifest.Id, manifest.Version);

                var depIds = new List<string>();
                foreach (KeyValuePair<string, string> dep in manifest.Dependencies)
                {
                    depIds.Add(dep.Key);
                }
                depIds.Sort(StringComparer.Ordinal);

                var lockEntry = new CosmosLockEntry();
                lockEntry.Id = manifest.Id;
                lockEntry.Version = manifest.Version;
                lockEntry.Requested = constraint;
                lockEntry.Source = resolved.SourceDisplay;
                lockEntry.Sha256 = treeSha256;
                lockEntry.ArchiveSha256 = archiveSha256;
                lockEntry.Adapter = selectedAdapter.Kind;
                lockEntry.AbiVersion = manifest.AbiVersion;
                lockEntry.Experimental = manifest.IsExperimental(selectedAdapter);
                lockEntry.Direct = isDirect || (projectManifest != null && projectManifest.Nebulae.ContainsKey(manifest.Id));
                lockEntry.Dependencies = depIds;

                CosmosIndexEntry indexEntry = CosmosIndexEntry.FromManifest(manifest, targetDir, selectedAdapter.Kind);

                if (!opts.DryRun)
                {
                    if (lockfile != null && !opts.Frozen)
                    {
                        lockfile.Upsert(lockEntry);
                    }
                    index.Upsert(indexEntry);
                }

                var result = new CosmosInstallResult();
                result.Manifest = manifest;
                result.LockEntry = lockEntry;
                result.IndexEntry = indexEntry;
                result.InstalledPath = targetDir;
                result.WasAlreadyInstalled = false;
                result.DryRun = opts.DryRun;
                installedMap[manifest.Id] = result;

                if (!opts.DryRun)
                {
                    // Defer promotion until the entire transitive dependency graph succeeds.
                    var promo = new PendingPromotion();
                    promo.StagingDir = stagingDir;
                    promo.StagedSpaceRoot = stagedSpaceRoot;
                    promo.TargetDir = targetDir;
                    promo.TreeSha256 = treeSha256;
                    promo.Result = result;
                    pendingPromotions.Add(promo);
                    stagedForPromotion = true;
                }

                foreach (KeyValuePair<string, string> dep in manifest.Dependencies)
                {
                    CosmosInstallResult depRes = InstallRecursive(
                        dep.Key, dep.Key, dep.Value, null, false,
                        projectRoot, workingDir, spaceHome, opts, effectiveNoExperimental,
                        projectManifest, lockfile, index, extraSourceDirs, visiting, installedMap, pendingPromotions, remoteCatalog);
                    result.Dependencies.Add(depRes);
                }

                return result;
            }
            finally
            {
                visiting.RemoveAt(visiting.Count - 1);
                if (!stagedForPromotion && !string.IsNullOrEmpty(stagingDir))
                {
                    TryDeleteDirectory(stagingDir);
                }
            }
        }

        private static void CommitPendingPromotions(List<PendingPromotion> pendingPromotions)
        {
            for (int i = 0; i < pendingPromotions.Count; i++)
            {
                PendingPromotion promo = pendingPromotions[i];
                bool alreadyInstalled = PromoteStagedDirectory(promo.StagedSpaceRoot, promo.TargetDir, promo.TreeSha256);
                promo.Result.WasAlreadyInstalled = alreadyInstalled;
                promo.Result.Manifest.RootDirectory = promo.TargetDir;
            }
        }

        private static void CleanupPendingStaging(List<PendingPromotion> pendingPromotions)
        {
            for (int i = 0; i < pendingPromotions.Count; i++)
            {
                string dir = pendingPromotions[i].StagingDir;
                if (!string.IsNullOrEmpty(dir))
                {
                    TryDeleteDirectory(dir);
                }
            }
            pendingPromotions.Clear();
        }

        private static NebulaAdapterSpec ValidateManifestForInstall(
            NebulaManifest manifest,
            string expectedId,
            string requestedName,
            string constraint,
            string preferredAdapter,
            bool noExperimental)
        {
            List<string> errors = manifest.Validate();
            if (errors.Count > 0)
            {
                throw new CosmosManagerException("Invalid nebula.json for '" + (manifest.Id ?? requestedName) + "': " + string.Join("; ", errors.ToArray()));
            }
            if (!NebulaManifest.IsSupportedAbiVersion(manifest.AbiVersion))
            {
                throw new CosmosManagerException("Incompatible Nebula ABI '" + manifest.AbiVersion + "' (expected '" + NebulaManifest.CurrentAbiVersion + "' or legacy '" + NebulaManifest.LegacyAbiVersion + "').");
            }
            if (!string.IsNullOrEmpty(expectedId) &&
                !string.Equals(manifest.Id, expectedId, StringComparison.OrdinalIgnoreCase) &&
                !manifest.MatchesName(requestedName))
            {
                throw new CosmosManagerException("Manifest id '" + manifest.Id + "' does not match requested Nebula '" + requestedName + "'.");
            }
            if (!NebulaVersionConstraint.Satisfies(manifest.Version, constraint))
            {
                throw new CosmosManagerException("Nebula '" + manifest.Id + "' version '" + manifest.Version + "' does not satisfy constraint '" + constraint + "'.");
            }

            NebulaAdapterSpec selected;
            if (!string.IsNullOrEmpty(preferredAdapter))
            {
                selected = manifest.SelectAdapter(preferredAdapter);
                if (selected == null)
                {
                    throw new CosmosManagerException("Nebula '" + manifest.Id + "' does not provide adapter '" + preferredAdapter + "'.");
                }
            }
            else
            {
                selected = manifest.Adapter;
            }
            if (selected == null)
            {
                throw new CosmosManagerException("Nebula '" + manifest.Id + "' has no adapter configured.");
            }
            if (noExperimental && manifest.IsExperimental(selected))
            {
                throw new CosmosManagerException("Nebula '" + manifest.Id + "' (adapter '" + selected.Kind + "') is experimental and blocked by --no-experimental.");
            }
            foreach (KeyValuePair<string, string> star in manifest.Stars)
            {
                string facadePath = CosmosPathResolver.CombineRelative(manifest.RootDirectory, star.Value);
                if (facadePath == null || !File.Exists(facadePath))
                {
                    throw new CosmosManagerException("Nebula '" + manifest.Id + "' Star '" + star.Key + "' references missing facade '" + star.Value + "'.");
                }
            }
            return selected;
        }

        private static void VerifyManifestFileHashes(NebulaManifest manifest, string rootDir)
        {
            if (manifest.Files != null)
            {
                foreach (KeyValuePair<string, string> kv in manifest.Files)
                {
                    string filePath = CosmosPathResolver.CombineRelative(rootDir, kv.Key);
                    if (filePath == null || !File.Exists(filePath))
                    {
                        throw new CosmosManagerException("Nebula '" + manifest.Id + "' is missing integrity-tracked file '" + kv.Key + "'.");
                    }
                    string actual = NebulaJson.Sha256HexOfFile(filePath);
                    if (!string.Equals(actual, kv.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new CosmosManagerException(
                            "SHA-256 mismatch for file '" + kv.Key + "' in Nebula '" + manifest.Id + "': expected " + kv.Value + ", got " + actual + ".");
                    }
                }
            }
            List<NebulaAdapterSpec> adapters = manifest.AllAdapters();
            for (int i = 0; i < adapters.Count; i++)
            {
                if (adapters[i].Platforms == null)
                {
                    continue;
                }
                for (int p = 0; p < adapters[i].Platforms.Count; p++)
                {
                    NebulaPlatformArtifact art = adapters[i].Platforms[p];
                    if (string.IsNullOrEmpty(art.Path) || string.IsNullOrEmpty(art.Sha256))
                    {
                        continue;
                    }
                    string artPath = CosmosPathResolver.CombineRelative(rootDir, art.Path);
                    if (artPath != null && File.Exists(artPath))
                    {
                        string actual = NebulaJson.Sha256HexOfFile(artPath);
                        if (!string.Equals(actual, art.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CosmosManagerException(
                                "SHA-256 mismatch for platform artifact '" + art.Path + "' in Nebula '" + manifest.Id + "': expected " + art.Sha256 + ", got " + actual + ".");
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
                catch (CosmosManagerException)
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

        private static string LocateNebulaRootInDirectory(string extractDir, string sourceLabel)
        {
            if (NebulaManifest.FindManifestPath(extractDir) != null)
            {
                return extractDir;
            }
            string[] files = Directory.GetFiles(extractDir);
            string[] subdirs = Directory.GetDirectories(extractDir);
            if (files.Length == 0 && subdirs.Length == 1 &&
                NebulaManifest.FindManifestPath(subdirs[0]) != null)
            {
                return subdirs[0];
            }
            throw new CosmosManagerException("Source '" + sourceLabel + "' does not contain a '" + NebulaManifest.FileName + "' manifest.");
        }

        private static string ResolveCanonicalOrCustomId(
            string requestedName,
            string sourceOverride,
            string projectRoot,
            string spaceHome,
            List<string> extraSourceDirs,
            RemoteCatalogContext remoteCatalog)
        {
            NebulaCatalogEntry cat;
            if (NebulaCatalog.TryResolve(requestedName, out cat))
            {
                return cat.Id;
            }
            if (!string.IsNullOrEmpty(sourceOverride))
            {
                return requestedName;
            }
            string localProbe = FindLocalNebulaPath(requestedName, requestedName, "*", projectRoot, projectRoot, spaceHome, extraSourceDirs);
            if (localProbe != null)
            {
                return requestedName;
            }
            string storeProbe = FindInstalledVersionInStore(spaceHome, requestedName, "*");
            if (storeProbe != null)
            {
                return requestedName;
            }
            if (remoteCatalog != null)
            {
                string remoteId;
                if (remoteCatalog.TryResolveId(requestedName, out remoteId))
                {
                    return remoteId;
                }
            }
            throw new CosmosUsageException(NebulaCatalog.FormatUnknownNebulaMessage(requestedName));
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
            bool offline,
            RemoteCatalogContext remoteCatalog)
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
                    if (NebulaManifest.FindManifestPath(fullSource) != null)
                    {
                        var dirRes = new ResolvedSource();
                        dirRes.SourceDisplay = fullSource;
                        dirRes.LocalDirectory = fullSource;
                        return dirRes;
                    }
                    // Also allow --from <nebulae-parent-dir> containing <id>/, <id>.zip, or packed releases/<id>-v<ver>/<id>-<ver>.zip
                    string nested = ProbeDirectoryForNebula(fullSource, canonicalId, requestedName, constraint);
                    if (nested != null)
                    {
                        return BuildLocalResolvedSource(nested);
                    }
                    throw new CosmosManagerException("Directory '" + fullSource + "' does not contain '" + NebulaManifest.FileName + "' or Nebula '" + canonicalId + "'.");
                }
                if (File.Exists(fullSource))
                {
                    var zipRes = new ResolvedSource();
                    zipRes.SourceDisplay = fullSource;
                    zipRes.LocalZipPath = fullSource;
                    return zipRes;
                }
                throw new CosmosManagerException("Specified source path does not exist: " + sourceOverride);
            }

            string localPath = FindLocalNebulaPath(canonicalId, requestedName, constraint, projectRoot, workingDir, spaceHome, extraSourceDirs);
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

            NebulaCatalogEntry catalogEntry;
            bool isPlanned = NebulaCatalog.TryResolve(canonicalId, out catalogEntry) && catalogEntry.Planned;

            if (offline)
            {
                if (isPlanned)
                {
                    throw new CosmosManagerException("Nebula '" + canonicalId + "' is planned and not yet released (no downloadable artifact is available).");
                }
                throw new CosmosManagerException(
                    "Nebula '" + canonicalId + "' (package) was not found in local sources or store while --offline is active. Provide --from <dir|zip> or load it first.");
            }

            ResolvedSource catalogSource = remoteCatalog.Resolve(canonicalId, constraint);
            if (catalogSource != null) return catalogSource;

            if (isPlanned)
            {
                throw new CosmosManagerException("Nebula '" + canonicalId + "' is planned and not yet released (no downloadable artifact is available).");
            }

            string remoteUrl = BuildRemoteReleaseUrl(canonicalId, constraint);
            if (!string.IsNullOrEmpty(remoteUrl))
            {
                var remote = new ResolvedSource();
                remote.SourceDisplay = remoteUrl;
                remote.RemoteUrl = remoteUrl;
                return remote;
            }

            throw new CosmosManagerException(
                "No local or catalog source found for Nebula '" + canonicalId + "' (version '" + constraint + "'). Provide --from <dir|zip|url> or pin an exact version for GitHub Releases.");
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

        private static string GetConfiguredRegistryBase()
        {
            string registryBase = Environment.GetEnvironmentVariable(RegistryUrlEnvVar);
            if (string.IsNullOrEmpty(registryBase) || registryBase.Trim().Length == 0)
            {
                string legacyBase = Environment.GetEnvironmentVariable(LegacyRegistryUrlEnvVar);
                if (!string.IsNullOrEmpty(legacyBase) && legacyBase.Trim().Length > 0)
                {
                    CosmosDeprecation.EmitNote("note: 'ERA_SPACE_REGISTRY_URL' is now 'ERA_COSMOS_REGISTRY_URL'");
                    registryBase = legacyBase;
                }
            }
            return (!string.IsNullOrEmpty(registryBase) && registryBase.Trim().Length > 0)
                ? registryBase.Trim().TrimEnd('/')
                : null;
        }

        private static string BuildRemoteReleaseUrl(string canonicalId, string constraint)
        {
            NebulaVersion pinned;
            if (!NebulaVersion.TryParse(constraint, out pinned))
            {
                return null;
            }
            string registryBase = GetConfiguredRegistryBase();
            string baseUrl = !string.IsNullOrEmpty(registryBase)
                ? (registryBase.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    ? GetUrlParent(registryBase)
                    : registryBase)
                : DefaultGitHubReleaseBase;
            return baseUrl + "/" + canonicalId + "-v" + pinned.Original + "/" + canonicalId + "-" + pinned.Original + ".zip";
        }

        private static string GetUrlParent(string url)
        {
            int slash = url.LastIndexOf('/');
            return (slash > 8) ? url.Substring(0, slash) : url;
        }

        private static string DetectCurrentPlatform()
        {
#if NET5_0_OR_GREATER
            string arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
            if (OperatingSystem.IsWindows()) return "win-" + arch;
            if (OperatingSystem.IsMacOS()) return "osx-" + arch;
            if (OperatingSystem.IsLinux()) return "linux-" + arch;
            return "unknown-" + arch;
#else
            return Environment.Is64BitProcess ? "win-x64" : "win-x86";
#endif
        }

        private static RemoteCatalogContext LoadRemoteCatalogContext()
        {
            var ctx = new RemoteCatalogContext();
            string registryBase = GetConfiguredRegistryBase();
            if (string.IsNullOrEmpty(registryBase) || !IsHttpUrl(registryBase))
            {
                return ctx;
            }

            string[] candidates;
            if (registryBase.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                candidates = new string[] { registryBase };
            }
            else
            {
                candidates = new string[]
                {
                    registryBase + "/catalog.v2.json",
                    registryBase + "/catalog.json"
                };
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                string jsonText;
                if (!TryDownloadString(candidates[i], out jsonText) || string.IsNullOrEmpty(jsonText))
                {
                    continue;
                }
                if (TryParseRemoteCatalogJson(jsonText, ctx))
                {
                    break;
                }
            }
            return ctx;
        }

        private static bool TryParseRemoteCatalogJson(string jsonText, RemoteCatalogContext ctx)
        {
            try
            {
                NebulaJsonObject root = NebulaJson.ParseObject(jsonText);
                List<object> list = root.GetArray("nebulae");
                if (list == null)
                {
                    return false;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    NebulaJsonObject item = list[i] as NebulaJsonObject;
                    if (item == null)
                    {
                        continue;
                    }
                    string id = item.GetString("id");
                    string version = item.GetString("version");
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(version))
                    {
                        continue;
                    }
                    var pkg = new RemoteCatalogPackage();
                    pkg.Id = id;
                    pkg.Version = version;
                    List<object> aliases = item.GetArray("aliases");
                    if (aliases != null)
                    {
                        for (int a = 0; a < aliases.Count; a++)
                        {
                            string aliasStr = aliases[a] as string;
                            if (!string.IsNullOrEmpty(aliasStr))
                            {
                                pkg.Aliases.Add(aliasStr);
                            }
                        }
                    }
                    List<object> artifacts = item.GetArray("artifacts");
                    if (artifacts != null)
                    {
                        for (int k = 0; k < artifacts.Count; k++)
                        {
                            NebulaJsonObject artObj = artifacts[k] as NebulaJsonObject;
                            if (artObj == null)
                            {
                                continue;
                            }
                            string artUrl = artObj.GetString("url");
                            if (string.IsNullOrEmpty(artUrl))
                            {
                                continue;
                            }
                            var art = new RemoteCatalogArtifact();
                            art.Platform = artObj.GetString("platform");
                            art.Url = artUrl;
                            art.Sha256 = artObj.GetString("sha256");
                            pkg.Artifacts.Add(art);
                        }
                    }
                    ctx.Packages.Add(pkg);
                }
                return true;
            }
            catch (NebulaJsonException)
            {
                return false;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static string FindLocalNebulaPath(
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
            if (string.IsNullOrEmpty(envSources))
            {
                string legacySources = Environment.GetEnvironmentVariable(LegacyExtraSourcesEnvVar);
                if (!string.IsNullOrEmpty(legacySources))
                {
                    CosmosDeprecation.EmitNote("note: 'ERA_SPACE_SOURCES' is now 'ERA_COSMOS_SOURCES'");
                    envSources = legacySources;
                }
            }
            if (!string.IsNullOrEmpty(envSources))
            {
                string[] parts = envSources.Split(new char[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    AddSearchRoot(searchRoots, parts[i]);
                }
            }
            AddAncestorNebulaeDirs(searchRoots, workingDir);
            AddAncestorNebulaeDirs(searchRoots, projectRoot);
            string eraRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
            if (!string.IsNullOrEmpty(eraRoot))
            {
                AddSearchRoot(searchRoots, Path.Combine(eraRoot, "nebulae"));
                AddSearchRoot(searchRoots, Path.Combine(eraRoot, "spaces"));
            }
            AddAncestorNebulaeDirs(searchRoots, Directory.GetCurrentDirectory());
            AddAncestorNebulaeDirs(searchRoots, AppDomain.CurrentDomain.BaseDirectory);
            if (!string.IsNullOrEmpty(spaceHome))
            {
                AddSearchRoot(searchRoots, Path.Combine(spaceHome, "sources"));
            }

            for (int i = 0; i < searchRoots.Count; i++)
            {
                string found = ProbeDirectoryForNebula(searchRoots[i], canonicalId, requestedName, constraint);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        private static void AddAncestorNebulaeDirs(List<string> roots, string startDir)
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
                string nebulaeCandidate = Path.Combine(dir, "nebulae");
                if (Directory.Exists(nebulaeCandidate))
                {
                    AddSearchRoot(roots, nebulaeCandidate);
                }
                string legacyCandidate = Path.Combine(dir, "spaces");
                if (Directory.Exists(legacyCandidate))
                {
                    AddSearchRoot(roots, legacyCandidate);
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

        private static string ProbeDirectoryForNebula(string dir, string canonicalId, string requestedName, string constraint)
        {
            string[] names = string.Equals(canonicalId, requestedName, StringComparison.OrdinalIgnoreCase)
                ? new string[] { canonicalId }
                : new string[] { canonicalId, requestedName };

            for (int i = 0; i < names.Length; i++)
            {
                string sub = Path.Combine(dir, names[i]);
                if (Directory.Exists(sub) && NebulaManifest.FindManifestPath(sub) != null)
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
                string packedZip = FindBestPackedZip(dir, names[i], constraint);
                if (packedZip != null)
                {
                    return packedZip;
                }
                string releasesSub = Path.Combine(dir, "releases");
                if (Directory.Exists(releasesSub))
                {
                    string nestedPacked = FindBestPackedZip(releasesSub, names[i], constraint);
                    if (nestedPacked != null)
                    {
                        return nestedPacked;
                    }
                }
            }
            return null;
        }

        private static string FindBestPackedZip(string dir, string name, string constraint)
        {
            string bestZip = null;
            string bestVersion = null;
            string prefix = name + "-v";
            try
            {
                // Match pack-nebula.ps1 layout: <dir>/<id>-v<version>/<id>-<version>.zip
                string[] subdirs = Directory.GetDirectories(dir);
                for (int i = 0; i < subdirs.Length; i++)
                {
                    string folder = Path.GetFileName(subdirs[i]);
                    if (!folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string ver = folder.Substring(prefix.Length);
                    if (!NebulaVersionConstraint.Satisfies(ver, constraint))
                    {
                        continue;
                    }
                    string candidate = Path.Combine(subdirs[i], name + "-" + ver + ".zip");
                    if (File.Exists(candidate) && (bestVersion == null || NebulaVersion.Compare(ver, bestVersion) > 0))
                    {
                        bestVersion = ver;
                        bestZip = candidate;
                    }
                }
                // Also match flat <dir>/<id>-<version>.zip
                string flatPrefix = name + "-";
                string[] files = Directory.GetFiles(dir, "*.zip");
                for (int i = 0; i < files.Length; i++)
                {
                    string file = Path.GetFileNameWithoutExtension(files[i]);
                    if (!file.StartsWith(flatPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string ver = file.Substring(flatPrefix.Length);
                    if (ver.Length > 0 && NebulaVersionConstraint.Satisfies(ver, constraint) &&
                        (bestVersion == null || NebulaVersion.Compare(ver, bestVersion) > 0))
                    {
                        bestVersion = ver;
                        bestZip = files[i];
                    }
                }
            }
            catch (IOException)
            {
                return null;
            }
            return bestZip;
        }

        private static bool DirectoryMatchesConstraint(string spaceDir, string canonicalId, string constraint)
        {
            try
            {
                NebulaManifest m = NebulaManifest.LoadFromDirectory(spaceDir);
                return string.Equals(m.Id, canonicalId, StringComparison.OrdinalIgnoreCase) &&
                    NebulaVersionConstraint.Satisfies(m.Version, constraint);
            }
            catch (NebulaManifestException)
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
            string idDir = Path.Combine(CosmosPathResolver.GetStoreDirectory(spaceHome), canonicalId);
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
                if (NebulaManifest.FindManifestPath(versionDirs[i]) == null)
                {
                    continue;
                }
                if (!NebulaVersionConstraint.Satisfies(ver, constraint))
                {
                    continue;
                }
                if (bestVersion == null || NebulaVersion.Compare(ver, bestVersion) > 0)
                {
                    bestVersion = ver;
                    bestDir = versionDirs[i];
                }
            }
            return bestDir;
        }

        public static CosmosUnloadResult Unload(string aliasOrId, string projectDir, CosmosUnloadOptions options)
        {
            CosmosUnloadOptions opts = options ?? new CosmosUnloadOptions();
            if (string.IsNullOrEmpty(aliasOrId) || aliasOrId.Trim().Length == 0)
            {
                throw new CosmosUsageException("Nebula (package) name is required.");
            }
            string spaceHome = ResolveCosmosHome(opts.CosmosHomeOverride);
            string name = aliasOrId.Trim();

            var result = new CosmosUnloadResult();

            if (opts.Global)
            {
                CosmosProjectIndex active = LoadGlobalActiveIndex(spaceHome);
                CosmosIndexEntry entry;
                if (!active.TryFindNebula(name, out entry))
                {
                    if (!NebulaCatalog.IsKnownName(name))
                    {
                        throw new CosmosUsageException(NebulaCatalog.FormatUnknownNebulaMessage(name));
                    }
                    throw new CosmosManagerException("Nebula '" + name + "' (package) is not loaded globally.");
                }
                result.Id = entry.Id;
                result.Version = entry.Version;
                result.RemovedFromIndex = true;
                if (!opts.DryRun)
                {
                    active.Remove(entry.Id);
                    active.Save(CosmosPathResolver.GetActiveIndexPath(spaceHome));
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
                if (!NebulaCatalog.IsKnownName(name))
                {
                    throw new CosmosUsageException(NebulaCatalog.FormatUnknownNebulaMessage(name));
                }
                throw new CosmosManagerException("No Cosmos project (era.cosmos.json) found in '" + (projectDir ?? Directory.GetCurrentDirectory()) + "'.");
            }

            CosmosProjectManifest manifest = LoadOrCreateProjectManifest(projectRoot);
            CosmosLockfile lockfile = LoadLockfile(projectRoot);
            CosmosProjectIndex index = LoadProjectIndex(projectRoot);

            string targetId = null;
            CosmosIndexEntry idxEntry;
            if (index.TryFindNebula(name, out idxEntry))
            {
                targetId = idxEntry.Id;
                result.Version = idxEntry.Version;
            }
            else
            {
                NebulaCatalogEntry cat;
                string probe = NebulaCatalog.TryResolve(name, out cat) ? cat.Id : name;
                if (manifest.Nebulae.ContainsKey(probe) || lockfile.Find(probe) != null)
                {
                    targetId = probe;
                }
            }

            if (targetId == null)
            {
                if (!NebulaCatalog.IsKnownName(name))
                {
                    throw new CosmosUsageException(NebulaCatalog.FormatUnknownNebulaMessage(name));
                }
                throw new CosmosManagerException("Nebula '" + name + "' (package) is not loaded in this project.");
            }

            result.Id = targetId;
            if (result.Version == null)
            {
                CosmosLockEntry le = lockfile.Find(targetId);
                if (le != null)
                {
                    result.Version = le.Version;
                }
            }

            bool inManifest = manifest.Nebulae.ContainsKey(targetId);
            result.RemovedFromManifest = inManifest;
            result.RemovedFromIndex = idxEntry != null;

            // Determine reachable Nebulae from remaining direct dependencies.
            var remainingDirect = new List<string>();
            foreach (KeyValuePair<string, string> kv in manifest.Nebulae)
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
                manifest.Nebulae.Remove(targetId);
                manifest.Adapters.Remove(targetId);
                manifest.Sources.Remove(targetId);
                foreach (string alias in new List<string>(manifest.Aliases.Keys))
                    if (manifest.Aliases[alias] == targetId) manifest.Aliases.Remove(alias);

                var purgePaths = new List<string>();
                for (int i = 0; i < toRemove.Count; i++)
                {
                    string remId = toRemove[i];
                    CosmosLockEntry le = lockfile.Find(remId);
                    if (le != null)
                    {
                        purgePaths.Add(CosmosPathResolver.GetInstallDirectory(spaceHome, le.Id, le.Version));
                    }
                    lockfile.Remove(remId);
                    index.Remove(remId);
                }

                BindAliases(manifest, index);
                manifest.Save(CosmosPathResolver.GetWriteProjectManifestPath(projectRoot));
                lockfile.Save(CosmosPathResolver.GetWriteLockfilePath(projectRoot));
                index.Save(CosmosPathResolver.GetWriteProjectIndexPath(projectRoot));

                if (CosmosPathResolver.UsesSpaceCosmosLayout(projectRoot))
                {
                    string projectNebulaeDir = CosmosPathResolver.GetProjectNebulaeDirectory(projectRoot);
                    for (int i = 0; i < toRemove.Count; i++)
                    {
                        string mirroredIdDir = Path.Combine(projectNebulaeDir, toRemove[i]);
                        if (Directory.Exists(mirroredIdDir))
                        {
                            TryDeleteDirectory(mirroredIdDir);
                        }
                    }
                }

                if (opts.Purge)
                {
                    CosmosProjectIndex globalActive = LoadGlobalActiveIndex(spaceHome);
                    var protectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < globalActive.Nebulae.Count; i++)
                    {
                        if (!string.IsNullOrEmpty(globalActive.Nebulae[i].Path))
                        {
                            protectedPaths.Add(Path.GetFullPath(globalActive.Nebulae[i].Path));
                        }
                    }
                    for (int i = 0; i < purgePaths.Count; i++)
                    {
                        string p = Path.GetFullPath(purgePaths[i]);
                        if (!protectedPaths.Contains(p) && Directory.Exists(p))
                        {
                            TryDeleteDirectory(p);
                            if (string.Equals(p, Path.GetFullPath(CosmosPathResolver.GetInstallDirectory(spaceHome, result.Id, result.Version ?? string.Empty)), StringComparison.OrdinalIgnoreCase))
                            {
                                result.PurgedFromStore = !Directory.Exists(p);
                            }
                        }
                    }
                }
            }

            return result;
        }

        private static HashSet<string> ComputeReachableLockIds(CosmosLockfile lockfile, List<string> roots)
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
                CosmosLockEntry e = lockfile.Find(id);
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

        public static CosmosSyncResult Sync(string projectDir, CosmosSyncOptions options)
        {
            CosmosSyncOptions opts = options ?? new CosmosSyncOptions();
            string spaceHome = ResolveCosmosHome(opts.CosmosHomeOverride);
            string projectRoot = ResolveProjectRoot(projectDir, false);
            if (projectRoot == null)
            {
                throw new CosmosManagerException("No Cosmos project (era.cosmos.json) found in '" + (projectDir ?? Directory.GetCurrentDirectory()) + "'.");
            }

            string manifestPath = CosmosPathResolver.ResolveProjectManifestPath(projectRoot);
            if (!File.Exists(manifestPath))
            {
                throw new CosmosManagerException("Project manifest not found: " + manifestPath);
            }
            CosmosProjectManifest projectManifest = CosmosProjectManifest.Load(manifestPath);
            bool effectiveNoExperimental = opts.NoExperimental || !projectManifest.AllowExperimental;

            var syncResult = new CosmosSyncResult();
            string lockPath = CosmosPathResolver.ResolveLockfilePath(projectRoot);

            if (opts.Frozen)
            {
                if (!File.Exists(lockPath))
                {
                    throw new CosmosManagerException("era cosmos sync --frozen requires '" + lockPath + "', which does not exist.");
                }
                CosmosLockfile lockfile = CosmosLockfile.Load(lockPath);
                var index = new CosmosProjectIndex();

                // Verify era.cosmos.json matches era.cosmos.lock without drift.
                foreach (KeyValuePair<string, string> kv in projectManifest.Nebulae)
                {
                    CosmosLockEntry locked = lockfile.Find(kv.Key);
                    if (locked == null)
                    {
                        throw new CosmosManagerException("Frozen sync failed: Nebula '" + kv.Key + "' in era.cosmos.json is missing from era.cosmos.lock.");
                    }
                    if (!NebulaVersionConstraint.Satisfies(locked.Version, kv.Value))
                    {
                        throw new CosmosManagerException("Frozen sync failed: locked '" + kv.Key + "@" + locked.Version + "' does not satisfy '" + kv.Value + "' in era.cosmos.json.");
                    }
                }
                for (int i = 0; i < lockfile.Entries.Count; i++)
                {
                    CosmosLockEntry entry = lockfile.Entries[i];
                    if (entry.Direct && !projectManifest.Nebulae.ContainsKey(entry.Id))
                    {
                        throw new CosmosManagerException("Frozen sync failed: direct lockfile entry '" + entry.Id + "' is no longer listed in era.cosmos.json.");
                    }
                }

                // Verify every locked entry's store directory and hashes.
                for (int i = 0; i < lockfile.Entries.Count; i++)
                {
                    CosmosLockEntry entry = lockfile.Entries[i];
                    string installDir = CosmosPathResolver.GetInstallDirectory(spaceHome, entry.Id, entry.Version);
                    if (!Directory.Exists(installDir))
                    {
                        var installOpts = new CosmosInstallOptions();
                        installOpts.Frozen = true;
                        installOpts.Offline = opts.Offline;
                        installOpts.NoExperimental = effectiveNoExperimental;
                        installOpts.DryRun = opts.DryRun;
                        installOpts.Adapter = entry.Adapter;
                        installOpts.CosmosHomeOverride = spaceHome;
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
                        NebulaManifest m = NebulaManifest.LoadFromDirectory(installDir);
                        NebulaAdapterSpec adapter = ValidateManifestForInstall(m, entry.Id, entry.Id, entry.Version, entry.Adapter, effectiveNoExperimental);
                        VerifyManifestFileHashes(m, installDir);
                        string actualHash = ComputeDirectorySha256(installDir);
                        if (string.IsNullOrEmpty(entry.Sha256) ||
                            !string.Equals(actualHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CosmosManagerException(
                                "Frozen sync failed: SHA-256 tamper/mismatch for '" + entry.Id + "@" + entry.Version + "': expected " + (entry.Sha256 ?? "<missing>") + ", got " + actualHash + ".");
                        }
                        index.Upsert(CosmosIndexEntry.FromManifest(m, installDir, adapter.Kind));
                    }
                    syncResult.VerifiedCount++;
                    syncResult.SyncedIds.Add(entry.Id);
                }

                BindAliases(projectManifest, index);
                if (!opts.DryRun)
                {
                    if (CosmosPathResolver.UsesSpaceCosmosLayout(projectRoot))
                    {
                        for (int i = 0; i < lockfile.Entries.Count; i++)
                        {
                            CosmosLockEntry entry = lockfile.Entries[i];
                            string installDir = CosmosPathResolver.GetInstallDirectory(spaceHome, entry.Id, entry.Version);
                            if (Directory.Exists(installDir))
                            {
                                MirrorNebulaToProjectSpace(installDir, projectRoot, entry.Id, entry.Version);
                            }
                        }
                    }
                    index.Save(CosmosPathResolver.GetWriteProjectIndexPath(projectRoot));
                }
                return syncResult;
            }

            // Non-frozen sync: install/verify all Nebulae declared in era.cosmos.json.
            var newLockfile = new CosmosLockfile();
            var newIndex = new CosmosProjectIndex();
            var visiting = new List<string>();
            var installedMap = new Dictionary<string, CosmosInstallResult>(StringComparer.Ordinal);
            var pendingPromotions = new List<PendingPromotion>();
            RemoteCatalogContext remoteCatalog = opts.Offline ? new RemoteCatalogContext() : LoadRemoteCatalogContext();
            var extraDirs = new List<string>();
            if (!string.IsNullOrEmpty(opts.SourceDirectory))
            {
                extraDirs.Add(opts.SourceDirectory);
            }

            try
            {
                foreach (KeyValuePair<string, string> kv in projectManifest.Nebulae)
                {
                    var installOpts = new CosmosInstallOptions();
                    installOpts.Frozen = false;
                    installOpts.Offline = opts.Offline;
                    installOpts.NoExperimental = effectiveNoExperimental;
                    installOpts.DryRun = opts.DryRun;
                    installOpts.CosmosHomeOverride = spaceHome;
                    string preferredAdapter;
                    if (projectManifest.Adapters.TryGetValue(kv.Key, out preferredAdapter))
                    {
                        installOpts.Adapter = preferredAdapter;
                    }
                    string sourceOverride;
                    projectManifest.Sources.TryGetValue(kv.Key, out sourceOverride);

                    CosmosInstallResult res = InstallRecursive(
                        kv.Key, kv.Key, kv.Value, sourceOverride, true,
                        projectRoot, projectRoot, spaceHome, installOpts, effectiveNoExperimental,
                        projectManifest, newLockfile, newIndex, extraDirs, visiting, installedMap, pendingPromotions, remoteCatalog);
                    if (res.WasAlreadyInstalled)
                    {
                        syncResult.VerifiedCount++;
                    }
                    else
                    {
                        syncResult.InstalledCount++;
                    }
                }

                if (!opts.DryRun)
                {
                    CommitPendingPromotions(pendingPromotions);
                }
            }
            finally
            {
                CleanupPendingStaging(pendingPromotions);
            }

            foreach (string id in installedMap.Keys)
            {
                syncResult.SyncedIds.Add(id);
            }
            syncResult.SyncedIds.Sort(StringComparer.Ordinal);

            BindAliases(projectManifest, newIndex);
            if (!opts.DryRun)
            {
                if (CosmosPathResolver.UsesSpaceCosmosLayout(projectRoot))
                {
                    foreach (CosmosInstallResult installed in installedMap.Values)
                    {
                        string storeDir = CosmosPathResolver.GetInstallDirectory(spaceHome, installed.Manifest.Id, installed.Manifest.Version);
                        MirrorNebulaToProjectSpace(storeDir, projectRoot, installed.Manifest.Id, installed.Manifest.Version);
                    }
                }
                newLockfile.Save(CosmosPathResolver.GetWriteLockfilePath(projectRoot));
                newIndex.Save(CosmosPathResolver.GetWriteProjectIndexPath(projectRoot));
            }
            return syncResult;
        }

        public static List<CosmosInstallResult> Update(IList<string> names, string projectDir, CosmosInstallOptions options)
        {
            CosmosInstallOptions opts = options ?? new CosmosInstallOptions();
            if (opts.Frozen)
            {
                throw new CosmosManagerException("era cosmos update cannot be run with --frozen.");
            }
            string projectRoot = ResolveProjectRoot(projectDir, false);
            if (projectRoot == null)
            {
                throw new CosmosManagerException("No Cosmos project (era.cosmos.json) found in '" + (projectDir ?? Directory.GetCurrentDirectory()) + "'.");
            }
            CosmosProjectManifest manifest = LoadOrCreateProjectManifest(projectRoot);
            var targets = new List<string>();
            if (names == null || names.Count == 0)
            {
                foreach (KeyValuePair<string, string> kv in manifest.Nebulae)
                {
                    targets.Add(kv.Key);
                }
            }
            else
            {
                for (int i = 0; i < names.Count; i++)
                {
                    NebulaCatalogEntry cat;
                    string id = NebulaCatalog.TryResolve(names[i], out cat) ? cat.Id : names[i];
                    string aliasId;
                    if (manifest.Aliases.TryGetValue(names[i], out aliasId)) id = aliasId;
                    if (!manifest.Nebulae.ContainsKey(id))
                    {
                        if (!NebulaCatalog.IsKnownName(names[i]))
                        {
                            throw new CosmosUsageException(NebulaCatalog.FormatUnknownNebulaMessage(names[i]));
                        }
                        throw new CosmosManagerException("Nebula '" + names[i] + "' is not listed in era.cosmos.json.");
                    }
                    targets.Add(id);
                }
            }

            var results = new List<CosmosInstallResult>();
            for (int i = 0; i < targets.Count; i++)
            {
                string id = targets[i];
                string constraint = manifest.Nebulae[id];
                string src;
                manifest.Sources.TryGetValue(id, out src);
                results.Add(InstallFromSource(id, constraint, src, projectRoot, opts));
            }
            return results;
        }

        public static List<CosmosListItem> List(string projectDir, bool includeGlobal, string cosmosHomeOverride)
        {
            string spaceHome = ResolveCosmosHome(cosmosHomeOverride);
            var items = new List<CosmosListItem>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            if (!includeGlobal)
            {
                string projectRoot = ResolveProjectRoot(projectDir, false);
                if (projectRoot != null)
                {
                    string manifestPath = CosmosPathResolver.ResolveProjectManifestPath(projectRoot);
                    CosmosProjectManifest manifest = File.Exists(manifestPath)
                        ? CosmosProjectManifest.Load(manifestPath)
                        : new CosmosProjectManifest();
                    CosmosProjectIndex idx = LoadProjectIndex(projectRoot);
                    for (int i = 0; i < idx.Nebulae.Count; i++)
                    {
                        CosmosIndexEntry e = idx.Nebulae[i];
                        var item = new CosmosListItem();
                        item.Id = e.Id;
                        item.Version = e.Version;
                        item.Adapter = e.Adapter;
                        item.Path = e.Path;
                        item.Experimental = e.Experimental;
                        item.Direct = manifest.Nebulae.ContainsKey(e.Id);
                        item.Global = false;
                        item.Aliases = new List<string>(e.Aliases ?? new List<string>());
                        foreach (var pair in idx.ProjectAliases)
                            if (pair.Value == e.Id && !item.Aliases.Exists(a => string.Equals(a, pair.Key, StringComparison.OrdinalIgnoreCase)))
                                item.Aliases.Add(pair.Key);
                        items.Add(item);
                        seen.Add(e.Id);
                    }
                }
            }

            if (includeGlobal || items.Count == 0)
            {
                CosmosProjectIndex globalIdx = LoadGlobalActiveIndex(spaceHome);
                for (int i = 0; i < globalIdx.Nebulae.Count; i++)
                {
                    CosmosIndexEntry e = globalIdx.Nebulae[i];
                    if (seen.Contains(e.Id))
                    {
                        continue;
                    }
                    var item = new CosmosListItem();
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

        private static int CompareListItems(CosmosListItem a, CosmosListItem b)
        {
            return string.CompareOrdinal(a.Id, b.Id);
        }

        public static List<NebulaCatalogEntry> Search(string query)
        {
            return NebulaCatalog.Search(query);
        }

        public static CosmosInfoReport Info(string aliasOrId, string projectDir, string cosmosHomeOverride)
        {
            if (string.IsNullOrEmpty(aliasOrId) || aliasOrId.Trim().Length == 0)
            {
                throw new CosmosUsageException("Nebula (package) name is required for 'cosmos info'.");
            }
            string query = aliasOrId.Trim();
            string spaceHome = ResolveCosmosHome(cosmosHomeOverride);

            CosmosIndexEntry idxEntry = null;
            string projectRoot = ResolveProjectRoot(projectDir, false);
            if (projectRoot != null)
            {
                CosmosProjectIndex projIdx = LoadProjectIndex(projectRoot);
                projIdx.TryFindNebula(query, out idxEntry);
            }
            if (idxEntry == null)
            {
                CosmosProjectIndex globalIdx = LoadGlobalActiveIndex(spaceHome);
                globalIdx.TryFindNebula(query, out idxEntry);
            }

            NebulaCatalogEntry catEntry;
            NebulaCatalog.TryResolve(query, out catEntry);
            if (catEntry == null && idxEntry != null)
            {
                NebulaCatalog.TryResolve(idxEntry.Id, out catEntry);
            }

            if (idxEntry == null && catEntry == null)
            {
                throw new CosmosUsageException(NebulaCatalog.FormatUnknownNebulaMessage(query));
            }

            var report = new CosmosInfoReport();
            report.Query = query;
            report.Id = idxEntry != null ? idxEntry.Id : catEntry.Id;
            report.Installed = idxEntry != null;
            report.IndexEntry = idxEntry;
            report.CatalogEntry = catEntry;

            if (idxEntry != null && !string.IsNullOrEmpty(idxEntry.Path) &&
                NebulaManifest.FindManifestPath(idxEntry.Path) != null)
            {
                try
                {
                    report.Manifest = idxEntry.LoadManifest();
                }
                catch (NebulaManifestException)
                {
                }
            }
            return report;
        }

        public static CosmosDoctorReport Doctor(string projectDir, bool includeGlobal, bool noExperimental, string cosmosHomeOverride)
        {
            string spaceHome = ResolveCosmosHome(cosmosHomeOverride);
            string projectRoot = includeGlobal ? null : ResolveProjectRoot(projectDir, false);

            var report = new CosmosDoctorReport();
            report.CosmosHome = spaceHome;
            report.ProjectRoot = projectRoot ?? string.Empty;

            CosmosProjectManifest projectManifest = null;
            CosmosLockfile lockfile = null;
            CosmosProjectIndex activeIndex = null;

            if (!includeGlobal && projectRoot != null)
            {
                string manifestPath = CosmosPathResolver.ResolveProjectManifestPath(projectRoot);
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        projectManifest = CosmosProjectManifest.Load(manifestPath);
                        if (projectManifest.SchemaVersion != CosmosProjectManifest.CurrentSchemaVersion)
                        {
                            report.Errors.Add("era.cosmos.json has unsupported schemaVersion " + projectManifest.SchemaVersion.ToString(CultureInfo.InvariantCulture) + ".");
                        }
                        if (!projectManifest.AllowExperimental)
                        {
                            noExperimental = true;
                        }
                    }
                    catch (NebulaManifestException ex)
                    {
                        report.Errors.Add("era.cosmos.json error: " + ex.Message);
                    }
                }
                string lockPath = CosmosPathResolver.ResolveLockfilePath(projectRoot);
                if (File.Exists(lockPath))
                {
                    try
                    {
                        lockfile = CosmosLockfile.Load(lockPath);
                    }
                    catch (NebulaManifestException ex)
                    {
                        report.Errors.Add("era.cosmos.lock error: " + ex.Message);
                    }
                }
                string idxPath = CosmosPathResolver.ResolveProjectIndexPath(projectRoot);
                if (File.Exists(idxPath))
                {
                    try
                    {
                        activeIndex = CosmosProjectIndex.Load(idxPath);
                    }
                    catch (NebulaManifestException ex)
                    {
                        report.Errors.Add(".era/cosmos/index.json error: " + ex.Message);
                    }
                }
                else
                {
                    activeIndex = new CosmosProjectIndex();
                    if (projectManifest != null && projectManifest.Nebulae.Count > 0)
                    {
                        report.Errors.Add("Project has Nebulae declared in era.cosmos.json but .era/cosmos/index.json is missing. Run 'era cosmos sync'.");
                    }
                }

                if (projectManifest != null && lockfile != null)
                {
                    foreach (KeyValuePair<string, string> kv in projectManifest.Nebulae)
                    {
                        CosmosLockEntry le = lockfile.Find(kv.Key);
                        if (le == null)
                        {
                            report.Errors.Add("Nebula '" + kv.Key + "' in era.cosmos.json is missing from era.cosmos.lock.");
                        }
                        else if (!NebulaVersionConstraint.Satisfies(le.Version, kv.Value))
                        {
                            report.Errors.Add("Locked Nebula '" + kv.Key + "@" + le.Version + "' does not satisfy '" + kv.Value + "' in era.cosmos.json.");
                        }
                    }
                }
            }
            else
            {
                string activePath = CosmosPathResolver.GetActiveIndexPath(spaceHome);
                if (File.Exists(activePath))
                {
                    try
                    {
                        activeIndex = CosmosProjectIndex.Load(activePath);
                    }
                    catch (NebulaManifestException ex)
                    {
                        report.Errors.Add("active.json error: " + ex.Message);
                    }
                }
                else
                {
                    activeIndex = new CosmosProjectIndex();
                }
            }

            if (activeIndex != null)
            {
                for (int i = 0; i < activeIndex.Nebulae.Count; i++)
                {
                    CosmosIndexEntry entry = activeIndex.Nebulae[i];
                    CosmosLockEntry lockEntry = lockfile != null ? lockfile.Find(entry.Id) : null;
                    CosmosDoctorNebulaReport sr = CheckInstalledNebula(entry, lockEntry, noExperimental, report.Warnings);
                    report.Nebulae.Add(sr);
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

        private static CosmosDoctorNebulaReport CheckInstalledNebula(
            CosmosIndexEntry entry,
            CosmosLockEntry lockEntry,
            bool noExperimental,
            List<string> warnings)
        {
            var sr = new CosmosDoctorNebulaReport();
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

            NebulaManifest manifest;
            try
            {
                manifest = entry.LoadManifest();
            }
            catch (NebulaManifestException ex)
            {
                sr.Issues.Add("Cannot load nebula.json: " + ex.Message);
                sr.Ok = false;
                return sr;
            }

            sr.AbiVersion = manifest.AbiVersion;
            List<string> validationErrors = manifest.Validate();
            for (int i = 0; i < validationErrors.Count; i++)
            {
                sr.Issues.Add(validationErrors[i]);
            }
            if (!NebulaManifest.IsSupportedAbiVersion(manifest.AbiVersion))
            {
                sr.Issues.Add("Incompatible abiVersion '" + manifest.AbiVersion + "' (expected '" + NebulaManifest.CurrentAbiVersion + "' or legacy '" + NebulaManifest.LegacyAbiVersion + "').");
            }

            NebulaAdapterSpec adapter = manifest.SelectAdapter(entry.Adapter) ?? manifest.Adapter;
            if (adapter == null)
            {
                sr.Issues.Add("Selected adapter '" + entry.Adapter + "' is not defined in nebula.json.");
            }
            else
            {
                sr.Experimental = manifest.IsExperimental(adapter);
                if (noExperimental && sr.Experimental)
                {
                    sr.Issues.Add("Experimental Nebula/adapter blocked by --no-experimental.");
                }
                if (adapter.Kind == NebulaAdapterSpec.KindLocalRuntime && !string.IsNullOrEmpty(adapter.Entry))
                {
                    string entryPath = CosmosPathResolver.CombineRelative(entry.Path, adapter.Entry);
                    if (entryPath == null || !File.Exists(entryPath))
                    {
                        sr.Issues.Add("Adapter entry script not found: " + adapter.Entry);
                    }
                }
                else if (adapter.Kind == NebulaAdapterSpec.KindNativeFfi)
                {
                    NebulaPlatformArtifact art = adapter.FindArtifactForCurrentPlatform();
                    if (art == null && string.IsNullOrEmpty(adapter.Library))
                    {
                        warnings.Add(entry.Id + ": no native_ffi artifact declared for platform '" + NebulaPlatformArtifact.CurrentPlatformId() + "'.");
                    }
                    else
                    {
                        string libRel = (art != null && !string.IsNullOrEmpty(art.Path)) ? art.Path : adapter.Library;
                        string libPath = CosmosPathResolver.CombineRelative(entry.Path, libRel);
                        if (libPath == null || !File.Exists(libPath))
                        {
                            warnings.Add(entry.Id + ": native_ffi binary not present at '" + libRel + "'.");
                        }
                    }
                }
            }

            foreach (KeyValuePair<string, string> star in manifest.Stars)
            {
                string fp = CosmosPathResolver.CombineRelative(entry.Path, star.Value);
                if (fp == null || !File.Exists(fp))
                {
                    sr.Issues.Add("Missing Star facade '" + star.Key + "' -> '" + star.Value + "'.");
                }
            }

            try
            {
                VerifyManifestFileHashes(manifest, entry.Path);
            }
            catch (CosmosManagerException ex)
            {
                sr.Issues.Add(ex.Message);
            }

            if (lockEntry != null && !string.IsNullOrEmpty(lockEntry.Sha256))
            {
                string actualHash = ComputeDirectorySha256(entry.Path);
                if (!string.Equals(actualHash, lockEntry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    sr.Issues.Add("Directory SHA-256 mismatch against era.cosmos.lock (expected " + lockEntry.Sha256 + ", got " + actualHash + ").");
                }
            }

            sr.Ok = sr.Issues.Count == 0;
            return sr;
        }

        public static CosmosCleanResult Clean(string projectDir, bool cleanAllStore, bool dryRun, string spaceHomeOverride)
        {
            string spaceHome = ResolveCosmosHome(spaceHomeOverride);
            var result = new CosmosCleanResult();

            string stagingDir = CosmosPathResolver.GetStagingDirectory(spaceHome);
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

            string cacheDir = CosmosPathResolver.GetCacheDirectory(spaceHome);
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

            string storeDir = CosmosPathResolver.GetStoreDirectory(spaceHome);
            if (Directory.Exists(storeDir))
            {
                var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!cleanAllStore)
                {
                    string projectRoot = ResolveProjectRoot(projectDir, false);
                    if (projectRoot != null)
                    {
                        CollectReferencedPaths(LoadProjectIndex(projectRoot), referenced);
                        CosmosLockfile lf = LoadLockfile(projectRoot);
                        for (int i = 0; i < lf.Entries.Count; i++)
                        {
                            referenced.Add(Path.GetFullPath(CosmosPathResolver.GetInstallDirectory(spaceHome, lf.Entries[i].Id, lf.Entries[i].Version)));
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

        private static void CollectReferencedPaths(CosmosProjectIndex index, HashSet<string> referenced)
        {
            if (index == null)
            {
                return;
            }
            for (int i = 0; i < index.Nebulae.Count; i++)
            {
                if (!string.IsNullOrEmpty(index.Nebulae[i].Path))
                {
                    referenced.Add(Path.GetFullPath(index.Nebulae[i].Path));
                }
            }
        }

        public static CosmosInitResult Init(string name, string targetDirectory, string adapterKind, bool force)
        {
            string baseDir = string.IsNullOrEmpty(targetDirectory)
                ? Directory.GetCurrentDirectory()
                : Path.GetFullPath(targetDirectory);

            var result = new CosmosInitResult();

            if (string.IsNullOrEmpty(name))
            {
                // Initialize project manifest (era.cosmos.json) in baseDir.
                result.IsProjectManifest = true;
                result.TargetDirectory = baseDir;
                if (!Directory.Exists(baseDir))
                {
                    Directory.CreateDirectory(baseDir);
                }
                string manifestPath = CosmosPathResolver.GetProjectManifestPath(baseDir);
                if (File.Exists(manifestPath) && !force)
                {
                    throw new CosmosManagerException("Project manifest already exists: " + manifestPath + " (use --force to overwrite).");
                }
                var proj = new CosmosProjectManifest();
                proj.Name = Path.GetFileName(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(proj.Name))
                {
                    proj.Name = "era-project";
                }
                proj.Save(manifestPath);
                result.CreatedFiles.Add(manifestPath);

                string idxPath = CosmosPathResolver.GetProjectIndexPath(baseDir);
                if (!File.Exists(idxPath))
                {
                    var emptyIdx = new CosmosProjectIndex();
                    emptyIdx.Save(idxPath);
                    result.CreatedFiles.Add(idxPath);
                }
                return result;
            }

            string nebulaId = NormalizeInitNebulaId(name);
            if (!NebulaCatalog.IsValidNebulaId(nebulaId))
            {
                throw new CosmosUsageException("Invalid Nebula name '" + name + "'. Use lowercase letters, digits, '.', '-', '_' (e.g. 'acme.math').");
            }
            string kind = string.IsNullOrEmpty(adapterKind) ? NebulaAdapterSpec.KindInprocReference : adapterKind.Trim();
            if (!NebulaAdapterSpec.IsKnownKind(kind))
            {
                throw new CosmosUsageException("Unknown adapter kind '" + kind + "'. Expected: " + string.Join(", ", new List<string>(NebulaAdapterSpec.KnownKinds).ToArray()));
            }

            string pkgDir = Path.Combine(baseDir, nebulaId);
            if (Directory.Exists(pkgDir) && NebulaManifest.FindManifestPath(pkgDir) != null && !force)
            {
                throw new CosmosManagerException("Nebula already exists at '" + pkgDir + "' (use --force to overwrite).");
            }

            string shortName = ShortSegment(nebulaId);
            string typeName = ToPascalCase(shortName) + "Nebula";
            string facadeRel = "facades/" + shortName + ".era";

            var adapter = new NebulaAdapterSpec();
            adapter.Kind = kind;
            if (kind == NebulaAdapterSpec.KindLocalRuntime)
            {
                adapter.Command = "python3";
                adapter.Entry = "worker.py";
                adapter.Args.Add("worker.py");
                adapter.TimeoutMs = 30000;
                adapter.Experimental = true;
            }
            else if (kind == NebulaAdapterSpec.KindService)
            {
                adapter.Url = "http://127.0.0.1:8080/rpc";
                adapter.TimeoutMs = 15000;
            }
            else if (kind == NebulaAdapterSpec.KindNativeFfi)
            {
                adapter.Library = "native/" + shortName + ".dll";
                adapter.Symbol = "era_nebula_invoke";
            }

            var manifest = new NebulaManifest();
            manifest.Id = nebulaId;
            manifest.Version = "0.1.0";
            manifest.AbiVersion = NebulaManifest.CurrentAbiVersion;
            manifest.DisplayName = typeName;
            manifest.Description = "Era Nebula package '" + nebulaId + "'.";
            manifest.Experimental = (kind == NebulaAdapterSpec.KindLocalRuntime);
            manifest.Aliases.Add(shortName);
            manifest.Capabilities.Add("cpu");
            manifest.Adapter = adapter;
            manifest.Stars[typeName] = facadeRel;
            manifest.Stars[CosmosProjectIndex.ModulePrefix + nebulaId] = facadeRel;

            string facadeText =
                "// Generated Era Nebula facade for " + nebulaId + "\n" +
                "type " + typeName + " {\n" +
                "    long handle;\n\n" +
                "    " + typeName + " {\n" +
                "        set handle = _nebula_open(\"" + NebulaJson.Escape(nebulaId) + "\", \"{}\");\n" +
                "    }\n\n" +
                "    static function isAvailable returns bool {\n" +
                "        return _nebula_available(\"" + NebulaJson.Escape(nebulaId) + "\");\n" +
                "    }\n\n" +
                "    static function info returns String {\n" +
                "        return _nebula_info(\"" + NebulaJson.Escape(nebulaId) + "\");\n" +
                "    }\n\n" +
                "    function call using String op, String argsJson returns String {\n" +
                "        return _nebula_call(handle, op, argsJson);\n" +
                "    }\n\n" +
                "    function close returns void {\n" +
                "        if handle != 0L {\n" +
                "            _nebula_close(handle);\n" +
                "            set handle = 0L;\n" +
                "        }\n" +
                "    }\n" +
                "}\n";

            Directory.CreateDirectory(pkgDir);
            string facadePath = CosmosPathResolver.CombineRelative(pkgDir, facadeRel);
            NebulaJson.WriteTextAtomic(facadePath, facadeText);
            result.CreatedFiles.Add(facadePath);

            manifest.Files[facadeRel] = NebulaJson.Sha256HexOfFile(facadePath);
            if (kind == NebulaAdapterSpec.KindLocalRuntime)
            {
                string workerPath = Path.Combine(pkgDir, "worker.py");
                string workerText =
                    "import json, sys\n" +
                    "for line in sys.stdin:\n" +
                    "    req = json.loads(line)\n" +
                    "    sys.stdout.write(json.dumps({\"ok\": True, \"result\": req.get(\"args\", {})}) + \"\\n\")\n" +
                    "    sys.stdout.flush()\n";
                NebulaJson.WriteTextAtomic(workerPath, workerText);
                result.CreatedFiles.Add(workerPath);
                manifest.Files["worker.py"] = NebulaJson.Sha256HexOfFile(workerPath);
            }

            string nebulaJsonPath = Path.Combine(pkgDir, NebulaManifest.FileName);
            NebulaJson.WriteFileAtomic(nebulaJsonPath, manifest.ToJsonObject());
            result.CreatedFiles.Add(nebulaJsonPath);

            result.IsProjectManifest = false;
            result.TargetDirectory = pkgDir;
            result.NebulaId = nebulaId;
            return result;
        }

        private sealed class MigrationPlanItem
        {
            public string FromPath;
            public string ToPath;
            public string Kind;
            public NebulaJsonObject Transformed;
            public List<string> Rewrites = new List<string>();
        }

        /// <summary>
        /// Migrates a project or package directory from legacy Space filenames and keys
        /// (era.space.json, era.space.lock, .era/space/index.json, space.json) and/or
        /// previous root Cosmos files (era.cosmos.json, era.cosmos.lock, .era/cosmos/index.json)
        /// into the unified .space/cosmos/ layout (.space/cosmos/cosmos.json, cosmos.lock, index.json)
        /// and nebula.json, rewriting "exports" -> "stars", "spaces" -> "nebulae", and
        /// "space-abi-1" -> "nebula-abi-1". Refuses to overwrite any destination file that already exists.
        /// </summary>
        public static CosmosMigrateResult Migrate(string targetDirectory, bool dryRun)
        {
            string root = string.IsNullOrEmpty(targetDirectory)
                ? Directory.GetCurrentDirectory()
                : Path.GetFullPath(targetDirectory);
            if (!Directory.Exists(root))
            {
                throw new CosmosManagerException("Migration target directory does not exist: " + root);
            }

            var result = new CosmosMigrateResult();
            result.TargetDirectory = root;
            result.DryRun = dryRun;

            using (CosmosDeprecation.BeginSuppressScope())
            {
                var plan = new List<MigrationPlanItem>();
                var conflicts = new List<string>();

                string destProj = CosmosPathResolver.GetProjectManifestPath(root);
                string prevProj = CosmosPathResolver.GetPreviousProjectManifestPath(root);
                string legacyProj = CosmosPathResolver.GetLegacyProjectManifestPath(root);
                AddProjectFileMigration(plan, conflicts, legacyProj, prevProj, destProj, "project");

                string destLock = CosmosPathResolver.GetLockfilePath(root);
                string prevLock = CosmosPathResolver.GetPreviousLockfilePath(root);
                string legacyLock = CosmosPathResolver.GetLegacyLockfilePath(root);
                AddProjectFileMigration(plan, conflicts, legacyLock, prevLock, destLock, "lockfile");

                string destIndex = CosmosPathResolver.GetProjectIndexPath(root);
                string prevIndex = CosmosPathResolver.GetPreviousProjectIndexPath(root);
                string legacyIndex = CosmosPathResolver.GetLegacyProjectIndexPath(root);
                AddProjectFileMigration(plan, conflicts, legacyIndex, prevIndex, destIndex, "index");

                var legacyManifests = new List<string>();
                CollectLegacyNebulaManifests(root, legacyManifests);
                legacyManifests.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < legacyManifests.Count; i++)
                {
                    string src = legacyManifests[i];
                    string dir = Path.GetDirectoryName(src);
                    var item = new MigrationPlanItem();
                    item.FromPath = src;
                    item.ToPath = Path.Combine(dir, NebulaManifest.FileName);
                    item.Kind = "nebula";
                    plan.Add(item);
                }

                // Refuse to overwrite ANY destination file that already exists (atomic pre-flight check).
                for (int i = 0; i < plan.Count; i++)
                {
                    if (File.Exists(plan[i].ToPath) && !conflicts.Contains(plan[i].ToPath))
                    {
                        conflicts.Add(plan[i].ToPath);
                    }
                }
                if (conflicts.Count > 0)
                {
                    throw new CosmosManagerException(
                        "Refusing to overwrite existing file(s): " + string.Join(", ", conflicts.ToArray()) +
                        ". Remove or merge the existing destination file(s) before running 'era cosmos migrate'.");
                }

                // Parse and transform all files before writing anything.
                for (int i = 0; i < plan.Count; i++)
                {
                    MigrationPlanItem item = plan[i];
                    NebulaJsonObject parsed = NebulaJson.ReadObjectFile(item.FromPath);
                    item.Transformed = TransformLegacyJson(parsed, item.Kind, item.Rewrites);
                }

                // Apply filesystem changes when not in --dry-run mode.
                for (int i = 0; i < plan.Count; i++)
                {
                    MigrationPlanItem item = plan[i];
                    if (!dryRun)
                    {
                        NebulaJson.WriteFileAtomic(item.ToPath, item.Transformed);
                        File.Delete(item.FromPath);
                        if (item.Kind == "index")
                        {
                            RemoveIfEmpty(Path.GetDirectoryName(item.FromPath));
                            string eraDir = Path.Combine(root, CosmosPathResolver.ProjectEraDirectory);
                            RemoveIfEmpty(eraDir);
                        }
                    }

                    var mf = new CosmosMigratedFile();
                    mf.FromPath = item.FromPath;
                    mf.ToPath = item.ToPath;
                    mf.Rewrites.AddRange(item.Rewrites);
                    result.MigratedFiles.Add(mf);
                }
            }

            return result;
        }

        private static void AddProjectFileMigration(
            List<MigrationPlanItem> plan,
            List<string> conflicts,
            string legacyPath,
            string previousPath,
            string destPath,
            string kind)
        {
            bool hasLegacy = File.Exists(legacyPath);
            bool hasPrevious = File.Exists(previousPath);
            if (hasLegacy && hasPrevious)
            {
                if (!conflicts.Contains(previousPath))
                {
                    conflicts.Add(previousPath);
                }
                return;
            }
            if (hasLegacy)
            {
                var item = new MigrationPlanItem();
                item.FromPath = legacyPath;
                item.ToPath = destPath;
                item.Kind = kind;
                plan.Add(item);
            }
            else if (hasPrevious)
            {
                var item = new MigrationPlanItem();
                item.FromPath = previousPath;
                item.ToPath = destPath;
                item.Kind = kind;
                plan.Add(item);
            }
        }

        private static void RemoveIfEmpty(string dirPath)
        {
            if (!string.IsNullOrEmpty(dirPath) &&
                Directory.Exists(dirPath) &&
                Directory.GetFileSystemEntries(dirPath).Length == 0)
            {
                TryDeleteDirectory(dirPath);
            }
        }

        private static void CollectLegacyNebulaManifests(string directory, List<string> found)
        {
            string candidate = Path.Combine(directory, NebulaManifest.LegacyFileName);
            if (File.Exists(candidate))
            {
                found.Add(candidate);
            }
            string[] subdirs = Directory.GetDirectories(directory);
            for (int i = 0; i < subdirs.Length; i++)
            {
                string name = Path.GetFileName(subdirs[i]);
                if (string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, ".era", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, CosmosPathResolver.ProjectSpaceDirectory, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "node_modules", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                CollectLegacyNebulaManifests(subdirs[i], found);
            }
        }

        private static NebulaJsonObject TransformLegacyJson(NebulaJsonObject source, string kind, List<string> rewrites)
        {
            var dest = new NebulaJsonObject();
            IList<string> keys = source.Keys;

            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                object v = source[k];

                if (kind == "project")
                {
                    if (string.Equals(k, "spaces", StringComparison.Ordinal) && !source.ContainsKey("nebulae"))
                    {
                        dest.Set("nebulae", v);
                        AddUniqueRewrite(rewrites, "spaces -> nebulae");
                        continue;
                    }
                    dest.Set(k, v);
                }
                else if (kind == "lockfile")
                {
                    if (string.Equals(k, "abiVersion", StringComparison.Ordinal) &&
                        string.Equals(v as string, NebulaManifest.LegacyAbiVersion, StringComparison.Ordinal))
                    {
                        dest.Set(k, NebulaManifest.CurrentAbiVersion);
                        AddUniqueRewrite(rewrites, "space-abi-1 -> nebula-abi-1");
                        continue;
                    }
                    if (string.Equals(k, "spaces", StringComparison.Ordinal) && !source.ContainsKey("nebulae"))
                    {
                        dest.Set("nebulae", RewriteLockOrIndexEntries(v as List<object>, false, rewrites));
                        AddUniqueRewrite(rewrites, "spaces -> nebulae");
                        continue;
                    }
                    if (string.Equals(k, "nebulae", StringComparison.Ordinal))
                    {
                        dest.Set(k, RewriteLockOrIndexEntries(v as List<object>, false, rewrites));
                        continue;
                    }
                    dest.Set(k, v);
                }
                else if (kind == "index")
                {
                    if (string.Equals(k, "abiVersion", StringComparison.Ordinal) &&
                        string.Equals(v as string, NebulaManifest.LegacyAbiVersion, StringComparison.Ordinal))
                    {
                        dest.Set(k, NebulaManifest.CurrentAbiVersion);
                        AddUniqueRewrite(rewrites, "space-abi-1 -> nebula-abi-1");
                        continue;
                    }
                    if (string.Equals(k, "spaces", StringComparison.Ordinal) && !source.ContainsKey("nebulae"))
                    {
                        dest.Set("nebulae", RewriteLockOrIndexEntries(v as List<object>, true, rewrites));
                        AddUniqueRewrite(rewrites, "spaces -> nebulae");
                        continue;
                    }
                    if (string.Equals(k, "nebulae", StringComparison.Ordinal))
                    {
                        dest.Set(k, RewriteLockOrIndexEntries(v as List<object>, true, rewrites));
                        continue;
                    }
                    dest.Set(k, v);
                }
                else
                {
                    // nebula manifest (space.json -> nebula.json)
                    if (string.Equals(k, "abiVersion", StringComparison.Ordinal) &&
                        string.Equals(v as string, NebulaManifest.LegacyAbiVersion, StringComparison.Ordinal))
                    {
                        dest.Set(k, NebulaManifest.CurrentAbiVersion);
                        AddUniqueRewrite(rewrites, "space-abi-1 -> nebula-abi-1");
                        continue;
                    }
                    if (string.Equals(k, "exports", StringComparison.Ordinal) && !source.ContainsKey("stars"))
                    {
                        dest.Set("stars", v);
                        AddUniqueRewrite(rewrites, "exports -> stars");
                        continue;
                    }
                    if (string.Equals(k, "adapter", StringComparison.Ordinal) && v is NebulaJsonObject)
                    {
                        dest.Set(k, RewriteAdapterProtocol((NebulaJsonObject)v, rewrites));
                        continue;
                    }
                    if (string.Equals(k, "adapters", StringComparison.Ordinal) && v is List<object>)
                    {
                        var arr = (List<object>)v;
                        var newArr = new List<object>(arr.Count);
                        for (int j = 0; j < arr.Count; j++)
                        {
                            var ao = arr[j] as NebulaJsonObject;
                            newArr.Add(ao != null ? (object)RewriteAdapterProtocol(ao, rewrites) : arr[j]);
                        }
                        dest.Set(k, newArr);
                        continue;
                    }
                    dest.Set(k, v);
                }
            }

            return dest;
        }

        private static object RewriteLockOrIndexEntries(List<object> entries, bool rewriteExportsToStars, List<string> rewrites)
        {
            if (entries == null)
            {
                return null;
            }
            var result = new List<object>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                var obj = entries[i] as NebulaJsonObject;
                if (obj == null)
                {
                    result.Add(entries[i]);
                    continue;
                }
                var copy = new NebulaJsonObject();
                IList<string> keys = obj.Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    string key = keys[k];
                    object val = obj[key];
                    if (rewriteExportsToStars && string.Equals(key, "exports", StringComparison.Ordinal) && !obj.ContainsKey("stars"))
                    {
                        copy.Set("stars", val);
                        AddUniqueRewrite(rewrites, "exports -> stars");
                    }
                    else if (string.Equals(key, "abiVersion", StringComparison.Ordinal) &&
                             string.Equals(val as string, NebulaManifest.LegacyAbiVersion, StringComparison.Ordinal))
                    {
                        copy.Set(key, NebulaManifest.CurrentAbiVersion);
                        AddUniqueRewrite(rewrites, "space-abi-1 -> nebula-abi-1");
                    }
                    else
                    {
                        copy.Set(key, val);
                    }
                }
                result.Add(copy);
            }
            return result;
        }

        private static NebulaJsonObject RewriteAdapterProtocol(NebulaJsonObject adapterObj, List<string> rewrites)
        {
            var copy = new NebulaJsonObject();
            IList<string> keys = adapterObj.Keys;
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                object val = adapterObj[key];
                if (string.Equals(key, "protocol", StringComparison.Ordinal) &&
                    string.Equals(val as string, NebulaManifest.LegacyAbiVersion, StringComparison.Ordinal))
                {
                    copy.Set(key, NebulaManifest.CurrentAbiVersion);
                    AddUniqueRewrite(rewrites, "space-abi-1 -> nebula-abi-1");
                }
                else
                {
                    copy.Set(key, val);
                }
            }
            return copy;
        }

        private static void AddUniqueRewrite(List<string> rewrites, string label)
        {
            if (!rewrites.Contains(label))
            {
                rewrites.Add(label);
            }
        }

        private static string NormalizeInitNebulaId(string name)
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

        private static bool TryDownloadString(string url, out string content)
        {
            content = null;
            if (string.IsNullOrEmpty(url))
            {
                return false;
            }
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            string tempFile = Path.Combine(Path.GetTempPath(), "era-cat-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                DownloadFile(url, tempFile);
                content = File.ReadAllText(tempFile, Encoding.UTF8);
                return true;
            }
            catch (CosmosManagerException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
            finally
            {
                TryDeleteFile(tempFile);
            }
        }

        private static void DownloadFile(string url, string destinationPath)
        {
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase))
            {
                throw new CosmosManagerException("Refusing insecure HTTP URL '" + url + "'. Use HTTPS (or localhost for local development).");
            }
#if NET5_0_OR_GREATER
            try
            {
                using (var client = new System.Net.Http.HttpClient())
                {
                    client.Timeout = TimeSpan.FromSeconds(60);
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("EraCosmosManager/1.0");
                    using (System.Net.Http.HttpResponseMessage resp = client.GetAsync(url).GetAwaiter().GetResult())
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            throw new CosmosManagerException(
                                string.Format(CultureInfo.InvariantCulture, "HTTP {0} downloading '{1}'.", (int)resp.StatusCode, url));
                        }
                        byte[] data = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                        File.WriteAllBytes(destinationPath, data);
                    }
                }
            }
            catch (CosmosManagerException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CosmosManagerException("Failed to download '" + url + "': " + ex.Message, ex);
            }
#else
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = "EraCosmosManager/1.0";
                req.Timeout = 60000;
                req.ReadWriteTimeout = 60000;
                req.AllowAutoRedirect = true;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode < 200 || (int)resp.StatusCode >= 300)
                    {
                        throw new CosmosManagerException(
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
            catch (CosmosManagerException)
            {
                throw;
            }
            catch (WebException ex)
            {
                throw new CosmosManagerException("Failed to download '" + url + "': " + ex.Message, ex);
            }
            catch (IOException ex)
            {
                throw new CosmosManagerException("Failed to write downloaded archive '" + url + "': " + ex.Message, ex);
            }
#endif
        }

        private static void MirrorNebulaToProjectSpace(string storeDir, string projectRoot, string id, string version)
        {
            if (string.IsNullOrEmpty(storeDir) || !Directory.Exists(storeDir))
            {
                return;
            }
            string destDir = CosmosPathResolver.GetProjectNebulaInstallDirectory(projectRoot, id, version);
            if (Directory.Exists(destDir))
            {
                TryDeleteDirectory(destDir);
            }
            CopyDirectoryWithoutNative(storeDir, destDir);
        }

        private static void CopyDirectoryWithoutNative(string sourceDir, string destinationDir)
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
                if (string.Equals(name, "native", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                CopyDirectoryWithoutNative(dirs[i], Path.Combine(destinationDir, name));
            }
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
            return sb.Length > 0 ? sb.ToString() : "nebula";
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
