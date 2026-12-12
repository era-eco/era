using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Era.Stage0
{
    public static class ProjectLoader
    {
        public static ProjectAst Load(string inputPath, string stdlibRoot)
        {
            ProjectAst project = new ProjectAst();
            HashSet<string> loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Load core ERA standard library modules automatically so natural syntax
            // (System, Math, List, Io, EraBackendFramework) works without boilerplate.
            if (!string.IsNullOrEmpty(stdlibRoot) && Directory.Exists(stdlibRoot))
            {
                string[] stdlibFiles = Directory.GetFiles(stdlibRoot, "*.era", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                for (int i = 0; i < stdlibFiles.Length; i++)
                {
                    LoadSingleFile(stdlibFiles[i], stdlibRoot, true, project, loadedPaths);
                }
            }

            string fullInput = Path.GetFullPath(inputPath);
            if (Directory.Exists(fullInput))
            {
                string[] userFiles = Directory.GetFiles(fullInput, "*.era", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (userFiles.Length == 0)
                {
                    throw new CompilerException("No .era source files found in directory '" + fullInput + "'", null);
                }
                for (int i = 0; i < userFiles.Length; i++)
                {
                    LoadSingleFile(userFiles[i], fullInput, false, project, loadedPaths);
                }
            }
            else if (File.Exists(fullInput))
            {
                string baseDir = Path.GetDirectoryName(fullInput);
                FileAst entryFile = LoadSingleFile(fullInput, baseDir, false, project, loadedPaths);

                // Resolve explicit `use` imports relative to the project directory.
                Queue<FileAst> queue = new Queue<FileAst>();
                queue.Enqueue(entryFile);
                bool hasApplication = entryFile.Types.Any(t => t.Name == "Application");

                if (hasApplication)
                {
                    string[] subDirs = Directory.GetDirectories(baseDir);
                    for (int d = 0; d < subDirs.Length; d++)
                    {
                        string[] nested = Directory.GetFiles(subDirs[d], "*.era", SearchOption.AllDirectories)
                            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                        for (int n = 0; n < nested.Length; n++)
                        {
                            FileAst nf = LoadSingleFile(nested[n], baseDir, false, project, loadedPaths);
                            if (nf != null) queue.Enqueue(nf);
                        }
                    }
                }

                while (queue.Count > 0)
                {
                    FileAst cur = queue.Dequeue();
                    string curDir = Path.GetDirectoryName(cur.FilePath);
                    for (int u = 0; u < cur.Uses.Count; u++)
                    {
                        string spec = cur.Uses[u].PathSpec;
                        if (IsStdlibModuleName(spec)) continue;
                        List<string> resolved = ResolveUserImport(baseDir, curDir, spec);
                        if (resolved.Count == 0)
                        {
                            throw new CompilerException("Module or file '" + spec + "' not found", cur.Uses[u].Loc);
                        }
                        for (int r = 0; r < resolved.Count; r++)
                        {
                            FileAst imported = LoadSingleFile(resolved[r], baseDir, false, project, loadedPaths);
                            if (imported != null) queue.Enqueue(imported);
                        }
                    }
                }
            }
            else
            {
                throw new CompilerException("Input path not found: '" + fullInput + "'", null);
            }

            return project;
        }

        private static bool IsStdlibModuleName(string spec)
        {
            string s = spec.ToLowerInvariant();
            return s == "io" || s == "collections" || s == "math" || s == "system" || s == "backend" || s == "framework";
        }

        private static List<string> ResolveUserImport(string baseDir, string curDir, string spec)
        {
            List<string> found = new List<string>();
            string normalized = spec.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            if (!normalized.EndsWith(".era", StringComparison.OrdinalIgnoreCase))
            {
                string dotRel = normalized.Replace('.', Path.DirectorySeparatorChar);
                string[] candidates = new string[]
                {
                    Path.Combine(curDir, dotRel + ".era"),
                    Path.Combine(baseDir, dotRel + ".era"),
                    Path.Combine(curDir, dotRel, Path.GetFileName(dotRel) + ".era"),
                    Path.Combine(baseDir, dotRel, Path.GetFileName(dotRel) + ".era")
                };
                for (int i = 0; i < candidates.Length; i++)
                {
                    if (File.Exists(candidates[i]))
                    {
                        found.Add(Path.GetFullPath(candidates[i]));
                        return found;
                    }
                }
                string dir1 = Path.Combine(curDir, dotRel);
                string dir2 = Path.Combine(baseDir, dotRel);
                string targetDir = Directory.Exists(dir1) ? dir1 : (Directory.Exists(dir2) ? dir2 : null);
                if (targetDir != null)
                {
                    found.AddRange(Directory.GetFiles(targetDir, "*.era", SearchOption.AllDirectories));
                    return found;
                }
            }
            else
            {
                string p1 = Path.Combine(curDir, normalized);
                string p2 = Path.Combine(baseDir, normalized);
                if (File.Exists(p1)) found.Add(Path.GetFullPath(p1));
                else if (File.Exists(p2)) found.Add(Path.GetFullPath(p2));
            }
            return found;
        }

        private static FileAst LoadSingleFile(string path, string rootDir, bool isStdlib, ProjectAst project, HashSet<string> loadedPaths)
        {
            string full = Path.GetFullPath(path);
            if (!loadedPaths.Add(full)) return null;

            string relDir = Path.GetDirectoryName(full);
            string package = "";
            if (!string.IsNullOrEmpty(rootDir) && relDir.Length > rootDir.Length && relDir.StartsWith(rootDir, StringComparison.OrdinalIgnoreCase))
            {
                package = relDir.Substring(rootDir.Length).Trim(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '.').Replace('/', '.');
            }

            string source = File.ReadAllText(full);
            Parser parser = new Parser(full, source, package, isStdlib);
            FileAst ast = parser.ParseFile();
            project.Files.Add(ast);
            return ast;
        }
    }

    public sealed class Parser
    {
        private readonly string _filePath;
        private readonly string _package;
        private readonly bool _isStdlib;
        private readonly List<Token> _tokens;
        private int _pos;

        public Parser(string filePath, string source, string package, bool isStdlib)
        {
            _filePath = filePath;
            _package = package ?? "";
            _isStdlib = isStdlib;
            _tokens = new Lexer(filePath, source).Scan();
        }

        private Token Cur { get { return _tokens[_pos]; } }
        private Token Peek(int offset)
        {
            int idx = _pos + offset;
            if (idx >= _tokens.Count) return _tokens[_tokens.Count - 1];
            return _tokens[idx];
        }

        private Token Take() { return _tokens[_pos++]; }

        private bool Match(TokenKind kind)
        {
            if (Cur.Kind != kind) return false;
            _pos++;
            return true;
        }

        private Token Need(TokenKind kind, string expected)
        {
            if (Cur.Kind != kind)
            {
                throw new CompilerException("Expected " + expected + ", found '" + Cur.Text + "'", Cur.Loc);
            }
            return Take();
        }

        private void SkipNewlines()
        {
            while (Match(TokenKind.Newline)) { }
        }

        private void FinishStatement()
        {
            if (Match(TokenKind.Semicolon))
            {
                SkipNewlines();
                return;
            }
            if (Cur.Kind == TokenKind.Newline)
            {
                SkipNewlines();
                return;
            }
            if (Cur.Kind == TokenKind.RBrace || Cur.Kind == TokenKind.Eof)
            {
                return;
            }
            throw new CompilerException("Expected ';' or newline after statement, found '" + Cur.Text + "'", Cur.Loc);
        }

        public FileAst ParseFile()
        {
            FileAst file = new FileAst
            {
                FilePath = _filePath,
                Package = _package,
                IsStdlib = _isStdlib
            };

            SkipNewlines();
            while (Match(TokenKind.Use))
            {
                SourceLoc loc = Cur.Loc;
                string spec = "";
                if (Cur.Kind == TokenKind.String)
                {
                    spec = Take().Text;
                }
                else
                {
                    while (Match(TokenKind.Backslash)) { }
                    if (Cur.Kind == TokenKind.Id) spec = Take().Text;
                    while (Match(TokenKind.Dot) || Match(TokenKind.Backslash))
                    {
                        spec += "." + Need(TokenKind.Id, "module name").Text;
                    }
                    if (string.IsNullOrEmpty(spec)) throw new CompilerException("Expected module name after 'use'", loc);
                }
                file.Uses.Add(new UseAst { PathSpec = spec, Loc = loc });
                FinishStatement();
            }

            while (Cur.Kind != TokenKind.Eof)
            {
                if (Cur.Kind == TokenKind.Type)
                {
                    file.Types.Add(ParseType());
                }
                else if (Cur.Kind == TokenKind.Function)
                {
                    file.Functions.Add(ParseFunction(null));
                }
                else
                {
                    throw new CompilerException("Expected 'type' or 'function' at top level, found '" + Cur.Text + "'", Cur.Loc);
                }
                SkipNewlines();
            }

            return file;
        }

        private TypeAst ParseType()
        {
            Token kw = Need(TokenKind.Type, "'type'");
            Token nameTok = Need(TokenKind.Id, "type name");
            TypeAst t = new TypeAst
            {
                Name = nameTok.Text,
                Package = _package,
                FilePath = _filePath,
                IsStdlib = _isStdlib,
                Loc = kw.Loc
            };
            Need(TokenKind.LBrace, "'{'");
            SkipNewlines();

            while (Cur.Kind != TokenKind.RBrace && Cur.Kind != TokenKind.Eof)
            {
                if (Cur.Kind == TokenKind.Function)
                {
                    t.Methods.Add(ParseFunction(t.Name));
                }
                else if (Cur.Kind == TokenKind.Id && Cur.Text == t.Name &&
                         (Peek(1).Kind == TokenKind.Using || Peek(1).Kind == TokenKind.LBrace || Peek(1).Kind == TokenKind.LParen))
                {
                    t.Constructors.Add(ParseConstructor(t.Name));
                }
                else if (IsFieldDeclAhead())
                {
                    SourceLoc fLoc = Cur.Loc;
                    TypeRefAst fType = ParseTypeRef();
                    string fName = Need(TokenKind.Id, "field name").Text;
                    t.Fields.Add(new FieldAst(fType, fName, fLoc));
                    FinishStatement();
                }
                else
                {
                    if (t.Name != "Application")
                    {
                        throw new CompilerException("Unexpected statement inside type '" + t.Name + "'; only fields, constructors, and functions are allowed (startup statements belong in type Application)", Cur.Loc);
                    }
                    t.StartupStmts.Add(ParseStatement());
                }
                SkipNewlines();
            }

            Need(TokenKind.RBrace, "'}'");
            return t;
        }

        private ConstructorAst ParseConstructor(string typeName)
        {
            Token nameTok = Need(TokenKind.Id, typeName);
            ConstructorAst ctor = new ConstructorAst { Loc = nameTok.Loc };
            if (Match(TokenKind.Using))
            {
                ctor.Params.AddRange(ParseParamList(TokenKind.LBrace));
            }
            else if (Match(TokenKind.LParen))
            {
                if (Cur.Kind != TokenKind.RParen)
                {
                    ctor.Params.AddRange(ParseParamList(TokenKind.RParen));
                }
                Need(TokenKind.RParen, "')'");
            }
            ctor.Body = ParseBlock();
            return ctor;
        }

        private FunctionAst ParseFunction(string ownerType)
        {
            Token kw = Need(TokenKind.Function, "'function'");
            string name = Need(TokenKind.Id, "function name").Text;
            FunctionAst fn = new FunctionAst
            {
                Name = name,
                OwnerType = ownerType,
                IsStdlib = _isStdlib,
                Loc = kw.Loc
            };

            if (Match(TokenKind.Using))
            {
                fn.Params.AddRange(ParseParamListUntilReturnsOrBrace());
            }
            else if (Match(TokenKind.LParen))
            {
                if (Cur.Kind != TokenKind.RParen)
                {
                    fn.Params.AddRange(ParseParamList(TokenKind.RParen));
                }
                Need(TokenKind.RParen, "')'");
            }

            if (Match(TokenKind.Returns))
            {
                fn.ReturnType = ParseTypeRef();
            }

            fn.Body = ParseBlock();
            return fn;
        }

        private List<ParamAst> ParseParamListUntilReturnsOrBrace()
        {
            List<ParamAst> list = new List<ParamAst>();
            while (Cur.Kind != TokenKind.Returns && Cur.Kind != TokenKind.LBrace && Cur.Kind != TokenKind.Eof)
            {
                if (Match(TokenKind.Comma) || Match(TokenKind.And)) continue;
                list.Add(ParseSingleParam());
                if (Cur.Kind == TokenKind.Comma || Cur.Kind == TokenKind.And) continue;
                break;
            }
            return list;
        }

        private List<ParamAst> ParseParamList(TokenKind stopKind)
        {
            List<ParamAst> list = new List<ParamAst>();
            while (Cur.Kind != stopKind && Cur.Kind != TokenKind.Eof)
            {
                if (Match(TokenKind.Comma) || Match(TokenKind.And)) continue;
                list.Add(ParseSingleParam());
                if (Cur.Kind == TokenKind.Comma || Cur.Kind == TokenKind.And) continue;
                break;
            }
            return list;
        }

        private ParamAst ParseSingleParam()
        {
            SourceLoc loc = Cur.Loc;
            if (IsTypeRefFollowedById())
            {
                TypeRefAst tr = ParseTypeRef();
                string pName = Need(TokenKind.Id, "parameter name").Text;
                return new ParamAst(tr, pName, loc);
            }
            string name = Need(TokenKind.Id, "parameter name").Text;
            return new ParamAst(null, name, loc);
        }

        private bool IsTypeRefFollowedById()
        {
            if (Cur.Kind != TokenKind.Id) return false;
            int afterType = ScanTypeRefEnd(_pos);
            if (afterType < 0 || afterType >= _tokens.Count) return false;
            return _tokens[afterType].Kind == TokenKind.Id;
        }

        private int ScanTypeRefEnd(int startIdx)
        {
            if (startIdx >= _tokens.Count || _tokens[startIdx].Kind != TokenKind.Id) return -1;
            int idx = startIdx + 1;
            if (idx < _tokens.Count && _tokens[idx].Kind == TokenKind.Lt)
            {
                int depth = 1;
                idx++;
                while (idx < _tokens.Count && depth > 0)
                {
                    TokenKind k = _tokens[idx].Kind;
                    if (k == TokenKind.Lt) depth++;
                    else if (k == TokenKind.Gt) depth--;
                    else if (k != TokenKind.Id) return -1;
                    idx++;
                }
                if (depth != 0) return -1;
            }
            return idx;
        }

        private bool IsFieldDeclAhead()
        {
            int afterType = ScanTypeRefEnd(_pos);
            if (afterType < 0 || afterType + 1 >= _tokens.Count) return false;
            if (_tokens[afterType].Kind != TokenKind.Id) return false;
            TokenKind afterName = _tokens[afterType + 1].Kind;
            return afterName == TokenKind.Semicolon || afterName == TokenKind.Newline || afterName == TokenKind.RBrace;
        }

        private bool IsTypedVarDeclAhead()
        {
            int afterType = ScanTypeRefEnd(_pos);
            if (afterType < 0 || afterType + 1 >= _tokens.Count) return false;
            if (_tokens[afterType].Kind != TokenKind.Id) return false;
            TokenKind afterName = _tokens[afterType + 1].Kind;
            return afterName == TokenKind.Assign || afterName == TokenKind.Semicolon || afterName == TokenKind.Newline || afterName == TokenKind.RBrace;
        }

        private TypeRefAst ParseTypeRef()
        {
            Token id = Need(TokenKind.Id, "type name");
            TypeRefAst elem = null;
            if (Match(TokenKind.Lt))
            {
                elem = ParseTypeRef();
                Need(TokenKind.Gt, "'>'");
            }
            return new TypeRefAst(id.Text, elem, id.Loc);
        }

        private BlockStmt ParseBlock()
        {
            Token open = Need(TokenKind.LBrace, "'{'");
            BlockStmt block = new BlockStmt { Loc = open.Loc };
            SkipNewlines();
            while (Cur.Kind != TokenKind.RBrace && Cur.Kind != TokenKind.Eof)
            {
                block.Items.Add(ParseStatement());
                SkipNewlines();
            }
            Need(TokenKind.RBrace, "'}'");
            return block;
        }

        private Stmt ParseStatement()
        {
            SourceLoc loc = Cur.Loc;
            if (Match(TokenKind.Return))
            {
                Expr val = null;
                if (Cur.Kind != TokenKind.Semicolon && Cur.Kind != TokenKind.Newline && Cur.Kind != TokenKind.RBrace && Cur.Kind != TokenKind.Eof)
                {
                    val = ParseExpression();
                }
                FinishStatement();
                return new ReturnStmt { Value = val, Loc = loc };
            }
            if (Match(TokenKind.Print))
            {
                Expr val = ParseExpression();
                FinishStatement();
                return new PrintStmt { Value = val, Loc = loc };
            }
            if (Match(TokenKind.If))
            {
                return ParseIfAfterKeyword(loc);
            }
            if (Match(TokenKind.Loop))
            {
                return ParseLoop(loc);
            }
            if (Match(TokenKind.Break))
            {
                FinishStatement();
                return new BreakStmt { Loc = loc };
            }
            if (Match(TokenKind.Continue))
            {
                FinishStatement();
                return new ContinueStmt { Loc = loc };
            }
            if (Match(TokenKind.Set))
            {
                string field = Need(TokenKind.Id, "field name").Text;
                Need(TokenKind.Assign, "'='");
                Expr val = ParseExpression();
                FinishStatement();
                return new SetFieldStmt { TargetObject = null, FieldName = field, Value = val, Loc = loc };
            }
            if (IsTypedVarDeclAhead())
            {
                TypeRefAst tr = ParseTypeRef();
                string vName = Need(TokenKind.Id, "variable name").Text;
                Expr init = null;
                if (Match(TokenKind.Assign)) init = ParseExpression();
                FinishStatement();
                return new TypedVarDeclStmt { VarType = tr, Name = vName, Init = init, Loc = loc };
            }
            if (Cur.Kind == TokenKind.Id && (Peek(1).Kind == TokenKind.Assign || Peek(1).Kind == TokenKind.Inc || Peek(1).Kind == TokenKind.Dec))
            {
                Stmt s = ParseSimpleUpdate();
                FinishStatement();
                return s;
            }

            Expr expr = ParseExpression();
            MemberAccessExpr memberTarget = expr as MemberAccessExpr;
            if (memberTarget != null && Match(TokenKind.Assign))
            {
                VarExpr objVar = memberTarget.Target as VarExpr;
                if (objVar == null)
                {
                    throw new CompilerException("Field assignment target must be a variable or 'this'", expr.Loc);
                }
                Expr rhs = ParseExpression();
                FinishStatement();
                return new SetFieldStmt
                {
                    TargetObject = objVar.Name == "this" ? null : objVar.Name,
                    FieldName = memberTarget.MemberName,
                    Value = rhs,
                    Loc = loc
                };
            }

            FinishStatement();
            return new ExprStmt { Value = expr, Loc = loc };
        }

        private Stmt ParseSimpleUpdate()
        {
            Token id = Need(TokenKind.Id, "variable name");
            if (Match(TokenKind.Inc)) return new IncStmt { Name = id.Text, Delta = 1, Loc = id.Loc };
            if (Match(TokenKind.Dec)) return new IncStmt { Name = id.Text, Delta = -1, Loc = id.Loc };
            Need(TokenKind.Assign, "'='");
            Expr val = ParseExpression();
            return new AssignStmt { Name = id.Text, Value = val, Loc = id.Loc };
        }

        private IfStmt ParseIfAfterKeyword(SourceLoc loc)
        {
            Expr cond = ParseExpression();
            BlockStmt thenBlock = ParseBlock();
            SkipNewlines();
            BlockStmt elseBlock = null;
            if (Match(TokenKind.Else))
            {
                SkipNewlines();
                if (Match(TokenKind.If))
                {
                    elseBlock = new BlockStmt { Loc = Cur.Loc };
                    elseBlock.Items.Add(ParseIfAfterKeyword(Cur.Loc));
                }
                else
                {
                    elseBlock = ParseBlock();
                }
            }
            return new IfStmt { Condition = cond, ThenBlock = thenBlock, ElseBlock = elseBlock, Loc = loc };
        }

        private LoopStmt ParseLoop(SourceLoc loc)
        {
            Stmt init = null;
            Stmt update = null;
            Expr cond;

            if (IsTypedVarDeclAhead())
            {
                SourceLoc initLoc = Cur.Loc;
                TypeRefAst tr = ParseTypeRef();
                string vName = Need(TokenKind.Id, "loop variable").Text;
                Need(TokenKind.Assign, "'='");
                Expr initVal = ParseExpression();
                init = new TypedVarDeclStmt { VarType = tr, Name = vName, Init = initVal, Loc = initLoc };
                Need(TokenKind.Semicolon, "';' after loop initializer");
                cond = ParseExpression();
                Need(TokenKind.Semicolon, "';' after loop condition");
                update = ParseSimpleUpdate();
                return new LoopStmt { Init = init, Condition = cond, Update = update, Body = ParseBlock(), Loc = loc };
            }

            if (Cur.Kind == TokenKind.Id && Peek(1).Kind == TokenKind.Assign)
            {
                init = ParseSimpleUpdate();
                Need(TokenKind.Semicolon, "';' after loop initializer");
                cond = ParseExpression();
                Need(TokenKind.Semicolon, "';' after loop condition");
                update = ParseSimpleUpdate();
                return new LoopStmt { Init = init, Condition = cond, Update = update, Body = ParseBlock(), Loc = loc };
            }

            cond = ParseExpression();
            return new LoopStmt { Init = null, Condition = cond, Update = null, Body = ParseBlock(), Loc = loc };
        }

        private Expr ParseExpression() { return ParseOr(); }

        private Expr ParseOr()
        {
            Expr left = ParseAnd();
            while (Match(TokenKind.OrOr))
            {
                left = new BinaryExpr(TokenKind.OrOr, left, ParseAnd(), left.Loc);
            }
            return left;
        }

        private Expr ParseAnd()
        {
            Expr left = ParseEquality();
            while (Match(TokenKind.AndAnd))
            {
                left = new BinaryExpr(TokenKind.AndAnd, left, ParseEquality(), left.Loc);
            }
            return left;
        }

        private Expr ParseEquality()
        {
            Expr left = ParseCompare();
            while (Cur.Kind == TokenKind.Eq || Cur.Kind == TokenKind.Ne)
            {
                TokenKind op = Take().Kind;
                left = new BinaryExpr(op, left, ParseCompare(), left.Loc);
            }
            return left;
        }

        private Expr ParseCompare()
        {
            Expr left = ParseAdd();
            while (Cur.Kind == TokenKind.Lt || Cur.Kind == TokenKind.Le || Cur.Kind == TokenKind.Gt || Cur.Kind == TokenKind.Ge)
            {
                TokenKind op = Take().Kind;
                left = new BinaryExpr(op, left, ParseAdd(), left.Loc);
            }
            return left;
        }

        private Expr ParseAdd()
        {
            Expr left = ParseMul();
            while (Cur.Kind == TokenKind.Plus || Cur.Kind == TokenKind.Minus)
            {
                TokenKind op = Take().Kind;
                left = new BinaryExpr(op, left, ParseMul(), left.Loc);
            }
            return left;
        }

        private Expr ParseMul()
        {
            Expr left = ParseUnary();
            while (Cur.Kind == TokenKind.Star || Cur.Kind == TokenKind.Slash || Cur.Kind == TokenKind.Percent)
            {
                TokenKind op = Take().Kind;
                left = new BinaryExpr(op, left, ParseUnary(), left.Loc);
            }
            return left;
        }

        private Expr ParseUnary()
        {
            if (Cur.Kind == TokenKind.Minus || Cur.Kind == TokenKind.Bang)
            {
                Token op = Take();
                return new UnaryExpr(op.Kind, ParseUnary(), op.Loc);
            }
            return ParsePostfix();
        }

        private Expr ParsePostfix()
        {
            Expr expr = ParsePrimary();
            while (Match(TokenKind.Dot))
            {
                Token member = Need(TokenKind.Id, "member name");
                if (Match(TokenKind.Using))
                {
                    List<Expr> args = ParseUsingArgs();
                    expr = new MemberCallExpr(expr, member.Text, args, member.Loc);
                }
                else if (Match(TokenKind.LParen))
                {
                    List<Expr> args = ParseParenArgs();
                    expr = new MemberCallExpr(expr, member.Text, args, member.Loc);
                }
                else
                {
                    expr = new MemberAccessExpr(expr, member.Text, member.Loc);
                }
            }
            return expr;
        }

        private Expr ParsePrimary()
        {
            if (Cur.Kind == TokenKind.Number)
            {
                Token t = Take();
                long val;
                if (!Int64.TryParse(t.Text, NumberStyles.None, CultureInfo.InvariantCulture, out val))
                {
                    throw new CompilerException("Integer literal '" + t.Text + "' overflows 64-bit integer", t.Loc);
                }
                return new IntExpr(val, t.Loc);
            }
            if (Cur.Kind == TokenKind.String)
            {
                Token t = Take();
                return new StringExpr(t.Text, t.Loc);
            }
            if (Cur.Kind == TokenKind.True) { Token t = Take(); return new BoolExpr(true, t.Loc); }
            if (Cur.Kind == TokenKind.False) { Token t = Take(); return new BoolExpr(false, t.Loc); }
            if (Cur.Kind == TokenKind.Null) { Token t = Take(); return new NullExpr(t.Loc); }

            if (Match(TokenKind.LParen))
            {
                Expr e = ParseExpression();
                Need(TokenKind.RParen, "')'");
                return e;
            }

            if (Match(TokenKind.New))
            {
                SourceLoc loc = Cur.Loc;
                TypeRefAst tr = ParseTypeRef();
                List<Expr> args = new List<Expr>();
                if (Match(TokenKind.Using))
                {
                    args = ParseUsingArgs();
                }
                else if (Match(TokenKind.LParen))
                {
                    args = ParseParenArgs();
                }
                return new NewExpr(tr, args, loc);
            }

            if (Cur.Kind == TokenKind.Id)
            {
                Token id = Take();
                if (Match(TokenKind.Using))
                {
                    return new CallExpr(id.Text, ParseUsingArgs(), id.Loc);
                }
                if (Match(TokenKind.LParen))
                {
                    return new CallExpr(id.Text, ParseParenArgs(), id.Loc);
                }
                return new VarExpr(id.Text, id.Loc);
            }

            throw new CompilerException("Expected expression, found '" + Cur.Text + "'", Cur.Loc);
        }

        private List<Expr> ParseParenArgs()
        {
            List<Expr> args = new List<Expr>();
            if (Cur.Kind != TokenKind.RParen)
            {
                do
                {
                    args.Add(ParseExpression());
                } while (Match(TokenKind.Comma));
            }
            Need(TokenKind.RParen, "')'");
            return args;
        }

        private List<Expr> ParseUsingArgs()
        {
            List<Expr> args = new List<Expr>();
            args.Add(ParseExpression());
            while (Match(TokenKind.Comma) || Match(TokenKind.And))
            {
                args.Add(ParseExpression());
            }
            return args;
        }
    }
}
