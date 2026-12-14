using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;

namespace Era.M1.Compiler.Sema
{
    public static class ModuleLoader
    {
        private sealed class ImportRequest
        {
            public readonly string ModuleSpec;
            public readonly bool IsPathLiteral;
            public readonly SourceSpan Span;

            public ImportRequest(string moduleSpec, bool isPathLiteral, SourceSpan span)
            {
                ModuleSpec = moduleSpec;
                IsPathLiteral = isPathLiteral;
                Span = span;
            }
        }

        private sealed class LoadContext
        {
            public readonly List<string> ExtraRoots;
            public readonly HashSet<string> VisitingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> LoadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<ProgramNode> ImportedModules = new List<ProgramNode>();
            public readonly HashSet<string> KnownImportedTypeNames = new HashSet<string>(StringComparer.Ordinal);
            public readonly Dictionary<string, int> KnownImportedGenericArities = new Dictionary<string, int>(StringComparer.Ordinal);

            public LoadContext(IEnumerable<string> extraRoots)
            {
                ExtraRoots = new List<string>();
                if (extraRoots != null)
                {
                    foreach (string root in extraRoots)
                    {
                        if (!string.IsNullOrEmpty(root))
                        {
                            ExtraRoots.Add(root);
                        }
                    }
                }
            }
        }

        public static ProgramNode LoadFile(string entryFilePath, params string[] extraSearchRoots)
        {
            if (string.IsNullOrEmpty(entryFilePath))
            {
                throw new ArgumentException("Entry file path must not be empty.", "entryFilePath");
            }
            string fullEntry = Path.GetFullPath(entryFilePath);
            string source = File.ReadAllText(fullEntry, Encoding.UTF8);
            return LoadSource(source, fullEntry, extraSearchRoots);
        }

        public static ProgramNode LoadSource(string sourceText, string entryFilePath, params string[] extraSearchRoots)
        {
            string effectivePath = string.IsNullOrEmpty(entryFilePath) ? "program.era" : entryFilePath;
            string canonicalEntry = TryNormalizePathIfValid(entryFilePath);

            var ctx = new LoadContext(extraSearchRoots);
            if (canonicalEntry != null)
            {
                ctx.VisitingPaths.Add(canonicalEntry);
            }

            List<Token> entryTokens = new Lexer.Lexer(effectivePath, sourceText ?? string.Empty).Tokenize();
            List<ImportRequest> entryImports = ExtractUseImports(entryTokens);

            string baseDir = TryGetDirectoryName(effectivePath);
            if (ShouldAutoImportCollections(entryTokens, entryImports))
            {
                List<string> colPaths = ResolveImportPaths("Collections", false, baseDir, ctx.ExtraRoots);
                if (colPaths.Count > 0)
                {
                    SourceSpan autoSpan = entryTokens.Count > 0 ? entryTokens[0].Span : new SourceSpan(effectivePath, 1, 1);
                    entryImports.Add(new ImportRequest("Collections", false, autoSpan));
                }
            }

            if (entryImports.Count == 0)
            {
                return new Parser.Parser(entryTokens).ParseProgram();
            }

            for (int i = 0; i < entryImports.Count; i++)
            {
                LoadImportRecursive(entryImports[i], baseDir, ctx);
            }

            ProgramNode entryAst = new Parser.Parser(entryTokens, ctx.KnownImportedTypeNames, ctx.KnownImportedGenericArities).ParseProgram();
            return MergeModules(ctx.ImportedModules, entryAst);
        }

