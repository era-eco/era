using System;
using System.Collections.Generic;
using System.Linq;

namespace Era.Stage0
{
    public struct EraType
    {
        public const int VoidId = 0;
        public const int IntId = 1;
        public const int StringId = 2;
        public const int BoolId = 3;
        public const int ListId = 4;
        public const int AnyId = 5;

        public int Id;
        public int ElemId; // For List<T>

        public EraType(int id, int elemId)
        {
            Id = id;
            ElemId = elemId;
        }

        public static EraType Void { get { return new EraType(VoidId, 0); } }
        public static EraType Int { get { return new EraType(IntId, 0); } }
        public static EraType String { get { return new EraType(StringId, 0); } }
        public static EraType Bool { get { return new EraType(BoolId, 0); } }
        public static EraType Any { get { return new EraType(AnyId, 0); } }
        public static EraType ListOf(int elemId) { return new EraType(ListId, elemId); }

        public bool IsObject { get { return Id >= 100; } }

        public bool IsCompatibleWith(EraType other)
        {
            if (Id == AnyId || other.Id == AnyId) return true;
            if (Id != other.Id) return false;
            if (Id == ListId && ElemId != 0 && other.ElemId != 0)
            {
                return ElemId == other.ElemId;
            }
            return true;
        }

        public string KeyPart()
        {
            return Id == ListId ? ("4_" + ElemId) : Id.ToString();
        }
    }

    internal sealed class FieldSymbol
    {
        public string Name;
        public EraType Type;
        public int ByteOffset;
    }

    internal sealed class TypeSymbol
    {
        public int TypeId;
        public TypeAst Ast;
        public List<FieldSymbol> Fields = new List<FieldSymbol>();
        public Dictionary<string, FieldSymbol> FieldMap = new Dictionary<string, FieldSymbol>(StringComparer.Ordinal);
        public Dictionary<string, List<FunctionAst>> MethodGroups = new Dictionary<string, List<FunctionAst>>(StringComparer.Ordinal);
        public int DefaultCtorFuncId = -1;
    }

    internal sealed class CompiledFunc
    {
        public string SpecKey;
        public int FuncId;
        public EraType ReturnType;
        public bool ReturnKnown;
        public ErnFunc ErnFunc;
    }

    internal sealed class LocalVar
    {
        public int Slot;
        public EraType Type;
    }

    internal sealed class LowerContext
    {
        public FunctionAst Ast;
        public TypeSymbol Owner;
        public CompiledFunc Target;
        public Dictionary<string, LocalVar> Locals = new Dictionary<string, LocalVar>(StringComparer.Ordinal);
        public Stack<int> BreakLabels = new Stack<int>();
        public Stack<int> ContinueLabels = new Stack<int>();
        public int NextLabel = 1;
        public int NextSlot = 0;

        public int AllocSlot() { return NextSlot++; }
        public int NewLabel() { return NextLabel++; }
    }

    public sealed class TypeInferrerCompiler
    {
        private readonly ProjectAst _project;
        private readonly ErnModule _ern = new ErnModule();
        private readonly Dictionary<string, TypeSymbol> _typesByName = new Dictionary<string, TypeSymbol>(StringComparer.Ordinal);
        private readonly Dictionary<int, TypeSymbol> _typesById = new Dictionary<int, TypeSymbol>();
        private readonly Dictionary<string, List<FunctionAst>> _topFuncs = new Dictionary<string, List<FunctionAst>>(StringComparer.Ordinal);
        private readonly Dictionary<string, CompiledFunc> _compiledSpecs = new Dictionary<string, CompiledFunc>(StringComparer.Ordinal);
        private readonly HashSet<string> _compilingActive = new HashSet<string>(StringComparer.Ordinal);
        private int _nextTypeId = 100;

        public TypeInferrerCompiler(ProjectAst project)
        {
            _project = project;
        }

        public ErnModule Compile()
        {
            RegisterSymbols();
            BuildTypeMetadataShells();
            CompileServiceAndExplicitMembers();
            CompileEntry();
            FinalizeTypeMetadata();
            return _ern;
        }

        private void RegisterSymbols()
        {
            for (int f = 0; f < _project.Files.Count; f++)
            {
                FileAst file = _project.Files[f];
                for (int t = 0; t < file.Types.Count; t++)
                {
                    TypeAst ta = file.Types[t];
                    if (_typesByName.ContainsKey(ta.Name) || IsBuiltinTypeName(ta.Name))
                    {
                        throw new CompilerException("Duplicate type name '" + ta.Name + "'", ta.Loc);
                    }
                    TypeSymbol sym = new TypeSymbol { TypeId = _nextTypeId++, Ast = ta };
                    _typesByName[ta.Name] = sym;
                    _typesById[sym.TypeId] = sym;
                }
                for (int fn = 0; fn < file.Functions.Count; fn++)
                {
                    FunctionAst fa = file.Functions[fn];
                    List<FunctionAst> grp;
                    if (!_topFuncs.TryGetValue(fa.Name, out grp))
                    {
                        grp = new List<FunctionAst>();
                        _topFuncs[fa.Name] = grp;
                    }
                    grp.Add(fa);
                }
            }

            foreach (TypeSymbol sym in _typesById.Values)
            {
                for (int i = 0; i < sym.Ast.Fields.Count; i++)
                {
                    FieldAst fa = sym.Ast.Fields[i];
                    if (sym.FieldMap.ContainsKey(fa.Name))
                    {
                        throw new CompilerException("Duplicate field '" + fa.Name + "' in type '" + sym.Ast.Name + "'", fa.Loc);
                    }
                    EraType ft = ResolveTypeRef(fa.FieldType);
                    if (ft.Id == EraType.VoidId)
                    {
                        throw new CompilerException("Field '" + fa.Name + "' cannot have type 'void'", fa.Loc);
                    }
                    FieldSymbol fs = new FieldSymbol { Name = fa.Name, Type = ft, ByteOffset = 8 + i * 8 };
                    sym.Fields.Add(fs);
                    sym.FieldMap[fs.Name] = fs;
                }

                for (int m = 0; m < sym.Ast.Methods.Count; m++)
                {
                    FunctionAst ma = sym.Ast.Methods[m];
                    List<FunctionAst> grp;
                    if (!sym.MethodGroups.TryGetValue(ma.Name, out grp))
                    {
                        grp = new List<FunctionAst>();
                        sym.MethodGroups[ma.Name] = grp;
                    }
                    grp.Add(ma);
                }
            }
        }

        private static bool IsBuiltinTypeName(string name)
        {
            return name == "int" || name == "String" || name == "bool" || name == "List" || name == "void";
        }

        private EraType ResolveTypeRef(TypeRefAst tr)
        {
            if (tr == null) return EraType.Void;
            if (tr.Name == "void") return EraType.Void;
            if (tr.Name == "int") return EraType.Int;
            if (tr.Name == "String") return EraType.String;
            if (tr.Name == "bool") return EraType.Bool;
            if (tr.Name == "List")
            {
                int elem = tr.ElementType != null ? ResolveTypeRef(tr.ElementType).Id : 0;
                return EraType.ListOf(elem);
            }
            if (tr.Name == "string")
            {
                throw new CompilerException("Unknown type 'string'; use capitalized 'String'", tr.Loc);
            }
            TypeSymbol sym;
            if (_typesByName.TryGetValue(tr.Name, out sym))
            {
                return new EraType(sym.TypeId, 0);
            }
            throw new CompilerException("Unknown type '" + tr.Name + "'", tr.Loc);
        }

        private string TypeNameOf(EraType t)
        {
            if (t.Id == EraType.VoidId) return "void";
            if (t.Id == EraType.IntId) return "int";
            if (t.Id == EraType.StringId) return "String";
            if (t.Id == EraType.BoolId) return "bool";
            if (t.Id == EraType.ListId) return t.ElemId != 0 ? ("List<" + TypeNameOf(new EraType(t.ElemId, 0)) + ">") : "List";
            if (t.Id == EraType.AnyId) return "any";
            TypeSymbol sym;
            if (_typesById.TryGetValue(t.Id, out sym)) return sym.Ast.Name;
            return "type#" + t.Id;
        }

        private void BuildTypeMetadataShells()
        {
            foreach (TypeSymbol sym in _typesById.Values.OrderBy(t => t.TypeId))
            {
                byte flags = 0;
                if (sym.Ast.Name == "Application") flags |= 1;
                if (!sym.Ast.IsStdlib && (sym.Ast.Name == "Service" || sym.Ast.Name.EndsWith("Service", StringComparison.Ordinal) ||
                    sym.Ast.Package.StartsWith("service", StringComparison.OrdinalIgnoreCase)))
                {
                    flags |= 2;
                }
                if (sym.Ast.IsStdlib) flags |= 4;

                ErnTypeDesc desc = new ErnTypeDesc
                {
                    TypeId = sym.TypeId,
                    NameConstIdx = _ern.AddStringConst(sym.Ast.Name),
                    PackageConstIdx = _ern.AddStringConst(sym.Ast.Package ?? ""),
                    Flags = flags
                };
                for (int i = 0; i < sym.Fields.Count; i++)
                {
                    FieldSymbol f = sym.Fields[i];
                    desc.Fields.Add(new ErnFieldDesc
                    {
                        NameConstIdx = _ern.AddStringConst(f.Name),
                        TypeId = f.Type.Id,
                        ByteOffset = f.ByteOffset
                    });
                }
                _ern.Types.Add(desc);
            }
        }

        private void CompileServiceAndExplicitMembers()
        {
            foreach (TypeSymbol sym in _typesById.Values.OrderBy(t => t.TypeId))
            {
                // Compile zero-arg constructor if defined, or synthesize a default ctor so runtime can instantiate Service/types.
                ConstructorAst zeroCtor = sym.Ast.Constructors.FirstOrDefault(c => c.Params.Count == 0);
                if (zeroCtor != null)
                {
                    sym.DefaultCtorFuncId = CompileConstructor(sym, zeroCtor, new List<EraType>()).FuncId;
                }
                else if (sym.Ast.Constructors.Count == 0)
                {
                    sym.DefaultCtorFuncId = SynthesizeDefaultConstructor(sym);
                }

                bool isService = (GetTypeDesc(sym.TypeId).Flags & 2) != 0;
                for (int m = 0; m < sym.Ast.Methods.Count; m++)
                {
                    FunctionAst ma = sym.Ast.Methods[m];
                    bool allExplicit = ma.Params.All(p => p.ExplicitType != null);
                    if (isService || allExplicit)
                    {
                        List<EraType> pTypes = InferOrResolveMethodParams(sym, ma);
                        CompiledFunc cf = CompileMethodOrStatic(sym, ma, pTypes, ma.Loc);
                        RecordMethodMetadata(sym, ma, cf, pTypes);
                    }
                }
            }

            foreach (List<FunctionAst> grp in _topFuncs.Values)
            {
                for (int i = 0; i < grp.Count; i++)
                {
                    FunctionAst fa = grp[i];
                    if (fa.Params.All(p => p.ExplicitType != null) && !fa.IsStdlib && fa.Name != "main")
                    {
                        List<EraType> pTypes = fa.Params.Select(p => ResolveTypeRef(p.ExplicitType)).ToList();
                        CompileTopFunction(fa, pTypes, fa.Loc);
                    }
                }
            }
        }

