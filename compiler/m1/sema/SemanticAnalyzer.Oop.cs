using System;
using System.Collections.Generic;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;

namespace Era.M1.Compiler.Sema
{
    public sealed partial class SemanticAnalyzer
    {
        private readonly Dictionary<string, FunctionSignature> _interfaceDispatchers =
            new Dictionary<string, FunctionSignature>(StringComparer.Ordinal);
        private readonly Dictionary<string, FunctionSignature> _virtualDispatchers =
            new Dictionary<string, FunctionSignature>(StringComparer.Ordinal);
        private readonly Dictionary<string, InterfaceDeclNode> _interfacesByName =
            new Dictionary<string, InterfaceDeclNode>(StringComparer.Ordinal);
        private readonly HashSet<string> _populatingTypeNames =
            new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _extendedTypeNames =
            new HashSet<string>(StringComparer.Ordinal);
        private TypeSignature _activeAccessType;

        private bool IsSubclassOf(TypeSignature candidate, TypeSignature ancestor)
        {
            if (candidate == null || ancestor == null) return false;
            TypeSignature cur = candidate.BaseType;
            while (cur != null)
            {
                if (string.Equals(cur.Name, ancestor.Name, StringComparison.Ordinal))
                {
                    return true;
                }
                cur = cur.BaseType;
            }
            return false;
        }

        private bool IsSameOrSubclassOf(TypeSignature candidate, TypeSignature ancestor)
        {
            if (candidate == null || ancestor == null) return false;
            if (string.Equals(candidate.Name, ancestor.Name, StringComparison.Ordinal))
            {
                return true;
            }
            return IsSubclassOf(candidate, ancestor);
        }

        private bool IsSubtypeEraType(EraType valueType, EraType targetType)
        {
            if (valueType == null || targetType == null) return false;
            if (valueType.Kind != EraTypeKind.Object || targetType.Kind != EraTypeKind.Object) return false;
            if (valueType.ObjectTypeId < 0 || valueType.ObjectTypeId >= _typeList.Count) return false;
            if (targetType.ObjectTypeId < 0 || targetType.ObjectTypeId >= _typeList.Count) return false;
            TypeSignature valueTs = _typeList[valueType.ObjectTypeId];
            TypeSignature targetTs = _typeList[targetType.ObjectTypeId];
            if (targetTs.IsInterface) return false;
            return IsSubclassOf(valueTs, targetTs);
        }

        private int GetInheritanceDepth(TypeSignature ts)
        {
            int depth = 0;
            TypeSignature cur = ts != null ? ts.BaseType : null;
            while (cur != null)
            {
                depth++;
                cur = cur.BaseType;
            }
            return depth;
        }

        private List<TypeSignature> GetConcreteSubclassesMostDerivedFirst(TypeSignature baseTs)
        {
            var subs = new List<TypeSignature>();
            for (int i = 0; i < _typeList.Count; i++)
            {
                TypeSignature candidate = _typeList[i];
                if (!candidate.IsInterface && IsSubclassOf(candidate, baseTs))
                {
                    subs.Add(candidate);
                }
            }
            subs.Sort(delegate(TypeSignature a, TypeSignature b)
            {
                return GetInheritanceDepth(b).CompareTo(GetInheritanceDepth(a));
            });
            return subs;
        }

        private bool CanAccessMember(MemberVisibility visibility, TypeSignature owner, TypeSignature currentType)
        {
            if (visibility == MemberVisibility.Public || owner == null)
            {
                return true;
            }
            TypeSignature effective = currentType ?? _activeAccessType;
            if (effective == null)
            {
                return false;
            }
            if (string.Equals(owner.Name, effective.Name, StringComparison.Ordinal))
            {
                return true;
            }
            if (visibility == MemberVisibility.Protected && IsSubclassOf(effective, owner))
            {
                return true;
            }
            return false;
        }

        private void PrepareInheritanceForType(TypeSignature ts, List<ResolvedFieldDecl> resolvedFields, ref bool hasInitializedField)
        {
            TypeDeclNode td = ts.Decl;
            ts.IsAbstract = td.IsAbstract;
            ts.IsFinal = td.IsFinal;
            if (string.IsNullOrEmpty(td.BaseTypeName))
            {
                return;
            }
            TypeSignature baseTs;
            if (!_typesByName.TryGetValue(td.BaseTypeName, out baseTs))
            {
                throw new SemanticException(
                    string.Format("Type '{0}' cannot extend unknown type '{1}'", ts.Name, td.BaseTypeName),
                    td.Span);
            }
            if (baseTs.IsInterface)
            {
                throw new SemanticException(
                    string.Format("Type '{0}' cannot extend interface '{1}'; use 'implements' instead", ts.Name, baseTs.Name),
                    td.Span);
            }
            if (baseTs.IsEnum)
            {
                throw new SemanticException(
                    string.Format("Type '{0}' cannot extend enum '{1}'", ts.Name, baseTs.Name),
                    td.Span);
            }
            if (baseTs.IsFinal)
            {
                throw new SemanticException(
                    string.Format("Type '{0}' cannot extend final type '{1}'", ts.Name, baseTs.Name),
                    td.Span);
            }
            if (_populatingTypeNames.Contains(baseTs.Name))
            {
                throw new SemanticException(
                    string.Format("Circular inheritance detected involving '{0}' and '{1}'", ts.Name, baseTs.Name),
                    td.Span);
            }
            PopulateTypeMembers(baseTs);
            ts.BaseType = baseTs;
            ts.HasInstanceState = ts.HasInstanceState || baseTs.HasInstanceState;

            // Inherit parent fields first so subclass layout starts with parent layout.
            for (int i = 0; i < baseTs.FieldList.Count; i++)
            {
                FieldSignature pf = baseTs.FieldList[i];
                var copied = new FieldSignature();
                copied.Index = pf.Index;
                copied.Name = pf.Name;
                copied.Type = pf.Type;
                copied.Visibility = pf.Visibility;
                copied.OwnerType = pf.OwnerType ?? baseTs;
                copied.Span = pf.Span;
                ts.Fields.Add(copied.Name, copied);
                ts.FieldList.Add(copied);
                resolvedFields.Add(new ResolvedFieldDecl(copied.Index, copied.Name, copied.Type, copied.Span));
            }
            for (int i = 0; i < baseTs.ImplementedInterfaces.Count; i++)
            {
                string ifaceName = baseTs.ImplementedInterfaces[i];
                if (!ts.ImplementedInterfaces.Contains(ifaceName))
                {
                    ts.ImplementedInterfaces.Add(ifaceName);
                }
            }
            if (baseTs.Decl != null && baseTs.Decl.Fields.Count > 0)
            {
                hasInitializedField = hasInitializedField || false;
            }
        }

