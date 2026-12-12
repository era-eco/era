using System;
using System.Collections.Generic;
using Era.M1.Bytecode;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;

namespace Era.M1.Compiler.Codegen
{
    public static class BytecodeEmitter
    {
        private sealed class LoopTargets
        {
            public readonly List<int> BreakJumps = new List<int>();
            public readonly List<int> ContinueJumps = new List<int>();
        }

        public static ErabModule Emit(ResolvedProgram program)
        {
            return Emit(program, true);
        }

        public static ErabModule Emit(ResolvedProgram program, bool optimize)
        {
            if (program == null)
            {
                throw new ArgumentNullException("program");
            }

            var module = new ErabModule();
            bool useV12 = ProgramRequiresV12(program);
            bool useV11 = useV12 || ProgramRequiresV11(program);
            module.MinorVersion = useV12
                ? ErabModule.V12MinorVersion
                : (useV11 ? ErabModule.V11MinorVersion : ErabModule.CurrentMinorVersion);

            ResolvedProgram targetProgram = optimize ? BytecodeOptimizer.Optimize(program) : program;
            module.EntryFuncIndex = targetProgram.EntryFuncIndex;

            List<ResolvedTypeDecl> types = targetProgram.Types;
            for (int t = 0; t < types.Count; t++)
            {
                ResolvedTypeDecl rt = types[t];
                uint typeSym = module.InternSymbol(rt.Name);
                var td = new ErabTypeDesc(typeSym);
                for (int f = 0; f < rt.Fields.Count; f++)
                {
                    ResolvedFieldDecl rf = rt.Fields[f];
                    td.Fields.Add(new ErabFieldDesc(module.InternSymbol(rf.Name), MapValueKind(rf.Type)));
                }
                module.Types.Add(td);
            }

            List<ResolvedFunction> functions = targetProgram.Functions;
            for (int i = 0; i < functions.Count; i++)
            {
                EmitFunction(functions[i], module, useV11);
            }

            if (optimize)
            {
                BytecodeOptimizer.OptimizeModule(module);
            }

            ErabValidator.Validate(module);
            return module;
        }

        private static bool ProgramRequiresV12(ResolvedProgram program)
        {
            for (int i = 0; i < program.Functions.Count; i++)
            {
                ResolvedFunction fn = program.Functions[i];
                if (fn == null) continue;
                if (fn.ReturnType != null && fn.ReturnType.Kind == EraTypeKind.Function) return true;
                for (int p = 0; p < fn.ParamTypes.Count; p++)
                {
                    if (fn.ParamTypes[p] != null && fn.ParamTypes[p].Kind == EraTypeKind.Function) return true;
                }
                if (BlockRequiresV12(fn.Body)) return true;
            }
            return false;
        }

        private static bool BlockRequiresV12(List<ResolvedStmt> stmts)
        {
            if (stmts == null) return false;
            for (int i = 0; i < stmts.Count; i++)
            {
                if (StmtRequiresV12(stmts[i])) return true;
            }
            return false;
        }

        private static bool StmtRequiresV12(ResolvedStmt s)
        {
            if (s is ResolvedPrintStmt) return ExprRequiresV12(((ResolvedPrintStmt)s).Expr);
            if (s is ResolvedReturnStmt) return ExprRequiresV12(((ResolvedReturnStmt)s).Value);
            if (s is ResolvedAssignStmt) return ExprRequiresV12(((ResolvedAssignStmt)s).Value);
            if (s is ResolvedExprStmt) return ExprRequiresV12(((ResolvedExprStmt)s).Expr);
            if (s is ResolvedSetFieldStmt)
            {
                var sf = (ResolvedSetFieldStmt)s;
                return ExprRequiresV12(sf.TargetObject) || ExprRequiresV12(sf.Value);
            }
            if (s is ResolvedIfStmt)
            {
                var ifs = (ResolvedIfStmt)s;
                return ExprRequiresV12(ifs.Condition) || BlockRequiresV12(ifs.ThenBody) || BlockRequiresV12(ifs.ElseBody);
            }
            if (s is ResolvedLoopStmt)
            {
                var ls = (ResolvedLoopStmt)s;
                return (ls.Init != null && StmtRequiresV12(ls.Init))
                    || ExprRequiresV12(ls.Condition)
                    || (ls.Update != null && StmtRequiresV12(ls.Update))
                    || BlockRequiresV12(ls.Body);
            }
            return false;
        }

