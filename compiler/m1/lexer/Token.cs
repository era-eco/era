using System;

namespace Era.M1.Compiler.Lexer
{
    public enum TokenKind
    {
        // Keywords
        KwFunction,
        KwUsing,
        KwAnd,
        KwReturns,
        KwReturn,
        KwPrint,
        KwInt,
        KwLong,
        KwFloat,
        KwDouble,
        KwBool,
        KwByte,
        KwShort,
        KwChar,
        KwVoid,
        KwEnd,
        KwTrue,
        KwFalse,
        KwIf,
        KwElse,
        KwLoop,
        KwFor,
        KwWhile,
        KwBreak,
        KwContinue,
        KwList,
        KwType,
        KwSet,
        KwNew,
        KwNull,
        KwUse,
        KwStatic,
        KwConst,
        KwTry,
        KwCatch,
        KwFinally,
        KwThrow,
        KwThrows,
        KwFail,
        KwPublic,
        KwPrivate,
        KwProtected,
        KwInterface,
        KwImplements,
        KwEnum,
        KwExtends,
        KwAbstract,
        KwOverride,
        KwSuper,
        KwFinal,
        KwMatch,
        ReservedKeyword,

        // Identifiers & Literals
        Ident,
        IntLiteral,
        LongLiteral,
        FloatLiteral,
        DoubleLiteral,
        CharLiteral,
        StringLiteral,

        // Operators
        Plus,
        Minus,
        Star,
        Slash,
        Percent,
        Equals,
        EqEq,
        BangEq,
        Lt,
        Le,
        Gt,
        Ge,
        AmpAmp,
        PipePipe,
        Bang,
        PlusPlus,
        MinusMinus,
        Arrow,
        FatArrow,
        Question,
        Colon,

        // Punctuation
        LParen,
        RParen,
        LBrace,
        RBrace,
        LBracket,
        RBracket,
        Comma,
        Dot,
        Semicolon,

        // Structure
        Newline,
        Eof
    }

    public struct SourceSpan : IEquatable<SourceSpan>
    {
        public readonly string File;
        public readonly int Line;
        public readonly int Column;

        public SourceSpan(string file, int line, int column)
        {
            File = file ?? string.Empty;
            Line = line;
            Column = column;
        }

        public bool Equals(SourceSpan other)
        {
            return Line == other.Line
                && Column == other.Column
                && string.Equals(File, other.File, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            if (obj is SourceSpan)
            {
                return Equals((SourceSpan)obj);
            }
            return false;
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + (File != null ? File.GetHashCode() : 0);
                hash = hash * 31 + Line;
                hash = hash * 31 + Column;
                return hash;
            }
        }

        public static bool operator ==(SourceSpan left, SourceSpan right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(SourceSpan left, SourceSpan right)
        {
            return !left.Equals(right);
        }

        public override string ToString()
        {
            return string.Format("{0}:{1}:{2}", File, Line, Column);
        }
    }

    public sealed class Token
    {
        public TokenKind Kind { get; private set; }
        public string Lexeme { get; private set; }
        public double NumberValue { get; private set; }
        public long Int64Value { get; private set; }
        public float Float32Value { get; private set; }
        public char CharValue { get { return (char)(Int64Value & 0xFFFF); } }
        public bool IsMinMagnitude { get; private set; }
        public SourceSpan Span { get; private set; }

        public Token(TokenKind kind, string lexeme, SourceSpan span)
            : this(kind, lexeme, 0.0, 0L, 0.0f, false, span)
        {
        }

        public Token(TokenKind kind, string lexeme, double numberValue, SourceSpan span)
            : this(kind, lexeme, numberValue, 0L, 0.0f, false, span)
        {
        }

        public Token(TokenKind kind, string lexeme, long int64Value, bool isMinMagnitude, SourceSpan span)
            : this(kind, lexeme, (double)int64Value, int64Value, (float)int64Value, isMinMagnitude, span)
        {
        }

        public Token(TokenKind kind, string lexeme, float float32Value, SourceSpan span)
            : this(kind, lexeme, (double)float32Value, 0L, float32Value, false, span)
        {
        }

        private Token(
            TokenKind kind,
            string lexeme,
            double numberValue,
            long int64Value,
            float float32Value,
            bool isMinMagnitude,
            SourceSpan span)
        {
            Kind = kind;
            Lexeme = lexeme ?? string.Empty;
            NumberValue = numberValue;
            Int64Value = int64Value;
            Float32Value = float32Value;
            IsMinMagnitude = isMinMagnitude;
            Span = span;
        }

        public override string ToString()
        {
            return string.Format("{0}({1}) at {2}", Kind, Lexeme, Span);
        }
    }

    public sealed class LexerException : Exception
    {
        public SourceSpan Span { get; private set; }

        public LexerException(string message, SourceSpan span)
            : base(message)
        {
            Span = span;
        }
    }
}