        private void CheckMethodOverrideRules(TypeSignature ts, FunctionDeclNode method, List<EraType> allParams, EraType retType)
        {
            FunctionSignature parentMethod = null;
            bool hasParentMethod = ts.BaseType != null && ts.BaseType.Methods.TryGetValue(method.Name, out parentMethod);

            if (method.IsAbstract && !ts.IsAbstract)
            {
                throw new SemanticException(
                    string.Format("Abstract method '{0}.{1}' requires type '{0}' to be declared 'abstract'", ts.Name, method.Name),
                    method.Span);
            }
            if (hasParentMethod)
            {
                if (parentMethod.IsFinal)
                {
                    throw new SemanticException(
                        string.Format("Method '{0}.{1}' cannot override final method in '{2}'", ts.Name, method.Name, ts.BaseType.Name),
                        method.Span);
                }
                if (!method.IsOverride)
                {
                    throw new SemanticException(
                        string.Format("Method '{0}.{1}' replaces a method from '{2}'; add 'override' keyword", ts.Name, method.Name, ts.BaseType.Name),
                        method.Span);
                }
                if (parentMethod.Arity != allParams.Count)
                {
                    throw new SemanticException(
                        string.Format("Override method '{0}.{1}' parameter count does not match '{2}.{1}'", ts.Name, method.Name, ts.BaseType.Name),
                        method.Span);
                }
                for (int p = 1; p < allParams.Count; p++)
                {
                    if (!EraType.AreAssignable(parentMethod.ParamTypes[p], allParams[p]) ||
                        !EraType.AreAssignable(allParams[p], parentMethod.ParamTypes[p]))
                    {
                        throw new SemanticException(
                            string.Format("Override method '{0}.{1}' parameter {2} type does not match '{2}.{1}'", ts.Name, method.Name, p),
                            method.Span);
                    }
                }
                if (!EraType.AreAssignable(parentMethod.ReturnType, retType) ||
                    !EraType.AreAssignable(retType, parentMethod.ReturnType))
                {
                    throw new SemanticException(
                        string.Format("Override method '{0}.{1}' return type '{2}' does not match '{3}.{1}' return type '{4}'",
                            ts.Name, method.Name, FormatTypeName(retType), ts.BaseType.Name, FormatTypeName(parentMethod.ReturnType)),
                        method.Span);
                }
            }
            else if (method.IsOverride)
            {
                throw new SemanticException(
                    string.Format("Method '{0}.{1}' is marked 'override' but no parent method named '{1}' exists", ts.Name, method.Name),
                    method.Span);
            }
        }

        private void InheritParentMethodsAndCheckAbstract(TypeSignature ts)
        {
            if (ts.BaseType != null)
            {
                foreach (KeyValuePair<string, FunctionSignature> kv in ts.BaseType.Methods)
                {
                    if (!ts.Methods.ContainsKey(kv.Key))
                    {
                        ts.Methods.Add(kv.Key, kv.Value);
                    }
                }
                foreach (string absName in ts.BaseType.AbstractMethodNames)
                {
                    FunctionSignature impl;
                    if (!ts.Methods.TryGetValue(absName, out impl) || impl.IsAbstract)
                    {
                        ts.AbstractMethodNames.Add(absName);
                    }
                }
            }
            if (!ts.IsAbstract && ts.AbstractMethodNames.Count > 0)
            {
                foreach (string missing in ts.AbstractMethodNames)
                {
                    throw new SemanticException(
                        string.Format("Type '{0}' must implement abstract method '{1}' (or be declared 'abstract')", ts.Name, missing),
                        ts.Decl.Span);
                }
            }
        }

        private ResolvedExpr ResolveVirtualOrDirectMethodCall(
            TypeSignature ts,
            FunctionSignature mSig,
            ResolvedExpr target,
            List<ResolvedExpr> resolvedArgs,
            SourceSpan span)
        {
            // Check if any subclass overrides this method or if the method is abstract.
            List<TypeSignature> subs = GetConcreteSubclassesMostDerivedFirst(ts);
            bool needsVirtualDispatch = mSig.IsAbstract;
            if (!needsVirtualDispatch)
            {
                for (int i = 0; i < subs.Count; i++)
                {
                    FunctionSignature subMethod;
                    if (subs[i].Methods.TryGetValue(mSig.Decl != null ? mSig.Decl.Name : ExtractShortMethodName(mSig.Name), out subMethod) &&
                        subMethod.Index != mSig.Index)
                    {
                        needsVirtualDispatch = true;
                        break;
                    }
                }
            }
            if (!needsVirtualDispatch)
            {
                return new ResolvedCallExpr(mSig.Index, mSig.Name, resolvedArgs, mSig.ReturnType, span);
            }

            string shortName = mSig.Decl != null ? mSig.Decl.Name : ExtractShortMethodName(mSig.Name);
            FunctionSignature dispatcher = GetOrCreateVirtualDispatcher(ts, shortName, mSig, subs, span);
            return new ResolvedCallExpr(dispatcher.Index, dispatcher.Name, resolvedArgs, mSig.ReturnType, span);
        }

        private static string ExtractShortMethodName(string qualifiedName)
        {
            if (string.IsNullOrEmpty(qualifiedName)) return string.Empty;
            int idx = qualifiedName.LastIndexOf("::", StringComparison.Ordinal);
            return idx >= 0 ? qualifiedName.Substring(idx + 2) : qualifiedName;
        }

