using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

public static class EraCompiler
{
    public static void Compile(string sourcePath, string outputPath)
    {
        string fullSource = Path.GetFullPath(sourcePath);
        string projectRoot = Directory.GetParent(Path.GetDirectoryName(fullSource)).FullName;
        Compile(fullSource, outputPath, Path.Combine(projectRoot, "stdlib"));
    }
    public static void Compile(string sourcePath, string outputPath, string standardLibraryRoot)
    {
        string source = File.ReadAllText(sourcePath);
        Parser parser = new Parser(source);
        ProgramNode program = parser.ParseProgram();
        StandardLibraryLoader.Load(program, standardLibraryRoot);
        SemanticAnalyzer.Validate(program);
        ImportTable imports = new ImportTable();
        CodeGenerator generator = new CodeGenerator(program, imports);
        byte[] code = generator.Generate();
        byte[] rdata = generator.ReadOnlyData;
        byte[] image = PeWriter.Build(code, rdata, imports);
        string fullOutput = Path.GetFullPath(outputPath);
        string dir = Path.GetDirectoryName(fullOutput);
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(fullOutput, image);
    }
}

internal static class StandardLibraryLoader
{
    public static void Load(ProgramNode program, string root)
    {
        HashSet<string> names=new HashSet<string>(program.Functions.Select(f=>f.Name),StringComparer.Ordinal);
        foreach(string module in program.Modules.OrderBy(x=>x,StringComparer.Ordinal))
        {
            string path=Path.Combine(root,module,module+".era");
            if(!File.Exists(path))throw new Exception("ERA module source not found: "+path);
            ProgramNode library=new Parser(File.ReadAllText(path)).ParseProgram();
            if(library.Modules.Count!=1 || !library.Modules.Contains(module))throw new Exception("ERA module source must declare `use "+module+"`.");
            foreach(FunctionNode function in library.Functions)
            {
                if(!names.Add(function.Name))throw new Exception("ERA function '"+function.Name+"' is defined more than once after loading module '"+module+"'.");
                function.Modules=new HashSet<string>(program.Modules,StringComparer.Ordinal);
                program.Functions.Add(function);
            }
        }
    }
}
internal enum K
{
    Eof, Newline, Id, Number, String, Use, Fn, Function, Using, Returns, As, And, Let, Return, Loop, If, Else, Print,
    Arrow, Plus, Minus, Star, Slash, Percent, Assign, Eq, Ne, Lt, Le, Gt, Ge,
    AndAnd, OrOr, Bang, Inc, Dec, LParen, RParen, LBrace, RBrace, Colon, Dot,
    Semicolon, Comma
}

internal sealed class Tok
{
    public K Kind; public string Text; public int Pos;
    public Tok(K kind, string text, int pos) { Kind = kind; Text = text; Pos = pos; }
}

internal sealed class Lexer
{
    private readonly string text; private int p;
    public Lexer(string source) { text = source; }
    private char Peek(int n) { int i = p + n; return i >= text.Length ? '\0' : text[i]; }
    private char Take() { return p >= text.Length ? '\0' : text[p++]; }
    private static bool IsStart(char c) { return Char.IsLetter(c) || c == '_'; }
    private static bool IsPart(char c) { return Char.IsLetterOrDigit(c) || c == '_'; }
    public List<Tok> Scan()
    {
        List<Tok> result = new List<Tok>();
        while (true)
        {
            while (Peek(0) == ' ' || Peek(0) == '\t' || Peek(0) == '\f') Take();
            if (Peek(0) == '\r' || Peek(0) == '\n')
            {
                int nl = p; if (Take() == '\r' && Peek(0) == '\n') Take();
                result.Add(new Tok(K.Newline, "\\n", nl)); continue;
            }
            int start = p; char c = Peek(0);
            if (c == '\0') { result.Add(new Tok(K.Eof, "", p)); return result; }
            if (c == '/' && Peek(1) == '/') { while (Peek(0) != '\n' && Peek(0) != '\0') Take(); continue; }
            if (IsStart(c))
            {
                Take(); while (IsPart(Peek(0))) Take(); string word = text.Substring(start, p - start);
                K k = word == "use" ? K.Use : word == "fn" ? K.Fn : word == "function" ? K.Function : word == "using" ? K.Using : word == "returns" ? K.Returns : word == "as" ? K.As : word == "and" ? K.And : word == "let" ? K.Let : word == "return" ? K.Return : word == "loop" ? K.Loop : word == "if" ? K.If : word == "else" ? K.Else : word == "print" ? K.Print : K.Id;
                result.Add(new Tok(k, word, start)); continue;
            }
            if (Char.IsDigit(c)) { Take(); while (Char.IsDigit(Peek(0))) Take(); result.Add(new Tok(K.Number, text.Substring(start, p - start), start)); continue; }
            if (c == '"')
            {
                Take(); StringBuilder value=new StringBuilder();
                while(Peek(0)!='"' && Peek(0)!='\0')
                {
                    char ch=Take(); if(ch=='\r' || ch=='\n')throw Error("String literal cannot cross a line",start);
                    if(ch=='\\'){char escaped=Take();if(escaped=='n')value.Append('\n');else if(escaped=='r')value.Append('\r');else if(escaped=='t')value.Append('\t');else if(escaped=='"')value.Append('"');else if(escaped=='\\')value.Append('\\');else throw Error("Unsupported string escape",p-1);}else value.Append(ch);
                }
                if(Peek(0)!='"')throw Error("Unterminated string literal",start);
                Take();result.Add(new Tok(K.String,value.ToString(),start));continue;
            }
            Take();
            switch (c)
            {
                case '+': if (Peek(0) == '+') { Take(); result.Add(new Tok(K.Inc, "++", start)); } else result.Add(new Tok(K.Plus, "+", start)); break;
                case '-': if (Peek(0) == '-') { Take(); result.Add(new Tok(K.Dec, "--", start)); } else if (Peek(0) == '>') { Take(); result.Add(new Tok(K.Arrow, "->", start)); } else result.Add(new Tok(K.Minus, "-", start)); break;
                case '*': result.Add(new Tok(K.Star, "*", start)); break;
                case '/': result.Add(new Tok(K.Slash, "/", start)); break;
                case '%': result.Add(new Tok(K.Percent, "%", start)); break;
                case '(': result.Add(new Tok(K.LParen, "(", start)); break;
                case ')': result.Add(new Tok(K.RParen, ")", start)); break;
                case '{': result.Add(new Tok(K.LBrace, "{", start)); break;
                case '}': result.Add(new Tok(K.RBrace, "}", start)); break;
                case ':': result.Add(new Tok(K.Colon, ":", start)); break;
                case '.': result.Add(new Tok(K.Dot, ".", start)); break;
                case ';': result.Add(new Tok(K.Semicolon, ";", start)); break;
                case ',': result.Add(new Tok(K.Comma, ",", start)); break;
                case '!': if (Peek(0) == '=') { Take(); result.Add(new Tok(K.Ne, "!=", start)); } else result.Add(new Tok(K.Bang, "!", start)); break;
                case '=': if (Peek(0) == '=') { Take(); result.Add(new Tok(K.Eq, "==", start)); } else result.Add(new Tok(K.Assign, "=", start)); break;
                case '<': if (Peek(0) == '=') { Take(); result.Add(new Tok(K.Le, "<=", start)); } else result.Add(new Tok(K.Lt, "<", start)); break;
                case '>': if (Peek(0) == '=') { Take(); result.Add(new Tok(K.Ge, ">=", start)); } else result.Add(new Tok(K.Gt, ">", start)); break;
                case '&': if (Peek(0) == '&') { Take(); result.Add(new Tok(K.AndAnd, "&&", start)); } else throw Error("Use && for logical AND", start); break;
                case '|': if (Peek(0) == '|') { Take(); result.Add(new Tok(K.OrOr, "||", start)); } else throw Error("Use || for logical OR", start); break;
                default: throw Error("Unexpected character '" + c + "'", start);
            }
        }
    }
    private Exception Error(string message, int pos)
    {
        int line=1,column=1; for(int i=0;i<pos && i<text.Length;i++){if(text[i]=='\n'){line++;column=1;}else if(text[i]!='\r')column++;}
        return new Exception("ERA lexer error at line " + line + ", column " + column + ": " + message);
    }
}