        private static bool ShouldAutoImportCollections(List<Token> tokens, List<ImportRequest> explicitImports)
        {
            for (int i = 0; i < explicitImports.Count; i++)
            {
                string spec = explicitImports[i].ModuleSpec;
                if (string.Equals(spec, "Collections", StringComparison.OrdinalIgnoreCase) ||
                    spec.EndsWith("collections.era", StringComparison.OrdinalIgnoreCase) ||
                    spec.EndsWith("/collections", StringComparison.OrdinalIgnoreCase) ||
                    spec.EndsWith("\\collections", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            var locallyDeclaredTypes = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Kind == TokenKind.KwType)
                {
                    int j = i + 1;
                    while (j < tokens.Count && tokens[j].Kind == TokenKind.Newline) j++;
                    if (j < tokens.Count && tokens[j].Kind == TokenKind.Ident)
                    {
                        locallyDeclaredTypes.Add(tokens[j].Lexeme);
                    }
                }
            }

            for (int i = 0; i < tokens.Count; i++)
            {
                Token tok = tokens[i];
                if (tok.Kind != TokenKind.Ident) continue;

                if (string.Equals(tok.Lexeme, "Map", StringComparison.Ordinal) && !locallyDeclaredTypes.Contains("Map"))
                {
                    return true;
                }
                if (string.Equals(tok.Lexeme, "Set", StringComparison.Ordinal) && !locallyDeclaredTypes.Contains("Set"))
                {
                    return true;
                }
                if (string.Equals(tok.Lexeme, "Collections", StringComparison.Ordinal) &&
                    !locallyDeclaredTypes.Contains("Collections") &&
                    i + 1 < tokens.Count &&
                    tokens[i + 1].Kind == TokenKind.Dot)
                {
                    return true;
                }
            }

            return false;
        }

        private static string TryNormalizePathIfValid(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                if (File.Exists(path) || Path.IsPathRooted(path))
                {
                    return Path.GetFullPath(path);
                }
            }
            catch (ArgumentException)
            {
            }
            catch (NotSupportedException)
            {
            }
            catch (PathTooLongException)
            {
            }
            catch (IOException)
            {
            }
            return null;
        }

        private static void LoadImportRecursive(ImportRequest req, string importingDir, LoadContext ctx)
        {
            List<string> resolvedPaths = ResolveImportPaths(req.ModuleSpec, req.IsPathLiteral, importingDir, ctx.ExtraRoots);
            if (resolvedPaths.Count == 0)
            {
                throw new SemanticException(
                    string.Format("Cannot find imported module '{0}'", req.ModuleSpec),
                    req.Span);
            }

            for (int r = 0; r < resolvedPaths.Count; r++)
            {
                LoadSingleResolvedFile(resolvedPaths[r], req, ctx);
            }
        }

        private static void LoadSingleResolvedFile(string resolvedPath, ImportRequest req, LoadContext ctx)
        {
            string canonical = Path.GetFullPath(resolvedPath);
            if (ctx.VisitingPaths.Contains(canonical))
            {
                throw new SemanticException(
                    string.Format("Circular 'use' dependency involving '{0}'", req.ModuleSpec),
                    req.Span);
            }
            if (ctx.LoadedPaths.Contains(canonical))
            {
                return;
            }

            ctx.VisitingPaths.Add(canonical);
            try
            {
                string source = File.ReadAllText(canonical, Encoding.UTF8);
                List<Token> tokens = new Lexer.Lexer(canonical, source).Tokenize();
                List<ImportRequest> subImports = ExtractUseImports(tokens);
                string nextDir = TryGetDirectoryName(canonical);

                for (int i = 0; i < subImports.Count; i++)
                {
                    LoadImportRecursive(subImports[i], nextDir, ctx);
                }

                ProgramNode ast = new Parser.Parser(tokens, ctx.KnownImportedTypeNames, ctx.KnownImportedGenericArities).ParseProgram();
                if (ast.TopLevelStatements.Count > 0)
                {
                    throw new SemanticException(
                        string.Format("Imported module '{0}' cannot contain top-level executable statements", req.ModuleSpec),
                        ast.TopLevelStatements[0].Span);
                }

                for (int t = 0; t < ast.Types.Count; t++)
                {
                    ctx.KnownImportedTypeNames.Add(ast.Types[t].Name);
                    if (ast.Types[t].TypeParams.Count > 0)
                    {
                        ctx.KnownImportedGenericArities[ast.Types[t].Name] = ast.Types[t].TypeParams.Count;
                    }
                }

                ctx.LoadedPaths.Add(canonical);
                ctx.ImportedModules.Add(ast);
            }
            finally
            {
                ctx.VisitingPaths.Remove(canonical);
            }
        }

        private static ProgramNode MergeModules(List<ProgramNode> importedModules, ProgramNode entryAst)
        {
            var mergedTypes = new List<TypeDeclNode>();
            var mergedFunctions = new List<FunctionDeclNode>();

            for (int m = 0; m < importedModules.Count; m++)
            {
                ProgramNode mod = importedModules[m];
                mergedTypes.AddRange(mod.Types);
                mergedFunctions.AddRange(mod.Functions);
            }

            mergedTypes.AddRange(entryAst.Types);
            mergedFunctions.AddRange(entryAst.Functions);

            return new ProgramNode(entryAst.Uses, mergedTypes, mergedFunctions, entryAst.TopLevelStatements, entryAst.Span);
        }