        private static bool ExprRequiresV12(ResolvedExpr expr)
        {
            if (expr == null) return false;
            if (expr is ResolvedSyscallExpr || expr is ResolvedLambdaExpr || expr is ResolvedCaptureExpr || expr is ResolvedInvokeExpr) return true;
            if (expr.Type != null && expr.Type.Kind == EraTypeKind.Function) return true;
            if (expr is ResolvedUnaryExpr) return ExprRequiresV12(((ResolvedUnaryExpr)expr).Operand);
            if (expr is ResolvedBinaryExpr)
            {
                var b = (ResolvedBinaryExpr)expr;
                return ExprRequiresV12(b.Left) || ExprRequiresV12(b.Right);
            }
            if (expr is ResolvedCallExpr) return AnyExprRequiresV12(((ResolvedCallExpr)expr).Arguments);
            if (expr is ResolvedNewObjectExpr) return AnyExprRequiresV12(((ResolvedNewObjectExpr)expr).Arguments);
            if (expr is ResolvedGetFieldExpr) return ExprRequiresV12(((ResolvedGetFieldExpr)expr).TargetObject);
            if (expr is ResolvedStringLenExpr) return ExprRequiresV12(((ResolvedStringLenExpr)expr).Target);
            if (expr is ResolvedStringByteAtExpr)
            {
                var sb = (ResolvedStringByteAtExpr)expr;
                return ExprRequiresV12(sb.Target) || ExprRequiresV12(sb.Index);
            }
            if (expr is ResolvedStringSliceExpr)
            {
                var ss = (ResolvedStringSliceExpr)expr;
                return ExprRequiresV12(ss.Target) || ExprRequiresV12(ss.Start) || ExprRequiresV12(ss.Length);
            }
            if (expr is ResolvedListLenExpr) return ExprRequiresV12(((ResolvedListLenExpr)expr).Target);
            if (expr is ResolvedListAddExpr)
            {
                var la = (ResolvedListAddExpr)expr;
                return ExprRequiresV12(la.Target) || ExprRequiresV12(la.Item);
            }
            if (expr is ResolvedListGetExpr)
            {
                var lg = (ResolvedListGetExpr)expr;
                return ExprRequiresV12(lg.Target) || ExprRequiresV12(lg.Index);
            }
            if (expr is ResolvedListSetExpr)
            {
                var ls = (ResolvedListSetExpr)expr;
                return ExprRequiresV12(ls.Target) || ExprRequiresV12(ls.Index) || ExprRequiresV12(ls.Value);
            }
            return false;
        }

        private static bool AnyExprRequiresV12(List<ResolvedExpr> exprs)
        {
            if (exprs == null) return false;
            for (int i = 0; i < exprs.Count; i++)
            {
                if (ExprRequiresV12(exprs[i])) return true;
            }
            return false;
        }

        private static bool ProgramRequiresV11(ResolvedProgram program)
        {
            if (program.Types != null && program.Types.Count > 0) return true;
            for (int i = 0; i < program.Functions.Count; i++)
            {
                ResolvedFunction fn = program.Functions[i];
                if (fn == null) continue;
                if (fn.ReturnType != EraType.Number && fn.ReturnType != EraType.Void) return true;
                for (int p = 0; p < fn.ParamTypes.Count; p++)
                {
                    if (fn.ParamTypes[p] != EraType.Number) return true;
                }
                if (BlockRequiresV11(fn.Body)) return true;
            }
            return false;
        }

        private static bool BlockRequiresV11(List<ResolvedStmt> stmts)
        {
            if (stmts == null) return false;
            for (int i = 0; i < stmts.Count; i++)
            {
                ResolvedStmt s = stmts[i];
                if (s is ResolvedIfStmt || s is ResolvedLoopStmt || s is ResolvedBreakStmt || s is ResolvedContinueStmt || s is ResolvedSetFieldStmt)
                {
                    return true;
                }
                if (s is ResolvedPrintStmt && ExprRequiresV11(((ResolvedPrintStmt)s).Expr)) return true;
                if (s is ResolvedReturnStmt && ExprRequiresV11(((ResolvedReturnStmt)s).Value)) return true;
                if (s is ResolvedAssignStmt && ExprRequiresV11(((ResolvedAssignStmt)s).Value)) return true;
                if (s is ResolvedExprStmt && ExprRequiresV11(((ResolvedExprStmt)s).Expr)) return true;
            }
            return false;
        }

        private static bool ExprRequiresV11(ResolvedExpr expr)
        {
            if (expr == null) return false;
            if (expr.Type != EraType.Number && expr.Type != EraType.Void) return true;
            if (expr is ResolvedListAddExpr || expr is ResolvedListSetExpr || expr is ResolvedListLenExpr || expr is ResolvedStringLenExpr || expr is ResolvedStringByteAtExpr)
            {
                return true;
            }
            if (expr is ResolvedUnaryExpr)
            {
                var u = (ResolvedUnaryExpr)expr;
                return u.Op == UnaryOp.Not || ExprRequiresV11(u.Operand);
            }
            if (expr is ResolvedBinaryExpr)
            {
                var b = (ResolvedBinaryExpr)expr;
                if (b.Op == BinaryOp.Mod || (b.Op >= BinaryOp.Eq && b.Op <= BinaryOp.Or))
                {
                    return true;
                }
                return ExprRequiresV11(b.Left) || ExprRequiresV11(b.Right);
            }
            if (expr is ResolvedCallExpr)
            {
                var c = (ResolvedCallExpr)expr;
                for (int i = 0; i < c.Arguments.Count; i++)
                {
                    if (ExprRequiresV11(c.Arguments[i])) return true;
                }
            }
            return false;
        }