        private List<EraType> InferOrResolveMethodParams(TypeSymbol sym, FunctionAst ma)
        {
            List<EraType> result = new List<EraType>();
            for (int i = 0; i < ma.Params.Count; i++)
            {
                ParamAst p = ma.Params[i];
                if (p.ExplicitType != null) result.Add(ResolveTypeRef(p.ExplicitType));
                else result.Add(InferParamHint(ma.Body, p.Name));
            }
            return result;
        }

        private EraType InferParamHint(BlockStmt body, string paramName)
        {
            int scoreInt = 0;
            int scoreStr = 0;
            int scoreBool = 0;
            ScanParamHints(body, paramName, ref scoreInt, ref scoreStr, ref scoreBool);
            if (scoreStr > 0 && scoreInt == 0) return EraType.String;
            if (scoreBool > 0 && scoreInt == 0 && scoreStr == 0) return EraType.Bool;
            if (scoreInt > 0 && scoreStr == 0) return EraType.Int;
            return EraType.String; // Service HTTP parameters arrive as Strings when unconstrained
        }

        private void ScanParamHints(Stmt stmt, string name, ref int scoreInt, ref int scoreStr, ref int scoreBool)
        {
            if (stmt == null) return;
            BlockStmt blk = stmt as BlockStmt;
            if (blk != null) { for (int i = 0; i < blk.Items.Count; i++) ScanParamHints(blk.Items[i], name, ref scoreInt, ref scoreStr, ref scoreBool); return; }
            ReturnStmt r = stmt as ReturnStmt; if (r != null) { ScanExprHints(r.Value, name, ref scoreInt, ref scoreStr, ref scoreBool); return; }
            PrintStmt p = stmt as PrintStmt; if (p != null) { ScanExprHints(p.Value, name, ref scoreInt, ref scoreStr, ref scoreBool); return; }
            AssignStmt a = stmt as AssignStmt; if (a != null) { ScanExprHints(a.Value, name, ref scoreInt, ref scoreStr, ref scoreBool); return; }
            TypedVarDeclStmt td = stmt as TypedVarDeclStmt; if (td != null) { ScanExprHints(td.Init, name, ref scoreInt, ref scoreStr, ref scoreBool); return; }
            ExprStmt es = stmt as ExprStmt; if (es != null) { ScanExprHints(es.Value, name, ref scoreInt, ref scoreStr, ref scoreBool); return; }
            IfStmt iff = stmt as IfStmt; if (iff != null) { ScanExprHints(iff.Condition, name, ref scoreInt, ref scoreStr, ref scoreBool); ScanParamHints(iff.ThenBlock, name, ref scoreInt, ref scoreStr, ref scoreBool); ScanParamHints(iff.ElseBlock, name, ref scoreInt, ref scoreStr, ref scoreBool); return; }
            LoopStmt lp = stmt as LoopStmt; if (lp != null) { ScanExprHints(lp.Condition, name, ref scoreInt, ref scoreStr, ref scoreBool); ScanParamHints(lp.Body, name, ref scoreInt, ref scoreStr, ref scoreBool); }
        }

        private void ScanExprHints(Expr e, string name, ref int scoreInt, ref int scoreStr, ref int scoreBool)
        {
            if (e == null) return;
            BinaryExpr b = e as BinaryExpr;
            if (b != null)
            {
                bool leftIs = b.Left is VarExpr && ((VarExpr)b.Left).Name == name;
                bool rightIs = b.Right is VarExpr && ((VarExpr)b.Right).Name == name;
                if (leftIs || rightIs)
                {
                    if (b.Op == TokenKind.Minus || b.Op == TokenKind.Star || b.Op == TokenKind.Slash || b.Op == TokenKind.Percent ||
                        b.Op == TokenKind.Lt || b.Op == TokenKind.Le || b.Op == TokenKind.Gt || b.Op == TokenKind.Ge) scoreInt++;
                    else if (b.Op == TokenKind.AndAnd || b.Op == TokenKind.OrOr) scoreBool++;
                    else if (b.Op == TokenKind.Plus && (b.Left is StringExpr || b.Right is StringExpr)) scoreStr++;
                }
                ScanExprHints(b.Left, name, ref scoreInt, ref scoreStr, ref scoreBool);
                ScanExprHints(b.Right, name, ref scoreInt, ref scoreStr, ref scoreBool);
                return;
            }
            MemberCallExpr mc = e as MemberCallExpr;
            if (mc != null)
            {
                VarExpr tv = mc.Target as VarExpr;
                if (tv != null && tv.Name == name)
                {
                    if (mc.MemberName == "slice" || mc.MemberName == "contains" || mc.MemberName == "startsWith" || mc.MemberName == "byteAt" || mc.MemberName == "indexOf") scoreStr++;
                }
                ScanExprHints(mc.Target, name, ref scoreInt, ref scoreStr, ref scoreBool);
                for (int i = 0; i < mc.Args.Count; i++) ScanExprHints(mc.Args[i], name, ref scoreInt, ref scoreStr, ref scoreBool);
                return;
            }
            MemberAccessExpr ma = e as MemberAccessExpr;
            if (ma != null)
            {
                VarExpr tv = ma.Target as VarExpr;
                if (tv != null && tv.Name == name && ma.MemberName == "length") scoreStr++;
                ScanExprHints(ma.Target, name, ref scoreInt, ref scoreStr, ref scoreBool);
            }
        }

        private void RecordMethodMetadata(TypeSymbol sym, FunctionAst ma, CompiledFunc cf, List<EraType> pTypes)
        {
            ErnTypeDesc td = GetTypeDesc(sym.TypeId);
            if (td.Methods.Any(m => m.IrFuncId == cf.FuncId)) return;
            ErnMethodDesc md = new ErnMethodDesc
            {
                NameConstIdx = _ern.AddStringConst(ma.Name),
                IrFuncId = cf.FuncId,
                IsStatic = !MethodUsesInstance(sym, ma),
                ReturnTypeId = cf.ReturnType.Id
            };
            for (int i = 0; i < pTypes.Count; i++)
            {
                md.ParamTypeIds.Add(pTypes[i].Id);
                md.ParamNameConstIds.Add(_ern.AddStringConst(ma.Params[i].Name));
            }
            td.Methods.Add(md);
        }

        private ErnTypeDesc GetTypeDesc(int typeId)
        {
            return _ern.Types.First(t => t.TypeId == typeId);
        }

        private void FinalizeTypeMetadata()
        {
            foreach (TypeSymbol sym in _typesById.Values)
            {
                ErnTypeDesc td = GetTypeDesc(sym.TypeId);
                td.DefaultCtorFuncId = sym.DefaultCtorFuncId;
            }
        }

        private void CompileEntry()
        {
            TypeSymbol appType;
            FunctionAst mainFunc = ResolveSingleTopFunc("main", 0);

            if (_typesByName.TryGetValue("Application", out appType))
            {
                _ern.Flags |= 1;
                ErnFunc entryFn = NewErnFunc("__era_entry", -1, EraType.Int);
                LowerContext ctx = new LowerContext { Target = new CompiledFunc { ErnFunc = entryFn, FuncId = entryFn.FuncId } };

                int appObj = ctx.AllocSlot();
                Emit(ctx, ErnOp.NewObj, appObj, appType.TypeId, 0, 0, appType.Ast.Loc);
                if (appType.DefaultCtorFuncId >= 0)
                {
                    ErnInstr callCtor = MakeInstr(ErnOp.Call, -1, appType.DefaultCtorFuncId, 0, 0, appType.Ast.Loc);
                    callCtor.Args.Add(appObj);
                    entryFn.Instructions.Add(callCtor);
                }

                if (appType.Ast.StartupStmts.Count > 0)
                {
                    FunctionAst startAst = new FunctionAst
                    {
                        Name = "$start",
                        OwnerType = "Application",
                        Body = new BlockStmt { Items = appType.Ast.StartupStmts, Loc = appType.Ast.Loc },
                        Loc = appType.Ast.Loc
                    };
                    CompiledFunc startCf = CompileMethodOrStatic(appType, startAst, new List<EraType>(), appType.Ast.Loc);
                    bool usesThis = MethodUsesInstance(appType, startAst);
                    ErnInstr callStart = MakeInstr(ErnOp.Call, -1, startCf.FuncId, 0, 0, appType.Ast.Loc);
                    if (usesThis) callStart.Args.Add(appObj);
                    entryFn.Instructions.Add(callStart);
                }
                else
                {
                    FunctionAst startMethod = FindMethod(appType, "start", 0) ?? FindMethod(appType, "main", 0);
                    if (startMethod == null)
                    {
                        throw new CompilerException("type Application must contain startup statements or a 'function start' / 'function main' method", appType.Ast.Loc);
                    }
                    CompiledFunc startCf = CompileMethodOrStatic(appType, startMethod, new List<EraType>(), startMethod.Loc);
                    ErnInstr callStart = MakeInstr(ErnOp.Call, -1, startCf.FuncId, 0, 0, startMethod.Loc);
                    if (MethodUsesInstance(appType, startMethod)) callStart.Args.Add(appObj);
                    entryFn.Instructions.Add(callStart);
                }

                int zeroSlot = ctx.AllocSlot();
                Emit(ctx, ErnOp.ConstI64, zeroSlot, _ern.AddIntConst(0), 0, 0, appType.Ast.Loc);
                Emit(ctx, ErnOp.Ret, zeroSlot, 0, 0, 0, appType.Ast.Loc);
                entryFn.LocalSlotCount = ctx.NextSlot;
                _ern.EntryFuncId = entryFn.FuncId;
                return;
            }

            if (mainFunc != null)
            {
                CompiledFunc cf = CompileTopFunction(mainFunc, new List<EraType>(), mainFunc.Loc);
                if (cf.ReturnType.Id == EraType.IntId)
                {
                    _ern.EntryFuncId = cf.FuncId;
                }
                else if (cf.ReturnType.Id == EraType.VoidId)
                {
                    ErnFunc wrapper = NewErnFunc("__era_entry", -1, EraType.Int);
                    LowerContext ctx = new LowerContext { Target = new CompiledFunc { ErnFunc = wrapper, FuncId = wrapper.FuncId } };
                    wrapper.Instructions.Add(MakeInstr(ErnOp.Call, -1, cf.FuncId, 0, 0, mainFunc.Loc));
                    int z = ctx.AllocSlot();
                    Emit(ctx, ErnOp.ConstI64, z, _ern.AddIntConst(0), 0, 0, mainFunc.Loc);
                    Emit(ctx, ErnOp.Ret, z, 0, 0, 0, mainFunc.Loc);
                    wrapper.LocalSlotCount = ctx.NextSlot;
                    _ern.EntryFuncId = wrapper.FuncId;
                }
                else
                {
                    throw new CompilerException("main must return 'int' or nothing", mainFunc.Loc);
                }
                return;
            }

            throw new CompilerException("Program must define 'type Application' or 'function main'", null);
        }

