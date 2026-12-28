using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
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
        public const string CodePossiblyNull = "possibly-null";
        public const string CodePossibleDivisionByZero = "possible-division-by-zero";
        public const string CodePossibleListOutOfRange = "possible-list-out-of-range";

        private sealed class FlowFacts
        {
            public readonly HashSet<int> PossiblyNullSlots = new HashSet<int>();
            public readonly HashSet<int> PossiblyZeroSlots = new HashSet<int>();
            public readonly Dictionary<int, int> KnownListLengths = new Dictionary<int, int>();

            public FlowFacts Clone()
            {
                var copy = new FlowFacts();
                foreach (int s in PossiblyNullSlots) copy.PossiblyNullSlots.Add(s);
                foreach (int s in PossiblyZeroSlots) copy.PossiblyZeroSlots.Add(s);
                foreach (KeyValuePair<int, int> kv in KnownListLengths) copy.KnownListLengths[kv.Key] = kv.Value;
                return copy;
            }

            public void MergeFrom(FlowFacts other)
            {
                foreach (int s in other.PossiblyNullSlots) PossiblyNullSlots.Add(s);
                foreach (int s in other.PossiblyZeroSlots) PossiblyZeroSlots.Add(s);
                var toRemove = new List<int>();
                foreach (KeyValuePair<int, int> kv in KnownListLengths)
                {
                    int otherLen;
                    if (!other.KnownListLengths.TryGetValue(kv.Key, out otherLen) || otherLen != kv.Value)
                    {
                        toRemove.Add(kv.Key);
                    }
                }
                for (int i = 0; i < toRemove.Count; i++) KnownListLengths.Remove(toRemove[i]);
            }

            public void ClearSlot(int slot)
            {
                PossiblyNullSlots.Remove(slot);
                PossiblyZeroSlots.Remove(slot);
                KnownListLengths.Remove(slot);
            }
        }

        public static List<Diagnostic> ApplySuppressions(List<Diagnostic> diagnostics, string filePath, string sourceText)
        {
            if (diagnostics == null || diagnostics.Count == 0)
            {
                return diagnostics ?? new List<Diagnostic>();
            }
            string[] primaryLines = string.IsNullOrEmpty(sourceText)
                ? null
                : SplitLines(sourceText);
            var lineCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            var result = new List<Diagnostic>(diagnostics.Count);
            for (int i = 0; i < diagnostics.Count; i++)
            {
                Diagnostic d = diagnostics[i];
                if (d != null &&
                    d.Severity == DiagnosticSeverity.Warning &&
                    !string.IsNullOrEmpty(d.Code))
                {
                    string[] targetLines = ResolveLinesForSpan(d.Span.File, filePath, primaryLines, lineCache);
                    if (targetLines != null && IsSuppressedByComment(targetLines, d.Span.Line, d.Code))
                    {
                        continue;
                    }
                }
                result.Add(d);
            }
            return result;
        }

        private static string[] ResolveLinesForSpan(
            string spanFile,
            string primaryFilePath,
            string[] primaryLines,
            Dictionary<string, string[]> lineCache)
        {
            if (string.IsNullOrEmpty(spanFile) || PathsMatch(spanFile, primaryFilePath))
            {
                return primaryLines;
            }
            string[] cached;
            if (lineCache.TryGetValue(spanFile, out cached))
            {
                return cached;
            }
            string[] loaded = TryReadFileLines(spanFile);
            lineCache[spanFile] = loaded;
            return loaded;
        }

        private static bool PathsMatch(string spanFile, string primaryFilePath)
        {
            if (string.IsNullOrEmpty(spanFile) || string.IsNullOrEmpty(primaryFilePath))
            {
                return string.Equals(spanFile ?? string.Empty, primaryFilePath ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }
            if (string.Equals(spanFile, primaryFilePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string fullSpan = TryGetFullPath(spanFile);
            string fullPrimary = TryGetFullPath(primaryFilePath);
            if (fullSpan != null && fullPrimary != null)
            {
                return string.Equals(fullSpan, fullPrimary, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        private static string TryGetFullPath(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
            catch (PathTooLongException)
            {
                return null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static string[] TryReadFileLines(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }
                string text = File.ReadAllText(path, Encoding.UTF8);
                return SplitLines(text);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
            catch (PathTooLongException)
            {
                return null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static string[] SplitLines(string text)
        {
            return text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
        }

        private static bool IsSuppressedByComment(string[] lines, int oneBasedLine, string code)
        {
            if (oneBasedLine >= 1 && oneBasedLine <= lines.Length && LineSuppressesCode(lines[oneBasedLine - 1], code))
            {
                return true;
            }
            if (oneBasedLine >= 2 && oneBasedLine - 1 <= lines.Length)
            {
                string prev = lines[oneBasedLine - 2].TrimStart();
                if (prev.StartsWith("//", StringComparison.Ordinal) && LineSuppressesCode(prev, code))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool LineSuppressesCode(string line, string code)
        {
            int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
            if (commentIdx < 0)
            {
                return false;
            }
            string comment = line.Substring(commentIdx + 2).Trim();
            const string prefix = "guardian:";
            if (!comment.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            string rest = comment.Substring(prefix.Length).Trim();
            const string ignoreVerb = "ignore";
            if (!rest.StartsWith(ignoreVerb, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            string target = rest.Substring(ignoreVerb.Length).Trim();
            if (target.Length == 0)
            {
                return false;
            }
            int spaceIdx = target.IndexOfAny(new char[] { ' ', '\t', ',' });
            string firstToken = spaceIdx > 0 ? target.Substring(0, spaceIdx).Trim() : target;
            return string.Equals(firstToken, code, StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstToken, "all", StringComparison.OrdinalIgnoreCase);
        }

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

            var facts = new FlowFacts();
            VisitBlock(fn.Body, fn.Arity, true, declaredLocals, declaredSlots, readSlots, facts, findings);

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
            FlowFacts facts,
            List<Diagnostic> findings)
        {
            if (statements == null)
            {
                return;
            }
            for (int i = 0; i < statements.Count; i++)
            {
                VisitStmt(statements[i], arity, reachable, declaredLocals, declaredSlots, readSlots, facts, findings);
            }
        }

        private static void VisitStmt(
            ResolvedStmt stmt,
            int arity,
            bool reachable,
            List<LocalDeclInfo> declaredLocals,
            HashSet<int> declaredSlots,
            HashSet<int> readSlots,
            FlowFacts facts,
            List<Diagnostic> findings)
        {
            if (stmt == null)
            {
                return;
            }

            if (stmt is ResolvedReturnStmt)
            {
                VisitExpr(((ResolvedReturnStmt)stmt).Value, reachable, readSlots, facts, findings);
                return;
            }

            if (stmt is ResolvedPrintStmt)
            {
                VisitExpr(((ResolvedPrintStmt)stmt).Expr, reachable, readSlots, facts, findings);
                return;
            }

            if (stmt is ResolvedAssignStmt)
            {
                var assign = (ResolvedAssignStmt)stmt;
                VisitExpr(assign.Value, reachable, readSlots, facts, findings);
                if (assign.TargetSlot >= arity &&
                    !IsIgnoredLocalName(assign.Name) &&
                    declaredSlots.Add(assign.TargetSlot))
                {
                    declaredLocals.Add(new LocalDeclInfo(assign.TargetSlot, assign.Name, assign.Span));
                }
                if (reachable)
                {
                    facts.ClearSlot(assign.TargetSlot);
                    if (assign.Value is ResolvedNullExpr)
                    {
                        facts.PossiblyNullSlots.Add(assign.TargetSlot);
                    }
                    else if (IsZeroLiteral(assign.Value))
                    {
                        facts.PossiblyZeroSlots.Add(assign.TargetSlot);
                    }
                    else if (assign.Value is ResolvedNewListExpr)
                    {
                        facts.KnownListLengths[assign.TargetSlot] = 0;
                    }
                    else if (assign.Value is ResolvedListLiteralExpr)
                    {
                        var lit = (ResolvedListLiteralExpr)assign.Value;
                        facts.KnownListLengths[assign.TargetSlot] = lit.Elements != null ? lit.Elements.Count : 0;
                    }
                    else if (assign.Value is ResolvedVarExpr)
                    {
                        int srcSlot = ((ResolvedVarExpr)assign.Value).Slot;
                        if (facts.PossiblyNullSlots.Contains(srcSlot)) facts.PossiblyNullSlots.Add(assign.TargetSlot);
                        if (facts.PossiblyZeroSlots.Contains(srcSlot)) facts.PossiblyZeroSlots.Add(assign.TargetSlot);
                        int srcLen;
                        if (facts.KnownListLengths.TryGetValue(srcSlot, out srcLen)) facts.KnownListLengths[assign.TargetSlot] = srcLen;
                    }
                }
                return;
            }

            if (stmt is ResolvedExprStmt)
            {
                VisitExpr(((ResolvedExprStmt)stmt).Expr, reachable, readSlots, facts, findings);
                return;
            }

            if (stmt is ResolvedSetFieldStmt)
            {
                var sf = (ResolvedSetFieldStmt)stmt;
                CheckPossiblyNullTarget(sf.TargetObject, reachable, facts, findings, "set field '" + sf.FieldName + "'");
                VisitExpr(sf.TargetObject, reachable, readSlots, facts, findings);
                VisitExpr(sf.Value, reachable, readSlots, facts, findings);
                return;
            }

            if (stmt is ResolvedThrowStmt)
            {
                VisitExpr(((ResolvedThrowStmt)stmt).Value, reachable, readSlots, facts, findings);
                return;
            }

            if (stmt is ResolvedIfStmt)
            {
                var ifs = (ResolvedIfStmt)stmt;
                VisitExpr(ifs.Condition, reachable, readSlots, facts, findings);
                bool thenReachable = reachable && !IsLiteralBool(ifs.Condition, false);
                bool elseReachable = reachable && !IsLiteralBool(ifs.Condition, true);
                FlowFacts thenFacts = facts.Clone();
                FlowFacts elseFacts = facts.Clone();
                ApplyNullConditionNarrowing(ifs.Condition, thenFacts, elseFacts);
                ApplyZeroConditionNarrowing(ifs.Condition, thenFacts, elseFacts);
                VisitBlock(ifs.ThenBody, arity, thenReachable, declaredLocals, declaredSlots, readSlots, thenFacts, findings);
                VisitBlock(ifs.ElseBody, arity, elseReachable, declaredLocals, declaredSlots, readSlots, elseFacts, findings);
                if (thenReachable && elseReachable)
                {
                    if (!ifs.ThenTerminates && !ifs.ElseTerminates)
                    {
                        thenFacts.MergeFrom(elseFacts);
                        ReplaceFacts(facts, thenFacts);
                    }
                    else if (ifs.ThenTerminates && !ifs.ElseTerminates)
                    {
                        ReplaceFacts(facts, elseFacts);
                    }
                    else if (!ifs.ThenTerminates && ifs.ElseTerminates)
                    {
                        ReplaceFacts(facts, thenFacts);
                    }
                }
                else if (thenReachable && !ifs.ThenTerminates)
                {
                    ReplaceFacts(facts, thenFacts);
                }
                else if (elseReachable && !ifs.ElseTerminates)
                {
                    ReplaceFacts(facts, elseFacts);
                }
                return;
            }

            if (stmt is ResolvedLoopStmt)
            {
                var ls = (ResolvedLoopStmt)stmt;
                VisitStmt(ls.Init, arity, reachable, declaredLocals, declaredSlots, readSlots, facts, findings);
                VisitExpr(ls.Condition, reachable, readSlots, facts, findings);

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

                // Loop body may mutate list lengths or reassign locals across iterations.
                facts.KnownListLengths.Clear();
                bool bodyReachable = reachable && !IsLiteralBool(ls.Condition, false);
                FlowFacts bodyFacts = facts.Clone();
                VisitBlock(ls.Body, arity, bodyReachable, declaredLocals, declaredSlots, readSlots, bodyFacts, findings);
                VisitStmt(ls.Update, arity, bodyReachable, declaredLocals, declaredSlots, readSlots, bodyFacts, findings);
                facts.MergeFrom(bodyFacts);
                return;
            }

            if (stmt is ResolvedTryStmt)
            {
                var ts = (ResolvedTryStmt)stmt;
                VisitBlock(ts.TryBody, arity, reachable, declaredLocals, declaredSlots, readSlots, facts.Clone(), findings);
                if (ts.Catches != null)
                {
                    for (int c = 0; c < ts.Catches.Count; c++)
                    {
                        VisitBlock(ts.Catches[c].Body, arity, reachable, declaredLocals, declaredSlots, readSlots, facts.Clone(), findings);
                    }
                }
                VisitBlock(ts.FinallyBody, arity, reachable, declaredLocals, declaredSlots, readSlots, facts, findings);
                return;
            }
        }

        private static void ReplaceFacts(FlowFacts dest, FlowFacts src)
        {
            dest.PossiblyNullSlots.Clear();
            dest.PossiblyZeroSlots.Clear();
            dest.KnownListLengths.Clear();
            foreach (int s in src.PossiblyNullSlots) dest.PossiblyNullSlots.Add(s);
            foreach (int s in src.PossiblyZeroSlots) dest.PossiblyZeroSlots.Add(s);
            foreach (KeyValuePair<int, int> kv in src.KnownListLengths) dest.KnownListLengths[kv.Key] = kv.Value;
        }

        private static void ApplyNullConditionNarrowing(ResolvedExpr cond, FlowFacts thenFacts, FlowFacts elseFacts)
        {
            var bin = cond as ResolvedBinaryExpr;
            if (bin == null) return;
            ResolvedVarExpr varExpr = null;
            if (bin.Left is ResolvedVarExpr && bin.Right is ResolvedNullExpr) varExpr = (ResolvedVarExpr)bin.Left;
            else if (bin.Right is ResolvedVarExpr && bin.Left is ResolvedNullExpr) varExpr = (ResolvedVarExpr)bin.Right;
            if (varExpr == null) return;

            if (bin.Op == BinaryOp.Ne)
            {
                thenFacts.PossiblyNullSlots.Remove(varExpr.Slot);
            }
            else if (bin.Op == BinaryOp.Eq)
            {
                elseFacts.PossiblyNullSlots.Remove(varExpr.Slot);
            }
        }

        private static void ApplyZeroConditionNarrowing(ResolvedExpr cond, FlowFacts thenFacts, FlowFacts elseFacts)
        {
            var bin = cond as ResolvedBinaryExpr;
            if (bin == null) return;
            ResolvedVarExpr varExpr = null;
            if (bin.Left is ResolvedVarExpr && IsZeroLiteral(bin.Right)) varExpr = (ResolvedVarExpr)bin.Left;
            else if (bin.Right is ResolvedVarExpr && IsZeroLiteral(bin.Left)) varExpr = (ResolvedVarExpr)bin.Right;
            if (varExpr == null) return;

            if (bin.Op == BinaryOp.Ne)
            {
                thenFacts.PossiblyZeroSlots.Remove(varExpr.Slot);
            }
            else if (bin.Op == BinaryOp.Eq)
            {
                elseFacts.PossiblyZeroSlots.Remove(varExpr.Slot);
            }
        }

        private static void CheckPossiblyNullTarget(
            ResolvedExpr target,
            bool reachable,
            FlowFacts facts,
            List<Diagnostic> findings,
            string action)
        {
            if (!reachable || target == null || facts == null) return;
            var v = target as ResolvedVarExpr;
            if (v != null && facts.PossiblyNullSlots.Contains(v.Slot))
            {
                findings.Add(new Diagnostic(
                    "guardian",
                    DiagnosticSeverity.Warning,
                    string.Format(CultureInfo.InvariantCulture, "'{0}' may be null here when trying to {1}.", v.Name, action),
                    v.Span,
                    string.Format(CultureInfo.InvariantCulture, "Check 'if {0} != null' before using it, or give '{0}' a non-null value first.", v.Name),
                    CodePossiblyNull));
            }
        }

        private static void VisitExpr(
            ResolvedExpr expr,
            bool reachable,
            HashSet<int> readSlots,
            FlowFacts facts,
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
                VisitExpr(bin.Left, reachable, readSlots, facts, findings);

                bool rightReachable = reachable;
                if (bin.Op == BinaryOp.And && IsLiteralBool(bin.Left, false))
                {
                    rightReachable = false;
                }
                else if (bin.Op == BinaryOp.Or && IsLiteralBool(bin.Left, true))
                {
                    rightReachable = false;
                }

                VisitExpr(bin.Right, rightReachable, readSlots, facts, findings);

                if (reachable && (bin.Op == BinaryOp.Div || bin.Op == BinaryOp.Mod))
                {
                    if (IsZeroLiteral(bin.Right))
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
                    else if (bin.Right is ResolvedVarExpr && facts.PossiblyZeroSlots.Contains(((ResolvedVarExpr)bin.Right).Slot))
                    {
                        var divVar = (ResolvedVarExpr)bin.Right;
                        findings.Add(new Diagnostic(
                            "guardian",
                            DiagnosticSeverity.Warning,
                            string.Format(CultureInfo.InvariantCulture, "'{0}' may be 0 here during {1}.", divVar.Name, bin.Op == BinaryOp.Div ? "division" : "modulo"),
                            divVar.Span.Line > 0 ? divVar.Span : bin.Span,
                            string.Format(CultureInfo.InvariantCulture, "Check 'if {0} != 0' before this operation.", divVar.Name),
                            CodePossibleDivisionByZero));
                    }
                }
                return;
            }

            if (expr is ResolvedListGetExpr)
            {
                var lg = (ResolvedListGetExpr)expr;
                CheckPossiblyNullTarget(lg.Target, reachable, facts, findings, "read from list");
                VisitExpr(lg.Target, reachable, readSlots, facts, findings);
                VisitExpr(lg.Index, reachable, readSlots, facts, findings);

                long literalIndex;
                if (reachable && TryGetLiteralInt64(lg.Index, out literalIndex))
                {
                    var targetVar = lg.Target as ResolvedVarExpr;
                    if (literalIndex < 0)
                    {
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
                    else if (targetVar != null)
                    {
                        int knownLen;
                        if (facts.KnownListLengths.TryGetValue(targetVar.Slot, out knownLen) && literalIndex >= knownLen)
                        {
                            findings.Add(new Diagnostic(
                                "guardian",
                                DiagnosticSeverity.Warning,
                                string.Format(
                                    CultureInfo.InvariantCulture,
                                    "'{0}' may have fewer than {1} item(s) here (known length: {2}).",
                                    targetVar.Name,
                                    literalIndex + 1,
                                    knownLen),
                                lg.Span,
                                string.Format(
                                    CultureInfo.InvariantCulture,
                                    "Positions in a list start at 0. Check '{0}.size' first, or loop with 'loop each item in {0}'.",
                                    targetVar.Name),
                                CodePossibleListOutOfRange));
                        }
                    }
                }
                return;
            }

            if (expr is ResolvedUnaryExpr)
            {
                VisitExpr(((ResolvedUnaryExpr)expr).Operand, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedRetagExpr)
            {
                VisitExpr(((ResolvedRetagExpr)expr).Operand, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedConvertExpr)
            {
                VisitExpr(((ResolvedConvertExpr)expr).Operand, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedTernaryExpr)
            {
                var tern = (ResolvedTernaryExpr)expr;
                VisitExpr(tern.Condition, reachable, readSlots, facts, findings);
                VisitExpr(tern.ThenExpr, reachable && !IsLiteralBool(tern.Condition, false), readSlots, facts, findings);
                VisitExpr(tern.ElseExpr, reachable && !IsLiteralBool(tern.Condition, true), readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedCallExpr)
            {
                VisitExprList(((ResolvedCallExpr)expr).Arguments, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedSyscallExpr)
            {
                VisitExprList(((ResolvedSyscallExpr)expr).Arguments, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedLambdaExpr)
            {
                VisitExprList(((ResolvedLambdaExpr)expr).Captures, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedInvokeExpr)
            {
                var inv = (ResolvedInvokeExpr)expr;
                VisitExpr(inv.Target, reachable, readSlots, facts, findings);
                VisitExprList(inv.Arguments, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedListLiteralExpr)
            {
                VisitExprList(((ResolvedListLiteralExpr)expr).Elements, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedTypeCheckExpr)
            {
                VisitExpr(((ResolvedTypeCheckExpr)expr).Target, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedNewObjectExpr)
            {
                VisitExprList(((ResolvedNewObjectExpr)expr).Arguments, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedGetFieldExpr)
            {
                var gf = (ResolvedGetFieldExpr)expr;
                CheckPossiblyNullTarget(gf.TargetObject, reachable, facts, findings, "read field '" + gf.FieldName + "'");
                VisitExpr(gf.TargetObject, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedStringLenExpr)
            {
                var sl = (ResolvedStringLenExpr)expr;
                CheckPossiblyNullTarget(sl.Target, reachable, facts, findings, "read '.length'");
                VisitExpr(sl.Target, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedStringByteAtExpr)
            {
                var sba = (ResolvedStringByteAtExpr)expr;
                CheckPossiblyNullTarget(sba.Target, reachable, facts, findings, "call '.byteAt'");
                VisitExpr(sba.Target, reachable, readSlots, facts, findings);
                VisitExpr(sba.Index, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedStringSliceExpr)
            {
                var ss = (ResolvedStringSliceExpr)expr;
                CheckPossiblyNullTarget(ss.Target, reachable, facts, findings, "call '.slice'");
                VisitExpr(ss.Target, reachable, readSlots, facts, findings);
                VisitExpr(ss.Start, reachable, readSlots, facts, findings);
                VisitExpr(ss.Length, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedStringSubstringExpr)
            {
                var sub = (ResolvedStringSubstringExpr)expr;
                CheckPossiblyNullTarget(sub.Target, reachable, facts, findings, "call '.substring'");
                VisitExpr(sub.Target, reachable, readSlots, facts, findings);
                VisitExpr(sub.Start, reachable, readSlots, facts, findings);
                VisitExpr(sub.End, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedStringEndsWithExpr)
            {
                var ew = (ResolvedStringEndsWithExpr)expr;
                CheckPossiblyNullTarget(ew.Target, reachable, facts, findings, "call '.endsWith'");
                VisitExpr(ew.Target, reachable, readSlots, facts, findings);
                VisitExpr(ew.Suffix, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedListLenExpr)
            {
                var ll = (ResolvedListLenExpr)expr;
                CheckPossiblyNullTarget(ll.Target, reachable, facts, findings, "read '.size'");
                VisitExpr(ll.Target, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedListAddExpr)
            {
                var la = (ResolvedListAddExpr)expr;
                CheckPossiblyNullTarget(la.Target, reachable, facts, findings, "call '.add'");
                VisitExpr(la.Target, reachable, readSlots, facts, findings);
                VisitExpr(la.Item, reachable, readSlots, facts, findings);
                var tv = la.Target as ResolvedVarExpr;
                int knownLen;
                if (reachable && tv != null && facts.KnownListLengths.TryGetValue(tv.Slot, out knownLen))
                {
                    facts.KnownListLengths[tv.Slot] = knownLen + 1;
                }
                return;
            }

            if (expr is ResolvedListSetExpr)
            {
                var ls = (ResolvedListSetExpr)expr;
                CheckPossiblyNullTarget(ls.Target, reachable, facts, findings, "call '.set'");
                VisitExpr(ls.Target, reachable, readSlots, facts, findings);
                VisitExpr(ls.Index, reachable, readSlots, facts, findings);
                VisitExpr(ls.Value, reachable, readSlots, facts, findings);
                return;
            }

            if (expr is ResolvedListInsertExpr)
            {
                var li = (ResolvedListInsertExpr)expr;
                CheckPossiblyNullTarget(li.Target, reachable, facts, findings, "call '.insert'");
                VisitExpr(li.Target, reachable, readSlots, facts, findings);
                VisitExpr(li.Index, reachable, readSlots, facts, findings);
                VisitExpr(li.Value, reachable, readSlots, facts, findings);
                var tv = li.Target as ResolvedVarExpr;
                int knownLen;
                if (reachable && tv != null && facts.KnownListLengths.TryGetValue(tv.Slot, out knownLen))
                {
                    facts.KnownListLengths[tv.Slot] = knownLen + 1;
                }
                return;
            }

            if (expr is ResolvedListIndexOfExpr)
            {
                var lio = (ResolvedListIndexOfExpr)expr;
                CheckPossiblyNullTarget(lio.Target, reachable, facts, findings, "call '.indexOf'");
                VisitExpr(lio.Target, reachable, readSlots, facts, findings);
                VisitExpr(lio.Item, reachable, readSlots, facts, findings);
                return;
            }
        }

        private static void VisitExprList(
            List<ResolvedExpr> exprs,
            bool reachable,
            HashSet<int> readSlots,
            FlowFacts facts,
            List<Diagnostic> findings)
        {
            if (exprs == null)
            {
                return;
            }
            for (int i = 0; i < exprs.Count; i++)
            {
                VisitExpr(exprs[i], reachable, readSlots, facts, findings);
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
