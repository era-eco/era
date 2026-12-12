using System;
using System.Collections.Generic;
using System.Text;

namespace Era.Stage0
{
    public sealed class CompilerException : Exception
    {
        public SourceLoc Loc;
        public CompilerException(string message, SourceLoc loc)
            : base(loc != null ? ("ERA error at " + loc + ": " + message) : ("ERA error: " + message))
        {
            Loc = loc;
        }
    }

    public sealed class Lexer
    {
        private readonly string _file;
        private readonly string _text;
        private int _pos;
        private int _line = 1;
        private int _col = 1;

        private static readonly Dictionary<string, TokenKind> Keywords = new Dictionary<string, TokenKind>(StringComparer.Ordinal)
        {
            { "type", TokenKind.Type },
            { "function", TokenKind.Function },
            { "using", TokenKind.Using },
            { "and", TokenKind.And },
            { "set", TokenKind.Set },
            { "returns", TokenKind.Returns },
            { "return", TokenKind.Return },
            { "use", TokenKind.Use },
            { "new", TokenKind.New },
            { "if", TokenKind.If },
            { "else", TokenKind.Else },
            { "loop", TokenKind.Loop },
            { "break", TokenKind.Break },
            { "continue", TokenKind.Continue },
            { "print", TokenKind.Print },
            { "true", TokenKind.True },
            { "false", TokenKind.False },
            { "null", TokenKind.Null }
        };

        public Lexer(string file, string source)
        {
            _file = file;
            _text = source ?? "";
        }

        private char Peek(int offset)
        {
            int idx = _pos + offset;
            return idx >= _text.Length ? '\0' : _text[idx];
        }

        private char Advance()
        {
            if (_pos >= _text.Length) return '\0';
            char c = _text[_pos++];
            if (c == '\n')
            {
                _line++;
                _col = 1;
            }
            else if (c != '\r')
            {
                _col++;
            }
            return c;
        }

        private SourceLoc Here()
        {
            return new SourceLoc(_file, _line, _col);
        }

        private static bool IsIdentStart(char c)
        {
            return Char.IsLetter(c) || c == '_';
        }

        private static bool IsIdentPart(char c)
        {
            return Char.IsLetterOrDigit(c) || c == '_';
        }