        private static List<ImportRequest> ExtractUseImports(List<Token> tokens)
        {
            var requests = new List<ImportRequest>();
            int braceDepth = 0;
            for (int i = 0; i < tokens.Count; i++)
            {
                Token tok = tokens[i];
                if (tok.Kind == TokenKind.LBrace)
                {
                    braceDepth++;
                    continue;
                }
                if (tok.Kind == TokenKind.RBrace)
                {
                    if (braceDepth > 0) braceDepth--;
                    continue;
                }
                if (braceDepth == 0 && tok.Kind == TokenKind.KwUse)
                {
                    int j = i + 1;
                    while (j < tokens.Count && tokens[j].Kind == TokenKind.Newline) j++;
                    if (j < tokens.Count)
                    {
                        Token target = tokens[j];
                        if (target.Kind == TokenKind.StringLiteral)
                        {
                            requests.Add(new ImportRequest(target.Lexeme, true, tok.Span));
                        }
                        else if (target.Kind == TokenKind.Ident)
                        {
                            string spec = target.Lexeme;
                            while (j + 2 < tokens.Count &&
                                   tokens[j + 1].Kind == TokenKind.Dot &&
                                   tokens[j + 2].Kind == TokenKind.Ident &&
                                   tokens[j + 2].Span.Line == tokens[j + 1].Span.Line)
                            {
                                spec = spec + "." + tokens[j + 2].Lexeme;
                                j += 2;
                            }
                            if (j + 2 < tokens.Count &&
                                tokens[j + 1].Kind == TokenKind.Dot &&
                                tokens[j + 2].Kind == TokenKind.Star &&
                                tokens[j + 2].Span.Line == tokens[j + 1].Span.Line)
                            {
                                spec = spec + ".*";
                                j += 2;
                            }
                            requests.Add(new ImportRequest(spec, false, tok.Span));
                        }
                    }
                }
            }
            return requests;
        }

        public static string ResolveEdkModulesDirectory(string startPath, params string[] extraSearchRoots)
        {
            if (extraSearchRoots != null)
            {
                for (int i = 0; i < extraSearchRoots.Length; i++)
                {
                    string mod = FindEdkModulesInOrBelow(extraSearchRoots[i]);
                    if (mod != null) return mod;
                }
            }

            string envEdk = Environment.GetEnvironmentVariable("ERA_EDK_DIR");
            if (!string.IsNullOrEmpty(envEdk))
            {
                string envMod = FindEdkModulesInOrBelow(envEdk);
                if (envMod != null) return envMod;
            }

            string asmDir = GetAssemblyDir();
            string baseDir = NormalizeDirectoryPath(AppDomain.CurrentDomain.BaseDirectory);
            string[] starts = new string[]
            {
                TryGetDirectoryName(startPath),
                startPath,
                asmDir,
                Environment.GetEnvironmentVariable("ERA_HOME"),
                baseDir,
                Environment.CurrentDirectory
            };

            for (int s = 0; s < starts.Length; s++)
            {
                string found = FindEdkModulesRoot(starts[s]);
                if (found != null) return found;
            }
            return null;
        }

        private static string GetAssemblyDir()
        {
            try
            {
                string loc = typeof(ModuleLoader).Assembly.Location;
                if (!string.IsNullOrEmpty(loc))
                {
                    return NormalizeDirectoryPath(Path.GetDirectoryName(loc));
                }
            }
            catch
            {
            }
            return null;
        }

