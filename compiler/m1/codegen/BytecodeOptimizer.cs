using System;
using System.Collections.Generic;
using Era.M1.Bytecode;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;

namespace Era.M1.Compiler.Codegen
{
    /// <summary>
    /// Performs local constant folding, algebraic/short-circuit simplification,
    /// dead-branch pruning on resolved ASTs, and jump-threading/peephole passes on .erab bytecode.
    /// </summary>
    public static class BytecodeOptimizer
    {
        public static ResolvedProgram Optimize(ResolvedProgram program)
        {
            if (program == null)
            {
                throw new ArgumentNullException("program");
            }

            var optFunctions = new List<ResolvedFunction>(program.Functions.Count);
            for (int i = 0; i < program.Functions.Count; i++)
            {
                ResolvedFunction fn = program.Functions[i];
                if (fn == null)
                {
                    optFunctions.Add(null);
                    continue;
                }

                bool dummyTerm;
                List<ResolvedStmt> optBody = OptimizeBlock(fn.Body, out dummyTerm);
                optFunctions.Add(new ResolvedFunction(
                    fn.Index,
                    fn.Name,
                    fn.Arity,
                    fn.ParamTypes,
                    fn.ReturnType,
                    fn.LocalCount,
                    fn.LocalNames,
                    optBody,
                    fn.IsSynthesizedEntry,
                    fn.ThrowsTypes,
                    fn.ReturnTmpSlot,
                    fn.Span));
            }

            return new ResolvedProgram(program.Types, optFunctions, program.EntryFuncIndex);
        }

        public static void OptimizeModule(ErabModule module)
        {
            if (module == null)
            {
                throw new ArgumentNullException("module");
            }

            if (module.Functions.Count == 0 || module.Instructions.Count == 0)
            {
                return;
            }

            var rebuilt = new List<Instruction>(module.Instructions.Count);
            for (int f = 0; f < module.Functions.Count; f++)
            {
                FunctionEntry fn = module.Functions[f];
                int offset = (int)fn.CodeOffset;
                int len = (int)fn.CodeLength;
                if (len <= 0 || offset < 0 || offset + len > module.Instructions.Count)
                {
                    fn.CodeOffset = (uint)rebuilt.Count;
                    for (int k = 0; k < len && offset + k < module.Instructions.Count; k++)
                    {
                        rebuilt.Add(module.Instructions[offset + k]);
                    }
                    continue;
                }

                var slice = new Instruction[len];
                for (int i = 0; i < len; i++)
                {
                    slice[i] = module.Instructions[offset + i];
                }

                ErabFunctionLineTable funcLineTable = FindLineTableForFunction(module.LineTables, (uint)f);
                List<Instruction> compacted = OptimizeFunctionSlice(slice, f, module.ExceptionHandlers, funcLineTable);
                fn.CodeOffset = (uint)rebuilt.Count;
                fn.CodeLength = (uint)compacted.Count;
                rebuilt.AddRange(compacted);
            }

            if (module.ExceptionHandlers != null && module.ExceptionHandlers.Count > 0)
            {
                for (int h = module.ExceptionHandlers.Count - 1; h >= 0; h--)
                {
                    ErabExceptionHandler eh = module.ExceptionHandlers[h];
                    if (eh == null || eh.TryStartOffset >= eh.TryEndOffset)
                    {
                        module.ExceptionHandlers.RemoveAt(h);
                    }
                }
            }

            if (module.LineTables != null && module.LineTables.Count > 0)
            {
                for (int t = module.LineTables.Count - 1; t >= 0; t--)
                {
                    ErabFunctionLineTable lt = module.LineTables[t];
                    if (lt == null || lt.Entries == null || lt.Entries.Count == 0)
                    {
                        module.LineTables.RemoveAt(t);
                    }
                }
            }

            module.Instructions.Clear();
            module.Instructions.AddRange(rebuilt);
        }

        private static ErabFunctionLineTable FindLineTableForFunction(List<ErabFunctionLineTable> tables, uint funcIndex)
        {
            if (tables == null) return null;
            for (int i = 0; i < tables.Count; i++)
            {
                ErabFunctionLineTable lt = tables[i];
                if (lt != null && lt.FuncIndex == funcIndex)
                {
                    return lt;
                }
            }
            return null;
        }

