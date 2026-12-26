using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.Ude.Core
{
    public sealed class UdeDiagnostic
    {
        public string Phase { get; private set; }
        public string Message { get; private set; }
        public string File { get; private set; }
        public int Line { get; private set; }
        public int Column { get; private set; }
        public int Length { get; private set; }
        public bool IsWarning { get; private set; }
        public string Code { get; private set; }
        public string Hint { get; private set; }

        public UdeDiagnostic(string phase, string message, string file, int line, int column, int length)
            : this(phase, message, file, line, column, length, false, string.Empty, string.Empty)
        {
        }

        public UdeDiagnostic(
            string phase,
            string message,
            string file,
            int line,
            int column,
            int length,
            bool isWarning,
            string code,
            string hint)
        {
            Phase = phase ?? "error";
            Message = message ?? string.Empty;
            File = file ?? string.Empty;
            Line = line > 0 ? line : 1;
            Column = column > 0 ? column : 1;
            Length = length > 0 ? length : 1;
            IsWarning = isWarning;
            Code = code ?? string.Empty;
            Hint = hint ?? string.Empty;
        }

        public override string ToString()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}:{1}:{2}: {3} {4}: {5}",
                File,
                Line,
                Column,
                Phase,
                IsWarning ? "warning" : "error",
                Message);
        }
    }

    public sealed class FunctionSymbolInfo
    {
        public string Name { get; private set; }
        public string Signature { get; private set; }
        public string ReturnType { get; private set; }
        public int Line { get; private set; }
        public int Column { get; private set; }

        public FunctionSymbolInfo(string name, string signature, string returnType, int line, int column)
        {
            Name = name ?? string.Empty;
            Signature = signature ?? string.Empty;
            ReturnType = returnType ?? "void";
            Line = line > 0 ? line : 1;
            Column = column > 0 ? column : 1;
        }
    }

    public sealed class AnalyzeResult
    {
        public bool Success { get; set; }
        public List<UdeDiagnostic> Diagnostics { get; private set; }
        public List<FunctionSymbolInfo> Symbols { get; private set; }
        public ErabModule Module { get; set; }
        public string Disassembly { get; set; }
        public int TokenCount { get; set; }

        public AnalyzeResult()
        {
            Diagnostics = new List<UdeDiagnostic>();
            Symbols = new List<FunctionSymbolInfo>();
            Disassembly = string.Empty;
        }
    }

    public sealed class RunResult
    {
        public bool Success { get; set; }
        public int ExitCode { get; set; }
        public string Stdout { get; set; }
        public string ErrorText { get; set; }
        public string OutputErabPath { get; set; }
        public int BytecodeSize { get; set; }
        public long ElapsedMs { get; set; }
        public List<UdeDiagnostic> Diagnostics { get; private set; }
        public List<FunctionSymbolInfo> Symbols { get; private set; }
        public string Disassembly { get; set; }

        public RunResult()
        {
            Stdout = string.Empty;
            ErrorText = string.Empty;
            OutputErabPath = string.Empty;
            Disassembly = string.Empty;
            Diagnostics = new List<UdeDiagnostic>();
            Symbols = new List<FunctionSymbolInfo>();
        }
    }

    public sealed class WorkspaceEntry
    {
        public string Name { get; private set; }
        public string RelativePath { get; private set; }
        public string FullPath { get; private set; }
        public bool IsDirectory { get; private set; }
        public bool IsReadOnly { get; private set; }
        public List<WorkspaceEntry> Children { get; private set; }

        public WorkspaceEntry(string name, string relativePath, string fullPath, bool isDirectory)
            : this(name, relativePath, fullPath, isDirectory, false)
        {
        }

        public WorkspaceEntry(string name, string relativePath, string fullPath, bool isDirectory, bool isReadOnly)
        {
            Name = name;
            RelativePath = relativePath;
            FullPath = fullPath;
            IsDirectory = isDirectory;
            IsReadOnly = isReadOnly;
            Children = new List<WorkspaceEntry>();
        }
    }

    // Non-invasive in-process adapter over ERA M1 compiler, .erab loader/disassembler, and EVM.
    public static class EraWorkspaceService
    {
        public static AnalyzeResult Analyze(string filePath, string sourceText)
        {
            string safePath = string.IsNullOrEmpty(filePath) ? "<untitled.era>" : filePath;
            string safeSource = sourceText ?? string.Empty;
            var result = new AnalyzeResult();

            try
            {
                var lexer = new Lexer(safePath, safeSource);
                List<Token> tokens = lexer.Tokenize();
                result.TokenCount = tokens.Count;

                ProgramNode ast = ModuleLoader.LoadSource(safeSource, safePath);
                ExtractSymbols(ast, result.Symbols);

                ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
                List<Diagnostic> filteredDiags = GuardianAnalyzer.ApplySuppressions(resolved.Diagnostics, safePath, safeSource);
                bool hasError = false;
                for (int d = 0; d < filteredDiags.Count; d++)
                {
                    Diagnostic diag = filteredDiags[d];
                    if (diag == null) continue;
                    bool isWarn = diag.Severity == DiagnosticSeverity.Warning;
                    if (!isWarn) hasError = true;
                    string msg = string.IsNullOrEmpty(diag.Hint) ? diag.Message : (diag.Message + " Hint: " + diag.Hint);
                    result.Diagnostics.Add(new UdeDiagnostic(
                        diag.Phase,
                        msg,
                        diag.Span.File,
                        diag.Span.Line,
                        diag.Span.Column,
                        1,
                        isWarn,
                        diag.Code,
                        diag.Hint));
                }
                if (hasError)
                {
                    result.Success = false;
                    return result;
                }

                ErabModule module = BytecodeEmitter.Emit(resolved);
                ErabValidator.Validate(module);

                result.Module = module;
                result.Disassembly = ErabDisassembler.Disassemble(module);
                result.Success = true;
                return result;
            }
            catch (LexerException ex)
            {
                result.Diagnostics.Add(new UdeDiagnostic("lexical", ex.Message, ex.Span.File, ex.Span.Line, ex.Span.Column, 1));
            }
            catch (ParseException ex)
            {
                result.Diagnostics.Add(new UdeDiagnostic("syntax", ex.Message, ex.Span.File, ex.Span.Line, ex.Span.Column, 1));
            }
            catch (SemanticException ex)
            {
                result.Diagnostics.Add(new UdeDiagnostic("semantic", ex.Message, ex.Span.File, ex.Span.Line, ex.Span.Column, 1));
            }
            catch (ErabLoadException ex)
            {
                result.Diagnostics.Add(new UdeDiagnostic("codegen", ex.Message, safePath, 1, 1, 1));
            }

            result.Success = false;
            return result;
        }

        public static RunResult CompileAndWrite(string filePath, string sourceText, string outputErabPath)
        {
            var sw = Stopwatch.StartNew();
            AnalyzeResult analyzed = Analyze(filePath, sourceText);
            var run = InitRunResult(analyzed);
            WriteErabInternal(analyzed, outputErabPath, run);
            sw.Stop();
            run.ElapsedMs = sw.ElapsedMilliseconds;
            return run;
        }

        public static RunResult CompileAndRun(string filePath, string sourceText, string outputErabPath)
        {
            var sw = Stopwatch.StartNew();
            AnalyzeResult analyzed = Analyze(filePath, sourceText);
            var run = InitRunResult(analyzed);
            if (!WriteErabInternal(analyzed, outputErabPath, run) || analyzed.Module == null)
            {
                sw.Stop();
                run.ElapsedMs = sw.ElapsedMilliseconds;
                return run;
            }

            var stdout = new StringWriter(CultureInfo.InvariantCulture);
            try
            {
                ErabValidator.Validate(analyzed.Module);
                var vm = new VirtualMachine(analyzed.Module, stdout);
                vm.Execute();
                sw.Stop();

                run.Stdout = stdout.ToString();
                run.ElapsedMs = sw.ElapsedMilliseconds;
                run.Success = true;
                run.ExitCode = 0;
                return run;
            }
            catch (ErabLoadException ex)
            {
                sw.Stop();
                run.Stdout = stdout.ToString();
                run.ElapsedMs = sw.ElapsedMilliseconds;
                run.Success = false;
                run.ExitCode = 1;
                run.ErrorText = "era: load error: " + ex.Message;
                return run;
            }
            catch (VmRuntimeException ex)
            {
                sw.Stop();
                run.Stdout = stdout.ToString();
                run.ElapsedMs = sw.ElapsedMilliseconds;
                run.Success = false;
                run.ExitCode = 1;
                run.ErrorText = "era: runtime error: " + ex.Message;
                return run;
            }
        }

        private static RunResult InitRunResult(AnalyzeResult analyzed)
        {
            var run = new RunResult();
            run.Symbols.AddRange(analyzed.Symbols);
            run.Diagnostics.AddRange(analyzed.Diagnostics);
            run.Disassembly = analyzed.Disassembly;
            return run;
        }

        private static bool WriteErabInternal(AnalyzeResult analyzed, string outputErabPath, RunResult run)
        {
            if (!analyzed.Success)
            {
                TryDeleteFile(outputErabPath);
                run.Success = false;
                run.ExitCode = 1;
                run.ErrorText = FormatDiagnosticsText(analyzed.Diagnostics);
                return false;
            }

            try
            {
                byte[] bytes = ErabWriter.Serialize(analyzed.Module);
                if (!string.IsNullOrEmpty(outputErabPath))
                {
                    string parent = Path.GetDirectoryName(outputErabPath);
                    if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }
                    File.WriteAllBytes(outputErabPath, bytes);
                    run.OutputErabPath = outputErabPath;
                }

                run.BytecodeSize = bytes.Length;
                run.Success = true;
                run.ExitCode = 0;
                return true;
            }
            catch (Exception ex)
            {
                run.Success = false;
                run.ExitCode = 2;
                run.ErrorText = "erac: io error: " + ex.Message;
                return false;
            }
        }

        public static WorkspaceEntry ScanWorkspace(string rootDirectory)
        {
            if (string.IsNullOrEmpty(rootDirectory) || !Directory.Exists(rootDirectory))
            {
                throw new DirectoryNotFoundException("Workspace directory not found: " + (rootDirectory ?? string.Empty));
            }

            string fullRoot = Path.GetFullPath(rootDirectory);
            string rootName = new DirectoryInfo(fullRoot).Name;
            var rootNode = new WorkspaceEntry(rootName, string.Empty, fullRoot, true);
            PopulateDirectory(fullRoot, fullRoot, rootNode);
            return rootNode;
        }

        public static string ResolveSafeChildPath(string rootDirectory, string relativeOrFullPath)
        {
            string fullRoot = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string candidate = Path.IsPathRooted(relativeOrFullPath)
                ? Path.GetFullPath(relativeOrFullPath)
                : Path.GetFullPath(Path.Combine(fullRoot, relativeOrFullPath));

            string prefix = fullRoot + Path.DirectorySeparatorChar;
            if (!string.Equals(candidate, fullRoot, StringComparison.OrdinalIgnoreCase) &&
                !candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Path escapes workspace root.");
            }
            return candidate;
        }

        private static void PopulateDirectory(string fullRoot, string currentDir, WorkspaceEntry parent)
        {
            string[] dirs = Directory.GetDirectories(currentDir);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < dirs.Length; i++)
            {
                string dirPath = dirs[i];
                string name = Path.GetFileName(dirPath);
                if (ShouldSkipDirectory(name))
                {
                    continue;
                }
                if (string.Equals(currentDir, fullRoot, StringComparison.OrdinalIgnoreCase) && IsLibraryRootDirectory(name))
                {
                    continue;
                }

                string rel = MakeRelativePath(fullRoot, dirPath);
                var dirNode = new WorkspaceEntry(name, rel, dirPath, true);
                PopulateDirectory(fullRoot, dirPath, dirNode);
                if (dirNode.Children.Count > 0)
                {
                    parent.Children.Add(dirNode);
                }
            }

            string[] files = Directory.GetFiles(currentDir);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < files.Length; i++)
            {
                string filePath = files[i];
                string ext = Path.GetExtension(filePath);
                if (!string.Equals(ext, ".era", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(ext, ".erab", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string name = Path.GetFileName(filePath);
                string rel = MakeRelativePath(fullRoot, filePath);
                parent.Children.Add(new WorkspaceEntry(name, rel, filePath, false));
            }
        }

        // The ERA toolchain ships its libraries next to the sources: edk/ (EDK modules),
        // stdlib/ (standard library) and nebulae/ (packages). Developers read them but do not
        // edit them, so the workspace view leaves these top-level folders out. The UDE shows
        // the EDK modules read-only in their own side panel instead.
        public static bool IsLibraryRootDirectory(string name)
        {
            return string.Equals(name, "edk", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "stdlib", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "nebulae", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ShouldSkipDirectory(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return true;
            }
            if (name[0] == '.')
            {
                return true;
            }
            return string.Equals(name, "node_modules", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase);
        }

        private static string MakeRelativePath(string root, string target)
        {
            string normRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (target.Length <= normRoot.Length)
            {
                return string.Empty;
            }
            return target.Substring(normRoot.Length + 1).Replace('\\', '/');
        }

        private static void ExtractSymbols(ProgramNode ast, List<FunctionSymbolInfo> target)
        {
            if (ast == null || target == null)
            {
                return;
            }

            for (int i = 0; i < ast.Functions.Count; i++)
            {
                FunctionDeclNode fn = ast.Functions[i];
                string sig = BuildSignature(fn.Name, fn);
                target.Add(new FunctionSymbolInfo(fn.Name, sig, fn.ReturnTypeName, fn.Span.Line, fn.Span.Column));
            }

            for (int t = 0; t < ast.Types.Count; t++)
            {
                TypeDeclNode td = ast.Types[t];
                for (int m = 0; m < td.Methods.Count; m++)
                {
                    FunctionDeclNode method = td.Methods[m];
                    string qualified = td.Name + "." + method.Name;
                    string sig = BuildSignature(qualified, method);
                    target.Add(new FunctionSymbolInfo(qualified, sig, method.ReturnTypeName, method.Span.Line, method.Span.Column));
                }
            }
        }

        private static string BuildSignature(string displayName, FunctionDeclNode fn)
        {
            var parts = new string[fn.Params.Count];
            for (int i = 0; i < fn.Params.Count; i++)
            {
                ParamDecl p = fn.Params[i];
                parts[i] = p.HasExplicitType ? (p.TypeName + " " + p.Name) : p.Name;
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}({1}) -> {2}",
                displayName,
                string.Join(", ", parts),
                fn.ReturnTypeName);
        }

        private static string FormatDiagnosticsText(List<UdeDiagnostic> diagnostics)
        {
            if (diagnostics == null || diagnostics.Count == 0)
            {
                return string.Empty;
            }
            var lines = new string[diagnostics.Count];
            for (int i = 0; i < diagnostics.Count; i++)
            {
                lines[i] = diagnostics[i].ToString();
            }
            return string.Join(Environment.NewLine, lines);
        }

        public static WorkspaceEntry ScanExternalEdk(string workspaceRoot)
        {
            string edkModulesDir = ModuleLoader.ResolveEdkModulesDirectory(workspaceRoot);
            if (string.IsNullOrEmpty(edkModulesDir) || !Directory.Exists(edkModulesDir))
            {
                return null;
            }

            var externalRoot = new WorkspaceEntry("External Libraries", "<edk>", string.Empty, true, true);
            var sdkNode = new WorkspaceEntry("< ERA EDK 0.3 >", "<edk>/era-0.3.0", edkModulesDir, true, true);
            externalRoot.Children.Add(sdkNode);

            string[] modDirs = Directory.GetDirectories(edkModulesDir);
            Array.Sort(modDirs, StringComparer.OrdinalIgnoreCase);
            for (int d = 0; d < modDirs.Length; d++)
            {
                string dirPath = modDirs[d];
                string modName = Path.GetFileName(dirPath);
                if (ShouldSkipDirectory(modName)) continue;

                var modEntry = new WorkspaceEntry(modName, "edk/" + modName, dirPath, true, true);
                string[] eraFiles = Directory.GetFiles(dirPath, "*.era", SearchOption.TopDirectoryOnly);
                Array.Sort(eraFiles, StringComparer.OrdinalIgnoreCase);
                for (int f = 0; f < eraFiles.Length; f++)
                {
                    string filePath = eraFiles[f];
                    string fileName = Path.GetFileName(filePath);
                    modEntry.Children.Add(new WorkspaceEntry(fileName, "edk/" + modName + "/" + fileName, filePath, false, true));
                }
                if (modEntry.Children.Count > 0)
                {
                    sdkNode.Children.Add(modEntry);
                }
            }

            return externalRoot;
        }

        public static bool ResolveDefinition(
            string documentPath,
            string sourceText,
            int lineZeroBased,
            int characterZeroBased,
            out string targetPath,
            out int targetLineOneBased,
            out int targetColOneBased)
        {
            targetPath = null;
            targetLineOneBased = 1;
            targetColOneBased = 1;

            if (string.IsNullOrEmpty(sourceText) || lineZeroBased < 0)
            {
                return false;
            }

            string[] lines = sourceText.Replace("\r\n", "\n").Split('\n');
            if (lineZeroBased >= lines.Length)
            {
                return false;
            }

            string lineText = lines[lineZeroBased] ?? string.Empty;
            string ident = ExtractIdentifierAt(lineText, characterZeroBased);
            if (string.IsNullOrEmpty(ident))
            {
                return false;
            }

            // 1. Check current document for `type <ident>` or `function <ident>`
            int foundLine;
            int foundCol;
            if (FindDeclarationInLines(lines, ident, out foundLine, out foundCol))
            {
                targetPath = documentPath;
                targetLineOneBased = foundLine;
                targetColOneBased = foundCol;
                return true;
            }

            // 2. Probe EDK modules directory for declaration or module file
            string edkDir = ModuleLoader.ResolveEdkModulesDirectory(documentPath);
            if (!string.IsNullOrEmpty(edkDir) && Directory.Exists(edkDir))
            {
                string[] files = Directory.GetFiles(edkDir, "*.era", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length; i++)
                {
                    string[] modLines = File.ReadAllLines(files[i], System.Text.Encoding.UTF8);
                    if (FindDeclarationInLines(modLines, ident, out foundLine, out foundCol))
                    {
                        targetPath = files[i];
                        targetLineOneBased = foundLine;
                        targetColOneBased = foundCol;
                        return true;
                    }
                }
                for (int i = 0; i < files.Length; i++)
                {
                    string baseName = Path.GetFileNameWithoutExtension(files[i]);
                    if (string.Equals(baseName, ident, StringComparison.OrdinalIgnoreCase))
                    {
                        targetPath = files[i];
                        targetLineOneBased = 1;
                        targetColOneBased = 1;
                        return true;
                    }
                }
            }

            return false;
        }

        private static string ExtractIdentifierAt(string line, int col)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            int idx = Math.Max(0, Math.Min(line.Length - 1, col));
            if (!IsIdentChar(line[idx]) && idx > 0 && IsIdentChar(line[idx - 1]))
            {
                idx--;
            }
            if (!IsIdentChar(line[idx])) return string.Empty;

            int start = idx;
            while (start > 0 && IsIdentChar(line[start - 1])) start--;
            int end = idx;
            while (end + 1 < line.Length && IsIdentChar(line[end + 1])) end++;
            return line.Substring(start, end - start + 1);
        }

        private static bool IsIdentChar(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
        }

        private static bool FindDeclarationInLines(string[] lines, string ident, out int lineOneBased, out int colOneBased)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = (lines[i] ?? string.Empty).TrimStart();
                if (StartsWithDeclKeyword(trimmed, "type ", ident) ||
                    StartsWithDeclKeyword(trimmed, "function ", ident) ||
                    StartsWithDeclKeyword(trimmed, "static function ", ident))
                {
                    lineOneBased = i + 1;
                    int rawIdx = lines[i].IndexOf(ident, StringComparison.Ordinal);
                    colOneBased = rawIdx >= 0 ? (rawIdx + 1) : 1;
                    return true;
                }
            }
            lineOneBased = 1;
            colOneBased = 1;
            return false;
        }

        private static bool StartsWithDeclKeyword(string trimmedLine, string prefix, string ident)
        {
            if (!trimmedLine.StartsWith(prefix, StringComparison.Ordinal)) return false;
            string rest = trimmedLine.Substring(prefix.Length).TrimStart();
            if (!rest.StartsWith(ident, StringComparison.Ordinal)) return false;
            if (rest.Length == ident.Length) return true;
            return !IsIdentChar(rest[ident.Length]);
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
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
    }
}