        private static void EmitFunction(ResolvedFunction fn, ErabModule module, bool includeParamKinds)
        {
            if (fn == null)
            {
                throw new ArgumentNullException("fn");
            }
            if (fn.Arity < 0 || fn.Arity > 255)
            {
                throw new SemanticException(
                    string.Format("Function '{0}' arity {1} exceeds maximum 255", fn.Name, fn.Arity),
                    fn.Span);
            }
            if (fn.LocalCount < fn.Arity)
            {
                throw new SemanticException(
                    string.Format("Function '{0}' local count ({1}) is less than arity ({2})", fn.Name, fn.LocalCount, fn.Arity),
                    fn.Span);
            }

            uint nameSymIdx = module.InternSymbol(fn.Name);
            ushort arity = (ushort)fn.Arity;
            ReturnKind retKind = MapReturnKind(fn.ReturnType);
            uint codeOffset = (uint)module.Instructions.Count;

            ErabValueKind[] paramKinds = null;
            if (includeParamKinds)
            {
                paramKinds = new ErabValueKind[fn.Arity];
                for (int p = 0; p < fn.Arity; p++)
                {
                    paramKinds[p] = MapValueKind(fn.ParamTypes[p]);
                }
            }

            var alloc = new RegisterAllocator(fn.LocalCount, fn.Span);
            var loopStack = new Stack<LoopTargets>();

            EmitBlock(fn.Body, alloc, module, codeOffset, loopStack);

            if (fn.IsSynthesizedEntry)
            {
                module.Instructions.Add(new Instruction(Opcode.HALT));
            }
            else if (retKind == ReturnKind.Void && !BlockAlwaysReturns(fn.Body))
            {
                module.Instructions.Add(new Instruction(Opcode.RET, 0, 0, 0, 0));
            }

            uint codeLength = (uint)module.Instructions.Count - codeOffset;
            ushort registerCount = (ushort)alloc.MaxRegistersUsed;

            module.Functions.Add(new FunctionEntry(
                nameSymIdx,
                arity,
                retKind,
                registerCount,
                codeOffset,
                codeLength,
                paramKinds));
        }

        private static bool BlockAlwaysReturns(List<ResolvedStmt> stmts)
        {
            if (stmts == null || stmts.Count == 0)
            {
                return false;
            }
            ResolvedStmt last = stmts[stmts.Count - 1];
            if (last is ResolvedReturnStmt)
            {
                return true;
            }
            if (last is ResolvedIfStmt)
            {
                var ifStmt = (ResolvedIfStmt)last;
                return ifStmt.ElseBody != null && ifStmt.ThenTerminates && ifStmt.ElseTerminates;
            }
            return false;
        }

        private static void EmitBlock(
            List<ResolvedStmt> statements,
            RegisterAllocator alloc,
            ErabModule module,
            uint codeOffset,
            Stack<LoopTargets> loopStack)
        {
            if (statements == null)
            {
                return;
            }

            for (int i = 0; i < statements.Count; i++)
            {
                EmitStatement(statements[i], alloc, module, codeOffset, loopStack);
            }
        }

