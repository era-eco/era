using System;
using System.Collections.Generic;
using Era.M1.Bytecode;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;

namespace Era.M1.Compiler.Sema
{
    public sealed partial class SemanticAnalyzer
    {
        // Shared v1.3 native syscall IDs (matching Era.M1.Bytecode.NativeSyscalls 32..63)
        private const ushort SysStrFromInt = 32;
        private const ushort SysStrFromLong = 33;
        private const ushort SysStrFromFloat = 34;
        private const ushort SysStrFromBool = 35;
        private const ushort SysStrUpper = 36;
        private const ushort SysStrLower = 37;
        private const ushort SysStrTrim = 38;
        private const ushort SysStrReplace = 39;
        private const ushort SysStrIndexOf = 40;
        private const ushort SysStrLastIndexOf = 41;
        private const ushort SysStrSplit = 42;
        private const ushort SysStrToI64 = 43;
        private const ushort SysStrIsF64 = 44;
        private const ushort SysStrToF64 = 45;
        private const ushort SysStrIsI64 = 46;
        private const ushort SysListRemoveAt = 47;
        private const ushort SysListClear = 48;
        private const ushort SysSleepMs = 49;
        private const ushort SysTimeFormatIso = 50;
        private const ushort SysTimeUtcPart = 51;
        private const ushort SysFileIsDir = 52;
        private const ushort SysFileListDir = 53;
        private const ushort SysFileMakeDirs = 54;
        private const ushort SysMathCbrt = 55;
        private const ushort SysMathHypot = 56;
        private const ushort SysMathAsin = 57;
        private const ushort SysMathAcos = 58;
        private const ushort SysMathAtan = 59;
        private const ushort SysNowMillisI64 = 60;
        private const ushort SysNowNanosI64 = 61;
        private const ushort SysStrHashCode = 62;
        private const ushort SysStrToHex = 63;

        private sealed class FunctionSignature
        {
            public int Index;
            public string Name;
            public int Arity;
            public List<EraType> ParamTypes;
            public EraType ReturnType;
            public FunctionDeclNode Decl;
            public TypeSignature OwnerType;
            public ConstructorDeclNode CtorDecl;
            public List<ParamDecl> RawParams;
            public Dictionary<string, EraType> TypeSubst;
            public bool IsStatic;
            public ResolvedFunction PrebuiltLambda;
        }

        private sealed class GenericFunctionTemplate
        {
            public string QualifiedPrefix;
            public FunctionDeclNode Decl;
            public TypeSignature OwnerType;
            public Dictionary<string, EraType> BaseTypeSubst;
            public bool IsStatic;
            public readonly Dictionary<string, FunctionSignature> Instantiations = new Dictionary<string, FunctionSignature>(StringComparer.Ordinal);
        }

        private sealed class FieldSignature
        {
            public int Index;
            public string Name;
            public EraType Type;
            public SourceSpan Span;
        }

        private sealed class StaticFieldSignature
        {
            public string Name;
            public EraType Type;
            public ResolvedExpr ConstantValue;
        }

        private sealed class TypeSignature
        {
            public int TypeId;
            public string Name;
            public string TemplateBaseName;
            public List<EraType> TemplateArgs;
            public EraType Type;
            public TypeDeclNode Decl;
            public Dictionary<string, EraType> TypeSubst;
            public bool HasInstanceState;
            public bool MembersPopulated;
            public readonly List<FieldSignature> FieldList = new List<FieldSignature>();
            public readonly Dictionary<string, FieldSignature> Fields = new Dictionary<string, FieldSignature>(StringComparer.Ordinal);
            public readonly Dictionary<string, StaticFieldSignature> StaticFields = new Dictionary<string, StaticFieldSignature>(StringComparer.Ordinal);
            public FunctionSignature Constructor;
            public readonly Dictionary<string, FunctionSignature> Methods = new Dictionary<string, FunctionSignature>(StringComparer.Ordinal);
            public readonly Dictionary<string, FunctionSignature> StaticMethods = new Dictionary<string, FunctionSignature>(StringComparer.Ordinal);
            public readonly Dictionary<string, GenericFunctionTemplate> GenericMethods = new Dictionary<string, GenericFunctionTemplate>(StringComparer.Ordinal);
            public readonly Dictionary<string, GenericFunctionTemplate> GenericStaticMethods = new Dictionary<string, GenericFunctionTemplate>(StringComparer.Ordinal);
        }

        private sealed class GenericTypeTemplate
        {
            public TypeDeclNode Decl;
            public readonly Dictionary<string, GenericFunctionTemplate> StaticGenericMethods = new Dictionary<string, GenericFunctionTemplate>(StringComparer.Ordinal);
            public readonly Dictionary<string, FunctionSignature> StaticConcreteMethods = new Dictionary<string, FunctionSignature>(StringComparer.Ordinal);
            public readonly Dictionary<string, StaticFieldSignature> StaticFields = new Dictionary<string, StaticFieldSignature>(StringComparer.Ordinal);
        }

        private sealed class VarSymbol
        {
            public readonly int Slot;
            public readonly EraType Type;

            public VarSymbol(int slot, EraType type)
            {
                Slot = slot;
                Type = type;
            }
        }

        private sealed class CaptureEntry
        {
            public readonly int Index;
            public readonly string Name;
            public readonly EraType Type;
            public readonly ResolvedExpr OuterExpr;

            public CaptureEntry(int index, string name, EraType type, ResolvedExpr outerExpr)
            {
                Index = index;
                Name = name;
                Type = type;
                OuterExpr = outerExpr;
            }
        }

        private sealed class ClosureContext
        {
            public readonly LocalScope EnclosingScope;
            public readonly List<CaptureEntry> Captures = new List<CaptureEntry>();
            public readonly Dictionary<string, CaptureEntry> ByName = new Dictionary<string, CaptureEntry>(StringComparer.Ordinal);
            public readonly List<EraType> InferredReturns = new List<EraType>();

            public ClosureContext(LocalScope enclosingScope)
            {
                EnclosingScope = enclosingScope;
            }
        }

        private sealed class SlotAllocator
        {
            public readonly List<string> Names = new List<string>();
        }

        private sealed class LocalScope
        {
            private readonly LocalScope _parent;
            private readonly SlotAllocator _slots;
            private readonly ClosureContext _closure;
            private readonly Dictionary<string, VarSymbol> _vars = new Dictionary<string, VarSymbol>(StringComparer.Ordinal);

            public LocalScope()
                : this(null, new SlotAllocator(), null)
            {
            }

            private LocalScope(LocalScope parent, SlotAllocator slots, ClosureContext closure)
            {
                _parent = parent;
                _slots = slots;
                _closure = closure;
            }

            public List<string> AllSlotNames { get { return _slots.Names; } }
            public ClosureContext Closure { get { return _closure; } }

            public LocalScope CreateChild()
            {
                return new LocalScope(this, _slots, _closure);
            }

            public LocalScope CreateClosureScope()
            {
                var ctx = new ClosureContext(this);
                var slots = new SlotAllocator();
                slots.Names.Add("__closure_env");
                return new LocalScope(null, slots, ctx);
            }

            public bool ContainsInCurrent(string name)
            {
                return _vars.ContainsKey(name);
            }

            public bool TryResolve(string name, out int slot, out EraType type)
            {
                VarSymbol sym;
                if (_vars.TryGetValue(name, out sym))
                {
                    slot = sym.Slot;
                    type = sym.Type;
                    return true;
                }
                if (_parent != null)
                {
                    return _parent.TryResolve(name, out slot, out type);
                }
                slot = -1;
                type = EraType.Void;
                return false;
            }

            public bool TryResolveWithCapture(string name, SourceSpan span, out ResolvedExpr expr)
            {
                int slot;
                EraType type;
                if (TryResolve(name, out slot, out type))
                {
                    expr = new ResolvedVarExpr(slot, name, type, span);
                    return true;
                }

                if (_closure != null && _closure.EnclosingScope != null)
                {
                    CaptureEntry existing;
                    if (_closure.ByName.TryGetValue(name, out existing))
                    {
                        expr = new ResolvedCaptureExpr(existing.Index, name, existing.Type, span);
                        return true;
                    }

                    ResolvedExpr outerExpr;
                    if (_closure.EnclosingScope.TryResolveWithCapture(name, span, out outerExpr))
                    {
                        int capIdx = _closure.Captures.Count;
                        var entry = new CaptureEntry(capIdx, name, outerExpr.Type, outerExpr);
                        _closure.Captures.Add(entry);
                        _closure.ByName.Add(name, entry);
                        expr = new ResolvedCaptureExpr(capIdx, name, outerExpr.Type, span);
                        return true;
                    }
                }

                expr = null;
                return false;
            }

            public bool ExistsInEnclosingClosure(string name)
            {
                if (_closure == null || _closure.EnclosingScope == null) return false;
                ResolvedExpr unused;
                return _closure.EnclosingScope.TryResolveWithCapture(name, default(SourceSpan), out unused);
            }

            public int Declare(string name, EraType type)
            {
                int slot = _slots.Names.Count;
                _slots.Names.Add(name);
                _vars.Add(name, new VarSymbol(slot, type));
                return slot;
            }
        }

        private readonly Dictionary<string, FunctionSignature> _functions;
        private readonly Dictionary<string, GenericFunctionTemplate> _genericFunctions;
        private readonly List<FunctionSignature> _functionList;
        private readonly Dictionary<string, TypeSignature> _typesByName;
        private readonly Dictionary<string, GenericTypeTemplate> _typeTemplates;
        private readonly List<TypeSignature> _typeList;
        private readonly List<ResolvedTypeDecl> _resolvedTypeDecls;

        private SemanticAnalyzer()
        {
            _functions = new Dictionary<string, FunctionSignature>(StringComparer.Ordinal);
            _genericFunctions = new Dictionary<string, GenericFunctionTemplate>(StringComparer.Ordinal);
            _functionList = new List<FunctionSignature>();
            _typesByName = new Dictionary<string, TypeSignature>(StringComparer.Ordinal);
            _typeTemplates = new Dictionary<string, GenericTypeTemplate>(StringComparer.Ordinal);
            _typeList = new List<TypeSignature>();
            _resolvedTypeDecls = new List<ResolvedTypeDecl>();
        }

        public static ResolvedProgram Analyze(ProgramNode program)
        {
            if (program == null) throw new ArgumentNullException("program");
            var analyzer = new SemanticAnalyzer();
            return analyzer.AnalyzeProgram(program);
        }

        private ResolvedProgram AnalyzeProgram(ProgramNode program)
        {
            // Pass 1a: register concrete types and generic type templates.
            for (int i = 0; i < program.Types.Count; i++)
            {
                TypeDeclNode td = program.Types[i];
                if (_typesByName.ContainsKey(td.Name) || _typeTemplates.ContainsKey(td.Name))
                {
                    throw new SemanticException(string.Format("Duplicate type declaration '{0}'", td.Name), td.Span);
                }

                if (td.TypeParams.Count > 0)
                {
                    var tpl = new GenericTypeTemplate();
                    tpl.Decl = td;
                    _typeTemplates.Add(td.Name, tpl);
                }
                else
                {
                    var ts = new TypeSignature();
                    ts.TypeId = _typeList.Count;
                    ts.Name = td.Name;
                    ts.TemplateBaseName = td.Name;
                    ts.TemplateArgs = new List<EraType>();
                    ts.Type = EraType.Object(ts.TypeId, td.Name);
                    ts.Decl = td;
                    ts.TypeSubst = new Dictionary<string, EraType>(StringComparer.Ordinal);
                    _typesByName.Add(td.Name, ts);
                    _typeList.Add(ts);
                    _resolvedTypeDecls.Add(null);
                }
            }

            // Pass 1b: register top-level functions (both concrete and generic).
            for (int i = 0; i < program.Functions.Count; i++)
            {
                FunctionDeclNode fn = program.Functions[i];
                if (_typesByName.ContainsKey(fn.Name) || _typeTemplates.ContainsKey(fn.Name))
                {
                    throw new SemanticException(string.Format("Function '{0}' conflicts with type '{0}'", fn.Name), fn.Span);
                }
                if (_functions.ContainsKey(fn.Name) || _genericFunctions.ContainsKey(fn.Name))
                {
                    throw new SemanticException(string.Format("Duplicate function declaration '{0}'", fn.Name), fn.Span);
                }
                if (fn.Params.Count > 255)
                {
                    throw new SemanticException(string.Format("Function '{0}' has {1} parameters, exceeding the maximum arity of 255", fn.Name, fn.Params.Count), fn.Span);
                }

                if (fn.TypeParams.Count > 0)
                {
                    var gFn = new GenericFunctionTemplate();
                    gFn.QualifiedPrefix = fn.Name;
                    gFn.Decl = fn;
                    gFn.BaseTypeSubst = new Dictionary<string, EraType>(StringComparer.Ordinal);
                    gFn.IsStatic = false;
                    _genericFunctions.Add(fn.Name, gFn);
                }
                else
                {
                    EraType retType = ParseTypeRef(fn.ReturnTypeRef, true, null);
                    EraType defaultUntyped = (fn.HasExplicitReturnType && retType.IsNumeric) ? retType : EraType.Int32;
                    var paramTypes = ResolveParamTypes(fn.Params, fn.Name, false, null, defaultUntyped);
                    var sig = RegisterConcreteFunction(fn.Name, paramTypes, retType, fn, null, null, fn.Params, null, false);
                    _functions.Add(fn.Name, sig);
                }
            }

            // Pass 1c: populate concrete types and static members on generic templates.
            for (int t = 0; t < _typeList.Count; t++)
            {
                PopulateTypeMembers(_typeList[t]);
            }
            foreach (KeyValuePair<string, GenericTypeTemplate> kv in _typeTemplates)
            {
                PopulateGenericTemplateStaticMembers(kv.Value);
            }

            // Parameter shadowing check against top-level functions.
            for (int i = 0; i < _functionList.Count; i++)
            {
                CheckParamFunctionShadowing(_functionList[i]);
            }

            // Pass 2 & Pass 3 worklist: analyze functions dynamically as generic/lambda specializations get registered.
            var resolvedFunctions = new List<ResolvedFunction>();
            int nextFnIdx = 0;
            while (nextFnIdx < _functionList.Count)
            {
                FunctionSignature sig = _functionList[nextFnIdx];
                if (sig.PrebuiltLambda != null)
                {
                    resolvedFunctions.Add(sig.PrebuiltLambda);
                }
                else
                {
                    CheckParamFunctionShadowing(sig);
                    resolvedFunctions.Add(AnalyzeFunction(sig));
                }
                nextFnIdx++;
            }

            // Analyze top-level statements and finalize any late generic/lambda specializations generated by top-level code.
            var topScope = new LocalScope();
            bool topTerminates;
            var resolvedTopLevel = AnalyzeBlock(program.TopLevelStatements, topScope, false, EraType.Void, null, null, null, 0, out topTerminates);

            while (nextFnIdx < _functionList.Count)
            {
                FunctionSignature sig = _functionList[nextFnIdx];
                if (sig.PrebuiltLambda != null)
                {
                    resolvedFunctions.Add(sig.PrebuiltLambda);
                }
                else
                {
                    CheckParamFunctionShadowing(sig);
                    resolvedFunctions.Add(AnalyzeFunction(sig));
                }
                nextFnIdx++;
            }

            // Discover entry point 'function main' across top-level AND all declared non-generic types.
            var mainCandidates = new List<FunctionSignature>();
            FunctionSignature topMain;
            if (_functions.TryGetValue("main", out topMain))
            {
                mainCandidates.Add(topMain);
            }
            for (int t = 0; t < _typeList.Count; t++)
            {
                TypeSignature ts = _typeList[t];
                if (ts.TemplateArgs != null && ts.TemplateArgs.Count > 0) continue;
                FunctionSignature typeMain;
                if (ts.StaticMethods.TryGetValue("main", out typeMain))
                {
                    mainCandidates.Add(typeMain);
                }
                else if (ts.Methods.TryGetValue("main", out typeMain))
                {
                    mainCandidates.Add(typeMain);
                }
            }

            if (mainCandidates.Count > 1)
            {
                throw new SemanticException(
                    "Multiple 'main' entry points declared; a program may define at most one 'function main'",
                    mainCandidates[1].Decl.Span);
            }

            FunctionSignature mainSig = mainCandidates.Count == 1 ? mainCandidates[0] : null;
            bool hasMain = mainSig != null;
            if (hasMain && mainSig.Arity != 0)
            {
                throw new SemanticException(
                    string.Format("Entry function 'main' must take 0 arguments, found {0}", mainSig.Arity),
                    mainSig.Decl.Span);
            }

            int entryFuncIndex;
            if (resolvedTopLevel.Count > 0)
            {
                if (hasMain)
                {
                    var callMain = new ResolvedCallExpr(
                        mainSig.Index,
                        mainSig.Name,
                        new List<ResolvedExpr>(),
                        mainSig.ReturnType,
                        mainSig.Decl.Span);
                    resolvedTopLevel.Add(new ResolvedExprStmt(callMain, mainSig.Decl.Span));
                }

                var entryFn = new ResolvedFunction(
                    resolvedFunctions.Count,
                    string.Empty,
                    0,
                    new List<EraType>(),
                    EraType.Void,
                    topScope.AllSlotNames.Count,
                    topScope.AllSlotNames,
                    resolvedTopLevel,
                    true,
                    program.Span);
                resolvedFunctions.Add(entryFn);
                entryFuncIndex = entryFn.Index;
            }
            else if (hasMain)
            {
                entryFuncIndex = mainSig.Index;
            }
            else
            {
                entryFuncIndex = -1;
            }

            return new ResolvedProgram(_resolvedTypeDecls, resolvedFunctions, entryFuncIndex);
        }

        private FunctionSignature RegisterConcreteFunction(
            string name,
            List<EraType> paramTypes,
            EraType returnType,
            FunctionDeclNode decl,
            TypeSignature ownerType,
            ConstructorDeclNode ctorDecl,
            List<ParamDecl> rawParams,
            Dictionary<string, EraType> typeSubst,
            bool isStatic)
        {
            var sig = new FunctionSignature();
            sig.Index = _functionList.Count;
            sig.Name = name;
            sig.Arity = paramTypes.Count;
            sig.ParamTypes = paramTypes;
            sig.ReturnType = returnType;
            sig.Decl = decl;
            sig.OwnerType = ownerType;
            sig.CtorDecl = ctorDecl;
            sig.RawParams = rawParams;
            sig.TypeSubst = typeSubst;
            sig.IsStatic = isStatic;
            _functionList.Add(sig);
            return sig;
        }

        private void CheckParamFunctionShadowing(FunctionSignature sig)
        {
            if (sig.RawParams == null) return;
            for (int p = 0; p < sig.RawParams.Count; p++)
            {
                ParamDecl param = sig.RawParams[p];
                if (_functions.ContainsKey(param.Name))
                {
                    throw new SemanticException(
                        string.Format("Parameter '{0}' in function '{1}' cannot shadow function '{0}'", param.Name, sig.Name),
                        param.Span);
                }
            }
        }