        private FunctionSignature GetOrCreateVirtualDispatcher(
            TypeSignature baseTs,
            string methodName,
            FunctionSignature baseMethod,
            List<TypeSignature> subsMostDerivedFirst,
            SourceSpan span)
        {
            string key = baseTs.Name + "::" + methodName;
            FunctionSignature existing;
            if (_virtualDispatchers.TryGetValue(key, out existing))
            {
                return existing;
            }

            int funcIndex = _functionList.Count;
            var paramNames = new List<string>(baseMethod.Arity);
            paramNames.Add("self");
            for (int p = 1; p < baseMethod.Arity; p++)
            {
                paramNames.Add("arg" + p);
            }

            var body = new List<ResolvedStmt>();
            for (int i = 0; i < subsMostDerivedFirst.Count; i++)
            {
                TypeSignature subTs = subsMostDerivedFirst[i];
                FunctionSignature subMethod;
                if (!subTs.Methods.TryGetValue(methodName, out subMethod) || subMethod.IsAbstract)
                {
                    continue;
                }
                if (subMethod.Index == baseMethod.Index)
                {
                    continue;
                }
                var selfVar = new ResolvedVarExpr(0, "self", baseTs.Type, span);
                var cond = new ResolvedTypeCheckExpr(selfVar, subTs.TypeId, subTs.Name, false, EraType.Boolean, span);
                var castSelf = new ResolvedTypeCheckExpr(selfVar, subTs.TypeId, subTs.Name, true, subTs.Type, span);
                var callArgs = new List<ResolvedExpr>(subMethod.Arity);
                callArgs.Add(castSelf);
                for (int p = 1; p < baseMethod.Arity; p++)
                {
                    callArgs.Add(new ResolvedVarExpr(p, "arg" + p, baseMethod.ParamTypes[p], span));
                }
                var callExpr = new ResolvedCallExpr(subMethod.Index, subMethod.Name, callArgs, subMethod.ReturnType, span);
                var thenBody = new List<ResolvedStmt>();
                if (baseMethod.ReturnType == EraType.Void)
                {
                    thenBody.Add(new ResolvedExprStmt(callExpr, span));
                    thenBody.Add(new ResolvedReturnStmt(null, span));
                }
                else
                {
                    thenBody.Add(new ResolvedReturnStmt(callExpr, span));
                }
                body.Add(new ResolvedIfStmt(cond, thenBody, null, true, false, span));
            }

            if (!baseMethod.IsAbstract && baseMethod.Index >= 0)
            {
                var selfVar = new ResolvedVarExpr(0, "self", baseTs.Type, span);
                var callArgs = new List<ResolvedExpr>(baseMethod.Arity);
                callArgs.Add(selfVar);
                for (int p = 1; p < baseMethod.Arity; p++)
                {
                    callArgs.Add(new ResolvedVarExpr(p, "arg" + p, baseMethod.ParamTypes[p], span));
                }
                var callExpr = new ResolvedCallExpr(baseMethod.Index, baseMethod.Name, callArgs, baseMethod.ReturnType, span);
                if (baseMethod.ReturnType == EraType.Void)
                {
                    body.Add(new ResolvedExprStmt(callExpr, span));
                    body.Add(new ResolvedReturnStmt(null, span));
                }
                else
                {
                    body.Add(new ResolvedReturnStmt(callExpr, span));
                }
            }
            else
            {
                body.Add(new ResolvedThrowStmt(
                    new ResolvedStringExpr(
                        string.Format("Cannot call abstract method '{0}.{1}' on null or incompatible object", baseTs.Name, methodName),
                        span),
                    span));
            }

            var resolvedFn = new ResolvedFunction(
                funcIndex,
                "__vcall_" + baseTs.Name + "_" + methodName,
                baseMethod.Arity,
                new List<EraType>(baseMethod.ParamTypes),
                baseMethod.ReturnType,
                baseMethod.Arity,
                paramNames,
                body,
                false,
                span);

            var sig = new FunctionSignature();
            sig.Index = funcIndex;
            sig.Name = resolvedFn.Name;
            sig.Arity = resolvedFn.Arity;
            sig.ParamTypes = resolvedFn.ParamTypes;
            sig.ReturnType = resolvedFn.ReturnType;
            sig.IsStatic = true;
            sig.PrebuiltLambda = resolvedFn;
            _functionList.Add(sig);
            _virtualDispatchers.Add(key, sig);
            return sig;
        }

        private ResolvedStmt AnalyzeSuperCtorCall(
            SuperCtorCallStmt sup,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst)
        {
            if (currentType == null || currentType.BaseType == null)
            {
                throw new SemanticException("'super' constructor call is only valid inside a subclass constructor", sup.Span);
            }
            TypeSignature baseTs = currentType.BaseType;
            if (baseTs.Constructor == null)
            {
                if (sup.Arguments.Count != 0)
                {
                    throw new SemanticException(
                        string.Format("Base type '{0}' default constructor expects 0 arguments, got {1}", baseTs.Name, sup.Arguments.Count),
                        sup.Span);
                }
                return null;
            }
            int expected = baseTs.Constructor.Arity - 1;
            if (sup.Arguments.Count != expected)
            {
                throw new SemanticException(
                    string.Format("Base constructor '{0}' expects {1} argument(s), got {2}", baseTs.Name, expected, sup.Arguments.Count),
                    sup.Span);
            }
            var args = new List<ResolvedExpr>(baseTs.Constructor.Arity);
            args.Add(new ResolvedRetagExpr(ResolveThisExpr(scope, currentType, sup.Span), baseTs.Type, sup.Span));
            for (int i = 0; i < sup.Arguments.Count; i++)
            {
                args.Add(AnalyzeCallArg(sup.Arguments[i], scope, baseTs.Constructor.ParamTypes[1 + i], currentType, typeSubst));
            }
            return new ResolvedExprStmt(new ResolvedCallExpr(baseTs.Constructor.Index, baseTs.Constructor.Name, args, EraType.Void, sup.Span), sup.Span);
        }