        private FunctionAst ResolveSingleTopFunc(string name, int paramCount)
        {
            List<FunctionAst> grp;
            if (!_topFuncs.TryGetValue(name, out grp)) return null;
            return grp.FirstOrDefault(f => f.Params.Count == paramCount);
        }

        private FunctionAst FindMethod(TypeSymbol sym, string name, int argCount)
        {
            List<FunctionAst> grp;
            if (!sym.MethodGroups.TryGetValue(name, out grp)) return null;
            return grp.FirstOrDefault(m => m.Params.Count == argCount);
        }

        private bool MethodUsesInstance(TypeSymbol sym, FunctionAst ma)
        {
            if (ma.OwnerType == null) return false;
            return BodyReferencesInstance(sym, ma.Body, new HashSet<string>(StringComparer.Ordinal));
        }

        private bool BodyReferencesInstance(TypeSymbol sym, Stmt s, HashSet<string> visitedMethods)
        {
            if (s == null) return false;
            if (s is SetFieldStmt) return true;
            BlockStmt blk = s as BlockStmt;
            if (blk != null) return blk.Items.Any(item => BodyReferencesInstance(sym, item, visitedMethods));
            IfStmt iff = s as IfStmt;
            if (iff != null) return ExprUsesInstance(sym, iff.Condition, visitedMethods) || BodyReferencesInstance(sym, iff.ThenBlock, visitedMethods) || BodyReferencesInstance(sym, iff.ElseBlock, visitedMethods);
            LoopStmt lp = s as LoopStmt;
            if (lp != null) return BodyReferencesInstance(sym, lp.Init, visitedMethods) || ExprUsesInstance(sym, lp.Condition, visitedMethods) || BodyReferencesInstance(sym, lp.Update, visitedMethods) || BodyReferencesInstance(sym, lp.Body, visitedMethods);
            ReturnStmt r = s as ReturnStmt; if (r != null) return ExprUsesInstance(sym, r.Value, visitedMethods);
            PrintStmt p = s as PrintStmt; if (p != null) return ExprUsesInstance(sym, p.Value, visitedMethods);
            AssignStmt a = s as AssignStmt; if (a != null) return (sym.Fields.Count > 0 && sym.FieldMap.ContainsKey(a.Name)) || ExprUsesInstance(sym, a.Value, visitedMethods);
            TypedVarDeclStmt td = s as TypedVarDeclStmt; if (td != null) return ExprUsesInstance(sym, td.Init, visitedMethods);
            ExprStmt es = s as ExprStmt; if (es != null) return ExprUsesInstance(sym, es.Value, visitedMethods);
            return false;
        }

        private bool ExprUsesInstance(TypeSymbol sym, Expr e, HashSet<string> visitedMethods)
        {
            if (e == null) return false;
            VarExpr v = e as VarExpr;
            if (v != null) return v.Name == "this" || (sym.Fields.Count > 0 && sym.FieldMap.ContainsKey(v.Name));
            UnaryExpr u = e as UnaryExpr; if (u != null) return ExprUsesInstance(sym, u.Operand, visitedMethods);
            BinaryExpr b = e as BinaryExpr; if (b != null) return ExprUsesInstance(sym, b.Left, visitedMethods) || ExprUsesInstance(sym, b.Right, visitedMethods);
            CallExpr c = e as CallExpr;
            if (c != null)
            {
                if (c.Args.Any(a => ExprUsesInstance(sym, a, visitedMethods))) return true;
                List<FunctionAst> grp;
                if (sym.Fields.Count > 0 && sym.MethodGroups.TryGetValue(c.Name, out grp))
                {
                    if (visitedMethods.Add(c.Name))
                    {
                        for (int i = 0; i < grp.Count; i++)
                        {
                            if (BodyReferencesInstance(sym, grp[i].Body, visitedMethods)) return true;
                        }
                    }
                }
                return false;
            }
            MemberAccessExpr ma = e as MemberAccessExpr; if (ma != null) return ExprUsesInstance(sym, ma.Target, visitedMethods);
            MemberCallExpr mc = e as MemberCallExpr; if (mc != null) return ExprUsesInstance(sym, mc.Target, visitedMethods) || mc.Args.Any(a => ExprUsesInstance(sym, a, visitedMethods));
            NewExpr ne = e as NewExpr; if (ne != null) return ne.Args.Any(a => ExprUsesInstance(sym, a, visitedMethods));
            return false;
        }

        private int SynthesizeDefaultConstructor(TypeSymbol sym)
        {
            ErnFunc fn = NewErnFunc(sym.Ast.Name + "_ctor_default", sym.TypeId, new EraType(sym.TypeId, 0));
            fn.ParamTypeIds.Add(sym.TypeId); // slot 0 = this
            LowerContext ctx = new LowerContext { Owner = sym, NextSlot = 1, Target = new CompiledFunc { ErnFunc = fn, FuncId = fn.FuncId } };
            InitStringFields(ctx, sym, 0, sym.Ast.Loc);
            Emit(ctx, ErnOp.Ret, 0, 0, 0, 0, sym.Ast.Loc);
            fn.LocalSlotCount = ctx.NextSlot;
            return fn.FuncId;
        }

        private void InitStringFields(LowerContext ctx, TypeSymbol sym, int thisSlot, SourceLoc loc)
        {
            for (int i = 0; i < sym.Fields.Count; i++)
            {
                if (sym.Fields[i].Type.Id == EraType.StringId)
                {
                    int emptySlot = ctx.AllocSlot();
                    Emit(ctx, ErnOp.ConstStr, emptySlot, _ern.AddStringConst(""), 0, 0, loc);
                    Emit(ctx, ErnOp.SetField, 0, thisSlot, sym.Fields[i].ByteOffset, emptySlot, loc);
                }
            }
        }

        private CompiledFunc CompileConstructor(TypeSymbol sym, ConstructorAst ctor, List<EraType> argTypes)
        {
            string key = sym.Ast.Name + "__ctor__" + string.Join("_", argTypes.Select(t => t.KeyPart()).ToArray());
            CompiledFunc existing;
            if (_compiledSpecs.TryGetValue(key, out existing)) return existing;

            ErnFunc fn = NewErnFunc(key, sym.TypeId, new EraType(sym.TypeId, 0));
            fn.ParamTypeIds.Add(sym.TypeId); // slot 0 = this
            CompiledFunc cf = new CompiledFunc
            {
                SpecKey = key,
                FuncId = fn.FuncId,
                ReturnType = new EraType(sym.TypeId, 0),
                ReturnKnown = true,
                ErnFunc = fn
            };
            _compiledSpecs[key] = cf;

            LowerContext ctx = new LowerContext { Owner = sym, Target = cf };
            ctx.Locals["this"] = new LocalVar { Slot = ctx.AllocSlot(), Type = new EraType(sym.TypeId, 0) };

            for (int i = 0; i < ctor.Params.Count; i++)
            {
                ParamAst p = ctor.Params[i];
                EraType pt = p.ExplicitType != null ? ResolveTypeRef(p.ExplicitType) : argTypes[i];
                if (!pt.IsCompatibleWith(argTypes[i]))
                {
                    throw new CompilerException("Constructor parameter '" + p.Name + "' expects " + TypeNameOf(pt) + ", got " + TypeNameOf(argTypes[i]), p.Loc);
                }
                fn.ParamTypeIds.Add(pt.Id);
                ctx.Locals[p.Name] = new LocalVar { Slot = ctx.AllocSlot(), Type = pt };
            }

            InitStringFields(ctx, sym, 0, ctor.Loc);
            LowerBlock(ctx, ctor.Body);
            Emit(ctx, ErnOp.Ret, 0, 0, 0, 0, ctor.Loc);
            fn.LocalSlotCount = ctx.NextSlot;
            return cf;
        }

        private CompiledFunc CompileTopFunction(FunctionAst fa, List<EraType> argTypes, SourceLoc callLoc)
        {
            return CompileFunctionCore(null, fa, false, argTypes, callLoc);
        }

        private CompiledFunc CompileMethodOrStatic(TypeSymbol sym, FunctionAst ma, List<EraType> argTypes, SourceLoc callLoc)
        {
            bool passThis = MethodUsesInstance(sym, ma);
            return CompileFunctionCore(sym, ma, passThis, argTypes, callLoc);
        }

        private CompiledFunc CompileFunctionCore(TypeSymbol owner, FunctionAst fa, bool passThis, List<EraType> argTypes, SourceLoc callLoc)
        {
            if (fa.Params.Count != argTypes.Count)
            {
                throw new CompilerException("Function '" + fa.Name + "' expects " + fa.Params.Count + " argument(s), got " + argTypes.Count, callLoc);
            }

            List<EraType> effectiveTypes = new List<EraType>();
            for (int i = 0; i < fa.Params.Count; i++)
            {
                ParamAst p = fa.Params[i];
                EraType pt = p.ExplicitType != null ? ResolveTypeRef(p.ExplicitType) : argTypes[i];
                if (!pt.IsCompatibleWith(argTypes[i]))
                {
                    throw new CompilerException("Argument '" + p.Name + "' of '" + fa.Name + "' expects " + TypeNameOf(pt) + ", got " + TypeNameOf(argTypes[i]), callLoc);
                }
                effectiveTypes.Add(pt);
            }

            string ownerPrefix = owner != null ? (owner.Ast.Name + ".") : "";
            string key = ownerPrefix + fa.Name + "__" + (passThis ? "m_" : "s_") + string.Join("_", effectiveTypes.Select(t => t.KeyPart()).ToArray());
            CompiledFunc existing;
            if (_compiledSpecs.TryGetValue(key, out existing)) return existing;

            EraType explicitRet = fa.ReturnType != null ? ResolveTypeRef(fa.ReturnType) : EraType.Void;
            bool retKnown = fa.ReturnType != null;
            ErnFunc fn = NewErnFunc(key, owner != null ? owner.TypeId : -1, explicitRet);
            CompiledFunc cf = new CompiledFunc
            {
                SpecKey = key,
                FuncId = fn.FuncId,
                ReturnType = explicitRet,
                ReturnKnown = retKnown,
                ErnFunc = fn
            };
            _compiledSpecs[key] = cf;
            _compilingActive.Add(key);

            LowerContext ctx = new LowerContext { Ast = fa, Owner = owner, Target = cf };
            if (passThis)
            {
                fn.ParamTypeIds.Add(owner.TypeId);
                ctx.Locals["this"] = new LocalVar { Slot = ctx.AllocSlot(), Type = new EraType(owner.TypeId, 0) };
            }
            for (int i = 0; i < fa.Params.Count; i++)
            {
                if (ctx.Locals.ContainsKey(fa.Params[i].Name))
                {
                    throw new CompilerException("Duplicate parameter '" + fa.Params[i].Name + "' in '" + fa.Name + "'", fa.Params[i].Loc);
                }
                fn.ParamTypeIds.Add(effectiveTypes[i].Id);
                ctx.Locals[fa.Params[i].Name] = new LocalVar { Slot = ctx.AllocSlot(), Type = effectiveTypes[i] };
            }

            if (!retKnown)
            {
                EraType hint;
                if (TryPreInferReturnType(ctx, fa.Body, out hint))
                {
                    cf.ReturnType = hint;
                    cf.ReturnKnown = true;
                    fn.ReturnTypeId = hint.Id;
                }
            }

            LowerBlock(ctx, fa.Body);

            if (!cf.ReturnKnown)
            {
                cf.ReturnType = EraType.Void;
                cf.ReturnKnown = true;
                fn.ReturnTypeId = EraType.VoidId;
            }

            // Ensure trailing Ret instruction.
            if (fn.Instructions.Count == 0 || fn.Instructions[fn.Instructions.Count - 1].Op != ErnOp.Ret)
            {
                if (cf.ReturnType.Id != EraType.VoidId)
                {
                    int defSlot = ctx.AllocSlot();
                    EmitDefaultValue(ctx, defSlot, cf.ReturnType, fa.Loc);
                    Emit(ctx, ErnOp.Ret, defSlot, 0, 0, 0, fa.Loc);
                }
                else
                {
                    Emit(ctx, ErnOp.Ret, -1, 0, 0, 0, fa.Loc);
                }
            }

            fn.LocalSlotCount = ctx.NextSlot;
            _compilingActive.Remove(key);
            return cf;
        }

