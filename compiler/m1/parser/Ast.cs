using System;
using System.Collections.Generic;
using Era.M1.Compiler.Lexer;

namespace Era.M1.Compiler.Parser
{
    public enum UnaryOp
    {
        Plus,
        Minus,
        Not
    }

    public enum BinaryOp
    {
        Add,
        Sub,
        Mul,
        Div,
        Mod,
        Eq,
        Ne,
        Lt,
        Le,
        Gt,
        Ge,
        And,
        Or
    }

    public enum TypeRefKind
    {
        Named,
        Generic,
        Function
    }

    public sealed class TypeRefNode
    {
        public TypeRefKind Kind { get; private set; }
        public string Name { get; private set; }
        public List<TypeRefNode> TypeArgs { get; private set; }
        public List<TypeRefNode> ParamTypes { get; private set; }
        public TypeRefNode ReturnType { get; private set; }
        public SourceSpan Span { get; private set; }

        public TypeRefNode(string name, SourceSpan span)
        {
            Kind = TypeRefKind.Named;
            Name = name ?? string.Empty;
            TypeArgs = new List<TypeRefNode>();
            ParamTypes = new List<TypeRefNode>();
            ReturnType = null;
            Span = span;
        }

        public TypeRefNode(string name, List<TypeRefNode> typeArgs, SourceSpan span)
        {
            Kind = (typeArgs != null && typeArgs.Count > 0) ? TypeRefKind.Generic : TypeRefKind.Named;
            Name = name ?? string.Empty;
            TypeArgs = typeArgs ?? new List<TypeRefNode>();
            ParamTypes = new List<TypeRefNode>();
            ReturnType = null;
            Span = span;
        }

        public TypeRefNode(List<TypeRefNode> paramTypes, TypeRefNode returnType, SourceSpan span)
        {
            Kind = TypeRefKind.Function;
            Name = string.Empty;
            TypeArgs = new List<TypeRefNode>();
            ParamTypes = paramTypes ?? new List<TypeRefNode>();
            ReturnType = returnType ?? new TypeRefNode("void", span);
            Span = span;
        }

        public static TypeRefNode FromStringName(string typeName, SourceSpan span)
        {
            if (string.IsNullOrEmpty(typeName))
            {
                return new TypeRefNode("void", span);
            }
            if (typeName.StartsWith("List<", StringComparison.Ordinal) && typeName.EndsWith(">", StringComparison.Ordinal))
            {
                string inner = typeName.Substring(5, typeName.Length - 6);
                var args = new List<TypeRefNode>(1);
                args.Add(FromStringName(inner, span));
                return new TypeRefNode("List", args, span);
            }
            return new TypeRefNode(typeName, span);
        }

        public string ToFormattedName()
        {
            if (Kind == TypeRefKind.Function)
            {
                var pStr = new string[ParamTypes.Count];
                for (int i = 0; i < ParamTypes.Count; i++)
                {
                    pStr[i] = ParamTypes[i].ToFormattedName();
                }
                return "(" + string.Join(", ", pStr) + ") -> " + (ReturnType != null ? ReturnType.ToFormattedName() : "void");
            }
            if (Kind == TypeRefKind.Generic && TypeArgs.Count > 0)
            {
                var aStr = new string[TypeArgs.Count];
                for (int i = 0; i < TypeArgs.Count; i++)
                {
                    aStr[i] = TypeArgs[i].ToFormattedName();
                }
                return Name + "<" + string.Join(", ", aStr) + ">";
            }
            return Name;
        }
    }

    public sealed class UseDeclNode
    {
        public string ModuleSpec { get; private set; }
        public bool IsPathLiteral { get; private set; }
        public SourceSpan Span { get; private set; }

        public UseDeclNode(string moduleSpec, bool isPathLiteral, SourceSpan span)
        {
            ModuleSpec = moduleSpec ?? string.Empty;
            IsPathLiteral = isPathLiteral;
            Span = span;
        }
    }

    public enum MemberVisibility
    {
        Public = 0,
        Protected = 1,
        Private = 2
    }

    public sealed class InterfaceMethodDeclNode
    {
        public string Name { get; private set; }
        public List<ParamDecl> Params { get; private set; }
        public TypeRefNode ReturnTypeRef { get; private set; }
        public bool HasExplicitReturnType { get; private set; }
        public SourceSpan Span { get; private set; }

        public InterfaceMethodDeclNode(
            string name,
            List<ParamDecl> parameters,
            TypeRefNode returnTypeRef,
            bool hasExplicitReturnType,
            SourceSpan span)
        {
            Name = name ?? string.Empty;
            Params = parameters ?? new List<ParamDecl>();
            ReturnTypeRef = returnTypeRef;
            HasExplicitReturnType = hasExplicitReturnType;
            Span = span;
        }
    }