        private ResolvedExpr AnalyzeSuperMethodCall(
            SuperMethodCallExpr sup,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst)
        {
            if (currentType == null || currentType.BaseType == null)
            {
                throw new SemanticException("'super." + sup.MethodName + "' is only valid inside a subclass instance method", sup.Span);
            }
            TypeSignature baseTs = currentType.BaseType;
            FunctionSignature mSig;
            if (!baseTs.Methods.TryGetValue(sup.MethodName, out mSig))
            {
                throw new SemanticException(
                    string.Format("Base type '{0}' has no method '{1}'", baseTs.Name, sup.MethodName),
                    sup.Span);
            }
            if (mSig.IsAbstract || mSig.Index < 0)
            {
                throw new SemanticException(
                    string.Format("Cannot call abstract base method '{0}.{1}' with 'super'", baseTs.Name, sup.MethodName),
                    sup.Span);
            }
            int expected = mSig.Arity - 1;
            if (sup.Arguments.Count != expected)
            {
                throw new SemanticException(
                    string.Format("Base method '{0}.{1}' expects {2} argument(s), got {3}", baseTs.Name, sup.MethodName, expected, sup.Arguments.Count),
                    sup.Span);
            }
            var args = new List<ResolvedExpr>(mSig.Arity);
            args.Add(new ResolvedRetagExpr(ResolveThisExpr(scope, currentType, sup.Span), baseTs.Type, sup.Span));
            for (int i = 0; i < sup.Arguments.Count; i++)
            {
                args.Add(AnalyzeCallArg(sup.Arguments[i], scope, mSig.ParamTypes[1 + i], currentType, typeSubst));
            }
            return new ResolvedCallExpr(mSig.Index, mSig.Name, args, mSig.ReturnType, sup.Span);
        }

        private void CheckMemberVisibility(
            MemberVisibility visibility,
            TypeSignature owner,
            TypeSignature currentType,
            string memberDescription,
            SourceSpan span)
        {
            if (!CanAccessMember(visibility, owner, currentType))
            {
                string visName = visibility == MemberVisibility.Private ? "private" : "protected";
                throw new SemanticException(
                    string.Format("Cannot access {0} member '{1}' outside type '{2}'", visName, memberDescription, owner.Name),
                    span);
            }
        }

        private void PreRegisterInterfacesAndEnums(ProgramNode program)
        {
            // Register interfaces as TypeSignatures so they can be used as variable/param/return types.
            for (int i = 0; i < program.Interfaces.Count; i++)
            {
                InterfaceDeclNode id = program.Interfaces[i];
                if (_typesByName.ContainsKey(id.Name) || _typeTemplates.ContainsKey(id.Name))
                {
                    throw new SemanticException(string.Format("Duplicate interface/type declaration '{0}'", id.Name), id.Span);
                }
                _interfacesByName[id.Name] = id;
                var ts = new TypeSignature();
                ts.TypeId = _typeList.Count;
                ts.Name = id.Name;
                ts.TemplateBaseName = id.Name;
                ts.TemplateArgs = new List<EraType>();
                ts.Type = EraType.Object(ts.TypeId, id.Name);
                ts.Decl = null;
                ts.InterfaceDecl = id;
                ts.IsInterface = true;
                ts.TypeSubst = new Dictionary<string, EraType>(StringComparer.Ordinal);
                _typesByName.Add(id.Name, ts);
                _typeList.Add(ts);
                _resolvedTypeDecls.Add(new ResolvedTypeDecl(ts.TypeId, ts.Name, ts.Type, new List<ResolvedFieldDecl>(), id.Span));
            }

            // Desugar each enum declaration into a concrete TypeDeclNode with name, ordinal, values(), toString(), equals(), hash().
            for (int i = 0; i < program.Enums.Count; i++)
            {
                EnumDeclNode ed = program.Enums[i];
                if (_typesByName.ContainsKey(ed.Name) || _typeTemplates.ContainsKey(ed.Name))
                {
                    throw new SemanticException(string.Format("Duplicate enum/type declaration '{0}'", ed.Name), ed.Span);
                }
                TypeDeclNode desugared = BuildEnumTypeDecl(ed);
                program.Types.Add(desugared);

                var ts = new TypeSignature();
                ts.TypeId = _typeList.Count;
                ts.Name = ed.Name;
                ts.TemplateBaseName = ed.Name;
                ts.TemplateArgs = new List<EraType>();
                ts.Type = EraType.Object(ts.TypeId, ed.Name);
                ts.Decl = desugared;
                ts.IsEnum = true;
                ts.TypeSubst = new Dictionary<string, EraType>(StringComparer.Ordinal);
                for (int m = 0; m < ed.Members.Count; m++)
                {
                    ts.EnumMembers.Add(ed.Members[m].Name);
                }
                _typesByName.Add(ed.Name, ts);
                _typeList.Add(ts);
                _resolvedTypeDecls.Add(null);
            }
        }