        private bool TryPreInferReturnType(LowerContext ctx, Stmt s, out EraType result)
        {
            result = EraType.Void;
            if (s == null) return false;
            BlockStmt blk = s as BlockStmt;
            if (blk != null)
            {
                for (int i = 0; i < blk.Items.Count; i++)
                {
                    if (TryPreInferReturnType(ctx, blk.Items[i], out result)) return true;
                }
                return false;
            }
            IfStmt iff = s as IfStmt;
            if (iff != null)
            {
                if (TryPreInferReturnType(ctx, iff.ThenBlock, out result)) return true;
                if (TryPreInferReturnType(ctx, iff.ElseBlock, out result)) return true;
                return false;
            }
            LoopStmt lp = s as LoopStmt;
            if (lp != null) return TryPreInferReturnType(ctx, lp.Body, out result);
            ReturnStmt rs = s as ReturnStmt;
            if (rs != null)
            {
                if (rs.Value == null) { result = EraType.Void; return true; }
                return TryGuessExprType(ctx, rs.Value, out result);
            }
            return false;
        }

        private bool TryGuessExprType(LowerContext ctx, Expr e, out EraType result)
        {
            result = EraType.Void;
            if (e is IntExpr) { result = EraType.Int; return true; }
            if (e is StringExpr) { result = EraType.String; return true; }
            if (e is BoolExpr) { result = EraType.Bool; return true; }
            VarExpr v = e as VarExpr;
            if (v != null)
            {
                LocalVar lv;
                if (ctx.Locals.TryGetValue(v.Name, out lv)) { result = lv.Type; return true; }
                if (ctx.Owner != null && ctx.Owner.FieldMap.ContainsKey(v.Name)) { result = ctx.Owner.FieldMap[v.Name].Type; return true; }
                return false;
            }
            NewExpr ne = e as NewExpr;
            if (ne != null) { result = ResolveTypeRef(ne.TypeRef); return true; }
            BinaryExpr b = e as BinaryExpr;
            if (b != null)
            {
                if (b.Op == TokenKind.Eq || b.Op == TokenKind.Ne || b.Op == TokenKind.Lt || b.Op == TokenKind.Le ||
                    b.Op == TokenKind.Gt || b.Op == TokenKind.Ge || b.Op == TokenKind.AndAnd || b.Op == TokenKind.OrOr)
                {
                    result = EraType.Bool;
                    return true;
                }
                if (b.Op == TokenKind.Minus || b.Op == TokenKind.Star || b.Op == TokenKind.Slash || b.Op == TokenKind.Percent)
                {
                    result = EraType.Int;
                    return true;
                }
                EraType lt;
                if (TryGuessExprType(ctx, b.Left, out lt) && lt.Id == EraType.StringId) { result = EraType.String; return true; }
                EraType rt;
                if (TryGuessExprType(ctx, b.Right, out rt) && rt.Id == EraType.StringId) { result = EraType.String; return true; }
                if (TryGuessExprType(ctx, b.Left, out lt) && lt.Id == EraType.IntId) { result = EraType.Int; return true; }
                return false;
            }
            CallExpr c = e as CallExpr;
            if (c != null && ctx.Ast != null && c.Name == ctx.Ast.Name) return false;
            return false;
        }

        private ErnFunc NewErnFunc(string name, int ownerTypeId, EraType retType)
        {
            ErnFunc fn = new ErnFunc
            {
                FuncId = _ern.Functions.Count,
                NameConstIdx = _ern.AddStringConst(name),
                OwnerTypeId = ownerTypeId,
                ReturnTypeId = retType.Id
            };
            _ern.Functions.Add(fn);
            return fn;
        }

        private ErnInstr MakeInstr(ErnOp op, int dst, int a, int b, int c, SourceLoc loc)
        {
            return new ErnInstr
            {
                Op = op,
                Dst = dst,
                A = a,
                B = b,
                C = c,
                FileConstIdx = loc != null ? _ern.AddStringConst(loc.File) : -1,
                Line = loc != null ? loc.Line : 0,
                Column = loc != null ? loc.Column : 0
            };
        }

        private void Emit(LowerContext ctx, ErnOp op, int dst, int a, int b, int c, SourceLoc loc)
        {
            ctx.Target.ErnFunc.Instructions.Add(MakeInstr(op, dst, a, b, c, loc));
        }

        private void EmitDefaultValue(LowerContext ctx, int dst, EraType type, SourceLoc loc)
        {
            if (type.Id == EraType.IntId) Emit(ctx, ErnOp.ConstI64, dst, _ern.AddIntConst(0), 0, 0, loc);
            else if (type.Id == EraType.BoolId) Emit(ctx, ErnOp.ConstBool, dst, 0, 0, 0, loc);
            else if (type.Id == EraType.StringId) Emit(ctx, ErnOp.ConstStr, dst, _ern.AddStringConst(""), 0, 0, loc);
            else Emit(ctx, ErnOp.ConstNull, dst, 0, 0, 0, loc);
        }

        private void LowerBlock(LowerContext ctx, BlockStmt block)
        {
            if (block == null) return;
            for (int i = 0; i < block.Items.Count; i++)
            {
                LowerStmt(ctx, block.Items[i]);
            }
        }

