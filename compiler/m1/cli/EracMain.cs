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
        public static int Main(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                PrintUsage();
                return 2;
            }

            string inputPath = null;
            string outputPath = null;
            bool outputExplicit = false;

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
                else if (arg.Length > 0 && arg[0] == '-')
                {
                    Console.Error.WriteLine("erac: error: unknown option: " + arg);
                    PrintUsage();
                    return 2;
                }
                else
                {
                    if (inputPath != null)
                    {
                        Console.Error.WriteLine("erac: error: unexpected argument: " + arg);
                        PrintUsage();
                        return 2;
                    }
                    inputPath = arg;
                }
            }

            if (string.IsNullOrEmpty(inputPath))
            {
                Console.Error.WriteLine("erac: error: missing input file");
                PrintUsage();
                return 2;
            }

            if (!File.Exists(inputPath))
            {
                Console.Error.WriteLine("erac: error: input file not found: " + inputPath);
                return 2;
            }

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

            try
            {
                ProgramNode ast = ModuleLoader.LoadSource(source, inputPath);

                ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
                ErabModule module = BytecodeEmitter.Emit(resolved);

                byte[] bytes = ErabWriter.Serialize(module);
                WriteOutputBytes(outputPath, bytes);
                return 0;
            }
            catch (LexerException ex)
            {
                Console.Error.WriteLine(new Diagnostic("lexical", ex.Message, ex.Span).ToString());
                TryDeleteStaleOutput(outputPath);
                return 1;
            }
            catch (ParseException ex)
            {
                Console.Error.WriteLine(new Diagnostic("syntax", ex.Message, ex.Span).ToString());
                TryDeleteStaleOutput(outputPath);
                return 1;
            }
            catch (SemanticException ex)
            {
                Console.Error.WriteLine(ex.Diagnostic.ToString());
                TryDeleteStaleOutput(outputPath);
                return 1;
            }
            catch (ErabLoadException ex)
            {
                Console.Error.WriteLine(string.Format("{0}:1:1: codegen error: {1}", inputPath, ex.Message));
                TryDeleteStaleOutput(outputPath);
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

        private static void PrintUsage()
        {
            Console.Error.WriteLine("Usage: erac <file> [-o <out.erab>]");
        }
    }
}
