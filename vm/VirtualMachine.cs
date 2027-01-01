using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Era.M1.Bytecode;
using Era.M1.Gc;
using Era.M1.Loader;

namespace Era.M1.Vm
{
    public delegate string CompilerCheckCallback(string fileName, string sourceCode);
    public delegate int CompilerBuildCallback(string sourcePath, string outPath);

    public static class EdkToolBridge
    {
        public static CompilerCheckCallback InProcessCheck;
        public static CompilerBuildCallback InProcessBuild;
    }

    public enum RuntimeErrorKind
    {
        None = 0,
        IndexOutOfRange = 1,
        DivisionByZero = 2,
        NullReference = 3,
        StackOverflow = 4,
        StepLimit = 5,
        IntegerParse = 6
    }

    public class VmRuntimeException : Exception
    {
        public string RawMessage { get; private set; }
        public string SourceFile { get; private set; }
        public int SourceLine { get; private set; }
        public string SourceLineText { get; private set; }
        public string CallChain { get; private set; }
        public string Hint { get; private set; }
        public RuntimeErrorKind ErrorKind { get; private set; }
        internal bool IsEnriched { get; private set; }

        public bool HasSourceLocation
        {
            get { return !string.IsNullOrEmpty(SourceFile) && SourceLine > 0; }
        }

        public VmRuntimeException(string message)
            : this(message, RuntimeErrorKind.None, null, null)
        {
        }

        public VmRuntimeException(string message, Exception innerException)
            : this(message, RuntimeErrorKind.None, null, innerException)
        {
        }

        internal VmRuntimeException(string message, RuntimeErrorKind kind, string hint)
            : this(message, kind, hint, null)
        {
        }

        internal VmRuntimeException(string message, RuntimeErrorKind kind, string hint, Exception innerException)
            : base(message, innerException)
        {
            RawMessage = message ?? string.Empty;
            ErrorKind = kind;
            Hint = hint;
            IsEnriched = false;
        }

        internal VmRuntimeException(
            string formattedBody,
            string rawMessage,
            string sourceFile,
            int sourceLine,
            string sourceLineText,
            string callChain,
            string hint,
            RuntimeErrorKind kind,
            Exception innerException)
            : base(formattedBody, innerException)
        {
            RawMessage = rawMessage ?? string.Empty;
            SourceFile = sourceFile;
            SourceLine = sourceLine;
            SourceLineText = sourceLineText;
            CallChain = callChain;
            Hint = hint;
            ErrorKind = kind;
            IsEnriched = true;
        }

        public virtual string FormatForCli()
        {
            if (HasSourceLocation)
            {
                return "era: runtime error " + Message;
            }
            return "era: runtime error: " + RawMessage;
        }

        internal static string BuildReadableBody(
            string sourceFile,
            int sourceLine,
            string sourceLineText,
            string message,
            string callChain,
            string hint)
        {
            var sb = new StringBuilder();
            sb.Append("in ");
            sb.Append(sourceFile);
            sb.Append(':');
            sb.Append(sourceLine.ToString(CultureInfo.InvariantCulture));

            if (sourceLineText != null)
            {
                sb.Append('\n');
                sb.AppendFormat(CultureInfo.InvariantCulture, "  {0,4} | {1}", sourceLine, sourceLineText);
            }

            if (!string.IsNullOrEmpty(message))
            {
                sb.Append('\n');
                sb.Append(message);
            }

            if (!string.IsNullOrEmpty(callChain))
            {
                sb.Append("\nCall stack:\n");
                sb.Append(callChain);
            }

            if (!string.IsNullOrEmpty(hint))
            {
                sb.Append("\nHint: ");
                sb.Append(hint);
            }

            return sb.ToString();
        }
    }

    public sealed class VmExitException : VmRuntimeException
    {
        public int ExitCode { get; private set; }

        public VmExitException(int exitCode)
            : base("Program exited with code " + exitCode)
        {
            ExitCode = exitCode;
        }
    }

    public sealed class VmUncaughtException : VmRuntimeException
    {
        public string ErrorTypeName { get; private set; }
        public string ErrorMessage { get; private set; }
        public string EraStackTrace { get; private set; }

        public VmUncaughtException(string errorTypeName, string errorMessage, string eraStackTrace)
            : base(FormatUncaughtMessage(errorTypeName, errorMessage, eraStackTrace))
        {
            ErrorTypeName = errorTypeName ?? "Error";
            ErrorMessage = errorMessage ?? string.Empty;
            EraStackTrace = eraStackTrace ?? string.Empty;
        }

        internal VmUncaughtException(
            string errorTypeName,
            string errorMessage,
            string eraStackTrace,
            string sourceFile,
            int sourceLine,
            string sourceLineText,
            string hint)
            : base(
                BuildReadableBody(
                    sourceFile,
                    sourceLine,
                    sourceLineText,
                    FormatUncaughtHeader(errorTypeName, errorMessage),
                    eraStackTrace,
                    hint),
                FormatUncaughtHeader(errorTypeName, errorMessage),
                sourceFile,
                sourceLine,
                sourceLineText,
                eraStackTrace,
                hint,
                string.Equals(errorTypeName, "NullReferenceError", StringComparison.Ordinal) ? RuntimeErrorKind.NullReference : RuntimeErrorKind.None,
                null)
        {
            ErrorTypeName = errorTypeName ?? "Error";
            ErrorMessage = errorMessage ?? string.Empty;
            EraStackTrace = eraStackTrace ?? string.Empty;
        }

        public override string FormatForCli()
        {
            if (HasSourceLocation)
            {
                return "era: runtime error " + Message;
            }
            return "era: " + Message;
        }

        private static string FormatUncaughtHeader(string typeName, string msg)
        {
            string resolvedType = string.IsNullOrEmpty(typeName) ? "Error" : typeName;
            return string.IsNullOrEmpty(msg)
                ? ("Uncaught " + resolvedType)
                : ("Uncaught " + resolvedType + ": " + msg);
        }

        private static string FormatUncaughtMessage(string typeName, string msg, string stackTrace)
        {
            string header = FormatUncaughtHeader(typeName, msg);
            if (!string.IsNullOrEmpty(stackTrace))
            {
                return header + "\n" + stackTrace;
            }
            return header;
        }
    }

    public sealed class VmProfiler
    {
        public readonly long[] FunctionCalls;
        public long TotalSteps { get; internal set; }
        public long LoopBackEdges { get; internal set; }
        public long SyscallCount { get; internal set; }
        public long IndirectCallCount { get; internal set; }

        public VmProfiler(int functionCount)
        {
            FunctionCalls = new long[Math.Max(0, functionCount)];
        }
    }

    public interface IVmHost
    {
        double ClockMillis();
        double ClockNanos();
        string GetEnv(string name);
        int ArgCount { get; }
        string GetArg(int index);
        string ReadLine();
        int ReadByte();
        void WriteByte(int value);
        bool FileExists(string path);
        string ReadFileText(string path);
        void WriteFileText(string path, string content);
        void AppendFileText(string path, string content);
        bool DeleteFile(string path);
        byte[] ReadFileBytes(string path);
        void WriteFileBytes(string path, byte[] bytes);
        double NextRandom();
    }

    public sealed class DefaultVmHost : IVmHost
    {
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private readonly string[] _args;
        private readonly TextReader _stdin;
        private readonly Random _random = new Random();

        public DefaultVmHost()
            : this(new string[0], Console.In)
        {
        }

        public DefaultVmHost(string[] programArgs, TextReader stdin)
        {
            _args = programArgs ?? new string[0];
            _stdin = stdin ?? Console.In;
        }

        public double ClockMillis()
        {
            return (DateTime.UtcNow - UnixEpoch).TotalMilliseconds;
        }

        public double ClockNanos()
        {
            return (double)Stopwatch.GetTimestamp() * 1000000000.0 / (double)Stopwatch.Frequency;
        }

        public string GetEnv(string name)
        {
            return Environment.GetEnvironmentVariable(name);
        }

        public int ArgCount
        {
            get { return _args.Length; }
        }

        public string GetArg(int index)
        {
            if (index < 0 || index >= _args.Length)
            {
                throw new VmRuntimeException("Program argument index out of bounds.");
            }
            return _args[index] ?? string.Empty;
        }

        public string ReadLine()
        {
            return _stdin.ReadLine();
        }

        public int ReadByte()
        {
            return _stdin.Read();
        }

        public void WriteByte(int value)
        {
            byte[] b = new byte[] { unchecked((byte)value) };
            Console.OpenStandardOutput().Write(b, 0, 1);
        }

        public bool FileExists(string path)
        {
            return File.Exists(path);
        }

        public string ReadFileText(string path)
        {
            return File.ReadAllText(path, Encoding.UTF8);
        }

        public void WriteFileText(string path, string content)
        {
            File.WriteAllText(path, content ?? string.Empty, new UTF8Encoding(false));
        }

        public void AppendFileText(string path, string content)
        {
            File.AppendAllText(path, content ?? string.Empty, new UTF8Encoding(false));
        }

        public bool DeleteFile(string path)
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }

        public byte[] ReadFileBytes(string path)
        {
            return File.ReadAllBytes(path);
        }

        public void WriteFileBytes(string path, byte[] bytes)
        {
            File.WriteAllBytes(path, bytes ?? new byte[0]);
        }