        private void LowerStmt(LowerContext ctx, Stmt s)
        {
            BlockStmt blk = s as BlockStmt;
            if (blk != null) { LowerBlock(ctx, blk); return; }

            TypedVarDeclStmt td = s as TypedVarDeclStmt;
            if (td != null)
            {
                if (ctx.Locals.ContainsKey(td.Name))
                {
                    throw new CompilerException("Variable '" + td.Name + "' is already declared in this function", td.Loc);
                }
                EraType declType = ResolveTypeRef(td.VarType);
                int slot = ctx.AllocSlot();
                if (td.Init != null)
                {
                    EraType initType;
                    int valSlot = LowerExpr(ctx, td.Init, out initType);
                    if (!declType.IsCompatibleWith(initType))
                    {
                        throw new CompilerException("Cannot initialize '" + td.Name + "' (" + TypeNameOf(declType) + ") with " + TypeNameOf(initType), td.Loc);
                    }
                    if (declType.Id == EraType.ListId && declType.ElemId == 0 && initType.ElemId != 0) declType = initType;
                    Emit(ctx, ErnOp.Mov, slot, valSlot, 0, 0, td.Loc);
                }
                else
                {
                    EmitDefaultValue(ctx, slot, declType, td.Loc);
                }
                ctx.Locals[td.Name] = new LocalVar { Slot = slot, Type = declType };
                return;
            }

            AssignStmt assign = s as AssignStmt;
            if (assign != null)
            {
                EraType valType;
                int valSlot = LowerExpr(ctx, assign.Value, out valType);
                if (valType.Id == EraType.VoidId)
                {
                    throw new CompilerException("Cannot assign 'void' expression to '" + assign.Name + "'", assign.Loc);
                }

                LocalVar existing;
                if (ctx.Locals.TryGetValue(assign.Name, out existing))
                {
                    if (!existing.Type.IsCompatibleWith(valType))
                    {
                        throw new CompilerException("Cannot assign " + TypeNameOf(valType) + " to variable '" + assign.Name + "' of type " + TypeNameOf(existing.Type), assign.Loc);
                    }
                    Emit(ctx, ErnOp.Mov, existing.Slot, valSlot, 0, 0, assign.Loc);
                    return;
                }

                if (ctx.Owner != null && ctx.Owner.FieldMap.ContainsKey(assign.Name))
                {
                    FieldSymbol f = ctx.Owner.FieldMap[assign.Name];
                    if (!f.Type.IsCompatibleWith(valType))
                    {
                        throw new CompilerException("Cannot assign " + TypeNameOf(valType) + " to field '" + f.Name + "' of type " + TypeNameOf(f.Type), assign.Loc);
                    }
                    Emit(ctx, ErnOp.SetField, 0, 0, f.ByteOffset, valSlot, assign.Loc);
                    return;
                }

                int newSlot = ctx.AllocSlot();
                Emit(ctx, ErnOp.Mov, newSlot, valSlot, 0, 0, assign.Loc);
                ctx.Locals[assign.Name] = new LocalVar { Slot = newSlot, Type = valType };
                return;
            }

            SetFieldStmt sf = s as SetFieldStmt;
            if (sf != null)
            {
                TypeSymbol targetType;
                int objSlot;
                if (sf.TargetObject == null)
                {
                    if (ctx.Owner == null) throw new CompilerException("'set' can only be used inside a type constructor or method", sf.Loc);
                    targetType = ctx.Owner;
                    objSlot = 0; // 'this'
                }
                else
                {
                    LocalVar lv;
                    if (!ctx.Locals.TryGetValue(sf.TargetObject, out lv) || !lv.Type.IsObject)
                    {
                        throw new CompilerException("Field assignment target '" + sf.TargetObject + "' is not an object variable", sf.Loc);
                    }
                    targetType = _typesById[lv.Type.Id];
                    objSlot = lv.Slot;
                }

                FieldSymbol field;
                if (!targetType.FieldMap.TryGetValue(sf.FieldName, out field))
                {
                    throw new CompilerException("Type '" + targetType.Ast.Name + "' has no field '" + sf.FieldName + "'", sf.Loc);
                }
                EraType valType;
                int valSlot = LowerExpr(ctx, sf.Value, out valType);
                if (!field.Type.IsCompatibleWith(valType))
                {
                    throw new CompilerException("Field '" + field.Name + "' expects " + TypeNameOf(field.Type) + ", got " + TypeNameOf(valType), sf.Loc);
                }
                Emit(ctx, ErnOp.SetField, 0, objSlot, field.ByteOffset, valSlot, sf.Loc);
                return;
            }

            IncStmt inc = s as IncStmt;
            if (inc != null)
            {
                LocalVar lv;
                if (!ctx.Locals.TryGetValue(inc.Name, out lv)) throw new CompilerException("Unknown variable '" + inc.Name + "'", inc.Loc);
                if (lv.Type.Id != EraType.IntId) throw new CompilerException("Increment/decrement requires an int variable", inc.Loc);
                int oneSlot = ctx.AllocSlot();
                Emit(ctx, ErnOp.ConstI64, oneSlot, _ern.AddIntConst(1), 0, 0, inc.Loc);
                Emit(ctx, inc.Delta > 0 ? ErnOp.AddI64 : ErnOp.SubI64, lv.Slot, lv.Slot, oneSlot, 0, inc.Loc);
                return;
            }

            ReturnStmt ret = s as ReturnStmt;
            if (ret != null)
            {
                if (ret.Value == null)
                {
                    if (ctx.Target.ReturnKnown && ctx.Target.ReturnType.Id != EraType.VoidId)
                    {
                        throw new CompilerException("Function expects return value of type " + TypeNameOf(ctx.Target.ReturnType), ret.Loc);
                    }
                    ctx.Target.ReturnType = EraType.Void;
                    ctx.Target.ReturnKnown = true;
                    ctx.Target.ErnFunc.ReturnTypeId = EraType.VoidId;
                    Emit(ctx, ErnOp.Ret, -1, 0, 0, 0, ret.Loc);
                    return;
                }

                EraType rt;
                int rs = LowerExpr(ctx, ret.Value, out rt);
                if (!ctx.Target.ReturnKnown)
                {
                    ctx.Target.ReturnType = rt;
                    ctx.Target.ReturnKnown = true;
                    ctx.Target.ErnFunc.ReturnTypeId = rt.Id;
                }
                else if (!ctx.Target.ReturnType.IsCompatibleWith(rt))
                {
                    throw new CompilerException("Return value type " + TypeNameOf(rt) + " does not match declared/inferred return type " + TypeNameOf(ctx.Target.ReturnType), ret.Loc);
                }
                Emit(ctx, ErnOp.Ret, rs, 0, 0, 0, ret.Loc);
                return;
            }

            PrintStmt pr = s as PrintStmt;
            if (pr != null)
            {
                EraType vt;
                int vs = LowerExpr(ctx, pr.Value, out vt);
                if (vt.Id == EraType.IntId) Emit(ctx, ErnOp.PrintI64, 0, vs, 0, 0, pr.Loc);
                else if (vt.Id == EraType.StringId) Emit(ctx, ErnOp.PrintStr, 0, vs, 0, 0, pr.Loc);
                else if (vt.Id == EraType.BoolId) Emit(ctx, ErnOp.PrintBool, 0, vs, 0, 0, pr.Loc);
                else if (vt.IsObject) Emit(ctx, ErnOp.PrintObj, 0, vs, 0, 0, pr.Loc);
                else throw new CompilerException("Cannot print value of type " + TypeNameOf(vt), pr.Loc);
                return;
            }

            IfStmt iff = s as IfStmt;
            if (iff != null)
            {
                EraType ct;
                int cs = LowerExpr(ctx, iff.Condition, out ct);
                if (ct.Id != EraType.BoolId && ct.Id != EraType.IntId)
                {
                    throw new CompilerException("'if' condition must be bool, got " + TypeNameOf(ct), iff.Loc);
                }
                int elseLbl = ctx.NewLabel();
                int endLbl = ctx.NewLabel();
                Emit(ctx, ErnOp.JmpIfFalse, 0, cs, elseLbl, 0, iff.Loc);
                LowerBlock(ctx, iff.ThenBlock);
                if (iff.ElseBlock != null)
                {
                    Emit(ctx, ErnOp.Jmp, 0, endLbl, 0, 0, iff.Loc);
                    Emit(ctx, ErnOp.Label, 0, elseLbl, 0, 0, iff.Loc);
                    LowerBlock(ctx, iff.ElseBlock);
                    Emit(ctx, ErnOp.Label, 0, endLbl, 0, 0, iff.Loc);
                }
                else
                {
                    Emit(ctx, ErnOp.Label, 0, elseLbl, 0, 0, iff.Loc);
                }
                return;
            }

            LoopStmt lp = s as LoopStmt;
            if (lp != null)
            {
                if (lp.Init != null) LowerStmt(ctx, lp.Init);
                int startLbl = ctx.NewLabel();
                int contLbl = ctx.NewLabel();
                int endLbl = ctx.NewLabel();
                Emit(ctx, ErnOp.Label, 0, startLbl, 0, 0, lp.Loc);
                EraType ct;
                int cs = LowerExpr(ctx, lp.Condition, out ct);
                if (ct.Id != EraType.BoolId && ct.Id != EraType.IntId)
                {
                    throw new CompilerException("'loop' condition must be bool, got " + TypeNameOf(ct), lp.Loc);
                }
                Emit(ctx, ErnOp.JmpIfFalse, 0, cs, endLbl, 0, lp.Loc);
                ctx.BreakLabels.Push(endLbl);
                ctx.ContinueLabels.Push(contLbl);
                LowerBlock(ctx, lp.Body);
                ctx.BreakLabels.Pop();
                ctx.ContinueLabels.Pop();
                Emit(ctx, ErnOp.Label, 0, contLbl, 0, 0, lp.Loc);
                if (lp.Update != null) LowerStmt(ctx, lp.Update);
                Emit(ctx, ErnOp.Jmp, 0, startLbl, 0, 0, lp.Loc);
                Emit(ctx, ErnOp.Label, 0, endLbl, 0, 0, lp.Loc);
                return;
            }

            BreakStmt brk = s as BreakStmt;
            if (brk != null)
            {
                if (ctx.BreakLabels.Count == 0) throw new CompilerException("'break' used outside of a loop", brk.Loc);
                Emit(ctx, ErnOp.Jmp, 0, ctx.BreakLabels.Peek(), 0, 0, brk.Loc);
                return;
            }

            ContinueStmt cont = s as ContinueStmt;
            if (cont != null)
            {
                if (ctx.ContinueLabels.Count == 0) throw new CompilerException("'continue' used outside of a loop", cont.Loc);
                Emit(ctx, ErnOp.Jmp, 0, ctx.ContinueLabels.Peek(), 0, 0, cont.Loc);
                return;
            }

            ExprStmt es = s as ExprStmt;
            if (es != null)
            {
                EraType ignored;
                LowerExpr(ctx, es.Value, out ignored);
                return;
            }

            throw new CompilerException("Unsupported statement kind", s.Loc);
        }

        private int LowerExpr(LowerContext ctx, Expr e, out EraType outType)
        {
            IntExpr ie = e as IntExpr;
            if (ie != null)
            {
                int slot = ctx.AllocSlot();
                Emit(ctx, ErnOp.ConstI64, slot, _ern.AddIntConst(ie.Value), 0, 0, ie.Loc);
                outType = EraType.Int;
                return slot;
            }
            BoolExpr be = e as BoolExpr;
            if (be != null)
            {
                int slot = ctx.AllocSlot();
                Emit(ctx, ErnOp.ConstBool, slot, be.Value ? 1 : 0, 0, 0, be.Loc);
                outType = EraType.Bool;
                return slot;
            }
            StringExpr se = e as StringExpr;
            if (se != null)
            {
                int slot = ctx.AllocSlot();
                Emit(ctx, ErnOp.ConstStr, slot, _ern.AddStringConst(se.Value), 0, 0, se.Loc);
                outType = EraType.String;
                return slot;
            }
            NullExpr ne = e as NullExpr;
            if (ne != null)
            {
                int slot = ctx.AllocSlot();
                Emit(ctx, ErnOp.ConstNull, slot, 0, 0, 0, ne.Loc);
                outType = EraType.Any;
                return slot;
            }

            VarExpr ve = e as VarExpr;
            if (ve != null)
            {
                LocalVar lv;
                if (ctx.Locals.TryGetValue(ve.Name, out lv))
                {
                    outType = lv.Type;
                    return lv.Slot;
                }
                if (ctx.Owner != null && ctx.Owner.FieldMap.ContainsKey(ve.Name))
                {
                    FieldSymbol f = ctx.Owner.FieldMap[ve.Name];
                    int slot = ctx.AllocSlot();
                    Emit(ctx, ErnOp.GetField, slot, 0, f.ByteOffset, 0, ve.Loc);
                    outType = f.Type;
                    return slot;
                }
                throw new CompilerException("Variable or field '" + ve.Name + "' is not declared", ve.Loc);
            }

            UnaryExpr ue = e as UnaryExpr;
            if (ue != null)
            {
                EraType ot;
                int os = LowerExpr(ctx, ue.Operand, out ot);
                int dst = ctx.AllocSlot();
                if (ue.Op == TokenKind.Minus)
                {
                    if (ot.Id != EraType.IntId) throw new CompilerException("Unary '-' requires int, got " + TypeNameOf(ot), ue.Loc);
                    Emit(ctx, ErnOp.NegI64, dst, os, 0, 0, ue.Loc);
                    outType = EraType.Int;
                    return dst;
                }
                if (ot.Id != EraType.BoolId) throw new CompilerException("Unary '!' requires bool, got " + TypeNameOf(ot), ue.Loc);
                Emit(ctx, ErnOp.NotBool, dst, os, 0, 0, ue.Loc);
                outType = EraType.Bool;
                return dst;
            }

            BinaryExpr bin = e as BinaryExpr;
            if (bin != null) return LowerBinary(ctx, bin, out outType);

            NewExpr nw = e as NewExpr;
            if (nw != null) return LowerNew(ctx, nw, out outType);

            CallExpr call = e as CallExpr;
            if (call != null) return LowerCall(ctx, call, out outType);

            MemberAccessExpr ma = e as MemberAccessExpr;
            if (ma != null) return LowerMemberAccess(ctx, ma, out outType);

            MemberCallExpr mc = e as MemberCallExpr;
            if (mc != null) return LowerMemberCall(ctx, mc, out outType);

            throw new CompilerException("Unsupported expression", e.Loc);
        }

