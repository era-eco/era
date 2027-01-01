using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Era.M1.Bytecode;
using Era.M1.Loader;

namespace Era.M1.Vm
{
    public static class EraMain
    {
        public const string Version = "0.3.0";
        private const string UsageText = "Usage: era [--profile] [--max-steps <N>] <file>";
        private const string BuildUsageText = "Usage: era build <file.era> [-o <out.erab>]";
        private const string RunUsageText = "Usage: era run [--profile] [--max-steps <N>] <file.era|file.erab>";

        private sealed class CompilerCandidate
        {
            public readonly string FileName;
            public readonly string[] PrefixArgs;
            public readonly bool ViaComSpec;

            public CompilerCandidate(string fileName, string[] prefixArgs, bool viaComSpec)
            {
                FileName = fileName;
                PrefixArgs = prefixArgs ?? new string[0];
                ViaComSpec = viaComSpec;
            }
        }

        public static int Main(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                Console.Error.WriteLine(UsageText);
                return 2;
            }

            if (args.Length == 1)
            {
                if (string.Equals(args[0], "--version", StringComparison.Ordinal) ||
                    string.Equals(args[0], "-v", StringComparison.Ordinal))
                {
                    Console.WriteLine("era " + Version);
                    return 0;
                }

                if (string.Equals(args[0], "--help", StringComparison.Ordinal) ||
                    string.Equals(args[0], "-h", StringComparison.Ordinal))
                {
                    PrintHelp(Console.Out);
                    return 0;
                }
            }

            if (string.Equals(args[0], "build", StringComparison.Ordinal))
            {
                return HandleBuild(args);
            }

            if (string.Equals(args[0], "check", StringComparison.Ordinal))
            {
                return HandleCheck(args, false);
            }

            if (string.Equals(args[0], "watch", StringComparison.Ordinal))
            {
                return HandleCheck(args, true);
            }

            if (string.Equals(args[0], "run", StringComparison.Ordinal))
            {
                return HandleRun(args, 1, true);
            }

            if (string.Equals(args[0], "serve", StringComparison.Ordinal))
            {
                return HandleServe(args);
            }

            if (string.Equals(args[0], "forge", StringComparison.Ordinal))
            {
                return EraForgeCli.Run(args, Console.Out, Console.Error, Environment.CurrentDirectory);
            }

            if (string.Equals(args[0], "sdk", StringComparison.Ordinal) ||
                string.Equals(args[0], "modules", StringComparison.Ordinal))
            {
                return HandleSdkCommand(args);
            }

            if (string.Equals(args[0], "load", StringComparison.Ordinal) ||
                string.Equals(args[0], "unload", StringComparison.Ordinal) ||
                string.Equals(args[0], "cosmos", StringComparison.Ordinal) ||
                string.Equals(args[0], "space", StringComparison.Ordinal))
            {
                return CosmosCli.Run(args, Console.Out, Console.Error, Environment.CurrentDirectory);
            }

            return HandleRun(args, 0, false);
        }

