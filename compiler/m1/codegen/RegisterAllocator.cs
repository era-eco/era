using System;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Sema;

namespace Era.M1.Compiler.Codegen
{
    public sealed class RegisterAllocator
    {
        public const int MaxRegisterCount = 65535;

        private readonly int _localCount;
        private readonly SourceSpan _span;
        private int _tempTop;
        private int _maxRegistersUsed;

        public RegisterAllocator(int localCount)
            : this(localCount, new SourceSpan(string.Empty, 1, 1))
        {
        }

        public RegisterAllocator(int localCount, SourceSpan span)
        {
            if (localCount < 0)
            {
                throw new ArgumentOutOfRangeException("localCount", "Local count cannot be negative.");
            }
            if (localCount > MaxRegisterCount)
            {
                throw new SemanticException(
                    string.Format("Function requires {0} registers, exceeding maximum of {1}", localCount, MaxRegisterCount),
                    span);
            }

            _localCount = localCount;
            _span = span;
            _tempTop = localCount;
            _maxRegistersUsed = localCount;
        }

        public int LocalCount
        {
            get { return _localCount; }
        }

        public int CurrentTempTop
        {
            get { return _tempTop; }
        }

        public int MaxRegistersUsed
        {
            get { return _maxRegistersUsed; }
        }

        public ushort AllocateTemp()
        {
            return AllocateBlock(1);
        }

        public ushort AllocateBlock(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException("count", "Register block count cannot be negative.");
            }
            if (count == 0)
            {
                return (ushort)_tempTop;
            }

            long nextTop = (long)_tempTop + (long)count;
            if (nextTop > MaxRegisterCount)
            {
                throw new SemanticException(
                    string.Format("Function requires {0} registers, exceeding maximum of {1}", nextTop, MaxRegisterCount),
                    _span);
            }

            int baseReg = _tempTop;
            _tempTop = (int)nextTop;
            if (_tempTop > _maxRegistersUsed)
            {
                _maxRegistersUsed = _tempTop;
            }

            return (ushort)baseReg;
        }

        public void ReleaseTo(int savedTempTop)
        {
            if (savedTempTop < _localCount || savedTempTop > _tempTop)
            {
                throw new ArgumentOutOfRangeException("savedTempTop", "Invalid temporary register watermark.");
            }

            _tempTop = savedTempTop;
        }
    }
}