    public sealed class InterfaceDeclNode
    {
        public string Name { get; private set; }
        public List<string> TypeParams { get; private set; }
        public List<InterfaceMethodDeclNode> Methods { get; private set; }
        public SourceSpan Span { get; private set; }

        public InterfaceDeclNode(
            string name,
            List<string> typeParams,
            List<InterfaceMethodDeclNode> methods,
            SourceSpan span)
        {
            Name = name ?? string.Empty;
            TypeParams = typeParams ?? new List<string>();
            Methods = methods ?? new List<InterfaceMethodDeclNode>();
            Span = span;
        }
    }

    public sealed class EnumMemberNode
    {
        public string Name { get; private set; }
        public int Ordinal { get; private set; }
        public SourceSpan Span { get; private set; }

        public EnumMemberNode(string name, int ordinal, SourceSpan span)
        {
            Name = name ?? string.Empty;
            Ordinal = ordinal;
            Span = span;
        }
    }

    public sealed class EnumDeclNode
    {
        public string Name { get; private set; }
        public List<EnumMemberNode> Members { get; private set; }
        public SourceSpan Span { get; private set; }

        public EnumDeclNode(string name, List<EnumMemberNode> members, SourceSpan span)
        {
            Name = name ?? string.Empty;
            Members = members ?? new List<EnumMemberNode>();
            Span = span;
        }
    }

    public sealed class ProgramNode
    {
        public List<UseDeclNode> Uses { get; private set; }
        public List<InterfaceDeclNode> Interfaces { get; private set; }
        public List<EnumDeclNode> Enums { get; private set; }
        public List<TypeDeclNode> Types { get; private set; }
        public List<FunctionDeclNode> Functions { get; private set; }
        public List<StmtNode> TopLevelStatements { get; private set; }
        public SourceSpan Span { get; private set; }

        public ProgramNode(List<FunctionDeclNode> functions, List<StmtNode> topLevelStatements, SourceSpan span)
            : this(new List<UseDeclNode>(), new List<TypeDeclNode>(), functions, topLevelStatements, span)
        {
        }

        public ProgramNode(
            List<TypeDeclNode> types,
            List<FunctionDeclNode> functions,
            List<StmtNode> topLevelStatements,
            SourceSpan span)
            : this(new List<UseDeclNode>(), types, functions, topLevelStatements, span)
        {
        }

        public ProgramNode(
            List<UseDeclNode> uses,
            List<TypeDeclNode> types,
            List<FunctionDeclNode> functions,
            List<StmtNode> topLevelStatements,
            SourceSpan span)
            : this(uses, new List<InterfaceDeclNode>(), new List<EnumDeclNode>(), types, functions, topLevelStatements, span)
        {
        }

        public ProgramNode(
            List<UseDeclNode> uses,
            List<InterfaceDeclNode> interfaces,
            List<EnumDeclNode> enums,
            List<TypeDeclNode> types,
            List<FunctionDeclNode> functions,
            List<StmtNode> topLevelStatements,
            SourceSpan span)
        {
            Uses = uses ?? new List<UseDeclNode>();
            Interfaces = interfaces ?? new List<InterfaceDeclNode>();
            Enums = enums ?? new List<EnumDeclNode>();
            Types = types ?? new List<TypeDeclNode>();
            Functions = functions ?? new List<FunctionDeclNode>();
            TopLevelStatements = topLevelStatements ?? new List<StmtNode>();
            Span = span;
        }
    }

    public sealed class FieldDeclNode
    {
        public string Name { get; private set; }
        public string TypeName { get; private set; }
        public TypeRefNode TypeRef { get; private set; }
        public ExprNode Initializer { get; private set; }
        public MemberVisibility Visibility { get; private set; }
        public SourceSpan Span { get; private set; }

        public FieldDeclNode(string name, string typeName, SourceSpan span)
            : this(name, TypeRefNode.FromStringName(typeName, span), null, MemberVisibility.Public, span)
        {
        }

        public FieldDeclNode(string name, TypeRefNode typeRef, SourceSpan span)
            : this(name, typeRef, null, MemberVisibility.Public, span)
        {
        }

        public FieldDeclNode(string name, TypeRefNode typeRef, ExprNode initializer, SourceSpan span)
            : this(name, typeRef, initializer, MemberVisibility.Public, span)
        {
        }

