using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Era.M1.Loader
{
    /// <summary>
    /// Command-line interface for Era Cosmos / Nebulae / Stars:
    ///   era load &lt;name&gt;[@ver] [as &lt;alias&gt;] [to space | into Cosmos] [options]
    ///   era unload &lt;names&gt; ... [from space | from Cosmos] [options]
    ///   era cosmos list|search|info|remove|update|sync|doctor|clean|init|migrate [args] [options]
    ///
    /// Legacy 'era space ...' remains supported for one release with a one-line note on stderr.
    ///
    /// Exit codes:
    ///   0 = success
    ///   1 = runtime / checksum / frozen / experimental / manifest / migrate / IO error
    ///   2 = CLI usage error or unknown Nebula (with Levenshtein suggestions)
    /// </summary>
    public static class CosmosCli
    {
        public static int Run(string[] args, TextWriter stdout, TextWriter stderr, string workingDirectory = null)
        {
            TextWriter outWriter = stdout ?? TextWriter.Null;
            TextWriter errWriter = stderr ?? TextWriter.Null;
            string workDir = string.IsNullOrEmpty(workingDirectory)
                ? Directory.GetCurrentDirectory()
                : Path.GetFullPath(workingDirectory);

            if (args == null || args.Length == 0)
            {
                PrintHelp(errWriter);
                return 2;
            }

            using (CosmosDeprecation.BeginScope(errWriter))
            {
                try
                {
                    string cmd = args[0];
                    if (string.Equals(cmd, "load", StringComparison.OrdinalIgnoreCase))
                    {
                        return RunLoad(Slice(args, 1), outWriter, errWriter, workDir);
                    }
                    if (string.Equals(cmd, "unload", StringComparison.OrdinalIgnoreCase))
                    {
                        return RunUnload(Slice(args, 1), outWriter, errWriter, workDir);
                    }
                    if (string.Equals(cmd, "cosmos", StringComparison.OrdinalIgnoreCase))
                    {
                        return RunCosmosSubcommand(Slice(args, 1), outWriter, errWriter, workDir);
                    }
                    if (string.Equals(cmd, "space", StringComparison.OrdinalIgnoreCase))
                    {
                        CosmosDeprecation.EmitNote("note: 'era space' is now 'era cosmos'");
                        return RunCosmosSubcommand(Slice(args, 1), outWriter, errWriter, workDir);
                    }
                    if (IsHelpFlag(cmd))
                    {
                        PrintHelp(outWriter);
                        return 0;
                    }
                    errWriter.WriteLine("Unknown Cosmos command '" + cmd + "'. Expected 'load', 'unload', or 'cosmos'.");
                    return 2;
                }
                catch (CosmosUsageException ex)
                {
                    errWriter.WriteLine("Error: " + ex.Message);
                    return 2;
                }
                catch (CosmosManagerException ex)
                {
                    errWriter.WriteLine("Error: " + ex.Message);
                    return 1;
                }
                catch (NebulaManifestException ex)
                {
                    errWriter.WriteLine("Error: " + ex.Message);
                    return 1;
                }
                catch (NebulaJsonException ex)
                {
                    errWriter.WriteLine("Error: " + ex.Message);
                    return 1;
                }
                catch (IOException ex)
                {
                    errWriter.WriteLine("Error: " + ex.Message);
                    return 1;
                }
                catch (UnauthorizedAccessException ex)
                {
                    errWriter.WriteLine("Error: " + ex.Message);
                    return 1;
                }
            }
        }

        public static void PrintHelp(TextWriter writer)
        {
            if (writer == null)
            {
                return;
            }
            writer.WriteLine("Era Cosmos Commands (Cosmos = environment, Nebula = package, Star = module):");
            writer.WriteLine("  era load <name>[@ver] ... [to space | into Cosmos] [options]");
            writer.WriteLine("  era load <name>[@ver] as <alias> [options]   Project import, e.g. era load pandas as pd, then use pd");
            writer.WriteLine("  era unload <name> ... [from space | from Cosmos] [--purge] [--global] [--dry-run]");
            writer.WriteLine("  era cosmos list [--global] [--json]");
            writer.WriteLine("  era cosmos search [query] [--json]");
            writer.WriteLine("  era cosmos info <name> [--json]");
            writer.WriteLine("  era cosmos remove <name> ... [--purge] [--global] [--dry-run]");
            writer.WriteLine("  era cosmos update [name ...] [--offline] [--no-experimental] [--dry-run]");
            writer.WriteLine("  era cosmos sync [--frozen] [--offline] [--no-experimental] [--from <dir>] [--dry-run]");
            writer.WriteLine("  era cosmos doctor [--json] [--global] [--no-experimental]");
            writer.WriteLine("  era cosmos clean [--all] [--dry-run]");
            writer.WriteLine("  era cosmos init [name] [--dir <path>] [--adapter <kind>] [--force]");
            writer.WriteLine("  era cosmos migrate [dir] [--dry-run] [--json]");
            writer.WriteLine();
            writer.WriteLine("Load Options:");
            writer.WriteLine("  --from <dir|zip|url>   Install from a local directory, .zip archive, or HTTPS URL");
            writer.WriteLine("  --sha256 <hex>         Verify archive or Nebula tree SHA-256 checksum");
            writer.WriteLine("  --adapter <kind>       Select adapter (inproc_reference, local_runtime, service, native_ffi)");
            writer.WriteLine("  --frozen               Verify against .space/cosmos/cosmos.lock (or legacy era.cosmos.lock) without modifying it");
            writer.WriteLine("  --offline              Disable network downloads");
            writer.WriteLine("  --no-experimental      Reject experimental Nebulae or adapters");
            writer.WriteLine("  --global               Install into global active.json instead of project manifest");
            writer.WriteLine("  --dry-run              Validate and plan without writing to store or project files");
            writer.WriteLine("  --json                 Emit machine-readable JSON output");
        }

        private static int RunLoad(string[] args, TextWriter stdout, TextWriter stderr, string workDir)
        {
            if (args.Length == 0 || HasHelpFlag(args))
            {
                PrintHelp(args.Length == 0 ? stderr : stdout);
                return args.Length == 0 ? 2 : 0;
            }

            var opts = new CosmosInstallOptions();
            string sourceOverride = null;
            bool jsonOutput = false;
            var positional = new List<string>();

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--frozen")
                {
                    opts.Frozen = true;
                }
                else if (a == "--offline")
                {
                    opts.Offline = true;
                }
                else if (a == "--no-experimental")
                {
                    opts.NoExperimental = true;
                }
                else if (a == "--global")
                {
                    opts.Global = true;
                }
                else if (a == "--dry-run")
                {
                    opts.DryRun = true;
                }
                else if (a == "--json")
                {
                    jsonOutput = true;
                }
                else if (TryReadOptionValue(args, ref i, "--from", ref sourceOverride))
                {
                }
                else if (TryReadOptionValue(args, ref i, "--sha256", ref opts.ExpectedSha256))
                {
                }
                else if (TryReadOptionValue(args, ref i, "--adapter", ref opts.Adapter))
                {
                }
                else if (a.StartsWith("-", StringComparison.Ordinal))
                {
                    throw new CosmosUsageException("Unknown option for 'era load': " + a);
                }
                else
                {
                    positional.Add(a);
                }
            }

            int count = positional.Count;
            int toSpaceIdx = FindPhraseIndex(positional, "to", "Space");
            int intoCosmosIdx = FindPhraseIndex(positional, "into", "Cosmos");

            if (toSpaceIdx >= 0)
            {
                if (toSpaceIdx == 0)
                {
                    throw new CosmosUsageException("Specify at least one Nebula (package) name before 'to space'.");
                }
                if (toSpaceIdx + 2 < positional.Count)
                {
                    throw new CosmosUsageException("Unexpected argument '" + positional[toSpaceIdx + 2] + "' after 'to space'.");
                }
                count = toSpaceIdx;
            }
            else if (intoCosmosIdx >= 0)
            {
                if (intoCosmosIdx == 0)
                {
                    throw new CosmosUsageException("Specify at least one Nebula (package) name before 'into Cosmos'.");
                }
                if (intoCosmosIdx + 2 < positional.Count)
                {
                    throw new CosmosUsageException("Unexpected argument '" + positional[intoCosmosIdx + 2] + "' after 'into Cosmos'.");
                }
                count = intoCosmosIdx;
            }

            if (count == 0)
            {
                throw new CosmosUsageException("Specify at least one Nebula (package) name. Usage: era load <name>[@ver] ... [options]");
            }

            for (int i = 0; i < count; i++)
            {
                if (!string.Equals(positional[i], "as", StringComparison.OrdinalIgnoreCase)) continue;
                if (i != 1 || count != 3)
                    throw new CosmosUsageException("Use 'era load <one package> as <alias>' (for example, era load pandas as pd).");
                opts.ProjectAlias = positional[2];
                count = 1;
                break;
            }
            var specs = ExpandNebulaSpecs(positional, count);
            if (opts.ProjectAlias != null && specs.Count != 1)
                throw new CosmosUsageException("An import alias requires one package, not a group.");
            if (specs.Count == 0)
            {
                throw new CosmosUsageException("Specify at least one Nebula (package) name. Usage: era load <name>[@ver] ... [options]");
            }

            var results = new List<CosmosInstallResult>();
            for (int i = 0; i < specs.Count; i++)
            {
                CosmosInstallResult res = CosmosManager.InstallFromSource(
                    specs[i].Name,
                    specs[i].VersionConstraint,
                    sourceOverride,
                    workDir,
                    opts);
                results.Add(res);
            }

            if (jsonOutput)
            {
                var root = new NebulaJsonObject();
                root.Set("ok", true);
                root.Set("dryRun", opts.DryRun);
                var list = new List<object>();
                for (int i = 0; i < results.Count; i++)
                {
                    var item = new NebulaJsonObject();
                    item.Set("id", results[i].Manifest.Id);
                    item.Set("version", results[i].Manifest.Version);
                    item.Set("adapter", results[i].IndexEntry.Adapter);
                    item.Set("path", results[i].InstalledPath);
                    item.Set("sha256", results[i].LockEntry.Sha256);
                    if (opts.ProjectAlias != null) item.Set("projectAlias", opts.ProjectAlias);
                    list.Add(item);
                }
                root.Set("loaded", list);
                stdout.WriteLine(NebulaJson.Serialize(root));
            }
            else
            {
                for (int i = 0; i < results.Count; i++)
                {
                    CosmosInstallResult r = results[i];
                    string verb = r.DryRun ? "Would load" : "Loaded";
                    stdout.WriteLine(
                        verb + " " + r.Manifest.Id + "@" + r.Manifest.Version +
                        " (adapter: " + r.IndexEntry.Adapter + ") -> " + r.InstalledPath);
                    if (opts.ProjectAlias != null) stdout.WriteLine("  Project import: use " + opts.ProjectAlias);
                    if (HasNativeFfiAdapter(r.Manifest, r.IndexEntry))
                    {
                        stdout.WriteLine(
                            "Note: '" + r.Manifest.Id + "' includes a native_ffi shared library that runs in-process (unsandboxed). Only load native Nebulae you trust.");
                    }
                    for (int d = 0; d < r.Dependencies.Count; d++)
                    {
                        CosmosInstallResult dep = r.Dependencies[d];
                        stdout.WriteLine("  dependency " + dep.Manifest.Id + "@" + dep.Manifest.Version + " -> " + dep.InstalledPath);
                    }
                }
            }

            return 0;
        }

        private static bool HasNativeFfiAdapter(NebulaManifest manifest, CosmosIndexEntry indexEntry)
        {
            if (indexEntry != null &&
                string.Equals(indexEntry.Adapter, NebulaAdapterSpec.KindNativeFfi, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (manifest != null)
            {
                List<NebulaAdapterSpec> adapters = manifest.AllAdapters();
                for (int i = 0; i < adapters.Count; i++)
                {
                    if (adapters[i] != null &&
                        string.Equals(adapters[i].Kind, NebulaAdapterSpec.KindNativeFfi, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static int RunUnload(string[] args, TextWriter stdout, TextWriter stderr, string workDir)
        {
            if (args.Length == 0 || HasHelpFlag(args))
            {
                PrintHelp(args.Length == 0 ? stderr : stdout);
                return args.Length == 0 ? 2 : 0;
            }

            var opts = new CosmosUnloadOptions();
            bool jsonOutput = false;
            var positional = new List<string>();

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--purge")
                {
                    opts.Purge = true;
                }
                else if (a == "--global")
                {
                    opts.Global = true;
                }
                else if (a == "--dry-run")
                {
                    opts.DryRun = true;
                }
                else if (a == "--json")
                {
                    jsonOutput = true;
                }
                else if (a.StartsWith("-", StringComparison.Ordinal))
                {
                    throw new CosmosUsageException("Unknown option: " + a);
                }
                else
                {
                    positional.Add(a);
                }
            }

            int count = positional.Count;
            int fromSpaceIdx = FindPhraseIndex(positional, "from", "Space");
            int fromCosmosIdx = FindPhraseIndex(positional, "from", "Cosmos");

            if (fromSpaceIdx >= 0)
            {
                if (fromSpaceIdx + 2 < positional.Count)
                {
                    throw new CosmosUsageException("Unexpected argument '" + positional[fromSpaceIdx + 2] + "' after 'from space'.");
                }
                count = fromSpaceIdx;
            }
            else if (fromCosmosIdx >= 0)
            {
                if (fromCosmosIdx + 2 < positional.Count)
                {
                    throw new CosmosUsageException("Unexpected argument '" + positional[fromCosmosIdx + 2] + "' after 'from Cosmos'.");
                }
                count = fromCosmosIdx;
            }

            if (count == 0)
            {
                throw new CosmosUsageException("Specify at least one Nebula (package) name to unload/remove.");
            }

            var specs = ExpandNebulaSpecs(positional, count);
            var results = new List<CosmosUnloadResult>();
            for (int i = 0; i < specs.Count; i++)
            {
                results.Add(CosmosManager.Unload(specs[i].Name, workDir, opts));
            }

            if (jsonOutput)
            {
                var root = new NebulaJsonObject();
                root.Set("ok", true);
                root.Set("dryRun", opts.DryRun);
                var list = new List<object>();
                for (int i = 0; i < results.Count; i++)
                {
                    var item = new NebulaJsonObject();
                    item.Set("id", results[i].Id);
                    item.Set("version", results[i].Version ?? string.Empty);
                    item.Set("purged", results[i].PurgedFromStore);
                    item.Set("prunedDependencies", results[i].PrunedDependencies);
                    list.Add(item);
                }
                root.Set("unloaded", list);
                stdout.WriteLine(NebulaJson.Serialize(root));
            }
            else
            {
                for (int i = 0; i < results.Count; i++)
                {
                    CosmosUnloadResult r = results[i];
                    string verb = opts.DryRun ? "Would unload" : "Unloaded";
                    string suffix = r.PurgedFromStore ? " (purged from store)" : string.Empty;
                    stdout.WriteLine(verb + " " + r.Id + (string.IsNullOrEmpty(r.Version) ? string.Empty : "@" + r.Version) + suffix);
                }
            }

            return 0;
        }

        private static int RunCosmosSubcommand(string[] args, TextWriter stdout, TextWriter stderr, string workDir)
        {
            if (args.Length == 0)
            {
                PrintHelp(stderr);
                return 2;
            }
            string sub = args[0];
            string[] rest = Slice(args, 1);

            if (IsHelpFlag(sub) || string.Equals(sub, "help", StringComparison.OrdinalIgnoreCase))
            {
                PrintHelp(stdout);
                return 0;
            }
            if (string.Equals(sub, "list", StringComparison.OrdinalIgnoreCase))
            {
                return RunList(rest, stdout, workDir);
            }
            if (string.Equals(sub, "search", StringComparison.OrdinalIgnoreCase))
            {
                return RunSearch(rest, stdout);
            }
            if (string.Equals(sub, "info", StringComparison.OrdinalIgnoreCase))
            {
                return RunInfo(rest, stdout, workDir);
            }
            if (string.Equals(sub, "remove", StringComparison.OrdinalIgnoreCase))
            {
                return RunUnload(rest, stdout, stderr, workDir);
            }
            if (string.Equals(sub, "update", StringComparison.OrdinalIgnoreCase))
            {
                return RunUpdate(rest, stdout, workDir);
            }
            if (string.Equals(sub, "sync", StringComparison.OrdinalIgnoreCase))
            {
                return RunSync(rest, stdout, workDir);
            }
            if (string.Equals(sub, "doctor", StringComparison.OrdinalIgnoreCase))
            {
                return RunDoctor(rest, stdout, workDir);
            }
            if (string.Equals(sub, "clean", StringComparison.OrdinalIgnoreCase))
            {
                return RunClean(rest, stdout, workDir);
            }
            if (string.Equals(sub, "init", StringComparison.OrdinalIgnoreCase))
            {
                return RunInit(rest, stdout, workDir);
            }
            if (string.Equals(sub, "migrate", StringComparison.OrdinalIgnoreCase))
            {
                return RunMigrate(rest, stdout, workDir);
            }

            throw new CosmosUsageException(
                "Unknown 'era cosmos' subcommand '" + sub + "'. Expected: list, search, info, remove, update, sync, doctor, clean, init, migrate.");
        }

        private static int RunList(string[] args, TextWriter stdout, string workDir)
        {
            bool global = false;
            bool jsonOutput = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--global")
                {
                    global = true;
                }
                else if (args[i] == "--json")
                {
                    jsonOutput = true;
                }
                else if (IsHelpFlag(args[i]))
                {
                    PrintHelp(stdout);
                    return 0;
                }
                else
                {
                    throw new CosmosUsageException("Unknown argument for 'era cosmos list': " + args[i]);
                }
            }

            List<CosmosListItem> items = CosmosManager.List(workDir, global, null);
            if (jsonOutput)
            {
                var root = new NebulaJsonObject();
                var list = new List<object>();
                for (int i = 0; i < items.Count; i++)
                {
                    list.Add(items[i].ToJsonObject());
                }
                root.Set("nebulae", list);
                stdout.WriteLine(NebulaJson.Serialize(root));
                return 0;
            }

            if (items.Count == 0)
            {
                stdout.WriteLine("No Nebulae (packages) loaded. Try: era load echo");
                return 0;
            }
            for (int i = 0; i < items.Count; i++)
            {
                CosmosListItem it = items[i];
                string scope = it.Global ? "global" : (it.Direct ? "direct" : "dep");
                string exp = it.Experimental ? " [experimental]" : string.Empty;
                stdout.WriteLine(it.Id + "@" + it.Version + "  adapter=" + it.Adapter + "  (" + scope + ")" + exp);
            }
            return 0;
        }

        private static int RunSearch(string[] args, TextWriter stdout)
        {
            bool jsonOutput = false;
            var queryParts = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--json")
                {
                    jsonOutput = true;
                }
                else if (IsHelpFlag(args[i]))
                {
                    PrintHelp(stdout);
                    return 0;
                }
                else if (args[i].StartsWith("-", StringComparison.Ordinal))
                {
                    throw new CosmosUsageException("Unknown option for 'era cosmos search': " + args[i]);
                }
                else
                {
                    queryParts.Add(args[i]);
                }
            }

            string query = string.Join(" ", queryParts.ToArray());
            List<NebulaCatalogEntry> matches = CosmosManager.Search(query);
            var matchingBundles = new List<NebulaBundle>();
            IList<NebulaBundle> allBundles = NebulaCatalog.Bundles;
            for (int i = 0; i < allBundles.Count; i++)
            {
                if (query.Length == 0 ||
                    allBundles[i].Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    allBundles[i].Description.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    matchingBundles.Add(allBundles[i]);
                }
            }

            if (jsonOutput)
            {
                var root = new NebulaJsonObject();
                root.Set("query", query);
                var entriesJson = new List<object>();
                for (int i = 0; i < matches.Count; i++)
                {
                    var o = new NebulaJsonObject();
                    o.Set("id", matches[i].Id);
                    o.Set("alias", matches[i].PreferredAlias);
                    o.Set("aliases", new List<string>(matches[i].Aliases));
                    o.Set("stars", new List<string>(matches[i].Stars));
                    o.Set("category", matches[i].Category);
                    o.Set("description", matches[i].Description);
                    o.Set("experimental", matches[i].Experimental);
                    o.Set("planned", matches[i].Planned);
                    o.Set("defaultAdapter", matches[i].DefaultAdapterKind);
                    o.Set("builtin", matches[i].Builtin);
                    entriesJson.Add(o);
                }
                root.Set("nebulae", entriesJson);
                var bundlesJson = new List<object>();
                for (int i = 0; i < matchingBundles.Count; i++)
                {
                    var bo = new NebulaJsonObject();
                    bo.Set("name", matchingBundles[i].Name);
                    bo.Set("description", matchingBundles[i].Description);
                    bo.Set("nebulae", new List<string>(matchingBundles[i].NebulaIds));
                    bo.Set("planned", matchingBundles[i].Planned);
                    bundlesJson.Add(bo);
                }
                root.Set("bundles", bundlesJson);
                stdout.WriteLine(NebulaJson.Serialize(root));
                return 0;
            }

            if (matches.Count == 0 && matchingBundles.Count == 0)
            {
                stdout.WriteLine("No Nebulae (packages) matched '" + query + "'.");
                return 0;
            }
            for (int i = 0; i < matches.Count; i++)
            {
                NebulaCatalogEntry e = matches[i];
                string aliases = e.Aliases.Length > 0 ? " [" + string.Join(", ", e.Aliases) + "]" : string.Empty;
                string status = e.Planned ? " [planned]" : e.Experimental ? " [experimental]" : string.Empty;
                stdout.WriteLine(e.Id + aliases + status + " - " + e.Description);
            }
            if (matchingBundles.Count > 0)
            {
                stdout.WriteLine("Bundles:");
                for (int i = 0; i < matchingBundles.Count; i++)
                {
                    NebulaBundle b = matchingBundles[i];
                    stdout.WriteLine("  " + b.Name + (b.Planned ? " [planned]" : "") + " (" + string.Join(", ", b.NebulaIds) + ") - " + b.Description);
                }
            }
            return 0;
        }

        private static int RunInfo(string[] args, TextWriter stdout, string workDir)
        {
            bool jsonOutput = false;
            string name = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--json")
                {
                    jsonOutput = true;
                }
                else if (IsHelpFlag(args[i]))
                {
                    PrintHelp(stdout);
                    return 0;
                }
                else if (args[i].StartsWith("-", StringComparison.Ordinal))
                {
                    throw new CosmosUsageException("Unknown option for 'era cosmos info': " + args[i]);
                }
                else if (name == null)
                {
                    name = args[i];
                }
                else
                {
                    throw new CosmosUsageException("Unexpected argument for 'era cosmos info': " + args[i]);
                }
            }
            if (string.IsNullOrEmpty(name))
            {
                throw new CosmosUsageException("Usage: era cosmos info <name> [--json]");
            }

            CosmosInfoReport report = CosmosManager.Info(name, workDir, null);
            if (jsonOutput)
            {
                stdout.WriteLine(NebulaJson.Serialize(report.ToJsonObject()));
                return 0;
            }

            stdout.WriteLine("Nebula (package): " + report.Id);
            bool planned = !report.Installed && report.CatalogEntry != null && report.CatalogEntry.Planned;
            stdout.WriteLine("Status: " + (report.Installed ? "loaded" : planned ? "planned" : "not loaded"));
            bool experimental = report.Manifest != null ? report.Manifest.Experimental :
                report.CatalogEntry != null && report.CatalogEntry.Experimental;
            if (experimental && !planned) stdout.WriteLine("Experimental: yes");
            if (report.Manifest != null)
            {
                stdout.WriteLine("Version: " + report.Manifest.Version);
                stdout.WriteLine("ABI: " + report.Manifest.AbiVersion);
                if (!string.IsNullOrEmpty(report.Manifest.Description))
                {
                    stdout.WriteLine("Description: " + report.Manifest.Description);
                }
                if (report.IndexEntry != null)
                {
                    stdout.WriteLine("Adapter: " + report.IndexEntry.Adapter);
                    stdout.WriteLine("Path: " + report.IndexEntry.Path);
                }
                if (report.Manifest.Stars.Count > 0)
                {
                    var starKeys = new List<string>(report.Manifest.Stars.Keys);
                    stdout.WriteLine("Stars (modules): " + string.Join(", ", starKeys.ToArray()));
                }
            }
            else if (report.CatalogEntry != null)
            {
                stdout.WriteLine("Category: " + report.CatalogEntry.Category);
                stdout.WriteLine("Description: " + report.CatalogEntry.Description);
                if (report.CatalogEntry.Aliases.Length > 0)
                {
                    stdout.WriteLine("Aliases: " + string.Join(", ", report.CatalogEntry.Aliases));
                }
                if (report.CatalogEntry.Stars.Length > 0)
                {
                    stdout.WriteLine("Stars (modules): " + string.Join(", ", report.CatalogEntry.Stars));
                }
                if (!planned) stdout.WriteLine("Load with: " + NebulaCatalog.GetLoadHint(report.Id));
            }
            return 0;
        }

        private static int RunUpdate(string[] args, TextWriter stdout, string workDir)
        {
            var opts = new CosmosInstallOptions();
            bool jsonOutput = false;
            var names = new List<string>();
            string sourceOverride = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--frozen")
                {
                    opts.Frozen = true;
                }
                else if (a == "--offline")
                {
                    opts.Offline = true;
                }
                else if (a == "--no-experimental")
                {
                    opts.NoExperimental = true;
                }
                else if (a == "--global")
                {
                    opts.Global = true;
                }
                else if (a == "--dry-run")
                {
                    opts.DryRun = true;
                }
                else if (a == "--json")
                {
                    jsonOutput = true;
                }
                else if (IsHelpFlag(a))
                {
                    PrintHelp(stdout);
                    return 0;
                }
                else if (TryReadOptionValue(args, ref i, "--from", ref sourceOverride))
                {
                }
                else if (TryReadOptionValue(args, ref i, "--adapter", ref opts.Adapter))
                {
                }
                else if (a.StartsWith("-", StringComparison.Ordinal))
                {
                    throw new CosmosUsageException("Unknown option for 'era cosmos update': " + a);
                }
                else
                {
                    names.Add(a);
                }
            }
            if (!string.IsNullOrEmpty(sourceOverride))
            {
                opts.ExtraSourceDirs.Add(sourceOverride);
            }

            List<CosmosInstallResult> results = CosmosManager.Update(names, workDir, opts);
            if (jsonOutput)
            {
                var root = new NebulaJsonObject();
                root.Set("ok", true);
                var list = new List<object>();
                for (int i = 0; i < results.Count; i++)
                {
                    var o = new NebulaJsonObject();
                    o.Set("id", results[i].Manifest.Id);
                    o.Set("version", results[i].Manifest.Version);
                    list.Add(o);
                }
                root.Set("updated", list);
                stdout.WriteLine(NebulaJson.Serialize(root));
                return 0;
            }
            if (results.Count == 0)
            {
                stdout.WriteLine("No Nebulae to update.");
                return 0;
            }
            for (int i = 0; i < results.Count; i++)
            {
                stdout.WriteLine("Updated " + results[i].Manifest.Id + "@" + results[i].Manifest.Version);
            }
            return 0;
        }

        private static int RunSync(string[] args, TextWriter stdout, string workDir)
        {
            var opts = new CosmosSyncOptions();
            bool jsonOutput = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--frozen")
                {
                    opts.Frozen = true;
                }
                else if (a == "--offline")
                {
                    opts.Offline = true;
                }
                else if (a == "--no-experimental")
                {
                    opts.NoExperimental = true;
                }
                else if (a == "--dry-run")
                {
                    opts.DryRun = true;
                }
                else if (a == "--json")
                {
                    jsonOutput = true;
                }
                else if (IsHelpFlag(a))
                {
                    PrintHelp(stdout);
                    return 0;
                }
                else if (TryReadOptionValue(args, ref i, "--from", ref opts.SourceDirectory))
                {
                }
                else
                {
                    throw new CosmosUsageException("Unknown argument for 'era cosmos sync': " + a);
                }
            }

            CosmosSyncResult res = CosmosManager.Sync(workDir, opts);
            if (jsonOutput)
            {
                var root = new NebulaJsonObject();
                root.Set("ok", true);
                root.Set("frozen", opts.Frozen);
                root.Set("verified", (long)res.VerifiedCount);
                root.Set("installed", (long)res.InstalledCount);
                root.Set("nebulae", res.SyncedIds);
                stdout.WriteLine(NebulaJson.Serialize(root));
                return 0;
            }
            stdout.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "Synced {0} Nebula(e) ({1} verified, {2} installed){3}.",
                res.SyncedIds.Count,
                res.VerifiedCount,
                res.InstalledCount,
                opts.Frozen ? " [frozen]" : string.Empty));
            return 0;
        }

        private static int RunDoctor(string[] args, TextWriter stdout, string workDir)
        {
            bool jsonOutput = false;
            bool global = false;
            bool noExperimental = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--json")
                {
                    jsonOutput = true;
                }
                else if (a == "--global")
                {
                    global = true;
                }
                else if (a == "--no-experimental")
                {
                    noExperimental = true;
                }
                else if (IsHelpFlag(a))
                {
                    PrintHelp(stdout);
                    return 0;
                }
                else
                {
                    throw new CosmosUsageException("Unknown argument for 'era cosmos doctor': " + a);
                }
            }

            CosmosDoctorReport report = CosmosManager.Doctor(workDir, global, noExperimental, null);
            if (jsonOutput)
            {
                stdout.WriteLine(report.ToJson());
            }
            else
            {
                stdout.WriteLine("Era Cosmos Doctor (" + report.AbiVersion + "): " + (report.Ok ? "OK" : "FAILED"));
                stdout.WriteLine("  Cosmos home: " + report.CosmosHome);
                if (!string.IsNullOrEmpty(report.ProjectRoot))
                {
                    stdout.WriteLine("  Project root: " + report.ProjectRoot);
                }
                stdout.WriteLine("  Nebulae checked: " + report.CheckedCount.ToString(CultureInfo.InvariantCulture));
                for (int i = 0; i < report.Warnings.Count; i++)
                {
                    stdout.WriteLine("  [WARN] " + report.Warnings[i]);
                }
                for (int i = 0; i < report.Errors.Count; i++)
                {
                    stdout.WriteLine("  [ERR]  " + report.Errors[i]);
                }
            }
            return report.Ok ? 0 : 1;
        }

        private static int RunClean(string[] args, TextWriter stdout, string workDir)
        {
            bool cleanAll = false;
            bool dryRun = false;
            bool jsonOutput = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--all")
                {
                    cleanAll = true;
                }
                else if (a == "--dry-run")
                {
                    dryRun = true;
                }
                else if (a == "--json")
                {
                    jsonOutput = true;
                }
                else if (IsHelpFlag(a))
                {
                    PrintHelp(stdout);
                    return 0;
                }
                else
                {
                    throw new CosmosUsageException("Unknown argument for 'era cosmos clean': " + a);
                }
            }

            CosmosCleanResult res = CosmosManager.Clean(workDir, cleanAll, dryRun, null);
            if (jsonOutput)
            {
                var root = new NebulaJsonObject();
                root.Set("ok", true);
                root.Set("dryRun", dryRun);
                root.Set("stagingRemoved", (long)res.StagingRemoved);
                root.Set("cacheRemoved", (long)res.CacheRemoved);
                root.Set("storeRemoved", (long)res.StoreRemoved);
                root.Set("removed", res.RemovedPaths);
                stdout.WriteLine(NebulaJson.Serialize(root));
                return 0;
            }
            string verb = dryRun ? "Would remove" : "Removed";
            stdout.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0} {1} staging, {2} cache, and {3} unused store item(s).",
                verb,
                res.StagingRemoved,
                res.CacheRemoved,
                res.StoreRemoved));
            return 0;
        }

        private static int RunInit(string[] args, TextWriter stdout, string workDir)
        {
            string name = null;
            string dir = workDir;
            string adapter = null;
            bool force = false;
            bool jsonOutput = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--force")
                {
                    force = true;
                }
                else if (a == "--json")
                {
                    jsonOutput = true;
                }
                else if (IsHelpFlag(a))
                {
                    PrintHelp(stdout);
                    return 0;
                }
                else if (TryReadOptionValue(args, ref i, "--dir", ref dir))
                {
                    if (!Path.IsPathRooted(dir))
                    {
                        dir = Path.GetFullPath(Path.Combine(workDir, dir));
                    }
                }
                else if (TryReadOptionValue(args, ref i, "--adapter", ref adapter))
                {
                }
                else if (a.StartsWith("-", StringComparison.Ordinal))
                {
                    throw new CosmosUsageException("Unknown option for 'era cosmos init': " + a);
                }
                else if (name == null)
                {
                    name = a;
                }
                else
                {
                    throw new CosmosUsageException("Unexpected argument for 'era cosmos init': " + a);
                }
            }

            CosmosInitResult res = CosmosManager.Init(name, dir, adapter, force);
            if (jsonOutput)
            {
                var root = new NebulaJsonObject();
                root.Set("ok", true);
                root.Set("isProject", res.IsProjectManifest);
                root.Set("nebulaId", res.NebulaId ?? string.Empty);
                root.Set("directory", res.TargetDirectory);
                root.Set("files", res.CreatedFiles);
                stdout.WriteLine(NebulaJson.Serialize(root));
                return 0;
            }
            if (res.IsProjectManifest)
            {
                stdout.WriteLine("Initialized Cosmos project in " + res.TargetDirectory);
            }
            else
            {
                stdout.WriteLine("Initialized Nebula '" + res.NebulaId + "' (package) in " + res.TargetDirectory);
            }
            for (int i = 0; i < res.CreatedFiles.Count; i++)
            {
                stdout.WriteLine("  created " + res.CreatedFiles[i]);
            }
            return 0;
        }

        private static int RunMigrate(string[] args, TextWriter stdout, string workDir)
        {
            string targetDir = workDir;
            bool hasTargetDir = false;
            bool dryRun = false;
            bool jsonOutput = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--dry-run")
                {
                    dryRun = true;
                }
                else if (a == "--json")
                {
                    jsonOutput = true;
                }
                else if (IsHelpFlag(a))
                {
                    PrintHelp(stdout);
                    return 0;
                }
                else if (a.StartsWith("-", StringComparison.Ordinal))
                {
                    throw new CosmosUsageException("Unknown option for 'era cosmos migrate': " + a);
                }
                else if (!hasTargetDir)
                {
                    hasTargetDir = true;
                    targetDir = Path.IsPathRooted(a)
                        ? Path.GetFullPath(a)
                        : Path.GetFullPath(Path.Combine(workDir, a));
                }
                else
                {
                    throw new CosmosUsageException("Unexpected argument for 'era cosmos migrate': " + a);
                }
            }

            CosmosMigrateResult res = CosmosManager.Migrate(targetDir, dryRun);
            if (jsonOutput)
            {
                var root = new NebulaJsonObject();
                root.Set("ok", true);
                root.Set("dryRun", res.DryRun);
                root.Set("directory", res.TargetDirectory);
                var list = new List<object>();
                for (int i = 0; i < res.MigratedFiles.Count; i++)
                {
                    CosmosMigratedFile mf = res.MigratedFiles[i];
                    var o = new NebulaJsonObject();
                    o.Set("from", mf.FromPath);
                    o.Set("to", mf.ToPath);
                    o.Set("rewrites", new List<string>(mf.Rewrites));
                    list.Add(o);
                }
                root.Set("migrated", list);
                stdout.WriteLine(NebulaJson.Serialize(root));
                return 0;
            }

            if (res.MigratedFiles.Count == 0)
            {
                stdout.WriteLine("Nothing to migrate in " + res.TargetDirectory + " (already using Cosmos/Nebula names).");
                return 0;
            }

            string verb = res.DryRun ? "Would migrate" : "Migrated";
            for (int i = 0; i < res.MigratedFiles.Count; i++)
            {
                CosmosMigratedFile mf = res.MigratedFiles[i];
                string rewriteSuffix = mf.Rewrites.Count > 0
                    ? " (" + string.Join(", ", mf.Rewrites.ToArray()) + ")"
                    : string.Empty;
                stdout.WriteLine("  " + verb + " " + mf.FromPath + " -> " + mf.ToPath + rewriteSuffix);
            }
            stdout.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0} {1} file(s) in {2}.",
                verb,
                res.MigratedFiles.Count,
                res.TargetDirectory));
            return 0;
        }

        private sealed class NebulaSpec
        {
            public string Name;
            public string VersionConstraint;
        }

        private static List<NebulaSpec> ExpandNebulaSpecs(List<string> positional, int count)
        {
            var specs = new List<NebulaSpec>();
            for (int i = 0; i < count; i++)
            {
                string[] pieces = positional[i].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < pieces.Length; p++)
                {
                    string raw = pieces[p].Trim();
                    if (raw.Length == 0)
                    {
                        continue;
                    }
                    string name = raw;
                    string ver = "*";
                    int at = raw.LastIndexOf('@');
                    if (at > 0)
                    {
                        name = raw.Substring(0, at).Trim();
                        ver = raw.Substring(at + 1).Trim();
                        if (ver.Length == 0)
                        {
                            throw new CosmosUsageException("Missing version after '@' in '" + raw + "'.");
                        }
                    }

                    NebulaCatalogEntry catalogEntry;
                    NebulaBundle bundle;
                    if (NebulaCatalog.TryResolve(name, out catalogEntry))
                    {
                        var s = new NebulaSpec();
                        s.Name = name;
                        s.VersionConstraint = ver;
                        specs.Add(s);
                    }
                    else if (NebulaCatalog.TryGetBundle(name, out bundle))
                    {
                        for (int b = 0; b < bundle.NebulaIds.Length; b++)
                        {
                            var s = new NebulaSpec();
                            s.Name = bundle.NebulaIds[b];
                            s.VersionConstraint = ver;
                            specs.Add(s);
                        }
                    }
                    else
                    {
                        var s = new NebulaSpec();
                        s.Name = name;
                        s.VersionConstraint = ver;
                        specs.Add(s);
                    }
                }
            }
            return specs;
        }

        private static int FindPhraseIndex(List<string> tokens, string firstWord, string secondWord)
        {
            for (int i = 0; i + 1 < tokens.Count; i++)
            {
                if (string.Equals(tokens[i], firstWord, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(tokens[i + 1], secondWord, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool TryReadOptionValue(string[] args, ref int index, string flag, ref string value)
        {
            string a = args[index];
            string prefix = flag + "=";
            if (a.StartsWith(prefix, StringComparison.Ordinal))
            {
                string parsed = a.Substring(prefix.Length);
                if (parsed.Length == 0)
                {
                    throw new CosmosUsageException("Option '" + flag + "' requires a non-empty value.");
                }
                value = parsed;
                return true;
            }
            if (string.Equals(a, flag, StringComparison.Ordinal))
            {
                if (index + 1 >= args.Length)
                {
                    throw new CosmosUsageException("Option '" + flag + "' requires a value.");
                }
                index++;
                value = args[index];
                return true;
            }
            return false;
        }

        private static bool HasHelpFlag(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (IsHelpFlag(args[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsHelpFlag(string arg)
        {
            return arg == "-h" || arg == "--help";
        }

        private static string[] Slice(string[] args, int start)
        {
            if (start >= args.Length)
            {
                return new string[0];
            }
            string[] result = new string[args.Length - start];
            Array.Copy(args, start, result, 0, result.Length);
            return result;
        }
    }
}
