using System;
using System.Collections.Generic;
using System.Globalization;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;

namespace Era.M1.Compiler.Sema
{
    public static class GuardianAnalyzer
    {
        public const string CodeUnreachableCode = "unreachable-code";
        public const string CodeInfiniteLoop = "infinite-loop";
        public const string CodeUnusedVariable = "unused-variable";
        public const string CodeDivisionByZero = "division-by-zero";
        public const string CodeNegativeListIndex = "negative-list-index";

        private sealed class LocalDeclInfo
        {
            public readonly int Slot;
            public readonly string Name;
            public readonly SourceSpan Span;

            public LocalDeclInfo(int slot, string name, SourceSpan span)
            {
                Slot = slot;
                Name = name;
                Span = span;
            }
        }

        private sealed class IndexedDiagnostic
        {
            public readonly int Order;
            public readonly Diagnostic Diagnostic;

            public IndexedDiagnostic(int order, Diagnostic diagnostic)
            {
                Order = order;
                Diagnostic = diagnostic;
            }
        }

        public static Diagnostic CreateUnreachableWarning(SourceSpan span, string terminatorKind)
        {
            string message;
            if (!string.IsNullOrEmpty(terminatorKind))
            {
                message = string.Format(
                    CultureInfo.InvariantCulture,
                    "This code can never run because it comes after '{0}'.",
                    terminatorKind);
            }
            else
            {
                message = "This code can never run because every path before it already exits this block.";
            }

            return new Diagnostic(
                "guardian",
                DiagnosticSeverity.Warning,
                message,
                span,
                "Remove the unreachable code, or move it before the exit statement if it was meant to run.",
                CodeUnreachableCode);
        }

        public static List<Diagnostic> Analyze(ResolvedProgram program, List<Diagnostic> initialDiagnostics)
        {
            var raw = new List<Diagnostic>();
            if (initialDiagnostics != null)
            {
                for (int i = 0; i < initialDiagnostics.Count; i++)
                {
                    if (initialDiagnostics[i] != null)
                    {
                        raw.Add(initialDiagnostics[i]);
                    }
                }
            }

            if (program != null && program.Functions != null)
            {
                for (int i = 0; i < program.Functions.Count; i++)
                {
                    ResolvedFunction fn = program.Functions[i];
                    if (fn == null || IsSyntheticHelperFunction(fn))
                    {
                        continue;
                    }
                    AnalyzeFunction(fn, raw);
                }
            }

            return DeduplicateAndSort(raw);
        }

        private static bool IsSyntheticHelperFunction(ResolvedFunction fn)
        {
            if (string.IsNullOrEmpty(fn.Name))
            {
                return false;
            }
            return fn.Name.StartsWith("__builtin_", StringComparison.Ordinal)
                || fn.Name.StartsWith("__fnref_", StringComparison.Ordinal);
        }

        private static void AnalyzeFunction(ResolvedFunction fn, List<Diagnostic> findings)
        {
            var declaredLocals = new List<LocalDeclInfo>();
            var declaredSlots = new HashSet<int>();
            var readSlots = new HashSet<int>();

            VisitBlock(fn.Body, fn.Arity, true, declaredLocals, declaredSlots, readSlots, findings);

            for (int i = 0; i < declaredLocals.Count; i++)
            {
                LocalDeclInfo decl = declaredLocals[i];
                if (!readSlots.Contains(decl.Slot))
                {
                    findings.Add(new Diagnostic(
                        "guardian",
                        DiagnosticSeverity.Warning,
                        string.Format(CultureInfo.InvariantCulture, "Local variable '{0}' is never read.", decl.Name),
                        decl.Span,
                        string.Format(CultureInfo.InvariantCulture, "Remove '{0}' if it is not needed, or use it before leaving this block.", decl.Name),
                        CodeUnusedVariable));
                }
            }
        }

        private static void VisitBlock(
            List<ResolvedStmt> statements,
            int arity,
            bool reachable,
            List<LocalDeclInfo> declaredLocals,
            HashSet<int> declaredSlots,
            HashSet<int> readSlots,
            List<Diagnostic> findings)
        {
            if (statements == null)
            {
                return;
            }
            for (int i = 0; i < statements.Count; i++)
            {
                VisitStmt(statements[i], arity, reachable, declaredLocals, declaredSlots, readSlots, findings);
            }
        }