        private void PopulateTypeMembers(TypeSignature ts)
        {
            if (ts.MembersPopulated) return;
            ts.MembersPopulated = true;

            TypeDeclNode td = ts.Decl;
            Dictionary<string, EraType> subst = ts.TypeSubst;
            ts.HasInstanceState = td.Fields.Count > 0 || td.Constructors.Count > 0;
            var resolvedFields = new List<ResolvedFieldDecl>(td.Fields.Count);

            for (int f = 0; f < td.Fields.Count; f++)
            {
                FieldDeclNode field = td.Fields[f];
                if (string.Equals(field.Name, "this", StringComparison.Ordinal))
                {
                    throw new SemanticException("Keyword 'this' is reserved for future use", field.Span);
                }
                if (ts.Fields.ContainsKey(field.Name))
                {
                    throw new SemanticException(string.Format("Duplicate field '{0}' in type '{1}'", field.Name, td.Name), field.Span);
                }
                EraType fType = ParseTypeRef(field.TypeRef, false, subst);
                var fSig = new FieldSignature();
                fSig.Index = ts.FieldList.Count;
                fSig.Name = field.Name;
                fSig.Type = fType;
                fSig.Span = field.Span;
                ts.Fields.Add(field.Name, fSig);
                ts.FieldList.Add(fSig);
                resolvedFields.Add(new ResolvedFieldDecl(fSig.Index, fSig.Name, fSig.Type, fSig.Span));
            }

            _resolvedTypeDecls[ts.TypeId] = new ResolvedTypeDecl(ts.TypeId, ts.Name, ts.Type, resolvedFields, td.Span);

            for (int s = 0; s < td.StaticFields.Count; s++)
            {
                StaticFieldDeclNode sf = td.StaticFields[s];
                if (ts.StaticFields.ContainsKey(sf.Name) || ts.Fields.ContainsKey(sf.Name))
                {
                    throw new SemanticException(string.Format("Duplicate constant/field '{0}' in type '{1}'", sf.Name, td.Name), sf.Span);
                }
                EraType sfType = ParseTypeRef(sf.TypeRef, false, subst);
                ResolvedExpr constVal = EvaluateStaticConstantExpr(sf.Value, sfType, ts.Name, sf.Name);
                ts.StaticFields.Add(sf.Name, new StaticFieldSignature { Name = sf.Name, Type = sfType, ConstantValue = constVal });
            }

            if (td.Constructors.Count > 1)
            {
                throw new SemanticException(string.Format("Type '{0}' can declare at most one constructor", td.Name), td.Constructors[1].Span);
            }
            if (td.Constructors.Count == 1)
            {
                ConstructorDeclNode ctor = td.Constructors[0];
                if (ctor.Params.Count > 254)
                {
                    throw new SemanticException(string.Format("Constructor on '{0}' has too many parameters (max 254)", td.Name), ctor.Span);
                }
                List<EraType> ctorUserParams = ResolveConstructorParamTypes(ts, ctor, subst);
                var allParams = new List<EraType>(1 + ctorUserParams.Count);
                allParams.Add(ts.Type);
                allParams.AddRange(ctorUserParams);
                ts.Constructor = RegisterConcreteFunction(ts.Name + "::new", allParams, EraType.Void, null, ts, ctor, ctor.Params, subst, false);
            }

            for (int m = 0; m < td.Methods.Count; m++)
            {
                FunctionDeclNode method = td.Methods[m];
                bool isMainEntryCandidate = string.Equals(method.Name, "main", StringComparison.Ordinal)
                    && method.Params.Count == 0
                    && td.TypeParams.Count == 0;
                bool effectiveStatic = method.IsStatic || (!ts.HasInstanceState && td.TypeParams.Count == 0) || isMainEntryCandidate;
                if (ts.Methods.ContainsKey(method.Name) || ts.StaticMethods.ContainsKey(method.Name) ||
                    ts.GenericMethods.ContainsKey(method.Name) || ts.GenericStaticMethods.ContainsKey(method.Name))
                {
                    throw new SemanticException(string.Format("Duplicate method '{0}' in type '{1}'", method.Name, ts.Name), method.Span);
                }
                if (ts.Fields.ContainsKey(method.Name) || ts.StaticFields.ContainsKey(method.Name))
                {
                    throw new SemanticException(string.Format("Method '{0}' conflicts with field '{0}' in type '{1}'", method.Name, ts.Name), method.Span);
                }

                if (method.TypeParams.Count > 0)
                {
                    var tpl = new GenericFunctionTemplate();
                    tpl.QualifiedPrefix = ts.Name + "::" + method.Name;
                    tpl.Decl = method;
                    tpl.OwnerType = ts;
                    tpl.BaseTypeSubst = subst;
                    tpl.IsStatic = effectiveStatic;
                    if (effectiveStatic) ts.GenericStaticMethods.Add(method.Name, tpl);
                    else ts.GenericMethods.Add(method.Name, tpl);
                }
                else
                {
                    int maxParams = effectiveStatic ? 255 : 254;
                    if (method.Params.Count > maxParams)
                    {
                        throw new SemanticException(string.Format("Method '{0}.{1}' exceeds maximum parameter count", ts.Name, method.Name), method.Span);
                    }
                    EraType retType = ParseTypeRef(method.ReturnTypeRef, true, subst);
                    EraType defaultUntyped = (method.HasExplicitReturnType && retType.IsNumeric) ? retType : EraType.Int32;
                    List<EraType> userParams = ResolveParamTypes(method.Params, ts.Name + "." + method.Name, !effectiveStatic, subst, defaultUntyped);
                    if (effectiveStatic)
                    {
                        var mSig = RegisterConcreteFunction(ts.Name + "::" + method.Name, userParams, retType, method, ts, null, method.Params, subst, true);
                        ts.StaticMethods.Add(method.Name, mSig);
                    }
                    else
                    {
                        var allParams = new List<EraType>(1 + userParams.Count);
                        allParams.Add(ts.Type);
                        allParams.AddRange(userParams);
                        var mSig = RegisterConcreteFunction(ts.Name + "::" + method.Name, allParams, retType, method, ts, null, method.Params, subst, false);
                        ts.Methods.Add(method.Name, mSig);
                    }
                }
            }
        }

        private List<EraType> ResolveConstructorParamTypes(TypeSignature ts, ConstructorDeclNode ctor, Dictionary<string, EraType> typeSubst)
        {
            var setMap = CollectConstructorParamFieldMap(ctor.Body);
            var seenParams = new HashSet<string>(StringComparer.Ordinal);
            var paramTypes = new List<EraType>(ctor.Params.Count);
            string label = ts.Name + " constructor";

            for (int p = 0; p < ctor.Params.Count; p++)
            {
                ParamDecl param = ctor.Params[p];
                if (string.Equals(param.Name, "this", StringComparison.Ordinal))
                {
                    throw new SemanticException("Keyword 'this' is reserved for future use", param.Span);
                }
                if (!seenParams.Add(param.Name))
                {
                    throw new SemanticException(string.Format("Duplicate parameter '{0}' in function '{1}'", param.Name, label), param.Span);
                }

                if (param.HasExplicitType)
                {
                    paramTypes.Add(ParseTypeRef(param.TypeRef, false, typeSubst));
                }
                else
                {
                    string targetFieldName;
                    FieldSignature fieldSig;
                    if (setMap.TryGetValue(param.Name, out targetFieldName) && ts.Fields.TryGetValue(targetFieldName, out fieldSig))
                    {
                        paramTypes.Add(fieldSig.Type);
                    }
                    else if (ts.Fields.TryGetValue(param.Name, out fieldSig))
                    {
                        paramTypes.Add(fieldSig.Type);
                    }
                    else
                    {
                        paramTypes.Add(EraType.Int32);
                    }
                }
            }

            return paramTypes;
        }

        private static Dictionary<string, string> CollectConstructorParamFieldMap(List<StmtNode> stmts)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            CollectSetFieldMatches(stmts, map);
            return map;
        }

        private static void CollectSetFieldMatches(List<StmtNode> stmts, Dictionary<string, string> paramToField)
        {
            if (stmts == null) return;
            for (int i = 0; i < stmts.Count; i++)
            {
                StmtNode s = stmts[i];
                if (s is SetFieldStmt)
                {
                    var sf = (SetFieldStmt)s;
                    var id = sf.Value as IdentExpr;
                    if (id != null && !paramToField.ContainsKey(id.Name))
                    {
                        paramToField[id.Name] = sf.FieldName;
                    }
                }
                else if (s is IfStmt)
                {
                    var ifs = (IfStmt)s;
                    CollectSetFieldMatches(ifs.ThenBody, paramToField);
                    CollectSetFieldMatches(ifs.ElseBody, paramToField);
                }
                else if (s is LoopStmt)
                {
                    CollectSetFieldMatches(((LoopStmt)s).Body, paramToField);
                }
            }
        }

        private static TypeRefNode InferConstructorParamTypeRef(TypeDeclNode td, ConstructorDeclNode ctor, ParamDecl param, Dictionary<string, string> paramToField)
        {
            if (param.HasExplicitType && param.TypeRef != null)
            {
                return param.TypeRef;
            }
            string fieldName;
            if (!paramToField.TryGetValue(param.Name, out fieldName))
            {
                fieldName = param.Name;
            }
            for (int i = 0; i < td.Fields.Count; i++)
            {
                if (string.Equals(td.Fields[i].Name, fieldName, StringComparison.Ordinal))
                {
                    return td.Fields[i].TypeRef;
                }
            }
            return new TypeRefNode("int", param.Span);
        }

        private void PopulateGenericTemplateStaticMembers(GenericTypeTemplate tpl)
        {
            TypeDeclNode td = tpl.Decl;
            for (int s = 0; s < td.StaticFields.Count; s++)
            {
                StaticFieldDeclNode sf = td.StaticFields[s];
                EraType sfType = ParseTypeRef(sf.TypeRef, false, null);
                ResolvedExpr constVal = EvaluateStaticConstantExpr(sf.Value, sfType, td.Name, sf.Name);
                tpl.StaticFields.Add(sf.Name, new StaticFieldSignature { Name = sf.Name, Type = sfType, ConstantValue = constVal });
            }

            for (int m = 0; m < td.Methods.Count; m++)
            {
                FunctionDeclNode method = td.Methods[m];
                if (!method.IsStatic) continue;
                if (method.TypeParams.Count > 0)
                {
                    var mTpl = new GenericFunctionTemplate();
                    mTpl.QualifiedPrefix = td.Name + "::" + method.Name;
                    mTpl.Decl = method;
                    mTpl.OwnerType = null;
                    mTpl.BaseTypeSubst = new Dictionary<string, EraType>(StringComparer.Ordinal);
                    mTpl.IsStatic = true;
                    tpl.StaticGenericMethods.Add(method.Name, mTpl);
                }
                else
                {
                    EraType retType = ParseTypeRef(method.ReturnTypeRef, true, null);
                    EraType defaultUntyped = (method.HasExplicitReturnType && retType.IsNumeric) ? retType : EraType.Int32;
                    List<EraType> userParams = ResolveParamTypes(method.Params, td.Name + "." + method.Name, false, null, defaultUntyped);
                    var mSig = RegisterConcreteFunction(td.Name + "::" + method.Name, userParams, retType, method, null, null, method.Params, null, true);
                    tpl.StaticConcreteMethods.Add(method.Name, mSig);
                }
            }
        }

        private static ResolvedExpr EvaluateStaticConstantExpr(ExprNode expr, EraType expectedType, string typeName, string fieldName)
        {
            if (expr is IntLiteralExpr)
            {
                int v = ((IntLiteralExpr)expr).Value;
                if (expectedType == EraType.Int32) return new ResolvedInt32Expr(v, expr.Span);
                if (expectedType == EraType.Int64) return new ResolvedInt64Expr((long)v, expr.Span);
                if (expectedType == EraType.Float32) return new ResolvedFloat32Expr((float)v, expr.Span);
                if (expectedType == EraType.Double) return new ResolvedNumberExpr((double)v, expr.Span);
            }
            if (expr is LongLiteralExpr)
            {
                long v = ((LongLiteralExpr)expr).Value;
                if (expectedType == EraType.Int64) return new ResolvedInt64Expr(v, expr.Span);
                if (expectedType == EraType.Double) return new ResolvedNumberExpr((double)v, expr.Span);
            }
            if (expr is FloatLiteralExpr)
            {
                float v = ((FloatLiteralExpr)expr).Value;
                if (expectedType == EraType.Float32) return new ResolvedFloat32Expr(v, expr.Span);
                if (expectedType == EraType.Double) return new ResolvedNumberExpr((double)v, expr.Span);
            }
            if (expr is NumberLiteralExpr && expectedType == EraType.Double)
            {
                return new ResolvedNumberExpr(((NumberLiteralExpr)expr).Value, expr.Span);
            }
            if (expr is UnaryExpr && ((UnaryExpr)expr).Op == UnaryOp.Minus)
            {
                ExprNode inner = ((UnaryExpr)expr).Operand;
                if (inner is IntLiteralExpr)
                {
                    int v = unchecked(-((IntLiteralExpr)inner).Value);
                    if (expectedType == EraType.Int32) return new ResolvedInt32Expr(v, expr.Span);
                    if (expectedType == EraType.Int64) return new ResolvedInt64Expr((long)v, expr.Span);
                    if (expectedType == EraType.Float32) return new ResolvedFloat32Expr((float)v, expr.Span);
                    if (expectedType == EraType.Double) return new ResolvedNumberExpr((double)v, expr.Span);
                }
                if (inner is LongLiteralExpr)
                {
                    long v = unchecked(-((LongLiteralExpr)inner).Value);
                    if (expectedType == EraType.Int64) return new ResolvedInt64Expr(v, expr.Span);
                    if (expectedType == EraType.Double) return new ResolvedNumberExpr((double)v, expr.Span);
                }
                if (inner is FloatLiteralExpr)
                {
                    float v = -((FloatLiteralExpr)inner).Value;
                    if (expectedType == EraType.Float32) return new ResolvedFloat32Expr(v, expr.Span);
                    if (expectedType == EraType.Double) return new ResolvedNumberExpr((double)v, expr.Span);
                }
                if (inner is NumberLiteralExpr && expectedType == EraType.Double)
                {
                    return new ResolvedNumberExpr(-((NumberLiteralExpr)inner).Value, expr.Span);
                }
            }
            if (expr is BoolLiteralExpr && expectedType == EraType.Boolean)
            {
                return new ResolvedBoolExpr(((BoolLiteralExpr)expr).Value, expr.Span);
            }
            if (expr is StringLiteralExpr && expectedType == EraType.String)
            {
                return new ResolvedStringExpr(((StringLiteralExpr)expr).Value, expr.Span);
            }
            throw new SemanticException(
                string.Format("Static constant '{0}.{1}' must be initialized with a matching literal value", typeName, fieldName),
                expr.Span);
        }

        private EraType InstantiateGenericType(GenericTypeTemplate tpl, List<EraType> args, SourceSpan span)
        {
            if (args.Count != tpl.Decl.TypeParams.Count)
            {
                throw new SemanticException(
                    string.Format("Type '{0}' expects {1} type argument(s), got {2}", tpl.Decl.Name, tpl.Decl.TypeParams.Count, args.Count),
                    span);
            }

            string key = FormatInstantiationKey(tpl.Decl.Name, args);
            TypeSignature existing;
            if (_typesByName.TryGetValue(key, out existing))
            {
                return existing.Type;
            }

            var subst = new Dictionary<string, EraType>(StringComparer.Ordinal);
            for (int i = 0; i < tpl.Decl.TypeParams.Count; i++)
            {
                subst[tpl.Decl.TypeParams[i]] = args[i];
            }

            var ts = new TypeSignature();
            ts.TypeId = _typeList.Count;
            ts.Name = key;
            ts.TemplateBaseName = tpl.Decl.Name;
            ts.TemplateArgs = new List<EraType>(args);
            ts.Type = EraType.Object(ts.TypeId, key);
            ts.Decl = tpl.Decl;
            ts.TypeSubst = subst;

            // Register BEFORE populating members so self-referential fields (e.g. Node<T>) terminate cleanly.
            _typesByName.Add(key, ts);
            _typeList.Add(ts);
            _resolvedTypeDecls.Add(null);

            PopulateTypeMembers(ts);
            return ts.Type;
        }

        private static string FormatInstantiationKey(string baseName, List<EraType> args)
        {
            var argNames = new string[args.Count];
            for (int i = 0; i < args.Count; i++)
            {
                argNames[i] = args[i].Name;
            }
            return baseName + "<" + string.Join(", ", argNames) + ">";
        }

        private List<EraType> ResolveParamTypes(
            List<ParamDecl> parameters,
            string callableLabel,
            bool forbidThis,
            Dictionary<string, EraType> typeSubst,
            EraType defaultUntypedType)
        {
            var seenParams = new HashSet<string>(StringComparer.Ordinal);
            var paramTypes = new List<EraType>(parameters.Count);
            EraType fallback = defaultUntypedType ?? EraType.Int32;
            for (int p = 0; p < parameters.Count; p++)
            {
                ParamDecl param = parameters[p];
                if (forbidThis && string.Equals(param.Name, "this", StringComparison.Ordinal))
                {
                    throw new SemanticException("Keyword 'this' is reserved for future use", param.Span);
                }
                if (!seenParams.Add(param.Name))
                {
                    throw new SemanticException(string.Format("Duplicate parameter '{0}' in function '{1}'", param.Name, callableLabel), param.Span);
                }
                if (!param.HasExplicitType)
                {
                    paramTypes.Add(fallback);
                }
                else
                {
                    paramTypes.Add(ParseTypeRef(param.TypeRef, false, typeSubst));
                }
            }
            return paramTypes;
        }

        private ResolvedFunction AnalyzeFunction(FunctionSignature sig)
        {
            var scope = new LocalScope();
            List<StmtNode> bodyStmts;
            SourceSpan span;
            TypeSignature effectiveOwnerType = sig.IsStatic ? null : sig.OwnerType;

            if (sig.CtorDecl != null)
            {
                scope.Declare("this", sig.OwnerType.Type);
                for (int i = 0; i < sig.CtorDecl.Params.Count; i++)
                {
                    scope.Declare(sig.CtorDecl.Params[i].Name, sig.ParamTypes[1 + i]);
                }
                bodyStmts = sig.CtorDecl.Body;
                span = sig.CtorDecl.Span;
            }
            else if (!sig.IsStatic && sig.OwnerType != null)
            {
                scope.Declare("this", sig.OwnerType.Type);
                for (int i = 0; i < sig.Decl.Params.Count; i++)
                {
                    scope.Declare(sig.Decl.Params[i].Name, sig.ParamTypes[1 + i]);
                }
                bodyStmts = sig.Decl.Body;
                span = sig.Decl.Span;
            }
            else
            {
                for (int i = 0; i < sig.Decl.Params.Count; i++)
                {
                    scope.Declare(sig.Decl.Params[i].Name, sig.ParamTypes[i]);
                }
                bodyStmts = sig.Decl.Body;
                span = sig.Decl.Span;
            }

            bool allPathsReturn;
            var resolvedBody = AnalyzeBlock(bodyStmts, scope, true, sig.ReturnType, sig.Name, effectiveOwnerType, sig.TypeSubst, 0, out allPathsReturn);

            if (sig.ReturnType != EraType.Void && !allPathsReturn)
            {
                throw new SemanticException(
                    string.Format("Function '{0}' returns '{1}' and must return a value on all paths", sig.Name, FormatTypeName(sig.ReturnType)),
                    span);
            }

            return new ResolvedFunction(
                sig.Index,
                sig.Name,
                sig.Arity,
                sig.ParamTypes,
                sig.ReturnType,
                scope.AllSlotNames.Count,
                scope.AllSlotNames,
                resolvedBody,
                false,
                span);
        }