        private int LowerBinary(LowerContext ctx, BinaryExpr b, out EraType outType)
        {
            if (b.Op == TokenKind.AndAnd || b.Op == TokenKind.OrOr)
            {
                int dst = ctx.AllocSlot();
                int shortLbl = ctx.NewLabel();
                int endLbl = ctx.NewLabel();

                EraType lt;
                int ls = LowerExpr(ctx, b.Left, out lt);
                if (lt.Id != EraType.BoolId) throw new CompilerException("Logical operator requires bool operands, got " + TypeNameOf(lt), b.Loc);

                if (b.Op == TokenKind.AndAnd)
                {
                    Emit(ctx, ErnOp.JmpIfFalse, 0, ls, shortLbl, 0, b.Loc);
                    EraType rt;
                    int rs = LowerExpr(ctx, b.Right, out rt);
                    if (rt.Id != EraType.BoolId) throw new CompilerException("Logical operator requires bool operands, got " + TypeNameOf(rt), b.Loc);
                    Emit(ctx, ErnOp.Mov, dst, rs, 0, 0, b.Loc);
                    Emit(ctx, ErnOp.Jmp, 0, endLbl, 0, 0, b.Loc);
                    Emit(ctx, ErnOp.Label, 0, shortLbl, 0, 0, b.Loc);
                    Emit(ctx, ErnOp.ConstBool, dst, 0, 0, 0, b.Loc);
                    Emit(ctx, ErnOp.Label, 0, endLbl, 0, 0, b.Loc);
                }
                else
                {
                    int tryRight = ctx.NewLabel();
                    Emit(ctx, ErnOp.JmpIfFalse, 0, ls, tryRight, 0, b.Loc);
                    Emit(ctx, ErnOp.ConstBool, dst, 1, 0, 0, b.Loc);
                    Emit(ctx, ErnOp.Jmp, 0, endLbl, 0, 0, b.Loc);
                    Emit(ctx, ErnOp.Label, 0, tryRight, 0, 0, b.Loc);
                    EraType rt;
                    int rs = LowerExpr(ctx, b.Right, out rt);
                    if (rt.Id != EraType.BoolId) throw new CompilerException("Logical operator requires bool operands, got " + TypeNameOf(rt), b.Loc);
                    Emit(ctx, ErnOp.Mov, dst, rs, 0, 0, b.Loc);
                    Emit(ctx, ErnOp.Label, 0, endLbl, 0, 0, b.Loc);
                }
                outType = EraType.Bool;
                return dst;
            }

            EraType leftType;
            int leftSlot = LowerExpr(ctx, b.Left, out leftType);
            EraType rightType;
            int rightSlot = LowerExpr(ctx, b.Right, out rightType);
            int res = ctx.AllocSlot();

            if (b.Op == TokenKind.Plus && (leftType.Id == EraType.StringId || rightType.Id == EraType.StringId))
            {
                int lStr = CoerceToString(ctx, leftSlot, leftType, b.Loc);
                int rStr = CoerceToString(ctx, rightSlot, rightType, b.Loc);
                Emit(ctx, ErnOp.ConcatStr, res, lStr, rStr, 0, b.Loc);
                outType = EraType.String;
                return res;
            }

            if (b.Op == TokenKind.Eq || b.Op == TokenKind.Ne)
            {
                if (leftType.Id == EraType.StringId && rightType.Id == EraType.StringId)
                {
                    Emit(ctx, b.Op == TokenKind.Eq ? ErnOp.EqStr : ErnOp.NeStr, res, leftSlot, rightSlot, 0, b.Loc);
                    outType = EraType.Bool;
                    return res;
                }
                if (!leftType.IsCompatibleWith(rightType))
                {
                    throw new CompilerException("Cannot compare " + TypeNameOf(leftType) + " and " + TypeNameOf(rightType), b.Loc);
                }
                Emit(ctx, b.Op == TokenKind.Eq ? ErnOp.CmpEq : ErnOp.CmpNe, res, leftSlot, rightSlot, 0, b.Loc);
                outType = EraType.Bool;
                return res;
            }

            if (leftType.Id != EraType.IntId || rightType.Id != EraType.IntId)
            {
                throw new CompilerException("Arithmetic/comparison operator requires int operands, got " + TypeNameOf(leftType) + " and " + TypeNameOf(rightType), b.Loc);
            }

            ErnOp op;
            bool isCmp = false;
            switch (b.Op)
            {
                case TokenKind.Plus: op = ErnOp.AddI64; break;
                case TokenKind.Minus: op = ErnOp.SubI64; break;
                case TokenKind.Star: op = ErnOp.MulI64; break;
                case TokenKind.Slash: op = ErnOp.DivI64; break;
                case TokenKind.Percent: op = ErnOp.ModI64; break;
                case TokenKind.Lt: op = ErnOp.CmpLt; isCmp = true; break;
                case TokenKind.Le: op = ErnOp.CmpLe; isCmp = true; break;
                case TokenKind.Gt: op = ErnOp.CmpGt; isCmp = true; break;
                case TokenKind.Ge: op = ErnOp.CmpGe; isCmp = true; break;
                default: throw new CompilerException("Unsupported binary operator", b.Loc);
            }
            Emit(ctx, op, res, leftSlot, rightSlot, 0, b.Loc);
            outType = isCmp ? EraType.Bool : EraType.Int;
            return res;
        }

        private int CoerceToString(LowerContext ctx, int slot, EraType t, SourceLoc loc)
        {
            if (t.Id == EraType.StringId) return slot;
            int dst = ctx.AllocSlot();
            if (t.Id == EraType.IntId)
            {
                Emit(ctx, ErnOp.IntToStr, dst, slot, 0, 0, loc);
                return dst;
            }
            if (t.Id == EraType.BoolId)
            {
                Emit(ctx, ErnOp.BoolToStr, dst, slot, 0, 0, loc);
                return dst;
            }
            throw new CompilerException("Cannot convert " + TypeNameOf(t) + " to String in concatenation", loc);
        }

        private int LowerNew(LowerContext ctx, NewExpr nw, out EraType outType)
        {
            EraType resolved = ResolveTypeRef(nw.TypeRef);
            if (resolved.Id == EraType.ListId)
            {
                if (nw.Args.Count != 0) throw new CompilerException("new List() takes no arguments", nw.Loc);
                int listSlot = ctx.AllocSlot();
                Emit(ctx, ErnOp.NewList, listSlot, resolved.ElemId, 0, 0, nw.Loc);
                outType = resolved;
                return listSlot;
            }

            if (!resolved.IsObject)
            {
                throw new CompilerException("Cannot instantiate primitive type '" + nw.TypeRef.Name + "' with 'new'", nw.Loc);
            }

            TypeSymbol sym = _typesById[resolved.Id];
            List<int> argSlots = new List<int>();
            List<EraType> argTypes = new List<EraType>();
            for (int i = 0; i < nw.Args.Count; i++)
            {
                EraType at;
                argSlots.Add(LowerExpr(ctx, nw.Args[i], out at));
                argTypes.Add(at);
            }

            int objSlot = ctx.AllocSlot();
            Emit(ctx, ErnOp.NewObj, objSlot, sym.TypeId, 0, 0, nw.Loc);

            ConstructorAst ctor = sym.Ast.Constructors.FirstOrDefault(c => c.Params.Count == nw.Args.Count);
            if (ctor == null)
            {
                if (nw.Args.Count == 0 && sym.DefaultCtorFuncId >= 0)
                {
                    ErnInstr callDef = MakeInstr(ErnOp.Call, -1, sym.DefaultCtorFuncId, 0, 0, nw.Loc);
                    callDef.Args.Add(objSlot);
                    ctx.Target.ErnFunc.Instructions.Add(callDef);
                    outType = resolved;
                    return objSlot;
                }
                throw new CompilerException("Type '" + sym.Ast.Name + "' has no constructor taking " + nw.Args.Count + " argument(s)", nw.Loc);
            }

            CompiledFunc ctorFn = CompileConstructor(sym, ctor, argTypes);
            ErnInstr callCtor = MakeInstr(ErnOp.Call, -1, ctorFn.FuncId, 0, 0, nw.Loc);
            callCtor.Args.Add(objSlot);
            for (int i = 0; i < argSlots.Count; i++) callCtor.Args.Add(argSlots[i]);
            ctx.Target.ErnFunc.Instructions.Add(callCtor);

            outType = resolved;
            return objSlot;
        }

        private int LowerCall(LowerContext ctx, CallExpr call, out EraType outType)
        {
            List<int> argSlots = new List<int>();
            List<EraType> argTypes = new List<EraType>();
            for (int i = 0; i < call.Args.Count; i++)
            {
                EraType at;
                argSlots.Add(LowerExpr(ctx, call.Args[i], out at));
                argTypes.Add(at);
            }

            ErnIntrinsic intr;
            EraType intrRet;
            if (TryResolveIntrinsic(call.Name, argTypes, call.Loc, out intr, out intrRet))
            {
                int dst = intrRet.Id == EraType.VoidId ? -1 : ctx.AllocSlot();
                ErnInstr ins = MakeInstr(ErnOp.CallIntrinsic, dst, (int)intr, 0, 0, call.Loc);
                ins.Args.AddRange(argSlots);
                ctx.Target.ErnFunc.Instructions.Add(ins);
                outType = intrRet;
                return dst;
            }

            if (ctx.Owner != null)
            {
                FunctionAst method = FindMethod(ctx.Owner, call.Name, call.Args.Count);
                if (method != null)
                {
                    CompiledFunc cf = CompileMethodOrStatic(ctx.Owner, method, argTypes, call.Loc);
                    int dst = cf.ReturnType.Id == EraType.VoidId ? -1 : ctx.AllocSlot();
                    ErnInstr ins = MakeInstr(ErnOp.Call, dst, cf.FuncId, 0, 0, call.Loc);
                    if (MethodUsesInstance(ctx.Owner, method)) ins.Args.Add(0);
                    ins.Args.AddRange(argSlots);
                    ctx.Target.ErnFunc.Instructions.Add(ins);
                    outType = cf.ReturnType;
                    return dst;
                }
            }

            FunctionAst top = ResolveSingleTopFunc(call.Name, call.Args.Count);
            if (top != null)
            {
                CompiledFunc cf = CompileTopFunction(top, argTypes, call.Loc);
                int dst = cf.ReturnType.Id == EraType.VoidId ? -1 : ctx.AllocSlot();
                ErnInstr ins = MakeInstr(ErnOp.Call, dst, cf.FuncId, 0, 0, call.Loc);
                ins.Args.AddRange(argSlots);
                ctx.Target.ErnFunc.Instructions.Add(ins);
                outType = cf.ReturnType;
                return dst;
            }

            throw new CompilerException("Function '" + call.Name + "' taking " + call.Args.Count + " argument(s) is not defined", call.Loc);
        }