        private static TypeDeclNode BuildEnumTypeDecl(EnumDeclNode ed)
        {
            SourceSpan span = ed.Span;
            var fields = new List<FieldDeclNode>();
            fields.Add(new FieldDeclNode("name", new TypeRefNode("String", span), null, MemberVisibility.Public, span));
            fields.Add(new FieldDeclNode("ordinal", new TypeRefNode("int", span), null, MemberVisibility.Public, span));

            var ctorParams = new List<ParamDecl>();
            ctorParams.Add(new ParamDecl("name", new TypeRefNode("String", span), true, span));
            ctorParams.Add(new ParamDecl("ordinal", new TypeRefNode("int", span), true, span));
            var ctorBody = new List<StmtNode>();
            ctorBody.Add(new SetFieldStmt("name", new IdentExpr("name", span), span));
            ctorBody.Add(new SetFieldStmt("ordinal", new IdentExpr("ordinal", span), span));
            var constructors = new List<ConstructorDeclNode>();
            constructors.Add(new ConstructorDeclNode(ed.Name, ctorParams, new List<TypeRefNode>(), ctorBody, MemberVisibility.Private, span));

            var methods = new List<FunctionDeclNode>();

            // toString() returns String
            var toStrBody = new List<StmtNode>();
            toStrBody.Add(new ReturnStmt(new MemberAccessExpr(new IdentExpr("this", span), "name", span), span));
            methods.Add(new FunctionDeclNode(
                "toString",
                new List<string>(),
                new List<ParamDecl>(),
                new TypeRefNode("String", span),
                true,
                new List<TypeRefNode>(),
                toStrBody,
                true,
                false,
                MemberVisibility.Public,
                span));

            // hash() returns int
            var hashBody = new List<StmtNode>();
            hashBody.Add(new ReturnStmt(new MemberAccessExpr(new IdentExpr("this", span), "ordinal", span), span));
            methods.Add(new FunctionDeclNode(
                "hash",
                new List<string>(),
                new List<ParamDecl>(),
                new TypeRefNode("int", span),
                true,
                new List<TypeRefNode>(),
                hashBody,
                true,
                false,
                MemberVisibility.Public,
                span));

            // equals(other) returns bool
            var eqParams = new List<ParamDecl>();
            eqParams.Add(new ParamDecl("other", new TypeRefNode(ed.Name, span), true, span));
            var eqBody = new List<StmtNode>();
            var nullCheckBody = new List<StmtNode>();
            nullCheckBody.Add(new ReturnStmt(new BoolLiteralExpr(false, span), span));
            eqBody.Add(new IfStmt(
                new BinaryExpr(BinaryOp.Eq, new IdentExpr("other", span), new NullLiteralExpr(span), span),
                nullCheckBody,
                null,
                span));
            eqBody.Add(new ReturnStmt(
                new BinaryExpr(
                    BinaryOp.Eq,
                    new MemberAccessExpr(new IdentExpr("this", span), "ordinal", span),
                    new MemberAccessExpr(new IdentExpr("other", span), "ordinal", span),
                    span),
                span));
            methods.Add(new FunctionDeclNode(
                "equals",
                new List<string>(),
                eqParams,
                new TypeRefNode("bool", span),
                true,
                new List<TypeRefNode>(),
                eqBody,
                true,
                false,
                MemberVisibility.Public,
                span));

            // static factory per enum member: __enum_val_<Member>() returns <EnumName>
            var listElements = new List<ExprNode>();
            for (int m = 0; m < ed.Members.Count; m++)
            {
                EnumMemberNode mem = ed.Members[m];
                var factoryArgs = new List<ExprNode>();
                factoryArgs.Add(new StringLiteralExpr(mem.Name, mem.Span));
                factoryArgs.Add(new IntLiteralExpr(mem.Ordinal, mem.Ordinal.ToString(), mem.Span));
                var factoryBody = new List<StmtNode>();
                factoryBody.Add(new ReturnStmt(new NewObjectExpr(ed.Name, factoryArgs, mem.Span), mem.Span));
                methods.Add(new FunctionDeclNode(
                    "__enum_val_" + mem.Name,
                    new List<string>(),
                    new List<ParamDecl>(),
                    new TypeRefNode(ed.Name, mem.Span),
                    true,
                    new List<TypeRefNode>(),
                    factoryBody,
                    true,
                    true,
                    MemberVisibility.Public,
                    mem.Span));

                listElements.Add(new MethodCallExpr(
                    new IdentExpr(ed.Name, mem.Span),
                    "__enum_val_" + mem.Name,
                    new List<ExprNode>(),
                    mem.Span));
            }

            // static values() returns List<EnumName>
            var listTypeArgs = new List<TypeRefNode>(1);
            listTypeArgs.Add(new TypeRefNode(ed.Name, span));
            var valuesRetType = new TypeRefNode("List", listTypeArgs, span);
            var valuesBody = new List<StmtNode>();
            valuesBody.Add(new ReturnStmt(new ListLiteralExpr(listElements, span), span));
            methods.Add(new FunctionDeclNode(
                "values",
                new List<string>(),
                new List<ParamDecl>(),
                valuesRetType,
                true,
                new List<TypeRefNode>(),
                valuesBody,
                true,
                true,
                MemberVisibility.Public,
                span));

            return new TypeDeclNode(
                ed.Name,
                new List<string>(),
                new List<TypeRefNode>(),
                fields,
                new List<StaticFieldDeclNode>(),
                constructors,
                methods,
                span);
        }

        private void PopulateInterfaceMembers(TypeSignature ifaceTs)
        {
            if (ifaceTs == null || !ifaceTs.IsInterface || ifaceTs.MembersPopulated)
            {
                return;
            }
            ifaceTs.MembersPopulated = true;
            InterfaceDeclNode id = ifaceTs.InterfaceDecl;
            for (int m = 0; m < id.Methods.Count; m++)
            {
                InterfaceMethodDeclNode im = id.Methods[m];
                if (ifaceTs.InterfaceMethods.ContainsKey(im.Name))
                {
                    throw new SemanticException(string.Format("Duplicate method '{0}' in interface '{1}'", im.Name, ifaceTs.Name), im.Span);
                }
                EraType retType = ParseTypeRef(im.ReturnTypeRef, true, null);
                EraType defaultUntyped = (im.HasExplicitReturnType && retType.IsNumeric) ? retType : EraType.Int32;
                List<EraType> userParams = ResolveParamTypes(im.Params, ifaceTs.Name + "." + im.Name, false, null, defaultUntyped);
                var allParams = new List<EraType>(1 + userParams.Count);
                allParams.Add(ifaceTs.Type);
                allParams.AddRange(userParams);
                var sig = new FunctionSignature();
                sig.Index = -1;
                sig.Name = ifaceTs.Name + "::" + im.Name;
                sig.Arity = allParams.Count;
                sig.ParamTypes = allParams;
                sig.ReturnType = retType;
                sig.OwnerType = ifaceTs;
                sig.RawParams = im.Params;
                sig.Visibility = MemberVisibility.Public;
                ifaceTs.InterfaceMethods.Add(im.Name, sig);
            }
        }