        private static List<Instruction> OptimizeFunctionSlice(
            Instruction[] slice,
            int funcIndex,
            List<ErabExceptionHandler> exceptionHandlers,
            ErabFunctionLineTable lineTable)
        {
            int n = slice.Length;
            if (n == 0)
            {
                return new List<Instruction>();
            }

            int[] oldSrcIndices = null;
            uint[] oldLines = null;
            if (lineTable != null && lineTable.Entries != null && lineTable.Entries.Count > 0)
            {
                oldSrcIndices = new int[n];
                oldLines = new uint[n];
                for (int i = 0; i < n; i++)
                {
                    oldSrcIndices[i] = -1;
                }
                for (int e = 0; e < lineTable.Entries.Count; e++)
                {
                    ErabLineEntry cur = lineTable.Entries[e];
                    if (cur == null || cur.IpOffset >= (uint)n)
                    {
                        continue;
                    }
                    uint endOff = (e + 1 < lineTable.Entries.Count && lineTable.Entries[e + 1] != null)
                        ? lineTable.Entries[e + 1].IpOffset
                        : (uint)n;
                    if (endOff > (uint)n) endOff = (uint)n;
                    for (uint ip = cur.IpOffset; ip < endOff; ip++)
                    {
                        oldSrcIndices[ip] = (int)cur.SourceIndex;
                        oldLines[ip] = cur.Line;
                    }
                }
            }

            // 1. Thread JMP -> JMP and JMP_IF_FALSE -> JMP chains (bounded against infinite loops).
            for (int i = 0; i < n; i++)
            {
                Instruction ins = slice[i];
                if (ins.Op != Opcode.JMP && ins.Op != Opcode.JMP_IF_FALSE)
                {
                    continue;
                }

                uint tgt = DecodeJumpTarget(ins);
                int steps = 0;
                while (tgt < (uint)n && slice[tgt].Op == Opcode.JMP && steps < n)
                {
                    uint nextTgt = DecodeJumpTarget(slice[tgt]);
                    if (nextTgt == tgt)
                    {
                        break;
                    }
                    tgt = nextTgt;
                    steps++;
                }
                slice[i] = EncodeJump(ins.Op, ins.A, tgt);
            }

            // 2. Mark redundant instructions for removal while preserving final terminator.
            bool[] keep = new bool[n];
            for (int i = 0; i < n; i++)
            {
                keep[i] = true;
            }

            for (int i = 0; i < n - 1; i++)
            {
                Instruction ins = slice[i];
                if (ins.Op == Opcode.NOP || (ins.Op == Opcode.MOVE && ins.A == ins.B))
                {
                    keep[i] = false;
                }
            }

            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < n - 1; i++)
                {
                    if (!keep[i] || slice[i].Op != Opcode.JMP)
                    {
                        continue;
                    }

                    uint tgt = DecodeJumpTarget(slice[i]);
                    if (tgt <= (uint)i || tgt >= (uint)n)
                    {
                        continue;
                    }

                    int nextKept = FindNextKept(keep, i + 1);
                    int targetKept = FindNextKept(keep, (int)tgt);
                    if (nextKept >= 0 && targetKept == nextKept)
                    {
                        keep[i] = false;
                        changed = true;
                    }
                }
            }

            // 3. Build old->new local IP remap pointing deleted slots at the next kept instruction.
            int[] newIndexOfKept = new int[n];
            int outCount = 0;
            for (int i = 0; i < n; i++)
            {
                if (keep[i])
                {
                    newIndexOfKept[i] = outCount;
                    outCount++;
                }
            }

            int[] oldToNew = new int[n + 1];
            int nextValidNew = outCount - 1;
            for (int i = n - 1; i >= 0; i--)
            {
                if (keep[i])
                {
                    nextValidNew = newIndexOfKept[i];
                }
                oldToNew[i] = nextValidNew;
            }
            oldToNew[n] = outCount;

            if (exceptionHandlers != null && exceptionHandlers.Count > 0)
            {
                for (int h = 0; h < exceptionHandlers.Count; h++)
                {
                    ErabExceptionHandler eh = exceptionHandlers[h];
                    if (eh == null || eh.FuncIndex != (uint)funcIndex)
                    {
                        continue;
                    }
                    uint newStart = eh.TryStartOffset <= (uint)n ? (uint)oldToNew[(int)eh.TryStartOffset] : (uint)outCount;
                    uint newEnd = eh.TryEndOffset <= (uint)n ? (uint)oldToNew[(int)eh.TryEndOffset] : (uint)outCount;
                    uint newHandler = eh.HandlerOffset < (uint)n
                        ? (uint)oldToNew[(int)eh.HandlerOffset]
                        : (uint)(outCount > 0 ? outCount - 1 : 0);
                    eh.TryStartOffset = newStart;
                    eh.TryEndOffset = newEnd;
                    eh.HandlerOffset = newHandler;
                }
            }

            var result = new List<Instruction>(outCount);
            for (int i = 0; i < n; i++)
            {
                if (!keep[i])
                {
                    continue;
                }

                Instruction ins = slice[i];
                if (ins.Op == Opcode.JMP || ins.Op == Opcode.JMP_IF_FALSE)
                {
                    uint oldTgt = DecodeJumpTarget(ins);
                    uint newTgt = oldTgt < (uint)n ? (uint)oldToNew[(int)oldTgt] : oldTgt;
                    result.Add(EncodeJump(ins.Op, ins.A, newTgt));
                }
                else
                {
                    result.Add(ins);
                }
            }

            if (lineTable != null && oldSrcIndices != null && oldLines != null)
            {
                lineTable.Entries.Clear();
                int lastSrc = -1;
                uint lastLine = 0u;
                uint newIp = 0u;
                for (int i = 0; i < n; i++)
                {
                    if (!keep[i])
                    {
                        continue;
                    }
                    int s = oldSrcIndices[i];
                    uint l = oldLines[i];
                    if (s >= 0 && l > 0u && (s != lastSrc || l != lastLine))
                    {
                        lineTable.Entries.Add(new ErabLineEntry(newIp, (uint)s, l));
                        lastSrc = s;
                        lastLine = l;
                    }
                    newIp++;
                }
            }

