using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Era.M1.Loader;

namespace Era.M1.Vm
{
    public static class EraForgeCli
    {
        public const string ForgeGeneratorVersion = "0.1.0";
        private const string UsageText =
            "Usage: era forge <init|validate|diff|generate|check> [path] [options]";

        private static readonly HashSet<string> ReservedKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "use", "type", "function", "using", "and", "returns", "return", "set", "new",
            "if", "else", "loop", "from", "to", "until", "step", "each", "while", "for",
            "break", "continue", "true", "false", "null", "this", "static", "const",
            "interface", "implements", "abstract", "extends", "override", "enum", "match",
            "throws", "throw", "try", "catch", "finally", "of", "where", "print"
        };

        private static readonly HashSet<string> SupportedFieldTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "string", "integer", "long", "double", "float", "boolean", "timestamp"
        };

        private static readonly HashSet<string> SupportedOperations = new HashSet<string>(StringComparer.Ordinal)
        {
            "read", "list", "create", "update", "delete"
        };

        private sealed class ForgeField
        {
            public string Name;
            public string Type;
            public bool PrimaryKey;
            public bool Required;
        }

        private sealed class ForgeAction
        {
            public string Name;
            public string Permission;
            public string Hook;
        }

        private sealed class ForgeEntity
        {
            public string Name;
            public List<ForgeField> Fields = new List<ForgeField>();
            public List<string> Operations = new List<string>();
            public List<ForgeAction> Actions = new List<ForgeAction>();
        }

        private sealed class ForgeSpec
        {
            public long SchemaVersion;
            public string Service;
            public string Version = "0.1.0";
            public string Target = "era";
            public List<string> Modules = new List<string>();
            public bool HasIca;
            public List<ForgeEntity> Entities = new List<ForgeEntity>();
        }

        public static int Run(string[] args, TextWriter stdout, TextWriter stderr, string cwd)
        {
            if (stdout == null) stdout = Console.Out;
            if (stderr == null) stderr = Console.Error;
            if (string.IsNullOrEmpty(cwd)) cwd = Environment.CurrentDirectory;

            if (args == null || args.Length < 2 ||
                string.Equals(args[1], "--help", StringComparison.Ordinal) ||
                string.Equals(args[1], "-h", StringComparison.Ordinal))
            {
                PrintHelp(stdout);
                return args != null && args.Length >= 2 ? 0 : 2;
            }

            string sub = args[1];
            if (string.Equals(sub, "init", StringComparison.Ordinal))
            {
                return HandleInit(args, stdout, stderr, cwd);
            }
            if (string.Equals(sub, "validate", StringComparison.Ordinal))
            {
                return HandleValidate(args, stdout, stderr, cwd);
            }
            if (string.Equals(sub, "diff", StringComparison.Ordinal))
            {
                return HandleDiff(args, stdout, stderr, cwd);
            }
            if (string.Equals(sub, "generate", StringComparison.Ordinal))
            {
                return HandleGenerate(args, stdout, stderr, cwd);
            }
            if (string.Equals(sub, "check", StringComparison.Ordinal))
            {
                return HandleCheck(args, stdout, stderr, cwd);
            }

            stderr.WriteLine("era forge: unknown subcommand: " + sub);
            stderr.WriteLine(UsageText);
            return 2;
        }

        private static void PrintHelp(TextWriter w)
        {
            w.WriteLine("ERA Forge CLI (preview " + ForgeGeneratorVersion + ")");
            w.WriteLine();
            w.WriteLine(UsageText);
            w.WriteLine();
            w.WriteLine("Subcommands:");
            w.WriteLine("  init [dir] [--name <svc>] [--no-router] [--ica]  Scaffold forge.json, src/, Dockerfile, compose.yaml");
            w.WriteLine("  validate [forge.json]                            Validate forge.json schema and identifiers");
            w.WriteLine("  diff [forge.json]                                Preview generated file changes without writing");
            w.WriteLine("  generate [forge.json] [--force]                  Generate files under generated/ and update .forge/manifest.json");
            w.WriteLine("  check [forge.json]                               Verify generated/ matches forge.json and manifest (CI drift check)");
        }

        private static int HandleInit(string[] args, TextWriter stdout, TextWriter stderr, string cwd)
        {
            string targetDir = null;
            string serviceName = null;
            bool includeRouter = true;
            bool includeIca = false;

            for (int i = 2; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--name", StringComparison.Ordinal))
                {
                    if (i + 1 >= args.Length)
                    {
                        stderr.WriteLine("era forge init: missing value after --name");
                        return 2;
                    }
                    serviceName = args[++i];
                }
                else if (string.Equals(a, "--no-router", StringComparison.Ordinal))
                {
                    includeRouter = false;
                }
                else if (string.Equals(a, "--router", StringComparison.Ordinal))
                {
                    includeRouter = true;
                }
                else if (string.Equals(a, "--ica", StringComparison.Ordinal))
                {
                    includeIca = true;
                }
                else if (a.StartsWith("-", StringComparison.Ordinal))
                {
                    stderr.WriteLine("era forge init: unknown option: " + a);
                    return 2;
                }
                else if (targetDir == null)
                {
                    targetDir = a;
                }
                else
                {
                    stderr.WriteLine("era forge init: unexpected argument: " + a);
                    return 2;
                }
            }

            string dir = string.IsNullOrEmpty(targetDir) ? cwd : ResolvePath(cwd, targetDir);
            if (string.IsNullOrEmpty(serviceName))
            {
                string leaf = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                serviceName = NormalizeServiceSlug(leaf);
            }
            if (!IsValidSlug(serviceName))
            {
                stderr.WriteLine("era forge init: invalid service name '" + serviceName + "' (use lowercase letters, digits, hyphens).");
                return 2;
            }

            Dictionary<string, string> files = BuildInitFiles(serviceName, includeRouter, includeIca);
            List<string> conflicts = new List<string>();
            foreach (KeyValuePair<string, string> kv in files)
            {
                string full = Path.Combine(dir, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(full))
                {
                    conflicts.Add(kv.Key);
                }
            }
            if (conflicts.Count > 0)
            {
                stderr.WriteLine("era forge init: refusing to overwrite existing file(s): " + string.Join(", ", conflicts.ToArray()));
                return 1;
            }

            Directory.CreateDirectory(dir);
            foreach (KeyValuePair<string, string> kv in files)
            {
                WriteUtf8File(Path.Combine(dir, kv.Key.Replace('/', Path.DirectorySeparatorChar)), kv.Value);
            }

            stdout.WriteLine("Initialized ERA Forge project '" + serviceName + "' in " + dir);
            stdout.WriteLine("Next steps:");
            stdout.WriteLine("  1. era forge validate");
            stdout.WriteLine("  2. era forge generate");
            if (includeRouter)
            {
                stdout.WriteLine("  3. era load router");
                stdout.WriteLine("  4. era serve src/services/main.era --port 8080");
            }
            return 0;
        }

        private static int HandleValidate(string[] args, TextWriter stdout, TextWriter stderr, string cwd)
        {
            string specPath;
            ForgeSpec spec;
            List<string> errors;
            if (!TryLoadAndValidate(args, cwd, out specPath, out spec, out errors, stderr))
            {
                return 1;
            }
            stdout.WriteLine("Valid Forge spec: " + spec.Service + " (" + spec.Entities.Count + " entit" + (spec.Entities.Count == 1 ? "y" : "ies") + ", target: " + spec.Target + ")");
            return 0;
        }

        private static int HandleDiff(string[] args, TextWriter stdout, TextWriter stderr, string cwd)
        {
            string specPath;
            ForgeSpec spec;
            List<string> errors;
            if (!TryLoadAndValidate(args, cwd, out specPath, out spec, out errors, stderr))
            {
                return 1;
            }

            string projectDir = Path.GetDirectoryName(specPath);
            Dictionary<string, string> desired = BuildGeneratedFiles(spec);
            int added = 0;
            int modified = 0;
            int unchanged = 0;

            List<string> keys = SortedKeys(desired);
            for (int i = 0; i < keys.Count; i++)
            {
                string rel = keys[i];
                string full = Path.Combine(projectDir, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(full))
                {
                    stdout.WriteLine("+ " + rel);
                    added++;
                }
                else
                {
                    string existing = ReadUtf8File(full);
                    if (!string.Equals(NormalizeNewlines(existing), NormalizeNewlines(desired[rel]), StringComparison.Ordinal))
                    {
                        stdout.WriteLine("~ " + rel);
                        modified++;
                    }
                    else
                    {
                        stdout.WriteLine("= " + rel);
                        unchanged++;
                    }
                }
            }

            stdout.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "Plan: {0} to add, {1} to update, {2} unchanged.",
                added, modified, unchanged));
            return 0;
        }

        private static int HandleGenerate(string[] args, TextWriter stdout, TextWriter stderr, string cwd)
        {
            bool force = false;
            List<string> filtered = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--force", StringComparison.Ordinal))
                {
                    force = true;
                }
                else
                {
                    filtered.Add(args[i]);
                }
            }

            string specPath;
            ForgeSpec spec;
            List<string> errors;
            if (!TryLoadAndValidate(filtered.ToArray(), cwd, out specPath, out spec, out errors, stderr))
            {
                return 1;
            }

            string projectDir = Path.GetDirectoryName(specPath);
            string manifestPath = Path.Combine(projectDir, ".forge", "manifest.json");
            Dictionary<string, string> priorHashes = ReadManifestHashes(manifestPath);
            Dictionary<string, string> desired = BuildGeneratedFiles(spec);

            List<string> handEdited = new List<string>();
            foreach (KeyValuePair<string, string> kv in desired)
            {
                string full = Path.Combine(projectDir, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(full))
                {
                    string actualHash = Sha256Text(NormalizeNewlines(ReadUtf8File(full)));
                    string expectedPrior;
                    if (priorHashes.TryGetValue(kv.Key, out expectedPrior))
                    {
                        if (!string.Equals(actualHash, expectedPrior, StringComparison.OrdinalIgnoreCase) && !force)
                        {
                            handEdited.Add(kv.Key);
                        }
                    }
                    else if (!string.Equals(actualHash, Sha256Text(NormalizeNewlines(kv.Value)), StringComparison.OrdinalIgnoreCase) && !force)
                    {
                        handEdited.Add(kv.Key);
                    }
                }
            }

            if (handEdited.Count > 0)
            {
                stderr.WriteLine("era forge generate: refusing to overwrite modified file(s): " + string.Join(", ", handEdited.ToArray()));
                stderr.WriteLine("Move custom changes to src/hooks/ or src/services/, or pass --force.");
                return 1;
            }

            Dictionary<string, string> newHashes = new Dictionary<string, string>(StringComparer.Ordinal);
            List<string> keys = SortedKeys(desired);
            int written = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                string rel = keys[i];
                string content = desired[rel];
                string full = Path.Combine(projectDir, rel.Replace('/', Path.DirectorySeparatorChar));
                WriteUtf8File(full, content);
                newHashes[rel] = Sha256Text(NormalizeNewlines(content));
                written++;
            }

            WriteManifest(manifestPath, spec, newHashes);
            stdout.WriteLine("Generated " + written + " file(s) and updated .forge/manifest.json.");
            return 0;
        }

        private static int HandleCheck(string[] args, TextWriter stdout, TextWriter stderr, string cwd)
        {
            string specPath;
            ForgeSpec spec;
            List<string> errors;
            if (!TryLoadAndValidate(args, cwd, out specPath, out spec, out errors, stderr))
            {
                return 1;
            }

            string projectDir = Path.GetDirectoryName(specPath);
            string manifestPath = Path.Combine(projectDir, ".forge", "manifest.json");
            if (!File.Exists(manifestPath))
            {
                stderr.WriteLine("era forge check: missing .forge/manifest.json. Run 'era forge generate'.");
                return 1;
            }

            Dictionary<string, string> manifestHashes = ReadManifestHashes(manifestPath);
            Dictionary<string, string> desired = BuildGeneratedFiles(spec);
            List<string> drift = new List<string>();

            List<string> keys = SortedKeys(desired);
            for (int i = 0; i < keys.Count; i++)
            {
                string rel = keys[i];
                string full = Path.Combine(projectDir, rel.Replace('/', Path.DirectorySeparatorChar));
                string expectedHash = Sha256Text(NormalizeNewlines(desired[rel]));
                if (!File.Exists(full))
                {
                    drift.Add("missing: " + rel);
                    continue;
                }
                string actualHash = Sha256Text(NormalizeNewlines(ReadUtf8File(full)));
                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    drift.Add("out-of-date: " + rel);
                    continue;
                }
                string mHash;
                if (!manifestHashes.TryGetValue(rel, out mHash) ||
                    !string.Equals(mHash, actualHash, StringComparison.OrdinalIgnoreCase))
                {
                    drift.Add("manifest-mismatch: " + rel);
                }
            }

            if (drift.Count > 0)
            {
                stderr.WriteLine("era forge check: drift detected:");
                for (int i = 0; i < drift.Count; i++)
                {
                    stderr.WriteLine("  - " + drift[i]);
                }
                return 1;
            }

            stdout.WriteLine("Forge check passed: " + keys.Count + " generated file(s) match forge.json and manifest.");
            return 0;
        }

        private static bool TryLoadAndValidate(
            string[] args,
            string cwd,
            out string specPath,
            out ForgeSpec spec,
            out List<string> errors,
            TextWriter stderr)
        {
            specPath = null;
            spec = null;
            errors = new List<string>();

            if (args.Length > 3)
            {
                stderr.WriteLine("era forge: unexpected extra argument: " + args[3]);
                return false;
            }

            string candidate = args.Length >= 3 ? ResolvePath(cwd, args[2]) : Path.Combine(cwd, "forge.json");
            if (Directory.Exists(candidate))
            {
                candidate = Path.Combine(candidate, "forge.json");
            }
            if (!File.Exists(candidate))
            {
                stderr.WriteLine("era forge: spec file not found: " + candidate);
                return false;
            }

            specPath = Path.GetFullPath(candidate);
            string jsonText = ReadUtf8File(specPath);
            NebulaJsonObject root;
            try
            {
                root = NebulaJson.ParseObject(jsonText);
            }
            catch (NebulaJsonException ex)
            {
                stderr.WriteLine("era forge: invalid JSON in " + specPath + ": " + ex.Message);
                return false;
            }

            spec = ParseAndValidateSpec(root, errors);
            if (errors.Count > 0)
            {
                stderr.WriteLine("era forge: validation failed (" + errors.Count + " issue" + (errors.Count == 1 ? "" : "s") + "):");
                for (int i = 0; i < errors.Count; i++)
                {
                    stderr.WriteLine("  - " + errors[i]);
                }
                return false;
            }

            return true;
        }

        private static ForgeSpec ParseAndValidateSpec(NebulaJsonObject root, List<string> errors)
        {
            ForgeSpec spec = new ForgeSpec();
            spec.SchemaVersion = root.GetInt64("schemaVersion", 0);
            if (spec.SchemaVersion != 1)
            {
                errors.Add("schemaVersion must be 1.");
            }

            spec.Service = (root.GetString("service") ?? string.Empty).Trim();
            if (!IsValidSlug(spec.Service))
            {
                errors.Add("service '" + spec.Service + "' must be a lowercase slug (e.g. 'orders').");
            }

            string ver = root.GetString("version");
            if (!string.IsNullOrEmpty(ver))
            {
                spec.Version = ver.Trim();
            }

            string target = (root.GetString("target") ?? "era").Trim().ToLowerInvariant();
            spec.Target = target;
            if (!string.Equals(target, "era", StringComparison.Ordinal))
            {
                errors.Add("target '" + target + "' is not implemented yet; only 'era' is supported.");
            }

            object modsRaw;
            if (root.TryGetValue("modules", out modsRaw) && modsRaw is List<object>)
            {
                List<object> modList = (List<object>)modsRaw;
                for (int i = 0; i < modList.Count; i++)
                {
                    string m = modList[i] as string;
                    if (!string.IsNullOrEmpty(m))
                    {
                        spec.Modules.Add(m.Trim());
                    }
                }
            }

            object icaRaw;
            if (root.TryGetValue("ica", out icaRaw) && icaRaw != null)
            {
                if (icaRaw is NebulaJsonObject)
                {
                    NebulaJsonObject icaObj = (NebulaJsonObject)icaRaw;
                    spec.HasIca = icaObj.GetBool("enabled", true);
                }
                else if (icaRaw is bool)
                {
                    spec.HasIca = (bool)icaRaw;
                }
            }

            object entRaw;
            if (!root.TryGetValue("entities", out entRaw) || !(entRaw is List<object>))
            {
                errors.Add("entities must be a JSON array.");
                return spec;
            }

            HashSet<string> entityNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<object> entList = (List<object>)entRaw;
            for (int i = 0; i < entList.Count; i++)
            {
                NebulaJsonObject eo = entList[i] as NebulaJsonObject;
                if (eo == null)
                {
                    errors.Add("entities[" + i + "] must be an object.");
                    continue;
                }

                ForgeEntity entity = new ForgeEntity();
                entity.Name = (eo.GetString("name") ?? string.Empty).Trim();
                if (!IsValidIdentifier(entity.Name))
                {
                    errors.Add("entities[" + i + "].name '" + entity.Name + "' is not a valid ERA identifier or is reserved.");
                }
                else if (!entityNames.Add(entity.Name))
                {
                    errors.Add("Duplicate entity '" + entity.Name + "'.");
                }

                HashSet<string> fieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                object fieldsRaw;
                if (eo.TryGetValue("fields", out fieldsRaw) && fieldsRaw is List<object>)
                {
                    List<object> fl = (List<object>)fieldsRaw;
                    for (int f = 0; f < fl.Count; f++)
                    {
                        NebulaJsonObject fo = fl[f] as NebulaJsonObject;
                        if (fo == null)
                        {
                            errors.Add(entity.Name + ": fields[" + f + "] must be an object.");
                            continue;
                        }
                        ForgeField field = new ForgeField();
                        field.Name = (fo.GetString("name") ?? string.Empty).Trim();
                        field.Type = (fo.GetString("type") ?? string.Empty).Trim().ToLowerInvariant();
                        field.PrimaryKey = fo.GetBool("primaryKey", false);
                        field.Required = fo.GetBool("required", false);
                        if (!IsValidIdentifier(field.Name))
                        {
                            errors.Add(entity.Name + ": field '" + field.Name + "' is not a valid ERA identifier or is reserved.");
                        }
                        else if (!fieldNames.Add(field.Name))
                        {
                            errors.Add(entity.Name + ": duplicate field '" + field.Name + "'.");
                        }
                        if (!SupportedFieldTypes.Contains(field.Type))
                        {
                            errors.Add(entity.Name + "." + field.Name + ": unsupported type '" + field.Type + "'.");
                        }
                        entity.Fields.Add(field);
                    }
                }

                object opsRaw;
                if (eo.TryGetValue("operations", out opsRaw) && opsRaw is List<object>)
                {
                    List<object> ol = (List<object>)opsRaw;
                    for (int o = 0; o < ol.Count; o++)
                    {
                        string op = (ol[o] as string ?? string.Empty).Trim().ToLowerInvariant();
                        if (!SupportedOperations.Contains(op))
                        {
                            errors.Add(entity.Name + ": unsupported operation '" + op + "'.");
                        }
                        else if (!entity.Operations.Contains(op))
                        {
                            entity.Operations.Add(op);
                        }
                    }
                }

                HashSet<string> hookNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                object actRaw;
                if (eo.TryGetValue("actions", out actRaw) && actRaw is List<object>)
                {
                    List<object> al = (List<object>)actRaw;
                    for (int a = 0; a < al.Count; a++)
                    {
                        NebulaJsonObject ao = al[a] as NebulaJsonObject;
                        if (ao == null)
                        {
                            errors.Add(entity.Name + ": actions[" + a + "] must be an object.");
                            continue;
                        }
                        ForgeAction act = new ForgeAction();
                        act.Name = (ao.GetString("name") ?? string.Empty).Trim();
                        act.Permission = (ao.GetString("permission") ?? string.Empty).Trim();
                        act.Hook = (ao.GetString("hook") ?? string.Empty).Trim();
                        if (!IsValidIdentifier(act.Name))
                        {
                            errors.Add(entity.Name + ": action '" + act.Name + "' is not a valid identifier.");
                        }
                        if (string.IsNullOrEmpty(act.Permission))
                        {
                            errors.Add(entity.Name + ": action '" + act.Name + "' must declare a permission.");
                        }
                        if (!IsValidIdentifier(act.Hook))
                        {
                            errors.Add(entity.Name + ": hook '" + act.Hook + "' is not a valid ERA identifier.");
                        }
                        else if (!hookNames.Add(act.Hook))
                        {
                            errors.Add(entity.Name + ": duplicate hook '" + act.Hook + "'.");
                        }
                        entity.Actions.Add(act);
                    }
                }

                spec.Entities.Add(entity);
            }

            return spec;
        }

        private static Dictionary<string, string> BuildInitFiles(string serviceName, bool includeRouter, bool includeIca)
        {
            Dictionary<string, string> files = new Dictionary<string, string>(StringComparer.Ordinal);
            StringBuilder modules = new StringBuilder();
            modules.Append("    \"era.data\",\n");
            modules.Append("    \"era.logging\"");
            if (includeRouter)
            {
                modules.Append(",\n    \"web.router\"");
            }
            modules.Append(",\n    \"data.validate\"");

            string icaBlock = includeIca
                ? "  \"ica\": {\n    \"enabled\": true,\n    \"protocol\": \"ica/0.1\",\n    \"intent\": \"cancel_latest_order\"\n  },\n"
                : "  \"ica\": null,\n";

            files["forge.json"] =
                "{\n" +
                "  \"schemaVersion\": 1,\n" +
                "  \"service\": \"" + NebulaJson.Escape(serviceName) + "\",\n" +
                "  \"version\": \"0.1.0\",\n" +
                "  \"target\": \"era\",\n" +
                "  \"modules\": [\n" + modules.ToString() + "\n  ],\n" +
                icaBlock +
                "  \"entities\": [\n" +
                "    {\n" +
                "      \"name\": \"Order\",\n" +
                "      \"fields\": [\n" +
                "        { \"name\": \"id\", \"type\": \"string\", \"primaryKey\": true, \"required\": true },\n" +
                "        { \"name\": \"status\", \"type\": \"string\", \"required\": true },\n" +
                "        { \"name\": \"paid\", \"type\": \"boolean\", \"required\": true },\n" +
                "        { \"name\": \"shipped\", \"type\": \"boolean\", \"required\": true },\n" +
                "        { \"name\": \"revision\", \"type\": \"integer\", \"required\": true }\n" +
                "      ],\n" +
                "      \"operations\": [\"read\", \"list\"],\n" +
                "      \"actions\": [\n" +
                "        { \"name\": \"cancel\", \"permission\": \"order.cancel\", \"hook\": \"canCancel\" }\n" +
                "      ]\n" +
                "    }\n" +
                "  ]\n" +
                "}\n";

            files["src/hooks/canCancel.era"] =
                "// Developer-owned action hook. Regenerating Forge files never overwrites src/.\n" +
                "type CancelHook {\n" +
                "    static function canCancel using bool paid and bool shipped returns bool {\n" +
                "        return !paid && !shipped;\n" +
                "    }\n" +
                "}\n";

            if (includeRouter)
            {
                files["src/services/main.era"] =
                    "use Router\n\n" +
                    "type Server {\n" +
                    "    static function handleHttp using String method, String path and String body returns String {\n" +
                    "        RouterApp app = Router.app(\"" + NebulaJson.Escape(serviceName) + "\", \"0.1.0\");\n" +
                    "        app.getFn(\"/health\", (req) => Router.okJson(\"{\\\"status\\\":\\\"ok\\\",\\\"service\\\":\\\"" + NebulaJson.Escape(serviceName) + "\\\"}\"));\n" +
                    "        app.getFn(\"/\", (req) => Router.okJson(\"{\\\"service\\\":\\\"" + NebulaJson.Escape(serviceName) + "\\\",\\\"bodyBytes\\\":\" + body.length + \"}\"));\n" +
                    "        return app.dispatch(method, path, body).toHttp11();\n" +
                    "    }\n" +
                    "}\n\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        print Server.handleHttp(\"GET\", \"/health\", \"\");\n" +
                    "    }\n" +
                    "}\n";
            }
            else
            {
                files["src/services/main.era"] =
                    "type Main {\n" +
                    "    function main {\n" +
                    "        print \"ERA Forge service ready: " + NebulaJson.Escape(serviceName) + "\";\n" +
                    "    }\n" +
                    "}\n";
            }

            files["Dockerfile"] =
                "# syntax=docker/dockerfile:1\n" +
                "ARG ERA_IMAGE=era-runtime:0.3.0\n" +
                "FROM ${ERA_IMAGE}\n" +
                "ENTRYPOINT [\"era\"]\n" +
                "WORKDIR /app\n" +
                "COPY . .\n" +
                (includeRouter
                    ? "RUN era load router --offline\n" +
                      "RUN erac --check --strict src/services/main.era && era build src/services/main.era -o /app/app.erab\n" +
                      "EXPOSE 8080\n" +
                      "CMD [\"serve\", \"/app/app.erab\", \"--host\", \"0.0.0.0\", \"--port\", \"8080\"]\n"
                    : "RUN erac --check --strict src/services/main.era && era build src/services/main.era -o /app/app.erab\n" +
                      "CMD [\"/app/app.erab\"]\n");

            files[".dockerignore"] =
                ".git\n.forge\ndist/\nbuild/\n*.erab\n";

            files["compose.yaml"] =
                "services:\n" +
                "  " + serviceName + ":\n" +
                "    build:\n" +
                "      context: .\n" +
                "      args:\n" +
                "        ERA_IMAGE: ${ERA_IMAGE:-era-runtime:0.3.0}\n" +
                (includeRouter
                    ? "    ports:\n" +
                      "      - \"127.0.0.1:8080:8080\"\n" +
                      "    environment:\n" +
                      "      HOST: \"0.0.0.0\"\n" +
                      "      PORT: \"8080\"\n"
                    : "") +
                (includeRouter ? "    restart: unless-stopped\n" : "");

            files["README.md"] =
                "# " + serviceName + "\n\n" +
                "Generated with `era forge init`.\n\n" +
                "## Local run\n\n" +
                "```bash\n" +
                "era forge validate\n" +
                "era forge generate\n" +
                (includeRouter
                    ? "era load router\n" +
                      "era serve src/services/main.era --port 8080\n"
                    : "era run src/services/main.era\n") +
                "```\n\n" +
                "## Docker\n\n" +
                "Build the ERA runtime image once from the ERA repository root:\n\n" +
                "```bash\n" +
                "docker build -t era-runtime:0.3.0 .\n" +
                "```\n\n" +
                "Then build and run this service:\n\n" +
                "```bash\n" +
                "docker compose up --build\n" +
                "```\n";

            return files;
        }

        private static Dictionary<string, string> BuildGeneratedFiles(ForgeSpec spec)
        {
            Dictionary<string, string> files = new Dictionary<string, string>(StringComparer.Ordinal);
            bool useRouter = spec.Modules.Contains("web.router");

            StringBuilder models = new StringBuilder();
            models.Append("// GENERATED BY era forge — do not edit by hand.\n");
            models.Append("// Service: ").Append(spec.Service).Append(" v").Append(spec.Version).Append("\n\n");
            for (int i = 0; i < spec.Entities.Count; i++)
            {
                ForgeEntity e = spec.Entities[i];
                models.Append("type ").Append(e.Name).Append("Model {\n");
                for (int f = 0; f < e.Fields.Count; f++)
                {
                    ForgeField fld = e.Fields[f];
                    models.Append("    ").Append(MapEraType(fld.Type)).Append(" ").Append(fld.Name).Append(";\n");
                }
                models.Append("}\n\n");
            }
            files["generated/models/service_models.era"] = models.ToString();

            if (useRouter)
            {
                StringBuilder routes = new StringBuilder();
                routes.Append("// GENERATED BY era forge — do not edit by hand.\n");
                routes.Append("use Router\n\n");
                routes.Append("type GeneratedRoutes {\n");
                routes.Append("    static function buildApp returns RouterApp {\n");
                routes.Append("        RouterApp app = Router.app(\"").Append(NebulaJson.Escape(spec.Service)).Append("\", \"").Append(NebulaJson.Escape(spec.Version)).Append("\");\n");
                routes.Append("        app.getFn(\"/health\", (req) => Router.okJson(\"{\\\"status\\\":\\\"ok\\\",\\\"service\\\":\\\"").Append(NebulaJson.Escape(spec.Service)).Append("\\\"}\"));\n");
                for (int i = 0; i < spec.Entities.Count; i++)
                {
                    ForgeEntity e = spec.Entities[i];
                    string slug = e.Name.ToLowerInvariant() + "s";
                    if (e.Operations.Contains("list"))
                    {
                        routes.Append("        app.getFn(\"/").Append(slug).Append("\", (req) => Router.okJson(\"[]\"));\n");
                    }
                    if (e.Operations.Contains("read"))
                    {
                        routes.Append("        app.getFn(\"/").Append(slug).Append("/{id}\", (req) => Router.okJson(\"{\\\"id\\\":\\\"\" + Router.escapeJson(req.pathParam(\"id\")) + \"\\\"}\"));\n");
                    }
                    for (int a = 0; a < e.Actions.Count; a++)
                    {
                        ForgeAction act = e.Actions[a];
                        routes.Append("        app.postFn(\"/").Append(slug).Append("/{id}/").Append(act.Name.ToLowerInvariant()).Append("\", (req) => Router.json(501, \"{\\\"error\\\":\\\"hook_not_wired\\\",\\\"hook\\\":\\\"").Append(NebulaJson.Escape(act.Hook)).Append("\\\"}\"));\n");
                    }
                }
                routes.Append("        return app;\n");
                routes.Append("    }\n");
                routes.Append("}\n");
                files["generated/routes/service_routes.era"] = routes.ToString();
            }

            if (spec.HasIca)
            {
                files["generated/contracts/ica.cancel_latest_order.json"] =
                    "{\n" +
                    "  \"protocol\": \"ica/0.1\",\n" +
                    "  \"service\": \"" + NebulaJson.Escape(spec.Service) + "\",\n" +
                    "  \"intent\": \"cancel_latest_order\",\n" +
                    "  \"intent_version\": \"1.0\",\n" +
                    "  \"approval\": \"explicit_human\",\n" +
                    "  \"preconditions\": [\"latest_order_unchanged\", \"order_is_unpaid_and_unshipped\"],\n" +
                    "  \"effect_types\": [\"order.cancel\"]\n" +
                    "}\n";
            }

            return files;
        }

        private static string MapEraType(string forgeType)
        {
            switch (forgeType)
            {
                case "integer": return "int";
                case "long": return "long";
                case "double": return "double";
                case "float": return "float";
                case "boolean": return "bool";
                case "string":
                case "timestamp":
                default:
                    return "String";
            }
        }

        private static Dictionary<string, string> ReadManifestHashes(string manifestPath)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!File.Exists(manifestPath))
            {
                return map;
            }
            try
            {
                NebulaJsonObject obj = NebulaJson.ParseObject(ReadUtf8File(manifestPath));
                object filesObj;
                if (obj.TryGetValue("files", out filesObj) && filesObj is NebulaJsonObject)
                {
                    NebulaJsonObject fMap = (NebulaJsonObject)filesObj;
                    for (int i = 0; i < fMap.Keys.Count; i++)
                    {
                        string k = fMap.Keys[i];
                        string v = fMap.GetString(k);
                        if (!string.IsNullOrEmpty(v))
                        {
                            map[k] = v;
                        }
                    }
                }
            }
            catch (NebulaJsonException)
            {
            }
            return map;
        }

        private static void WriteManifest(string manifestPath, ForgeSpec spec, Dictionary<string, string> hashes)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"generatorVersion\": \"").Append(ForgeGeneratorVersion).Append("\",\n");
            sb.Append("  \"schemaVersion\": ").Append(spec.SchemaVersion.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"service\": \"").Append(NebulaJson.Escape(spec.Service)).Append("\",\n");
            sb.Append("  \"files\": {\n");
            List<string> keys = SortedKeys(hashes);
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                sb.Append("    \"").Append(NebulaJson.Escape(k)).Append("\": \"").Append(hashes[k]).Append("\"");
                sb.Append(i + 1 < keys.Count ? ",\n" : "\n");
            }
            sb.Append("  }\n");
            sb.Append("}\n");
            WriteUtf8File(manifestPath, sb.ToString());
        }

        private static bool IsValidSlug(string value)
        {
            return !string.IsNullOrEmpty(value) && Regex.IsMatch(value, "^[a-z][a-z0-9-]{0,62}$");
        }

        private static bool IsValidIdentifier(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            if (!Regex.IsMatch(value, "^[A-Za-z][A-Za-z0-9_]*$")) return false;
            return !ReservedKeywords.Contains(value);
        }

        private static string NormalizeServiceSlug(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "app";
            string s = raw.ToLowerInvariant();
            s = Regex.Replace(s, "[^a-z0-9-]+", "-").Trim('-');
            if (string.IsNullOrEmpty(s) || s[0] < 'a' || s[0] > 'z')
            {
                s = "svc-" + (string.IsNullOrEmpty(s) ? "app" : s);
            }
            return s.Length > 60 ? s.Substring(0, 60) : s;
        }

        private static List<string> SortedKeys(Dictionary<string, string> dict)
        {
            List<string> keys = new List<string>(dict.Keys);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        private static string ResolvePath(string cwd, string raw)
        {
            return Path.IsPathRooted(raw) ? Path.GetFullPath(raw) : Path.GetFullPath(Path.Combine(cwd, raw));
        }

        private static string NormalizeNewlines(string text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n").Replace("\r", "\n");
        }

        private static string ReadUtf8File(string path)
        {
            return File.ReadAllText(path, Encoding.UTF8);
        }

        private static void WriteUtf8File(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(path, NormalizeNewlines(content), new UTF8Encoding(false));
        }

        private static string Sha256Text(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }
    }
}
