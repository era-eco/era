using System;
using Era.M1.Bytecode;
using Era.M1.Gc;

namespace Era.M1.Vm
{
    public sealed class CallFrame
    {
        public readonly int FunctionIndex;
        public readonly FunctionEntry Function;
        public readonly EraValue[] Registers;
        public readonly int EndIp;
        public readonly ushort ReturnRegister;
        public readonly bool HasReturnRegister;
        public int Ip;
        public int LastExecutedIp;

        public CallFrame(int functionIndex, FunctionEntry function, ushort returnRegister, bool hasReturnRegister)
        {
            if (function == null)
            {
                throw new ArgumentNullException("function");
            }

            ulong endIp = (ulong)function.CodeOffset + (ulong)function.CodeLength;
            if (endIp > (ulong)int.MaxValue)
            {
                throw new VmRuntimeException("Function code slice exceeds maximum instruction index.");
            }

            FunctionIndex = functionIndex;
            Function = function;
            Registers = new EraValue[function.RegisterCount];
            Ip = (int)function.CodeOffset;
            LastExecutedIp = Ip;
            EndIp = (int)endIp;
            ReturnRegister = returnRegister;
            HasReturnRegister = hasReturnRegister;
        }

        public void ClearRegisters()
        {
            if (Registers != null && Registers.Length > 0)
            {
                Array.Clear(Registers, 0, Registers.Length);
            }
        }
    }
}
