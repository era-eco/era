using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;

namespace Era.M1.Compiler.Cli
{
    public static class EracMain
    {
        public const string Version = "0.3.0";

        public static int Main(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                PrintUsage(Console.Error);
                return 2;
            }

            if (args.Length == 1)
            {
                if (string.Equals(args[0], "--version", StringComparison.Ordinal) ||
                    string.Equals(args[0], "-v", StringComparison.Ordinal))
                {
                    Console.WriteLine("erac " + Version);
                    return 0;
                }

                if (string.Equals(args[0], "--help", StringComparison.Ordinal) ||
                    string.Equals(args[0], "-h", StringComparison.Ordinal))
                {
                    PrintHelp(Console.Out);
                    return 0;
                }
            }

            string inputPath = null;
            string outputPath = null;
            bool outputExplicit = false;
            bool strictMode = false;
            bool checkOnly = false;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "-o", StringComparison.Ordinal))
                {
                    if (outputExplicit)
                    {
                        Console.Error.WriteLine("erac: error: duplicate '-o' option");
                        return 2;
                    }
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("erac: error: missing output path after '-o'");
                        return 2;
                    }
                    outputExplicit = true;
                    outputPath = args[++i];
                }
                else if (string.Equals(arg, "--strict", StringComparison.Ordinal))
                {
                    if (strictMode)
                    {
                        Console.Error.WriteLine("erac: error: duplicate '--strict' option");
                        return 2;
                    }
                    strictMode = true;
                }
                else if (string.Equals(arg, "--check", StringComparison.Ordinal))
                {
                    if (checkOnly)
                    {
                        Console.Error.WriteLine("erac: error: duplicate '--check' option");
                        return 2;
                    }
                    checkOnly = true;
                }
                else if (arg != null && arg.Length > 0 && arg[0] == '-')
                {
                    Console.Error.WriteLine("erac: error: unknown option: " + arg);
                    PrintUsage(Console.Error);
                    return 2;
                }
                else
                {
                    if (inputPath != null)
                    {
                        Console.Error.WriteLine("erac: error: unexpected argument: " + arg);
                        PrintUsage(Console.Error);
                        return 2;
                    }
                    inputPath = arg;
                }
            }

            if (checkOnly && outputExplicit)
            {
                Console.Error.WriteLine("erac: error: cannot combine '--check' with '-o'");
                PrintUsage(Console.Error);
                return 2;
            }

            if (string.IsNullOrEmpty(inputPath))
            {
                Console.Error.WriteLine("erac: error: missing input file");
                PrintUsage(Console.Error);
                return 2;
            }

            if (!File.Exists(inputPath))
            {
                Console.Error.WriteLine("erac: error: input file not found: " + inputPath);
                return 2;
            }

            if (!checkOnly)
            {
                if (!outputExplicit)
                {
                    try
                    {
                        outputPath = Path.ChangeExtension(inputPath, ".erab");
                    }
                    catch (ArgumentException ex)
                    {
                        Console.Error.WriteLine("erac: error: invalid input path: " + ex.Message);
                        return 2;
                    }
                }

                if (string.IsNullOrEmpty(outputPath) || outputPath.Trim().Length == 0)
                {
                    Console.Error.WriteLine("erac: error: invalid output path");
                    return 2;
                }

                try
                {
                    Path.GetFullPath(outputPath);
                }
                catch (Exception ex)
                {
                    if (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                    {
                        Console.Error.WriteLine("erac: error: invalid output path: " + ex.Message);
                        return 2;
                    }
                    throw;
                }

                if (Directory.Exists(outputPath))
                {
                    Console.Error.WriteLine("erac: error: output path is a directory: " + outputPath);
                    return 2;
                }

                try
                {
                    string parentDir = Path.GetDirectoryName(outputPath);
                    if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                    {
                        Directory.CreateDirectory(parentDir);
                    }
                }
                catch (Exception ex)
                {
                    if (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                    {
                        Console.Error.WriteLine("erac: error: cannot create output directory: " + ex.Message);
                        return 2;
                    }
                    throw;
                }
            }

            string source;
            try
            {
                source = File.ReadAllText(inputPath, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                if (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
                {
                    Console.Error.WriteLine("erac: error: cannot read input file: " + ex.Message);
                    return 2;
                }
                throw;
            }

            var lineCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

            try
            {
                ProgramNode ast = ModuleLoader.LoadSource(source, inputPath);

                ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
                List<Diagnostic> filteredDiags = GuardianAnalyzer.ApplySuppressions(resolved.Diagnostics, inputPath, source);
                if (EmitDiagnostics(filteredDiags, inputPath, source, strictMode, lineCache))
                {
                    if (!checkOnly)
                    {
                        TryDeleteStaleOutput(outputPath);
                    }
                    return 1;
                }

                ErabModule module = BytecodeEmitter.Emit(resolved);
                if (checkOnly)
                {
                    return 0;
                }

                byte[] bytes = ErabWriter.Serialize(module);
                WriteOutputBytes(outputPath, bytes);
                return 0;
            }
            catch (LexerException ex)
            {
                Console.Error.WriteLine(new Diagnostic("lexical", ex.Message, ex.Span).ToString());
                if (!checkOnly)
                {
                    TryDeleteStaleOutput(outputPath);
                }
                return 1;
            }
            catch (ParseException ex)
            {
                Console.Error.WriteLine(new Diagnostic("syntax", ex.Message, ex.Span).ToString());
                if (!checkOnly)
                {
                    TryDeleteStaleOutput(outputPath);
                }
                return 1;
            }
            catch (SemanticException ex)
            {
                EmitDiagnostics(ex.Diagnostics, inputPath, source, strictMode, lineCache);
                if (!checkOnly)
                {
                    TryDeleteStaleOutput(outputPath);
                }
                return 1;
            }
            catch (ErabLoadException ex)
            {
                Console.Error.WriteLine(string.Format("{0}:1:1: codegen error: {1}", inputPath, ex.Message));
                if (!checkOnly)
                {
                    TryDeleteStaleOutput(outputPath);
                }
                return 1;
            }
            catch (Exception ex)
            {
                if (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                {
                    Console.Error.WriteLine("erac: error: cannot write output file: " + ex.Message);
                    return 2;
                }
                throw;
            }
        }

        private static bool EmitDiagnostics(
            List<Diagnostic> diagnostics,
            string inputPath,
            string source,
            bool strictMode,
            Dictionary<string, string[]> lineCache)
        {
            if (diagnostics == null || diagnostics.Count == 0)
            {
                return false;
            }

            bool hasError = false;
            for (int i = 0; i < diagnostics.Count; i++)
            {
                Diagnostic diag = diagnostics[i];
                if (diag == null)
                {
                    continue;
                }

                DiagnosticSeverity effective = (strictMode && diag.Severity == DiagnosticSeverity.Warning)
                    ? DiagnosticSeverity.Error
                    : diag.Severity;
                if (effective == DiagnosticSeverity.Error)
                {
                    hasError = true;
                }

                if (diag.IsGuardian || !string.IsNullOrEmpty(diag.Hint))
                {
                    Console.Error.WriteLine(GuardianFormatter.Format(diag, inputPath, source, effective, lineCache));
                }
                else
                {
                    Console.Error.WriteLine(diag.ToString());
                }
            }

            return hasError;
        }

        private static void WriteOutputBytes(string outputPath, byte[] bytes)
        {
            File.WriteAllBytes(outputPath, bytes);
        }

        private static void TryDeleteStaleOutput(string outputPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(outputPath) && File.Exists(outputPath))
                {
                    File.Delete(outputPath);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static void PrintUsage(TextWriter writer)
        {
            writer.WriteLine("Usage: erac [--check] [--strict] <file> [-o <out.erab>]");
        }

        private static void PrintHelp(TextWriter writer)
        {
            writer.WriteLine("ERA Compiler (erac) " + Version);
            writer.WriteLine();
            writer.WriteLine("Usage:");
            writer.WriteLine("  erac [--check] [--strict] <file.era> [-o <out.erab>]");
            writer.WriteLine("  erac --version | -v");
            writer.WriteLine("  erac --help | -h");
            writer.WriteLine();
            writer.WriteLine("Options:");
            writer.WriteLine("  -o <out.erab>   Write compiled bytecode to <out.erab>");
            writer.WriteLine("  --check         Check the file without writing bytecode output");
            writer.WriteLine("  --strict        Treat warnings as errors");
            writer.WriteLine("  -v, --version   Print compiler version and exit");
            writer.WriteLine("  -h, --help      Show this help message and exit");
        }
    }
}