        public FieldDeclNode(string name, TypeRefNode typeRef, ExprNode initializer, MemberVisibility visibility, SourceSpan span)
        {
            Name = name;
            TypeRef = typeRef;
            TypeName = typeRef != null ? typeRef.ToFormattedName() : string.Empty;
            Initializer = initializer;
            Visibility = visibility;
            Span = span;
        }
    }

    public sealed class StaticFieldDeclNode
    {
        public string Name { get; private set; }
        public TypeRefNode TypeRef { get; private set; }
        public ExprNode Value { get; private set; }
        public MemberVisibility Visibility { get; private set; }
        public SourceSpan Span { get; private set; }

        public StaticFieldDeclNode(string name, TypeRefNode typeRef, ExprNode value, SourceSpan span)
            : this(name, typeRef, value, MemberVisibility.Public, span)
        {
        }

        public StaticFieldDeclNode(string name, TypeRefNode typeRef, ExprNode value, MemberVisibility visibility, SourceSpan span)
        {
            Name = name;
            TypeRef = typeRef;
            Value = value;
            Visibility = visibility;
            Span = span;
        }
    }

    public sealed class ConstructorDeclNode
    {
        public string TypeName { get; private set; }
        public List<ParamDecl> Params { get; private set; }
        public List<TypeRefNode> ThrowsTypes { get; private set; }
        public List<StmtNode> Body { get; private set; }
        public MemberVisibility Visibility { get; private set; }
        public SourceSpan Span { get; private set; }

        public ConstructorDeclNode(string typeName, List<ParamDecl> parameters, List<StmtNode> body, SourceSpan span)
            : this(typeName, parameters, new List<TypeRefNode>(), body, MemberVisibility.Public, span)
        {
        }

        public ConstructorDeclNode(
            string typeName,
            List<ParamDecl> parameters,
            List<TypeRefNode> throwsTypes,
            List<StmtNode> body,
            SourceSpan span)
            : this(typeName, parameters, throwsTypes, body, MemberVisibility.Public, span)
        {
        }

        public ConstructorDeclNode(
            string typeName,
            List<ParamDecl> parameters,
            List<TypeRefNode> throwsTypes,
            List<StmtNode> body,
            MemberVisibility visibility,
            SourceSpan span)
        {
            TypeName = typeName;
            Params = parameters ?? new List<ParamDecl>();
            ThrowsTypes = throwsTypes ?? new List<TypeRefNode>();
            Body = body ?? new List<StmtNode>();
            Visibility = visibility;
            Span = span;
        }
    }

    public sealed class TypeDeclNode
    {
        public string Name { get; private set; }
        public List<string> TypeParams { get; private set; }
        public Dictionary<string, string> TypeConstraints { get; private set; }
        public string BaseTypeName { get; private set; }
        public bool IsAbstract { get; private set; }
        public bool IsFinal { get; private set; }
        public List<TypeRefNode> ImplementedInterfaces { get; private set; }
        public List<FieldDeclNode> Fields { get; private set; }
        public List<StaticFieldDeclNode> StaticFields { get; private set; }
        public List<ConstructorDeclNode> Constructors { get; private set; }
        public List<FunctionDeclNode> Methods { get; private set; }
        public SourceSpan Span { get; private set; }

        public TypeDeclNode(
            string name,
            List<FieldDeclNode> fields,
            List<ConstructorDeclNode> constructors,
            List<FunctionDeclNode> methods,
            SourceSpan span)
            : this(name, new List<string>(), new List<TypeRefNode>(), fields, new List<StaticFieldDeclNode>(), constructors, methods, null, false, false, span)
        {
        }

        public TypeDeclNode(
            string name,
            List<string> typeParams,
            List<FieldDeclNode> fields,
            List<StaticFieldDeclNode> staticFields,
            List<ConstructorDeclNode> constructors,
            List<FunctionDeclNode> methods,
            SourceSpan span)
            : this(name, typeParams, new List<TypeRefNode>(), fields, staticFields, constructors, methods, null, false, false, span)
        {
        }

        public TypeDeclNode(
            string name,
            List<string> typeParams,
            List<TypeRefNode> implementedInterfaces,
            List<FieldDeclNode> fields,
            List<StaticFieldDeclNode> staticFields,
            List<ConstructorDeclNode> constructors,
            List<FunctionDeclNode> methods,
            SourceSpan span)
            : this(name, typeParams, implementedInterfaces, fields, staticFields, constructors, methods, null, false, false, span)
        {
        }