        public double NextRandom()
        {
            return _random.NextDouble();
        }
    }

    public sealed class VirtualMachine
    {
        public const int DefaultMaxCallDepth = 4096;
        public const long DefaultMaxExecutionSteps = 10000000L;
        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private readonly ErabModule _module;
        private readonly TextWriter _stdout;
        private readonly IVmHost _host;
        private readonly int _maxCallDepth;
        private readonly long _maxExecutionSteps;
        private readonly GcHeap _heap;
        private readonly VmProfiler _profiler;
        private readonly List<EraValue> _pinnedRoots = new List<EraValue>();
        private CosmosRuntimePolicy _cosmosPolicy;
        private NebulaBridgeRegistry _nebulaBridge;
        private Dictionary<long, int> _nebulaHandleOwners;
        private string _sourceSearchDir;

        public VirtualMachine(ErabModule module)
            : this(module, Console.Out, DefaultMaxCallDepth, DefaultMaxExecutionSteps)
        {
        }

        public VirtualMachine(ErabModule module, TextWriter stdout)
            : this(module, stdout, DefaultMaxCallDepth, DefaultMaxExecutionSteps)
        {
        }

        public VirtualMachine(ErabModule module, TextWriter stdout, int maxCallDepth)
            : this(module, stdout, maxCallDepth, DefaultMaxExecutionSteps)
        {
        }

        public VirtualMachine(ErabModule module, TextWriter stdout, int maxCallDepth, long maxExecutionSteps)
            : this(module, stdout, maxCallDepth, maxExecutionSteps, GcHeap.DefaultCollectionThreshold)
        {
        }

        public VirtualMachine(ErabModule module, TextWriter stdout, int maxCallDepth, long maxExecutionSteps, int gcThreshold)
            : this(module, stdout, maxCallDepth, maxExecutionSteps, gcThreshold, new DefaultVmHost())
        {
        }

        public VirtualMachine(ErabModule module, TextWriter stdout, IVmHost host)
            : this(module, stdout, DefaultMaxCallDepth, DefaultMaxExecutionSteps, GcHeap.DefaultCollectionThreshold, host)
        {
        }

        public VirtualMachine(ErabModule module, TextWriter stdout, int maxCallDepth, long maxExecutionSteps, int gcThreshold, IVmHost host)
            : this(module, stdout, maxCallDepth, maxExecutionSteps, gcThreshold, host, null)
        {
        }

        public VirtualMachine(ErabModule module, TextWriter stdout, int maxCallDepth, long maxExecutionSteps, int gcThreshold, IVmHost host, CosmosRuntimePolicy cosmosPolicy)
        {
            if (module == null) throw new ArgumentNullException("module");
            if (stdout == null) throw new ArgumentNullException("stdout");
            if (maxCallDepth <= 0) throw new ArgumentOutOfRangeException("maxCallDepth", "Maximum call depth must be positive.");
            if (maxExecutionSteps <= 0) throw new ArgumentOutOfRangeException("maxExecutionSteps", "Maximum execution steps must be positive.");

            _module = module;
            _stdout = stdout;
            _host = host ?? new DefaultVmHost();
            _maxCallDepth = maxCallDepth;
            _maxExecutionSteps = maxExecutionSteps;
            _heap = new GcHeap(gcThreshold);
            int fnCount = module.Functions != null ? module.Functions.Count : 0;
            _profiler = new VmProfiler(fnCount);
            _cosmosPolicy = cosmosPolicy;
        }

        public CosmosRuntimePolicy CosmosPolicy
        {
            get { return _cosmosPolicy; }
            set { _cosmosPolicy = value; }
        }

        public NebulaBridgeRegistry NebulaBridge
        {
            get { return _nebulaBridge; }
            set { _nebulaBridge = value; }
        }

        public string SourceSearchDirectory
        {
            get { return _sourceSearchDir; }
            set { _sourceSearchDir = value; }
        }

        private NebulaBridgeRegistry EnsureNebulaBridge()
        {
            if (_nebulaBridge == null)
            {
                _nebulaBridge = new NebulaBridgeRegistry(_cosmosPolicy ?? new CosmosRuntimePolicy());
            }
            return _nebulaBridge;
        }

        private void CleanupNebulaResources()
        {
            _heap.ReleaseAllExternalHandles();
            if (_nebulaHandleOwners != null)
            {
                _nebulaHandleOwners.Clear();
            }
            if (_nebulaBridge != null)
            {
                NebulaBridgeRegistry bridge = _nebulaBridge;
                _nebulaBridge = null;
                bridge.Dispose();
            }
        }

        public GcHeap Heap
        {
            get { return _heap; }
        }

        public VmProfiler Profiler
        {
            get { return _profiler; }
        }

        public void DisposeResources()
        {
            _pinnedRoots.Clear();
            CleanupNebulaResources();
        }

        public void ValidateModule()
        {
            ErabValidator.Validate(_module);
        }

        public int FindFunctionIndex(string name)
        {
            if (string.IsNullOrEmpty(name) || _module.Functions == null || _module.Symbols == null)
            {
                return -1;
            }
            int suffixMatch = -1;
            int suffixCount = 0;
            string dotSuffix = "." + name;
            string colonSuffix = "::" + name;
            string normalizedInput = name.Replace(".", "::");
            for (int i = 0; i < _module.Functions.Count; i++)
            {
                FunctionEntry fn = _module.Functions[i];
                if (fn == null || fn.NameSymIdx >= (uint)_module.Symbols.Count)
                {
                    continue;
                }
                string sym = _module.Symbols[(int)fn.NameSymIdx];
                if (string.IsNullOrEmpty(sym))
                {
                    continue;
                }
                if (string.Equals(sym, name, StringComparison.Ordinal) ||
                    string.Equals(sym, normalizedInput, StringComparison.Ordinal))
                {
                    return i;
                }
                if (sym.EndsWith(colonSuffix, StringComparison.Ordinal) ||
                    sym.EndsWith(dotSuffix, StringComparison.Ordinal))
                {
                    suffixMatch = i;
                    suffixCount++;
                }
            }
            return suffixCount == 1 ? suffixMatch : -1;
        }

        public FunctionEntry GetFunctionEntry(int funcIndex)
        {
            if (_module.Functions == null || funcIndex < 0 || funcIndex >= _module.Functions.Count)
            {
                return null;
            }
            return _module.Functions[funcIndex];
        }

        public EraValue InvokeInit(int funcIndex)
        {
            EraValue result = ExecuteFrame(funcIndex, new EraValue[0], true);
            if (result.Kind == ValueKind.ObjectRef && result.ObjectId >= 0)
            {
                _pinnedRoots.Add(result);
            }
            return result;
        }

        public string InvokeHttpHandler(int funcIndex, bool hasState, EraValue stateArg, string method, string path, string body)
        {
            int argCount = hasState ? 4 : 3;
            List<EraValue> rootsForAlloc = new List<EraValue>(4);
            RootScanner allocScanner = delegate(RootVisitor visit)
            {
                for (int i = 0; i < _pinnedRoots.Count; i++)
                {
                    EraValue p = _pinnedRoots[i];
                    if (p.Kind == ValueKind.ObjectRef && p.ObjectId >= 0)
                    {
                        visit(p);
                    }
                }
                for (int i = 0; i < rootsForAlloc.Count; i++)
                {
                    EraValue r = rootsForAlloc[i];
                    if (r.Kind == ValueKind.ObjectRef && r.ObjectId >= 0)
                    {
                        visit(r);
                    }
                }
            };
            int mId = _heap.AllocateString(method ?? string.Empty, allocScanner);
            EraValue mVal = EraValue.FromObject(mId);
            rootsForAlloc.Add(mVal);
            int pId = _heap.AllocateString(path ?? string.Empty, allocScanner);
            EraValue pVal = EraValue.FromObject(pId);
            rootsForAlloc.Add(pVal);
            int bId = _heap.AllocateString(body ?? string.Empty, allocScanner);
            EraValue bVal = EraValue.FromObject(bId);
            rootsForAlloc.Add(bVal);

            EraValue[] args = new EraValue[argCount];
            int idx = 0;
            if (hasState)
            {
                args[idx++] = stateArg;
            }
            args[idx++] = mVal;
            args[idx++] = pVal;
            args[idx++] = bVal;

            EraValue ret = ExecuteFrame(funcIndex, args, true);
            if (ret.Kind == ValueKind.ObjectRef && !ret.IsNull)
            {
                EraStringObj sObj;
                if (_heap.TryGetManaged<EraStringObj>(ret.ObjectId, out sObj))
                {
                    return sObj.Value;
                }
            }
            throw new VmRuntimeException("HTTP handler must return a non-null String.");
        }

        public void Execute()
        {
            ErabValidator.Validate(_module);
            ExecuteCore();
        }

        internal void ExecuteUnvalidated()
        {
            ExecuteCore();
        }

        private void ExecuteCore()
        {
            ExecuteFrame(_module.EntryFuncIndex, null, false);
        }

        private EraValue ExecuteFrame(int entryFuncIndex, EraValue[] initialArgs, bool keepResourcesAlive)
        {
            List<ConstantEntry> constants = _module.Constants;
            List<FunctionEntry> functions = _module.Functions;
            List<Instruction> instructions = _module.Instructions;

            if (functions == null || constants == null || instructions == null)
            {
                throw new VmRuntimeException("Module contains uninitialized section list.");
            }

            if (entryFuncIndex == -1)
            {
                return EraValue.Void();
            }

            if (entryFuncIndex < -1 || entryFuncIndex >= functions.Count)
            {
                throw new VmRuntimeException("EntryFuncIndex is out of range.");
            }

            FunctionEntry entryFunc = functions[entryFuncIndex];
            if (entryFunc == null)
            {
                throw new VmRuntimeException("Entry function entry is null.");
            }

            if ((ulong)entryFunc.CodeOffset + (ulong)entryFunc.CodeLength > (ulong)instructions.Count)
            {
                throw new VmRuntimeException("Entry function code slice exceeds instruction stream length.");
            }

            bool isV11 = _module.MinorVersion >= ErabModule.V11MinorVersion;
            bool isV12 = _module.MinorVersion >= ErabModule.V12MinorVersion;
            bool isV13 = _module.MinorVersion >= ErabModule.V13MinorVersion;
            bool isV14 = _module.MinorVersion >= ErabModule.V14MinorVersion;
            bool isV15 = _module.MinorVersion >= ErabModule.V15MinorVersion;
            bool isV17 = _module.MinorVersion >= ErabModule.V17MinorVersion;
            bool hasLineTable = _module.MinorVersion >= ErabModule.V16MinorVersion && _module.LineTables != null && _module.LineTables.Count > 0;
            bool hasCatchableHandlers = isV14 && _module.ExceptionHandlers != null && _module.ExceptionHandlers.Count > 0;
            List<CallFrame> frames = new List<CallFrame>(64);
            CallFrame entryFrame = new CallFrame(entryFuncIndex, entryFunc, 0, false);
            if (initialArgs != null)
            {
                if (initialArgs.Length > entryFrame.Registers.Length)
                {
                    throw new VmRuntimeException("Argument count exceeds entry function register count.");
                }
                for (int ai = 0; ai < initialArgs.Length; ai++)
                {
                    entryFrame.Registers[ai] = initialArgs[ai];
                }
            }
            frames.Add(entryFrame);
            if (entryFuncIndex >= 0 && entryFuncIndex < _profiler.FunctionCalls.Length)
            {
                _profiler.FunctionCalls[entryFuncIndex]++;
            }
            RootScanner rootScanner = delegate(RootVisitor visit)
            {
                ScanRoots(frames, _pinnedRoots, visit);
            };
            long steps = 0;

            try
            {
            while (frames.Count > 0)
            {
                CallFrame frame = frames[frames.Count - 1];

                if (frame.Ip >= frame.EndIp)
                {
                    throw EnrichRuntimeException(new VmRuntimeException("Instruction pointer fell off end of function"), frames);
                }

                // Fetch before the step-limit check so that, if the limit is hit,
                // frame.LastExecutedIp (Ip - 1) names the instruction that would
                // have run next.
                Instruction ins = instructions[frame.Ip++];

                if (steps >= _maxExecutionSteps)
                {
                    string stepMsg = hasLineTable
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            "Execution step limit exceeded: reached maximum of {0} steps.",
                            _maxExecutionSteps)
                        : "Execution step limit exceeded.";
                    throw EnrichRuntimeException(
                        new VmRuntimeException(stepMsg, RuntimeErrorKind.StepLimit, HintStepLimit),
                        frames);
                }
                steps++;
                _profiler.TotalSteps = steps;

                EraValue[] regs = frame.Registers;

                try
                {
                switch (ins.Op)
                {
                    case Opcode.NOP:
                        break;

                    case Opcode.LOADK:
                        if (ins.B >= constants.Count) throw new VmRuntimeException("LOADK constant index out of bounds.");
                        if (constants[ins.B].Tag != ConstTag.Number) throw new VmRuntimeException("LOADK constant is not a Number.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("LOADK destination register out of bounds.");
                        regs[ins.A] = EraValue.FromNumber(constants[ins.B].NumberValue);
                        break;

                    case Opcode.LOADB:
                        if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("LOADB destination register out of bounds.");
                        if (ins.B > 1) throw new VmRuntimeException("LOADB immediate out of range.");
                        regs[ins.A] = EraValue.FromBool(ins.B != 0);
                        break;

                    case Opcode.LOADNULL:
                        if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("LOADNULL destination register out of bounds.");
                        regs[ins.A] = EraValue.Null();
                        break;

                    case Opcode.LOADS:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.B >= constants.Count) throw new VmRuntimeException("LOADS constant index out of bounds.");
                            ConstantEntry sc = constants[ins.B];
                            if (sc.Tag != ConstTag.Utf8String) throw new VmRuntimeException("LOADS constant is not a Utf8String.");
                            if (_module.Symbols == null || sc.StringSymIdx >= (uint)_module.Symbols.Count) throw new VmRuntimeException("LOADS symbol index out of bounds.");
                            if (ins.A >= regs.Length) throw new VmRuntimeException("LOADS destination register out of bounds.");
                            string text = _module.Symbols[(int)sc.StringSymIdx] ?? string.Empty;
                            int objId = _heap.AllocateString(text, rootScanner);
                            regs[ins.A] = EraValue.FromObject(objId);
                        }
                        break;

                    case Opcode.MOVE:
                        if (ins.B >= regs.Length || ins.A >= regs.Length) throw new VmRuntimeException("MOVE register index out of bounds.");
                        if (isV13)
                        {
                            if (regs[ins.B].Kind == ValueKind.Void)
                            {
                                throw new VmRuntimeException("MOVE source register is uninitialized.");
                            }
                        }
                        else if (isV11)
                        {
                            if (regs[ins.B].Kind != ValueKind.Number && regs[ins.B].Kind != ValueKind.Bool && regs[ins.B].Kind != ValueKind.ObjectRef)
                            {
                                throw new VmRuntimeException("MOVE source register is uninitialized.");
                            }
                        }
                        else if (regs[ins.B].Kind != ValueKind.Number)
                        {
                            throw new VmRuntimeException("MOVE source register does not hold a Number.");
                        }
                        regs[ins.A] = regs[ins.B];
                        break;

                    case Opcode.ADD:
                    case Opcode.SUB:
                    case Opcode.MUL:
                    case Opcode.DIV:
                    case Opcode.MOD:
                        {
                            if (ins.Op == Opcode.MOD && !isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length)
                            {
                                throw new VmRuntimeException(ins.Op + " register index out of bounds.");
                            }
                            if (regs[ins.B].Kind != ValueKind.Number || regs[ins.C].Kind != ValueKind.Number)
                            {
                                throw new VmRuntimeException(ins.Op + " operand register does not hold a Number.");
                            }
                            double l = regs[ins.B].NumberValue;
                            double r = regs[ins.C].NumberValue;
                            if (ins.Op == Opcode.ADD) regs[ins.A] = EraValue.FromNumber(l + r);
                            else if (ins.Op == Opcode.SUB) regs[ins.A] = EraValue.FromNumber(l - r);
                            else if (ins.Op == Opcode.MUL) regs[ins.A] = EraValue.FromNumber(l * r);
                            else if (ins.Op == Opcode.DIV)
                            {
                                if (!isV13 && r == 0.0) throw new VmRuntimeException("Division by zero");
                                regs[ins.A] = EraValue.FromNumber(l / r);
                            }
                            else
                            {
                                if (!isV13 && r == 0.0) throw new VmRuntimeException("Modulo by zero");
                                regs[ins.A] = EraValue.FromNumber(l % r);
                            }
                        }
                        break;

                    case Opcode.NEG:
                        if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("NEG register index out of bounds.");
                        if (regs[ins.B].Kind != ValueKind.Number) throw new VmRuntimeException("NEG source register does not hold a Number.");
                        regs[ins.A] = EraValue.FromNumber(-regs[ins.B].NumberValue);
                        break;

                    case Opcode.NOT:
                        if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("NOT register index out of bounds.");
                        if (regs[ins.B].Kind != ValueKind.Bool) throw new VmRuntimeException("NOT source register does not hold a Bool.");
                        regs[ins.A] = EraValue.FromBool(!regs[ins.B].BoolValue);
                        break;

                    case Opcode.CMPEQ:
                    case Opcode.CMPNE:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length)
                            {
                                throw new VmRuntimeException("Comparison register index out of bounds.");
                            }
                            EraValue lv = regs[ins.B];
                            EraValue rv = regs[ins.C];
                            if ((lv.Kind != ValueKind.Number && lv.Kind != ValueKind.Bool && lv.Kind != ValueKind.ObjectRef) || lv.Kind != rv.Kind)
                            {
                                throw new VmRuntimeException("Equality comparison operand kind mismatch.");
                            }
                            bool eq;
                            if (lv.Kind == ValueKind.Number)
                            {
                                eq = (lv.NumberValue == rv.NumberValue);
                            }
                            else if (lv.Kind == ValueKind.Bool)
                            {
                                eq = (lv.BoolValue == rv.BoolValue);
                            }
                            else
                            {
                                eq = AreObjectsEqual(lv, rv);
                            }
                            regs[ins.A] = EraValue.FromBool(ins.Op == Opcode.CMPEQ ? eq : !eq);
                        }
                        break;

                    case Opcode.CMPLT:
                    case Opcode.CMPLE:
                    case Opcode.CMPGT:
                    case Opcode.CMPGE:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length)
                            {
                                throw new VmRuntimeException("Comparison register index out of bounds.");
                            }
                            if (regs[ins.B].Kind != ValueKind.Number || regs[ins.C].Kind != ValueKind.Number)
                            {
                                throw new VmRuntimeException("Numeric comparison operand does not hold a Number.");
                            }
                            double lv = regs[ins.B].NumberValue;
                            double rv = regs[ins.C].NumberValue;
                            bool cmp;
                            if (ins.Op == Opcode.CMPLT) cmp = lv < rv;
                            else if (ins.Op == Opcode.CMPLE) cmp = lv <= rv;
                            else if (ins.Op == Opcode.CMPGT) cmp = lv > rv;
                            else cmp = lv >= rv;
                            regs[ins.A] = EraValue.FromBool(cmp);
                        }
                        break;

                    case Opcode.JMP:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            uint targetLocalIp = (uint)ins.B | ((uint)ins.C << 16);
                            if (targetLocalIp >= frame.Function.CodeLength)
                            {
                                throw new VmRuntimeException("JMP target out of bounds.");
                            }
                            int nextIp = (int)(frame.Function.CodeOffset + targetLocalIp);
                            if (nextIp < frame.Ip) _profiler.LoopBackEdges++;
                            frame.Ip = nextIp;
                        }
                        break;

                    case Opcode.JMP_IF_FALSE:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length) throw new VmRuntimeException("JMP_IF_FALSE condition register out of bounds.");
                            if (regs[ins.A].Kind != ValueKind.Bool) throw new VmRuntimeException("JMP_IF_FALSE condition does not hold a Bool.");
                            uint targetLocalIp = (uint)ins.B | ((uint)ins.C << 16);
                            if (targetLocalIp >= frame.Function.CodeLength)
                            {
                                throw new VmRuntimeException("JMP_IF_FALSE target out of bounds.");
                            }
                            if (!regs[ins.A].BoolValue)
                            {
                                int nextIp = (int)(frame.Function.CodeOffset + targetLocalIp);
                                if (nextIp < frame.Ip) _profiler.LoopBackEdges++;
                                frame.Ip = nextIp;
                            }
                        }
                        break;

                    case Opcode.CALL:
                        {
                            if (frames.Count >= _maxCallDepth)
                            {
                                string ovMsg;
                                if (hasLineTable)
                                {
                                    string targetName = (ins.B < functions.Count && functions[ins.B] != null)
                                        ? GetFunctionDisplayName(ins.B, functions[ins.B])
                                        : null;
                                    ovMsg = !string.IsNullOrEmpty(targetName)
                                        ? string.Format(
                                            CultureInfo.InvariantCulture,
                                            "Call stack overflow while calling '{0}': call depth reached limit of {1}.",
                                            targetName,
                                            _maxCallDepth)
                                        : string.Format(
                                            CultureInfo.InvariantCulture,
                                            "Call stack overflow: call depth reached limit of {0}.",
                                            _maxCallDepth);
                                }
                                else
                                {
                                    ovMsg = "Call stack overflow";
                                }
                                throw new VmRuntimeException(ovMsg, RuntimeErrorKind.StackOverflow, HintStackOverflow);
                            }
                            if (ins.B >= functions.Count) throw new VmRuntimeException("CALL target function index out of bounds.");

                            FunctionEntry callee = functions[ins.B];
                            if (callee == null) throw new VmRuntimeException("CALL target function entry is null.");
                            if ((ulong)callee.CodeOffset + (ulong)callee.CodeLength > (ulong)instructions.Count)
                            {
                                throw new VmRuntimeException("CALL target function code slice exceeds instruction stream length.");
                            }

                            bool validRet = callee.ReturnKind == ReturnKind.Void || callee.ReturnKind == ReturnKind.Number ||
                                (isV11 && (callee.ReturnKind == ReturnKind.Bool || callee.ReturnKind == ReturnKind.ObjectRef)) ||
                                (isV13 && (callee.ReturnKind == ReturnKind.Int32 || callee.ReturnKind == ReturnKind.Int64 || callee.ReturnKind == ReturnKind.Float32));
                            if (!validRet) throw new VmRuntimeException("CALL target function has invalid ReturnKind.");

                            if (ins.Aux != callee.Arity) throw new VmRuntimeException("CALL argument count does not match callee arity.");
                            if (ins.Aux > callee.RegisterCount) throw new VmRuntimeException("CALL argument count exceeds callee register count.");

                            bool hasRet = callee.ReturnKind != ReturnKind.Void;
                            if (hasRet && ins.A >= regs.Length) throw new VmRuntimeException("CALL return register out of bounds.");
                            if ((int)ins.C + (int)ins.Aux > regs.Length) throw new VmRuntimeException("CALL argument register range out of bounds.");

                            for (int i = 0; i < ins.Aux; i++)
                            {
                                ValueKind expected = GetExpectedArgKind(callee, i);
                                if (regs[ins.C + i].Kind != expected)
                                {
                                    throw new VmRuntimeException("CALL argument register kind mismatch.");
                                }
                            }

                            CallFrame calleeFrame = new CallFrame(ins.B, callee, ins.A, hasRet);
                            for (int i = 0; i < ins.Aux; i++)
                            {
                                calleeFrame.Registers[i] = regs[ins.C + i];
                            }

                            if (ins.B < _profiler.FunctionCalls.Length) _profiler.FunctionCalls[ins.B]++;
                            frames.Add(calleeFrame);
                        }
                        break;

                    case Opcode.RET:
                        {
                            if (ins.Aux > 1) throw new VmRuntimeException("RET Aux must be 0 or 1.");
                            byte expectedAux = frame.Function.ReturnKind == ReturnKind.Void ? (byte)0 : (byte)1;
                            if (ins.Aux != expectedAux) throw new VmRuntimeException("RET Aux does not match function ReturnKind.");

                            if (ins.Aux == 1)
                            {
                                if (ins.A >= regs.Length) throw new VmRuntimeException("RET value register out of bounds.");
                                ValueKind expectedRet = MapReturnKind(frame.Function.ReturnKind);
                                if (regs[ins.A].Kind != expectedRet)
                                {
                                    throw new VmRuntimeException("RET value register kind mismatch.");
                                }
                            }

                            EraValue retVal = (ins.Aux == 1) ? regs[ins.A] : EraValue.Void();
                            CallFrame popped = frames[frames.Count - 1];
                            popped.ClearRegisters();
                            frames.RemoveAt(frames.Count - 1);

                            if (frames.Count == 0) return retVal;

                            if (popped.HasReturnRegister && ins.Aux == 1)
                            {
                                EraValue[] callerRegs = frames[frames.Count - 1].Registers;
                                if (popped.ReturnRegister >= callerRegs.Length) throw new VmRuntimeException("CALL return register out of bounds.");
                                callerRegs[popped.ReturnRegister] = retVal;
                            }
                        }
                        break;

                    case Opcode.PRINT:
                        if (ins.A >= regs.Length) throw new VmRuntimeException("PRINT register index out of bounds.");
                        if (regs[ins.A].Kind != ValueKind.Number) throw new VmRuntimeException("PRINT register does not hold a Number.");
                        BuiltinPrint.PrintNumber(regs[ins.A].NumberValue, _stdout);
                        break;

                    case Opcode.PRINT_BOOL:
                        if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("PRINT_BOOL register index out of bounds.");
                        if (regs[ins.A].Kind != ValueKind.Bool) throw new VmRuntimeException("PRINT_BOOL register does not hold a Bool.");
                        BuiltinPrint.PrintBool(regs[ins.A].BoolValue, _stdout);
                        break;

                    case Opcode.PRINT_STR:
                        if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("PRINT_STR register index out of bounds.");
                        if (regs[ins.A].Kind != ValueKind.ObjectRef) throw new VmRuntimeException("PRINT_STR register does not hold an ObjectRef.");
                        if (regs[ins.A].IsNull)
                        {
                            BuiltinPrint.PrintText("null", _stdout);
                        }
                        else
                        {
                            EraStringObj sObj = RequireManaged<EraStringObj>(regs[ins.A], "PRINT_STR requires a string object.");
                            BuiltinPrint.PrintText(sObj.Value, _stdout);
                        }
                        break;

                    case Opcode.PRINT_OBJ:
                        if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("PRINT_OBJ register index out of bounds.");
                        if (regs[ins.A].Kind != ValueKind.ObjectRef) throw new VmRuntimeException("PRINT_OBJ register does not hold an ObjectRef.");
                        BuiltinPrint.PrintText(FormatObjectSummary(regs[ins.A]), _stdout);
                        break;

                    case Opcode.STRCONCAT:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length) throw new VmRuntimeException("STRCONCAT register index out of bounds.");
                            EraStringObj left = RequireNonNullString(
                                regs[ins.B],
                                hasLineTable ? "Null reference: left operand of string concatenation is null." : "STRCONCAT left operand is null or not a string.",
                                "STRCONCAT left operand is null or not a string.",
                                hasLineTable);
                            EraStringObj right = RequireNonNullString(
                                regs[ins.C],
                                hasLineTable ? "Null reference: right operand of string concatenation is null." : "STRCONCAT right operand is null or not a string.",
                                "STRCONCAT right operand is null or not a string.",
                                hasLineTable);
                            string combined = left.Value + right.Value;
                            int newId = _heap.AllocateString(combined, rootScanner);
                            regs[ins.A] = EraValue.FromObject(newId);
                        }
                        break;

                    case Opcode.STRLEN:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("STRLEN register index out of bounds.");
                            EraStringObj sObj = RequireNonNullString(
                                regs[ins.B],
                                "Null reference: cannot get length of a null string.",
                                "STRLEN target is null or not a string.",
                                hasLineTable);
                            regs[ins.A] = EraValue.FromNumber(Encoding.UTF8.GetByteCount(sObj.Value));
                        }
                        break;

                    case Opcode.STRBYTE:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length) throw new VmRuntimeException("STRBYTE register index out of bounds.");
                            EraStringObj sObj = RequireNonNullString(
                                regs[ins.B],
                                "Null reference: cannot read byte from a null string.",
                                "STRBYTE target is null or not a string.",
                                hasLineTable);
                            byte[] utf8 = Encoding.UTF8.GetBytes(sObj.Value);
                            int index = ReadIndexOperandDetailed(regs[ins.C], utf8.Length, "String index out of bounds.", "string", hasLineTable);
                            regs[ins.A] = EraValue.FromNumber(utf8[index]);
                        }
                        break;

                    case Opcode.STRSLICE:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || (int)ins.C + 1 >= regs.Length) throw new VmRuntimeException("STRSLICE register index out of bounds.");
                            EraStringObj sObj = RequireNonNullString(
                                regs[ins.B],
                                "Null reference: cannot slice a null string.",
                                "STRSLICE target is null or not a string.",
                                hasLineTable);
                            byte[] utf8 = Encoding.UTF8.GetBytes(sObj.Value);
                            int start = ReadRangeEndpointDetailed(regs[ins.C], utf8.Length, "String slice start out of bounds.", "start", -1, utf8.Length, hasLineTable);
                            int count = ReadRangeEndpointDetailed(regs[ins.C + 1], utf8.Length - start, "String slice length out of bounds.", "length", start, utf8.Length, hasLineTable);
                            string sliced = Encoding.UTF8.GetString(utf8, start, count);
                            int newId = _heap.AllocateString(sliced, rootScanner);
                            regs[ins.A] = EraValue.FromObject(newId);
                        }
                        break;

                    case Opcode.NEWLIST:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length) throw new VmRuntimeException("NEWLIST destination register out of bounds.");
                            ValueKind elemKind = RequireValidElementKind(ins.Aux, isV13, "NEWLIST");
                            int newId = _heap.AllocateManaged(new EraListObj(elemKind), rootScanner);
                            regs[ins.A] = EraValue.FromObject(newId);
                        }
                        break;

                    case Opcode.LISTADD:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("LISTADD register index out of bounds.");
                            ValueKind elemKind = RequireValidElementKind(ins.Aux, isV13, "LISTADD");
                            EraListObj list = RequireNonNullManaged<EraListObj>(
                                regs[ins.A],
                                "Null reference: cannot add item to a null list.",
                                "LISTADD target is null or not a List.",
                                hasLineTable);
                            if (list.ElementKind != ValueKind.Void && list.ElementKind != elemKind)
                            {
                                throw new VmRuntimeException("LISTADD element kind does not match list type.");
                            }
                            if (regs[ins.B].Kind != elemKind)
                            {
                                throw new VmRuntimeException("LISTADD value register kind mismatch.");
                            }
                            list.Items.Add(regs[ins.B]);
                        }
                        break;

                    case Opcode.LISTGET:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length) throw new VmRuntimeException("LISTGET register index out of bounds.");
                            ValueKind elemKind = RequireValidElementKind(ins.Aux, isV13, "LISTGET");
                            EraListObj list = RequireNonNullManaged<EraListObj>(
                                regs[ins.B],
                                "Null reference: cannot get item from a null list.",
                                "LISTGET target is null or not a List.",
                                hasLineTable);
                            if (list.ElementKind != ValueKind.Void && list.ElementKind != elemKind)
                            {
                                throw new VmRuntimeException("LISTGET element kind does not match list type.");
                            }
                            int index = ReadIndexOperandDetailed(regs[ins.C], list.Items.Count, "List index out of bounds.", "list", hasLineTable);
                            EraValue item = list.Items[index];
                            if (item.Kind != elemKind)
                            {
                                throw new VmRuntimeException("LISTGET stored element kind mismatch.");
                            }
                            regs[ins.A] = item;
                        }
                        break;

                    case Opcode.LISTSET:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length) throw new VmRuntimeException("LISTSET register index out of bounds.");
                            ValueKind elemKind = RequireValidElementKind(ins.Aux, isV13, "LISTSET");
                            EraListObj list = RequireNonNullManaged<EraListObj>(
                                regs[ins.A],
                                "Null reference: cannot set item on a null list.",
                                "LISTSET target is null or not a List.",
                                hasLineTable);
                            if (list.ElementKind != ValueKind.Void && list.ElementKind != elemKind)
                            {
                                throw new VmRuntimeException("LISTSET element kind does not match list type.");
                            }
                            int index = ReadIndexOperandDetailed(regs[ins.B], list.Items.Count, "List index out of bounds.", "list", hasLineTable);
                            if (regs[ins.C].Kind != elemKind)
                            {
                                throw new VmRuntimeException("LISTSET value register kind mismatch.");
                            }
                            list.Items[index] = regs[ins.C];
                        }
                        break;

                    case Opcode.LISTLEN:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("LISTLEN register index out of bounds.");
                            EraListObj list = RequireNonNullManaged<EraListObj>(
                                regs[ins.B],
                                "Null reference: cannot get length of a null list.",
                                "LISTLEN target is null or not a List.",
                                hasLineTable);
                            regs[ins.A] = EraValue.FromNumber(list.Items.Count);
                        }
                        break;

                    case Opcode.NEWOBJ:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length) throw new VmRuntimeException("NEWOBJ destination register out of bounds.");
                            if (_module.Types == null || ins.B >= _module.Types.Count) throw new VmRuntimeException("NEWOBJ type index out of bounds.");
                            ErabTypeDesc td = _module.Types[ins.B];
                            if (td == null || td.Fields == null) throw new VmRuntimeException("NEWOBJ type descriptor is null.");
                            EraInstanceObj inst = new EraInstanceObj(ins.B, td.Fields.Count);
                            for (int f = 0; f < td.Fields.Count; f++)
                            {
                                inst.Fields[f] = DefaultFieldValue(td.Fields[f].Kind);
                            }
                            int newId = _heap.AllocateManaged(inst, rootScanner);
                            regs[ins.A] = EraValue.FromObject(newId);
                        }
                        break;

                    case Opcode.GETFIELD:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("GETFIELD register index out of bounds.");
                            ValueKind fieldKind = RequireValidElementKind(ins.Aux, isV13, "GETFIELD");
                            EraInstanceObj inst = RequireNonNullManaged<EraInstanceObj>(
                                regs[ins.B],
                                "Null reference: cannot read field on a null object.",
                                "GETFIELD target is null or not an object instance.",
                                hasLineTable);
                            if (ins.C >= inst.Fields.Length) throw new VmRuntimeException("Field index out of bounds.");
                            EraValue val = inst.Fields[ins.C];
                            if (val.Kind != fieldKind) throw new VmRuntimeException("GETFIELD kind mismatch.");
                            regs[ins.A] = val;
                        }
                        break;

                    case Opcode.SETFIELD:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.C >= regs.Length) throw new VmRuntimeException("SETFIELD register index out of bounds.");
                            ValueKind fieldKind = RequireValidElementKind(ins.Aux, isV13, "SETFIELD");
                            EraInstanceObj inst = RequireNonNullManaged<EraInstanceObj>(
                                regs[ins.A],
                                "Null reference: cannot set field on a null object.",
                                "SETFIELD target is null or not an object instance.",
                                hasLineTable);
                            if (ins.B >= inst.Fields.Length) throw new VmRuntimeException("Field index out of bounds.");
                            if (regs[ins.C].Kind != fieldKind) throw new VmRuntimeException("SETFIELD value register kind mismatch.");
                            if (_module.Types != null && inst.TypeId >= 0 && inst.TypeId < _module.Types.Count)
                            {
                                ErabTypeDesc td = _module.Types[inst.TypeId];
                                if (td != null && td.Fields != null && ins.B < td.Fields.Count && td.Fields[ins.B].Kind != (ErabValueKind)ins.Aux)
                                {
                                    throw new VmRuntimeException("SETFIELD field kind mismatch.");
                                }
                            }
                            inst.Fields[ins.B] = regs[ins.C];
                            if (_nebulaBridge != null && fieldKind == ValueKind.Int64)
                            {
                                long rawHandle = regs[ins.C].Int64Value;
                                if (NebulaBridgeRegistry.IsHandleValue(rawHandle) && _nebulaBridge.IsOpen(rawHandle))
                                {
                                    BindNebulaHandleToObject(regs[ins.A].ObjectId, rawHandle);
                                }
                            }
                        }
                        break;

                    case Opcode.SYSCALL:
                        {
                            if (!isV12) throw new VmRuntimeException("Unknown opcode.");
                            _profiler.SyscallCount++;
                            ExecuteSyscall(ins, regs, isV13, isV14, isV15, hasLineTable, rootScanner);
                        }
                        break;

                    case Opcode.MKCLOSURE:
                        {
                            if (!isV12) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.B >= functions.Count) throw new VmRuntimeException("MKCLOSURE target function out of bounds.");
                            if (ins.A >= regs.Length) throw new VmRuntimeException("MKCLOSURE destination register out of bounds.");
                            if (ins.Aux > 0 && (int)ins.C + (int)ins.Aux > regs.Length) throw new VmRuntimeException("MKCLOSURE capture range out of bounds.");
                            EraValue[] captures = new EraValue[ins.Aux];
                            for (int k = 0; k < ins.Aux; k++)
                            {
                                EraValue cv = regs[ins.C + k];
                                if (cv.Kind == ValueKind.Void) throw new VmRuntimeException("MKCLOSURE capture register is uninitialized.");
                                captures[k] = cv;
                            }
                            int closureId = _heap.AllocateManaged(new EraClosureObj(ins.B, captures), rootScanner);
                            regs[ins.A] = EraValue.FromObject(closureId);
                        }
                        break;

                    case Opcode.CALL_INDIRECT:
                        {
                            if (!isV12) throw new VmRuntimeException("Unknown opcode.");
                            if (frames.Count >= _maxCallDepth)
                            {
                                string ovMsg = hasLineTable
                                    ? string.Format(
                                        CultureInfo.InvariantCulture,
                                        "Call stack overflow: call depth reached limit of {0}.",
                                        _maxCallDepth)
                                    : "Call stack overflow";
                                throw new VmRuntimeException(ovMsg, RuntimeErrorKind.StackOverflow, HintStackOverflow);
                            }
                            if (_module.Signatures == null || ins.Aux >= _module.Signatures.Count) throw new VmRuntimeException("CALL_INDIRECT signature out of bounds.");
                            if (ins.B >= regs.Length) throw new VmRuntimeException("CALL_INDIRECT closure register out of bounds.");

                            ErabFuncSig sig = _module.Signatures[ins.Aux];
                            EraClosureObj closure = RequireNonNullManaged<EraClosureObj>(
                                regs[ins.B],
                                "Null reference: cannot invoke a null function value.",
                                "CALL_INDIRECT target is null or not a closure.",
                                hasLineTable);
                            if (closure.FuncIndex < 0 || closure.FuncIndex >= functions.Count) throw new VmRuntimeException("CALL_INDIRECT closure function index out of bounds.");

                            FunctionEntry callee = functions[closure.FuncIndex];
                            if (callee == null) throw new VmRuntimeException("CALL_INDIRECT target function entry is null.");
                            if ((ulong)callee.CodeOffset + (ulong)callee.CodeLength > (ulong)instructions.Count)
                            {
                                throw new VmRuntimeException("CALL_INDIRECT code slice out of bounds.");
                            }
                            if (callee.ReturnKind != sig.ReturnKind || callee.Arity != 1 + sig.ParamKinds.Length)
                            {
                                throw new VmRuntimeException("CALL_INDIRECT closure signature mismatch.");
                            }
                            if (callee.RegisterCount < callee.Arity) throw new VmRuntimeException("CALL_INDIRECT callee registers less than arity.");

                            bool hasRet = sig.ReturnKind != ReturnKind.Void;
                            if (hasRet && ins.A >= regs.Length) throw new VmRuntimeException("CALL_INDIRECT return register out of bounds.");
                            if ((int)ins.C + sig.ParamKinds.Length > regs.Length) throw new VmRuntimeException("CALL_INDIRECT argument range out of bounds.");

                            if (GetExpectedArgKind(callee, 0) != ValueKind.ObjectRef) throw new VmRuntimeException("Closure env parameter mismatch.");
                            for (int i = 0; i < sig.ParamKinds.Length; i++)
                            {
                                ValueKind expected = GetExpectedArgKind(callee, 1 + i);
                                if (regs[ins.C + i].Kind != expected)
                                {
                                    throw new VmRuntimeException("CALL_INDIRECT argument register kind mismatch.");
                                }
                            }

                            CallFrame calleeFrame = new CallFrame(closure.FuncIndex, callee, ins.A, hasRet);
                            calleeFrame.Registers[0] = regs[ins.B];
                            for (int i = 0; i < sig.ParamKinds.Length; i++)
                            {
                                calleeFrame.Registers[1 + i] = regs[ins.C + i];
                            }

                            _profiler.IndirectCallCount++;
                            if (closure.FuncIndex < _profiler.FunctionCalls.Length) _profiler.FunctionCalls[closure.FuncIndex]++;
                            frames.Add(calleeFrame);
                        }
                        break;

                    case Opcode.GETCAPTURE:
                        {
                            if (!isV12) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("GETCAPTURE register out of bounds.");
                            ValueKind expected = RequireValidElementKind(ins.Aux, isV13, "GETCAPTURE");
                            EraClosureObj closure = RequireNonNullManaged<EraClosureObj>(
                                regs[ins.B],
                                "Null reference: cannot read capture from a null closure.",
                                "GETCAPTURE target is null or not a closure.",
                                hasLineTable);
                            if (ins.C >= closure.Captures.Length) throw new VmRuntimeException("Closure capture index out of bounds.");
                            EraValue val = closure.Captures[ins.C];
                            if (val.Kind != expected) throw new VmRuntimeException("Closure capture kind mismatch.");
                            regs[ins.A] = val;
                        }
                        break;

                    case Opcode.LOADI32:
                        if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("LOADI32 destination register out of bounds.");
                        regs[ins.A] = EraValue.FromInt32(unchecked((int)((uint)ins.B | ((uint)ins.C << 16))));
                        break;

                    case Opcode.LOADI64:
                        if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.B >= constants.Count) throw new VmRuntimeException("LOADI64 constant index out of bounds.");
                        if (constants[ins.B].Tag != ConstTag.Int64) throw new VmRuntimeException("LOADI64 constant is not an Int64.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("LOADI64 destination register out of bounds.");
                        regs[ins.A] = EraValue.FromInt64(constants[ins.B].Int64Value);
                        break;

                    case Opcode.LOADF32:
                        if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.B >= constants.Count) throw new VmRuntimeException("LOADF32 constant index out of bounds.");
                        if (constants[ins.B].Tag != ConstTag.Float32) throw new VmRuntimeException("LOADF32 constant is not a Float32.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("LOADF32 destination register out of bounds.");
                        regs[ins.A] = EraValue.FromFloat32(constants[ins.B].Float32Value);
                        break;

                    case Opcode.ADDI:
                    case Opcode.SUBI:
                    case Opcode.MULI:
                    case Opcode.DIVI:
                    case Opcode.MODI:
                        {
                            if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length)
                            {
                                throw new VmRuntimeException(ins.Op + " register index out of bounds.");
                            }
                            if (regs[ins.B].Kind != ValueKind.Int32 || regs[ins.C].Kind != ValueKind.Int32)
                            {
                                throw new VmRuntimeException(ins.Op + " operand register does not hold an Int32.");
                            }
                            int l = regs[ins.B].Int32Value;
                            int r = regs[ins.C].Int32Value;
                            if (ins.Op == Opcode.ADDI) regs[ins.A] = EraValue.FromInt32(unchecked(l + r));
                            else if (ins.Op == Opcode.SUBI) regs[ins.A] = EraValue.FromInt32(unchecked(l - r));
                            else if (ins.Op == Opcode.MULI) regs[ins.A] = EraValue.FromInt32(unchecked(l * r));
                            else if (ins.Op == Opcode.DIVI)
                            {
                                if (r == 0)
                                {
                                    string msg = hasLineTable
                                        ? string.Format(CultureInfo.InvariantCulture, "Division by zero ({0} / 0).", l)
                                        : "Division by zero";
                                    throw new VmRuntimeException(msg, RuntimeErrorKind.DivisionByZero, HintDivisionByZero);
                                }
                                int q = (l == int.MinValue && r == -1) ? int.MinValue : (l / r);
                                regs[ins.A] = EraValue.FromInt32(q);
                            }
                            else
                            {
                                if (r == 0)
                                {
                                    string msg = hasLineTable
                                        ? string.Format(CultureInfo.InvariantCulture, "Modulo by zero ({0} % 0).", l)
                                        : "Modulo by zero";
                                    throw new VmRuntimeException(msg, RuntimeErrorKind.DivisionByZero, HintModuloByZero);
                                }
                                int rem = (l == int.MinValue && r == -1) ? 0 : (l % r);
                                regs[ins.A] = EraValue.FromInt32(rem);
                            }
                        }
                        break;

                    case Opcode.NEGI:
                        if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("NEGI register index out of bounds.");
                        if (regs[ins.B].Kind != ValueKind.Int32) throw new VmRuntimeException("NEGI source register does not hold an Int32.");
                        regs[ins.A] = EraValue.FromInt32(unchecked(-regs[ins.B].Int32Value));
                        break;

                    case Opcode.ADDL:
                    case Opcode.SUBL:
                    case Opcode.MULL:
                    case Opcode.DIVL:
                    case Opcode.MODL:
                        {
                            if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length)
                            {
                                throw new VmRuntimeException(ins.Op + " register index out of bounds.");
                            }
                            if (regs[ins.B].Kind != ValueKind.Int64 || regs[ins.C].Kind != ValueKind.Int64)
                            {
                                throw new VmRuntimeException(ins.Op + " operand register does not hold an Int64.");
                            }
                            long l = regs[ins.B].Int64Value;
                            long r = regs[ins.C].Int64Value;
                            if (ins.Op == Opcode.ADDL) regs[ins.A] = EraValue.FromInt64(unchecked(l + r));
                            else if (ins.Op == Opcode.SUBL) regs[ins.A] = EraValue.FromInt64(unchecked(l - r));
                            else if (ins.Op == Opcode.MULL) regs[ins.A] = EraValue.FromInt64(unchecked(l * r));
                            else if (ins.Op == Opcode.DIVL)
                            {
                                if (r == 0L)
                                {
                                    string msg = hasLineTable
                                        ? string.Format(CultureInfo.InvariantCulture, "Division by zero ({0} / 0).", l)
                                        : "Division by zero";
                                    throw new VmRuntimeException(msg, RuntimeErrorKind.DivisionByZero, HintDivisionByZero);
                                }
                                long q = (l == long.MinValue && r == -1L) ? long.MinValue : (l / r);
                                regs[ins.A] = EraValue.FromInt64(q);
                            }
                            else
                            {
                                if (r == 0L)
                                {
                                    string msg = hasLineTable
                                        ? string.Format(CultureInfo.InvariantCulture, "Modulo by zero ({0} % 0).", l)
                                        : "Modulo by zero";
                                    throw new VmRuntimeException(msg, RuntimeErrorKind.DivisionByZero, HintModuloByZero);
                                }
                                long rem = (l == long.MinValue && r == -1L) ? 0L : (l % r);
                                regs[ins.A] = EraValue.FromInt64(rem);
                            }
                        }
                        break;

                    case Opcode.NEGL:
                        if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("NEGL register index out of bounds.");
                        if (regs[ins.B].Kind != ValueKind.Int64) throw new VmRuntimeException("NEGL source register does not hold an Int64.");
                        regs[ins.A] = EraValue.FromInt64(unchecked(-regs[ins.B].Int64Value));
                        break;

                    case Opcode.ADDF:
                    case Opcode.SUBF:
                    case Opcode.MULF:
                    case Opcode.DIVF:
                    case Opcode.MODF:
                        {
                            if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length)
                            {
                                throw new VmRuntimeException(ins.Op + " register index out of bounds.");
                            }
                            if (regs[ins.B].Kind != ValueKind.Float32 || regs[ins.C].Kind != ValueKind.Float32)
                            {
                                throw new VmRuntimeException(ins.Op + " operand register does not hold a Float32.");
                            }
                            float l = regs[ins.B].Float32Value;
                            float r = regs[ins.C].Float32Value;
                            if (ins.Op == Opcode.ADDF) regs[ins.A] = EraValue.FromFloat32(l + r);
                            else if (ins.Op == Opcode.SUBF) regs[ins.A] = EraValue.FromFloat32(l - r);
                            else if (ins.Op == Opcode.MULF) regs[ins.A] = EraValue.FromFloat32(l * r);
                            else if (ins.Op == Opcode.DIVF) regs[ins.A] = EraValue.FromFloat32(l / r);
                            else regs[ins.A] = EraValue.FromFloat32(l % r);
                        }
                        break;

                    case Opcode.NEGF:
                        if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("NEGF register index out of bounds.");
                        if (regs[ins.B].Kind != ValueKind.Float32) throw new VmRuntimeException("NEGF source register does not hold a Float32.");
                        regs[ins.A] = EraValue.FromFloat32(-regs[ins.B].Float32Value);
                        break;

                    case Opcode.CMPEQ_I:
                    case Opcode.CMPNE_I:
                    case Opcode.CMPLT_I:
                    case Opcode.CMPLE_I:
                    case Opcode.CMPGT_I:
                    case Opcode.CMPGE_I:
                        {
                            if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length) throw new VmRuntimeException("Comparison register index out of bounds.");
                            if (regs[ins.B].Kind != ValueKind.Int32 || regs[ins.C].Kind != ValueKind.Int32) throw new VmRuntimeException("Int32 comparison operand kind mismatch.");
                            int l = regs[ins.B].Int32Value;
                            int r = regs[ins.C].Int32Value;
                            bool cmp;
                            if (ins.Op == Opcode.CMPEQ_I) cmp = l == r;
                            else if (ins.Op == Opcode.CMPNE_I) cmp = l != r;
                            else if (ins.Op == Opcode.CMPLT_I) cmp = l < r;
                            else if (ins.Op == Opcode.CMPLE_I) cmp = l <= r;
                            else if (ins.Op == Opcode.CMPGT_I) cmp = l > r;
                            else cmp = l >= r;
                            regs[ins.A] = EraValue.FromBool(cmp);
                        }
                        break;

                    case Opcode.CMPEQ_L:
                    case Opcode.CMPNE_L:
                    case Opcode.CMPLT_L:
                    case Opcode.CMPLE_L:
                    case Opcode.CMPGT_L:
                    case Opcode.CMPGE_L:
                        {
                            if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length) throw new VmRuntimeException("Comparison register index out of bounds.");
                            if (regs[ins.B].Kind != ValueKind.Int64 || regs[ins.C].Kind != ValueKind.Int64) throw new VmRuntimeException("Int64 comparison operand kind mismatch.");
                            long l = regs[ins.B].Int64Value;
                            long r = regs[ins.C].Int64Value;
                            bool cmp;
                            if (ins.Op == Opcode.CMPEQ_L) cmp = l == r;
                            else if (ins.Op == Opcode.CMPNE_L) cmp = l != r;
                            else if (ins.Op == Opcode.CMPLT_L) cmp = l < r;
                            else if (ins.Op == Opcode.CMPLE_L) cmp = l <= r;
                            else if (ins.Op == Opcode.CMPGT_L) cmp = l > r;
                            else cmp = l >= r;
                            regs[ins.A] = EraValue.FromBool(cmp);
                        }
                        break;

                    case Opcode.CMPEQ_F:
                    case Opcode.CMPNE_F:
                    case Opcode.CMPLT_F:
                    case Opcode.CMPLE_F:
                    case Opcode.CMPGT_F:
                    case Opcode.CMPGE_F:
                        {
                            if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length) throw new VmRuntimeException("Comparison register index out of bounds.");
                            if (regs[ins.B].Kind != ValueKind.Float32 || regs[ins.C].Kind != ValueKind.Float32) throw new VmRuntimeException("Float32 comparison operand kind mismatch.");
                            float l = regs[ins.B].Float32Value;
                            float r = regs[ins.C].Float32Value;
                            bool cmp;
                            if (ins.Op == Opcode.CMPEQ_F) cmp = l == r;
                            else if (ins.Op == Opcode.CMPNE_F) cmp = l != r;
                            else if (ins.Op == Opcode.CMPLT_F) cmp = l < r;
                            else if (ins.Op == Opcode.CMPLE_F) cmp = l <= r;
                            else if (ins.Op == Opcode.CMPGT_F) cmp = l > r;
                            else cmp = l >= r;
                            regs[ins.A] = EraValue.FromBool(cmp);
                        }
                        break;

                    case Opcode.CONV:
                        {
                            if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("CONV register index out of bounds.");
                            EraValue src = regs[ins.B];
                            switch ((ConvKind)ins.Aux)
                            {
                                case ConvKind.I2L:
                                    if (src.Kind != ValueKind.Int32) throw new VmRuntimeException("CONV I2L source does not hold Int32.");
                                    regs[ins.A] = EraValue.FromInt64((long)src.Int32Value);
                                    break;
                                case ConvKind.I2F:
                                    if (src.Kind != ValueKind.Int32) throw new VmRuntimeException("CONV I2F source does not hold Int32.");
                                    regs[ins.A] = EraValue.FromFloat32((float)src.Int32Value);
                                    break;
                                case ConvKind.I2D:
                                    if (src.Kind != ValueKind.Int32) throw new VmRuntimeException("CONV I2D source does not hold Int32.");
                                    regs[ins.A] = EraValue.FromNumber((double)src.Int32Value);
                                    break;
                                case ConvKind.L2I:
                                    if (src.Kind != ValueKind.Int64) throw new VmRuntimeException("CONV L2I source does not hold Int64.");
                                    regs[ins.A] = EraValue.FromInt32(unchecked((int)src.Int64Value));
                                    break;
                                case ConvKind.L2F:
                                    if (src.Kind != ValueKind.Int64) throw new VmRuntimeException("CONV L2F source does not hold Int64.");
                                    regs[ins.A] = EraValue.FromFloat32((float)src.Int64Value);
                                    break;
                                case ConvKind.L2D:
                                    if (src.Kind != ValueKind.Int64) throw new VmRuntimeException("CONV L2D source does not hold Int64.");
                                    regs[ins.A] = EraValue.FromNumber((double)src.Int64Value);
                                    break;
                                case ConvKind.F2I:
                                    if (src.Kind != ValueKind.Float32) throw new VmRuntimeException("CONV F2I source does not hold Float32.");
                                    regs[ins.A] = EraValue.FromInt32(ConvertFloatToInt32(src.Float32Value));
                                    break;
                                case ConvKind.F2L:
                                    if (src.Kind != ValueKind.Float32) throw new VmRuntimeException("CONV F2L source does not hold Float32.");
                                    regs[ins.A] = EraValue.FromInt64(ConvertFloatToInt64(src.Float32Value));
                                    break;
                                case ConvKind.F2D:
                                    if (src.Kind != ValueKind.Float32) throw new VmRuntimeException("CONV F2D source does not hold Float32.");
                                    regs[ins.A] = EraValue.FromNumber((double)src.Float32Value);
                                    break;
                                case ConvKind.D2I:
                                    if (src.Kind != ValueKind.Number) throw new VmRuntimeException("CONV D2I source does not hold Number.");
                                    regs[ins.A] = EraValue.FromInt32(ConvertDoubleToInt32(src.NumberValue));
                                    break;
                                case ConvKind.D2L:
                                    if (src.Kind != ValueKind.Number) throw new VmRuntimeException("CONV D2L source does not hold Number.");
                                    regs[ins.A] = EraValue.FromInt64(ConvertDoubleToInt64(src.NumberValue));
                                    break;
                                case ConvKind.D2F:
                                    if (src.Kind != ValueKind.Number) throw new VmRuntimeException("CONV D2F source does not hold Number.");
                                    regs[ins.A] = EraValue.FromFloat32((float)src.NumberValue);
                                    break;
                                case ConvKind.I2B:
                                    if (!isV14) throw new VmRuntimeException("Invalid CONV conversion kind.");
                                    if (src.Kind != ValueKind.Int32) throw new VmRuntimeException("CONV I2B source does not hold Int32.");
                                    regs[ins.A] = EraValue.FromInt32((int)unchecked((sbyte)src.Int32Value));
                                    break;
                                case ConvKind.I2S:
                                    if (!isV14) throw new VmRuntimeException("Invalid CONV conversion kind.");
                                    if (src.Kind != ValueKind.Int32) throw new VmRuntimeException("CONV I2S source does not hold Int32.");
                                    regs[ins.A] = EraValue.FromInt32((int)unchecked((short)src.Int32Value));
                                    break;
                                case ConvKind.I2C:
                                    if (!isV14) throw new VmRuntimeException("Invalid CONV conversion kind.");
                                    if (src.Kind != ValueKind.Int32) throw new VmRuntimeException("CONV I2C source does not hold Int32.");
                                    regs[ins.A] = EraValue.FromInt32(src.Int32Value & 0xFFFF);
                                    break;
                                default:
                                    throw new VmRuntimeException("Invalid CONV conversion kind.");
                            }
                        }
                        break;

                    case Opcode.PRINT_I32:
                        if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("PRINT_I32 register index out of bounds.");
                        if (regs[ins.A].Kind != ValueKind.Int32) throw new VmRuntimeException("PRINT_I32 register does not hold an Int32.");
                        BuiltinPrint.PrintInt32(regs[ins.A].Int32Value, _stdout);
                        break;

                    case Opcode.PRINT_I64:
                        if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("PRINT_I64 register index out of bounds.");
                        if (regs[ins.A].Kind != ValueKind.Int64) throw new VmRuntimeException("PRINT_I64 register does not hold an Int64.");
                        BuiltinPrint.PrintInt64(regs[ins.A].Int64Value, _stdout);
                        break;

                    case Opcode.PRINT_F32:
                        if (!isV13) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("PRINT_F32 register index out of bounds.");
                        if (regs[ins.A].Kind != ValueKind.Float32) throw new VmRuntimeException("PRINT_F32 register does not hold a Float32.");
                        BuiltinPrint.PrintFloat(regs[ins.A].Float32Value, _stdout);
                        break;

                    case Opcode.PRINT_CHAR:
                        if (!isV14) throw new VmRuntimeException("Unknown opcode.");
                        if (ins.A >= regs.Length) throw new VmRuntimeException("PRINT_CHAR register index out of bounds.");
                        if (regs[ins.A].Kind != ValueKind.Int32) throw new VmRuntimeException("PRINT_CHAR register does not hold an Int32.");
                        BuiltinPrint.PrintChar(regs[ins.A].Int32Value, _stdout);
                        break;

                    case Opcode.THROW:
                        {
                            if (!isV14) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length) throw new VmRuntimeException("THROW register index out of bounds.");
                            EraValue thrownVal = regs[ins.A];
                            if (thrownVal.Kind != ValueKind.ObjectRef)
                            {
                                throw new VmRuntimeException("THROW register does not hold an ObjectRef.");
                            }
                            if (thrownVal.IsNull)
                            {
                                if (hasCatchableHandlers &&
                                    TryHandleInternalTrap(frames, new VmRuntimeException("Cannot throw null error."), rootScanner))
                                {
                                    break;
                                }
                                throw CreateUncaughtException(thrownVal, frames);
                            }
                            PopulateStackTraceIfEmpty(thrownVal, frames, rootScanner);
                            if (!TryUnwindException(frames, thrownVal))
                            {
                                throw CreateUncaughtException(thrownVal, frames);
                            }
                        }
                        break;

                    case Opcode.ISTYPE:
                        {
                            if (!isV17) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("ISTYPE register index out of bounds.");
                            if (_module.Types == null || ins.C >= _module.Types.Count) throw new VmRuntimeException("ISTYPE type index out of bounds.");
                            EraValue val = regs[ins.B];
                            if (val.Kind != ValueKind.ObjectRef) throw new VmRuntimeException("ISTYPE source register does not hold an ObjectRef.");
                            bool matches = false;
                            if (!val.IsNull)
                            {
                                EraInstanceObj inst;
                                if (_heap.TryGetManaged<EraInstanceObj>(val.ObjectId, out inst) && inst.TypeId == ins.C)
                                {
                                    matches = true;
                                }
                            }
                            regs[ins.A] = EraValue.FromBool(matches);
                        }
                        break;

                    case Opcode.CASTTYPE:
                        {
                            if (!isV17) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("CASTTYPE register index out of bounds.");
                            if (_module.Types == null || ins.C >= _module.Types.Count) throw new VmRuntimeException("CASTTYPE type index out of bounds.");
                            EraValue val = regs[ins.B];
                            if (val.Kind != ValueKind.ObjectRef) throw new VmRuntimeException("CASTTYPE source register does not hold an ObjectRef.");
                            if (val.IsNull)
                            {
                                regs[ins.A] = EraValue.Null();
                                break;
                            }
                            EraInstanceObj inst;
                            if (!_heap.TryGetManaged<EraInstanceObj>(val.ObjectId, out inst) || inst.TypeId != ins.C)
                            {
                                string targetName = GetTypeNameForDiagnostic(ins.C);
                                string actualName = inst != null ? GetTypeNameForDiagnostic(inst.TypeId) : "value";
                                throw new VmRuntimeException(string.Format("Cannot cast instance of '{0}' to '{1}'.", actualName, targetName));
                            }
                            regs[ins.A] = val;
                        }
                        break;

                    case Opcode.HALT:
                        return EraValue.Void();

                    default:
                        throw new VmRuntimeException("Unknown opcode.");
                }
                }
                catch (VmExitException)
                {
                    throw;
                }
                catch (VmUncaughtException)
                {
                    throw;
                }
                catch (NebulaBridgeException nebulaEx)
                {
                    if (!hasCatchableHandlers ||
                        !TryHandleNebulaTrap(frames, nebulaEx, rootScanner))
                    {
                        throw EnrichRuntimeException(
                            new VmRuntimeException("Nebula error (" + nebulaEx.ErrorKind + "): " + nebulaEx.Message, nebulaEx),
                            frames);
                    }
                }
                catch (VmRuntimeException runtimeEx)
                {
                    if (!hasCatchableHandlers ||
                        !TryHandleInternalTrap(frames, runtimeEx, rootScanner))
                    {
                        throw EnrichRuntimeException(runtimeEx, frames);
                    }
                }
            }
            }
            finally
            {
                if (!keepResourcesAlive)
                {
                    CleanupNebulaResources();
                }
            }
            return EraValue.Void();
        }

        private static ValueKind GetExpectedArgKind(FunctionEntry callee, int index)
        {
            if (callee.ParamKinds == null || index >= callee.ParamKinds.Length)
            {
                return ValueKind.Number;
            }
            switch (callee.ParamKinds[index])
            {
                case ErabValueKind.Bool: return ValueKind.Bool;
                case ErabValueKind.ObjectRef: return ValueKind.ObjectRef;
                case ErabValueKind.Int32: return ValueKind.Int32;
                case ErabValueKind.Int64: return ValueKind.Int64;
                case ErabValueKind.Float32: return ValueKind.Float32;
                default: return ValueKind.Number;
            }
        }

        private static ValueKind MapReturnKind(ReturnKind returnKind)
        {
            switch (returnKind)
            {
                case ReturnKind.Bool: return ValueKind.Bool;
                case ReturnKind.ObjectRef: return ValueKind.ObjectRef;
                case ReturnKind.Int32: return ValueKind.Int32;
                case ReturnKind.Int64: return ValueKind.Int64;
                case ReturnKind.Float32: return ValueKind.Float32;
                case ReturnKind.Void: return ValueKind.Void;
                default: return ValueKind.Number;
            }
        }

        private static ValueKind RequireValidElementKind(byte rawKind, bool isV13, string opName)
        {
            if (rawKind == (byte)ErabValueKind.Number) return ValueKind.Number;
            if (rawKind == (byte)ErabValueKind.Bool) return ValueKind.Bool;
            if (rawKind == (byte)ErabValueKind.ObjectRef) return ValueKind.ObjectRef;
            if (isV13)
            {
                if (rawKind == (byte)ErabValueKind.Int32) return ValueKind.Int32;
                if (rawKind == (byte)ErabValueKind.Int64) return ValueKind.Int64;
                if (rawKind == (byte)ErabValueKind.Float32) return ValueKind.Float32;
            }
            throw new VmRuntimeException(opName + " has invalid element/field kind.");
        }

        private static EraValue DefaultFieldValue(ErabValueKind kind)
        {
            switch (kind)
            {
                case ErabValueKind.Bool: return EraValue.FromBool(false);
                case ErabValueKind.ObjectRef: return EraValue.Null();
                case ErabValueKind.Int32: return EraValue.FromInt32(0);
                case ErabValueKind.Int64: return EraValue.FromInt64(0L);
                case ErabValueKind.Float32: return EraValue.FromFloat32(0.0f);
                default: return EraValue.FromNumber(0.0);
            }
        }

        private static int ConvertFloatToInt32(float value)
        {
            if (float.IsNaN(value)) return 0;
            if (value >= 2147483648.0f) return int.MaxValue;
            if (value <= -2147483648.0f) return int.MinValue;
            return (int)value;
        }

        private static long ConvertFloatToInt64(float value)
        {
            if (float.IsNaN(value)) return 0L;
            if (value >= 9223372036854775808.0f) return long.MaxValue;
            if (value <= -9223372036854775808.0f) return long.MinValue;
            return (long)value;
        }

        private static int ConvertDoubleToInt32(double value)
        {
            if (double.IsNaN(value)) return 0;
            if (value >= (double)int.MaxValue) return int.MaxValue;
            if (value <= (double)int.MinValue) return int.MinValue;
            return (int)value;
        }

        private static long ConvertDoubleToInt64(double value)
        {
            if (double.IsNaN(value)) return 0L;
            if (value >= 9223372036854775808.0) return long.MaxValue;
            if (value <= -9223372036854775808.0) return long.MinValue;
            return (long)value;
        }

        private static double CubeRoot(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x) || x == 0.0)
            {
                return x;
            }
            double ax = Math.Abs(x);
            double r = Math.Pow(ax, 1.0 / 3.0);
            if (r > 0.0 && !double.IsInfinity(r))
            {
                r = (2.0 * r + ax / (r * r)) / 3.0;
            }
            return x < 0.0 ? -r : r;
        }

        private static double Hypot(double x, double y)
        {
            if (double.IsInfinity(x) || double.IsInfinity(y))
            {
                return double.PositiveInfinity;
            }
            if (double.IsNaN(x) || double.IsNaN(y))
            {
                return double.NaN;
            }
            double ax = Math.Abs(x);
            double ay = Math.Abs(y);
            double max = ax > ay ? ax : ay;
            double min = ax > ay ? ay : ax;
            if (max == 0.0)
            {
                return 0.0;
            }
            double ratio = min / max;
            return max * Math.Sqrt(1.0 + ratio * ratio);
        }

        private static DateTime EpochMillisToUtcDateTime(long epochMs)
        {
            try
            {
                long ticks = checked(UnixEpochUtc.Ticks + epochMs * TimeSpan.TicksPerMillisecond);
                if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
                {
                    throw new VmRuntimeException("Timestamp out of supported range.");
                }
                return new DateTime(ticks, DateTimeKind.Utc);
            }
            catch (OverflowException ex)
            {
                throw new VmRuntimeException("Timestamp out of supported range.", ex);
            }
        }

        private static int DeterministicStringHash(string s)
        {
            int h = 0;
            for (int i = 0; i < s.Length; i++)
            {
                h = unchecked(h * 31 + s[i]);
            }
            return h;
        }

        private const string HintDivisionByZero =
            "Check that the divisor is not 0 before dividing (for example: 'if divisor != 0 { ... }').";
        private const string HintModuloByZero =
            "Check that the divisor is not 0 before using '%' (for example: 'if divisor != 0 { ... }').";
        private const string HintNullReference =
            "A variable or expression evaluated to 'null' where a value was expected. Initialize it before use, or guard with 'if x != null { ... }'.";
        private const string HintStackOverflow =
            "A function called itself too deeply (often a missing or unreachable base case in recursion). Check your recursive stop condition.";
        private const string HintStepLimit =
            "The program ran more steps than allowed (often an infinite loop whose condition never becomes false). Check your loop exit condition, or pass '--max-steps <N>' if the program legitimately needs more steps.";
        private const string HintStringIndex =
            "String indices start at 0 and must be within 0..length-1 (or 0..length for slice bounds). Check '.length' before indexing or slicing.";
        private const string HintArgIndex =
            "Program argument indices start at 0. Check 'System.argCount()' before calling 'System.arg(index)'.";

        private static string FormatIndexValue(double raw)
        {
            if (double.IsNaN(raw)) return "NaN";
            if (double.IsPositiveInfinity(raw)) return "Infinity";
            if (double.IsNegativeInfinity(raw)) return "-Infinity";
            if (Math.Floor(raw) == raw && raw >= long.MinValue && raw <= long.MaxValue)
            {
                return ((long)raw).ToString(CultureInfo.InvariantCulture);
            }
            return BuiltinPrint.FormatNumber(raw);
        }

        private static string BuildListIndexHint(int listSize)
        {
            if (listSize <= 0)
            {
                return "The list is empty (size 0), so there are no items to access. Add items first or check '.length > 0' before indexing.";
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "Positions in a list start at 0, so valid indices for size {0} are 0..{1}. Check '.length' first, or loop with 'loop each item in list'.",
                listSize,
                listSize - 1);
        }

        private static int ReadIndexOperandDetailed(
            EraValue value,
            int exclusiveUpperBound,
            string legacyOobMessage,
            string subject,
            bool hasLineTable)
        {
            if (value.Kind != ValueKind.Number)
            {
                throw new VmRuntimeException("Index operand does not hold a Number.");
            }
            double raw = value.NumberValue;
            if (double.IsNaN(raw) || double.IsInfinity(raw) || raw < 0.0 || raw >= exclusiveUpperBound || Math.Floor(raw) != raw)
            {
                if (!hasLineTable)
                {
                    throw new VmRuntimeException(legacyOobMessage);
                }

                string idxText = FormatIndexValue(raw);
                if (string.Equals(subject, "list", StringComparison.Ordinal))
                {
                    string msg = string.Format(
                        CultureInfo.InvariantCulture,
                        "List index out of bounds: index {0}, list size {1}.",
                        idxText,
                        exclusiveUpperBound);
                    throw new VmRuntimeException(msg, RuntimeErrorKind.IndexOutOfRange, BuildListIndexHint(exclusiveUpperBound));
                }
                if (string.Equals(subject, "string", StringComparison.Ordinal))
                {
                    string msg = string.Format(
                        CultureInfo.InvariantCulture,
                        "String index out of bounds: index {0}, string length {1}.",
                        idxText,
                        exclusiveUpperBound);
                    throw new VmRuntimeException(msg, RuntimeErrorKind.IndexOutOfRange, HintStringIndex);
                }
                string argMsg = string.Format(
                    CultureInfo.InvariantCulture,
                    "Program argument index out of bounds: index {0}, argument count {1}.",
                    idxText,
                    exclusiveUpperBound);
                throw new VmRuntimeException(argMsg, RuntimeErrorKind.IndexOutOfRange, HintArgIndex);
            }
            return (int)raw;
        }

        private static int ReadRangeEndpointDetailed(
            EraValue value,
            int inclusiveUpperBound,
            string legacyOobMessage,
            string endpointName,
            int startOffset,
            int totalLength,
            bool hasLineTable)
        {
            if (value.Kind != ValueKind.Number)
            {
                throw new VmRuntimeException("Slice operand does not hold a Number.");
            }
            double raw = value.NumberValue;
            if (double.IsNaN(raw) || double.IsInfinity(raw) || raw < 0.0 || raw > inclusiveUpperBound || Math.Floor(raw) != raw)
            {
                if (!hasLineTable)
                {
                    throw new VmRuntimeException(legacyOobMessage);
                }
                string valText = FormatIndexValue(raw);
                string msg = startOffset >= 0
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        "String slice {0} out of bounds: start {1}, {0} {2}, string length {3}.",
                        endpointName,
                        startOffset,
                        valText,
                        totalLength)
                    : string.Format(
                        CultureInfo.InvariantCulture,
                        "String slice {0} out of bounds: {0} {1}, string length {2}.",
                        endpointName,
                        valText,
                        totalLength);
                throw new VmRuntimeException(msg, RuntimeErrorKind.IndexOutOfRange, HintStringIndex);
            }
            return (int)raw;
        }

        private EraStringObj RequireNonNullString(EraValue value, string message)
        {
            return RequireNonNullManaged<EraStringObj>(value, message, message, false);
        }

        private EraStringObj RequireNonNullString(EraValue value, string nullMessage, string legacyMessage, bool hasLineTable)
        {
            return RequireNonNullManaged<EraStringObj>(value, nullMessage, legacyMessage, hasLineTable);
        }

        private T RequireManaged<T>(EraValue value, string message) where T : HeapObject
        {
            return RequireNonNullManaged<T>(value, message, message, false);
        }

        private T RequireNonNullManaged<T>(EraValue value, string nullMessage, string legacyMessage, bool hasLineTable) where T : HeapObject
        {
            if (value.Kind != ValueKind.ObjectRef || value.IsNull)
            {
                if (value.Kind == ValueKind.ObjectRef && value.IsNull)
                {
                    string msg = hasLineTable ? nullMessage : legacyMessage;
                    throw new VmRuntimeException(msg, RuntimeErrorKind.NullReference, HintNullReference);
                }
                throw new VmRuntimeException(legacyMessage);
            }
            T obj;
            if (!_heap.TryGetManaged<T>(value.ObjectId, out obj))
            {
                throw new VmRuntimeException(legacyMessage);
            }
            return obj;
        }

        private bool AreObjectsEqual(EraValue left, EraValue right)
        {
            if (left.IsNull || right.IsNull)
            {
                return left.IsNull && right.IsNull;
            }
            if (left.ObjectId == right.ObjectId)
            {
                return true;
            }
            EraStringObj ls;
            EraStringObj rs;
            if (_heap.TryGetManaged<EraStringObj>(left.ObjectId, out ls) &&
                _heap.TryGetManaged<EraStringObj>(right.ObjectId, out rs))
            {
                return string.Equals(ls.Value, rs.Value, StringComparison.Ordinal);
            }
            return false;
        }

        private string FormatObjectSummary(EraValue value)
        {
            if (value.IsNull)
            {
                return "null";
            }
            EraStringObj sObj;
            if (_heap.TryGetManaged<EraStringObj>(value.ObjectId, out sObj))
            {
                return sObj.Value;
            }
            EraListObj listObj;
            if (_heap.TryGetManaged<EraListObj>(value.ObjectId, out listObj))
            {
                return "[List count=" + listObj.Items.Count + "]";
            }
            EraInstanceObj instObj;
            if (_heap.TryGetManaged<EraInstanceObj>(value.ObjectId, out instObj))
            {
                string typeName = "object";
                if (_module.Types != null && instObj.TypeId >= 0 && instObj.TypeId < _module.Types.Count)
                {
                    ErabTypeDesc td = _module.Types[instObj.TypeId];
                    if (td != null && _module.Symbols != null && td.NameSymIdx < (uint)_module.Symbols.Count)
                    {
                        typeName = _module.Symbols[(int)td.NameSymIdx] ?? "object";
                    }
                }
                return "<" + typeName + ">";
            }
            return "<object#" + value.ObjectId + ">";
        }

        private static void ScanRoots(List<CallFrame> frames, List<EraValue> pinnedRoots, RootVisitor visit)
        {
            if (pinnedRoots != null)
            {
                for (int p = 0; p < pinnedRoots.Count; p++)
                {
                    EraValue pv = pinnedRoots[p];
                    if (pv.Kind == ValueKind.ObjectRef && pv.ObjectId >= 0)
                    {
                        visit(pv);
                    }
                }
            }
            for (int f = 0; f < frames.Count; f++)
            {
                EraValue[] frameRegs = frames[f].Registers;
                if (frameRegs == null) continue;
                for (int r = 0; r < frameRegs.Length; r++)
                {
                    EraValue val = frameRegs[r];
                    if (val.Kind == ValueKind.ObjectRef && val.ObjectId >= 0)
                    {
                        visit(val);
                    }
                }
            }
        }

        private void ExecuteSyscall(Instruction ins, EraValue[] regs, bool isV13, bool isV14, bool isV15, bool hasLineTable, RootScanner rootScanner)
        {
            NativeSyscallDesc desc;
            if (!NativeSyscalls.TryGet(ins.B, out desc))
            {
                throw new VmRuntimeException("Unknown native syscall ID.");
            }
            if (!isV13 && ins.B >= 32)
            {
                throw new VmRuntimeException("Native syscall ID requires .erab v1.3.");
            }
            if (!isV14 && ins.B >= NativeSyscalls.StrFromChar)
            {
                throw new VmRuntimeException("Native syscall ID requires .erab v1.4.");
            }
            if (!isV15 && ins.B >= NativeSyscalls.NebulaOpen)
            {
                throw new VmRuntimeException("Native syscall ID requires .erab v1.5.");
            }
            if (ins.Aux != desc.ParamKinds.Length)
            {
                throw new VmRuntimeException("SYSCALL argument count mismatch.");
            }
            if (desc.ReturnKind != ReturnKind.Void && ins.A >= regs.Length)
            {
                throw new VmRuntimeException("SYSCALL destination register out of bounds.");
            }
            if (ins.Aux > 0 && (int)ins.C + (int)ins.Aux > regs.Length)
            {
                throw new VmRuntimeException("SYSCALL argument register range out of bounds.");
            }
            for (int k = 0; k < desc.ParamKinds.Length; k++)
            {
                ValueKind expected = RequireValidElementKind((byte)desc.ParamKinds[k], isV13, "SYSCALL");
                if (regs[ins.C + k].Kind != expected)
                {
                    throw new VmRuntimeException("SYSCALL argument register kind mismatch.");
                }
            }

            switch (ins.B)
            {
                case NativeSyscalls.SysExit:
                    throw new VmExitException((int)regs[ins.C].NumberValue);

                case NativeSyscalls.SysClockMillis:
                    regs[ins.A] = EraValue.FromNumber(_host.ClockMillis());
                    break;

                case NativeSyscalls.SysClockNanos:
                    regs[ins.A] = EraValue.FromNumber(_host.ClockNanos());
                    break;

                case NativeSyscalls.SysGetenv:
                    {
                        string name = RequireNonNullString(regs[ins.C], "getenv requires non-null string.").Value;
                        string val = _host.GetEnv(name);
                        regs[ins.A] = (val == null) ? EraValue.Null() : EraValue.FromObject(_heap.AllocateString(val, rootScanner));
                    }
                    break;

                case NativeSyscalls.SysArgCount:
                    regs[ins.A] = EraValue.FromNumber(_host.ArgCount);
                    break;

                case NativeSyscalls.SysArgGet:
                    {
                        int idx = ReadIndexOperandDetailed(regs[ins.C], _host.ArgCount, "Program argument index out of bounds.", "arg", hasLineTable);
                        string argVal = _host.GetArg(idx);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(argVal ?? string.Empty, rootScanner));
                    }
                    break;

                case NativeSyscalls.IoPrint:
                    {
                        EraValue v = regs[ins.C];
                        string text = v.IsNull ? "null" : RequireNonNullString(v, "io_print requires string.").Value;
                        _stdout.Write(text);
                    }
                    break;

                case NativeSyscalls.IoReadLine:
                    {
                        string line = _host.ReadLine();
                        regs[ins.A] = (line == null) ? EraValue.Null() : EraValue.FromObject(_heap.AllocateString(line, rootScanner));
                    }
                    break;

                case NativeSyscalls.IoReadByte:
                    regs[ins.A] = EraValue.FromNumber(_host.ReadByte());
                    break;

                case NativeSyscalls.IoWriteByte:
                    _host.WriteByte((int)regs[ins.C].NumberValue);
                    break;

                case NativeSyscalls.FileExists:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_exists requires non-null path.").Value;
                        regs[ins.A] = EraValue.FromBool(_host.FileExists(path));
                    }
                    break;

                case NativeSyscalls.FileReadText:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_read_text requires non-null path.").Value;
                        string text = ExecuteFileIo(delegate() { return _host.ReadFileText(path); });
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(text ?? string.Empty, rootScanner));
                    }
                    break;

                case NativeSyscalls.FileWriteText:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_write_text requires non-null path.").Value;
                        string content = RequireNonNullString(regs[ins.C + 1], "file_write_text requires non-null content.").Value;
                        ExecuteFileIo(delegate() { _host.WriteFileText(path, content); return true; });
                    }
                    break;

                case NativeSyscalls.FileAppendText:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_append_text requires non-null path.").Value;
                        string content = RequireNonNullString(regs[ins.C + 1], "file_append_text requires non-null content.").Value;
                        ExecuteFileIo(delegate() { _host.AppendFileText(path, content); return true; });
                    }
                    break;

                case NativeSyscalls.FileDelete:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_delete requires non-null path.").Value;
                        bool deleted = ExecuteFileIo(delegate() { return _host.DeleteFile(path); });
                        regs[ins.A] = EraValue.FromBool(deleted);
                    }
                    break;

                case NativeSyscalls.FileReadBytes:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_read_bytes requires non-null path.").Value;
                        byte[] data = ExecuteFileIo(delegate() { return _host.ReadFileBytes(path); });
                        var list = new EraListObj(ValueKind.Number, data.Length);
                        for (int i = 0; i < data.Length; i++)
                        {
                            list.Items.Add(EraValue.FromNumber(data[i]));
                        }
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateManaged(list, rootScanner));
                    }
                    break;

                case NativeSyscalls.FileWriteBytes:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_write_bytes requires non-null path.").Value;
                        EraListObj list = RequireManaged<EraListObj>(regs[ins.C + 1], "file_write_bytes requires List<number>.");
                        byte[] bytes = new byte[list.Items.Count];
                        for (int i = 0; i < list.Items.Count; i++)
                        {
                            if (list.Items[i].Kind != ValueKind.Number) throw new VmRuntimeException("file_write_bytes requires numeric byte elements.");
                            double n = list.Items[i].NumberValue;
                            if (double.IsNaN(n) || double.IsInfinity(n) || n < 0.0 || n > 255.0)
                            {
                                string msg = hasLineTable
                                    ? string.Format(CultureInfo.InvariantCulture, "Byte value out of range (0..255): got {0}.", FormatIndexValue(n))
                                    : "Byte value out of range (0..255).";
                                throw new VmRuntimeException(msg);
                            }
                            bytes[i] = (byte)n;
                        }
                        ExecuteFileIo(delegate() { _host.WriteFileBytes(path, bytes); return true; });
                    }
                    break;

                case NativeSyscalls.MathSqrt: regs[ins.A] = EraValue.FromNumber(Math.Sqrt(regs[ins.C].NumberValue)); break;
                case NativeSyscalls.MathPow: regs[ins.A] = EraValue.FromNumber(Math.Pow(regs[ins.C].NumberValue, regs[ins.C + 1].NumberValue)); break;
                case NativeSyscalls.MathSin: regs[ins.A] = EraValue.FromNumber(Math.Sin(regs[ins.C].NumberValue)); break;
                case NativeSyscalls.MathCos: regs[ins.A] = EraValue.FromNumber(Math.Cos(regs[ins.C].NumberValue)); break;
                case NativeSyscalls.MathTan: regs[ins.A] = EraValue.FromNumber(Math.Tan(regs[ins.C].NumberValue)); break;
                case NativeSyscalls.MathAtan2: regs[ins.A] = EraValue.FromNumber(Math.Atan2(regs[ins.C].NumberValue, regs[ins.C + 1].NumberValue)); break;
                case NativeSyscalls.MathLog: regs[ins.A] = EraValue.FromNumber(Math.Log(regs[ins.C].NumberValue)); break;
                case NativeSyscalls.MathExp: regs[ins.A] = EraValue.FromNumber(Math.Exp(regs[ins.C].NumberValue)); break;
                case NativeSyscalls.MathFloor: regs[ins.A] = EraValue.FromNumber(Math.Floor(regs[ins.C].NumberValue)); break;
                case NativeSyscalls.MathCeil: regs[ins.A] = EraValue.FromNumber(Math.Ceiling(regs[ins.C].NumberValue)); break;
                case NativeSyscalls.MathRound: regs[ins.A] = EraValue.FromNumber(Math.Round(regs[ins.C].NumberValue, MidpointRounding.AwayFromZero)); break;
                case NativeSyscalls.MathRandom: regs[ins.A] = EraValue.FromNumber(_host.NextRandom()); break;

                case NativeSyscalls.StrFromNumber:
                    {
                        string s = BuiltinPrint.FormatNumber(regs[ins.C].NumberValue);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s, rootScanner));
                    }
                    break;

                case NativeSyscalls.StrFromByte:
                    {
                        double raw = regs[ins.C].NumberValue;
                        if (double.IsNaN(raw) || double.IsInfinity(raw) || raw < 0.0 || raw > 255.0)
                        {
                            string msg = hasLineTable
                                ? string.Format(CultureInfo.InvariantCulture, "str_from_byte value out of range (0..255): got {0}.", FormatIndexValue(raw))
                                : "str_from_byte value out of range (0..255).";
                            throw new VmRuntimeException(msg);
                        }
                        byte[] single = new byte[] { (byte)raw };
                        string s = Encoding.UTF8.GetString(single);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s, rootScanner));
                    }
                    break;

                case NativeSyscalls.StrJoin:
                    {
                        EraListObj list = RequireManaged<EraListObj>(regs[ins.C], "str_join requires non-null List<string>.");
                        string sep = RequireNonNullString(regs[ins.C + 1], "str_join requires non-null separator string.").Value;
                        var sb = new StringBuilder();
                        for (int i = 0; i < list.Items.Count; i++)
                        {
                            if (i > 0) sb.Append(sep);
                            EraStringObj part = RequireNonNullString(list.Items[i], "str_join elements must be non-null strings.");
                            sb.Append(part.Value);
                        }
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(sb.ToString(), rootScanner));
                    }
                    break;

                case NativeSyscalls.StrFromInt:
                    {
                        string s = BuiltinPrint.FormatInt32(regs[ins.C].Int32Value);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s, rootScanner));
                    }
                    break;

                case NativeSyscalls.StrFromLong:
                    {
                        string s = BuiltinPrint.FormatInt64(regs[ins.C].Int64Value);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s, rootScanner));
                    }
                    break;

                case NativeSyscalls.StrFromFloat:
                    {
                        string s = BuiltinPrint.FormatFloat(regs[ins.C].Float32Value);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s, rootScanner));
                    }
                    break;

                case NativeSyscalls.StrFromBool:
                    {
                        string s = regs[ins.C].BoolValue ? "true" : "false";
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s, rootScanner));
                    }
                    break;

                case NativeSyscalls.StrUpper:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_upper requires non-null string.").Value;
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s.ToUpperInvariant(), rootScanner));
                    }
                    break;

                case NativeSyscalls.StrLower:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_lower requires non-null string.").Value;
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s.ToLowerInvariant(), rootScanner));
                    }
                    break;

                case NativeSyscalls.StrTrim:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_trim requires non-null string.").Value;
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s.Trim(), rootScanner));
                    }
                    break;

                case NativeSyscalls.StrReplace:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_replace requires non-null string.").Value;
                        string oldVal = RequireNonNullString(regs[ins.C + 1], "str_replace requires non-null target string.").Value;
                        string newVal = RequireNonNullString(regs[ins.C + 2], "str_replace requires non-null replacement string.").Value;
                        string res = (oldVal.Length == 0) ? s : s.Replace(oldVal, newVal);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(res, rootScanner));
                    }
                    break;

                case NativeSyscalls.StrIndexOf:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_index_of requires non-null string.").Value;
                        string needle = RequireNonNullString(regs[ins.C + 1], "str_index_of requires non-null search string.").Value;
                        regs[ins.A] = EraValue.FromInt32(s.IndexOf(needle, StringComparison.Ordinal));
                    }
                    break;

                case NativeSyscalls.StrLastIndexOf:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_last_index_of requires non-null string.").Value;
                        string needle = RequireNonNullString(regs[ins.C + 1], "str_last_index_of requires non-null search string.").Value;
                        regs[ins.A] = EraValue.FromInt32(s.LastIndexOf(needle, StringComparison.Ordinal));
                    }
                    break;

                case NativeSyscalls.StrSplit:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_split requires non-null string.").Value;
                        string sep = RequireNonNullString(regs[ins.C + 1], "str_split requires non-null separator string.").Value;
                        string[] parts;
                        if (sep.Length == 0)
                        {
                            parts = new string[s.Length];
                            for (int i = 0; i < s.Length; i++)
                            {
                                parts[i] = s.Substring(i, 1);
                            }
                        }
                        else
                        {
                            parts = s.Split(new string[] { sep }, StringSplitOptions.None);
                        }
                        EraListObj list = new EraListObj(ValueKind.ObjectRef, parts.Length);
                        int listId = _heap.AllocateManaged(list, rootScanner);
                        regs[ins.A] = EraValue.FromObject(listId);
                        for (int i = 0; i < parts.Length; i++)
                        {
                            int strId = _heap.AllocateString(parts[i], rootScanner);
                            list.Items.Add(EraValue.FromObject(strId));
                        }
                    }
                    break;

                case NativeSyscalls.StrToI64:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_to_i64 requires non-null string.").Value.Trim();
                        long parsed;
                        if (s.Length == 0 || !long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsed))
                        {
                            throw new VmRuntimeException("Invalid integer string: '" + s + "'.",
                                RuntimeErrorKind.IntegerParse,
                                "Check that the value contains only digits and an optional leading sign before converting it to an integer.");
                        }
                        regs[ins.A] = EraValue.FromInt64(parsed);
                    }
                    break;

                case NativeSyscalls.StrIsF64:
                    {
                        EraValue v = regs[ins.C];
                        if (v.IsNull)
                        {
                            regs[ins.A] = EraValue.FromBool(false);
                        }
                        else
                        {
                            string s = RequireNonNullString(v, "str_is_f64 requires string.").Value.Trim();
                            double parsed;
                            bool ok = s.Length > 0 &&
                                double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) &&
                                !double.IsNaN(parsed) &&
                                !double.IsInfinity(parsed);
                            regs[ins.A] = EraValue.FromBool(ok);
                        }
                    }
                    break;

                case NativeSyscalls.StrToF64:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_to_f64 requires non-null string.").Value.Trim();
                        double parsed;
                        if (s.Length == 0 ||
                            !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ||
                            double.IsNaN(parsed) ||
                            double.IsInfinity(parsed))
                        {
                            throw new VmRuntimeException("Invalid floating-point string: '" + s + "'.");
                        }
                        regs[ins.A] = EraValue.FromNumber(parsed);
                    }
                    break;

                case NativeSyscalls.StrIsI64:
                    {
                        EraValue v = regs[ins.C];
                        if (v.IsNull)
                        {
                            regs[ins.A] = EraValue.FromBool(false);
                        }
                        else
                        {
                            string s = RequireNonNullString(v, "str_is_i64 requires string.").Value.Trim();
                            long parsed;
                            bool ok = s.Length > 0 &&
                                long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsed);
                            regs[ins.A] = EraValue.FromBool(ok);
                        }
                    }
                    break;

                case NativeSyscalls.ListRemoveAt:
                    {
                        EraListObj list = RequireNonNullManaged<EraListObj>(
                            regs[ins.C],
                            "Null reference: cannot remove item from a null list.",
                            "list_remove_at requires non-null List.",
                            hasLineTable);
                        int idx = regs[ins.C + 1].Int32Value;
                        if (idx < 0 || idx >= list.Items.Count)
                        {
                            if (!hasLineTable)
                            {
                                throw new VmRuntimeException("List index out of bounds.");
                            }
                            string msg = string.Format(
                                CultureInfo.InvariantCulture,
                                "List index out of bounds: index {0}, list size {1}.",
                                idx,
                                list.Items.Count);
                            throw new VmRuntimeException(msg, RuntimeErrorKind.IndexOutOfRange, BuildListIndexHint(list.Items.Count));
                        }
                        list.Items.RemoveAt(idx);
                    }
                    break;

                case NativeSyscalls.ListClear:
                    {
                        EraListObj list = RequireNonNullManaged<EraListObj>(
                            regs[ins.C],
                            "Null reference: cannot clear a null list.",
                            "list_clear requires non-null List.",
                            hasLineTable);
                        list.Items.Clear();
                    }
                    break;

                case NativeSyscalls.SysSleepMs:
                    {
                        long ms = regs[ins.C].Int64Value;
                        if (ms < 0L)
                        {
                            string msg = hasLineTable
                                ? string.Format(CultureInfo.InvariantCulture, "Sleep duration must be non-negative: got {0} ms.", ms)
                                : "Sleep duration must be non-negative.";
                            throw new VmRuntimeException(msg);
                        }
                        while (ms > 0L)
                        {
                            int chunk = ms > (long)int.MaxValue ? int.MaxValue : (int)ms;
                            Thread.Sleep(chunk);
                            ms -= chunk;
                        }
                    }
                    break;

                case NativeSyscalls.TimeFormatIso:
                    {
                        DateTime dt = EpochMillisToUtcDateTime(regs[ins.C].Int64Value);
                        string iso = dt.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(iso, rootScanner));
                    }
                    break;

                case NativeSyscalls.TimeUtcPart:
                    {
                        DateTime dt = EpochMillisToUtcDateTime(regs[ins.C].Int64Value);
                        int part = regs[ins.C + 1].Int32Value;
                        int val;
                        switch (part)
                        {
                            case 0: val = dt.Year; break;
                            case 1: val = dt.Month; break;
                            case 2: val = dt.Day; break;
                            case 3: val = dt.Hour; break;
                            case 4: val = dt.Minute; break;
                            case 5: val = dt.Second; break;
                            case 6: val = dt.Millisecond; break;
                            case 7: val = (int)dt.DayOfWeek; break;
                            case 8: val = dt.DayOfYear; break;
                            default:
                                throw new VmRuntimeException(hasLineTable
                                    ? string.Format(CultureInfo.InvariantCulture, "Invalid UTC time part index: got {0} (expected 0..8).", part)
                                    : "Invalid UTC time part index.");
                        }
                        regs[ins.A] = EraValue.FromInt32(val);
                    }
                    break;

                case NativeSyscalls.FileIsDir:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_is_dir requires non-null path.").Value;
                        regs[ins.A] = EraValue.FromBool(Directory.Exists(path));
                    }
                    break;

                case NativeSyscalls.FileListDir:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_list_dir requires non-null path.").Value;
                        string[] entries = ExecuteFileIo(delegate()
                        {
                            string[] raw = Directory.GetFileSystemEntries(path);
                            string[] names = new string[raw.Length];
                            for (int i = 0; i < raw.Length; i++)
                            {
                                names[i] = Path.GetFileName(raw[i]);
                            }
                            Array.Sort(names, StringComparer.Ordinal);
                            return names;
                        });
                        EraListObj list = new EraListObj(ValueKind.ObjectRef, entries.Length);
                        int listId = _heap.AllocateManaged(list, rootScanner);
                        regs[ins.A] = EraValue.FromObject(listId);
                        for (int i = 0; i < entries.Length; i++)
                        {
                            int strId = _heap.AllocateString(entries[i], rootScanner);
                            list.Items.Add(EraValue.FromObject(strId));
                        }
                    }
                    break;

                case NativeSyscalls.FileMakeDirs:
                    {
                        string path = RequireNonNullString(regs[ins.C], "file_make_dirs requires non-null path.").Value;
                        ExecuteFileIo(delegate()
                        {
                            Directory.CreateDirectory(path);
                            return true;
                        });
                    }
                    break;

                case NativeSyscalls.MathCbrt:
                    regs[ins.A] = EraValue.FromNumber(CubeRoot(regs[ins.C].NumberValue));
                    break;

                case NativeSyscalls.MathHypot:
                    regs[ins.A] = EraValue.FromNumber(Hypot(regs[ins.C].NumberValue, regs[ins.C + 1].NumberValue));
                    break;

                case NativeSyscalls.MathAsin:
                    regs[ins.A] = EraValue.FromNumber(Math.Asin(regs[ins.C].NumberValue));
                    break;

                case NativeSyscalls.MathAcos:
                    regs[ins.A] = EraValue.FromNumber(Math.Acos(regs[ins.C].NumberValue));
                    break;

                case NativeSyscalls.MathAtan:
                    regs[ins.A] = EraValue.FromNumber(Math.Atan(regs[ins.C].NumberValue));
                    break;

                case NativeSyscalls.SysNowMillisI64:
                    {
                        long ms;
                        if (_host is DefaultVmHost)
                        {
                            ms = (DateTime.UtcNow.Ticks - UnixEpochUtc.Ticks) / TimeSpan.TicksPerMillisecond;
                        }
                        else
                        {
                            ms = (long)_host.ClockMillis();
                        }
                        regs[ins.A] = EraValue.FromInt64(ms);
                    }
                    break;

                case NativeSyscalls.SysNowNanosI64:
                    {
                        long ns;
                        if (_host is DefaultVmHost)
                        {
                            long ts = Stopwatch.GetTimestamp();
                            long freq = Stopwatch.Frequency;
                            if (freq == 1000000000L)
                            {
                                ns = ts;
                            }
                            else if (freq <= 9000000000L)
                            {
                                ns = (ts / freq) * 1000000000L + ((ts % freq) * 1000000000L) / freq;
                            }
                            else
                            {
                                ns = (long)((double)ts * 1000000000.0 / (double)freq);
                            }
                        }
                        else
                        {
                            ns = (long)_host.ClockNanos();
                        }
                        regs[ins.A] = EraValue.FromInt64(ns);
                    }
                    break;

                case NativeSyscalls.StrHashCode:
                    {
                        string s = RequireNonNullString(regs[ins.C], "str_hash_code requires non-null string.").Value;
                        regs[ins.A] = EraValue.FromInt32(DeterministicStringHash(s));
                    }
                    break;

                case NativeSyscalls.StrToHex:
                    {
                        string hex = regs[ins.C].Int64Value.ToString("x", CultureInfo.InvariantCulture);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(hex, rootScanner));
                    }
                    break;

                case NativeSyscalls.RegexIsMatch:
                    {
                        string text = RequireNonNullString(regs[ins.C], "regex_is_match requires non-null text.").Value;
                        string pattern = RequireNonNullString(regs[ins.C + 1], "regex_is_match requires non-null pattern.").Value;
                        bool matched;
                        try
                        {
                            matched = Regex.IsMatch(text, pattern);
                        }
                        catch (ArgumentException ex)
                        {
                            throw new VmRuntimeException("Invalid regex pattern: " + ex.Message, ex);
                        }
                        regs[ins.A] = EraValue.FromBool(matched);
                    }
                    break;

                case NativeSyscalls.RegexFindAll:
                    {
                        string text = RequireNonNullString(regs[ins.C], "regex_find_all requires non-null text.").Value;
                        string pattern = RequireNonNullString(regs[ins.C + 1], "regex_find_all requires non-null pattern.").Value;
                        MatchCollection matches;
                        try
                        {
                            matches = Regex.Matches(text, pattern);
                        }
                        catch (ArgumentException ex)
                        {
                            throw new VmRuntimeException("Invalid regex pattern: " + ex.Message, ex);
                        }
                        EraListObj list = new EraListObj(ValueKind.ObjectRef, matches.Count);
                        int listId = _heap.AllocateManaged(list, rootScanner);
                        regs[ins.A] = EraValue.FromObject(listId);
                        for (int i = 0; i < matches.Count; i++)
                        {
                            int strId = _heap.AllocateString(matches[i].Value, rootScanner);
                            list.Items.Add(EraValue.FromObject(strId));
                        }
                    }
                    break;

                case NativeSyscalls.RegexReplace:
                    {
                        string text = RequireNonNullString(regs[ins.C], "regex_replace requires non-null text.").Value;
                        string pattern = RequireNonNullString(regs[ins.C + 1], "regex_replace requires non-null pattern.").Value;
                        string replacement = RequireNonNullString(regs[ins.C + 2], "regex_replace requires non-null replacement.").Value;
                        string replaced;
                        try
                        {
                            replaced = Regex.Replace(text, pattern, replacement);
                        }
                        catch (ArgumentException ex)
                        {
                            throw new VmRuntimeException("Invalid regex pattern: " + ex.Message, ex);
                        }
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(replaced, rootScanner));
                    }
                    break;

                case NativeSyscalls.RegexSplit:
                    {
                        string text = RequireNonNullString(regs[ins.C], "regex_split requires non-null text.").Value;
                        string pattern = RequireNonNullString(regs[ins.C + 1], "regex_split requires non-null pattern.").Value;
                        string[] parts;
                        try
                        {
                            parts = Regex.Split(text, pattern);
                        }
                        catch (ArgumentException ex)
                        {
                            throw new VmRuntimeException("Invalid regex pattern: " + ex.Message, ex);
                        }
                        EraListObj list = new EraListObj(ValueKind.ObjectRef, parts.Length);
                        int listId = _heap.AllocateManaged(list, rootScanner);
                        regs[ins.A] = EraValue.FromObject(listId);
                        for (int i = 0; i < parts.Length; i++)
                        {
                            int strId = _heap.AllocateString(parts[i] ?? string.Empty, rootScanner);
                            list.Items.Add(EraValue.FromObject(strId));
                        }
                    }
                    break;

                case NativeSyscalls.SecSha256:
                    {
                        string text = RequireNonNullString(regs[ins.C], "sec_sha256 requires non-null input.").Value;
                        byte[] data = Encoding.UTF8.GetBytes(text);
                        string hex;
                        using (SHA256 sha = SHA256.Create())
                        {
                            hex = BytesToLowerHex(sha.ComputeHash(data));
                        }
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(hex, rootScanner));
                    }
                    break;

                case NativeSyscalls.SecSha512:
                    {
                        string text = RequireNonNullString(regs[ins.C], "sec_sha512 requires non-null input.").Value;
                        byte[] data = Encoding.UTF8.GetBytes(text);
                        string hex;
                        using (SHA512 sha = SHA512.Create())
                        {
                            hex = BytesToLowerHex(sha.ComputeHash(data));
                        }
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(hex, rootScanner));
                    }
                    break;

                case NativeSyscalls.SecHmacSha256:
                    {
                        string key = RequireNonNullString(regs[ins.C], "sec_hmac_sha256 requires non-null key.").Value;
                        string msg = RequireNonNullString(regs[ins.C + 1], "sec_hmac_sha256 requires non-null message.").Value;
                        byte[] keyBytes = Encoding.UTF8.GetBytes(key);
                        byte[] msgBytes = Encoding.UTF8.GetBytes(msg);
                        string hex;
                        using (HMACSHA256 hmac = new HMACSHA256(keyBytes))
                        {
                            hex = BytesToLowerHex(hmac.ComputeHash(msgBytes));
                        }
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(hex, rootScanner));
                    }
                    break;

                case NativeSyscalls.SecBase64Encode:
                    {
                        string text = RequireNonNullString(regs[ins.C], "sec_base64_encode requires non-null input.").Value;
                        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(encoded, rootScanner));
                    }
                    break;

                case NativeSyscalls.SecBase64Decode:
                    {
                        string b64 = RequireNonNullString(regs[ins.C], "sec_base64_decode requires non-null input.").Value;
                        string decoded;
                        try
                        {
                            decoded = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                        }
                        catch (FormatException ex)
                        {
                            throw new VmRuntimeException("Invalid Base64 string: " + ex.Message, ex);
                        }
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(decoded, rootScanner));
                    }
                    break;

                case NativeSyscalls.SecUuidV4:
                    {
                        string id = Guid.NewGuid().ToString("D");
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(id, rootScanner));
                    }
                    break;

                case NativeSyscalls.SecRandomHex:
                    {
                        int count = regs[ins.C].Int32Value;
                        if (count < 0 || count > 4096)
                        {
                            string msg = hasLineTable
                                ? string.Format(CultureInfo.InvariantCulture, "sec_random_hex byte count must be between 0 and 4096: got {0}.", count)
                                : "sec_random_hex byte count must be between 0 and 4096.";
                            throw new VmRuntimeException(msg);
                        }
                        byte[] buf = new byte[count];
                        if (count > 0)
                        {
                            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                            {
                                rng.GetBytes(buf);
                            }
                        }
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(BytesToLowerHex(buf), rootScanner));
                    }
                    break;

                case NativeSyscalls.CompilerCheckSource:
                    {
                        string fileName = RequireNonNullString(regs[ins.C], "compiler_check_source requires non-null fileName.").Value;
                        string sourceCode = RequireNonNullString(regs[ins.C + 1], "compiler_check_source requires non-null source.").Value;
                        string diag = InvokeCompilerCheckSource(fileName, sourceCode);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(diag ?? string.Empty, rootScanner));
                    }
                    break;

                case NativeSyscalls.CompilerBuildFile:
                    {
                        string srcPath = RequireNonNullString(regs[ins.C], "compiler_build_file requires non-null source path.").Value;
                        string outPath = RequireNonNullString(regs[ins.C + 1], "compiler_build_file requires non-null output path.").Value;
                        int code = InvokeCompilerBuildFile(srcPath, outPath);
                        regs[ins.A] = EraValue.FromInt32(code);
                    }
                    break;

                case NativeSyscalls.CompilerRunFile:
                    {
                        string srcPath = RequireNonNullString(regs[ins.C], "compiler_run_file requires non-null path.").Value;
                        int code = InvokeCompilerRunFile(srcPath);
                        regs[ins.A] = EraValue.FromInt32(code);
                    }
                    break;

                case NativeSyscalls.StrFromChar:
                    {
                        string s = BuiltinPrint.FormatChar(regs[ins.C].Int32Value);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(s, rootScanner));
                    }
                    break;

                case NativeSyscalls.NebulaOpen:
                    {
                        string nebulaId = RequireNonNullString(regs[ins.C], "_nebula_open requires non-null nebulaId.").Value;
                        string configJson = regs[ins.C + 1].IsNull
                            ? string.Empty
                            : RequireNonNullString(regs[ins.C + 1], "_nebula_open requires string configJson.").Value;
                        long handle = EnsureNebulaBridge().Open(nebulaId, configJson);
                        regs[ins.A] = EraValue.FromInt64(handle);
                    }
                    break;

                case NativeSyscalls.NebulaCall:
                    {
                        long handle = regs[ins.C].Int64Value;
                        string op = RequireNonNullString(regs[ins.C + 1], "_nebula_call requires non-null op.").Value;
                        string argsJson = regs[ins.C + 2].IsNull
                            ? string.Empty
                            : RequireNonNullString(regs[ins.C + 2], "_nebula_call requires string argsJson.").Value;
                        string resultJson = EnsureNebulaBridge().Call(handle, op, argsJson);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(resultJson ?? string.Empty, rootScanner));
                    }
                    break;

                case NativeSyscalls.NebulaCallBin:
                    {
                        long handle = regs[ins.C].Int64Value;
                        string op = RequireNonNullString(regs[ins.C + 1], "_nebula_call_bin requires non-null op.").Value;
                        double[] input = ReadDoubleListArg(regs[ins.C + 2], "_nebula_call_bin requires List<double> data.");
                        string metaJson = regs[ins.C + 3].IsNull
                            ? string.Empty
                            : RequireNonNullString(regs[ins.C + 3], "_nebula_call_bin requires string metaJson.").Value;
                        double[] output = EnsureNebulaBridge().CallBin(handle, op, input, metaJson);
                        EraListObj outList = new EraListObj(ValueKind.Number, output != null ? output.Length : 0);
                        if (output != null)
                        {
                            for (int i = 0; i < output.Length; i++)
                            {
                                outList.Items.Add(EraValue.FromNumber(output[i]));
                            }
                        }
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateManaged(outList, rootScanner));
                    }
                    break;

                case NativeSyscalls.NebulaClose:
                    {
                        long handle = regs[ins.C].Int64Value;
                        CloseNebulaHandle(handle);
                    }
                    break;

                case NativeSyscalls.NebulaInfo:
                    {
                        string nebulaId = RequireNonNullString(regs[ins.C], "_nebula_info requires non-null nebulaId.").Value;
                        string infoJson = EnsureNebulaBridge().Info(nebulaId);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(infoJson ?? string.Empty, rootScanner));
                    }
                    break;

                case NativeSyscalls.NebulaAvailable:
                    {
                        string nebulaId = RequireNonNullString(regs[ins.C], "_nebula_available requires non-null nebulaId.").Value;
                        bool avail = EnsureNebulaBridge().IsAvailable(nebulaId);
                        regs[ins.A] = EraValue.FromBool(avail);
                    }
                    break;

                default:
                    throw new VmRuntimeException("Unsupported native syscall ID.");
            }
        }

        private bool TryUnwindException(List<CallFrame> frames, EraValue thrownVal)
        {
            List<ErabExceptionHandler> handlers = _module.ExceptionHandlers;
            if (handlers == null || handlers.Count == 0)
            {
                return false;
            }

            for (int f = frames.Count - 1; f >= 0; f--)
            {
                CallFrame cf = frames[f];
                int activeIp = cf.LastExecutedIp;
                if (activeIp < (int)cf.Function.CodeOffset || activeIp >= cf.EndIp)
                {
                    continue;
                }
                uint relOffset = (uint)(activeIp - (int)cf.Function.CodeOffset);

                for (int h = 0; h < handlers.Count; h++)
                {
                    ErabExceptionHandler eh = handlers[h];
                    if (eh == null || eh.FuncIndex != (uint)cf.FunctionIndex)
                    {
                        continue;
                    }
                    if (relOffset < eh.TryStartOffset || relOffset >= eh.TryEndOffset)
                    {
                        continue;
                    }
                    if (!MatchesCatchType(thrownVal, eh.CatchTypeId))
                    {
                        continue;
                    }
                    if (eh.CatchReg >= cf.Registers.Length || eh.HandlerOffset >= cf.Function.CodeLength)
                    {
                        throw new VmRuntimeException("Invalid exception handler target or catch register.");
                    }

                    for (int p = frames.Count - 1; p > f; p--)
                    {
                        frames[p].ClearRegisters();
                        frames.RemoveAt(p);
                    }

                    cf.Registers[eh.CatchReg] = thrownVal;
                    cf.Ip = (int)(cf.Function.CodeOffset + eh.HandlerOffset);
                    return true;
                }
            }

            return false;
        }

        private bool MatchesCatchType(EraValue thrownVal, int catchTypeId)
        {
            if (catchTypeId == -1)
            {
                return true;
            }
            if (catchTypeId < 0 || thrownVal.Kind != ValueKind.ObjectRef || thrownVal.IsNull)
            {
                return false;
            }

            EraInstanceObj inst;
            if (_heap.TryGetManaged<EraInstanceObj>(thrownVal.ObjectId, out inst))
            {
                return inst.TypeId == catchTypeId;
            }
            return false;
        }

        private bool HasMatchingHandler(List<CallFrame> frames, int errorTypeId)
        {
            List<ErabExceptionHandler> handlers = _module.ExceptionHandlers;
            if (handlers == null || handlers.Count == 0)
            {
                return false;
            }

            for (int f = frames.Count - 1; f >= 0; f--)
            {
                CallFrame cf = frames[f];
                int activeIp = cf.LastExecutedIp;
                if (activeIp < (int)cf.Function.CodeOffset || activeIp >= cf.EndIp)
                {
                    continue;
                }
                uint relOffset = (uint)(activeIp - (int)cf.Function.CodeOffset);

                for (int h = 0; h < handlers.Count; h++)
                {
                    ErabExceptionHandler eh = handlers[h];
                    if (eh == null || eh.FuncIndex != (uint)cf.FunctionIndex)
                    {
                        continue;
                    }
                    if (relOffset < eh.TryStartOffset || relOffset >= eh.TryEndOffset)
                    {
                        continue;
                    }
                    if (eh.CatchTypeId == -1 || (errorTypeId >= 0 && eh.CatchTypeId == errorTypeId))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private double[] ReadDoubleListArg(EraValue value, string message)
        {
            if (value.IsNull)
            {
                return new double[0];
            }
            EraListObj list = RequireManaged<EraListObj>(value, message);
            double[] result = new double[list.Items.Count];
            for (int i = 0; i < list.Items.Count; i++)
            {
                EraValue item = list.Items[i];
                switch (item.Kind)
                {
                    case ValueKind.Number:
                        result[i] = item.NumberValue;
                        break;
                    case ValueKind.Int32:
                        result[i] = (double)item.Int32Value;
                        break;
                    case ValueKind.Int64:
                        result[i] = (double)item.Int64Value;
                        break;
                    case ValueKind.Float32:
                        result[i] = (double)item.Float32Value;
                        break;
                    default:
                        throw new VmRuntimeException(message);
                }
            }
            return result;
        }

        private void BindNebulaHandleToObject(int objectId, long handle)
        {
            NebulaBridgeRegistry bridge = _nebulaBridge;
            if (bridge == null || objectId < 0)
            {
                return;
            }
            if (_nebulaHandleOwners == null)
            {
                _nebulaHandleOwners = new Dictionary<long, int>();
            }
            int prevOwner;
            if (_nebulaHandleOwners.TryGetValue(handle, out prevOwner) && prevOwner != objectId)
            {
                _heap.UnregisterExternalHandle(prevOwner);
            }
            _nebulaHandleOwners[handle] = objectId;
            _heap.RegisterExternalHandle(objectId, handle, delegate(long h)
            {
                if (_nebulaHandleOwners != null)
                {
                    _nebulaHandleOwners.Remove(h);
                }
                bridge.Close(h);
            });
        }

        private void CloseNebulaHandle(long handle)
        {
            if (_nebulaHandleOwners != null)
            {
                int ownerId;
                if (_nebulaHandleOwners.TryGetValue(handle, out ownerId))
                {
                    _nebulaHandleOwners.Remove(handle);
                    _heap.UnregisterExternalHandle(ownerId);
                }
            }
            if (_nebulaBridge != null)
            {
                _nebulaBridge.Close(handle);
            }
        }

        private bool TryHandleExactTrap(List<CallFrame> frames, string exactTypeName, string kindLabel, string message, RootScanner rootScanner)
        {
            int errorTypeId = FindTypeIdByName(exactTypeName);
            if (errorTypeId < 0 || !HasMatchingHandler(frames, errorTypeId))
            {
                return false;
            }

            string stackTrace = FormatStackTrace(frames);
            EraValue errVal = SynthesizeErrorObject(errorTypeId, kindLabel, message, stackTrace, rootScanner);
            return TryUnwindException(frames, errVal);
        }

        private bool TryHandleNebulaTrap(List<CallFrame> frames, NebulaBridgeException nebulaEx, RootScanner rootScanner)
        {
            if (nebulaEx == null)
            {
                return false;
            }

            string preferredKind = string.IsNullOrEmpty(nebulaEx.ErrorKind)
                ? NebulaBridgeException.KindNebulaError
                : nebulaEx.ErrorKind;

            bool isGenericNebula =
                string.Equals(preferredKind, NebulaBridgeException.KindNebulaError, StringComparison.Ordinal) ||
                string.Equals(preferredKind, NebulaBridgeException.LegacyKindSpaceError, StringComparison.Ordinal);

            if (!isGenericNebula &&
                TryHandleExactTrap(frames, preferredKind, preferredKind, nebulaEx.Message, rootScanner))
            {
                return true;
            }

            if (TryHandleExactTrap(frames, NebulaBridgeException.KindNebulaError, NebulaBridgeException.KindNebulaError, nebulaEx.Message, rootScanner))
            {
                return true;
            }

            if (TryHandleExactTrap(frames, NebulaBridgeException.LegacyKindSpaceError, NebulaBridgeException.LegacyKindSpaceError, nebulaEx.Message, rootScanner))
            {
                return true;
            }

            return TryHandleRuntimeTrap(frames, preferredKind, nebulaEx.Message, rootScanner);
        }

        private bool TryHandleRuntimeTrap(List<CallFrame> frames, string preferredTypeName, string message, RootScanner rootScanner)
        {
            int errorTypeId = FindTypeIdByName(preferredTypeName);
            if (errorTypeId < 0)
            {
                errorTypeId = FindTypeIdByName("RuntimeError");
            }
            if (errorTypeId < 0)
            {
                errorTypeId = FindTypeIdByName("Error");
            }

            if (!HasMatchingHandler(frames, errorTypeId))
            {
                return false;
            }

            string stackTrace = FormatStackTrace(frames);
            EraValue errVal = SynthesizeErrorObject(errorTypeId, preferredTypeName, message, stackTrace, rootScanner);
            return TryUnwindException(frames, errVal);
        }

        private bool TryHandleInternalTrap(List<CallFrame> frames, VmRuntimeException runtimeEx, RootScanner rootScanner)
        {
            if (runtimeEx == null)
            {
                return false;
            }

            string rawMsg = !string.IsNullOrEmpty(runtimeEx.RawMessage) ? runtimeEx.RawMessage : runtimeEx.Message;
            string preferredTypeName;
            if (!TryClassifyRuntimeTrap(rawMsg, out preferredTypeName))
            {
                return false;
            }

            return TryHandleRuntimeTrap(frames, preferredTypeName, rawMsg, rootScanner);
        }

        private static bool TryClassifyRuntimeTrap(string message, out string errorTypeName)
        {
            errorTypeName = null;
            if (string.IsNullOrEmpty(message))
            {
                return false;
            }

            if (message.IndexOf("Call stack overflow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Execution step limit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Unknown opcode", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("fell off end of function", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("register index out of bounds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("register out of bounds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("register range out of bounds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("kind mismatch", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            if (message.IndexOf("Division by zero", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Modulo by zero", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                errorTypeName = "ArithmeticError";
                return true;
            }

            if (message.IndexOf("null", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                errorTypeName = "NullReferenceError";
                return true;
            }

            if (message.IndexOf("List index out of bounds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("String index out of bounds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("String slice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Program argument index out of bounds", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                errorTypeName = "IndexOutOfBoundsError";
                return true;
            }

            if (message.IndexOf("File I/O", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                errorTypeName = "IOError";
                return true;
            }

            if (message.IndexOf("Invalid integer string", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Invalid floating-point string", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Invalid Base64", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Invalid regex", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                errorTypeName = "ParseError";
                return true;
            }

            if (message.IndexOf("Sleep duration", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Byte value out of range", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("str_from_byte value out of range", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Timestamp out of supported range", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Invalid UTC time part", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("sec_random_hex byte count", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                errorTypeName = "InvalidArgumentError";
                return true;
            }

            return false;
        }

        private int FindTypeIdByName(string typeName)
        {
            if (string.IsNullOrEmpty(typeName) || _module.Types == null || _module.Symbols == null)
            {
                return -1;
            }

            for (int t = 0; t < _module.Types.Count; t++)
            {
                ErabTypeDesc td = _module.Types[t];
                if (td != null && td.NameSymIdx < (uint)_module.Symbols.Count)
                {
                    if (string.Equals(_module.Symbols[(int)td.NameSymIdx], typeName, StringComparison.Ordinal))
                    {
                        return t;
                    }
                }
            }
            return -1;
        }

        private string GetTypeNameForDiagnostic(int typeId)
        {
            if (_module.Types != null && typeId >= 0 && typeId < _module.Types.Count)
            {
                ErabTypeDesc td = _module.Types[typeId];
                if (td != null && _module.Symbols != null && td.NameSymIdx < (uint)_module.Symbols.Count)
                {
                    string name = _module.Symbols[(int)td.NameSymIdx];
                    if (!string.IsNullOrEmpty(name))
                    {
                        return name;
                    }
                }
            }
            return "type#" + typeId;
        }

        private EraValue SynthesizeErrorObject(
            int errorTypeId,
            string kindName,
            string message,
            string stackTrace,
            RootScanner baseScanner)
        {
            string safeMessage = message ?? string.Empty;
            if (errorTypeId < 0 || _module.Types == null || errorTypeId >= _module.Types.Count)
            {
                int strId = _heap.AllocateString(safeMessage, baseScanner);
                return EraValue.FromObject(strId);
            }

            ErabTypeDesc td = _module.Types[errorTypeId];
            if (td == null || td.Fields == null)
            {
                int strId = _heap.AllocateString(safeMessage, baseScanner);
                return EraValue.FromObject(strId);
            }

            EraValue msgVal = EraValue.Null();
            EraValue kindVal = EraValue.Null();
            EraValue traceVal = EraValue.Null();

            RootScanner tempRootScanner = delegate(RootVisitor visit)
            {
                if (baseScanner != null) baseScanner(visit);
                if (msgVal.Kind == ValueKind.ObjectRef && msgVal.ObjectId >= 0) visit(msgVal);
                if (kindVal.Kind == ValueKind.ObjectRef && kindVal.ObjectId >= 0) visit(kindVal);
                if (traceVal.Kind == ValueKind.ObjectRef && traceVal.ObjectId >= 0) visit(traceVal);
            };

            if (td.Fields.Count >= 1 && td.Fields[0].Kind == ErabValueKind.ObjectRef)
            {
                msgVal = EraValue.FromObject(_heap.AllocateString(safeMessage, tempRootScanner));
            }
            if (td.Fields.Count >= 2 && td.Fields[1].Kind == ErabValueKind.ObjectRef)
            {
                kindVal = EraValue.FromObject(_heap.AllocateString(kindName ?? "Error", tempRootScanner));
            }
            if (td.Fields.Count >= 3 && td.Fields[2].Kind == ErabValueKind.ObjectRef)
            {
                traceVal = EraValue.FromObject(_heap.AllocateString(stackTrace ?? string.Empty, tempRootScanner));
            }

            EraInstanceObj inst = new EraInstanceObj(errorTypeId, td.Fields.Count);
            for (int f = 0; f < td.Fields.Count; f++)
            {
                inst.Fields[f] = DefaultFieldValue(td.Fields[f].Kind);
            }
            if (td.Fields.Count >= 1 && td.Fields[0].Kind == ErabValueKind.ObjectRef)
            {
                inst.Fields[0] = msgVal;
            }
            if (td.Fields.Count >= 2 && td.Fields[1].Kind == ErabValueKind.ObjectRef)
            {
                inst.Fields[1] = kindVal;
            }
            if (td.Fields.Count >= 3 && td.Fields[2].Kind == ErabValueKind.ObjectRef)
            {
                inst.Fields[2] = traceVal;
            }

            int instId = _heap.AllocateManaged(inst, tempRootScanner);
            return EraValue.FromObject(instId);
        }

        private void PopulateStackTraceIfEmpty(EraValue thrownVal, List<CallFrame> frames, RootScanner rootScanner)
        {
            if (thrownVal.Kind != ValueKind.ObjectRef || thrownVal.IsNull)
            {
                return;
            }

            EraInstanceObj inst;
            if (!_heap.TryGetManaged<EraInstanceObj>(thrownVal.ObjectId, out inst))
            {
                return;
            }

            if (inst.Fields.Length < 3 || _module.Types == null || inst.TypeId < 0 || inst.TypeId >= _module.Types.Count)
            {
                return;
            }

            ErabTypeDesc td = _module.Types[inst.TypeId];
            if (td == null || td.Fields == null || td.Fields.Count < 3 || td.Fields[2].Kind != ErabValueKind.ObjectRef)
            {
                return;
            }

            if (_module.Symbols != null && td.Fields[2].NameSymIdx < (uint)_module.Symbols.Count)
            {
                string field2Name = _module.Symbols[(int)td.Fields[2].NameSymIdx];
                if (!string.Equals(field2Name, "stackTrace", StringComparison.Ordinal))
                {
                    return;
                }
            }

            EraValue existingTrace = inst.Fields[2];
            if (!existingTrace.IsNull && existingTrace.Kind == ValueKind.ObjectRef)
            {
                EraStringObj existingStr;
                if (_heap.TryGetManaged<EraStringObj>(existingTrace.ObjectId, out existingStr) &&
                    !string.IsNullOrEmpty(existingStr.Value))
                {
                    return;
                }
            }

            string trace = FormatStackTrace(frames);
            RootScanner traceRootScanner = delegate(RootVisitor visit)
            {
                if (rootScanner != null) rootScanner(visit);
                visit(thrownVal);
            };
            int traceId = _heap.AllocateString(trace, traceRootScanner);
            inst.Fields[2] = EraValue.FromObject(traceId);
        }

        private VmRuntimeException EnrichRuntimeException(VmRuntimeException ex, List<CallFrame> frames)
        {
            if (ex == null || ex.IsEnriched || frames == null || frames.Count == 0)
            {
                return ex;
            }

            if (_module.MinorVersion < ErabModule.V16MinorVersion ||
                _module.LineTables == null ||
                _module.LineTables.Count == 0)
            {
                return ex;
            }

            CallFrame topFrame = frames[frames.Count - 1];
            string sourceFile;
            int sourceLine;
            if (!TryResolveFrameLocation(topFrame, out sourceFile, out sourceLine))
            {
                return ex;
            }

            string rawMessage = !string.IsNullOrEmpty(ex.RawMessage) ? ex.RawMessage : ex.Message;
            RuntimeErrorKind kind = ex.ErrorKind;
            string hint = ex.Hint;
            InferErrorKindAndHint(rawMessage, ref kind, ref hint);

            string sourceLineText = TryReadSourceLine(sourceFile, sourceLine);
            string callChain = FormatStackTrace(frames);
            string formattedBody = VmRuntimeException.BuildReadableBody(
                sourceFile,
                sourceLine,
                sourceLineText,
                rawMessage,
                callChain,
                hint);

            return new VmRuntimeException(
                formattedBody,
                rawMessage,
                sourceFile,
                sourceLine,
                sourceLineText,
                callChain,
                hint,
                kind,
                ex.InnerException);
        }

        private static void InferErrorKindAndHint(string rawMessage, ref RuntimeErrorKind kind, ref string hint)
        {
            if (string.IsNullOrEmpty(rawMessage))
            {
                return;
            }

            if (kind == RuntimeErrorKind.None)
            {
                if (rawMessage.IndexOf("Call stack overflow", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    kind = RuntimeErrorKind.StackOverflow;
                }
                else if (rawMessage.IndexOf("Execution step limit", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    kind = RuntimeErrorKind.StepLimit;
                }
                else if (rawMessage.IndexOf("Division by zero", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         rawMessage.IndexOf("Modulo by zero", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    kind = RuntimeErrorKind.DivisionByZero;
                }
                else if (rawMessage.IndexOf("List index out of bounds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         rawMessage.IndexOf("String index out of bounds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         rawMessage.IndexOf("String slice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         rawMessage.IndexOf("Program argument index out of bounds", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    kind = RuntimeErrorKind.IndexOutOfRange;
                }
                else if (rawMessage.IndexOf("null", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    kind = RuntimeErrorKind.NullReference;
                }
            }

            if (!string.IsNullOrEmpty(hint))
            {
                return;
            }

            switch (kind)
            {
                case RuntimeErrorKind.StackOverflow:
                    hint = HintStackOverflow;
                    break;
                case RuntimeErrorKind.StepLimit:
                    hint = HintStepLimit;
                    break;
                case RuntimeErrorKind.DivisionByZero:
                    hint = rawMessage.IndexOf("Modulo", StringComparison.OrdinalIgnoreCase) >= 0
                        ? HintModuloByZero
                        : HintDivisionByZero;
                    break;
                case RuntimeErrorKind.NullReference:
                    hint = HintNullReference;
                    break;
                case RuntimeErrorKind.IndexOutOfRange:
                    if (rawMessage.IndexOf("String", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hint = HintStringIndex;
                    }
                    else if (rawMessage.IndexOf("Program argument", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hint = HintArgIndex;
                    }
                    else
                    {
                        hint = "Positions in a list start at 0. Check '.length' before indexing, or loop with 'loop each item in list'.";
                    }
                    break;
            }
        }

        private bool TryResolveFrameLocation(CallFrame cf, out string filePath, out int line)
        {
            filePath = null;
            line = 0;
            if (cf == null || cf.Function == null)
            {
                return false;
            }
            int relOffset = cf.LastExecutedIp - (int)cf.Function.CodeOffset;
            if (relOffset < 0) relOffset = 0;
            return _module.TryResolveSourceLine(cf.FunctionIndex, relOffset, out filePath, out line);
        }

        private string TryReadSourceLine(string sourceFile, int targetLine)
        {
            if (string.IsNullOrEmpty(sourceFile) || targetLine <= 0)
            {
                return null;
            }

            string resolvedPath = ResolveReadableSourcePath(sourceFile);
            if (string.IsNullOrEmpty(resolvedPath))
            {
                return null;
            }

            try
            {
                using (StreamReader reader = new StreamReader(resolvedPath, Encoding.UTF8, true))
                {
                    int current = 0;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        current++;
                        if (current == targetLine)
                        {
                            return line;
                        }
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (ArgumentException)
            {
            }
            catch (NotSupportedException)
            {
            }
            return null;
        }

        private string ResolveReadableSourcePath(string sourceFile)
        {
            try
            {
                if (File.Exists(sourceFile))
                {
                    return sourceFile;
                }
                if (!Path.IsPathRooted(sourceFile) && !string.IsNullOrEmpty(_sourceSearchDir))
                {
                    string combined = Path.Combine(_sourceSearchDir, sourceFile);
                    if (File.Exists(combined))
                    {
                        return combined;
                    }
                    string byName = Path.Combine(_sourceSearchDir, Path.GetFileName(sourceFile));
                    if (File.Exists(byName))
                    {
                        return byName;
                    }
                }
            }
            catch (ArgumentException)
            {
            }
            catch (IOException)
            {
            }
            catch (NotSupportedException)
            {
            }
            return null;
        }

        private string FormatStackTrace(List<CallFrame> frames)
        {
            if (frames == null || frames.Count == 0)
            {
                return string.Empty;
            }

            const int maxFullFrames = 20;
            const int headFrames = 10;
            const int tailFrames = 5;

            var sb = new StringBuilder();
            int total = frames.Count;
            if (total <= maxFullFrames)
            {
                for (int f = total - 1; f >= 0; f--)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append('\n');
                    }
                    AppendFrameLine(sb, frames[f]);
                }
            }
            else
            {
                for (int i = 0; i < headFrames; i++)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append('\n');
                    }
                    AppendFrameLine(sb, frames[total - 1 - i]);
                }
                int omitted = total - headFrames - tailFrames;
                sb.Append('\n');
                sb.Append("  ... (");
                sb.Append(omitted.ToString(CultureInfo.InvariantCulture));
                sb.Append(" more frames)");
                for (int f = tailFrames - 1; f >= 0; f--)
                {
                    sb.Append('\n');
                    AppendFrameLine(sb, frames[f]);
                }
            }
            return sb.ToString();
        }

        private void AppendFrameLine(StringBuilder sb, CallFrame cf)
        {
            string fnName = GetFunctionDisplayName(cf.FunctionIndex, cf.Function);
            int relOffset = cf.LastExecutedIp - (int)cf.Function.CodeOffset;
            if (relOffset < 0) relOffset = 0;

            sb.Append("  at ");
            sb.Append(fnName);

            string filePath;
            int line;
            if (_module.MinorVersion >= ErabModule.V16MinorVersion &&
                _module.TryResolveSourceLine(cf.FunctionIndex, relOffset, out filePath, out line))
            {
                sb.Append(" (");
                sb.Append(filePath);
                sb.Append(':');
                sb.Append(line.ToString(CultureInfo.InvariantCulture));
                sb.Append(')');
            }
            else
            {
                sb.Append(" (ip ");
                sb.Append(relOffset.ToString(CultureInfo.InvariantCulture));
                sb.Append(')');
            }
        }

        private string GetFunctionDisplayName(int funcIndex, FunctionEntry fn)
        {
            if (fn != null && _module.Symbols != null && fn.NameSymIdx < (uint)_module.Symbols.Count)
            {
                string name = _module.Symbols[(int)fn.NameSymIdx];
                if (!string.IsNullOrEmpty(name))
                {
                    return name;
                }
            }
            if (funcIndex == _module.EntryFuncIndex)
            {
                return "<entry>";
            }
            return "fn#" + funcIndex.ToString(CultureInfo.InvariantCulture);
        }

        private VmUncaughtException CreateUncaughtException(EraValue thrownVal, List<CallFrame> frames)
        {
            string stackTrace = FormatStackTrace(frames);
            string typeName;
            string msg;
            string hint = null;

            if (thrownVal.IsNull)
            {
                typeName = "NullReferenceError";
                msg = "Cannot throw null error.";
                hint = HintNullReference;
            }
            else
            {
                EraStringObj strObj;
                EraInstanceObj instObj;
                if (_heap.TryGetManaged<EraStringObj>(thrownVal.ObjectId, out strObj))
                {
                    typeName = "Error";
                    msg = strObj.Value;
                }
                else if (_heap.TryGetManaged<EraInstanceObj>(thrownVal.ObjectId, out instObj))
                {
                    typeName = "Error";
                    if (_module.Types != null && instObj.TypeId >= 0 && instObj.TypeId < _module.Types.Count)
                    {
                        ErabTypeDesc td = _module.Types[instObj.TypeId];
                        if (td != null && _module.Symbols != null && td.NameSymIdx < (uint)_module.Symbols.Count)
                        {
                            string resolved = _module.Symbols[(int)td.NameSymIdx];
                            if (!string.IsNullOrEmpty(resolved))
                            {
                                typeName = resolved;
                            }
                        }
                    }

                    msg = string.Empty;
                    if (instObj.Fields.Length >= 1 && instObj.Fields[0].Kind == ValueKind.ObjectRef && !instObj.Fields[0].IsNull)
                    {
                        EraStringObj msgStr;
                        if (_heap.TryGetManaged<EraStringObj>(instObj.Fields[0].ObjectId, out msgStr))
                        {
                            msg = msgStr.Value;
                        }
                    }

                    if (instObj.Fields.Length >= 2 && instObj.Fields[1].Kind == ValueKind.ObjectRef && !instObj.Fields[1].IsNull)
                    {
                        EraStringObj kindStr;
                        if (_heap.TryGetManaged<EraStringObj>(instObj.Fields[1].ObjectId, out kindStr) &&
                            !string.IsNullOrEmpty(kindStr.Value) &&
                            string.Equals(typeName, "Error", StringComparison.Ordinal))
                        {
                            typeName = kindStr.Value;
                        }
                    }

                    if (instObj.Fields.Length >= 3 && instObj.Fields[2].Kind == ValueKind.ObjectRef && !instObj.Fields[2].IsNull)
                    {
                        EraStringObj traceStr;
                        if (_heap.TryGetManaged<EraStringObj>(instObj.Fields[2].ObjectId, out traceStr) &&
                            !string.IsNullOrEmpty(traceStr.Value))
                        {
                            stackTrace = traceStr.Value;
                        }
                    }
                }
                else
                {
                    typeName = "Error";
                    msg = FormatObjectSummary(thrownVal);
                }
            }

            if (_module.MinorVersion >= ErabModule.V16MinorVersion &&
                _module.LineTables != null &&
                _module.LineTables.Count > 0 &&
                frames != null &&
                frames.Count > 0)
            {
                string sourceFile;
                int sourceLine;
                if (TryResolveFrameLocation(frames[frames.Count - 1], out sourceFile, out sourceLine))
                {
                    string sourceLineText = TryReadSourceLine(sourceFile, sourceLine);
                    return new VmUncaughtException(typeName, msg, stackTrace, sourceFile, sourceLine, sourceLineText, hint);
                }
            }

            return new VmUncaughtException(typeName, msg, stackTrace);
        }

        private static string BytesToLowerHex(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return string.Empty;
            }
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static string InvokeCompilerCheckSource(string fileName, string sourceCode)
        {
            CompilerCheckCallback cb = EdkToolBridge.InProcessCheck;
            if (cb != null)
            {
                return cb(fileName, sourceCode) ?? string.Empty;
            }
            string tempDir = Path.Combine(Path.GetTempPath(), "era_tool_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string safeName = Path.GetFileName(string.IsNullOrEmpty(fileName) ? "Check.era" : fileName);
                if (!safeName.EndsWith(".era", StringComparison.OrdinalIgnoreCase))
                {
                    safeName = safeName + ".era";
                }
                string srcPath = Path.Combine(tempDir, safeName);
                string erabPath = Path.ChangeExtension(srcPath, ".erab");
                File.WriteAllText(srcPath, sourceCode ?? string.Empty, new UTF8Encoding(false));
                string stderr;
                int code = RunSiblingTool("erac", new string[] { srcPath, "-o", erabPath }, out stderr);
                if (code == 0)
                {
                    return string.Empty;
                }
                return string.IsNullOrEmpty(stderr) ? ("Compilation failed with exit code " + code.ToString(CultureInfo.InvariantCulture)) : stderr.Trim();
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static int InvokeCompilerBuildFile(string srcPath, string outPath)
        {
            CompilerBuildCallback cb = EdkToolBridge.InProcessBuild;
            if (cb != null)
            {
                return cb(srcPath, outPath);
            }
            string stderr;
            return RunSiblingTool("erac", new string[] { srcPath, "-o", outPath }, out stderr);
        }

        private static int InvokeCompilerRunFile(string srcPath)
        {
            string stderr;
            return RunSiblingTool("era", new string[] { "run", srcPath }, out stderr);
        }

        private static int RunSiblingTool(string toolName, string[] args, out string combinedError)
        {
            combinedError = string.Empty;
            string asmDir = string.Empty;
            try
            {
                string loc = typeof(VirtualMachine).Assembly.Location;
                if (!string.IsNullOrEmpty(loc))
                {
                    asmDir = Path.GetDirectoryName(loc) ?? string.Empty;
                }
            }
            catch { }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory ?? string.Empty;
            string exeName = toolName + ".exe";
            string cmdName = toolName + ".cmd";
            string dllName = string.Equals(toolName, "erac", StringComparison.OrdinalIgnoreCase) ? "Era.Compiler.dll" : "Era.Vm.dll";

            string[] dirs = new string[] { asmDir, baseDir, Directory.GetParent(baseDir) != null ? Directory.GetParent(baseDir).FullName : string.Empty };
            string targetFile = null;
            string prefixArgs = string.Empty;
            bool viaComSpec = false;

            for (int d = 0; d < dirs.Length && targetFile == null; d++)
            {
                if (string.IsNullOrEmpty(dirs[d]) || !Directory.Exists(dirs[d])) continue;
                string dllCandidate = Path.Combine(dirs[d], dllName);
                string exeCandidate = Path.Combine(dirs[d], exeName);
                string unixCandidate = Path.Combine(dirs[d], toolName);
                string cmdCandidate = Path.Combine(dirs[d], cmdName);
                if (File.Exists(dllCandidate))
                {
                    targetFile = "dotnet";
                    prefixArgs = QuoteArg(dllCandidate);
                }
                else if (File.Exists(exeCandidate))
                {
                    targetFile = exeCandidate;
                }
                else if (File.Exists(unixCandidate) && Path.DirectorySeparatorChar == '/')
                {
                    targetFile = unixCandidate;
                }
                else if (File.Exists(cmdCandidate))
                {
                    targetFile = cmdCandidate;
                    viaComSpec = true;
                }
            }

            if (targetFile == null)
            {
                combinedError = "Unable to locate " + toolName + " toolchain binary.";
                return 2;
            }

            var argSb = new StringBuilder();
            if (!string.IsNullOrEmpty(prefixArgs))
            {
                argSb.Append(prefixArgs);
            }
            for (int i = 0; i < args.Length; i++)
            {
                if (argSb.Length > 0) argSb.Append(' ');
                argSb.Append(QuoteArg(args[i]));
            }

            var psi = new ProcessStartInfo();
            if (viaComSpec)
            {
                psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
                psi.Arguments = "/c " + QuoteArg(targetFile) + " " + argSb.ToString();
            }
            else
            {
                psi.FileName = targetFile;
                psi.Arguments = argSb.ToString();
            }
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            try
            {
                using (Process p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    combinedError = string.IsNullOrEmpty(stderr) ? stdout : stderr;
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                combinedError = ex.Message;
                return 2;
            }
        }

        private static string QuoteArg(string val)
        {
            if (string.IsNullOrEmpty(val)) return "\"\"";
            return "\"" + val.Replace("\"", "\\\"") + "\"";
        }

        private delegate T IoOp<T>();

        private static T ExecuteFileIo<T>(IoOp<T> action)
        {
            try
            {
                return action();
            }
            catch (IOException ex)
            {
                throw new VmRuntimeException("File I/O error: " + ex.Message, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new VmRuntimeException("File I/O permission denied: " + ex.Message, ex);
            }
        }
    }
}