        private static void EmitStatement(
            ResolvedStmt stmt,
            RegisterAllocator alloc,
            ErabModule module,
            uint codeOffset,
            Stack<LoopTargets> loopStack)
        {
            int savedTop = alloc.CurrentTempTop;

            if (stmt is ResolvedReturnStmt)
            {
                var retStmt = (ResolvedReturnStmt)stmt;
                if (retStmt.Value != null)
                {
                    ushort valReg = EmitExprToReg(retStmt.Value, alloc, module, codeOffset);
                    module.Instructions.Add(new Instruction(Opcode.RET, 1, valReg, 0, 0));
                }
                else
                {
                    module.Instructions.Add(new Instruction(Opcode.RET, 0, 0, 0, 0));
                }
            }
            else if (stmt is ResolvedPrintStmt)
            {
                var printStmt = (ResolvedPrintStmt)stmt;
                ushort valReg = EmitExprToReg(printStmt.Expr, alloc, module, codeOffset);
                Opcode printOp;
                switch (printStmt.Expr.Type.Kind)
                {
                    case EraTypeKind.Boolean: printOp = Opcode.PRINT_BOOL; break;
                    case EraTypeKind.String: printOp = Opcode.PRINT_STR; break;
                    case EraTypeKind.List:
                    case EraTypeKind.Object:
                    case EraTypeKind.Function:
                    case EraTypeKind.Null:
                        printOp = Opcode.PRINT_OBJ;
                        break;
                    default:
                        printOp = Opcode.PRINT;
                        break;
                }
                module.Instructions.Add(new Instruction(printOp, valReg));
            }
            else if (stmt is ResolvedSetFieldStmt)
            {
                var setField = (ResolvedSetFieldStmt)stmt;
                ushort objReg = EmitExprToReg(setField.TargetObject, alloc, module, codeOffset);
                ushort valReg = EmitExprToReg(setField.Value, alloc, module, codeOffset);
                byte kindByte = (byte)MapValueKind(setField.FieldType);
                module.Instructions.Add(new Instruction(Opcode.SETFIELD, kindByte, objReg, (ushort)setField.FieldIndex, valReg));
            }
            else if (stmt is ResolvedAssignStmt)
            {
                var assignStmt = (ResolvedAssignStmt)stmt;
                if (assignStmt.TargetSlot < 0 || assignStmt.TargetSlot >= alloc.LocalCount)
                {
                    throw new SemanticException(
                        string.Format("Target slot {0} out of bounds for '{1}'", assignStmt.TargetSlot, assignStmt.Name),
                        assignStmt.Span);
                }
                ushort targetReg = (ushort)assignStmt.TargetSlot;
                EmitExprInto(assignStmt.Value, targetReg, alloc, module, codeOffset);
            }
            else if (stmt is ResolvedIfStmt)
            {
                EmitIf((ResolvedIfStmt)stmt, alloc, module, codeOffset, loopStack);
            }
            else if (stmt is ResolvedLoopStmt)
            {
                EmitLoop((ResolvedLoopStmt)stmt, alloc, module, codeOffset, loopStack);
            }
            else if (stmt is ResolvedBreakStmt)
            {
                if (loopStack.Count == 0)
                {
                    throw new SemanticException("'break' outside loop during codegen", stmt.Span);
                }
                int jmpIdx = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                loopStack.Peek().BreakJumps.Add(jmpIdx);
            }
            else if (stmt is ResolvedContinueStmt)
            {
                if (loopStack.Count == 0)
                {
                    throw new SemanticException("'continue' outside loop during codegen", stmt.Span);
                }
                int jmpIdx = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                loopStack.Peek().ContinueJumps.Add(jmpIdx);
            }
            else if (stmt is ResolvedExprStmt)
            {
                var exprStmt = (ResolvedExprStmt)stmt;
                if (exprStmt.Expr is ResolvedVarExpr)
                {
                    // Bare variable reference as statement is a valid no-op.
                }
                else if (exprStmt.Expr is ResolvedListAddExpr)
                {
                    EmitListAdd((ResolvedListAddExpr)exprStmt.Expr, alloc, module, codeOffset);
                }
                else if (exprStmt.Expr is ResolvedListSetExpr)
                {
                    EmitListSet((ResolvedListSetExpr)exprStmt.Expr, alloc, module, codeOffset);
                }
                else if (exprStmt.Expr is ResolvedCallExpr && exprStmt.Expr.Type == EraType.Void)
                {
                    EmitCall((ResolvedCallExpr)exprStmt.Expr, 0, alloc, module, codeOffset);
                }
                else if (exprStmt.Expr is ResolvedSyscallExpr && exprStmt.Expr.Type == EraType.Void)
                {
                    EmitSyscall((ResolvedSyscallExpr)exprStmt.Expr, 0, alloc, module, codeOffset);
                }
                else if (exprStmt.Expr is ResolvedInvokeExpr && exprStmt.Expr.Type == EraType.Void)
                {
                    EmitInvoke((ResolvedInvokeExpr)exprStmt.Expr, 0, alloc, module, codeOffset);
                }
                else
                {
                    ushort discardReg = alloc.AllocateTemp();
                    EmitExprInto(exprStmt.Expr, discardReg, alloc, module, codeOffset);
                }
            }
            else
            {
                throw new SemanticException("Unsupported resolved statement node", stmt.Span);
            }

            alloc.ReleaseTo(savedTop);
        }

        private static void EmitIf(
            ResolvedIfStmt ifStmt,
            RegisterAllocator alloc,
            ErabModule module,
            uint codeOffset,
            Stack<LoopTargets> loopStack)
        {
            int condSaved = alloc.CurrentTempTop;
            ushort condReg = EmitExprToReg(ifStmt.Condition, alloc, module, codeOffset);
            int jmpFalseIdx = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, condReg, module);
            alloc.ReleaseTo(condSaved);

            EmitBlock(ifStmt.ThenBody, alloc, module, codeOffset, loopStack);

            bool hasElse = ifStmt.ElseBody != null && ifStmt.ElseBody.Count > 0;
            if (hasElse)
            {
                int jmpEndIdx = -1;
                if (!ifStmt.ThenTerminates)
                {
                    jmpEndIdx = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                }

                PatchJump(module.Instructions, jmpFalseIdx, (uint)module.Instructions.Count - codeOffset);
                EmitBlock(ifStmt.ElseBody, alloc, module, codeOffset, loopStack);

                if (jmpEndIdx >= 0)
                {
                    PatchJump(module.Instructions, jmpEndIdx, (uint)module.Instructions.Count - codeOffset);
                }
            }
            else
            {
                PatchJump(module.Instructions, jmpFalseIdx, (uint)module.Instructions.Count - codeOffset);
            }
        }

