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
        KwNumber,
        KwVoid,
        KwEnd,
        KwBoolean,
        KwTrue,
        KwFalse,
        KwIf,
        KwElse,
        KwLoop,
        KwBreak,
        KwContinue,
        KwString,
        KwList,
        KwType,
        KwSet,
        KwNew,
        KwNull,
        KwUse,
        KwStatic,
        KwConst,

        // Identifiers & Literals
        Ident,
        Number,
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

        // Punctuation
        LParen,
        RParen,
        LBrace,
        RBrace,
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
        public SourceSpan Span { get; private set; }

        public Token(TokenKind kind, string lexeme, SourceSpan span)
            : this(kind, lexeme, 0.0, span)
        {
        }

        public Token(TokenKind kind, string lexeme, double numberValue, SourceSpan span)
        {
            Kind = kind;
            Lexeme = lexeme ?? string.Empty;
            NumberValue = numberValue;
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
