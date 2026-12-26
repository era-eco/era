using System;
using System.Collections.Generic;
using Era.M1.Compiler.Lexer;

namespace Era.M1.Compiler.Parser
{
    public sealed class Parser
    {
        private static readonly string[] BuiltinTypeNames = new string[]
        {
            "int", "long", "float", "double", "bool", "byte", "short", "char", "void",
            "String", "Integer", "Long", "Float", "Double", "Boolean", "Byte", "Short", "Character",
            "Number", "BigInt", "BigDecimal",
            "Error", "Exception", "RuntimeError", "InvalidArgumentError", "NullReferenceError",
            "IndexOutOfBoundsError", "ArithmeticError", "StateError", "IOError", "NotFoundError",
            "TimeoutError", "ParseError",
            "List", "Map", "Set", "Collections"
        };

        private readonly List<Token> _tokens;
        private int _index;
        private int _parenDepth;
        private int _loopHeaderDepth;
        private int _loopTempCounter;
        private int _usingArgDepth;
        private readonly SourceSpan _fallbackSpan;
        private readonly HashSet<string> _declaredTypeNames;
        private readonly Dictionary<string, int> _genericTypeArities;
        private readonly Stack<HashSet<string>> _genericParamScopes;

        public Parser(List<Token> tokens)
            : this(tokens, null, null)
        {
        }

        public Parser(List<Token> tokens, IEnumerable<string> externalTypeNames)
            : this(tokens, externalTypeNames, null)
        {
        }

        public Parser(
            List<Token> tokens,
            IEnumerable<string> externalTypeNames,
            IDictionary<string, int> externalGenericArities)
        {
            _tokens = tokens ?? new List<Token>();
            _index = 0;
            _parenDepth = 0;
            _usingArgDepth = 0;
            _declaredTypeNames = new HashSet<string>(StringComparer.Ordinal);
            _genericTypeArities = new Dictionary<string, int>(StringComparer.Ordinal);

            // Pre-register built-in capitalized types and generic arities
            _declaredTypeNames.Add("String");
            _declaredTypeNames.Add("Integer");
            _declaredTypeNames.Add("Long");
            _declaredTypeNames.Add("Float");
            _declaredTypeNames.Add("Double");
            _declaredTypeNames.Add("Boolean");
            _declaredTypeNames.Add("Byte");
            _declaredTypeNames.Add("Short");
            _declaredTypeNames.Add("Character");
            _declaredTypeNames.Add("Map");
            _declaredTypeNames.Add("Set");
            _declaredTypeNames.Add("Collections");

            _genericTypeArities["List"] = 1;
            _genericTypeArities["Set"] = 1;
            _genericTypeArities["Map"] = 2;
            _genericTypeArities["Optional"] = 1;
            _genericTypeArities["Stack"] = 1;
            _genericTypeArities["Queue"] = 1;
            _genericTypeArities["Stream"] = 1;
            _genericTypeArities["StringMap"] = 1;

            PreScanDeclaredTypes(_tokens, _declaredTypeNames, _genericTypeArities);

            if (externalTypeNames != null)
            {
                foreach (string ext in externalTypeNames)
                {
                    if (!string.IsNullOrEmpty(ext))
                    {
                        _declaredTypeNames.Add(ext);
                    }
                }
            }

            if (externalGenericArities != null)
            {
                foreach (KeyValuePair<string, int> kv in externalGenericArities)
                {
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0)
                    {
                        _genericTypeArities[kv.Key] = kv.Value;
                    }
                }
            }

            _genericParamScopes = new Stack<HashSet<string>>();
            if (_tokens.Count > 0)
            {
                _fallbackSpan = _tokens[_tokens.Count - 1].Span;
            }
            else
            {
                _fallbackSpan = new SourceSpan(string.Empty, 1, 1);
            }
        }

