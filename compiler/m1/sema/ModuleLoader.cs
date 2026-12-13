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

            if (entryImports.Count == 0)
            {
                return new Parser.Parser(entryTokens).ParseProgram();
            }

            string baseDir = TryGetDirectoryName(effectivePath);
            for (int i = 0; i < entryImports.Count; i++)
            {
                LoadImportRecursive(entryImports[i], baseDir, ctx);
            }

            ProgramNode entryAst = new Parser.Parser(entryTokens, ctx.KnownImportedTypeNames).ParseProgram();
            return MergeModules(ctx.ImportedModules, entryAst);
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
            string resolvedPath = ResolveImportPath(req.ModuleSpec, req.IsPathLiteral, importingDir, ctx.ExtraRoots);
            if (resolvedPath == null)
            {
                throw new SemanticException(
                    string.Format("Cannot find imported module '{0}'", req.ModuleSpec),
                    req.Span);
            }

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

                ProgramNode ast = new Parser.Parser(tokens, ctx.KnownImportedTypeNames).ParseProgram();
                if (ast.TopLevelStatements.Count > 0)
                {
                    throw new SemanticException(
                        string.Format("Imported module '{0}' cannot contain top-level executable statements", req.ModuleSpec),
                        ast.TopLevelStatements[0].Span);
                }

                for (int t = 0; t < ast.Types.Count; t++)
                {
                    ctx.KnownImportedTypeNames.Add(ast.Types[t].Name);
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
                            requests.Add(new ImportRequest(target.Lexeme, false, tok.Span));
                        }
                    }
                }
            }
            return requests;
        }

        private static string ResolveImportPath(string spec, bool isPathLiteral, string importingDir, List<string> extraRoots)
        {
            if (string.IsNullOrEmpty(spec)) return null;

            if (isPathLiteral)
            {
                if (Path.IsPathRooted(spec))
                {
                    return ProbeFileCandidates(spec);
                }
                if (!string.IsNullOrEmpty(importingDir))
                {
                    string rel = Path.Combine(importingDir, spec);
                    string found = ProbeFileCandidates(rel);
                    if (found != null) return found;
                }
                return ProbeFileCandidates(spec);
            }

            // 1. Check relative to importing file's directory
            if (!string.IsNullOrEmpty(importingDir))
            {
                string foundLocal = ProbeModuleNameInDir(importingDir, spec);
                if (foundLocal != null) return foundLocal;
            }

            // 2. Check explicit extra search roots
            for (int i = 0; i < extraRoots.Count; i++)
            {
                string foundExtra = ProbeModuleNameInDir(extraRoots[i], spec);
                if (foundExtra != null) return foundExtra;
            }

            // 3. Check explicit stdlib/home env overrides
            string envStdlib = Environment.GetEnvironmentVariable("ERA_STDLIB_DIR");
            if (!string.IsNullOrEmpty(envStdlib))
            {
                string foundEnvStd = ProbeModuleNameInDir(envStdlib, spec);
                if (foundEnvStd != null) return foundEnvStd;
            }

            // 4. Probe packaged stdlib locations adjacent to assemblyDir and baseDir (and their parents)
            //    before walking up further, so packaged bundles work outside git without env vars.
            string asmDir = null;
            try
            {
                string loc = typeof(ModuleLoader).Assembly.Location;
                if (!string.IsNullOrEmpty(loc))
                {
                    asmDir = NormalizeDirectoryPath(Path.GetDirectoryName(loc));
                }
            }
            catch
            {
            }

            string baseDir = NormalizeDirectoryPath(AppDomain.CurrentDomain.BaseDirectory);

            string foundPackaged = ProbePackagedStdlib(asmDir, spec);
            if (foundPackaged != null) return foundPackaged;

            foundPackaged = ProbePackagedStdlib(baseDir, spec);
            if (foundPackaged != null) return foundPackaged;

            // 5. Walk up from importing directory, assembly location, ERA_HOME, AppDomain BaseDirectory, and CurrentDirectory for stdlib/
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
                string stdlibRoot = FindStdlibRoot(searchStarts[s]);
                if (stdlibRoot != null)
                {
                    string foundStd = ProbeModuleNameInDir(stdlibRoot, spec);
                    if (foundStd != null) return foundStd;
                }
            }

            return null;
        }

        private static string ProbePackagedStdlib(string dir, string moduleName)
        {
            string normalized = NormalizeDirectoryPath(dir);
            if (string.IsNullOrEmpty(normalized)) return null;

            string directStdlib = Path.Combine(normalized, "stdlib");
            if (Directory.Exists(directStdlib))
            {
                string found = ProbeModuleNameInDir(directStdlib, moduleName);
                if (found != null) return found;
            }

            DirectoryInfo parent = Directory.GetParent(normalized);
            if (parent != null && !string.IsNullOrEmpty(parent.FullName))
            {
                string parentStdlib = Path.Combine(parent.FullName, "stdlib");
                if (Directory.Exists(parentStdlib))
                {
                    string foundParent = ProbeModuleNameInDir(parentStdlib, moduleName);
                    if (foundParent != null) return foundParent;
                }
            }

            return null;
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

        private static string ProbeModuleNameInDir(string dir, string moduleName)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;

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
                    return candidates[i];
                }
            }
            return null;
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