        public TypeDeclNode(
            string name,
            List<string> typeParams,
            List<TypeRefNode> implementedInterfaces,
            List<FieldDeclNode> fields,
            List<StaticFieldDeclNode> staticFields,
            List<ConstructorDeclNode> constructors,
            List<FunctionDeclNode> methods,
            string baseTypeName,
            bool isAbstract,
            bool isFinal,
            SourceSpan span)
        {
            Name = name;
            TypeParams = typeParams ?? new List<string>();
            TypeConstraints = new Dictionary<string, string>(StringComparer.Ordinal);
            BaseTypeName = baseTypeName;
            IsAbstract = isAbstract;
            IsFinal = isFinal;
            ImplementedInterfaces = implementedInterfaces ?? new List<TypeRefNode>();
            Fields = fields ?? new List<FieldDeclNode>();
            StaticFields = staticFields ?? new List<StaticFieldDeclNode>();
            Constructors = constructors ?? new List<ConstructorDeclNode>();
            Methods = methods ?? new List<FunctionDeclNode>();
            Span = span;
        }
    }

    public sealed class ParamDecl
    {
        public string Name { get; private set; }
        public string TypeName { get; private set; }
        public TypeRefNode TypeRef { get; private set; }
        public bool HasExplicitType { get; private set; }
        public SourceSpan Span { get; private set; }

        public ParamDecl(string name, string typeName, bool hasExplicitType, SourceSpan span)
            : this(name, TypeRefNode.FromStringName(typeName, span), hasExplicitType, span)
        {
        }

        public ParamDecl(string name, TypeRefNode typeRef, bool hasExplicitType, SourceSpan span)
        {
            Name = name;
            TypeRef = typeRef;
            TypeName = typeRef != null ? typeRef.ToFormattedName() : "int";
            HasExplicitType = hasExplicitType;
            Span = span;
        }
    }

    public sealed class FunctionDeclNode
    {
        public string Name { get; private set; }
        public List<string> TypeParams { get; private set; }
        public Dictionary<string, string> TypeConstraints { get; private set; }
        public List<ParamDecl> Params { get; private set; }
        public string ReturnTypeName { get; private set; }
        public TypeRefNode ReturnTypeRef { get; private set; }
        public bool HasExplicitReturnType { get; private set; }
        public List<TypeRefNode> ThrowsTypes { get; private set; }
        public List<StmtNode> Body { get; private set; }
        public bool IsBraced { get; private set; }
        public bool IsStatic { get; private set; }
        public MemberVisibility Visibility { get; private set; }
        public bool IsOverride { get; private set; }
        public bool IsAbstract { get; private set; }
        public bool IsFinal { get; private set; }
        public SourceSpan Span { get; private set; }

        public FunctionDeclNode(
            string name,
            List<ParamDecl> parameters,
            string returnTypeName,
            bool hasExplicitReturnType,
            List<StmtNode> body,
            bool isBraced,
            SourceSpan span)
            : this(name, new List<string>(), parameters, TypeRefNode.FromStringName(returnTypeName, span), hasExplicitReturnType, new List<TypeRefNode>(), body, isBraced, false, span)
        {
        }

        public FunctionDeclNode(
            string name,
            List<string> typeParams,
            List<ParamDecl> parameters,
            TypeRefNode returnTypeRef,
            bool hasExplicitReturnType,
            List<StmtNode> body,
            bool isBraced,
            bool isStatic,
            SourceSpan span)
            : this(name, typeParams, parameters, returnTypeRef, hasExplicitReturnType, new List<TypeRefNode>(), body, isBraced, isStatic, span)
        {
        }

        public FunctionDeclNode(
            string name,
            List<string> typeParams,
            List<ParamDecl> parameters,
            TypeRefNode returnTypeRef,
            bool hasExplicitReturnType,
            List<TypeRefNode> throwsTypes,
            List<StmtNode> body,
            bool isBraced,
            bool isStatic,
            SourceSpan span)
            : this(name, typeParams, parameters, returnTypeRef, hasExplicitReturnType, throwsTypes, body, isBraced, isStatic, MemberVisibility.Public, span)
        {
        }

        public FunctionDeclNode(
            string name,
            List<string> typeParams,
            List<ParamDecl> parameters,
            TypeRefNode returnTypeRef,
            bool hasExplicitReturnType,
            List<TypeRefNode> throwsTypes,
            List<StmtNode> body,
            bool isBraced,
            bool isStatic,
            MemberVisibility visibility,
            SourceSpan span)
            : this(name, typeParams, parameters, returnTypeRef, hasExplicitReturnType, throwsTypes, body, isBraced, isStatic, visibility, false, false, false, span)
        {
        }