            return result;
        }

        private static int FindNextKept(bool[] keep, int start)
        {
            for (int i = start; i < keep.Length; i++)
            {
                if (keep[i]) return i;
            }
            return -1;
        }

        private static uint DecodeJumpTarget(Instruction ins)
        {
            return (uint)ins.B | ((uint)ins.C << 16);
        }

        private static Instruction EncodeJump(Opcode op, ushort a, uint target)
        {
            ushort low = (ushort)(target & 0xFFFFu);
            ushort high = (ushort)((target >> 16) & 0xFFFFu);
            return new Instruction(op, 0, a, low, high);
        }

        private static List<ResolvedStmt> OptimizeBlock(List<ResolvedStmt> stmts, out bool guaranteesTermination)
        {
            guaranteesTermination = false;
            if (stmts == null || stmts.Count == 0)
            {
                return new List<ResolvedStmt>();
            }

            var result = new List<ResolvedStmt>(stmts.Count);
            for (int i = 0; i < stmts.Count; i++)
            {
                bool stmtTerminates;
                AppendOptimizedStmt(stmts[i], result, out stmtTerminates);
                if (stmtTerminates)
                {
                    guaranteesTermination = true;
                    break;
                }
            }
            return result;
        }

        private static void AppendOptimizedStmt(ResolvedStmt stmt, List<ResolvedStmt> dest, out bool guaranteesTermination)
        {
            guaranteesTermination = false;
            if (stmt == null)
            {
                return;
            }

            if (stmt is ResolvedReturnStmt)
            {
                var r = (ResolvedReturnStmt)stmt;
                dest.Add(new ResolvedReturnStmt(OptimizeExpr(r.Value), r.Span));
                guaranteesTermination = true;
                return;
            }

            if (stmt is ResolvedBreakStmt || stmt is ResolvedContinueStmt)
            {
                dest.Add(stmt);
                guaranteesTermination = true;
                return;
            }

            if (stmt is ResolvedThrowStmt)
            {
                var th = (ResolvedThrowStmt)stmt;
                dest.Add(new ResolvedThrowStmt(OptimizeExpr(th.Value), th.Span));
                guaranteesTermination = true;
                return;
            }

            if (stmt is ResolvedTryStmt)
            {
                var ts = (ResolvedTryStmt)stmt;
                bool optTryTerm;
                List<ResolvedStmt> optTryBody = OptimizeBlock(ts.TryBody, out optTryTerm);

                var optCatches = new List<ResolvedCatchClause>(ts.Catches.Count);
                bool allCatchesTerm = ts.Catches.Count > 0;
                for (int c = 0; c < ts.Catches.Count; c++)
                {
                    ResolvedCatchClause cc = ts.Catches[c];
                    bool optCatchTerm;
                    List<ResolvedStmt> optCatchBody = OptimizeBlock(cc.Body, out optCatchTerm);
                    if (!optCatchTerm) allCatchesTerm = false;
                    optCatches.Add(new ResolvedCatchClause(
                        cc.CatchType,
                        cc.CatchTypeIds,
                        cc.CatchSlot,
                        cc.CatchVarName,
                        optCatchBody,
                        optCatchTerm,
                        cc.Span));
                }

                List<ResolvedStmt> optFinally = null;
                bool optFinallyTerm = false;
                if (ts.FinallyBody != null)
                {
                    optFinally = OptimizeBlock(ts.FinallyBody, out optFinallyTerm);
                }

                bool optTryAndCatchesTerm = (optCatches.Count == 0) ? optTryTerm : (optTryTerm && allCatchesTerm);
                bool optTerm = optFinallyTerm || optTryAndCatchesTerm;
                dest.Add(new ResolvedTryStmt(
                    optTryBody,
                    optTryTerm,
                    optCatches,
                    optFinally,
                    optFinallyTerm,
                    ts.FinallyExSlot,
                    optTerm,
                    ts.Span));
                guaranteesTermination = optTerm;
                return;
            }

            if (stmt is ResolvedPrintStmt)
            {
                var p = (ResolvedPrintStmt)stmt;
                dest.Add(new ResolvedPrintStmt(OptimizeExpr(p.Expr), p.Span));
                return;
            }

            if (stmt is ResolvedAssignStmt)
            {
                var a = (ResolvedAssignStmt)stmt;
                dest.Add(new ResolvedAssignStmt(a.TargetSlot, a.Name, OptimizeExpr(a.Value), a.Span));
                return;
            }

            if (stmt is ResolvedExprStmt)
            {
                var e = (ResolvedExprStmt)stmt;
                dest.Add(new ResolvedExprStmt(OptimizeExpr(e.Expr), e.Span));
                return;
            }

            if (stmt is ResolvedSetFieldStmt)
            {
                var sf = (ResolvedSetFieldStmt)stmt;
                dest.Add(new ResolvedSetFieldStmt(
                    OptimizeExpr(sf.TargetObject),
                    sf.FieldIndex,
                    sf.FieldName,
                    sf.FieldType,
                    OptimizeExpr(sf.Value),
                    sf.Span));
                return;
            }

            if (stmt is ResolvedIfStmt)
            {
                var ifs = (ResolvedIfStmt)stmt;
                ResolvedExpr cond = OptimizeExpr(ifs.Condition);
                bool thenTerm;
                List<ResolvedStmt> thenBody = OptimizeBlock(ifs.ThenBody, out thenTerm);
                bool elseTerm = false;
                List<ResolvedStmt> elseBody = null;
                if (ifs.ElseBody != null)
                {
                    elseBody = OptimizeBlock(ifs.ElseBody, out elseTerm);
                }

                var constCond = cond as ResolvedBoolExpr;
                if (constCond != null)
                {
                    if (constCond.Value)
                    {
                        dest.AddRange(thenBody);
                        guaranteesTermination = thenTerm;
                    }
                    else if (elseBody != null)
                    {
                        dest.AddRange(elseBody);
                        guaranteesTermination = elseTerm;
                    }
                    return;
                }

                bool hasElse = elseBody != null && elseBody.Count > 0;
                dest.Add(new ResolvedIfStmt(
                    cond,
                    thenBody,
                    hasElse ? elseBody : null,
                    thenTerm,
                    hasElse && elseTerm,
                    ifs.Span));
                guaranteesTermination = thenTerm && hasElse && elseTerm;
                return;
            }

            if (stmt is ResolvedLoopStmt)
            {
                var ls = (ResolvedLoopStmt)stmt;
                ResolvedStmt optInit = null;
                if (ls.Init != null)
                {
                    var initList = new List<ResolvedStmt>(1);
                    bool initTerm;
                    AppendOptimizedStmt(ls.Init, initList, out initTerm);
                    if (initList.Count == 1)
                    {
                        optInit = initList[0];
                    }
                }

                ResolvedExpr optCond = OptimizeExpr(ls.Condition);
                ResolvedStmt optUpd = null;
                if (ls.Update != null)
                {
                    var updList = new List<ResolvedStmt>(1);
                    bool updTerm;
                    AppendOptimizedStmt(ls.Update, updList, out updTerm);
                    if (updList.Count == 1)
                    {
                        optUpd = updList[0];
                    }
                }

                bool dummyBodyTerm;
                List<ResolvedStmt> optBody = OptimizeBlock(ls.Body, out dummyBodyTerm);

                var constCond = optCond as ResolvedBoolExpr;
                if (constCond != null && !constCond.Value)
                {
                    if (optInit != null)
                    {
                        dest.Add(optInit);
                    }
                    return;
                }

                dest.Add(new ResolvedLoopStmt(optInit, optCond, optUpd, optBody, ls.Span));
                return;
            }

            dest.Add(stmt);
        }

        private static ResolvedExpr OptimizeExpr(ResolvedExpr expr)
        {
            if (expr == null)
            {
                return null;
            }

            if (expr is ResolvedRetagExpr)
            {
                var rt = (ResolvedRetagExpr)expr;
                ResolvedExpr inner = OptimizeExpr(rt.Operand);
                int intVal;
                if (rt.Type == EraType.Int32 && TryGetInt32Constant(inner, out intVal))
                {
                    return new ResolvedInt32Expr(intVal, rt.Span);
                }
                if (rt.Type == EraType.Short && inner is ResolvedByteExpr)
                {
                    return new ResolvedShortExpr(((ResolvedByteExpr)inner).Value, rt.Span);
                }
                return new ResolvedRetagExpr(inner, rt.Type, rt.Span);
            }

            if (expr is ResolvedConvertExpr)
            {
                var c = (ResolvedConvertExpr)expr;
                ResolvedExpr op = OptimizeExpr(c.Operand);
                ResolvedExpr folded = FoldConvert(op, c.Conversion, c.Span);
                if (folded != null) return folded;
                return new ResolvedConvertExpr(op, c.Type, c.Conversion, c.Span);
            }

            if (expr is ResolvedTernaryExpr)
            {
                var t = (ResolvedTernaryExpr)expr;
                ResolvedExpr cond = OptimizeExpr(t.Condition);
                ResolvedExpr thenE = OptimizeExpr(t.ThenExpr);
                ResolvedExpr elseE = OptimizeExpr(t.ElseExpr);
                var constCond = cond as ResolvedBoolExpr;
                if (constCond != null)
                {
                    return constCond.Value ? thenE : elseE;
                }
                return new ResolvedTernaryExpr(cond, thenE, elseE, t.Type, t.Span);
            }

            if (expr is ResolvedUnaryExpr)
            {
                var u = (ResolvedUnaryExpr)expr;
                ResolvedExpr operand = OptimizeExpr(u.Operand);
                if (u.Op == UnaryOp.Plus)
                {
                    if (operand is ResolvedInt32Expr || operand is ResolvedInt64Expr ||
                        operand is ResolvedFloat32Expr || operand is ResolvedNumberExpr)
                    {
                        return operand;
                    }
                }
                if (u.Op == UnaryOp.Minus)
                {
                    if (operand is ResolvedInt32Expr)
                    {
                        return new ResolvedInt32Expr(unchecked(-((ResolvedInt32Expr)operand).Value), u.Span);
                    }
                    if (operand is ResolvedInt64Expr)
                    {
                        return new ResolvedInt64Expr(unchecked(-((ResolvedInt64Expr)operand).Value), u.Span);
                    }
                    if (operand is ResolvedFloat32Expr)
                    {
                        float negF = -((ResolvedFloat32Expr)operand).Value;
                        if (!float.IsNaN(negF) && !float.IsInfinity(negF))
                        {
                            return new ResolvedFloat32Expr(negF, u.Span);
                        }
                    }
                    if (operand is ResolvedNumberExpr)
                    {
                        double neg = -((ResolvedNumberExpr)operand).Value;
                        if (!double.IsNaN(neg) && !double.IsInfinity(neg))
                        {
                            return new ResolvedNumberExpr(neg, u.Span);
                        }
                    }
                }
                if (u.Op == UnaryOp.Not)
                {
                    if (operand is ResolvedBoolExpr)
                    {
                        return new ResolvedBoolExpr(!((ResolvedBoolExpr)operand).Value, u.Span);
                    }
                    if (operand is ResolvedUnaryExpr && ((ResolvedUnaryExpr)operand).Op == UnaryOp.Not)
                    {
                        return ((ResolvedUnaryExpr)operand).Operand;
                    }
                }
                return new ResolvedUnaryExpr(u.Op, operand, u.Type, u.Span);
            }

            if (expr is ResolvedBinaryExpr)
            {
                var b = (ResolvedBinaryExpr)expr;
                ResolvedExpr left = OptimizeExpr(b.Left);
                ResolvedExpr right = OptimizeExpr(b.Right);

                // Constant folding: int op int (preserving wrap semantics & div-by-zero traps)
                var lI32 = left as ResolvedInt32Expr;
                var rI32 = right as ResolvedInt32Expr;
                if (lI32 != null && rI32 != null)
                {
                    ResolvedExpr foldedI32 = FoldInt32Binary(b.Op, lI32.Value, rI32.Value, b.Span);
                    if (foldedI32 != null) return foldedI32;
                }

                // Constant folding: long op long
                var lI64 = left as ResolvedInt64Expr;
                var rI64 = right as ResolvedInt64Expr;
                if (lI64 != null && rI64 != null)
                {
                    ResolvedExpr foldedI64 = FoldInt64Binary(b.Op, lI64.Value, rI64.Value, b.Span);
                    if (foldedI64 != null) return foldedI64;
                }

                // Constant folding: float op float
                var lF32 = left as ResolvedFloat32Expr;
                var rF32 = right as ResolvedFloat32Expr;
                if (lF32 != null && rF32 != null)
                {
                    ResolvedExpr foldedF32 = FoldFloat32Binary(b.Op, lF32.Value, rF32.Value, b.Span);
                    if (foldedF32 != null) return foldedF32;
                }

                // Constant folding: double op double
                var lNum = left as ResolvedNumberExpr;
                var rNum = right as ResolvedNumberExpr;
                if (lNum != null && rNum != null)
                {
                    ResolvedExpr foldedNum = FoldNumberBinary(b.Op, lNum.Value, rNum.Value, b.Span);
                    if (foldedNum != null) return foldedNum;
                }

                // Constant folding: bool op bool
                var lBool = left as ResolvedBoolExpr;
                var rBool = right as ResolvedBoolExpr;
                if (lBool != null && rBool != null)
                {
                    switch (b.Op)
                    {
                        case BinaryOp.Eq: return new ResolvedBoolExpr(lBool.Value == rBool.Value, b.Span);
                        case BinaryOp.Ne: return new ResolvedBoolExpr(lBool.Value != rBool.Value, b.Span);
                        case BinaryOp.And: return new ResolvedBoolExpr(lBool.Value && rBool.Value, b.Span);
                        case BinaryOp.Or: return new ResolvedBoolExpr(lBool.Value || rBool.Value, b.Span);
                    }
                }

                // Constant folding: String op String
                var lStr = left as ResolvedStringExpr;
                var rStr = right as ResolvedStringExpr;
                if (lStr != null && rStr != null)
                {
                    switch (b.Op)
                    {
                        case BinaryOp.Add: return new ResolvedStringExpr(lStr.Value + rStr.Value, b.Span);
                        case BinaryOp.Eq: return new ResolvedBoolExpr(string.Equals(lStr.Value, rStr.Value, StringComparison.Ordinal), b.Span);
                        case BinaryOp.Ne: return new ResolvedBoolExpr(!string.Equals(lStr.Value, rStr.Value, StringComparison.Ordinal), b.Span);
                    }
                }

                // Short-circuit reductions (semantics-preserving for arbitrary RHS)
                if (lBool != null)
                {
                    if (b.Op == BinaryOp.And)
                    {
                        return lBool.Value ? right : (ResolvedExpr)new ResolvedBoolExpr(false, b.Span);
                    }
                    if (b.Op == BinaryOp.Or)
                    {
                        return lBool.Value ? (ResolvedExpr)new ResolvedBoolExpr(true, b.Span) : right;
                    }
                }
                if (rBool != null && IsSimplePure(left))
                {
                    if (b.Op == BinaryOp.And && !rBool.Value) return new ResolvedBoolExpr(false, b.Span);
                    if (b.Op == BinaryOp.Or && rBool.Value) return new ResolvedBoolExpr(true, b.Span);
                }

                // Algebraic numeric identities (side-effect safe)
                if (b.Type == EraType.Int32)
                {
                    if (rI32 != null)
                    {
                        if ((b.Op == BinaryOp.Add || b.Op == BinaryOp.Sub) && rI32.Value == 0) return left;
                        if ((b.Op == BinaryOp.Mul || b.Op == BinaryOp.Div) && rI32.Value == 1) return left;
                        if (b.Op == BinaryOp.Mul && rI32.Value == 0 && IsSimplePure(left)) return new ResolvedInt32Expr(0, b.Span);
                    }
                    if (lI32 != null)
                    {
                        if (b.Op == BinaryOp.Add && lI32.Value == 0) return right;
                        if (b.Op == BinaryOp.Mul && lI32.Value == 1) return right;
                        if (b.Op == BinaryOp.Mul && lI32.Value == 0 && IsSimplePure(right)) return new ResolvedInt32Expr(0, b.Span);
                    }
                }
                else if (b.Type == EraType.Int64)
                {
                    if (rI64 != null)
                    {
                        if ((b.Op == BinaryOp.Add || b.Op == BinaryOp.Sub) && rI64.Value == 0L) return left;
                        if ((b.Op == BinaryOp.Mul || b.Op == BinaryOp.Div) && rI64.Value == 1L) return left;
                        if (b.Op == BinaryOp.Mul && rI64.Value == 0L && IsSimplePure(left)) return new ResolvedInt64Expr(0L, b.Span);
                    }
                    if (lI64 != null)
                    {
                        if (b.Op == BinaryOp.Add && lI64.Value == 0L) return right;
                        if (b.Op == BinaryOp.Mul && lI64.Value == 1L) return right;
                        if (b.Op == BinaryOp.Mul && lI64.Value == 0L && IsSimplePure(right)) return new ResolvedInt64Expr(0L, b.Span);
                    }
                }
                else if (b.Type == EraType.Double)
                {
                    if (rNum != null)
                    {
                        if ((b.Op == BinaryOp.Add || b.Op == BinaryOp.Sub) && rNum.Value == 0.0) return left;
                        if ((b.Op == BinaryOp.Mul || b.Op == BinaryOp.Div) && rNum.Value == 1.0) return left;
                        if (b.Op == BinaryOp.Mul && rNum.Value == 0.0 && IsSimplePure(left)) return new ResolvedNumberExpr(0.0, b.Span);
                    }
                    if (lNum != null)
                    {
                        if (b.Op == BinaryOp.Add && lNum.Value == 0.0) return right;
                        if (b.Op == BinaryOp.Mul && lNum.Value == 1.0) return right;
                        if (b.Op == BinaryOp.Mul && lNum.Value == 0.0 && IsSimplePure(right)) return new ResolvedNumberExpr(0.0, b.Span);
                    }
                }

                return new ResolvedBinaryExpr(b.Op, left, right, b.Type, b.Span);
            }

            if (expr is ResolvedCallExpr)
            {
                var c = (ResolvedCallExpr)expr;
                return new ResolvedCallExpr(c.FunctionIndex, c.Callee, OptimizeExprList(c.Arguments), c.Type, c.Span);
            }

            if (expr is ResolvedSyscallExpr)
            {
                var sc = (ResolvedSyscallExpr)expr;
                return new ResolvedSyscallExpr(sc.SyscallId, sc.SyscallName, OptimizeExprList(sc.Arguments), sc.Type, sc.Span);
            }

            if (expr is ResolvedLambdaExpr)
            {
                var l = (ResolvedLambdaExpr)expr;
                return new ResolvedLambdaExpr(l.FunctionIndex, OptimizeExprList(l.Captures), l.Type, l.Span);
            }

            if (expr is ResolvedInvokeExpr)
            {
                var inv = (ResolvedInvokeExpr)expr;
                return new ResolvedInvokeExpr(OptimizeExpr(inv.Target), OptimizeExprList(inv.Arguments), inv.Type, inv.Span);
            }

            if (expr is ResolvedTypeCheckExpr)
            {
                var tc = (ResolvedTypeCheckExpr)expr;
                return new ResolvedTypeCheckExpr(OptimizeExpr(tc.Target), tc.TargetTypeId, tc.TargetTypeName, tc.IsCast, tc.Type, tc.Span);
            }

            if (expr is ResolvedNewObjectExpr)
            {
                var no = (ResolvedNewObjectExpr)expr;
                return new ResolvedNewObjectExpr(no.TypeId, no.TypeName, no.CtorFuncIndex, OptimizeExprList(no.Arguments), no.Type, no.Span);
            }

            if (expr is ResolvedGetFieldExpr)
            {
                var gf = (ResolvedGetFieldExpr)expr;
                return new ResolvedGetFieldExpr(OptimizeExpr(gf.TargetObject), gf.FieldIndex, gf.FieldName, gf.Type, gf.Span);
            }

            if (expr is ResolvedStringLenExpr)
            {
                var sl = (ResolvedStringLenExpr)expr;
                return new ResolvedStringLenExpr(OptimizeExpr(sl.Target), sl.Span);
            }

            if (expr is ResolvedStringByteAtExpr)
            {
                var sb = (ResolvedStringByteAtExpr)expr;
                return new ResolvedStringByteAtExpr(OptimizeExpr(sb.Target), OptimizeExpr(sb.Index), sb.Span);
            }

            if (expr is ResolvedStringSliceExpr)
            {
                var ss = (ResolvedStringSliceExpr)expr;
                return new ResolvedStringSliceExpr(OptimizeExpr(ss.Target), OptimizeExpr(ss.Start), OptimizeExpr(ss.Length), ss.Span);
            }

            if (expr is ResolvedStringSubstringExpr)
            {
                var ss = (ResolvedStringSubstringExpr)expr;
                return new ResolvedStringSubstringExpr(OptimizeExpr(ss.Target), OptimizeExpr(ss.Start), OptimizeExpr(ss.End), ss.Span);
            }

            if (expr is ResolvedStringEndsWithExpr)
            {
                var ew = (ResolvedStringEndsWithExpr)expr;
                return new ResolvedStringEndsWithExpr(OptimizeExpr(ew.Target), OptimizeExpr(ew.Suffix), ew.Span);
            }

            if (expr is ResolvedListLenExpr)
            {
                var ll = (ResolvedListLenExpr)expr;
                return new ResolvedListLenExpr(OptimizeExpr(ll.Target), ll.Span);
            }

            if (expr is ResolvedListAddExpr)
            {
                var la = (ResolvedListAddExpr)expr;
                return new ResolvedListAddExpr(OptimizeExpr(la.Target), OptimizeExpr(la.Item), la.ElementType, la.Span);
            }

            if (expr is ResolvedListGetExpr)
            {
                var lg = (ResolvedListGetExpr)expr;
                return new ResolvedListGetExpr(OptimizeExpr(lg.Target), OptimizeExpr(lg.Index), lg.Type, lg.Span);
            }

            if (expr is ResolvedListSetExpr)
            {
                var ls = (ResolvedListSetExpr)expr;
                return new ResolvedListSetExpr(OptimizeExpr(ls.Target), OptimizeExpr(ls.Index), OptimizeExpr(ls.Value), ls.ElementType, ls.Span);
            }

            if (expr is ResolvedListInsertExpr)
            {
                var li = (ResolvedListInsertExpr)expr;
                return new ResolvedListInsertExpr(OptimizeExpr(li.Target), OptimizeExpr(li.Index), OptimizeExpr(li.Value), li.ElementType, li.Span);
            }

            if (expr is ResolvedListIndexOfExpr)
            {
                var io = (ResolvedListIndexOfExpr)expr;
                return new ResolvedListIndexOfExpr(OptimizeExpr(io.Target), OptimizeExpr(io.Item), io.ElementType, io.Span);
            }

            if (expr is ResolvedListLiteralExpr)
            {
                var ll = (ResolvedListLiteralExpr)expr;
                return new ResolvedListLiteralExpr(OptimizeExprList(ll.Elements), ll.ElementType, ll.Span);
            }

            return expr;
        }

        private static List<ResolvedExpr> OptimizeExprList(List<ResolvedExpr> args)
        {
            if (args == null) return new List<ResolvedExpr>();
            var res = new List<ResolvedExpr>(args.Count);
            for (int i = 0; i < args.Count; i++)
            {
                res.Add(OptimizeExpr(args[i]));
            }
            return res;
        }

        private static bool IsSimplePure(ResolvedExpr expr)
        {
            return expr is ResolvedByteExpr
                || expr is ResolvedShortExpr
                || expr is ResolvedCharExpr
                || expr is ResolvedInt32Expr
                || expr is ResolvedInt64Expr
                || expr is ResolvedFloat32Expr
                || expr is ResolvedNumberExpr
                || expr is ResolvedBoolExpr
                || expr is ResolvedStringExpr
                || expr is ResolvedNullExpr
                || expr is ResolvedVarExpr
                || expr is ResolvedCaptureExpr;
        }

        private static bool TryGetInt32Constant(ResolvedExpr op, out int val)
        {
            if (op is ResolvedInt32Expr) { val = ((ResolvedInt32Expr)op).Value; return true; }
            if (op is ResolvedByteExpr) { val = (int)((ResolvedByteExpr)op).Value; return true; }
            if (op is ResolvedShortExpr) { val = (int)((ResolvedShortExpr)op).Value; return true; }
            if (op is ResolvedCharExpr) { val = (int)((ResolvedCharExpr)op).Value; return true; }
            val = 0;
            return false;
        }

        private static ResolvedExpr FoldConvert(ResolvedExpr op, ConvKind conv, Lexer.SourceSpan span)
        {
            int iv;
            switch (conv)
            {
                case ConvKind.I2B:
                    if (TryGetInt32Constant(op, out iv)) return new ResolvedByteExpr(unchecked((sbyte)iv), span);
                    return null;
                case ConvKind.I2S:
                    if (TryGetInt32Constant(op, out iv)) return new ResolvedShortExpr(unchecked((short)iv), span);
                    return null;
                case ConvKind.I2C:
                    if (TryGetInt32Constant(op, out iv)) return new ResolvedCharExpr((char)(iv & 0xFFFF), span);
                    return null;
                case ConvKind.I2L:
                    if (TryGetInt32Constant(op, out iv)) return new ResolvedInt64Expr((long)iv, span);
                    return null;
                case ConvKind.I2F:
                    if (TryGetInt32Constant(op, out iv)) return new ResolvedFloat32Expr((float)iv, span);
                    return null;
                case ConvKind.I2D:
                    if (TryGetInt32Constant(op, out iv)) return new ResolvedNumberExpr((double)iv, span);
                    return null;
                case ConvKind.L2I:
                    if (op is ResolvedInt64Expr) return new ResolvedInt32Expr(unchecked((int)((ResolvedInt64Expr)op).Value), span);
                    return null;
                case ConvKind.L2F:
                    if (op is ResolvedInt64Expr) return new ResolvedFloat32Expr((float)((ResolvedInt64Expr)op).Value, span);
                    return null;
                case ConvKind.L2D:
                    if (op is ResolvedInt64Expr) return new ResolvedNumberExpr((double)((ResolvedInt64Expr)op).Value, span);
                    return null;
                case ConvKind.F2D:
                    if (op is ResolvedFloat32Expr) return new ResolvedNumberExpr((double)((ResolvedFloat32Expr)op).Value, span);
                    return null;
                case ConvKind.D2F:
                    if (op is ResolvedNumberExpr)
                    {
                        float fv = (float)((ResolvedNumberExpr)op).Value;
                        if (!float.IsNaN(fv) && !float.IsInfinity(fv))
                        {
                            return new ResolvedFloat32Expr(fv, span);
                        }
                    }
                    return null;
                case ConvKind.F2I:
                    if (op is ResolvedFloat32Expr)
                    {
                        float fv = ((ResolvedFloat32Expr)op).Value;
                        if (!float.IsNaN(fv) && !float.IsInfinity(fv) && fv >= int.MinValue && fv <= int.MaxValue)
                        {
                            return new ResolvedInt32Expr(unchecked((int)fv), span);
                        }
                    }
                    return null;
                case ConvKind.F2L:
                    if (op is ResolvedFloat32Expr)
                    {
                        float fv = ((ResolvedFloat32Expr)op).Value;
                        if (!float.IsNaN(fv) && !float.IsInfinity(fv) && fv >= long.MinValue && fv < 9223372036854775808.0f)
                        {
                            return new ResolvedInt64Expr(unchecked((long)fv), span);
                        }
                    }
                    return null;
                case ConvKind.D2I:
                    if (op is ResolvedNumberExpr)
                    {
                        double dv = ((ResolvedNumberExpr)op).Value;
                        if (!double.IsNaN(dv) && !double.IsInfinity(dv) && dv >= int.MinValue && dv <= int.MaxValue)
                        {
                            return new ResolvedInt32Expr(unchecked((int)dv), span);
                        }
                    }
                    return null;
                case ConvKind.D2L:
                    if (op is ResolvedNumberExpr)
                    {
                        double dv = ((ResolvedNumberExpr)op).Value;
                        if (!double.IsNaN(dv) && !double.IsInfinity(dv) && dv >= long.MinValue && dv < 9223372036854775808.0)
                        {
                            return new ResolvedInt64Expr(unchecked((long)dv), span);
                        }
                    }
                    return null;
                default:
                    return null;
            }
        }

        private static ResolvedExpr FoldInt32Binary(BinaryOp op, int l, int r, Lexer.SourceSpan span)
        {
            switch (op)
            {
                case BinaryOp.Add: return new ResolvedInt32Expr(unchecked(l + r), span);
                case BinaryOp.Sub: return new ResolvedInt32Expr(unchecked(l - r), span);
                case BinaryOp.Mul: return new ResolvedInt32Expr(unchecked(l * r), span);
                case BinaryOp.Div:
                    if (r == 0 || (l == int.MinValue && r == -1)) return null;
                    return new ResolvedInt32Expr(l / r, span);
                case BinaryOp.Mod:
                    if (r == 0 || (l == int.MinValue && r == -1)) return null;
                    return new ResolvedInt32Expr(l % r, span);
                case BinaryOp.Eq: return new ResolvedBoolExpr(l == r, span);
                case BinaryOp.Ne: return new ResolvedBoolExpr(l != r, span);
                case BinaryOp.Lt: return new ResolvedBoolExpr(l < r, span);
                case BinaryOp.Le: return new ResolvedBoolExpr(l <= r, span);
                case BinaryOp.Gt: return new ResolvedBoolExpr(l > r, span);
                case BinaryOp.Ge: return new ResolvedBoolExpr(l >= r, span);
                default:
                    return null;
            }
        }

        private static ResolvedExpr FoldInt64Binary(BinaryOp op, long l, long r, Lexer.SourceSpan span)
        {
            switch (op)
            {
                case BinaryOp.Add: return new ResolvedInt64Expr(unchecked(l + r), span);
                case BinaryOp.Sub: return new ResolvedInt64Expr(unchecked(l - r), span);
                case BinaryOp.Mul: return new ResolvedInt64Expr(unchecked(l * r), span);
                case BinaryOp.Div:
                    if (r == 0L || (l == long.MinValue && r == -1L)) return null;
                    return new ResolvedInt64Expr(l / r, span);
                case BinaryOp.Mod:
                    if (r == 0L || (l == long.MinValue && r == -1L)) return null;
                    return new ResolvedInt64Expr(l % r, span);
                case BinaryOp.Eq: return new ResolvedBoolExpr(l == r, span);
                case BinaryOp.Ne: return new ResolvedBoolExpr(l != r, span);
                case BinaryOp.Lt: return new ResolvedBoolExpr(l < r, span);
                case BinaryOp.Le: return new ResolvedBoolExpr(l <= r, span);
                case BinaryOp.Gt: return new ResolvedBoolExpr(l > r, span);
                case BinaryOp.Ge: return new ResolvedBoolExpr(l >= r, span);
                default:
                    return null;
            }
        }

        private static ResolvedExpr FoldFloat32Binary(BinaryOp op, float l, float r, Lexer.SourceSpan span)
        {
            float val;
            switch (op)
            {
                case BinaryOp.Add: val = l + r; break;
                case BinaryOp.Sub: val = l - r; break;
                case BinaryOp.Mul: val = l * r; break;
                case BinaryOp.Div:
                    if (r == 0.0f) return null;
                    val = l / r;
                    break;
                case BinaryOp.Mod:
                    if (r == 0.0f) return null;
                    val = l % r;
                    break;
                case BinaryOp.Eq: return new ResolvedBoolExpr(l == r, span);
                case BinaryOp.Ne: return new ResolvedBoolExpr(l != r, span);
                case BinaryOp.Lt: return new ResolvedBoolExpr(l < r, span);
                case BinaryOp.Le: return new ResolvedBoolExpr(l <= r, span);
                case BinaryOp.Gt: return new ResolvedBoolExpr(l > r, span);
                case BinaryOp.Ge: return new ResolvedBoolExpr(l >= r, span);
                default:
                    return null;
            }

            if (float.IsNaN(val) || float.IsInfinity(val))
            {
                return null;
            }
            return new ResolvedFloat32Expr(val, span);
        }

        private static ResolvedExpr FoldNumberBinary(BinaryOp op, double l, double r, Lexer.SourceSpan span)
        {
            double val;
            switch (op)
            {
                case BinaryOp.Add: val = l + r; break;
                case BinaryOp.Sub: val = l - r; break;
                case BinaryOp.Mul: val = l * r; break;
                case BinaryOp.Div:
                    if (r == 0.0) return null;
                    val = l / r;
                    break;
                case BinaryOp.Mod:
                    if (r == 0.0) return null;
                    val = l % r;
                    break;
                case BinaryOp.Eq: return new ResolvedBoolExpr(l == r, span);
                case BinaryOp.Ne: return new ResolvedBoolExpr(l != r, span);
                case BinaryOp.Lt: return new ResolvedBoolExpr(l < r, span);
                case BinaryOp.Le: return new ResolvedBoolExpr(l <= r, span);
                case BinaryOp.Gt: return new ResolvedBoolExpr(l > r, span);
                case BinaryOp.Ge: return new ResolvedBoolExpr(l >= r, span);
                default:
                    return null;
            }

            if (double.IsNaN(val) || double.IsInfinity(val))
            {
                return null;
            }
            return new ResolvedNumberExpr(val, span);
        }
    }
}
