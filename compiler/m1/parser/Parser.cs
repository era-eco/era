using System;
using System.Collections.Generic;
using Era.M1.Compiler.Lexer;

namespace Era.M1.Compiler.Parser
{
    public sealed class Parser
    {
        private readonly List<Token> _tokens;
        private int _index;
        private int _parenDepth;
        private readonly SourceSpan _fallbackSpan;
        private readonly HashSet<string> _declaredTypeNames;
        private readonly Stack<HashSet<string>> _genericParamScopes;

        public Parser(List<Token> tokens)
            : this(tokens, null)
        {
        }

        public Parser(List<Token> tokens, IEnumerable<string> externalTypeNames)
        {
            _tokens = tokens ?? new List<Token>();
            _index = 0;
            _parenDepth = 0;
            _declaredTypeNames = CollectDeclaredTypeNames(_tokens);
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

        private static HashSet<string> CollectDeclaredTypeNames(List<Token> tokens)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Kind == TokenKind.KwType)
                {
                    int j = i + 1;
                    while (j < tokens.Count && tokens[j].Kind == TokenKind.Newline)
                    {
                        j++;
                    }
                    if (j < tokens.Count && tokens[j].Kind == TokenKind.Ident)
                    {
                        names.Add(tokens[j].Lexeme);
                    }
                }
            }
            return names;
        }

        public ProgramNode ParseProgram()
        {
            var uses = new List<UseDeclNode>();
            var types = new List<TypeDeclNode>();
            var functions = new List<FunctionDeclNode>();
            var topLevel = new List<StmtNode>();

            SkipNewlines();
            SourceSpan startSpan = Peek().Span;

            while (Peek().Kind != TokenKind.Eof)
            {
                if (Peek().Kind == TokenKind.KwUse)
                {
                    uses.Add(ParseUseDecl());
                }
                else if (Peek().Kind == TokenKind.KwType)
                {
                    types.Add(ParseTypeDecl());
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

            return new ProgramNode(uses, types, functions, topLevel, startSpan);
        }

        private UseDeclNode ParseUseDecl()
        {
            Token useTok = Expect(TokenKind.KwUse, "Expected 'use'");
            SkipNewlines();
            Token target = Peek();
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

        private List<string> ParseOptionalTypeParamNames()
        {
            var typeParams = new List<string>();
            if (Peek().Kind != TokenKind.Lt)
            {
                return typeParams;
            }

            Advance(); // '<'
            SkipNewlines();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Token first = Expect(TokenKind.Ident, "Expected generic type parameter name");
            typeParams.Add(first.Lexeme);
            seen.Add(first.Lexeme);

            while (true)
            {
                SkipNewlines();
                if (Peek().Kind == TokenKind.Comma)
                {
                    Advance();
                    SkipNewlines();
                    Token next = Expect(TokenKind.Ident, "Expected generic type parameter name");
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

        private TypeDeclNode ParseTypeDecl()
        {
            Token typeTok = Expect(TokenKind.KwType, "Expected 'type'");
            SkipNewlines();
            Token nameTok = Expect(TokenKind.Ident, "Expected type name after 'type'");
            SkipNewlines();
            List<string> typeParams = ParseOptionalTypeParamNames();
            SkipNewlines();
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

                    Token cur = Peek();
                    if (cur.Kind == TokenKind.KwStatic)
                    {
                        Advance(); // 'static'
                        SkipNewlines();
                        if (Peek().Kind == TokenKind.KwFunction)
                        {
                            methods.Add(ParseFunctionDecl(true, true));
                        }
                        else
                        {
                            staticFields.Add(ParseStaticFieldDecl(cur.Span));
                        }
                    }
                    else if (cur.Kind == TokenKind.KwConst)
                    {
                        Advance(); // 'const'
                        SkipNewlines();
                        staticFields.Add(ParseStaticFieldDecl(cur.Span));
                    }
                    else if (cur.Kind == TokenKind.KwFunction)
                    {
                        methods.Add(ParseFunctionDecl(false, true));
                    }
                    else if (cur.Kind == TokenKind.Ident &&
                             string.Equals(cur.Lexeme, nameTok.Lexeme, StringComparison.Ordinal) &&
                             IsConstructorStart())
                    {
                        constructors.Add(ParseConstructorDecl(nameTok.Lexeme));
                    }
                    else
                    {
                        SourceSpan fieldSpan = cur.Span;
                        TypeRefNode fieldTypeRef = ParseTypeRef(false);
                        SkipNewlines();
                        Token fieldNameTok = Expect(TokenKind.Ident, "Expected field name in type '" + nameTok.Lexeme + "'");
                        ConsumeStatementTerminator();
                        fields.Add(new FieldDeclNode(fieldNameTok.Lexeme, fieldTypeRef, fieldSpan));
                    }

                    SkipNewlines();
                }

                Expect(TokenKind.RBrace, "Expected '}'");
            }
            finally
            {
                _genericParamScopes.Pop();
            }

            return new TypeDeclNode(nameTok.Lexeme, typeParams, fields, staticFields, constructors, methods, typeTok.Span);
        }

        private StaticFieldDeclNode ParseStaticFieldDecl(SourceSpan startSpan)
        {
            TypeRefNode fType = ParseTypeRef(false);
            SkipNewlines();
            Token nameTok = Expect(TokenKind.Ident, "Expected constant field name");
            SkipNewlines();
            Expect(TokenKind.Equals, "Expected '=' after constant field name");
            SkipNewlines();
            ExprNode value = ParseExpr();
            ConsumeStatementTerminator();
            return new StaticFieldDeclNode(nameTok.Lexeme, fType, value, startSpan);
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
            List<StmtNode> body = ParseBracedBody();
            return new ConstructorDeclNode(typeName, parameters, body, ctorTok.Span);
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
            return ParseFunctionDecl(isStatic, false);
        }

        private FunctionDeclNode ParseFunctionDecl(bool isStatic, bool allowMemberKeywords)
        {
            Token funcTok = Expect(TokenKind.KwFunction, "Expected 'function'");
            SkipNewlines();

            Token nameTok = allowMemberKeywords && IsMemberNameToken(Peek().Kind)
                ? Advance()
                : Expect(TokenKind.Ident, "Expected function name");
            SkipNewlines();
            List<string> typeParams = ParseOptionalTypeParamNames();
            var parameters = new List<ParamDecl>();

            var gpScope = new HashSet<string>(typeParams, StringComparer.Ordinal);
            _genericParamScopes.Push(gpScope);
            try
            {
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

                List<StmtNode> body;
                bool isBraced;

                if (Peek().Kind == TokenKind.LBrace)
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
                    throw new ParseException(
                        string.Format("Expected '{{' or '.' to start function body, found '{0}'", DescribeToken(bad)),
                        bad.Span);
                }

                return new FunctionDeclNode(
                    nameTok.Lexeme,
                    typeParams,
                    parameters,
                    returnTypeRef,
                    hasExplicitReturnType,
                    body,
                    isBraced,
                    isStatic,
                    funcTok.Span);
            }
            finally
            {
                _genericParamScopes.Pop();
            }
        }

        private ParamDecl ParseParam()
        {
            bool hasExplicitType = false;
            SourceSpan span = Peek().Span;
            TypeRefNode typeRef = new TypeRefNode("number", span);

            if (IsTypedPrefixAtCurrent())
            {
                typeRef = ParseTypeRef(false);
                hasExplicitType = true;
                SkipNewlines();
            }

            Token nameTok = Expect(TokenKind.Ident, "Expected parameter name");
            return new ParamDecl(nameTok.Lexeme, typeRef, hasExplicitType, span);
        }

        private bool IsTypedPrefixAtCurrent()
        {
            Token tok = Peek();
            if (tok.Kind == TokenKind.KwNumber ||
                tok.Kind == TokenKind.KwBoolean ||
                tok.Kind == TokenKind.KwString ||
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
                return ScanTypeNameFollowedByIdent();
            }
            return false;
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

        private bool ScanTypeNameFollowedByIdent()
        {
            int offset = 1;
            while (PeekRawAt(offset).Kind == TokenKind.Newline) offset++;
            Token next = PeekRawAt(offset);
            if (next.Kind == TokenKind.Ident) return true;
            if (next.Kind != TokenKind.Lt) return false;

            int angleDepth = 0;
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
                        return PeekRawAt(offset).Kind == TokenKind.Ident;
                    }
                }
                else if (t.Kind != TokenKind.Ident &&
                         t.Kind != TokenKind.KwNumber &&
                         t.Kind != TokenKind.KwBoolean &&
                         t.Kind != TokenKind.KwString &&
                         t.Kind != TokenKind.KwList &&
                         t.Kind != TokenKind.KwVoid &&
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

        private TypeRefNode ParseTypeRef(bool allowVoid)
        {
            Token tok = Peek();
            if (tok.Kind == TokenKind.KwNumber)
            {
                Advance();
                return new TypeRefNode("number", tok.Span);
            }
            if (tok.Kind == TokenKind.KwBoolean)
            {
                Advance();
                return new TypeRefNode("boolean", tok.Span);
            }
            if (tok.Kind == TokenKind.KwString)
            {
                Advance();
                return new TypeRefNode("string", tok.Span);
            }
            if (tok.Kind == TokenKind.KwList)
            {
                Advance();
                Expect(TokenKind.Lt, "Expected '<' after 'List'");
                SkipNewlines();
                TypeRefNode inner = ParseTypeRef(false);
                SkipNewlines();
                Expect(TokenKind.Gt, "Expected '>' after List element type");
                var args = new List<TypeRefNode>(1);
                args.Add(inner);
                return new TypeRefNode("List", args, tok.Span);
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
                return new TypeRefNode(tok.Lexeme, tok.Span);
            }

            throw new ParseException(
                string.Format("Expected type name, found '{0}'", DescribeToken(tok)),
                tok.Span);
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

                // Rule 1: EOF, 'function', or 'end'
                if (tok.Kind == TokenKind.Eof || tok.Kind == TokenKind.KwFunction)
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

                // Rule 2: 'return' terminates brace-less function body cleanly.
                if (stmt is ReturnStmt)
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
                ExprNode expr = ParseExpr();
                ConsumeStatementTerminator();
                return new PrintStmt(expr, tok.Span);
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

            if (tok.Kind == TokenKind.KwSet)
            {
                Advance(); // 'set'
                SkipNewlines();
                Token fieldTok = Expect(TokenKind.Ident, "Expected field name after 'set'");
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
                if (mem == null)
                {
                    throw new ParseException("Invalid assignment target", eqTok.Span);
                }
                SkipNewlines();
                ExprNode rhsVal = ParseExpr();
                ConsumeStatementTerminator();
                return new MemberAssignStmt(mem.Target, mem.MemberName, rhsVal, mem.Span);
            }

            ConsumeStatementTerminator();
            return new ExprStmt(exprStmtExpr, exprStmtExpr.Span);
        }

        private VarAssignStmt ParseTypedAssignStatement(bool consumeTerminator)
        {
            SourceSpan startSpan = Peek().Span;
            TypeRefNode typeRef = ParseTypeRef(false);
            SkipNewlines();
            Token nameTok = Expect(TokenKind.Ident, "Expected variable name after '" + typeRef.ToFormattedName() + "'");
            Expect(TokenKind.Equals, "Expected '=' in variable declaration");
            SkipNewlines();
            ExprNode value = ParseExpr();
            if (consumeTerminator)
            {
                ConsumeStatementTerminator();
            }
            return new VarAssignStmt(nameTok.Lexeme, true, typeRef, value, startSpan);
        }

        private VarAssignStmt ParseSimpleAssignStatement(bool consumeTerminator)
        {
            Token nameTok = Advance(); // Ident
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

        private LoopStmt ParseLoopStatement()
        {
            Token loopTok = Expect(TokenKind.KwLoop, "Expected 'loop'");
            SkipNewlines();

            StmtNode init = null;
            ExprNode condition;
            StmtNode update = null;

            Token first = Peek();
            bool isTypedInit = IsTypedPrefixAtCurrent();
            bool isThreePart = isTypedInit
                || (first.Kind == TokenKind.Ident && PeekRawAt(1).Kind == TokenKind.Equals);

            if (isThreePart)
            {
                init = isTypedInit
                    ? ParseTypedAssignStatement(false)
                    : ParseSimpleAssignStatement(false);
                SkipNewlines();
                Expect(TokenKind.Semicolon, "Expected ';' after loop initializer");
                SkipNewlines();
                condition = ParseExpr();
                SkipNewlines();
                Expect(TokenKind.Semicolon, "Expected ';' after loop condition");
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
                    throw new ParseException("Expected loop update assignment or '++'/'--'", updTok.Span);
                }
            }
            else
            {
                condition = ParseExpr();
            }

            SkipNewlines();
            List<StmtNode> body = ParseBracedBody();
            return new LoopStmt(init, condition, update, body, loopTok.Span);
        }

        private TokenKind PeekNonNewlineKind()
        {
            return PeekNonNewlineAtOffset(0);
        }

        private TokenKind PeekNonNewlineAtOffset(int nonNewlineIndex)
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
                        return tok.Kind;
                    }
                    seen++;
                }
                if (tok.Kind == TokenKind.Eof)
                {
                    return TokenKind.Eof;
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

            throw new ParseException(
                string.Format("Expected '.', ';', or newline to terminate statement, found '{0}'", DescribeToken(tok)),
                tok.Span);
        }

        private ExprNode ParseExpr()
        {
            return ParseOr();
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

        private ExprNode ParsePostfix()
        {
            ExprNode expr = ParsePrimary();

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
                    if (Peek().Kind == TokenKind.Lt && LooksLikeCallTypeArgsAtOffset(0))
                    {
                        methodTypeArgs = ParseTypeArgList();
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
                    else
                    {
                        expr = new MemberAccessExpr(expr, memberTok.Lexeme, memberTok.Span);
                    }
                    continue;
                }

                if (PeekRawAt(0).Kind == TokenKind.LParen &&
                    (expr is CallExpr || expr is MethodCallExpr || expr is MemberAccessExpr || expr is InvokeExpr || expr is LambdaExpr))
                {
                    List<ExprNode> invArgs = ParseParenArgs();
                    expr = new InvokeExpr(expr, invArgs, expr.Span);
                    continue;
                }

                break;
            }

            return expr;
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
                         t.Kind != TokenKind.KwNumber &&
                         t.Kind != TokenKind.KwBoolean &&
                         t.Kind != TokenKind.KwString &&
                         t.Kind != TokenKind.KwList &&
                         t.Kind != TokenKind.KwVoid &&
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
            _parenDepth++;
            SkipNewlines();

            var args = new List<ExprNode>();
            if (Peek().Kind != TokenKind.RParen)
            {
                args.Add(ParseExpr());
                while (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
                {
                    Advance();
                    SkipNewlines();
                    args.Add(ParseExpr());
                }
            }

            if (Peek().Kind != TokenKind.RParen)
            {
                Token bad = Peek();
                throw new ParseException(
                    string.Format("Expected ')' after call arguments, found '{0}'", DescribeToken(bad)),
                    bad.Span);
            }
            _parenDepth--;
            Advance();
            return args;
        }

        private List<ExprNode> ParseUsingArgs()
        {
            Advance(); // 'using'
            SkipNewlines();

            var args = new List<ExprNode>();
            args.Add(ParseExpr());
            while (Peek().Kind == TokenKind.Comma || Peek().Kind == TokenKind.KwAnd)
            {
                Advance();
                SkipNewlines();
                args.Add(ParseExpr());
            }

            return args;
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

            if (tok.Kind == TokenKind.Number)
            {
                Advance();
                return new NumberLiteralExpr(tok.NumberValue, tok.Lexeme, tok.Span);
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
                Advance(); // 'new'
                SkipNewlines();
                Token targetTok = Peek();
                if (targetTok.Kind == TokenKind.KwList)
                {
                    Advance(); // 'List'
                    Expect(TokenKind.Lt, "Expected '<' after 'List'");
                    SkipNewlines();
                    TypeRefNode elemType = ParseTypeRef(false);
                    SkipNewlines();
                    Expect(TokenKind.Gt, "Expected '>' after List element type");
                    SkipNewlines();
                    List<ExprNode> listArgs = ParseParenArgs();
                    if (listArgs.Count != 0)
                    {
                        throw new ParseException("List constructor expects 0 arguments", targetTok.Span);
                    }
                    return new NewListExpr(elemType, tok.Span);
                }
                if (targetTok.Kind == TokenKind.Ident)
                {
                    Advance(); // TypeName
                    var objTypeArgs = new List<TypeRefNode>();
                    if (Peek().Kind == TokenKind.Lt)
                    {
                        objTypeArgs = ParseTypeArgList();
                    }
                    SkipNewlines();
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
                        throw new ParseException(
                            string.Format("Expected '(' or 'using' after type name '{0}' in 'new'", targetTok.Lexeme),
                            nextAfterType.Span);
                    }
                    return new NewObjectExpr(targetTok.Lexeme, objTypeArgs, ctorArgs, tok.Span);
                }

                throw new ParseException(
                    string.Format("Expected 'List' or type name after 'new', found '{0}'", DescribeToken(targetTok)),
                    targetTok.Span);
            }

            if (tok.Kind == TokenKind.Ident)
            {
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
                _parenDepth++;
                SkipNewlines();

                ExprNode inner = ParseExpr();

                if (Peek().Kind != TokenKind.RParen)
                {
                    Token bad = Peek();
                    throw new ParseException(
                        string.Format("Expected ')', found '{0}'", DescribeToken(bad)),
                        bad.Span);
                }
                _parenDepth--;
                Advance();

                return inner;
            }

            throw new ParseException(
                string.Format("Expected expression, found '{0}'", DescribeToken(tok)),
                tok.Span);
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
            _parenDepth++;
            SkipNewlines();

            var parameters = new List<ParamDecl>();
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
            _parenDepth--;
            SkipNewlines();
            Expect(TokenKind.FatArrow, "Expected '=>' after lambda parameters");
            SkipNewlines();

            if (Peek().Kind == TokenKind.LBrace)
            {
                List<StmtNode> bodyBlock = ParseBracedBody();
                return new LambdaExpr(parameters, null, bodyBlock, openTok.Span);
            }

            ExprNode bodyExpr = ParseExpr();
            return new LambdaExpr(parameters, bodyExpr, null, openTok.Span);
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

        private Token Expect(TokenKind expected, string message)
        {
            Token tok = Peek();
            if (tok.Kind != expected)
            {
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
