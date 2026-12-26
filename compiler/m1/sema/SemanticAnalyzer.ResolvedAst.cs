using System;
using System.Collections.Generic;
using Era.M1.Bytecode;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;

namespace Era.M1.Compiler.Sema
{
    public sealed class ResolvedFieldDecl
    {
        public int Index { get; private set; }
        public string Name { get; private set; }
        public EraType Type { get; private set; }
        public SourceSpan Span { get; private set; }

        public ResolvedFieldDecl(int index, string name, EraType type, SourceSpan span)
        {
            Index = index;
            Name = name;
            Type = type;
            Span = span;
        }
    }

    public sealed class ResolvedTypeDecl
    {
        public int TypeId { get; private set; }
        public string Name { get; private set; }
        public EraType Type { get; private set; }
        public List<ResolvedFieldDecl> Fields { get; private set; }
        public SourceSpan Span { get; private set; }

        public ResolvedTypeDecl(int typeId, string name, EraType type, List<ResolvedFieldDecl> fields, SourceSpan span)
        {
            TypeId = typeId;
            Name = name;
            Type = type;
            Fields = fields ?? new List<ResolvedFieldDecl>();
            Span = span;
        }
    }

    public sealed class ResolvedProgram
    {
        public List<ResolvedTypeDecl> Types { get; private set; }
        public List<ResolvedFunction> Functions { get; private set; }
        public int EntryFuncIndex { get; private set; }
        public List<Diagnostic> Diagnostics { get; private set; }

        public ResolvedProgram(List<ResolvedFunction> functions, int entryFuncIndex)
            : this(new List<ResolvedTypeDecl>(), functions, entryFuncIndex, null)
        {
        }

        public ResolvedProgram(List<ResolvedTypeDecl> types, List<ResolvedFunction> functions, int entryFuncIndex)
            : this(types, functions, entryFuncIndex, null)
        {
        }

        public ResolvedProgram(
            List<ResolvedTypeDecl> types,
            List<ResolvedFunction> functions,
            int entryFuncIndex,
            List<Diagnostic> diagnostics)
        {
            Types = types ?? new List<ResolvedTypeDecl>();
            Functions = functions ?? new List<ResolvedFunction>();
            EntryFuncIndex = entryFuncIndex;
            Diagnostics = diagnostics != null ? new List<Diagnostic>(diagnostics) : new List<Diagnostic>();
        }
    }

    public sealed class ResolvedFunction
    {
        public int Index { get; private set; }
        public string Name { get; private set; }
        public int Arity { get; private set; }
        public List<EraType> ParamTypes { get; private set; }
        public EraType ReturnType { get; private set; }
        public int LocalCount { get; private set; }
        public List<string> LocalNames { get; private set; }
        public List<ResolvedStmt> Body { get; private set; }
        public bool IsSynthesizedEntry { get; private set; }
        public List<EraType> ThrowsTypes { get; private set; }
        public int ReturnTmpSlot { get; private set; }
        public SourceSpan Span { get; private set; }

        public ResolvedFunction(
            int index,
            string name,
            int arity,
            EraType returnType,
            int localCount,
            List<string> localNames,
            List<ResolvedStmt> body,
            bool isSynthesizedEntry,
            SourceSpan span)
            : this(index, name, arity, CreateDefaultParamTypes(arity), returnType, localCount, localNames, body, isSynthesizedEntry, null, -1, span)
        {
        }

        public ResolvedFunction(
            int index,
            string name,
            int arity,
            List<EraType> paramTypes,
            EraType returnType,
            int localCount,
            List<string> localNames,
            List<ResolvedStmt> body,
            bool isSynthesizedEntry,
            SourceSpan span)
            : this(index, name, arity, paramTypes, returnType, localCount, localNames, body, isSynthesizedEntry, null, -1, span)
        {
        }