        private int LowerMemberAccess(LowerContext ctx, MemberAccessExpr ma, out EraType outType)
        {
            VarExpr typeTarget = ma.Target as VarExpr;
            TypeSymbol staticType;
            if (typeTarget != null && !ctx.Locals.ContainsKey(typeTarget.Name) &&
                (ctx.Owner == null || !ctx.Owner.FieldMap.ContainsKey(typeTarget.Name)) &&
                _typesByName.TryGetValue(typeTarget.Name, out staticType))
            {
                FunctionAst staticMethod = FindMethod(staticType, ma.MemberName, 0);
                if (staticMethod == null)
                {
                    throw new CompilerException("Type '" + staticType.Ast.Name + "' has no static zero-arg function '" + ma.MemberName + "'", ma.Loc);
                }
                if (MethodUsesInstance(staticType, staticMethod))
                {
                    throw new CompilerException("Method '" + ma.MemberName + "' on type '" + staticType.Ast.Name + "' requires an instance", ma.Loc);
                }
                CompiledFunc cf = CompileMethodOrStatic(staticType, staticMethod, new List<EraType>(), ma.Loc);
                RecordMethodMetadata(staticType, staticMethod, cf, new List<EraType>());
                int dst = cf.ReturnType.Id == EraType.VoidId ? -1 : ctx.AllocSlot();
                ctx.Target.ErnFunc.Instructions.Add(MakeInstr(ErnOp.Call, dst, cf.FuncId, 0, 0, ma.Loc));
                outType = cf.ReturnType;
                return dst;
            }

            EraType targetType;
            int targetSlot = LowerExpr(ctx, ma.Target, out targetType);
            if (targetType.Id == EraType.StringId && ma.MemberName == "length")
            {
                int dst = ctx.AllocSlot();
                Emit(ctx, ErnOp.StrLen, dst, targetSlot, 0, 0, ma.Loc);
                outType = EraType.Int;
                return dst;
            }
            if (targetType.Id == EraType.ListId && ma.MemberName == "length")
            {
                int dst = ctx.AllocSlot();
                Emit(ctx, ErnOp.ListLen, dst, targetSlot, 0, 0, ma.Loc);
                outType = EraType.Int;
                return dst;
            }
            if (targetType.IsObject)
            {
                TypeSymbol sym = _typesById[targetType.Id];
                FieldSymbol f;
                if (sym.FieldMap.TryGetValue(ma.MemberName, out f))
                {
                    int dst = ctx.AllocSlot();
                    Emit(ctx, ErnOp.GetField, dst, targetSlot, f.ByteOffset, 0, ma.Loc);
                    outType = f.Type;
                    return dst;
                }
                FunctionAst zeroMethod = FindMethod(sym, ma.MemberName, 0);
                if (zeroMethod != null)
                {
                    CompiledFunc cf = CompileMethodOrStatic(sym, zeroMethod, new List<EraType>(), ma.Loc);
                    RecordMethodMetadata(sym, zeroMethod, cf, new List<EraType>());
                    int dst = cf.ReturnType.Id == EraType.VoidId ? -1 : ctx.AllocSlot();
                    ErnInstr ins = MakeInstr(ErnOp.Call, dst, cf.FuncId, 0, 0, ma.Loc);
                    if (MethodUsesInstance(sym, zeroMethod)) ins.Args.Add(targetSlot);
                    ctx.Target.ErnFunc.Instructions.Add(ins);
                    outType = cf.ReturnType;
                    return dst;
                }
            }
            throw new CompilerException("Member '" + ma.MemberName + "' not found on type " + TypeNameOf(targetType), ma.Loc);
        }

        private int LowerMemberCall(LowerContext ctx, MemberCallExpr mc, out EraType outType)
        {
            List<int> argSlots = new List<int>();
            List<EraType> argTypes = new List<EraType>();
            for (int i = 0; i < mc.Args.Count; i++)
            {
                EraType at;
                argSlots.Add(LowerExpr(ctx, mc.Args[i], out at));
                argTypes.Add(at);
            }

            VarExpr typeTarget = mc.Target as VarExpr;
            if (typeTarget != null && !ctx.Locals.ContainsKey(typeTarget.Name) &&
                (ctx.Owner == null || !ctx.Owner.FieldMap.ContainsKey(typeTarget.Name)))
            {
                if (typeTarget.Name == "String")
                {
                    if (mc.MemberName == "fromByte" && argTypes.Count == 1 && argTypes[0].Id == EraType.IntId)
                    {
                        int dst = ctx.AllocSlot();
                        Emit(ctx, ErnOp.StrFromByte, dst, argSlots[0], 0, 0, mc.Loc);
                        outType = EraType.String;
                        return dst;
                    }
                    if (mc.MemberName == "fromInt" && argTypes.Count == 1 && argTypes[0].Id == EraType.IntId)
                    {
                        int dst = ctx.AllocSlot();
                        Emit(ctx, ErnOp.IntToStr, dst, argSlots[0], 0, 0, mc.Loc);
                        outType = EraType.String;
                        return dst;
                    }
                    throw new CompilerException("Unknown static String method '" + mc.MemberName + "'", mc.Loc);
                }

                TypeSymbol staticType;
                if (_typesByName.TryGetValue(typeTarget.Name, out staticType))
                {
                    FunctionAst staticMethod = FindMethod(staticType, mc.MemberName, argSlots.Count);
                    if (staticMethod == null)
                    {
                        throw new CompilerException("Type '" + staticType.Ast.Name + "' has no function '" + mc.MemberName + "' taking " + argSlots.Count + " argument(s)", mc.Loc);
                    }
                    if (MethodUsesInstance(staticType, staticMethod))
                    {
                        throw new CompilerException("Method '" + mc.MemberName + "' on type '" + staticType.Ast.Name + "' requires an instance", mc.Loc);
                    }
                    CompiledFunc cf = CompileMethodOrStatic(staticType, staticMethod, argTypes, mc.Loc);
                    RecordMethodMetadata(staticType, staticMethod, cf, argTypes);
                    int dst = cf.ReturnType.Id == EraType.VoidId ? -1 : ctx.AllocSlot();
                    ErnInstr ins = MakeInstr(ErnOp.Call, dst, cf.FuncId, 0, 0, mc.Loc);
                    ins.Args.AddRange(argSlots);
                    ctx.Target.ErnFunc.Instructions.Add(ins);
                    outType = cf.ReturnType;
                    return dst;
                }
            }

            EraType targetType;
            int targetSlot = LowerExpr(ctx, mc.Target, out targetType);

            if (targetType.Id == EraType.StringId)
            {
                return LowerStringMethod(ctx, targetSlot, mc.MemberName, argSlots, argTypes, mc.Loc, out outType);
            }
            if (targetType.Id == EraType.ListId)
            {
                return LowerListMethod(ctx, mc.Target, targetSlot, targetType, mc.MemberName, argSlots, argTypes, mc.Loc, out outType);
            }
            if (targetType.IsObject)
            {
                TypeSymbol sym = _typesById[targetType.Id];
                FunctionAst m = FindMethod(sym, mc.MemberName, argSlots.Count);
                if (m == null)
                {
                    throw new CompilerException("Method '" + mc.MemberName + "' taking " + argSlots.Count + " arg(s) not found on type '" + sym.Ast.Name + "'", mc.Loc);
                }
                CompiledFunc cf = CompileMethodOrStatic(sym, m, argTypes, mc.Loc);
                RecordMethodMetadata(sym, m, cf, argTypes);
                int dst = cf.ReturnType.Id == EraType.VoidId ? -1 : ctx.AllocSlot();
                ErnInstr ins = MakeInstr(ErnOp.Call, dst, cf.FuncId, 0, 0, mc.Loc);
                if (MethodUsesInstance(sym, m)) ins.Args.Add(targetSlot);
                ins.Args.AddRange(argSlots);
                ctx.Target.ErnFunc.Instructions.Add(ins);
                outType = cf.ReturnType;
                return dst;
            }

            throw new CompilerException("Cannot invoke method '" + mc.MemberName + "' on type " + TypeNameOf(targetType), mc.Loc);
        }

        private int LowerStringMethod(LowerContext ctx, int strSlot, string name, List<int> argSlots, List<EraType> argTypes, SourceLoc loc, out EraType outType)
        {
            int dst = ctx.AllocSlot();
            if (name == "byteAt" && argTypes.Count == 1 && argTypes[0].Id == EraType.IntId)
            {
                Emit(ctx, ErnOp.StrByteAt, dst, strSlot, argSlots[0], 0, loc);
                outType = EraType.Int;
                return dst;
            }
            if (name == "slice" && argTypes.Count == 2 && argTypes[0].Id == EraType.IntId && argTypes[1].Id == EraType.IntId)
            {
                Emit(ctx, ErnOp.StrSlice, dst, strSlot, argSlots[0], argSlots[1], loc);
                outType = EraType.String;
                return dst;
            }
            if (name == "indexOf" && argTypes.Count == 1 && argTypes[0].Id == EraType.StringId)
            {
                Emit(ctx, ErnOp.StrIndexOf, dst, strSlot, argSlots[0], 0, loc);
                outType = EraType.Int;
                return dst;
            }
            if (name == "contains" && argTypes.Count == 1 && argTypes[0].Id == EraType.StringId)
            {
                int idx = ctx.AllocSlot();
                int zero = ctx.AllocSlot();
                Emit(ctx, ErnOp.StrIndexOf, idx, strSlot, argSlots[0], 0, loc);
                Emit(ctx, ErnOp.ConstI64, zero, _ern.AddIntConst(0), 0, 0, loc);
                Emit(ctx, ErnOp.CmpGe, dst, idx, zero, 0, loc);
                outType = EraType.Bool;
                return dst;
            }
            if (name == "startsWith" && argTypes.Count == 1 && argTypes[0].Id == EraType.StringId)
            {
                int sLen = ctx.AllocSlot();
                int pLen = ctx.AllocSlot();
                int okLen = ctx.AllocSlot();
                int zero = ctx.AllocSlot();
                int sub = ctx.AllocSlot();
                int eq = ctx.AllocSlot();
                int falseLbl = ctx.NewLabel();
                int endLbl = ctx.NewLabel();
                Emit(ctx, ErnOp.StrLen, sLen, strSlot, 0, 0, loc);
                Emit(ctx, ErnOp.StrLen, pLen, argSlots[0], 0, 0, loc);
                Emit(ctx, ErnOp.CmpGe, okLen, sLen, pLen, 0, loc);
                Emit(ctx, ErnOp.JmpIfFalse, 0, okLen, falseLbl, 0, loc);
                Emit(ctx, ErnOp.ConstI64, zero, _ern.AddIntConst(0), 0, 0, loc);
                Emit(ctx, ErnOp.StrSlice, sub, strSlot, zero, pLen, loc);
                Emit(ctx, ErnOp.EqStr, eq, sub, argSlots[0], 0, loc);
                Emit(ctx, ErnOp.Mov, dst, eq, 0, 0, loc);
                Emit(ctx, ErnOp.Jmp, 0, endLbl, 0, 0, loc);
                Emit(ctx, ErnOp.Label, 0, falseLbl, 0, 0, loc);
                Emit(ctx, ErnOp.ConstBool, dst, 0, 0, 0, loc);
                Emit(ctx, ErnOp.Label, 0, endLbl, 0, 0, loc);
                outType = EraType.Bool;
                return dst;
            }
            if (name == "equals" && argTypes.Count == 1 && argTypes[0].Id == EraType.StringId)
            {
                Emit(ctx, ErnOp.EqStr, dst, strSlot, argSlots[0], 0, loc);
                outType = EraType.Bool;
                return dst;
            }
            if (name == "toInt" && argTypes.Count == 0)
            {
                ErnInstr ins = MakeInstr(ErnOp.CallIntrinsic, dst, (int)ErnIntrinsic.StrToInt, 0, 0, loc);
                ins.Args.Add(strSlot);
                ctx.Target.ErnFunc.Instructions.Add(ins);
                outType = EraType.Int;
                return dst;
            }
            throw new CompilerException("Unknown String method '" + name + "' with " + argTypes.Count + " arg(s)", loc);
        }

