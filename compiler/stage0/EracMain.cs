using System;
using System.IO;

namespace Era.Stage0
{
    public static class EracMain
    {
        public static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine("Usage: erac0 <source.era | project_dir> [-o <output.ern>] [--stdlib <dir>] [--dump]");
                return 2;
            }

            string inputPath = null;
            string outputPath = null;
            string stdlibPath = null;
            bool dump = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "-o" && i + 1 < args.Length) { outputPath = args[++i]; }
                else if (a == "--stdlib" && i + 1 < args.Length) { stdlibPath = args[++i]; }
                else if (a == "--dump") { dump = true; }
                else if (inputPath == null) { inputPath = a; }
                else
                {
                    Console.Error.WriteLine("Unexpected argument: " + a);
                    return 2;
                }
            }

            if (string.IsNullOrEmpty(inputPath))
            {
                Console.Error.WriteLine("Missing input source or directory.");
                return 2;
            }

            if (string.IsNullOrEmpty(stdlibPath))
            {
                stdlibPath = FindStdlibRoot(inputPath);
            }

            if (string.IsNullOrEmpty(outputPath))
            {
                string fullIn = Path.GetFullPath(inputPath);
                string baseName = Directory.Exists(fullIn)
                    ? new DirectoryInfo(fullIn).Name
                    : Path.GetFileNameWithoutExtension(fullIn);
                outputPath = Path.Combine(Environment.CurrentDirectory, baseName + ".ern");
            }

            try
            {
                ProjectAst project = ProjectLoader.Load(inputPath, stdlibPath);
                TypeInferrerCompiler compiler = new TypeInferrerCompiler(project);
                ErnModule module = compiler.Compile();
                module.WriteToFile(outputPath);
                if (dump) Console.Write(module.DumpSummary());
                return 0;
            }
            catch (CompilerException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERA compiler error: " + ex.Message);
                return 1;
            }
        }

        private static string FindStdlibRoot(string inputPath)
        {
            string cur = Path.GetFullPath(inputPath);
            if (File.Exists(cur)) cur = Path.GetDirectoryName(cur);
            while (!string.IsNullOrEmpty(cur))
            {
                string candidate = Path.Combine(cur, "stdlib");
                if (Directory.Exists(candidate)) return candidate;
                DirectoryInfo parent = Directory.GetParent(cur);
                cur = parent != null ? parent.FullName : null;
            }
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string p1 = Path.GetFullPath(Path.Combine(exeDir, "..\\..\\stdlib"));
            if (Directory.Exists(p1)) return p1;
            string p2 = Path.GetFullPath(Path.Combine(exeDir, "..\\stdlib"));
            if (Directory.Exists(p2)) return p2;
            return Path.Combine(Environment.CurrentDirectory, "stdlib");
        }
    }
}