internal sealed class ProgramNode { public List<FunctionNode> Functions = new List<FunctionNode>(); public List<TypeNode> Types = new List<TypeNode>(); public HashSet<string> Modules = new HashSet<string>(StringComparer.Ordinal); }
internal sealed class TypeField { public string Name; public string Kind; public TypeField(string n,string k){Name=n;Kind=k;} }
internal sealed class TypeNode { public string Name; public List<TypeField> Fields=new List<TypeField>(); public List<string> Parameters=new List<string>(); public Dictionary<string,string> Initializers=new Dictionary<string,string>(StringComparer.Ordinal); }
internal sealed class Parameter { public string Name; public Parameter(string n) { Name = n; } }
internal sealed class FunctionNode { public string Name; public List<Parameter> Parameters = new List<Parameter>(); public BlockStmt Body; public HashSet<string> Modules = new HashSet<string>(StringComparer.Ordinal); public HashSet<int> ListParameterIndexes = new HashSet<int>(); }
internal abstract class Expr { }
internal sealed class NumberExpr : Expr { public int Value; public NumberExpr(int v) { Value = v; } }
internal sealed class StringExpr : Expr { public string Value; public StringExpr(string v) { Value=v; } }
internal sealed class VariableExpr : Expr { public string Name; public VariableExpr(string n) { Name = n; } }
internal sealed class UnaryExpr : Expr { public K Op; public Expr Value; public UnaryExpr(K o, Expr v) { Op=o; Value=v; } }
internal sealed class BinaryExpr : Expr { public K Op; public Expr Left, Right; public BinaryExpr(K o, Expr l, Expr r) { Op=o; Left=l; Right=r; } }
internal sealed class CallExpr : Expr { public string Name; public List<Expr> Args; public CallExpr(string n, List<Expr> a) { Name=n; Args=a; } }
internal sealed class NewObjectExpr : Expr { public string TypeName; public List<Expr> Args; public NewObjectExpr(string t,List<Expr> a){TypeName=t;Args=a;} }
internal sealed class FieldExpr : Expr { public string ObjectName; public string FieldName; public FieldExpr(string o,string f){ObjectName=o;FieldName=f;} }
internal abstract class Stmt { }
internal sealed class BlockStmt : Stmt { public List<Stmt> Items = new List<Stmt>(); }
internal sealed class LetStmt : Stmt { public string Name; public Expr Value; public LetStmt(string n, Expr v) { Name=n; Value=v; } }
internal sealed class AssignStmt : Stmt { public string Name; public Expr Value; public AssignStmt(string n, Expr v) { Name=n; Value=v; } }
internal sealed class IncStmt : Stmt { public string Name; public int Delta; public IncStmt(string n, int d) { Name=n; Delta=d; } }
internal sealed class ReturnStmt : Stmt { public Expr Value; public ReturnStmt(Expr v) { Value=v; } }
internal sealed class PrintStmt : Stmt { public Expr Value; public PrintStmt(Expr v) { Value=v; } }
internal sealed class IfStmt : Stmt { public Expr Condition; public BlockStmt Yes, No; public IfStmt(Expr c, BlockStmt y, BlockStmt n) { Condition=c; Yes=y; No=n; } }
internal sealed class LoopStmt : Stmt { public Stmt Init, Update; public Expr Condition; public BlockStmt Body; public LoopStmt(Stmt i, Expr c, Stmt u, BlockStmt b) { Init=i; Condition=c; Update=u; Body=b; } }
internal sealed class ExprStmt : Stmt { public Expr Value; public ExprStmt(Expr e) { Value=e; } }