        private static void VisitStmt(
            ResolvedStmt stmt,
            int arity,
            bool reachable,
            List<LocalDeclInfo> declaredLocals,
            HashSet<int> declaredSlots,
            HashSet<int> readSlots,
            List<Diagnostic> findings)
        {
            if (stmt == null)
            {
                return;
            }

            if (stmt is ResolvedReturnStmt)
            {
                VisitExpr(((ResolvedReturnStmt)stmt).Value, reachable, readSlots, findings);
                return;
            }

            if (stmt is ResolvedPrintStmt)
            {
                VisitExpr(((ResolvedPrintStmt)stmt).Expr, reachable, readSlots, findings);
                return;
            }

            if (stmt is ResolvedAssignStmt)
            {
                var assign = (ResolvedAssignStmt)stmt;
                VisitExpr(assign.Value, reachable, readSlots, findings);
                if (assign.TargetSlot >= arity &&
                    !IsIgnoredLocalName(assign.Name) &&
                    declaredSlots.Add(assign.TargetSlot))
                {
                    declaredLocals.Add(new LocalDeclInfo(assign.TargetSlot, assign.Name, assign.Span));
                }
                return;
            }

            if (stmt is ResolvedExprStmt)
            {
                VisitExpr(((ResolvedExprStmt)stmt).Expr, reachable, readSlots, findings);
                return;
            }

            if (stmt is ResolvedSetFieldStmt)
            {
                var sf = (ResolvedSetFieldStmt)stmt;
                VisitExpr(sf.TargetObject, reachable, readSlots, findings);
                VisitExpr(sf.Value, reachable, readSlots, findings);
                return;
            }

            if (stmt is ResolvedThrowStmt)
            {
                VisitExpr(((ResolvedThrowStmt)stmt).Value, reachable, readSlots, findings);
                return;
            }

            if (stmt is ResolvedIfStmt)
            {
                var ifs = (ResolvedIfStmt)stmt;
                VisitExpr(ifs.Condition, reachable, readSlots, findings);
                bool thenReachable = reachable && !IsLiteralBool(ifs.Condition, false);
                bool elseReachable = reachable && !IsLiteralBool(ifs.Condition, true);
                VisitBlock(ifs.ThenBody, arity, thenReachable, declaredLocals, declaredSlots, readSlots, findings);
                VisitBlock(ifs.ElseBody, arity, elseReachable, declaredLocals, declaredSlots, readSlots, findings);
                return;
            }

            if (stmt is ResolvedLoopStmt)
            {
                var ls = (ResolvedLoopStmt)stmt;
                VisitStmt(ls.Init, arity, reachable, declaredLocals, declaredSlots, readSlots, findings);
                VisitExpr(ls.Condition, reachable, readSlots, findings);

                if (reachable &&
                    IsLiteralBool(ls.Condition, true) &&
                    !BlockHasLoopExit(ls.Body, false))
                {
                    findings.Add(new Diagnostic(
                        "guardian",
                        DiagnosticSeverity.Warning,
                        "This loop can never end because its condition is always 'true' and its body has no 'break', 'return', or 'throw'.",
                        ls.Span,
                        "Add a 'break', 'return', or 'throw' inside the loop, or replace 'true' with a condition that can become false.",
                        CodeInfiniteLoop));
                }

                bool bodyReachable = reachable && !IsLiteralBool(ls.Condition, false);
                VisitBlock(ls.Body, arity, bodyReachable, declaredLocals, declaredSlots, readSlots, findings);
                VisitStmt(ls.Update, arity, bodyReachable, declaredLocals, declaredSlots, readSlots, findings);
                return;
            }

            if (stmt is ResolvedTryStmt)
            {
                var ts = (ResolvedTryStmt)stmt;
                VisitBlock(ts.TryBody, arity, reachable, declaredLocals, declaredSlots, readSlots, findings);
                if (ts.Catches != null)
                {
                    for (int c = 0; c < ts.Catches.Count; c++)
                    {
                        VisitBlock(ts.Catches[c].Body, arity, reachable, declaredLocals, declaredSlots, readSlots, findings);
                    }
                }
                VisitBlock(ts.FinallyBody, arity, reachable, declaredLocals, declaredSlots, readSlots, findings);
                return;
            }
        }