        private static void EmitLoop(
            ResolvedLoopStmt loopStmt,
            RegisterAllocator alloc,
            ErabModule module,
            uint codeOffset,
            Stack<LoopTargets> loopStack)
        {
            if (loopStmt.Init != null)
            {
                EmitStatement(loopStmt.Init, alloc, module, codeOffset, loopStack);
            }

            uint condLocalIp = (uint)module.Instructions.Count - codeOffset;
            int condSaved = alloc.CurrentTempTop;
            ushort condReg = EmitExprToReg(loopStmt.Condition, alloc, module, codeOffset);
            int jmpExitIdx = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, condReg, module);
            alloc.ReleaseTo(condSaved);

            var targets = new LoopTargets();
            loopStack.Push(targets);
            EmitBlock(loopStmt.Body, alloc, module, codeOffset, loopStack);
            loopStack.Pop();

            uint continueLocalIp = (uint)module.Instructions.Count - codeOffset;
            for (int i = 0; i < targets.ContinueJumps.Count; i++)
            {
                PatchJump(module.Instructions, targets.ContinueJumps[i], continueLocalIp);
            }

            if (loopStmt.Update != null)
            {
                EmitStatement(loopStmt.Update, alloc, module, codeOffset, loopStack);
            }

            int jmpBackIdx = EmitJumpPlaceholder(Opcode.JMP, 0, module);
            PatchJump(module.Instructions, jmpBackIdx, condLocalIp);