        public List<Token> Scan()
        {
            List<Token> tokens = new List<Token>();
            while (true)
            {
                char c = Peek(0);
                while (c == ' ' || c == '\t' || c == '\f')
                {
                    Advance();
                    c = Peek(0);
                }

                if (c == '\r' || c == '\n')
                {
                    SourceLoc loc = Here();
                    if (Advance() == '\r' && Peek(0) == '\n') Advance();
                    tokens.Add(new Token(TokenKind.Newline, "\n", loc));
                    continue;
                }

                if (c == '\0')
                {
                    tokens.Add(new Token(TokenKind.Eof, "", Here()));
                    return tokens;
                }

                if (c == '/' && Peek(1) == '/')
                {
                    while (Peek(0) != '\n' && Peek(0) != '\0') Advance();
                    continue;
                }

                if (c == '/' && Peek(1) == '*')
                {
                    SourceLoc startLoc = Here();
                    Advance(); Advance();
                    while (!(Peek(0) == '*' && Peek(1) == '/'))
                    {
                        if (Peek(0) == '\0') throw new CompilerException("Unterminated block comment", startLoc);
                        Advance();
                    }
                    Advance(); Advance();
                    continue;
                }

                SourceLoc tokLoc = Here();
                if (IsIdentStart(c))
                {
                    int start = _pos;
                    Advance();
                    while (IsIdentPart(Peek(0))) Advance();
                    string word = _text.Substring(start, _pos - start);
                    TokenKind kw;
                    if (!Keywords.TryGetValue(word, out kw))
                    {
                        if (word == "fn" || word == "let")
                        {
                            throw new CompilerException("Legacy keyword '" + word + "' has been removed; use 'function' and implicit or typed declarations", tokLoc);
                        }
                        kw = TokenKind.Id;
                    }
                    tokens.Add(new Token(kw, word, tokLoc));
                    continue;
                }

                if (Char.IsDigit(c))
                {
                    int start = _pos;
                    Advance();
                    while (Char.IsDigit(Peek(0))) Advance();
                    tokens.Add(new Token(TokenKind.Number, _text.Substring(start, _pos - start), tokLoc));
                    continue;
                }

                if (c == '"')
                {
                    Advance();
                    StringBuilder sb = new StringBuilder();
                    while (Peek(0) != '"' && Peek(0) != '\0')
                    {
                        char ch = Advance();
                        if (ch == '\r' || ch == '\n') throw new CompilerException("String literal cannot span across lines", tokLoc);
                        if (ch == '\\')
                        {
                            char esc = Advance();
                            if (esc == 'n') sb.Append('\n');
                            else if (esc == 'r') sb.Append('\r');
                            else if (esc == 't') sb.Append('\t');
                            else if (esc == '"') sb.Append('"');
                            else if (esc == '\\') sb.Append('\\');
                            else throw new CompilerException("Unsupported string escape '\\" + esc + "'", tokLoc);
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                    }
                    if (Peek(0) != '"') throw new CompilerException("Unterminated string literal", tokLoc);
                    Advance();
                    tokens.Add(new Token(TokenKind.String, sb.ToString(), tokLoc));
                    continue;
                }

                Advance();
                switch (c)
                {
                    case '+':
                        if (Peek(0) == '+') { Advance(); tokens.Add(new Token(TokenKind.Inc, "++", tokLoc)); }
                        else tokens.Add(new Token(TokenKind.Plus, "+", tokLoc));
                        break;
                    case '-':
                        if (Peek(0) == '-') { Advance(); tokens.Add(new Token(TokenKind.Dec, "--", tokLoc)); }
                        else if (Peek(0) == '>') throw new CompilerException("Legacy '->' return arrow has been removed; use 'returns Type' or omit for inference", tokLoc);
                        else tokens.Add(new Token(TokenKind.Minus, "-", tokLoc));
                        break;
                    case '*': tokens.Add(new Token(TokenKind.Star, "*", tokLoc)); break;
                    case '/': tokens.Add(new Token(TokenKind.Slash, "/", tokLoc)); break;
                    case '%': tokens.Add(new Token(TokenKind.Percent, "%", tokLoc)); break;
                    case '(': tokens.Add(new Token(TokenKind.LParen, "(", tokLoc)); break;
                    case ')': tokens.Add(new Token(TokenKind.RParen, ")", tokLoc)); break;
                    case '{': tokens.Add(new Token(TokenKind.LBrace, "{", tokLoc)); break;
                    case '}': tokens.Add(new Token(TokenKind.RBrace, "}", tokLoc)); break;
                    case '.': tokens.Add(new Token(TokenKind.Dot, ".", tokLoc)); break;
                    case '\\': tokens.Add(new Token(TokenKind.Backslash, "\\", tokLoc)); break;
                    case ';': tokens.Add(new Token(TokenKind.Semicolon, ";", tokLoc)); break;
                    case ',': tokens.Add(new Token(TokenKind.Comma, ",", tokLoc)); break;
                    case '!':
                        if (Peek(0) == '=') { Advance(); tokens.Add(new Token(TokenKind.Ne, "!=", tokLoc)); }
                        else tokens.Add(new Token(TokenKind.Bang, "!", tokLoc));
                        break;
                    case '=':
                        if (Peek(0) == '=') { Advance(); tokens.Add(new Token(TokenKind.Eq, "==", tokLoc)); }
                        else tokens.Add(new Token(TokenKind.Assign, "=", tokLoc));
                        break;
                    case '<':
                        if (Peek(0) == '=') { Advance(); tokens.Add(new Token(TokenKind.Le, "<=", tokLoc)); }
                        else tokens.Add(new Token(TokenKind.Lt, "<", tokLoc));
                        break;
                    case '>':
                        if (Peek(0) == '=') { Advance(); tokens.Add(new Token(TokenKind.Ge, ">=", tokLoc)); }
                        else tokens.Add(new Token(TokenKind.Gt, ">", tokLoc));
                        break;
                    case '&':
                        if (Peek(0) == '&') { Advance(); tokens.Add(new Token(TokenKind.AndAnd, "&&", tokLoc)); }
                        else throw new CompilerException("Expected '&&' for logical AND", tokLoc);
                        break;
                    case '|':
                        if (Peek(0) == '|') { Advance(); tokens.Add(new Token(TokenKind.OrOr, "||", tokLoc)); }
                        else throw new CompilerException("Expected '||' for logical OR", tokLoc);
                        break;
                    default:
                        throw new CompilerException("Unexpected character '" + c + "'", tokLoc);
                }
            }
        }
    }
}