internal sealed class Parser
{
    private readonly List<Tok> ts; private readonly string source; private int p;
    public Parser(string source) { this.source=source; ts = new Lexer(source).Scan(); }
    private Tok Cur { get { return ts[p]; } }
    private Tok Peek(int n) { return ts[Math.Min(p+n, ts.Count-1)]; }
    private Tok Take() { return ts[p++]; }
    private bool Match(K k) { if (Cur.Kind != k) return false; p++; return true; }
    private Tok Need(K k, string expected) { if (Cur.Kind != k) throw Error("Expected " + expected + ", found '" + Cur.Text + "'", Cur); return Take(); }
    private Exception Error(string m, Tok t)
    {
        int line=1,column=1; for(int i=0;i<t.Pos && i<source.Length;i++){if(source[i]=='\n'){line++;column=1;}else if(source[i]!='\r')column++;}
        return new Exception("ERA parser error at line " + line + ", column " + column + ": " + m);
    }
    private void SkipLines() { while (Match(K.Newline)) { } }
    private void FinishStatement() { Match(K.Semicolon); SkipLines(); }
    public ProgramNode ParseProgram()
    {
        ProgramNode x = new ProgramNode(); SkipLines();
        while(Match(K.Use))
        {
            Tok module=Need(K.Id,"module name");
            if(module.Text!="io" && module.Text!="collections" && module.Text!="system" && module.Text!="math")throw Error("Unknown standard module '"+module.Text+"'",module);
            if(!x.Modules.Add(module.Text))throw Error("Module '"+module.Text+"' is imported more than once",module);
            FinishStatement();
        }
        while (Cur.Kind != K.Eof)
        {
            if(Cur.Kind==K.Id && Cur.Text=="type") x.Types.Add(ParseType());
            else x.Functions.Add(ParseFunction());
            SkipLines();
        }
        if (x.Functions.Select(f => f.Name).Distinct().Count() != x.Functions.Count) throw Error("Function names must be unique in this MVP", Cur);
        if (x.Types.Select(t => t.Name).Distinct().Count() != x.Types.Count) throw Error("Type names must be unique", Cur);
        foreach(FunctionNode function in x.Functions)function.Modules=new HashSet<string>(x.Modules,StringComparer.Ordinal);
        return x;
    }
    private TypeNode ParseType()
    {
        Need(K.Id,"type"); TypeNode type=new TypeNode(); type.Name=Need(K.Id,"type name").Text; Need(K.LBrace,"{"); SkipLines();
        while(Cur.Kind!=K.RBrace && Cur.Kind!=K.Eof)
        {
            if(Match(K.Let))
            {
                string name=Need(K.Id,"field name").Text; Need(K.As,"as"); Tok fieldType=Need(K.Id,"field type"); string kind=fieldType.Text;
                if(kind!="int" && kind!="string") throw Error("This AOT object slice supports int and string fields",fieldType);
                if(type.Fields.Any(f=>f.Name==name)) throw Error("Duplicate field '"+name+"'",Cur);
                type.Fields.Add(new TypeField(name,kind)); FinishStatement(); continue;
            }
            Tok constructorToken=Need(K.Id,"constructor name");
            if(constructorToken.Text!=type.Name) throw Error("Expected a field declaration or constructor named '"+type.Name+"'",constructorToken);
            Need(K.Using,"using");
            do { type.Parameters.Add(Need(K.Id,"constructor parameter").Text); } while(Match(K.And)||Match(K.Comma));
            Need(K.LBrace,"{"); SkipLines();
            while(Cur.Kind!=K.RBrace && Cur.Kind!=K.Eof)
            {
                Tok set=Need(K.Id,"set"); if(set.Text!="set") throw Error("Expected 'set field = parameter' in constructor",set);
                string field=Need(K.Id,"field name").Text; Need(K.Assign,"="); string parameter=Need(K.Id,"constructor parameter").Text;
                if(type.Initializers.ContainsKey(field)) throw Error("Field '"+field+"' is initialized more than once",Cur);
                type.Initializers[field]=parameter; FinishStatement();
            }
            Need(K.RBrace,"}"); SkipLines(); break;
        }
        Need(K.RBrace,"}");
        if(type.Fields.Count==0) throw Error("A type must declare at least one field",Cur);
        if(type.Parameters.Count!=type.Fields.Count) throw Error("The constructor must provide one parameter for each field",Cur);
        foreach(TypeField field in type.Fields) if(!type.Initializers.ContainsKey(field.Name)) throw Error("Constructor must initialize field '"+field.Name+"'",Cur);
        foreach(string parameter in type.Parameters) if(!type.Initializers.ContainsValue(parameter)) throw Error("Constructor parameter '"+parameter+"' is unused",Cur);
        return type;
    }    private FunctionNode ParseFunction()
    {
        bool readable = Match(K.Function); if (!readable) Need(K.Fn, "fn or function");
        FunctionNode f = new FunctionNode(); f.Name = Need(K.Id, "function name").Text;
        if (readable)
        {
            if (Match(K.Using))
            {
                while (Cur.Kind != K.Returns && Cur.Kind != K.Arrow && !(Cur.Kind == K.Id && (Cur.Text == "int" || Cur.Text == "int32") && Peek(1).Kind == K.LBrace))
                {
                    if (Match(K.And) || Match(K.Comma)) continue;
                    Match(K.Let);
                    string name = Need(K.Id, "parameter name").Text;
                    if (Match(K.As) || Match(K.Colon)) NeedIntType();
                    f.Parameters.Add(new Parameter(name));
                }
            }
            if (Match(K.Returns)) NeedIntType();
            else if (Match(K.Arrow)) NeedIntType();
            else if (Cur.Kind == K.Id && (Cur.Text == "int" || Cur.Text == "int32")) Take();
            else throw Error("Expected returns int", Cur);
        }
        else
        {
            Need(K.LParen, "(");
            if (Cur.Kind != K.RParen)
            {
                do
                {
                    Match(K.Let);
                    string name;
                    if (Cur.Kind == K.Id && (Cur.Text == "int" || Cur.Text == "int32") && Peek(1).Kind == K.Id) { Take(); name = Take().Text; }
                    else { name = Need(K.Id, "parameter name").Text; if (Match(K.As) || Match(K.Colon)) NeedIntType(); }
                    f.Parameters.Add(new Parameter(name));
                } while (Match(K.Comma));
            }
            Need(K.RParen, ")");
            if (Match(K.Arrow) || Match(K.Returns)) NeedIntType();
            else if (Cur.Kind == K.Id && (Cur.Text == "int" || Cur.Text == "int32")) Take();
            else throw Error("Expected -> int or returns int", Cur);
        }
        f.Body = ParseBlock();
        if (f.Parameters.Count > 4) throw Error("The Windows x64 MVP supports at most four integer parameters", Cur);
        return f;
    }
    private void NeedIntType() { Tok t=Need(K.Id,"int type"); if(t.Text!="int" && t.Text!="int32") throw Error("This AOT slice currently supports int only",t); }
    private BlockStmt ParseBlock()
    {
        Need(K.LBrace,"{"); BlockStmt b=new BlockStmt(); SkipLines();
        while(Cur.Kind!=K.RBrace && Cur.Kind!=K.Eof) { b.Items.Add(ParseStatement()); SkipLines(); }
        Need(K.RBrace,"}"); return b;
    }
    private Stmt ParseStatement()
    {
        if(Match(K.Let)) { LetStmt l=ParseLet(false); FinishStatement(); return l; }
        if(Match(K.Return)) { Expr e=ParseExpression(); FinishStatement(); return new ReturnStmt(e); }
        if(Match(K.Print))
        {
            Expr e; if(Match(K.LParen)) { e=ParseExpression(); Need(K.RParen,")"); } else e=ParseExpression();
            FinishStatement(); return new PrintStmt(e);
        }
        if(Match(K.If)) return ParseIfAfterKeyword();
        if(Match(K.Loop)) return ParseLoop();
        if(Cur.Kind==K.Id && (Peek(1).Kind==K.Assign || Peek(1).Kind==K.Inc || Peek(1).Kind==K.Dec)) { Stmt s=ParseUpdate(); FinishStatement(); return s; }
        Expr value=ParseExpression(); FinishStatement(); return new ExprStmt(value);
    }
    private LetStmt ParseLet(bool semicolon)
    {
        string name=Need(K.Id,"variable name").Text;
        if(Match(K.As) || Match(K.Colon)) NeedIntType();
        Need(K.Assign,"="); Expr v=ParseExpression(); if(semicolon) Match(K.Semicolon); return new LetStmt(name,v);
    }
    private IfStmt ParseIfAfterKeyword()
    {
        Expr c=ParseExpression(); BlockStmt yes=ParseBlock(); SkipLines(); BlockStmt no=null;
        if(Match(K.Else)) { if(Match(K.If)) { no=new BlockStmt(); no.Items.Add(ParseIfAfterKeyword()); } else no=ParseBlock(); }
        return new IfStmt(c,yes,no);
    }
    private Stmt ParseUpdate()
    {
        string name=Need(K.Id,"loop variable").Text;
        if(Match(K.Inc)) return new IncStmt(name,1);
        if(Match(K.Dec)) return new IncStmt(name,-1);
        Need(K.Assign,"=, ++, or --"); return new AssignStmt(name,ParseExpression());
    }
    private LoopStmt ParseLoop()
    {
        Stmt init=null, update=null; Expr condition;
        if(Match(K.Let)) { init=ParseLet(false); Need(K.Semicolon,"; after loop initializer"); condition=ParseExpression(); Need(K.Semicolon,"; after loop condition"); update=ParseUpdate(); return new LoopStmt(init,condition,update,ParseBlock()); }
        condition=ParseExpression(); return new LoopStmt(null,condition,null,ParseBlock());
    }
    private Expr ParseExpression() { return ParseOr(); }
    private Expr ParseOr() { Expr e=ParseAnd(); while(Match(K.OrOr)) e=new BinaryExpr(K.OrOr,e,ParseAnd()); return e; }
    private Expr ParseAnd() { Expr e=ParseEquality(); while(Match(K.AndAnd)) e=new BinaryExpr(K.AndAnd,e,ParseEquality()); return e; }
    private Expr ParseEquality() { Expr e=ParseCompare(); while(Cur.Kind==K.Eq||Cur.Kind==K.Ne){K o=Take().Kind;e=new BinaryExpr(o,e,ParseCompare());}return e; }
    private Expr ParseCompare() { Expr e=ParseAdd(); while(Cur.Kind==K.Lt||Cur.Kind==K.Le||Cur.Kind==K.Gt||Cur.Kind==K.Ge){K o=Take().Kind;e=new BinaryExpr(o,e,ParseAdd());}return e; }
    private Expr ParseAdd() { Expr e=ParseMul(); while(Cur.Kind==K.Plus||Cur.Kind==K.Minus){K o=Take().Kind;e=new BinaryExpr(o,e,ParseMul());}return e; }
    private Expr ParseMul() { Expr e=ParseUnary(); while(Cur.Kind==K.Star||Cur.Kind==K.Slash||Cur.Kind==K.Percent){K o=Take().Kind;e=new BinaryExpr(o,e,ParseUnary());}return e; }
    private Expr ParseUnary() { if(Cur.Kind==K.Minus||Cur.Kind==K.Bang){K o=Take().Kind;return new UnaryExpr(o,ParseUnary());} return ParsePrimary(); }
    private Expr ParsePrimary()
    {
        if(Cur.Kind==K.String){Tok t=Take();return new StringExpr(t.Text);}
        if(Cur.Kind==K.Number){Tok t=Take();int v;if(!Int32.TryParse(t.Text,NumberStyles.None,CultureInfo.InvariantCulture,out v))throw Error("Integer literal is outside the current AOT integer range",t);return new NumberExpr(v);}
        if(Match(K.LParen)){Expr e=ParseExpression();Need(K.RParen,")");return e;}
        if(Cur.Kind==K.Id)
        {
            string n=Take().Text;
            if(n=="new" && Cur.Kind==K.Id)
            {
                string typeName=Take().Text; Need(K.LParen,"("); List<Expr> args=new List<Expr>();
                if(Cur.Kind!=K.RParen){do{args.Add(ParseExpression());}while(Match(K.Comma));}
                Need(K.RParen,")");
                if(typeName=="list" && args.Count==0)return new CallExpr("list_new",args);
                return new NewObjectExpr(typeName,args);
            }
            if(Match(K.LParen)){List<Expr>a=new List<Expr>();if(Cur.Kind!=K.RParen){do{a.Add(ParseExpression());}while(Match(K.Comma));}Need(K.RParen,")");return new CallExpr(n,a);}
            if(Match(K.Dot)) return new FieldExpr(n,Need(K.Id,"field name").Text);
            Expr receiver=new VariableExpr(n);
            if(Cur.Kind==K.Id && (Cur.Text=="add" || Cur.Text=="get" || Cur.Text=="set" || Cur.Text=="contains" || Cur.Text=="length"))
            {
                string operation=Take().Text; List<Expr> args=new List<Expr>(); args.Add(receiver);
                if(operation=="add" || operation=="get" || operation=="contains") args.Add(ParseUnary());
                else if(operation=="set") { args.Add(ParseUnary()); Tok to=Need(K.Id,"to"); if(to.Text!="to") throw Error("Expected 'to' in list set operation",to); args.Add(ParseUnary()); }
                string function=operation=="add"?"list_add":operation=="get"?"list_get":operation=="set"?"list_set":operation=="contains"?"list_contains":"list_length";
                return new CallExpr(function,args);
            }
            return receiver;
        }
        throw Error("Expected integer expression",Cur);
    }
}

