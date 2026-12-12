using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Era.M1.Bytecode;
using Era.M1.Loader;

namespace Era.M1.Vm
{
    public static class EraMain
    {
        private const string UsageText = "Usage: era [--profile] [--max-steps <N>] <file>";

        public static int Main(string[] args)
        {
            bool enableProfile = false;
            bool hasMaxSteps = false;
            long maxSteps = VirtualMachine.DefaultMaxExecutionSteps;
            string inputPath = null;

            if (args == null || args.Length == 0)
            {
                Console.Error.WriteLine(UsageText);
                return 2;
            }

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--profile", StringComparison.Ordinal))
                {
                    if (enableProfile)
                    {
                        Console.Error.WriteLine("era: error: duplicate '--profile' option");
                        Console.Error.WriteLine(UsageText);
                        return 2;
                    }
                    enableProfile = true;
                }
                else if (string.Equals(arg, "--max-steps", StringComparison.Ordinal))
                {
                    if (hasMaxSteps)
                    {
                        Console.Error.WriteLine("era: error: duplicate '--max-steps' option");
                        Console.Error.WriteLine(UsageText);
                        return 2;
                    }
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("era: error: missing value after '--max-steps'");
                        Console.Error.WriteLine(UsageText);
                        return 2;
                    }
                    string rawSteps = args[++i];
                    long parsedSteps;
                    if (!TryParsePositiveSteps(rawSteps, out parsedSteps))
                    {
                        Console.Error.WriteLine("era: error: invalid '--max-steps' value: " + (rawSteps ?? string.Empty));
                        Console.Error.WriteLine(UsageText);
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
                        Console.Error.WriteLine(UsageText);
                        return 2;
                    }
                    string rawSteps = arg.Substring("--max-steps=".Length);
                    long parsedSteps;
                    if (!TryParsePositiveSteps(rawSteps, out parsedSteps))
                    {
                        Console.Error.WriteLine("era: error: invalid '--max-steps' value: " + rawSteps);
                        Console.Error.WriteLine(UsageText);
                        return 2;
                    }
                    hasMaxSteps = true;
                    maxSteps = parsedSteps;
                }
                else if (arg != null && arg.Length > 0 && arg[0] == '-')
                {
                    Console.Error.WriteLine("era: unknown option: " + arg);
                    Console.Error.WriteLine(UsageText);
                    return 2;
                }
                else if (string.IsNullOrEmpty(arg))
                {
                    Console.Error.WriteLine("era: error: empty argument");
                    Console.Error.WriteLine(UsageText);
                    return 2;
                }
                else if (inputPath != null)
                {
                    Console.Error.WriteLine("era: error: unexpected argument: " + arg);
                    Console.Error.WriteLine(UsageText);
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
                Console.Error.WriteLine(UsageText);
                return 2;
            }

            string resolvedPath = ResolveBytecodePath(inputPath);
            if (resolvedPath == null)
            {
                Console.Error.WriteLine("era: error: file not found: " + inputPath);
                Console.Error.WriteLine(UsageText);
                return 2;
            }

            ErabModule module = null;
            VirtualMachine vm = null;
            try
            {
                module = ErabReader.Read(resolvedPath);
                ErabValidator.Validate(module);
                vm = new VirtualMachine(module, Console.Out, VirtualMachine.DefaultMaxCallDepth, maxSteps);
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
            catch (VmRuntimeException ex)
            {
                Console.Error.WriteLine("era: runtime error: " + ex.Message);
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

        private static string ResolveBytecodePath(string inputPath)
        {
            if (string.IsNullOrEmpty(inputPath))
            {
                return null;
            }

            if (File.Exists(inputPath))
            {
                return inputPath;
            }

            if (!inputPath.EndsWith(".erab", StringComparison.OrdinalIgnoreCase))
            {
                string withExt = inputPath + ".erab";
                if (File.Exists(withExt))
                {
                    return withExt;
                }
            }

            return null;
        }
    }
}