        public FunctionDeclNode(
            string name,
            List<string> typeParams,
            List<ParamDecl> parameters,
            TypeRefNode returnTypeRef,
            bool hasExplicitReturnType,
            List<TypeRefNode> throwsTypes,
            List<StmtNode> body,
            bool isBraced,
            bool isStatic,
            MemberVisibility visibility,
            bool isOverride,
            bool isAbstract,
            bool isFinal,
            SourceSpan span)
        {
            Name = name;
            TypeParams = typeParams ?? new List<string>();
            TypeConstraints = new Dictionary<string, string>(StringComparer.Ordinal);
            Params = parameters ?? new List<ParamDecl>();
            ReturnTypeRef = returnTypeRef ?? new TypeRefNode("void", span);
            ReturnTypeName = ReturnTypeRef.ToFormattedName();
            HasExplicitReturnType = hasExplicitReturnType;
            ThrowsTypes = throwsTypes ?? new List<TypeRefNode>();
            Body = body ?? new List<StmtNode>();
            IsBraced = isBraced;
            IsStatic = isStatic;
            Visibility = visibility;
            IsOverride = isOverride;
            IsAbstract = isAbstract;
            IsFinal = isFinal;
            Span = span;
        }
    }

    public abstract class StmtNode
    {
        public SourceSpan Span { get; private set; }

        protected StmtNode(SourceSpan span)
        {
            Span = span;
        }
    }

    public sealed class ReturnStmt : StmtNode
    {
        public ExprNode Value { get; private set; }

        public ReturnStmt(ExprNode value, SourceSpan span)
            : base(span)
        {
            Value = value;
        }
    }

    public sealed class PrintStmt : StmtNode
    {
        public List<ExprNode> Exprs { get; private set; }
        public ExprNode Expr { get { return Exprs.Count > 0 ? Exprs[0] : null; } }

        public PrintStmt(ExprNode expr, SourceSpan span)
            : base(span)
        {
            Exprs = new List<ExprNode>(1);
            if (expr != null) Exprs.Add(expr);
        }

        public PrintStmt(List<ExprNode> exprs, SourceSpan span)
            : base(span)
        {
            Exprs = exprs ?? new List<ExprNode>();
        }
    }

    public sealed class VarAssignStmt : StmtNode
    {
        public string Name { get; private set; }
        public bool IsTypedDeclaration { get; private set; }
        public string TypeName { get; private set; }
        public TypeRefNode TypeRef { get; private set; }
        public ExprNode Value { get; private set; }

        public VarAssignStmt(string name, bool isTypedDeclaration, string typeName, ExprNode value, SourceSpan span)
            : this(name, isTypedDeclaration, TypeRefNode.FromStringName(typeName, span), value, span)
        {
        }

        public VarAssignStmt(string name, bool isTypedDeclaration, TypeRefNode typeRef, ExprNode value, SourceSpan span)
            : base(span)
        {
            Name = name;
            IsTypedDeclaration = isTypedDeclaration;
            TypeRef = typeRef;
            TypeName = typeRef != null ? typeRef.ToFormattedName() : null;
            Value = value;
        }
    }

    public sealed class ExprStmt : StmtNode
    {
        public ExprNode Expr { get; private set; }

        public ExprStmt(ExprNode expr, SourceSpan span)
            : base(span)
        {
            Expr = expr;
        }
    }

    public sealed class IfStmt : StmtNode
    {
        public ExprNode Condition { get; private set; }
        public List<StmtNode> ThenBody { get; private set; }
        public List<StmtNode> ElseBody { get; private set; }

        public IfStmt(ExprNode condition, List<StmtNode> thenBody, List<StmtNode> elseBody, SourceSpan span)
            : base(span)
        {
            Condition = condition;
            ThenBody = thenBody ?? new List<StmtNode>();
            ElseBody = elseBody;
        }
    }

    public sealed class LoopStmt : StmtNode
    {
        public StmtNode Init { get; private set; }
        public ExprNode Condition { get; private set; }
        public StmtNode Update { get; private set; }
        public List<StmtNode> Body { get; private set; }

        public LoopStmt(StmtNode init, ExprNode condition, StmtNode update, List<StmtNode> body, SourceSpan span)
            : base(span)
        {
            Init = init;
            Condition = condition;
            Update = update;
            Body = body ?? new List<StmtNode>();
        }
    }

    public sealed class BreakStmt : StmtNode
    {
        public BreakStmt(SourceSpan span)
            : base(span)
        {
        }
    }

    public sealed class ContinueStmt : StmtNode
    {
        public ContinueStmt(SourceSpan span)
            : base(span)
        {
        }
    }

    public sealed class IncDecStmt : StmtNode
    {
        public string Name { get; private set; }
        public bool IsIncrement { get; private set; }