internal static class SemanticAnalyzer
{
    public static void Validate(ProgramNode program)
    {
        Dictionary<string,FunctionNode> functions=program.Functions.ToDictionary(f=>f.Name,StringComparer.Ordinal);
        foreach(FunctionNode function in program.Functions)InferListParameters(function);
        FunctionNode main;
        if(!functions.TryGetValue("main",out main)) throw new Exception("ERA semantic error: define function main that returns int.");
        if(main.Parameters.Count!=0) throw new Exception("ERA semantic error in function main: main cannot take parameters.");
        foreach(FunctionNode function in program.Functions)
        {
            HashSet<string> names=new HashSet<string>(StringComparer.Ordinal);
            foreach(Parameter parameter in function.Parameters)
                if(!names.Add(parameter.Name)) throw Error(function,"parameter '"+parameter.Name+"' is declared more than once");
            CollectNames(function.Body,names,function);
            ValidateStatement(function.Body,names,functions,function);
        }
    }
    private static void InferListParameters(FunctionNode function)
    {
        HashSet<string> listOps=new HashSet<string>(new[]{"list_add","list_get","list_set","_collections_read_i32"},StringComparer.Ordinal);
        InferListParameters(function.Body,function,listOps);
    }
    private static void InferListParameters(Stmt statement,FunctionNode function,HashSet<string> listOps)
    {
        ExprStmt expression=statement as ExprStmt;if(expression!=null){InferListParameters(expression.Value,function,listOps);return;}
        LetStmt let=statement as LetStmt;if(let!=null){InferListParameters(let.Value,function,listOps);return;}
        AssignStmt assign=statement as AssignStmt;if(assign!=null){InferListParameters(assign.Value,function,listOps);return;}
        ReturnStmt ret=statement as ReturnStmt;if(ret!=null){InferListParameters(ret.Value,function,listOps);return;}
        PrintStmt print=statement as PrintStmt;if(print!=null){InferListParameters(print.Value,function,listOps);return;}
        BlockStmt block=statement as BlockStmt;if(block!=null){foreach(Stmt item in block.Items)InferListParameters(item,function,listOps);return;}
        IfStmt conditional=statement as IfStmt;if(conditional!=null){InferListParameters(conditional.Condition,function,listOps);InferListParameters(conditional.Yes,function,listOps);if(conditional.No!=null)InferListParameters(conditional.No,function,listOps);return;}
        LoopStmt loop=statement as LoopStmt;if(loop!=null){if(loop.Init!=null)InferListParameters(loop.Init,function,listOps);InferListParameters(loop.Condition,function,listOps);InferListParameters(loop.Body,function,listOps);if(loop.Update!=null)InferListParameters(loop.Update,function,listOps);}
    }
    private static void InferListParameters(Expr expression,FunctionNode function,HashSet<string> listOps)
    {
        CallExpr call=expression as CallExpr;if(call!=null){if(listOps.Contains(call.Name) && call.Args.Count>0){VariableExpr first=call.Args[0] as VariableExpr;if(first!=null){for(int i=0;i<function.Parameters.Count;i++)if(function.Parameters[i].Name==first.Name)function.ListParameterIndexes.Add(i);}}foreach(Expr arg in call.Args)InferListParameters(arg,function,listOps);return;}
        UnaryExpr unary=expression as UnaryExpr;if(unary!=null){InferListParameters(unary.Value,function,listOps);return;}
        BinaryExpr binary=expression as BinaryExpr;if(binary!=null){InferListParameters(binary.Left,function,listOps);InferListParameters(binary.Right,function,listOps);}
    }    private static Exception Error(FunctionNode f,string message){return new Exception("ERA semantic error in function "+f.Name+": "+message);}
    private static void CollectNames(Stmt statement,HashSet<string> names,FunctionNode f)
    {
        LetStmt let=statement as LetStmt;
        if(let!=null){if(!names.Add(let.Name))throw Error(f,"name '"+let.Name+"' is declared more than once");return;}
        BlockStmt block=statement as BlockStmt;
        if(block!=null){foreach(Stmt item in block.Items)CollectNames(item,names,f);return;}
        IfStmt conditional=statement as IfStmt;
        if(conditional!=null){CollectNames(conditional.Yes,names,f);if(conditional.No!=null)CollectNames(conditional.No,names,f);return;}
        LoopStmt loop=statement as LoopStmt;
        if(loop!=null){if(loop.Init!=null)CollectNames(loop.Init,names,f);CollectNames(loop.Body,names,f);}
    }
    private static void ValidateStatement(Stmt statement,HashSet<string> names,Dictionary<string,FunctionNode> functions,FunctionNode current)
    {
        LetStmt let=statement as LetStmt;if(let!=null){ValidateExpression(let.Value,names,functions,current);if(ContainsString(let.Value))throw Error(current,"this AOT slice does not support string variables yet");return;}
        AssignStmt assign=statement as AssignStmt;if(assign!=null){RequireName(assign.Name,names,current);ValidateExpression(assign.Value,names,functions,current);if(ContainsString(assign.Value))throw Error(current,"this AOT slice does not support string variables yet");return;}
        IncStmt inc=statement as IncStmt;if(inc!=null){RequireName(inc.Name,names,current);return;}
        ReturnStmt ret=statement as ReturnStmt;if(ret!=null){ValidateExpression(ret.Value,names,functions,current);if(ContainsString(ret.Value))throw Error(current,"this AOT slice currently returns integers only");return;}
        PrintStmt print=statement as PrintStmt;if(print!=null){if(!current.Modules.Contains("io"))throw Error(current,"print requires use io");ValidateExpression(print.Value,names,functions,current);if(ContainsString(print.Value) && !(print.Value is StringExpr))throw Error(current,"print accepts an integer expression or a string literal");return;}
        ExprStmt expr=statement as ExprStmt;if(expr!=null){ValidateExpression(expr.Value,names,functions,current);return;}
        BlockStmt block=statement as BlockStmt;if(block!=null){foreach(Stmt item in block.Items)ValidateStatement(item,names,functions,current);return;}
        IfStmt conditional=statement as IfStmt;if(conditional!=null){ValidateExpression(conditional.Condition,names,functions,current);ValidateStatement(conditional.Yes,names,functions,current);if(conditional.No!=null)ValidateStatement(conditional.No,names,functions,current);return;}
        LoopStmt loop=statement as LoopStmt;if(loop!=null){if(loop.Init!=null)ValidateStatement(loop.Init,names,functions,current);ValidateExpression(loop.Condition,names,functions,current);ValidateStatement(loop.Body,names,functions,current);if(loop.Update!=null)ValidateStatement(loop.Update,names,functions,current);}
    }
    private static void ValidateExpression(Expr expression,HashSet<string> names,Dictionary<string,FunctionNode> functions,FunctionNode current)
    {
        VariableExpr variable=expression as VariableExpr;if(variable!=null){RequireName(variable.Name,names,current);return;}
        UnaryExpr unary=expression as UnaryExpr;if(unary!=null){ValidateExpression(unary.Value,names,functions,current);return;}
        BinaryExpr binary=expression as BinaryExpr;if(binary!=null){ValidateExpression(binary.Left,names,functions,current);ValidateExpression(binary.Right,names,functions,current);return;}
        CallExpr call=expression as CallExpr;
        if(call!=null)
        {
            if(call.Name=="_io_read_byte"){if(!current.Modules.Contains("io"))throw Error(current,"_io_read_byte requires use io");if(call.Args.Count!=0)throw Error(current,"_io_read_byte takes no arguments");return;}
            if(call.Name=="_io_write_byte"){if(!current.Modules.Contains("io"))throw Error(current,"_io_write_byte requires use io");if(call.Args.Count!=1)throw Error(current,"_io_write_byte expects one byte value");ValidateExpression(call.Args[0],names,functions,current);return;}
            if(call.Name=="_io_exit"){if(!current.Modules.Contains("io"))throw Error(current,"_io_exit requires use io");if(call.Args.Count!=1)throw Error(current,"_io_exit expects an exit status");ValidateExpression(call.Args[0],names,functions,current);return;}
            if(call.Name=="_system_exit"){if(!current.Modules.Contains("system"))throw Error(current,"_system_exit requires use system");if(call.Args.Count!=1)throw Error(current,"_system_exit expects an exit status");ValidateExpression(call.Args[0],names,functions,current);return;}
            if(call.Name=="_system_clock_micros"){if(!current.Modules.Contains("system"))throw Error(current,"_system_clock_micros requires use system");if(call.Args.Count!=0)throw Error(current,"_system_clock_micros takes no arguments");return;}
            if(call.Name=="_collections_read_i32"){if(!current.Modules.Contains("collections"))throw Error(current,"_collections_read_i32 requires use collections");if(call.Args.Count!=2)throw Error(current,"_collections_read_i32 expects a pointer and byte offset");foreach(Expr a in call.Args)ValidateExpression(a,names,functions,current);return;}
            if(call.Name=="list_new"){if(!current.Modules.Contains("collections"))throw Error(current,"list_new requires use collections");if(call.Args.Count!=0)throw Error(current,"list_new takes no arguments");return;}
            if(call.Name=="list_add"){if(!current.Modules.Contains("collections"))throw Error(current,"list_add requires use collections");if(call.Args.Count!=2)throw Error(current,"list_add expects a list and a value");foreach(Expr a in call.Args)ValidateExpression(a,names,functions,current);return;}
            if(call.Name=="list_get"){if(!current.Modules.Contains("collections"))throw Error(current,"list_get requires use collections");if(call.Args.Count!=2)throw Error(current,"list_get expects a list and an index");foreach(Expr a in call.Args)ValidateExpression(a,names,functions,current);return;}
            if(call.Name=="list_set"){if(!current.Modules.Contains("collections"))throw Error(current,"list_set requires use collections");if(call.Args.Count!=3)throw Error(current,"list_set expects a list, an index, and a value");foreach(Expr a in call.Args)ValidateExpression(a,names,functions,current);return;}

            FunctionNode target;if(!functions.TryGetValue(call.Name,out target))throw Error(current,"function '"+call.Name+"' is not defined");
            if(call.Args.Count!=target.Parameters.Count)throw Error(current,"function '"+call.Name+"' expects "+target.Parameters.Count+" argument(s), but received "+call.Args.Count);
            for(int i=0;i<call.Args.Count;i++){Expr argument=call.Args[i];if(target.ListParameterIndexes.Contains(i) && !(argument is VariableExpr))throw Error(current,"list parameter "+i+" of function '"+target.Name+"' must receive a list variable");if(ContainsString(argument))throw Error(current,"this AOT slice accepts integer function arguments only");ValidateExpression(argument,names,functions,current);}
        }
    }
    private static bool ContainsString(Expr expression)
    {
        if(expression is StringExpr)return true;
        UnaryExpr unary=expression as UnaryExpr;if(unary!=null)return ContainsString(unary.Value);
        BinaryExpr binary=expression as BinaryExpr;if(binary!=null)return ContainsString(binary.Left)||ContainsString(binary.Right);
        CallExpr call=expression as CallExpr;if(call!=null)return call.Args.Any(ContainsString);
        return false;
    }    private static void RequireName(string name,HashSet<string> names,FunctionNode current)
    { if(!names.Contains(name))throw Error(current,"variable '"+name+"' is not declared"); }
}
internal sealed class RelFix { public int Disp; public string Label; public RelFix(int d,string l){Disp=d;Label=l;} }
internal sealed class CodeBuf
{
    public const uint BaseRva=0x1000; public List<byte> Bytes=new List<byte>(); public Dictionary<string,int> Labels=new Dictionary<string,int>(); private List<RelFix> fixes=new List<RelFix>(); private int labelNum;
    public int Count { get { return Bytes.Count; } }
    public string NewLabel() { return "L"+(labelNum++).ToString(CultureInfo.InvariantCulture); }
    public void Mark(string l) { if(Labels.ContainsKey(l))throw new Exception("Duplicate internal label");Labels[l]=Count; }
    public void B(params byte[] b){Bytes.AddRange(b);}
    public void I32(int v){byte[] b=BitConverter.GetBytes(v);Bytes.AddRange(b);}
    public void U32(uint v){byte[] b=BitConverter.GetBytes(v);Bytes.AddRange(b);}
    public void Rel(byte[] op,string label){B(op);int at=Count;I32(0);fixes.Add(new RelFix(at,label));}
    public void CallLabel(string label){Rel(new byte[]{0xE8},label);}
    public void Jmp(string label){Rel(new byte[]{0xE9},label);}
    public void Jcc(byte code,string label){Rel(new byte[]{0x0F,code},label);}
    public void RipCall(uint targetRva){B(0xFF,0x15);int end=(int)BaseRva+Count+4;I32(unchecked((int)targetRva-end));}
    public void LeaRcx(uint targetRva){B(0x48,0x8D,0x0D);int end=(int)BaseRva+Count+4;I32(unchecked((int)targetRva-end));}
    public void LeaRdx(uint targetRva){B(0x48,0x8D,0x15);int end=(int)BaseRva+Count+4;I32(unchecked((int)targetRva-end));} public void LeaR10(uint targetRva){B(0x4C,0x8D,0x15);int end=(int)BaseRva+Count+4;I32(unchecked((int)targetRva-end));}
    public void Patch(){foreach(RelFix f in fixes){int target;if(!Labels.TryGetValue(f.Label,out target))throw new Exception("Unknown code label "+f.Label);int rel=target-(f.Disp+4);byte[] b=BitConverter.GetBytes(rel);for(int i=0;i<4;i++)Bytes[f.Disp+i]=b[i];}}
}