        private void VerifyTypeInterfaces()
        {
            // First populate all interface method signatures.
            for (int i = 0; i < _typeList.Count; i++)
            {
                if (_typeList[i].IsInterface)
                {
                    PopulateInterfaceMembers(_typeList[i]);
                }
            }

            // Resolve 'implements' clauses and verify each concrete type implements every interface method.
            for (int i = 0; i < _typeList.Count; i++)
            {
                TypeSignature ts = _typeList[i];
                if (ts.IsInterface || ts.Decl == null || ts.Decl.ImplementedInterfaces == null || ts.Decl.ImplementedInterfaces.Count == 0)
                {
                    continue;
                }

                for (int j = 0; j < ts.Decl.ImplementedInterfaces.Count; j++)
                {
                    TypeRefNode ifaceRef = ts.Decl.ImplementedInterfaces[j];
                    TypeSignature ifaceTs;
                    if (!_typesByName.TryGetValue(ifaceRef.Name, out ifaceTs) || !ifaceTs.IsInterface)
                    {
                        throw new SemanticException(
                            string.Format("Type '{0}' cannot implement '{1}' because it is not a declared interface", ts.Name, ifaceRef.Name),
                            ifaceRef.Span);
                    }
                    if (!ts.ImplementedInterfaces.Contains(ifaceTs.Name))
                    {
                        ts.ImplementedInterfaces.Add(ifaceTs.Name);
                    }

                    foreach (KeyValuePair<string, FunctionSignature> kv in ifaceTs.InterfaceMethods)
                    {
                        string mName = kv.Key;
                        FunctionSignature expected = kv.Value;
                        FunctionSignature actual;
                        if (!ts.Methods.TryGetValue(mName, out actual))
                        {
                            throw new SemanticException(
                                string.Format(
                                    "Type '{0}' implements interface '{1}' but is missing method '{2}'",
                                    ts.Name,
                                    ifaceTs.Name,
                                    FormatInterfaceMethodSignature(mName, expected)),
                                ts.Decl.Span);
                        }
                        if (actual.Visibility != MemberVisibility.Public)
                        {
                            throw new SemanticException(
                                string.Format(
                                    "Method '{0}.{1}' implementing interface '{2}' must be public",
                                    ts.Name,
                                    mName,
                                    ifaceTs.Name),
                                actual.Decl != null ? actual.Decl.Span : ts.Decl.Span);
                        }
                        if (actual.Arity != expected.Arity)
                        {
                            throw new SemanticException(
                                string.Format(
                                    "Method '{0}.{1}' does not match interface '{2}' signature '{3}' (parameter count mismatch)",
                                    ts.Name,
                                    mName,
                                    ifaceTs.Name,
                                    FormatInterfaceMethodSignature(mName, expected)),
                                actual.Decl != null ? actual.Decl.Span : ts.Decl.Span);
                        }
                        for (int p = 1; p < expected.Arity; p++)
                        {
                            if (!EraType.AreAssignable(expected.ParamTypes[p], actual.ParamTypes[p]) ||
                                !EraType.AreAssignable(actual.ParamTypes[p], expected.ParamTypes[p]))
                            {
                                throw new SemanticException(
                                    string.Format(
                                        "Method '{0}.{1}' parameter {2} type '{3}' does not match interface '{4}' signature '{5}'",
                                        ts.Name,
                                        mName,
                                        p,
                                        FormatTypeName(actual.ParamTypes[p]),
                                        ifaceTs.Name,
                                        FormatInterfaceMethodSignature(mName, expected)),
                                    actual.Decl != null ? actual.Decl.Span : ts.Decl.Span);
                            }
                        }
                        if (!EraType.AreAssignable(expected.ReturnType, actual.ReturnType) ||
                            !EraType.AreAssignable(actual.ReturnType, expected.ReturnType))
                        {
                            throw new SemanticException(
                                string.Format(
                                    "Method '{0}.{1}' return type '{2}' does not match interface '{3}' signature '{4}'",
                                    ts.Name,
                                    mName,
                                    FormatTypeName(actual.ReturnType),
                                    ifaceTs.Name,
                                    FormatInterfaceMethodSignature(mName, expected)),
                                actual.Decl != null ? actual.Decl.Span : ts.Decl.Span);
                        }
                    }
                }
            }
        }

        private string FormatInterfaceMethodSignature(string name, FunctionSignature sig)
        {
            var paramParts = new List<string>();
            for (int p = 1; p < sig.ParamTypes.Count; p++)
            {
                paramParts.Add(FormatTypeName(sig.ParamTypes[p]));
            }
            string sigText = "function " + name;
            if (paramParts.Count > 0)
            {
                sigText += " using " + string.Join(" and ", paramParts.ToArray());
            }
            if (sig.ReturnType != EraType.Void)
            {
                sigText += " returns " + FormatTypeName(sig.ReturnType);
            }
            return sigText;
        }

        private bool IsInterfaceImplementation(EraType valueType, EraType targetType)
        {
            if (valueType == null || targetType == null) return false;
            if (valueType.Kind != EraTypeKind.Object || targetType.Kind != EraTypeKind.Object) return false;
            if (valueType.ObjectTypeId < 0 || valueType.ObjectTypeId >= _typeList.Count) return false;
            if (targetType.ObjectTypeId < 0 || targetType.ObjectTypeId >= _typeList.Count) return false;

            TypeSignature targetTs = _typeList[targetType.ObjectTypeId];
            if (!targetTs.IsInterface) return false;

            TypeSignature valueTs = _typeList[valueType.ObjectTypeId];
            return valueTs.ImplementedInterfaces.Contains(targetTs.Name);
        }

        private List<TypeSignature> GetInterfaceImplementors(TypeSignature ifaceTs)
        {
            var list = new List<TypeSignature>();
            for (int i = 0; i < _typeList.Count; i++)
            {
                TypeSignature candidate = _typeList[i];
                if (!candidate.IsInterface && candidate.ImplementedInterfaces.Contains(ifaceTs.Name))
                {
                    list.Add(candidate);
                }
            }
            return list;
        }