        public IncDecStmt(string name, bool isIncrement, SourceSpan span)
            : base(span)
        {
            Name = name;
            IsIncrement = isIncrement;
        }
    }

    public sealed class SetFieldStmt : StmtNode
    {
        public string FieldName { get; private set; }
        public ExprNode Value { get; private set; }

        public SetFieldStmt(string fieldName, ExprNode value, SourceSpan span)
            : base(span)
        {
            FieldName = fieldName;
            Value = value;
        }
    }

    public sealed class MemberAssignStmt : StmtNode
    {
        public ExprNode Target { get; private set; }
        public string MemberName { get; private set; }
        public ExprNode Value { get; private set; }

        public MemberAssignStmt(ExprNode target, string memberName, ExprNode value, SourceSpan span)
            : base(span)
        {
            Target = target;
            MemberName = memberName;
            Value = value;
        }
    }

    public sealed class IndexAssignStmt : StmtNode
    {
        public ExprNode Target { get; private set; }
        public ExprNode Index { get; private set; }
        public ExprNode Value { get; private set; }

        public IndexAssignStmt(ExprNode target, ExprNode index, ExprNode value, SourceSpan span)
            : base(span)
        {
            Target = target;
            Index = index;
            Value = value;
        }
    }

    public sealed class CatchClauseNode
    {
        public TypeRefNode ErrorType { get; private set; }
        public string VarName { get; private set; }
        public List<StmtNode> Body { get; private set; }
        public SourceSpan Span { get; private set; }

        public CatchClauseNode(TypeRefNode errorType, string varName, List<StmtNode> body, SourceSpan span)
        {
            ErrorType = errorType;
            VarName = varName;
            Body = body ?? new List<StmtNode>();
            Span = span;
        }
    }

    public sealed class TryStmt : StmtNode
    {
        public List<StmtNode> TryBody { get; private set; }
        public List<CatchClauseNode> Catches { get; private set; }
        public List<StmtNode> FinallyBody { get; private set; }

        public TryStmt(
            List<StmtNode> tryBody,
            List<CatchClauseNode> catches,
            List<StmtNode> finallyBody,
            SourceSpan span)
            : base(span)
        {
            TryBody = tryBody ?? new List<StmtNode>();
            Catches = catches ?? new List<CatchClauseNode>();
            FinallyBody = finallyBody;
        }
    }

    public sealed class ThrowStmt : StmtNode
    {
        public ExprNode Value { get; private set; }
        public bool IsFail { get; private set; }

        public ThrowStmt(ExprNode value, bool isFail, SourceSpan span)
            : base(span)
        {
            Value = value;
            IsFail = isFail;
        }
    }

    public abstract class ExprNode
    {
        public SourceSpan Span { get; private set; }

        protected ExprNode(SourceSpan span)
        {
            Span = span;
        }
    }

    public sealed class IntLiteralExpr : ExprNode
    {
        public int Value { get; private set; }
        public string RawLexeme { get; private set; }

        public IntLiteralExpr(int value, string rawLexeme, SourceSpan span)
            : base(span)
        {
            Value = value;
            RawLexeme = rawLexeme;
        }
    }

    public sealed class LongLiteralExpr : ExprNode
    {
        public long Value { get; private set; }
        public string RawLexeme { get; private set; }

        public LongLiteralExpr(long value, string rawLexeme, SourceSpan span)
            : base(span)
        {
            Value = value;
            RawLexeme = rawLexeme;
        }
    }

    public sealed class FloatLiteralExpr : ExprNode
    {
        public float Value { get; private set; }
        public string RawLexeme { get; private set; }

        public FloatLiteralExpr(float value, string rawLexeme, SourceSpan span)
            : base(span)
        {
            Value = value;
            RawLexeme = rawLexeme;
        }
    }

    public sealed class NumberLiteralExpr : ExprNode
    {
        public double Value { get; private set; }
        public string RawLexeme { get; private set; }

        public NumberLiteralExpr(double value, string rawLexeme, SourceSpan span)
            : base(span)
        {
            Value = value;
            RawLexeme = rawLexeme;
        }
    }

    public sealed class BoolLiteralExpr : ExprNode
    {
        public bool Value { get; private set; }

        public BoolLiteralExpr(bool value, SourceSpan span)
            : base(span)
        {
            Value = value;
        }
    }

    public sealed class CharLiteralExpr : ExprNode
    {
        public char Value { get; private set; }
        public string RawLexeme { get; private set; }

        public CharLiteralExpr(char value, string rawLexeme, SourceSpan span)
            : base(span)
        {
            Value = value;
            RawLexeme = rawLexeme ?? string.Empty;
        }
    }

    public sealed class IdentExpr : ExprNode
    {
        public string Name { get; private set; }