        private List<ResolvedStmt> AnalyzeBlock(
            List<StmtNode> statements,
            LocalScope scope,
            bool allowReturn,
            EraType expectedReturnType,
            string currentFunctionName,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            int loopDepth,
            out bool guaranteesTermination)
        {
            var resolved = new List<ResolvedStmt>(statements.Count);
            guaranteesTermination = false;

            for (int i = 0; i < statements.Count; i++)
            {
                StmtNode stmt = statements[i];
                if (guaranteesTermination)
                {
                    throw new SemanticException("Unreachable statement after return, break, or continue", stmt.Span);
                }

                bool stmtTerminates;
                ResolvedStmt analyzed = AnalyzeSingleStmt(stmt, scope, allowReturn, expectedReturnType, currentFunctionName, currentType, typeSubst, loopDepth, out stmtTerminates);
                resolved.Add(analyzed);
                if (stmtTerminates) guaranteesTermination = true;
            }

            return resolved;
        }

        private ResolvedStmt AnalyzeSingleStmt(
            StmtNode stmt,
            LocalScope scope,
            bool allowReturn,
            EraType expectedReturnType,
            string currentFunctionName,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            int loopDepth,
            out bool terminatesBlock)
        {
            terminatesBlock = false;

            if (stmt is ReturnStmt)
            {
                var retStmt = (ReturnStmt)stmt;
                if (!allowReturn)
                {
                    throw new SemanticException("Return statement is not allowed at top level", retStmt.Span);
                }

                terminatesBlock = true;
                if (expectedReturnType == null)
                {
                    if (retStmt.Value == null)
                    {
                        RecordInferredReturn(scope, EraType.Void, retStmt.Span);
                        return new ResolvedReturnStmt(null, retStmt.Span);
                    }
                    ResolvedExpr infVal = AnalyzeValueExpr(retStmt.Value, scope, currentType, typeSubst);
                    RecordInferredReturn(scope, infVal.Type, retStmt.Span);
                    return new ResolvedReturnStmt(infVal, retStmt.Span);
                }

                if (expectedReturnType == EraType.Void)
                {
                    if (retStmt.Value != null)
                    {
                        throw new SemanticException(string.Format("Void function '{0}' cannot return a value", currentFunctionName), retStmt.Span);
                    }
                    return new ResolvedReturnStmt(null, retStmt.Span);
                }

                if (retStmt.Value == null)
                {
                    throw new SemanticException(string.Format("Function '{0}' returns '{1}' and must return a value", currentFunctionName, FormatTypeName(expectedReturnType)), retStmt.Span);
                }
                ResolvedExpr val = AnalyzeTypedExpr(retStmt.Value, scope, expectedReturnType, currentType, typeSubst);
                return new ResolvedReturnStmt(val, retStmt.Span);
            }

            if (stmt is PrintStmt)
            {
                var printStmt = (PrintStmt)stmt;
                if (printStmt.Exprs.Count == 1)
                {
                    return new ResolvedPrintStmt(AnalyzeValueExpr(printStmt.Exprs[0], scope, currentType, typeSubst), printStmt.Span);
                }

                ResolvedExpr combined = ConvertToStringExpr(
                    AnalyzeValueExpr(printStmt.Exprs[0], scope, currentType, typeSubst),
                    printStmt.Exprs[0].Span);
                for (int i = 1; i < printStmt.Exprs.Count; i++)
                {
                    ResolvedExpr part = ConvertToStringExpr(
                        AnalyzeValueExpr(printStmt.Exprs[i], scope, currentType, typeSubst),
                        printStmt.Exprs[i].Span);
                    var withSpace = new ResolvedBinaryExpr(BinaryOp.Add, combined, new ResolvedStringExpr(" ", printStmt.Span), EraType.String, printStmt.Span);
                    combined = new ResolvedBinaryExpr(BinaryOp.Add, withSpace, part, EraType.String, printStmt.Span);
                }
                return new ResolvedPrintStmt(combined, printStmt.Span);
            }

            if (stmt is SetFieldStmt)
            {
                var setStmt = (SetFieldStmt)stmt;
                if (currentType == null)
                {
                    throw new SemanticException("'set' statement is only valid inside a 'type' constructor or instance method", setStmt.Span);
                }
                FieldSignature fieldSig;
                if (!currentType.Fields.TryGetValue(setStmt.FieldName, out fieldSig))
                {
                    throw new SemanticException(string.Format("Type '{0}' has no field '{1}'", currentType.Name, setStmt.FieldName), setStmt.Span);
                }
                ResolvedExpr val = AnalyzeTypedExpr(setStmt.Value, scope, fieldSig.Type, currentType, typeSubst);
                var selfExpr = ResolveThisExpr(scope, currentType, setStmt.Span);
                return new ResolvedSetFieldStmt(selfExpr, fieldSig.Index, fieldSig.Name, fieldSig.Type, val, setStmt.Span);
            }

            if (stmt is MemberAssignStmt)
            {
                var memAssign = (MemberAssignStmt)stmt;
                ResolvedExpr target = AnalyzeValueExpr(memAssign.Target, scope, currentType, typeSubst);
                if (target.Type.Kind != EraTypeKind.Object)
                {
                    throw new SemanticException(string.Format("Cannot set field '{0}' on value of type '{1}'", memAssign.MemberName, FormatTypeName(target.Type)), memAssign.Span);
                }
                TypeSignature ts = _typeList[target.Type.ObjectTypeId];
                FieldSignature fieldSig;
                if (!ts.Fields.TryGetValue(memAssign.MemberName, out fieldSig))
                {
                    throw new SemanticException(string.Format("Type '{0}' has no field '{1}'", ts.Name, memAssign.MemberName), memAssign.Span);
                }
                ResolvedExpr val = AnalyzeTypedExpr(memAssign.Value, scope, fieldSig.Type, currentType, typeSubst);
                return new ResolvedSetFieldStmt(target, fieldSig.Index, fieldSig.Name, fieldSig.Type, val, memAssign.Span);
            }

            if (stmt is IndexAssignStmt)
            {
                var idxAssign = (IndexAssignStmt)stmt;
                ResolvedExpr target = AnalyzeValueExpr(idxAssign.Target, scope, currentType, typeSubst);
                if (target.Type.Kind != EraTypeKind.List)
                {
                    throw new SemanticException(string.Format("Cannot index-assign value of type '{0}'", FormatTypeName(target.Type)), idxAssign.Span);
                }
                ResolvedExpr idxExpr = AnalyzeTypedExpr(idxAssign.Index, scope, EraType.Int32, currentType, typeSubst);
                ResolvedExpr valExpr = AnalyzeTypedExpr(idxAssign.Value, scope, target.Type.ElementType, currentType, typeSubst);
                return new ResolvedExprStmt(new ResolvedListSetExpr(target, idxExpr, valExpr, target.Type.ElementType, idxAssign.Span), idxAssign.Span);
            }

            if (stmt is VarAssignStmt)
            {
                return AnalyzeAssignStmt((VarAssignStmt)stmt, scope, currentType, typeSubst);
            }

            if (stmt is IncDecStmt)
            {
                return AnalyzeIncDecStmt((IncDecStmt)stmt, scope);
            }

            if (stmt is IfStmt)
            {
                var ifStmt = (IfStmt)stmt;
                ResolvedExpr cond = AnalyzeTypedExpr(ifStmt.Condition, scope, EraType.Boolean, currentType, typeSubst);
                bool thenTerm;
                var thenBody = AnalyzeBlock(ifStmt.ThenBody, scope.CreateChild(), allowReturn, expectedReturnType, currentFunctionName, currentType, typeSubst, loopDepth, out thenTerm);
                List<ResolvedStmt> elseBody = null;
                bool elseTerm = false;
                if (ifStmt.ElseBody != null)
                {
                    elseBody = AnalyzeBlock(ifStmt.ElseBody, scope.CreateChild(), allowReturn, expectedReturnType, currentFunctionName, currentType, typeSubst, loopDepth, out elseTerm);
                }
                terminatesBlock = (ifStmt.ElseBody != null) && thenTerm && elseTerm;
                return new ResolvedIfStmt(cond, thenBody, elseBody, thenTerm, elseTerm, ifStmt.Span);
            }

            if (stmt is LoopStmt)
            {
                var loopStmt = (LoopStmt)stmt;
                LocalScope loopScope = scope.CreateChild();
                ResolvedStmt initStmt = null;
                if (loopStmt.Init != null)
                {
                    if (!(loopStmt.Init is VarAssignStmt)) throw new SemanticException("Unsupported loop initializer", loopStmt.Init.Span);
                    initStmt = AnalyzeAssignStmt((VarAssignStmt)loopStmt.Init, loopScope, currentType, typeSubst);
                }
                ResolvedExpr cond = AnalyzeTypedExpr(loopStmt.Condition, loopScope, EraType.Boolean, currentType, typeSubst);
                bool bodyTerminates;
                var body = AnalyzeBlock(loopStmt.Body, loopScope.CreateChild(), allowReturn, expectedReturnType, currentFunctionName, currentType, typeSubst, loopDepth + 1, out bodyTerminates);
                ResolvedStmt updateStmt = null;
                if (loopStmt.Update != null)
                {
                    if (loopStmt.Update is VarAssignStmt) updateStmt = AnalyzeAssignStmt((VarAssignStmt)loopStmt.Update, loopScope, currentType, typeSubst);
                    else if (loopStmt.Update is IncDecStmt) updateStmt = AnalyzeIncDecStmt((IncDecStmt)loopStmt.Update, loopScope);
                    else throw new SemanticException("Unsupported loop update statement", loopStmt.Update.Span);
                }
                return new ResolvedLoopStmt(initStmt, cond, updateStmt, body, loopStmt.Span);
            }

            if (stmt is BreakStmt)
            {
                if (loopDepth <= 0) throw new SemanticException("'break' statement is only valid inside a loop", stmt.Span);
                terminatesBlock = true;
                return new ResolvedBreakStmt(stmt.Span);
            }

            if (stmt is ContinueStmt)
            {
                if (loopDepth <= 0) throw new SemanticException("'continue' statement is only valid inside a loop", stmt.Span);
                terminatesBlock = true;
                return new ResolvedContinueStmt(stmt.Span);
            }

            if (stmt is ExprStmt)
            {
                return AnalyzeExprStmt((ExprStmt)stmt, scope, currentType, typeSubst);
            }

            throw new SemanticException("Unsupported statement node", stmt.Span);
        }

        private ResolvedStmt AnalyzeExprStmt(ExprStmt exprStmt, LocalScope scope, TypeSignature currentType, Dictionary<string, EraType> typeSubst)
        {
            var identExpr = exprStmt.Expr as IdentExpr;
            if (identExpr != null)
            {
                if (string.Equals(identExpr.Name, "Print", StringComparison.Ordinal))
                {
                    throw new SemanticException("Undefined identifier 'Print' — did you mean lowercase 'print'?", identExpr.Span);
                }

                FunctionSignature methodSig;
                if (currentType != null && currentType.Methods.TryGetValue(identExpr.Name, out methodSig))
                {
                    if (methodSig.Arity != 1)
                    {
                        throw new SemanticException(string.Format("Method '{0}.{1}' expects {2} argument(s), got 0", currentType.Name, identExpr.Name, methodSig.Arity - 1), identExpr.Span);
                    }
                    var mArgs = new List<ResolvedExpr>(1);
                    mArgs.Add(ResolveThisExpr(scope, currentType, identExpr.Span));
                    return new ResolvedExprStmt(new ResolvedCallExpr(methodSig.Index, methodSig.Name, mArgs, methodSig.ReturnType, identExpr.Span), exprStmt.Span);
                }
                if (currentType != null && currentType.StaticMethods.TryGetValue(identExpr.Name, out methodSig))
                {
                    if (methodSig.Arity != 0)
                    {
                        throw new SemanticException(string.Format("Method '{0}.{1}' expects {2} argument(s), got 0", currentType.Name, identExpr.Name, methodSig.Arity), identExpr.Span);
                    }
                    return new ResolvedExprStmt(new ResolvedCallExpr(methodSig.Index, methodSig.Name, new List<ResolvedExpr>(), methodSig.ReturnType, identExpr.Span), exprStmt.Span);
                }

                FunctionSignature targetFunc;
                if (_functions.TryGetValue(identExpr.Name, out targetFunc))
                {
                    if (targetFunc.Arity != 0)
                    {
                        throw new SemanticException(string.Format("Function '{0}' expects {1} argument(s), got 0", identExpr.Name, targetFunc.Arity), identExpr.Span);
                    }
                    return new ResolvedExprStmt(new ResolvedCallExpr(targetFunc.Index, targetFunc.Name, new List<ResolvedExpr>(), targetFunc.ReturnType, identExpr.Span), exprStmt.Span);
                }

                ResolvedExpr varExpr;
                if (scope.TryResolveWithCapture(identExpr.Name, identExpr.Span, out varExpr))
                {
                    return new ResolvedExprStmt(varExpr, exprStmt.Span);
                }

                FieldSignature fieldSig;
                if (currentType != null && currentType.Fields.TryGetValue(identExpr.Name, out fieldSig))
                {
                    var selfExpr = ResolveThisExpr(scope, currentType, identExpr.Span);
                    return new ResolvedExprStmt(new ResolvedGetFieldExpr(selfExpr, fieldSig.Index, fieldSig.Name, fieldSig.Type, identExpr.Span), exprStmt.Span);
                }

                throw new SemanticException(string.Format("Undefined identifier '{0}'", identExpr.Name), identExpr.Span);
            }

            ResolvedExpr expr = AnalyzeExpr(exprStmt.Expr, scope, currentType, typeSubst, null);
            return new ResolvedExprStmt(expr, exprStmt.Span);
        }

        private static ResolvedExpr ResolveThisExpr(LocalScope scope, TypeSignature currentType, SourceSpan span)
        {
            ResolvedExpr selfExpr;
            if (scope.TryResolveWithCapture("this", span, out selfExpr))
            {
                return selfExpr;
            }
            return new ResolvedVarExpr(0, "this", currentType.Type, span);
        }

        private static void RecordInferredReturn(LocalScope scope, EraType retType, SourceSpan span)
        {
            if (scope.Closure == null) return;
            scope.Closure.InferredReturns.Add(retType);
            if (scope.Closure.InferredReturns.Count > 1 && scope.Closure.InferredReturns[0] != retType)
            {
                throw new SemanticException(
                    string.Format("Inconsistent return types '{0}' and '{1}' in lambda", scope.Closure.InferredReturns[0].Name, retType.Name),
                    span);
            }
        }

        private bool IsCollectionType(EraType type)
        {
            if (type == null) return false;
            if (type.Kind == EraTypeKind.List) return true;
            if (type.Kind == EraTypeKind.Object && type.ObjectTypeId >= 0 && type.ObjectTypeId < _typeList.Count)
            {
                string baseName = _typeList[type.ObjectTypeId].TemplateBaseName;
                return string.Equals(baseName, "Map", StringComparison.Ordinal)
                    || string.Equals(baseName, "Set", StringComparison.Ordinal)
                    || string.Equals(baseName, "Stack", StringComparison.Ordinal)
                    || string.Equals(baseName, "Queue", StringComparison.Ordinal)
                    || string.Equals(baseName, "StringMap", StringComparison.Ordinal)
                    || string.Equals(baseName, "StringSet", StringComparison.Ordinal)
                    || string.Equals(baseName, "Collections", StringComparison.Ordinal);
            }
            return false;
        }

        private ResolvedAssignStmt AnalyzeAssignStmt(VarAssignStmt assignStmt, LocalScope scope, TypeSignature currentType, Dictionary<string, EraType> typeSubst)
        {
            if (string.Equals(assignStmt.Name, "this", StringComparison.Ordinal))
            {
                throw new SemanticException("Keyword 'this' is reserved for future use", assignStmt.Span);
            }
            if (_functions.ContainsKey(assignStmt.Name) || _genericFunctions.ContainsKey(assignStmt.Name))
            {
                throw new SemanticException(string.Format("Variable '{0}' cannot shadow function '{0}'", assignStmt.Name), assignStmt.Span);
            }
            if (_typesByName.ContainsKey(assignStmt.Name) || _typeTemplates.ContainsKey(assignStmt.Name))
            {
                throw new SemanticException(string.Format("Variable '{0}' cannot shadow type '{0}'", assignStmt.Name), assignStmt.Span);
            }

            // Polymorphic `Collections` variable declaration: retain concrete backing type
            if (assignStmt.IsTypedDeclaration &&
                assignStmt.TypeRef != null &&
                assignStmt.TypeRef.Kind == TypeRefKind.Named &&
                string.Equals(assignStmt.TypeRef.Name, "Collections", StringComparison.Ordinal))
            {
                if (scope.ContainsInCurrent(assignStmt.Name))
                {
                    throw new SemanticException(string.Format("Variable '{0}' is already declared in this scope", assignStmt.Name), assignStmt.Span);
                }
                if (assignStmt.Value == null)
                {
                    throw new SemanticException(
                        string.Format("'Collections' variable '{0}' must be initialized with a collection (e.g. 'new List of String')", assignStmt.Name),
                        assignStmt.Span);
                }
                ResolvedExpr colRhs = AnalyzeValueExpr(assignStmt.Value, scope, currentType, typeSubst);
                if (!IsCollectionType(colRhs.Type))
                {
                    throw new SemanticException(
                        string.Format("Cannot assign '{0}' to 'Collections' variable '{1}'", FormatTypeName(colRhs.Type), assignStmt.Name),
                        assignStmt.Span);
                }
                int colSlot = scope.Declare(assignStmt.Name, colRhs.Type);
                return new ResolvedAssignStmt(colSlot, assignStmt.Name, colRhs, assignStmt.Span);
            }

            EraType expectedDeclType = null;
            if (assignStmt.IsTypedDeclaration)
            {
                expectedDeclType = ParseTypeRef(assignStmt.TypeRef, false, typeSubst);
            }

            ResolvedExpr value;
            if (assignStmt.Value == null)
            {
                if (expectedDeclType == null)
                {
                    throw new SemanticException("Variable declaration requires an initializer or explicit type", assignStmt.Span);
                }
                value = CreateDefaultValueExpr(expectedDeclType, assignStmt.Span);
            }
            else if (expectedDeclType != null)
            {
                value = AnalyzeTypedExpr(assignStmt.Value, scope, expectedDeclType, currentType, typeSubst);
            }
            else
            {
                value = AnalyzeValueExpr(assignStmt.Value, scope, currentType, typeSubst);
            }

            int slot;
            if (assignStmt.IsTypedDeclaration)
            {
                if (scope.ContainsInCurrent(assignStmt.Name))
                {
                    throw new SemanticException(string.Format("Variable '{0}' is already declared in this scope", assignStmt.Name), assignStmt.Span);
                }
                slot = scope.Declare(assignStmt.Name, expectedDeclType);
            }
            else
            {
                EraType existingType;
                if (scope.TryResolve(assignStmt.Name, out slot, out existingType))
                {
                    if (!EraType.AreAssignable(existingType, value.Type))
                    {
                        throw new SemanticException(
                            string.Format("Cannot assign '{0}' to variable '{1}' of type '{2}'", FormatTypeName(value.Type), assignStmt.Name, FormatTypeName(existingType)),
                            assignStmt.Span);
                    }
                    value = WrapIfWidening(value, existingType);
                }
                else
                {
                    if (scope.ExistsInEnclosingClosure(assignStmt.Name))
                    {
                        throw new SemanticException(
                            string.Format("Captured variable '{0}' is read-only inside lambda; declare a new local or mutate an object/List", assignStmt.Name),
                            assignStmt.Span);
                    }
                    if (value.Type == EraType.Null)
                    {
                        throw new SemanticException(
                            string.Format("Cannot infer type of variable '{0}' from 'null'; add explicit type annotation", assignStmt.Name),
                            assignStmt.Span);
                    }
                    slot = scope.Declare(assignStmt.Name, value.Type);
                }
            }

            return new ResolvedAssignStmt(slot, assignStmt.Name, value, assignStmt.Span);
        }