        private static int HandleBuild(string[] args)
        {
            if (args.Length == 1)
            {
                Console.Error.WriteLine("era build: error: missing input file");
                Console.Error.WriteLine(BuildUsageText);
                return 2;
            }

            if (args.Length == 2 &&
                (string.Equals(args[1], "--help", StringComparison.Ordinal) ||
                 string.Equals(args[1], "-h", StringComparison.Ordinal)))
            {
                PrintHelp(Console.Out);
                return 0;
            }

            string inputPath = null;
            string outputPath = null;
            bool outputExplicit = false;

            for (int i = 1; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "-o", StringComparison.Ordinal))
                {
                    if (outputExplicit)
                    {
                        Console.Error.WriteLine("era build: error: duplicate '-o' option");
                        Console.Error.WriteLine(BuildUsageText);
                        return 2;
                    }
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("era build: error: missing output path after '-o'");
                        Console.Error.WriteLine(BuildUsageText);
                        return 2;
                    }
                    outputExplicit = true;
                    outputPath = args[++i];
                }
                else if (arg != null && arg.Length > 0 && arg[0] == '-')
                {
                    Console.Error.WriteLine("era build: unknown option: " + arg);
                    Console.Error.WriteLine(BuildUsageText);
                    return 2;
                }
                else if (string.IsNullOrEmpty(arg))
                {
                    Console.Error.WriteLine("era build: error: empty argument");
                    Console.Error.WriteLine(BuildUsageText);
                    return 2;
                }
                else if (inputPath != null)
                {
                    Console.Error.WriteLine("era build: error: unexpected argument: " + arg);
                    Console.Error.WriteLine(BuildUsageText);
                    return 2;
                }
                else
                {
                    inputPath = arg;
                }
            }

            if (string.IsNullOrEmpty(inputPath))
            {
                Console.Error.WriteLine("era build: error: missing input file");
                Console.Error.WriteLine(BuildUsageText);
                return 2;
            }

            if (!File.Exists(inputPath))
            {
                Console.Error.WriteLine("era build: error: input file not found: " + inputPath);
                return 2;
            }

            string[] compilerArgs = outputExplicit
                ? new string[] { inputPath, "-o", outputPath }
                : new string[] { inputPath };

            return InvokeCompiler(compilerArgs);
        }

        private static int HandleCheck(string[] args, bool watchMode)
        {
            string cmdName = watchMode ? "era watch" : "era check";
            string usage = watchMode
                ? "Usage: era watch [--strict] [--once] <file.era>"
                : "Usage: era check [--strict] <file.era>";

            if (args.Length == 1)
            {
                Console.Error.WriteLine(cmdName + ": error: missing input file");
                Console.Error.WriteLine(usage);
                return 2;
            }

            string inputPath = null;
            bool strict = false;
            bool once = false;

            for (int i = 1; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--help", StringComparison.Ordinal) ||
                    string.Equals(arg, "-h", StringComparison.Ordinal))
                {
                    PrintHelp(Console.Out);
                    return 0;
                }
                if (string.Equals(arg, "--strict", StringComparison.Ordinal))
                {
                    strict = true;
                }
                else if (watchMode && string.Equals(arg, "--once", StringComparison.Ordinal))
                {
                    once = true;
                }
                else if (arg != null && arg.Length > 0 && arg[0] == '-')
                {
                    Console.Error.WriteLine(cmdName + ": unknown option: " + arg);
                    Console.Error.WriteLine(usage);
                    return 2;
                }
                else if (inputPath != null)
                {
                    Console.Error.WriteLine(cmdName + ": error: unexpected argument: " + arg);
                    Console.Error.WriteLine(usage);
                    return 2;
                }
                else
                {
                    inputPath = arg;
                }
            }

            if (string.IsNullOrEmpty(inputPath))
            {
                Console.Error.WriteLine(cmdName + ": error: missing input file");
                Console.Error.WriteLine(usage);
                return 2;
            }

            if (!File.Exists(inputPath))
            {
                Console.Error.WriteLine(cmdName + ": error: input file not found: " + inputPath);
                return 2;
            }

            string[] compilerArgs = strict
                ? new string[] { "--check", "--strict", inputPath }
                : new string[] { "--check", inputPath };

            int exitCode = InvokeCompiler(compilerArgs);
            if (!watchMode || once)
            {
                return exitCode;
            }

            Console.Error.WriteLine(string.Format("[era watch] Watching '{0}' (press Ctrl+C to stop)...", inputPath));
            DateTime lastWrite = File.GetLastWriteTimeUtc(inputPath);
            long lastLength = new FileInfo(inputPath).Length;

            while (true)
            {
                Thread.Sleep(350);
                try
                {
                    if (!File.Exists(inputPath))
                    {
                        continue;
                    }
                    DateTime currentWrite = File.GetLastWriteTimeUtc(inputPath);
                    long currentLength = new FileInfo(inputPath).Length;
                    if (currentWrite != lastWrite || currentLength != lastLength)
                    {
                        lastWrite = currentWrite;
                        lastLength = currentLength;
                        Console.Error.WriteLine(string.Format("[era watch] {0:HH:mm:ss} Checking '{1}'...", DateTime.Now, inputPath));
                        int code = InvokeCompiler(compilerArgs);
                        Console.Error.WriteLine(code == 0 ? "[era watch] OK" : "[era watch] Issues found.");
                    }
                }
                catch (IOException)
                {
                    // File may still be mid-save by editor; retry on next poll.
                }
            }
        }

        private static int HandleServe(string[] args)
        {
            const string serveUsage = "Usage: era serve [--host <ip>] [--port <port>] [--handler <name>] [--init <name>] [--max-body-bytes <N>] [--timeout-ms <N>] [--frozen] [--no-experimental] <file.era|file.erab>";
            if (args.Length == 1)
            {
                Console.Error.WriteLine("era serve: error: missing input file");
                Console.Error.WriteLine(serveUsage);
                return 2;
            }
            if (args.Length == 2 &&
                (string.Equals(args[1], "--help", StringComparison.Ordinal) ||
                 string.Equals(args[1], "-h", StringComparison.Ordinal)))
            {
                Console.Out.WriteLine(serveUsage);
                return 0;
            }

            EraHttpServerOptions options = new EraHttpServerOptions();
            string envHost = Environment.GetEnvironmentVariable("HOST");
            if (!string.IsNullOrEmpty(envHost)) options.Host = envHost.Trim();
            string envPort = Environment.GetEnvironmentVariable("PORT");
            int parsedEnvPort;
            if (!string.IsNullOrEmpty(envPort) &&
                int.TryParse(envPort.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out parsedEnvPort) &&
                parsedEnvPort >= 0 && parsedEnvPort <= 65535)
            {
                options.Port = parsedEnvPort;
            }

            bool frozen = false;
            bool noExperimental = false;
            string inputPath = null;

            for (int i = 1; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--host", StringComparison.Ordinal) && i + 1 < args.Length)
                {
                    options.Host = args[++i];
                }
                else if (string.Equals(arg, "--port", StringComparison.Ordinal) && i + 1 < args.Length)
                {
                    int p;
                    if (!int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out p) || p < 0 || p > 65535)
                    {
                        Console.Error.WriteLine("era serve: invalid --port value");
                        return 2;
                    }
                    options.Port = p;
                }
                else if (string.Equals(arg, "--handler", StringComparison.Ordinal) && i + 1 < args.Length)
                {
                    options.HandlerName = args[++i];
                }
                else if (string.Equals(arg, "--init", StringComparison.Ordinal) && i + 1 < args.Length)
                {
                    options.InitName = args[++i];
                }
                else if (string.Equals(arg, "--max-body-bytes", StringComparison.Ordinal) && i + 1 < args.Length)
                {
                    int b;
                    if (!int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out b) || b <= 0)
                    {
                        Console.Error.WriteLine("era serve: invalid --max-body-bytes value");
                        return 2;
                    }
                    options.MaxBodyBytes = b;
                }
                else if (string.Equals(arg, "--timeout-ms", StringComparison.Ordinal) && i + 1 < args.Length)
                {
                    int t;
                    if (!int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out t) || t <= 0)
                    {
                        Console.Error.WriteLine("era serve: invalid --timeout-ms value");
                        return 2;
                    }
                    options.TimeoutMs = t;
                }
                else if (string.Equals(arg, "--frozen", StringComparison.Ordinal))
                {
                    frozen = true;
                }
                else if (string.Equals(arg, "--no-experimental", StringComparison.Ordinal))
                {
                    noExperimental = true;
                }
                else if (arg != null && arg.Length > 0 && arg[0] == '-')
                {
                    Console.Error.WriteLine("era serve: unknown option or missing value: " + arg);
                    Console.Error.WriteLine(serveUsage);
                    return 2;
                }
                else if (inputPath == null)
                {
                    inputPath = arg;
                }
                else
                {
                    Console.Error.WriteLine("era serve: unexpected argument: " + arg);
                    return 2;
                }
            }

            if (string.IsNullOrEmpty(inputPath))
            {
                Console.Error.WriteLine("era serve: error: missing input file");
                return 2;
            }

            string resolvedPath;
            bool isSource;
            if (!TryResolveInputPath(inputPath, true, out resolvedPath, out isSource))
            {
                Console.Error.WriteLine("era serve: error: file not found: " + inputPath);
                return 2;
            }

            string bytecodePath = resolvedPath;
            string tempErab = null;
            try
            {
                if (isSource)
                {
                    tempErab = Path.Combine(Path.GetTempPath(), "era_serve_" + Guid.NewGuid().ToString("N") + ".erab");
                    int compileExit = InvokeCompiler(new string[] { resolvedPath, "-o", tempErab });
                    if (compileExit != 0)
                    {
                        return compileExit;
                    }
                    bytecodePath = tempErab;
                }

                ErabModule module = ErabReader.Read(bytecodePath);
                ErabValidator.Validate(module);
                CosmosRuntimePolicy cosmosPolicy = BuildCosmosPolicy(resolvedPath, frozen, noExperimental, null);
                VirtualMachine vm = new VirtualMachine(
                    module,
                    Console.Out,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps,
                    Era.M1.Gc.GcHeap.DefaultCollectionThreshold,
                    new DefaultVmHost(),
                    cosmosPolicy);
                vm.SourceSearchDirectory = GetDirectoryOrNull(resolvedPath);

                using (EraHttpServer server = new EraHttpServer(vm, options, Console.Out, Console.Error))
                {
                    ConsoleCancelEventHandler cancelHandler = delegate(object sender, ConsoleCancelEventArgs e)
                    {
                        e.Cancel = true;
                        server.Stop();
                    };
                    EventHandler exitHandler = delegate(object sender, EventArgs e)
                    {
                        server.Stop();
                    };
                    Console.CancelKeyPress += cancelHandler;
                    AppDomain.CurrentDomain.ProcessExit += exitHandler;
                    try
                    {
                        server.Start();
                        server.RunLoop();
                    }
                    finally
                    {
                        Console.CancelKeyPress -= cancelHandler;
                        AppDomain.CurrentDomain.ProcessExit -= exitHandler;
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("era serve: error: " + ex.Message);
                return 1;
            }
            finally
            {
                if (tempErab != null)
                {
                    TryDeleteFile(tempErab);
                }
            }
        }

        private static int HandleRun(string[] args, int startIndex, bool isRunSubcommand)
        {
            using (CosmosDeprecation.BeginScope(Console.Error))
            {
                return HandleRunCore(args, startIndex, isRunSubcommand);
            }
        }

        private static int HandleRunCore(string[] args, int startIndex, bool isRunSubcommand)
        {
            string usage = isRunSubcommand ? RunUsageText : UsageText;

            if (isRunSubcommand && args.Length == startIndex + 1 &&
                (string.Equals(args[startIndex], "--help", StringComparison.Ordinal) ||
                 string.Equals(args[startIndex], "-h", StringComparison.Ordinal)))
            {
                PrintHelp(Console.Out);
                return 0;
            }

            if (args.Length <= startIndex)
            {
                Console.Error.WriteLine("era: error: missing input file");
                Console.Error.WriteLine(usage);
                return 2;
            }

            bool enableProfile = false;
            bool hasMaxSteps = false;
            long maxSteps = VirtualMachine.DefaultMaxExecutionSteps;
            bool frozen = false;
            bool noExperimental = false;
            bool hasAllowNebulae = false;
            HashSet<string> allowedNebulae = null;
            string inputPath = null;

            for (int i = startIndex; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--profile", StringComparison.Ordinal))
                {
                    if (enableProfile)
                    {
                        Console.Error.WriteLine("era: error: duplicate '--profile' option");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    enableProfile = true;
                }
                else if (string.Equals(arg, "--frozen", StringComparison.Ordinal))
                {
                    if (frozen)
                    {
                        Console.Error.WriteLine("era: error: duplicate '--frozen' option");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    frozen = true;
                }
                else if (string.Equals(arg, "--no-experimental", StringComparison.Ordinal))
                {
                    if (noExperimental)
                    {
                        Console.Error.WriteLine("era: error: duplicate '--no-experimental' option");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    noExperimental = true;
                }
                else if (string.Equals(arg, "--allow-nebulae", StringComparison.Ordinal) ||
                         string.Equals(arg, "--allow-nebulas", StringComparison.Ordinal) ||
                         string.Equals(arg, "--allow-spaces", StringComparison.Ordinal))
                {
                    if (string.Equals(arg, "--allow-spaces", StringComparison.Ordinal))
                    {
                        CosmosDeprecation.EmitNote("note: '--allow-spaces' is now '--allow-nebulae'");
                    }
                    if (hasAllowNebulae)
                    {
                        Console.Error.WriteLine("era: error: duplicate '--allow-nebulae' option");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("era: error: missing value after '" + arg + "'");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    string rawAllow = args[++i];
                    HashSet<string> parsedAllow = CosmosRuntimePolicy.ParseAllowList(rawAllow);
                    if (parsedAllow.Count == 0)
                    {
                        Console.Error.WriteLine("era: error: empty '" + arg + "' list");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    hasAllowNebulae = true;
                    allowedNebulae = parsedAllow;
                }
                else if (arg != null &&
                         (arg.StartsWith("--allow-nebulae=", StringComparison.Ordinal) ||
                          arg.StartsWith("--allow-nebulas=", StringComparison.Ordinal) ||
                          arg.StartsWith("--allow-spaces=", StringComparison.Ordinal)))
                {
                    string prefix;
                    if (arg.StartsWith("--allow-spaces=", StringComparison.Ordinal))
                    {
                        prefix = "--allow-spaces=";
                        CosmosDeprecation.EmitNote("note: '--allow-spaces' is now '--allow-nebulae'");
                    }
                    else if (arg.StartsWith("--allow-nebulas=", StringComparison.Ordinal))
                    {
                        prefix = "--allow-nebulas=";
                    }
                    else
                    {
                        prefix = "--allow-nebulae=";
                    }
                    if (hasAllowNebulae)
                    {
                        Console.Error.WriteLine("era: error: duplicate '--allow-nebulae' option");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    string rawAllow = arg.Substring(prefix.Length);
                    HashSet<string> parsedAllow = CosmosRuntimePolicy.ParseAllowList(rawAllow);
                    if (parsedAllow.Count == 0)
                    {
                        Console.Error.WriteLine("era: error: empty '" + prefix.TrimEnd('=') + "' list");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    hasAllowNebulae = true;
                    allowedNebulae = parsedAllow;
                }
                else if (string.Equals(arg, "--max-steps", StringComparison.Ordinal))
                {
                    if (hasMaxSteps)
                    {
                        Console.Error.WriteLine("era: error: duplicate '--max-steps' option");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("era: error: missing value after '--max-steps'");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    string rawSteps = args[++i];
                    long parsedSteps;
                    if (!TryParsePositiveSteps(rawSteps, out parsedSteps))
                    {
                        Console.Error.WriteLine("era: error: invalid '--max-steps' value: " + (rawSteps ?? string.Empty));
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    hasMaxSteps = true;
                    maxSteps = parsedSteps;
                }
                else if (arg != null && arg.StartsWith("--max-steps=", StringComparison.Ordinal))
                {
                    if (hasMaxSteps)
                    {
                        Console.Error.WriteLine("era: error: duplicate '--max-steps' option");
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    string rawSteps = arg.Substring("--max-steps=".Length);
                    long parsedSteps;
                    if (!TryParsePositiveSteps(rawSteps, out parsedSteps))
                    {
                        Console.Error.WriteLine("era: error: invalid '--max-steps' value: " + rawSteps);
                        Console.Error.WriteLine(usage);
                        return 2;
                    }
                    hasMaxSteps = true;
                    maxSteps = parsedSteps;
                }
                else if (arg != null && arg.Length > 0 && arg[0] == '-')
                {
                    Console.Error.WriteLine("era: unknown option: " + arg);
                    Console.Error.WriteLine(usage);
                    return 2;
                }
                else if (string.IsNullOrEmpty(arg))
                {
                    Console.Error.WriteLine("era: error: empty argument");
                    Console.Error.WriteLine(usage);
                    return 2;
                }
                else if (inputPath != null)
                {
                    Console.Error.WriteLine("era: error: unexpected argument: " + arg);
                    Console.Error.WriteLine(usage);
                    return 2;
                }
                else
                {
                    inputPath = arg;
                }
            }

            if (inputPath == null)
            {
                Console.Error.WriteLine("era: error: missing input file");
                Console.Error.WriteLine(usage);
                return 2;
            }

            string resolvedPath;
            bool isSource;
            if (!TryResolveInputPath(inputPath, isRunSubcommand, out resolvedPath, out isSource))
            {
                Console.Error.WriteLine("era: error: file not found: " + inputPath);
                Console.Error.WriteLine(usage);
                return 2;
            }

            CosmosRuntimePolicy cosmosPolicy = BuildCosmosPolicy(resolvedPath, frozen, noExperimental, allowedNebulae);

            if (!isSource)
            {
                return ExecuteBytecodeFile(resolvedPath, enableProfile, maxSteps, cosmosPolicy, GetDirectoryOrNull(resolvedPath));
            }

            string tempErab = Path.Combine(
                Path.GetTempPath(),
                "era_run_" + Guid.NewGuid().ToString("N") + ".erab");

            try
            {
                int compileExit = InvokeCompiler(new string[] { resolvedPath, "-o", tempErab });
                if (compileExit != 0)
                {
                    return compileExit;
                }
                return ExecuteBytecodeFile(tempErab, enableProfile, maxSteps, cosmosPolicy, GetDirectoryOrNull(resolvedPath));
            }
            finally
            {
                TryDeleteFile(tempErab);
            }
        }

        private static string GetDirectoryOrNull(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            try
            {
                return Path.GetDirectoryName(Path.GetFullPath(path));
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
        }

        private static CosmosRuntimePolicy BuildCosmosPolicy(string resolvedPath, bool frozen, bool noExperimental, HashSet<string> allowedNebulae)
        {
            CosmosRuntimePolicy policy = new CosmosRuntimePolicy();
            policy.Frozen = frozen;
            policy.NoExperimental = noExperimental;
            if (allowedNebulae != null)
            {
                policy.AllowedNebulae = allowedNebulae;
            }
            string cwd = Environment.CurrentDirectory;
            if (!string.IsNullOrEmpty(resolvedPath))
            {
                try
                {
                    string fileDir = Path.GetDirectoryName(Path.GetFullPath(resolvedPath));
                    if (CosmosPathResolver.FindProjectRoot(cwd) == null &&
                        !string.IsNullOrEmpty(fileDir) &&
                        CosmosPathResolver.FindProjectRoot(fileDir) != null)
                    {
                        cwd = fileDir;
                    }
                }
                catch (ArgumentException)
                {
                }
                catch (IOException)
                {
                }
            }
            policy.WorkingDirectory = cwd;
            return policy;
        }

        private static bool TryResolveInputPath(string inputPath, bool isRunSubcommand, out string resolvedPath, out bool isSource)
        {
            resolvedPath = null;
            isSource = false;

            if (string.IsNullOrEmpty(inputPath))
            {
                return false;
            }

            if (inputPath.EndsWith(".erab", StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(inputPath))
                {
                    resolvedPath = inputPath;
                    isSource = false;
                    return true;
                }
                return false;
            }

            if (inputPath.EndsWith(".era", StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(inputPath))
                {
                    resolvedPath = inputPath;
                    isSource = true;
                    return true;
                }
                return false;
            }

            if (File.Exists(inputPath))
            {
                resolvedPath = inputPath;
                isSource = isRunSubcommand && !HasErabMagic(inputPath);
                return true;
            }

            string withErab = inputPath + ".erab";
            if (File.Exists(withErab))
            {
                resolvedPath = withErab;
                isSource = false;
                return true;
            }

            string withEra = inputPath + ".era";
            if (File.Exists(withEra))
            {
                resolvedPath = withEra;
                isSource = true;
                return true;
            }

            return false;
        }

        private static bool HasErabMagic(string path)
        {
            try
            {
                using (FileStream fs = File.OpenRead(path))
                {
                    byte[] magic = new byte[4];
                    int read = fs.Read(magic, 0, 4);
                    return read == 4 &&
                           magic[0] == (byte)'E' &&
                           magic[1] == (byte)'R' &&
                           magic[2] == (byte)'A' &&
                           magic[3] == (byte)'B';
                }
            }
            catch
            {
                return false;
            }
        }

        public sealed class NativeNebulaRouteResult
        {
            public bool RouteToNative;
            public bool HasError;
            public string ErrorMessage;
            public List<string> NativeLibSpecs = new List<string>();
        }

        internal static NativeNebulaRouteResult ResolveNativeNebulaRoute(
            ErabModule module,
            CosmosRuntimePolicy policy,
            string platformIdOverride)
        {
            NativeNebulaRouteResult result = new NativeNebulaRouteResult();
            if (module == null)
            {
                return result;
            }

            bool hasNebulaSyscalls = false;
            for (int i = 0; i < module.Instructions.Count; i++)
            {
                Instruction ins = module.Instructions[i];
                if (ins.Op != Opcode.SYSCALL)
                {
                    continue;
                }
                // Compiler services remain in C# under D7.
                if (ins.B >= NativeSyscalls.CompilerCheckSource && ins.B <= NativeSyscalls.CompilerRunFile)
                {
                    return result;
                }
                if (ins.B >= NativeSyscalls.NebulaOpen && ins.B <= NativeSyscalls.NebulaAvailable)
                {
                    hasNebulaSyscalls = true;
                }
            }

            if (!hasNebulaSyscalls)
            {
                // Preserve managed VM policy handling when flags are set and no Nebula syscalls exist.
                if (policy != null &&
                    (policy.Frozen || policy.NoExperimental || (policy.AllowedNebulae != null && policy.AllowedNebulae.Count != 0)))
                {
                    return result;
                }
                result.RouteToNative = true;
                return result;
            }

            string workDir = (policy != null && !string.IsNullOrEmpty(policy.WorkingDirectory))
                ? policy.WorkingDirectory
                : Directory.GetCurrentDirectory();

            string projectRoot = null;
            CosmosProjectIndex projectIndex = new CosmosProjectIndex();
            CosmosLockfile lockfile = null;
            CosmosProjectIndex globalIndex = new CosmosProjectIndex();

            try
            {
                projectRoot = CosmosPathResolver.FindProjectRoot(workDir);
                if (!string.IsNullOrEmpty(projectRoot))
                {
                    projectIndex = CosmosProjectIndex.LoadForProject(projectRoot);
                    string lockPath = CosmosPathResolver.ResolveLockfilePath(projectRoot);
                    if (File.Exists(lockPath))
                    {
                        lockfile = CosmosLockfile.LoadOrEmpty(lockPath);
                    }
                }
                globalIndex = CosmosManager.LoadGlobalActiveIndex(CosmosManager.ResolveCosmosHome(null));
            }
            catch (NebulaManifestException)
            {
                return result;
            }
            catch (IOException)
            {
                return result;
            }
            catch (UnauthorizedAccessException)
            {
                return result;
            }

            Dictionary<string, CosmosIndexEntry> indexMap =
                new Dictionary<string, CosmosIndexEntry>(StringComparer.OrdinalIgnoreCase);
            RegisterIndexEntries(indexMap, globalIndex);
            RegisterIndexEntries(indexMap, projectIndex);

            HashSet<string> candidateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            candidateIds.Add("num.numpy");
            candidateIds.Add("space.echo");
            candidateIds.Add("data.pandas");
            candidateIds.Add("viz.matplotlib");
            foreach (KeyValuePair<string, CosmosIndexEntry> kvp in indexMap)
            {
                if (!string.IsNullOrEmpty(kvp.Key) && !string.Equals(kvp.Key, "*", StringComparison.Ordinal))
                {
                    candidateIds.Add(kvp.Key);
                }
            }

            HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> referencedIds = new List<string>();
            for (int i = 0; i < module.Constants.Count; i++)
            {
                ConstantEntry constant = module.Constants[i];
                if (constant.Tag != ConstTag.Utf8String)
                {
                    continue;
                }
                if (constant.StringSymIdx >= (uint)module.Symbols.Count)
                {
                    continue;
                }
                string value = module.Symbols[(int)constant.StringSymIdx];
                if (string.IsNullOrEmpty(value) || string.Equals(value, "*", StringComparison.Ordinal))
                {
                    continue;
                }
                if (!candidateIds.Contains(value))
                {
                    continue;
                }
                CosmosIndexEntry mapped;
                string canonicalId = value;
                if (indexMap.TryGetValue(value, out mapped) && mapped != null && !string.IsNullOrEmpty(mapped.Id))
                {
                    canonicalId = mapped.Id;
                }
                if (seenIds.Add(canonicalId))
                {
                    referencedIds.Add(canonicalId);
                }
            }

            if (referencedIds.Count == 0)
            {
                return result;
            }

            string platformId = !string.IsNullOrEmpty(platformIdOverride)
                ? platformIdOverride
                : NebulaPlatformArtifact.CurrentPlatformId();
            bool allNative = true;
            List<string> libSpecs = new List<string>();

            for (int i = 0; i < referencedIds.Count; i++)
            {
                string id = referencedIds[i];
                CosmosIndexEntry entry;
                if (!indexMap.TryGetValue(id, out entry) || entry == null || string.IsNullOrEmpty(entry.Path))
                {
                    allNative = false;
                    continue;
                }

                string manifestPath = NebulaManifest.FindManifestPath(entry.Path);
                if (string.IsNullOrEmpty(manifestPath) || !File.Exists(manifestPath))
                {
                    allNative = false;
                    continue;
                }

                NebulaManifest manifest;
                try
                {
                    manifest = NebulaManifest.Load(manifestPath);
                }
                catch (NebulaManifestException)
                {
                    allNative = false;
                    continue;
                }

                NebulaAdapterSpec nativeAdapter = manifest.SelectAdapter(NebulaAdapterSpec.KindNativeFfi);
                NebulaPlatformArtifact artifact = nativeAdapter != null ? nativeAdapter.FindArtifact(platformId) : null;
                if (nativeAdapter == null || artifact == null || string.IsNullOrEmpty(artifact.Path))
                {
                    // Non-native or source-only Nebula: fall back to managed VM so existing
                    // managed adapters and --allow-nebulae semantics (e.g. space.echo) remain intact.
                    allNative = false;
                    continue;
                }

                if (policy != null && !IsNebulaAllowed(policy, id, entry.Aliases))
                {
                    result.HasError = true;
                    result.ErrorMessage = "era: nebula policy error: Nebula '" + id + "' is not permitted by --allow-nebulae.";
                    return result;
                }

                if (policy != null && policy.NoExperimental && manifest.IsExperimental(nativeAdapter))
                {
                    result.HasError = true;
                    result.ErrorMessage = "era: nebula policy error: Nebula '" + id + "' uses an experimental native_ffi adapter and is blocked by --no-experimental.";
                    return result;
                }

                if (policy != null && policy.Frozen && (lockfile == null || lockfile.Find(id) == null))
                {
                    result.HasError = true;
                    result.ErrorMessage = "era: nebula lock error: Nebula '" + id + "' is not present in era.cosmos.lock (--frozen).";
                    return result;
                }

                if (!string.Equals(manifest.AbiVersion, NebulaManifest.CurrentAbiVersion, StringComparison.Ordinal))
                {
                    result.HasError = true;
                    result.ErrorMessage = "era: nebula ABI error: Nebula '" + id + "' requires ABI '" + (manifest.AbiVersion ?? "<missing>") + "', expected '" + NebulaManifest.CurrentAbiVersion + "'.";
                    return result;
                }

                if (!CosmosPathResolver.IsSafeRelativePath(artifact.Path))
                {
                    result.HasError = true;
                    result.ErrorMessage = "era: nebula integrity error: unsafe artifact path '" + artifact.Path + "' in '" + id + "'.";
                    return result;
                }

                string rootFull = Path.GetFullPath(entry.Path);
                string rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                    ? rootFull
                    : rootFull + Path.DirectorySeparatorChar;
                string fullLibPath = CosmosPathResolver.CombineRelative(rootFull, artifact.Path);
                if (string.IsNullOrEmpty(fullLibPath))
                {
                    result.HasError = true;
                    result.ErrorMessage = "era: nebula integrity error: unsafe artifact path '" + artifact.Path + "' in '" + id + "'.";
                    return result;
                }
                fullLibPath = Path.GetFullPath(fullLibPath);
                if (!fullLibPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    result.HasError = true;
                    result.ErrorMessage = "era: nebula integrity error: artifact path '" + artifact.Path + "' escapes Nebula directory for '" + id + "'.";
                    return result;
                }
                if (!File.Exists(fullLibPath))
                {
                    result.HasError = true;
                    result.ErrorMessage = "era: nebula integrity error: native artifact '" + artifact.Path + "' not found for '" + id + "'.";
                    return result;
                }

                if (!string.IsNullOrEmpty(artifact.Sha256))
                {
                    string actual;
                    try
                    {
                        actual = NebulaJson.Sha256HexOfFile(fullLibPath);
                    }
                    catch (IOException ex)
                    {
                        result.HasError = true;
                        result.ErrorMessage = "era: nebula integrity error: could not hash '" + id + "' artifact '" + artifact.Path + "': " + ex.Message;
                        return result;
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        result.HasError = true;
                        result.ErrorMessage = "era: nebula integrity error: could not hash '" + id + "' artifact '" + artifact.Path + "': " + ex.Message;
                        return result;
                    }
                    if (!string.Equals(artifact.Sha256, actual, StringComparison.OrdinalIgnoreCase))
                    {
                        result.HasError = true;
                        result.ErrorMessage = "era: nebula integrity error: SHA-256 mismatch for '" + id + "' artifact '" + artifact.Path + "' (expected " + artifact.Sha256 + ", got " + actual + ").";
                        return result;
                    }
                }

                if (lockfile != null)
                {
                    CosmosLockEntry lockEntry = lockfile.Find(id);
                    if (lockEntry != null && !string.IsNullOrEmpty(lockEntry.Sha256))
                    {
                        string treeHash;
                        try
                        {
                            treeHash = CosmosManager.ComputeDirectorySha256(entry.Path);
                        }
                        catch (CosmosManagerException ex)
                        {
                            result.HasError = true;
                            result.ErrorMessage = "era: nebula integrity error: could not hash locked Nebula '" + id + "': " + ex.Message;
                            return result;
                        }
                        catch (IOException ex)
                        {
                            result.HasError = true;
                            result.ErrorMessage = "era: nebula integrity error: could not hash locked Nebula '" + id + "': " + ex.Message;
                            return result;
                        }
                        catch (UnauthorizedAccessException ex)
                        {
                            result.HasError = true;
                            result.ErrorMessage = "era: nebula integrity error: could not hash locked Nebula '" + id + "': " + ex.Message;
                            return result;
                        }
                        if (!string.Equals(lockEntry.Sha256, treeHash, StringComparison.OrdinalIgnoreCase))
                        {
                            result.HasError = true;
                            result.ErrorMessage = "era: nebula integrity error: SHA-256 mismatch for locked Nebula '" + id + "' (expected " + lockEntry.Sha256 + ", got " + treeHash + ").";
                            return result;
                        }
                    }
                }

                libSpecs.Add(id + "=" + fullLibPath);
            }

            if (!allNative)
            {
                return result;
            }

            result.RouteToNative = true;
            result.NativeLibSpecs = libSpecs;
            return result;
        }

        private static void RegisterIndexEntries(Dictionary<string, CosmosIndexEntry> map, CosmosProjectIndex index)
        {
            if (index == null || index.Nebulae == null)
            {
                return;
            }
            for (int i = 0; i < index.Nebulae.Count; i++)
            {
                CosmosIndexEntry entry = index.Nebulae[i];
                if (entry == null || string.IsNullOrEmpty(entry.Id))
                {
                    continue;
                }
                map[entry.Id] = entry;
            }
            for (int i = 0; i < index.Nebulae.Count; i++)
            {
                CosmosIndexEntry entry = index.Nebulae[i];
                if (entry == null || entry.Aliases == null)
                {
                    continue;
                }
                for (int a = 0; a < entry.Aliases.Count; a++)
                {
                    string alias = entry.Aliases[a];
                    if (!string.IsNullOrEmpty(alias) && !string.Equals(alias, "*", StringComparison.Ordinal))
                    {
                        map[alias] = entry;
                    }
                }
            }
        }

        private static bool IsNebulaAllowed(CosmosRuntimePolicy policy, string canonicalId, List<string> aliases)
        {
            if (policy == null || policy.IsAllowed(canonicalId))
            {
                return true;
            }
            if (aliases != null)
            {
                for (int i = 0; i < aliases.Count; i++)
                {
                    if (!string.IsNullOrEmpty(aliases[i]) && policy.IsAllowed(aliases[i]))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

#if NET5_0_OR_GREATER
        private static int ExecuteNative(string runtime, string bytecodePath, long maxSteps, string sourceSearchDir, List<string> nativeLibSpecs)
        {
            // Inherit stdin, stdout and stderr. Never retry a failed program
            // in the other VM as it may have performed observable work already.
            ProcessStartInfo start = new ProcessStartInfo(runtime);
            start.UseShellExecute = false;
            start.ArgumentList.Add("run");
            start.ArgumentList.Add("--max-steps");
            start.ArgumentList.Add(maxSteps.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(sourceSearchDir))
            {
                start.ArgumentList.Add("--source-dir=" + sourceSearchDir);
            }
            if (nativeLibSpecs != null)
            {
                for (int i = 0; i < nativeLibSpecs.Count; i++)
                {
                    string spec = nativeLibSpecs[i];
                    if (!string.IsNullOrEmpty(spec))
                    {
                        start.ArgumentList.Add("--nebula-lib=" + spec);
                    }
                }
            }
            start.ArgumentList.Add(Path.GetFullPath(bytecodePath));
            try
            {
                using (Process process = Process.Start(start))
                {
                    if (process == null)
                    {
                        Console.Error.WriteLine("era: could not start bundled era-c");
                        return 1;
                    }
                    process.WaitForExit();
                    return process.ExitCode;
                }
            }
            catch (Win32Exception ex)
            {
                Console.Error.WriteLine("era: could not start bundled era-c: " + ex.Message);
                return 1;
            }
        }
#endif

        private static int ExecuteBytecodeFile(string bytecodePath, bool enableProfile, long maxSteps, CosmosRuntimePolicy cosmosPolicy, string sourceSearchDir)
        {
            ErabModule module = null;
            VirtualMachine vm = null;
            try
            {
                module = ErabReader.Read(bytecodePath);
                ErabValidator.Validate(module);
#if NET5_0_OR_GREATER
                if (!enableProfile && (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
                {
                    string runtime = Path.Combine(AppContext.BaseDirectory, "era-c");
                    if (File.Exists(runtime))
                    {
                        NativeNebulaRouteResult route = ResolveNativeNebulaRoute(module, cosmosPolicy, null);
                        if (route.HasError)
                        {
                            Console.Error.WriteLine(route.ErrorMessage);
                            return 1;
                        }
                        if (route.RouteToNative)
                        {
                            return ExecuteNative(runtime, bytecodePath, maxSteps, sourceSearchDir, route.NativeLibSpecs);
                        }
                    }
                }
#endif
                vm = new VirtualMachine(
                    module,
                    Console.Out,
                    VirtualMachine.DefaultMaxCallDepth,
                    maxSteps,
                    Era.M1.Gc.GcHeap.DefaultCollectionThreshold,
                    new DefaultVmHost(),
                    cosmosPolicy);
                vm.SourceSearchDirectory = sourceSearchDir;
                vm.Execute();
                return 0;
            }
            catch (ErabLoadException ex)
            {
                Console.Error.WriteLine("era: load error: " + ex.Message);
                return 1;
            }
            catch (VmExitException ex)
            {
                return ex.ExitCode;
            }
            catch (VmUncaughtException ex)
            {
                Console.Error.WriteLine(ex.FormatForCli());
                return 1;
            }
            catch (VmRuntimeException ex)
            {
                Console.Error.WriteLine(ex.FormatForCli());
                return 1;
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine("era: io error: " + ex.Message);
                return 1;
            }
            catch (UnauthorizedAccessException ex)
            {
                Console.Error.WriteLine("era: io error: " + ex.Message);
                return 1;
            }
            finally
            {
                if (enableProfile && vm != null && module != null)
                {
                    WriteProfileSummary(module, vm);
                }
            }
        }

        private static int InvokeCompiler(string[] compilerArgs)
        {
            bool isWindows = Path.DirectorySeparatorChar == '\\';
            List<CompilerCandidate> candidates = DiscoverCompilerCandidates(isWindows);

            if (candidates.Count == 0)
            {
                Console.Error.WriteLine("era: error: could not locate ERA compiler (erac). Set ERA_COMPILER or ERA_M1_BIN_DIR.");
                return 1;
            }

            string lastError = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                CompilerCandidate cand = candidates[i];
                int exitCode;
                string stdOut;
                string stdErr;
                string startError;

                if (!TryRunProcess(cand, compilerArgs, out exitCode, out stdOut, out stdErr, out startError))
                {
                    lastError = startError;
                    continue;
                }

                if (isWindows && exitCode != 0 && IsWdacBlocked(stdErr) && i + 1 < candidates.Count)
                {
                    lastError = stdErr;
                    continue;
                }

                if (!string.IsNullOrEmpty(stdOut))
                {
                    Console.Out.Write(stdOut);
                }
                if (!string.IsNullOrEmpty(stdErr))
                {
                    Console.Error.Write(stdErr);
                }
                return exitCode;
            }

            Console.Error.WriteLine("era: error: failed to invoke ERA compiler (erac): " + (lastError ?? "unknown error"));
            return 1;
        }

        private static bool IsWdacBlocked(string stdErr)
        {
            if (string.IsNullOrEmpty(stdErr))
            {
                return false;
            }
            return stdErr.IndexOf("0x800711C7", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stdErr.IndexOf("Application Control", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stdErr.IndexOf("FileLoadException", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool TryRunProcess(
            CompilerCandidate candidate,
            string[] args,
            out int exitCode,
            out string stdOut,
            out string stdErr,
            out string startError)
        {
            exitCode = -1;
            stdOut = string.Empty;
            stdErr = string.Empty;
            startError = null;

            string[] combinedArgs = CombineArgs(candidate.PrefixArgs, args);

            ProcessStartInfo psi = new ProcessStartInfo();
            if (candidate.ViaComSpec)
            {
                string comspec = Environment.GetEnvironmentVariable("ComSpec");
                psi.FileName = string.IsNullOrEmpty(comspec) ? "cmd.exe" : comspec;
                string inner = "\"" + candidate.FileName + "\"";
                if (combinedArgs.Length > 0)
                {
                    inner = inner + " " + JoinArgs(combinedArgs);
                }
                psi.Arguments = "/c \"" + inner + "\"";
            }
            else
            {
                psi.FileName = candidate.FileName;
                psi.Arguments = JoinArgs(combinedArgs);
            }

            psi.WorkingDirectory = Environment.CurrentDirectory;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            try
            {
                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        startError = "Process.Start returned null for " + candidate.FileName;
                        return false;
                    }

                    string capturedOut = string.Empty;
                    Exception outEx = null;
                    Thread outThread = new Thread(delegate()
                    {
                        try
                        {
                            capturedOut = proc.StandardOutput.ReadToEnd();
                        }
                        catch (Exception ex)
                        {
                            outEx = ex;
                        }
                    });
                    outThread.Start();

                    string capturedErr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();
                    outThread.Join();

                    if (outEx != null)
                    {
                        startError = outEx.Message;
                        return false;
                    }

                    exitCode = proc.ExitCode;
                    stdOut = capturedOut ?? string.Empty;
                    stdErr = capturedErr ?? string.Empty;
                    return true;
                }
            }
            catch (Win32Exception ex)
            {
                startError = ex.Message;
                return false;
            }
            catch (IOException ex)
            {
                startError = ex.Message;
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                startError = ex.Message;
                return false;
            }
        }

        private static List<CompilerCandidate> DiscoverCompilerCandidates(bool isWindows)
        {
            List<CompilerCandidate> list = new List<CompilerCandidate>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string dotnetHost = ResolveDotnetHost(isWindows);

            // 1. Explicit ERA_COMPILER override
            string envCompiler = Environment.GetEnvironmentVariable("ERA_COMPILER");
            if (!string.IsNullOrEmpty(envCompiler) && File.Exists(envCompiler))
            {
                AddExplicitCompilerPath(list, seen, envCompiler, dotnetHost, isWindows);
            }

            // 2. Explicit ERA_M1_BIN_DIR override
            string envBinDir = Environment.GetEnvironmentVariable("ERA_M1_BIN_DIR");
            if (!string.IsNullOrEmpty(envBinDir) && Directory.Exists(envBinDir))
            {
                AddCandidatesFromDir(list, seen, envBinDir, dotnetHost, isWindows, true);
            }

            // 3. Sibling directories (assembly location and AppDomain BaseDirectory) and their parents
            string asmDir = GetAssemblyDir();
            string baseDir = NormalizeDirectoryPath(AppDomain.CurrentDomain.BaseDirectory);

            if (!string.IsNullOrEmpty(asmDir))
            {
                AddCandidatesFromDir(list, seen, asmDir, dotnetHost, isWindows, false);
                AddWrapperCandidatesFromParent(list, seen, asmDir, isWindows);
            }

            if (!string.IsNullOrEmpty(baseDir))
            {
                AddCandidatesFromDir(list, seen, baseDir, dotnetHost, isWindows, false);
                AddWrapperCandidatesFromParent(list, seen, baseDir, isWindows);
            }

            // 4. Repo root fallback (for dotnet build outputs, build/m1/erac.exe, and Windows erac.cmd WDAC fallback)
            string repoRoot = TryFindRepoRoot(asmDir, baseDir);
            if (!string.IsNullOrEmpty(repoRoot))
            {
                string[] configs = new string[] { "Release", "Debug" };
                for (int c = 0; c < configs.Length; c++)
                {
                    string binDir = Path.Combine(
                        Path.Combine(Path.Combine(Path.Combine(repoRoot, "compiler"), "m1"), "bin"),
                        Path.Combine(configs[c], "net10.0"));
                    if (Directory.Exists(binDir))
                    {
                        AddCandidatesFromDir(list, seen, binDir, dotnetHost, isWindows, false);
                    }
                }

                string buildDir = Path.Combine(Path.Combine(repoRoot, "build"), "m1");
                if (Directory.Exists(buildDir))
                {
                    AddCandidatesFromDir(list, seen, buildDir, dotnetHost, isWindows, false);
                }

                if (isWindows)
                {
                    string rootCmd = Path.Combine(repoRoot, "erac.cmd");
                    if (File.Exists(rootCmd))
                    {
                        AddCandidate(list, seen, rootCmd, null, true);
                    }
                }
            }

            // 5. PATH lookup
            AddCandidatesFromPath(list, seen, isWindows);

            return list;
        }

        private static void AddExplicitCompilerPath(
            List<CompilerCandidate> list,
            HashSet<string> seen,
            string compilerPath,
            string dotnetHost,
            bool isWindows)
        {
            if (compilerPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                AddCandidate(list, seen, dotnetHost, new string[] { compilerPath }, false);
            }
            else if (isWindows &&
                     (compilerPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                      compilerPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
            {
                AddCandidate(list, seen, compilerPath, null, true);
            }
            else
            {
                AddCandidate(list, seen, compilerPath, null, false);
            }
        }

        private static void AddCandidatesFromDir(
            List<CompilerCandidate> list,
            HashSet<string> seen,
            string dir,
            string dotnetHost,
            bool isWindows,
            bool allowDllWithoutRuntimeConfig)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return;
            }

            string dllPath = Path.Combine(dir, "Era.Compiler.dll");
            string rcPath = Path.Combine(dir, "Era.Compiler.runtimeconfig.json");
            if (File.Exists(dllPath) && (allowDllWithoutRuntimeConfig || File.Exists(rcPath)))
            {
                AddCandidate(list, seen, dotnetHost, new string[] { dllPath }, false);
            }

            string apphost = Path.Combine(dir, isWindows ? "Era.Compiler.exe" : "Era.Compiler");
            if (File.Exists(apphost))
            {
                AddCandidate(list, seen, apphost, null, false);
            }

            string legacyExe = Path.Combine(dir, isWindows ? "erac.exe" : "erac");
            if (File.Exists(legacyExe))
            {
                AddCandidate(list, seen, legacyExe, null, false);
            }

            if (isWindows)
            {
                string cmdPath = Path.Combine(dir, "erac.cmd");
                if (File.Exists(cmdPath))
                {
                    AddCandidate(list, seen, cmdPath, null, true);
                }
            }
        }

        private static void AddWrapperCandidatesFromParent(
            List<CompilerCandidate> list,
            HashSet<string> seen,
            string dir,
            bool isWindows)
        {
            string normalized = NormalizeDirectoryPath(dir);
            if (string.IsNullOrEmpty(normalized))
            {
                return;
            }

            DirectoryInfo parent = Directory.GetParent(normalized);
            if (parent == null || string.IsNullOrEmpty(parent.FullName))
            {
                return;
            }

            if (isWindows)
            {
                string parentCmd = Path.Combine(parent.FullName, "erac.cmd");
                if (File.Exists(parentCmd))
                {
                    AddCandidate(list, seen, parentCmd, null, true);
                }
            }
            else
            {
                string parentBin = Path.Combine(parent.FullName, "erac");
                if (File.Exists(parentBin))
                {
                    AddCandidate(list, seen, parentBin, null, false);
                }
            }
        }

        private static void AddCandidatesFromPath(
            List<CompilerCandidate> list,
            HashSet<string> seen,
            bool isWindows)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrEmpty(pathEnv))
            {
                return;
            }

            string[] parts = pathEnv.Split(Path.PathSeparator);
            for (int i = 0; i < parts.Length; i++)
            {
                string rawDir = parts[i];
                if (string.IsNullOrEmpty(rawDir))
                {
                    continue;
                }
                string dir = rawDir.Trim().Trim('"');
                if (string.IsNullOrEmpty(dir))
                {
                    continue;
                }

                try
                {
                    if (isWindows)
                    {
                        string exePath = Path.Combine(dir, "erac.exe");
                        if (File.Exists(exePath))
                        {
                            AddCandidate(list, seen, exePath, null, false);
                        }
                        string cmdPath = Path.Combine(dir, "erac.cmd");
                        if (File.Exists(cmdPath))
                        {
                            AddCandidate(list, seen, cmdPath, null, true);
                        }
                    }
                    else
                    {
                        string unixPath = Path.Combine(dir, "erac");
                        if (File.Exists(unixPath))
                        {
                            AddCandidate(list, seen, unixPath, null, false);
                        }
                    }
                }
                catch
                {
                }
            }
        }

        private static void AddCandidate(
            List<CompilerCandidate> list,
            HashSet<string> seen,
            string fileName,
            string[] prefixArgs,
            bool viaComSpec)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                return;
            }
            string firstArg = (prefixArgs != null && prefixArgs.Length > 0) ? prefixArgs[0] : string.Empty;
            string key = fileName + "|" + firstArg + "|" + (viaComSpec ? "cmd" : "direct");
            if (seen.Add(key))
            {
                list.Add(new CompilerCandidate(fileName, prefixArgs, viaComSpec));
            }
        }

        private static string GetAssemblyDir()
        {
            try
            {
                string loc = typeof(EraMain).Assembly.Location;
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

        private static string NormalizeDirectoryPath(string dir)
        {
            if (string.IsNullOrEmpty(dir))
            {
                return null;
            }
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

        private static string TryFindRepoRoot(string asmDir, string baseDir)
        {
            string envRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
            if (!string.IsNullOrEmpty(envRoot) && Directory.Exists(envRoot))
            {
                return NormalizeDirectoryPath(envRoot);
            }

            string[] starts = new string[]
            {
                asmDir,
                baseDir,
                Environment.CurrentDirectory
            };

            for (int i = 0; i < starts.Length; i++)
            {
                string cur = NormalizeDirectoryPath(starts[i]);
                for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(cur); depth++)
                {
                    if (Directory.Exists(Path.Combine(cur, "stdlib")) &&
                        Directory.Exists(Path.Combine(Path.Combine(cur, "compiler"), "m1")))
                    {
                        return cur;
                    }
                    DirectoryInfo parent = Directory.GetParent(cur);
                    cur = parent != null ? parent.FullName : null;
                }
            }

            return null;
        }

        private static string ResolveDotnetHost(bool isWindows)
        {
            string hostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (!string.IsNullOrEmpty(hostPath) && File.Exists(hostPath))
            {
                return hostPath;
            }

            string exeName = isWindows ? "dotnet.exe" : "dotnet";
            string pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathEnv))
            {
                string[] parts = pathEnv.Split(Path.PathSeparator);
                for (int i = 0; i < parts.Length; i++)
                {
                    string rawDir = parts[i];
                    if (string.IsNullOrEmpty(rawDir))
                    {
                        continue;
                    }
                    string dir = rawDir.Trim().Trim('"');
                    if (string.IsNullOrEmpty(dir))
                    {
                        continue;
                    }
                    try
                    {
                        string candidate = Path.Combine(dir, exeName);
                        if (File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                    catch
                    {
                    }
                }
            }

            if (isWindows)
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (!string.IsNullOrEmpty(pf))
                {
                    string pfDotnet = Path.Combine(Path.Combine(pf, "dotnet"), "dotnet.exe");
                    if (File.Exists(pfDotnet))
                    {
                        return pfDotnet;
                    }
                }
                string defaultWinDotnet = @"C:\Program Files\dotnet\dotnet.exe";
                if (File.Exists(defaultWinDotnet))
                {
                    return defaultWinDotnet;
                }
            }

            return "dotnet";
        }

        private static string[] CombineArgs(string[] first, string[] second)
        {
            int len1 = first != null ? first.Length : 0;
            int len2 = second != null ? second.Length : 0;
            string[] combined = new string[len1 + len2];
            for (int i = 0; i < len1; i++)
            {
                combined[i] = first[i];
            }
            for (int j = 0; j < len2; j++)
            {
                combined[len1 + j] = second[j];
            }
            return combined;
        }

        private static string QuoteArg(string arg)
        {
            if (arg == null || arg.Length == 0)
            {
                return "\"\"";
            }
            if (arg.IndexOfAny(new char[] { ' ', '\t', '\n', '\v', '"' }) < 0)
            {
                return arg;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char ch = arg[i];
                if (ch == '\\')
                {
                    backslashes++;
                }
                else if (ch == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(ch);
                }
            }
            if (backslashes > 0)
            {
                sb.Append('\\', backslashes * 2);
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static string JoinArgs(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                return string.Empty;
            }
            string[] quoted = new string[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                quoted[i] = QuoteArg(args[i]);
            }
            return string.Join(" ", quoted);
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
            catch
            {
            }
        }

        private static int HandleSdkCommand(string[] args)
        {
            if (args.Length > 1 &&
                !string.Equals(args[1], "--help", StringComparison.Ordinal) &&
                !string.Equals(args[1], "-h", StringComparison.Ordinal) &&
                !string.Equals(args[1], "list", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("era sdk: unknown argument '" + args[1] + "'");
                return 2;
            }
            if (args.Length > 1 &&
                (string.Equals(args[1], "--help", StringComparison.Ordinal) ||
                 string.Equals(args[1], "-h", StringComparison.Ordinal)))
            {
                Console.WriteLine("Usage: era sdk [list]");
                Console.WriteLine("Displays the installed ERA Development Kit (EDK) version and modules.");
                return 0;
            }

            string edkRoot = FindEdkRootDir();
            var mirrored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Console.WriteLine("ERA Development Kit (EDK) " + Version);
            Console.WriteLine("Bytecode ABI: .erab v1.7");
            if (string.IsNullOrEmpty(edkRoot))
            {
                Console.WriteLine("EDK Location: <not found>");
            }
            else
            {
                Console.WriteLine("EDK Location: " + edkRoot);
                string modulesDir = Path.Combine(edkRoot, "modules");
                if (Directory.Exists(modulesDir))
                {
                    string[] dirs = Directory.GetDirectories(modulesDir);
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    Console.WriteLine("Modules:");
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        string modName = Path.GetFileName(dirs[i]);
                        string[] files = Directory.GetFiles(dirs[i], "*.era", SearchOption.TopDirectoryOnly);
                        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                        string[] fileNames = new string[files.Length];
                        for (int f = 0; f < files.Length; f++)
                        {
                            fileNames[f] = Path.GetFileNameWithoutExtension(files[f]);
                            if (string.Equals(modName, "era.base", StringComparison.OrdinalIgnoreCase))
                                mirrored.Add(fileNames[f]);
                        }
                        Console.WriteLine("  - " + modName + " (" + string.Join(", ", fileNames) + ")");
                    }
                }
            }

            // Report standalone modules once, using the installed EDK inventory.
            string stdlibRoot = FindStdlibRootDir();
            if (!string.IsNullOrEmpty(stdlibRoot) && Directory.Exists(stdlibRoot))
            {
                string[] stdDirs = Directory.GetDirectories(stdlibRoot);
                Array.Sort(stdDirs, StringComparer.OrdinalIgnoreCase);
                var extras = new List<string>();
                for (int i = 0; i < stdDirs.Length; i++)
                {
                    string name = Path.GetFileName(stdDirs[i]);
                    if (!mirrored.Contains(name) && File.Exists(Path.Combine(stdDirs[i], name + ".era")))
                    {
                        extras.Add(name);
                    }
                }
                if (extras.Count > 0)
                {
                    Console.WriteLine("Standard Library (stdlib):");
                    for (int i = 0; i < extras.Count; i++)
                    {
                        Console.WriteLine("  - " + extras[i]);
                    }
                }
            }
            return 0;
        }

        private static string FindStdlibRootDir()
        {
            string envStd = Environment.GetEnvironmentVariable("ERA_STDLIB_DIR");
            if (!string.IsNullOrEmpty(envStd) && Directory.Exists(envStd))
            {
                return Path.GetFullPath(envStd);
            }
            string edkRoot = FindEdkRootDir();
            if (!string.IsNullOrEmpty(edkRoot))
            {
                DirectoryInfo parent = Directory.GetParent(edkRoot);
                if (parent != null)
                {
                    string sib = Path.Combine(parent.FullName, "stdlib");
                    if (Directory.Exists(sib))
                    {
                        return sib;
                    }
                }
            }
            return null;
        }

        private static string FindEdkRootDir()
        {
            string envEdk = Environment.GetEnvironmentVariable("ERA_EDK_DIR");
            if (!string.IsNullOrEmpty(envEdk) && Directory.Exists(Path.Combine(envEdk, "modules")))
            {
                return Path.GetFullPath(envEdk);
            }

            string asmDir = null;
            try
            {
                string loc = typeof(EraMain).Assembly.Location;
                if (!string.IsNullOrEmpty(loc)) asmDir = Path.GetDirectoryName(loc);
            }
            catch
            {
            }

            string[] starts = new string[]
            {
                asmDir,
                AppDomain.CurrentDomain.BaseDirectory,
                Environment.GetEnvironmentVariable("ERA_HOME"),
                Environment.CurrentDirectory
            };
            for (int s = 0; s < starts.Length; s++)
            {
                string cur = starts[s];
                for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(cur); depth++)
                {
                    string candidate = Path.Combine(cur, "edk");
                    if (Directory.Exists(Path.Combine(candidate, "modules")))
                    {
                        return Path.GetFullPath(candidate);
                    }
                    DirectoryInfo parent = Directory.GetParent(cur);
                    cur = parent != null ? parent.FullName : null;
                }
            }
            return null;
        }

        private static void PrintHelp(TextWriter writer)
        {
            writer.WriteLine("ERA Runtime & CLI (era) " + Version);
            writer.WriteLine();
            writer.WriteLine("Usage:");
            writer.WriteLine("  era run [options] <file.era|file.erab>");
            writer.WriteLine("  era build <file.era> [-o <out.erab>]");
            writer.WriteLine("  era check [--strict] <file.era>");
            writer.WriteLine("  era watch [--strict] <file.era>");
            writer.WriteLine("  era load <name> [--from <path|url>] [--sha256 <hex>] [--global]");
            writer.WriteLine("  era load <name> as <alias>    Project import, e.g. era load pandas as pd, then use pd");
            writer.WriteLine("  era unload <name> [--global]");
            writer.WriteLine("  era cosmos <list|search|info|update|sync|doctor|clean|init|migrate> [options]");
            writer.WriteLine("  era sdk [list]");
            writer.WriteLine("  era [options] <file>");
            writer.WriteLine("  era --version | -v");
            writer.WriteLine("  era --help | -h");
            writer.WriteLine();
            writer.WriteLine("Commands:");
            writer.WriteLine("  run             Compile (if .era) and execute a program on the ERA VM");
            writer.WriteLine("  serve           Serve an ERA HTTP handler over HTTP/1.1 (Option A host adapter)");
            writer.WriteLine("  forge           Scaffold, validate, diff, generate, and check ERA Forge projects");
            writer.WriteLine("  build           Compile a .era source file to .erab bytecode");
            writer.WriteLine("  check           Run compiler and Guardian checks without writing bytecode");
            writer.WriteLine("  watch           Re-run Guardian checks whenever the source file changes");
            writer.WriteLine("  load            Load a Nebula (package) or bundle into Cosmos (your environment)");
            writer.WriteLine("  unload          Remove a Nebula (package) from Cosmos");
            writer.WriteLine("  cosmos          Manage Nebulae (packages), Stars (modules), lockfiles, and diagnostics");
            writer.WriteLine("  sdk, modules    Inspect installed EDK modules and version");
            writer.WriteLine();
            writer.WriteLine("Options:");
            writer.WriteLine("  --profile              Print VM execution and GC profile summary to stderr");
            writer.WriteLine("  --max-steps <N>        Set maximum VM execution steps (positive integer)");
            writer.WriteLine("  --frozen               Require Nebulae to be pinned and verified in era.cosmos.lock");
            writer.WriteLine("  --no-experimental      Reject experimental Nebula adapters at runtime");
            writer.WriteLine("  --allow-nebulae=<csv>  Restrict runtime Nebulae to the comma-separated allowlist");
            writer.WriteLine("  -o <out.erab>          Output bytecode path for 'era build'");
            writer.WriteLine("  -v, --version          Print version and exit");
            writer.WriteLine("  -h, --help             Show this help message and exit");
        }

        private static bool TryParsePositiveSteps(string raw, out long steps)
        {
            steps = 0;
            if (string.IsNullOrEmpty(raw))
            {
                return false;
            }
            long parsed;
            if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return false;
            }
            if (parsed <= 0)
            {
                return false;
            }
            steps = parsed;
            return true;
        }

        private static void WriteProfileSummary(ErabModule module, VirtualMachine vm)
        {
            VmProfiler p = vm.Profiler;
            Console.Error.WriteLine(string.Format(
                "[era profile] steps={0} loops={1} syscalls={2} indirect_calls={3} gc_allocated={4} gc_freed={5} gc_collections={6} gc_live={7}",
                p.TotalSteps,
                p.LoopBackEdges,
                p.SyscallCount,
                p.IndirectCallCount,
                vm.Heap.TotalAllocated,
                vm.Heap.TotalFreed,
                vm.Heap.TotalCollections,
                vm.Heap.LiveObjectCount));

            var hot = new List<KeyValuePair<int, long>>();
            for (int i = 0; i < p.FunctionCalls.Length; i++)
            {
                if (p.FunctionCalls[i] > 0)
                {
                    hot.Add(new KeyValuePair<int, long>(i, p.FunctionCalls[i]));
                }
            }
            hot.Sort(delegate(KeyValuePair<int, long> a, KeyValuePair<int, long> b)
            {
                int cmp = b.Value.CompareTo(a.Value);
                return cmp != 0 ? cmp : a.Key.CompareTo(b.Key);
            });

            int limit = Math.Min(10, hot.Count);
            for (int i = 0; i < limit; i++)
            {
                int fIdx = hot[i].Key;
                string name = "<entry>";
                if (fIdx >= 0 && fIdx < module.Functions.Count)
                {
                    uint sym = module.Functions[fIdx].NameSymIdx;
                    if (sym < (uint)module.Symbols.Count && !string.IsNullOrEmpty(module.Symbols[(int)sym]))
                    {
                        name = module.Symbols[(int)sym];
                    }
                }
                Console.Error.WriteLine(string.Format(
                    "[era profile] fn[{0}] {1}: {2} calls",
                    fIdx,
                    name,
                    hot[i].Value));
            }
        }
    }
}
