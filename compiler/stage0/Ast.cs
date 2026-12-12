using System;
using System.Collections.Generic;

namespace Era.Stage0
{
    public enum TokenKind
    {
        Eof,
        Newline,
        Id,
        Number,
        String,

        // Keywords
        Type,
        Function,
        Using,
        And,
        Set,
        Returns,
        Return,
        Use,
        New,
        If,
        Else,
        Loop,
        Break,
        Continue,
        Print,
        True,
        False,
        Null,

        // Operators and punctuation
        Plus,
        Minus,
        Star,
        Slash,
        Percent,
        Assign,
        Eq,
        Ne,
        Lt,
        Le,
        Gt,
        Ge,
        AndAnd,
        OrOr,
        Bang,
        Inc,
        Dec,
        LParen,
        RParen,
        LBrace,
        RBrace,
        Dot,
        Backslash,
        Semicolon,
        Comma
    }

    public sealed class SourceLoc
    {
        public string File;
        public int Line;
        public int Column;

        public SourceLoc(string file, int line, int column)
        {
            File = file;
            Line = line;
            Column = column;
        }

        public override string ToString()
        {
            return File + ":" + Line + ":" + Column;
        }
    }

    public sealed class Token
    {
        public TokenKind Kind;
        public string Text;
        public SourceLoc Loc;

        public Token(TokenKind kind, string text, SourceLoc loc)
        {
            Kind = kind;
            Text = text;
            Loc = loc;
        }
    }

    public sealed class TypeRefAst
    {
        public string Name;
        public TypeRefAst ElementType;
        public SourceLoc Loc;

        public TypeRefAst(string name, TypeRefAst elementType, SourceLoc loc)
        {
            Name = name;
            ElementType = elementType;
            Loc = loc;
        }

        public override string ToString()
        {
            if (ElementType != null) return Name + "<" + ElementType.ToString() + ">";
            return Name;
        }
    }

    public sealed class ParamAst
    {
        public TypeRefAst ExplicitType;
        public string Name;
        public SourceLoc Loc;

        public ParamAst(TypeRefAst explicitType, string name, SourceLoc loc)
        {
            ExplicitType = explicitType;
            Name = name;
            Loc = loc;
        }
    }

    public sealed class FieldAst
    {
        public TypeRefAst FieldType;
        public string Name;
        public SourceLoc Loc;

        public FieldAst(TypeRefAst fieldType, string name, SourceLoc loc)
        {
            FieldType = fieldType;
            Name = name;
            Loc = loc;
        }
    }

    public sealed class ConstructorAst
    {
        public List<ParamAst> Params = new List<ParamAst>();
        public BlockStmt Body;
        public SourceLoc Loc;
    }

    public sealed class FunctionAst
    {
        public string Name;
        public List<ParamAst> Params = new List<ParamAst>();
        public TypeRefAst ReturnType;
        public BlockStmt Body;
        public string OwnerType; // null for top-level
        public bool IsStdlib;
        public SourceLoc Loc;
    }

    public sealed class TypeAst
    {
        public string Name;
        public string Package;
        public string FilePath;
        public bool IsStdlib;
        public List<FieldAst> Fields = new List<FieldAst>();
        public List<ConstructorAst> Constructors = new List<ConstructorAst>();
        public List<FunctionAst> Methods = new List<FunctionAst>();
        public List<Stmt> StartupStmts = new List<Stmt>();
        public SourceLoc Loc;
    }

    public sealed class UseAst
    {
        public string PathSpec;
        public SourceLoc Loc;
    }

    public sealed class FileAst
    {
        public string FilePath;
        public string Package;
        public bool IsStdlib;
        public List<UseAst> Uses = new List<UseAst>();
        public List<TypeAst> Types = new List<TypeAst>();
        public List<FunctionAst> Functions = new List<FunctionAst>();
    }

    public sealed class ProjectAst
    {
        public List<FileAst> Files = new List<FileAst>();
    }