        private static ResolvedExpr CreateDefaultValueExpr(EraType type, SourceSpan span)
        {
            switch (type.Kind)
            {
                case EraTypeKind.Int32: return new ResolvedInt32Expr(0, span);
                case EraTypeKind.Int64: return new ResolvedInt64Expr(0L, span);
                case EraTypeKind.Float32: return new ResolvedFloat32Expr(0.0f, span);
                case EraTypeKind.Double: return new ResolvedNumberExpr(0.0, span);
                case EraTypeKind.Boolean: return new ResolvedBoolExpr(false, span);
                default: return new ResolvedNullExpr(span);
            }
        }

        private ResolvedAssignStmt AnalyzeIncDecStmt(IncDecStmt incDec, LocalScope scope)
        {
            int slot;
            EraType varType;
            if (!scope.TryResolve(incDec.Name, out slot, out varType))
            {
                if (scope.ExistsInEnclosingClosure(incDec.Name))
                {
                    throw new SemanticException(
                        string.Format("Captured variable '{0}' cannot be mutated inside lambda", incDec.Name),
                        incDec.Span);
                }
                throw new SemanticException(string.Format("Undefined variable '{0}'", incDec.Name), incDec.Span);
            }
            if (!varType.IsNumeric)
            {
                throw new SemanticException(
                    string.Format("Cannot apply '{0}' to variable '{1}' of type '{2}'", incDec.IsIncrement ? "++" : "--", incDec.Name, FormatTypeName(varType)),
                    incDec.Span);
            }

            var varExpr = new ResolvedVarExpr(slot, incDec.Name, varType, incDec.Span);
            ResolvedExpr oneExpr;
            switch (varType.Kind)
            {
                case EraTypeKind.Int32: oneExpr = new ResolvedInt32Expr(1, incDec.Span); break;
                case EraTypeKind.Int64: oneExpr = new ResolvedInt64Expr(1L, incDec.Span); break;
                case EraTypeKind.Float32: oneExpr = new ResolvedFloat32Expr(1.0f, incDec.Span); break;
                default: oneExpr = new ResolvedNumberExpr(1.0, incDec.Span); break;
            }
            var binary = new ResolvedBinaryExpr(incDec.IsIncrement ? BinaryOp.Add : BinaryOp.Sub, varExpr, oneExpr, varType, incDec.Span);
            return new ResolvedAssignStmt(slot, incDec.Name, binary, incDec.Span);
        }

        private EraType ParseTypeRef(TypeRefNode tr, bool allowVoid, Dictionary<string, EraType> typeSubst)
        {
            if (tr == null) return allowVoid ? EraType.Void : EraType.Int32;

            if (tr.Kind == TypeRefKind.Named)
            {
                EraType sub;
                if (typeSubst != null && typeSubst.TryGetValue(tr.Name, out sub))
                {
                    return sub;
                }
                if (string.Equals(tr.Name, "int", StringComparison.Ordinal) || string.Equals(tr.Name, "Integer", StringComparison.Ordinal)) return EraType.Int32;
                if (string.Equals(tr.Name, "long", StringComparison.Ordinal) || string.Equals(tr.Name, "Long", StringComparison.Ordinal)) return EraType.Int64;
                if (string.Equals(tr.Name, "float", StringComparison.Ordinal) || string.Equals(tr.Name, "Float", StringComparison.Ordinal)) return EraType.Float32;
                if (string.Equals(tr.Name, "double", StringComparison.Ordinal) || string.Equals(tr.Name, "Double", StringComparison.Ordinal)) return EraType.Double;
                if (string.Equals(tr.Name, "bool", StringComparison.Ordinal) || string.Equals(tr.Name, "Boolean", StringComparison.Ordinal)) return EraType.Boolean;
                if (string.Equals(tr.Name, "String", StringComparison.Ordinal)) return EraType.String;
                if (allowVoid && string.Equals(tr.Name, "void", StringComparison.Ordinal)) return EraType.Void;
                if (string.Equals(tr.Name, "string", StringComparison.Ordinal))
                {
                    throw new SemanticException("Non-primitive/type name must use 'String' (not 'string')", tr.Span);
                }
                if (string.Equals(tr.Name, "boolean", StringComparison.Ordinal))
                {
                    throw new SemanticException("Non-primitive/type name must use 'bool' (not 'boolean')", tr.Span);
                }
                if (string.Equals(tr.Name, "number", StringComparison.Ordinal))
                {
                    throw new SemanticException("Type 'number' was removed — use 'int', 'long', 'float', or 'double'", tr.Span);
                }
                if (_typeTemplates.ContainsKey(tr.Name))
                {
                    throw new SemanticException(string.Format("Generic type '{0}' requires type argument(s)", tr.Name), tr.Span);
                }
                TypeSignature ts;
                if (_typesByName.TryGetValue(tr.Name, out ts))
                {
                    return ts.Type;
                }
                throw new SemanticException(string.Format("Unsupported type '{0}'", tr.ToFormattedName()), tr.Span);
            }

            if (tr.Kind == TypeRefKind.Generic)
            {
                if (string.Equals(tr.Name, "List", StringComparison.Ordinal))
                {
                    if (tr.TypeArgs.Count != 1)
                    {
                        throw new SemanticException("List<T> requires exactly 1 type argument", tr.Span);
                    }
                    return EraType.ListOf(ParseTypeRef(tr.TypeArgs[0], false, typeSubst));
                }
                GenericTypeTemplate tpl;
                if (_typeTemplates.TryGetValue(tr.Name, out tpl))
                {
                    var args = new List<EraType>(tr.TypeArgs.Count);
                    for (int i = 0; i < tr.TypeArgs.Count; i++)
                    {
                        args.Add(ParseTypeRef(tr.TypeArgs[i], false, typeSubst));
                    }
                    return InstantiateGenericType(tpl, args, tr.Span);
                }
                throw new SemanticException(string.Format("Type '{0}' is not generic or unknown", tr.Name), tr.Span);
            }

            if (tr.Kind == TypeRefKind.Function)
            {
                var pTypes = new List<EraType>(tr.ParamTypes.Count);
                for (int i = 0; i < tr.ParamTypes.Count; i++)
                {
                    pTypes.Add(ParseTypeRef(tr.ParamTypes[i], false, typeSubst));
                }
                EraType ret = ParseTypeRef(tr.ReturnType, true, typeSubst);
                return EraType.Function(pTypes, ret);
            }

            throw new SemanticException(string.Format("Unsupported type '{0}'", tr.ToFormattedName()), tr.Span);
        }

        private bool TryPartialSubstituteTypeRef(TypeRefNode tr, bool allowVoid, Dictionary<string, EraType> subst, out EraType resolved)
        {
            if (tr == null)
            {
                resolved = allowVoid ? EraType.Void : EraType.Int32;
                return true;
            }
            if (tr.Kind == TypeRefKind.Named)
            {
                EraType sub;
                if (subst != null && subst.TryGetValue(tr.Name, out sub))
                {
                    resolved = sub;
                    return true;
                }
                if (string.Equals(tr.Name, "int", StringComparison.Ordinal) || string.Equals(tr.Name, "Integer", StringComparison.Ordinal)) { resolved = EraType.Int32; return true; }
                if (string.Equals(tr.Name, "long", StringComparison.Ordinal) || string.Equals(tr.Name, "Long", StringComparison.Ordinal)) { resolved = EraType.Int64; return true; }
                if (string.Equals(tr.Name, "float", StringComparison.Ordinal) || string.Equals(tr.Name, "Float", StringComparison.Ordinal)) { resolved = EraType.Float32; return true; }
                if (string.Equals(tr.Name, "double", StringComparison.Ordinal) || string.Equals(tr.Name, "Double", StringComparison.Ordinal)) { resolved = EraType.Double; return true; }
                if (string.Equals(tr.Name, "bool", StringComparison.Ordinal) || string.Equals(tr.Name, "Boolean", StringComparison.Ordinal)) { resolved = EraType.Boolean; return true; }
                if (string.Equals(tr.Name, "String", StringComparison.Ordinal)) { resolved = EraType.String; return true; }
                if (allowVoid && string.Equals(tr.Name, "void", StringComparison.Ordinal)) { resolved = EraType.Void; return true; }
                TypeSignature ts;
                if (_typesByName.TryGetValue(tr.Name, out ts)) { resolved = ts.Type; return true; }
                resolved = null;
                return false;
            }
            if (tr.Kind == TypeRefKind.Generic)
            {
                var args = new List<EraType>(tr.TypeArgs.Count);
                for (int i = 0; i < tr.TypeArgs.Count; i++)
                {
                    EraType a;
                    if (!TryPartialSubstituteTypeRef(tr.TypeArgs[i], false, subst, out a))
                    {
                        resolved = null;
                        return false;
                    }
                    args.Add(a);
                }
                if (string.Equals(tr.Name, "List", StringComparison.Ordinal) && args.Count == 1)
                {
                    resolved = EraType.ListOf(args[0]);
                    return true;
                }
                GenericTypeTemplate tpl;
                if (_typeTemplates.TryGetValue(tr.Name, out tpl) && args.Count == tpl.Decl.TypeParams.Count)
                {
                    resolved = InstantiateGenericType(tpl, args, tr.Span);
                    return true;
                }
                resolved = null;
                return false;
            }
            if (tr.Kind == TypeRefKind.Function)
            {
                var pTypes = new List<EraType>(tr.ParamTypes.Count);
                for (int i = 0; i < tr.ParamTypes.Count; i++)
                {
                    EraType pt;
                    if (!TryPartialSubstituteTypeRef(tr.ParamTypes[i], false, subst, out pt))
                    {
                        resolved = null;
                        return false;
                    }
                    pTypes.Add(pt);
                }
                EraType rt;
                if (!TryPartialSubstituteTypeRef(tr.ReturnType, true, subst, out rt))
                {
                    resolved = null;
                    return false;
                }
                resolved = EraType.Function(pTypes, rt);
                return true;
            }
            resolved = null;
            return false;
        }

        private void UnifyTypePattern(TypeRefNode pattern, EraType actual, HashSet<string> typeParams, Dictionary<string, EraType> bindings, SourceSpan span)
        {
            if (pattern == null || actual == null || actual == EraType.Null) return;

            if (pattern.Kind == TypeRefKind.Named && typeParams.Contains(pattern.Name))
            {
                EraType existing;
                if (bindings.TryGetValue(pattern.Name, out existing))
                {
                    if (existing.Equals(actual)) return;
                    if (existing.IsNumeric && actual.IsNumeric)
                    {
                        bindings[pattern.Name] = EraType.PromoteNumeric(existing, actual);
                        return;
                    }
                    if (!EraType.AreAssignable(existing, actual) && !EraType.AreAssignable(actual, existing))
                    {
                        throw new SemanticException(
                            string.Format("Conflicting inferred types for '{0}': '{1}' vs '{2}'", pattern.Name, existing.Name, actual.Name),
                            span);
                    }
                }
                else
                {
                    bindings[pattern.Name] = actual;
                }
                return;
            }

            if (pattern.Kind == TypeRefKind.Generic &&
                string.Equals(pattern.Name, "List", StringComparison.Ordinal) &&
                pattern.TypeArgs.Count == 1 &&
                actual.Kind == EraTypeKind.List)
            {
                UnifyTypePattern(pattern.TypeArgs[0], actual.ElementType, typeParams, bindings, span);
                return;
            }

            if (pattern.Kind == TypeRefKind.Generic && actual.Kind == EraTypeKind.Object)
            {
                TypeSignature actualTs = _typeList[actual.ObjectTypeId];
                if (string.Equals(pattern.Name, actualTs.TemplateBaseName, StringComparison.Ordinal) &&
                    pattern.TypeArgs.Count == actualTs.TemplateArgs.Count)
                {
                    for (int i = 0; i < pattern.TypeArgs.Count; i++)
                    {
                        UnifyTypePattern(pattern.TypeArgs[i], actualTs.TemplateArgs[i], typeParams, bindings, span);
                    }
                }
                return;
            }

            if (pattern.Kind == TypeRefKind.Function &&
                actual.Kind == EraTypeKind.Function &&
                pattern.ParamTypes.Count == actual.ParamTypes.Count)
            {
                for (int i = 0; i < pattern.ParamTypes.Count; i++)
                {
                    UnifyTypePattern(pattern.ParamTypes[i], actual.ParamTypes[i], typeParams, bindings, span);
                }
                UnifyTypePattern(pattern.ReturnType, actual.ReturnType, typeParams, bindings, span);
            }
        }

        private static ResolvedExpr WrapIfWidening(ResolvedExpr expr, EraType targetType)
        {
            if (expr == null || targetType == null || expr.Type.Equals(targetType))
            {
                return expr;
            }
            ConvKind conv;
            if (TryGetWideningConvKind(expr.Type, targetType, out conv))
            {
                return new ResolvedConvertExpr(expr, targetType, conv, expr.Span);
            }
            return expr;
        }

        private static bool TryGetWideningConvKind(EraType from, EraType to, out ConvKind conv)
        {
            if (from.Kind == EraTypeKind.Int32)
            {
                if (to.Kind == EraTypeKind.Int64) { conv = ConvKind.I2L; return true; }
                if (to.Kind == EraTypeKind.Float32) { conv = ConvKind.I2F; return true; }
                if (to.Kind == EraTypeKind.Double) { conv = ConvKind.I2D; return true; }
            }
            else if (from.Kind == EraTypeKind.Int64 && to.Kind == EraTypeKind.Double)
            {
                conv = ConvKind.L2D;
                return true;
            }
            else if (from.Kind == EraTypeKind.Float32 && to.Kind == EraTypeKind.Double)
            {
                conv = ConvKind.F2D;
                return true;
            }
            conv = ConvKind.I2L;
            return false;
        }

        private static bool TryGetExplicitConvKind(EraType from, EraType to, out ConvKind conv)
        {
            if (from.Kind == EraTypeKind.Int32)
            {
                if (to.Kind == EraTypeKind.Int64) { conv = ConvKind.I2L; return true; }
                if (to.Kind == EraTypeKind.Float32) { conv = ConvKind.I2F; return true; }
                if (to.Kind == EraTypeKind.Double) { conv = ConvKind.I2D; return true; }
            }
            else if (from.Kind == EraTypeKind.Int64)
            {
                if (to.Kind == EraTypeKind.Int32) { conv = ConvKind.L2I; return true; }
                if (to.Kind == EraTypeKind.Float32) { conv = ConvKind.L2F; return true; }
                if (to.Kind == EraTypeKind.Double) { conv = ConvKind.L2D; return true; }
            }
            else if (from.Kind == EraTypeKind.Float32)
            {
                if (to.Kind == EraTypeKind.Int32) { conv = ConvKind.F2I; return true; }
                if (to.Kind == EraTypeKind.Int64) { conv = ConvKind.F2L; return true; }
                if (to.Kind == EraTypeKind.Double) { conv = ConvKind.F2D; return true; }
            }
            else if (from.Kind == EraTypeKind.Double)
            {
                if (to.Kind == EraTypeKind.Int32) { conv = ConvKind.D2I; return true; }
                if (to.Kind == EraTypeKind.Int64) { conv = ConvKind.D2L; return true; }
                if (to.Kind == EraTypeKind.Float32) { conv = ConvKind.D2F; return true; }
            }
            conv = ConvKind.I2L;
            return false;
        }

        private ResolvedExpr ConvertToStringExpr(ResolvedExpr expr, SourceSpan span)
        {
            switch (expr.Type.Kind)
            {
                case EraTypeKind.String:
                    return expr;
                case EraTypeKind.Int32:
                    return MakeUnarySyscall(SysStrFromInt, "_str_from_int", expr, EraType.String, span);
                case EraTypeKind.Int64:
                    return MakeUnarySyscall(SysStrFromLong, "_str_from_long", expr, EraType.String, span);
                case EraTypeKind.Float32:
                    return MakeUnarySyscall(SysStrFromFloat, "_str_from_float", expr, EraType.String, span);
                case EraTypeKind.Double:
                    return MakeUnarySyscall(NativeSyscalls.StrFromNumber, "_str_from_number", expr, EraType.String, span);
                case EraTypeKind.Boolean:
                    return MakeUnarySyscall(SysStrFromBool, "_str_from_bool", expr, EraType.String, span);
                case EraTypeKind.Null:
                    return new ResolvedStringExpr("null", span);
                case EraTypeKind.Object:
                    {
                        TypeSignature ts = _typeList[expr.Type.ObjectTypeId];
                        FunctionSignature toStrSig;
                        if (ts.Methods.TryGetValue("toString", out toStrSig) && toStrSig.Arity == 1 && toStrSig.ReturnType == EraType.String)
                        {
                            var args = new List<ResolvedExpr>(1);
                            args.Add(expr);
                            return new ResolvedCallExpr(toStrSig.Index, toStrSig.Name, args, EraType.String, span);
                        }
                        throw new SemanticException(
                            string.Format("Cannot convert value of type '{0}' to 'String'", FormatTypeName(expr.Type)),
                            span);
                    }
                default:
                    throw new SemanticException(
                        string.Format("Cannot convert value of type '{0}' to 'String'", FormatTypeName(expr.Type)),
                        span);
            }
        }

        private static ResolvedSyscallExpr MakeUnarySyscall(ushort id, string name, ResolvedExpr arg, EraType retType, SourceSpan span)
        {
            var args = new List<ResolvedExpr>(1);
            args.Add(arg);
            return new ResolvedSyscallExpr(id, name, args, retType, span);
        }

        private static ResolvedSyscallExpr MakeBinarySyscall(ushort id, string name, ResolvedExpr a, ResolvedExpr b, EraType retType, SourceSpan span)
        {
            var args = new List<ResolvedExpr>(2);
            args.Add(a);
            args.Add(b);
            return new ResolvedSyscallExpr(id, name, args, retType, span);
        }

        private ResolvedExpr AnalyzeValueExpr(ExprNode expr, LocalScope scope, TypeSignature currentType, Dictionary<string, EraType> typeSubst)
        {
            ResolvedExpr resolved = AnalyzeExpr(expr, scope, currentType, typeSubst, null);
            if (resolved.Type == EraType.Void)
            {
                throw new SemanticException("Expected a value, but got 'void'", expr.Span);
            }
            return resolved;
        }