        private static void VisitExpr(
            ResolvedExpr expr,
            bool reachable,
            HashSet<int> readSlots,
            List<Diagnostic> findings)
        {
            if (expr == null)
            {
                return;
            }

            if (expr is ResolvedVarExpr)
            {
                readSlots.Add(((ResolvedVarExpr)expr).Slot);
                return;
            }

            if (expr is ResolvedBinaryExpr)
            {
                var bin = (ResolvedBinaryExpr)expr;
                VisitExpr(bin.Left, reachable, readSlots, findings);

                bool rightReachable = reachable;
                if (bin.Op == BinaryOp.And && IsLiteralBool(bin.Left, false))
                {
                    rightReachable = false;
                }
                else if (bin.Op == BinaryOp.Or && IsLiteralBool(bin.Left, true))
                {
                    rightReachable = false;
                }

                VisitExpr(bin.Right, rightReachable, readSlots, findings);

                if (reachable && (bin.Op == BinaryOp.Div || bin.Op == BinaryOp.Mod) && IsZeroLiteral(bin.Right))
                {
                    SourceSpan errSpan = bin.Right.Span.Line > 0 ? bin.Right.Span : bin.Span;
                    if (bin.Op == BinaryOp.Div)
                    {
                        findings.Add(new Diagnostic(
                            "guardian",
                            DiagnosticSeverity.Error,
                            "Division by zero is not allowed because the divisor is always 0.",
                            errSpan,
                            "Use a non-zero divisor, or check that the value is not 0 before dividing.",
                            CodeDivisionByZero));
                    }
                    else
                    {
                        findings.Add(new Diagnostic(
                            "guardian",
                            DiagnosticSeverity.Error,
                            "Modulo by zero is not allowed because the divisor is always 0.",
                            errSpan,
                            "Use a non-zero divisor with '%', or check that the value is not 0 first.",
                            CodeDivisionByZero));
                    }
                }
                return;
            }

            if (expr is ResolvedListGetExpr)
            {
                var lg = (ResolvedListGetExpr)expr;
                VisitExpr(lg.Target, reachable, readSlots, findings);
                VisitExpr(lg.Index, reachable, readSlots, findings);

                long literalIndex;
                if (reachable && TryGetLiteralInt64(lg.Index, out literalIndex) && literalIndex < 0)
                {
                    var targetVar = lg.Target as ResolvedVarExpr;
                    string message = targetVar != null
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            "List index {0} on '{1}' is negative and will always be out of range.",
                            literalIndex,
                            targetVar.Name)
                        : string.Format(
                            CultureInfo.InvariantCulture,
                            "List index {0} is negative and will always be out of range.",
                            literalIndex);

                    findings.Add(new Diagnostic(
                        "guardian",
                        DiagnosticSeverity.Error,
                        message,
                        lg.Span,
                        "Positions in a list start at 0. Use an index of 0 or greater.",
                        CodeNegativeListIndex));
                }
                return;
            }