    public abstract class Stmt
    {
        public SourceLoc Loc;
    }

    public sealed class BlockStmt : Stmt
    {
        public List<Stmt> Items = new List<Stmt>();
    }

    public sealed class TypedVarDeclStmt : Stmt
    {
        public TypeRefAst VarType;
        public string Name;
        public Expr Init; // may be null
    }

    public sealed class AssignStmt : Stmt
    {
        public string Name;
        public Expr Value;
    }

    public sealed class SetFieldStmt : Stmt
    {
        public string TargetObject; // null means 'this'
        public string FieldName;
        public Expr Value;
    }

    public sealed class IncStmt : Stmt
    {
        public string Name;
        public int Delta;
    }

    public sealed class ReturnStmt : Stmt
    {
        public Expr Value; // null for void return
    }

    public sealed class PrintStmt : Stmt
    {
        public Expr Value;
    }

    public sealed class IfStmt : Stmt
    {
        public Expr Condition;
        public BlockStmt ThenBlock;
        public BlockStmt ElseBlock;
    }

    public sealed class LoopStmt : Stmt
    {
        public Stmt Init;
        public Expr Condition;
        public Stmt Update;
        public BlockStmt Body;
    }

    public sealed class BreakStmt : Stmt { }
    public sealed class ContinueStmt : Stmt { }

    public sealed class ExprStmt : Stmt
    {
        public Expr Value;
    }

    public abstract class Expr
    {
        public SourceLoc Loc;
    }

    public sealed class IntExpr : Expr
    {
        public long Value;
        public IntExpr(long v, SourceLoc loc) { Value = v; Loc = loc; }
    }

    public sealed class BoolExpr : Expr
    {
        public bool Value;
        public BoolExpr(bool v, SourceLoc loc) { Value = v; Loc = loc; }
    }

    public sealed class StringExpr : Expr
    {
        public string Value;
        public StringExpr(string v, SourceLoc loc) { Value = v; Loc = loc; }
    }

    public sealed class NullExpr : Expr
    {
        public NullExpr(SourceLoc loc) { Loc = loc; }
    }

    public sealed class VarExpr : Expr
    {
        public string Name;
        public VarExpr(string n, SourceLoc loc) { Name = n; Loc = loc; }
    }

    public sealed class UnaryExpr : Expr
    {
        public TokenKind Op;
        public Expr Operand;
        public UnaryExpr(TokenKind op, Expr operand, SourceLoc loc) { Op = op; Operand = operand; Loc = loc; }
    }

    public sealed class BinaryExpr : Expr
    {
        public TokenKind Op;
        public Expr Left;
        public Expr Right;
        public BinaryExpr(TokenKind op, Expr left, Expr right, SourceLoc loc) { Op = op; Left = left; Right = right; Loc = loc; }
    }

    public sealed class CallExpr : Expr
    {
        public string Name;
        public List<Expr> Args;
        public CallExpr(string name, List<Expr> args, SourceLoc loc) { Name = name; Args = args; Loc = loc; }
    }

    public sealed class MemberAccessExpr : Expr
    {
        public Expr Target;
        public string MemberName;
        public MemberAccessExpr(Expr target, string member, SourceLoc loc) { Target = target; MemberName = member; Loc = loc; }
    }

    public sealed class MemberCallExpr : Expr
    {
        public Expr Target;
        public string MemberName;
        public List<Expr> Args;
        public MemberCallExpr(Expr target, string member, List<Expr> args, SourceLoc loc) { Target = target; MemberName = member; Args = args; Loc = loc; }
    }

    public sealed class NewExpr : Expr
    {
        public TypeRefAst TypeRef;
        public List<Expr> Args;
        public NewExpr(TypeRefAst typeRef, List<Expr> args, SourceLoc loc) { TypeRef = typeRef; Args = args; Loc = loc; }
    }
}