        private ResolvedExpr AnalyzeTypedExpr(ExprNode expr, LocalScope scope, EraType expectedType, TypeSignature currentType, Dictionary<string, EraType> typeSubst)
        {
            ResolvedExpr resolved = AnalyzeExpr(expr, scope, currentType, typeSubst, expectedType);
            if (!EraType.AreAssignable(expectedType, resolved.Type))
            {
                if (expectedType.IsNumeric && resolved.Type.IsNumeric)
                {
                    throw new SemanticException(
                        string.Format("Cannot implicitly narrow '{0}' to '{1}'; use explicit conversion method (e.g. '.toInt()')", FormatTypeName(resolved.Type), FormatTypeName(expectedType)),
                        expr.Span);
                }
                throw new SemanticException(
                    string.Format("Expected a '{0}' value, but got '{1}'", FormatTypeName(expectedType), FormatTypeName(resolved.Type)),
                    expr.Span);
            }
            return WrapIfWidening(resolved, expectedType);
        }

        private ResolvedExpr SynthesizeFunctionRefClosure(FunctionSignature targetSig, EraType expectedFnType, SourceSpan span)
        {
            if (expectedFnType != null && expectedFnType.Kind == EraTypeKind.Function)
            {
                if (targetSig.Arity != expectedFnType.ParamTypes.Count)
                {
                    throw new SemanticException(
                        string.Format("Function '{0}' takes {1} parameter(s), expected {2}", targetSig.Name, targetSig.Arity, expectedFnType.ParamTypes.Count),
                        span);
                }
                for (int i = 0; i < targetSig.Arity; i++)
                {
                    if (!EraType.AreAssignable(targetSig.ParamTypes[i], expectedFnType.ParamTypes[i]))
                    {
                        throw new SemanticException(
                            string.Format("Function '{0}' parameter {1} has type '{2}', incompatible with '{3}'", targetSig.Name, i, targetSig.ParamTypes[i].Name, expectedFnType.ParamTypes[i].Name),
                            span);
                    }
                }
                if (expectedFnType.ReturnType != EraType.Void && !EraType.AreAssignable(expectedFnType.ReturnType, targetSig.ReturnType))
                {
                    throw new SemanticException(
                        string.Format("Function '{0}' returns '{1}', incompatible with expected '{2}'", targetSig.Name, targetSig.ReturnType.Name, expectedFnType.ReturnType.Name),
                        span);
                }
            }

            List<EraType> exposedParams = (expectedFnType != null && expectedFnType.Kind == EraTypeKind.Function)
                ? expectedFnType.ParamTypes
                : targetSig.ParamTypes;
            EraType exposedReturn = (expectedFnType != null && expectedFnType.Kind == EraTypeKind.Function)
                ? expectedFnType.ReturnType
                : targetSig.ReturnType;

            int wrapperIdx = _functionList.Count;
            var allAbiParams = new List<EraType>(1 + exposedParams.Count);
            var localNames = new List<string>(1 + exposedParams.Count);
            allAbiParams.Add(EraType.Object(-1, "__closure"));
            localNames.Add("__closure_env");

            var forwardArgs = new List<ResolvedExpr>(exposedParams.Count);
            for (int i = 0; i < exposedParams.Count; i++)
            {
                allAbiParams.Add(exposedParams[i]);
                string pName = "__p" + i;
                localNames.Add(pName);
                ResolvedExpr argExpr = new ResolvedVarExpr(1 + i, pName, exposedParams[i], span);
                argExpr = WrapIfWidening(argExpr, targetSig.ParamTypes[i]);
                forwardArgs.Add(argExpr);
            }

            var callExpr = new ResolvedCallExpr(targetSig.Index, targetSig.Name, forwardArgs, targetSig.ReturnType, span);
            var bodyStmts = new List<ResolvedStmt>(1);
            if (exposedReturn == EraType.Void)
            {
                bodyStmts.Add(new ResolvedExprStmt(callExpr, span));
            }
            else
            {
                bodyStmts.Add(new ResolvedReturnStmt(WrapIfWidening(callExpr, exposedReturn), span));
            }

            var wrapperFn = new ResolvedFunction(
                wrapperIdx,
                "__fnref_" + targetSig.Index + "_" + wrapperIdx,
                allAbiParams.Count,
                allAbiParams,
                exposedReturn,
                localNames.Count,
                localNames,
                bodyStmts,
                false,
                span);

            var wrapperSig = new FunctionSignature();
            wrapperSig.Index = wrapperIdx;
            wrapperSig.Name = wrapperFn.Name;
            wrapperSig.Arity = wrapperFn.Arity;
            wrapperSig.ParamTypes = allAbiParams;
            wrapperSig.ReturnType = exposedReturn;
            wrapperSig.PrebuiltLambda = wrapperFn;
            _functionList.Add(wrapperSig);

            return new ResolvedLambdaExpr(wrapperIdx, new List<ResolvedExpr>(), EraType.Function(exposedParams, exposedReturn), span);
        }

        private bool TryResolveNamedFunctionTarget(ExprNode expr, LocalScope scope, TypeSignature currentType, out FunctionSignature targetSig)
        {
            var id = expr as IdentExpr;
            if (id != null)
            {
                ResolvedExpr dummy;
                if (!scope.TryResolveWithCapture(id.Name, id.Span, out dummy))
                {
                    if (currentType != null && currentType.StaticMethods.TryGetValue(id.Name, out targetSig))
                    {
                        return true;
                    }
                    if (_functions.TryGetValue(id.Name, out targetSig))
                    {
                        return true;
                    }
                }
                targetSig = null;
                return false;
            }

            var mem = expr as MemberAccessExpr;
            if (mem != null && mem.Target is IdentExpr)
            {
                string typeName = ((IdentExpr)mem.Target).Name;
                ResolvedExpr dummy;
                bool isLocal = scope.TryResolveWithCapture(typeName, mem.Target.Span, out dummy) ||
                               (currentType != null && currentType.Fields.ContainsKey(typeName));
                if (!isLocal)
                {
                    TypeSignature ts;
                    if (_typesByName.TryGetValue(typeName, out ts) && ts.StaticMethods.TryGetValue(mem.MemberName, out targetSig))
                    {
                        return true;
                    }
                    GenericTypeTemplate tpl;
                    if (_typeTemplates.TryGetValue(typeName, out tpl) && tpl.StaticConcreteMethods.TryGetValue(mem.MemberName, out targetSig))
                    {
                        return true;
                    }
                }
            }

            targetSig = null;
            return false;
        }

        private ResolvedExpr AnalyzeExpr(ExprNode expr, LocalScope scope, TypeSignature currentType, Dictionary<string, EraType> typeSubst, EraType expectedType)
        {
            if (expr is IntLiteralExpr) return new ResolvedInt32Expr(((IntLiteralExpr)expr).Value, expr.Span);
            if (expr is LongLiteralExpr) return new ResolvedInt64Expr(((LongLiteralExpr)expr).Value, expr.Span);
            if (expr is FloatLiteralExpr) return new ResolvedFloat32Expr(((FloatLiteralExpr)expr).Value, expr.Span);
            if (expr is NumberLiteralExpr) return new ResolvedNumberExpr(((NumberLiteralExpr)expr).Value, expr.Span);
            if (expr is BoolLiteralExpr) return new ResolvedBoolExpr(((BoolLiteralExpr)expr).Value, expr.Span);
            if (expr is StringLiteralExpr) return new ResolvedStringExpr(((StringLiteralExpr)expr).Value, expr.Span);
            if (expr is NullLiteralExpr) return new ResolvedNullExpr(expr.Span);

            if (expr is NewListExpr)
            {
                var nl = (NewListExpr)expr;
                EraType elemType;
                if (nl.ElementTypeRef != null)
                {
                    elemType = ParseTypeRef(nl.ElementTypeRef, false, typeSubst);
                }
                else if (expectedType != null && expectedType.Kind == EraTypeKind.List)
                {
                    elemType = expectedType.ElementType;
                }
                else
                {
                    throw new SemanticException("Cannot infer element type for 'new List'; specify 'new List of <Type>' or add a variable type annotation", nl.Span);
                }
                return new ResolvedNewListExpr(EraType.ListOf(elemType), nl.Span);
            }

            if (expr is NewObjectExpr)
            {
                return AnalyzeNewObjectExpr((NewObjectExpr)expr, scope, currentType, typeSubst, expectedType);
            }

            if (expr is TernaryExpr)
            {
                var tern = (TernaryExpr)expr;
                ResolvedExpr cond = AnalyzeTypedExpr(tern.Condition, scope, EraType.Boolean, currentType, typeSubst);
                ResolvedExpr thenVal = AnalyzeExpr(tern.ThenExpr, scope, currentType, typeSubst, expectedType);
                ResolvedExpr elseVal = AnalyzeExpr(tern.ElseExpr, scope, currentType, typeSubst, expectedType);
                if (thenVal.Type == EraType.Void || elseVal.Type == EraType.Void)
                {
                    throw new SemanticException("Ternary branches must produce values", tern.Span);
                }
                if (thenVal.Type.Equals(elseVal.Type))
                {
                    return new ResolvedTernaryExpr(cond, thenVal, elseVal, thenVal.Type, tern.Span);
                }
                if (thenVal.Type.IsNumeric && elseVal.Type.IsNumeric)
                {
                    EraType common = EraType.PromoteNumeric(thenVal.Type, elseVal.Type);
                    return new ResolvedTernaryExpr(
                        cond,
                        WrapIfWidening(thenVal, common),
                        WrapIfWidening(elseVal, common),
                        common,
                        tern.Span);
                }
                if (thenVal.Type.IsReferenceType && elseVal.Type == EraType.Null)
                {
                    return new ResolvedTernaryExpr(cond, thenVal, elseVal, thenVal.Type, tern.Span);
                }
                if (elseVal.Type.IsReferenceType && thenVal.Type == EraType.Null)
                {
                    return new ResolvedTernaryExpr(cond, thenVal, elseVal, elseVal.Type, tern.Span);
                }
                throw new SemanticException(
                    string.Format("Incompatible branch types in ternary expression: '{0}' and '{1}'", FormatTypeName(thenVal.Type), FormatTypeName(elseVal.Type)),
                    tern.Span);
            }

            if (expr is IndexExpr)
            {
                var idx = (IndexExpr)expr;
                ResolvedExpr target = AnalyzeValueExpr(idx.Target, scope, currentType, typeSubst);
                ResolvedExpr indexVal = AnalyzeTypedExpr(idx.Index, scope, EraType.Int32, currentType, typeSubst);
                if (target.Type.Kind == EraTypeKind.List)
                {
                    return new ResolvedListGetExpr(target, indexVal, target.Type.ElementType, idx.Span);
                }
                if (target.Type == EraType.String)
                {
                    return new ResolvedStringSliceExpr(target, indexVal, new ResolvedInt32Expr(1, idx.Span), idx.Span);
                }
                throw new SemanticException(string.Format("Cannot index value of type '{0}'", FormatTypeName(target.Type)), idx.Span);
            }

            if (expr is LambdaExpr)
            {
                var lam = (LambdaExpr)expr;
                List<EraType> expParams = null;
                EraType expRet = null;
                if (expectedType != null && expectedType.Kind == EraTypeKind.Function)
                {
                    expParams = expectedType.ParamTypes;
                    expRet = expectedType.ReturnType;
                }
                return AnalyzeLambda(lam, expParams, expRet, scope, currentType, typeSubst);
            }

            if (expr is InvokeExpr)
            {
                var inv = (InvokeExpr)expr;
                ResolvedExpr target = AnalyzeValueExpr(inv.Target, scope, currentType, typeSubst);
                if (target.Type.Kind != EraTypeKind.Function)
                {
                    throw new SemanticException(
                        string.Format("Expression of type '{0}' is not callable", FormatTypeName(target.Type)),
                        inv.Span);
                }
                return AnalyzeIndirectInvoke(target, inv.Arguments, target.Type, scope, currentType, typeSubst, inv.Span);
            }

            if (expr is MemberAccessExpr)
            {
                return AnalyzeMemberAccess((MemberAccessExpr)expr, scope, currentType, typeSubst, expectedType);
            }

            if (expr is MethodCallExpr)
            {
                return AnalyzeMethodCall((MethodCallExpr)expr, scope, currentType, typeSubst);
            }

            if (expr is IdentExpr)
            {
                var id = (IdentExpr)expr;

                ResolvedExpr varOrCapture;
                if (scope.TryResolveWithCapture(id.Name, id.Span, out varOrCapture))
                {
                    return varOrCapture;
                }

                if (string.Equals(id.Name, "this", StringComparison.Ordinal))
                {
                    throw new SemanticException("Keyword 'this' is reserved for future use", id.Span);
                }

                // Named function reference where a function type is expected (e.g. filter(isEven))
                if (expectedType != null && expectedType.Kind == EraTypeKind.Function)
                {
                    FunctionSignature fnRefSig;
                    if (currentType != null && currentType.StaticMethods.TryGetValue(id.Name, out fnRefSig))
                    {
                        return SynthesizeFunctionRefClosure(fnRefSig, expectedType, id.Span);
                    }
                    if (_functions.TryGetValue(id.Name, out fnRefSig))
                    {
                        return SynthesizeFunctionRefClosure(fnRefSig, expectedType, id.Span);
                    }
                }

                if (_functions.ContainsKey(id.Name) || _genericFunctions.ContainsKey(id.Name))
                {
                    throw new SemanticException(string.Format("Function '{0}' cannot be used as a value", id.Name), id.Span);
                }

                FieldSignature fieldSig;
                if (currentType != null && currentType.Fields.TryGetValue(id.Name, out fieldSig))
                {
                    var selfExpr = ResolveThisExpr(scope, currentType, id.Span);
                    return new ResolvedGetFieldExpr(selfExpr, fieldSig.Index, fieldSig.Name, fieldSig.Type, id.Span);
                }

                StaticFieldSignature staticSig;
                if (currentType != null && currentType.StaticFields.TryGetValue(id.Name, out staticSig))
                {
                    return CloneConstantExpr(staticSig.ConstantValue, id.Span);
                }

                if (string.Equals(id.Name, "Print", StringComparison.Ordinal))
                {
                    throw new SemanticException("Undefined variable 'Print' — did you mean lowercase 'print'?", id.Span);
                }

                throw new SemanticException(string.Format("Undefined variable '{0}'", id.Name), id.Span);
            }

            if (expr is UnaryExpr)
            {
                var un = (UnaryExpr)expr;
                if (un.Op == UnaryOp.Not)
                {
                    return new ResolvedUnaryExpr(un.Op, AnalyzeTypedExpr(un.Operand, scope, EraType.Boolean, currentType, typeSubst), EraType.Boolean, un.Span);
                }
                ResolvedExpr operand = AnalyzeValueExpr(un.Operand, scope, currentType, typeSubst);
                if (!operand.Type.IsNumeric)
                {
                    throw new SemanticException(string.Format("Unary operator requires a numeric operand, got '{0}'", FormatTypeName(operand.Type)), un.Span);
                }
                return new ResolvedUnaryExpr(un.Op, operand, operand.Type, un.Span);
            }

            if (expr is BinaryExpr)
            {
                return AnalyzeBinaryExpr((BinaryExpr)expr, scope, currentType, typeSubst);
            }

            if (expr is CallExpr)
            {
                return AnalyzeCallExpr((CallExpr)expr, scope, currentType, typeSubst);
            }

            throw new SemanticException("Unsupported expression node", expr.Span);
        }

        private ResolvedExpr AnalyzeNewObjectExpr(
            NewObjectExpr no,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            EraType expectedType)
        {
            TypeSignature ts = null;
            if (no.TypeArgs.Count > 0)
            {
                GenericTypeTemplate tpl;
                if (!_typeTemplates.TryGetValue(no.TypeName, out tpl))
                {
                    throw new SemanticException(string.Format("Type '{0}' is not generic or unknown", no.TypeName), no.Span);
                }
                var args = new List<EraType>(no.TypeArgs.Count);
                for (int i = 0; i < no.TypeArgs.Count; i++)
                {
                    args.Add(ParseTypeRef(no.TypeArgs[i], false, typeSubst));
                }
                EraType objType = InstantiateGenericType(tpl, args, no.Span);
                ts = _typeList[objType.ObjectTypeId];
            }
            else if (_typeTemplates.ContainsKey(no.TypeName))
            {
                GenericTypeTemplate tpl = _typeTemplates[no.TypeName];

                // 1. Infer generic type arguments from LHS expected type (e.g. Map of Integer and String m = new Map;)
                if (expectedType != null && expectedType.Kind == EraTypeKind.Object &&
                    expectedType.ObjectTypeId >= 0 && expectedType.ObjectTypeId < _typeList.Count)
                {
                    TypeSignature expTs = _typeList[expectedType.ObjectTypeId];
                    if (string.Equals(expTs.TemplateBaseName, no.TypeName, StringComparison.Ordinal) &&
                        expTs.TemplateArgs.Count == tpl.Decl.TypeParams.Count)
                    {
                        ts = expTs;
                    }
                }

                // 2. Infer generic type arguments from constructor arguments (e.g. new Wrapper(42) -> Wrapper<int>)
                if (ts == null && tpl.Decl.Constructors.Count == 1 &&
                    no.Arguments.Count > 0 &&
                    tpl.Decl.Constructors[0].Params.Count == no.Arguments.Count)
                {
                    ConstructorDeclNode ctor = tpl.Decl.Constructors[0];
                    var paramToField = CollectConstructorParamFieldMap(ctor.Body);
                    var typeParamSet = new HashSet<string>(tpl.Decl.TypeParams, StringComparer.Ordinal);
                    var bindings = new Dictionary<string, EraType>(StringComparer.Ordinal);
                    for (int i = 0; i < no.Arguments.Count; i++)
                    {
                        ResolvedExpr argVal = AnalyzeValueExpr(no.Arguments[i], scope, currentType, typeSubst);
                        TypeRefNode pattern = InferConstructorParamTypeRef(tpl.Decl, ctor, ctor.Params[i], paramToField);
                        UnifyTypePattern(pattern, argVal.Type, typeParamSet, bindings, no.Arguments[i].Span);
                    }
                    bool allBound = true;
                    var inferredArgs = new List<EraType>(tpl.Decl.TypeParams.Count);
                    for (int i = 0; i < tpl.Decl.TypeParams.Count; i++)
                    {
                        EraType bound;
                        if (!bindings.TryGetValue(tpl.Decl.TypeParams[i], out bound))
                        {
                            allBound = false;
                            break;
                        }
                        inferredArgs.Add(bound);
                    }
                    if (allBound)
                    {
                        EraType objType = InstantiateGenericType(tpl, inferredArgs, no.Span);
                        ts = _typeList[objType.ObjectTypeId];
                    }
                }

                if (ts == null)
                {
                    throw new SemanticException(string.Format("Generic type '{0}' requires type argument(s) in 'new'", no.TypeName), no.Span);
                }
            }
            else if (!_typesByName.TryGetValue(no.TypeName, out ts))
            {
                throw new SemanticException(string.Format("Unknown type '{0}' in 'new'", no.TypeName), no.Span);
            }

            int ctorIndex = -1;
            var resolvedArgs = new List<ResolvedExpr>(no.Arguments.Count);
            if (ts.Constructor != null)
            {
                ctorIndex = ts.Constructor.Index;
                int expectedArgs = ts.Constructor.Arity - 1;
                if (no.Arguments.Count != expectedArgs)
                {
                    throw new SemanticException(string.Format("Constructor for '{0}' expects {1} argument(s), got {2}", ts.Name, expectedArgs, no.Arguments.Count), no.Span);
                }
                for (int i = 0; i < no.Arguments.Count; i++)
                {
                    resolvedArgs.Add(AnalyzeTypedExpr(no.Arguments[i], scope, ts.Constructor.ParamTypes[1 + i], currentType, typeSubst));
                }
            }
            else if (no.Arguments.Count != 0)
            {
                throw new SemanticException(string.Format("Default constructor for '{0}' expects 0 arguments, got {1}", ts.Name, no.Arguments.Count), no.Span);
            }

            return new ResolvedNewObjectExpr(ts.TypeId, ts.Name, ctorIndex, resolvedArgs, ts.Type, no.Span);
        }