        private static List<string> ResolveImportPaths(string spec, bool isPathLiteral, string importingDir, List<string> extraRoots)
        {
            var results = new List<string>();
            if (string.IsNullOrEmpty(spec)) return results;

            if (isPathLiteral)
            {
                string foundLiteral = null;
                if (Path.IsPathRooted(spec))
                {
                    foundLiteral = ProbeFileCandidates(spec);
                }
                else if (!string.IsNullOrEmpty(importingDir))
                {
                    foundLiteral = ProbeFileCandidates(Path.Combine(importingDir, spec));
                }
                if (foundLiteral == null && !Path.IsPathRooted(spec))
                {
                    foundLiteral = ProbeFileCandidates(spec);
                }
                if (foundLiteral != null) results.Add(foundLiteral);
                return results;
            }

            // 1. Check relative to importing file's directory
            if (!string.IsNullOrEmpty(importingDir))
            {
                if (ProbeModuleNameOrBundleInDir(importingDir, spec, results)) return results;
            }

            // 2. Check explicit extra search roots
            for (int i = 0; i < extraRoots.Count; i++)
            {
                string edkExtra = FindEdkModulesInOrBelow(extraRoots[i]);
                if (edkExtra != null && ProbeEdkModules(edkExtra, spec, results)) return results;
                if (ProbeModuleNameOrBundleInDir(extraRoots[i], spec, results)) return results;
            }

            // 3. Check explicit ERA_EDK_DIR and ERA_STDLIB_DIR overrides
            string envEdk = Environment.GetEnvironmentVariable("ERA_EDK_DIR");
            if (!string.IsNullOrEmpty(envEdk))
            {
                string envEdkMod = FindEdkModulesInOrBelow(envEdk);
                if (envEdkMod != null && ProbeEdkModules(envEdkMod, spec, results)) return results;
            }

            string envStdlib = Environment.GetEnvironmentVariable("ERA_STDLIB_DIR");
            if (!string.IsNullOrEmpty(envStdlib))
            {
                if (ProbeModuleNameOrBundleInDir(envStdlib, spec, results)) return results;
            }

            // 4. Probe packaged EDK & stdlib adjacent to assemblyDir and baseDir (and their parents)
            string asmDir = GetAssemblyDir();
            string baseDir = NormalizeDirectoryPath(AppDomain.CurrentDomain.BaseDirectory);

            if (ProbePackagedEdk(asmDir, spec, results)) return results;
            if (ProbePackagedEdk(baseDir, spec, results)) return results;
            if (ProbePackagedStdlib(asmDir, spec, results)) return results;
            if (ProbePackagedStdlib(baseDir, spec, results)) return results;

            // 5. Walk up for edk/modules first, then stdlib/
            string[] searchStarts = new string[]
            {
                importingDir,
                asmDir,
                Environment.GetEnvironmentVariable("ERA_HOME"),
                baseDir,
                Environment.CurrentDirectory
            };

            for (int s = 0; s < searchStarts.Length; s++)
            {
                string edkRoot = FindEdkModulesRoot(searchStarts[s]);
                if (edkRoot != null && ProbeEdkModules(edkRoot, spec, results)) return results;
            }

            for (int s = 0; s < searchStarts.Length; s++)
            {
                string stdlibRoot = FindStdlibRoot(searchStarts[s]);
                if (stdlibRoot != null && ProbeModuleNameOrBundleInDir(stdlibRoot, spec, results)) return results;
            }

            return results;
        }

        private static bool ProbePackagedEdk(string dir, string moduleName, List<string> results)
        {
            string normalized = NormalizeDirectoryPath(dir);
            if (string.IsNullOrEmpty(normalized)) return false;

            string directEdk = FindEdkModulesInOrBelow(normalized);
            if (directEdk != null && ProbeEdkModules(directEdk, moduleName, results)) return true;

            DirectoryInfo parent = Directory.GetParent(normalized);
            if (parent != null && !string.IsNullOrEmpty(parent.FullName))
            {
                string parentEdk = FindEdkModulesInOrBelow(parent.FullName);
                if (parentEdk != null && ProbeEdkModules(parentEdk, moduleName, results)) return true;
            }
            return false;
        }

        private static bool ProbePackagedStdlib(string dir, string moduleName, List<string> results)
        {
            string normalized = NormalizeDirectoryPath(dir);
            if (string.IsNullOrEmpty(normalized)) return false;

            string directStdlib = Path.Combine(normalized, "stdlib");
            if (Directory.Exists(directStdlib) && ProbeModuleNameOrBundleInDir(directStdlib, moduleName, results))
            {
                return true;
            }

            DirectoryInfo parent = Directory.GetParent(normalized);
            if (parent != null && !string.IsNullOrEmpty(parent.FullName))
            {
                string parentStdlib = Path.Combine(parent.FullName, "stdlib");
                if (Directory.Exists(parentStdlib) && ProbeModuleNameOrBundleInDir(parentStdlib, moduleName, results))
                {
                    return true;
                }
            }

            return false;
        }