internal sealed class CodeGenerator
{
    private readonly ProgramNode program; private readonly ImportTable imports; private readonly CodeBuf code=new CodeBuf(); private readonly Dictionary<string,FunctionNode> functions;
    private readonly Dictionary<string,uint> functionLabels=new Dictionary<string,uint>(); private readonly Dictionary<string,TypeNode> types; private readonly List<byte> rdata=new List<byte>(new byte[]{0}); private int stackDepth; private FunctionNode current; private Dictionary<string,int> locals; private HashSet<string> listLocals; private Dictionary<string,string> objectLocalTypes; private Dictionary<string,string> listObjectTypes; private string returnLabel;
    public CodeGenerator(ProgramNode p,ImportTable it){program=p;imports=it;functions=p.Functions.ToDictionary(f=>f.Name,StringComparer.Ordinal);types=p.Types.ToDictionary(t=>t.Name,StringComparer.Ordinal);}
    public byte[] ReadOnlyData { get { return rdata.ToArray(); } }
    private uint AddString(string value,out uint length){byte[] bytes=Encoding.UTF8.GetBytes(value+"\r\n");uint rva=0x2000+(uint)rdata.Count;length=(uint)bytes.Length;rdata.AddRange(bytes);return rva;} private uint AddRawString(string value,out uint length){byte[] bytes=Encoding.UTF8.GetBytes(value);uint rva=0x2000+(uint)rdata.Count;length=(uint)bytes.Length;rdata.AddRange(bytes);return rva;}
    public byte[] Generate()
    {
        FunctionNode main;if(!functions.TryGetValue("main",out main))throw new Exception("Missing fn main() -> int.");if(main.Parameters.Count!=0)throw new Exception("fn main must not take parameters.");
        EmitEntry();
        foreach(FunctionNode f in program.Functions){functionLabels[f.Name]=CodeBuf.BaseRva+(uint)code.Count;EmitFunction(f);}
        CollectionsRuntimeEmitter collections = new CollectionsRuntimeEmitter(code, imports);
        collections.EmitListNewRuntime();collections.EmitListAddRuntime();collections.EmitListGetRuntime();collections.EmitListSetRuntime();collections.EmitReadI32Runtime();
        ObjectsRuntimeEmitter objects = new ObjectsRuntimeEmitter(code,imports); objects.EmitObjectAllocRuntime();
        IoRuntimeEmitter io = new IoRuntimeEmitter(code, imports);
        io.EmitReadByteRuntime();
        io.EmitWriteByteRuntime();
        io.EmitWriteStringRuntime();
        EmitClockRuntime();
        code.Patch();return code.Bytes.ToArray();
    }
    private void EmitClockRuntime()
    {
        string error=code.NewLabel();
        code.Mark("era_clock_microseconds");code.B(0x48,0x83,0xEC,0x38);
        code.B(0x48,0x8D,0x4C,0x24,0x20);code.RipCall(imports.Iat("KERNEL32.dll","QueryPerformanceCounter"));code.B(0x85,0xC0);code.Jcc(0x84,error);
        code.B(0x48,0x8D,0x4C,0x24,0x28);code.RipCall(imports.Iat("KERNEL32.dll","QueryPerformanceFrequency"));code.B(0x85,0xC0);code.Jcc(0x84,error);
        code.B(0x48,0x8B,0x44,0x24,0x20,0x31,0xD2,0x48,0xF7,0x74,0x24,0x28);
        code.B(0x48,0x69,0xC0,0x40,0x42,0x0F,0x00,0x48,0x89,0x44,0x24,0x30);
        code.B(0x48,0x89,0xD0,0x48,0x69,0xC0,0x40,0x42,0x0F,0x00,0x31,0xD2,0x48,0xF7,0x74,0x24,0x28);
        code.B(0x03,0x44,0x24,0x30,0x48,0x83,0xC4,0x38,0xC3);
        code.Mark(error);code.B(0xB9,0x06,0,0,0);code.RipCall(imports.Iat("KERNEL32.dll","ExitProcess"));code.B(0x0F,0x0B);
    }    private void EmitEntry()
    {
        code.B(0x48,0x83,0xE4,0xF0); // align process stack
        code.B(0x48,0x83,0xEC,0x20); // x64 shadow space
        code.CallLabel("fn_main");
        code.B(0x89,0xC1); // exit code = main result
        code.RipCall(imports.Iat("KERNEL32.dll","ExitProcess"));
        code.B(0xC3);
    }
    private void EmitFunction(FunctionNode f)
    {
        code.Mark("fn_"+f.Name);
        current=f; locals=new Dictionary<string,int>(StringComparer.Ordinal); listLocals=new HashSet<string>(StringComparer.Ordinal); objectLocalTypes=new Dictionary<string,string>(StringComparer.Ordinal); listObjectTypes=new Dictionary<string,string>(StringComparer.Ordinal); InferObjectLists(f.Body); int next=0;
        for(int i=0;i<f.Parameters.Count;i++){AddLocal(f.Parameters[i].Name,ref next);if(f.ListParameterIndexes.Contains(i))listLocals.Add(f.Parameters[i].Name);}
        Collect(f.Body,ref next); int frame=Align16(next);
        code.B(0x55,0x48,0x89,0xE5); // push rbp; mov rbp,rsp
        EmitStackAdjust(0xEC,frame);
        for(int i=0;i<f.Parameters.Count;i++) StoreArgument(i,locals[f.Parameters[i].Name]);
        returnLabel=code.NewLabel(); stackDepth=0;
        EmitBlock(f.Body); code.B(0x31,0xC0); code.Mark(returnLabel); code.B(0x48,0x89,0xEC,0x5D,0xC3);
    }
    private void AddLocal(string name,ref int next){if(locals.ContainsKey(name))throw new Exception("Duplicate variable in function "+current.Name);next+=8;locals[name]=next;}
    private void Collect(Stmt s,ref int next)
    {
        LetStmt l=s as LetStmt;if(l!=null){AddLocal(l.Name,ref next);CallExpr init=l.Value as CallExpr;if(init!=null && init.Name=="list_new" && init.Args.Count==0)listLocals.Add(l.Name);NewObjectExpr created=l.Value as NewObjectExpr;if(created!=null)objectLocalTypes[l.Name]=created.TypeName;if(init!=null && init.Name=="list_get" && init.Args.Count==2){VariableExpr list=init.Args[0] as VariableExpr;string elementType;if(list!=null && listObjectTypes.TryGetValue(list.Name,out elementType))objectLocalTypes[l.Name]=elementType;}return;}
        BlockStmt b=s as BlockStmt;if(b!=null){foreach(Stmt x in b.Items)Collect(x,ref next);return;}
        IfStmt i=s as IfStmt;if(i!=null){Collect(i.Yes,ref next);if(i.No!=null)Collect(i.No,ref next);return;}
        LoopStmt lp=s as LoopStmt;if(lp!=null){if(lp.Init!=null)Collect(lp.Init,ref next);Collect(lp.Body,ref next);}
    }
    private void InferObjectLists(Stmt statement)
    {
        ExprStmt expression=statement as ExprStmt;if(expression!=null){InferObjectLists(expression.Value);return;}
        LetStmt let=statement as LetStmt;if(let!=null){NewObjectExpr created=let.Value as NewObjectExpr;if(created!=null)objectLocalTypes[let.Name]=created.TypeName;CallExpr get=let.Value as CallExpr;if(get!=null && get.Name=="list_get" && get.Args.Count==2){VariableExpr list=get.Args[0] as VariableExpr;string elementType;if(list!=null && listObjectTypes.TryGetValue(list.Name,out elementType))objectLocalTypes[let.Name]=elementType;}InferObjectLists(let.Value);return;}
        BlockStmt block=statement as BlockStmt;if(block!=null){foreach(Stmt item in block.Items)InferObjectLists(item);return;}
        IfStmt conditional=statement as IfStmt;if(conditional!=null){InferObjectLists(conditional.Condition);InferObjectLists(conditional.Yes);if(conditional.No!=null)InferObjectLists(conditional.No);return;}
        LoopStmt loop=statement as LoopStmt;if(loop!=null){if(loop.Init!=null)InferObjectLists(loop.Init);InferObjectLists(loop.Condition);InferObjectLists(loop.Body);if(loop.Update!=null)InferObjectLists(loop.Update);return;}
        ReturnStmt ret=statement as ReturnStmt;if(ret!=null){InferObjectLists(ret.Value);return;}
        PrintStmt print=statement as PrintStmt;if(print!=null)InferObjectLists(print.Value);
    }
    private void InferObjectLists(Expr expression)
    {
        CallExpr call=expression as CallExpr;if(call!=null){if(call.Name=="list_add" && call.Args.Count==2){VariableExpr list=call.Args[0] as VariableExpr;NewObjectExpr item=call.Args[1] as NewObjectExpr;VariableExpr itemVariable=call.Args[1] as VariableExpr;string itemType=null;if(item!=null)itemType=item.TypeName;else if(itemVariable!=null)objectLocalTypes.TryGetValue(itemVariable.Name,out itemType);if(list!=null && itemType!=null)listObjectTypes[list.Name]=itemType;}foreach(Expr arg in call.Args)InferObjectLists(arg);return;}
        NewObjectExpr created=expression as NewObjectExpr;if(created!=null){foreach(Expr arg in created.Args)InferObjectLists(arg);return;}
        UnaryExpr unary=expression as UnaryExpr;if(unary!=null){InferObjectLists(unary.Value);return;}
        BinaryExpr binary=expression as BinaryExpr;if(binary!=null){InferObjectLists(binary.Left);InferObjectLists(binary.Right);}
    }    private static int Align16(int n){return (n+15)&~15;}
    private void EmitStackAdjust(byte op,int amount){if(amount==0)return;if(amount<=127){code.B(0x48,0x83,op,(byte)amount);}else{code.B(0x48,0x81,op);code.I32(amount);}}
    private void StoreArgument(int index,int offset)
    {
        byte d=unchecked((byte)(-offset));bool pointer=current.ListParameterIndexes.Contains(index);
        if(pointer){if(index==0)code.B(0x48,0x89,0x4D,d);else if(index==1)code.B(0x48,0x89,0x55,d);else if(index==2)code.B(0x4C,0x89,0x45,d);else if(index==3)code.B(0x4C,0x89,0x4D,d);}
        else{if(index==0)code.B(0x89,0x4D,d);else if(index==1)code.B(0x89,0x55,d);else if(index==2)code.B(0x44,0x89,0x45,d);else if(index==3)code.B(0x44,0x89,0x4D,d);}
    }    private int Offset(string name){int x;if(!locals.TryGetValue(name,out x))throw new Exception("Unknown variable '"+name+"' in function "+current.Name);if(x>127)throw new Exception("MVP supports at most 31 local int variables per function");return x;}
    private void EmitLoad(string name){code.B(0x8B,0x45,unchecked((byte)(-Offset(name))));}
    private void EmitStore(string name){code.B(0x48,0x89,0x45,unchecked((byte)(-Offset(name))));} private void EmitLoadPointer(string name){code.B(0x48,0x8B,0x45,unchecked((byte)(-Offset(name))));} private void EmitCollectionArgument(Expr expression){VariableExpr v=expression as VariableExpr;if(v==null || !listLocals.Contains(v.Name))throw new Exception("Collection operations require a local list created by list_new()");EmitLoadPointer(v.Name);}
    private void EmitPush(){code.B(0x50);stackDepth+=8;}
    private void EmitPop(){code.B(0x58);stackDepth-=8;}
    private int CallPadding(){return 32+((16-(stackDepth%16))%16);}
    private void EmitCallFrameStart(int n){EmitStackAdjust(0xEC,n);}
    private void EmitCallFrameEnd(int n){EmitStackAdjust(0xC4,n);}
    private void EmitBlock(BlockStmt b){foreach(Stmt s in b.Items)EmitStmt(s);}
    private void EmitStmt(Stmt s)
    {
        LetStmt l=s as LetStmt;if(l!=null){EmitExpr(l.Value);EmitStore(l.Name);return;}
        AssignStmt a=s as AssignStmt;if(a!=null){if(listLocals.Contains(a.Name))throw new Exception("List variables cannot be reassigned in this MVP");EmitExpr(a.Value);EmitStore(a.Name);return;}
        IncStmt inc=s as IncStmt;if(inc!=null){EmitLoad(inc.Name);code.B(0x83,inc.Delta>0?(byte)0xC0:(byte)0xE8,0x01);EmitStore(inc.Name);return;}
        ReturnStmt r=s as ReturnStmt;if(r!=null){EmitExpr(r.Value);code.Jmp(returnLabel);return;}
        PrintStmt pr=s as PrintStmt;
        if(pr!=null)
        {
            StringExpr literal=pr.Value as StringExpr;
            if(literal!=null){uint length;uint address=AddString(literal.Value,out length);new IoRuntimeEmitter(code, imports).EmitWriteString(address,length);return;}
            FieldExpr stringField=pr.Value as FieldExpr;
            if(stringField!=null && GetField(stringField).Kind=="string")
            {
                int offset=GetFieldOffset(stringField); EmitLoadPointer(stringField.ObjectName);
                code.B(0x48,0x8B,0x88);code.I32(offset);code.B(0x8B,0x90);code.I32(offset+8);
                int pad=CallPadding();EmitCallFrameStart(pad);code.CallLabel("era_write_string");EmitCallFrameEnd(pad);
                EmitCall(new CallExpr("write_newline",new List<Expr>()));return;
            }
            EmitCall(new CallExpr("write_integer",new List<Expr>{pr.Value}));EmitCall(new CallExpr("write_newline",new List<Expr>()));return;
        }        IfStmt iff=s as IfStmt;if(iff!=null){string no=code.NewLabel(),end=code.NewLabel();EmitExpr(iff.Condition);code.B(0x85,0xC0);code.Jcc(0x84,no);EmitBlock(iff.Yes);if(iff.No!=null){code.Jmp(end);code.Mark(no);EmitBlock(iff.No);code.Mark(end);}else code.Mark(no);return;}
        LoopStmt lp=s as LoopStmt;if(lp!=null){if(lp.Init!=null)EmitStmt(lp.Init);string start=code.NewLabel(),end=code.NewLabel();code.Mark(start);EmitExpr(lp.Condition);code.B(0x85,0xC0);code.Jcc(0x84,end);EmitBlock(lp.Body);if(lp.Update!=null)EmitStmt(lp.Update);code.Jmp(start);code.Mark(end);return;}
        ExprStmt es=s as ExprStmt;if(es!=null){EmitExpr(es.Value);return;}
        BlockStmt block=s as BlockStmt;if(block!=null){EmitBlock(block);return;}
        throw new Exception("Unsupported statement in AOT MVP");
    }
    private void EmitExpr(Expr e)
    {
        NumberExpr n=e as NumberExpr;if(n!=null){code.B(0xB8);code.I32(n.Value);return;}
        VariableExpr v=e as VariableExpr;if(v!=null){if(listLocals.Contains(v.Name))throw new Exception("A list value can only be used with list operations");if(objectLocalTypes.ContainsKey(v.Name))EmitLoadPointer(v.Name);else EmitLoad(v.Name);return;}
        NewObjectExpr created=e as NewObjectExpr;if(created!=null){EmitNewObject(created);return;}
        FieldExpr field=e as FieldExpr;if(field!=null){TypeField f=GetField(field);if(f.Kind!="int")throw new Exception("String fields can only be printed in this AOT slice");EmitLoadPointer(field.ObjectName);code.B(0x8B,0x80);code.I32(GetFieldOffset(field));return;}        UnaryExpr u=e as UnaryExpr;if(u!=null){EmitExpr(u.Value);if(u.Op==K.Minus)code.B(0xF7,0xD8);else{code.B(0x85,0xC0,0x0F,0x94,0xC0,0x0F,0xB6,0xC0);}return;}
        BinaryExpr b=e as BinaryExpr;if(b!=null){EmitBinary(b);return;}
        CallExpr c=e as CallExpr;if(c!=null){EmitCall(c);return;}
        throw new Exception("Unsupported expression");
    }
    private TypeField GetField(FieldExpr expression)
    {
        string typeName;if(!objectLocalTypes.TryGetValue(expression.ObjectName,out typeName))throw new Exception("Field access requires a local object variable");
        TypeNode type;if(!types.TryGetValue(typeName,out type))throw new Exception("Unknown object type "+typeName);
        TypeField field=type.Fields.FirstOrDefault(f=>f.Name==expression.FieldName);if(field==null)throw new Exception("Type "+typeName+" has no field "+expression.FieldName);return field;
    }
    private int GetFieldOffset(FieldExpr expression){string typeName=objectLocalTypes[expression.ObjectName];TypeNode type=types[typeName];for(int i=0;i<type.Fields.Count;i++)if(type.Fields[i].Name==expression.FieldName)return i*16;throw new Exception("Unknown object field "+expression.FieldName);}
    private void EmitNewObject(NewObjectExpr expression)
    {
        TypeNode type;if(!types.TryGetValue(expression.TypeName,out type))throw new Exception("Unknown ERA type '"+expression.TypeName+"'");
        if(expression.Args.Count!=type.Parameters.Count)throw new Exception("Constructor for "+type.Name+" expects "+type.Parameters.Count+" arguments");
        int pad=CallPadding();EmitCallFrameStart(pad);code.B(0xB9);code.I32(type.Fields.Count*16);code.CallLabel("era_object_alloc");EmitCallFrameEnd(pad);EmitPush();
        for(int i=0;i<type.Fields.Count;i++)
        {
            TypeField field=type.Fields[i];string parameter=type.Initializers[field.Name];int argIndex=type.Parameters.IndexOf(parameter);Expr value=expression.Args[argIndex];int offset=i*16;
            if(field.Kind=="int")
            {
                if(value is StringExpr || value is NewObjectExpr)throw new Exception("Field "+field.Name+" expects an int constructor value");
                EmitExpr(value);code.B(0x41,0x89,0xC2,0x4C,0x8B,0x1C,0x24,0x45,0x89,0x93);code.I32(offset);
            }
            else
            {
                StringExpr text=value as StringExpr;if(text==null)throw new Exception("Field "+field.Name+" currently requires a string literal");
                uint length;uint address=AddRawString(text.Value,out length);code.LeaR10(address);code.B(0x4C,0x8B,0x1C,0x24,0x4D,0x89,0x93);code.I32(offset);code.B(0x41,0xC7,0x83);code.I32(offset+8);code.I32((int)length);
            }
        }
        EmitPop();
    }    private void EmitBinary(BinaryExpr b)
    {
        if(b.Op==K.AndAnd||b.Op==K.OrOr){EmitLogical(b);return;}
        // Use a right-hand integer local directly as a memory operand to avoid stack traffic.
        VariableExpr rightVariable=b.Right as VariableExpr;
        if(rightVariable!=null&&!listLocals.Contains(rightVariable.Name)&&!objectLocalTypes.ContainsKey(rightVariable.Name))
        {
            EmitExpr(b.Left);byte displacement=unchecked((byte)(-Offset(rightVariable.Name)));
            switch(b.Op)
            {
                case K.Plus:code.B(0x03,0x45,displacement);return;
                case K.Minus:code.B(0x2B,0x45,displacement);return;
                case K.Star:code.B(0x0F,0xAF,0x45,displacement);return;
                case K.Eq:case K.Ne:case K.Lt:case K.Le:case K.Gt:case K.Ge:
                    code.B(0x3B,0x45,displacement);byte cc=b.Op==K.Eq?(byte)0x94:b.Op==K.Ne?(byte)0x95:b.Op==K.Lt?(byte)0x9C:b.Op==K.Le?(byte)0x9E:b.Op==K.Gt?(byte)0x9F:(byte)0x9D;code.B(0x0F,cc,0xC0,0x0F,0xB6,0xC0);return;
            }
        }
        EmitExpr(b.Left);EmitPush();EmitExpr(b.Right);code.B(0x89,0xC1);EmitPop();
        switch(b.Op)
        {
            case K.Plus:code.B(0x01,0xC8);break;
            case K.Minus:code.B(0x29,0xC8);break;
            case K.Star:code.B(0x0F,0xAF,0xC1);break;
            case K.Slash:code.B(0x99,0xF7,0xF9);break;
            case K.Percent:code.B(0x99,0xF7,0xF9,0x89,0xD0);break;
            default:
                code.B(0x39,0xC8);byte cc=b.Op==K.Eq?(byte)0x94:b.Op==K.Ne?(byte)0x95:b.Op==K.Lt?(byte)0x9C:b.Op==K.Le?(byte)0x9E:b.Op==K.Gt?(byte)0x9F:(byte)0x9D;
                code.B(0x0F,cc,0xC0,0x0F,0xB6,0xC0);break;
        }
    }
    private void EmitLogical(BinaryExpr b)
    {
        string decisive=code.NewLabel(),end=code.NewLabel();EmitExpr(b.Left);code.B(0x85,0xC0);
        if(b.Op==K.AndAnd)code.Jcc(0x84,decisive);else code.Jcc(0x85,decisive);
        EmitExpr(b.Right);code.B(0x85,0xC0);if(b.Op==K.AndAnd)code.Jcc(0x84,decisive);else code.Jcc(0x85,decisive);
        code.B(0xB8);code.I32(b.Op==K.AndAnd?1:0);code.Jmp(end);code.Mark(decisive);code.B(0xB8);code.I32(b.Op==K.AndAnd?0:1);code.Mark(end);
    }
    private void EmitCall(CallExpr c)
    {
        int pad;
        if(c.Name=="_io_read_byte"){if(c.Args.Count!=0)throw new Exception("_io_read_byte takes no arguments");pad=CallPadding();EmitCallFrameStart(pad);code.CallLabel("era_read_byte");EmitCallFrameEnd(pad);return;}
        if(c.Name=="_io_write_byte"){if(c.Args.Count!=1)throw new Exception("_io_write_byte expects one byte value");EmitExpr(c.Args[0]);code.B(0x89,0xC1);pad=CallPadding();EmitCallFrameStart(pad);code.CallLabel("era_write_byte");EmitCallFrameEnd(pad);return;}
        if(c.Name=="_io_exit"){if(c.Args.Count!=1)throw new Exception("_io_exit expects an exit status");EmitExpr(c.Args[0]);code.B(0x89,0xC1);code.RipCall(imports.Iat("KERNEL32.dll","ExitProcess"));code.B(0x0F,0x0B);return;}
        if(c.Name=="_system_exit"){if(c.Args.Count!=1)throw new Exception("_system_exit expects an exit status");EmitExpr(c.Args[0]);code.B(0x89,0xC1);code.RipCall(imports.Iat("KERNEL32.dll","ExitProcess"));code.B(0x0F,0x0B);return;}
        if(c.Name=="_system_clock_micros"){if(c.Args.Count!=0)throw new Exception("_system_clock_micros takes no arguments");int clockPad=CallPadding();EmitCallFrameStart(clockPad);code.CallLabel("era_clock_microseconds");EmitCallFrameEnd(clockPad);return;}
        if(c.Name=="list_new"){if(c.Args.Count!=0)throw new Exception("list_new takes no arguments");pad=CallPadding();EmitCallFrameStart(pad);code.CallLabel("era_list_new");EmitCallFrameEnd(pad);return;}
        if(c.Name=="_collections_read_i32"){if(c.Args.Count!=2)throw new Exception("_collections_read_i32 expects a pointer and byte offset");EmitCollectionArgument(c.Args[0]);EmitPush();EmitExpr(c.Args[1]);code.B(0x89,0xC2);EmitPop();code.B(0x48,0x89,0xC1);pad=CallPadding();EmitCallFrameStart(pad);code.CallLabel("era_memory_read_i32");EmitCallFrameEnd(pad);return;}        if(c.Name=="list_add" || c.Name=="list_get")
        {
            if(c.Args.Count!=2)throw new Exception(c.Name+" expects a list and an integer");EmitCollectionArgument(c.Args[0]);EmitPush();EmitExpr(c.Args[1]);code.B(0x48,0x89,0xC2);EmitPop();code.B(0x48,0x89,0xC1);pad=CallPadding();EmitCallFrameStart(pad);code.CallLabel(c.Name=="list_add"?"era_list_add":"era_list_get");EmitCallFrameEnd(pad);return;
        }
        if(c.Name=="list_set")
        {
            if(c.Args.Count!=3)throw new Exception("list_set expects a list, an index, and a value");EmitCollectionArgument(c.Args[0]);EmitPush();EmitExpr(c.Args[1]);EmitPush();EmitExpr(c.Args[2]);code.B(0x49,0x89,0xC0);EmitPop();code.B(0x89,0xC2);EmitPop();code.B(0x48,0x89,0xC1);pad=CallPadding();EmitCallFrameStart(pad);code.CallLabel("era_list_set");EmitCallFrameEnd(pad);return;
        }
        FunctionNode f;if(!functions.TryGetValue(c.Name,out f))throw new Exception("Unknown function '"+c.Name+"'");if(c.Args.Count!=f.Parameters.Count)throw new Exception("Function '"+c.Name+"' expects "+f.Parameters.Count+" arguments");if(c.Args.Count>4)throw new Exception("MVP supports at most four arguments");
        for(int i=0;i<c.Args.Count;i++){Expr arg=c.Args[i];VariableExpr variable=arg as VariableExpr;bool isList=variable!=null && listLocals.Contains(variable.Name);bool wantsList=f.ListParameterIndexes.Contains(i);if(isList!=wantsList)throw new Exception(wantsList?"List parameter requires a list variable":"Lists cannot be passed to integer parameters");if(isList)EmitLoadPointer(variable.Name);else EmitExpr(arg);EmitPush();}
        for(int i=c.Args.Count-1;i>=0;i--){EmitPop();bool pointer=f.ListParameterIndexes.Contains(i);if(pointer){if(i==0)code.B(0x48,0x89,0xC1);else if(i==1)code.B(0x48,0x89,0xC2);else if(i==2)code.B(0x49,0x89,0xC0);else code.B(0x49,0x89,0xC1);}else{if(i==0)code.B(0x89,0xC1);else if(i==1)code.B(0x89,0xC2);else if(i==2)code.B(0x41,0x89,0xC0);else code.B(0x41,0x89,0xC1);}}
        pad=CallPadding();EmitCallFrameStart(pad);code.CallLabel("fn_"+c.Name);EmitCallFrameEnd(pad);
    }
}

