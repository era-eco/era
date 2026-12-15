using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Era.M1.Loader
{
    /// <summary>
    /// Command-line interface for Era Spaces:
    ///   era load &lt;names&gt;[@ver] to Space [options]
    ///   era unload &lt;names&gt; from Space [options]
    ///   era space list|search|info|remove|update|sync|doctor|clean|init [args] [options]
    ///
    /// Exit codes:
    ///   0 = success
    ///   1 = runtime / checksum / frozen / experimental / manifest / IO error
    ///   2 = CLI usage error or unknown Space (with Levenshtein suggestions)
    /// </summary>
    public static class SpaceCli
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

            try
            {
                string cmd = args[0];
                if (string.Equals(cmd, "load", StringComparison.OrdinalIgnoreCase))
                {
                    return RunLoad(Slice(args, 1), outWriter, errWriter, workDir);
                }
                if (string.Equals(cmd, "unload", StringComparison.OrdinalIgnoreCase))
                {
                    return RunUnload(Slice(args, 1), true, outWriter, errWriter, workDir);
                }
                if (string.Equals(cmd, "space", StringComparison.OrdinalIgnoreCase))
                {
                    return RunSpaceSubcommand(Slice(args, 1), outWriter, errWriter, workDir);
                }
                if (IsHelpFlag(cmd))
                {
                    PrintHelp(outWriter);
                    return 0;
                }
                errWriter.WriteLine("Unknown Space command '" + cmd + "'. Expected 'load', 'unload', or 'space'.");
                return 2;
            }
            catch (SpaceUsageException ex)
            {
                errWriter.WriteLine("Error: " + ex.Message);
                return 2;
            }
            catch (SpaceManagerException ex)
            {
                errWriter.WriteLine("Error: " + ex.Message);
                return 1;
            }
            catch (SpaceManifestException ex)
            {
                errWriter.WriteLine("Error: " + ex.Message);
                return 1;
            }
            catch (SpaceJsonException ex)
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

        public static void PrintHelp(TextWriter writer)
        {
            if (writer == null)
            {
                return;
            }
            writer.WriteLine("Era Space Commands:");
            writer.WriteLine("  era load <name>[@ver] ... to Space [options]");
            writer.WriteLine("  era unload <name> ... from Space [--purge] [--global] [--dry-run]");
            writer.WriteLine("  era space list [--global] [--json]");
            writer.WriteLine("  era space search [query] [--json]");
            writer.WriteLine("  era space info <name> [--json]");
            writer.WriteLine("  era space remove <name> ... [--purge] [--global] [--dry-run]");
            writer.WriteLine("  era space update [name ...] [--offline] [--no-experimental] [--dry-run]");
            writer.WriteLine("  era space sync [--frozen] [--offline] [--no-experimental] [--from <dir>] [--dry-run]");
            writer.WriteLine("  era space doctor [--json] [--global] [--no-experimental]");
            writer.WriteLine("  era space clean [--all] [--dry-run]");
            writer.WriteLine("  era space init [name] [--dir <path>] [--adapter <kind>] [--force]");
            writer.WriteLine();
            writer.WriteLine("Load Options:");
            writer.WriteLine("  --from <dir|zip|url>   Install from a local directory, .zip archive, or HTTPS URL");
            writer.WriteLine("  --sha256 <hex>         Verify archive or Space tree SHA-256 checksum");
            writer.WriteLine("  --adapter <kind>       Select adapter (inproc_reference, local_runtime, service, native_ffi)");
            writer.WriteLine("  --frozen               Verify against era.space.lock without modifying it");
            writer.WriteLine("  --offline              Disable network downloads");
            writer.WriteLine("  --no-experimental      Reject experimental Spaces or adapters");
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

            var opts = new SpaceInstallOptions();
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
                    throw new SpaceUsageException("Unknown option for 'era load': " + a);
                }
                else
                {
                    positional.Add(a);
                }
            }

            int toIdx = FindPhraseIndex(positional, "to", "Space");
            if (toIdx < 0)
            {
                throw new SpaceUsageException("Expected 'to Space' clause. Usage: era load <name>[@ver] ... to Space [options]");
            }
            if (toIdx == 0)
            {
                throw new SpaceUsageException("Specify at least one Space name before 'to Space'.");
            }
            if (toIdx + 2 < positional.Count)
            {
                throw new SpaceUsageException("Unexpected argument '" + positional[toIdx + 2] + "' after 'to Space'.");
            }

            var specs = ExpandSpaceSpecs(positional, toIdx);
            if (specs.Count == 0)
            {
                throw new SpaceUsageException("Specify at least one Space name before 'to Space'.");
            }

            var results = new List<SpaceInstallResult>();
            for (int i = 0; i < specs.Count; i++)
            {
                SpaceInstallResult res = SpaceManager.InstallFromSource(
                    specs[i].Name,
                    specs[i].VersionConstraint,
                    sourceOverride,
                    workDir,
                    opts);
                results.Add(res);
            }

            if (jsonOutput)
            {
                var root = new SpaceJsonObject();
                root.Set("ok", true);
                root.Set("dryRun", opts.DryRun);
                var list = new List<object>();
                for (int i = 0; i < results.Count; i++)
                {
                    var item = new SpaceJsonObject();
                    item.Set("id", results[i].Manifest.Id);
                    item.Set("version", results[i].Manifest.Version);
                    item.Set("adapter", results[i].IndexEntry.Adapter);
                    item.Set("path", results[i].InstalledPath);
                    item.Set("sha256", results[i].LockEntry.Sha256);
                    list.Add(item);
                }
                root.Set("loaded", list);
                stdout.WriteLine(SpaceJson.Serialize(root));
            }
            else
            {
                for (int i = 0; i < results.Count; i++)
                {
                    SpaceInstallResult r = results[i];
                    string verb = r.DryRun ? "Would load" : "Loaded";
                    stdout.WriteLine(
                        verb + " " + r.Manifest.Id + "@" + r.Manifest.Version +
                        " (adapter: " + r.IndexEntry.Adapter + ") -> " + r.InstalledPath);
                    for (int d = 0; d < r.Dependencies.Count; d++)
                    {
                        SpaceInstallResult dep = r.Dependencies[d];
                        stdout.WriteLine("  dependency " + dep.Manifest.Id + "@" + dep.Manifest.Version + " -> " + dep.InstalledPath);
                    }
                }
            }

            return 0;
        }

        private static int RunUnload(string[] args, bool requireFromSpace, TextWriter stdout, TextWriter stderr, string workDir)
        {
            if (args.Length == 0 || HasHelpFlag(args))
            {
                PrintHelp(args.Length == 0 ? stderr : stdout);
                return args.Length == 0 ? 2 : 0;
            }

            var opts = new SpaceUnloadOptions();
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
                    throw new SpaceUsageException("Unknown option: " + a);
                }
                else
                {
                    positional.Add(a);
                }
            }

            int count = positional.Count;
            int fromIdx = FindPhraseIndex(positional, "from", "Space");
            if (requireFromSpace)
            {
                if (fromIdx < 0)
                {
                    throw new SpaceUsageException("Expected 'from Space' clause. Usage: era unload <name> ... from Space [options]");
                }
                if (fromIdx + 2 < positional.Count)
                {
                    throw new SpaceUsageException("Unexpected argument '" + positional[fromIdx + 2] + "' after 'from Space'.");
                }
                count = fromIdx;
            }
            else if (fromIdx >= 0)
            {
                if (fromIdx + 2 < positional.Count)
                {
                    throw new SpaceUsageException("Unexpected argument '" + positional[fromIdx + 2] + "' after 'from Space'.");
                }
                count = fromIdx;
            }

            if (count == 0)
            {
                throw new SpaceUsageException("Specify at least one Space name to unload/remove.");
            }

            var specs = ExpandSpaceSpecs(positional, count);
            var results = new List<SpaceUnloadResult>();
            for (int i = 0; i < specs.Count; i++)
            {
                results.Add(SpaceManager.Unload(specs[i].Name, workDir, opts));
            }

            if (jsonOutput)
            {
                var root = new SpaceJsonObject();
                root.Set("ok", true);
                root.Set("dryRun", opts.DryRun);
                var list = new List<object>();
                for (int i = 0; i < results.Count; i++)
                {
                    var item = new SpaceJsonObject();
                    item.Set("id", results[i].Id);
                    item.Set("version", results[i].Version ?? string.Empty);
                    item.Set("purged", results[i].PurgedFromStore);
                    item.Set("prunedDependencies", results[i].PrunedDependencies);
                    list.Add(item);
                }
                root.Set("unloaded", list);
                stdout.WriteLine(SpaceJson.Serialize(root));
            }
            else
            {
                for (int i = 0; i < results.Count; i++)
                {
                    SpaceUnloadResult r = results[i];
                    string verb = opts.DryRun ? "Would unload" : "Unloaded";
                    string suffix = r.PurgedFromStore ? " (purged from store)" : string.Empty;
                    stdout.WriteLine(verb + " " + r.Id + (string.IsNullOrEmpty(r.Version) ? string.Empty : "@" + r.Version) + suffix);
                }
            }

            return 0;
        }

        private static int RunSpaceSubcommand(string[] args, TextWriter stdout, TextWriter stderr, string workDir)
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
                return RunUnload(rest, false, stdout, stderr, workDir);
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

            throw new SpaceUsageException(
                "Unknown 'era space' subcommand '" + sub + "'. Expected: list, search, info, remove, update, sync, doctor, clean, init.");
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
                    throw new SpaceUsageException("Unknown argument for 'era space list': " + args[i]);
                }
            }

            List<SpaceListItem> items = SpaceManager.List(workDir, global, null);
            if (jsonOutput)
            {
                var root = new SpaceJsonObject();
                var list = new List<object>();
                for (int i = 0; i < items.Count; i++)
                {
                    list.Add(items[i].ToJsonObject());
                }
                root.Set("spaces", list);
                stdout.WriteLine(SpaceJson.Serialize(root));
                return 0;
            }

            if (items.Count == 0)
            {
                stdout.WriteLine("No Spaces loaded. Try: era load echo to Space");
                return 0;
            }
            for (int i = 0; i < items.Count; i++)
            {
                SpaceListItem it = items[i];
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
                    throw new SpaceUsageException("Unknown option for 'era space search': " + args[i]);
                }
                else
                {
                    queryParts.Add(args[i]);
                }
            }

            string query = string.Join(" ", queryParts.ToArray());
            List<SpaceCatalogEntry> matches = SpaceManager.Search(query);
            var matchingBundles = new List<SpaceBundle>();
            IList<SpaceBundle> allBundles = SpaceCatalog.Bundles;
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
                var root = new SpaceJsonObject();
                root.Set("query", query);
                var entriesJson = new List<object>();
                for (int i = 0; i < matches.Count; i++)
                {
                    var o = new SpaceJsonObject();
                    o.Set("id", matches[i].Id);
                    o.Set("alias", matches[i].PreferredAlias);
                    o.Set("aliases", new List<string>(matches[i].Aliases));
                    o.Set("exports", new List<string>(matches[i].Exports));
                    o.Set("category", matches[i].Category);
                    o.Set("description", matches[i].Description);
                    o.Set("experimental", matches[i].Experimental);
                    o.Set("builtin", matches[i].Builtin);
                    entriesJson.Add(o);
                }
                root.Set("spaces", entriesJson);
                var bundlesJson = new List<object>();
                for (int i = 0; i < matchingBundles.Count; i++)
                {
                    var bo = new SpaceJsonObject();
                    bo.Set("name", matchingBundles[i].Name);
                    bo.Set("description", matchingBundles[i].Description);
                    bo.Set("spaces", new List<string>(matchingBundles[i].SpaceIds));
                    bundlesJson.Add(bo);
                }
                root.Set("bundles", bundlesJson);
                stdout.WriteLine(SpaceJson.Serialize(root));
                return 0;
            }

            if (matches.Count == 0 && matchingBundles.Count == 0)
            {
                stdout.WriteLine("No Spaces matched '" + query + "'.");
                return 0;
            }
            for (int i = 0; i < matches.Count; i++)
            {
                SpaceCatalogEntry e = matches[i];
                string aliases = e.Aliases.Length > 0 ? " [" + string.Join(", ", e.Aliases) + "]" : string.Empty;
                stdout.WriteLine(e.Id + aliases + " - " + e.Description);
            }
            if (matchingBundles.Count > 0)
            {
                stdout.WriteLine("Bundles:");
                for (int i = 0; i < matchingBundles.Count; i++)
                {
                    SpaceBundle b = matchingBundles[i];
                    stdout.WriteLine("  " + b.Name + " (" + string.Join(", ", b.SpaceIds) + ") - " + b.Description);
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
                    throw new SpaceUsageException("Unknown option for 'era space info': " + args[i]);
                }
                else if (name == null)
                {
                    name = args[i];
                }
                else
                {
                    throw new SpaceUsageException("Unexpected argument for 'era space info': " + args[i]);
                }
            }
            if (string.IsNullOrEmpty(name))
            {
                throw new SpaceUsageException("Usage: era space info <name> [--json]");
            }

            SpaceInfoReport report = SpaceManager.Info(name, workDir, null);
            if (jsonOutput)
            {
                stdout.WriteLine(SpaceJson.Serialize(report.ToJsonObject()));
                return 0;
            }

            stdout.WriteLine("Space: " + report.Id);
            stdout.WriteLine("Status: " + (report.Installed ? "installed" : "not loaded"));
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
                if (report.Manifest.Exports.Count > 0)
                {
                    var exportKeys = new List<string>(report.Manifest.Exports.Keys);
                    stdout.WriteLine("Exports: " + string.Join(", ", exportKeys.ToArray()));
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
                if (report.CatalogEntry.Exports.Length > 0)
                {
                    stdout.WriteLine("Exports: " + string.Join(", ", report.CatalogEntry.Exports));
                }
                stdout.WriteLine("Load with: " + SpaceCatalog.GetLoadHint(report.Id));
            }
            return 0;
        }

        private static int RunUpdate(string[] args, TextWriter stdout, string workDir)
        {
            var opts = new SpaceInstallOptions();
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
                    throw new SpaceUsageException("Unknown option for 'era space update': " + a);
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

            List<SpaceInstallResult> results = SpaceManager.Update(names, workDir, opts);
            if (jsonOutput)
            {
                var root = new SpaceJsonObject();
                root.Set("ok", true);
                var list = new List<object>();
                for (int i = 0; i < results.Count; i++)
                {
                    var o = new SpaceJsonObject();
                    o.Set("id", results[i].Manifest.Id);
                    o.Set("version", results[i].Manifest.Version);
                    list.Add(o);
                }
                root.Set("updated", list);
                stdout.WriteLine(SpaceJson.Serialize(root));
                return 0;
            }
            if (results.Count == 0)
            {
                stdout.WriteLine("No Spaces to update.");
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
            var opts = new SpaceSyncOptions();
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
                    throw new SpaceUsageException("Unknown argument for 'era space sync': " + a);
                }
            }

            SpaceSyncResult res = SpaceManager.Sync(workDir, opts);
            if (jsonOutput)
            {
                var root = new SpaceJsonObject();
                root.Set("ok", true);
                root.Set("frozen", opts.Frozen);
                root.Set("verified", (long)res.VerifiedCount);
                root.Set("installed", (long)res.InstalledCount);
                root.Set("spaces", res.SyncedIds);
                stdout.WriteLine(SpaceJson.Serialize(root));
                return 0;
            }
            stdout.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "Synced {0} Space(s) ({1} verified, {2} installed){3}.",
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
                    throw new SpaceUsageException("Unknown argument for 'era space doctor': " + a);
                }
            }

            SpaceDoctorReport report = SpaceManager.Doctor(workDir, global, noExperimental, null);
            if (jsonOutput)
            {
                stdout.WriteLine(report.ToJson());
            }
            else
            {
                stdout.WriteLine("Era Space Doctor (" + report.AbiVersion + "): " + (report.Ok ? "OK" : "FAILED"));
                stdout.WriteLine("  Space home: " + report.SpaceHome);
                if (!string.IsNullOrEmpty(report.ProjectRoot))
                {
                    stdout.WriteLine("  Project root: " + report.ProjectRoot);
                }
                stdout.WriteLine("  Spaces checked: " + report.CheckedCount.ToString(CultureInfo.InvariantCulture));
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
                    throw new SpaceUsageException("Unknown argument for 'era space clean': " + a);
                }
            }

            SpaceCleanResult res = SpaceManager.Clean(workDir, cleanAll, dryRun, null);
            if (jsonOutput)
            {
                var root = new SpaceJsonObject();
                root.Set("ok", true);
                root.Set("dryRun", dryRun);
                root.Set("stagingRemoved", (long)res.StagingRemoved);
                root.Set("cacheRemoved", (long)res.CacheRemoved);
                root.Set("storeRemoved", (long)res.StoreRemoved);
                root.Set("removed", res.RemovedPaths);
                stdout.WriteLine(SpaceJson.Serialize(root));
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
                    throw new SpaceUsageException("Unknown option for 'era space init': " + a);
                }
                else if (name == null)
                {
                    name = a;
                }
                else
                {
                    throw new SpaceUsageException("Unexpected argument for 'era space init': " + a);
                }
            }

            SpaceInitResult res = SpaceManager.Init(name, dir, adapter, force);
            if (jsonOutput)
            {
                var root = new SpaceJsonObject();
                root.Set("ok", true);
                root.Set("isProject", res.IsProjectManifest);
                root.Set("spaceId", res.SpaceId ?? string.Empty);
                root.Set("directory", res.TargetDirectory);
                root.Set("files", res.CreatedFiles);
                stdout.WriteLine(SpaceJson.Serialize(root));
                return 0;
            }
            if (res.IsProjectManifest)
            {
                stdout.WriteLine("Initialized Space project in " + res.TargetDirectory);
            }
            else
            {
                stdout.WriteLine("Initialized Space '" + res.SpaceId + "' in " + res.TargetDirectory);
            }
            for (int i = 0; i < res.CreatedFiles.Count; i++)
            {
                stdout.WriteLine("  created " + res.CreatedFiles[i]);
            }
            return 0;
        }

        private sealed class SpaceSpec
        {
            public string Name;
            public string VersionConstraint;
        }

        private static List<SpaceSpec> ExpandSpaceSpecs(List<string> positional, int count)
        {
            var specs = new List<SpaceSpec>();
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
                            throw new SpaceUsageException("Missing version after '@' in '" + raw + "'.");
                        }
                    }

                    SpaceBundle bundle;
                    if (SpaceCatalog.TryGetBundle(name, out bundle))
                    {
                        for (int b = 0; b < bundle.SpaceIds.Length; b++)
                        {
                            var s = new SpaceSpec();
                            s.Name = bundle.SpaceIds[b];
                            s.VersionConstraint = ver;
                            specs.Add(s);
                        }
                    }
                    else
                    {
                        var s = new SpaceSpec();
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
                    throw new SpaceUsageException("Option '" + flag + "' requires a non-empty value.");
                }
                value = parsed;
                return true;
            }
            if (string.Equals(a, flag, StringComparison.Ordinal))
            {
                if (index + 1 >= args.Length)
                {
                    throw new SpaceUsageException("Option '" + flag + "' requires a value.");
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