        private ResolvedExpr AnalyzeTypeCheckExpr(
            TypeCheckExpr tc,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst)
        {
            ResolvedExpr target = AnalyzeValueExpr(tc.Target, scope, currentType, typeSubst);
            EraType checkType = ParseTypeRef(tc.TypeRef, false, typeSubst);
            if (target.Type.Kind != EraTypeKind.Object && target.Type != EraType.Null)
            {
                throw new SemanticException(
                    string.Format("Operator '{0}' requires an object reference, got '{1}'", tc.IsCast ? "as" : "is", FormatTypeName(target.Type)),
                    tc.Span);
            }
            if (checkType.Kind != EraTypeKind.Object)
            {
                throw new SemanticException(
                    string.Format("Target type of '{0}' must be a declared type or interface, got '{1}'", tc.IsCast ? "as" : "is", FormatTypeName(checkType)),
                    tc.TypeRef.Span);
            }

            TypeSignature targetTs = _typeList[checkType.ObjectTypeId];
            if (!tc.IsCast)
            {
                if (!targetTs.IsInterface)
                {
                    List<TypeSignature> subs = GetConcreteSubclassesMostDerivedFirst(targetTs);
                    ResolvedExpr combined = new ResolvedTypeCheckExpr(target, targetTs.TypeId, targetTs.Name, false, EraType.Boolean, tc.Span);
                    for (int i = 0; i < subs.Count; i++)
                    {
                        var next = new ResolvedTypeCheckExpr(target, subs[i].TypeId, subs[i].Name, false, EraType.Boolean, tc.Span);
                        combined = new ResolvedBinaryExpr(BinaryOp.Or, combined, next, EraType.Boolean, tc.Span);
                    }
                    return combined;
                }
                List<TypeSignature> impls = GetInterfaceImplementors(targetTs);
                if (impls.Count == 0)
                {
                    return new ResolvedBoolExpr(false, tc.Span);
                }
                ResolvedExpr ifaceCombined = new ResolvedTypeCheckExpr(target, impls[0].TypeId, impls[0].Name, false, EraType.Boolean, tc.Span);
                for (int i = 1; i < impls.Count; i++)
                {
                    var next = new ResolvedTypeCheckExpr(target, impls[i].TypeId, impls[i].Name, false, EraType.Boolean, tc.Span);
                    ifaceCombined = new ResolvedBinaryExpr(BinaryOp.Or, ifaceCombined, next, EraType.Boolean, tc.Span);
                }
                return ifaceCombined;
            }

            if (!targetTs.IsInterface)
            {
                if (target.Type != EraType.Null &&
                    target.Type.Kind == EraTypeKind.Object &&
                    IsSameOrSubclassOf(_typeList[target.Type.ObjectTypeId], targetTs))
                {
                    return new ResolvedRetagExpr(target, targetTs.Type, tc.Span);
                }
                return new ResolvedTypeCheckExpr(target, targetTs.TypeId, targetTs.Name, true, targetTs.Type, tc.Span);
            }
            // Cast to interface: verify via synthesized checker if needed; if already statically assignable, return target directly.
            if (IsInterfaceImplementation(target.Type, checkType) || target.Type.ObjectTypeId == checkType.ObjectTypeId || target.Type == EraType.Null)
            {
                return new ResolvedRetagExpr(target, checkType, tc.Span);
            }
            throw new SemanticException(
                string.Format("Cannot cast '{0}' to interface '{1}' because '{0}' does not implement it", FormatTypeName(target.Type), targetTs.Name),
                tc.Span);
        }

        private ResolvedExpr ResolveInterfaceMethodCall(
            TypeSignature ifaceTs,
            ResolvedExpr target,
            string methodName,
            List<ExprNode> rawArgs,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            SourceSpan span)
        {
            FunctionSignature ifaceMethod;
            if (!ifaceTs.InterfaceMethods.TryGetValue(methodName, out ifaceMethod))
            {
                throw new SemanticException(string.Format("Interface '{0}' has no method '{1}'", ifaceTs.Name, methodName), span);
            }
            int userArity = ifaceMethod.Arity - 1;
            if (rawArgs.Count != userArity)
            {
                throw new SemanticException(
                    string.Format("Method '{0}.{1}' expects {2} argument(s), got {3}", ifaceTs.Name, methodName, userArity, rawArgs.Count),
                    span);
            }

            FunctionSignature dispatcher = GetOrCreateInterfaceDispatcher(ifaceTs, methodName, ifaceMethod, span);
            var callArgs = new List<ResolvedExpr>(dispatcher.Arity);
            callArgs.Add(target);
            for (int i = 0; i < rawArgs.Count; i++)
            {
                callArgs.Add(AnalyzeCallArg(rawArgs[i], scope, ifaceMethod.ParamTypes[1 + i], currentType, typeSubst));
            }
            return new ResolvedCallExpr(dispatcher.Index, dispatcher.Name, callArgs, ifaceMethod.ReturnType, span);
        }