        public ResolvedFunction(
            int index,
            string name,
            int arity,
            List<EraType> paramTypes,
            EraType returnType,
            int localCount,
            List<string> localNames,
            List<ResolvedStmt> body,
            bool isSynthesizedEntry,
            List<EraType> throwsTypes,
            int returnTmpSlot,
            SourceSpan span)
        {
            Index = index;
            Name = name;
            Arity = arity;
            ParamTypes = paramTypes ?? CreateDefaultParamTypes(arity);
            ReturnType = returnType;
            LocalCount = localCount;
            LocalNames = localNames ?? new List<string>();
            Body = body ?? new List<ResolvedStmt>();
            IsSynthesizedEntry = isSynthesizedEntry;
            ThrowsTypes = throwsTypes ?? new List<EraType>();
            ReturnTmpSlot = returnTmpSlot;
            Span = span;
        }

        private static List<EraType> CreateDefaultParamTypes(int arity)
        {
            var list = new List<EraType>(Math.Max(0, arity));
            for (int i = 0; i < arity; i++)
            {
                list.Add(EraType.Int32);
            }
            return list;
        }
    }

    public abstract class ResolvedStmt
    {
        public SourceSpan Span { get; private set; }

        protected ResolvedStmt(SourceSpan span)
        {
            Span = span;
        }
    }

    public sealed class ResolvedReturnStmt : ResolvedStmt
    {
        public ResolvedExpr Value { get; private set; }

