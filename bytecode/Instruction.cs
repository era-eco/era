using System.Globalization;

namespace Era.M1.Bytecode
{
    public struct Instruction
    {
        public readonly Opcode Op;
        public readonly byte Aux;
        public readonly ushort A;
        public readonly ushort B;
        public readonly ushort C;

        public Instruction(Opcode op, byte aux, ushort a, ushort b, ushort c)
        {
            Op = op;
            Aux = aux;
            A = a;
            B = b;
            C = c;
        }

        public Instruction(Opcode op, ushort a, ushort b, ushort c)
            : this(op, 0, a, b, c)
        {
        }

        public Instruction(Opcode op, ushort a, ushort b)
            : this(op, 0, a, b, 0)
        {
        }

        public Instruction(Opcode op, ushort a)
            : this(op, 0, a, 0, 0)
        {
        }

        public Instruction(Opcode op)
            : this(op, 0, 0, 0, 0)
        {
        }

        public override string ToString()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} aux={1} a={2} b={3} c={4}",
                Op,
                Aux,
                A,
                B,
                C);
        }
    }
}