        private bool TryResolveZeroArgConversion(ResolvedExpr target, string name, SourceSpan span, out ResolvedExpr result)
        {
            result = null;
            if (target.Type.IsNumeric)
            {
                if (string.Equals(name, "toInt", StringComparison.Ordinal))
                {
                    if (target.Type == EraType.Int32) { result = target; return true; }
                    ConvKind conv;
                    TryGetExplicitConvKind(target.Type, EraType.Int32, out conv);
                    result = new ResolvedConvertExpr(target, EraType.Int32, conv, span);
                    return true;
                }
                if (string.Equals(name, "toLong", StringComparison.Ordinal))
                {
                    if (target.Type == EraType.Int64) { result = target; return true; }
                    ConvKind conv;
                    TryGetExplicitConvKind(target.Type, EraType.Int64, out conv);
                    result = new ResolvedConvertExpr(target, EraType.Int64, conv, span);
                    return true;
                }
                if (string.Equals(name, "toFloat", StringComparison.Ordinal))
                {
                    if (target.Type == EraType.Float32) { result = target; return true; }
                    ConvKind conv;
                    TryGetExplicitConvKind(target.Type, EraType.Float32, out conv);
                    result = new ResolvedConvertExpr(target, EraType.Float32, conv, span);
                    return true;
                }
                if (string.Equals(name, "toDouble", StringComparison.Ordinal))
                {
                    if (target.Type == EraType.Double) { result = target; return true; }
                    ConvKind conv;
                    TryGetExplicitConvKind(target.Type, EraType.Double, out conv);
                    result = new ResolvedConvertExpr(target, EraType.Double, conv, span);
                    return true;
                }
                if (string.Equals(name, "toString", StringComparison.Ordinal))
                {
                    result = ConvertToStringExpr(target, span);
                    return true;
                }
            }
            else if (target.Type == EraType.Boolean)
            {
                if (string.Equals(name, "toString", StringComparison.Ordinal))
                {
                    result = ConvertToStringExpr(target, span);
                    return true;
                }
            }
            else if (target.Type == EraType.String)
            {
                if (string.Equals(name, "toInt", StringComparison.Ordinal))
                {
                    ResolvedExpr asLong = MakeUnarySyscall(SysStrToI64, "_str_to_i64", target, EraType.Int64, span);
                    result = new ResolvedConvertExpr(asLong, EraType.Int32, ConvKind.L2I, span);
                    return true;
                }
                if (string.Equals(name, "toLong", StringComparison.Ordinal))
                {
                    result = MakeUnarySyscall(SysStrToI64, "_str_to_i64", target, EraType.Int64, span);
                    return true;
                }
                if (string.Equals(name, "toFloat", StringComparison.Ordinal))
                {
                    ResolvedExpr asDbl = MakeUnarySyscall(SysStrToF64, "_str_to_f64", target, EraType.Double, span);
                    result = new ResolvedConvertExpr(asDbl, EraType.Float32, ConvKind.D2F, span);
                    return true;
                }
                if (string.Equals(name, "toDouble", StringComparison.Ordinal))
                {
                    result = MakeUnarySyscall(SysStrToF64, "_str_to_f64", target, EraType.Double, span);
                    return true;
                }
                if (string.Equals(name, "toString", StringComparison.Ordinal))
                {
                    result = target;
                    return true;
                }
            }
            return false;
        }

        private bool TryResolveZeroArgStringMember(ResolvedExpr target, string name, SourceSpan span, out ResolvedExpr result)
        {
            if (string.Equals(name, "length", StringComparison.Ordinal) || string.Equals(name, "size", StringComparison.Ordinal))
            {
                result = new ResolvedStringLenExpr(target, span);
                return true;
            }
            if (string.Equals(name, "isEmpty", StringComparison.Ordinal))
            {
                result = new ResolvedBinaryExpr(BinaryOp.Eq, new ResolvedStringLenExpr(target, span), new ResolvedInt32Expr(0, span), EraType.Boolean, span);
                return true;
            }
            if (string.Equals(name, "toUpperCase", StringComparison.Ordinal))
            {
                result = MakeUnarySyscall(SysStrUpper, "_str_upper", target, EraType.String, span);
                return true;
            }
            if (string.Equals(name, "toLowerCase", StringComparison.Ordinal))
            {
                result = MakeUnarySyscall(SysStrLower, "_str_lower", target, EraType.String, span);
                return true;
            }
            if (string.Equals(name, "trim", StringComparison.Ordinal))
            {
                result = MakeUnarySyscall(SysStrTrim, "_str_trim", target, EraType.String, span);
                return true;
            }
            if (string.Equals(name, "hashCode", StringComparison.Ordinal))
            {
                result = MakeUnarySyscall(SysStrHashCode, "_str_hash_code", target, EraType.Int32, span);
                return true;
            }
            return TryResolveZeroArgConversion(target, name, span, out result);
        }

        private bool TryResolveZeroArgListMember(ResolvedExpr target, string name, SourceSpan span, out ResolvedExpr result)
        {
            if (string.Equals(name, "length", StringComparison.Ordinal) || string.Equals(name, "size", StringComparison.Ordinal))
            {
                result = new ResolvedListLenExpr(target, span);
                return true;
            }
            if (string.Equals(name, "isEmpty", StringComparison.Ordinal))
            {
                result = new ResolvedBinaryExpr(BinaryOp.Eq, new ResolvedListLenExpr(target, span), new ResolvedInt32Expr(0, span), EraType.Boolean, span);
                return true;
            }
            if (string.Equals(name, "clear", StringComparison.Ordinal))
            {
                result = MakeUnarySyscall(SysListClear, "_list_clear", target, EraType.Void, span);
                return true;
            }
            result = null;
            return false;
        }

        private ResolvedExpr AnalyzeMemberAccess(
            MemberAccessExpr mem,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            EraType expectedType)
        {
            var targetId = mem.Target as IdentExpr;
            if (targetId != null)
            {
                ResolvedExpr dummyVar;
                bool isLocal = scope.TryResolveWithCapture(targetId.Name, targetId.Span, out dummyVar) ||
                               (currentType != null && currentType.Fields.ContainsKey(targetId.Name));
                if (!isLocal)
                {
                    TypeSignature staticTs;
                    if (_typesByName.TryGetValue(targetId.Name, out staticTs))
                    {
                        StaticFieldSignature sfs;
                        if (staticTs.StaticFields.TryGetValue(mem.MemberName, out sfs))
                        {
                            return CloneConstantExpr(sfs.ConstantValue, mem.Span);
                        }
                        FunctionSignature staticFn;
                        if (expectedType != null && expectedType.Kind == EraTypeKind.Function &&
                            staticTs.StaticMethods.TryGetValue(mem.MemberName, out staticFn))
                        {
                            return SynthesizeFunctionRefClosure(staticFn, expectedType, mem.Span);
                        }
                        throw new SemanticException(string.Format("Type '{0}' has no static field '{1}'", staticTs.Name, mem.MemberName), mem.Span);
                    }
                    GenericTypeTemplate staticTpl;
                    if (_typeTemplates.TryGetValue(targetId.Name, out staticTpl))
                    {
                        StaticFieldSignature sfs;
                        if (staticTpl.StaticFields.TryGetValue(mem.MemberName, out sfs))
                        {
                            return CloneConstantExpr(sfs.ConstantValue, mem.Span);
                        }
                        FunctionSignature staticFn;
                        if (expectedType != null && expectedType.Kind == EraTypeKind.Function &&
                            staticTpl.StaticConcreteMethods.TryGetValue(mem.MemberName, out staticFn))
                        {
                            return SynthesizeFunctionRefClosure(staticFn, expectedType, mem.Span);
                        }
                        throw new SemanticException(string.Format("Type '{0}' has no static field '{1}'", staticTpl.Decl.Name, mem.MemberName), mem.Span);
                    }
                }
            }

            ResolvedExpr target = AnalyzeValueExpr(mem.Target, scope, currentType, typeSubst);
            if (target.Type == EraType.Null)
            {
                throw new SemanticException(string.Format("Cannot access member '{0}' on 'null'", mem.MemberName), mem.Span);
            }
            if (target.Type == EraType.String)
            {
                ResolvedExpr strRes;
                if (TryResolveZeroArgStringMember(target, mem.MemberName, mem.Span, out strRes))
                {
                    return strRes;
                }
                throw new SemanticException(string.Format("Type 'String' has no property '{0}'", mem.MemberName), mem.Span);
            }
            if (target.Type.Kind == EraTypeKind.List)
            {
                ResolvedExpr listRes;
                if (TryResolveZeroArgListMember(target, mem.MemberName, mem.Span, out listRes))
                {
                    return listRes;
                }
                throw new SemanticException(string.Format("Type '{0}' has no property '{1}'", FormatTypeName(target.Type), mem.MemberName), mem.Span);
            }
            if (target.Type.IsNumeric || target.Type == EraType.Boolean)
            {
                ResolvedExpr convRes;
                if (TryResolveZeroArgConversion(target, mem.MemberName, mem.Span, out convRes))
                {
                    return convRes;
                }
                throw new SemanticException(string.Format("Type '{0}' has no member '{1}'", FormatTypeName(target.Type), mem.MemberName), mem.Span);
            }
            if (target.Type.Kind == EraTypeKind.Object)
            {
                TypeSignature ts = _typeList[target.Type.ObjectTypeId];
                FieldSignature fSig;
                if (ts.Fields.TryGetValue(mem.MemberName, out fSig))
                {
                    return new ResolvedGetFieldExpr(target, fSig.Index, fSig.Name, fSig.Type, mem.Span);
                }
                StaticFieldSignature sfSig;
                if (ts.StaticFields.TryGetValue(mem.MemberName, out sfSig))
                {
                    return CloneConstantExpr(sfSig.ConstantValue, mem.Span);
                }
                FunctionSignature zeroArgMethod;
                if (ts.Methods.TryGetValue(mem.MemberName, out zeroArgMethod) && zeroArgMethod.Arity == 1)
                {
                    var mArgs = new List<ResolvedExpr>(1);
                    mArgs.Add(target);
                    return new ResolvedCallExpr(zeroArgMethod.Index, zeroArgMethod.Name, mArgs, zeroArgMethod.ReturnType, mem.Span);
                }
                throw new SemanticException(string.Format("Type '{0}' has no field '{1}'", ts.Name, mem.MemberName), mem.Span);
            }

            throw new SemanticException(string.Format("Type '{0}' has no member '{1}'", FormatTypeName(target.Type), mem.MemberName), mem.Span);
        }

