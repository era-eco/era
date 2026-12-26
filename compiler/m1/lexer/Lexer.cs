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
            { "int", TokenKind.KwInt },
            { "long", TokenKind.KwLong },
            { "float", TokenKind.KwFloat },
            { "double", TokenKind.KwDouble },
            { "bool", TokenKind.KwBool },
            { "byte", TokenKind.KwByte },
            { "short", TokenKind.KwShort },
            { "char", TokenKind.KwChar },
            { "void", TokenKind.KwVoid },
            { "end", TokenKind.KwEnd },
            { "true", TokenKind.KwTrue },
            { "false", TokenKind.KwFalse },
            { "if", TokenKind.KwIf },
            { "else", TokenKind.KwElse },
            { "loop", TokenKind.KwLoop },
            { "for", TokenKind.KwFor },
            { "while", TokenKind.KwWhile },
            { "break", TokenKind.KwBreak },
            { "continue", TokenKind.KwContinue },
            { "List", TokenKind.KwList },
            { "type", TokenKind.KwType },
            { "set", TokenKind.KwSet },
            { "new", TokenKind.KwNew },
            { "null", TokenKind.KwNull },
            { "use", TokenKind.KwUse },
            { "static", TokenKind.KwStatic },
            { "const", TokenKind.KwConst },
            { "try", TokenKind.KwTry },
            { "catch", TokenKind.KwCatch },
            { "finally", TokenKind.KwFinally },
            { "throw", TokenKind.KwThrow },
            { "throws", TokenKind.KwThrows },
            { "fail", TokenKind.KwFail },
            { "public", TokenKind.KwPublic },
            { "private", TokenKind.KwPrivate },
            { "protected", TokenKind.KwProtected },
            { "interface", TokenKind.KwInterface },
            { "implements", TokenKind.KwImplements },
            { "enum", TokenKind.KwEnum },
            { "extends", TokenKind.KwExtends },
            { "abstract", TokenKind.KwAbstract },
            { "override", TokenKind.KwOverride },
            { "super", TokenKind.KwSuper },
            { "final", TokenKind.KwFinal },
            { "match", TokenKind.KwMatch }
        };

        private static readonly HashSet<string> ReservedFutureKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "class",
            "Class",
            "async",
            "await",
            "package",
            "import",
            "own",
            "move",
            "borrow",
            "with"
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

                if (ch == '\'')
                {
                    tokens.Add(ReadCharLiteral());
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
                    case '?':
                        Advance();
                        tokens.Add(new Token(TokenKind.Question, "?", tokSpan));
                        break;
                    case ':':
                        Advance();
                        tokens.Add(new Token(TokenKind.Colon, ":", tokSpan));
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
                    case '[':
                        Advance();
                        tokens.Add(new Token(TokenKind.LBracket, "[", tokSpan));
                        break;
                    case ']':
                        Advance();
                        tokens.Add(new Token(TokenKind.RBracket, "]", tokSpan));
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
            bool hasDot = false;
            bool hasExp = false;

            while (!IsAtEnd() && IsDigit(Peek()))
            {
                Advance();
            }

            // Dot-disambiguation invariant: consume '.' only if followed by a digit.
            if (!IsAtEnd() && Peek() == '.' && IsDigit(PeekNext()))
            {
                hasDot = true;
                Advance(); // '.'
                while (!IsAtEnd() && IsDigit(Peek()))
                {
                    Advance();
                }
            }

            if (!IsAtEnd() && (Peek() == 'e' || Peek() == 'E'))
            {
                char next = PeekNext();
                if (IsDigit(next) || ((next == '+' || next == '-') && IsDigit(PeekAt(2))))
                {
                    hasExp = true;
                    Advance(); // 'e' or 'E'
                    if (Peek() == '+' || Peek() == '-')
                    {
                        Advance();
                    }
                    while (!IsAtEnd() && IsDigit(Peek()))
                    {
                        Advance();
                    }
                }
            }

            int numericEndPos = _pos;
            char suffix = '\0';
            if (!IsAtEnd())
            {
                char p = Peek();
                if (p == 'L' || p == 'l' || p == 'f' || p == 'F' || p == 'd' || p == 'D')
                {
                    suffix = p;
                    Advance();
                }
            }

            if (!IsAtEnd() && IsIdentPart(Peek()))
            {
                while (!IsAtEnd() && IsIdentPart(Peek()))
                {
                    Advance();
                }
                string badLexeme = _source.Substring(startPos, _pos - startPos);
                throw new LexerException(
                    string.Format("Invalid numeric literal '{0}'", badLexeme),
                    startSpan);
            }

            string numericPart = _source.Substring(startPos, numericEndPos - startPos);
            string fullLexeme = _source.Substring(startPos, _pos - startPos);

            if (suffix == 'L' || suffix == 'l')
            {
                if (hasDot || hasExp)
                {
                    throw new LexerException(
                        string.Format("Invalid long literal '{0}'", fullLexeme),
                        startSpan);
                }
                ulong uval;
                if (!ulong.TryParse(numericPart, NumberStyles.None, CultureInfo.InvariantCulture, out uval))
                {
                    throw new LexerException(
                        string.Format("Long literal '{0}' is out of range for 64-bit signed long", fullLexeme),
                        startSpan);
                }
                if (uval <= (ulong)long.MaxValue)
                {
                    return new Token(TokenKind.LongLiteral, fullLexeme, (long)uval, false, startSpan);
                }
                if (uval == 9223372036854775808UL)
                {
                    return new Token(TokenKind.LongLiteral, fullLexeme, 0L, true, startSpan);
                }
                throw new LexerException(
                    string.Format("Long literal '{0}' is out of range for 64-bit signed long", fullLexeme),
                    startSpan);
            }

            if (suffix == 'f' || suffix == 'F')
            {
                float fval;
                try
                {
                    fval = float.Parse(
                        numericPart,
                        NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                        CultureInfo.InvariantCulture);
                }
                catch (OverflowException)
                {
                    throw new LexerException(
                        string.Format("Float literal '{0}' overflows IEEE-754 float", fullLexeme),
                        startSpan);
                }
                catch (FormatException)
                {
                    throw new LexerException(
                        string.Format("Invalid float literal '{0}'", fullLexeme),
                        startSpan);
                }

                if (float.IsInfinity(fval) || float.IsNaN(fval))
                {
                    throw new LexerException(
                        string.Format("Float literal '{0}' overflows IEEE-754 float", fullLexeme),
                        startSpan);
                }

                return new Token(TokenKind.FloatLiteral, fullLexeme, fval, startSpan);
            }

            if (suffix == 'd' || suffix == 'D' || hasDot || hasExp)
            {
                double dval;
                try
                {
                    dval = double.Parse(
                        numericPart,
                        NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                        CultureInfo.InvariantCulture);
                }
                catch (OverflowException)
                {
                    throw new LexerException(
                        string.Format("Numeric literal '{0}' overflows IEEE-754 double", fullLexeme),
                        startSpan);
                }
                catch (FormatException)
                {
                    throw new LexerException(
                        string.Format("Invalid numeric literal '{0}'", fullLexeme),
                        startSpan);
                }

                if (double.IsInfinity(dval) || double.IsNaN(dval))
                {
                    throw new LexerException(
                        string.Format("Numeric literal '{0}' overflows IEEE-754 double", fullLexeme),
                        startSpan);
                }

                return new Token(TokenKind.DoubleLiteral, fullLexeme, dval, startSpan);
            }

            ulong intVal;
            if (!ulong.TryParse(numericPart, NumberStyles.None, CultureInfo.InvariantCulture, out intVal))
            {
                throw new LexerException(
                    string.Format("Integer literal '{0}' is out of range for 32-bit int (-2147483648..2147483647); use '{0}L' for long", fullLexeme),
                    startSpan);
            }
            if (intVal <= (ulong)int.MaxValue)
            {
                return new Token(TokenKind.IntLiteral, fullLexeme, (long)intVal, false, startSpan);
            }
            if (intVal == 2147483648UL)
            {
                return new Token(TokenKind.IntLiteral, fullLexeme, 2147483648L, true, startSpan);
            }
            throw new LexerException(
                string.Format("Integer literal '{0}' is out of range for 32-bit int (-2147483648..2147483647); use '{0}L' for long", fullLexeme),
                startSpan);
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
            if (ReservedFutureKeywords.Contains(lexeme))
            {
                return new Token(TokenKind.ReservedKeyword, lexeme, startSpan);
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
                        case '\'': sb.Append('\''); break;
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

        private Token ReadCharLiteral()
        {
            var startSpan = CurrentSpan();
            Advance(); // opening '\''

            if (IsAtEnd() || Peek() == '\r' || Peek() == '\n')
            {
                throw new LexerException("Unterminated character literal", startSpan);
            }

            if (Peek() == '\'')
            {
                throw new LexerException("Empty character literal", startSpan);
            }

            char value;
            if (Peek() == '\\')
            {
                SourceSpan escSpan = CurrentSpan();
                Advance(); // '\\'
                if (IsAtEnd())
                {
                    throw new LexerException("Unterminated character literal", startSpan);
                }
                char esc = Peek();
                Advance();
                switch (esc)
                {
                    case 'n': value = '\n'; break;
                    case 'r': value = '\r'; break;
                    case 't': value = '\t'; break;
                    case '\\': value = '\\'; break;
                    case '\'': value = '\''; break;
                    case '"': value = '"'; break;
                    case '0': value = '\0'; break;
                    case 'u':
                        {
                            int code = 0;
                            for (int i = 0; i < 4; i++)
                            {
                                if (IsAtEnd())
                                {
                                    throw new LexerException("Invalid unicode escape sequence in character literal", escSpan);
                                }
                                int digit = ParseHexDigit(Peek());
                                if (digit < 0)
                                {
                                    throw new LexerException("Invalid unicode escape sequence in character literal", escSpan);
                                }
                                code = (code << 4) | digit;
                                Advance();
                            }
                            value = (char)code;
                            break;
                        }
                    default:
                        throw new LexerException(
                            string.Format("Invalid escape sequence '\\{0}' in character literal", esc),
                            escSpan);
                }
            }
            else
            {
                value = Peek();
                Advance();
            }

            if (IsAtEnd() || Peek() == '\r' || Peek() == '\n')
            {
                throw new LexerException("Unterminated character literal", startSpan);
            }

            if (Peek() != '\'')
            {
                throw new LexerException("Character literal must contain a single character", startSpan);
            }

            Advance(); // closing '\''
            return new Token(TokenKind.CharLiteral, value.ToString(), (long)(int)value, false, startSpan);
        }

        private static int ParseHexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return 10 + (c - 'a');
            if (c >= 'A' && c <= 'F') return 10 + (c - 'A');
            return -1;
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

        private char PeekAt(int offset)
        {
            int idx = _pos + offset;
            return (idx >= 0 && idx < _source.Length) ? _source[idx] : '\0';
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