        private bool IsKnownTypeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (_declaredTypeNames.Contains(name)) return true;
            foreach (HashSet<string> scope in _genericParamScopes)
            {
                if (scope.Contains(name)) return true;
            }
            return false;
        }

        private static bool IsContextualOf(Token tok)
        {
            return tok.Kind == TokenKind.Ident && string.Equals(tok.Lexeme, "of", StringComparison.Ordinal);
        }

        private static void PreScanDeclaredTypes(
            List<Token> tokens,
            HashSet<string> names,
            Dictionary<string, int> genericArities)
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Kind != TokenKind.KwType &&
                    tokens[i].Kind != TokenKind.KwInterface &&
                    tokens[i].Kind != TokenKind.KwEnum) continue;

                int j = i + 1;
                while (j < tokens.Count && tokens[j].Kind == TokenKind.Newline) j++;
                if (j >= tokens.Count || tokens[j].Kind != TokenKind.Ident) continue;

                string typeName = tokens[j].Lexeme;
                names.Add(typeName);

                if (tokens[i].Kind == TokenKind.KwEnum) continue;

                int k = j + 1;
                while (k < tokens.Count && tokens[k].Kind == TokenKind.Newline) k++;
                if (k >= tokens.Count) continue;

                if (tokens[k].Kind == TokenKind.Lt)
                {
                    int arity = 0;
                    k++;
                    while (k < tokens.Count && tokens[k].Kind != TokenKind.Gt && tokens[k].Kind != TokenKind.LBrace && tokens[k].Kind != TokenKind.KwImplements && tokens[k].Kind != TokenKind.KwExtends)
                    {
                        if (tokens[k].Kind == TokenKind.Ident) arity++;
                        k++;
                    }
                    if (arity > 0)
                    {
                        genericArities[typeName] = arity;
                    }
                }
                else if (IsContextualOf(tokens[k]))
                {
                    int arity = 0;
                    k++;
                    while (k < tokens.Count && tokens[k].Kind != TokenKind.LBrace && tokens[k].Kind != TokenKind.KwImplements && tokens[k].Kind != TokenKind.KwExtends && tokens[k].Kind != TokenKind.Eof)
                    {
                        if (tokens[k].Kind == TokenKind.Ident) arity++;
                        k++;
                    }
                    if (arity > 0)
                    {
                        genericArities[typeName] = arity;
                    }
                }
            }
        }

        private static void CheckNotReserved(Token tok)
        {
            if (tok.Kind == TokenKind.ReservedKeyword)
            {
                throw new ParseException(
                    string.Format("Keyword '{0}' is reserved for future use", tok.Lexeme),
                    tok.Span);
            }
        }

        private static void CheckValidDeclaredIdentifier(Token tok)
        {
            CheckNotReserved(tok);
            if (tok.Kind == TokenKind.Ident && string.Equals(tok.Lexeme, "this", StringComparison.Ordinal))
            {
                throw new ParseException("Keyword 'this' is reserved for future use", tok.Span);
            }
        }

        private void ThrowUnknownOrDeprecatedTypeError(Token tok)
        {
            CheckNotReserved(tok);
            if (tok.Kind == TokenKind.Ident)
            {
                if (string.Equals(tok.Lexeme, "string", StringComparison.Ordinal))
                {
                    throw new ParseException("Non-primitive/type name must use 'String' (not 'string')", tok.Span);
                }
                if (string.Equals(tok.Lexeme, "boolean", StringComparison.Ordinal))
                {
                    throw new ParseException("Non-primitive/type name must use 'bool' (not 'boolean')", tok.Span);
                }
                if (string.Equals(tok.Lexeme, "number", StringComparison.Ordinal))
                {
                    throw new ParseException("Type 'number' was removed — use 'int', 'long', 'float', or 'double'", tok.Span);
                }
                if (string.Equals(tok.Lexeme, "Int", StringComparison.Ordinal))
                {
                    throw new ParseException("Unknown type 'Int' — did you mean 'int' or 'Integer'?", tok.Span);
                }
                if (string.Equals(tok.Lexeme, "Bool", StringComparison.Ordinal))
                {
                    throw new ParseException("Unknown type 'Bool' — did you mean 'bool' or 'Boolean'?", tok.Span);
                }
                if (string.Equals(tok.Lexeme, "Char", StringComparison.Ordinal))
                {
                    throw new ParseException("Unknown type 'Char' — did you mean 'char' or 'Character'?", tok.Span);
                }
                string suggestion = SuggestTypeName(tok.Lexeme);
                if (suggestion != null)
                {
                    throw new ParseException(
                        string.Format("Unknown type '{0}' — did you mean '{1}'?", tok.Lexeme, suggestion),
                        tok.Span);
                }
                throw new ParseException(string.Format("Unknown type '{0}'", tok.Lexeme), tok.Span);
            }

            throw new ParseException(
                string.Format("Expected type name, found '{0}'", DescribeToken(tok)),
                tok.Span);
        }

        private string SuggestTypeName(string badName)
        {
            if (string.IsNullOrEmpty(badName)) return null;
            if (string.Equals(badName, "str", StringComparison.OrdinalIgnoreCase)) return "String";
            if (string.Equals(badName, "list", StringComparison.Ordinal)) return "List";
            if (string.Equals(badName, "map", StringComparison.Ordinal)) return "Map";
            if (string.Equals(badName, "set", StringComparison.Ordinal)) return "Set";

            string best = null;
            int bestDist = 3;
            for (int i = 0; i < BuiltinTypeNames.Length; i++)
            {
                int d = EditDistance(badName, BuiltinTypeNames[i]);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = BuiltinTypeNames[i];
                }
            }
            foreach (string decl in _declaredTypeNames)
            {
                int d = EditDistance(badName, decl);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = decl;
                }
            }
            return best;
        }

        private static int EditDistance(string a, string b)
        {
            if (a == null || b == null) return 99;
            int n = a.Length;
            int m = b.Length;
            if (Math.Abs(n - m) > 2) return 99;
            int[,] dp = new int[n + 1, m + 1];
            for (int i = 0; i <= n; i++) dp[i, 0] = i;
            for (int j = 0; j <= m; j++) dp[0, j] = j;
            for (int i = 1; i <= n; i++)
            {
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int del = dp[i - 1, j] + 1;
                    int ins = dp[i, j - 1] + 1;
                    int sub = dp[i - 1, j - 1] + cost;
                    int best = del < ins ? del : ins;
                    dp[i, j] = best < sub ? best : sub;
                }
            }
            return dp[n, m];
        }

        public ProgramNode ParseProgram()
        {
            var uses = new List<UseDeclNode>();
            var types = new List<TypeDeclNode>();
            var interfaces = new List<InterfaceDeclNode>();
            var enums = new List<EnumDeclNode>();
            var functions = new List<FunctionDeclNode>();
            var topLevel = new List<StmtNode>();

            SkipNewlines();
            SourceSpan startSpan = Peek().Span;

            while (Peek().Kind != TokenKind.Eof)
            {
                CheckNotReserved(Peek());
                if (Peek().Kind == TokenKind.KwUse)
                {
                    uses.Add(ParseUseDecl());
                }
                else if (Peek().Kind == TokenKind.KwInterface)
                {
                    interfaces.Add(ParseInterfaceDecl());
                }
                else if (Peek().Kind == TokenKind.KwEnum)
                {
                    enums.Add(ParseEnumDecl());
                }
                else if (Peek().Kind == TokenKind.KwAbstract || Peek().Kind == TokenKind.KwFinal)
                {
                    bool isAbstractType = false;
                    bool isFinalType = false;
                    while (Peek().Kind == TokenKind.KwAbstract || Peek().Kind == TokenKind.KwFinal)
                    {
                        Token mod = Advance();
                        if (mod.Kind == TokenKind.KwAbstract) isAbstractType = true;
                        else isFinalType = true;
                        SkipNewlines();
                    }
                    if (isAbstractType && isFinalType)
                    {
                        throw new ParseException("A type cannot be both 'abstract' and 'final'", Peek().Span);
                    }
                    types.Add(ParseTypeDecl(isAbstractType, isFinalType));
                }
                else if (Peek().Kind == TokenKind.KwType)
                {
                    types.Add(ParseTypeDecl(false, false));
                }
                else if (Peek().Kind == TokenKind.KwFunction)
                {
                    functions.Add(ParseFunctionDecl(false));
                }
                else
                {
                    topLevel.Add(ParseStatement());
                }

                SkipNewlines();
            }

            return new ProgramNode(uses, interfaces, enums, types, functions, topLevel, startSpan);
        }

        private UseDeclNode ParseUseDecl()
        {
            Token useTok = Expect(TokenKind.KwUse, "Expected 'use'");
            SkipNewlines();
            Token target = Peek();
            CheckNotReserved(target);
            string moduleSpec;
            bool isPathLiteral = false;
            if (target.Kind == TokenKind.StringLiteral)
            {
                Advance();
                moduleSpec = target.Lexeme;
                isPathLiteral = true;
            }
            else if (target.Kind == TokenKind.Ident)
            {
                Advance();
                moduleSpec = target.Lexeme;
                // Dotted module imports: use helpers.student or use era.base.*
                while (PeekRawAt(0).Kind == TokenKind.Dot &&
                       PeekRawAt(1).Kind == TokenKind.Ident &&
                       PeekRawAt(1).Span.Line == PeekRawAt(0).Span.Line)
                {
                    Advance(); // '.'
                    Token seg = Advance(); // Ident
                    moduleSpec = moduleSpec + "." + seg.Lexeme;
                }
                if (PeekRawAt(0).Kind == TokenKind.Dot &&
                    PeekRawAt(1).Kind == TokenKind.Star &&
                    PeekRawAt(1).Span.Line == PeekRawAt(0).Span.Line)
                {
                    Advance(); // '.'
                    Advance(); // '*'
                    moduleSpec = moduleSpec + ".*";
                }
            }
            else
            {
                throw new ParseException(
                    string.Format("Expected module name or path after 'use', found '{0}'", DescribeToken(target)),
                    target.Span);
            }

            ConsumeStatementTerminator();
            return new UseDeclNode(moduleSpec, isPathLiteral, useTok.Span);
        }

        private List<string> ParseOptionalTypeParamNames(bool forFunction)
        {
            var typeParams = new List<string>();
            if (Peek().Kind == TokenKind.Lt)
            {
                Advance(); // '<'
                SkipNewlines();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                Token first = ExpectIdentDecl("Expected generic type parameter name");
                typeParams.Add(first.Lexeme);
                seen.Add(first.Lexeme);

                while (true)
                {
                    SkipNewlines();
                    if (Peek().Kind == TokenKind.Comma)
                    {
                        Advance();
                        SkipNewlines();
                        Token next = ExpectIdentDecl("Expected generic type parameter name");
                        if (!seen.Add(next.Lexeme))
                        {
                            throw new ParseException("Duplicate generic type parameter '" + next.Lexeme + "'", next.Span);
                        }
                        typeParams.Add(next.Lexeme);
                    }
                    else
                    {
                        break;
                    }
                }

                SkipNewlines();
                Expect(TokenKind.Gt, "Expected '>' after generic type parameters");
                return typeParams;
            }

            if (IsContextualOf(Peek()))
            {
                Advance(); // 'of'
                SkipNewlines();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                Token first = ExpectIdentDecl("Expected generic type parameter name after 'of'");
                typeParams.Add(first.Lexeme);
                seen.Add(first.Lexeme);

                while (true)
                {
                    SkipNewlines();
                    TokenKind nextKind = Peek().Kind;
                    if (nextKind == TokenKind.Comma || nextKind == TokenKind.KwAnd)
                    {
                        if (forFunction && nextKind == TokenKind.KwAnd)
                        {
                            // In function headers, stop if 'and' doesn't lead to another type param
                            Token afterAnd = PeekNonNewlineTokenAtOffset(1);
                            if (afterAnd.Kind != TokenKind.Ident) break;
                        }
                        Advance();
                        SkipNewlines();
                        Token next = ExpectIdentDecl("Expected generic type parameter name");
                        if (!seen.Add(next.Lexeme))
                        {
                            throw new ParseException("Duplicate generic type parameter '" + next.Lexeme + "'", next.Span);
                        }
                        typeParams.Add(next.Lexeme);
                    }
                    else
                    {
                        break;
                    }
                }

                return typeParams;
            }

            return typeParams;
        }

        private InterfaceDeclNode ParseInterfaceDecl()
        {
            Token ifaceTok = Expect(TokenKind.KwInterface, "Expected 'interface'");
            SkipNewlines();
            Token nameTok = ExpectIdentDecl("Expected interface name after 'interface'");
            SkipNewlines();
            List<string> typeParams = ParseOptionalTypeParamNames(false);
            SkipNewlines();
            Expect(TokenKind.LBrace, "Expected '{' after interface name");

            var methods = new List<InterfaceMethodDeclNode>();
            var gpScope = new HashSet<string>(typeParams, StringComparer.Ordinal);
            _genericParamScopes.Push(gpScope);
            try
            {
                SkipNewlines();
                while (Peek().Kind != TokenKind.RBrace)
                {
                    if (Peek().Kind == TokenKind.Eof)
                    {
                        throw new ParseException("Unterminated 'interface' body", ifaceTok.Span);
                    }
                    if (Peek().Kind == TokenKind.KwPublic)
                    {
                        Advance();
                        SkipNewlines();
                    }
                    Token fnTok = Expect(TokenKind.KwFunction, "Expected 'function' declaration in interface '" + nameTok.Lexeme + "'");
                    SkipNewlines();
                    Token methodNameTok = ExpectIdentDeclAllowMembers("Expected method name in interface '" + nameTok.Lexeme + "'");
                    var parameters = new List<ParamDecl>();
                    SkipNewlines();
                    if (Peek().Kind == TokenKind.KwUsing)
                    {
                        Advance();
                        SkipNewlines();
                        parameters.AddRange(ParseParamList());
                    }
                    else if (Peek().Kind == TokenKind.LParen)
                    {
                        Advance();
                        _parenDepth++;
                        SkipNewlines();
                        if (Peek().Kind != TokenKind.RParen)
                        {
                            parameters.AddRange(ParseParamList());
                        }
                        Expect(TokenKind.RParen, "Expected ')' after interface method parameters");
                        _parenDepth--;
                    }
                    SkipNewlines();
                    TypeRefNode returnTypeRef = new TypeRefNode("void", fnTok.Span);
                    bool hasExplicitReturn = false;
                    if (Peek().Kind == TokenKind.KwReturns)
                    {
                        Advance();
                        SkipNewlines();
                        returnTypeRef = ParseTypeRef(true);
                        hasExplicitReturn = true;
                        SkipNewlines();
                    }
                    ConsumeStatementTerminator();
                    methods.Add(new InterfaceMethodDeclNode(methodNameTok.Lexeme, parameters, returnTypeRef, hasExplicitReturn, fnTok.Span));
                    SkipNewlines();
                }
                Expect(TokenKind.RBrace, "Expected '}'");
            }
            finally
            {
                _genericParamScopes.Pop();
            }

            return new InterfaceDeclNode(nameTok.Lexeme, typeParams, methods, ifaceTok.Span);
        }

        private EnumDeclNode ParseEnumDecl()
        {
            Token enumTok = Expect(TokenKind.KwEnum, "Expected 'enum'");
            SkipNewlines();
            Token nameTok = ExpectIdentDecl("Expected enum name after 'enum'");
            SkipNewlines();
            Expect(TokenKind.LBrace, "Expected '{' after enum name");

            var members = new List<EnumMemberNode>();
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            SkipNewlines();
            while (Peek().Kind != TokenKind.RBrace)
            {
                if (Peek().Kind == TokenKind.Eof)
                {
                    throw new ParseException("Unterminated 'enum' body", enumTok.Span);
                }
                Token memberTok = ExpectIdentDecl("Expected enum member name in enum '" + nameTok.Lexeme + "'");
                if (!seenNames.Add(memberTok.Lexeme))
                {
                    throw new ParseException(string.Format("Duplicate enum member '{0}' in enum '{1}'", memberTok.Lexeme, nameTok.Lexeme), memberTok.Span);
                }
                members.Add(new EnumMemberNode(memberTok.Lexeme, members.Count, memberTok.Span));
                SkipNewlines();
                if (Peek().Kind == TokenKind.Comma)
                {
                    Advance();
                    SkipNewlines();
                }
                else if (Peek().Kind == TokenKind.Semicolon)
                {
                    Advance();
                    SkipNewlines();
                }
                else if (Peek().Kind != TokenKind.RBrace)
                {
                    throw new ParseException("Expected ',' or '}' in enum '" + nameTok.Lexeme + "'", Peek().Span);
                }
            }
            Expect(TokenKind.RBrace, "Expected '}'");
            if (members.Count == 0)
            {
                throw new ParseException(string.Format("Enum '{0}' must declare at least one member", nameTok.Lexeme), enumTok.Span);
            }
            return new EnumDeclNode(nameTok.Lexeme, members, enumTok.Span);
        }

        private Token ExpectIdentDeclAllowMembers(string message)
        {
            Token tok = Peek();
            if (tok.Kind == TokenKind.Ident || tok.Kind == TokenKind.KwUsing || tok.Kind == TokenKind.KwAnd)
            {
                return Advance();
            }
            CheckNotReserved(tok);
            throw new ParseException(message + ", found '" + DescribeToken(tok) + "'", tok.Span);
        }

        private MemberVisibility ParseOptionalVisibility()
        {
            Token cur = Peek();
            if (cur.Kind == TokenKind.KwPublic)
            {
                Advance();
                SkipNewlines();
                return MemberVisibility.Public;
            }
            if (cur.Kind == TokenKind.KwProtected)
            {
                Advance();
                SkipNewlines();
                return MemberVisibility.Protected;
            }
            if (cur.Kind == TokenKind.KwPrivate)
            {
                Advance();
                SkipNewlines();
                return MemberVisibility.Private;
            }
            return MemberVisibility.Public;
        }

        private Dictionary<string, string> ParseOptionalTypeConstraints(List<string> typeParams)
        {
            var constraints = new Dictionary<string, string>(StringComparer.Ordinal);
            if (typeParams == null || typeParams.Count == 0)
            {
                return constraints;
            }
            while (Peek().Kind == TokenKind.Ident && string.Equals(Peek().Lexeme, "where", StringComparison.Ordinal))
            {
                Advance(); // 'where'
                SkipNewlines();
                Token paramTok = ExpectIdentDecl("Expected generic type parameter name after 'where'");
                if (!typeParams.Contains(paramTok.Lexeme))
                {
                    throw new ParseException(string.Format("Unknown type parameter '{0}' in 'where' constraint", paramTok.Lexeme), paramTok.Span);
                }
                SkipNewlines();
                Token isTok = Peek();
                if (isTok.Kind != TokenKind.Ident || !string.Equals(isTok.Lexeme, "is", StringComparison.Ordinal))
                {
                    throw new ParseException("Expected 'is' in generic constraint ('where T is Constraint')", isTok.Span);
                }
                Advance(); // 'is'
                SkipNewlines();
                Token constraintTok = ExpectIdentDecl("Expected constraint type or interface name after 'is'");
                constraints[paramTok.Lexeme] = constraintTok.Lexeme;
                SkipNewlines();
                if (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                {
                    Advance();
                    SkipNewlines();
                    if (Peek().Kind == TokenKind.Ident && !string.Equals(Peek().Lexeme, "where", StringComparison.Ordinal))
                    {
                        Token nextParam = ExpectIdentDecl("Expected generic type parameter name");
                        if (!typeParams.Contains(nextParam.Lexeme))
                        {
                            throw new ParseException(string.Format("Unknown type parameter '{0}' in 'where' constraint", nextParam.Lexeme), nextParam.Span);
                        }
                        SkipNewlines();
                        Token nextIs = Peek();
                        if (nextIs.Kind != TokenKind.Ident || !string.Equals(nextIs.Lexeme, "is", StringComparison.Ordinal))
                        {
                            throw new ParseException("Expected 'is' in generic constraint ('where T is Constraint')", nextIs.Span);
                        }
                        Advance();
                        SkipNewlines();
                        Token nextConstraint = ExpectIdentDecl("Expected constraint type or interface name after 'is'");
                        constraints[nextParam.Lexeme] = nextConstraint.Lexeme;
                        SkipNewlines();
                    }
                }
            }
            return constraints;
        }

        private MatchExpr ParseMatchExpr()
        {
            Token matchTok = Expect(TokenKind.KwMatch, "Expected 'match'");
            SkipNewlines();
            ExprNode subject = ParseExpr();
            SkipNewlines();
            Expect(TokenKind.LBrace, "Expected '{' after match subject");
            SkipNewlines();

            var arms = new List<MatchArmNode>();
            while (Peek().Kind != TokenKind.RBrace)
            {
                if (Peek().Kind == TokenKind.Eof)
                {
                    throw new ParseException("Unterminated 'match' expression", matchTok.Span);
                }

                Token armTok = Peek();
                MatchArmKind kind;
                string typeOrEnum = null;
                string memberOrBinding = null;
                ExprNode literalExpr = null;

                if (armTok.Kind == TokenKind.Ident && string.Equals(armTok.Lexeme, "_", StringComparison.Ordinal))
                {
                    Advance();
                    kind = MatchArmKind.Wildcard;
                }
                else if (armTok.Kind == TokenKind.IntLiteral ||
                         armTok.Kind == TokenKind.LongLiteral ||
                         armTok.Kind == TokenKind.FloatLiteral ||
                         armTok.Kind == TokenKind.DoubleLiteral ||
                         armTok.Kind == TokenKind.CharLiteral ||
                         armTok.Kind == TokenKind.StringLiteral ||
                         armTok.Kind == TokenKind.KwTrue ||
                         armTok.Kind == TokenKind.KwFalse ||
                         armTok.Kind == TokenKind.KwNull ||
                         armTok.Kind == TokenKind.Minus)
                {
                    literalExpr = ParseUnary();
                    kind = MatchArmKind.Literal;
                }
                else if (armTok.Kind == TokenKind.Ident)
                {
                    Advance();
                    SkipNewlines();
                    if (Peek().Kind == TokenKind.Dot)
                    {
                        Advance();
                        SkipNewlines();
                        Token memTok = ExpectIdentDecl("Expected enum member name after '.' in match arm");
                        kind = MatchArmKind.QualifiedEnum;
                        typeOrEnum = armTok.Lexeme;
                        memberOrBinding = memTok.Lexeme;
                    }
                    else if (Peek().Kind == TokenKind.Ident)
                    {
                        Token bindTok = Advance();
                        kind = MatchArmKind.TypeBinding;
                        typeOrEnum = armTok.Lexeme;
                        memberOrBinding = bindTok.Lexeme;
                    }
                    else
                    {
                        kind = MatchArmKind.EnumOrIdent;
                        typeOrEnum = armTok.Lexeme;
                    }
                }
                else
                {
                    throw new ParseException("Unexpected token '" + DescribeToken(armTok) + "' in match arm pattern", armTok.Span);
                }

                SkipNewlines();
                if (Peek().Kind == TokenKind.Arrow || Peek().Kind == TokenKind.FatArrow)
                {
                    Advance();
                }
                else
                {
                    throw new ParseException("Expected '->' after match pattern", Peek().Span);
                }
                SkipNewlines();
                ExprNode armBody = ParseExpr();
                arms.Add(new MatchArmNode(kind, typeOrEnum, memberOrBinding, literalExpr, armBody, armTok.Span));

                SkipNewlines();
                if (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.Semicolon)
                {
                    Advance();
                    SkipNewlines();
                }
            }

            Expect(TokenKind.RBrace, "Expected '}' at end of match expression");
            if (arms.Count == 0)
            {
                throw new ParseException("'match' expression must contain at least one arm", matchTok.Span);
            }
            return new MatchExpr(subject, arms, matchTok.Span);
        }

        private TypeDeclNode ParseTypeDecl()
        {
            return ParseTypeDecl(false, false);
        }

        private TypeDeclNode ParseTypeDecl(bool isAbstractType, bool isFinalType)
        {
            Token typeTok = Expect(TokenKind.KwType, "Expected 'type'");
            SkipNewlines();
            Token nameTok = ExpectIdentDecl("Expected type name after 'type'");
            SkipNewlines();
            List<string> typeParams = ParseOptionalTypeParamNames(false);
            SkipNewlines();
            Dictionary<string, string> typeConstraints = ParseOptionalTypeConstraints(typeParams);
            SkipNewlines();

            string baseTypeName = null;
            if (Peek().Kind == TokenKind.KwExtends)
            {
                Advance();
                SkipNewlines();
                Token baseTok = ExpectIdentDecl("Expected base type name after 'extends'");
                baseTypeName = baseTok.Lexeme;
                SkipNewlines();
            }

            var implementedInterfaces = new List<TypeRefNode>();
            if (Peek().Kind == TokenKind.KwImplements)
            {
                Advance();
                SkipNewlines();
                implementedInterfaces.Add(ParseTypeRef(false));
                SkipNewlines();
                while (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                {
                    Advance();
                    SkipNewlines();
                    implementedInterfaces.Add(ParseTypeRef(false));
                    SkipNewlines();
                }
            }

            Expect(TokenKind.LBrace, "Expected '{' after type name");

            var fields = new List<FieldDeclNode>();
            var staticFields = new List<StaticFieldDeclNode>();
            var constructors = new List<ConstructorDeclNode>();
            var methods = new List<FunctionDeclNode>();

            var gpScope = new HashSet<string>(typeParams, StringComparer.Ordinal);
            _genericParamScopes.Push(gpScope);
            try
            {
                SkipNewlines();
                while (Peek().Kind != TokenKind.RBrace)
                {
                    if (Peek().Kind == TokenKind.Eof)
                    {
                        throw new ParseException("Unterminated 'type' body", typeTok.Span);
                    }

                    MemberVisibility visibility = ParseOptionalVisibility();
                    bool isOverride = false;
                    bool isAbstractMethod = false;
                    bool isFinalMethod = false;
                    while (Peek().Kind == TokenKind.KwOverride ||
                           Peek().Kind == TokenKind.KwAbstract ||
                           Peek().Kind == TokenKind.KwFinal)
                    {
                        Token mod = Advance();
                        if (mod.Kind == TokenKind.KwOverride) isOverride = true;
                        else if (mod.Kind == TokenKind.KwAbstract) isAbstractMethod = true;
                        else isFinalMethod = true;
                        SkipNewlines();
                        if (visibility == MemberVisibility.Public &&
                            (Peek().Kind == TokenKind.KwPublic || Peek().Kind == TokenKind.KwProtected || Peek().Kind == TokenKind.KwPrivate))
                        {
                            visibility = ParseOptionalVisibility();
                        }
                    }

                    Token cur = Peek();
                    CheckNotReserved(cur);
                    if (cur.Kind == TokenKind.KwStatic)
                    {
                        Advance(); // 'static'
                        SkipNewlines();
                        if (Peek().Kind == TokenKind.KwFunction)
                        {
                            methods.Add(ParseFunctionDecl(true, true, visibility, isOverride, isAbstractMethod, isFinalMethod));
                        }
                        else
                        {
                            staticFields.Add(ParseStaticFieldDecl(cur.Span, visibility));
                        }
                    }
                    else if (cur.Kind == TokenKind.KwConst)
                    {
                        Advance(); // 'const'
                        SkipNewlines();
                        staticFields.Add(ParseStaticFieldDecl(cur.Span, visibility));
                    }
                    else if (cur.Kind == TokenKind.KwFunction)
                    {
                        methods.Add(ParseFunctionDecl(false, true, visibility, isOverride, isAbstractMethod, isFinalMethod));
                    }
                    else if (cur.Kind == TokenKind.Ident &&
                             string.Equals(cur.Lexeme, nameTok.Lexeme, StringComparison.Ordinal) &&
                             IsConstructorStart())
                    {
                        constructors.Add(ParseConstructorDecl(nameTok.Lexeme, visibility));
                    }
                    else
                    {
                        SourceSpan fieldSpan = cur.Span;
                        TypeRefNode fieldTypeRef = ParseTypeRef(false);
                        SkipNewlines();
                        Token fieldNameTok = ExpectIdentDecl("Expected field name in type '" + nameTok.Lexeme + "'");
                        ExprNode initializer = null;
                        if (Peek().Kind == TokenKind.Equals)
                        {
                            Advance(); // '='
                            SkipNewlines();
                            initializer = ParseExpr();
                        }
                        ConsumeStatementTerminator();
                        fields.Add(new FieldDeclNode(fieldNameTok.Lexeme, fieldTypeRef, initializer, visibility, fieldSpan));
                    }

                    SkipNewlines();
                }

                Expect(TokenKind.RBrace, "Expected '}'");
            }
            finally
            {
                _genericParamScopes.Pop();
            }

            var decl = new TypeDeclNode(nameTok.Lexeme, typeParams, implementedInterfaces, fields, staticFields, constructors, methods, baseTypeName, isAbstractType, isFinalType, typeTok.Span);
            foreach (KeyValuePair<string, string> kv in typeConstraints)
            {
                decl.TypeConstraints[kv.Key] = kv.Value;
            }
            return decl;
        }

        private StaticFieldDeclNode ParseStaticFieldDecl(SourceSpan startSpan)
        {
            return ParseStaticFieldDecl(startSpan, MemberVisibility.Public);
        }

        private StaticFieldDeclNode ParseStaticFieldDecl(SourceSpan startSpan, MemberVisibility visibility)
        {
            TypeRefNode fType = ParseTypeRef(false);
            SkipNewlines();
            Token nameTok = ExpectIdentDecl("Expected constant field name");
            SkipNewlines();
            Expect(TokenKind.Equals, "Expected '=' after constant field name");
            SkipNewlines();
            ExprNode value = ParseExpr();
            ConsumeStatementTerminator();
            return new StaticFieldDeclNode(nameTok.Lexeme, fType, value, visibility, startSpan);
        }

        private bool IsConstructorStart()
        {
            TokenKind nextKind = PeekNonNewlineAtOffset(1);
            return nextKind == TokenKind.KwUsing
                || nextKind == TokenKind.LParen
                || nextKind == TokenKind.LBrace;
        }

        private ConstructorDeclNode ParseConstructorDecl(string typeName)
        {
            return ParseConstructorDecl(typeName, MemberVisibility.Public);
        }

        private ConstructorDeclNode ParseConstructorDecl(string typeName, MemberVisibility visibility)
        {
            Token ctorTok = Advance(); // constructor name == typeName
            var parameters = new List<ParamDecl>();

            SkipNewlines();
            if (Peek().Kind == TokenKind.KwUsing)
            {
                Advance();
                SkipNewlines();
                parameters.AddRange(ParseParamList());
            }
            else if (Peek().Kind == TokenKind.LParen)
            {
                Advance();
                _parenDepth++;
                SkipNewlines();
                if (Peek().Kind != TokenKind.RParen)
                {
                    parameters.AddRange(ParseParamList());
                }
                Expect(TokenKind.RParen, "Expected ')' after constructor parameters");
                _parenDepth--;
            }

            SkipNewlines();
            List<TypeRefNode> ctorThrows = ParseOptionalThrowsClause();
            SkipNewlines();
            List<StmtNode> body = ParseBracedBody();
            return new ConstructorDeclNode(typeName, parameters, ctorThrows, body, visibility, ctorTok.Span);
        }

        private List<TypeRefNode> ParseOptionalThrowsClause()
        {
            var throwsTypes = new List<TypeRefNode>();
            if (Peek().Kind != TokenKind.KwThrows)
            {
                return throwsTypes;
            }

            Advance(); // 'throws'
            SkipNewlines();
            throwsTypes.Add(ParseTypeRef(false));

            while (true)
            {
                SkipNewlines();
                if (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                {
                    Advance();
                    SkipNewlines();
                    throwsTypes.Add(ParseTypeRef(false));
                }
                else
                {
                    break;
                }
            }

            return throwsTypes;
        }

        private List<ParamDecl> ParseParamList()
        {
            var parameters = new List<ParamDecl>();
            parameters.Add(ParseParam());

            while (true)
            {
                SkipNewlines();
                if (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                {
                    Advance();
                    SkipNewlines();
                    parameters.Add(ParseParam());
                }
                else
                {
                    break;
                }
            }
            return parameters;
        }

        private FunctionDeclNode ParseFunctionDecl(bool isStatic)
        {
            return ParseFunctionDecl(isStatic, false, MemberVisibility.Public);
        }

        private FunctionDeclNode ParseFunctionDecl(bool isStatic, bool allowMemberKeywords)
        {
            return ParseFunctionDecl(isStatic, allowMemberKeywords, MemberVisibility.Public);
        }

        private FunctionDeclNode ParseFunctionDecl(bool isStatic, bool allowMemberKeywords, MemberVisibility visibility)
        {
            return ParseFunctionDecl(isStatic, allowMemberKeywords, visibility, false, false, false);
        }

        private FunctionDeclNode ParseFunctionDecl(bool isStatic, bool allowMemberKeywords, MemberVisibility visibility, bool isOverride, bool isAbstractMethod, bool isFinalMethod)
        {
            Token funcTok = Expect(TokenKind.KwFunction, "Expected 'function'");
            SkipNewlines();

            CheckNotReserved(Peek());
            Token nameTok = allowMemberKeywords && IsMemberNameToken(Peek().Kind)
                ? Advance()
                : ExpectIdentDecl("Expected function name");
            if (nameTok.Kind == TokenKind.Ident && string.Equals(nameTok.Lexeme, "this", StringComparison.Ordinal))
            {
                throw new ParseException("Keyword 'this' is reserved for future use", nameTok.Span);
            }
            SkipNewlines();
            List<string> typeParams = ParseOptionalTypeParamNames(true);
            var parameters = new List<ParamDecl>();

            var gpScope = new HashSet<string>(typeParams, StringComparer.Ordinal);
            _genericParamScopes.Push(gpScope);
            try
            {
                SkipNewlines();
                Dictionary<string, string> fnTypeConstraints = ParseOptionalTypeConstraints(typeParams);
                SkipNewlines();
                if (Peek().Kind == TokenKind.KwUsing)
                {
                    Advance(); // 'using'
                    SkipNewlines();
                    parameters.AddRange(ParseParamList());
                    SkipNewlines();
                }

                TypeRefNode returnTypeRef = new TypeRefNode("void", funcTok.Span);
                bool hasExplicitReturnType = false;
                if (Peek().Kind == TokenKind.KwReturns)
                {
                    Advance(); // 'returns'
                    SkipNewlines();
                    returnTypeRef = ParseTypeRef(true);
                    hasExplicitReturnType = true;
                    SkipNewlines();
                }

                List<TypeRefNode> throwsTypes = ParseOptionalThrowsClause();
                SkipNewlines();

                List<StmtNode> body;
                bool isBraced;

                if (isAbstractMethod)
                {
                    if (isFinalMethod)
                    {
                        throw new ParseException("A function cannot be both 'abstract' and 'final'", funcTok.Span);
                    }
                    ConsumeStatementTerminator();
                    body = new List<StmtNode>();
                    isBraced = false;
                }
                else if (Peek().Kind == TokenKind.LBrace)
                {
                    isBraced = true;
                    body = ParseBracedBody();
                }
                else if (Peek().Kind == TokenKind.Dot)
                {
                    isBraced = false;
                    bool isVoid = !hasExplicitReturnType ||
                        (returnTypeRef.Kind == TypeRefKind.Named && string.Equals(returnTypeRef.Name, "void", StringComparison.Ordinal));
                    body = ParseBracelessBody(funcTok, isVoid);
                }
                else
                {
                    Token bad = Peek();
                    CheckNotReserved(bad);
                    throw new ParseException(
                        string.Format("Expected '{{' or '.' to start function body, found '{0}'", DescribeToken(bad)),
                        bad.Span);
                }

                var fnDecl = new FunctionDeclNode(
                    nameTok.Lexeme,
                    typeParams,
                    parameters,
                    returnTypeRef,
                    hasExplicitReturnType,
                    throwsTypes,
                    body,
                    isBraced,
                    isStatic,
                    visibility,
                    isOverride,
                    isAbstractMethod,
                    isFinalMethod,
                    funcTok.Span);
                foreach (KeyValuePair<string, string> kv in fnTypeConstraints)
                {
                    fnDecl.TypeConstraints[kv.Key] = kv.Value;
                }
                return fnDecl;
            }
            finally
            {
                _genericParamScopes.Pop();
            }
        }

        private ParamDecl ParseParam()
        {
            bool hasExplicitType = false;
            Token first = Peek();
            CheckNotReserved(first);
            SourceSpan span = first.Span;
            TypeRefNode typeRef = null;

            if (IsTypedPrefixAtCurrent())
            {
                typeRef = ParseTypeRef(false);
                hasExplicitType = true;
                SkipNewlines();
            }
            else if (first.Kind == TokenKind.Ident && PeekNonNewlineAtOffset(1) == TokenKind.Ident)
            {
                ThrowUnknownOrDeprecatedTypeError(first);
            }

            Token nameTok = ExpectIdentDecl("Expected parameter name");
            return new ParamDecl(nameTok.Lexeme, typeRef, hasExplicitType, span);
        }

        private bool IsTypedPrefixAtCurrent()
        {
            Token tok = Peek();
            if (tok.Kind == TokenKind.KwInt ||
                tok.Kind == TokenKind.KwLong ||
                tok.Kind == TokenKind.KwFloat ||
                tok.Kind == TokenKind.KwDouble ||
                tok.Kind == TokenKind.KwBool ||
                tok.Kind == TokenKind.KwByte ||
                tok.Kind == TokenKind.KwShort ||
                tok.Kind == TokenKind.KwChar ||
                tok.Kind == TokenKind.KwList)
            {
                return true;
            }
            if (tok.Kind == TokenKind.LParen)
            {
                return ScanFunctionTypePrefix();
            }
            if (tok.Kind == TokenKind.Ident && IsKnownTypeName(tok.Lexeme))
            {
                int offset = 0;
                if (!TryScanTypeRef(ref offset)) return false;
                while (PeekRawAt(offset).Kind == TokenKind.Newline) offset++;
                return PeekRawAt(offset).Kind == TokenKind.Ident;
            }
            return false;
        }

        private bool TryScanTypeRef(ref int offset)
        {
            while (PeekRawAt(offset).Kind == TokenKind.Newline) offset++;
            Token tok = PeekRawAt(offset);

            if (tok.Kind == TokenKind.KwInt ||
                tok.Kind == TokenKind.KwLong ||
                tok.Kind == TokenKind.KwFloat ||
                tok.Kind == TokenKind.KwDouble ||
                tok.Kind == TokenKind.KwBool ||
                tok.Kind == TokenKind.KwByte ||
                tok.Kind == TokenKind.KwShort ||
                tok.Kind == TokenKind.KwChar ||
                tok.Kind == TokenKind.KwVoid)
            {
                offset++;
                return true;
            }

            if (tok.Kind == TokenKind.KwList)
            {
                offset++;
                int afterList = offset;
                while (PeekRawAt(afterList).Kind == TokenKind.Newline) afterList++;
                if (PeekRawAt(afterList).Kind == TokenKind.Lt)
                {
                    offset = afterList;
                    return TryScanAngleTypeArgs(ref offset);
                }
                if (IsContextualOf(PeekRawAt(afterList)))
                {
                    offset = afterList + 1;
                    return TryScanTypeRef(ref offset);
                }
                return true;
            }

            if (tok.Kind == TokenKind.LParen)
            {
                int depth = 0;
                while (true)
                {
                    Token t = PeekRawAt(offset);
                    if (t.Kind == TokenKind.Eof) return false;
                    if (t.Kind == TokenKind.LParen) depth++;
                    else if (t.Kind == TokenKind.RParen)
                    {
                        depth--;
                        if (depth == 0)
                        {
                            offset++;
                            break;
                        }
                    }
                    offset++;
                }
                while (PeekRawAt(offset).Kind == TokenKind.Newline) offset++;
                if (PeekRawAt(offset).Kind != TokenKind.Arrow) return false;
                offset++;
                return TryScanTypeRef(ref offset);
            }

            if (tok.Kind == TokenKind.Ident && IsKnownTypeName(tok.Lexeme))
            {
                string typeName = tok.Lexeme;
                offset++;
                int look = offset;
                while (PeekRawAt(look).Kind == TokenKind.Newline) look++;
                if (PeekRawAt(look).Kind == TokenKind.Lt)
                {
                    offset = look;
                    return TryScanAngleTypeArgs(ref offset);
                }
                if (IsContextualOf(PeekRawAt(look)))
                {
                    offset = look + 1;
                    if (!TryScanTypeRef(ref offset)) return false;
                    int arity;
                    if (!_genericTypeArities.TryGetValue(typeName, out arity))
                    {
                        arity = 1;
                    }
                    for (int a = 1; a < arity; a++)
                    {
                        int sepLook = offset;
                        while (PeekRawAt(sepLook).Kind == TokenKind.Newline) sepLook++;
                        TokenKind sk = PeekRawAt(sepLook).Kind;
                        if (sk == TokenKind.KwAnd || sk == TokenKind.Comma)
                        {
                            offset = sepLook + 1;
                            if (!TryScanTypeRef(ref offset)) return false;
                        }
                        else
                        {
                            break;
                        }
                    }
                    return true;
                }
                return true;
            }

            return false;
        }

        private bool TryScanAngleTypeArgs(ref int offset)
        {
            if (PeekRawAt(offset).Kind != TokenKind.Lt) return false;
            int angleDepth = 0;
            while (true)
            {
                Token t = PeekRawAt(offset);
                if (t.Kind == TokenKind.Eof) return false;
                if (t.Kind == TokenKind.Lt) angleDepth++;
                else if (t.Kind == TokenKind.Gt)
                {
                    angleDepth--;
                    offset++;
                    if (angleDepth == 0) return true;
                    continue;
                }
                else if (t.Kind != TokenKind.Ident &&
                         t.Kind != TokenKind.KwInt &&
                         t.Kind != TokenKind.KwLong &&
                         t.Kind != TokenKind.KwFloat &&
                         t.Kind != TokenKind.KwDouble &&
                         t.Kind != TokenKind.KwBool &&
                         t.Kind != TokenKind.KwByte &&
                         t.Kind != TokenKind.KwShort &&
                         t.Kind != TokenKind.KwChar &&
                         t.Kind != TokenKind.KwList &&
                         t.Kind != TokenKind.KwVoid &&
                         t.Kind != TokenKind.KwAnd &&
                         t.Kind != TokenKind.Comma &&
                         t.Kind != TokenKind.LParen &&
                         t.Kind != TokenKind.RParen &&
                         t.Kind != TokenKind.Arrow &&
                         t.Kind != TokenKind.Newline)
                {
                    return false;
                }
                offset++;
            }
        }

        private bool ScanFunctionTypePrefix()
        {
            int offset = 0;
            int depth = 0;
            while (true)
            {
                Token t = PeekRawAt(offset);
                if (t.Kind == TokenKind.Eof) return false;
                if (t.Kind == TokenKind.LParen) depth++;
                else if (t.Kind == TokenKind.RParen)
                {
                    depth--;
                    if (depth == 0)
                    {
                        offset++;
                        while (PeekRawAt(offset).Kind == TokenKind.Newline) offset++;
                        return PeekRawAt(offset).Kind == TokenKind.Arrow;
                    }
                }
                offset++;
            }
        }

        private TypeRefNode ParseTypeRef(bool allowVoid)
        {
            Token tok = Peek();
            CheckNotReserved(tok);

            if (tok.Kind == TokenKind.KwInt)
            {
                Advance();
                return new TypeRefNode("int", tok.Span);
            }
            if (tok.Kind == TokenKind.KwLong)
            {
                Advance();
                return new TypeRefNode("long", tok.Span);
            }
            if (tok.Kind == TokenKind.KwFloat)
            {
                Advance();
                return new TypeRefNode("float", tok.Span);
            }
            if (tok.Kind == TokenKind.KwDouble)
            {
                Advance();
                return new TypeRefNode("double", tok.Span);
            }
            if (tok.Kind == TokenKind.KwBool)
            {
                Advance();
                return new TypeRefNode("bool", tok.Span);
            }
            if (tok.Kind == TokenKind.KwByte)
            {
                Advance();
                return new TypeRefNode("byte", tok.Span);
            }
            if (tok.Kind == TokenKind.KwShort)
            {
                Advance();
                return new TypeRefNode("short", tok.Span);
            }
            if (tok.Kind == TokenKind.KwChar)
            {
                Advance();
                return new TypeRefNode("char", tok.Span);
            }
            if (tok.Kind == TokenKind.KwList)
            {
                Advance();
                if (Peek().Kind == TokenKind.Lt)
                {
                    Advance(); // '<'
                    SkipNewlines();
                    TypeRefNode inner = ParseTypeRef(false);
                    SkipNewlines();
                    Expect(TokenKind.Gt, "Expected '>' after List element type");
                    var args = new List<TypeRefNode>(1);
                    args.Add(inner);
                    return new TypeRefNode("List", args, tok.Span);
                }
                if (IsContextualOf(Peek()))
                {
                    Advance(); // 'of'
                    SkipNewlines();
                    TypeRefNode inner = ParseTypeRef(false);
                    var args = new List<TypeRefNode>(1);
                    args.Add(inner);
                    return new TypeRefNode("List", args, tok.Span);
                }
                throw new ParseException("Expected 'of' or '<' after 'List'", Peek().Span);
            }
            if (tok.Kind == TokenKind.LParen)
            {
                Advance(); // '('
                _parenDepth++;
                SkipNewlines();
                var pTypes = new List<TypeRefNode>();
                if (Peek().Kind != TokenKind.RParen)
                {
                    pTypes.Add(ParseTypeRef(false));
                    while (Peek().Kind == TokenKind.Comma)
                    {
                        Advance();
                        SkipNewlines();
                        pTypes.Add(ParseTypeRef(false));
                    }
                }
                Expect(TokenKind.RParen, "Expected ')' in function type");
                _parenDepth--;
                SkipNewlines();
                Expect(TokenKind.Arrow, "Expected '->' in function type");
                SkipNewlines();
                TypeRefNode retType = ParseTypeRef(true);
                return new TypeRefNode(pTypes, retType, tok.Span);
            }
            if (allowVoid && tok.Kind == TokenKind.KwVoid)
            {
                Advance();
                return new TypeRefNode("void", tok.Span);
            }
            if (tok.Kind == TokenKind.Ident && IsKnownTypeName(tok.Lexeme))
            {
                Advance();
                if (Peek().Kind == TokenKind.Lt)
                {
                    List<TypeRefNode> tArgs = ParseTypeArgList();
                    return new TypeRefNode(tok.Lexeme, tArgs, tok.Span);
                }
                if (IsContextualOf(Peek()))
                {
                    List<TypeRefNode> tArgs = ParseOfTypeArgList(tok.Lexeme);
                    return new TypeRefNode(tok.Lexeme, tArgs, tok.Span);
                }
                return new TypeRefNode(tok.Lexeme, tok.Span);
            }

            ThrowUnknownOrDeprecatedTypeError(tok);
            return null;
        }

        private List<TypeRefNode> ParseOfTypeArgList(string typeName)
        {
            Advance(); // contextual 'of'
            SkipNewlines();
            var typeArgs = new List<TypeRefNode>();
            typeArgs.Add(ParseTypeRef(false));

            int expectedArity;
            bool knownArity = _genericTypeArities.TryGetValue(typeName, out expectedArity);

            if (knownArity)
            {
                for (int i = 1; i < expectedArity; i++)
                {
                    if (Peek().Kind == TokenKind.KwAnd || Peek().Kind == TokenKind.Comma)
                    {
                        Advance();
                        SkipNewlines();
                        typeArgs.Add(ParseTypeRef(false));
                    }
                    else
                    {
                        break;
                    }
                }
            }
            else
            {
                while (true)
                {
                    if (Peek().Kind == TokenKind.Comma)
                    {
                        Advance();
                        SkipNewlines();
                        typeArgs.Add(ParseTypeRef(false));
                    }
                    else if (Peek().Kind == TokenKind.KwAnd)
                    {
                        // Consume 'and' only if what follows looks like a bare type argument (not `<Type> <paramName>`).
                        int look = 1;
                        if (TryScanTypeRef(ref look))
                        {
                            while (PeekRawAt(look).Kind == TokenKind.Newline) look++;
                            if (PeekRawAt(look).Kind != TokenKind.Ident)
                            {
                                Advance();
                                SkipNewlines();
                                typeArgs.Add(ParseTypeRef(false));
                                continue;
                            }
                        }
                        break;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            return typeArgs;
        }

        private List<TypeRefNode> ParseTypeArgList()
        {
            Expect(TokenKind.Lt, "Expected '<'");
            SkipNewlines();
            var typeArgs = new List<TypeRefNode>();
            typeArgs.Add(ParseTypeRef(false));
            while (true)
            {
                SkipNewlines();
                if (Peek().Kind == TokenKind.Comma)
                {
                    Advance();
                    SkipNewlines();
                    typeArgs.Add(ParseTypeRef(false));
                }
                else
                {
                    break;
                }
            }
            SkipNewlines();
            Expect(TokenKind.Gt, "Expected '>' after generic type arguments");
            return typeArgs;
        }

        private List<StmtNode> ParseBracedBody()
        {
            Expect(TokenKind.LBrace, "Expected '{'");
            var body = new List<StmtNode>();

            SkipNewlines();
            while (Peek().Kind != TokenKind.RBrace)
            {
                if (Peek().Kind == TokenKind.Eof)
                {
                    throw new ParseException("Unterminated '{' function body", Peek().Span);
                }

                body.Add(ParseStatement());
                SkipNewlines();
            }

            Expect(TokenKind.RBrace, "Expected '}'");
            return body;
        }

        private List<StmtNode> ParseBracelessBody(Token funcTok, bool isVoid)
        {
            Expect(TokenKind.Dot, "Expected '.'");
            var body = new List<StmtNode>();
            int lastStmtEndLine = funcTok.Span.Line;

            while (true)
            {
                SkipNewlines();
                Token tok = Peek();

                // Rule 1: EOF, 'function', 'type', or 'end'
                if (tok.Kind == TokenKind.Eof || tok.Kind == TokenKind.KwFunction || tok.Kind == TokenKind.KwType)
                {
                    break;
                }

                if (tok.Kind == TokenKind.KwEnd)
                {
                    Advance(); // 'end'
                    if (Peek().Kind == TokenKind.Dot || Peek().Kind == TokenKind.Semicolon)
                    {
                        Advance();
                    }
                    break;
                }

                // Rule 3: For void brace-less functions with >= 1 statement parsed,
                // next statement on a later line at column <= functionKeyword.Column ends body.
                if (isVoid && body.Count >= 1 && tok.Span.Line > lastStmtEndLine && tok.Span.Column <= funcTok.Span.Column)
                {
                    break;
                }

                StmtNode stmt = ParseStatement();
                body.Add(stmt);
                lastStmtEndLine = PreviousToken().Span.Line;

                // Rule 2: 'return' or 'throw'/'fail' terminates brace-less function body cleanly.
                if (stmt is ReturnStmt || stmt is ThrowStmt)
                {
                    SkipNewlines();
                    if (Peek().Kind == TokenKind.KwEnd)
                    {
                        Advance(); // 'end'
                        if (Peek().Kind == TokenKind.Dot || Peek().Kind == TokenKind.Semicolon)
                        {
                            Advance();
                        }
                    }
                    break;
                }
            }

            return body;
        }

        private StmtNode ParseStatement()
        {
            Token tok = Peek();
            CheckNotReserved(tok);

            if (tok.Kind == TokenKind.KwSuper && PeekNonNewlineAtOffset(1) != TokenKind.Dot)
            {
                Advance(); // 'super'
                SkipNewlines();
                var args = new List<ExprNode>();
                if (Peek().Kind == TokenKind.KwUsing)
                {
                    args = ParseUsingArgs();
                }
                else if (Peek().Kind == TokenKind.LParen)
                {
                    Advance();
                    _parenDepth++;
                    SkipNewlines();
                    if (Peek().Kind != TokenKind.RParen)
                    {
                        args.Add(ParseExpr());
                        SkipNewlines();
                        while (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                        {
                            Advance();
                            SkipNewlines();
                            args.Add(ParseExpr());
                            SkipNewlines();
                        }
                    }
                    Expect(TokenKind.RParen, "Expected ')' after super constructor arguments");
                    _parenDepth--;
                }
                ConsumeStatementTerminator();
                return new SuperCtorCallStmt(args, tok.Span);
            }

            if (tok.Kind == TokenKind.KwReturn)
            {
                Advance(); // 'return'
                ExprNode value = null;
                if (!IsStatementTerminator(Peek().Kind))
                {
                    value = ParseExpr();
                }
                ConsumeStatementTerminator();
                return new ReturnStmt(value, tok.Span);
            }

            if (tok.Kind == TokenKind.KwPrint)
            {
                Advance(); // 'print'
                var exprs = new List<ExprNode>();
                exprs.Add(ParseExpr());
                while (Peek().Kind == TokenKind.Comma)
                {
                    Advance(); // ','
                    SkipNewlines();
                    exprs.Add(ParseExpr());
                }
                ConsumeStatementTerminator();
                return new PrintStmt(exprs, tok.Span);
            }

            if (tok.Kind == TokenKind.KwBreak)
            {
                Advance();
                ConsumeStatementTerminator();
                return new BreakStmt(tok.Span);
            }

            if (tok.Kind == TokenKind.KwContinue)
            {
                Advance();
                ConsumeStatementTerminator();
                return new ContinueStmt(tok.Span);
            }

            if (tok.Kind == TokenKind.KwIf)
            {
                return ParseIfStatement();
            }

            if (tok.Kind == TokenKind.KwLoop)
            {
                return ParseLoopStatement();
            }

            if (tok.Kind == TokenKind.KwFor)
            {
                return ParseForStatement();
            }

            if (tok.Kind == TokenKind.KwWhile)
            {
                return ParseWhileStatement();
            }

            if (tok.Kind == TokenKind.KwTry)
            {
                return ParseTryStatement();
            }

            if (tok.Kind == TokenKind.KwThrow || tok.Kind == TokenKind.KwFail)
            {
                return ParseThrowStatement();
            }

            if (tok.Kind == TokenKind.KwSet)
            {
                Advance(); // 'set'
                SkipNewlines();
                Token fieldTok = ExpectIdentDecl("Expected field name after 'set'");
                SkipNewlines();
                Expect(TokenKind.Equals, "Expected '=' after field name in 'set'");
                SkipNewlines();
                ExprNode setVal = ParseExpr();
                ConsumeStatementTerminator();
                return new SetFieldStmt(fieldTok.Lexeme, setVal, tok.Span);
            }

            if (IsTypedPrefixAtCurrent())
            {
                return ParseTypedAssignStatement(true);
            }

            // Beginner typo hints: Print ..., string x = ..., boolean b = ..., Sting x = ...
            if (tok.Kind == TokenKind.Ident)
            {
                Token nextSameLine = PeekRawAt(1);
                if (string.Equals(tok.Lexeme, "Print", StringComparison.Ordinal) &&
                    nextSameLine.Span.Line == tok.Span.Line &&
                    nextSameLine.Kind != TokenKind.Equals &&
                    nextSameLine.Kind != TokenKind.PlusPlus &&
                    nextSameLine.Kind != TokenKind.MinusMinus &&
                    nextSameLine.Kind != TokenKind.Dot &&
                    !IsStatementTerminator(nextSameLine.Kind))
                {
                    throw new ParseException("Unknown statement 'Print' — did you mean lowercase 'print'?", tok.Span);
                }

                if (nextSameLine.Kind == TokenKind.Ident && nextSameLine.Span.Line == tok.Span.Line)
                {
                    ThrowUnknownOrDeprecatedTypeError(tok);
                }
            }

            if (tok.Kind == TokenKind.Ident && PeekRawAt(1).Kind == TokenKind.Equals)
            {
                return ParseSimpleAssignStatement(true);
            }

            if (tok.Kind == TokenKind.Ident &&
                (PeekRawAt(1).Kind == TokenKind.PlusPlus || PeekRawAt(1).Kind == TokenKind.MinusMinus))
            {
                IncDecStmt incDec = ParseIncDecStatement();
                ConsumeStatementTerminator();
                return incDec;
            }

            ExprNode exprStmtExpr = ParseExpr();
            if (Peek().Kind == TokenKind.Equals)
            {
                Token eqTok = Advance();
                MemberAccessExpr mem = exprStmtExpr as MemberAccessExpr;
                if (mem != null)
                {
                    SkipNewlines();
                    ExprNode rhsVal = ParseExpr();
                    ConsumeStatementTerminator();
                    return new MemberAssignStmt(mem.Target, mem.MemberName, rhsVal, mem.Span);
                }
                IndexExpr idx = exprStmtExpr as IndexExpr;
                if (idx != null)
                {
                    SkipNewlines();
                    ExprNode rhsVal = ParseExpr();
                    ConsumeStatementTerminator();
                    return new IndexAssignStmt(idx.Target, idx.Index, rhsVal, idx.Span);
                }
                throw new ParseException("Invalid assignment target", eqTok.Span);
            }

            ConsumeStatementTerminator();
            return new ExprStmt(exprStmtExpr, exprStmtExpr.Span);
        }

        private VarAssignStmt ParseTypedAssignStatement(bool consumeTerminator)
        {
            SourceSpan startSpan = Peek().Span;
            TypeRefNode typeRef = ParseTypeRef(false);
            SkipNewlines();
            Token nameTok = ExpectIdentDecl("Expected variable name after '" + typeRef.ToFormattedName() + "'");

            ExprNode value = null;
            if (Peek().Kind == TokenKind.Equals)
            {
                Advance(); // '='
                SkipNewlines();
                value = ParseExpr();
            }
            else if (!consumeTerminator || !IsStatementTerminator(Peek().Kind))
            {
                Expect(TokenKind.Equals, "Expected '=' in variable declaration");
            }

            if (consumeTerminator)
            {
                ConsumeStatementTerminator();
            }
            return new VarAssignStmt(nameTok.Lexeme, true, typeRef, value, startSpan);
        }

        private VarAssignStmt ParseSimpleAssignStatement(bool consumeTerminator)
        {
            Token nameTok = Advance(); // Ident
            CheckValidDeclaredIdentifier(nameTok);
            Advance(); // '='
            SkipNewlines();
            ExprNode value = ParseExpr();
            if (consumeTerminator)
            {
                ConsumeStatementTerminator();
            }
            return new VarAssignStmt(nameTok.Lexeme, false, (TypeRefNode)null, value, nameTok.Span);
        }

        private IncDecStmt ParseIncDecStatement()
        {
            Token nameTok = Advance(); // Ident
            CheckValidDeclaredIdentifier(nameTok);
            Token opTok = Advance(); // ++ or --
            return new IncDecStmt(nameTok.Lexeme, opTok.Kind == TokenKind.PlusPlus, nameTok.Span);
        }

        private IfStmt ParseIfStatement()
        {
            Token ifTok = Expect(TokenKind.KwIf, "Expected 'if'");
            SkipNewlines();
            ExprNode condition = ParseExpr();
            SkipNewlines();
            List<StmtNode> thenBody = ParseBracedBody();

            List<StmtNode> elseBody = null;
            if (PeekNonNewlineKind() == TokenKind.KwElse)
            {
                SkipNewlines();
                Advance(); // 'else'
                SkipNewlines();
                if (Peek().Kind == TokenKind.KwIf)
                {
                    elseBody = new List<StmtNode>(1);
                    elseBody.Add(ParseIfStatement());
                }
                else
                {
                    elseBody = ParseBracedBody();
                }
            }

            return new IfStmt(condition, thenBody, elseBody, ifTok.Span);
        }

        // Loop forms (see docs/decisions/LOOP_SYNTAX_DECISION_2026-12-16.md):
        //   loop cond { }                         loop while cond { }
        //   loop int i = 0; i < n; i++ { }        loop each [Type] name in list { }
        //   loop [int] i from a to|until b [step s] { }
        //   loop from [int] i = a to|until b [step s] { }
        // Every form is lowered to LoopStmt, so the semantic analyzer and emitter are unchanged.
        private StmtNode ParseLoopStatement()
        {
            Token loopTok = Expect(TokenKind.KwLoop, "Expected 'loop'");
            SkipNewlines();

            Token first = Peek();

            if (first.Kind == TokenKind.KwWhile)
            {
                Advance(); // 'while'
                SkipNewlines();
                ExprNode whileCond = ParseLoopHeaderExpr();
                SkipNewlines();
                return new LoopStmt(null, whileCond, null, ParseBracedBody(), loopTok.Span);
            }

            if (IsContextualWord(first, "each") && HeaderContainsWordBeforeBrace(1, "in"))
            {
                return ParseEachLoop(loopTok);
            }

            if (IsContextualWord(first, "from") && HeaderContainsWordBeforeBrace(1, "="))
            {
                Advance(); // 'from'
                SkipNewlines();
                TypeRefNode fromType = null;
                if (IsLoopCounterTypeKind(Peek().Kind))
                {
                    fromType = ParseTypeRef(false);
                    SkipNewlines();
                }
                Token fromName = ExpectIdentDecl("Expected loop variable name after 'from'");
                SkipNewlines();
                Expect(TokenKind.Equals, "Expected '=' after the loop variable in 'loop from i = start to end'");
                SkipNewlines();
                ExprNode fromStart = ParseLoopHeaderExpr();
                return ParseRangeLoopRest(loopTok, fromType, fromName, fromStart);
            }

            int nameOffset = IsLoopCounterTypeKind(first.Kind) ? 1 : 0;
            if (PeekRawAt(nameOffset).Kind == TokenKind.Ident && IsContextualWord(PeekRawAt(nameOffset + 1), "from"))
            {
                TypeRefNode counterType = nameOffset == 1 ? ParseTypeRef(false) : null;
                SkipNewlines();
                Token counterName = ExpectIdentDecl("Expected loop variable name");
                SkipNewlines();
                Advance(); // 'from'
                SkipNewlines();
                ExprNode counterStart = ParseLoopHeaderExpr();
                return ParseRangeLoopRest(loopTok, counterType, counterName, counterStart);
            }

            StmtNode init = null;
            ExprNode condition;
            StmtNode update = null;

            bool isTypedInit = IsTypedPrefixAtCurrent();
            bool isThreePart = isTypedInit
                || (first.Kind == TokenKind.Ident && PeekRawAt(1).Kind == TokenKind.Equals);

            if (isThreePart)
            {
                ParseThreePartLoopHeader(isTypedInit, "loop", out init, out condition, out update);
            }
            else
            {
                condition = ParseLoopHeaderExpr();
            }

            SkipNewlines();
            List<StmtNode> body = ParseBracedBody();
            return new LoopStmt(init, condition, update, body, loopTok.Span);
        }

        // for int i = 0; i < n; i++ { }   and   for (int i = 0; i < n; i++) { }
        private StmtNode ParseForStatement()
        {
            Token forTok = Expect(TokenKind.KwFor, "Expected 'for'");
            SkipNewlines();

            bool hasParen = false;
            if (Peek().Kind == TokenKind.LParen)
            {
                Advance(); // '('
                _parenDepth++;
                hasParen = true;
                SkipNewlines();
            }

            Token first = Peek();
            bool isTypedInit = IsTypedPrefixAtCurrent();
            bool isThreePart = isTypedInit
                || (first.Kind == TokenKind.Ident && PeekRawAt(1).Kind == TokenKind.Equals);
            if (!isThreePart)
            {
                throw new ParseException(
                    "A 'for' loop needs three parts, like 'for int i = 0; i < n; i++ { }'. To repeat while a condition is true, use 'while cond { }'; to visit each item, use 'loop each item in list { }'",
                    first.Span);
            }

            StmtNode init;
            ExprNode condition;
            StmtNode update;
            ParseThreePartLoopHeader(isTypedInit, "for", out init, out condition, out update);

            if (hasParen)
            {
                SkipNewlines();
                Expect(TokenKind.RParen, "Expected ')' after the 'for' loop header");
                _parenDepth--;
            }

            SkipNewlines();
            List<StmtNode> body = ParseBracedBody();
            return new LoopStmt(init, condition, update, body, forTok.Span);
        }

        // while cond { }
        private StmtNode ParseWhileStatement()
        {
            Token whileTok = Expect(TokenKind.KwWhile, "Expected 'while'");
            SkipNewlines();
            ExprNode condition = ParseLoopHeaderExpr();
            SkipNewlines();
            return new LoopStmt(null, condition, null, ParseBracedBody(), whileTok.Span);
        }

        private void ParseThreePartLoopHeader(bool isTypedInit, string keyword, out StmtNode init, out ExprNode condition, out StmtNode update)
        {
            init = isTypedInit
                ? ParseTypedAssignStatement(false)
                : ParseSimpleAssignStatement(false);
            SkipNewlines();

            Token afterInit = Peek();
            if (IsContextualWord(afterInit, "to") || IsContextualWord(afterInit, "until"))
            {
                var initAssign = (VarAssignStmt)init;
                string typePart = initAssign.IsTypedDeclaration ? initAssign.TypeName + " " : string.Empty;
                throw new ParseException(
                    string.Format(
                        "To count with '{0}', write 'loop {1}{2} from <start> {0} <end>' or 'loop from {1}{2} = <start> {0} <end>'",
                        afterInit.Lexeme, typePart, initAssign.Name),
                    afterInit.Span);
            }

            Expect(TokenKind.Semicolon, "Expected ';' after " + keyword + " initializer");
            SkipNewlines();
            condition = ParseExpr();
            SkipNewlines();
            Expect(TokenKind.Semicolon, "Expected ';' after " + keyword + " condition");
            SkipNewlines();

            Token updTok = Peek();
            if (updTok.Kind == TokenKind.Ident &&
                (PeekRawAt(1).Kind == TokenKind.PlusPlus || PeekRawAt(1).Kind == TokenKind.MinusMinus))
            {
                update = ParseIncDecStatement();
            }
            else if (updTok.Kind == TokenKind.Ident && PeekRawAt(1).Kind == TokenKind.Equals)
            {
                update = ParseSimpleAssignStatement(false);
            }
            else
            {
                throw new ParseException("Expected " + keyword + " update assignment or '++'/'--'", updTok.Span);
            }
        }

        private StmtNode ParseRangeLoopRest(Token loopTok, TypeRefNode counterType, Token counterName, ExprNode start)
        {
            SkipNewlines();
            Token rangeTok = Peek();
            bool inclusive;
            if (IsContextualWord(rangeTok, "to"))
            {
                inclusive = true;
            }
            else if (IsContextualWord(rangeTok, "until"))
            {
                inclusive = false;
            }
            else
            {
                throw new ParseException(
                    string.Format("Expected 'to' (includes the end) or 'until' (stops before the end) after the loop start value, found '{0}'", DescribeToken(rangeTok)),
                    rangeTok.Span);
            }
            Advance(); // 'to' / 'until'
            SkipNewlines();
            ExprNode end = ParseLoopHeaderExpr();
            SkipNewlines();

            ExprNode step = null;
            if (IsContextualWord(Peek(), "step"))
            {
                Advance(); // 'step'
                SkipNewlines();
                step = ParseLoopHeaderExpr();
                SkipNewlines();
            }

            List<StmtNode> body = ParseBracedBody();
            return BuildRangeLoop(loopTok.Span, counterType, counterName, start, inclusive, end, step, body);
        }

        private StmtNode BuildRangeLoop(SourceSpan span, TypeRefNode counterType, Token counterName, ExprNode start, bool inclusive, ExprNode end, ExprNode step, List<StmtNode> body)
        {
            int stepSign = 1;
            if (step != null)
            {
                long stepValue;
                if (TryGetIntegerLiteral(step, out stepValue))
                {
                    if (stepValue == 0)
                    {
                        throw new ParseException("Loop 'step' cannot be 0", step.Span);
                    }
                    stepSign = stepValue > 0 ? 1 : -1;
                }
                else
                {
                    stepSign = 0; // decided at run time
                }
            }

            long startValue;
            long endValue;
            if (step == null && TryGetIntegerLiteral(start, out startValue) && TryGetIntegerLiteral(end, out endValue) && startValue > endValue)
            {
                throw new ParseException(
                    string.Format("This loop counts down from {0} to {1}; add 'step -1' to count down", startValue, endValue),
                    end.Span);
            }

            var outer = new List<StmtNode>();

            // End and step are evaluated once, before the loop starts.
            string endName = null;
            long ignored;
            if (!TryGetIntegerLiteral(end, out ignored))
            {
                endName = NextLoopTempName("end");
                outer.Add(new VarAssignStmt(endName, false, (TypeRefNode)null, end, end.Span));
            }
            string stepName = null;
            if (step != null && stepSign == 0)
            {
                stepName = NextLoopTempName("step");
                outer.Add(new VarAssignStmt(stepName, false, (TypeRefNode)null, step, step.Span));
            }

            string name = counterName.Lexeme;
            var init = new VarAssignStmt(name, counterType != null, counterType, start, counterName.Span);

            BinaryOp upOp = inclusive ? BinaryOp.Le : BinaryOp.Lt;
            BinaryOp downOp = inclusive ? BinaryOp.Ge : BinaryOp.Gt;
            ExprNode condition;
            if (stepSign > 0)
            {
                condition = new BinaryExpr(upOp, new IdentExpr(name, span), LoopBound(end, endName, span), span);
            }
            else if (stepSign < 0)
            {
                condition = new BinaryExpr(downOp, new IdentExpr(name, span), LoopBound(end, endName, span), span);
            }
            else
            {
                // (step > 0 && i <= end) || (step < 0 && i >= end)
                condition = new BinaryExpr(
                    BinaryOp.Or,
                    new BinaryExpr(
                        BinaryOp.And,
                        new BinaryExpr(BinaryOp.Gt, new IdentExpr(stepName, span), new IntLiteralExpr(0, "0", span), span),
                        new BinaryExpr(upOp, new IdentExpr(name, span), LoopBound(end, endName, span), span),
                        span),
                    new BinaryExpr(
                        BinaryOp.And,
                        new BinaryExpr(BinaryOp.Lt, new IdentExpr(stepName, span), new IntLiteralExpr(0, "0", span), span),
                        new BinaryExpr(downOp, new IdentExpr(name, span), LoopBound(end, endName, span), span),
                        span),
                    span);
            }

            StmtNode update;
            if (step == null)
            {
                update = new IncDecStmt(name, true, span);
            }
            else
            {
                ExprNode stepExpr = stepName != null ? (ExprNode)new IdentExpr(stepName, span) : step;
                update = new VarAssignStmt(name, false, (TypeRefNode)null,
                    new BinaryExpr(BinaryOp.Add, new IdentExpr(name, span), stepExpr, span), span);
            }

            var loop = new LoopStmt(init, condition, update, body, span);
            if (outer.Count == 0)
            {
                return loop;
            }
            outer.Add(loop);
            return new IfStmt(new BoolLiteralExpr(true, span), outer, null, span);
        }

        private StmtNode ParseEachLoop(Token loopTok)
        {
            Advance(); // 'each'
            SkipNewlines();

            TypeRefNode itemType = null;
            if (!(Peek().Kind == TokenKind.Ident && IsContextualWord(PeekRawAt(1), "in")))
            {
                itemType = ParseTypeRef(false);
                SkipNewlines();
            }
            Token itemName = ExpectIdentDecl("Expected item name in 'loop each item in list'");
            SkipNewlines();
            Token inTok = Peek();
            if (!IsContextualWord(inTok, "in"))
            {
                throw new ParseException(
                    string.Format("Expected 'in' after the item name in 'loop each {0} in list', found '{1}'", itemName.Lexeme, DescribeToken(inTok)),
                    inTok.Span);
            }
            Advance(); // 'in'
            SkipNewlines();
            ExprNode source = ParseLoopHeaderExpr();
            SkipNewlines();
            List<StmtNode> body = ParseBracedBody();

            SourceSpan span = loopTok.Span;
            string listName = NextLoopTempName("list");
            string indexName = NextLoopTempName("index");

            var outer = new List<StmtNode>();
            outer.Add(new VarAssignStmt(listName, false, (TypeRefNode)null, source, source.Span));

            var init = new VarAssignStmt(indexName, true, TypeRefNode.FromStringName("int", span), new IntLiteralExpr(0, "0", span), span);
            var condition = new BinaryExpr(
                BinaryOp.Lt,
                new IdentExpr(indexName, span),
                new MemberAccessExpr(new IdentExpr(listName, span), "size", span),
                span);
            var update = new IncDecStmt(indexName, true, span);

            var getArgs = new List<ExprNode>(1);
            getArgs.Add(new IdentExpr(indexName, span));
            var fullBody = new List<StmtNode>(body.Count + 1);
            fullBody.Add(new VarAssignStmt(
                itemName.Lexeme,
                itemType != null,
                itemType,
                new MethodCallExpr(new IdentExpr(listName, span), "get", getArgs, itemName.Span),
                itemName.Span));
            fullBody.AddRange(body);

            outer.Add(new LoopStmt(init, condition, update, fullBody, span));
            return new IfStmt(new BoolLiteralExpr(true, span), outer, null, span);
        }

        private ExprNode ParseLoopHeaderExpr()
        {
            _loopHeaderDepth++;
            try
            {
                return ParseExpr();
            }
            finally
            {
                _loopHeaderDepth--;
            }
        }

        private static ExprNode LoopBound(ExprNode end, string endName, SourceSpan span)
        {
            return endName != null ? (ExprNode)new IdentExpr(endName, span) : end;
        }

        private string NextLoopTempName(string role)
        {
            _loopTempCounter++;
            // '$' cannot appear in source identifiers, so these names never clash with user code.
            return "$loop_" + role + "_" + _loopTempCounter.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool TryGetIntegerLiteral(ExprNode expr, out long value)
        {
            if (expr is IntLiteralExpr)
            {
                value = ((IntLiteralExpr)expr).Value;
                return true;
            }
            if (expr is LongLiteralExpr)
            {
                value = ((LongLiteralExpr)expr).Value;
                return true;
            }
            if (expr is UnaryExpr && ((UnaryExpr)expr).Op == UnaryOp.Minus)
            {
                long inner;
                if (TryGetIntegerLiteral(((UnaryExpr)expr).Operand, out inner))
                {
                    value = -inner;
                    return true;
                }
            }
            value = 0;
            return false;
        }

        private static bool IsContextualWord(Token tok, string word)
        {
            return tok.Kind == TokenKind.Ident && string.Equals(tok.Lexeme, word, StringComparison.Ordinal);
        }

        private static bool IsLoopCounterTypeKind(TokenKind kind)
        {
            return kind == TokenKind.KwInt
                || kind == TokenKind.KwLong
                || kind == TokenKind.KwFloat
                || kind == TokenKind.KwDouble;
        }

        // Words that end an expression inside a loop header instead of being read as a bare call argument.
        private static bool IsLoopHeaderStopWord(Token tok)
        {
            return IsContextualWord(tok, "to")
                || IsContextualWord(tok, "until")
                || IsContextualWord(tok, "step")
                || IsContextualWord(tok, "in");
        }

        // Looks ahead on the current line (up to '{') for a contextual word, or '=' when word is "=".
        private bool HeaderContainsWordBeforeBrace(int startOffset, string word)
        {
            int line = Peek().Span.Line;
            for (int offset = startOffset; ; offset++)
            {
                Token t = PeekRawAt(offset);
                if (t.Kind == TokenKind.Eof || t.Kind == TokenKind.LBrace || t.Kind == TokenKind.Newline || t.Span.Line != line)
                {
                    return false;
                }
                if (word == "=" ? t.Kind == TokenKind.Equals : IsContextualWord(t, word))
                {
                    return true;
                }
            }
        }

        private TryStmt ParseTryStatement()
        {
            Token tryTok = Expect(TokenKind.KwTry, "Expected 'try'");
            SkipNewlines();
            List<StmtNode> tryBody = ParseBracedBody();

            var catches = new List<CatchClauseNode>();
            while (PeekNonNewlineKind() == TokenKind.KwCatch)
            {
                SkipNewlines();
                Token catchTok = Advance(); // 'catch'
                SkipNewlines();

                bool hasParen = false;
                if (Peek().Kind == TokenKind.LParen)
                {
                    Advance(); // '('
                    _parenDepth++;
                    hasParen = true;
                    SkipNewlines();
                }

                TypeRefNode errType = null;
                string varName = null;

                if (!hasParen && Peek().Kind == TokenKind.LBrace)
                {
                    // bare catch { ... }
                }
                else
                {
                    Token first = Peek();
                    CheckNotReserved(first);
                    if (first.Kind == TokenKind.Ident && string.Equals(first.Lexeme, "as", StringComparison.Ordinal))
                    {
                        Advance(); // 'as'
                        SkipNewlines();
                        Token varTok = ExpectIdentDecl("Expected exception variable name after 'as'");
                        varName = varTok.Lexeme;
                    }
                    else
                    {
                        Token second = PeekNonNewlineTokenAtOffset(1);
                        bool secondIsAs = second.Kind == TokenKind.Ident && string.Equals(second.Lexeme, "as", StringComparison.Ordinal);
                        bool secondIsVar = second.Kind == TokenKind.Ident && !secondIsAs;
                        bool firstIsPrimitiveOrGeneric =
                            first.Kind == TokenKind.KwInt ||
                            first.Kind == TokenKind.KwLong ||
                            first.Kind == TokenKind.KwFloat ||
                            first.Kind == TokenKind.KwDouble ||
                            first.Kind == TokenKind.KwBool ||
                            first.Kind == TokenKind.KwByte ||
                            first.Kind == TokenKind.KwShort ||
                            first.Kind == TokenKind.KwChar ||
                            first.Kind == TokenKind.KwList;

                        if (firstIsPrimitiveOrGeneric || secondIsAs || secondIsVar ||
                            (first.Kind == TokenKind.Ident && IsKnownTypeName(first.Lexeme) &&
                             (second.Kind == TokenKind.Lt || IsContextualOf(second) || second.Kind == TokenKind.LBrace || second.Kind == TokenKind.RParen)))
                        {
                            errType = ParseTypeRef(false);
                            SkipNewlines();
                            if (Peek().Kind == TokenKind.Ident && string.Equals(Peek().Lexeme, "as", StringComparison.Ordinal))
                            {
                                Advance(); // 'as'
                                SkipNewlines();
                                Token varTok = ExpectIdentDecl("Expected exception variable name after 'as'");
                                varName = varTok.Lexeme;
                            }
                            else if (Peek().Kind == TokenKind.Ident)
                            {
                                Token varTok = ExpectIdentDecl("Expected exception variable name");
                                varName = varTok.Lexeme;
                            }
                        }
                        else
                        {
                            Token varTok = ExpectIdentDecl("Expected exception type or variable name in 'catch'");
                            varName = varTok.Lexeme;
                        }
                    }
                }

                if (hasParen)
                {
                    SkipNewlines();
                    Expect(TokenKind.RParen, "Expected ')' after catch clause");
                    _parenDepth--;
                }

                SkipNewlines();
                List<StmtNode> catchBody = ParseBracedBody();
                catches.Add(new CatchClauseNode(errType, varName, catchBody, catchTok.Span));
            }

            List<StmtNode> finallyBody = null;
            if (PeekNonNewlineKind() == TokenKind.KwFinally)
            {
                SkipNewlines();
                Advance(); // 'finally'
                SkipNewlines();
                finallyBody = ParseBracedBody();
            }

            if (catches.Count == 0 && finallyBody == null)
            {
                throw new ParseException("Expected 'catch' or 'finally' after 'try' block", Peek().Span);
            }

            return new TryStmt(tryBody, catches, finallyBody, tryTok.Span);
        }

        private ThrowStmt ParseThrowStatement()
        {
            Token tok = Advance(); // 'throw' or 'fail'
            bool isFail = tok.Kind == TokenKind.KwFail;
            ExprNode value = null;

            if (!IsStatementTerminator(Peek().Kind))
            {
                value = ParseExpr();
            }
            else if (isFail)
            {
                throw new ParseException("Expected error message or object after 'fail'", tok.Span);
            }

            ConsumeStatementTerminator();
            return new ThrowStmt(value, isFail, tok.Span);
        }

        private TokenKind PeekNonNewlineKind()
        {
            return PeekNonNewlineAtOffset(0);
        }

        private TokenKind PeekNonNewlineAtOffset(int nonNewlineIndex)
        {
            return PeekNonNewlineTokenAtOffset(nonNewlineIndex).Kind;
        }

        private Token PeekNonNewlineTokenAtOffset(int nonNewlineIndex)
        {
            int seen = 0;
            int offset = 0;
            while (true)
            {
                Token tok = PeekRawAt(offset);
                if (tok.Kind != TokenKind.Newline)
                {
                    if (seen == nonNewlineIndex)
                    {
                        return tok;
                    }
                    seen++;
                }
                if (tok.Kind == TokenKind.Eof)
                {
                    return tok;
                }
                offset++;
            }
        }

        private bool IsStatementTerminator(TokenKind kind)
        {
            return kind == TokenKind.Dot
                || kind == TokenKind.Semicolon
                || kind == TokenKind.Newline
                || kind == TokenKind.Eof
                || kind == TokenKind.RBrace;
        }

        private void ConsumeStatementTerminator()
        {
            Token tok = PeekRawAt(0);
            if (tok.Kind == TokenKind.Dot || tok.Kind == TokenKind.Semicolon || tok.Kind == TokenKind.Newline)
            {
                _index++;
                return;
            }
            if (tok.Kind == TokenKind.Eof || tok.Kind == TokenKind.RBrace)
            {
                return;
            }

            CheckNotReserved(tok);
            throw new ParseException(
                string.Format("Expected '.', ';', or newline to terminate statement, found '{0}'", DescribeToken(tok)),
                tok.Span);
        }

        private ExprNode ParseExpr()
        {
            return ParseTernary();
        }

        private ExprNode ParseTernary()
        {
            ExprNode expr = ParseOr();
            if (Peek().Kind == TokenKind.Question)
            {
                Token qTok = Advance();
                SkipNewlines();
                ExprNode thenExpr = ParseExpr();
                SkipNewlines();
                Expect(TokenKind.Colon, "Expected ':' in ternary expression");
                SkipNewlines();
                ExprNode elseExpr = ParseTernary();
                return new TernaryExpr(expr, thenExpr, elseExpr, qTok.Span);
            }
            return expr;
        }

        private ExprNode ParseOr()
        {
            ExprNode left = ParseAnd();
            while (Peek().Kind == TokenKind.PipePipe)
            {
                Advance();
                SkipNewlines();
                ExprNode right = ParseAnd();
                left = new BinaryExpr(BinaryOp.Or, left, right, left.Span);
            }
            return left;
        }

        private ExprNode ParseAnd()
        {
            ExprNode left = ParseEquality();
            while (Peek().Kind == TokenKind.AmpAmp)
            {
                Advance();
                SkipNewlines();
                ExprNode right = ParseEquality();
                left = new BinaryExpr(BinaryOp.And, left, right, left.Span);
            }
            return left;
        }

        private ExprNode ParseEquality()
        {
            ExprNode left = ParseComparison();
            while (true)
            {
                Token tok = Peek();
                if (tok.Kind == TokenKind.EqEq)
                {
                    Advance();
                    SkipNewlines();
                    ExprNode right = ParseComparison();
                    left = new BinaryExpr(BinaryOp.Eq, left, right, left.Span);
                }
                else if (tok.Kind == TokenKind.BangEq)
                {
                    Advance();
                    SkipNewlines();
                    ExprNode right = ParseComparison();
                    left = new BinaryExpr(BinaryOp.Ne, left, right, left.Span);
                }
                else
                {
                    break;
                }
            }
            return left;
        }

        private ExprNode ParseComparison()
        {
            ExprNode left = ParseAdditive();
            while (true)
            {
                Token tok = Peek();
                if (tok.Kind == TokenKind.Ident &&
                    (string.Equals(tok.Lexeme, "is", StringComparison.Ordinal) ||
                     string.Equals(tok.Lexeme, "as", StringComparison.Ordinal)))
                {
                    bool isCast = string.Equals(tok.Lexeme, "as", StringComparison.Ordinal);
                    Advance();
                    SkipNewlines();
                    TypeRefNode targetType = ParseTypeRef(false);
                    left = new TypeCheckExpr(left, targetType, isCast, left.Span);
                    continue;
                }

                BinaryOp op;
                if (tok.Kind == TokenKind.Lt) op = BinaryOp.Lt;
                else if (tok.Kind == TokenKind.Le) op = BinaryOp.Le;
                else if (tok.Kind == TokenKind.Gt) op = BinaryOp.Gt;
                else if (tok.Kind == TokenKind.Ge) op = BinaryOp.Ge;
                else break;

                Advance();
                SkipNewlines();
                ExprNode right = ParseAdditive();
                left = new BinaryExpr(op, left, right, left.Span);
            }
            return left;
        }

        private ExprNode ParseAdditive()
        {
            ExprNode left = ParseMultiplicative();

            while (true)
            {
                Token tok = Peek();
                if (tok.Kind == TokenKind.Plus)
                {
                    Advance();
                    SkipNewlines();
                    ExprNode right = ParseMultiplicative();
                    left = new BinaryExpr(BinaryOp.Add, left, right, left.Span);
                }
                else if (tok.Kind == TokenKind.Minus)
                {
                    Advance();
                    SkipNewlines();
                    ExprNode right = ParseMultiplicative();
                    left = new BinaryExpr(BinaryOp.Sub, left, right, left.Span);
                }
                else
                {
                    break;
                }
            }

            return left;
        }

        private ExprNode ParseMultiplicative()
        {
            ExprNode left = ParseUnary();

            while (true)
            {
                Token tok = Peek();
                if (tok.Kind == TokenKind.Star)
                {
                    Advance();
                    SkipNewlines();
                    ExprNode right = ParseUnary();
                    left = new BinaryExpr(BinaryOp.Mul, left, right, left.Span);
                }
                else if (tok.Kind == TokenKind.Slash)
                {
                    Advance();
                    SkipNewlines();
                    ExprNode right = ParseUnary();
                    left = new BinaryExpr(BinaryOp.Div, left, right, left.Span);
                }
                else if (tok.Kind == TokenKind.Percent)
                {
                    Advance();
                    SkipNewlines();
                    ExprNode right = ParseUnary();
                    left = new BinaryExpr(BinaryOp.Mod, left, right, left.Span);
                }
                else
                {
                    break;
                }
            }

            return left;
        }

        private ExprNode ParseUnary()
        {
            Token tok = Peek();
            if (tok.Kind == TokenKind.Minus)
            {
                // Fold -2147483648 -> int.MinValue and -9223372036854775808L -> long.MinValue directly.
                Token nextTok = PeekNonNewlineTokenAtOffset(1);
                if (nextTok.Kind == TokenKind.IntLiteral && nextTok.IsMinMagnitude)
                {
                    Advance(); // '-'
                    SkipNewlines();
                    Token lit = Advance();
                    return ParsePostfixContinuation(new IntLiteralExpr(int.MinValue, "-" + lit.Lexeme, tok.Span));
                }
                if (nextTok.Kind == TokenKind.LongLiteral && nextTok.IsMinMagnitude)
                {
                    Advance(); // '-'
                    SkipNewlines();
                    Token lit = Advance();
                    return ParsePostfixContinuation(new LongLiteralExpr(long.MinValue, "-" + lit.Lexeme, tok.Span));
                }
                return ParseSingleUnary(UnaryOp.Minus, tok);
            }
            if (tok.Kind == TokenKind.MinusMinus)
            {
                return ParseDoubleUnary(UnaryOp.Minus, tok);
            }
            if (tok.Kind == TokenKind.Plus)
            {
                return ParseSingleUnary(UnaryOp.Plus, tok);
            }
            if (tok.Kind == TokenKind.PlusPlus)
            {
                return ParseDoubleUnary(UnaryOp.Plus, tok);
            }
            if (tok.Kind == TokenKind.Bang)
            {
                return ParseSingleUnary(UnaryOp.Not, tok);
            }

            return ParsePostfix();
        }

        private static bool IsMemberNameToken(TokenKind kind)
        {
            return kind == TokenKind.Ident
                || kind == TokenKind.KwSet
                || kind == TokenKind.KwPrint;
        }

        private static bool IsBareSingleArgStart(Token anchorTok, Token after)
        {
            if (after.Kind == TokenKind.Newline || after.Kind == TokenKind.Eof)
            {
                return false;
            }
            if (after.Span.Line != anchorTok.Span.Line)
            {
                return false;
            }
            switch (after.Kind)
            {
                case TokenKind.Ident:
                case TokenKind.StringLiteral:
                case TokenKind.IntLiteral:
                case TokenKind.LongLiteral:
                case TokenKind.FloatLiteral:
                case TokenKind.DoubleLiteral:
                case TokenKind.CharLiteral:
                case TokenKind.KwTrue:
                case TokenKind.KwFalse:
                case TokenKind.KwNull:
                case TokenKind.KwNew:
                    return true;
                default:
                    return false;
            }
        }

        private ExprNode ParsePostfix()
        {
            ExprNode expr = ParsePrimary();
            return ParsePostfixContinuation(expr);
        }

        private ExprNode ParsePostfixContinuation(ExprNode expr)
        {
            while (true)
            {
                int nlOffset = 0;
                while (PeekRawAt(nlOffset).Kind == TokenKind.Newline)
                {
                    nlOffset++;
                }
                Token dotTok = PeekRawAt(nlOffset);
                Token memberTok = PeekRawAt(nlOffset + 1);
                if (dotTok.Kind == TokenKind.Dot &&
                    IsMemberNameToken(memberTok.Kind) &&
                    memberTok.Span.Line == dotTok.Span.Line &&
                    memberTok.Span.Column == dotTok.Span.Column + 1)
                {
                    SkipNewlines();
                    Advance(); // '.'
                    Advance(); // member ident

                    List<TypeRefNode> methodTypeArgs = new List<TypeRefNode>();
                    int ofTypeArgCount;
                    if (Peek().Kind == TokenKind.Lt && LooksLikeCallTypeArgsAtOffset(0))
                    {
                        methodTypeArgs = ParseTypeArgList();
                    }
                    else if (TryScanOfMethodTypeArg(out ofTypeArgCount))
                    {
                        Advance(); // 'of'
                        SkipNewlines();
                        methodTypeArgs.Add(ParseTypeRef(false));
                        for (int ta = 1; ta < ofTypeArgCount; ta++)
                        {
                            SkipNewlines();
                            Advance(); // ',' or 'and'
                            SkipNewlines();
                            methodTypeArgs.Add(ParseTypeRef(false));
                        }
                        SkipNewlines();
                    }

                    Token after = Peek();
                    if (after.Kind == TokenKind.LParen)
                    {
                        List<ExprNode> args = ParseParenArgs();
                        expr = new MethodCallExpr(expr, memberTok.Lexeme, methodTypeArgs, args, memberTok.Span);
                    }
                    else if (after.Kind == TokenKind.KwUsing)
                    {
                        List<ExprNode> args = ParseUsingArgs();
                        expr = new MethodCallExpr(expr, memberTok.Lexeme, methodTypeArgs, args, memberTok.Span);
                    }
                    else if (IsBareSingleArgStart(memberTok, after) && !(_loopHeaderDepth > 0 && IsLoopHeaderStopWord(after)))
                    {
                        ExprNode singleArg = ParsePostfix();
                        var args = new List<ExprNode>(1);
                        args.Add(singleArg);
                        expr = new MethodCallExpr(expr, memberTok.Lexeme, methodTypeArgs, args, memberTok.Span);
                    }
                    else
                    {
                        expr = new MemberAccessExpr(expr, memberTok.Lexeme, memberTok.Span);
                    }
                    continue;
                }

                if (PeekRawAt(0).Kind == TokenKind.LBracket)
                {
                    Token lb = Advance(); // '['
                    int savedUsing = _usingArgDepth;
                    _usingArgDepth = 0;
                    _parenDepth++;
                    ExprNode indexExpr;
                    try
                    {
                        SkipNewlines();
                        indexExpr = ParseExpr();
                        SkipNewlines();
                        Expect(TokenKind.RBracket, "Expected ']' after index expression");
                    }
                    finally
                    {
                        _parenDepth--;
                        _usingArgDepth = savedUsing;
                    }
                    expr = new IndexExpr(expr, indexExpr, lb.Span);
                    continue;
                }

                if (PeekRawAt(0).Kind == TokenKind.LParen &&
                    (expr is CallExpr || expr is MethodCallExpr || expr is MemberAccessExpr || expr is InvokeExpr || expr is LambdaExpr || expr is IndexExpr))
                {
                    List<ExprNode> invArgs = ParseParenArgs();
                    expr = new InvokeExpr(expr, invArgs, expr.Span);
                    continue;
                }

                break;
            }

            return expr;
        }

        private bool TryScanOfMethodTypeArg(out int typeArgCount)
        {
            typeArgCount = 0;
            if (!IsContextualOf(Peek())) return false;
            int offset = 1;
            if (!TryScanTypeRef(ref offset)) return false;
            typeArgCount = 1;
            while (true)
            {
                int look = offset;
                while (PeekRawAt(look).Kind == TokenKind.Newline) look++;
                TokenKind k = PeekRawAt(look).Kind;
                if (k == TokenKind.LParen || k == TokenKind.KwUsing)
                {
                    return true;
                }
                if (k == TokenKind.Comma || k == TokenKind.KwAnd)
                {
                    offset = look + 1;
                    if (!TryScanTypeRef(ref offset)) return false;
                    typeArgCount++;
                    continue;
                }
                return false;
            }
        }

        private static bool CanStartExpr(TokenKind kind)
        {
            switch (kind)
            {
                case TokenKind.Ident:
                case TokenKind.IntLiteral:
                case TokenKind.LongLiteral:
                case TokenKind.FloatLiteral:
                case TokenKind.DoubleLiteral:
                case TokenKind.CharLiteral:
                case TokenKind.StringLiteral:
                case TokenKind.KwTrue:
                case TokenKind.KwFalse:
                case TokenKind.KwNull:
                case TokenKind.KwNew:
                case TokenKind.LParen:
                case TokenKind.LBracket:
                case TokenKind.Minus:
                case TokenKind.MinusMinus:
                case TokenKind.Plus:
                case TokenKind.PlusPlus:
                case TokenKind.Bang:
                    return true;
                default:
                    return false;
            }
        }

        private void ParseArgWithOptionalRange(List<ExprNode> args)
        {
            args.Add(ParseExpr());
            Token prev = PreviousToken();
            Token next = Peek();
            // 'a to b' includes b; 'a until b' stops before b (LOOP_SYNTAX_DECISION_2026-12-16).
            // Range calls take an exclusive end, so 'to' passes b + 1.
            bool isTo = next.Kind == TokenKind.Ident && string.Equals(next.Lexeme, "to", StringComparison.Ordinal);
            bool isUntil = next.Kind == TokenKind.Ident && string.Equals(next.Lexeme, "until", StringComparison.Ordinal);
            if ((isTo || isUntil) &&
                next.Span.Line == prev.Span.Line &&
                CanStartExpr(PeekNonNewlineAtOffset(1)))
            {
                Advance(); // 'to' / 'until'
                SkipNewlines();
                ExprNode end = ParseExpr();
                if (isTo)
                {
                    end = new BinaryExpr(BinaryOp.Add, end, new IntLiteralExpr(1, "1", next.Span), next.Span);
                }
                args.Add(end);
            }
        }

        private bool LooksLikeCallTypeArgsAtOffset(int startOffset)
        {
            if (PeekRawAt(startOffset).Kind != TokenKind.Lt) return false;
            int angleDepth = 0;
            int offset = startOffset;
            while (true)
            {
                Token t = PeekRawAt(offset);
                if (t.Kind == TokenKind.Eof) return false;
                if (t.Kind == TokenKind.Lt) angleDepth++;
                else if (t.Kind == TokenKind.Gt)
                {
                    angleDepth--;
                    if (angleDepth == 0)
                    {
                        offset++;
                        while (PeekRawAt(offset).Kind == TokenKind.Newline) offset++;
                        TokenKind k = PeekRawAt(offset).Kind;
                        return k == TokenKind.LParen || k == TokenKind.KwUsing;
                    }
                }
                else if (t.Kind != TokenKind.Ident &&
                         t.Kind != TokenKind.KwInt &&
                         t.Kind != TokenKind.KwLong &&
                         t.Kind != TokenKind.KwFloat &&
                         t.Kind != TokenKind.KwDouble &&
                         t.Kind != TokenKind.KwBool &&
                         t.Kind != TokenKind.KwByte &&
                         t.Kind != TokenKind.KwShort &&
                         t.Kind != TokenKind.KwChar &&
                         t.Kind != TokenKind.KwList &&
                         t.Kind != TokenKind.KwVoid &&
                         t.Kind != TokenKind.KwAnd &&
                         t.Kind != TokenKind.Comma &&
                         t.Kind != TokenKind.LParen &&
                         t.Kind != TokenKind.RParen &&
                         t.Kind != TokenKind.Arrow &&
                         t.Kind != TokenKind.Newline)
                {
                    return false;
                }
                offset++;
            }
        }

        private List<ExprNode> ParseParenArgs()
        {
            Advance(); // '('
            int savedUsing = _usingArgDepth;
            _usingArgDepth = 0;
            _parenDepth++;
            try
            {
                SkipNewlines();

                var args = new List<ExprNode>();
                if (Peek().Kind != TokenKind.RParen)
                {
                    ParseArgWithOptionalRange(args);
                    while (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                    {
                        Advance();
                        SkipNewlines();
                        ParseArgWithOptionalRange(args);
                    }
                }

                if (Peek().Kind != TokenKind.RParen)
                {
                    Token bad = Peek();
                    throw new ParseException(
                        string.Format("Expected ')' after call arguments, found '{0}'", DescribeToken(bad)),
                        bad.Span);
                }
                Advance();
                return args;
            }
            finally
            {
                _parenDepth--;
                _usingArgDepth = savedUsing;
            }
        }

        private List<ExprNode> ParseUsingArgs()
        {
            Token usingTok = Peek();
            if (_usingArgDepth > 0)
            {
                throw new ParseException("Use parentheses when nesting a 'using' call", usingTok.Span);
            }

            Advance(); // 'using'
            SkipNewlines();

            _usingArgDepth++;
            try
            {
                var args = new List<ExprNode>();
                ParseArgWithOptionalRange(args);
                while (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                {
                    Advance();
                    SkipNewlines();
                    ParseArgWithOptionalRange(args);
                }

                return args;
            }
            finally
            {
                _usingArgDepth--;
            }
        }

        private ExprNode ParseSingleUnary(UnaryOp op, Token tok)
        {
            Advance();
            SkipNewlines();
            ExprNode operand = ParseUnary();
            return new UnaryExpr(op, operand, tok.Span);
        }

        private ExprNode ParseDoubleUnary(UnaryOp op, Token tok)
        {
            Advance();
            SkipNewlines();
            ExprNode operand = ParseUnary();
            SourceSpan secondSpan = new SourceSpan(tok.Span.File, tok.Span.Line, tok.Span.Column + 1);
            return new UnaryExpr(op, new UnaryExpr(op, operand, secondSpan), tok.Span);
        }

        private ExprNode ParsePrimary()
        {
            Token tok = Peek();
            CheckNotReserved(tok);

            if (tok.Kind == TokenKind.KwMatch)
            {
                return ParseMatchExpr();
            }

            if (tok.Kind == TokenKind.KwSuper)
            {
                Advance(); // 'super'
                SkipNewlines();
                Expect(TokenKind.Dot, "Expected '.' after 'super' in expression");
                SkipNewlines();
                Token memberTok = ExpectIdentDeclAllowMembers("Expected method name after 'super.'");
                SkipNewlines();
                var args = new List<ExprNode>();
                if (Peek().Kind == TokenKind.KwUsing)
                {
                    args = ParseUsingArgs();
                }
                else if (Peek().Kind == TokenKind.LParen)
                {
                    Advance();
                    _parenDepth++;
                    SkipNewlines();
                    if (Peek().Kind != TokenKind.RParen)
                    {
                        args.Add(ParseExpr());
                        SkipNewlines();
                        while (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                        {
                            Advance();
                            SkipNewlines();
                            args.Add(ParseExpr());
                            SkipNewlines();
                        }
                    }
                    Expect(TokenKind.RParen, "Expected ')' after super method arguments");
                    _parenDepth--;
                }
                return new SuperMethodCallExpr(memberTok.Lexeme, args, tok.Span);
            }

            if (tok.Kind == TokenKind.IntLiteral)
            {
                if (tok.IsMinMagnitude)
                {
                    throw new ParseException(
                        string.Format("Integer literal '{0}' is out of range for 32-bit int (-2147483648..2147483647); use '{0}L' for long", tok.Lexeme),
                        tok.Span);
                }
                Advance();
                return new IntLiteralExpr((int)tok.Int64Value, tok.Lexeme, tok.Span);
            }
            if (tok.Kind == TokenKind.LongLiteral)
            {
                if (tok.IsMinMagnitude)
                {
                    throw new ParseException(
                        string.Format("Long literal '{0}' is out of range for 64-bit signed long", tok.Lexeme),
                        tok.Span);
                }
                Advance();
                return new LongLiteralExpr(tok.Int64Value, tok.Lexeme, tok.Span);
            }
            if (tok.Kind == TokenKind.FloatLiteral)
            {
                Advance();
                return new FloatLiteralExpr(tok.Float32Value, tok.Lexeme, tok.Span);
            }
            if (tok.Kind == TokenKind.DoubleLiteral)
            {
                Advance();
                return new NumberLiteralExpr(tok.NumberValue, tok.Lexeme, tok.Span);
            }
            if (tok.Kind == TokenKind.CharLiteral)
            {
                Advance();
                return new CharLiteralExpr(tok.CharValue, tok.Lexeme, tok.Span);
            }
            if (tok.Kind == TokenKind.KwTrue)
            {
                Advance();
                return new BoolLiteralExpr(true, tok.Span);
            }
            if (tok.Kind == TokenKind.KwFalse)
            {
                Advance();
                return new BoolLiteralExpr(false, tok.Span);
            }
            if (tok.Kind == TokenKind.StringLiteral)
            {
                Advance();
                return new StringLiteralExpr(tok.Lexeme, tok.Span);
            }
            if (tok.Kind == TokenKind.KwNull)
            {
                Advance();
                return new NullLiteralExpr(tok.Span);
            }
            if (tok.Kind == TokenKind.KwNew)
            {
                return ParseNewExpr();
            }

            if (tok.Kind == TokenKind.Ident)
            {
                if (PeekNonNewlineAtOffset(1) == TokenKind.FatArrow)
                {
                    CheckValidDeclaredIdentifier(tok);
                    Token paramTok = Advance(); // param ident
                    var singleParam = new List<ParamDecl>(1);
                    singleParam.Add(new ParamDecl(paramTok.Lexeme, (TypeRefNode)null, false, paramTok.Span));
                    return ParseLambdaBody(singleParam, paramTok.Span);
                }

                Advance();
                List<TypeRefNode> callTypeArgs = new List<TypeRefNode>();
                if (Peek().Kind == TokenKind.Lt && LooksLikeCallTypeArgsAtOffset(0))
                {
                    callTypeArgs = ParseTypeArgList();
                }

                Token next = Peek();

                if (next.Kind == TokenKind.LParen)
                {
                    return new CallExpr(tok.Lexeme, callTypeArgs, ParseParenArgs(), false, tok.Span);
                }

                if (next.Kind == TokenKind.KwUsing)
                {
                    return new CallExpr(tok.Lexeme, callTypeArgs, ParseUsingArgs(), true, tok.Span);
                }

                return new IdentExpr(tok.Lexeme, tok.Span);
            }

            if (tok.Kind == TokenKind.LParen)
            {
                if (LooksLikeLambda())
                {
                    return ParseLambdaExpr();
                }

                Advance(); // '('
                int savedUsing = _usingArgDepth;
                _usingArgDepth = 0;
                _parenDepth++;
                try
                {
                    SkipNewlines();
                    ExprNode inner = ParseExpr();

                    if (Peek().Kind != TokenKind.RParen)
                    {
                        Token bad = Peek();
                        throw new ParseException(
                            string.Format("Expected ')', found '{0}'", DescribeToken(bad)),
                            bad.Span);
                    }
                    Advance();
                    return inner;
                }
                finally
                {
                    _parenDepth--;
                    _usingArgDepth = savedUsing;
                }
            }

            if (tok.Kind == TokenKind.LBracket)
            {
                Token openTok = Advance(); // '['
                int savedUsing = _usingArgDepth;
                _usingArgDepth = 0;
                _parenDepth++;
                var elements = new List<ExprNode>();
                try
                {
                    SkipNewlines();
                    if (Peek().Kind != TokenKind.RBracket)
                    {
                        elements.Add(ParseExpr());
                        while (Peek().Kind == TokenKind.Comma)
                        {
                            Advance(); // ','
                            SkipNewlines();
                            elements.Add(ParseExpr());
                        }
                    }

                    SkipNewlines();
                    Expect(TokenKind.RBracket, "Expected ']' after list literal");
                }
                finally
                {
                    _parenDepth--;
                    _usingArgDepth = savedUsing;
                }
                return new ListLiteralExpr(elements, openTok.Span);
            }

            throw new ParseException(
                string.Format("Expected expression, found '{0}'", DescribeToken(tok)),
                tok.Span);
        }

        private ExprNode ParseNewExpr()
        {
            Token newTok = Advance(); // 'new'
            SkipNewlines();
            Token targetTok = Peek();
            CheckNotReserved(targetTok);

            if (targetTok.Kind == TokenKind.KwList)
            {
                Advance(); // 'List'
                TypeRefNode elemType = null;
                if (Peek().Kind == TokenKind.Lt)
                {
                    Advance(); // '<'
                    SkipNewlines();
                    elemType = ParseTypeRef(false);
                    SkipNewlines();
                    Expect(TokenKind.Gt, "Expected '>' after List element type");
                }
                else if (IsContextualOf(Peek()))
                {
                    Advance(); // 'of'
                    SkipNewlines();
                    elemType = ParseTypeRef(false);
                }

                if (Peek().Kind == TokenKind.LParen)
                {
                    List<ExprNode> listArgs = ParseParenArgs();
                    if (listArgs.Count != 0)
                    {
                        throw new ParseException("List constructor expects 0 arguments", targetTok.Span);
                    }
                }
                return new NewListExpr(elemType, newTok.Span);
            }

            if (targetTok.Kind == TokenKind.Ident)
            {
                Advance(); // TypeName
                var objTypeArgs = new List<TypeRefNode>();
                if (Peek().Kind == TokenKind.Lt)
                {
                    objTypeArgs = ParseTypeArgList();
                }
                else if (IsContextualOf(Peek()))
                {
                    objTypeArgs = ParseOfTypeArgList(targetTok.Lexeme);
                }

                Token nextAfterType = Peek();
                List<ExprNode> ctorArgs;
                if (nextAfterType.Kind == TokenKind.LParen)
                {
                    ctorArgs = ParseParenArgs();
                }
                else if (nextAfterType.Kind == TokenKind.KwUsing)
                {
                    ctorArgs = ParseUsingArgs();
                }
                else
                {
                    ctorArgs = new List<ExprNode>();
                }
                return new NewObjectExpr(targetTok.Lexeme, objTypeArgs, ctorArgs, newTok.Span);
            }

            throw new ParseException(
                string.Format("Expected 'List' or type name after 'new', found '{0}'", DescribeToken(targetTok)),
                targetTok.Span);
        }

        private bool LooksLikeLambda()
        {
            if (PeekRawAt(0).Kind != TokenKind.LParen) return false;
            int depth = 0;
            int offset = 0;
            while (true)
            {
                Token t = PeekRawAt(offset);
                if (t.Kind == TokenKind.Eof) return false;
                if (t.Kind == TokenKind.LParen) depth++;
                else if (t.Kind == TokenKind.RParen)
                {
                    depth--;
                    if (depth == 0)
                    {
                        offset++;
                        while (PeekRawAt(offset).Kind == TokenKind.Newline) offset++;
                        return PeekRawAt(offset).Kind == TokenKind.FatArrow;
                    }
                }
                offset++;
            }
        }

        private LambdaExpr ParseLambdaExpr()
        {
            Token openTok = Expect(TokenKind.LParen, "Expected '('");
            int savedUsing = _usingArgDepth;
            _usingArgDepth = 0;
            _parenDepth++;
            var parameters = new List<ParamDecl>();
            try
            {
                SkipNewlines();
                if (Peek().Kind != TokenKind.RParen)
                {
                    parameters.Add(ParseParam());
                    while (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                    {
                        Advance();
                        SkipNewlines();
                        parameters.Add(ParseParam());
                    }
                }

                Expect(TokenKind.RParen, "Expected ')' after lambda parameters");
            }
            finally
            {
                _parenDepth--;
                _usingArgDepth = savedUsing;
            }

            return ParseLambdaBody(parameters, openTok.Span);
        }

        private LambdaExpr ParseLambdaBody(List<ParamDecl> parameters, SourceSpan span)
        {
            SkipNewlines();
            Expect(TokenKind.FatArrow, "Expected '=>' after lambda parameters");
            SkipNewlines();

            if (Peek().Kind == TokenKind.LBrace)
            {
                List<StmtNode> bodyBlock = ParseBracedBody();
                return new LambdaExpr(parameters, null, bodyBlock, span);
            }

            ExprNode bodyExpr = ParseExpr();
            return new LambdaExpr(parameters, bodyExpr, null, span);
        }

        private void SkipNewlines()
        {
            while (_index < _tokens.Count && _tokens[_index].Kind == TokenKind.Newline)
            {
                _index++;
            }
        }

        private Token Peek()
        {
            if (_parenDepth > 0)
            {
                SkipNewlines();
            }
            return PeekRawAt(0);
        }

        private Token PeekRawAt(int offset)
        {
            int pos = _index + offset;
            if (pos >= 0 && pos < _tokens.Count)
            {
                return _tokens[pos];
            }
            return new Token(TokenKind.Eof, string.Empty, _fallbackSpan);
        }

        private Token PreviousToken()
        {
            if (_index > 0 && _index - 1 < _tokens.Count)
            {
                return _tokens[_index - 1];
            }
            return new Token(TokenKind.Eof, string.Empty, _fallbackSpan);
        }

        private Token Advance()
        {
            Token tok = Peek();
            if (_index < _tokens.Count)
            {
                _index++;
            }
            return tok;
        }

        private Token ExpectIdentDecl(string message)
        {
            Token tok = Peek();
            CheckValidDeclaredIdentifier(tok);
            return Expect(TokenKind.Ident, message);
        }

        private Token Expect(TokenKind expected, string message)
        {
            Token tok = Peek();
            if (tok.Kind != expected)
            {
                CheckNotReserved(tok);
                throw new ParseException(
                    string.Format("{0}, found '{1}'", message, DescribeToken(tok)),
                    tok.Span);
            }
            Advance();
            return tok;
        }

        private static string DescribeToken(Token tok)
        {
            if (tok.Kind == TokenKind.Eof)
            {
                return "<eof>";
            }
            if (tok.Kind == TokenKind.Newline)
            {
                return "<newline>";
            }
            return tok.Lexeme;
        }
    }
}