internal sealed class ImportDll { public string Name; public string[] Functions; public ImportDll(string n,params string[] f){Name=n;Functions=f;} }
internal sealed class ImportTable
{
    public const uint Rva=0x3000; public byte[] Data; public uint DirectorySize; public uint IatRva; public uint IatSize; private Dictionary<string,uint> iats=new Dictionary<string,uint>(StringComparer.OrdinalIgnoreCase);
    private static int Align(int n,int a){return (n+a-1)&~(a-1);}
    private static void P16(byte[] b,int p,ushort v){byte[] x=BitConverter.GetBytes(v);Buffer.BlockCopy(x,0,b,p,2);}
    private static void P32(byte[] b,int p,uint v){byte[] x=BitConverter.GetBytes(v);Buffer.BlockCopy(x,0,b,p,4);}
    private static void P64(byte[] b,int p,ulong v){byte[] x=BitConverter.GetBytes(v);Buffer.BlockCopy(x,0,b,p,8);}
    public ImportTable()
    {
        ImportDll[] dlls={new ImportDll("KERNEL32.dll","ExitProcess","GetStdHandle","WriteFile","ReadFile","GetProcessHeap","HeapAlloc","HeapReAlloc","QueryPerformanceCounter","QueryPerformanceFrequency")};int cursor=(dlls.Length+1)*20;
        int[] ilt=new int[dlls.Length],iat=new int[dlls.Length],dllName=new int[dlls.Length]; int[][] names=new int[dlls.Length][];
        for(int d=0;d<dlls.Length;d++){cursor=Align(cursor,8);ilt[d]=cursor;cursor+=(dlls[d].Functions.Length+1)*8;}
        for(int d=0;d<dlls.Length;d++){cursor=Align(cursor,8);iat[d]=cursor;cursor+=(dlls[d].Functions.Length+1)*8;}
        for(int d=0;d<dlls.Length;d++){names[d]=new int[dlls[d].Functions.Length];for(int j=0;j<names[d].Length;j++){cursor=Align(cursor,2);names[d][j]=cursor;cursor+=2+Encoding.ASCII.GetByteCount(dlls[d].Functions[j])+1;}}
        for(int d=0;d<dlls.Length;d++){dllName[d]=cursor;cursor+=Encoding.ASCII.GetByteCount(dlls[d].Name)+1;}
        Data=new byte[Align(cursor,16)];DirectorySize=(uint)((dlls.Length+1)*20);IatRva=Rva+(uint)iat[0];IatSize=(uint)((dlls.Sum(x=>x.Functions.Length+1))*8);
        for(int d=0;d<dlls.Length;d++)
        {
            int desc=d*20;P32(Data,desc,Rva+(uint)ilt[d]);P32(Data,desc+12,Rva+(uint)dllName[d]);P32(Data,desc+16,Rva+(uint)iat[d]);
            byte[] dn=Encoding.ASCII.GetBytes(dlls[d].Name);Buffer.BlockCopy(dn,0,Data,dllName[d],dn.Length);
            for(int j=0;j<dlls[d].Functions.Length;j++)
            {
                uint hn=Rva+(uint)names[d][j];P64(Data,ilt[d]+j*8,hn);P64(Data,iat[d]+j*8,hn);P16(Data,names[d][j],0);
                byte[] fn=Encoding.ASCII.GetBytes(dlls[d].Functions[j]);Buffer.BlockCopy(fn,0,Data,names[d][j]+2,fn.Length);iats[dlls[d].Name+"!"+dlls[d].Functions[j]]=Rva+(uint)iat[d]+(uint)(j*8);
            }
        }
    }
    public uint Iat(string dll,string function){uint x;if(!iats.TryGetValue(dll+"!"+function,out x))throw new Exception("Missing import "+dll+"!"+function);return x;}
}

