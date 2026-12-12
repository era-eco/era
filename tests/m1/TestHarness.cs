using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace Era.M1.Tests
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class TestAttribute : Attribute
    {
    }

    public sealed class TestFailureException : Exception
    {
        public TestFailureException(string message)
            : base(message)
        {
        }
    }

    public static class Assert
    {
        public static void Fail(string message)
        {
            throw new TestFailureException(message);
        }

        public static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new TestFailureException(message);
            }
        }

        public static void False(bool condition, string message)
        {
            if (condition)
            {
                throw new TestFailureException(message);
            }
        }

        public static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected <{1}>, actual <{2}>",
                    message,
                    FormatValue(expected),
                    FormatValue(actual)));
            }
        }

        public static void NotEqual<T>(T notExpected, T actual, string message)
        {
            if (EqualityComparer<T>.Default.Equals(notExpected, actual))
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: did not expect <{1}>",
                    message,
                    FormatValue(actual)));
            }
        }

        public static void Near(double expected, double actual, double tolerance, string message)
        {
            if (double.IsNaN(actual) || double.IsInfinity(actual) || Math.Abs(expected - actual) > tolerance)
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected <{1}> +/- {2}, actual <{3}>",
                    message,
                    expected,
                    tolerance,
                    actual));
            }
        }

        public static void Contains(string substring, string actual, string message)
        {
            if (actual == null || actual.IndexOf(substring, StringComparison.Ordinal) < 0)
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected to contain <{1}>, actual <{2}>",
                    message,
                    substring,
                    actual ?? "<null>"));
            }
        }

        public static void NotContains(string substring, string actual, string message)
        {
            if (actual != null && actual.IndexOf(substring, StringComparison.Ordinal) >= 0)
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: did not expect to contain <{1}>, actual <{2}>",
                    message,
                    substring,
                    actual));
            }
        }

        public static void StartsWith(string prefix, string actual, string message)
        {
            if (actual == null || !actual.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected to start with <{1}>, actual <{2}>",
                    message,
                    prefix,
                    actual ?? "<null>"));
            }
        }

        public static void NotNull(object value, string message)
        {
            if (value == null)
            {
                throw new TestFailureException(message + ": expected non-null value");
            }
        }

        public static TException Throws<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException ex)
            {
                return ex;
            }
            catch (Exception ex)
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected {1}, but threw {2}: {3}",
                    message,
                    typeof(TException).Name,
                    ex.GetType().Name,
                    ex.Message));
            }

            throw new TestFailureException(string.Format(
                CultureInfo.InvariantCulture,
                "{0}: expected {1}, but no exception was thrown",
                message,
                typeof(TException).Name));
        }

        private static string FormatValue(object value)
        {
            return value == null ? "<null>" : Convert.ToString(value, CultureInfo.InvariantCulture);
        }
    }

    internal sealed class TestCaseEntry
    {
        public readonly Type DeclaringType;
        public readonly MethodInfo Method;
        public readonly string FullName;

        public TestCaseEntry(Type declaringType, MethodInfo method)
        {
            DeclaringType = declaringType;
            Method = method;
            FullName = declaringType.Name + "." + method.Name;
        }
    }

    public static class TestRunner
    {
        public static int Main(string[] args)
        {
            string filter = (args != null && args.Length > 0) ? args[0] : null;
            List<TestCaseEntry> tests = DiscoverTests(filter);

            if (tests.Count == 0)
            {
                Console.Error.WriteLine("No tests matched.");
                return 1;
            }

            int passed = 0;
            int failed = 0;
            Stopwatch totalWatch = Stopwatch.StartNew();

            for (int i = 0; i < tests.Count; i++)
            {
                TestCaseEntry entry = tests[i];
                Stopwatch caseWatch = Stopwatch.StartNew();
                try
                {
                    object instance = null;
                    if (!entry.Method.IsStatic)
                    {
                        instance = Activator.CreateInstance(entry.DeclaringType);
                    }
                    entry.Method.Invoke(instance, null);
                    caseWatch.Stop();
                    passed++;
                    Console.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "[PASS] {0} ({1} ms)",
                        entry.FullName,
                        caseWatch.ElapsedMilliseconds));
                }
                catch (TargetInvocationException tie)
                {
                    caseWatch.Stop();
                    failed++;
                    Exception inner = tie.InnerException ?? tie;
                    Console.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "[FAIL] {0} ({1} ms): {2}",
                        entry.FullName,
                        caseWatch.ElapsedMilliseconds,
                        inner.Message));
                    if (!(inner is TestFailureException))
                    {
                        Console.WriteLine(inner.ToString());
                    }
                }
                catch (Exception ex)
                {
                    caseWatch.Stop();
                    failed++;
                    Console.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "[FAIL] {0} ({1} ms): {2}",
                        entry.FullName,
                        caseWatch.ElapsedMilliseconds,
                        ex.Message));
                    Console.WriteLine(ex.ToString());
                }
            }

            totalWatch.Stop();
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "Summary: {0} passed, {1} failed, {2} total ({3} ms)",
                passed,
                failed,
                tests.Count,
                totalWatch.ElapsedMilliseconds));

            return failed == 0 ? 0 : 1;
        }

        private static List<TestCaseEntry> DiscoverTests(string filter)
        {
            List<TestCaseEntry> entries = new List<TestCaseEntry>();
            Type[] types = Assembly.GetExecutingAssembly().GetTypes();
            Array.Sort(types, CompareTypesByName);

            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                MethodInfo[] methods = t.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                Array.Sort(methods, CompareMethodsByName);

                for (int j = 0; j < methods.Length; j++)
                {
                    MethodInfo m = methods[j];
                    object[] attrs = m.GetCustomAttributes(typeof(TestAttribute), false);
                    if (attrs != null && attrs.Length > 0 && m.GetParameters().Length == 0)
                    {
                        TestCaseEntry entry = new TestCaseEntry(t, m);
                        if (string.IsNullOrEmpty(filter) ||
                            entry.FullName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            entries.Add(entry);
                        }
                    }
                }
            }

            return entries;
        }

        private static int CompareTypesByName(Type a, Type b)
        {
            return string.CompareOrdinal(a.FullName, b.FullName);
        }

        private static int CompareMethodsByName(MethodInfo a, MethodInfo b)
        {
            return string.CompareOrdinal(a.Name, b.Name);
        }
    }

    public sealed class ToolResult
    {
        public readonly int ExitCode;
        public readonly string StdOut;
        public readonly string StdErr;

        public ToolResult(int exitCode, string stdOut, string stdErr)
        {
            ExitCode = exitCode;
            StdOut = stdOut ?? string.Empty;
            StdErr = stdErr ?? string.Empty;
        }
    }

    public static class TestToolRunner
    {
        public static string FindRepoRoot()
        {
            string root = TryFindRepoRoot();
            if (string.IsNullOrEmpty(root))
            {
                Assert.Fail("Could not locate ERA repository root (set ERA_ROOT or run within repo tree).");
            }
            return root;
        }

        public static string TryFindRepoRoot()
        {
            string envRoot = Environment.GetEnvironmentVariable("ERA_ROOT");
            if (!string.IsNullOrEmpty(envRoot) && Directory.Exists(envRoot))
            {
                return Path.GetFullPath(envRoot);
            }

            List<string> candidates = new List<string>();
            string asmDir = GetExecutingAssemblyDir();
            if (!string.IsNullOrEmpty(asmDir))
            {
                candidates.Add(asmDir);
            }
            if (!string.IsNullOrEmpty(AppDomain.CurrentDomain.BaseDirectory))
            {
                candidates.Add(AppDomain.CurrentDomain.BaseDirectory);
            }
            if (!string.IsNullOrEmpty(Environment.CurrentDirectory))
            {
                candidates.Add(Environment.CurrentDirectory);
            }

            for (int c = 0; c < candidates.Count; c++)
            {
                string found = WalkUpForRepoRoot(candidates[c], 8);
                if (!string.IsNullOrEmpty(found))
                {
                    return found;
                }
            }

            return null;
        }

        public static ToolResult RunTool(string toolName, string workingDir, params string[] args)
        {
            string normalized = NormalizeToolName(toolName);
            bool isErac = string.Equals(normalized, "erac", StringComparison.Ordinal);

            string dllName = isErac ? "Era.Compiler.dll" : "Era.Vm.dll";
            string runtimeConfigName = isErac ? "Era.Compiler.runtimeconfig.json" : "Era.Vm.runtimeconfig.json";
            string apphostBase = isErac ? "Era.Compiler" : "Era.Vm";
            string legacyExe = isErac ? "erac.exe" : "era.exe";
            string cmdName = isErac ? "erac.cmd" : "era.cmd";
            string projSubdir = isErac ? Path.Combine("compiler", "m1") : "vm";
            bool isWindows = Path.DirectorySeparatorChar == '\\';
            string apphostName = isWindows ? (apphostBase + ".exe") : apphostBase;

            string fileName = null;
            string[] invocationArgs = args ?? new string[0];
            bool invokeViaComSpec = false;

            // 1. ERA_M1_BIN_DIR override
            string envDir = Environment.GetEnvironmentVariable("ERA_M1_BIN_DIR");
            if (!string.IsNullOrEmpty(envDir) && Directory.Exists(envDir))
            {
                string envDll = Path.Combine(envDir, dllName);
                string envApphost = Path.Combine(envDir, apphostName);
                string envLegacyExe = Path.Combine(envDir, legacyExe);
                string envCmd = Path.Combine(envDir, cmdName);

                if (File.Exists(envDll))
                {
                    fileName = ResolveDotnetHost();
                    invocationArgs = PrependArg(envDll, invocationArgs);
                }
                else if (File.Exists(envApphost))
                {
                    fileName = envApphost;
                }
                else if (File.Exists(envLegacyExe))
                {
                    fileName = envLegacyExe;
                }
                else if (isWindows && File.Exists(envCmd))
                {
                    fileName = envCmd;
                    invokeViaComSpec = true;
                }
            }

            // 2. Adjacent to running test assembly (SDK build: dotnet <dll> directly, no .cmd/PowerShell)
            if (fileName == null)
            {
                List<string> probeDirs = new List<string>();
                string asmDir = GetExecutingAssemblyDir();
                if (!string.IsNullOrEmpty(asmDir))
                {
                    probeDirs.Add(asmDir);
                }
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(baseDir) &&
                    (asmDir == null || !string.Equals(Path.GetFullPath(baseDir), Path.GetFullPath(asmDir), StringComparison.OrdinalIgnoreCase)))
                {
                    probeDirs.Add(baseDir);
                }

                for (int i = 0; i < probeDirs.Count; i++)
                {
                    string dir = probeDirs[i];
                    string dllPath = Path.Combine(dir, dllName);
                    string rcPath = Path.Combine(dir, runtimeConfigName);
                    if (File.Exists(dllPath) && File.Exists(rcPath))
                    {
                        fileName = ResolveDotnetHost();
                        invocationArgs = PrependArg(dllPath, invocationArgs);
                        break;
                    }
                    string apphostPath = Path.Combine(dir, apphostName);
                    if (File.Exists(apphostPath))
                    {
                        fileName = apphostPath;
                        break;
                    }
                }
            }

            string repoRoot = TryFindRepoRoot();

            // 3. Windows Add-Type / legacy script fallback (<repoRoot>\<tool>.cmd)
            if (fileName == null && isWindows && !string.IsNullOrEmpty(repoRoot))
            {
                string cmdPath = Path.Combine(repoRoot, cmdName);
                if (File.Exists(cmdPath))
                {
                    fileName = cmdPath;
                    invokeViaComSpec = true;
                }
            }

            // 4. Repo build/m1 or project bin fallback
            if (fileName == null && !string.IsNullOrEmpty(repoRoot))
            {
                string buildExe = Path.Combine(Path.Combine(Path.Combine(repoRoot, "build"), "m1"), legacyExe);
                if (File.Exists(buildExe))
                {
                    fileName = buildExe;
                }
                else
                {
                    string[] configs = new string[] { "Release", "Debug" };
                    for (int i = 0; i < configs.Length; i++)
                    {
                        string binDir = Path.Combine(Path.Combine(Path.Combine(Path.Combine(repoRoot, projSubdir), "bin"), configs[i]), "net10.0");
                        string dllPath = Path.Combine(binDir, dllName);
                        string rcPath = Path.Combine(binDir, runtimeConfigName);
                        if (File.Exists(dllPath) && File.Exists(rcPath))
                        {
                            fileName = ResolveDotnetHost();
                            invocationArgs = PrependArg(dllPath, invocationArgs);
                            break;
                        }
                    }
                }
            }

            if (string.IsNullOrEmpty(fileName))
            {
                Assert.Fail("Could not locate tool '" + toolName + "' (checked ERA_M1_BIN_DIR, test assembly directory, and repo root).");
            }

            ProcessStartInfo psi = new ProcessStartInfo();
            if (invokeViaComSpec)
            {
                string comspec = Environment.GetEnvironmentVariable("ComSpec");
                psi.FileName = string.IsNullOrEmpty(comspec) ? "cmd.exe" : comspec;
                string inner = "\"" + fileName + "\"";
                if (invocationArgs != null && invocationArgs.Length > 0)
                {
                    inner = inner + " " + JoinArgs(invocationArgs);
                }
                psi.Arguments = "/c \"" + inner + "\"";
            }
            else
            {
                psi.FileName = fileName;
                psi.Arguments = JoinArgs(invocationArgs);
            }

            psi.WorkingDirectory = string.IsNullOrEmpty(workingDir) ? Environment.CurrentDirectory : workingDir;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            using (Process proc = Process.Start(psi))
            {
                Assert.NotNull(proc, "Failed to start " + fileName);

                string stdOut = string.Empty;
                Exception outEx = null;
                Thread outThread = new Thread(delegate()
                {
                    try
                    {
                        stdOut = proc.StandardOutput.ReadToEnd();
                    }
                    catch (Exception ex)
                    {
                        outEx = ex;
                    }
                });
                outThread.Start();

                string stdErr = proc.StandardError.ReadToEnd();
                bool exited = proc.WaitForExit(60000);
                if (!exited)
                {
                    try
                    {
                        proc.Kill();
                    }
                    catch
                    {
                    }
                    outThread.Join(1000);
                    Assert.Fail(toolName + " timed out after 60s");
                }
                outThread.Join();
                if (outEx != null)
                {
                    throw outEx;
                }

                return new ToolResult(proc.ExitCode, stdOut, stdErr);
            }
        }

        private static string NormalizeToolName(string toolName)
        {
            if (string.IsNullOrEmpty(toolName))
            {
                Assert.Fail("Tool name must not be empty.");
                return null;
            }
            string baseName = toolName.Trim();
            if (baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                baseName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            {
                baseName = baseName.Substring(0, baseName.Length - 4);
            }
            if (string.Equals(baseName, "erac", StringComparison.OrdinalIgnoreCase))
            {
                return "erac";
            }
            if (string.Equals(baseName, "era", StringComparison.OrdinalIgnoreCase))
            {
                return "era";
            }
            Assert.Fail("Unknown tool name: " + toolName);
            return null;
        }

        private static string GetExecutingAssemblyDir()
        {
            try
            {
                string loc = typeof(TestRunner).Assembly.Location;
                if (!string.IsNullOrEmpty(loc))
                {
                    return Path.GetDirectoryName(loc);
                }
            }
            catch
            {
            }
            return null;
        }

        private static string WalkUpForRepoRoot(string startDir, int maxParentLevels)
        {
            if (string.IsNullOrEmpty(startDir))
            {
                return null;
            }
            string current;
            try
            {
                current = Path.GetFullPath(startDir);
            }
            catch
            {
                return null;
            }

            for (int depth = 0; depth <= maxParentLevels && !string.IsNullOrEmpty(current); depth++)
            {
                if (Directory.Exists(Path.Combine(current, "stdlib")) &&
                    Directory.Exists(Path.Combine(current, "bytecode")))
                {
                    return current;
                }
                DirectoryInfo parent = Directory.GetParent(current);
                current = parent != null ? parent.FullName : null;
            }
            return null;
        }

        private static string ResolveDotnetHost()
        {
            string hostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (!string.IsNullOrEmpty(hostPath) && File.Exists(hostPath))
            {
                return hostPath;
            }

            bool isWindows = Path.DirectorySeparatorChar == '\\';
            string exeName = isWindows ? "dotnet.exe" : "dotnet";
            string pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathEnv))
            {
                string[] parts = pathEnv.Split(Path.PathSeparator);
                for (int i = 0; i < parts.Length; i++)
                {
                    string dir = parts[i];
                    if (string.IsNullOrEmpty(dir))
                    {
                        continue;
                    }
                    dir = dir.Trim().Trim('"');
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

        private static string[] PrependArg(string first, string[] rest)
        {
            int len = rest != null ? rest.Length : 0;
            string[] combined = new string[len + 1];
            combined[0] = first;
            for (int i = 0; i < len; i++)
            {
                combined[i + 1] = rest[i];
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
    }
}