        public ResolvedReturnStmt(ResolvedExpr value, SourceSpan span)
            : base(span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedPrintStmt : ResolvedStmt
    {
        public ResolvedExpr Expr { get; private set; }

        public ResolvedPrintStmt(ResolvedExpr expr, SourceSpan span)
            : base(span)
        {
            Expr = expr;
        }
    }

    public sealed class ResolvedAssignStmt : ResolvedStmt
    {
        public int TargetSlot { get; private set; }
        public string Name { get; private set; }
        public ResolvedExpr Value { get; private set; }

        public ResolvedAssignStmt(int targetSlot, string name, ResolvedExpr value, SourceSpan span)
            : base(span)
        {
            TargetSlot = targetSlot;
            Name = name;
            Value = value;
        }
    }

    public sealed class ResolvedExprStmt : ResolvedStmt
    {
        public ResolvedExpr Expr { get; private set; }

        public ResolvedExprStmt(ResolvedExpr expr, SourceSpan span)
            : base(span)
        {
            Expr = expr;
        }
    }

    public sealed class ResolvedIfStmt : ResolvedStmt
    {
        public ResolvedExpr Condition { get; private set; }
        public List<ResolvedStmt> ThenBody { get; private set; }
        public List<ResolvedStmt> ElseBody { get; private set; }
        public bool ThenTerminates { get; private set; }
        public bool ElseTerminates { get; private set; }

        public ResolvedIfStmt(
            ResolvedExpr condition,
            List<ResolvedStmt> thenBody,
            List<ResolvedStmt> elseBody,
            bool thenTerminates,
            bool elseTerminates,
            SourceSpan span)
            : base(span)
        {
            Condition = condition;
            ThenBody = thenBody ?? new List<ResolvedStmt>();
            ElseBody = elseBody;
            ThenTerminates = thenTerminates;
            ElseTerminates = elseTerminates;
        }
    }

    public sealed class ResolvedLoopStmt : ResolvedStmt
    {
        public ResolvedStmt Init { get; private set; }
        public ResolvedExpr Condition { get; private set; }
        public ResolvedStmt Update { get; private set; }
        public List<ResolvedStmt> Body { get; private set; }

        public ResolvedLoopStmt(
            ResolvedStmt init,
            ResolvedExpr condition,
            ResolvedStmt update,
            List<ResolvedStmt> body,
            SourceSpan span)
            : base(span)
        {
            Init = init;
            Condition = condition;
            Update = update;
            Body = body ?? new List<ResolvedStmt>();
        }
    }

    public sealed class ResolvedBreakStmt : ResolvedStmt
    {
        public ResolvedBreakStmt(SourceSpan span)
            : base(span)
        {
        }
    }

    public sealed class ResolvedContinueStmt : ResolvedStmt
    {
        public ResolvedContinueStmt(SourceSpan span)
            : base(span)
        {
        }
    }

    public sealed class ResolvedSetFieldStmt : ResolvedStmt
    {
        public ResolvedExpr TargetObject { get; private set; }
        public int FieldIndex { get; private set; }
        public string FieldName { get; private set; }
        public EraType FieldType { get; private set; }
        public ResolvedExpr Value { get; private set; }

        public ResolvedSetFieldStmt(
            ResolvedExpr targetObject,
            int fieldIndex,
            string fieldName,
            EraType fieldType,
            ResolvedExpr value,
            SourceSpan span)
            : base(span)
        {
            TargetObject = targetObject;
            FieldIndex = fieldIndex;
            FieldName = fieldName;
            FieldType = fieldType;
            Value = value;
        }
    }

    public sealed class ResolvedThrowStmt : ResolvedStmt
    {
        public ResolvedExpr Value { get; private set; }

        public ResolvedThrowStmt(ResolvedExpr value, SourceSpan span)
            : base(span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedCatchClause
    {
        public EraType CatchType { get; private set; }
        public List<int> CatchTypeIds { get; private set; }
        public int CatchSlot { get; private set; }
        public string CatchVarName { get; private set; }
        public List<ResolvedStmt> Body { get; private set; }
        public bool Terminates { get; private set; }
        public SourceSpan Span { get; private set; }

        public ResolvedCatchClause(
            EraType catchType,
            List<int> catchTypeIds,
            int catchSlot,
            string catchVarName,
            List<ResolvedStmt> body,
            bool terminates,
            SourceSpan span)
        {
            CatchType = catchType;
            CatchTypeIds = catchTypeIds ?? new List<int>();
            CatchSlot = catchSlot;
            CatchVarName = catchVarName ?? string.Empty;
            Body = body ?? new List<ResolvedStmt>();
            Terminates = terminates;
            Span = span;
        }
    }

    public sealed class ResolvedTryStmt : ResolvedStmt
    {
        public List<ResolvedStmt> TryBody { get; private set; }
        public bool TryTerminates { get; private set; }
        public List<ResolvedCatchClause> Catches { get; private set; }
        public List<ResolvedStmt> FinallyBody { get; private set; }
        public bool FinallyTerminates { get; private set; }
        public int FinallyExSlot { get; private set; }
        public bool Terminates { get; private set; }

        public ResolvedTryStmt(
            List<ResolvedStmt> tryBody,
            bool tryTerminates,
            List<ResolvedCatchClause> catches,
            List<ResolvedStmt> finallyBody,
            bool finallyTerminates,
            int finallyExSlot,
            bool terminates,
            SourceSpan span)
            : base(span)
        {
            TryBody = tryBody ?? new List<ResolvedStmt>();
            TryTerminates = tryTerminates;
            Catches = catches ?? new List<ResolvedCatchClause>();
            FinallyBody = finallyBody;
            FinallyTerminates = finallyTerminates;
            FinallyExSlot = finallyExSlot;
            Terminates = terminates;
        }
    }

    public abstract class ResolvedExpr
    {
        public EraType Type { get; private set; }
        public SourceSpan Span { get; private set; }

        protected ResolvedExpr(EraType type, SourceSpan span)
        {
            Type = type;
            Span = span;
        }
    }

    public sealed class ResolvedByteExpr : ResolvedExpr
    {
        public sbyte Value { get; private set; }

        public ResolvedByteExpr(sbyte value, SourceSpan span)
            : base(EraType.Byte, span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedShortExpr : ResolvedExpr
    {
        public short Value { get; private set; }

        public ResolvedShortExpr(short value, SourceSpan span)
            : base(EraType.Short, span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedCharExpr : ResolvedExpr
    {
        public char Value { get; private set; }

        public ResolvedCharExpr(char value, SourceSpan span)
            : base(EraType.Char, span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedRetagExpr : ResolvedExpr
    {
        public ResolvedExpr Operand { get; private set; }

        public ResolvedRetagExpr(ResolvedExpr operand, EraType targetType, SourceSpan span)
            : base(targetType, span)
        {
            Operand = operand;
        }
    }

    public sealed class ResolvedInt32Expr : ResolvedExpr
    {
        public int Value { get; private set; }

        public ResolvedInt32Expr(int value, SourceSpan span)
            : base(EraType.Int32, span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedInt64Expr : ResolvedExpr
    {
        public long Value { get; private set; }

        public ResolvedInt64Expr(long value, SourceSpan span)
            : base(EraType.Int64, span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedFloat32Expr : ResolvedExpr
    {
        public float Value { get; private set; }

        public ResolvedFloat32Expr(float value, SourceSpan span)
            : base(EraType.Float32, span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedNumberExpr : ResolvedExpr
    {
        public double Value { get; private set; }

        public ResolvedNumberExpr(double value, SourceSpan span)
            : base(EraType.Double, span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedBoolExpr : ResolvedExpr
    {
        public bool Value { get; private set; }

        public ResolvedBoolExpr(bool value, SourceSpan span)
            : base(EraType.Boolean, span)
        {
            Value = value;
        }
    }

    public sealed class ResolvedConvertExpr : ResolvedExpr
    {
        public ResolvedExpr Operand { get; private set; }
        public ConvKind Conversion { get; private set; }

        public ResolvedConvertExpr(ResolvedExpr operand, EraType targetType, ConvKind conversion, SourceSpan span)
            : base(targetType, span)
        {
            Operand = operand;
            Conversion = conversion;
        }
    }

    public sealed class ResolvedTernaryExpr : ResolvedExpr
    {
        public ResolvedExpr Condition { get; private set; }
        public ResolvedExpr ThenExpr { get; private set; }
        public ResolvedExpr ElseExpr { get; private set; }

        public ResolvedTernaryExpr(
            ResolvedExpr condition,
            ResolvedExpr thenExpr,
            ResolvedExpr elseExpr,
            EraType resultType,
            SourceSpan span)
            : base(resultType, span)
        {
            Condition = condition;
            ThenExpr = thenExpr;
            ElseExpr = elseExpr;
        }
    }

    public sealed class ResolvedVarExpr : ResolvedExpr
    {
        public int Slot { get; private set; }
        public string Name { get; private set; }

        public ResolvedVarExpr(int slot, string name, SourceSpan span)
            : this(slot, name, EraType.Int32, span)
        {
        }

        public ResolvedVarExpr(int slot, string name, EraType type, SourceSpan span)
            : base(type, span)
        {
            Slot = slot;
            Name = name;
        }
    }

    public sealed class ResolvedCaptureExpr : ResolvedExpr
    {
        public int CaptureIndex { get; private set; }
        public string Name { get; private set; }

        public ResolvedCaptureExpr(int captureIndex, string name, EraType type, SourceSpan span)
            : base(type, span)
        {
            CaptureIndex = captureIndex;
            Name = name;
        }
    }

    public sealed class ResolvedUnaryExpr : ResolvedExpr
    {
        public UnaryOp Op { get; private set; }
        public ResolvedExpr Operand { get; private set; }

        public ResolvedUnaryExpr(UnaryOp op, ResolvedExpr operand, SourceSpan span)
            : this(op, operand, op == UnaryOp.Not ? EraType.Boolean : operand.Type, span)
        {
        }

        public ResolvedUnaryExpr(UnaryOp op, ResolvedExpr operand, EraType type, SourceSpan span)
            : base(type, span)
        {
            Op = op;
            Operand = operand;
        }
    }

    public sealed class ResolvedBinaryExpr : ResolvedExpr
    {
        public BinaryOp Op { get; private set; }
        public ResolvedExpr Left { get; private set; }
        public ResolvedExpr Right { get; private set; }

        public ResolvedBinaryExpr(BinaryOp op, ResolvedExpr left, ResolvedExpr right, SourceSpan span)
            : this(op, left, right, left.Type, span)
        {
        }

        public ResolvedBinaryExpr(BinaryOp op, ResolvedExpr left, ResolvedExpr right, EraType type, SourceSpan span)
            : base(type, span)
        {
            Op = op;
            Left = left;
            Right = right;
        }
    }

    public sealed class ResolvedCallExpr : ResolvedExpr
    {
        public int FunctionIndex { get; private set; }
        public string Callee { get; private set; }
        public List<ResolvedExpr> Arguments { get; private set; }

        public ResolvedCallExpr(
            int functionIndex,
            string callee,
            List<ResolvedExpr> arguments,
            EraType returnType,
            SourceSpan span)
            : base(returnType, span)
        {
            FunctionIndex = functionIndex;
            Callee = callee;
            Arguments = arguments ?? new List<ResolvedExpr>();
        }
    }

    public sealed class ResolvedSyscallExpr : ResolvedExpr
    {
        public ushort SyscallId { get; private set; }
        public string SyscallName { get; private set; }
        public List<ResolvedExpr> Arguments { get; private set; }

        public ResolvedSyscallExpr(
            ushort syscallId,
            string syscallName,
            List<ResolvedExpr> arguments,
            EraType returnType,
            SourceSpan span)
            : base(returnType, span)
        {
            SyscallId = syscallId;
            SyscallName = syscallName;
            Arguments = arguments ?? new List<ResolvedExpr>();
        }
    }

    public sealed class ResolvedLambdaExpr : ResolvedExpr
    {
        public int FunctionIndex { get; private set; }
        public List<ResolvedExpr> Captures { get; private set; }

        public ResolvedLambdaExpr(
            int functionIndex,
            List<ResolvedExpr> captures,
            EraType fnType,
            SourceSpan span)
            : base(fnType, span)
        {
            FunctionIndex = functionIndex;
            Captures = captures ?? new List<ResolvedExpr>();
        }
    }

    public sealed class ResolvedInvokeExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public List<ResolvedExpr> Arguments { get; private set; }

        public ResolvedInvokeExpr(
            ResolvedExpr target,
            List<ResolvedExpr> arguments,
            EraType returnType,
            SourceSpan span)
            : base(returnType, span)
        {
            Target = target;
            Arguments = arguments ?? new List<ResolvedExpr>();
        }
    }

    public sealed class ResolvedStringExpr : ResolvedExpr
    {
        public string Value { get; private set; }

        public ResolvedStringExpr(string value, SourceSpan span)
            : base(EraType.String, span)
        {
            Value = value ?? string.Empty;
        }
    }

    public sealed class ResolvedNullExpr : ResolvedExpr
    {
        public ResolvedNullExpr(SourceSpan span)
            : base(EraType.Null, span)
        {
        }
    }

    public sealed class ResolvedNewListExpr : ResolvedExpr
    {
        public ResolvedNewListExpr(EraType listType, SourceSpan span)
            : base(listType, span)
        {
        }
    }

    public sealed class ResolvedListLiteralExpr : ResolvedExpr
    {
        public List<ResolvedExpr> Elements { get; private set; }
        public EraType ElementType { get; private set; }
        public EraType ListType { get { return Type; } }

        public ResolvedListLiteralExpr(List<ResolvedExpr> elements, EraType elementType, SourceSpan span)
            : base(EraType.ListOf(elementType), span)
        {
            Elements = elements ?? new List<ResolvedExpr>();
            ElementType = elementType;
        }
    }

    public sealed class ResolvedTypeCheckExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public int TargetTypeId { get; private set; }
        public string TargetTypeName { get; private set; }
        public bool IsCast { get; private set; }

        public ResolvedTypeCheckExpr(
            ResolvedExpr target,
            int targetTypeId,
            string targetTypeName,
            bool isCast,
            EraType resultType,
            SourceSpan span)
            : base(resultType, span)
        {
            Target = target;
            TargetTypeId = targetTypeId;
            TargetTypeName = targetTypeName ?? string.Empty;
            IsCast = isCast;
        }
    }

    public sealed class ResolvedNewObjectExpr : ResolvedExpr
    {
        public int TypeId { get; private set; }
        public string TypeName { get; private set; }
        public int CtorFuncIndex { get; private set; }
        public List<ResolvedExpr> Arguments { get; private set; }

        public ResolvedNewObjectExpr(
            int typeId,
            string typeName,
            int ctorFuncIndex,
            List<ResolvedExpr> arguments,
            EraType objectType,
            SourceSpan span)
            : base(objectType, span)
        {
            TypeId = typeId;
            TypeName = typeName;
            CtorFuncIndex = ctorFuncIndex;
            Arguments = arguments ?? new List<ResolvedExpr>();
        }
    }

    public sealed class ResolvedGetFieldExpr : ResolvedExpr
    {
        public ResolvedExpr TargetObject { get; private set; }
        public int FieldIndex { get; private set; }
        public string FieldName { get; private set; }

        public ResolvedGetFieldExpr(
            ResolvedExpr targetObject,
            int fieldIndex,
            string fieldName,
            EraType fieldType,
            SourceSpan span)
            : base(fieldType, span)
        {
            TargetObject = targetObject;
            FieldIndex = fieldIndex;
            FieldName = fieldName;
        }
    }

    public sealed class ResolvedStringLenExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }

        public ResolvedStringLenExpr(ResolvedExpr target, SourceSpan span)
            : base(EraType.Int32, span)
        {
            Target = target;
        }
    }

    public sealed class ResolvedStringByteAtExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public ResolvedExpr Index { get; private set; }

        public ResolvedStringByteAtExpr(ResolvedExpr target, ResolvedExpr index, SourceSpan span)
            : base(EraType.Int32, span)
        {
            Target = target;
            Index = index;
        }
    }

    public sealed class ResolvedStringSliceExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public ResolvedExpr Start { get; private set; }
        public ResolvedExpr Length { get; private set; }

        public ResolvedStringSliceExpr(ResolvedExpr target, ResolvedExpr start, ResolvedExpr length, SourceSpan span)
            : base(EraType.String, span)
        {
            Target = target;
            Start = start;
            Length = length;
        }
    }

    public sealed class ResolvedStringSubstringExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public ResolvedExpr Start { get; private set; }
        public ResolvedExpr End { get; private set; }

        public ResolvedStringSubstringExpr(ResolvedExpr target, ResolvedExpr start, ResolvedExpr end, SourceSpan span)
            : base(EraType.String, span)
        {
            Target = target;
            Start = start;
            End = end;
        }
    }

    public sealed class ResolvedStringEndsWithExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public ResolvedExpr Suffix { get; private set; }

        public ResolvedStringEndsWithExpr(ResolvedExpr target, ResolvedExpr suffix, SourceSpan span)
            : base(EraType.Boolean, span)
        {
            Target = target;
            Suffix = suffix;
        }
    }

    public sealed class ResolvedListLenExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }

        public ResolvedListLenExpr(ResolvedExpr target, SourceSpan span)
            : base(EraType.Int32, span)
        {
            Target = target;
        }
    }

    public sealed class ResolvedListAddExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public ResolvedExpr Item { get; private set; }
        public EraType ElementType { get; private set; }

        public ResolvedListAddExpr(ResolvedExpr target, ResolvedExpr item, EraType elementType, SourceSpan span)
            : base(EraType.Void, span)
        {
            Target = target;
            Item = item;
            ElementType = elementType;
        }
    }

    public sealed class ResolvedListGetExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public ResolvedExpr Index { get; private set; }

        public ResolvedListGetExpr(ResolvedExpr target, ResolvedExpr index, EraType elementType, SourceSpan span)
            : base(elementType, span)
        {
            Target = target;
            Index = index;
        }
    }

    public sealed class ResolvedListSetExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public ResolvedExpr Index { get; private set; }
        public ResolvedExpr Value { get; private set; }
        public EraType ElementType { get; private set; }

        public ResolvedListSetExpr(ResolvedExpr target, ResolvedExpr index, ResolvedExpr value, EraType elementType, SourceSpan span)
            : base(EraType.Void, span)
        {
            Target = target;
            Index = index;
            Value = value;
            ElementType = elementType;
        }
    }

    public sealed class ResolvedListInsertExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public ResolvedExpr Index { get; private set; }
        public ResolvedExpr Value { get; private set; }
        public EraType ElementType { get; private set; }

        public ResolvedListInsertExpr(ResolvedExpr target, ResolvedExpr index, ResolvedExpr value, EraType elementType, SourceSpan span)
            : base(EraType.Void, span)
        {
            Target = target;
            Index = index;
            Value = value;
            ElementType = elementType;
        }
    }

    public sealed class ResolvedListIndexOfExpr : ResolvedExpr
    {
        public ResolvedExpr Target { get; private set; }
        public ResolvedExpr Item { get; private set; }
        public EraType ElementType { get; private set; }

        public ResolvedListIndexOfExpr(ResolvedExpr target, ResolvedExpr item, EraType elementType, SourceSpan span)
            : base(EraType.Int32, span)
        {
            Target = target;
            Item = item;
            ElementType = elementType;
        }
    }
}