        private ResolvedExpr AnalyzeMethodCall(MethodCallExpr mcall, LocalScope scope, TypeSignature currentType, Dictionary<string, EraType> typeSubst)
        {
            // Check TypeName.staticMethod(...) first when target is an unbound type or generic template name.
            var targetId = mcall.Target as IdentExpr;
            if (targetId != null)
            {
                ResolvedExpr dummyVar;
                bool isLocalOrField = scope.TryResolveWithCapture(targetId.Name, targetId.Span, out dummyVar) ||
                                      (currentType != null && currentType.Fields.ContainsKey(targetId.Name));
                if (!isLocalOrField)
                {
                    TypeSignature staticTs;
                    if (_typesByName.TryGetValue(targetId.Name, out staticTs))
                    {
                        GenericFunctionTemplate gStatic;
                        if (staticTs.GenericStaticMethods.TryGetValue(mcall.MethodName, out gStatic))
                        {
                            return ResolveGenericFunctionCall(gStatic, null, mcall.TypeArgs, mcall.Arguments, scope, currentType, typeSubst, mcall.Span);
                        }
                        FunctionSignature sMethod;
                        if (staticTs.StaticMethods.TryGetValue(mcall.MethodName, out sMethod))
                        {
                            return AnalyzeDirectCall(sMethod, mcall.Arguments, mcall.TypeArgs, scope, currentType, typeSubst, mcall.Span);
                        }
                        throw new SemanticException(string.Format("Type '{0}' has no static method '{1}'", staticTs.Name, mcall.MethodName), mcall.Span);
                    }
                    GenericTypeTemplate staticTpl;
                    if (_typeTemplates.TryGetValue(targetId.Name, out staticTpl))
                    {
                        GenericFunctionTemplate gStatic;
                        if (staticTpl.StaticGenericMethods.TryGetValue(mcall.MethodName, out gStatic))
                        {
                            return ResolveGenericFunctionCall(gStatic, null, mcall.TypeArgs, mcall.Arguments, scope, currentType, typeSubst, mcall.Span);
                        }
                        FunctionSignature sMethod;
                        if (staticTpl.StaticConcreteMethods.TryGetValue(mcall.MethodName, out sMethod))
                        {
                            return AnalyzeDirectCall(sMethod, mcall.Arguments, mcall.TypeArgs, scope, currentType, typeSubst, mcall.Span);
                        }
                        throw new SemanticException(string.Format("Type '{0}' has no static method '{1}'", staticTpl.Decl.Name, mcall.MethodName), mcall.Span);
                    }
                }
            }

            ResolvedExpr target = AnalyzeValueExpr(mcall.Target, scope, currentType, typeSubst);
            if (target.Type == EraType.Null)
            {
                throw new SemanticException(string.Format("Cannot call method '{0}' on 'null'", mcall.MethodName), mcall.Span);
            }

            if (target.Type.IsNumeric || target.Type == EraType.Boolean)
            {
                if (mcall.TypeArgs.Count != 0) throw new SemanticException("Primitive conversion methods do not accept generic type arguments", mcall.Span);
                if (mcall.Arguments.Count != 0) throw new SemanticException(string.Format("Method '{0}.{1}' expects 0 arguments", FormatTypeName(target.Type), mcall.MethodName), mcall.Span);
                ResolvedExpr convRes;
                if (TryResolveZeroArgConversion(target, mcall.MethodName, mcall.Span, out convRes))
                {
                    return convRes;
                }
                throw new SemanticException(string.Format("Type '{0}' has no method '{1}'", FormatTypeName(target.Type), mcall.MethodName), mcall.Span);
            }

            if (target.Type == EraType.String)
            {
                if (mcall.TypeArgs.Count != 0) throw new SemanticException("String methods do not accept generic type arguments", mcall.Span);
                if (mcall.Arguments.Count == 0)
                {
                    ResolvedExpr zeroStrRes;
                    if (TryResolveZeroArgStringMember(target, mcall.MethodName, mcall.Span, out zeroStrRes))
                    {
                        return zeroStrRes;
                    }
                }
                if (string.Equals(mcall.MethodName, "byteAt", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("String.byteAt expects 1 argument", mcall.Span);
                    return new ResolvedStringByteAtExpr(target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.Int32, currentType, typeSubst), mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "charAt", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("String.charAt expects 1 argument", mcall.Span);
                    return new ResolvedStringSliceExpr(
                        target,
                        AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.Int32, currentType, typeSubst),
                        new ResolvedInt32Expr(1, mcall.Span),
                        mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "slice", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 2) throw new SemanticException("String.slice expects 2 arguments (start, length)", mcall.Span);
                    return new ResolvedStringSliceExpr(
                        target,
                        AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.Int32, currentType, typeSubst),
                        AnalyzeTypedExpr(mcall.Arguments[1], scope, EraType.Int32, currentType, typeSubst),
                        mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "substring", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count == 1)
                    {
                        return new ResolvedStringSubstringExpr(
                            target,
                            AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.Int32, currentType, typeSubst),
                            null,
                            mcall.Span);
                    }
                    if (mcall.Arguments.Count == 2)
                    {
                        return new ResolvedStringSubstringExpr(
                            target,
                            AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.Int32, currentType, typeSubst),
                            AnalyzeTypedExpr(mcall.Arguments[1], scope, EraType.Int32, currentType, typeSubst),
                            mcall.Span);
                    }
                    throw new SemanticException("String.substring expects 1 or 2 arguments (start[, end])", mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "indexOf", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("String.indexOf expects 1 argument", mcall.Span);
                    return MakeBinarySyscall(SysStrIndexOf, "_str_index_of", target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.String, currentType, typeSubst), EraType.Int32, mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "lastIndexOf", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("String.lastIndexOf expects 1 argument", mcall.Span);
                    return MakeBinarySyscall(SysStrLastIndexOf, "_str_last_index_of", target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.String, currentType, typeSubst), EraType.Int32, mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "contains", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("String.contains expects 1 argument", mcall.Span);
                    ResolvedExpr idx = MakeBinarySyscall(SysStrIndexOf, "_str_index_of", target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.String, currentType, typeSubst), EraType.Int32, mcall.Span);
                    return new ResolvedBinaryExpr(BinaryOp.Ge, idx, new ResolvedInt32Expr(0, mcall.Span), EraType.Boolean, mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "startsWith", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("String.startsWith expects 1 argument", mcall.Span);
                    ResolvedExpr idx = MakeBinarySyscall(SysStrIndexOf, "_str_index_of", target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.String, currentType, typeSubst), EraType.Int32, mcall.Span);
                    return new ResolvedBinaryExpr(BinaryOp.Eq, idx, new ResolvedInt32Expr(0, mcall.Span), EraType.Boolean, mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "endsWith", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("String.endsWith expects 1 argument", mcall.Span);
                    return new ResolvedStringEndsWithExpr(target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.String, currentType, typeSubst), mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "replace", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 2) throw new SemanticException("String.replace expects 2 arguments (old, replacement)", mcall.Span);
                    var repArgs = new List<ResolvedExpr>(3);
                    repArgs.Add(target);
                    repArgs.Add(AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.String, currentType, typeSubst));
                    repArgs.Add(AnalyzeTypedExpr(mcall.Arguments[1], scope, EraType.String, currentType, typeSubst));
                    return new ResolvedSyscallExpr(SysStrReplace, "_str_replace", repArgs, EraType.String, mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "split", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("String.split expects 1 argument", mcall.Span);
                    return MakeBinarySyscall(SysStrSplit, "_str_split", target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.String, currentType, typeSubst), EraType.ListOf(EraType.String), mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "equals", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("String.equals expects 1 argument", mcall.Span);
                    return new ResolvedBinaryExpr(BinaryOp.Eq, target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.String, currentType, typeSubst), EraType.Boolean, mcall.Span);
                }
                throw new SemanticException(string.Format("Type 'String' has no method '{0}'", mcall.MethodName), mcall.Span);
            }

            if (target.Type.Kind == EraTypeKind.List)
            {
                if (mcall.TypeArgs.Count != 0) throw new SemanticException("List methods do not accept generic type arguments", mcall.Span);
                EraType elemType = target.Type.ElementType;
                if (mcall.Arguments.Count == 0)
                {
                    ResolvedExpr zeroListRes;
                    if (TryResolveZeroArgListMember(target, mcall.MethodName, mcall.Span, out zeroListRes))
                    {
                        return zeroListRes;
                    }
                }
                if (string.Equals(mcall.MethodName, "add", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("List.add expects 1 argument", mcall.Span);
                    return new ResolvedListAddExpr(target, AnalyzeTypedExpr(mcall.Arguments[0], scope, elemType, currentType, typeSubst), elemType, mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "get", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("List.get expects 1 argument", mcall.Span);
                    return new ResolvedListGetExpr(target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.Int32, currentType, typeSubst), elemType, mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "set", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 2) throw new SemanticException("List.set expects 2 arguments (index, value)", mcall.Span);
                    return new ResolvedListSetExpr(
                        target,
                        AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.Int32, currentType, typeSubst),
                        AnalyzeTypedExpr(mcall.Arguments[1], scope, elemType, currentType, typeSubst),
                        elemType,
                        mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "insert", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 2) throw new SemanticException("List.insert expects 2 arguments (index, value)", mcall.Span);
                    return new ResolvedListInsertExpr(
                        target,
                        AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.Int32, currentType, typeSubst),
                        AnalyzeTypedExpr(mcall.Arguments[1], scope, elemType, currentType, typeSubst),
                        elemType,
                        mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "removeAt", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("List.removeAt expects 1 argument", mcall.Span);
                    return MakeBinarySyscall(SysListRemoveAt, "_list_remove_at", target, AnalyzeTypedExpr(mcall.Arguments[0], scope, EraType.Int32, currentType, typeSubst), EraType.Void, mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "indexOf", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("List.indexOf expects 1 argument", mcall.Span);
                    return new ResolvedListIndexOfExpr(target, AnalyzeTypedExpr(mcall.Arguments[0], scope, elemType, currentType, typeSubst), elemType, mcall.Span);
                }
                if (string.Equals(mcall.MethodName, "contains", StringComparison.Ordinal))
                {
                    if (mcall.Arguments.Count != 1) throw new SemanticException("List.contains expects 1 argument", mcall.Span);
                    var idxOf = new ResolvedListIndexOfExpr(target, AnalyzeTypedExpr(mcall.Arguments[0], scope, elemType, currentType, typeSubst), elemType, mcall.Span);
                    return new ResolvedBinaryExpr(BinaryOp.Ge, idxOf, new ResolvedInt32Expr(0, mcall.Span), EraType.Boolean, mcall.Span);
                }
                throw new SemanticException(string.Format("Type '{0}' has no method '{1}'", FormatTypeName(target.Type), mcall.MethodName), mcall.Span);
            }

            if (target.Type.Kind == EraTypeKind.Object)
            {
                TypeSignature ts = _typeList[target.Type.ObjectTypeId];
                GenericFunctionTemplate gMethod;
                if (ts.GenericMethods.TryGetValue(mcall.MethodName, out gMethod))
                {
                    return ResolveGenericFunctionCall(gMethod, target, mcall.TypeArgs, mcall.Arguments, scope, currentType, typeSubst, mcall.Span);
                }
                FunctionSignature mSig;
                if (ts.Methods.TryGetValue(mcall.MethodName, out mSig))
                {
                    if (mcall.TypeArgs.Count != 0) throw new SemanticException(string.Format("Method '{0}.{1}' is not generic", ts.Name, mcall.MethodName), mcall.Span);
                    int userArity = mSig.Arity - 1;
                    if (mcall.Arguments.Count != userArity)
                    {
                        throw new SemanticException(string.Format("Method '{0}.{1}' expects {2} argument(s), got {3}", ts.Name, mcall.MethodName, userArity, mcall.Arguments.Count), mcall.Span);
                    }
                    var allArgs = new List<ResolvedExpr>(mSig.Arity);
                    allArgs.Add(target);
                    for (int i = 0; i < mcall.Arguments.Count; i++)
                    {
                        allArgs.Add(AnalyzeTypedExpr(mcall.Arguments[i], scope, mSig.ParamTypes[1 + i], currentType, typeSubst));
                    }
                    return new ResolvedCallExpr(mSig.Index, mSig.Name, allArgs, mSig.ReturnType, mcall.Span);
                }
                FieldSignature fSig;
                if (ts.Fields.TryGetValue(mcall.MethodName, out fSig) && fSig.Type.Kind == EraTypeKind.Function)
                {
                    var getFn = new ResolvedGetFieldExpr(target, fSig.Index, fSig.Name, fSig.Type, mcall.Span);
                    return AnalyzeIndirectInvoke(getFn, mcall.Arguments, fSig.Type, scope, currentType, typeSubst, mcall.Span);
                }
                throw new SemanticException(string.Format("Type '{0}' has no method '{1}'", ts.Name, mcall.MethodName), mcall.Span);
            }

            throw new SemanticException(string.Format("Type '{0}' does not support method calls", FormatTypeName(target.Type)), mcall.Span);
        }

        private ResolvedExpr AnalyzeBinaryExpr(BinaryExpr bin, LocalScope scope, TypeSignature currentType, Dictionary<string, EraType> typeSubst)
        {
            switch (bin.Op)
            {
                case BinaryOp.Add:
                    {
                        ResolvedExpr left = AnalyzeValueExpr(bin.Left, scope, currentType, typeSubst);
                        ResolvedExpr right = AnalyzeValueExpr(bin.Right, scope, currentType, typeSubst);
                        if (left.Type == EraType.String || right.Type == EraType.String)
                        {
                            ResolvedExpr leftStr = ConvertToStringExpr(left, bin.Left.Span);
                            ResolvedExpr rightStr = ConvertToStringExpr(right, bin.Right.Span);
                            return new ResolvedBinaryExpr(bin.Op, leftStr, rightStr, EraType.String, bin.Span);
                        }
                        if (!left.Type.IsNumeric)
                        {
                            throw new SemanticException(string.Format("Expected a numeric or 'String' value, but got '{0}'", FormatTypeName(left.Type)), bin.Left.Span);
                        }
                        if (!right.Type.IsNumeric)
                        {
                            throw new SemanticException(string.Format("Expected a numeric value, but got '{0}'", FormatTypeName(right.Type)), bin.Right.Span);
                        }
                        EraType common = EraType.PromoteNumeric(left.Type, right.Type);
                        return new ResolvedBinaryExpr(
                            bin.Op,
                            WrapIfWidening(left, common),
                            WrapIfWidening(right, common),
                            common,
                            bin.Span);
                    }
                case BinaryOp.Sub:
                case BinaryOp.Mul:
                case BinaryOp.Div:
                case BinaryOp.Mod:
                    {
                        ResolvedExpr left = AnalyzeValueExpr(bin.Left, scope, currentType, typeSubst);
                        ResolvedExpr right = AnalyzeValueExpr(bin.Right, scope, currentType, typeSubst);
                        if (!left.Type.IsNumeric)
                        {
                            throw new SemanticException(string.Format("Expected a numeric value, but got '{0}'", FormatTypeName(left.Type)), bin.Left.Span);
                        }
                        if (!right.Type.IsNumeric)
                        {
                            throw new SemanticException(string.Format("Expected a numeric value, but got '{0}'", FormatTypeName(right.Type)), bin.Right.Span);
                        }
                        EraType common = EraType.PromoteNumeric(left.Type, right.Type);
                        return new ResolvedBinaryExpr(
                            bin.Op,
                            WrapIfWidening(left, common),
                            WrapIfWidening(right, common),
                            common,
                            bin.Span);
                    }
                case BinaryOp.Lt:
                case BinaryOp.Le:
                case BinaryOp.Gt:
                case BinaryOp.Ge:
                    {
                        ResolvedExpr left = AnalyzeValueExpr(bin.Left, scope, currentType, typeSubst);
                        ResolvedExpr right = AnalyzeValueExpr(bin.Right, scope, currentType, typeSubst);
                        if (!left.Type.IsNumeric)
                        {
                            throw new SemanticException(string.Format("Expected a numeric value, but got '{0}'", FormatTypeName(left.Type)), bin.Left.Span);
                        }
                        if (!right.Type.IsNumeric)
                        {
                            throw new SemanticException(string.Format("Expected a numeric value, but got '{0}'", FormatTypeName(right.Type)), bin.Right.Span);
                        }
                        EraType common = EraType.PromoteNumeric(left.Type, right.Type);
                        return new ResolvedBinaryExpr(
                            bin.Op,
                            WrapIfWidening(left, common),
                            WrapIfWidening(right, common),
                            EraType.Boolean,
                            bin.Span);
                    }
                case BinaryOp.Eq:
                case BinaryOp.Ne:
                    {
                        ResolvedExpr left = AnalyzeValueExpr(bin.Left, scope, currentType, typeSubst);
                        ResolvedExpr right = AnalyzeValueExpr(bin.Right, scope, currentType, typeSubst);
                        if (!EraType.AreComparable(left.Type, right.Type))
                        {
                            throw new SemanticException(string.Format("Expected a '{0}' value, but got '{1}'", FormatTypeName(left.Type), FormatTypeName(right.Type)), bin.Right.Span);
                        }
                        if (left.Type.IsNumeric && right.Type.IsNumeric && !left.Type.Equals(right.Type))
                        {
                            EraType common = EraType.PromoteNumeric(left.Type, right.Type);
                            left = WrapIfWidening(left, common);
                            right = WrapIfWidening(right, common);
                        }
                        return new ResolvedBinaryExpr(bin.Op, left, right, EraType.Boolean, bin.Span);
                    }
                case BinaryOp.And:
                case BinaryOp.Or:
                    return new ResolvedBinaryExpr(
                        bin.Op,
                        AnalyzeTypedExpr(bin.Left, scope, EraType.Boolean, currentType, typeSubst),
                        AnalyzeTypedExpr(bin.Right, scope, EraType.Boolean, currentType, typeSubst),
                        EraType.Boolean,
                        bin.Span);
                default:
                    throw new SemanticException("Unsupported binary operator", bin.Span);
            }
        }

        private ResolvedExpr AnalyzeCallExpr(CallExpr call, LocalScope scope, TypeSignature currentType, Dictionary<string, EraType> typeSubst)
        {
            // 1. Local variable / closure capture / instance field holding a callable function value
            ResolvedExpr fnTarget;
            if (scope.TryResolveWithCapture(call.Callee, call.Span, out fnTarget) && fnTarget.Type.Kind == EraTypeKind.Function)
            {
                if (call.TypeArgs.Count != 0) throw new SemanticException("Closure calls do not accept type arguments", call.Span);
                return AnalyzeIndirectInvoke(fnTarget, call.Arguments, fnTarget.Type, scope, currentType, typeSubst, call.Span);
            }

            if (currentType != null)
            {
                FieldSignature fieldSig;
                if (currentType.Fields.TryGetValue(call.Callee, out fieldSig) && fieldSig.Type.Kind == EraTypeKind.Function)
                {
                    var getField = new ResolvedGetFieldExpr(ResolveThisExpr(scope, currentType, call.Span), fieldSig.Index, fieldSig.Name, fieldSig.Type, call.Span);
                    return AnalyzeIndirectInvoke(getField, call.Arguments, fieldSig.Type, scope, currentType, typeSubst, call.Span);
                }

                GenericFunctionTemplate gmTpl;
                if (currentType.GenericMethods.TryGetValue(call.Callee, out gmTpl))
                {
                    return ResolveGenericFunctionCall(gmTpl, ResolveThisExpr(scope, currentType, call.Span), call.TypeArgs, call.Arguments, scope, currentType, typeSubst, call.Span);
                }
                GenericFunctionTemplate gsmTpl;
                if (currentType.GenericStaticMethods.TryGetValue(call.Callee, out gsmTpl))
                {
                    return ResolveGenericFunctionCall(gsmTpl, null, call.TypeArgs, call.Arguments, scope, currentType, typeSubst, call.Span);
                }

                FunctionSignature mTarget;
                if (currentType.Methods.TryGetValue(call.Callee, out mTarget))
                {
                    if (call.TypeArgs.Count != 0) throw new SemanticException("Method is not generic", call.Span);
                    int userArity = mTarget.Arity - 1;
                    if (call.Arguments.Count != userArity)
                    {
                        throw new SemanticException(string.Format("Method '{0}.{1}' expects {2} argument(s), got {3}", currentType.Name, call.Callee, userArity, call.Arguments.Count), call.Span);
                    }
                    var allArgs = new List<ResolvedExpr>(mTarget.Arity);
                    allArgs.Add(ResolveThisExpr(scope, currentType, call.Span));
                    for (int i = 0; i < call.Arguments.Count; i++)
                    {
                        allArgs.Add(AnalyzeTypedExpr(call.Arguments[i], scope, mTarget.ParamTypes[1 + i], currentType, typeSubst));
                    }
                    return new ResolvedCallExpr(mTarget.Index, mTarget.Name, allArgs, mTarget.ReturnType, call.Span);
                }

                FunctionSignature smTarget;
                if (currentType.StaticMethods.TryGetValue(call.Callee, out smTarget))
                {
                    return AnalyzeDirectCall(smTarget, call.Arguments, call.TypeArgs, scope, currentType, typeSubst, call.Span);
                }
            }

            // 2. Native syscall intrinsics
            NativeSyscallDesc sysDesc;
            if (NativeSyscalls.TryGetByName(call.Callee, out sysDesc))
            {
                return AnalyzeSyscall(sysDesc, call.Arguments, call.TypeArgs, scope, currentType, typeSubst, call.Span);
            }

            // 3. Top-level generic / concrete functions
            GenericFunctionTemplate gTop;
            if (_genericFunctions.TryGetValue(call.Callee, out gTop))
            {
                return ResolveGenericFunctionCall(gTop, null, call.TypeArgs, call.Arguments, scope, currentType, typeSubst, call.Span);
            }

            FunctionSignature target;
            if (!_functions.TryGetValue(call.Callee, out target))
            {
                if (string.Equals(call.Callee, "Print", StringComparison.Ordinal))
                {
                    throw new SemanticException("Undefined function 'Print' — did you mean lowercase 'print'?", call.Span);
                }
                throw new SemanticException(string.Format("Undefined function '{0}'", call.Callee), call.Span);
            }

            return AnalyzeDirectCall(target, call.Arguments, call.TypeArgs, scope, currentType, typeSubst, call.Span);
        }

        private ResolvedExpr AnalyzeDirectCall(
            FunctionSignature target,
            List<ExprNode> arguments,
            List<TypeRefNode> typeArgs,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            SourceSpan span)
        {
            if (typeArgs.Count != 0)
            {
                throw new SemanticException(string.Format("Function '{0}' is not generic", target.Name), span);
            }
            if (arguments.Count != target.Arity)
            {
                throw new SemanticException(string.Format("Function '{0}' expects {1} argument(s), got {2}", target.Name, target.Arity, arguments.Count), span);
            }
            var resolvedArgs = new List<ResolvedExpr>(arguments.Count);
            for (int i = 0; i < arguments.Count; i++)
            {
                resolvedArgs.Add(AnalyzeTypedExpr(arguments[i], scope, target.ParamTypes[i], currentType, typeSubst));
            }
            return new ResolvedCallExpr(target.Index, target.Name, resolvedArgs, target.ReturnType, span);
        }

        private ResolvedExpr AnalyzeIndirectInvoke(
            ResolvedExpr fnExpr,
            List<ExprNode> arguments,
            EraType fnType,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            SourceSpan span)
        {
            if (arguments.Count != fnType.ParamTypes.Count)
            {
                throw new SemanticException(string.Format("Function value expects {0} argument(s), got {1}", fnType.ParamTypes.Count, arguments.Count), span);
            }
            var resolvedArgs = new List<ResolvedExpr>(arguments.Count);
            for (int i = 0; i < arguments.Count; i++)
            {
                resolvedArgs.Add(AnalyzeTypedExpr(arguments[i], scope, fnType.ParamTypes[i], currentType, typeSubst));
            }
            return new ResolvedInvokeExpr(fnExpr, resolvedArgs, fnType.ReturnType, span);
        }

        private ResolvedExpr ResolveGenericFunctionCall(
            GenericFunctionTemplate tpl,
            ResolvedExpr receiverExpr,
            List<TypeRefNode> explicitTypeArgs,
            List<ExprNode> rawArgs,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> callerSubst,
            SourceSpan span)
        {
            FunctionDeclNode decl = tpl.Decl;
            if (rawArgs.Count != decl.Params.Count)
            {
                throw new SemanticException(string.Format("Function '{0}' expects {1} argument(s), got {2}", decl.Name, decl.Params.Count, rawArgs.Count), span);
            }

            var subst = new Dictionary<string, EraType>(tpl.BaseTypeSubst, StringComparer.Ordinal);
            var typeParamSet = new HashSet<string>(decl.TypeParams, StringComparer.Ordinal);

            if (explicitTypeArgs != null && explicitTypeArgs.Count > 0)
            {
                if (explicitTypeArgs.Count != decl.TypeParams.Count)
                {
                    throw new SemanticException(string.Format("Function '{0}' expects {1} type argument(s), got {2}", decl.Name, decl.TypeParams.Count, explicitTypeArgs.Count), span);
                }
                for (int i = 0; i < decl.TypeParams.Count; i++)
                {
                    subst[decl.TypeParams[i]] = ParseTypeRef(explicitTypeArgs[i], false, callerSubst);
                }
            }

            var preAnalyzedArgs = new ResolvedExpr[rawArgs.Count];

            // Pass 1: evaluate non-lambda arguments (including named function references) and unify formal parameter type patterns.
            for (int i = 0; i < rawArgs.Count; i++)
            {
                if (rawArgs[i] is LambdaExpr) continue;
                EraType knownParamType = null;
                TryPartialSubstituteTypeRef(decl.Params[i].TypeRef, false, subst, out knownParamType);

                ResolvedExpr resolved;
                FunctionSignature namedFnSig;
                if (decl.Params[i].TypeRef != null &&
                    decl.Params[i].TypeRef.Kind == TypeRefKind.Function &&
                    TryResolveNamedFunctionTarget(rawArgs[i], scope, currentType, out namedFnSig))
                {
                    resolved = SynthesizeFunctionRefClosure(namedFnSig, knownParamType, rawArgs[i].Span);
                }
                else if (knownParamType != null)
                {
                    resolved = AnalyzeTypedExpr(rawArgs[i], scope, knownParamType, currentType, callerSubst);
                }
                else
                {
                    resolved = AnalyzeValueExpr(rawArgs[i], scope, currentType, callerSubst);
                }
                preAnalyzedArgs[i] = resolved;
                UnifyTypePattern(decl.Params[i].TypeRef, resolved.Type, typeParamSet, subst, span);
            }

            // Pass 2: evaluate lambda arguments with resolved/partial parameter types and infer return type params.
            for (int i = 0; i < rawArgs.Count; i++)
            {
                var lam = rawArgs[i] as LambdaExpr;
                if (lam == null) continue;
                TypeRefNode formalFn = decl.Params[i].TypeRef;
                if (formalFn.Kind != TypeRefKind.Function || formalFn.ParamTypes.Count != lam.Params.Count)
                {
                    throw new SemanticException(string.Format("Lambda argument does not match expected type '{0}'", formalFn.ToFormattedName()), lam.Span);
                }

                var lamExpParams = new List<EraType>(formalFn.ParamTypes.Count);
                for (int p = 0; p < formalFn.ParamTypes.Count; p++)
                {
                    EraType pt;
                    if (!TryPartialSubstituteTypeRef(formalFn.ParamTypes[p], false, subst, out pt))
                    {
                        throw new SemanticException(
                            string.Format("Cannot infer lambda parameter type for '{0}'; supply explicit '<...>' type arguments", lam.Params[p].Name),
                            lam.Params[p].Span);
                    }
                    lamExpParams.Add(pt);
                }

                EraType lamExpRet;
                TryPartialSubstituteTypeRef(formalFn.ReturnType, true, subst, out lamExpRet);

                ResolvedExpr resolvedLam = AnalyzeLambda(lam, lamExpParams, lamExpRet, scope, currentType, callerSubst);
                preAnalyzedArgs[i] = resolvedLam;
                UnifyTypePattern(formalFn, resolvedLam.Type, typeParamSet, subst, span);
            }

            var concreteTypeArgs = new List<EraType>(decl.TypeParams.Count);
            for (int i = 0; i < decl.TypeParams.Count; i++)
            {
                EraType bound;
                if (!subst.TryGetValue(decl.TypeParams[i], out bound))
                {
                    throw new SemanticException(
                        string.Format("Could not infer generic type parameter '{0}' in call to '{1}'", decl.TypeParams[i], decl.Name),
                        span);
                }
                concreteTypeArgs.Add(bound);
            }

            string instKey = FormatInstantiationKey(tpl.QualifiedPrefix, concreteTypeArgs);
            FunctionSignature specSig;
            if (!tpl.Instantiations.TryGetValue(instKey, out specSig))
            {
                EraType retType = ParseTypeRef(decl.ReturnTypeRef, true, subst);
                EraType defaultUntyped = (decl.HasExplicitReturnType && retType.IsNumeric) ? retType : EraType.Int32;
                List<EraType> userParams = ResolveParamTypes(decl.Params, instKey, !tpl.IsStatic && tpl.OwnerType != null, subst, defaultUntyped);
                if (!tpl.IsStatic && tpl.OwnerType != null)
                {
                    var allParams = new List<EraType>(1 + userParams.Count);
                    allParams.Add(tpl.OwnerType.Type);
                    allParams.AddRange(userParams);
                    specSig = RegisterConcreteFunction(instKey, allParams, retType, decl, tpl.OwnerType, null, decl.Params, subst, false);
                }
                else
                {
                    specSig = RegisterConcreteFunction(instKey, userParams, retType, decl, tpl.OwnerType, null, decl.Params, subst, true);
                }
                tpl.Instantiations.Add(instKey, specSig);
            }

            // Final assignability check across all arguments.
            int offset = (!tpl.IsStatic && tpl.OwnerType != null) ? 1 : 0;
            var callArgs = new List<ResolvedExpr>(specSig.Arity);
            if (offset == 1) callArgs.Add(receiverExpr);
            for (int i = 0; i < preAnalyzedArgs.Length; i++)
            {
                EraType expected = specSig.ParamTypes[offset + i];
                if (!EraType.AreAssignable(expected, preAnalyzedArgs[i].Type))
                {
                    throw new SemanticException(
                        string.Format("Expected a '{0}' value, but got '{1}'", FormatTypeName(expected), FormatTypeName(preAnalyzedArgs[i].Type)),
                        preAnalyzedArgs[i].Span);
                }
                callArgs.Add(WrapIfWidening(preAnalyzedArgs[i], expected));
            }

            return new ResolvedCallExpr(specSig.Index, specSig.Name, callArgs, specSig.ReturnType, span);
        }

        private ResolvedExpr AnalyzeLambda(
            LambdaExpr lam,
            List<EraType> expectedParamTypes,
            EraType expectedReturnType,
            LocalScope outerScope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst)
        {
            if (expectedParamTypes != null && lam.Params.Count != expectedParamTypes.Count)
            {
                throw new SemanticException(
                    string.Format("Lambda expects {0} parameter(s), but target expects {1}", lam.Params.Count, expectedParamTypes.Count),
                    lam.Span);
            }

            var lamParamTypes = new List<EraType>(lam.Params.Count);
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < lam.Params.Count; i++)
            {
                ParamDecl p = lam.Params[i];
                if (string.Equals(p.Name, "this", StringComparison.Ordinal))
                {
                    throw new SemanticException("Keyword 'this' is reserved for future use", p.Span);
                }
                if (!seenNames.Add(p.Name))
                {
                    throw new SemanticException(string.Format("Duplicate lambda parameter '{0}'", p.Name), p.Span);
                }
                EraType pType;
                if (p.HasExplicitType)
                {
                    pType = ParseTypeRef(p.TypeRef, false, typeSubst);
                    if (expectedParamTypes != null && pType != expectedParamTypes[i])
                    {
                        throw new SemanticException(
                            string.Format("Lambda parameter '{0}' has type '{1}', expected '{2}'", p.Name, pType.Name, expectedParamTypes[i].Name),
                            p.Span);
                    }
                }
                else
                {
                    if (expectedParamTypes == null)
                    {
                        throw new SemanticException(string.Format("Cannot infer type of lambda parameter '{0}'", p.Name), p.Span);
                    }
                    pType = expectedParamTypes[i];
                }
                lamParamTypes.Add(pType);
            }

            LocalScope lamScope = outerScope.CreateClosureScope();
            for (int i = 0; i < lam.Params.Count; i++)
            {
                lamScope.Declare(lam.Params[i].Name, lamParamTypes[i]);
            }

            List<ResolvedStmt> bodyStmts;
            EraType resolvedRetType;

            if (lam.BodyBlock != null)
            {
                bool allReturn;
                bodyStmts = AnalyzeBlock(lam.BodyBlock, lamScope, true, expectedReturnType, "<lambda>", currentType, typeSubst, 0, out allReturn);
                if (expectedReturnType != null)
                {
                    resolvedRetType = expectedReturnType;
                    if (resolvedRetType != EraType.Void && !allReturn)
                    {
                        throw new SemanticException(string.Format("Lambda returning '{0}' must return on all paths", resolvedRetType.Name), lam.Span);
                    }
                }
                else
                {
                    resolvedRetType = lamScope.Closure.InferredReturns.Count > 0 ? lamScope.Closure.InferredReturns[0] : EraType.Void;
                    if (resolvedRetType != EraType.Void && !allReturn)
                    {
                        throw new SemanticException(string.Format("Lambda returning '{0}' must return on all paths", resolvedRetType.Name), lam.Span);
                    }
                }
            }
            else
            {
                bodyStmts = new List<ResolvedStmt>(1);
                if (expectedReturnType == EraType.Void)
                {
                    ResolvedExpr voidExpr = AnalyzeExpr(lam.BodyExpr, lamScope, currentType, typeSubst, null);
                    bodyStmts.Add(new ResolvedExprStmt(voidExpr, lam.BodyExpr.Span));
                    resolvedRetType = EraType.Void;
                }
                else if (expectedReturnType != null)
                {
                    ResolvedExpr val = AnalyzeTypedExpr(lam.BodyExpr, lamScope, expectedReturnType, currentType, typeSubst);
                    bodyStmts.Add(new ResolvedReturnStmt(val, lam.BodyExpr.Span));
                    resolvedRetType = expectedReturnType;
                }
                else
                {
                    ResolvedExpr anyExpr = AnalyzeExpr(lam.BodyExpr, lamScope, currentType, typeSubst, null);
                    if (anyExpr.Type == EraType.Void)
                    {
                        bodyStmts.Add(new ResolvedExprStmt(anyExpr, lam.BodyExpr.Span));
                        resolvedRetType = EraType.Void;
                    }
                    else
                    {
                        bodyStmts.Add(new ResolvedReturnStmt(anyExpr, lam.BodyExpr.Span));
                        resolvedRetType = anyExpr.Type;
                    }
                }
            }

            int fnIdx = _functionList.Count;
            var allAbiParams = new List<EraType>(1 + lamParamTypes.Count);
            allAbiParams.Add(EraType.Object(-1, "__closure"));
            allAbiParams.AddRange(lamParamTypes);

            var resolvedFn = new ResolvedFunction(
                fnIdx,
                "__lambda_" + fnIdx,
                allAbiParams.Count,
                allAbiParams,
                resolvedRetType,
                lamScope.AllSlotNames.Count,
                lamScope.AllSlotNames,
                bodyStmts,
                false,
                lam.Span);

            var sig = new FunctionSignature();
            sig.Index = fnIdx;
            sig.Name = resolvedFn.Name;
            sig.Arity = resolvedFn.Arity;
            sig.ParamTypes = allAbiParams;
            sig.ReturnType = resolvedRetType;
            sig.PrebuiltLambda = resolvedFn;
            _functionList.Add(sig);

            if (lamScope.Closure.Captures.Count > 255)
            {
                throw new SemanticException("Lambda captures more than 255 variables", lam.Span);
            }

            var capExprs = new List<ResolvedExpr>(lamScope.Closure.Captures.Count);
            for (int c = 0; c < lamScope.Closure.Captures.Count; c++)
            {
                capExprs.Add(lamScope.Closure.Captures[c].OuterExpr);
            }

            return new ResolvedLambdaExpr(fnIdx, capExprs, EraType.Function(lamParamTypes, resolvedRetType), lam.Span);
        }

        private ResolvedExpr AnalyzeSyscall(
            NativeSyscallDesc sysDesc,
            List<ExprNode> rawArgs,
            List<TypeRefNode> typeArgs,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            SourceSpan span)
        {
            if (typeArgs != null && typeArgs.Count > 0)
            {
                throw new SemanticException("Native syscall does not accept generic type arguments", span);
            }
            if (rawArgs.Count != sysDesc.ParamKinds.Length)
            {
                throw new SemanticException(
                    string.Format("Native intrinsic '{0}' expects {1} argument(s), got {2}", sysDesc.Name, sysDesc.ParamKinds.Length, rawArgs.Count),
                    span);
            }

            // Polymorphic list syscalls (_list_remove_at, _list_clear) accept any List<T> as arg 0
            if (sysDesc.Id == SysListRemoveAt)
            {
                ResolvedExpr listArg = AnalyzeValueExpr(rawArgs[0], scope, currentType, typeSubst);
                if (listArg.Type.Kind != EraTypeKind.List)
                {
                    throw new SemanticException(string.Format("Native intrinsic '{0}' expects a List as first argument", sysDesc.Name), rawArgs[0].Span);
                }
                ResolvedExpr idxArg = AnalyzeTypedExpr(rawArgs[1], scope, EraType.Int32, currentType, typeSubst);
                var lArgs = new List<ResolvedExpr>(2);
                lArgs.Add(listArg);
                lArgs.Add(idxArg);
                return new ResolvedSyscallExpr(sysDesc.Id, sysDesc.Name, lArgs, EraType.Void, span);
            }
            if (sysDesc.Id == SysListClear)
            {
                ResolvedExpr listArg = AnalyzeValueExpr(rawArgs[0], scope, currentType, typeSubst);
                if (listArg.Type.Kind != EraTypeKind.List)
                {
                    throw new SemanticException(string.Format("Native intrinsic '{0}' expects a List argument", sysDesc.Name), rawArgs[0].Span);
                }
                var lArgs = new List<ResolvedExpr>(1);
                lArgs.Add(listArg);
                return new ResolvedSyscallExpr(sysDesc.Id, sysDesc.Name, lArgs, EraType.Void, span);
            }

            EraType[] expectedParams;
            EraType retType;
            ResolveSyscallEraSignature(sysDesc, out expectedParams, out retType);

            var resolvedArgs = new List<ResolvedExpr>(rawArgs.Count);
            for (int i = 0; i < rawArgs.Count; i++)
            {
                resolvedArgs.Add(AnalyzeTypedExpr(rawArgs[i], scope, expectedParams[i], currentType, typeSubst));
            }
            return new ResolvedSyscallExpr(sysDesc.Id, sysDesc.Name, resolvedArgs, retType, span);
        }

        private static void ResolveSyscallEraSignature(NativeSyscallDesc desc, out EraType[] paramTypes, out EraType returnType)
        {
            switch (desc.Id)
            {
                case NativeSyscalls.SysExit:
                case NativeSyscalls.IoWriteByte:
                    paramTypes = new EraType[] { EraType.Double };
                    returnType = EraType.Void;
                    return;
                case NativeSyscalls.SysClockMillis:
                case NativeSyscalls.SysClockNanos:
                case NativeSyscalls.SysArgCount:
                case NativeSyscalls.IoReadByte:
                case NativeSyscalls.MathRandom:
                    paramTypes = new EraType[0];
                    returnType = EraType.Double;
                    return;
                case NativeSyscalls.SysGetenv:
                case NativeSyscalls.FileReadText:
                case SysStrUpper:
                case SysStrLower:
                case SysStrTrim:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.String;
                    return;
                case NativeSyscalls.SysArgGet:
                case NativeSyscalls.StrFromNumber:
                case NativeSyscalls.StrFromByte:
                    paramTypes = new EraType[] { EraType.Double };
                    returnType = EraType.String;
                    return;
                case NativeSyscalls.IoPrint:
                case SysFileMakeDirs:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.Void;
                    return;
                case NativeSyscalls.IoReadLine:
                    paramTypes = new EraType[0];
                    returnType = EraType.String;
                    return;
                case NativeSyscalls.FileExists:
                case NativeSyscalls.FileDelete:
                case SysStrIsF64:
                case SysStrIsI64:
                case SysFileIsDir:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.Boolean;
                    return;
                case NativeSyscalls.FileWriteText:
                case NativeSyscalls.FileAppendText:
                    paramTypes = new EraType[] { EraType.String, EraType.String };
                    returnType = EraType.Void;
                    return;
                case NativeSyscalls.FileReadBytes:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.ListOf(EraType.Double);
                    return;
                case NativeSyscalls.FileWriteBytes:
                    paramTypes = new EraType[] { EraType.String, EraType.ListOf(EraType.Double) };
                    returnType = EraType.Void;
                    return;
                case NativeSyscalls.StrJoin:
                    paramTypes = new EraType[] { EraType.ListOf(EraType.String), EraType.String };
                    returnType = EraType.String;
                    return;
                case NativeSyscalls.MathPow:
                case NativeSyscalls.MathAtan2:
                case SysMathHypot:
                    paramTypes = new EraType[] { EraType.Double, EraType.Double };
                    returnType = EraType.Double;
                    return;
                case SysStrFromInt:
                    paramTypes = new EraType[] { EraType.Int32 };
                    returnType = EraType.String;
                    return;
                case SysStrFromLong:
                case SysTimeFormatIso:
                case SysStrToHex:
                    paramTypes = new EraType[] { EraType.Int64 };
                    returnType = EraType.String;
                    return;
                case SysStrFromFloat:
                    paramTypes = new EraType[] { EraType.Float32 };
                    returnType = EraType.String;
                    return;
                case SysStrFromBool:
                    paramTypes = new EraType[] { EraType.Boolean };
                    returnType = EraType.String;
                    return;
                case SysStrReplace:
                    paramTypes = new EraType[] { EraType.String, EraType.String, EraType.String };
                    returnType = EraType.String;
                    return;
                case SysStrIndexOf:
                case SysStrLastIndexOf:
                    paramTypes = new EraType[] { EraType.String, EraType.String };
                    returnType = EraType.Int32;
                    return;
                case SysStrSplit:
                    paramTypes = new EraType[] { EraType.String, EraType.String };
                    returnType = EraType.ListOf(EraType.String);
                    return;
                case SysStrToI64:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.Int64;
                    return;
                case SysStrToF64:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.Double;
                    return;
                case SysSleepMs:
                    paramTypes = new EraType[] { EraType.Int64 };
                    returnType = EraType.Void;
                    return;
                case SysTimeUtcPart:
                    paramTypes = new EraType[] { EraType.Int64, EraType.Int32 };
                    returnType = EraType.Int32;
                    return;
                case SysFileListDir:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.ListOf(EraType.String);
                    return;
                case SysNowMillisI64:
                case SysNowNanosI64:
                    paramTypes = new EraType[0];
                    returnType = EraType.Int64;
                    return;
                case SysStrHashCode:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.Int32;
                    return;
                case NativeSyscalls.RegexIsMatch:
                    paramTypes = new EraType[] { EraType.String, EraType.String };
                    returnType = EraType.Boolean;
                    return;
                case NativeSyscalls.RegexFindAll:
                case NativeSyscalls.RegexSplit:
                    paramTypes = new EraType[] { EraType.String, EraType.String };
                    returnType = EraType.ListOf(EraType.String);
                    return;
                case NativeSyscalls.RegexReplace:
                    paramTypes = new EraType[] { EraType.String, EraType.String, EraType.String };
                    returnType = EraType.String;
                    return;
                case NativeSyscalls.SecSha256:
                case NativeSyscalls.SecSha512:
                case NativeSyscalls.SecBase64Encode:
                case NativeSyscalls.SecBase64Decode:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.String;
                    return;
                case NativeSyscalls.SecHmacSha256:
                case NativeSyscalls.CompilerCheckSource:
                    paramTypes = new EraType[] { EraType.String, EraType.String };
                    returnType = EraType.String;
                    return;
                case NativeSyscalls.SecUuidV4:
                    paramTypes = new EraType[0];
                    returnType = EraType.String;
                    return;
                case NativeSyscalls.SecRandomHex:
                    paramTypes = new EraType[] { EraType.Int32 };
                    returnType = EraType.String;
                    return;
                case NativeSyscalls.CompilerBuildFile:
                    paramTypes = new EraType[] { EraType.String, EraType.String };
                    returnType = EraType.Int32;
                    return;
                case NativeSyscalls.CompilerRunFile:
                    paramTypes = new EraType[] { EraType.String };
                    returnType = EraType.Int32;
                    return;
                case SysMathCbrt:
                case SysMathAsin:
                case SysMathAcos:
                case SysMathAtan:
                default:
                    paramTypes = new EraType[] { EraType.Double };
                    returnType = EraType.Double;
                    return;
            }
        }

        private static ResolvedExpr CloneConstantExpr(ResolvedExpr constantExpr, SourceSpan span)
        {
            if (constantExpr is ResolvedInt32Expr) return new ResolvedInt32Expr(((ResolvedInt32Expr)constantExpr).Value, span);
            if (constantExpr is ResolvedInt64Expr) return new ResolvedInt64Expr(((ResolvedInt64Expr)constantExpr).Value, span);
            if (constantExpr is ResolvedFloat32Expr) return new ResolvedFloat32Expr(((ResolvedFloat32Expr)constantExpr).Value, span);
            if (constantExpr is ResolvedNumberExpr) return new ResolvedNumberExpr(((ResolvedNumberExpr)constantExpr).Value, span);
            if (constantExpr is ResolvedBoolExpr) return new ResolvedBoolExpr(((ResolvedBoolExpr)constantExpr).Value, span);
            if (constantExpr is ResolvedStringExpr) return new ResolvedStringExpr(((ResolvedStringExpr)constantExpr).Value, span);
            return constantExpr;
        }

        private static string FormatTypeName(EraType type)
        {
            return type != null ? type.Name : "void";
        }
    }
}