internal static class PeWriter
{
    private const int FileAlign=0x200,SectionAlign=0x1000,Headers=0x200;
    private static int Align(int n,int a){return (n+a-1)&~(a-1);}
    private static void P16(byte[] b,int p,ushort v){Buffer.BlockCopy(BitConverter.GetBytes(v),0,b,p,2);}
    private static void P32(byte[] b,int p,uint v){Buffer.BlockCopy(BitConverter.GetBytes(v),0,b,p,4);}
    private static void P64(byte[] b,int p,ulong v){Buffer.BlockCopy(BitConverter.GetBytes(v),0,b,p,8);}
    private static void Name(byte[] b,int p,string s){byte[] x=Encoding.ASCII.GetBytes(s);Buffer.BlockCopy(x,0,b,p,Math.Min(8,x.Length));}
    public static byte[] Build(byte[] text,byte[] rdata,ImportTable imports)
    {
        int tr=Align(text.Length,FileAlign),rr=Align(rdata.Length,FileAlign),ir=Align(imports.Data.Length,FileAlign);int rpText=Headers,rpRdata=rpText+tr,rpIdata=rpRdata+rr;
        byte[] file=new byte[rpIdata+ir];P16(file,0,0x5A4D);P32(file,0x3C,0x80);int pe=0x80;P32(file,pe,0x00004550);int coff=pe+4;P16(file,coff,0x8664);P16(file,coff+2,3);P16(file,coff+16,240);P16(file,coff+18,0x0022);
        int opt=coff+20;P16(file,opt,0x20B);file[opt+2]=8;P32(file,opt+4,(uint)tr);P32(file,opt+8,(uint)(rr+ir));P32(file,opt+16,0x1000);P32(file,opt+20,0x1000);P64(file,opt+24,0x140000000);P32(file,opt+32,SectionAlign);P32(file,opt+36,FileAlign);P16(file,opt+40,6);P16(file,opt+48,6);P32(file,opt+56,0x4000);P32(file,opt+60,Headers);P16(file,opt+68,3);P16(file,opt+70,0x0100);P64(file,opt+72,0x100000);P64(file,opt+80,0x1000);P64(file,opt+88,0x100000);P64(file,opt+96,0x1000);P32(file,opt+108,16);P32(file,opt+120,ImportTable.Rva);P32(file,opt+124,imports.DirectorySize);P32(file,opt+208,imports.IatRva);P32(file,opt+212,imports.IatSize);
        int sh=opt+240;WriteSection(file,sh,".text",(uint)text.Length,0x1000,(uint)tr,(uint)rpText,0x60000020);WriteSection(file,sh+40,".rdata",(uint)rdata.Length,0x2000,(uint)rr,(uint)rpRdata,0x40000040);WriteSection(file,sh+80,".idata",(uint)imports.Data.Length,0x3000,(uint)ir,(uint)rpIdata,0xC0000040);
        Buffer.BlockCopy(text,0,file,rpText,text.Length);Buffer.BlockCopy(rdata,0,file,rpRdata,rdata.Length);Buffer.BlockCopy(imports.Data,0,file,rpIdata,imports.Data.Length);return file;
    }
    private static void WriteSection(byte[] b,int p,string name,uint vs,uint va,uint raw,uint rawPtr,uint flags){Name(b,p,name);P32(b,p+8,vs);P32(b,p+12,va);P32(b,p+16,raw);P32(b,p+20,rawPtr);P32(b,p+36,flags);}
}
