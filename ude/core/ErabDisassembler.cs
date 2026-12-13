using System;
using System.Globalization;
using System.Text;
using Era.M1.Bytecode;
using Era.M1.Loader;

namespace Era.Ude.Core
{
    // Formats an ErabModule into human-readable register bytecode disassembly.
    public static class ErabDisassembler
    {
        public static string DisassembleFile(string erabPath)
        {
            ErabModule module = ErabReader.Read(erabPath);
            ErabValidator.Validate(module);
            return Disassemble(module);
        }

        public static string Disassemble(ErabModule module)
        {
            if (module == null)
            {
                throw new ArgumentNullException("module");
            }

            var sb = new StringBuilder();
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "; ERA Bytecode (.erab) v{0}.{1} | EntryFunc={2} | Symbols={3} | Constants={4} | Functions={5} | Instructions={6}",
                module.MajorVersion,
                module.MinorVersion,
                module.EntryFuncIndex,
                module.Symbols.Count,
                module.Constants.Count,
                module.Functions.Count,
                module.Instructions.Count);
            sb.AppendLine();

            if (module.Constants.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(".constants");
                for (int i = 0; i < module.Constants.Count; i++)
                {
                    ConstantEntry c = module.Constants[i];
                    if (c.Tag == ConstTag.Number)
                    {
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "  k{0} = number {1}",
                            i,
                            c.NumberValue.ToString("G15", CultureInfo.InvariantCulture));
                        sb.AppendLine();
                    }
                    else if (c.Tag == ConstTag.Int64)
                    {
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "  k{0} = int64 {1}",
                            i,
                            c.Int64Value.ToString(CultureInfo.InvariantCulture));
                        sb.AppendLine();
                    }
                    else if (c.Tag == ConstTag.Float32)
                    {
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "  k{0} = float32 {1}",
                            i,
                            c.Float32Value.ToString("R", CultureInfo.InvariantCulture));
                        sb.AppendLine();
                    }
                    else
                    {
                        string sym = SafeSymbol(module, c.StringSymIdx);
                        sb.AppendFormat(CultureInfo.InvariantCulture, "  k{0} = string \"{1}\"", i, sym);
                        sb.AppendLine();
                    }
                }
            }

            for (int f = 0; f < module.Functions.Count; f++)
            {
                FunctionEntry fn = module.Functions[f];
                string fnName = SafeSymbol(module, fn.NameSymIdx);
                string entryTag = (f == module.EntryFuncIndex) ? " [entry]" : string.Empty;

                sb.AppendLine();
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    ".func #{0} {1}{2} (arity={3}, regs={4}, returns={5}, offset={6}, len={7})",
                    f,
                    fnName,
                    entryTag,
                    fn.Arity,
                    fn.RegisterCount,
                    fn.ReturnKind,
                    fn.CodeOffset,
                    fn.CodeLength);
                sb.AppendLine();

                int start = (int)fn.CodeOffset;
                int end = start + (int)fn.CodeLength;
                for (int ip = start; ip < end && ip < module.Instructions.Count; ip++)
                {
                    Instruction ins = module.Instructions[ip];
                    sb.AppendFormat(
                        CultureInfo.InvariantCulture,
                        "  {0:D4}: {1}",
                        ip - start,
                        FormatInstruction(module, ins));
                    sb.AppendLine();
                }
            }

            return sb.ToString();
        }

        private static string FormatInstruction(ErabModule module, Instruction ins)
        {
            switch (ins.Op)
            {
                case Opcode.NOP:
                    return "NOP";

                case Opcode.LOADK:
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "LOADK   r{0}, k{1}    ; {2}",
                        ins.A,
                        ins.B,
                        FormatConstantValue(module, ins.B));

                case Opcode.MOVE:
                    return string.Format(CultureInfo.InvariantCulture, "MOVE    r{0}, r{1}", ins.A, ins.B);

                case Opcode.ADD:
                    return string.Format(CultureInfo.InvariantCulture, "ADD     r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.SUB:
                    return string.Format(CultureInfo.InvariantCulture, "SUB     r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.MUL:
                    return string.Format(CultureInfo.InvariantCulture, "MUL     r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.DIV:
                    return string.Format(CultureInfo.InvariantCulture, "DIV     r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.MOD:
                    return string.Format(CultureInfo.InvariantCulture, "MOD     r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.NEG:
                    return string.Format(CultureInfo.InvariantCulture, "NEG     r{0}, r{1}", ins.A, ins.B);

                case Opcode.LOADB:
                    return string.Format(CultureInfo.InvariantCulture, "LOADB   r{0}, {1}", ins.A, ins.B != 0 ? "true" : "false");

                case Opcode.NOT:
                    return string.Format(CultureInfo.InvariantCulture, "NOT     r{0}, r{1}", ins.A, ins.B);

                case Opcode.CMPEQ:
                    return string.Format(CultureInfo.InvariantCulture, "CMPEQ   r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.CMPNE:
                    return string.Format(CultureInfo.InvariantCulture, "CMPNE   r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.CMPLT:
                    return string.Format(CultureInfo.InvariantCulture, "CMPLT   r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.CMPLE:
                    return string.Format(CultureInfo.InvariantCulture, "CMPLE   r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.CMPGT:
                    return string.Format(CultureInfo.InvariantCulture, "CMPGT   r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.CMPGE:
                    return string.Format(CultureInfo.InvariantCulture, "CMPGE   r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.JMP:
                    return string.Format(CultureInfo.InvariantCulture, "JMP     {0:D4}", (uint)ins.B | ((uint)ins.C << 16));

                case Opcode.JMP_IF_FALSE:
                    return string.Format(CultureInfo.InvariantCulture, "JMPF    r{0}, {1:D4}", ins.A, (uint)ins.B | ((uint)ins.C << 16));

                case Opcode.CALL:
                    return FormatCall(module, ins);

                case Opcode.RET:
                    return ins.Aux == 0
                        ? "RET"
                        : string.Format(CultureInfo.InvariantCulture, "RET     r{0}", ins.A);

                case Opcode.PRINT:
                    return string.Format(CultureInfo.InvariantCulture, "PRINT   r{0}", ins.A);

                case Opcode.PRINT_BOOL:
                    return string.Format(CultureInfo.InvariantCulture, "PRINTB  r{0}", ins.A);

                case Opcode.PRINT_STR:
                    return string.Format(CultureInfo.InvariantCulture, "PRINTS  r{0}", ins.A);

                case Opcode.PRINT_OBJ:
                    return string.Format(CultureInfo.InvariantCulture, "PRINTO  r{0}", ins.A);

                case Opcode.LOADNULL:
                    return string.Format(CultureInfo.InvariantCulture, "LDNULL  r{0}", ins.A);

                case Opcode.LOADS:
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "LOADS   r{0}, k{1}    ; {2}",
                        ins.A,
                        ins.B,
                        FormatConstantValue(module, ins.B));

                case Opcode.STRCONCAT:
                    return string.Format(CultureInfo.InvariantCulture, "CONCAT  r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.STRLEN:
                    return string.Format(CultureInfo.InvariantCulture, "STRLEN  r{0}, r{1}", ins.A, ins.B);

                case Opcode.STRBYTE:
                    return string.Format(CultureInfo.InvariantCulture, "STRBYTE r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.STRSLICE:
                    return string.Format(CultureInfo.InvariantCulture, "STRSLC  r{0}, r{1}, r{2}..r{3}", ins.A, ins.B, ins.C, ins.C + 1);

                case Opcode.NEWLIST:
                    return string.Format(CultureInfo.InvariantCulture, "NEWLIST r{0}, kind={1}", ins.A, ins.Aux);

                case Opcode.LISTADD:
                    return string.Format(CultureInfo.InvariantCulture, "LISTADD r{0}, r{1}", ins.A, ins.B);

                case Opcode.LISTGET:
                    return string.Format(CultureInfo.InvariantCulture, "LISTGET r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.LISTSET:
                    return string.Format(CultureInfo.InvariantCulture, "LISTSET r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.LISTLEN:
                    return string.Format(CultureInfo.InvariantCulture, "LISTLEN r{0}, r{1}", ins.A, ins.B);

                case Opcode.NEWOBJ:
                    return string.Format(CultureInfo.InvariantCulture, "NEWOBJ  r{0}, type#{1}", ins.A, ins.B);

                case Opcode.GETFIELD:
                    return string.Format(CultureInfo.InvariantCulture, "GETFLD  r{0}, r{1}.{2}", ins.A, ins.B, ins.C);

                case Opcode.SETFIELD:
                    return string.Format(CultureInfo.InvariantCulture, "SETFLD  r{0}.{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.SYSCALL:
                    NativeSyscallDesc sys;
                    string sysName = NativeSyscalls.TryGet(ins.B, out sys) ? sys.Name : ("sys#" + ins.B.ToString(CultureInfo.InvariantCulture));
                    return string.Format(CultureInfo.InvariantCulture, "SYSCALL r{0} = {1}(args={2}, base=r{3})", ins.A, sysName, ins.Aux, ins.C);

                case Opcode.MKCLOSURE:
                    return string.Format(CultureInfo.InvariantCulture, "MKCLOS  r{0} = fn#{1}(caps={2}, base=r{3})", ins.A, ins.B, ins.Aux, ins.C);

                case Opcode.CALL_INDIRECT:
                    return string.Format(CultureInfo.InvariantCulture, "CALLIND r{0} = r{1}(sig#{2}, base=r{3})", ins.A, ins.B, ins.Aux, ins.C);

                case Opcode.GETCAPTURE:
                    return string.Format(CultureInfo.InvariantCulture, "GETCAP  r{0} = r{1}[{2}]", ins.A, ins.B, ins.C);

                case Opcode.LOADI32:
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "LOADI32 r{0}, {1}",
                        ins.A,
                        unchecked((int)((uint)ins.B | ((uint)ins.C << 16))));

                case Opcode.LOADI64:
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "LOADI64 r{0}, k{1}    ; {2}",
                        ins.A,
                        ins.B,
                        FormatConstantValue(module, ins.B));

                case Opcode.LOADF32:
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "LOADF32 r{0}, k{1}    ; {2}",
                        ins.A,
                        ins.B,
                        FormatConstantValue(module, ins.B));

                case Opcode.ADDI:
                    return string.Format(CultureInfo.InvariantCulture, "ADDI    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.SUBI:
                    return string.Format(CultureInfo.InvariantCulture, "SUBI    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.MULI:
                    return string.Format(CultureInfo.InvariantCulture, "MULI    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.DIVI:
                    return string.Format(CultureInfo.InvariantCulture, "DIVI    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.MODI:
                    return string.Format(CultureInfo.InvariantCulture, "MODI    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.NEGI:
                    return string.Format(CultureInfo.InvariantCulture, "NEGI    r{0}, r{1}", ins.A, ins.B);

                case Opcode.ADDL:
                    return string.Format(CultureInfo.InvariantCulture, "ADDL    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.SUBL:
                    return string.Format(CultureInfo.InvariantCulture, "SUBL    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.MULL:
                    return string.Format(CultureInfo.InvariantCulture, "MULL    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.DIVL:
                    return string.Format(CultureInfo.InvariantCulture, "DIVL    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.MODL:
                    return string.Format(CultureInfo.InvariantCulture, "MODL    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.NEGL:
                    return string.Format(CultureInfo.InvariantCulture, "NEGL    r{0}, r{1}", ins.A, ins.B);

                case Opcode.ADDF:
                    return string.Format(CultureInfo.InvariantCulture, "ADDF    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.SUBF:
                    return string.Format(CultureInfo.InvariantCulture, "SUBF    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.MULF:
                    return string.Format(CultureInfo.InvariantCulture, "MULF    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.DIVF:
                    return string.Format(CultureInfo.InvariantCulture, "DIVF    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.MODF:
                    return string.Format(CultureInfo.InvariantCulture, "MODF    r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.NEGF:
                    return string.Format(CultureInfo.InvariantCulture, "NEGF    r{0}, r{1}", ins.A, ins.B);

                case Opcode.CMPEQ_I:
                    return string.Format(CultureInfo.InvariantCulture, "CMPEQ_I r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPNE_I:
                    return string.Format(CultureInfo.InvariantCulture, "CMPNE_I r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPLT_I:
                    return string.Format(CultureInfo.InvariantCulture, "CMPLT_I r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPLE_I:
                    return string.Format(CultureInfo.InvariantCulture, "CMPLE_I r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPGT_I:
                    return string.Format(CultureInfo.InvariantCulture, "CMPGT_I r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPGE_I:
                    return string.Format(CultureInfo.InvariantCulture, "CMPGE_I r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.CMPEQ_L:
                    return string.Format(CultureInfo.InvariantCulture, "CMPEQ_L r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPNE_L:
                    return string.Format(CultureInfo.InvariantCulture, "CMPNE_L r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPLT_L:
                    return string.Format(CultureInfo.InvariantCulture, "CMPLT_L r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPLE_L:
                    return string.Format(CultureInfo.InvariantCulture, "CMPLE_L r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPGT_L:
                    return string.Format(CultureInfo.InvariantCulture, "CMPGT_L r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPGE_L:
                    return string.Format(CultureInfo.InvariantCulture, "CMPGE_L r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.CMPEQ_F:
                    return string.Format(CultureInfo.InvariantCulture, "CMPEQ_F r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPNE_F:
                    return string.Format(CultureInfo.InvariantCulture, "CMPNE_F r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPLT_F:
                    return string.Format(CultureInfo.InvariantCulture, "CMPLT_F r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPLE_F:
                    return string.Format(CultureInfo.InvariantCulture, "CMPLE_F r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPGT_F:
                    return string.Format(CultureInfo.InvariantCulture, "CMPGT_F r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);
                case Opcode.CMPGE_F:
                    return string.Format(CultureInfo.InvariantCulture, "CMPGE_F r{0}, r{1}, r{2}", ins.A, ins.B, ins.C);

                case Opcode.CONV:
                    return string.Format(CultureInfo.InvariantCulture, "CONV    r{0}, r{1}, {2}", ins.A, ins.B, (ConvKind)ins.Aux);

                case Opcode.PRINT_I32:
                    return string.Format(CultureInfo.InvariantCulture, "PRINTI  r{0}", ins.A);
                case Opcode.PRINT_I64:
                    return string.Format(CultureInfo.InvariantCulture, "PRINTL  r{0}", ins.A);
                case Opcode.PRINT_F32:
                    return string.Format(CultureInfo.InvariantCulture, "PRINTF  r{0}", ins.A);

                case Opcode.HALT:
                    return "HALT";

                default:
                    return ins.ToString();
            }
        }

        private static string FormatCall(ErabModule module, Instruction ins)
        {
            string target = (ins.B < module.Functions.Count)
                ? SafeSymbol(module, module.Functions[ins.B].NameSymIdx)
                : ("fn#" + ins.B.ToString(CultureInfo.InvariantCulture));

            var args = new StringBuilder();
            for (int i = 0; i < ins.Aux; i++)
            {
                if (i > 0)
                {
                    args.Append(", ");
                }
                args.Append("r");
                args.Append((ins.C + i).ToString(CultureInfo.InvariantCulture));
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "CALL    r{0} = {1}({2})",
                ins.A,
                target,
                args.ToString());
        }

        private static string FormatConstantValue(ErabModule module, ushort idx)
        {
            if (idx >= module.Constants.Count)
            {
                return "<out-of-range>";
            }
            ConstantEntry c = module.Constants[idx];
            if (c.Tag == ConstTag.Number)
            {
                return c.NumberValue.ToString("G15", CultureInfo.InvariantCulture);
            }
            if (c.Tag == ConstTag.Int64)
            {
                return c.Int64Value.ToString(CultureInfo.InvariantCulture) + "L";
            }
            if (c.Tag == ConstTag.Float32)
            {
                return c.Float32Value.ToString("R", CultureInfo.InvariantCulture) + "f";
            }
            return "\"" + SafeSymbol(module, c.StringSymIdx) + "\"";
        }

        private static string SafeSymbol(ErabModule module, uint symIdx)
        {
            if (symIdx >= (uint)module.Symbols.Count)
            {
                return "<sym#" + symIdx.ToString(CultureInfo.InvariantCulture) + ">";
            }
            return module.Symbols[(int)symIdx] ?? string.Empty;
        }
    }
}