            uint exitLocalIp = (uint)module.Instructions.Count - codeOffset;
            PatchJump(module.Instructions, jmpExitIdx, exitLocalIp);
            for (int i = 0; i < targets.BreakJumps.Count; i++)
            {
                PatchJump(module.Instructions, targets.BreakJumps[i], exitLocalIp);
            }
        }

        private static ushort EmitExprToReg(ResolvedExpr expr, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            if (expr is ResolvedVarExpr)
            {
                var varExpr = (ResolvedVarExpr)expr;
                if (varExpr.Slot < 0 || varExpr.Slot >= alloc.LocalCount)
                {
                    throw new SemanticException(
                        string.Format("Variable slot {0} out of bounds for '{1}'", varExpr.Slot, varExpr.Name),
                        varExpr.Span);
                }
                return (ushort)varExpr.Slot;
            }

            ushort tempReg = alloc.AllocateTemp();
            EmitExprInto(expr, tempReg, alloc, module, codeOffset);
            return tempReg;
        }

        private static void EmitExprInto(ResolvedExpr expr, ushort destReg, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            if (expr is ResolvedNumberExpr)
            {
                var numExpr = (ResolvedNumberExpr)expr;
                ushort constIdx = AddNumberConstantChecked(module, numExpr.Value, numExpr.Span);
                module.Instructions.Add(new Instruction(Opcode.LOADK, destReg, constIdx));
                return;
            }

            if (expr is ResolvedBoolExpr)
            {
                var boolExpr = (ResolvedBoolExpr)expr;
                module.Instructions.Add(new Instruction(Opcode.LOADB, destReg, (ushort)(boolExpr.Value ? 1 : 0)));
                return;
            }

            if (expr is ResolvedStringExpr)
            {
                var strExpr = (ResolvedStringExpr)expr;
                ushort constIdx = AddStringConstantChecked(module, strExpr.Value, strExpr.Span);
                module.Instructions.Add(new Instruction(Opcode.LOADS, destReg, constIdx));
                return;
            }

            if (expr is ResolvedNullExpr)
            {
                module.Instructions.Add(new Instruction(Opcode.LOADNULL, destReg));
                return;
            }

            if (expr is ResolvedNewListExpr)
            {
                var nl = (ResolvedNewListExpr)expr;
                byte elemKind = (byte)MapValueKind(nl.Type.ElementType);
                module.Instructions.Add(new Instruction(Opcode.NEWLIST, elemKind, destReg, 0, 0));
                return;
            }

            if (expr is ResolvedNewObjectExpr)
            {
                EmitNewObject((ResolvedNewObjectExpr)expr, destReg, alloc, module, codeOffset);
                return;
            }

            if (expr is ResolvedGetFieldExpr)
            {
                var gf = (ResolvedGetFieldExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort objReg = EmitExprToReg(gf.TargetObject, alloc, module, codeOffset);
                byte fieldKind = (byte)MapValueKind(gf.Type);
                module.Instructions.Add(new Instruction(Opcode.GETFIELD, fieldKind, destReg, objReg, (ushort)gf.FieldIndex));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedStringLenExpr)
            {
                var sl = (ResolvedStringLenExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort strReg = EmitExprToReg(sl.Target, alloc, module, codeOffset);
                module.Instructions.Add(new Instruction(Opcode.STRLEN, destReg, strReg));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedStringByteAtExpr)
            {
                var sb = (ResolvedStringByteAtExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort strReg = EmitExprToReg(sb.Target, alloc, module, codeOffset);
                ushort idxReg = EmitExprToReg(sb.Index, alloc, module, codeOffset);
                module.Instructions.Add(new Instruction(Opcode.STRBYTE, destReg, strReg, idxReg));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedStringSliceExpr)
            {
                var ss = (ResolvedStringSliceExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort strReg = EmitExprToReg(ss.Target, alloc, module, codeOffset);
                ushort startReg = EmitExprToReg(ss.Start, alloc, module, codeOffset);
                ushort lenReg = EmitExprToReg(ss.Length, alloc, module, codeOffset);
                ushort argBase = alloc.AllocateBlock(2);
                if (argBase != startReg)
                {
                    module.Instructions.Add(new Instruction(Opcode.MOVE, argBase, startReg));
                }
                if ((ushort)(argBase + 1) != lenReg)
                {
                    module.Instructions.Add(new Instruction(Opcode.MOVE, (ushort)(argBase + 1), lenReg));
                }
                module.Instructions.Add(new Instruction(Opcode.STRSLICE, destReg, strReg, argBase));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedListLenExpr)
            {
                var ll = (ResolvedListLenExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort listReg = EmitExprToReg(ll.Target, alloc, module, codeOffset);
                module.Instructions.Add(new Instruction(Opcode.LISTLEN, destReg, listReg));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedListGetExpr)
            {
                var lg = (ResolvedListGetExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort listReg = EmitExprToReg(lg.Target, alloc, module, codeOffset);
                ushort idxReg = EmitExprToReg(lg.Index, alloc, module, codeOffset);
                byte elemKind = (byte)MapValueKind(lg.Type);
                module.Instructions.Add(new Instruction(Opcode.LISTGET, elemKind, destReg, listReg, idxReg));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedVarExpr)
            {
                var varExpr = (ResolvedVarExpr)expr;
                if (varExpr.Slot < 0 || varExpr.Slot >= alloc.LocalCount)
                {
                    throw new SemanticException(
                        string.Format("Variable slot {0} out of bounds for '{1}'", varExpr.Slot, varExpr.Name),
                        varExpr.Span);
                }
                ushort srcReg = (ushort)varExpr.Slot;
                if (srcReg != destReg)
                {
                    module.Instructions.Add(new Instruction(Opcode.MOVE, destReg, srcReg));
                }
                return;
            }

            if (expr is ResolvedUnaryExpr)
            {
                var unExpr = (ResolvedUnaryExpr)expr;
                if (unExpr.Op == UnaryOp.Plus)
                {
                    EmitExprInto(unExpr.Operand, destReg, alloc, module, codeOffset);
                }
                else if (unExpr.Op == UnaryOp.Minus || unExpr.Op == UnaryOp.Not)
                {
                    Opcode op = unExpr.Op == UnaryOp.Not ? Opcode.NOT : Opcode.NEG;
                    if (unExpr.Operand is ResolvedVarExpr)
                    {
                        ushort opReg = EmitExprToReg(unExpr.Operand, alloc, module, codeOffset);
                        module.Instructions.Add(new Instruction(op, destReg, opReg));
                    }
                    else
                    {
                        EmitExprInto(unExpr.Operand, destReg, alloc, module, codeOffset);
                        module.Instructions.Add(new Instruction(op, destReg, destReg));
                    }
                }
                else
                {
                    throw new SemanticException("Unsupported unary operator", unExpr.Span);
                }
                return;
            }

            if (expr is ResolvedBinaryExpr)
            {
                var binExpr = (ResolvedBinaryExpr)expr;
                if (binExpr.Op == BinaryOp.And)
                {
                    EmitExprInto(binExpr.Left, destReg, alloc, module, codeOffset);
                    int jmpFalse = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, destReg, module);
                    EmitExprInto(binExpr.Right, destReg, alloc, module, codeOffset);
                    PatchJump(module.Instructions, jmpFalse, (uint)module.Instructions.Count - codeOffset);
                    return;
                }
                if (binExpr.Op == BinaryOp.Or)
                {
                    EmitExprInto(binExpr.Left, destReg, alloc, module, codeOffset);
                    int jmpFalse = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, destReg, module);
                    int jmpTrueEnd = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                    PatchJump(module.Instructions, jmpFalse, (uint)module.Instructions.Count - codeOffset);
                    EmitExprInto(binExpr.Right, destReg, alloc, module, codeOffset);
                    PatchJump(module.Instructions, jmpTrueEnd, (uint)module.Instructions.Count - codeOffset);
                    return;
                }

                int savedTop = alloc.CurrentTempTop;
                ushort leftReg = EmitExprToReg(binExpr.Left, alloc, module, codeOffset);
                ushort rightReg = EmitExprToReg(binExpr.Right, alloc, module, codeOffset);

                Opcode op = (binExpr.Op == BinaryOp.Add && binExpr.Left.Type == EraType.String)
                    ? Opcode.STRCONCAT
                    : MapBinaryOpcode(binExpr.Op, binExpr.Span);
                module.Instructions.Add(new Instruction(op, destReg, leftReg, rightReg));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedCallExpr)
            {
                EmitCall((ResolvedCallExpr)expr, destReg, alloc, module, codeOffset);
                return;
            }

            if (expr is ResolvedSyscallExpr)
            {
                EmitSyscall((ResolvedSyscallExpr)expr, destReg, alloc, module, codeOffset);
                return;
            }

            if (expr is ResolvedLambdaExpr)
            {
                EmitLambda((ResolvedLambdaExpr)expr, destReg, alloc, module, codeOffset);
                return;
            }

            if (expr is ResolvedCaptureExpr)
            {
                var cap = (ResolvedCaptureExpr)expr;
                byte capKind = (byte)MapValueKind(cap.Type);
                module.Instructions.Add(new Instruction(Opcode.GETCAPTURE, capKind, destReg, 0, (ushort)cap.CaptureIndex));
                return;
            }

            if (expr is ResolvedInvokeExpr)
            {
                EmitInvoke((ResolvedInvokeExpr)expr, destReg, alloc, module, codeOffset);
                return;
            }

            throw new SemanticException("Unsupported resolved expression node", expr.Span);
        }

        private static Opcode MapBinaryOpcode(BinaryOp op, SourceSpan span)
        {
            switch (op)
            {
                case BinaryOp.Add: return Opcode.ADD;
                case BinaryOp.Sub: return Opcode.SUB;
                case BinaryOp.Mul: return Opcode.MUL;
                case BinaryOp.Div: return Opcode.DIV;
                case BinaryOp.Mod: return Opcode.MOD;
                case BinaryOp.Eq: return Opcode.CMPEQ;
                case BinaryOp.Ne: return Opcode.CMPNE;
                case BinaryOp.Lt: return Opcode.CMPLT;
                case BinaryOp.Le: return Opcode.CMPLE;
                case BinaryOp.Gt: return Opcode.CMPGT;
                case BinaryOp.Ge: return Opcode.CMPGE;
                default:
                    throw new SemanticException("Unsupported binary operator", span);
            }
        }

        private static ushort EmitArgPack(List<ResolvedExpr> args, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            int count = args.Count;
            if (count == 0) return 0;

            ushort[] temps = new ushort[count];
            for (int i = 0; i < count; i++)
            {
                ushort temp = alloc.AllocateTemp();
                EmitExprInto(args[i], temp, alloc, module, codeOffset);
                temps[i] = temp;
            }

            ushort argBase = alloc.AllocateBlock(count);
            for (int i = 0; i < count; i++)
            {
                ushort slot = (ushort)(argBase + i);
                if (slot != temps[i])
                {
                    module.Instructions.Add(new Instruction(Opcode.MOVE, slot, temps[i]));
                }
            }
            return argBase;
        }

        private static void EmitCall(ResolvedCallExpr call, ushort destReg, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            int argCount = call.Arguments.Count;
            if (argCount > 255)
            {
                throw new SemanticException(
                    string.Format("Call to '{0}' has {1} arguments, exceeding maximum 255", call.Callee, argCount),
                    call.Span);
            }

            int savedTop = alloc.CurrentTempTop;
            ushort argBase = EmitArgPack(call.Arguments, alloc, module, codeOffset);

            module.Instructions.Add(new Instruction(
                Opcode.CALL,
                (byte)argCount,
                destReg,
                (ushort)call.FunctionIndex,
                argBase));

            alloc.ReleaseTo(savedTop);
        }

        private static void EmitSyscall(ResolvedSyscallExpr sys, ushort destReg, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort argBase = EmitArgPack(sys.Arguments, alloc, module, codeOffset);
            module.Instructions.Add(new Instruction(
                Opcode.SYSCALL,
                (byte)sys.Arguments.Count,
                destReg,
                sys.SyscallId,
                argBase));
            alloc.ReleaseTo(savedTop);
        }

        private static void EmitLambda(ResolvedLambdaExpr lam, ushort destReg, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort capBase = EmitArgPack(lam.Captures, alloc, module, codeOffset);
            module.Instructions.Add(new Instruction(
                Opcode.MKCLOSURE,
                (byte)lam.Captures.Count,
                destReg,
                (ushort)lam.FunctionIndex,
                capBase));
            alloc.ReleaseTo(savedTop);
        }

        private static void EmitInvoke(ResolvedInvokeExpr inv, ushort destReg, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort closureReg = EmitExprToReg(inv.Target, alloc, module, codeOffset);
            ushort argBase = EmitArgPack(inv.Arguments, alloc, module, codeOffset);

            var pKinds = new ErabValueKind[inv.Arguments.Count];
            for (int i = 0; i < inv.Arguments.Count; i++)
            {
                pKinds[i] = MapValueKind(inv.Arguments[i].Type);
            }
            byte sigIdx = module.AddSignature(MapReturnKind(inv.Type), pKinds);

            module.Instructions.Add(new Instruction(
                Opcode.CALL_INDIRECT,
                sigIdx,
                destReg,
                closureReg,
                argBase));
            alloc.ReleaseTo(savedTop);
        }

        private static void EmitNewObject(ResolvedNewObjectExpr newObj, ushort destReg, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            if (newObj.CtorFuncIndex < 0)
            {
                module.Instructions.Add(new Instruction(Opcode.NEWOBJ, destReg, (ushort)newObj.TypeId));
                return;
            }

            int argCount = newObj.Arguments.Count;
            if (argCount > 254)
            {
                throw new SemanticException(
                    string.Format("Constructor for '{0}' has {1} arguments, exceeding maximum 254", newObj.TypeName, argCount),
                    newObj.Span);
            }

            int savedTop = alloc.CurrentTempTop;
            ushort[] argTemps = new ushort[argCount];
            for (int i = 0; i < argCount; i++)
            {
                ushort t = alloc.AllocateTemp();
                EmitExprInto(newObj.Arguments[i], t, alloc, module, codeOffset);
                argTemps[i] = t;
            }

            ushort objTemp = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.NEWOBJ, objTemp, (ushort)newObj.TypeId));

            ushort argBase = alloc.AllocateBlock(1 + argCount);
            if (argBase != objTemp)
            {
                module.Instructions.Add(new Instruction(Opcode.MOVE, argBase, objTemp));
            }
            for (int i = 0; i < argCount; i++)
            {
                ushort slot = (ushort)(argBase + 1 + i);
                if (slot != argTemps[i])
                {
                    module.Instructions.Add(new Instruction(Opcode.MOVE, slot, argTemps[i]));
                }
            }

            module.Instructions.Add(new Instruction(
                Opcode.CALL,
                (byte)(1 + argCount),
                0,
                (ushort)newObj.CtorFuncIndex,
                argBase));

            if (destReg != objTemp)
            {
                module.Instructions.Add(new Instruction(Opcode.MOVE, destReg, objTemp));
            }

            alloc.ReleaseTo(savedTop);
        }

        private static void EmitListAdd(ResolvedListAddExpr listAdd, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort listReg = EmitExprToReg(listAdd.Target, alloc, module, codeOffset);
            ushort itemReg = EmitExprToReg(listAdd.Item, alloc, module, codeOffset);
            byte elemKind = (byte)MapValueKind(listAdd.ElementType);
            module.Instructions.Add(new Instruction(Opcode.LISTADD, elemKind, listReg, itemReg, 0));
            alloc.ReleaseTo(savedTop);
        }

        private static void EmitListSet(ResolvedListSetExpr listSet, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort listReg = EmitExprToReg(listSet.Target, alloc, module, codeOffset);
            ushort idxReg = EmitExprToReg(listSet.Index, alloc, module, codeOffset);
            ushort valReg = EmitExprToReg(listSet.Value, alloc, module, codeOffset);
            byte elemKind = (byte)MapValueKind(listSet.ElementType);
            module.Instructions.Add(new Instruction(Opcode.LISTSET, elemKind, listReg, idxReg, valReg));
            alloc.ReleaseTo(savedTop);
        }

        private static int EmitJumpPlaceholder(Opcode op, ushort condReg, ErabModule module)
        {
            int idx = module.Instructions.Count;
            module.Instructions.Add(new Instruction(op, 0, condReg, 0, 0));
            return idx;
        }

        private static void PatchJump(List<Instruction> insns, int idx, uint targetLocalIp)
        {
            Instruction old = insns[idx];
            ushort lo = (ushort)(targetLocalIp & 0xFFFFu);
            ushort hi = (ushort)(targetLocalIp >> 16);
            insns[idx] = new Instruction(old.Op, old.Aux, old.A, lo, hi);
        }

        private static ReturnKind MapReturnKind(EraType type)
        {
            if (type == null) return ReturnKind.Void;
            switch (type.Kind)
            {
                case EraTypeKind.Number: return ReturnKind.Number;
                case EraTypeKind.Boolean: return ReturnKind.Bool;
                case EraTypeKind.String:
                case EraTypeKind.List:
                case EraTypeKind.Object:
                case EraTypeKind.Function:
                case EraTypeKind.Null:
                    return ReturnKind.ObjectRef;
                default:
                    return ReturnKind.Void;
            }
        }

        private static ErabValueKind MapValueKind(EraType type)
        {
            if (type == null) return ErabValueKind.Void;
            switch (type.Kind)
            {
                case EraTypeKind.Number: return ErabValueKind.Number;
                case EraTypeKind.Boolean: return ErabValueKind.Bool;
                case EraTypeKind.String:
                case EraTypeKind.List:
                case EraTypeKind.Object:
                case EraTypeKind.Function:
                case EraTypeKind.Null:
                    return ErabValueKind.ObjectRef;
                default:
                    return ErabValueKind.Void;
            }
        }

        private static ushort AddStringConstantChecked(ErabModule module, string value, SourceSpan span)
        {
            try
            {
                return module.AddStringConstant(value);
            }
            catch (InvalidOperationException ex)
            {
                throw new SemanticException(ex.Message, span);
            }
        }

        private static ushort AddNumberConstantChecked(ErabModule module, double value, SourceSpan span)
        {
            try
            {
                return module.AddNumberConstant(value);
            }
            catch (InvalidOperationException ex)
            {
                throw new SemanticException(ex.Message, span);
            }
        }
    }
}