        private static string NormalizeDirectoryPath(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            try
            {
                string full = Path.GetFullPath(dir);
                string root = Path.GetPathRoot(full);
                if (!string.IsNullOrEmpty(root) &&
                    string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                {
                    return full;
                }
                return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return dir;
            }
        }

        private static string ProbeFileCandidates(string basePath)
        {
            if (File.Exists(basePath)) return basePath;
            string withExt = basePath.EndsWith(".era", StringComparison.OrdinalIgnoreCase) ? basePath : (basePath + ".era");
            if (File.Exists(withExt)) return withExt;
            return null;
        }

        private static string FindEdkModulesInOrBelow(string dir)
        {
            string normalized = NormalizeDirectoryPath(dir);
            if (string.IsNullOrEmpty(normalized) || !Directory.Exists(normalized)) return null;

            string direct = Path.Combine(Path.Combine(normalized, "edk"), "modules");
            if (Directory.Exists(direct)) return direct;

            string mods = Path.Combine(normalized, "modules");
            if (Directory.Exists(mods) && File.Exists(Path.Combine(normalized, "edk-release.json")))
            {
                return mods;
            }
            return null;
        }

        private static string FindEdkModulesRoot(string startDir)
        {
            string cur = NormalizeDirectoryPath(startDir);
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(cur); depth++)
            {
                string candidate = FindEdkModulesInOrBelow(cur);
                if (candidate != null) return candidate;
                DirectoryInfo parent = Directory.GetParent(cur);
                cur = parent != null ? parent.FullName : null;
            }
            return null;
        }

        private static bool ProbeEdkModules(string edkModulesRoot, string moduleName, List<string> results)
        {
            if (string.IsNullOrEmpty(edkModulesRoot) || !Directory.Exists(edkModulesRoot) || string.IsNullOrEmpty(moduleName))
            {
                return false;
            }

            string trimmed = moduleName.EndsWith(".*", StringComparison.Ordinal)
                ? moduleName.Substring(0, moduleName.Length - 2)
                : moduleName;
            bool wantsBundle = moduleName.EndsWith(".*", StringComparison.Ordinal);

            // 1. Exact EDK module directory bundle (e.g. 'era.base', 'era.data.*', 'era.logging', 'era.security', 'era.compiler')
            string modFolder = Path.Combine(edkModulesRoot, trimmed);
            if (!Directory.Exists(modFolder))
            {
                string modFolderLower = Path.Combine(edkModulesRoot, trimmed.ToLowerInvariant());
                if (Directory.Exists(modFolderLower)) modFolder = modFolderLower;
            }
            if (Directory.Exists(modFolder))
            {
                return CollectDirectoryEraFiles(modFolder, results);
            }
            if (wantsBundle)
            {
                return false;
            }

            // 2. Sub-module inside an EDK package (e.g. 'era.base.math', 'era.data.json', 'era.base.regex')
            int lastDot = trimmed.LastIndexOf('.');
            if (lastDot > 0)
            {
                string pkgPart = trimmed.Substring(0, lastDot);
                string filePart = trimmed.Substring(lastDot + 1);
                string pkgDir = Path.Combine(edkModulesRoot, pkgPart);
                if (!Directory.Exists(pkgDir))
                {
                    pkgDir = Path.Combine(edkModulesRoot, pkgPart.ToLowerInvariant());
                }
                if (Directory.Exists(pkgDir))
                {
                    string f1 = Path.Combine(pkgDir, filePart + ".era");
                    if (File.Exists(f1)) { results.Add(f1); return true; }
                    string f2 = Path.Combine(pkgDir, filePart.ToLowerInvariant() + ".era");
                    if (File.Exists(f2)) { results.Add(f2); return true; }
                }
            }

            // 3. Short module names & convenience aliases inside EDK
            string lower = trimmed.ToLowerInvariant();
            string aliasSubPath = MapShortEdkAlias(lower);
            if (aliasSubPath != null)
            {
                string aliasFull = Path.Combine(edkModulesRoot, aliasSubPath);
                if (File.Exists(aliasFull)) { results.Add(aliasFull); return true; }
            }

            string[] subDirs = Directory.GetDirectories(edkModulesRoot);
            Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
            for (int d = 0; d < subDirs.Length; d++)
            {
                string c1 = Path.Combine(subDirs[d], trimmed + ".era");
                if (File.Exists(c1)) { results.Add(c1); return true; }
                string c2 = Path.Combine(subDirs[d], lower + ".era");
                if (File.Exists(c2)) { results.Add(c2); return true; }
            }

            return false;
        }

