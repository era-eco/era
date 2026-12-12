using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Era.M1.Compiler.Lexer
{
    public sealed class Lexer
    {
        private readonly string _file;
        private readonly string _source;
        private int _pos;
        private int _line;
        private int _column;

        private static readonly Dictionary<string, TokenKind> Keywords = new Dictionary<string, TokenKind>(StringComparer.Ordinal)
        {
            { "function", TokenKind.KwFunction },
            { "using", TokenKind.KwUsing },
            { "and", TokenKind.KwAnd },
            { "returns", TokenKind.KwReturns },
            { "return", TokenKind.KwReturn },
            { "print", TokenKind.KwPrint },
            { "number", TokenKind.KwNumber },
            { "void", TokenKind.KwVoid },
            { "end", TokenKind.KwEnd },
            { "boolean", TokenKind.KwBoolean },
            { "true", TokenKind.KwTrue },
            { "false", TokenKind.KwFalse },
            { "if", TokenKind.KwIf },
            { "else", TokenKind.KwElse },
            { "loop", TokenKind.KwLoop },
            { "break", TokenKind.KwBreak },
            { "continue", TokenKind.KwContinue },
            { "string", TokenKind.KwString },
            { "List", TokenKind.KwList },
            { "type", TokenKind.KwType },
            { "set", TokenKind.KwSet },
            { "new", TokenKind.KwNew },
            { "null", TokenKind.KwNull },
            { "use", TokenKind.KwUse },
            { "static", TokenKind.KwStatic },
            { "const", TokenKind.KwConst }
        };

        public Lexer(string file, string source)
        {
            _file = file ?? string.Empty;
            _source = source ?? string.Empty;
            _pos = 0;
            _line = 1;
            _column = 1;
        }

        public List<Token> Tokenize()
        {
            var tokens = new List<Token>();

            while (!IsAtEnd())
            {
                char ch = Peek();

                if (ch == ' ' || ch == '\t' || ch == '\f')
                {
                    Advance();
                    continue;
                }

                if (ch == '\r')
                {
                    if (PeekNext() == '\n')
                    {
                        var span = CurrentSpan();
                        Advance(); // '\r'
                        Advance(); // '\n'
                        _line++;
                        _column = 1;
                        tokens.Add(new Token(TokenKind.Newline, "\r\n", span));
                    }
                    else
                    {
                        Advance();
                    }
                    continue;
                }

                if (ch == '\n')
                {
                    var span = CurrentSpan();
                    Advance();
                    _line++;
                    _column = 1;
                    tokens.Add(new Token(TokenKind.Newline, "\n", span));
                    continue;
                }

                if (ch == '/' && PeekNext() == '/')
                {
                    Advance();
                    Advance();
                    while (!IsAtEnd() && Peek() != '\n' && !(Peek() == '\r' && PeekNext() == '\n'))
                    {
                        Advance();
                    }
                    continue;
                }

                if (ch == '/' && PeekNext() == '*')
                {
                    SkipBlockComment();
                    continue;
                }

                if (IsDigit(ch))
                {
                    tokens.Add(ReadNumber());
                    continue;
                }

                if (IsIdentStart(ch))
                {
                    tokens.Add(ReadIdentifierOrKeyword());
                    continue;
                }

                if (ch == '"')
                {
                    tokens.Add(ReadStringLiteral());
                    continue;
                }

                var tokSpan = CurrentSpan();
                switch (ch)
                {
                    case '+':
                        Advance();
                        if (Peek() == '+')
                        {
                            Advance();
                            tokens.Add(new Token(TokenKind.PlusPlus, "++", tokSpan));
                        }
                        else
                        {
                            tokens.Add(new Token(TokenKind.Plus, "+", tokSpan));
                        }
                        break;
                    case '-':
                        Advance();
                        if (Peek() == '-')
                        {
                            Advance();
                            tokens.Add(new Token(TokenKind.MinusMinus, "--", tokSpan));
                        }
                        else if (Peek() == '>')
                        {
                            Advance();
                            tokens.Add(new Token(TokenKind.Arrow, "->", tokSpan));
                        }
                        else
                        {
                            tokens.Add(new Token(TokenKind.Minus, "-", tokSpan));
                        }
                        break;
                    case '*':
                        Advance();
                        tokens.Add(new Token(TokenKind.Star, "*", tokSpan));
                        break;
                    case '/':
                        Advance();
                        tokens.Add(new Token(TokenKind.Slash, "/", tokSpan));
                        break;
                    case '%':
                        Advance();
                        tokens.Add(new Token(TokenKind.Percent, "%", tokSpan));
                        break;
                    case '=':
                        Advance();
                        if (Peek() == '=')
                        {
                            Advance();
                            tokens.Add(new Token(TokenKind.EqEq, "==", tokSpan));
                        }
                        else if (Peek() == '>')
                        {
                            Advance();
                            tokens.Add(new Token(TokenKind.FatArrow, "=>", tokSpan));
                        }
                        else
                        {
                            tokens.Add(new Token(TokenKind.Equals, "=", tokSpan));
                        }
                        break;
                    case '!':
                        Advance();
                        if (Peek() == '=')
                        {
                            Advance();
                            tokens.Add(new Token(TokenKind.BangEq, "!=", tokSpan));
                        }
                        else
                        {
                            tokens.Add(new Token(TokenKind.Bang, "!", tokSpan));
                        }
                        break;
                    case '<':
                        Advance();
                        if (Peek() == '=')
                        {
                            Advance();
                            tokens.Add(new Token(TokenKind.Le, "<=", tokSpan));
                        }
                        else
                        {
                            tokens.Add(new Token(TokenKind.Lt, "<", tokSpan));
                        }
                        break;
                    case '>':
                        Advance();
                        if (Peek() == '=')
                        {
                            Advance();
                            tokens.Add(new Token(TokenKind.Ge, ">=", tokSpan));
                        }
                        else
                        {
                            tokens.Add(new Token(TokenKind.Gt, ">", tokSpan));
                        }
                        break;
                    case '&':
                        Advance();
                        if (Peek() != '&')
                        {
                            throw new LexerException("Unexpected character '&' (expected '&&')", tokSpan);
                        }
                        Advance();
                        tokens.Add(new Token(TokenKind.AmpAmp, "&&", tokSpan));
                        break;
                    case '|':
                        Advance();
                        if (Peek() != '|')
                        {
                            throw new LexerException("Unexpected character '|' (expected '||')", tokSpan);
                        }
                        Advance();
                        tokens.Add(new Token(TokenKind.PipePipe, "||", tokSpan));
                        break;
                    case '(':
                        Advance();
                        tokens.Add(new Token(TokenKind.LParen, "(", tokSpan));
                        break;
                    case ')':
                        Advance();
                        tokens.Add(new Token(TokenKind.RParen, ")", tokSpan));
                        break;
                    case '{':
                        Advance();
                        tokens.Add(new Token(TokenKind.LBrace, "{", tokSpan));
                        break;
                    case '}':
                        Advance();
                        tokens.Add(new Token(TokenKind.RBrace, "}", tokSpan));
                        break;
                    case ',':
                        Advance();
                        tokens.Add(new Token(TokenKind.Comma, ",", tokSpan));
                        break;
                    case '.':
                        Advance();
                        tokens.Add(new Token(TokenKind.Dot, ".", tokSpan));
                        break;
                    case ';':
                        Advance();
                        tokens.Add(new Token(TokenKind.Semicolon, ";", tokSpan));
                        break;
                    default:
                        throw new LexerException(
                            string.Format("Unexpected character '{0}' (U+{1:X4})", ch, (int)ch),
                            tokSpan);
                }
            }

            tokens.Add(new Token(TokenKind.Eof, string.Empty, CurrentSpan()));
            return tokens;
        }

        private void SkipBlockComment()
        {
            var startSpan = CurrentSpan();
            Advance(); // '/'
            Advance(); // '*'

            while (!IsAtEnd())
            {
                char ch = Peek();
                if (ch == '*' && PeekNext() == '/')
                {
                    Advance();
                    Advance();
                    return;
                }

                if (ch == '\r')
                {
                    if (PeekNext() == '\n')
                    {
                        Advance();
                        Advance();
                        _line++;
                        _column = 1;
                    }
                    else
                    {
                        Advance();
                    }
                }
                else if (ch == '\n')
                {
                    Advance();
                    _line++;
                    _column = 1;
                }
                else
                {
                    Advance();
                }
            }

            throw new LexerException("Unterminated block comment", startSpan);
        }

        private Token ReadNumber()
        {
            var startSpan = CurrentSpan();
            int startPos = _pos;

            while (!IsAtEnd() && IsDigit(Peek()))
            {
                Advance();
            }

            // Dot-disambiguation invariant: consume '.' only if followed by a digit.
            if (!IsAtEnd() && Peek() == '.' && IsDigit(PeekNext()))
            {
                Advance(); // '.'
                while (!IsAtEnd() && IsDigit(Peek()))
                {
                    Advance();
                }
            }

            string lexeme = _source.Substring(startPos, _pos - startPos);
            double value;
            try
            {
                value = double.Parse(lexeme, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            }
            catch (OverflowException)
            {
                throw new LexerException(
                    string.Format("Numeric literal '{0}' overflows IEEE-754 double", lexeme),
                    startSpan);
            }
            catch (FormatException)
            {
                throw new LexerException(
                    string.Format("Invalid numeric literal '{0}'", lexeme),
                    startSpan);
            }

            if (double.IsInfinity(value) || double.IsNaN(value))
            {
                throw new LexerException(
                    string.Format("Numeric literal '{0}' overflows IEEE-754 double", lexeme),
                    startSpan);
            }

            return new Token(TokenKind.Number, lexeme, value, startSpan);
        }

        private Token ReadIdentifierOrKeyword()
        {
            var startSpan = CurrentSpan();
            int startPos = _pos;

            while (!IsAtEnd() && IsIdentPart(Peek()))
            {
                Advance();
            }

            string lexeme = _source.Substring(startPos, _pos - startPos);
            TokenKind kwKind;
            if (Keywords.TryGetValue(lexeme, out kwKind))
            {
                return new Token(kwKind, lexeme, startSpan);
            }

            return new Token(TokenKind.Ident, lexeme, startSpan);
        }

        private Token ReadStringLiteral()
        {
            var startSpan = CurrentSpan();
            Advance(); // opening '"'
            var sb = new StringBuilder();

            while (!IsAtEnd())
            {
                char ch = Peek();
                if (ch == '"')
                {
                    Advance();
                    return new Token(TokenKind.StringLiteral, sb.ToString(), startSpan);
                }
                if (ch == '\r' || ch == '\n')
                {
                    throw new LexerException("Unterminated string literal", startSpan);
                }
                if (ch == '\\')
                {
                    SourceSpan escSpan = CurrentSpan();
                    Advance(); // '\'
                    if (IsAtEnd())
                    {
                        throw new LexerException("Unterminated string literal", startSpan);
                    }
                    char esc = Peek();
                    Advance();
                    switch (esc)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case '\\': sb.Append('\\'); break;
                        case '"': sb.Append('"'); break;
                        case '0': sb.Append('\0'); break;
                        default:
                            throw new LexerException(
                                string.Format("Invalid escape sequence '\\{0}' in string literal", esc),
                                escSpan);
                    }
                }
                else
                {
                    sb.Append(ch);
                    Advance();
                }
            }

            throw new LexerException("Unterminated string literal", startSpan);
        }

        private bool IsAtEnd()
        {
            return _pos >= _source.Length;
        }

        private char Peek()
        {
            return _pos < _source.Length ? _source[_pos] : '\0';
        }

        private char PeekNext()
        {
            return (_pos + 1) < _source.Length ? _source[_pos + 1] : '\0';
        }

        private void Advance()
        {
            _pos++;
            _column++;
        }

        private SourceSpan CurrentSpan()
        {
            return new SourceSpan(_file, _line, _column);
        }

        private static bool IsDigit(char ch)
        {
            return ch >= '0' && ch <= '9';
        }

        private static bool IsIdentStart(char ch)
        {
            return (ch >= 'A' && ch <= 'Z')
                || (ch >= 'a' && ch <= 'z')
                || ch == '_';
        }

        private static bool IsIdentPart(char ch)
        {
            return IsIdentStart(ch) || IsDigit(ch);
        }
    }
}
