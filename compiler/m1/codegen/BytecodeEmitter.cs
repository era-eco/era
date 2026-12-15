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

        private sealed class FinallyFrame
        {
            public readonly List<ResolvedStmt> FinallyBody;
            public readonly int EnclosingLoopDepth;
            public readonly List<int> ReturnJumps = new List<int>();
            public readonly List<int> BreakJumps = new List<int>();
            public readonly List<int> ContinueJumps = new List<int>();

            public FinallyFrame(List<ResolvedStmt> finallyBody, int enclosingLoopDepth)
            {
                FinallyBody = finallyBody;
                EnclosingLoopDepth = enclosingLoopDepth;
            }
        }

        private sealed class EmitContext
        {
            public readonly uint FuncIndex;
            public readonly ReturnKind ReturnKind;
            public readonly int ReturnValueSlot;
            public readonly RegisterAllocator Alloc;
            public readonly ErabModule Module;
            public readonly uint CodeOffset;
            public readonly Stack<LoopTargets> LoopStack = new Stack<LoopTargets>();
            public readonly Stack<FinallyFrame> FinallyStack = new Stack<FinallyFrame>();

            public EmitContext(
                uint funcIndex,
                ReturnKind returnKind,
                int returnValueSlot,
                RegisterAllocator alloc,
                ErabModule module,
                uint codeOffset)
            {
                FuncIndex = funcIndex;
                ReturnKind = returnKind;
                ReturnValueSlot = returnValueSlot;
                Alloc = alloc;
                Module = module;
                CodeOffset = codeOffset;
            }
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

            ResolvedProgram targetProgram = optimize ? BytecodeOptimizer.Optimize(program) : program;

            var module = new ErabModule();
            bool useV14 = ProgramRequiresV14(targetProgram);
            bool useV13 = useV14 || ProgramRequiresV13(targetProgram);
            bool useV12 = useV13 || ProgramRequiresV12(targetProgram);
            bool useV11 = useV12 || ProgramRequiresV11(targetProgram);
            module.MinorVersion = useV14
                ? ErabModule.V14MinorVersion
                : (useV13
                    ? ErabModule.V13MinorVersion
                    : (useV12
                        ? ErabModule.V12MinorVersion
                        : (useV11 ? ErabModule.V11MinorVersion : ErabModule.CurrentMinorVersion)));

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

            if (ModuleContainsSpaceSyscall(module))
            {
                module.MinorVersion = ErabModule.V15MinorVersion;
            }

            ErabValidator.Validate(module);
            return module;
        }

        private static bool ModuleContainsSpaceSyscall(ErabModule module)
        {
            for (int i = 0; i < module.Instructions.Count; i++)
            {
                Instruction ins = module.Instructions[i];
                if (ins.Op == Opcode.SYSCALL && ins.B >= NativeSyscalls.SpaceOpen)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ProgramRequiresV14(ResolvedProgram program)
        {
            for (int i = 0; i < program.Functions.Count; i++)
            {
                ResolvedFunction fn = program.Functions[i];
                if (fn == null) continue;
                if (BlockRequiresV14(fn.Body)) return true;
            }
            return false;
        }

        private static bool BlockRequiresV14(List<ResolvedStmt> stmts)
        {
            if (stmts == null) return false;
            for (int i = 0; i < stmts.Count; i++)
            {
                if (StmtRequiresV14(stmts[i])) return true;
            }
            return false;
        }

        private static bool StmtRequiresV14(ResolvedStmt s)
        {
            if (s is ResolvedThrowStmt || s is ResolvedTryStmt) return true;
            if (s is ResolvedPrintStmt)
            {
                var ps = (ResolvedPrintStmt)s;
                if (ps.Expr != null && ps.Expr.Type != null && ps.Expr.Type.Kind == EraTypeKind.Char) return true;
                return ExprRequiresV14(ps.Expr);
            }
            if (s is ResolvedReturnStmt) return ExprRequiresV14(((ResolvedReturnStmt)s).Value);
            if (s is ResolvedAssignStmt) return ExprRequiresV14(((ResolvedAssignStmt)s).Value);
            if (s is ResolvedExprStmt) return ExprRequiresV14(((ResolvedExprStmt)s).Expr);
            if (s is ResolvedSetFieldStmt)
            {
                var sf = (ResolvedSetFieldStmt)s;
                return ExprRequiresV14(sf.TargetObject) || ExprRequiresV14(sf.Value);
            }
            if (s is ResolvedIfStmt)
            {
                var ifs = (ResolvedIfStmt)s;
                return ExprRequiresV14(ifs.Condition) || BlockRequiresV14(ifs.ThenBody) || BlockRequiresV14(ifs.ElseBody);
            }
            if (s is ResolvedLoopStmt)
            {
                var ls = (ResolvedLoopStmt)s;
                return (ls.Init != null && StmtRequiresV14(ls.Init))
                    || ExprRequiresV14(ls.Condition)
                    || (ls.Update != null && StmtRequiresV14(ls.Update))
                    || BlockRequiresV14(ls.Body);
            }
            return false;
        }

        private static bool ExprRequiresV14(ResolvedExpr expr)
        {
            if (expr == null) return false;
            if (expr is ResolvedConvertExpr)
            {
                var c = (ResolvedConvertExpr)expr;
                if (c.Conversion == ConvKind.I2B || c.Conversion == ConvKind.I2S || c.Conversion == ConvKind.I2C)
                {
                    return true;
                }
                return ExprRequiresV14(c.Operand);
            }
            if (expr is ResolvedRetagExpr) return ExprRequiresV14(((ResolvedRetagExpr)expr).Operand);
            if (expr is ResolvedSyscallExpr)
            {
                var sc = (ResolvedSyscallExpr)expr;
                return (sc.SyscallId >= NativeSyscalls.StrFromChar && sc.SyscallId < NativeSyscalls.SpaceOpen) || AnyExprRequiresV14(sc.Arguments);
            }
            if (expr is ResolvedUnaryExpr) return ExprRequiresV14(((ResolvedUnaryExpr)expr).Operand);
            if (expr is ResolvedBinaryExpr)
            {
                var b = (ResolvedBinaryExpr)expr;
                return ExprRequiresV14(b.Left) || ExprRequiresV14(b.Right);
            }
            if (expr is ResolvedTernaryExpr)
            {
                var t = (ResolvedTernaryExpr)expr;
                return ExprRequiresV14(t.Condition) || ExprRequiresV14(t.ThenExpr) || ExprRequiresV14(t.ElseExpr);
            }
            if (expr is ResolvedCallExpr) return AnyExprRequiresV14(((ResolvedCallExpr)expr).Arguments);
            if (expr is ResolvedLambdaExpr) return AnyExprRequiresV14(((ResolvedLambdaExpr)expr).Captures);
            if (expr is ResolvedInvokeExpr)
            {
                var inv = (ResolvedInvokeExpr)expr;
                return ExprRequiresV14(inv.Target) || AnyExprRequiresV14(inv.Arguments);
            }
            if (expr is ResolvedNewObjectExpr) return AnyExprRequiresV14(((ResolvedNewObjectExpr)expr).Arguments);
            if (expr is ResolvedGetFieldExpr) return ExprRequiresV14(((ResolvedGetFieldExpr)expr).TargetObject);
            if (expr is ResolvedStringLenExpr) return ExprRequiresV14(((ResolvedStringLenExpr)expr).Target);
            if (expr is ResolvedStringByteAtExpr)
            {
                var sb = (ResolvedStringByteAtExpr)expr;
                return ExprRequiresV14(sb.Target) || ExprRequiresV14(sb.Index);
            }
            if (expr is ResolvedStringSliceExpr)
            {
                var ss = (ResolvedStringSliceExpr)expr;
                return ExprRequiresV14(ss.Target) || ExprRequiresV14(ss.Start) || ExprRequiresV14(ss.Length);
            }
            if (expr is ResolvedStringSubstringExpr)
            {
                var ss = (ResolvedStringSubstringExpr)expr;
                return ExprRequiresV14(ss.Target) || ExprRequiresV14(ss.Start) || ExprRequiresV14(ss.End);
            }
            if (expr is ResolvedStringEndsWithExpr)
            {
                var ew = (ResolvedStringEndsWithExpr)expr;
                return ExprRequiresV14(ew.Target) || ExprRequiresV14(ew.Suffix);
            }
            if (expr is ResolvedListLenExpr) return ExprRequiresV14(((ResolvedListLenExpr)expr).Target);
            if (expr is ResolvedListAddExpr)
            {
                var la = (ResolvedListAddExpr)expr;
                return ExprRequiresV14(la.Target) || ExprRequiresV14(la.Item);
            }
            if (expr is ResolvedListGetExpr)
            {
                var lg = (ResolvedListGetExpr)expr;
                return ExprRequiresV14(lg.Target) || ExprRequiresV14(lg.Index);
            }
            if (expr is ResolvedListSetExpr)
            {
                var ls = (ResolvedListSetExpr)expr;
                return ExprRequiresV14(ls.Target) || ExprRequiresV14(ls.Index) || ExprRequiresV14(ls.Value);
            }
            if (expr is ResolvedListInsertExpr)
            {
                var li = (ResolvedListInsertExpr)expr;
                return ExprRequiresV14(li.Target) || ExprRequiresV14(li.Index) || ExprRequiresV14(li.Value);
            }
            if (expr is ResolvedListIndexOfExpr)
            {
                var io = (ResolvedListIndexOfExpr)expr;
                return ExprRequiresV14(io.Target) || ExprRequiresV14(io.Item);
            }
            if (expr is ResolvedListLiteralExpr) return AnyExprRequiresV14(((ResolvedListLiteralExpr)expr).Elements);
            return false;
        }

        private static bool AnyExprRequiresV14(List<ResolvedExpr> exprs)
        {
            if (exprs == null) return false;
            for (int i = 0; i < exprs.Count; i++)
            {
                if (ExprRequiresV14(exprs[i])) return true;
            }
            return false;
        }

        private static bool IsV13Type(EraType type)
        {
            if (type == null) return false;
            if (type.Kind == EraTypeKind.Byte ||
                type.Kind == EraTypeKind.Short ||
                type.Kind == EraTypeKind.Char ||
                type.Kind == EraTypeKind.Int32 ||
                type.Kind == EraTypeKind.Int64 ||
                type.Kind == EraTypeKind.Float32)
            {
                return true;
            }
            if (type.Kind == EraTypeKind.List)
            {
                return IsV13Type(type.ElementType);
            }
            if (type.Kind == EraTypeKind.Function)
            {
                if (IsV13Type(type.ReturnType)) return true;
                for (int i = 0; i < type.ParamTypes.Count; i++)
                {
                    if (IsV13Type(type.ParamTypes[i])) return true;
                }
            }
            return false;
        }

        private static bool ProgramRequiresV13(ResolvedProgram program)
        {
            if (program.Types != null)
            {
                for (int t = 0; t < program.Types.Count; t++)
                {
                    ResolvedTypeDecl td = program.Types[t];
                    if (td == null) continue;
                    for (int f = 0; f < td.Fields.Count; f++)
                    {
                        if (IsV13Type(td.Fields[f].Type)) return true;
                    }
                }
            }
            for (int i = 0; i < program.Functions.Count; i++)
            {
                ResolvedFunction fn = program.Functions[i];
                if (fn == null) continue;
                if (IsV13Type(fn.ReturnType)) return true;
                for (int p = 0; p < fn.ParamTypes.Count; p++)
                {
                    if (IsV13Type(fn.ParamTypes[p])) return true;
                }
                if (BlockRequiresV13(fn.Body)) return true;
            }
            return false;
        }

        private static bool BlockRequiresV13(List<ResolvedStmt> stmts)
        {
            if (stmts == null) return false;
            for (int i = 0; i < stmts.Count; i++)
            {
                if (StmtRequiresV13(stmts[i])) return true;
            }
            return false;
        }

        private static bool StmtRequiresV13(ResolvedStmt s)
        {
            if (s is ResolvedPrintStmt) return ExprRequiresV13(((ResolvedPrintStmt)s).Expr);
            if (s is ResolvedReturnStmt) return ExprRequiresV13(((ResolvedReturnStmt)s).Value);
            if (s is ResolvedAssignStmt) return ExprRequiresV13(((ResolvedAssignStmt)s).Value);
            if (s is ResolvedExprStmt) return ExprRequiresV13(((ResolvedExprStmt)s).Expr);
            if (s is ResolvedSetFieldStmt)
            {
                var sf = (ResolvedSetFieldStmt)s;
                return IsV13Type(sf.FieldType) || ExprRequiresV13(sf.TargetObject) || ExprRequiresV13(sf.Value);
            }
            if (s is ResolvedIfStmt)
            {
                var ifs = (ResolvedIfStmt)s;
                return ExprRequiresV13(ifs.Condition) || BlockRequiresV13(ifs.ThenBody) || BlockRequiresV13(ifs.ElseBody);
            }
            if (s is ResolvedLoopStmt)
            {
                var ls = (ResolvedLoopStmt)s;
                return (ls.Init != null && StmtRequiresV13(ls.Init))
                    || ExprRequiresV13(ls.Condition)
                    || (ls.Update != null && StmtRequiresV13(ls.Update))
                    || BlockRequiresV13(ls.Body);
            }
            return false;
        }

        private static bool ExprRequiresV13(ResolvedExpr expr)
        {
            if (expr == null) return false;
            if (IsV13Type(expr.Type)) return true;
            if (expr is ResolvedByteExpr ||
                expr is ResolvedShortExpr ||
                expr is ResolvedCharExpr ||
                expr is ResolvedRetagExpr ||
                expr is ResolvedInt32Expr ||
                expr is ResolvedInt64Expr ||
                expr is ResolvedFloat32Expr ||
                expr is ResolvedConvertExpr ||
                expr is ResolvedStringLenExpr ||
                expr is ResolvedStringByteAtExpr ||
                expr is ResolvedStringSliceExpr ||
                expr is ResolvedStringSubstringExpr ||
                expr is ResolvedListLenExpr ||
                expr is ResolvedListGetExpr ||
                expr is ResolvedListSetExpr ||
                expr is ResolvedListInsertExpr ||
                expr is ResolvedListIndexOfExpr)
            {
                return true;
            }
            if (expr is ResolvedSyscallExpr)
            {
                var sc = (ResolvedSyscallExpr)expr;
                return sc.SyscallId >= 32 || AnyExprRequiresV13(sc.Arguments);
            }
            if (expr is ResolvedUnaryExpr) return ExprRequiresV13(((ResolvedUnaryExpr)expr).Operand);
            if (expr is ResolvedBinaryExpr)
            {
                var b = (ResolvedBinaryExpr)expr;
                return ExprRequiresV13(b.Left) || ExprRequiresV13(b.Right);
            }
            if (expr is ResolvedTernaryExpr)
            {
                var t = (ResolvedTernaryExpr)expr;
                return ExprRequiresV13(t.Condition) || ExprRequiresV13(t.ThenExpr) || ExprRequiresV13(t.ElseExpr);
            }
            if (expr is ResolvedCallExpr) return AnyExprRequiresV13(((ResolvedCallExpr)expr).Arguments);
            if (expr is ResolvedLambdaExpr) return AnyExprRequiresV13(((ResolvedLambdaExpr)expr).Captures);
            if (expr is ResolvedInvokeExpr)
            {
                var inv = (ResolvedInvokeExpr)expr;
                return ExprRequiresV13(inv.Target) || AnyExprRequiresV13(inv.Arguments);
            }
            if (expr is ResolvedNewObjectExpr) return AnyExprRequiresV13(((ResolvedNewObjectExpr)expr).Arguments);
            if (expr is ResolvedGetFieldExpr) return ExprRequiresV13(((ResolvedGetFieldExpr)expr).TargetObject);
            if (expr is ResolvedStringEndsWithExpr)
            {
                var ew = (ResolvedStringEndsWithExpr)expr;
                return ExprRequiresV13(ew.Target) || ExprRequiresV13(ew.Suffix);
            }
            if (expr is ResolvedListAddExpr)
            {
                var la = (ResolvedListAddExpr)expr;
                return IsV13Type(la.ElementType) || ExprRequiresV13(la.Target) || ExprRequiresV13(la.Item);
            }
            if (expr is ResolvedListLiteralExpr)
            {
                var ll = (ResolvedListLiteralExpr)expr;
                return IsV13Type(ll.ElementType) || AnyExprRequiresV13(ll.Elements);
            }
            return false;
        }

        private static bool AnyExprRequiresV13(List<ResolvedExpr> exprs)
        {
            if (exprs == null) return false;
            for (int i = 0; i < exprs.Count; i++)
            {
                if (ExprRequiresV13(exprs[i])) return true;
            }
            return false;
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
            if (expr is ResolvedConvertExpr) return ExprRequiresV12(((ResolvedConvertExpr)expr).Operand);
            if (expr is ResolvedRetagExpr) return ExprRequiresV12(((ResolvedRetagExpr)expr).Operand);
            if (expr is ResolvedUnaryExpr) return ExprRequiresV12(((ResolvedUnaryExpr)expr).Operand);
            if (expr is ResolvedBinaryExpr)
            {
                var b = (ResolvedBinaryExpr)expr;
                return ExprRequiresV12(b.Left) || ExprRequiresV12(b.Right);
            }
            if (expr is ResolvedTernaryExpr)
            {
                var t = (ResolvedTernaryExpr)expr;
                return ExprRequiresV12(t.Condition) || ExprRequiresV12(t.ThenExpr) || ExprRequiresV12(t.ElseExpr);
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
            if (expr is ResolvedStringSubstringExpr)
            {
                var ss = (ResolvedStringSubstringExpr)expr;
                return ExprRequiresV12(ss.Target) || ExprRequiresV12(ss.Start) || ExprRequiresV12(ss.End);
            }
            if (expr is ResolvedStringEndsWithExpr)
            {
                var ew = (ResolvedStringEndsWithExpr)expr;
                return ExprRequiresV12(ew.Target) || ExprRequiresV12(ew.Suffix);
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
            if (expr is ResolvedListInsertExpr)
            {
                var li = (ResolvedListInsertExpr)expr;
                return ExprRequiresV12(li.Target) || ExprRequiresV12(li.Index) || ExprRequiresV12(li.Value);
            }
            if (expr is ResolvedListIndexOfExpr)
            {
                var io = (ResolvedListIndexOfExpr)expr;
                return ExprRequiresV12(io.Target) || ExprRequiresV12(io.Item);
            }
            if (expr is ResolvedListLiteralExpr)
            {
                return AnyExprRequiresV12(((ResolvedListLiteralExpr)expr).Elements);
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
                if (fn.ReturnType != EraType.Double && fn.ReturnType != EraType.Void) return true;
                for (int p = 0; p < fn.ParamTypes.Count; p++)
                {
                    if (fn.ParamTypes[p] != EraType.Double) return true;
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
            if (expr.Type != EraType.Double && expr.Type != EraType.Void) return true;
            if (expr is ResolvedTernaryExpr ||
                expr is ResolvedListAddExpr ||
                expr is ResolvedListSetExpr ||
                expr is ResolvedListLenExpr ||
                expr is ResolvedStringLenExpr ||
                expr is ResolvedStringByteAtExpr ||
                expr is ResolvedStringEndsWithExpr)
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
            uint funcIndex = (uint)module.Functions.Count;
            var ctx = new EmitContext(funcIndex, retKind, fn.ReturnTmpSlot, alloc, module, codeOffset);

            EmitBlock(fn.Body, ctx);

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
            if (last is ResolvedReturnStmt || last is ResolvedThrowStmt)
            {
                return true;
            }
            if (last is ResolvedIfStmt)
            {
                var ifStmt = (ResolvedIfStmt)last;
                return ifStmt.ElseBody != null && ifStmt.ThenTerminates && ifStmt.ElseTerminates;
            }
            if (last is ResolvedTryStmt)
            {
                return ((ResolvedTryStmt)last).Terminates;
            }
            return false;
        }

        private static void EmitBlock(List<ResolvedStmt> statements, EmitContext ctx)
        {
            if (statements == null)
            {
                return;
            }

            for (int i = 0; i < statements.Count; i++)
            {
                EmitStatement(statements[i], ctx);
            }
        }

        private static void EmitStatement(ResolvedStmt stmt, EmitContext ctx)
        {
            RegisterAllocator alloc = ctx.Alloc;
            ErabModule module = ctx.Module;
            uint codeOffset = ctx.CodeOffset;
            int savedTop = alloc.CurrentTempTop;

            if (stmt is ResolvedReturnStmt)
            {
                var retStmt = (ResolvedReturnStmt)stmt;
                if (ctx.FinallyStack.Count > 0)
                {
                    if (retStmt.Value != null)
                    {
                        if (ctx.ReturnValueSlot < 0 || ctx.ReturnValueSlot >= alloc.LocalCount)
                        {
                            throw new SemanticException("Internal error: missing return value slot for finally block", retStmt.Span);
                        }
                        EmitExprInto(retStmt.Value, (ushort)ctx.ReturnValueSlot, alloc, module, codeOffset);
                    }
                    int jmpRet = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                    ctx.FinallyStack.Peek().ReturnJumps.Add(jmpRet);
                }
                else
                {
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
            }
            else if (stmt is ResolvedPrintStmt)
            {
                var printStmt = (ResolvedPrintStmt)stmt;
                ushort valReg = EmitExprToReg(printStmt.Expr, alloc, module, codeOffset);
                Opcode printOp;
                switch (printStmt.Expr.Type.Kind)
                {
                    case EraTypeKind.Char: printOp = Opcode.PRINT_CHAR; break;
                    case EraTypeKind.Byte:
                    case EraTypeKind.Short:
                    case EraTypeKind.Int32: printOp = Opcode.PRINT_I32; break;
                    case EraTypeKind.Int64: printOp = Opcode.PRINT_I64; break;
                    case EraTypeKind.Float32: printOp = Opcode.PRINT_F32; break;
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
            else if (stmt is ResolvedThrowStmt)
            {
                var throwStmt = (ResolvedThrowStmt)stmt;
                ushort errReg = EmitExprToReg(throwStmt.Value, alloc, module, codeOffset);
                module.Instructions.Add(new Instruction(Opcode.THROW, errReg));
            }
            else if (stmt is ResolvedTryStmt)
            {
                EmitTry((ResolvedTryStmt)stmt, ctx);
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
                EmitIf((ResolvedIfStmt)stmt, ctx);
            }
            else if (stmt is ResolvedLoopStmt)
            {
                EmitLoop((ResolvedLoopStmt)stmt, ctx);
            }
            else if (stmt is ResolvedBreakStmt)
            {
                if (ctx.LoopStack.Count == 0)
                {
                    throw new SemanticException("'break' outside loop during codegen", stmt.Span);
                }
                int jmpIdx = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                if (ctx.FinallyStack.Count > 0 && ctx.FinallyStack.Peek().EnclosingLoopDepth == ctx.LoopStack.Count)
                {
                    ctx.FinallyStack.Peek().BreakJumps.Add(jmpIdx);
                }
                else
                {
                    ctx.LoopStack.Peek().BreakJumps.Add(jmpIdx);
                }
            }
            else if (stmt is ResolvedContinueStmt)
            {
                if (ctx.LoopStack.Count == 0)
                {
                    throw new SemanticException("'continue' outside loop during codegen", stmt.Span);
                }
                int jmpIdx = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                if (ctx.FinallyStack.Count > 0 && ctx.FinallyStack.Peek().EnclosingLoopDepth == ctx.LoopStack.Count)
                {
                    ctx.FinallyStack.Peek().ContinueJumps.Add(jmpIdx);
                }
                else
                {
                    ctx.LoopStack.Peek().ContinueJumps.Add(jmpIdx);
                }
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
                else if (exprStmt.Expr is ResolvedListInsertExpr)
                {
                    EmitListInsert((ResolvedListInsertExpr)exprStmt.Expr, alloc, module, codeOffset);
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

        private static void EmitTry(ResolvedTryStmt tryStmt, EmitContext ctx)
        {
            ErabModule module = ctx.Module;
            uint codeOffset = ctx.CodeOffset;
            bool hasFinally = tryStmt.FinallyBody != null && tryStmt.FinallyBody.Count > 0;
            FinallyFrame finallyFrame = hasFinally ? new FinallyFrame(tryStmt.FinallyBody, ctx.LoopStack.Count) : null;

            if (hasFinally)
            {
                ctx.FinallyStack.Push(finallyFrame);
            }

            uint tryStart = (uint)module.Instructions.Count - codeOffset;
            EmitBlock(tryStmt.TryBody, ctx);
            uint tryEnd = (uint)module.Instructions.Count - codeOffset;

            if (tryEnd <= tryStart)
            {
                if (hasFinally)
                {
                    ctx.FinallyStack.Pop();
                    EmitBlock(tryStmt.FinallyBody, ctx);
                }
                return;
            }

            int jmpTryDone = -1;
            if (!tryStmt.TryTerminates)
            {
                jmpTryDone = EmitJumpPlaceholder(Opcode.JMP, 0, module);
            }

            int catchCount = tryStmt.Catches.Count;
            uint[] catchStartOffsets = new uint[catchCount];
            uint[] catchEndOffsets = new uint[catchCount];
            var catchNormalEndJumps = new List<int>();

            for (int c = 0; c < catchCount; c++)
            {
                ResolvedCatchClause cc = tryStmt.Catches[c];
                uint catchStart = (uint)module.Instructions.Count - codeOffset;
                catchStartOffsets[c] = catchStart;

                EmitBlock(cc.Body, ctx);

                uint catchEnd = (uint)module.Instructions.Count - codeOffset;
                catchEndOffsets[c] = catchEnd;

                if (!cc.Terminates)
                {
                    catchNormalEndJumps.Add(EmitJumpPlaceholder(Opcode.JMP, 0, module));
                }
            }

            if (hasFinally)
            {
                ctx.FinallyStack.Pop();
            }

            // Register catch handlers for the try block in declaration order (innermost try blocks already registered theirs).
            for (int c = 0; c < catchCount; c++)
            {
                ResolvedCatchClause cc = tryStmt.Catches[c];
                for (int t = 0; t < cc.CatchTypeIds.Count; t++)
                {
                    module.ExceptionHandlers.Add(new ErabExceptionHandler(
                        ctx.FuncIndex,
                        tryStart,
                        tryEnd,
                        catchStartOffsets[c],
                        cc.CatchTypeIds[t],
                        (ushort)cc.CatchSlot));
                }
            }

            if (!hasFinally)
            {
                uint afterTryIp = (uint)module.Instructions.Count - codeOffset;
                if (jmpTryDone >= 0)
                {
                    PatchJump(module.Instructions, jmpTryDone, afterTryIp);
                }
                for (int i = 0; i < catchNormalEndJumps.Count; i++)
                {
                    PatchJump(module.Instructions, catchNormalEndJumps[i], afterTryIp);
                }
                return;
            }

            // 1. Exception-rethrow finally handler covering try block and all non-empty catch blocks.
            uint throwFinallyIp = (uint)module.Instructions.Count - codeOffset;
            module.ExceptionHandlers.Add(new ErabExceptionHandler(
                ctx.FuncIndex,
                tryStart,
                tryEnd,
                throwFinallyIp,
                -1,
                (ushort)tryStmt.FinallyExSlot));
            for (int c = 0; c < catchCount; c++)
            {
                if (catchEndOffsets[c] > catchStartOffsets[c])
                {
                    module.ExceptionHandlers.Add(new ErabExceptionHandler(
                        ctx.FuncIndex,
                        catchStartOffsets[c],
                        catchEndOffsets[c],
                        throwFinallyIp,
                        -1,
                        (ushort)tryStmt.FinallyExSlot));
                }
            }

            EmitBlock(tryStmt.FinallyBody, ctx);
            if (!tryStmt.FinallyTerminates)
            {
                module.Instructions.Add(new Instruction(Opcode.THROW, (ushort)tryStmt.FinallyExSlot));
            }

            // 2. Return-exit finally stub (only if a return occurred inside try/catch).
            if (finallyFrame.ReturnJumps.Count > 0)
            {
                uint retFinallyIp = (uint)module.Instructions.Count - codeOffset;
                for (int i = 0; i < finallyFrame.ReturnJumps.Count; i++)
                {
                    PatchJump(module.Instructions, finallyFrame.ReturnJumps[i], retFinallyIp);
                }
                EmitBlock(tryStmt.FinallyBody, ctx);
                if (!tryStmt.FinallyTerminates)
                {
                    if (ctx.FinallyStack.Count > 0)
                    {
                        int outerRetJmp = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                        ctx.FinallyStack.Peek().ReturnJumps.Add(outerRetJmp);
                    }
                    else if (ctx.ReturnKind != ReturnKind.Void)
                    {
                        module.Instructions.Add(new Instruction(Opcode.RET, 1, (ushort)ctx.ReturnValueSlot, 0, 0));
                    }
                    else
                    {
                        module.Instructions.Add(new Instruction(Opcode.RET, 0, 0, 0, 0));
                    }
                }
            }

            // 3. Break-exit finally stub (only if a break crossed this finally).
            if (finallyFrame.BreakJumps.Count > 0)
            {
                uint brkFinallyIp = (uint)module.Instructions.Count - codeOffset;
                for (int i = 0; i < finallyFrame.BreakJumps.Count; i++)
                {
                    PatchJump(module.Instructions, finallyFrame.BreakJumps[i], brkFinallyIp);
                }
                EmitBlock(tryStmt.FinallyBody, ctx);
                if (!tryStmt.FinallyTerminates)
                {
                    int nextBrkJmp = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                    if (ctx.FinallyStack.Count > 0 && ctx.FinallyStack.Peek().EnclosingLoopDepth == ctx.LoopStack.Count)
                    {
                        ctx.FinallyStack.Peek().BreakJumps.Add(nextBrkJmp);
                    }
                    else
                    {
                        ctx.LoopStack.Peek().BreakJumps.Add(nextBrkJmp);
                    }
                }
            }

            // 4. Continue-exit finally stub (only if a continue crossed this finally).
            if (finallyFrame.ContinueJumps.Count > 0)
            {
                uint contFinallyIp = (uint)module.Instructions.Count - codeOffset;
                for (int i = 0; i < finallyFrame.ContinueJumps.Count; i++)
                {
                    PatchJump(module.Instructions, finallyFrame.ContinueJumps[i], contFinallyIp);
                }
                EmitBlock(tryStmt.FinallyBody, ctx);
                if (!tryStmt.FinallyTerminates)
                {
                    int nextContJmp = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                    if (ctx.FinallyStack.Count > 0 && ctx.FinallyStack.Peek().EnclosingLoopDepth == ctx.LoopStack.Count)
                    {
                        ctx.FinallyStack.Peek().ContinueJumps.Add(nextContJmp);
                    }
                    else
                    {
                        ctx.LoopStack.Peek().ContinueJumps.Add(nextContJmp);
                    }
                }
            }

            // 5. Normal-exit finally stub (only if try or a catch can complete normally).
            if (jmpTryDone >= 0 || catchNormalEndJumps.Count > 0)
            {
                uint normalFinallyIp = (uint)module.Instructions.Count - codeOffset;
                if (jmpTryDone >= 0)
                {
                    PatchJump(module.Instructions, jmpTryDone, normalFinallyIp);
                }
                for (int i = 0; i < catchNormalEndJumps.Count; i++)
                {
                    PatchJump(module.Instructions, catchNormalEndJumps[i], normalFinallyIp);
                }
                EmitBlock(tryStmt.FinallyBody, ctx);
            }
        }

        private static void EmitIf(ResolvedIfStmt ifStmt, EmitContext ctx)
        {
            RegisterAllocator alloc = ctx.Alloc;
            ErabModule module = ctx.Module;
            uint codeOffset = ctx.CodeOffset;

            int condSaved = alloc.CurrentTempTop;
            ushort condReg = EmitExprToReg(ifStmt.Condition, alloc, module, codeOffset);
            int jmpFalseIdx = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, condReg, module);
            alloc.ReleaseTo(condSaved);

            EmitBlock(ifStmt.ThenBody, ctx);

            bool hasElse = ifStmt.ElseBody != null && ifStmt.ElseBody.Count > 0;
            if (hasElse)
            {
                int jmpEndIdx = -1;
                if (!ifStmt.ThenTerminates)
                {
                    jmpEndIdx = EmitJumpPlaceholder(Opcode.JMP, 0, module);
                }

                PatchJump(module.Instructions, jmpFalseIdx, (uint)module.Instructions.Count - codeOffset);
                EmitBlock(ifStmt.ElseBody, ctx);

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

        private static void EmitLoop(ResolvedLoopStmt loopStmt, EmitContext ctx)
        {
            RegisterAllocator alloc = ctx.Alloc;
            ErabModule module = ctx.Module;
            uint codeOffset = ctx.CodeOffset;

            if (loopStmt.Init != null)
            {
                EmitStatement(loopStmt.Init, ctx);
            }

            uint condLocalIp = (uint)module.Instructions.Count - codeOffset;
            int condSaved = alloc.CurrentTempTop;
            ushort condReg = EmitExprToReg(loopStmt.Condition, alloc, module, codeOffset);
            int jmpExitIdx = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, condReg, module);
            alloc.ReleaseTo(condSaved);

            var targets = new LoopTargets();
            ctx.LoopStack.Push(targets);
            EmitBlock(loopStmt.Body, ctx);
            ctx.LoopStack.Pop();

            uint continueLocalIp = (uint)module.Instructions.Count - codeOffset;
            for (int i = 0; i < targets.ContinueJumps.Count; i++)
            {
                PatchJump(module.Instructions, targets.ContinueJumps[i], continueLocalIp);
            }

            if (loopStmt.Update != null)
            {
                EmitStatement(loopStmt.Update, ctx);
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
            if (expr is ResolvedRetagExpr)
            {
                return EmitExprToReg(((ResolvedRetagExpr)expr).Operand, alloc, module, codeOffset);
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
                return (ushort)varExpr.Slot;
            }

            ushort tempReg = alloc.AllocateTemp();
            EmitExprInto(expr, tempReg, alloc, module, codeOffset);
            return tempReg;
        }

        private static ushort EmitExprAsDoubleReg(ResolvedExpr expr, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            ushort srcReg = EmitExprToReg(expr, alloc, module, codeOffset);
            if (expr.Type == EraType.Double)
            {
                return srcReg;
            }
            ushort dblReg = alloc.AllocateTemp();
            ConvKind conv;
            if (expr.Type.IsInt32Backed) conv = ConvKind.I2D;
            else if (expr.Type == EraType.Int64) conv = ConvKind.L2D;
            else conv = ConvKind.F2D;
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)conv, dblReg, srcReg, 0));
            return dblReg;
        }

        private static void EmitLoadInt32(ushort destReg, int value, ErabModule module)
        {
            ushort lo = (ushort)(value & 0xFFFF);
            ushort hi = (ushort)((uint)value >> 16);
            module.Instructions.Add(new Instruction(Opcode.LOADI32, 0, destReg, lo, hi));
        }

        private static void EmitExprInto(ResolvedExpr expr, ushort destReg, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            if (expr is ResolvedByteExpr)
            {
                EmitLoadInt32(destReg, (int)((ResolvedByteExpr)expr).Value, module);
                return;
            }

            if (expr is ResolvedShortExpr)
            {
                EmitLoadInt32(destReg, (int)((ResolvedShortExpr)expr).Value, module);
                return;
            }

            if (expr is ResolvedCharExpr)
            {
                EmitLoadInt32(destReg, (int)((ResolvedCharExpr)expr).Value & 0xFFFF, module);
                return;
            }

            if (expr is ResolvedRetagExpr)
            {
                EmitExprInto(((ResolvedRetagExpr)expr).Operand, destReg, alloc, module, codeOffset);
                return;
            }

            if (expr is ResolvedInt32Expr)
            {
                EmitLoadInt32(destReg, ((ResolvedInt32Expr)expr).Value, module);
                return;
            }

            if (expr is ResolvedInt64Expr)
            {
                var lExpr = (ResolvedInt64Expr)expr;
                ushort constIdx = InternInt64Checked(module, lExpr.Value, lExpr.Span);
                module.Instructions.Add(new Instruction(Opcode.LOADI64, 0, destReg, constIdx, 0));
                return;
            }

            if (expr is ResolvedFloat32Expr)
            {
                var fExpr = (ResolvedFloat32Expr)expr;
                ushort constIdx = InternFloat32Checked(module, fExpr.Value, fExpr.Span);
                module.Instructions.Add(new Instruction(Opcode.LOADF32, 0, destReg, constIdx, 0));
                return;
            }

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

            if (expr is ResolvedConvertExpr)
            {
                var conv = (ResolvedConvertExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort srcReg = EmitExprToReg(conv.Operand, alloc, module, codeOffset);
                module.Instructions.Add(new Instruction(Opcode.CONV, (byte)conv.Conversion, destReg, srcReg, 0));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedTernaryExpr)
            {
                var tern = (ResolvedTernaryExpr)expr;
                int condSaved = alloc.CurrentTempTop;
                ushort condReg = EmitExprToReg(tern.Condition, alloc, module, codeOffset);
                int jmpFalse = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, condReg, module);
                alloc.ReleaseTo(condSaved);

                EmitExprInto(tern.ThenExpr, destReg, alloc, module, codeOffset);
                int jmpEnd = EmitJumpPlaceholder(Opcode.JMP, 0, module);

                PatchJump(module.Instructions, jmpFalse, (uint)module.Instructions.Count - codeOffset);
                EmitExprInto(tern.ElseExpr, destReg, alloc, module, codeOffset);

                PatchJump(module.Instructions, jmpEnd, (uint)module.Instructions.Count - codeOffset);
                return;
            }

            if (expr is ResolvedNewListExpr)
            {
                var nl = (ResolvedNewListExpr)expr;
                byte elemKind = (byte)MapValueKind(nl.Type.ElementType);
                module.Instructions.Add(new Instruction(Opcode.NEWLIST, elemKind, destReg, 0, 0));
                return;
            }

            if (expr is ResolvedListLiteralExpr)
            {
                EmitListLiteral((ResolvedListLiteralExpr)expr, destReg, alloc, module, codeOffset);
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
                ushort dblTmp = alloc.AllocateTemp();
                module.Instructions.Add(new Instruction(Opcode.STRLEN, dblTmp, strReg));
                module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.D2I, destReg, dblTmp, 0));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedStringByteAtExpr)
            {
                var sb = (ResolvedStringByteAtExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort strReg = EmitExprToReg(sb.Target, alloc, module, codeOffset);
                ushort idxReg = EmitExprAsDoubleReg(sb.Index, alloc, module, codeOffset);
                ushort dblTmp = alloc.AllocateTemp();
                module.Instructions.Add(new Instruction(Opcode.STRBYTE, dblTmp, strReg, idxReg));
                module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.D2I, destReg, dblTmp, 0));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedStringSliceExpr)
            {
                var ss = (ResolvedStringSliceExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort strReg = EmitExprToReg(ss.Target, alloc, module, codeOffset);
                ushort startReg = EmitExprAsDoubleReg(ss.Start, alloc, module, codeOffset);
                ushort lenReg = EmitExprAsDoubleReg(ss.Length, alloc, module, codeOffset);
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

            if (expr is ResolvedStringSubstringExpr)
            {
                EmitStringSubstring((ResolvedStringSubstringExpr)expr, destReg, alloc, module, codeOffset);
                return;
            }

            if (expr is ResolvedStringEndsWithExpr)
            {
                EmitStringEndsWith((ResolvedStringEndsWithExpr)expr, destReg, alloc, module, codeOffset);
                return;
            }

            if (expr is ResolvedListLenExpr)
            {
                var ll = (ResolvedListLenExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort listReg = EmitExprToReg(ll.Target, alloc, module, codeOffset);
                ushort dblTmp = alloc.AllocateTemp();
                module.Instructions.Add(new Instruction(Opcode.LISTLEN, dblTmp, listReg));
                module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.D2I, destReg, dblTmp, 0));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedListGetExpr)
            {
                var lg = (ResolvedListGetExpr)expr;
                int savedTop = alloc.CurrentTempTop;
                ushort listReg = EmitExprToReg(lg.Target, alloc, module, codeOffset);
                ushort idxReg = EmitExprAsDoubleReg(lg.Index, alloc, module, codeOffset);
                byte elemKind = (byte)MapValueKind(lg.Type);
                module.Instructions.Add(new Instruction(Opcode.LISTGET, elemKind, destReg, listReg, idxReg));
                alloc.ReleaseTo(savedTop);
                return;
            }

            if (expr is ResolvedListIndexOfExpr)
            {
                EmitListIndexOf((ResolvedListIndexOfExpr)expr, destReg, alloc, module, codeOffset);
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
                    Opcode op;
                    if (unExpr.Op == UnaryOp.Not)
                    {
                        op = Opcode.NOT;
                    }
                    else
                    {
                        switch (unExpr.Type.Kind)
                        {
                            case EraTypeKind.Byte:
                            case EraTypeKind.Short:
                            case EraTypeKind.Char:
                            case EraTypeKind.Int32: op = Opcode.NEGI; break;
                            case EraTypeKind.Int64: op = Opcode.NEGL; break;
                            case EraTypeKind.Float32: op = Opcode.NEGF; break;
                            default: op = Opcode.NEG; break;
                        }
                    }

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
                    : MapBinaryOpcode(binExpr.Op, binExpr.Left.Type, binExpr.Span);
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

        private static void EmitStringSubstring(
            ResolvedStringSubstringExpr ss,
            ushort destReg,
            RegisterAllocator alloc,
            ErabModule module,
            uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort strReg = EmitExprToReg(ss.Target, alloc, module, codeOffset);
            ushort startI = EmitExprToReg(ss.Start, alloc, module, codeOffset);
            ushort endI;
            if (ss.End != null)
            {
                endI = EmitExprToReg(ss.End, alloc, module, codeOffset);
            }
            else
            {
                ushort lenD = alloc.AllocateTemp();
                module.Instructions.Add(new Instruction(Opcode.STRLEN, lenD, strReg));
                endI = alloc.AllocateTemp();
                module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.D2I, endI, lenD, 0));
            }
            ushort lenI = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.SUBI, lenI, endI, startI));

            ushort argBase = alloc.AllocateBlock(2);
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.I2D, argBase, startI, 0));
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.I2D, (ushort)(argBase + 1), lenI, 0));
            module.Instructions.Add(new Instruction(Opcode.STRSLICE, destReg, strReg, argBase));
            alloc.ReleaseTo(savedTop);
        }

        private static void EmitStringEndsWith(
            ResolvedStringEndsWithExpr ew,
            ushort destReg,
            RegisterAllocator alloc,
            ErabModule module,
            uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort strReg = EmitExprToReg(ew.Target, alloc, module, codeOffset);
            ushort sufReg = EmitExprToReg(ew.Suffix, alloc, module, codeOffset);

            ushort sLenD = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.STRLEN, sLenD, strReg));
            ushort sufLenD = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.STRLEN, sufLenD, sufReg));
            ushort okLen = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CMPGE, okLen, sLenD, sufLenD));

            ushort resReg = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.LOADB, resReg, 0));
            int jmpEnd = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, okLen, module);

            ushort argBase = alloc.AllocateBlock(2);
            module.Instructions.Add(new Instruction(Opcode.SUB, argBase, sLenD, sufLenD));
            module.Instructions.Add(new Instruction(Opcode.MOVE, (ushort)(argBase + 1), sufLenD));
            ushort sliceReg = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.STRSLICE, sliceReg, strReg, argBase));
            module.Instructions.Add(new Instruction(Opcode.CMPEQ, resReg, sliceReg, sufReg));

            PatchJump(module.Instructions, jmpEnd, (uint)module.Instructions.Count - codeOffset);
            if (destReg != resReg)
            {
                module.Instructions.Add(new Instruction(Opcode.MOVE, destReg, resReg));
            }
            alloc.ReleaseTo(savedTop);
        }

        private static void EmitListInsert(
            ResolvedListInsertExpr li,
            RegisterAllocator alloc,
            ErabModule module,
            uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort listReg = EmitExprToReg(li.Target, alloc, module, codeOffset);
            ushort idxReg = EmitExprToReg(li.Index, alloc, module, codeOffset);
            ushort valReg = EmitExprToReg(li.Value, alloc, module, codeOffset);
            byte elemKind = (byte)MapValueKind(li.ElementType);

            ushort lenD = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.LISTLEN, lenD, listReg));
            ushort lenI = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.D2I, lenI, lenD, 0));

            ushort zeroI = alloc.AllocateTemp();
            EmitLoadInt32(zeroI, 0, module);
            ushort oneI = alloc.AllocateTemp();
            EmitLoadInt32(oneI, 1, module);

            ushort geZero = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CMPGE_I, geZero, idxReg, zeroI));
            int jmpOob1 = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, geZero, module);

            ushort leLen = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CMPLE_I, leLen, idxReg, lenI));
            int jmpOob2 = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, leLen, module);

            // Grow list by 1 slot
            module.Instructions.Add(new Instruction(Opcode.LISTADD, elemKind, listReg, valReg, 0));

            // Shift elements right from lenI down to idxReg + 1
            ushort iReg = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.MOVE, iReg, lenI));
            uint loopCondIp = (uint)module.Instructions.Count - codeOffset;
            ushort loopCond = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CMPGT_I, loopCond, iReg, idxReg));
            int jmpLoopExit = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, loopCond, module);

            ushort prevI = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.SUBI, prevI, iReg, oneI));
            ushort prevD = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.I2D, prevD, prevI, 0));
            ushort elemTmp = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.LISTGET, elemKind, elemTmp, listReg, prevD));
            ushort iD = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.I2D, iD, iReg, 0));
            module.Instructions.Add(new Instruction(Opcode.LISTSET, elemKind, listReg, iD, elemTmp));
            module.Instructions.Add(new Instruction(Opcode.MOVE, iReg, prevI));
            int jmpBack = EmitJumpPlaceholder(Opcode.JMP, 0, module);
            PatchJump(module.Instructions, jmpBack, loopCondIp);

            PatchJump(module.Instructions, jmpLoopExit, (uint)module.Instructions.Count - codeOffset);
            ushort idxD = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.I2D, idxD, idxReg, 0));
            module.Instructions.Add(new Instruction(Opcode.LISTSET, elemKind, listReg, idxD, valReg));
            int jmpDone = EmitJumpPlaceholder(Opcode.JMP, 0, module);

            // Out-of-bounds trap path
            uint oobIp = (uint)module.Instructions.Count - codeOffset;
            PatchJump(module.Instructions, jmpOob1, oobIp);
            PatchJump(module.Instructions, jmpOob2, oobIp);
            ushort oobD = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.I2D, oobD, idxReg, 0));
            module.Instructions.Add(new Instruction(Opcode.LISTSET, elemKind, listReg, oobD, valReg));

            PatchJump(module.Instructions, jmpDone, (uint)module.Instructions.Count - codeOffset);
            alloc.ReleaseTo(savedTop);
        }

        private static void EmitListIndexOf(
            ResolvedListIndexOfExpr io,
            ushort destReg,
            RegisterAllocator alloc,
            ErabModule module,
            uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort listReg = EmitExprToReg(io.Target, alloc, module, codeOffset);
            ushort itemReg = EmitExprToReg(io.Item, alloc, module, codeOffset);
            byte elemKind = (byte)MapValueKind(io.ElementType);

            ushort lenD = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.LISTLEN, lenD, listReg));
            ushort lenI = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.D2I, lenI, lenD, 0));

            ushort iReg = alloc.AllocateTemp();
            EmitLoadInt32(iReg, 0, module);
            ushort oneI = alloc.AllocateTemp();
            EmitLoadInt32(oneI, 1, module);
            ushort resReg = alloc.AllocateTemp();
            EmitLoadInt32(resReg, -1, module);

            uint loopCondIp = (uint)module.Instructions.Count - codeOffset;
            ushort loopCond = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CMPLT_I, loopCond, iReg, lenI));
            int jmpExit = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, loopCond, module);

            ushort iD = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.CONV, (byte)ConvKind.I2D, iD, iReg, 0));
            ushort curElem = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.LISTGET, elemKind, curElem, listReg, iD));

            Opcode eqOp = MapBinaryOpcode(BinaryOp.Eq, io.ElementType, io.Span);
            ushort isEq = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(eqOp, isEq, curElem, itemReg));
            int jmpNotEq = EmitJumpPlaceholder(Opcode.JMP_IF_FALSE, isEq, module);

            module.Instructions.Add(new Instruction(Opcode.MOVE, resReg, iReg));
            int jmpFound = EmitJumpPlaceholder(Opcode.JMP, 0, module);

            PatchJump(module.Instructions, jmpNotEq, (uint)module.Instructions.Count - codeOffset);
            module.Instructions.Add(new Instruction(Opcode.ADDI, iReg, iReg, oneI));
            int jmpBack = EmitJumpPlaceholder(Opcode.JMP, 0, module);
            PatchJump(module.Instructions, jmpBack, loopCondIp);

            uint exitIp = (uint)module.Instructions.Count - codeOffset;
            PatchJump(module.Instructions, jmpExit, exitIp);
            PatchJump(module.Instructions, jmpFound, exitIp);

            if (destReg != resReg)
            {
                module.Instructions.Add(new Instruction(Opcode.MOVE, destReg, resReg));
            }
            alloc.ReleaseTo(savedTop);
        }

        private static Opcode MapBinaryOpcode(BinaryOp op, EraType operandType, SourceSpan span)
        {
            EraTypeKind kind = operandType != null ? operandType.Kind : EraTypeKind.Double;
            if (kind == EraTypeKind.Int32 ||
                kind == EraTypeKind.Byte ||
                kind == EraTypeKind.Short ||
                kind == EraTypeKind.Char)
            {
                switch (op)
                {
                    case BinaryOp.Add: return Opcode.ADDI;
                    case BinaryOp.Sub: return Opcode.SUBI;
                    case BinaryOp.Mul: return Opcode.MULI;
                    case BinaryOp.Div: return Opcode.DIVI;
                    case BinaryOp.Mod: return Opcode.MODI;
                    case BinaryOp.Eq: return Opcode.CMPEQ_I;
                    case BinaryOp.Ne: return Opcode.CMPNE_I;
                    case BinaryOp.Lt: return Opcode.CMPLT_I;
                    case BinaryOp.Le: return Opcode.CMPLE_I;
                    case BinaryOp.Gt: return Opcode.CMPGT_I;
                    case BinaryOp.Ge: return Opcode.CMPGE_I;
                }
            }
            else if (kind == EraTypeKind.Int64)
            {
                switch (op)
                {
                    case BinaryOp.Add: return Opcode.ADDL;
                    case BinaryOp.Sub: return Opcode.SUBL;
                    case BinaryOp.Mul: return Opcode.MULL;
                    case BinaryOp.Div: return Opcode.DIVL;
                    case BinaryOp.Mod: return Opcode.MODL;
                    case BinaryOp.Eq: return Opcode.CMPEQ_L;
                    case BinaryOp.Ne: return Opcode.CMPNE_L;
                    case BinaryOp.Lt: return Opcode.CMPLT_L;
                    case BinaryOp.Le: return Opcode.CMPLE_L;
                    case BinaryOp.Gt: return Opcode.CMPGT_L;
                    case BinaryOp.Ge: return Opcode.CMPGE_L;
                }
            }
            else if (kind == EraTypeKind.Float32)
            {
                switch (op)
                {
                    case BinaryOp.Add: return Opcode.ADDF;
                    case BinaryOp.Sub: return Opcode.SUBF;
                    case BinaryOp.Mul: return Opcode.MULF;
                    case BinaryOp.Div: return Opcode.DIVF;
                    case BinaryOp.Mod: return Opcode.MODF;
                    case BinaryOp.Eq: return Opcode.CMPEQ_F;
                    case BinaryOp.Ne: return Opcode.CMPNE_F;
                    case BinaryOp.Lt: return Opcode.CMPLT_F;
                    case BinaryOp.Le: return Opcode.CMPLE_F;
                    case BinaryOp.Gt: return Opcode.CMPGT_F;
                    case BinaryOp.Ge: return Opcode.CMPGE_F;
                }
            }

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

        private static void EmitListLiteral(
            ResolvedListLiteralExpr ll,
            ushort destReg,
            RegisterAllocator alloc,
            ErabModule module,
            uint codeOffset)
        {
            byte elemKind = (byte)MapValueKind(ll.ElementType);
            if (ll.Elements.Count == 0)
            {
                module.Instructions.Add(new Instruction(Opcode.NEWLIST, elemKind, destReg, 0, 0));
                return;
            }

            int savedTop = alloc.CurrentTempTop;
            ushort listReg = alloc.AllocateTemp();
            module.Instructions.Add(new Instruction(Opcode.NEWLIST, elemKind, listReg, 0, 0));
            for (int i = 0; i < ll.Elements.Count; i++)
            {
                int elemSaved = alloc.CurrentTempTop;
                ushort itemReg = EmitExprToReg(ll.Elements[i], alloc, module, codeOffset);
                module.Instructions.Add(new Instruction(Opcode.LISTADD, elemKind, listReg, itemReg, 0));
                alloc.ReleaseTo(elemSaved);
            }
            if (destReg != listReg)
            {
                module.Instructions.Add(new Instruction(Opcode.MOVE, destReg, listReg));
            }
            alloc.ReleaseTo(savedTop);
        }

        private static void EmitListSet(ResolvedListSetExpr listSet, RegisterAllocator alloc, ErabModule module, uint codeOffset)
        {
            int savedTop = alloc.CurrentTempTop;
            ushort listReg = EmitExprToReg(listSet.Target, alloc, module, codeOffset);
            ushort idxReg = EmitExprAsDoubleReg(listSet.Index, alloc, module, codeOffset);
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
                case EraTypeKind.Byte:
                case EraTypeKind.Short:
                case EraTypeKind.Char:
                case EraTypeKind.Int32: return ReturnKind.Int32;
                case EraTypeKind.Int64: return ReturnKind.Int64;
                case EraTypeKind.Float32: return ReturnKind.Float32;
                case EraTypeKind.Double: return ReturnKind.Number;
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
                case EraTypeKind.Byte:
                case EraTypeKind.Short:
                case EraTypeKind.Char:
                case EraTypeKind.Int32: return ErabValueKind.Int32;
                case EraTypeKind.Int64: return ErabValueKind.Int64;
                case EraTypeKind.Float32: return ErabValueKind.Float32;
                case EraTypeKind.Double: return ErabValueKind.Number;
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

        private static ushort InternInt64Checked(ErabModule module, long value, SourceSpan span)
        {
            try
            {
                return module.InternInt64(value);
            }
            catch (InvalidOperationException ex)
            {
                throw new SemanticException(ex.Message, span);
            }
        }

        private static ushort InternFloat32Checked(ErabModule module, float value, SourceSpan span)
        {
            try
            {
                return module.InternFloat32(value);
            }
            catch (InvalidOperationException ex)
            {
                throw new SemanticException(ex.Message, span);
            }
        }
    }
}