        public IdentExpr(string name, SourceSpan span)
            : base(span)
        {
            Name = name;
        }
    }

    public sealed class UnaryExpr : ExprNode
    {
        public UnaryOp Op { get; private set; }
        public ExprNode Operand { get; private set; }

        public UnaryExpr(UnaryOp op, ExprNode operand, SourceSpan span)
            : base(span)
        {
            Op = op;
            Operand = operand;
        }
    }

    public sealed class BinaryExpr : ExprNode
    {
        public BinaryOp Op { get; private set; }
        public ExprNode Left { get; private set; }
        public ExprNode Right { get; private set; }

        public BinaryExpr(BinaryOp op, ExprNode left, ExprNode right, SourceSpan span)
            : base(span)
        {
            Op = op;
            Left = left;
            Right = right;
        }
    }

    public sealed class TernaryExpr : ExprNode
    {
        public ExprNode Condition { get; private set; }
        public ExprNode ThenExpr { get; private set; }
        public ExprNode ElseExpr { get; private set; }

        public TernaryExpr(ExprNode condition, ExprNode thenExpr, ExprNode elseExpr, SourceSpan span)
            : base(span)
        {
            Condition = condition;
            ThenExpr = thenExpr;
            ElseExpr = elseExpr;
        }
    }

    public sealed class IndexExpr : ExprNode
    {
        public ExprNode Target { get; private set; }
        public ExprNode Index { get; private set; }

        public IndexExpr(ExprNode target, ExprNode index, SourceSpan span)
            : base(span)
        {
            Target = target;
            Index = index;
        }
    }

    public sealed class CallExpr : ExprNode
    {
        public string Callee { get; private set; }
        public List<TypeRefNode> TypeArgs { get; private set; }
        public List<ExprNode> Arguments { get; private set; }
        public bool IsUsingCall { get; private set; }

        public CallExpr(string callee, List<ExprNode> arguments, bool isUsingCall, SourceSpan span)
            : this(callee, new List<TypeRefNode>(), arguments, isUsingCall, span)
        {
        }

        public CallExpr(string callee, List<TypeRefNode> typeArgs, List<ExprNode> arguments, bool isUsingCall, SourceSpan span)
            : base(span)
        {
            Callee = callee;
            TypeArgs = typeArgs ?? new List<TypeRefNode>();
            Arguments = arguments ?? new List<ExprNode>();
            IsUsingCall = isUsingCall;
        }
    }

    public sealed class LambdaExpr : ExprNode
    {
        public List<ParamDecl> Params { get; private set; }
        public ExprNode BodyExpr { get; private set; }
        public List<StmtNode> BodyBlock { get; private set; }

        public LambdaExpr(List<ParamDecl> parameters, ExprNode bodyExpr, List<StmtNode> bodyBlock, SourceSpan span)
            : base(span)
        {
            Params = parameters ?? new List<ParamDecl>();
            BodyExpr = bodyExpr;
            BodyBlock = bodyBlock;
        }
    }

    public sealed class InvokeExpr : ExprNode
    {
        public ExprNode Target { get; private set; }
        public List<ExprNode> Arguments { get; private set; }

        public InvokeExpr(ExprNode target, List<ExprNode> arguments, SourceSpan span)
            : base(span)
        {
            Target = target;
            Arguments = arguments ?? new List<ExprNode>();
        }
    }

    public sealed class StringLiteralExpr : ExprNode
    {
        public string Value { get; private set; }

        public StringLiteralExpr(string value, SourceSpan span)
            : base(span)
        {
            Value = value ?? string.Empty;
        }
    }

    public sealed class NullLiteralExpr : ExprNode
    {
        public NullLiteralExpr(SourceSpan span)
            : base(span)
        {
        }
    }

    public sealed class ListLiteralExpr : ExprNode
    {
        public List<ExprNode> Elements { get; private set; }

        public ListLiteralExpr(List<ExprNode> elements, SourceSpan span)
            : base(span)
        {
            Elements = elements ?? new List<ExprNode>();
        }
    }

    public sealed class NewListExpr : ExprNode
    {
        public string ElementTypeName { get; private set; }
        public TypeRefNode ElementTypeRef { get; private set; }

        public NewListExpr(string elementTypeName, SourceSpan span)
            : this(string.IsNullOrEmpty(elementTypeName) ? null : TypeRefNode.FromStringName(elementTypeName, span), span)
        {
        }

        public NewListExpr(TypeRefNode elementTypeRef, SourceSpan span)
            : base(span)
        {
            ElementTypeRef = elementTypeRef;
            ElementTypeName = elementTypeRef != null ? elementTypeRef.ToFormattedName() : string.Empty;
        }
    }

