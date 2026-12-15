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

    public class VmRuntimeException : Exception
    {
        public VmRuntimeException(string message)
            : base(message)
        {
        }

        public VmRuntimeException(string message, Exception innerException)
            : base(message, innerException)
        {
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

        private static string FormatUncaughtMessage(string typeName, string msg, string stackTrace)
        {
            string resolvedType = string.IsNullOrEmpty(typeName) ? "Error" : typeName;
            string header = string.IsNullOrEmpty(msg)
                ? ("Uncaught " + resolvedType)
                : ("Uncaught " + resolvedType + ": " + msg);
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
        private SpaceRuntimePolicy _spacePolicy;
        private SpaceBridgeRegistry _spaceBridge;
        private Dictionary<long, int> _spaceHandleOwners;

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

        public VirtualMachine(ErabModule module, TextWriter stdout, int maxCallDepth, long maxExecutionSteps, int gcThreshold, IVmHost host, SpaceRuntimePolicy spacePolicy)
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
            _spacePolicy = spacePolicy;
        }

        public SpaceRuntimePolicy SpacePolicy
        {
            get { return _spacePolicy; }
            set { _spacePolicy = value; }
        }

        public SpaceBridgeRegistry SpaceBridge
        {
            get { return _spaceBridge; }
            set { _spaceBridge = value; }
        }

        private SpaceBridgeRegistry EnsureSpaceBridge()
        {
            if (_spaceBridge == null)
            {
                _spaceBridge = new SpaceBridgeRegistry(_spacePolicy ?? new SpaceRuntimePolicy());
            }
            return _spaceBridge;
        }

        private void CleanupSpaceResources()
        {
            _heap.ReleaseAllExternalHandles();
            if (_spaceHandleOwners != null)
            {
                _spaceHandleOwners.Clear();
            }
            if (_spaceBridge != null)
            {
                SpaceBridgeRegistry bridge = _spaceBridge;
                _spaceBridge = null;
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
            List<ConstantEntry> constants = _module.Constants;
            List<FunctionEntry> functions = _module.Functions;
            List<Instruction> instructions = _module.Instructions;

            if (functions == null || constants == null || instructions == null)
            {
                throw new VmRuntimeException("Module contains uninitialized section list.");
            }

            if (_module.EntryFuncIndex == -1)
            {
                return;
            }

            if (_module.EntryFuncIndex < -1 || _module.EntryFuncIndex >= functions.Count)
            {
                throw new VmRuntimeException("EntryFuncIndex is out of range.");
            }

            FunctionEntry entryFunc = functions[_module.EntryFuncIndex];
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
            bool hasCatchableHandlers = isV14 && _module.ExceptionHandlers != null && _module.ExceptionHandlers.Count > 0;
            List<CallFrame> frames = new List<CallFrame>(64);
            frames.Add(new CallFrame(_module.EntryFuncIndex, entryFunc, 0, false));
            if (_module.EntryFuncIndex >= 0 && _module.EntryFuncIndex < _profiler.FunctionCalls.Length)
            {
                _profiler.FunctionCalls[_module.EntryFuncIndex]++;
            }
            RootScanner rootScanner = delegate(RootVisitor visit)
            {
                ScanRoots(frames, visit);
            };
            long steps = 0;

            try
            {
            while (frames.Count > 0)
            {
                CallFrame frame = frames[frames.Count - 1];
                if (frame.Ip >= frame.EndIp)
                {
                    throw new VmRuntimeException("Instruction pointer fell off end of function");
                }

                if (steps >= _maxExecutionSteps)
                {
                    throw new VmRuntimeException("Execution step limit exceeded.");
                }
                steps++;
                _profiler.TotalSteps = steps;

                Instruction ins = instructions[frame.Ip++];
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
                            if (frames.Count >= _maxCallDepth) throw new VmRuntimeException("Call stack overflow");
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

                            if (frames.Count == 0) return;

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
                            EraStringObj left = RequireNonNullString(regs[ins.B], "STRCONCAT left operand is null or not a string.");
                            EraStringObj right = RequireNonNullString(regs[ins.C], "STRCONCAT right operand is null or not a string.");
                            string combined = left.Value + right.Value;
                            int newId = _heap.AllocateString(combined, rootScanner);
                            regs[ins.A] = EraValue.FromObject(newId);
                        }
                        break;

                    case Opcode.STRLEN:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length) throw new VmRuntimeException("STRLEN register index out of bounds.");
                            EraStringObj sObj = RequireNonNullString(regs[ins.B], "STRLEN target is null or not a string.");
                            regs[ins.A] = EraValue.FromNumber(Encoding.UTF8.GetByteCount(sObj.Value));
                        }
                        break;

                    case Opcode.STRBYTE:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || ins.C >= regs.Length) throw new VmRuntimeException("STRBYTE register index out of bounds.");
                            EraStringObj sObj = RequireNonNullString(regs[ins.B], "STRBYTE target is null or not a string.");
                            byte[] utf8 = Encoding.UTF8.GetBytes(sObj.Value);
                            int index = ReadIndexOperand(regs[ins.C], utf8.Length, "String index out of bounds.");
                            regs[ins.A] = EraValue.FromNumber(utf8[index]);
                        }
                        break;

                    case Opcode.STRSLICE:
                        {
                            if (!isV11) throw new VmRuntimeException("Unknown opcode.");
                            if (ins.A >= regs.Length || ins.B >= regs.Length || (int)ins.C + 1 >= regs.Length) throw new VmRuntimeException("STRSLICE register index out of bounds.");
                            EraStringObj sObj = RequireNonNullString(regs[ins.B], "STRSLICE target is null or not a string.");
                            byte[] utf8 = Encoding.UTF8.GetBytes(sObj.Value);
                            int start = ReadRangeEndpoint(regs[ins.C], utf8.Length, "String slice start out of bounds.");
                            int count = ReadRangeEndpoint(regs[ins.C + 1], utf8.Length - start, "String slice length out of bounds.");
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
                            EraListObj list = RequireManaged<EraListObj>(regs[ins.A], "LISTADD target is null or not a List.");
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
                            EraListObj list = RequireManaged<EraListObj>(regs[ins.B], "LISTGET target is null or not a List.");
                            if (list.ElementKind != ValueKind.Void && list.ElementKind != elemKind)
                            {
                                throw new VmRuntimeException("LISTGET element kind does not match list type.");
                            }
                            int index = ReadIndexOperand(regs[ins.C], list.Items.Count, "List index out of bounds.");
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
                            EraListObj list = RequireManaged<EraListObj>(regs[ins.A], "LISTSET target is null or not a List.");
                            if (list.ElementKind != ValueKind.Void && list.ElementKind != elemKind)
                            {
                                throw new VmRuntimeException("LISTSET element kind does not match list type.");
                            }
                            int index = ReadIndexOperand(regs[ins.B], list.Items.Count, "List index out of bounds.");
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
                            EraListObj list = RequireManaged<EraListObj>(regs[ins.B], "LISTLEN target is null or not a List.");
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
                            EraInstanceObj inst = RequireManaged<EraInstanceObj>(regs[ins.B], "GETFIELD target is null or not an object instance.");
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
                            EraInstanceObj inst = RequireManaged<EraInstanceObj>(regs[ins.A], "SETFIELD target is null or not an object instance.");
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
                            if (_spaceBridge != null && fieldKind == ValueKind.Int64)
                            {
                                long rawHandle = regs[ins.C].Int64Value;
                                if (SpaceBridgeRegistry.IsHandleValue(rawHandle) && _spaceBridge.IsOpen(rawHandle))
                                {
                                    BindSpaceHandleToObject(regs[ins.A].ObjectId, rawHandle);
                                }
                            }
                        }
                        break;

                    case Opcode.SYSCALL:
                        {
                            if (!isV12) throw new VmRuntimeException("Unknown opcode.");
                            _profiler.SyscallCount++;
                            ExecuteSyscall(ins, regs, isV13, isV14, isV15, rootScanner);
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
                            if (frames.Count >= _maxCallDepth) throw new VmRuntimeException("Call stack overflow");
                            if (_module.Signatures == null || ins.Aux >= _module.Signatures.Count) throw new VmRuntimeException("CALL_INDIRECT signature out of bounds.");
                            if (ins.B >= regs.Length) throw new VmRuntimeException("CALL_INDIRECT closure register out of bounds.");

                            ErabFuncSig sig = _module.Signatures[ins.Aux];
                            EraClosureObj closure = RequireManaged<EraClosureObj>(regs[ins.B], "CALL_INDIRECT target is null or not a closure.");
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
                            EraClosureObj closure = RequireManaged<EraClosureObj>(regs[ins.B], "GETCAPTURE target is null or not a closure.");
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
                                if (r == 0) throw new VmRuntimeException("Division by zero");
                                int q = (l == int.MinValue && r == -1) ? int.MinValue : (l / r);
                                regs[ins.A] = EraValue.FromInt32(q);
                            }
                            else
                            {
                                if (r == 0) throw new VmRuntimeException("Modulo by zero");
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
                                if (r == 0L) throw new VmRuntimeException("Division by zero");
                                long q = (l == long.MinValue && r == -1L) ? long.MinValue : (l / r);
                                regs[ins.A] = EraValue.FromInt64(q);
                            }
                            else
                            {
                                if (r == 0L) throw new VmRuntimeException("Modulo by zero");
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

                    case Opcode.HALT:
                        return;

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
                catch (SpaceBridgeException spaceEx)
                {
                    if (!hasCatchableHandlers ||
                        !TryHandleSpaceTrap(frames, spaceEx, rootScanner))
                    {
                        throw new VmRuntimeException("Space error (" + spaceEx.ErrorKind + "): " + spaceEx.Message, spaceEx);
                    }
                }
                catch (VmRuntimeException runtimeEx)
                {
                    if (!hasCatchableHandlers ||
                        !TryHandleInternalTrap(frames, runtimeEx, rootScanner))
                    {
                        throw;
                    }
                }
            }
            }
            finally
            {
                CleanupSpaceResources();
            }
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

        private static int ReadIndexOperand(EraValue value, int exclusiveUpperBound, string oobMessage)
        {
            if (value.Kind != ValueKind.Number)
            {
                throw new VmRuntimeException("Index operand does not hold a Number.");
            }
            double raw = value.NumberValue;
            if (double.IsNaN(raw) || double.IsInfinity(raw) || raw < 0.0 || raw >= exclusiveUpperBound || Math.Floor(raw) != raw)
            {
                throw new VmRuntimeException(oobMessage);
            }
            return (int)raw;
        }

        private static int ReadRangeEndpoint(EraValue value, int inclusiveUpperBound, string oobMessage)
        {
            if (value.Kind != ValueKind.Number)
            {
                throw new VmRuntimeException("Slice operand does not hold a Number.");
            }
            double raw = value.NumberValue;
            if (double.IsNaN(raw) || double.IsInfinity(raw) || raw < 0.0 || raw > inclusiveUpperBound || Math.Floor(raw) != raw)
            {
                throw new VmRuntimeException(oobMessage);
            }
            return (int)raw;
        }

        private EraStringObj RequireNonNullString(EraValue value, string message)
        {
            return RequireManaged<EraStringObj>(value, message);
        }

        private T RequireManaged<T>(EraValue value, string message) where T : HeapObject
        {
            if (value.Kind != ValueKind.ObjectRef || value.IsNull)
            {
                throw new VmRuntimeException(message);
            }
            T obj;
            if (!_heap.TryGetManaged<T>(value.ObjectId, out obj))
            {
                throw new VmRuntimeException(message);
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

        private static void ScanRoots(List<CallFrame> frames, RootVisitor visit)
        {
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

        private void ExecuteSyscall(Instruction ins, EraValue[] regs, bool isV13, bool isV14, bool isV15, RootScanner rootScanner)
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
            if (!isV15 && ins.B >= NativeSyscalls.SpaceOpen)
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
                        int idx = ReadIndexOperand(regs[ins.C], _host.ArgCount, "Program argument index out of bounds.");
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
                            if (double.IsNaN(n) || double.IsInfinity(n) || n < 0.0 || n > 255.0) throw new VmRuntimeException("Byte value out of range (0..255).");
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
                            throw new VmRuntimeException("str_from_byte value out of range (0..255).");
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
                            throw new VmRuntimeException("Invalid integer string: '" + s + "'.");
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
                        EraListObj list = RequireManaged<EraListObj>(regs[ins.C], "list_remove_at requires non-null List.");
                        int idx = regs[ins.C + 1].Int32Value;
                        if (idx < 0 || idx >= list.Items.Count)
                        {
                            throw new VmRuntimeException("List index out of bounds.");
                        }
                        list.Items.RemoveAt(idx);
                    }
                    break;

                case NativeSyscalls.ListClear:
                    {
                        EraListObj list = RequireManaged<EraListObj>(regs[ins.C], "list_clear requires non-null List.");
                        list.Items.Clear();
                    }
                    break;

                case NativeSyscalls.SysSleepMs:
                    {
                        long ms = regs[ins.C].Int64Value;
                        if (ms < 0L)
                        {
                            throw new VmRuntimeException("Sleep duration must be non-negative.");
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
                                throw new VmRuntimeException("Invalid UTC time part index.");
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
                            throw new VmRuntimeException("sec_random_hex byte count must be between 0 and 4096.");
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

                case NativeSyscalls.SpaceOpen:
                    {
                        string spaceId = RequireNonNullString(regs[ins.C], "_space_open requires non-null spaceId.").Value;
                        string configJson = regs[ins.C + 1].IsNull
                            ? string.Empty
                            : RequireNonNullString(regs[ins.C + 1], "_space_open requires string configJson.").Value;
                        long handle = EnsureSpaceBridge().Open(spaceId, configJson);
                        regs[ins.A] = EraValue.FromInt64(handle);
                    }
                    break;

                case NativeSyscalls.SpaceCall:
                    {
                        long handle = regs[ins.C].Int64Value;
                        string op = RequireNonNullString(regs[ins.C + 1], "_space_call requires non-null op.").Value;
                        string argsJson = regs[ins.C + 2].IsNull
                            ? string.Empty
                            : RequireNonNullString(regs[ins.C + 2], "_space_call requires string argsJson.").Value;
                        string resultJson = EnsureSpaceBridge().Call(handle, op, argsJson);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(resultJson ?? string.Empty, rootScanner));
                    }
                    break;

                case NativeSyscalls.SpaceCallBin:
                    {
                        long handle = regs[ins.C].Int64Value;
                        string op = RequireNonNullString(regs[ins.C + 1], "_space_call_bin requires non-null op.").Value;
                        double[] input = ReadDoubleListArg(regs[ins.C + 2], "_space_call_bin requires List<double> data.");
                        string metaJson = regs[ins.C + 3].IsNull
                            ? string.Empty
                            : RequireNonNullString(regs[ins.C + 3], "_space_call_bin requires string metaJson.").Value;
                        double[] output = EnsureSpaceBridge().CallBin(handle, op, input, metaJson);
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

                case NativeSyscalls.SpaceClose:
                    {
                        long handle = regs[ins.C].Int64Value;
                        CloseSpaceHandle(handle);
                    }
                    break;

                case NativeSyscalls.SpaceInfo:
                    {
                        string spaceId = RequireNonNullString(regs[ins.C], "_space_info requires non-null spaceId.").Value;
                        string infoJson = EnsureSpaceBridge().Info(spaceId);
                        regs[ins.A] = EraValue.FromObject(_heap.AllocateString(infoJson ?? string.Empty, rootScanner));
                    }
                    break;

                case NativeSyscalls.SpaceAvailable:
                    {
                        string spaceId = RequireNonNullString(regs[ins.C], "_space_available requires non-null spaceId.").Value;
                        bool avail = EnsureSpaceBridge().IsAvailable(spaceId);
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
                int activeIp = cf.Ip - 1;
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
                int activeIp = cf.Ip - 1;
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

        private void BindSpaceHandleToObject(int objectId, long handle)
        {
            SpaceBridgeRegistry bridge = _spaceBridge;
            if (bridge == null || objectId < 0)
            {
                return;
            }
            if (_spaceHandleOwners == null)
            {
                _spaceHandleOwners = new Dictionary<long, int>();
            }
            int prevOwner;
            if (_spaceHandleOwners.TryGetValue(handle, out prevOwner) && prevOwner != objectId)
            {
                _heap.UnregisterExternalHandle(prevOwner);
            }
            _spaceHandleOwners[handle] = objectId;
            _heap.RegisterExternalHandle(objectId, handle, delegate(long h)
            {
                if (_spaceHandleOwners != null)
                {
                    _spaceHandleOwners.Remove(h);
                }
                bridge.Close(h);
            });
        }

        private void CloseSpaceHandle(long handle)
        {
            if (_spaceHandleOwners != null)
            {
                int ownerId;
                if (_spaceHandleOwners.TryGetValue(handle, out ownerId))
                {
                    _spaceHandleOwners.Remove(handle);
                    _heap.UnregisterExternalHandle(ownerId);
                }
            }
            if (_spaceBridge != null)
            {
                _spaceBridge.Close(handle);
            }
        }

        private bool TryHandleSpaceTrap(List<CallFrame> frames, SpaceBridgeException spaceEx, RootScanner rootScanner)
        {
            if (spaceEx == null)
            {
                return false;
            }

            string preferredKind = string.IsNullOrEmpty(spaceEx.ErrorKind)
                ? SpaceBridgeException.KindSpaceError
                : spaceEx.ErrorKind;

            if (TryHandleRuntimeTrap(frames, preferredKind, spaceEx.Message, rootScanner))
            {
                return true;
            }
            if (!string.Equals(preferredKind, SpaceBridgeException.KindSpaceError, StringComparison.Ordinal) &&
                TryHandleRuntimeTrap(frames, SpaceBridgeException.KindSpaceError, spaceEx.Message, rootScanner))
            {
                return true;
            }
            return false;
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

            string preferredTypeName;
            if (!TryClassifyRuntimeTrap(runtimeEx.Message, out preferredTypeName))
            {
                return false;
            }

            return TryHandleRuntimeTrap(frames, preferredTypeName, runtimeEx.Message, rootScanner);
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

        private string FormatStackTrace(List<CallFrame> frames)
        {
            if (frames == null || frames.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            for (int f = frames.Count - 1; f >= 0; f--)
            {
                CallFrame cf = frames[f];
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }
                string fnName = GetFunctionDisplayName(cf.FunctionIndex, cf.Function);
                int relOffset = (cf.Ip - 1) - (int)cf.Function.CodeOffset;
                if (relOffset < 0) relOffset = 0;
                sb.Append("  at ");
                sb.Append(fnName);
                sb.Append(" (ip ");
                sb.Append(relOffset.ToString(CultureInfo.InvariantCulture));
                sb.Append(')');
            }
            return sb.ToString();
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
            if (thrownVal.IsNull)
            {
                return new VmUncaughtException("NullReferenceError", "Cannot throw null error.", stackTrace);
            }

            EraStringObj strObj;
            if (_heap.TryGetManaged<EraStringObj>(thrownVal.ObjectId, out strObj))
            {
                return new VmUncaughtException("Error", strObj.Value, stackTrace);
            }

            EraInstanceObj instObj;
            if (_heap.TryGetManaged<EraInstanceObj>(thrownVal.ObjectId, out instObj))
            {
                string typeName = "Error";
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

                string msg = string.Empty;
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

                return new VmUncaughtException(typeName, msg, stackTrace);
            }

            return new VmUncaughtException("Error", FormatObjectSummary(thrownVal), stackTrace);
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