            if (expr is ResolvedUnaryExpr)
            {
                VisitExpr(((ResolvedUnaryExpr)expr).Operand, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedRetagExpr)
            {
                VisitExpr(((ResolvedRetagExpr)expr).Operand, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedConvertExpr)
            {
                VisitExpr(((ResolvedConvertExpr)expr).Operand, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedTernaryExpr)
            {
                var tern = (ResolvedTernaryExpr)expr;
                VisitExpr(tern.Condition, reachable, readSlots, findings);
                VisitExpr(tern.ThenExpr, reachable && !IsLiteralBool(tern.Condition, false), readSlots, findings);
                VisitExpr(tern.ElseExpr, reachable && !IsLiteralBool(tern.Condition, true), readSlots, findings);
                return;
            }

            if (expr is ResolvedCallExpr)
            {
                VisitExprList(((ResolvedCallExpr)expr).Arguments, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedSyscallExpr)
            {
                VisitExprList(((ResolvedSyscallExpr)expr).Arguments, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedLambdaExpr)
            {
                VisitExprList(((ResolvedLambdaExpr)expr).Captures, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedInvokeExpr)
            {
                var inv = (ResolvedInvokeExpr)expr;
                VisitExpr(inv.Target, reachable, readSlots, findings);
                VisitExprList(inv.Arguments, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedListLiteralExpr)
            {
                VisitExprList(((ResolvedListLiteralExpr)expr).Elements, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedTypeCheckExpr)
            {
                VisitExpr(((ResolvedTypeCheckExpr)expr).Target, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedNewObjectExpr)
            {
                VisitExprList(((ResolvedNewObjectExpr)expr).Arguments, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedGetFieldExpr)
            {
                VisitExpr(((ResolvedGetFieldExpr)expr).TargetObject, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedStringLenExpr)
            {
                VisitExpr(((ResolvedStringLenExpr)expr).Target, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedStringByteAtExpr)
            {
                var sba = (ResolvedStringByteAtExpr)expr;
                VisitExpr(sba.Target, reachable, readSlots, findings);
                VisitExpr(sba.Index, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedStringSliceExpr)
            {
                var ss = (ResolvedStringSliceExpr)expr;
                VisitExpr(ss.Target, reachable, readSlots, findings);
                VisitExpr(ss.Start, reachable, readSlots, findings);
                VisitExpr(ss.Length, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedStringSubstringExpr)
            {
                var sub = (ResolvedStringSubstringExpr)expr;
                VisitExpr(sub.Target, reachable, readSlots, findings);
                VisitExpr(sub.Start, reachable, readSlots, findings);
                VisitExpr(sub.End, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedStringEndsWithExpr)
            {
                var ew = (ResolvedStringEndsWithExpr)expr;
                VisitExpr(ew.Target, reachable, readSlots, findings);
                VisitExpr(ew.Suffix, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedListLenExpr)
            {
                VisitExpr(((ResolvedListLenExpr)expr).Target, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedListAddExpr)
            {
                var la = (ResolvedListAddExpr)expr;
                VisitExpr(la.Target, reachable, readSlots, findings);
                VisitExpr(la.Item, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedListSetExpr)
            {
                var ls = (ResolvedListSetExpr)expr;
                VisitExpr(ls.Target, reachable, readSlots, findings);
                VisitExpr(ls.Index, reachable, readSlots, findings);
                VisitExpr(ls.Value, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedListInsertExpr)
            {
                var li = (ResolvedListInsertExpr)expr;
                VisitExpr(li.Target, reachable, readSlots, findings);
                VisitExpr(li.Index, reachable, readSlots, findings);
                VisitExpr(li.Value, reachable, readSlots, findings);
                return;
            }

            if (expr is ResolvedListIndexOfExpr)
            {
                var lio = (ResolvedListIndexOfExpr)expr;
                VisitExpr(lio.Target, reachable, readSlots, findings);
                VisitExpr(lio.Item, reachable, readSlots, findings);
                return;
            }
        }

        private static void VisitExprList(
            List<ResolvedExpr> exprs,
            bool reachable,
            HashSet<int> readSlots,
            List<Diagnostic> findings)
        {
            if (exprs == null)
            {
                return;
            }
            for (int i = 0; i < exprs.Count; i++)
            {
                VisitExpr(exprs[i], reachable, readSlots, findings);
            }
        }

        private static bool BlockHasLoopExit(List<ResolvedStmt> statements, bool insideNestedLoop)
        {
            if (statements == null)
            {
                return false;
            }

            for (int i = 0; i < statements.Count; i++)
            {
                ResolvedStmt stmt = statements[i];
                if (stmt == null)
                {
                    continue;
                }
                if (stmt is ResolvedReturnStmt || stmt is ResolvedThrowStmt)
                {
                    return true;
                }
                if (stmt is ResolvedBreakStmt)
                {
                    if (!insideNestedLoop)
                    {
                        return true;
                    }
                    continue;
                }
                if (stmt is ResolvedIfStmt)
                {
                    var ifs = (ResolvedIfStmt)stmt;
                    if (!IsLiteralBool(ifs.Condition, false) && BlockHasLoopExit(ifs.ThenBody, insideNestedLoop))
                    {
                        return true;
                    }
                    if (!IsLiteralBool(ifs.Condition, true) && BlockHasLoopExit(ifs.ElseBody, insideNestedLoop))
                    {
                        return true;
                    }
                    continue;
                }
                if (stmt is ResolvedLoopStmt)
                {
                    var ls = (ResolvedLoopStmt)stmt;
                    if (!IsLiteralBool(ls.Condition, false) && BlockHasLoopExit(ls.Body, true))
                    {
                        return true;
                    }
                    continue;
                }
                if (stmt is ResolvedTryStmt)
                {
                    var ts = (ResolvedTryStmt)stmt;
                    if (BlockHasLoopExit(ts.TryBody, insideNestedLoop))
                    {
                        return true;
                    }
                    if (ts.Catches != null)
                    {
                        for (int c = 0; c < ts.Catches.Count; c++)
                        {
                            if (BlockHasLoopExit(ts.Catches[c].Body, insideNestedLoop))
                            {
                                return true;
                            }
                        }
                    }
                    if (BlockHasLoopExit(ts.FinallyBody, insideNestedLoop))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsLiteralBool(ResolvedExpr expr, bool expected)
        {
            var b = expr as ResolvedBoolExpr;
            return b != null && b.Value == expected;
        }

        private static bool IsZeroLiteral(ResolvedExpr expr)
        {
            if (expr == null)
            {
                return false;
            }
            if (expr is ResolvedConvertExpr)
            {
                return IsZeroLiteral(((ResolvedConvertExpr)expr).Operand);
            }
            if (expr is ResolvedRetagExpr)
            {
                return IsZeroLiteral(((ResolvedRetagExpr)expr).Operand);
            }
            if (expr is ResolvedUnaryExpr)
            {
                var un = (ResolvedUnaryExpr)expr;
                if (un.Op == UnaryOp.Plus || un.Op == UnaryOp.Minus)
                {
                    return IsZeroLiteral(un.Operand);
                }
                return false;
            }
            if (expr is ResolvedInt32Expr) return ((ResolvedInt32Expr)expr).Value == 0;
            if (expr is ResolvedInt64Expr) return ((ResolvedInt64Expr)expr).Value == 0L;
            if (expr is ResolvedFloat32Expr) return ((ResolvedFloat32Expr)expr).Value == 0.0f;
            if (expr is ResolvedNumberExpr) return ((ResolvedNumberExpr)expr).Value == 0.0;
            if (expr is ResolvedByteExpr) return ((ResolvedByteExpr)expr).Value == 0;
            if (expr is ResolvedShortExpr) return ((ResolvedShortExpr)expr).Value == 0;
            if (expr is ResolvedCharExpr) return ((ResolvedCharExpr)expr).Value == '\0';
            return false;
        }

        private static bool TryGetLiteralInt64(ResolvedExpr expr, out long value)
        {
            value = 0L;
            if (expr == null)
            {
                return false;
            }
            if (expr is ResolvedRetagExpr)
            {
                return TryGetLiteralInt64(((ResolvedRetagExpr)expr).Operand, out value);
            }
            if (expr is ResolvedUnaryExpr)
            {
                var un = (ResolvedUnaryExpr)expr;
                long inner;
                if (un.Op == UnaryOp.Plus && TryGetLiteralInt64(un.Operand, out inner))
                {
                    value = inner;
                    return true;
                }
                if (un.Op == UnaryOp.Minus && TryGetLiteralInt64(un.Operand, out inner))
                {
                    value = unchecked(-inner);
                    return true;
                }
                return false;
            }
            if (expr is ResolvedInt32Expr) { value = ((ResolvedInt32Expr)expr).Value; return true; }
            if (expr is ResolvedInt64Expr) { value = ((ResolvedInt64Expr)expr).Value; return true; }
            if (expr is ResolvedByteExpr) { value = ((ResolvedByteExpr)expr).Value; return true; }
            if (expr is ResolvedShortExpr) { value = ((ResolvedShortExpr)expr).Value; return true; }
            if (expr is ResolvedCharExpr) { value = ((ResolvedCharExpr)expr).Value; return true; }
            return false;
        }

        private static bool IsIgnoredLocalName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return true;
            }
            if (name[0] == '$')
            {
                return true;
            }
            if (name.StartsWith("__", StringComparison.Ordinal))
            {
                return true;
            }
            if (string.Equals(name, "this", StringComparison.Ordinal) ||
                string.Equals(name, "_", StringComparison.Ordinal))
            {
                return true;
            }
            return false;
        }

        private static List<Diagnostic> DeduplicateAndSort(List<Diagnostic> raw)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var indexed = new List<IndexedDiagnostic>(raw.Count);
            for (int i = 0; i < raw.Count; i++)
            {
                Diagnostic d = raw[i];
                string key = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}|{1}|{2}|{3}|{4}|{5}",
                    (int)d.Severity,
                    d.Code ?? string.Empty,
                    d.Span.File ?? string.Empty,
                    d.Span.Line,
                    d.Span.Column,
                    d.Message ?? string.Empty);
                if (seen.Add(key))
                {
                    indexed.Add(new IndexedDiagnostic(i, d));
                }
            }

            indexed.Sort(CompareIndexedDiagnostics);

            var result = new List<Diagnostic>(indexed.Count);
            for (int i = 0; i < indexed.Count; i++)
            {
                result.Add(indexed[i].Diagnostic);
            }
            return result;
        }

        private static int CompareIndexedDiagnostics(IndexedDiagnostic a, IndexedDiagnostic b)
        {
            int fileCmp = string.CompareOrdinal(a.Diagnostic.Span.File ?? string.Empty, b.Diagnostic.Span.File ?? string.Empty);
            if (fileCmp != 0) return fileCmp;

            int lineCmp = a.Diagnostic.Span.Line.CompareTo(b.Diagnostic.Span.Line);
            if (lineCmp != 0) return lineCmp;

            int colCmp = a.Diagnostic.Span.Column.CompareTo(b.Diagnostic.Span.Column);
            if (colCmp != 0) return colCmp;

            return a.Order.CompareTo(b.Order);
        }
    }
}
