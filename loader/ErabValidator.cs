using System;
using System.Collections.Generic;
using System.Globalization;
using Era.M1.Bytecode;

namespace Era.M1.Loader
{
    public sealed class ValidationDiagnostic
    {
        public readonly string Code;
        public readonly string Message;
        public readonly int FunctionIndex;
        public readonly int InstructionIp;

        public ValidationDiagnostic(string code, string message, int functionIndex, int instructionIp)
        {
            Code = code ?? string.Empty;
            Message = message ?? string.Empty;
            FunctionIndex = functionIndex;
            InstructionIp = instructionIp;
        }

        public override string ToString()
        {
            if (FunctionIndex >= 0 && InstructionIp >= 0)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0}] func {1} ip {2}: {3}",
                    Code,
                    FunctionIndex,
                    InstructionIp,
                    Message);
            }
            if (FunctionIndex >= 0)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0}] func {1}: {2}",
                    Code,
                    FunctionIndex,
                    Message);
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "[{0}] {1}",
                Code,
                Message);
        }
    }

    public static class ErabValidator
    {
        private const int MaxDiagnostics = 256;

        private enum RegValueKind : byte
        {
            Void = 0,
            Number = 1,
            ObjectRef = 2,
            Bool = 3,
            Int32 = 4,
            Int64 = 5,
            Float32 = 6
        }

        private struct FunctionSlice : IComparable<FunctionSlice>
        {
            public readonly uint Start;
            public readonly ulong End;
            public readonly int FuncIndex;

            public FunctionSlice(uint start, ulong end, int funcIndex)
            {
                Start = start;
                End = end;
                FuncIndex = funcIndex;
            }

            public int CompareTo(FunctionSlice other)
            {
                int cmp = Start.CompareTo(other.Start);
                if (cmp != 0) return cmp;
                cmp = End.CompareTo(other.End);
                if (cmp != 0) return cmp;
                return FuncIndex.CompareTo(other.FuncIndex);
            }
        }

        public static void Validate(ErabModule module)
        {
            List<ValidationDiagnostic> diagnostics;
            if (!TryValidate(module, LoaderLimits.Default, out diagnostics))
            {
                throw new ErabLoadException(diagnostics[0].Message);
            }
        }

        public static bool TryValidate(ErabModule module, out List<ValidationDiagnostic> diagnostics)
        {
            return TryValidate(module, LoaderLimits.Default, out diagnostics);
        }

        public static bool TryValidate(ErabModule module, LoaderLimits limits, out List<ValidationDiagnostic> diagnostics)
        {
            if (limits == null)
            {
                throw new ArgumentNullException("limits");
            }

            diagnostics = new List<ValidationDiagnostic>();
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);

            // 1. Module header & section lists
            if (module == null)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_NULL_MODULE", "Module is null.", -1, -1);
                return false;
            }

            if (module.Magic == null ||
                module.Magic.Length != 4 ||
                module.Magic[0] != 0x45 ||
                module.Magic[1] != 0x52 ||
                module.Magic[2] != 0x41 ||
                module.Magic[3] != 0x42)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_MAGIC", "Invalid .erab magic header.", -1, -1);
            }

            bool isV11 = false;
            bool isV12 = false;
            bool isV13 = false;
            bool isV14 = false;
            bool isV16 = false;
            bool isV17 = false;
            if (module.MajorVersion != ErabModule.CurrentMajorVersion ||
                module.MinorVersion > ErabModule.V17MinorVersion)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_BAD_VERSION",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Unsupported .erab version {0}.{1}.",
                        module.MajorVersion,
                        module.MinorVersion),
                    -1,
                    -1);
            }
            else
            {
                isV11 = module.MinorVersion >= ErabModule.V11MinorVersion;
                isV12 = module.MinorVersion >= ErabModule.V12MinorVersion;
                isV13 = module.MinorVersion >= ErabModule.V13MinorVersion;
                isV14 = module.MinorVersion >= ErabModule.V14MinorVersion;
                isV16 = module.MinorVersion >= ErabModule.V16MinorVersion;
                isV17 = module.MinorVersion >= ErabModule.V17MinorVersion;
            }

            if (module.Flags != 0)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_BAD_FLAGS",
                    string.Format(CultureInfo.InvariantCulture, "Unsupported .erab flags: {0}.", module.Flags),
                    -1,
                    -1);
            }

            bool hasSymbols = module.Symbols != null;
            bool hasConstants = module.Constants != null;
            bool hasFunctions = module.Functions != null;
            bool hasInstructions = module.Instructions != null;
            bool hasTypes = module.Types != null;
            bool hasSignatures = module.Signatures != null;
            bool hasExceptionHandlers = module.ExceptionHandlers != null;
            bool hasSourceFiles = module.SourceFiles != null;
            bool hasLineTables = module.LineTables != null;

            if (!hasSymbols || !hasConstants || !hasFunctions || !hasInstructions || !hasTypes || !hasSignatures || !hasExceptionHandlers || !hasSourceFiles || !hasLineTables)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_NULL_SECTION", "Module contains uninitialized section list.", -1, -1);
            }

            int symCount = hasSymbols ? module.Symbols.Count : 0;
            int constCount = hasConstants ? module.Constants.Count : 0;
            int funcCount = hasFunctions ? module.Functions.Count : 0;
            int instrCount = hasInstructions ? module.Instructions.Count : 0;
            int typeCount = hasTypes ? module.Types.Count : 0;
            int sigCount = hasSignatures ? module.Signatures.Count : 0;
            int handlerCount = hasExceptionHandlers ? module.ExceptionHandlers.Count : 0;
            int sourceCount = hasSourceFiles ? module.SourceFiles.Count : 0;
            int lineTableCount = hasLineTables ? module.LineTables.Count : 0;

            if (hasSymbols && symCount > limits.MaxSymbols)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_LIMIT_EXCEEDED",
                    string.Format(CultureInfo.InvariantCulture, "Symbol count ({0}) exceeds MaxSymbols ({1}).", symCount, limits.MaxSymbols),
                    -1,
                    -1);
            }
            if (hasConstants && constCount > limits.MaxConstants)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_LIMIT_EXCEEDED",
                    string.Format(CultureInfo.InvariantCulture, "Constant count ({0}) exceeds MaxConstants ({1}).", constCount, limits.MaxConstants),
                    -1,
                    -1);
            }
            if (hasFunctions && funcCount > limits.MaxFunctions)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_LIMIT_EXCEEDED",
                    string.Format(CultureInfo.InvariantCulture, "Function count ({0}) exceeds MaxFunctions ({1}).", funcCount, limits.MaxFunctions),
                    -1,
                    -1);
            }
            if (hasTypes && typeCount > limits.MaxFunctions)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_LIMIT_EXCEEDED",
                    string.Format(CultureInfo.InvariantCulture, "Type count ({0}) exceeds limit ({1}).", typeCount, limits.MaxFunctions),
                    -1,
                    -1);
            }
            if (hasSignatures && sigCount > 256)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_LIMIT_EXCEEDED",
                    string.Format(CultureInfo.InvariantCulture, "Signature count ({0}) exceeds maximum (256).", sigCount),
                    -1,
                    -1);
            }
            if (hasInstructions && instrCount > limits.MaxInstructions)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_LIMIT_EXCEEDED",
                    string.Format(CultureInfo.InvariantCulture, "Instruction count ({0}) exceeds MaxInstructions ({1}).", instrCount, limits.MaxInstructions),
                    -1,
                    -1);
            }
            if (hasExceptionHandlers && handlerCount > limits.MaxInstructions)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_LIMIT_EXCEEDED",
                    string.Format(CultureInfo.InvariantCulture, "Exception handler count ({0}) exceeds limit ({1}).", handlerCount, limits.MaxInstructions),
                    -1,
                    -1);
            }
            if (hasSourceFiles && sourceCount > limits.MaxSourceFiles)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_LIMIT_EXCEEDED",
                    string.Format(CultureInfo.InvariantCulture, "Source file count ({0}) exceeds MaxSourceFiles ({1}).", sourceCount, limits.MaxSourceFiles),
                    -1,
                    -1);
            }
            if (hasLineTables && lineTableCount > limits.MaxFunctions)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_LIMIT_EXCEEDED",
                    string.Format(CultureInfo.InvariantCulture, "Line table count ({0}) exceeds MaxFunctions ({1}).", lineTableCount, limits.MaxFunctions),
                    -1,
                    -1);
            }

            if (hasFunctions && (module.EntryFuncIndex < -1 || module.EntryFuncIndex >= funcCount))
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_ENTRY_INDEX", "EntryFuncIndex is out of range.", -1, -1);
            }

            // 2. Symbol table
            if (hasSymbols && symCount <= limits.MaxSymbols)
            {
                for (int i = 0; i < symCount; i++)
                {
                    if (diagnostics.Count >= MaxDiagnostics) break;
                    if (module.Symbols[i] == null)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_NULL_SYMBOL",
                            string.Format(CultureInfo.InvariantCulture, "Symbol at index {0} is null.", i),
                            -1,
                            -1);
                    }
                }
            }

            // 3. Constant pool
            if (hasConstants && constCount <= limits.MaxConstants)
            {
                for (int i = 0; i < constCount; i++)
                {
                    if (diagnostics.Count >= MaxDiagnostics) break;
                    ConstantEntry c = module.Constants[i];
                    bool validConstTag = (c.Tag == ConstTag.Number || c.Tag == ConstTag.Utf8String) ||
                        (isV13 && (c.Tag == ConstTag.Int64 || c.Tag == ConstTag.Float32));
                    if (!validConstTag)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_BAD_CONST_TAG",
                            string.Format(CultureInfo.InvariantCulture, "Invalid constant tag {0} at index {1}.", (byte)c.Tag, i),
                            -1,
                            -1);
                    }
                    else if (c.Tag == ConstTag.Utf8String && hasSymbols && (ulong)c.StringSymIdx >= (ulong)symCount)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_BAD_CONST_SYMBOL",
                            string.Format(CultureInfo.InvariantCulture, "String constant at index {0} references invalid symbol {1}.", i, c.StringSymIdx),
                            -1,
                            -1);
                    }
                }
            }

            // 3b. Type descriptors table (v1.1+) & signature table (v1.2+)
            if (hasTypes && typeCount <= limits.MaxFunctions)
            {
                ValidateTypeTable(module, isV11, isV13, hasSymbols, symCount, typeCount, diagnostics, seenKeys);
            }
            if (hasSignatures && sigCount <= 256)
            {
                ValidateSignatureTable(module, isV12, isV13, sigCount, diagnostics, seenKeys);
            }

            // 4. Function table
            if (hasFunctions && funcCount <= limits.MaxFunctions)
            {
                for (int fIdx = 0; fIdx < funcCount; fIdx++)
                {
                    if (diagnostics.Count >= MaxDiagnostics) break;
                    FunctionEntry fn = module.Functions[fIdx];
                    if (fn == null)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_NULL_FUNCTION",
                            string.Format(CultureInfo.InvariantCulture, "Function entry at index {0} is null.", fIdx),
                            fIdx,
                            -1);
                        continue;
                    }

                    if (hasSymbols)
                    {
                        if ((ulong)fn.NameSymIdx >= (ulong)symCount)
                        {
                            AddDiagnostic(
                                diagnostics,
                                seenKeys,
                                "ERAB_BAD_FUNC_NAME_SYMBOL",
                                string.Format(CultureInfo.InvariantCulture, "Function {0} references invalid name symbol {1}.", fIdx, fn.NameSymIdx),
                                fIdx,
                                -1);
                        }
                        else
                        {
                            string fnName = module.Symbols[(int)fn.NameSymIdx];
                            if (fnName != null && fnName.Length == 0)
                            {
                                bool isValidEntryEmptyName = (fIdx == module.EntryFuncIndex && module.EntryFuncIndex >= 0);
                                if (!isValidEntryEmptyName)
                                {
                                    AddDiagnostic(
                                        diagnostics,
                                        seenKeys,
                                        "ERAB_EMPTY_FUNC_NAME",
                                        string.Format(CultureInfo.InvariantCulture, "Function {0} must have a non-empty name.", fIdx),
                                        fIdx,
                                        -1);
                                }
                            }
                        }
                    }

                    if (fn.Arity > 255)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_BAD_ARITY",
                            string.Format(CultureInfo.InvariantCulture, "Function {0} arity {1} exceeds maximum 255.", fIdx, fn.Arity),
                            fIdx,
                            -1);
                    }

                    if (fn.RegisterCount < fn.Arity)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_REG_LESS_THAN_ARITY",
                            string.Format(CultureInfo.InvariantCulture, "Function {0} RegisterCount ({1}) is less than Arity ({2}).", fIdx, fn.RegisterCount, fn.Arity),
                            fIdx,
                            -1);
                    }

                    if (fn.RegisterCount > limits.MaxRegistersPerFunction)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_REG_LIMIT_EXCEEDED",
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "Function {0} RegisterCount ({1}) exceeds MaxRegistersPerFunction ({2}).",
                                fIdx,
                                fn.RegisterCount,
                                limits.MaxRegistersPerFunction),
                            fIdx,
                            -1);
                    }

                    bool validRetKind = IsValidReturnKind(fn.ReturnKind, isV11, isV13);
                    if (!validRetKind)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_BAD_RETURN_KIND",
                            string.Format(CultureInfo.InvariantCulture, "Function {0} has invalid ReturnKind {1}.", fIdx, (byte)fn.ReturnKind),
                            fIdx,
                            -1);
                    }

                    if (fn.ParamKinds != null)
                    {
                        if (fn.ParamKinds.Length != fn.Arity)
                        {
                            AddDiagnostic(
                                diagnostics,
                                seenKeys,
                                "ERAB_BAD_PARAM_KIND",
                                string.Format(CultureInfo.InvariantCulture, "Function {0} ParamKinds length does not match Arity.", fIdx),
                                fIdx,
                                -1);
                        }
                        else
                        {
                            for (int p = 0; p < fn.ParamKinds.Length; p++)
                            {
                                ErabValueKind pk = fn.ParamKinds[p];
                                bool validParam = IsValidValueKind(pk, isV11, isV13);
                                if (!validParam)
                                {
                                    AddDiagnostic(
                                        diagnostics,
                                        seenKeys,
                                        "ERAB_BAD_PARAM_KIND",
                                        string.Format(CultureInfo.InvariantCulture, "Function {0} parameter {1} has unsupported kind {2}.", fIdx, p, pk),
                                        fIdx,
                                        -1);
                                }
                            }
                        }
                    }

                    if (fn.Reserved != 0 || fn.Reserved2 != 0 || fn.Reserved3 != 0)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_NONZERO_RESERVED",
                            string.Format(CultureInfo.InvariantCulture, "Function {0} has non-zero reserved field.", fIdx),
                            fIdx,
                            -1);
                    }
                }

                if (diagnostics.Count < MaxDiagnostics &&
                    module.EntryFuncIndex >= 0 &&
                    module.EntryFuncIndex < funcCount &&
                    module.Functions[module.EntryFuncIndex] != null &&
                    module.Functions[module.EntryFuncIndex].Arity != 0)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_ENTRY_NONZERO_ARITY",
                        "Entry function must have arity 0.",
                        module.EntryFuncIndex,
                        -1);
                }
            }

            // 5. Pairwise disjoint non-empty slices (CodeLength >= 1)
            if (hasFunctions && hasInstructions && funcCount <= limits.MaxFunctions && instrCount <= limits.MaxInstructions)
            {
                var slices = new List<FunctionSlice>(funcCount);
                for (int fIdx = 0; fIdx < funcCount; fIdx++)
                {
                    if (diagnostics.Count >= MaxDiagnostics) break;
                    FunctionEntry fn = module.Functions[fIdx];
                    if (fn == null) continue;

                    if (fn.CodeLength < 1)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_EMPTY_FUNC_SLICE",
                            string.Format(CultureInfo.InvariantCulture, "Function {0} has empty code slice (CodeLength == 0).", fIdx),
                            fIdx,
                            -1);
                        continue;
                    }

                    ulong end = (ulong)fn.CodeOffset + (ulong)fn.CodeLength;
                    if (end > (ulong)instrCount)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_SLICE_OUT_OF_BOUNDS",
                            string.Format(CultureInfo.InvariantCulture, "Function {0} code slice exceeds instruction stream length.", fIdx),
                            fIdx,
                            -1);
                        continue;
                    }

                    slices.Add(new FunctionSlice(fn.CodeOffset, end, fIdx));
                }

                if (diagnostics.Count < MaxDiagnostics && slices.Count > 1)
                {
                    slices.Sort();
                    ulong maxEnd = slices[0].End;
                    for (int i = 1; i < slices.Count; i++)
                    {
                        if (diagnostics.Count >= MaxDiagnostics) break;
                        if ((ulong)slices[i].Start < maxEnd)
                        {
                            AddDiagnostic(
                                diagnostics,
                                seenKeys,
                                "ERAB_SLICE_OVERLAP",
                                string.Format(CultureInfo.InvariantCulture, "Function {0} code slice overlaps another function slice.", slices[i].FuncIndex),
                                slices[i].FuncIndex,
                                -1);
                        }
                        if (slices[i].End > maxEnd)
                        {
                            maxEnd = slices[i].End;
                        }
                    }
                }
            }

            // 5b. Exception handler table (v1.4+)
            if (hasExceptionHandlers && handlerCount <= limits.MaxInstructions)
            {
                ValidateExceptionHandlerTable(module, isV14, hasFunctions, funcCount, hasTypes, typeCount, handlerCount, diagnostics, seenKeys);
            }

            // 5c. Source files and per-function line tables (v1.6+)
            if (hasSourceFiles && hasLineTables && sourceCount <= limits.MaxSourceFiles && lineTableCount <= limits.MaxFunctions)
            {
                ValidateLineTables(module, isV16, hasSymbols, symCount, hasFunctions, funcCount, sourceCount, lineTableCount, limits, diagnostics, seenKeys);
            }

            // 6. Per-function CFG dataflow, termination, canonical operands, and type safety
            if (hasFunctions && hasInstructions && funcCount <= limits.MaxFunctions && instrCount <= limits.MaxInstructions)
            {
                for (int fIdx = 0; fIdx < funcCount; fIdx++)
                {
                    if (diagnostics.Count >= MaxDiagnostics) break;
                    FunctionEntry fn = module.Functions[fIdx];
                    if (fn == null ||
                        fn.CodeLength < 1 ||
                        (ulong)fn.CodeOffset + (ulong)fn.CodeLength > (ulong)instrCount ||
                        fn.Arity > 255 ||
                        fn.RegisterCount < fn.Arity ||
                        fn.RegisterCount > limits.MaxRegistersPerFunction)
                    {
                        continue;
                    }

                    ValidateFunctionCfg(module, fn, fIdx, isV11, isV12, isV13, isV14, isV17, hasConstants, constCount, funcCount, hasTypes, typeCount, hasSignatures, sigCount, hasExceptionHandlers, diagnostics, seenKeys);
                }
            }

            return diagnostics.Count == 0;
        }

        private static void ValidateSignatureTable(
            ErabModule module,
            bool isV12,
            bool isV13,
            int sigCount,
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys)
        {
            if (!isV12 && sigCount > 0)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SIGNATURE", "Signature descriptors require .erab v1.2.", -1, -1);
                return;
            }

            for (int s = 0; s < sigCount && diagnostics.Count < MaxDiagnostics; s++)
            {
                ErabFuncSig sig = module.Signatures[s];
                if (sig == null || sig.ParamKinds == null)
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SIGNATURE", string.Format(CultureInfo.InvariantCulture, "Signature {0} is null.", s), -1, -1);
                    continue;
                }
                if (!IsValidReturnKind(sig.ReturnKind, true, isV13))
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SIGNATURE", string.Format(CultureInfo.InvariantCulture, "Signature {0} has invalid ReturnKind {1}.", s, (byte)sig.ReturnKind), -1, -1);
                }
                if (sig.ParamKinds.Length > 254)
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SIGNATURE", string.Format(CultureInfo.InvariantCulture, "Signature {0} exceeds 254 parameters.", s), -1, -1);
                }
                for (int p = 0; p < sig.ParamKinds.Length; p++)
                {
                    ErabValueKind pk = sig.ParamKinds[p];
                    if (!IsValidValueKind(pk, true, isV13))
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SIGNATURE", string.Format(CultureInfo.InvariantCulture, "Signature {0} parameter {1} has invalid kind {2}.", s, p, pk), -1, -1);
                    }
                }
            }
        }

        private static void ValidateTypeTable(
            ErabModule module,
            bool isV11,
            bool isV13,
            bool hasSymbols,
            int symCount,
            int typeCount,
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys)
        {
            if (!isV11 && typeCount > 0)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_TYPE", "Type descriptors require .erab v1.1.", -1, -1);
                return;
            }

            var seenTypeNames = new HashSet<string>(StringComparer.Ordinal);
            for (int t = 0; t < typeCount && diagnostics.Count < MaxDiagnostics; t++)
            {
                ErabTypeDesc td = module.Types[t];
                if (td == null)
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_TYPE", string.Format(CultureInfo.InvariantCulture, "Type descriptor at index {0} is null.", t), -1, -1);
                    continue;
                }

                if (hasSymbols)
                {
                    if ((ulong)td.NameSymIdx >= (ulong)symCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_TYPE_NAME_SYMBOL", string.Format(CultureInfo.InvariantCulture, "Type {0} references invalid symbol index {1}.", t, td.NameSymIdx), -1, -1);
                    }
                    else
                    {
                        string tName = module.Symbols[(int)td.NameSymIdx];
                        if (string.IsNullOrEmpty(tName))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_EMPTY_TYPE_NAME", string.Format(CultureInfo.InvariantCulture, "Type {0} has an empty name.", t), -1, -1);
                        }
                        else if (!seenTypeNames.Add(tName))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_DUPLICATE_TYPE_NAME", string.Format(CultureInfo.InvariantCulture, "Duplicate type name '{0}'.", tName), -1, -1);
                        }
                    }
                }

                if (td.Fields == null)
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_TYPE", string.Format(CultureInfo.InvariantCulture, "Type {0} has null Fields list.", t), -1, -1);
                    continue;
                }
                if (td.Fields.Count > ushort.MaxValue)
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_LIMIT_EXCEEDED", string.Format(CultureInfo.InvariantCulture, "Type {0} field count exceeds ushort.MaxValue.", t), -1, -1);
                    continue;
                }

                var seenFieldNames = new HashSet<string>(StringComparer.Ordinal);
                for (int k = 0; k < td.Fields.Count && diagnostics.Count < MaxDiagnostics; k++)
                {
                    ErabFieldDesc fd = td.Fields[k];
                    if (fd == null)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_TYPE", string.Format(CultureInfo.InvariantCulture, "Type {0} field {1} is null.", t, k), -1, -1);
                        continue;
                    }
                    if (hasSymbols)
                    {
                        if ((ulong)fd.NameSymIdx >= (ulong)symCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_FIELD_NAME_SYMBOL", string.Format(CultureInfo.InvariantCulture, "Type {0} field {1} references invalid symbol index {2}.", t, k, fd.NameSymIdx), -1, -1);
                        }
                        else
                        {
                            string fName = module.Symbols[(int)fd.NameSymIdx];
                            if (string.IsNullOrEmpty(fName))
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_FIELD_NAME_SYMBOL", string.Format(CultureInfo.InvariantCulture, "Type {0} field {1} has empty name.", t, k), -1, -1);
                            }
                            else if (!seenFieldNames.Add(fName))
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_DUPLICATE_FIELD_NAME", string.Format(CultureInfo.InvariantCulture, "Type {0} defines duplicate field '{1}'.", t, fName), -1, -1);
                            }
                        }
                    }
                    if (!IsValidValueKind(fd.Kind, true, isV13))
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_TYPE", string.Format(CultureInfo.InvariantCulture, "Type {0} field {1} has unsupported kind {2}.", t, k, fd.Kind), -1, -1);
                    }
                }
            }
        }

        private static void ValidateExceptionHandlerTable(
            ErabModule module,
            bool isV14,
            bool hasFunctions,
            int funcCount,
            bool hasTypes,
            int typeCount,
            int handlerCount,
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys)
        {
            if (!isV14 && handlerCount > 0)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_EXCEPTION_HANDLER", "Exception handlers require .erab v1.4.", -1, -1);
                return;
            }

            for (int h = 0; h < handlerCount && diagnostics.Count < MaxDiagnostics; h++)
            {
                ErabExceptionHandler eh = module.ExceptionHandlers[h];
                if (eh == null)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_BAD_EXCEPTION_HANDLER",
                        string.Format(CultureInfo.InvariantCulture, "Exception handler {0} is null.", h),
                        -1,
                        h);
                    continue;
                }

                if (!hasFunctions || eh.FuncIndex >= (uint)funcCount || module.Functions[(int)eh.FuncIndex] == null)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_BAD_EXCEPTION_HANDLER",
                        string.Format(CultureInfo.InvariantCulture, "Exception handler {0} references invalid function index {1}.", h, eh.FuncIndex),
                        -1,
                        h);
                    continue;
                }

                int hFuncIdx = (int)eh.FuncIndex;
                FunctionEntry fn = module.Functions[hFuncIdx];

                if (eh.TryStartOffset >= eh.TryEndOffset || eh.TryEndOffset > fn.CodeLength)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_BAD_EXCEPTION_HANDLER_RANGE",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Exception handler {0} has invalid try range [{1}, {2}) for function {3} (CodeLength={4}).",
                            h,
                            eh.TryStartOffset,
                            eh.TryEndOffset,
                            hFuncIdx,
                            fn.CodeLength),
                        hFuncIdx,
                        h);
                }

                if (eh.HandlerOffset >= fn.CodeLength)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_BAD_EXCEPTION_HANDLER_TARGET",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Exception handler {0} HandlerOffset ({1}) exceeds function {2} CodeLength ({3}).",
                            h,
                            eh.HandlerOffset,
                            hFuncIdx,
                            fn.CodeLength),
                        hFuncIdx,
                        h);
                }

                if (eh.CatchTypeId < -1 || (eh.CatchTypeId >= 0 && (!hasTypes || eh.CatchTypeId >= typeCount)))
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_BAD_EXCEPTION_HANDLER_TYPE",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Exception handler {0} has invalid CatchTypeId {1}.",
                            h,
                            eh.CatchTypeId),
                        hFuncIdx,
                        h);
                }

                if (eh.CatchReg >= fn.RegisterCount)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_REG_OUT_OF_BOUNDS",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Exception handler {0} CatchReg ({1}) exceeds function {2} RegisterCount ({3}).",
                            h,
                            eh.CatchReg,
                            hFuncIdx,
                            fn.RegisterCount),
                        hFuncIdx,
                        h);
                }
            }
        }

        private static void ValidateLineTables(
            ErabModule module,
            bool isV16,
            bool hasSymbols,
            int symCount,
            bool hasFunctions,
            int funcCount,
            int sourceCount,
            int lineTableCount,
            LoaderLimits limits,
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys)
        {
            if (!isV16 && (sourceCount > 0 || lineTableCount > 0))
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_LINE_TABLE", "Source and line tables require .erab v1.6.", -1, -1);
                return;
            }

            for (int s = 0; s < sourceCount && diagnostics.Count < MaxDiagnostics; s++)
            {
                ErabSourceFile sf = module.SourceFiles[s];
                if (sf == null)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_BAD_SOURCE_FILE",
                        string.Format(CultureInfo.InvariantCulture, "Source file at index {0} is null.", s),
                        -1,
                        s);
                    continue;
                }

                if (hasSymbols)
                {
                    if ((ulong)sf.PathSymIdx >= (ulong)symCount)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_BAD_SOURCE_SYMBOL",
                            string.Format(CultureInfo.InvariantCulture, "Source file {0} references invalid symbol index {1}.", s, sf.PathSymIdx),
                            -1,
                            s);
                    }
                    else
                    {
                        string path = module.Symbols[(int)sf.PathSymIdx];
                        if (string.IsNullOrEmpty(path))
                        {
                            AddDiagnostic(
                                diagnostics,
                                seenKeys,
                                "ERAB_EMPTY_SOURCE_PATH",
                                string.Format(CultureInfo.InvariantCulture, "Source file {0} has an empty path.", s),
                                -1,
                                s);
                        }
                    }
                }

                if (sf.LineCount == 0u)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_BAD_SOURCE_LINE_COUNT",
                        string.Format(CultureInfo.InvariantCulture, "Source file {0} must have LineCount >= 1.", s),
                        -1,
                        s);
                }
            }

            var seenFuncs = new HashSet<uint>();
            long totalEntries = 0L;

            for (int t = 0; t < lineTableCount && diagnostics.Count < MaxDiagnostics; t++)
            {
                ErabFunctionLineTable lt = module.LineTables[t];
                if (lt == null || lt.Entries == null)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_BAD_LINE_TABLE",
                        string.Format(CultureInfo.InvariantCulture, "Line table {0} is null or has null Entries.", t),
                        -1,
                        t);
                    continue;
                }

                if (!hasFunctions || lt.FuncIndex >= (uint)funcCount || module.Functions[(int)lt.FuncIndex] == null)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_LINE_TABLE_FUNC_OUT_OF_BOUNDS",
                        string.Format(CultureInfo.InvariantCulture, "Line table {0} references invalid function index {1}.", t, lt.FuncIndex),
                        -1,
                        t);
                    continue;
                }

                int fIdx = (int)lt.FuncIndex;
                if (!seenFuncs.Add(lt.FuncIndex))
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_DUPLICATE_LINE_TABLE",
                        string.Format(CultureInfo.InvariantCulture, "Duplicate line table for function {0}.", fIdx),
                        fIdx,
                        -1);
                    continue;
                }

                totalEntries += lt.Entries.Count;
                if (totalEntries > limits.MaxLineEntries)
                {
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_LIMIT_EXCEEDED",
                        string.Format(CultureInfo.InvariantCulture, "Line entry count exceeds MaxLineEntries ({0}).", limits.MaxLineEntries),
                        fIdx,
                        -1);
                    break;
                }

                FunctionEntry fn = module.Functions[fIdx];
                uint prevIp = 0u;
                for (int e = 0; e < lt.Entries.Count && diagnostics.Count < MaxDiagnostics; e++)
                {
                    ErabLineEntry entry = lt.Entries[e];
                    if (entry == null)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_BAD_LINE_TABLE",
                            string.Format(CultureInfo.InvariantCulture, "Line table entry {0} in function {1} is null.", e, fIdx),
                            fIdx,
                            e);
                        continue;
                    }

                    if (entry.IpOffset >= fn.CodeLength)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_LINE_IP_OUT_OF_BOUNDS",
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "Line table entry {0} in function {1} has IpOffset {2} outside function code length {3}.",
                                e,
                                fIdx,
                                entry.IpOffset,
                                fn.CodeLength),
                            fIdx,
                            e);
                    }

                    if (e > 0 && entry.IpOffset <= prevIp)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_LINE_TABLE_UNSORTED",
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "Line table entry {0} in function {1} has non-increasing IpOffset {2} (previous {3}).",
                                e,
                                fIdx,
                                entry.IpOffset,
                                prevIp),
                            fIdx,
                            e);
                    }
                    prevIp = entry.IpOffset;

                    if (entry.SourceIndex >= (uint)sourceCount || module.SourceFiles[(int)entry.SourceIndex] == null)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_LINE_SOURCE_OUT_OF_BOUNDS",
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "Line table entry {0} in function {1} references invalid source index {2}.",
                                e,
                                fIdx,
                                entry.SourceIndex),
                            fIdx,
                            e);
                    }
                    else
                    {
                        ErabSourceFile src = module.SourceFiles[(int)entry.SourceIndex];
                        if (entry.Line == 0u || entry.Line > src.LineCount)
                        {
                            AddDiagnostic(
                                diagnostics,
                                seenKeys,
                                "ERAB_LINE_OUT_OF_SOURCE",
                                string.Format(
                                    CultureInfo.InvariantCulture,
                                    "Line table entry {0} in function {1} references line {2}, outside source line range 1..{3}.",
                                    e,
                                    fIdx,
                                    entry.Line,
                                    src.LineCount),
                                fIdx,
                                e);
                        }
                    }
                }
            }
        }

        private static void ValidateFunctionCfg(
            ErabModule module,
            FunctionEntry fn,
            int fIdx,
            bool isV11,
            bool isV12,
            bool isV13,
            bool isV14,
            bool isV17,
            bool hasConstants,
            int constCount,
            int funcCount,
            bool hasTypes,
            int typeCount,
            bool hasSignatures,
            int sigCount,
            bool hasExceptionHandlers,
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys)
        {
            ushort regCount = fn.RegisterCount;
            uint start = fn.CodeOffset;
            int len = (int)fn.CodeLength;

            List<ErabExceptionHandler> funcHandlers = null;
            if (isV14 && hasExceptionHandlers && module.ExceptionHandlers.Count > 0)
            {
                for (int h = 0; h < module.ExceptionHandlers.Count; h++)
                {
                    ErabExceptionHandler eh = module.ExceptionHandlers[h];
                    if (eh != null &&
                        eh.FuncIndex == (uint)fIdx &&
                        eh.TryStartOffset < eh.TryEndOffset &&
                        eh.TryEndOffset <= fn.CodeLength &&
                        eh.HandlerOffset < fn.CodeLength &&
                        eh.CatchReg < regCount &&
                        (eh.CatchTypeId == -1 || (eh.CatchTypeId >= 0 && hasTypes && eh.CatchTypeId < typeCount)))
                    {
                        if (funcHandlers == null)
                        {
                            funcHandlers = new List<ErabExceptionHandler>();
                        }
                        funcHandlers.Add(eh);
                    }
                }
            }

            var entryStates = new RegValueKind[len][];
            var entryTypeIds = new int[len][];
            var inQueue = new bool[len];
            var queue = new Queue<int>();

            var initState = new RegValueKind[regCount];
            var initTypeIds = new int[regCount];
            for (int r = 0; r < fn.Arity; r++)
            {
                initState[r] = GetParamKind(fn, r);
                initTypeIds[r] = -1;
            }
            for (int r = fn.Arity; r < regCount; r++)
            {
                initState[r] = RegValueKind.Void;
                initTypeIds[r] = -1;
            }

            entryStates[0] = initState;
            entryTypeIds[0] = initTypeIds;
            inQueue[0] = true;
            queue.Enqueue(0);

            ulong maxStepGuard = ((ulong)len + 1UL) * ((ulong)regCount * 2UL + 8UL);
            ulong guardSteps = 0UL;

            while (queue.Count > 0 && diagnostics.Count < MaxDiagnostics && guardSteps < maxStepGuard)
            {
                guardSteps++;
                int localIp = queue.Dequeue();
                inQueue[localIp] = false;

                int ip = (int)(start + (uint)localIp);
                Instruction ins = module.Instructions[ip];

                if (funcHandlers != null)
                {
                    uint uLocalIp = (uint)localIp;
                    for (int h = 0; h < funcHandlers.Count; h++)
                    {
                        ErabExceptionHandler eh = funcHandlers[h];
                        if (uLocalIp >= eh.TryStartOffset && uLocalIp < eh.TryEndOffset)
                        {
                            var handlerState = (RegValueKind[])entryStates[localIp].Clone();
                            var handlerTypeIds = (int[])entryTypeIds[localIp].Clone();
                            handlerState[eh.CatchReg] = RegValueKind.ObjectRef;
                            handlerTypeIds[eh.CatchReg] = eh.CatchTypeId >= 0 ? eh.CatchTypeId : -1;
                            MergeState(entryStates, entryTypeIds, (int)eh.HandlerOffset, handlerState, handlerTypeIds, regCount, inQueue, queue);
                        }
                    }
                }

                var nextState = (RegValueKind[])entryStates[localIp].Clone();
                var nextTypeIds = (int[])entryTypeIds[localIp].Clone();
                bool hasFallthrough;
                int jumpTargetLocalIp;

                ValidateAndStepInstruction(
                    module,
                    fn,
                    fIdx,
                    ip,
                    len,
                    ins,
                    isV11,
                    isV12,
                    isV13,
                    isV14,
                    isV17,
                    hasConstants,
                    constCount,
                    funcCount,
                    hasTypes,
                    typeCount,
                    hasSignatures,
                    sigCount,
                    regCount,
                    nextState,
                    nextTypeIds,
                    false,
                    diagnostics,
                    seenKeys,
                    out hasFallthrough,
                    out jumpTargetLocalIp);

                if (jumpTargetLocalIp >= 0 && jumpTargetLocalIp < len)
                {
                    MergeState(entryStates, entryTypeIds, jumpTargetLocalIp, nextState, nextTypeIds, regCount, inQueue, queue);
                }

                if (hasFallthrough)
                {
                    int nextLocalIp = localIp + 1;
                    if (nextLocalIp >= len)
                    {
                        AddDiagnostic(
                            diagnostics,
                            seenKeys,
                            "ERAB_MISSING_TERMINATOR",
                            FormatInstrError(fIdx, ip, "Control flow falls off end of function without RET or HALT."),
                            fIdx,
                            ip);
                    }
                    else
                    {
                        MergeState(entryStates, entryTypeIds, nextLocalIp, nextState, nextTypeIds, regCount, inQueue, queue);
                    }
                }
            }

            // Also structurally validate any unreachable instructions inside the slice so dead code cannot hide bad opcodes/operands.
            var dummyState = new RegValueKind[regCount];
            var dummyTypeIds = new int[regCount];
            for (int localIp = 0; localIp < len && diagnostics.Count < MaxDiagnostics; localIp++)
            {
                if (entryStates[localIp] != null)
                {
                    continue;
                }

                int ip = (int)(start + (uint)localIp);
                Instruction ins = module.Instructions[ip];
                bool unusedFallthrough;
                int unusedJump;
                ValidateAndStepInstruction(
                    module,
                    fn,
                    fIdx,
                    ip,
                    len,
                    ins,
                    isV11,
                    isV12,
                    isV13,
                    isV14,
                    isV17,
                    hasConstants,
                    constCount,
                    funcCount,
                    hasTypes,
                    typeCount,
                    hasSignatures,
                    sigCount,
                    regCount,
                    dummyState,
                    dummyTypeIds,
                    true,
                    diagnostics,
                    seenKeys,
                    out unusedFallthrough,
                    out unusedJump);
            }
        }

        private static void MergeState(
            RegValueKind[][] entryStates,
            int[][] entryTypeIds,
            int targetLocalIp,
            RegValueKind[] incoming,
            int[] incomingTypeIds,
            int regCount,
            bool[] inQueue,
            Queue<int> queue)
        {
            if (entryStates[targetLocalIp] == null)
            {
                entryStates[targetLocalIp] = (RegValueKind[])incoming.Clone();
                entryTypeIds[targetLocalIp] = (int[])incomingTypeIds.Clone();
                if (!inQueue[targetLocalIp])
                {
                    inQueue[targetLocalIp] = true;
                    queue.Enqueue(targetLocalIp);
                }
                return;
            }

            RegValueKind[] target = entryStates[targetLocalIp];
            int[] targetTypes = entryTypeIds[targetLocalIp];
            bool changed = false;
            for (int r = 0; r < regCount; r++)
            {
                if (target[r] != incoming[r] && target[r] != RegValueKind.Void)
                {
                    target[r] = RegValueKind.Void;
                    targetTypes[r] = -1;
                    changed = true;
                }
                else if (target[r] == RegValueKind.ObjectRef && targetTypes[r] != incomingTypeIds[r] && targetTypes[r] != -1)
                {
                    targetTypes[r] = -1;
                    changed = true;
                }
            }

            if (changed && !inQueue[targetLocalIp])
            {
                inQueue[targetLocalIp] = true;
                queue.Enqueue(targetLocalIp);
            }
        }

        private static void ValidateAndStepInstruction(
            ErabModule module,
            FunctionEntry fn,
            int fIdx,
            int ip,
            int funcLen,
            Instruction ins,
            bool isV11,
            bool isV12,
            bool isV13,
            bool isV14,
            bool isV17,
            bool hasConstants,
            int constCount,
            int funcCount,
            bool hasTypes,
            int typeCount,
            bool hasSignatures,
            int sigCount,
            ushort regCount,
            RegValueKind[] regKinds,
            int[] regTypeIds,
            bool skipDefBeforeUse,
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys,
            out bool hasFallthrough,
            out int jumpTargetLocalIp)
        {
            hasFallthrough = true;
            jumpTargetLocalIp = -1;

            if (!isV11 && (byte)ins.Op > (byte)Opcode.HALT)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_UNKNOWN_OPCODE",
                    FormatInstrError(fIdx, ip, string.Format(CultureInfo.InvariantCulture, "Opcode 0x{0:X2} requires .erab v1.1.", (byte)ins.Op)),
                    fIdx,
                    ip);
                return;
            }
            if (!isV12 && (byte)ins.Op > (byte)Opcode.PRINT_OBJ)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_UNKNOWN_OPCODE",
                    FormatInstrError(fIdx, ip, string.Format(CultureInfo.InvariantCulture, "Opcode 0x{0:X2} requires .erab v1.2.", (byte)ins.Op)),
                    fIdx,
                    ip);
                return;
            }
            if (!isV13 && (byte)ins.Op > (byte)Opcode.GETCAPTURE)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_UNKNOWN_OPCODE",
                    FormatInstrError(fIdx, ip, string.Format(CultureInfo.InvariantCulture, "Opcode 0x{0:X2} requires .erab v1.3.", (byte)ins.Op)),
                    fIdx,
                    ip);
                return;
            }
            if (!isV14 && (byte)ins.Op > (byte)Opcode.PRINT_F32)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_UNKNOWN_OPCODE",
                    FormatInstrError(fIdx, ip, string.Format(CultureInfo.InvariantCulture, "Opcode 0x{0:X2} requires .erab v1.4.", (byte)ins.Op)),
                    fIdx,
                    ip);
                return;
            }
            if (!isV17 && (byte)ins.Op > (byte)Opcode.PRINT_CHAR)
            {
                AddDiagnostic(
                    diagnostics,
                    seenKeys,
                    "ERAB_UNKNOWN_OPCODE",
                    FormatInstrError(fIdx, ip, string.Format(CultureInfo.InvariantCulture, "Opcode 0x{0:X2} requires .erab v1.7.", (byte)ins.Op)),
                    fIdx,
                    ip);
                return;
            }

            switch (ins.Op)
            {
                case Opcode.NOP:
                    if (ins.Aux != 0 || ins.A != 0 || ins.B != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "NOP must have zero Aux, A, B, and C operands."), fIdx, ip);
                    }
                    break;

                case Opcode.LOADK:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "LOADK must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADK destination register out of bounds."), fIdx, ip);
                    }
                    if (hasConstants)
                    {
                        if (ins.B >= constCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CONST_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADK constant index out of bounds."), fIdx, ip);
                        }
                        else if (module.Constants[ins.B].Tag != ConstTag.Number)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CONST_NOT_NUMBER", FormatInstrError(fIdx, ip, "LOADK constant is not a Number."), fIdx, ip);
                        }
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.Number;
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.LOADB:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "LOADB must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.B > 1)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_INVALID_OPERAND", FormatInstrError(fIdx, ip, "LOADB immediate B must be 0 or 1."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADB destination register out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.Bool;
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.LOADNULL:
                    if (ins.Aux != 0 || ins.B != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "LOADNULL must have zero Aux, B, and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADNULL destination register out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.ObjectRef;
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.LOADS:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "LOADS must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADS destination register out of bounds."), fIdx, ip);
                    }
                    if (hasConstants)
                    {
                        if (ins.B >= constCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CONST_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADS constant index out of bounds."), fIdx, ip);
                        }
                        else if (module.Constants[ins.B].Tag != ConstTag.Utf8String)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CONST_NOT_STRING", FormatInstrError(fIdx, ip, "LOADS constant is not a Utf8String."), fIdx, ip);
                        }
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.ObjectRef;
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.MOVE:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "MOVE must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "Register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && ins.B < regCount)
                    {
                        bool okMove = isV13
                            ? (regKinds[ins.B] != RegValueKind.Void)
                            : (isV11
                                ? (regKinds[ins.B] == RegValueKind.Number || regKinds[ins.B] == RegValueKind.Bool || regKinds[ins.B] == RegValueKind.ObjectRef)
                                : (regKinds[ins.B] == RegValueKind.Number));
                        if (!okMove)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "MOVE source register is uninitialized or incompatible."), fIdx, ip);
                        }
                        if (ins.A < regCount)
                        {
                            regKinds[ins.A] = okMove ? regKinds[ins.B] : RegValueKind.Void;
                            regTypeIds[ins.A] = (okMove && regKinds[ins.B] == RegValueKind.ObjectRef) ? regTypeIds[ins.B] : -1;
                        }
                    }
                    break;

                case Opcode.ADD:
                case Opcode.SUB:
                case Opcode.MUL:
                case Opcode.DIV:
                case Opcode.MOD:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "Arithmetic instruction must have zero Aux operand."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount || ins.C >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "Arithmetic register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if ((ins.B < regCount && regKinds[ins.B] != RegValueKind.Number) ||
                            (ins.C < regCount && regKinds[ins.C] != RegValueKind.Number))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "Arithmetic operand register is uninitialized or not a Number."), fIdx, ip);
                        }
                        if (ins.A < regCount) regKinds[ins.A] = RegValueKind.Number;
                    }
                    break;

                case Opcode.NEG:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "NEG must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "Register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if (ins.B < regCount && regKinds[ins.B] != RegValueKind.Number)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "NEG source register is uninitialized or not a Number."), fIdx, ip);
                        }
                        if (ins.A < regCount) regKinds[ins.A] = RegValueKind.Number;
                    }
                    break;

                case Opcode.NOT:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "NOT must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "NOT register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if (ins.B < regCount && regKinds[ins.B] != RegValueKind.Bool)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "NOT source register must be Bool."), fIdx, ip);
                        }
                        if (ins.A < regCount) regKinds[ins.A] = RegValueKind.Bool;
                    }
                    break;

                case Opcode.CMPEQ:
                case Opcode.CMPNE:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "Equality comparison must have zero Aux operand."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount || ins.C >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "Comparison register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if (ins.B < regCount && ins.C < regCount)
                        {
                            RegValueKind kb = regKinds[ins.B];
                            RegValueKind kc = regKinds[ins.C];
                            bool validKind = kb == RegValueKind.Number || kb == RegValueKind.Bool || (isV11 && kb == RegValueKind.ObjectRef);
                            if (!validKind || kb != kc)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "Equality comparison operands must be initialized and have identical kind."), fIdx, ip);
                            }
                        }
                        if (ins.A < regCount)
                        {
                            regKinds[ins.A] = RegValueKind.Bool;
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    break;

                case Opcode.CMPLT:
                case Opcode.CMPLE:
                case Opcode.CMPGT:
                case Opcode.CMPGE:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "Numeric comparison must have zero Aux operand."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount || ins.C >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "Comparison register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if ((ins.B < regCount && regKinds[ins.B] != RegValueKind.Number) ||
                            (ins.C < regCount && regKinds[ins.C] != RegValueKind.Number))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "Numeric comparison operands must be initialized Number registers."), fIdx, ip);
                        }
                        if (ins.A < regCount) regKinds[ins.A] = RegValueKind.Bool;
                    }
                    break;

                case Opcode.JMP:
                    hasFallthrough = false;
                    if (ins.Aux != 0 || ins.A != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "JMP must have zero Aux and A operands."), fIdx, ip);
                    }
                    uint jmpTarget = (uint)ins.B | ((uint)ins.C << 16);
                    if (jmpTarget >= (uint)funcLen)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_JUMP_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "JMP target exceeds function code slice."), fIdx, ip);
                    }
                    else
                    {
                        jumpTargetLocalIp = (int)jmpTarget;
                    }
                    break;

                case Opcode.JMP_IF_FALSE:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "JMP_IF_FALSE must have zero Aux operand."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "JMP_IF_FALSE condition register out of bounds."), fIdx, ip);
                    }
                    else if (!skipDefBeforeUse && regKinds[ins.A] != RegValueKind.Bool)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "JMP_IF_FALSE condition register must be Bool."), fIdx, ip);
                    }
                    uint jfTarget = (uint)ins.B | ((uint)ins.C << 16);
                    if (jfTarget >= (uint)funcLen)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_JUMP_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "JMP_IF_FALSE target exceeds function code slice."), fIdx, ip);
                    }
                    else
                    {
                        jumpTargetLocalIp = (int)jfTarget;
                    }
                    break;

                case Opcode.CALL:
                    if (ins.B >= funcCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_CALL_TARGET_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "CALL target function index out of bounds."), fIdx, ip);
                        break;
                    }
                    FunctionEntry callee = module.Functions[ins.B];
                    if (callee == null)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_CALL_TARGET_NULL", FormatInstrError(fIdx, ip, "CALL target function entry is null."), fIdx, ip);
                        break;
                    }
                    if (ins.Aux != callee.Arity)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_CALL_ARITY_MISMATCH", FormatInstrError(fIdx, ip, "CALL argument count does not match callee arity."), fIdx, ip);
                    }
                    if (callee.ReturnKind != ReturnKind.Void && IsValidReturnKind(callee.ReturnKind, isV11, isV13))
                    {
                        if (ins.A >= regCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "CALL return register out of bounds."), fIdx, ip);
                        }
                    }
                    else if (callee.ReturnKind == ReturnKind.Void && ins.A != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "CALL to Void function must have zero A operand."), fIdx, ip);
                    }

                    if (ins.Aux > 0)
                    {
                        if ((uint)ins.C + (uint)ins.Aux > (uint)regCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "CALL argument register range out of bounds."), fIdx, ip);
                        }
                        else if (!skipDefBeforeUse)
                        {
                            for (int k = 0; k < ins.Aux; k++)
                            {
                                RegValueKind expected = GetParamKind(callee, k);
                                if (regKinds[ins.C + k] != expected)
                                {
                                    AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "CALL argument register is uninitialized or incompatible with callee parameter."), fIdx, ip);
                                    break;
                                }
                            }
                        }
                    }
                    else if (ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "CALL with zero arguments must have zero C operand."), fIdx, ip);
                    }

                    if (!skipDefBeforeUse && callee.ReturnKind != ReturnKind.Void && ins.A < regCount)
                    {
                        regKinds[ins.A] = MapReturnToRegKind(callee.ReturnKind);
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.RET:
                    hasFallthrough = false;
                    if (ins.B != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "RET must have zero B and C operands."), fIdx, ip);
                    }
                    bool fnHasVal = fn.ReturnKind != ReturnKind.Void;
                    byte expectedAux = fnHasVal ? (byte)1 : (byte)0;
                    if (ins.Aux != expectedAux)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_RET_KIND_MISMATCH", FormatInstrError(fIdx, ip, "RET Aux does not match function ReturnKind."), fIdx, ip);
                    }
                    if (ins.Aux == 1)
                    {
                        if (ins.A >= regCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "RET value register out of bounds."), fIdx, ip);
                        }
                        else if (!skipDefBeforeUse)
                        {
                            RegValueKind expectedRet = MapReturnToRegKind(fn.ReturnKind);
                            if (regKinds[ins.A] != expectedRet)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "RET value register is uninitialized or does not match function return kind."), fIdx, ip);
                            }
                        }
                    }
                    else if (ins.Aux == 0 && ins.A != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "Void RET must have zero A operand."), fIdx, ip);
                    }
                    break;

                case Opcode.PRINT:
                case Opcode.PRINT_BOOL:
                case Opcode.PRINT_STR:
                case Opcode.PRINT_OBJ:
                    if (ins.Aux != 0 || ins.B != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "PRINT must have zero Aux, B, and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "PRINT register index out of bounds."), fIdx, ip);
                    }
                    else if (!skipDefBeforeUse)
                    {
                        RegValueKind required;
                        if (ins.Op == Opcode.PRINT_BOOL) required = RegValueKind.Bool;
                        else if (ins.Op == Opcode.PRINT_STR || ins.Op == Opcode.PRINT_OBJ) required = RegValueKind.ObjectRef;
                        else required = RegValueKind.Number;
                        if (regKinds[ins.A] != required)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "PRINT register is uninitialized or has wrong kind."), fIdx, ip);
                        }
                    }
                    break;

                case Opcode.STRCONCAT:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "STRCONCAT must have zero Aux operand."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount || ins.C >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "STRCONCAT register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if ((ins.B < regCount && regKinds[ins.B] != RegValueKind.ObjectRef) ||
                            (ins.C < regCount && regKinds[ins.C] != RegValueKind.ObjectRef))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "STRCONCAT operands must be ObjectRef registers."), fIdx, ip);
                        }
                        if (ins.A < regCount)
                        {
                            regKinds[ins.A] = RegValueKind.ObjectRef;
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    break;

                case Opcode.STRLEN:
                case Opcode.LISTLEN:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, ins.Op + " must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, ins.Op + " register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if (ins.B < regCount && regKinds[ins.B] != RegValueKind.ObjectRef)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, ins.Op + " source register must be ObjectRef."), fIdx, ip);
                        }
                        if (ins.A < regCount)
                        {
                            regKinds[ins.A] = RegValueKind.Number;
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    break;

                case Opcode.STRBYTE:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "STRBYTE must have zero Aux operand."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount || ins.C >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "STRBYTE register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if ((ins.B < regCount && regKinds[ins.B] != RegValueKind.ObjectRef) ||
                            (ins.C < regCount && regKinds[ins.C] != RegValueKind.Number))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "STRBYTE expects (ObjectRef, Number) operands."), fIdx, ip);
                        }
                        if (ins.A < regCount)
                        {
                            regKinds[ins.A] = RegValueKind.Number;
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    break;

                case Opcode.STRSLICE:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "STRSLICE must have zero Aux operand."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount || (uint)ins.C + 1u >= (uint)regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "STRSLICE register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if ((ins.B < regCount && regKinds[ins.B] != RegValueKind.ObjectRef) ||
                            ((uint)ins.C + 1u < (uint)regCount && (regKinds[ins.C] != RegValueKind.Number || regKinds[ins.C + 1] != RegValueKind.Number)))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "STRSLICE expects (ObjectRef, Number, Number) operands."), fIdx, ip);
                        }
                        if (ins.A < regCount)
                        {
                            regKinds[ins.A] = RegValueKind.ObjectRef;
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    break;

                case Opcode.NEWLIST:
                    if (ins.B != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "NEWLIST must have zero B and C operands."), fIdx, ip);
                    }
                    RegValueKind newListKind;
                    if (!TryMapErabValueKind(ins.Aux, isV13, out newListKind))
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_INVALID_OPERAND", FormatInstrError(fIdx, ip, "NEWLIST Aux element kind is invalid."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "NEWLIST destination register out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.ObjectRef;
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.LISTADD:
                    if (ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "LISTADD must have zero C operand."), fIdx, ip);
                    }
                    RegValueKind addElemKind;
                    bool validAddKind = TryMapErabValueKind(ins.Aux, isV13, out addElemKind);
                    if (!validAddKind)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_INVALID_OPERAND", FormatInstrError(fIdx, ip, "LISTADD Aux element kind is invalid."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LISTADD register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && validAddKind)
                    {
                        if ((ins.A < regCount && regKinds[ins.A] != RegValueKind.ObjectRef) ||
                            (ins.B < regCount && regKinds[ins.B] != addElemKind))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "LISTADD operands do not match list or element kind."), fIdx, ip);
                        }
                    }
                    break;

                case Opcode.LISTGET:
                    RegValueKind getElemKind;
                    bool validGetKind = TryMapErabValueKind(ins.Aux, isV13, out getElemKind);
                    if (!validGetKind)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_INVALID_OPERAND", FormatInstrError(fIdx, ip, "LISTGET Aux element kind is invalid."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount || ins.C >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LISTGET register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if ((ins.B < regCount && regKinds[ins.B] != RegValueKind.ObjectRef) ||
                            (ins.C < regCount && regKinds[ins.C] != RegValueKind.Number))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "LISTGET expects (ObjectRef, Number) operands."), fIdx, ip);
                        }
                        if (ins.A < regCount)
                        {
                            regKinds[ins.A] = validGetKind ? getElemKind : RegValueKind.Void;
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    break;

                case Opcode.LISTSET:
                    RegValueKind setElemKind;
                    bool validSetKind = TryMapErabValueKind(ins.Aux, isV13, out setElemKind);
                    if (!validSetKind)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_INVALID_OPERAND", FormatInstrError(fIdx, ip, "LISTSET Aux element kind is invalid."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount || ins.C >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LISTSET register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && validSetKind)
                    {
                        if ((ins.A < regCount && regKinds[ins.A] != RegValueKind.ObjectRef) ||
                            (ins.B < regCount && regKinds[ins.B] != RegValueKind.Number) ||
                            (ins.C < regCount && regKinds[ins.C] != setElemKind))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "LISTSET operands do not match expected kinds."), fIdx, ip);
                        }
                    }
                    break;

                case Opcode.NEWOBJ:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "NEWOBJ must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "NEWOBJ destination register out of bounds."), fIdx, ip);
                    }
                    if (hasTypes && ins.B >= typeCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "NEWOBJ type index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.ObjectRef;
                        regTypeIds[ins.A] = (hasTypes && ins.B < typeCount) ? (int)ins.B : -1;
                    }
                    break;

                case Opcode.GETFIELD:
                    RegValueKind getFieldKind;
                    bool validGetFieldKind = TryMapErabValueKind(ins.Aux, isV13, out getFieldKind);
                    if (!validGetFieldKind)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_INVALID_OPERAND", FormatInstrError(fIdx, ip, "GETFIELD Aux field kind is invalid."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.B >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "GETFIELD register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if (ins.B < regCount && regKinds[ins.B] != RegValueKind.ObjectRef)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "GETFIELD object register must be ObjectRef."), fIdx, ip);
                        }
                        else if (validGetFieldKind && hasTypes)
                        {
                            int objType = (ins.B < regCount) ? regTypeIds[ins.B] : -1;
                            ValidateFieldDescriptor(module, fIdx, ip, objType, ins.C, (ErabValueKind)ins.Aux, diagnostics, seenKeys);
                        }
                        if (ins.A < regCount)
                        {
                            regKinds[ins.A] = validGetFieldKind ? getFieldKind : RegValueKind.Void;
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    else if (validGetFieldKind && hasTypes)
                    {
                        ValidateFieldDescriptor(module, fIdx, ip, -1, ins.C, (ErabValueKind)ins.Aux, diagnostics, seenKeys);
                    }
                    break;

                case Opcode.SETFIELD:
                    RegValueKind setFieldKind;
                    bool validSetFieldKind = TryMapErabValueKind(ins.Aux, isV13, out setFieldKind);
                    if (!validSetFieldKind)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_INVALID_OPERAND", FormatInstrError(fIdx, ip, "SETFIELD Aux field kind is invalid."), fIdx, ip);
                    }
                    if (ins.A >= regCount || ins.C >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "SETFIELD register index out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse)
                    {
                        if (ins.A < regCount && regKinds[ins.A] != RegValueKind.ObjectRef)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "SETFIELD object register must be ObjectRef."), fIdx, ip);
                        }
                        else if (ins.C < regCount && validSetFieldKind && regKinds[ins.C] != setFieldKind)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "SETFIELD value register does not match field kind."), fIdx, ip);
                        }
                        else if (validSetFieldKind && hasTypes)
                        {
                            int objType = (ins.A < regCount) ? regTypeIds[ins.A] : -1;
                            ValidateFieldDescriptor(module, fIdx, ip, objType, ins.B, (ErabValueKind)ins.Aux, diagnostics, seenKeys);
                        }
                    }
                    else if (validSetFieldKind && hasTypes)
                    {
                        ValidateFieldDescriptor(module, fIdx, ip, -1, ins.B, (ErabValueKind)ins.Aux, diagnostics, seenKeys);
                    }
                    break;

                case Opcode.SYSCALL:
                    {
                        NativeSyscallDesc sysDesc;
                        if (!NativeSyscalls.TryGet(ins.B, out sysDesc))
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SYSCALL", FormatInstrError(fIdx, ip, "Unknown native syscall ID."), fIdx, ip);
                            break;
                        }
                        if (!isV13 && ins.B >= 32)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SYSCALL", FormatInstrError(fIdx, ip, "Native syscall ID requires .erab v1.3."), fIdx, ip);
                            break;
                        }
                        if (!isV14 && ins.B >= NativeSyscalls.StrFromChar)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SYSCALL", FormatInstrError(fIdx, ip, "Native syscall ID requires .erab v1.4."), fIdx, ip);
                            break;
                        }
                        bool isV15 = isV14 && module.MinorVersion >= ErabModule.V15MinorVersion;
                        if (!isV15 && ins.B >= NativeSyscalls.NebulaOpen)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SYSCALL", FormatInstrError(fIdx, ip, "Native syscall ID requires .erab v1.5."), fIdx, ip);
                            break;
                        }
                        if (ins.Aux != sysDesc.ParamKinds.Length)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CALL_ARITY_MISMATCH", FormatInstrError(fIdx, ip, "SYSCALL argument count does not match native signature."), fIdx, ip);
                        }
                        if (sysDesc.ReturnKind != ReturnKind.Void)
                        {
                            if (ins.A >= regCount)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "SYSCALL destination register out of bounds."), fIdx, ip);
                            }
                        }
                        else if (ins.A != 0)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "Void SYSCALL must have zero A operand."), fIdx, ip);
                        }
                        if (ins.Aux > 0)
                        {
                            if ((uint)ins.C + (uint)ins.Aux > (uint)regCount)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "SYSCALL argument register range out of bounds."), fIdx, ip);
                            }
                            else if (!skipDefBeforeUse)
                            {
                                for (int k = 0; k < sysDesc.ParamKinds.Length; k++)
                                {
                                    if ((uint)ins.C + (uint)k >= (uint)regCount)
                                    {
                                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "SYSCALL argument register range out of bounds."), fIdx, ip);
                                        break;
                                    }
                                    RegValueKind expectedKind;
                                    TryMapErabValueKind((byte)sysDesc.ParamKinds[k], isV13, out expectedKind);
                                    if (regKinds[ins.C + k] != expectedKind)
                                    {
                                        AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "SYSCALL argument register is uninitialized or incompatible."), fIdx, ip);
                                        break;
                                    }
                                }
                            }
                        }
                        else if (ins.C != 0)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "Zero-arg SYSCALL must have zero C operand."), fIdx, ip);
                        }
                        if (!skipDefBeforeUse && sysDesc.ReturnKind != ReturnKind.Void && ins.A < regCount)
                        {
                            regKinds[ins.A] = MapReturnToRegKind(sysDesc.ReturnKind);
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    break;

                case Opcode.MKCLOSURE:
                    {
                        if (ins.B >= funcCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CALL_TARGET_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "MKCLOSURE target function index out of bounds."), fIdx, ip);
                        }
                        else
                        {
                            FunctionEntry targetFn = module.Functions[ins.B];
                            if (targetFn == null || targetFn.Arity < 1 || GetParamKind(targetFn, 0) != RegValueKind.ObjectRef)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_CLOSURE_TARGET", FormatInstrError(fIdx, ip, "MKCLOSURE target function must accept closure environment in param 0."), fIdx, ip);
                            }
                        }
                        if (ins.A >= regCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "MKCLOSURE destination register out of bounds."), fIdx, ip);
                        }
                        if (ins.Aux > 0)
                        {
                            if ((uint)ins.C + (uint)ins.Aux > (uint)regCount)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "MKCLOSURE capture register range out of bounds."), fIdx, ip);
                            }
                            else if (!skipDefBeforeUse)
                            {
                                for (int k = 0; k < ins.Aux; k++)
                                {
                                    if (regKinds[ins.C + k] == RegValueKind.Void)
                                    {
                                        AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "MKCLOSURE capture register is uninitialized."), fIdx, ip);
                                        break;
                                    }
                                }
                            }
                        }
                        else if (ins.C != 0)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "Zero-capture MKCLOSURE must have zero C operand."), fIdx, ip);
                        }
                        if (!skipDefBeforeUse && ins.A < regCount)
                        {
                            regKinds[ins.A] = RegValueKind.ObjectRef;
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    break;

                case Opcode.CALL_INDIRECT:
                    {
                        if (!hasSignatures || ins.Aux >= sigCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SIGNATURE", FormatInstrError(fIdx, ip, "CALL_INDIRECT signature index out of bounds."), fIdx, ip);
                            break;
                        }
                        ErabFuncSig sig = module.Signatures[ins.Aux];
                        if (sig == null || sig.ParamKinds == null)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_SIGNATURE", FormatInstrError(fIdx, ip, "CALL_INDIRECT signature is null."), fIdx, ip);
                            break;
                        }
                        if (ins.B >= regCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "CALL_INDIRECT closure register out of bounds."), fIdx, ip);
                        }
                        else if (!skipDefBeforeUse && regKinds[ins.B] != RegValueKind.ObjectRef)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "CALL_INDIRECT target register must be ObjectRef."), fIdx, ip);
                        }
                        if (sig.ReturnKind != ReturnKind.Void)
                        {
                            if (ins.A >= regCount)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "CALL_INDIRECT return register out of bounds."), fIdx, ip);
                            }
                        }
                        else if (ins.A != 0)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "Void CALL_INDIRECT must have zero A operand."), fIdx, ip);
                        }
                        if (sig.ParamKinds.Length > 0)
                        {
                            if ((uint)ins.C + (uint)sig.ParamKinds.Length > (uint)regCount)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "CALL_INDIRECT argument register range out of bounds."), fIdx, ip);
                            }
                            else if (!skipDefBeforeUse)
                            {
                                for (int k = 0; k < sig.ParamKinds.Length; k++)
                                {
                                    RegValueKind expectedKind;
                                    TryMapErabValueKind((byte)sig.ParamKinds[k], isV13, out expectedKind);
                                    if (regKinds[ins.C + k] != expectedKind)
                                    {
                                        AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "CALL_INDIRECT argument register is uninitialized or incompatible."), fIdx, ip);
                                        break;
                                    }
                                }
                            }
                        }
                        else if (ins.C != 0)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "Zero-arg CALL_INDIRECT must have zero C operand."), fIdx, ip);
                        }
                        if (!skipDefBeforeUse && sig.ReturnKind != ReturnKind.Void && ins.A < regCount)
                        {
                            regKinds[ins.A] = MapReturnToRegKind(sig.ReturnKind);
                            regTypeIds[ins.A] = -1;
                        }
                    }
                    break;

                case Opcode.GETCAPTURE:
                    {
                        RegValueKind capKind;
                        bool validCapKind = TryMapErabValueKind(ins.Aux, isV13, out capKind);
                        if (!validCapKind)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_INVALID_OPERAND", FormatInstrError(fIdx, ip, "GETCAPTURE Aux kind is invalid."), fIdx, ip);
                        }
                        if (ins.A >= regCount || ins.B >= regCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "GETCAPTURE register index out of bounds."), fIdx, ip);
                        }
                        if (!skipDefBeforeUse)
                        {
                            if (ins.B < regCount && regKinds[ins.B] != RegValueKind.ObjectRef)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "GETCAPTURE closure register must be ObjectRef."), fIdx, ip);
                            }
                            if (ins.A < regCount)
                            {
                                regKinds[ins.A] = validCapKind ? capKind : RegValueKind.Void;
                                regTypeIds[ins.A] = -1;
                            }
                        }
                    }
                    break;

                case Opcode.LOADI32:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "LOADI32 must have zero Aux operand."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADI32 destination register out of bounds."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.Int32;
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.LOADI64:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "LOADI64 must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADI64 destination register out of bounds."), fIdx, ip);
                    }
                    if (hasConstants)
                    {
                        if (ins.B >= constCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CONST_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADI64 constant index out of bounds."), fIdx, ip);
                        }
                        else if (module.Constants[ins.B].Tag != ConstTag.Int64)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CONST_NOT_INT64", FormatInstrError(fIdx, ip, "LOADI64 constant is not an Int64."), fIdx, ip);
                        }
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.Int64;
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.LOADF32:
                    if (ins.Aux != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "LOADF32 must have zero Aux and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADF32 destination register out of bounds."), fIdx, ip);
                    }
                    if (hasConstants)
                    {
                        if (ins.B >= constCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CONST_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "LOADF32 constant index out of bounds."), fIdx, ip);
                        }
                        else if (module.Constants[ins.B].Tag != ConstTag.Float32)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_CONST_NOT_FLOAT32", FormatInstrError(fIdx, ip, "LOADF32 constant is not a Float32."), fIdx, ip);
                        }
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.Float32;
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.ADDI:
                case Opcode.SUBI:
                case Opcode.MULI:
                case Opcode.DIVI:
                case Opcode.MODI:
                    ValidateTypedBinaryOp(fIdx, ip, ins, regCount, regKinds, regTypeIds, skipDefBeforeUse, RegValueKind.Int32, RegValueKind.Int32, diagnostics, seenKeys);
                    break;

                case Opcode.NEGI:
                    ValidateTypedUnaryOp(fIdx, ip, ins, regCount, regKinds, regTypeIds, skipDefBeforeUse, RegValueKind.Int32, RegValueKind.Int32, diagnostics, seenKeys);
                    break;

                case Opcode.ADDL:
                case Opcode.SUBL:
                case Opcode.MULL:
                case Opcode.DIVL:
                case Opcode.MODL:
                    ValidateTypedBinaryOp(fIdx, ip, ins, regCount, regKinds, regTypeIds, skipDefBeforeUse, RegValueKind.Int64, RegValueKind.Int64, diagnostics, seenKeys);
                    break;

                case Opcode.NEGL:
                    ValidateTypedUnaryOp(fIdx, ip, ins, regCount, regKinds, regTypeIds, skipDefBeforeUse, RegValueKind.Int64, RegValueKind.Int64, diagnostics, seenKeys);
                    break;

                case Opcode.ADDF:
                case Opcode.SUBF:
                case Opcode.MULF:
                case Opcode.DIVF:
                case Opcode.MODF:
                    ValidateTypedBinaryOp(fIdx, ip, ins, regCount, regKinds, regTypeIds, skipDefBeforeUse, RegValueKind.Float32, RegValueKind.Float32, diagnostics, seenKeys);
                    break;

                case Opcode.NEGF:
                    ValidateTypedUnaryOp(fIdx, ip, ins, regCount, regKinds, regTypeIds, skipDefBeforeUse, RegValueKind.Float32, RegValueKind.Float32, diagnostics, seenKeys);
                    break;

                case Opcode.CMPEQ_I:
                case Opcode.CMPNE_I:
                case Opcode.CMPLT_I:
                case Opcode.CMPLE_I:
                case Opcode.CMPGT_I:
                case Opcode.CMPGE_I:
                    ValidateTypedBinaryOp(fIdx, ip, ins, regCount, regKinds, regTypeIds, skipDefBeforeUse, RegValueKind.Int32, RegValueKind.Bool, diagnostics, seenKeys);
                    break;

                case Opcode.CMPEQ_L:
                case Opcode.CMPNE_L:
                case Opcode.CMPLT_L:
                case Opcode.CMPLE_L:
                case Opcode.CMPGT_L:
                case Opcode.CMPGE_L:
                    ValidateTypedBinaryOp(fIdx, ip, ins, regCount, regKinds, regTypeIds, skipDefBeforeUse, RegValueKind.Int64, RegValueKind.Bool, diagnostics, seenKeys);
                    break;

                case Opcode.CMPEQ_F:
                case Opcode.CMPNE_F:
                case Opcode.CMPLT_F:
                case Opcode.CMPLE_F:
                case Opcode.CMPGT_F:
                case Opcode.CMPGE_F:
                    ValidateTypedBinaryOp(fIdx, ip, ins, regCount, regKinds, regTypeIds, skipDefBeforeUse, RegValueKind.Float32, RegValueKind.Bool, diagnostics, seenKeys);
                    break;

                case Opcode.CONV:
                    {
                        if (ins.C != 0)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "CONV must have zero C operand."), fIdx, ip);
                        }
                        if (ins.A >= regCount || ins.B >= regCount)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "CONV register index out of bounds."), fIdx, ip);
                        }
                        RegValueKind srcKind;
                        RegValueKind dstKind;
                        bool validConv = TryGetConvKinds(ins.Aux, isV14, out srcKind, out dstKind);
                        if (!validConv)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_INVALID_OPERAND", FormatInstrError(fIdx, ip, "CONV Aux conversion kind is invalid."), fIdx, ip);
                        }
                        if (!skipDefBeforeUse)
                        {
                            if (validConv && ins.B < regCount && regKinds[ins.B] != srcKind)
                            {
                                AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "CONV source register kind does not match conversion."), fIdx, ip);
                            }
                            if (ins.A < regCount)
                            {
                                regKinds[ins.A] = validConv ? dstKind : RegValueKind.Void;
                                regTypeIds[ins.A] = -1;
                            }
                        }
                    }
                    break;

                case Opcode.PRINT_I32:
                case Opcode.PRINT_I64:
                case Opcode.PRINT_F32:
                case Opcode.PRINT_CHAR:
                    if (ins.Aux != 0 || ins.B != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, ins.Op + " must have zero Aux, B, and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, ins.Op + " register index out of bounds."), fIdx, ip);
                    }
                    else if (!skipDefBeforeUse)
                    {
                        RegValueKind required = (ins.Op == Opcode.PRINT_I32 || ins.Op == Opcode.PRINT_CHAR)
                            ? RegValueKind.Int32
                            : (ins.Op == Opcode.PRINT_I64 ? RegValueKind.Int64 : RegValueKind.Float32);
                        if (regKinds[ins.A] != required)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, ins.Op + " register is uninitialized or has wrong kind."), fIdx, ip);
                        }
                    }
                    break;

                case Opcode.THROW:
                    hasFallthrough = false;
                    if (ins.Aux != 0 || ins.B != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "THROW must have zero Aux, B, and C operands."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "THROW register index out of bounds."), fIdx, ip);
                    }
                    else if (!skipDefBeforeUse)
                    {
                        if (regKinds[ins.A] == RegValueKind.Void)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "THROW register is uninitialized."), fIdx, ip);
                        }
                        else if (regKinds[ins.A] != RegValueKind.ObjectRef)
                        {
                            AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "THROW register must hold an ObjectRef."), fIdx, ip);
                        }
                    }
                    break;

                case Opcode.ISTYPE:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "ISTYPE must have zero Aux operand."), fIdx, ip);
                    }
                    if (!hasTypes || ins.C >= typeCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_TYPE", FormatInstrError(fIdx, ip, "ISTYPE type index out of bounds."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "ISTYPE destination register out of bounds."), fIdx, ip);
                    }
                    if (ins.B >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "ISTYPE source register out of bounds."), fIdx, ip);
                    }
                    else if (!skipDefBeforeUse && regKinds[ins.B] != RegValueKind.ObjectRef)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "ISTYPE source register must hold an initialized ObjectRef."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.Bool;
                        regTypeIds[ins.A] = -1;
                    }
                    break;

                case Opcode.CASTTYPE:
                    if (ins.Aux != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "CASTTYPE must have zero Aux operand."), fIdx, ip);
                    }
                    if (!hasTypes || ins.C >= typeCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_BAD_TYPE", FormatInstrError(fIdx, ip, "CASTTYPE type index out of bounds."), fIdx, ip);
                    }
                    if (ins.A >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "CASTTYPE destination register out of bounds."), fIdx, ip);
                    }
                    if (ins.B >= regCount)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "CASTTYPE source register out of bounds."), fIdx, ip);
                    }
                    else if (!skipDefBeforeUse && regKinds[ins.B] != RegValueKind.ObjectRef)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_UNINITIALIZED_REG", FormatInstrError(fIdx, ip, "CASTTYPE source register must hold an initialized ObjectRef."), fIdx, ip);
                    }
                    if (!skipDefBeforeUse && ins.A < regCount)
                    {
                        regKinds[ins.A] = RegValueKind.ObjectRef;
                        regTypeIds[ins.A] = (hasTypes && ins.C < typeCount) ? (int)ins.C : -1;
                    }
                    break;

                case Opcode.HALT:
                    hasFallthrough = false;
                    if (ins.Aux != 0 || ins.A != 0 || ins.B != 0 || ins.C != 0)
                    {
                        AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, "HALT must have zero Aux, A, B, and C operands."), fIdx, ip);
                    }
                    break;

                default:
                    AddDiagnostic(
                        diagnostics,
                        seenKeys,
                        "ERAB_UNKNOWN_OPCODE",
                        FormatInstrError(fIdx, ip, string.Format(CultureInfo.InvariantCulture, "Unknown opcode 0x{0:X2}.", (byte)ins.Op)),
                        fIdx,
                        ip);
                    break;
            }
        }

        private static void ValidateTypedBinaryOp(
            int fIdx,
            int ip,
            Instruction ins,
            ushort regCount,
            RegValueKind[] regKinds,
            int[] regTypeIds,
            bool skipDefBeforeUse,
            RegValueKind operandKind,
            RegValueKind resultKind,
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys)
        {
            if (ins.Aux != 0)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, ins.Op + " must have zero Aux operand."), fIdx, ip);
            }
            if (ins.A >= regCount || ins.B >= regCount || ins.C >= regCount)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, ins.Op + " register index out of bounds."), fIdx, ip);
            }
            if (!skipDefBeforeUse)
            {
                if ((ins.B < regCount && regKinds[ins.B] != operandKind) ||
                    (ins.C < regCount && regKinds[ins.C] != operandKind))
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, ins.Op + " operands must be initialized " + operandKind + " registers."), fIdx, ip);
                }
                if (ins.A < regCount)
                {
                    regKinds[ins.A] = resultKind;
                    regTypeIds[ins.A] = -1;
                }
            }
        }

        private static void ValidateTypedUnaryOp(
            int fIdx,
            int ip,
            Instruction ins,
            ushort regCount,
            RegValueKind[] regKinds,
            int[] regTypeIds,
            bool skipDefBeforeUse,
            RegValueKind operandKind,
            RegValueKind resultKind,
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys)
        {
            if (ins.Aux != 0 || ins.C != 0)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_NONZERO_UNUSED_OPERAND", FormatInstrError(fIdx, ip, ins.Op + " must have zero Aux and C operands."), fIdx, ip);
            }
            if (ins.A >= regCount || ins.B >= regCount)
            {
                AddDiagnostic(diagnostics, seenKeys, "ERAB_REG_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, ins.Op + " register index out of bounds."), fIdx, ip);
            }
            if (!skipDefBeforeUse)
            {
                if (ins.B < regCount && regKinds[ins.B] != operandKind)
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, ins.Op + " source register must be " + operandKind + "."), fIdx, ip);
                }
                if (ins.A < regCount)
                {
                    regKinds[ins.A] = resultKind;
                    regTypeIds[ins.A] = -1;
                }
            }
        }

        private static bool TryGetConvKinds(byte aux, bool isV14, out RegValueKind srcKind, out RegValueKind dstKind)
        {
            switch ((ConvKind)aux)
            {
                case ConvKind.I2L: srcKind = RegValueKind.Int32; dstKind = RegValueKind.Int64; return true;
                case ConvKind.I2F: srcKind = RegValueKind.Int32; dstKind = RegValueKind.Float32; return true;
                case ConvKind.I2D: srcKind = RegValueKind.Int32; dstKind = RegValueKind.Number; return true;
                case ConvKind.L2I: srcKind = RegValueKind.Int64; dstKind = RegValueKind.Int32; return true;
                case ConvKind.L2F: srcKind = RegValueKind.Int64; dstKind = RegValueKind.Float32; return true;
                case ConvKind.L2D: srcKind = RegValueKind.Int64; dstKind = RegValueKind.Number; return true;
                case ConvKind.F2I: srcKind = RegValueKind.Float32; dstKind = RegValueKind.Int32; return true;
                case ConvKind.F2L: srcKind = RegValueKind.Float32; dstKind = RegValueKind.Int64; return true;
                case ConvKind.F2D: srcKind = RegValueKind.Float32; dstKind = RegValueKind.Number; return true;
                case ConvKind.D2I: srcKind = RegValueKind.Number; dstKind = RegValueKind.Int32; return true;
                case ConvKind.D2L: srcKind = RegValueKind.Number; dstKind = RegValueKind.Int64; return true;
                case ConvKind.D2F: srcKind = RegValueKind.Number; dstKind = RegValueKind.Float32; return true;
                case ConvKind.I2B:
                case ConvKind.I2S:
                case ConvKind.I2C:
                    if (isV14)
                    {
                        srcKind = RegValueKind.Int32;
                        dstKind = RegValueKind.Int32;
                        return true;
                    }
                    srcKind = RegValueKind.Void;
                    dstKind = RegValueKind.Void;
                    return false;
                default: srcKind = RegValueKind.Void; dstKind = RegValueKind.Void; return false;
            }
        }

        private static bool IsValidReturnKind(ReturnKind rk, bool isV11, bool isV13)
        {
            if (rk == ReturnKind.Void || rk == ReturnKind.Number)
            {
                return true;
            }
            if (isV11 && (rk == ReturnKind.Bool || rk == ReturnKind.ObjectRef))
            {
                return true;
            }
            if (isV13 && (rk == ReturnKind.Int32 || rk == ReturnKind.Int64 || rk == ReturnKind.Float32))
            {
                return true;
            }
            return false;
        }

        private static bool IsValidValueKind(ErabValueKind vk, bool isV11, bool isV13)
        {
            if (vk == ErabValueKind.Number)
            {
                return true;
            }
            if (isV11 && (vk == ErabValueKind.Bool || vk == ErabValueKind.ObjectRef))
            {
                return true;
            }
            if (isV13 && (vk == ErabValueKind.Int32 || vk == ErabValueKind.Int64 || vk == ErabValueKind.Float32))
            {
                return true;
            }
            return false;
        }

        private static RegValueKind MapReturnToRegKind(ReturnKind rk)
        {
            switch (rk)
            {
                case ReturnKind.Bool: return RegValueKind.Bool;
                case ReturnKind.ObjectRef: return RegValueKind.ObjectRef;
                case ReturnKind.Int32: return RegValueKind.Int32;
                case ReturnKind.Int64: return RegValueKind.Int64;
                case ReturnKind.Float32: return RegValueKind.Float32;
                case ReturnKind.Void: return RegValueKind.Void;
                default: return RegValueKind.Number;
            }
        }

        private static bool TryMapErabValueKind(byte rawKind, bool isV13, out RegValueKind kind)
        {
            if (rawKind == (byte)ErabValueKind.Number)
            {
                kind = RegValueKind.Number;
                return true;
            }
            if (rawKind == (byte)ErabValueKind.Bool)
            {
                kind = RegValueKind.Bool;
                return true;
            }
            if (rawKind == (byte)ErabValueKind.ObjectRef)
            {
                kind = RegValueKind.ObjectRef;
                return true;
            }
            if (isV13)
            {
                if (rawKind == (byte)ErabValueKind.Int32)
                {
                    kind = RegValueKind.Int32;
                    return true;
                }
                if (rawKind == (byte)ErabValueKind.Int64)
                {
                    kind = RegValueKind.Int64;
                    return true;
                }
                if (rawKind == (byte)ErabValueKind.Float32)
                {
                    kind = RegValueKind.Float32;
                    return true;
                }
            }
            kind = RegValueKind.Void;
            return false;
        }

        private static void ValidateFieldDescriptor(
            ErabModule module,
            int fIdx,
            int ip,
            int knownTypeId,
            ushort fieldIdx,
            ErabValueKind expectedKind,
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys)
        {
            if (knownTypeId >= 0 && knownTypeId < module.Types.Count)
            {
                ErabTypeDesc td = module.Types[knownTypeId];
                if (td == null || td.Fields == null || fieldIdx >= td.Fields.Count)
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_FIELD_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "Field index out of bounds for type descriptor."), fIdx, ip);
                    return;
                }
                if (td.Fields[fieldIdx] == null || td.Fields[fieldIdx].Kind != expectedKind)
                {
                    AddDiagnostic(diagnostics, seenKeys, "ERAB_TYPE_MISMATCH", FormatInstrError(fIdx, ip, "Field kind does not match instruction Aux."), fIdx, ip);
                }
                return;
            }

            for (int t = 0; t < module.Types.Count; t++)
            {
                ErabTypeDesc td = module.Types[t];
                if (td != null && td.Fields != null && fieldIdx < td.Fields.Count && td.Fields[fieldIdx] != null && td.Fields[fieldIdx].Kind == expectedKind)
                {
                    return;
                }
            }

            AddDiagnostic(diagnostics, seenKeys, "ERAB_FIELD_OUT_OF_BOUNDS", FormatInstrError(fIdx, ip, "No loaded type defines matching field index and kind."), fIdx, ip);
        }

        private static RegValueKind GetParamKind(FunctionEntry fn, int paramIdx)
        {
            if (fn.ParamKinds == null || paramIdx >= fn.ParamKinds.Length)
            {
                return RegValueKind.Number;
            }
            switch (fn.ParamKinds[paramIdx])
            {
                case ErabValueKind.Bool: return RegValueKind.Bool;
                case ErabValueKind.ObjectRef: return RegValueKind.ObjectRef;
                case ErabValueKind.Int32: return RegValueKind.Int32;
                case ErabValueKind.Int64: return RegValueKind.Int64;
                case ErabValueKind.Float32: return RegValueKind.Float32;
                default: return RegValueKind.Number;
            }
        }

        private static void AddDiagnostic(
            List<ValidationDiagnostic> diagnostics,
            HashSet<string> seenKeys,
            string code,
            string message,
            int functionIndex,
            int instructionIp)
        {
            if (diagnostics.Count >= MaxDiagnostics) return;
            string key = code + ":" + functionIndex.ToString(CultureInfo.InvariantCulture) + ":" + instructionIp.ToString(CultureInfo.InvariantCulture);
            if (seenKeys.Add(key))
            {
                diagnostics.Add(new ValidationDiagnostic(code, message, functionIndex, instructionIp));
            }
        }

        private static string FormatInstrError(int funcIdx, int ip, string detail)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Invalid instruction in function {0} at ip {1}: {2}",
                funcIdx,
                ip,
                detail);
        }
    }
}