    public sealed class NewObjectExpr : ExprNode
    {
        public string TypeName { get; private set; }
        public List<TypeRefNode> TypeArgs { get; private set; }
        public List<ExprNode> Arguments { get; private set; }

        public NewObjectExpr(string typeName, List<ExprNode> arguments, SourceSpan span)
            : this(typeName, new List<TypeRefNode>(), arguments, span)
        {
        }

        public NewObjectExpr(string typeName, List<TypeRefNode> typeArgs, List<ExprNode> arguments, SourceSpan span)
            : base(span)
        {
            TypeName = typeName;
            TypeArgs = typeArgs ?? new List<TypeRefNode>();
            Arguments = arguments ?? new List<ExprNode>();
        }
    }

    public sealed class MemberAccessExpr : ExprNode
    {
        public ExprNode Target { get; private set; }
        public string MemberName { get; private set; }

        public MemberAccessExpr(ExprNode target, string memberName, SourceSpan span)
            : base(span)
        {
            Target = target;
            MemberName = memberName;
        }
    }

    public sealed class MethodCallExpr : ExprNode
    {
        public ExprNode Target { get; private set; }
        public string MethodName { get; private set; }
        public List<TypeRefNode> TypeArgs { get; private set; }
        public List<ExprNode> Arguments { get; private set; }

        public MethodCallExpr(ExprNode target, string methodName, List<ExprNode> arguments, SourceSpan span)
            : this(target, methodName, new List<TypeRefNode>(), arguments, span)
        {
        }

        public MethodCallExpr(
            ExprNode target,
            string methodName,
            List<TypeRefNode> typeArgs,
            List<ExprNode> arguments,
            SourceSpan span)
            : base(span)
        {
            Target = target;
            MethodName = methodName;
            TypeArgs = typeArgs ?? new List<TypeRefNode>();
            Arguments = arguments ?? new List<ExprNode>();
        }
    }

    public sealed class SuperCtorCallStmt : StmtNode
    {
        public List<ExprNode> Arguments { get; private set; }

        public SuperCtorCallStmt(List<ExprNode> arguments, SourceSpan span)
            : base(span)
        {
            Arguments = arguments ?? new List<ExprNode>();
        }
    }

    public sealed class SuperMethodCallExpr : ExprNode
    {
        public string MethodName { get; private set; }
        public List<ExprNode> Arguments { get; private set; }

        public SuperMethodCallExpr(string methodName, List<ExprNode> arguments, SourceSpan span)
            : base(span)
        {
            MethodName = methodName ?? string.Empty;
            Arguments = arguments ?? new List<ExprNode>();
        }
    }

    public enum MatchArmKind
    {
        Wildcard,
        EnumOrIdent,
        QualifiedEnum,
        TypeBinding,
        Literal
    }

    public sealed class MatchArmNode
    {
        public MatchArmKind Kind { get; private set; }
        public string TypeOrEnumName { get; private set; }
        public string MemberOrBindingName { get; private set; }
        public ExprNode LiteralExpr { get; private set; }
        public ExprNode Body { get; private set; }
        public SourceSpan Span { get; private set; }

        public MatchArmNode(
            MatchArmKind kind,
            string typeOrEnumName,
            string memberOrBindingName,
            ExprNode literalExpr,
            ExprNode body,
            SourceSpan span)
        {
            Kind = kind;
            TypeOrEnumName = typeOrEnumName;
            MemberOrBindingName = memberOrBindingName;
            LiteralExpr = literalExpr;
            Body = body;
            Span = span;
        }
    }

    public sealed class MatchExpr : ExprNode
    {
        public ExprNode Subject { get; private set; }
        public List<MatchArmNode> Arms { get; private set; }

        public MatchExpr(ExprNode subject, List<MatchArmNode> arms, SourceSpan span)
            : base(span)
        {
            Subject = subject;
            Arms = arms ?? new List<MatchArmNode>();
        }
    }

    public sealed class TypeCheckExpr : ExprNode
    {
        public ExprNode Target { get; private set; }
        public TypeRefNode TypeRef { get; private set; }
        public bool IsCast { get; private set; }

        public TypeCheckExpr(ExprNode target, TypeRefNode typeRef, bool isCast, SourceSpan span)
            : base(span)
        {
            Target = target;
            TypeRef = typeRef;
            IsCast = isCast;
        }
    }

    public sealed class ParseException : Exception
    {
        public SourceSpan Span { get; private set; }

        public ParseException(string message, SourceSpan span)
            : base(message)
        {
            Span = span;
        }
    }
}