        private int LowerListMethod(LowerContext ctx, Expr targetExpr, int listSlot, EraType listType, string name, List<int> argSlots, List<EraType> argTypes, SourceLoc loc, out EraType outType)
        {
            int dst = ctx.AllocSlot();
            if (name == "add" && argTypes.Count == 1)
            {
                if (listType.ElemId == 0 && argTypes[0].Id != 0)
                {
                    VarExpr ve = targetExpr as VarExpr;
                    if (ve != null && ctx.Locals.ContainsKey(ve.Name))
                    {
                        ctx.Locals[ve.Name].Type = EraType.ListOf(argTypes[0].Id);
                    }
                }
                else if (listType.ElemId != 0 && listType.ElemId != argTypes[0].Id)
                {
                    throw new CompilerException("List<" + TypeNameOf(new EraType(listType.ElemId, 0)) + "> cannot add " + TypeNameOf(argTypes[0]), loc);
                }
                Emit(ctx, ErnOp.ListAdd, dst, listSlot, argSlots[0], 0, loc);
                outType = EraType.Int;
                return dst;
            }
            if (name == "get" && argTypes.Count == 1 && argTypes[0].Id == EraType.IntId)
            {
                Emit(ctx, ErnOp.ListGet, dst, listSlot, argSlots[0], 0, loc);
                outType = listType.ElemId != 0 ? new EraType(listType.ElemId, 0) : EraType.Int;
                return dst;
            }
            if (name == "set" && argTypes.Count == 2 && argTypes[0].Id == EraType.IntId)
            {
                if (listType.ElemId != 0 && listType.ElemId != argTypes[1].Id)
                {
                    throw new CompilerException("List<" + TypeNameOf(new EraType(listType.ElemId, 0)) + "> cannot set " + TypeNameOf(argTypes[1]), loc);
                }
                Emit(ctx, ErnOp.ListSet, dst, listSlot, argSlots[0], argSlots[1], loc);
                outType = argTypes[1];
                return dst;
            }
            if (name == "contains" && argTypes.Count == 1)
            {
                // Lower list.contains(item) directly as loop over ListLen + ListGet
                int len = ctx.AllocSlot();
                int idx = ctx.AllocSlot();
                int one = ctx.AllocSlot();
                int cond = ctx.AllocSlot();
                int elem = ctx.AllocSlot();
                int eq = ctx.AllocSlot();
                int loopLbl = ctx.NewLabel();
                int nextLbl = ctx.NewLabel();
                int foundLbl = ctx.NewLabel();
                int endLbl = ctx.NewLabel();

                Emit(ctx, ErnOp.ListLen, len, listSlot, 0, 0, loc);
                Emit(ctx, ErnOp.ConstI64, idx, _ern.AddIntConst(0), 0, 0, loc);
                Emit(ctx, ErnOp.ConstI64, one, _ern.AddIntConst(1), 0, 0, loc);
                Emit(ctx, ErnOp.Label, 0, loopLbl, 0, 0, loc);
                Emit(ctx, ErnOp.CmpLt, cond, idx, len, 0, loc);
                Emit(ctx, ErnOp.JmpIfFalse, 0, cond, endLbl, 0, loc);
                Emit(ctx, ErnOp.ListGet, elem, listSlot, idx, 0, loc);
                Emit(ctx, argTypes[0].Id == EraType.StringId ? ErnOp.EqStr : ErnOp.CmpEq, eq, elem, argSlots[0], 0, loc);
                Emit(ctx, ErnOp.JmpIfFalse, 0, eq, nextLbl, 0, loc);
                Emit(ctx, ErnOp.ConstBool, dst, 1, 0, 0, loc);
                Emit(ctx, ErnOp.Jmp, 0, foundLbl, 0, 0, loc);
                Emit(ctx, ErnOp.Label, 0, nextLbl, 0, 0, loc);
                Emit(ctx, ErnOp.AddI64, idx, idx, one, 0, loc);
                Emit(ctx, ErnOp.Jmp, 0, loopLbl, 0, 0, loc);
                Emit(ctx, ErnOp.Label, 0, endLbl, 0, 0, loc);
                Emit(ctx, ErnOp.ConstBool, dst, 0, 0, 0, loc);
                Emit(ctx, ErnOp.Label, 0, foundLbl, 0, 0, loc);
                outType = EraType.Bool;
                return dst;
            }
            throw new CompilerException("Unknown List method '" + name + "' with " + argTypes.Count + " arg(s)", loc);
        }

        private bool TryResolveIntrinsic(string name, List<EraType> args, SourceLoc loc, out ErnIntrinsic intr, out EraType ret)
        {
            intr = 0; ret = EraType.Void;
            if (!name.StartsWith("_", StringComparison.Ordinal)) return false;

            if (name == "_io_read_byte" && args.Count == 0) { intr = ErnIntrinsic.IoReadByte; ret = EraType.Int; return true; }
            if (name == "_io_write_byte" && args.Count == 1) { intr = ErnIntrinsic.IoWriteByte; ret = EraType.Int; return true; }
            if (name == "_io_write_str" && args.Count == 1) { intr = ErnIntrinsic.IoWriteStr; ret = EraType.Int; return true; }
            if (name == "_system_exit" && args.Count == 1) { intr = ErnIntrinsic.SystemExit; ret = EraType.Void; return true; }
            if (name == "_system_clock_micros" && args.Count == 0) { intr = ErnIntrinsic.SystemClockMicros; ret = EraType.Int; return true; }
            if (name == "_system_read_file" && args.Count == 1) { intr = ErnIntrinsic.SystemReadFileText; ret = EraType.String; return true; }
            if (name == "_system_write_bytes" && args.Count == 2) { intr = ErnIntrinsic.SystemWriteFileBytes; ret = EraType.Int; return true; }
            if (name == "_system_arg_count" && args.Count == 0) { intr = ErnIntrinsic.SystemArgCount; ret = EraType.Int; return true; }
            if (name == "_system_arg_get" && args.Count == 1) { intr = ErnIntrinsic.SystemArgGet; ret = EraType.String; return true; }
            if (name == "_system_get_env" && args.Count == 1) { intr = ErnIntrinsic.SystemGetEnv; ret = EraType.String; return true; }
            if (name == "_system_file_exists" && args.Count == 1) { intr = ErnIntrinsic.SystemFileExists; ret = EraType.Bool; return true; }
            if (name == "_net_listen" && args.Count == 1) { intr = ErnIntrinsic.NetListen; ret = EraType.Int; return true; }
            if (name == "_net_accept" && args.Count == 1) { intr = ErnIntrinsic.NetAccept; ret = EraType.Int; return true; }
            if (name == "_net_recv_str" && args.Count == 1) { intr = ErnIntrinsic.NetRecvStr; ret = EraType.String; return true; }
            if (name == "_net_send_str" && args.Count == 2) { intr = ErnIntrinsic.NetSendStr; ret = EraType.Int; return true; }
            if (name == "_net_close" && args.Count == 1) { intr = ErnIntrinsic.NetClose; ret = EraType.Int; return true; }

            if (name == "_type_count" && args.Count == 0) { intr = ErnIntrinsic.TypeCount; ret = EraType.Int; return true; }
            if (name == "_type_name" && args.Count == 1) { intr = ErnIntrinsic.TypeName; ret = EraType.String; return true; }
            if (name == "_type_is_service" && args.Count == 1) { intr = ErnIntrinsic.TypeIsService; ret = EraType.Bool; return true; }
            if (name == "_type_new_default" && args.Count == 1) { intr = ErnIntrinsic.TypeNewDefault; ret = EraType.Int; return true; }
            if (name == "_type_method_count" && args.Count == 1) { intr = ErnIntrinsic.TypeMethodCount; ret = EraType.Int; return true; }
            if (name == "_type_method_name" && args.Count == 2) { intr = ErnIntrinsic.TypeMethodName; ret = EraType.String; return true; }
            if (name == "_type_method_param_count" && args.Count == 2) { intr = ErnIntrinsic.TypeMethodParamCount; ret = EraType.Int; return true; }
            if (name == "_type_method_param_name" && args.Count == 3) { intr = ErnIntrinsic.TypeMethodParamName; ret = EraType.String; return true; }
            if (name == "_type_method_param_type" && args.Count == 3) { intr = ErnIntrinsic.TypeMethodParamType; ret = EraType.Int; return true; }
            if (name == "_type_method_return_type" && args.Count == 2) { intr = ErnIntrinsic.TypeMethodReturnType; ret = EraType.Int; return true; }
            if (name == "_type_method_invoke" && args.Count == 4) { intr = ErnIntrinsic.TypeMethodInvoke; ret = EraType.Int; return true; }
            if (name == "_type_field_count" && args.Count == 1) { intr = ErnIntrinsic.TypeFieldCount; ret = EraType.Int; return true; }
            if (name == "_type_field_name" && args.Count == 2) { intr = ErnIntrinsic.TypeFieldName; ret = EraType.String; return true; }
            if (name == "_type_field_type" && args.Count == 2) { intr = ErnIntrinsic.TypeFieldType; ret = EraType.Int; return true; }
            if (name == "_obj_type_id" && args.Count == 1) { intr = ErnIntrinsic.ObjTypeId; ret = EraType.Int; return true; }
            if (name == "_obj_read_field" && args.Count == 2) { intr = ErnIntrinsic.ObjReadFieldByIndex; ret = EraType.Int; return true; }
            if (name == "_str_to_int" && args.Count == 1) { intr = ErnIntrinsic.StrToInt; ret = EraType.Int; return true; }
            if (name == "_raw_as_str" && args.Count == 1) { intr = ErnIntrinsic.RawAsStr; ret = EraType.String; return true; }
            if (name == "_str_as_raw" && args.Count == 1) { intr = ErnIntrinsic.StrAsRaw; ret = EraType.Int; return true; }

            throw new CompilerException("Unknown internal intrinsic '" + name + "' with " + args.Count + " arg(s)", loc);
        }
    }
}