        private FunctionSignature GetOrCreateInterfaceDispatcher(
            TypeSignature ifaceTs,
            string methodName,
            FunctionSignature ifaceMethod,
            SourceSpan span)
        {
            string key = ifaceTs.Name + "::" + methodName;
            FunctionSignature existing;
            if (_interfaceDispatchers.TryGetValue(key, out existing))
            {
                return existing;
            }

            int funcIndex = _functionList.Count;
            var paramNames = new List<string>(ifaceMethod.Arity);
            paramNames.Add("self");
            for (int p = 1; p < ifaceMethod.Arity; p++)
            {
                paramNames.Add("arg" + p);
            }

            var body = new List<ResolvedStmt>();
            List<TypeSignature> impls = GetInterfaceImplementors(ifaceTs);
            for (int i = 0; i < impls.Count; i++)
            {
                TypeSignature implTs = impls[i];
                FunctionSignature implMethod = implTs.Methods[methodName];
                var selfVar = new ResolvedVarExpr(0, "self", ifaceTs.Type, span);
                var cond = new ResolvedTypeCheckExpr(selfVar, implTs.TypeId, implTs.Name, false, EraType.Boolean, span);
                var castSelf = new ResolvedTypeCheckExpr(selfVar, implTs.TypeId, implTs.Name, true, implTs.Type, span);
                var callArgs = new List<ResolvedExpr>(implMethod.Arity);
                callArgs.Add(castSelf);
                for (int p = 1; p < ifaceMethod.Arity; p++)
                {
                    callArgs.Add(new ResolvedVarExpr(p, "arg" + p, ifaceMethod.ParamTypes[p], span));
                }
                var callExpr = new ResolvedCallExpr(implMethod.Index, implMethod.Name, callArgs, implMethod.ReturnType, span);
                var thenBody = new List<ResolvedStmt>();
                if (ifaceMethod.ReturnType == EraType.Void)
                {
                    thenBody.Add(new ResolvedExprStmt(callExpr, span));
                    thenBody.Add(new ResolvedReturnStmt(null, span));
                }
                else
                {
                    thenBody.Add(new ResolvedReturnStmt(callExpr, span));
                }
                body.Add(new ResolvedIfStmt(cond, thenBody, null, true, false, span));
            }

            // Fallback error when receiver is null or not an implementor.
            body.Add(new ResolvedThrowStmt(
                new ResolvedStringExpr(
                    string.Format("Cannot call interface method '{0}.{1}' on null or incompatible object", ifaceTs.Name, methodName),
                    span),
                span));

            var resolvedFn = new ResolvedFunction(
                funcIndex,
                "__iface_" + ifaceTs.Name + "_" + methodName,
                ifaceMethod.Arity,
                new List<EraType>(ifaceMethod.ParamTypes),
                ifaceMethod.ReturnType,
                ifaceMethod.Arity,
                paramNames,
                body,
                false,
                span);

            var sig = new FunctionSignature();
            sig.Index = funcIndex;
            sig.Name = resolvedFn.Name;
            sig.Arity = resolvedFn.Arity;
            sig.ParamTypes = resolvedFn.ParamTypes;
            sig.ReturnType = resolvedFn.ReturnType;
            sig.IsStatic = true;
            sig.PrebuiltLambda = resolvedFn;
            _functionList.Add(sig);
            _interfaceDispatchers.Add(key, sig);
            return sig;
        }

        private bool TryResolveDefaultObjectMethod(
            TypeSignature ts,
            ResolvedExpr target,
            string methodName,
            List<ExprNode> rawArgs,
            LocalScope scope,
            TypeSignature currentType,
            Dictionary<string, EraType> typeSubst,
            SourceSpan span,
            out ResolvedExpr result)
        {
            result = null;
            if (ts == null || ts.IsInterface)
            {
                return false;
            }
            if (string.Equals(methodName, "toString", StringComparison.Ordinal) && rawArgs.Count == 0)
            {
                result = new ResolvedStringExpr(ts.Name, span);
                return true;
            }
            if (string.Equals(methodName, "equals", StringComparison.Ordinal) && rawArgs.Count == 1)
            {
                ResolvedExpr other = AnalyzeValueExpr(rawArgs[0], scope, currentType, typeSubst);
                result = new ResolvedBinaryExpr(BinaryOp.Eq, target, other, EraType.Boolean, span);
                return true;
            }
            if (string.Equals(methodName, "hash", StringComparison.Ordinal) && rawArgs.Count == 0)
            {
                result = new ResolvedInt32Expr(ts.TypeId, span);
                return true;
            }
            return false;
        }

        private ResolvedExpr TryConvertObjectViaToString(ResolvedExpr expr, SourceSpan span)
        {
            if (expr == null || expr.Type == null || expr.Type.Kind != EraTypeKind.Object)
            {
                return null;
            }
            if (expr.Type.ObjectTypeId < 0 || expr.Type.ObjectTypeId >= _typeList.Count)
            {
                return null;
            }
            TypeSignature ts = _typeList[expr.Type.ObjectTypeId];
            if (ts.IsInterface)
            {
                FunctionSignature ifaceToStr;
                if (ts.InterfaceMethods.TryGetValue("toString", out ifaceToStr) &&
                    ifaceToStr.Arity == 1 &&
                    ifaceToStr.ReturnType == EraType.String)
                {
                    FunctionSignature dispatcher = GetOrCreateInterfaceDispatcher(ts, "toString", ifaceToStr, span);
                    var args = new List<ResolvedExpr>(1);
                    args.Add(expr);
                    return new ResolvedCallExpr(dispatcher.Index, dispatcher.Name, args, EraType.String, span);
                }
                return null;
            }
            FunctionSignature toStrSig;
            if (ts.Methods.TryGetValue("toString", out toStrSig) &&
                toStrSig.Arity == 1 &&
                toStrSig.ReturnType == EraType.String &&
                toStrSig.Visibility == MemberVisibility.Public)
            {
                var args = new List<ResolvedExpr>(1);
                args.Add(expr);
                return new ResolvedCallExpr(toStrSig.Index, toStrSig.Name, args, EraType.String, span);
            }
            return null;
        }

        private ResolvedExpr TryBuildEnumEquality(BinaryOp op, ResolvedExpr left, ResolvedExpr right, SourceSpan span)
        {
            if (left.Type.Kind != EraTypeKind.Object || right.Type.Kind != EraTypeKind.Object)
            {
                return null;
            }
            if (left.Type.ObjectTypeId != right.Type.ObjectTypeId)
            {
                return null;
            }
            if (left.Type.ObjectTypeId < 0 || left.Type.ObjectTypeId >= _typeList.Count)
            {
                return null;
            }
            TypeSignature ts = _typeList[left.Type.ObjectTypeId];
            if (!ts.IsEnum)
            {
                return null;
            }
            FieldSignature ordField;
            if (!ts.Fields.TryGetValue("ordinal", out ordField))
            {
                return null;
            }
            var leftOrd = new ResolvedGetFieldExpr(left, ordField.Index, ordField.Name, ordField.Type, span);
            var rightOrd = new ResolvedGetFieldExpr(right, ordField.Index, ordField.Name, ordField.Type, span);
            return new ResolvedBinaryExpr(op, leftOrd, rightOrd, EraType.Boolean, span);
        }
    }
}