        private static string MapShortEdkAlias(string lowerName)
        {
            if (lowerName == "system" || lowerName == "convert") return Path.Combine("era.base", "system.era");
            if (lowerName == "math") return Path.Combine("era.base", "math.era");
            if (lowerName == "io" || lowerName == "file" || lowerName == "scanner" || lowerName == "stringbuilder") return Path.Combine("era.base", "io.era");
            if (lowerName == "collections" || lowerName == "map" || lowerName == "set" || lowerName == "deque" || lowerName == "optional" || lowerName == "random") return Path.Combine("era.base", "collections.era");
            if (lowerName == "stream") return Path.Combine("era.base", "stream.era");
            if (lowerName == "time" || lowerName == "datetime") return Path.Combine("era.base", "time.era");
            if (lowerName == "regex") return Path.Combine("era.base", "regex.era");
            if (lowerName == "logger" || lowerName == "logging") return Path.Combine("era.logging", "logging.era");
            if (lowerName == "json") return Path.Combine("era.data", "json.era");
            if (lowerName == "csv") return Path.Combine("era.data", "csv.era");
            if (lowerName == "security" || lowerName == "hash" || lowerName == "base64" || lowerName == "uuid" || lowerName == "securerandom") return Path.Combine("era.security", "security.era");
            if (lowerName == "compiler" || lowerName == "eracompilertool" || lowerName == "simpleerafileobject") return Path.Combine("era.compiler", "compiler.era");
            return null;
        }

        private static bool CollectDirectoryEraFiles(string folderPath, List<string> results)
        {
            string[] files = Directory.GetFiles(folderPath, "*.era", SearchOption.TopDirectoryOnly);
            if (files.Length == 0) return false;
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                results.Add(files[i]);
            }
            return true;
        }

        private static bool ProbeModuleNameOrBundleInDir(string dir, string moduleName, List<string> results)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;

            if (moduleName.EndsWith(".*", StringComparison.Ordinal))
            {
                string baseSpec = moduleName.Substring(0, moduleName.Length - 2);
                string rel = ResolveRelativeSegments(dir, baseSpec, false);
                if (Directory.Exists(rel) && CollectDirectoryEraFiles(rel, results)) return true;
                string relLower = ResolveRelativeSegments(dir, baseSpec, true);
                if (Directory.Exists(relLower) && CollectDirectoryEraFiles(relLower, results)) return true;
                return false;
            }

            if (moduleName.IndexOf('.') >= 0)
            {
                string[] parts = moduleName.Split('.');
                string relOrig = dir;
                string relLower = dir;
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) return false;
                    relOrig = Path.Combine(relOrig, parts[i]);
                    relLower = Path.Combine(relLower, parts[i].ToLowerInvariant());
                }
                string lastOrig = parts[parts.Length - 1];
                string lastLower = lastOrig.ToLowerInvariant();
                string[] dottedCandidates = new string[]
                {
                    relOrig + ".era",
                    relLower + ".era",
                    Path.Combine(relOrig, lastOrig + ".era"),
                    Path.Combine(relLower, lastLower + ".era")
                };
                for (int i = 0; i < dottedCandidates.Length; i++)
                {
                    if (File.Exists(dottedCandidates[i]))
                    {
                        results.Add(dottedCandidates[i]);
                        return true;
                    }
                }
                return false;
            }

            string lower = moduleName.ToLowerInvariant();
            string[] candidates = new string[]
            {
                Path.Combine(dir, moduleName + ".era"),
                Path.Combine(dir, lower + ".era"),
                Path.Combine(Path.Combine(dir, lower), lower + ".era"),
                Path.Combine(Path.Combine(dir, moduleName), moduleName + ".era")
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    results.Add(candidates[i]);
                    return true;
                }
            }
            return false;
        }

        private static string ResolveRelativeSegments(string rootDir, string dotted, bool lowercase)
        {
            string[] parts = dotted.Split('.');
            string cur = rootDir;
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) return rootDir;
                cur = Path.Combine(cur, lowercase ? parts[i].ToLowerInvariant() : parts[i]);
            }
            return cur;
        }

        private static string FindStdlibRoot(string startDir)
        {
            string cur = NormalizeDirectoryPath(startDir);
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(cur); depth++)
            {
                string candidate = Path.Combine(cur, "stdlib");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                DirectoryInfo parent = Directory.GetParent(cur);
                cur = parent != null ? parent.FullName : null;
            }
            return null;
        }

        private static string TryGetDirectoryName(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                return Path.GetDirectoryName(Path.GetFullPath(path));
            }
            catch
            {
                return null;
            }
        }
    }
}
