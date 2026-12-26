using System;
using System.Collections.Generic;
using Era.M1.Bytecode;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;

namespace Era.M1.Compiler.Sema
{
    public sealed partial class SemanticAnalyzer
    {
        private static readonly string[] StandardRuntimeSubErrors = new string[]
        {
            "InvalidArgumentError",
            "NullReferenceError",
            "IndexOutOfBoundsError",
            "ArithmeticError",
            "StateError"
        };

        private bool HasStandardErrorLayout(TypeSignature ts)
        {
            if (ts == null || ts.FieldList.Count < 3)
            {
                return false;
            }
            return string.Equals(ts.FieldList[0].Name, "message", StringComparison.Ordinal) &&
                   ts.FieldList[0].Type == EraType.String &&
                   string.Equals(ts.FieldList[1].Name, "kind", StringComparison.Ordinal) &&
                   ts.FieldList[1].Type == EraType.String &&
                   string.Equals(ts.FieldList[2].Name, "stackTrace", StringComparison.Ordinal) &&
                   ts.FieldList[2].Type == EraType.String;
        }

        private bool IsErrorSubtype(EraType valueType, EraType targetType)
        {
            if (valueType == null || targetType == null) return false;
            if (valueType.Kind != EraTypeKind.Object || targetType.Kind != EraTypeKind.Object) return false;
            if (valueType.ObjectTypeId == targetType.ObjectTypeId) return true;
            if (valueType.ObjectTypeId < 0 || valueType.ObjectTypeId >= _typeList.Count) return false;
            if (targetType.ObjectTypeId < 0 || targetType.ObjectTypeId >= _typeList.Count) return false;

            TypeSignature valTs = _typeList[valueType.ObjectTypeId];
            TypeSignature tgtTs = _typeList[targetType.ObjectTypeId];
            if (!HasStandardErrorLayout(valTs) || !HasStandardErrorLayout(tgtTs))
            {
                return false;
            }

            if (string.Equals(tgtTs.Name, "Error", StringComparison.Ordinal) ||
                string.Equals(tgtTs.Name, "Exception", StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(tgtTs.Name, "RuntimeError", StringComparison.Ordinal))
            {
                for (int i = 0; i < StandardRuntimeSubErrors.Length; i++)
                {
                    if (string.Equals(valTs.Name, StandardRuntimeSubErrors[i], StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            if ((string.Equals(tgtTs.Name, "NebulaError", StringComparison.Ordinal) &&
                 string.Equals(valTs.Name, "SpaceError", StringComparison.Ordinal)) ||
                (string.Equals(tgtTs.Name, "SpaceError", StringComparison.Ordinal) &&
                 string.Equals(valTs.Name, "NebulaError", StringComparison.Ordinal)))
            {
                return true;
            }

            return false;
        }

        private bool IsAssignable(EraType targetType, EraType valueType)
        {
            return EraType.AreAssignable(targetType, valueType)
                || IsErrorSubtype(valueType, targetType)
                || IsInterfaceImplementation(valueType, targetType)
                || IsSubtypeEraType(valueType, targetType);
        }

        private List<EraType> ResolveThrowsTypes(List<TypeRefNode> rawThrows, Dictionary<string, EraType> typeSubst)
        {
            var result = new List<EraType>();
            if (rawThrows == null || rawThrows.Count == 0)
            {
                return result;
            }
            for (int i = 0; i < rawThrows.Count; i++)
            {
                TypeRefNode tr = rawThrows[i];
                EraType t = ParseTypeRef(tr, false, typeSubst);
                if (t.Kind != EraTypeKind.Object)
                {
                    throw new SemanticException(
                        string.Format("Type '{0}' in 'throws' clause must be an error/object type", FormatTypeName(t)),
                        tr.Span);
                }
                result.Add(t);
            }
            return result;
        }

        private List<int> ResolveCatchTypeIds(EraType catchType, SourceSpan span)
        {
            var ids = new List<int>();
            if (catchType == null)
            {
                ids.Add(-1);
                return ids;
            }
            if (catchType.Kind != EraTypeKind.Object)
            {
                throw new SemanticException(
                    string.Format("Catch type '{0}' must be an error/object type", FormatTypeName(catchType)),
                    span);
            }
            if (string.Equals(catchType.Name, "Error", StringComparison.Ordinal) ||
                string.Equals(catchType.Name, "Exception", StringComparison.Ordinal))
            {
                ids.Add(-1);
                return ids;
            }
            ids.Add(catchType.ObjectTypeId);
            if (string.Equals(catchType.Name, "RuntimeError", StringComparison.Ordinal))
            {
                for (int i = 0; i < StandardRuntimeSubErrors.Length; i++)
                {
                    TypeSignature subTs;
                    if (_typesByName.TryGetValue(StandardRuntimeSubErrors[i], out subTs))
                    {
                        ids.Add(subTs.TypeId);
                    }
                }
            }
            else if (string.Equals(catchType.Name, "NebulaError", StringComparison.Ordinal))
            {
                TypeSignature legacyTs;
                if (_typesByName.TryGetValue("SpaceError", out legacyTs) && legacyTs.TypeId != catchType.ObjectTypeId)
                {
                    ids.Add(legacyTs.TypeId);
                }
            }
            else if (string.Equals(catchType.Name, "SpaceError", StringComparison.Ordinal))
            {
                TypeSignature newTs;
                if (_typesByName.TryGetValue("NebulaError", out newTs) && newTs.TypeId != catchType.ObjectTypeId)
                {
                    ids.Add(newTs.TypeId);
                }
            }
            return ids;
        }

        private bool TryGetParseErrorType(out TypeSignature parseErrTs)
        {
            if (_typesByName.TryGetValue("ParseError", out parseErrTs) &&
                parseErrTs.Constructor != null &&
                parseErrTs.Constructor.Arity == 2 &&
                parseErrTs.Constructor.ParamTypes[1] == EraType.String)
            {
                return true;
            }
            parseErrTs = null;
            return false;
        }

        private static bool IsBuiltinWrapperTypeName(string name)
        {
            return string.Equals(name, "Byte", StringComparison.Ordinal)
                || string.Equals(name, "Short", StringComparison.Ordinal)
                || string.Equals(name, "Integer", StringComparison.Ordinal)
                || string.Equals(name, "Long", StringComparison.Ordinal)
                || string.Equals(name, "Float", StringComparison.Ordinal)
                || string.Equals(name, "Double", StringComparison.Ordinal)
                || string.Equals(name, "Boolean", StringComparison.Ordinal)
                || string.Equals(name, "Character", StringComparison.Ordinal)
                || string.Equals(name, "String", StringComparison.Ordinal);
        }

        private bool TryResolveBuiltinStaticField(string typeName, string memberName, SourceSpan span, out ResolvedExpr result)
        {
            result = null;
            if (!IsBuiltinWrapperTypeName(typeName))
            {
                return false;
            }

            if (string.Equals(typeName, "Byte", StringComparison.Ordinal))
            {
                if (string.Equals(memberName, "MIN_VALUE", StringComparison.Ordinal)) { result = new ResolvedByteExpr(sbyte.MinValue, span); return true; }
                if (string.Equals(memberName, "MAX_VALUE", StringComparison.Ordinal)) { result = new ResolvedByteExpr(sbyte.MaxValue, span); return true; }
                if (string.Equals(memberName, "SIZE", StringComparison.Ordinal)) { result = new ResolvedInt32Expr(8, span); return true; }
            }
            else if (string.Equals(typeName, "Short", StringComparison.Ordinal))
            {
                if (string.Equals(memberName, "MIN_VALUE", StringComparison.Ordinal)) { result = new ResolvedShortExpr(short.MinValue, span); return true; }
                if (string.Equals(memberName, "MAX_VALUE", StringComparison.Ordinal)) { result = new ResolvedShortExpr(short.MaxValue, span); return true; }
                if (string.Equals(memberName, "SIZE", StringComparison.Ordinal)) { result = new ResolvedInt32Expr(16, span); return true; }
            }
            else if (string.Equals(typeName, "Integer", StringComparison.Ordinal))
            {
                if (string.Equals(memberName, "MIN_VALUE", StringComparison.Ordinal)) { result = new ResolvedInt32Expr(int.MinValue, span); return true; }
                if (string.Equals(memberName, "MAX_VALUE", StringComparison.Ordinal)) { result = new ResolvedInt32Expr(int.MaxValue, span); return true; }
                if (string.Equals(memberName, "SIZE", StringComparison.Ordinal)) { result = new ResolvedInt32Expr(32, span); return true; }
            }
            else if (string.Equals(typeName, "Long", StringComparison.Ordinal))
            {
                if (string.Equals(memberName, "MIN_VALUE", StringComparison.Ordinal)) { result = new ResolvedInt64Expr(long.MinValue, span); return true; }
                if (string.Equals(memberName, "MAX_VALUE", StringComparison.Ordinal)) { result = new ResolvedInt64Expr(long.MaxValue, span); return true; }
                if (string.Equals(memberName, "SIZE", StringComparison.Ordinal)) { result = new ResolvedInt32Expr(64, span); return true; }
            }
            else if (string.Equals(typeName, "Float", StringComparison.Ordinal))
            {
                if (string.Equals(memberName, "MIN_VALUE", StringComparison.Ordinal)) { result = new ResolvedFloat32Expr(float.Epsilon, span); return true; }
                if (string.Equals(memberName, "MAX_VALUE", StringComparison.Ordinal)) { result = new ResolvedFloat32Expr(float.MaxValue, span); return true; }
                if (string.Equals(memberName, "SIZE", StringComparison.Ordinal)) { result = new ResolvedInt32Expr(32, span); return true; }
            }
            else if (string.Equals(typeName, "Double", StringComparison.Ordinal))
            {
                if (string.Equals(memberName, "MIN_VALUE", StringComparison.Ordinal)) { result = new ResolvedNumberExpr(double.Epsilon, span); return true; }
                if (string.Equals(memberName, "MAX_VALUE", StringComparison.Ordinal)) { result = new ResolvedNumberExpr(double.MaxValue, span); return true; }
                if (string.Equals(memberName, "SIZE", StringComparison.Ordinal)) { result = new ResolvedInt32Expr(64, span); return true; }
            }
            else if (string.Equals(typeName, "Boolean", StringComparison.Ordinal))
            {
                if (string.Equals(memberName, "TRUE", StringComparison.Ordinal)) { result = new ResolvedBoolExpr(true, span); return true; }
                if (string.Equals(memberName, "FALSE", StringComparison.Ordinal)) { result = new ResolvedBoolExpr(false, span); return true; }
            }
            else if (string.Equals(typeName, "Character", StringComparison.Ordinal))
            {
                if (string.Equals(memberName, "MIN_VALUE", StringComparison.Ordinal)) { result = new ResolvedCharExpr('\0', span); return true; }
                if (string.Equals(memberName, "MAX_VALUE", StringComparison.Ordinal)) { result = new ResolvedCharExpr('\uFFFF', span); return true; }
                if (string.Equals(memberName, "SIZE", StringComparison.Ordinal)) { result = new ResolvedInt32Expr(16, span); return true; }
            }
            else if (string.Equals(typeName, "String", StringComparison.Ordinal))
            {
                if (string.Equals(memberName, "EMPTY", StringComparison.Ordinal)) { result = new ResolvedStringExpr(string.Empty, span); return true; }
            }

            throw new SemanticException(
                string.Format("Type '{0}' has no static field '{1}'", typeName, memberName),
                span);
        }

        private FunctionSignature GetOrBuildBuiltinHelper(
            string helperKey,
            List<EraType> paramTypes,
            EraType returnType,
            List<string> localNames,
            List<ResolvedStmt> body,
            SourceSpan span)
        {
            FunctionSignature existing;
            if (_builtinHelpers.TryGetValue(helperKey, out existing))
            {
                return existing;
            }

            int fnIdx = _functionList.Count;
            var resolvedFn = new ResolvedFunction(
                fnIdx,
                helperKey,
                paramTypes.Count,
                paramTypes,
                returnType,
                localNames.Count,
                localNames,
                body,
                false,
                null,
                -1,
                span);

            var sig = new FunctionSignature();
            sig.Index = fnIdx;
            sig.Name = helperKey;
            sig.Arity = paramTypes.Count;
            sig.ParamTypes = paramTypes;
            sig.ReturnType = returnType;
            sig.IsStatic = true;
            sig.PrebuiltLambda = resolvedFn;
            _functionList.Add(sig);
            _builtinHelpers.Add(helperKey, sig);
            return sig;
        }

        private ResolvedExpr CallBuiltinHelper(FunctionSignature helper, SourceSpan span, params ResolvedExpr[] args)
        {
            var argList = new List<ResolvedExpr>(args.Length);
            for (int i = 0; i < args.Length; i++)
            {
                argList.Add(args[i]);
            }
            return new ResolvedCallExpr(helper.Index, helper.Name, argList, helper.ReturnType, span);
        }

        private ResolvedExpr BuildNumericCompareCall(string key, EraType numType, ResolvedExpr a, ResolvedExpr b, SourceSpan span)
        {
            FunctionSignature helper;
            if (!_builtinHelpers.TryGetValue(key, out helper))
            {
                var pTypes = new List<EraType>(2);
                pTypes.Add(numType);
                pTypes.Add(numType);
                var locals = new List<string>(2);
                locals.Add("a");
                locals.Add("b");
                var varA = new ResolvedVarExpr(0, "a", numType, span);
                var varB = new ResolvedVarExpr(1, "b", numType, span);
                ResolvedExpr cmpA = numType.IsInt32Backed ? WrapIfWidening(varA, EraType.Int32) : (ResolvedExpr)varA;
                ResolvedExpr cmpB = numType.IsInt32Backed ? WrapIfWidening(varB, EraType.Int32) : (ResolvedExpr)varB;

                var body = new List<ResolvedStmt>(3);
                var retNeg = new List<ResolvedStmt>(1);
                retNeg.Add(new ResolvedReturnStmt(new ResolvedInt32Expr(-1, span), span));
                body.Add(new ResolvedIfStmt(new ResolvedBinaryExpr(BinaryOp.Lt, cmpA, cmpB, EraType.Boolean, span), retNeg, null, true, false, span));

                var retPos = new List<ResolvedStmt>(1);
                retPos.Add(new ResolvedReturnStmt(new ResolvedInt32Expr(1, span), span));
                body.Add(new ResolvedIfStmt(new ResolvedBinaryExpr(BinaryOp.Gt, cmpA, cmpB, EraType.Boolean, span), retPos, null, true, false, span));

                body.Add(new ResolvedReturnStmt(new ResolvedInt32Expr(0, span), span));
                helper = GetOrBuildBuiltinHelper(key, pTypes, EraType.Int32, locals, body, span);
            }
            return CallBuiltinHelper(helper, span, a, b);
        }

        private ResolvedExpr BuildMinMaxCall(string key, EraType numType, bool isMin, ResolvedExpr a, ResolvedExpr b, SourceSpan span)
        {
            FunctionSignature helper;
            if (!_builtinHelpers.TryGetValue(key, out helper))
            {
                var pTypes = new List<EraType>(2);
                pTypes.Add(numType);
                pTypes.Add(numType);
                var locals = new List<string>(2);
                locals.Add("a");
                locals.Add("b");
                var varA = new ResolvedVarExpr(0, "a", numType, span);
                var varB = new ResolvedVarExpr(1, "b", numType, span);
                var cond = new ResolvedBinaryExpr(isMin ? BinaryOp.Lt : BinaryOp.Gt, varA, varB, EraType.Boolean, span);
                var body = new List<ResolvedStmt>(1);
                body.Add(new ResolvedReturnStmt(new ResolvedTernaryExpr(cond, varA, varB, numType, span), span));
                helper = GetOrBuildBuiltinHelper(key, pTypes, numType, locals, body, span);
            }
            return CallBuiltinHelper(helper, span, a, b);
        }

        private ResolvedExpr BuildCheckedIntParseCall(
            string key,
            EraType targetType,
            long minVal,
            long maxVal,
            string errMsg,
            ResolvedExpr strArg,
            SourceSpan span)
        {
            TypeSignature parseErrTs;
            if (!TryGetParseErrorType(out parseErrTs))
            {
                ResolvedExpr rawLong = MakeUnarySyscall(SysStrToI64, "_str_to_i64", strArg, EraType.Int64, span);
                if (targetType == EraType.Int64) return rawLong;
                ResolvedExpr asI32 = new ResolvedConvertExpr(rawLong, EraType.Int32, ConvKind.L2I, span);
                if (targetType == EraType.Int32) return asI32;
                if (targetType == EraType.Byte) return new ResolvedConvertExpr(asI32, EraType.Byte, ConvKind.I2B, span);
                return new ResolvedConvertExpr(asI32, EraType.Short, ConvKind.I2S, span);
            }

            FunctionSignature helper;
            if (!_builtinHelpers.TryGetValue(key, out helper))
            {
                var pTypes = new List<EraType>(1);
                pTypes.Add(EraType.String);
                var locals = new List<string>(2);
                locals.Add("s");
                locals.Add("v");

                var varS = new ResolvedVarExpr(0, "s", EraType.String, span);
                var varV = new ResolvedVarExpr(1, "v", EraType.Int64, span);
                var body = new List<ResolvedStmt>();

                var isNull = new ResolvedBinaryExpr(BinaryOp.Eq, varS, new ResolvedNullExpr(span), EraType.Boolean, span);
                var notInt = new ResolvedUnaryExpr(UnaryOp.Not, MakeUnarySyscall(SysStrIsI64, "_str_is_i64", varS, EraType.Boolean, span), EraType.Boolean, span);
                var badFmt = new ResolvedBinaryExpr(BinaryOp.Or, isNull, notInt, EraType.Boolean, span);
                var throwBadFmt = new List<ResolvedStmt>(1);
                var errArgs1 = new List<ResolvedExpr>(1);
                errArgs1.Add(new ResolvedStringExpr(errMsg, span));
                throwBadFmt.Add(new ResolvedThrowStmt(
                    new ResolvedNewObjectExpr(parseErrTs.TypeId, parseErrTs.Name, parseErrTs.Constructor.Index, errArgs1, parseErrTs.Type, span),
                    span));
                body.Add(new ResolvedIfStmt(badFmt, throwBadFmt, null, true, false, span));

                body.Add(new ResolvedAssignStmt(1, "v", MakeUnarySyscall(SysStrToI64, "_str_to_i64", varS, EraType.Int64, span), span));

                if (targetType != EraType.Int64)
                {
                    var tooSmall = new ResolvedBinaryExpr(BinaryOp.Lt, varV, new ResolvedInt64Expr(minVal, span), EraType.Boolean, span);
                    var tooLarge = new ResolvedBinaryExpr(BinaryOp.Gt, varV, new ResolvedInt64Expr(maxVal, span), EraType.Boolean, span);
                    var outOfRange = new ResolvedBinaryExpr(BinaryOp.Or, tooSmall, tooLarge, EraType.Boolean, span);
                    var throwRange = new List<ResolvedStmt>(1);
                    var errArgs2 = new List<ResolvedExpr>(1);
                    errArgs2.Add(new ResolvedStringExpr(errMsg + " (out of range)", span));
                    throwRange.Add(new ResolvedThrowStmt(
                        new ResolvedNewObjectExpr(parseErrTs.TypeId, parseErrTs.Name, parseErrTs.Constructor.Index, errArgs2, parseErrTs.Type, span),
                        span));
                    body.Add(new ResolvedIfStmt(outOfRange, throwRange, null, true, false, span));
                }

                ResolvedExpr retExpr;
                if (targetType == EraType.Int64)
                {
                    retExpr = varV;
                }
                else
                {
                    ResolvedExpr asI32 = new ResolvedConvertExpr(varV, EraType.Int32, ConvKind.L2I, span);
                    if (targetType == EraType.Int32) retExpr = asI32;
                    else if (targetType == EraType.Byte) retExpr = new ResolvedConvertExpr(asI32, EraType.Byte, ConvKind.I2B, span);
                    else retExpr = new ResolvedConvertExpr(asI32, EraType.Short, ConvKind.I2S, span);
                }

                body.Add(new ResolvedReturnStmt(retExpr, span));
                helper = GetOrBuildBuiltinHelper(key, pTypes, targetType, locals, body, span);
            }
            return CallBuiltinHelper(helper, span, strArg);
        }

        private ResolvedExpr BuildCheckedFloatParseCall(string key, EraType targetType, ResolvedExpr strArg, SourceSpan span)
        {
            TypeSignature parseErrTs;
            if (!TryGetParseErrorType(out parseErrTs))
            {
                ResolvedExpr rawDbl = MakeUnarySyscall(SysStrToF64, "_str_to_f64", strArg, EraType.Double, span);
                return targetType == EraType.Float32
                    ? (ResolvedExpr)new ResolvedConvertExpr(rawDbl, EraType.Float32, ConvKind.D2F, span)
                    : rawDbl;
            }

            FunctionSignature helper;
            if (!_builtinHelpers.TryGetValue(key, out helper))
            {
                var pTypes = new List<EraType>(1);
                pTypes.Add(EraType.String);
                var locals = new List<string>(1);
                locals.Add("s");
                var varS = new ResolvedVarExpr(0, "s", EraType.String, span);
                var body = new List<ResolvedStmt>();

                var isNull = new ResolvedBinaryExpr(BinaryOp.Eq, varS, new ResolvedNullExpr(span), EraType.Boolean, span);
                var notF = new ResolvedUnaryExpr(UnaryOp.Not, MakeUnarySyscall(SysStrIsF64, "_str_is_f64", varS, EraType.Boolean, span), EraType.Boolean, span);
                var badFmt = new ResolvedBinaryExpr(BinaryOp.Or, isNull, notF, EraType.Boolean, span);
                var throwBadFmt = new List<ResolvedStmt>(1);
                var errArgs = new List<ResolvedExpr>(1);
                errArgs.Add(new ResolvedStringExpr("Invalid floating-point number", span));
                throwBadFmt.Add(new ResolvedThrowStmt(
                    new ResolvedNewObjectExpr(parseErrTs.TypeId, parseErrTs.Name, parseErrTs.Constructor.Index, errArgs, parseErrTs.Type, span),
                    span));
                body.Add(new ResolvedIfStmt(badFmt, throwBadFmt, null, true, false, span));

                ResolvedExpr rawDbl = MakeUnarySyscall(SysStrToF64, "_str_to_f64", varS, EraType.Double, span);
                ResolvedExpr retExpr = targetType == EraType.Float32
                    ? (ResolvedExpr)new ResolvedConvertExpr(rawDbl, EraType.Float32, ConvKind.D2F, span)
                    : rawDbl;
                body.Add(new ResolvedReturnStmt(retExpr, span));
                helper = GetOrBuildBuiltinHelper(key, pTypes, targetType, locals, body, span);
            }
            return CallBuiltinHelper(helper, span, strArg);
        }

        private ResolvedExpr BuildCharPredicateCall(string key, string predKind, ResolvedExpr charArg, SourceSpan span)
        {
            FunctionSignature helper;
            if (!_builtinHelpers.TryGetValue(key, out helper))
            {
                var pTypes = new List<EraType>(1);
                pTypes.Add(EraType.Char);
                var locals = new List<string>(1);
                locals.Add("c");
                var varC = new ResolvedRetagExpr(new ResolvedVarExpr(0, "c", EraType.Char, span), EraType.Int32, span);

                ResolvedExpr cond;
                if (predKind == "digit")
                {
                    cond = MakeIntRange(varC, '0', '9', span);
                }
                else if (predKind == "upper")
                {
                    cond = MakeIntRange(varC, 'A', 'Z', span);
                }
                else if (predKind == "lower")
                {
                    cond = MakeIntRange(varC, 'a', 'z', span);
                }
                else if (predKind == "letter")
                {
                    cond = new ResolvedBinaryExpr(BinaryOp.Or, MakeIntRange(varC, 'A', 'Z', span), MakeIntRange(varC, 'a', 'z', span), EraType.Boolean, span);
                }
                else if (predKind == "alnum")
                {
                    var isLet = new ResolvedBinaryExpr(BinaryOp.Or, MakeIntRange(varC, 'A', 'Z', span), MakeIntRange(varC, 'a', 'z', span), EraType.Boolean, span);
                    cond = new ResolvedBinaryExpr(BinaryOp.Or, isLet, MakeIntRange(varC, '0', '9', span), EraType.Boolean, span);
                }
                else
                {
                    // whitespace: ' ', '\t', '\n', '\r'
                    var sp = new ResolvedBinaryExpr(BinaryOp.Eq, varC, new ResolvedInt32Expr(' ', span), EraType.Boolean, span);
                    var tb = new ResolvedBinaryExpr(BinaryOp.Eq, varC, new ResolvedInt32Expr('\t', span), EraType.Boolean, span);
                    var nl = new ResolvedBinaryExpr(BinaryOp.Eq, varC, new ResolvedInt32Expr('\n', span), EraType.Boolean, span);
                    var cr = new ResolvedBinaryExpr(BinaryOp.Eq, varC, new ResolvedInt32Expr('\r', span), EraType.Boolean, span);
                    cond = new ResolvedBinaryExpr(
                        BinaryOp.Or,
                        new ResolvedBinaryExpr(BinaryOp.Or, sp, tb, EraType.Boolean, span),
                        new ResolvedBinaryExpr(BinaryOp.Or, nl, cr, EraType.Boolean, span),
                        EraType.Boolean,
                        span);
                }

                var body = new List<ResolvedStmt>(1);
                body.Add(new ResolvedReturnStmt(cond, span));
                helper = GetOrBuildBuiltinHelper(key, pTypes, EraType.Boolean, locals, body, span);
            }
            return CallBuiltinHelper(helper, span, charArg);
        }

        private ResolvedExpr BuildCharCaseCall(string key, bool toUpper, ResolvedExpr charArg, SourceSpan span)
        {
            FunctionSignature helper;
            if (!_builtinHelpers.TryGetValue(key, out helper))
            {
                var pTypes = new List<EraType>(1);
                pTypes.Add(EraType.Char);
                var locals = new List<string>(1);
                locals.Add("c");
                var rawC = new ResolvedVarExpr(0, "c", EraType.Char, span);
                var intC = new ResolvedRetagExpr(rawC, EraType.Int32, span);

                ResolvedExpr cond = toUpper ? MakeIntRange(intC, 'a', 'z', span) : MakeIntRange(intC, 'A', 'Z', span);
                ResolvedExpr shifted = new ResolvedBinaryExpr(
                    toUpper ? BinaryOp.Sub : BinaryOp.Add,
                    intC,
                    new ResolvedInt32Expr(32, span),
                    EraType.Int32,
                    span);
                ResolvedExpr converted = new ResolvedConvertExpr(shifted, EraType.Char, ConvKind.I2C, span);

                var body = new List<ResolvedStmt>(1);
                body.Add(new ResolvedReturnStmt(new ResolvedTernaryExpr(cond, converted, rawC, EraType.Char, span), span));
                helper = GetOrBuildBuiltinHelper(key, pTypes, EraType.Char, locals, body, span);
            }
            return CallBuiltinHelper(helper, span, charArg);
        }

        private static ResolvedExpr MakeIntRange(ResolvedExpr val, int low, int high, SourceSpan span)
        {
            return new ResolvedBinaryExpr(
                BinaryOp.And,
                new ResolvedBinaryExpr(BinaryOp.Ge, val, new ResolvedInt32Expr(low, span), EraType.Boolean, span),
                new ResolvedBinaryExpr(BinaryOp.Le, val, new ResolvedInt32Expr(high, span), EraType.Boolean, span),
                EraType.Boolean,
                span);
        }

        private bool TryResolveBuiltinStaticMethod(
            string typeName,
            string methodName,
            List<TypeRefNode> typeArgs,
            List<ExprNode> arguments,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            SourceSpan span,
            out ResolvedExpr result)
        {
            result = null;
            if (!IsBuiltinWrapperTypeName(typeName))
            {
                return false;
            }
            if (typeArgs != null && typeArgs.Count > 0)
            {
                throw new SemanticException(
                    string.Format("Built-in method '{0}.{1}' does not accept generic type arguments", typeName, methodName),
                    span);
            }

            if (string.Equals(typeName, "Byte", StringComparison.Ordinal))
            {
                if (string.Equals(methodName, "parse", StringComparison.Ordinal) || string.Equals(methodName, "parseByte", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Byte." + methodName + " expects 1 argument", span);
                    ResolvedExpr s = AnalyzeTypedExpr(arguments[0], scope, EraType.String, currentType, typeSubst);
                    result = BuildCheckedIntParseCall("__builtin_Byte_parse", EraType.Byte, sbyte.MinValue, sbyte.MaxValue, "Invalid byte", s, span);
                    return true;
                }
                if (string.Equals(methodName, "toString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Byte.toString expects 1 argument", span);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[0], scope, EraType.Byte, currentType, typeSubst);
                    result = ConvertToStringExpr(b, span);
                    return true;
                }
                if (string.Equals(methodName, "compare", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Byte.compare expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Byte, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Byte, currentType, typeSubst);
                    result = BuildNumericCompareCall("__builtin_Byte_compare", EraType.Byte, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "valueOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Byte.valueOf expects 1 argument", span);
                    ResolvedExpr arg = AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst);
                    if (arg.Type == EraType.String)
                    {
                        result = BuildCheckedIntParseCall("__builtin_Byte_parse", EraType.Byte, sbyte.MinValue, sbyte.MaxValue, "Invalid byte", arg, span);
                        return true;
                    }
                    if (arg.Type == EraType.Byte) { result = arg; return true; }
                    if (arg.Type.IsInt32Backed) { result = new ResolvedConvertExpr(WrapIfWidening(arg, EraType.Int32), EraType.Byte, ConvKind.I2B, span); return true; }
                    throw new SemanticException(string.Format("Cannot convert '{0}' to 'byte'", FormatTypeName(arg.Type)), span);
                }
            }
            else if (string.Equals(typeName, "Short", StringComparison.Ordinal))
            {
                if (string.Equals(methodName, "parse", StringComparison.Ordinal) || string.Equals(methodName, "parseShort", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Short." + methodName + " expects 1 argument", span);
                    ResolvedExpr s = AnalyzeTypedExpr(arguments[0], scope, EraType.String, currentType, typeSubst);
                    result = BuildCheckedIntParseCall("__builtin_Short_parse", EraType.Short, short.MinValue, short.MaxValue, "Invalid short", s, span);
                    return true;
                }
                if (string.Equals(methodName, "toString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Short.toString expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Short, currentType, typeSubst);
                    result = ConvertToStringExpr(v, span);
                    return true;
                }
                if (string.Equals(methodName, "compare", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Short.compare expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Short, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Short, currentType, typeSubst);
                    result = BuildNumericCompareCall("__builtin_Short_compare", EraType.Short, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "valueOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Short.valueOf expects 1 argument", span);
                    ResolvedExpr arg = AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst);
                    if (arg.Type == EraType.String)
                    {
                        result = BuildCheckedIntParseCall("__builtin_Short_parse", EraType.Short, short.MinValue, short.MaxValue, "Invalid short", arg, span);
                        return true;
                    }
                    if (arg.Type == EraType.Short) { result = arg; return true; }
                    if (arg.Type == EraType.Byte) { result = WrapIfWidening(arg, EraType.Short); return true; }
                    if (arg.Type.IsInt32Backed) { result = new ResolvedConvertExpr(WrapIfWidening(arg, EraType.Int32), EraType.Short, ConvKind.I2S, span); return true; }
                    throw new SemanticException(string.Format("Cannot convert '{0}' to 'short'", FormatTypeName(arg.Type)), span);
                }
            }
            else if (string.Equals(typeName, "Integer", StringComparison.Ordinal))
            {
                if (string.Equals(methodName, "parse", StringComparison.Ordinal) || string.Equals(methodName, "parseInt", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Integer." + methodName + " expects 1 argument", span);
                    ResolvedExpr s = AnalyzeTypedExpr(arguments[0], scope, EraType.String, currentType, typeSubst);
                    result = BuildCheckedIntParseCall("__builtin_Integer_parse", EraType.Int32, int.MinValue, int.MaxValue, "Invalid integer", s, span);
                    return true;
                }
                if (string.Equals(methodName, "toString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Integer.toString expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Int32, currentType, typeSubst);
                    result = ConvertToStringExpr(v, span);
                    return true;
                }
                if (string.Equals(methodName, "toHexString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Integer.toHexString expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Int32, currentType, typeSubst);
                    result = MakeUnarySyscall(SysStrToHex, "_str_to_hex", WrapIfWidening(v, EraType.Int64), EraType.String, span);
                    return true;
                }
                if (string.Equals(methodName, "compare", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Integer.compare expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Int32, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Int32, currentType, typeSubst);
                    result = BuildNumericCompareCall("__builtin_Integer_compare", EraType.Int32, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "min", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Integer.min expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Int32, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Int32, currentType, typeSubst);
                    result = BuildMinMaxCall("__builtin_Integer_min", EraType.Int32, true, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "max", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Integer.max expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Int32, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Int32, currentType, typeSubst);
                    result = BuildMinMaxCall("__builtin_Integer_max", EraType.Int32, false, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "valueOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Integer.valueOf expects 1 argument", span);
                    ResolvedExpr arg = AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst);
                    if (arg.Type == EraType.String)
                    {
                        result = BuildCheckedIntParseCall("__builtin_Integer_parse", EraType.Int32, int.MinValue, int.MaxValue, "Invalid integer", arg, span);
                        return true;
                    }
                    result = AnalyzeTypedExpr(arguments[0], scope, EraType.Int32, currentType, typeSubst);
                    return true;
                }
            }
            else if (string.Equals(typeName, "Long", StringComparison.Ordinal))
            {
                if (string.Equals(methodName, "parse", StringComparison.Ordinal) || string.Equals(methodName, "parseLong", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Long." + methodName + " expects 1 argument", span);
                    ResolvedExpr s = AnalyzeTypedExpr(arguments[0], scope, EraType.String, currentType, typeSubst);
                    result = BuildCheckedIntParseCall("__builtin_Long_parse", EraType.Int64, long.MinValue, long.MaxValue, "Invalid long", s, span);
                    return true;
                }
                if (string.Equals(methodName, "toString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Long.toString expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Int64, currentType, typeSubst);
                    result = ConvertToStringExpr(v, span);
                    return true;
                }
                if (string.Equals(methodName, "toHexString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Long.toHexString expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Int64, currentType, typeSubst);
                    result = MakeUnarySyscall(SysStrToHex, "_str_to_hex", v, EraType.String, span);
                    return true;
                }
                if (string.Equals(methodName, "compare", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Long.compare expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Int64, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Int64, currentType, typeSubst);
                    result = BuildNumericCompareCall("__builtin_Long_compare", EraType.Int64, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "min", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Long.min expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Int64, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Int64, currentType, typeSubst);
                    result = BuildMinMaxCall("__builtin_Long_min", EraType.Int64, true, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "max", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Long.max expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Int64, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Int64, currentType, typeSubst);
                    result = BuildMinMaxCall("__builtin_Long_max", EraType.Int64, false, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "valueOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Long.valueOf expects 1 argument", span);
                    ResolvedExpr arg = AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst);
                    if (arg.Type == EraType.String)
                    {
                        result = BuildCheckedIntParseCall("__builtin_Long_parse", EraType.Int64, long.MinValue, long.MaxValue, "Invalid long", arg, span);
                        return true;
                    }
                    result = AnalyzeTypedExpr(arguments[0], scope, EraType.Int64, currentType, typeSubst);
                    return true;
                }
            }
            else if (string.Equals(typeName, "Float", StringComparison.Ordinal))
            {
                if (string.Equals(methodName, "parse", StringComparison.Ordinal) || string.Equals(methodName, "parseFloat", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Float." + methodName + " expects 1 argument", span);
                    ResolvedExpr s = AnalyzeTypedExpr(arguments[0], scope, EraType.String, currentType, typeSubst);
                    result = BuildCheckedFloatParseCall("__builtin_Float_parse", EraType.Float32, s, span);
                    return true;
                }
                if (string.Equals(methodName, "toString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Float.toString expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Float32, currentType, typeSubst);
                    result = ConvertToStringExpr(v, span);
                    return true;
                }
                if (string.Equals(methodName, "isNaN", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Float.isNaN expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Float32, currentType, typeSubst);
                    FunctionSignature helper;
                    if (!_builtinHelpers.TryGetValue("__builtin_Float_isNaN", out helper))
                    {
                        var pTypes = new List<EraType>(1); pTypes.Add(EraType.Float32);
                        var locals = new List<string>(1); locals.Add("x");
                        var vx = new ResolvedVarExpr(0, "x", EraType.Float32, span);
                        var body = new List<ResolvedStmt>(1);
                        body.Add(new ResolvedReturnStmt(new ResolvedBinaryExpr(BinaryOp.Ne, vx, vx, EraType.Boolean, span), span));
                        helper = GetOrBuildBuiltinHelper("__builtin_Float_isNaN", pTypes, EraType.Boolean, locals, body, span);
                    }
                    result = CallBuiltinHelper(helper, span, v);
                    return true;
                }
                if (string.Equals(methodName, "isInfinite", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Float.isInfinite expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Float32, currentType, typeSubst);
                    FunctionSignature helper;
                    if (!_builtinHelpers.TryGetValue("__builtin_Float_isInfinite", out helper))
                    {
                        var pTypes = new List<EraType>(1); pTypes.Add(EraType.Float32);
                        var locals = new List<string>(1); locals.Add("x");
                        var vx = new ResolvedVarExpr(0, "x", EraType.Float32, span);
                        var posInf = new ResolvedBinaryExpr(BinaryOp.Eq, vx, new ResolvedFloat32Expr(float.PositiveInfinity, span), EraType.Boolean, span);
                        var negInf = new ResolvedBinaryExpr(BinaryOp.Eq, vx, new ResolvedFloat32Expr(float.NegativeInfinity, span), EraType.Boolean, span);
                        var body = new List<ResolvedStmt>(1);
                        body.Add(new ResolvedReturnStmt(new ResolvedBinaryExpr(BinaryOp.Or, posInf, negInf, EraType.Boolean, span), span));
                        helper = GetOrBuildBuiltinHelper("__builtin_Float_isInfinite", pTypes, EraType.Boolean, locals, body, span);
                    }
                    result = CallBuiltinHelper(helper, span, v);
                    return true;
                }
                if (string.Equals(methodName, "compare", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Float.compare expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Float32, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Float32, currentType, typeSubst);
                    result = BuildNumericCompareCall("__builtin_Float_compare", EraType.Float32, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "valueOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Float.valueOf expects 1 argument", span);
                    ResolvedExpr arg = AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst);
                    if (arg.Type == EraType.String)
                    {
                        result = BuildCheckedFloatParseCall("__builtin_Float_parse", EraType.Float32, arg, span);
                        return true;
                    }
                    result = AnalyzeTypedExpr(arguments[0], scope, EraType.Float32, currentType, typeSubst);
                    return true;
                }
            }
            else if (string.Equals(typeName, "Double", StringComparison.Ordinal))
            {
                if (string.Equals(methodName, "parse", StringComparison.Ordinal) || string.Equals(methodName, "parseDouble", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Double." + methodName + " expects 1 argument", span);
                    ResolvedExpr s = AnalyzeTypedExpr(arguments[0], scope, EraType.String, currentType, typeSubst);
                    result = BuildCheckedFloatParseCall("__builtin_Double_parse", EraType.Double, s, span);
                    return true;
                }
                if (string.Equals(methodName, "toString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Double.toString expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Double, currentType, typeSubst);
                    result = ConvertToStringExpr(v, span);
                    return true;
                }
                if (string.Equals(methodName, "isNaN", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Double.isNaN expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Double, currentType, typeSubst);
                    FunctionSignature helper;
                    if (!_builtinHelpers.TryGetValue("__builtin_Double_isNaN", out helper))
                    {
                        var pTypes = new List<EraType>(1); pTypes.Add(EraType.Double);
                        var locals = new List<string>(1); locals.Add("x");
                        var vx = new ResolvedVarExpr(0, "x", EraType.Double, span);
                        var body = new List<ResolvedStmt>(1);
                        body.Add(new ResolvedReturnStmt(new ResolvedBinaryExpr(BinaryOp.Ne, vx, vx, EraType.Boolean, span), span));
                        helper = GetOrBuildBuiltinHelper("__builtin_Double_isNaN", pTypes, EraType.Boolean, locals, body, span);
                    }
                    result = CallBuiltinHelper(helper, span, v);
                    return true;
                }
                if (string.Equals(methodName, "isInfinite", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Double.isInfinite expects 1 argument", span);
                    ResolvedExpr v = AnalyzeTypedExpr(arguments[0], scope, EraType.Double, currentType, typeSubst);
                    FunctionSignature helper;
                    if (!_builtinHelpers.TryGetValue("__builtin_Double_isInfinite", out helper))
                    {
                        var pTypes = new List<EraType>(1); pTypes.Add(EraType.Double);
                        var locals = new List<string>(1); locals.Add("x");
                        var vx = new ResolvedVarExpr(0, "x", EraType.Double, span);
                        var posInf = new ResolvedBinaryExpr(BinaryOp.Eq, vx, new ResolvedNumberExpr(double.PositiveInfinity, span), EraType.Boolean, span);
                        var negInf = new ResolvedBinaryExpr(BinaryOp.Eq, vx, new ResolvedNumberExpr(double.NegativeInfinity, span), EraType.Boolean, span);
                        var body = new List<ResolvedStmt>(1);
                        body.Add(new ResolvedReturnStmt(new ResolvedBinaryExpr(BinaryOp.Or, posInf, negInf, EraType.Boolean, span), span));
                        helper = GetOrBuildBuiltinHelper("__builtin_Double_isInfinite", pTypes, EraType.Boolean, locals, body, span);
                    }
                    result = CallBuiltinHelper(helper, span, v);
                    return true;
                }
                if (string.Equals(methodName, "compare", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Double.compare expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Double, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Double, currentType, typeSubst);
                    result = BuildNumericCompareCall("__builtin_Double_compare", EraType.Double, a, b, span);
                    return true;
                }
                if (string.Equals(methodName, "valueOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Double.valueOf expects 1 argument", span);
                    ResolvedExpr arg = AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst);
                    if (arg.Type == EraType.String)
                    {
                        result = BuildCheckedFloatParseCall("__builtin_Double_parse", EraType.Double, arg, span);
                        return true;
                    }
                    result = AnalyzeTypedExpr(arguments[0], scope, EraType.Double, currentType, typeSubst);
                    return true;
                }
            }
            else if (string.Equals(typeName, "Boolean", StringComparison.Ordinal))
            {
                if (string.Equals(methodName, "parse", StringComparison.Ordinal) || string.Equals(methodName, "parseBoolean", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Boolean." + methodName + " expects 1 argument", span);
                    ResolvedExpr s = AnalyzeTypedExpr(arguments[0], scope, EraType.String, currentType, typeSubst);
                    FunctionSignature helper;
                    if (!_builtinHelpers.TryGetValue("__builtin_Boolean_parse", out helper))
                    {
                        var pTypes = new List<EraType>(1); pTypes.Add(EraType.String);
                        var locals = new List<string>(1); locals.Add("s");
                        var vs = new ResolvedVarExpr(0, "s", EraType.String, span);
                        var body = new List<ResolvedStmt>(2);
                        var retFalse = new List<ResolvedStmt>(1);
                        retFalse.Add(new ResolvedReturnStmt(new ResolvedBoolExpr(false, span), span));
                        body.Add(new ResolvedIfStmt(new ResolvedBinaryExpr(BinaryOp.Eq, vs, new ResolvedNullExpr(span), EraType.Boolean, span), retFalse, null, true, false, span));
                        ResolvedExpr norm = MakeUnarySyscall(SysStrLower, "_str_lower", MakeUnarySyscall(SysStrTrim, "_str_trim", vs, EraType.String, span), EraType.String, span);
                        body.Add(new ResolvedReturnStmt(new ResolvedBinaryExpr(BinaryOp.Eq, norm, new ResolvedStringExpr("true", span), EraType.Boolean, span), span));
                        helper = GetOrBuildBuiltinHelper("__builtin_Boolean_parse", pTypes, EraType.Boolean, locals, body, span);
                    }
                    result = CallBuiltinHelper(helper, span, s);
                    return true;
                }
                if (string.Equals(methodName, "toString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Boolean.toString expects 1 argument", span);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[0], scope, EraType.Boolean, currentType, typeSubst);
                    result = ConvertToStringExpr(b, span);
                    return true;
                }
                if (string.Equals(methodName, "valueOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Boolean.valueOf expects 1 argument", span);
                    ResolvedExpr arg = AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst);
                    if (arg.Type == EraType.String)
                    {
                        return TryResolveBuiltinStaticMethod("Boolean", "parse", typeArgs, arguments, scope, currentType, typeSubst, span, out result);
                    }
                    result = AnalyzeTypedExpr(arguments[0], scope, EraType.Boolean, currentType, typeSubst);
                    return true;
                }
            }
            else if (string.Equals(typeName, "Character", StringComparison.Ordinal))
            {
                if (string.Equals(methodName, "isDigit", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.isDigit expects 1 argument", span);
                    result = BuildCharPredicateCall("__builtin_Character_isDigit", "digit", AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "isLetter", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.isLetter expects 1 argument", span);
                    result = BuildCharPredicateCall("__builtin_Character_isLetter", "letter", AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "isLetterOrDigit", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.isLetterOrDigit expects 1 argument", span);
                    result = BuildCharPredicateCall("__builtin_Character_isLetterOrDigit", "alnum", AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "isWhitespace", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.isWhitespace expects 1 argument", span);
                    result = BuildCharPredicateCall("__builtin_Character_isWhitespace", "ws", AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "isUpperCase", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.isUpperCase expects 1 argument", span);
                    result = BuildCharPredicateCall("__builtin_Character_isUpperCase", "upper", AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "isLowerCase", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.isLowerCase expects 1 argument", span);
                    result = BuildCharPredicateCall("__builtin_Character_isLowerCase", "lower", AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "toUpperCase", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.toUpperCase expects 1 argument", span);
                    result = BuildCharCaseCall("__builtin_Character_toUpperCase", true, AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "toLowerCase", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.toLowerCase expects 1 argument", span);
                    result = BuildCharCaseCall("__builtin_Character_toLowerCase", false, AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "toString", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.toString expects 1 argument", span);
                    result = ConvertToStringExpr(AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "of", StringComparison.Ordinal) || string.Equals(methodName, "valueOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character." + methodName + " expects 1 argument", span);
                    ResolvedExpr arg = AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst);
                    if (arg.Type == EraType.Char) { result = arg; return true; }
                    if (arg.Type.IsInt32Backed) { result = new ResolvedConvertExpr(WrapIfWidening(arg, EraType.Int32), EraType.Char, ConvKind.I2C, span); return true; }
                    throw new SemanticException(string.Format("Cannot convert '{0}' to 'char'", FormatTypeName(arg.Type)), span);
                }
                if (string.Equals(methodName, "codeOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("Character.codeOf expects 1 argument", span);
                    result = new ResolvedRetagExpr(AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), EraType.Int32, span);
                    return true;
                }
                if (string.Equals(methodName, "compare", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("Character.compare expects 2 arguments", span);
                    ResolvedExpr a = AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst);
                    ResolvedExpr b = AnalyzeTypedExpr(arguments[1], scope, EraType.Char, currentType, typeSubst);
                    result = BuildNumericCompareCall("__builtin_Character_compare", EraType.Char, a, b, span);
                    return true;
                }
            }
            else if (string.Equals(typeName, "String", StringComparison.Ordinal))
            {
                if (string.Equals(methodName, "valueOf", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("String.valueOf expects 1 argument", span);
                    result = ConvertToStringExpr(AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "fromChar", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("String.fromChar expects 1 argument", span);
                    result = ConvertToStringExpr(AnalyzeTypedExpr(arguments[0], scope, EraType.Char, currentType, typeSubst), span);
                    return true;
                }
                if (string.Equals(methodName, "empty", StringComparison.Ordinal))
                {
                    if (arguments.Count != 0) throw new SemanticException("String.empty expects 0 arguments", span);
                    result = new ResolvedStringExpr(string.Empty, span);
                    return true;
                }
                if (string.Equals(methodName, "isNullOrEmpty", StringComparison.Ordinal))
                {
                    if (arguments.Count != 1) throw new SemanticException("String.isNullOrEmpty expects 1 argument", span);
                    ResolvedExpr s = AnalyzeTypedExpr(arguments[0], scope, EraType.String, currentType, typeSubst);
                    FunctionSignature helper;
                    if (!_builtinHelpers.TryGetValue("__builtin_String_isNullOrEmpty", out helper))
                    {
                        var pTypes = new List<EraType>(1); pTypes.Add(EraType.String);
                        var locals = new List<string>(1); locals.Add("s");
                        var vs = new ResolvedVarExpr(0, "s", EraType.String, span);
                        var isNull = new ResolvedBinaryExpr(BinaryOp.Eq, vs, new ResolvedNullExpr(span), EraType.Boolean, span);
                        var isZero = new ResolvedBinaryExpr(BinaryOp.Eq, new ResolvedStringLenExpr(vs, span), new ResolvedInt32Expr(0, span), EraType.Boolean, span);
                        var body = new List<ResolvedStmt>(1);
                        body.Add(new ResolvedReturnStmt(new ResolvedBinaryExpr(BinaryOp.Or, isNull, isZero, EraType.Boolean, span), span));
                        helper = GetOrBuildBuiltinHelper("__builtin_String_isNullOrEmpty", pTypes, EraType.Boolean, locals, body, span);
                    }
                    result = CallBuiltinHelper(helper, span, s);
                    return true;
                }
                if (string.Equals(methodName, "join", StringComparison.Ordinal))
                {
                    if (arguments.Count != 2) throw new SemanticException("String.join expects 2 arguments (separator, parts)", span);
                    ResolvedExpr a0 = AnalyzeValueExpr(arguments[0], scope, currentType, typeSubst);
                    ResolvedExpr a1 = AnalyzeValueExpr(arguments[1], scope, currentType, typeSubst);
                    EraType listOfStr = EraType.ListOf(EraType.String);
                    if (a0.Type == EraType.String && a1.Type.Equals(listOfStr))
                    {
                        result = MakeBinarySyscall(NativeSyscalls.StrJoin, "_str_join", a1, a0, EraType.String, span);
                        return true;
                    }
                    if (a0.Type.Equals(listOfStr) && a1.Type == EraType.String)
                    {
                        result = MakeBinarySyscall(NativeSyscalls.StrJoin, "_str_join", a0, a1, EraType.String, span);
                        return true;
                    }
                    throw new SemanticException("String.join expects (String, List<String>) or (List<String>, String)", span);
                }
            }

            throw new SemanticException(
                string.Format("Type '{0}' has no static method '{1}'", typeName, methodName),
                span);
        }
    }
}
