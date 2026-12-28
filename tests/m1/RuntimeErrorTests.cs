using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Lexer;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class RuntimeErrorTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private sealed class TempWorkspace : IDisposable
        {
            public readonly string Root;

            public TempWorkspace()
            {
                Root = Path.Combine(
                    Path.GetTempPath(),
                    "era_runtime_err_tests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Root);
            }

            public string WriteFile(string relativePath, string content)
            {
                string full = Path.Combine(Root, relativePath);
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(full, content, Utf8NoBom);
                return full;
            }

            public string PathOf(string relativePath)
            {
                return Path.Combine(Root, relativePath);
            }

            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(Root))
                    {
                        Directory.Delete(Root, true);
                    }
                }
                catch
                {
                }
            }
        }

        private static string NormalizeLines(string text)
        {
            if (text == null) return string.Empty;
            return text.Replace("\r\n", "\n");
        }

        private static ErabModule CompileRoundTrip(string source, string filePath, bool optimize)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, filePath);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule compiled = BytecodeEmitter.Emit(resolved, optimize);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);
            return loaded;
        }

        private static VmRuntimeException CompileAndExpectRuntimeError(
            string source,
            string filePath,
            int maxCallDepth,
            long maxSteps)
        {
            ErabModule loaded = CompileRoundTrip(source, filePath, true);
            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw, maxCallDepth, maxSteps);
            string dir = null;
            try
            {
                if (!string.IsNullOrEmpty(filePath) && Path.IsPathRooted(filePath))
                {
                    dir = Path.GetDirectoryName(filePath);
                }
            }
            catch (ArgumentException)
            {
            }
            vm.SourceSearchDirectory = dir;
            return Assert.Throws<VmRuntimeException>(
                delegate() { vm.Execute(); },
                "Expected VmRuntimeException for " + filePath);
        }

        private static void AssertHasDiagnosticCode(ErabModule module, string expectedCode)
        {
            List<ValidationDiagnostic> diagnostics;
            bool ok = ErabValidator.TryValidate(module, out diagnostics);
            Assert.False(ok, "Expected validation failure with " + expectedCode);
            for (int i = 0; i < diagnostics.Count; i++)
            {
                if (diagnostics[i].Code == expectedCode)
                {
                    return;
                }
            }
            string first = diagnostics.Count > 0 ? diagnostics[0].ToString() : "<none>";
            Assert.Fail("Expected diagnostic code " + expectedCode + ", got: " + first);
        }

        [Test]
        public void V16_LineTable_RoundTrip_Optimization_And_MultiFileMapping()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string helperSrc =
                    "function divideSafe using int a and int b returns int {\n" +
                    "    int res = a / b;\n" +
                    "    return res;\n" +
                    "}\n";
                string helperPath = ws.WriteFile("helper.era", helperSrc);

                string mainSrc =
                    "use \"./helper.era\"\n" +
                    "function runCalc using int x returns int {\n" +
                    "    int z = 0;\n" +
                    "    return divideSafe(x, z);\n" +
                    "}\n" +
                    "function main {\n" +
                    "    print runCalc(42);\n" +
                    "}\n";
                string mainPath = ws.WriteFile("main.era", mainSrc);

                ErabModule loaded = CompileRoundTrip(mainSrc, mainPath, true);
                Assert.Equal(ErabModule.CurrentMajorVersion, loaded.MajorVersion, "v1.6 major version");
                Assert.Equal(ErabModule.V16MinorVersion, loaded.MinorVersion, "v1.6 minor version");
                Assert.True(loaded.SourceFiles.Count >= 2, "Multi-file v1.6 module tracks both source files");
                Assert.True(loaded.LineTables.Count >= 3, "Each function has a line table");

                StringWriter sw = new StringWriter();
                VirtualMachine vm = new VirtualMachine(loaded, sw);
                VmRuntimeException ex = Assert.Throws<VmRuntimeException>(
                    delegate() { vm.Execute(); },
                    "Expected multi-file divide by zero trap");

                Assert.True(ex.HasSourceLocation, "Multi-file trap has source location");
                Assert.Equal(Path.GetFullPath(helperPath), Path.GetFullPath(ex.SourceFile), "Failure points to helper.era");
                Assert.Equal(2, ex.SourceLine, "Failure points to line 2 in helper.era");
                Assert.Contains("int res = a / b;", ex.SourceLineText, "Reads exact source line from helper.era");
                Assert.Contains("at divideSafe (", ex.CallChain, "Call chain includes divideSafe");
                Assert.Contains("helper.era:2", ex.CallChain, "Call chain includes helper.era:2");
                Assert.Contains("at runCalc (", ex.CallChain, "Call chain includes runCalc");
                Assert.Contains("main.era:4", ex.CallChain, "Call chain includes main.era:4");
                Assert.Contains("at main (", ex.CallChain, "Call chain includes main");
                Assert.Contains("main.era:7", ex.CallChain, "Call chain includes main.era:7");
            }

            // Direct BytecodeOptimizer.OptimizeModule compaction preserves line table mappings
            ErabModule mod = new ErabModule();
            mod.MinorVersion = ErabModule.V16MinorVersion;
            uint fnSym = mod.InternSymbol("main");
            uint srcIdx = mod.AddSourceFile("compact.era", 10u);
            ushort k1 = mod.AddNumberConstant(1.0);
            mod.Functions.Add(new FunctionEntry(fnSym, 0, ReturnKind.Void, 1, 0, 5));
            mod.Instructions.Add(new Instruction(Opcode.NOP));             // old ip 0 (line 2) -> deleted
            mod.Instructions.Add(new Instruction(Opcode.LOADK, 0, k1));    // old ip 1 (line 3) -> new ip 0
            mod.Instructions.Add(new Instruction(Opcode.MOVE, 0, 0));      // old ip 2 (line 4) -> deleted
            mod.Instructions.Add(new Instruction(Opcode.PRINT, 0));        // old ip 3 (line 5) -> new ip 1
            mod.Instructions.Add(new Instruction(Opcode.RET));             // old ip 4 (line 6) -> new ip 2
            mod.EntryFuncIndex = 0;

            ErabFunctionLineTable lt = new ErabFunctionLineTable(0u);
            lt.Entries.Add(new ErabLineEntry(0u, srcIdx, 2u));
            lt.Entries.Add(new ErabLineEntry(1u, srcIdx, 3u));
            lt.Entries.Add(new ErabLineEntry(2u, srcIdx, 4u));
            lt.Entries.Add(new ErabLineEntry(3u, srcIdx, 5u));
            lt.Entries.Add(new ErabLineEntry(4u, srcIdx, 6u));
            mod.LineTables.Add(lt);

            BytecodeOptimizer.OptimizeModule(mod);
            ErabValidator.Validate(mod);
            Assert.Equal(3u, mod.Functions[0].CodeLength, "Compacted function length");

            string f0, f1, f2;
            int l0, l1, l2;
            Assert.True(mod.TryResolveSourceLine(0, 0, out f0, out l0), "Resolve compacted ip 0");
            Assert.True(mod.TryResolveSourceLine(0, 1, out f1, out l1), "Resolve compacted ip 1");
            Assert.True(mod.TryResolveSourceLine(0, 2, out f2, out l2), "Resolve compacted ip 2");
            Assert.Equal("compact.era", f0, "Compacted ip 0 file");
            Assert.Equal("compact.era", f1, "Compacted ip 1 file");
            Assert.Equal("compact.era", f2, "Compacted ip 2 file");
            Assert.Equal(3, l0, "Compacted ip 0 maps to line 3");
            Assert.Equal(5, l1, "Compacted ip 1 maps to line 5");
            Assert.Equal(6, l2, "Compacted ip 2 maps to line 6");
        }

        [Test]
        public void V16_Validator_And_Reader_RejectCorruptLineTables()
        {
            // 1. Version 1.8 rejected by both reader and validator
            ErabModule v18 = new ErabModule();
            v18.MinorVersion = 8;
            uint fnSym18 = v18.InternSymbol("main");
            v18.Functions.Add(new FunctionEntry(fnSym18, 0, ReturnKind.Void, 0, 0, 1));
            v18.Instructions.Add(new Instruction(Opcode.RET));
            v18.EntryFuncIndex = 0;
            AssertHasDiagnosticCode(v18, "ERAB_BAD_VERSION");
            byte[] v18Raw = ErabWriter.Serialize(v18);
            Assert.Throws<ErabLoadException>(
                delegate() { ErabReader.Deserialize(v18Raw); },
                "Reader rejects v1.8");

            // 2. Line table attached to v1.5 module rejected
            ErabModule v15WithLines = BuildMinimalV16Module();
            v15WithLines.MinorVersion = ErabModule.V15MinorVersion;
            AssertHasDiagnosticCode(v15WithLines, "ERAB_BAD_LINE_TABLE");

            // 3. Function index outside Functions table rejected
            ErabModule badFuncIdx = BuildMinimalV16Module();
            badFuncIdx.LineTables[0].FuncIndex = 99u;
            AssertHasDiagnosticCode(badFuncIdx, "ERAB_LINE_TABLE_FUNC_OUT_OF_BOUNDS");

            // 4. Duplicate line table for same function rejected
            ErabModule dupTable = BuildMinimalV16Module();
            ErabFunctionLineTable dup = new ErabFunctionLineTable(0u);
            dup.Entries.Add(new ErabLineEntry(0u, 0u, 1u));
            dupTable.LineTables.Add(dup);
            AssertHasDiagnosticCode(dupTable, "ERAB_DUPLICATE_LINE_TABLE");

            // 5. IpOffset outside function CodeLength rejected
            ErabModule badIp = BuildMinimalV16Module();
            badIp.LineTables[0].Entries.Add(new ErabLineEntry(2u, 0u, 2u)); // CodeLength is 2, valid offsets are 0..1
            AssertHasDiagnosticCode(badIp, "ERAB_LINE_IP_OUT_OF_BOUNDS");

            // 6. Non-increasing IpOffset rejected
            ErabModule unsortedIp = BuildMinimalV16Module();
            unsortedIp.LineTables[0].Entries.Add(new ErabLineEntry(1u, 0u, 2u));
            unsortedIp.LineTables[0].Entries.Add(new ErabLineEntry(1u, 0u, 3u));
            AssertHasDiagnosticCode(unsortedIp, "ERAB_LINE_TABLE_UNSORTED");

            // 7. SourceIndex outside SourceFiles rejected
            ErabModule badSrcIdx = BuildMinimalV16Module();
            badSrcIdx.LineTables[0].Entries[0].SourceIndex = 5u;
            AssertHasDiagnosticCode(badSrcIdx, "ERAB_LINE_SOURCE_OUT_OF_BOUNDS");

            // 8. Line == 0 rejected (outside source)
            ErabModule lineZero = BuildMinimalV16Module();
            lineZero.LineTables[0].Entries[0].Line = 0u;
            AssertHasDiagnosticCode(lineZero, "ERAB_LINE_OUT_OF_SOURCE");

            // 9. Line > source.LineCount rejected (outside source)
            ErabModule linePastEnd = BuildMinimalV16Module();
            linePastEnd.LineTables[0].Entries[0].Line = 6u; // LineCount is 5
            AssertHasDiagnosticCode(linePastEnd, "ERAB_LINE_OUT_OF_SOURCE");

            // 10. Invalid source path symbol / empty path / LineCount == 0 rejected
            ErabModule badSrcSym = BuildMinimalV16Module();
            badSrcSym.SourceFiles[0].PathSymIdx = 999u;
            AssertHasDiagnosticCode(badSrcSym, "ERAB_BAD_SOURCE_SYMBOL");

            ErabModule emptySrcPath = BuildMinimalV16Module();
            uint emptySym = emptySrcPath.InternSymbol(string.Empty);
            emptySrcPath.SourceFiles[0].PathSymIdx = emptySym;
            AssertHasDiagnosticCode(emptySrcPath, "ERAB_EMPTY_SOURCE_PATH");

            ErabModule zeroLineCount = BuildMinimalV16Module();
            zeroLineCount.SourceFiles[0].LineCount = 0u;
            AssertHasDiagnosticCode(zeroLineCount, "ERAB_BAD_SOURCE_LINE_COUNT");

            // 11. Truncated v1.6 payload and LoaderLimits enforcement in ErabReader
            ErabModule validV16 = BuildMinimalV16Module();
            ErabValidator.Validate(validV16);
            byte[] validBytes = ErabWriter.Serialize(validV16);
            byte[] truncated = new byte[validBytes.Length - 4];
            Array.Copy(validBytes, truncated, truncated.Length);
            Assert.Throws<ErabLoadException>(
                delegate() { ErabReader.Deserialize(truncated); },
                "Truncated v1.6 line table rejected");

            LoaderLimits tightSources = new LoaderLimits(
                LoaderLimits.DefaultMaxFileBytes,
                LoaderLimits.DefaultMaxSymbols,
                LoaderLimits.DefaultMaxSymbolBytes,
                LoaderLimits.DefaultMaxConstants,
                LoaderLimits.DefaultMaxFunctions,
                LoaderLimits.DefaultMaxInstructions,
                LoaderLimits.DefaultMaxRegistersPerFunction,
                0,
                LoaderLimits.DefaultMaxLineEntries);
            Assert.Throws<ErabLoadException>(
                delegate() { ErabReader.Deserialize(validBytes, tightSources); },
                "MaxSourceFiles limit enforced");

            LoaderLimits tightLines = new LoaderLimits(
                LoaderLimits.DefaultMaxFileBytes,
                LoaderLimits.DefaultMaxSymbols,
                LoaderLimits.DefaultMaxSymbolBytes,
                LoaderLimits.DefaultMaxConstants,
                LoaderLimits.DefaultMaxFunctions,
                LoaderLimits.DefaultMaxInstructions,
                LoaderLimits.DefaultMaxRegistersPerFunction,
                LoaderLimits.DefaultMaxSourceFiles,
                0);
            Assert.Throws<ErabLoadException>(
                delegate() { ErabReader.Deserialize(validBytes, tightLines); },
                "MaxLineEntries limit enforced");
        }

        private static ErabModule BuildMinimalV16Module()
        {
            ErabModule mod = new ErabModule();
            mod.MinorVersion = ErabModule.V16MinorVersion;
            uint fnSym = mod.InternSymbol("main");
            uint srcIdx = mod.AddSourceFile("sample.era", 5u);
            mod.Functions.Add(new FunctionEntry(fnSym, 0, ReturnKind.Void, 0, 0, 2));
            mod.Instructions.Add(new Instruction(Opcode.NOP));
            mod.Instructions.Add(new Instruction(Opcode.RET));
            mod.EntryFuncIndex = 0;

            ErabFunctionLineTable lt = new ErabFunctionLineTable(0u);
            lt.Entries.Add(new ErabLineEntry(0u, srcIdx, 1u));
            mod.LineTables.Add(lt);
            return mod;
        }

        [Test]
        public void ReadableError_IntegerParse_ShowsActualValueLocationAndHint()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string source = "function main {\n    String raw = \"abc\";\n    print Integer.parse(raw);\n}\n";
                string path = ws.WriteFile("csv_integer.era", source);
                VmRuntimeException ex = CompileAndExpectRuntimeError(source, path,
                    VirtualMachine.DefaultMaxCallDepth, VirtualMachine.DefaultMaxExecutionSteps);
                Assert.Equal(RuntimeErrorKind.IntegerParse, ex.ErrorKind, "Runtime integer parsing kind");
                Assert.Equal("era: runtime error in " + path + ":3\n" +
                    "     3 |     print Integer.parse(raw);\n" +
                    "Invalid integer string: 'abc'.\nCall stack:\n  at main (" + path + ":3)\n" +
                    "Hint: Check that the value contains only digits and an optional leading sign before converting it to an integer.",
                    NormalizeLines(ex.FormatForCli()), "Integer parse diagnostic with the bad CSV value");
            }
        }

        [Test]
        public void ReadableError_IndexOutOfRange_ListAndString_ShowsLocationValuesCallChainAndHint()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string listSrc =
                    "function fetchItem using List<String> names and int idx returns String {\n" +
                    "    return names.get(idx);\n" +
                    "}\n" +
                    "function outer using List<String> names returns String {\n" +
                    "    return fetchItem(names, 5);\n" +
                    "}\n" +
                    "function main {\n" +
                    "    List<String> names = [\"Ada\", \"Grace\", \"Linus\"];\n" +
                    "    print outer(names);\n" +
                    "}\n";
                string listPath = ws.WriteFile("list_oob.era", listSrc);

                VmRuntimeException ex = CompileAndExpectRuntimeError(
                    listSrc,
                    listPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);

                string cli = NormalizeLines(ex.FormatForCli());
                Assert.StartsWith("era: runtime error in " + listPath + ":2\n", cli, "Header has file and line");
                Assert.Contains("return names.get(idx);", cli, "Includes source line");
                Assert.Contains("List index out of bounds: index 5, list size 3.", cli, "Includes index and list size");
                Assert.Contains("Call stack:\n", cli, "Includes Call stack header");
                Assert.Contains("at fetchItem (" + listPath + ":2)", cli, "Call chain frame 0");
                Assert.Contains("at outer (" + listPath + ":5)", cli, "Call chain frame 1");
                Assert.Contains("at main (" + listPath + ":9)", cli, "Call chain frame 2");
                Assert.Contains("Hint:", cli, "Includes Hint");
                Assert.Contains("0..2", cli, "Hint shows valid index range");
                Assert.Equal(RuntimeErrorKind.IndexOutOfRange, ex.ErrorKind, "ErrorKind is IndexOutOfRange");

                // Empty list case
                string emptySrc =
                    "List<int> items = new List<int>();\n" +
                    "int i = 0;\n" +
                    "print items.get(i);\n";
                string emptyPath = ws.WriteFile("empty_list.era", emptySrc);
                VmRuntimeException emptyEx = CompileAndExpectRuntimeError(
                    emptySrc,
                    emptyPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                string emptyCli = NormalizeLines(emptyEx.FormatForCli());
                Assert.StartsWith("era: runtime error in " + emptyPath + ":3\n", emptyCli, "Empty list header");
                Assert.Contains("index 0, list size 0", emptyCli, "Empty list values");
                Assert.Contains("empty (size 0)", emptyCli, "Empty list hint");

                // Negative index via variable on list.set
                string negSrc =
                    "List<int> xs = [10, 20];\n" +
                    "int badIdx = -1;\n" +
                    "xs.set(badIdx, 99);\n";
                string negPath = ws.WriteFile("neg_list.era", negSrc);
                VmRuntimeException negEx = CompileAndExpectRuntimeError(
                    negSrc,
                    negPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                Assert.Contains("index -1, list size 2", negEx.FormatForCli(), "Negative index values");
                Assert.Contains("0..1", negEx.Hint, "Negative index hint");

                // String byteAt and slice out of bounds
                string strSrc =
                    "String word = \"abc\";\n" +
                    "int pos = 4;\n" +
                    "print word.byteAt(pos);\n";
                string strPath = ws.WriteFile("str_oob.era", strSrc);
                VmRuntimeException strEx = CompileAndExpectRuntimeError(
                    strSrc,
                    strPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                string strCli = NormalizeLines(strEx.FormatForCli());
                Assert.StartsWith("era: runtime error in " + strPath + ":3\n", strCli, "String byteAt header");
                Assert.Contains("index 4, string length 3", strCli, "String byteAt values");
                Assert.Contains("Hint:", strCli, "String byteAt hint");

                string sliceSrc =
                    "String word = \"abc\";\n" +
                    "print word.slice(2, 5);\n";
                string slicePath = ws.WriteFile("slice_oob.era", sliceSrc);
                VmRuntimeException sliceEx = CompileAndExpectRuntimeError(
                    sliceSrc,
                    slicePath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                string sliceCli = NormalizeLines(sliceEx.FormatForCli());
                Assert.Contains("start 2, length 5, string length 3", sliceCli, "String slice values");
                Assert.Contains("Hint:", sliceCli, "String slice hint");
            }
        }

        [Test]
        public void ReadableError_DivisionAndModuloByZero_ShowsLocationValuesCallChainAndHint()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string divSrc =
                    "function average using int total and int count returns int {\n" +
                    "    return total / count;\n" +
                    "}\n" +
                    "function main {\n" +
                    "    int items = 0;\n" +
                    "    print average(42, items);\n" +
                    "}\n";
                string divPath = ws.WriteFile("div_zero.era", divSrc);

                VmRuntimeException divEx = CompileAndExpectRuntimeError(
                    divSrc,
                    divPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                string divCli = NormalizeLines(divEx.FormatForCli());
                Assert.StartsWith("era: runtime error in " + divPath + ":2\n", divCli, "Div zero header");
                Assert.Contains("return total / count;", divCli, "Div zero source line");
                Assert.Contains("Division by zero (42 / 0).", divCli, "Div zero values");
                Assert.Contains("at average (" + divPath + ":2)", divCli, "Div zero call chain");
                Assert.Contains("at main (" + divPath + ":6)", divCli, "Div zero caller frame");
                Assert.Contains("Hint:", divCli, "Div zero hint");
                Assert.Contains("divisor is not 0", divCli, "Div zero hint text");
                Assert.Equal(RuntimeErrorKind.DivisionByZero, divEx.ErrorKind, "Div zero ErrorKind");

                string modSrc =
                    "int a = 17;\n" +
                    "int b = 0;\n" +
                    "print a % b;\n";
                string modPath = ws.WriteFile("mod_zero.era", modSrc);
                VmRuntimeException modEx = CompileAndExpectRuntimeError(
                    modSrc,
                    modPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                string modCli = NormalizeLines(modEx.FormatForCli());
                Assert.StartsWith("era: runtime error in " + modPath + ":3\n", modCli, "Mod zero header");
                Assert.Contains("Modulo by zero (17 % 0).", modCli, "Mod zero values");
                Assert.Contains("Hint:", modCli, "Mod zero hint");
                Assert.Contains("'%'", modCli, "Mod zero hint mentions %");

                string longDivSrc =
                    "long n = 99L;\n" +
                    "long d = 0L;\n" +
                    "print n / d;\n";
                string longDivPath = ws.WriteFile("long_div_zero.era", longDivSrc);
                VmRuntimeException longEx = CompileAndExpectRuntimeError(
                    longDivSrc,
                    longDivPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                Assert.Contains("Division by zero (99 / 0).", longEx.FormatForCli(), "Long div zero values");
                Assert.Contains("Hint:", longEx.FormatForCli(), "Long div zero hint");
            }
        }

        [Test]
        public void ReadableError_NullReference_ObjectStringListAndClosure_ShowsHint()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string objSrc =
                    "type User {\n" +
                    "    String name;\n" +
                    "}\n" +
                    "function showUser using User u returns void {\n" +
                    "    print u.name;\n" +
                    "}\n" +
                    "function main {\n" +
                    "    User guest = null;\n" +
                    "    showUser(guest);\n" +
                    "}\n";
                string objPath = ws.WriteFile("null_obj.era", objSrc);

                VmRuntimeException objEx = CompileAndExpectRuntimeError(
                    objSrc,
                    objPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                string objCli = NormalizeLines(objEx.FormatForCli());
                Assert.StartsWith("era: runtime error in " + objPath + ":5\n", objCli, "Null field header");
                Assert.Contains("print u.name;", objCli, "Null field source line");
                Assert.Contains("Null reference: cannot read field on a null object.", objCli, "Null field message");
                Assert.Contains("at showUser (" + objPath + ":5)", objCli, "Null field call stack");
                Assert.Contains("at main (" + objPath + ":9)", objCli, "Null field caller");
                Assert.Contains("Hint:", objCli, "Null field hint");
                Assert.Contains("null", objEx.Hint, "Null hint mentions null");
                Assert.Equal(RuntimeErrorKind.NullReference, objEx.ErrorKind, "Null ErrorKind");

                // Null list
                string listSrc =
                    "List<int> xs = null;\n" +
                    "print xs.get(0);\n";
                string listPath = ws.WriteFile("null_list.era", listSrc);
                VmRuntimeException listEx = CompileAndExpectRuntimeError(
                    listSrc,
                    listPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                Assert.Contains("cannot get item from a null list", listEx.FormatForCli(), "Null list message");
                Assert.Contains("Hint:", listEx.FormatForCli(), "Null list hint");

                // Null string
                string strSrc =
                    "String s = null;\n" +
                    "print s.length;\n";
                string strPath = ws.WriteFile("null_str.era", strSrc);
                VmRuntimeException strEx = CompileAndExpectRuntimeError(
                    strSrc,
                    strPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                Assert.Contains("cannot get length of a null string", strEx.FormatForCli(), "Null string message");
                Assert.Contains("Hint:", strEx.FormatForCli(), "Null string hint");

                // Null closure invoke
                string fnSrc =
                    "(int) -> int f = null;\n" +
                    "print f(1);\n";
                string fnPath = ws.WriteFile("null_fn.era", fnSrc);
                VmRuntimeException fnEx = CompileAndExpectRuntimeError(
                    fnSrc,
                    fnPath,
                    VirtualMachine.DefaultMaxCallDepth,
                    VirtualMachine.DefaultMaxExecutionSteps);
                Assert.Contains("cannot invoke a null function value", fnEx.FormatForCli(), "Null closure message");
                Assert.Contains("Hint:", fnEx.FormatForCli(), "Null closure hint");
            }
        }

        [Test]
        public void ReadableError_StackOverflow_CollapsesDeepCallChainAndShowsHint()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "function dive using int n returns int {\n" +
                    "    return dive(n + 1);\n" +
                    "}\n" +
                    "function main {\n" +
                    "    print dive(0);\n" +
                    "}\n";
                string path = ws.WriteFile("stack_overflow.era", src);

                VmRuntimeException ex = CompileAndExpectRuntimeError(
                    src,
                    path,
                    40,
                    VirtualMachine.DefaultMaxExecutionSteps);
                string cli = NormalizeLines(ex.FormatForCli());
                Assert.StartsWith("era: runtime error in " + path + ":2\n", cli, "Stack overflow header");
                Assert.Contains("return dive(n + 1);", cli, "Stack overflow source line");
                Assert.Contains("Call stack overflow while calling 'dive': call depth reached limit of 40.", cli, "Stack overflow message with callee and limit");
                Assert.Contains("more frames", cli, "Deep call stack collapsed");
                Assert.Contains("at main (" + path + ":5)", cli, "Entry frame retained after collapsing");
                Assert.Contains("Hint:", cli, "Stack overflow hint");
                Assert.Contains("recursion", ex.Hint, "Stack overflow hint mentions recursion");
                Assert.Equal(RuntimeErrorKind.StackOverflow, ex.ErrorKind, "Stack overflow ErrorKind");
            }
        }

        [Test]
        public void ReadableError_StepLimit_ShowsLoopLineLimitAndHint()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "function spin using int keep returns void {\n" +
                    "    loop while keep > 0 {\n" +
                    "    }\n" +
                    "}\n" +
                    "function main {\n" +
                    "    spin(1);\n" +
                    "}\n";
                string path = ws.WriteFile("step_limit.era", src);

                VmRuntimeException ex = CompileAndExpectRuntimeError(
                    src,
                    path,
                    VirtualMachine.DefaultMaxCallDepth,
                    500L);
                string cli = NormalizeLines(ex.FormatForCli());
                Assert.StartsWith("era: runtime error in " + path + ":2\n", cli, "Step limit header");
                Assert.Contains("loop while keep > 0 {", cli, "Step limit source line");
                Assert.Contains("Execution step limit exceeded: reached maximum of 500 steps.", cli, "Step limit message with value");
                Assert.Contains("at spin (" + path + ":2)", cli, "Step limit call stack");
                Assert.Contains("at main (" + path + ":6)", cli, "Step limit caller frame");
                Assert.Contains("Hint:", cli, "Step limit hint");
                Assert.Contains("--max-steps", ex.Hint, "Step limit hint mentions --max-steps");
                Assert.Equal(RuntimeErrorKind.StepLimit, ex.ErrorKind, "Step limit ErrorKind");
            }
        }

        [Test]
        public void ReadableError_MissingSourceFile_OmitsSourceSnippetCleanly()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                string src =
                    "List<int> nums = [10, 20];\n" +
                    "int i = 9;\n" +
                    "print nums.get(i);\n";
                string srcPath = ws.WriteFile("deleted_after_compile.era", src);
                ErabModule loaded = CompileRoundTrip(src, srcPath, true);

                File.Delete(srcPath);
                Assert.False(File.Exists(srcPath), "Source file deleted before running");

                StringWriter sw = new StringWriter();
                VirtualMachine vm = new VirtualMachine(loaded, sw);
                VmRuntimeException ex = Assert.Throws<VmRuntimeException>(
                    delegate() { vm.Execute(); },
                    "Expected runtime error with missing source file");

                Assert.True(ex.HasSourceLocation, "Still has file:line from line table");
                Assert.Equal(3, ex.SourceLine, "Exact line preserved");
                Assert.True(ex.SourceLineText == null, "SourceLineText is null when file unreadable");

                string cli = NormalizeLines(ex.FormatForCli());
                Assert.StartsWith("era: runtime error in " + srcPath + ":3\n", cli, "Header still printed");
                Assert.NotContains(" | ", cli, "No source snippet gutter when file cannot be read");
                Assert.Contains("List index out of bounds: index 9, list size 2.", cli, "Message with values preserved");
                Assert.Contains("Call stack:", cli, "Call stack preserved");
                Assert.Contains("Hint:", cli, "Hint preserved");
            }
        }

        [Test]
        public void BackwardCompatibility_V10ThroughV15_LoadRunAndKeepLegacyErrorFormat()
        {
            ushort[] oldVersions = new ushort[] { 0, 1, 2, 3, 4, 5 };
            for (int v = 0; v < oldVersions.Length; v++)
            {
                ushort minor = oldVersions[v];

                // 1. Happy path: serialize, deserialize, validate, execute
                ErabModule okMod = new ErabModule();
                okMod.MinorVersion = minor;
                uint okSym = okMod.InternSymbol("main");
                ushort kVal = okMod.AddNumberConstant(10 + minor);
                okMod.Functions.Add(new FunctionEntry(okSym, 0, ReturnKind.Void, 1, 0, 3));
                okMod.Instructions.Add(new Instruction(Opcode.LOADK, 0, kVal));
                okMod.Instructions.Add(new Instruction(Opcode.PRINT, 0));
                okMod.Instructions.Add(new Instruction(Opcode.RET));
                okMod.EntryFuncIndex = 0;

                byte[] okRaw = ErabWriter.Serialize(okMod);
                ErabModule okLoaded = ErabReader.Deserialize(okRaw);
                Assert.Equal(minor, okLoaded.MinorVersion, "Preserves minor version v1." + minor);
                ErabValidator.Validate(okLoaded);

                StringWriter okOut = new StringWriter();
                new VirtualMachine(okLoaded, okOut).Execute();
                Assert.Equal((10 + minor).ToString(CultureInfo.InvariantCulture) + "\n", NormalizeLines(okOut.ToString()), "v1." + minor + " stdout");

                // 2. Runtime error without line table prints exact legacy message
                ErabModule failMod = new ErabModule();
                failMod.MinorVersion = minor;
                uint failSym = failMod.InternSymbol("boom");
                if (minor < ErabModule.V13MinorVersion)
                {
                    ushort c10 = failMod.AddNumberConstant(10.0);
                    ushort c0 = failMod.AddNumberConstant(0.0);
                    failMod.Functions.Add(new FunctionEntry(failSym, 0, ReturnKind.Void, 3, 0, 4));
                    failMod.Instructions.Add(new Instruction(Opcode.LOADK, 0, c10));
                    failMod.Instructions.Add(new Instruction(Opcode.LOADK, 1, c0));
                    failMod.Instructions.Add(new Instruction(Opcode.DIV, 2, 0, 1));
                    failMod.Instructions.Add(new Instruction(Opcode.RET));
                }
                else
                {
                    failMod.Functions.Add(new FunctionEntry(failSym, 0, ReturnKind.Void, 3, 0, 4));
                    failMod.Instructions.Add(new Instruction(Opcode.LOADI32, 0, 0, 10, 0));
                    failMod.Instructions.Add(new Instruction(Opcode.LOADI32, 0, 1, 0, 0));
                    failMod.Instructions.Add(new Instruction(Opcode.DIVI, 0, 2, 0, 1));
                    failMod.Instructions.Add(new Instruction(Opcode.RET));
                }
                failMod.EntryFuncIndex = 0;

                byte[] failRaw = ErabWriter.Serialize(failMod);
                ErabModule failLoaded = ErabReader.Deserialize(failRaw);
                ErabValidator.Validate(failLoaded);

                VmRuntimeException ex = Assert.Throws<VmRuntimeException>(
                    delegate() { new VirtualMachine(failLoaded, new StringWriter()).Execute(); },
                    "v1." + minor + " div zero traps");

                Assert.False(ex.HasSourceLocation, "v1." + minor + " has no source location");
                Assert.Equal("Division by zero", ex.Message, "v1." + minor + " preserves old exception message");
                Assert.Equal("era: runtime error: Division by zero", ex.FormatForCli(), "v1." + minor + " prints exact old CLI message");
                Assert.NotContains("Call stack:", ex.FormatForCli(), "v1." + minor + " has no call stack block");
                Assert.NotContains("Hint:", ex.FormatForCli(), "v1." + minor + " has no hint block");
            }

            // 3. CLI check for real v1.0 and v1.5 .erab files executed via `era`
            using (TempWorkspace ws = new TempWorkspace())
            {
                ushort[] cliVersions = new ushort[] { 0, 5 };
                for (int i = 0; i < cliVersions.Length; i++)
                {
                    ushort minor = cliVersions[i];
                    ErabModule m = new ErabModule();
                    m.MinorVersion = minor;
                    uint s = m.InternSymbol("main");
                    if (minor == 0)
                    {
                        ushort c1 = m.AddNumberConstant(1.0);
                        ushort c0 = m.AddNumberConstant(0.0);
                        m.Functions.Add(new FunctionEntry(s, 0, ReturnKind.Void, 3, 0, 4));
                        m.Instructions.Add(new Instruction(Opcode.LOADK, 0, c1));
                        m.Instructions.Add(new Instruction(Opcode.LOADK, 1, c0));
                        m.Instructions.Add(new Instruction(Opcode.DIV, 2, 0, 1));
                        m.Instructions.Add(new Instruction(Opcode.RET));
                    }
                    else
                    {
                        m.Functions.Add(new FunctionEntry(s, 0, ReturnKind.Void, 3, 0, 4));
                        m.Instructions.Add(new Instruction(Opcode.LOADI32, 0, 0, 1, 0));
                        m.Instructions.Add(new Instruction(Opcode.LOADI32, 0, 1, 0, 0));
                        m.Instructions.Add(new Instruction(Opcode.DIVI, 0, 2, 0, 1));
                        m.Instructions.Add(new Instruction(Opcode.RET));
                    }
                    m.EntryFuncIndex = 0;

                    string erabPath = ws.PathOf("legacy_v1_" + minor + ".erab");
                    ErabWriter.Write(erabPath, m);

                    ToolResult run = TestToolRunner.RunTool("era", ws.Root, erabPath);
                    Assert.Equal(1, run.ExitCode, "Legacy v1." + minor + " CLI exit code");
                    Assert.Equal("era: runtime error: Division by zero", NormalizeLines(run.StdErr).Trim(), "Legacy v1." + minor + " CLI stderr matches old format");
                }
            }
        }

        [Test]
        public void ReadableError_CliEndToEnd_And_TryCatchCompatibility()
        {
            using (TempWorkspace ws = new TempWorkspace())
            {
                // 1. CLI `era run <file.era>` resolves source line even though bytecode runs from temp file
                string cliSrc =
                    "function pick using List<String> xs and int i returns String {\n" +
                    "    return xs.get(i);\n" +
                    "}\n" +
                    "function main {\n" +
                    "    List<String> colors = [\"red\", \"blue\"];\n" +
                    "    print pick(colors, 4);\n" +
                    "}\n";
                string cliPath = ws.WriteFile("cli_oob.era", cliSrc);

                ToolResult run = TestToolRunner.RunTool("era", ws.Root, "run", cliPath);
                Assert.Equal(1, run.ExitCode, "CLI list OOB exit code");
                string err = NormalizeLines(run.StdErr);
                Assert.Contains("era: runtime error in " + cliPath + ":2", err, "CLI header");
                Assert.Contains("return xs.get(i);", err, "CLI source line");
                Assert.Contains("List index out of bounds: index 4, list size 2.", err, "CLI values");
                Assert.Contains("at pick (" + cliPath + ":2)", err, "CLI call stack pick");
                Assert.Contains("at main (" + cliPath + ":6)", err, "CLI call stack main");
                Assert.Contains("Hint:", err, "CLI hint");
                Assert.Contains("0..1", err, "CLI hint valid range");

                // 2. Catchable runtime traps still unwind cleanly inside try/catch in v1.6
                string trySrc =
                    "use Errors\n" +
                    "function main {\n" +
                    "    try {\n" +
                    "        int z = 0;\n" +
                    "        print 10 / z;\n" +
                    "    } catch ArithmeticError as ae {\n" +
                    "        print \"div:\", ae.getKind(), ae.getMessage().contains(\"10 / 0\"), ae.stackTrace.contains(\"try_compat.era:5\");\n" +
                    "    }\n" +
                    "    try {\n" +
                    "        List<int> xs = [1, 2];\n" +
                    "        print xs.get(7);\n" +
                    "    } catch IndexOutOfBoundsError as ie {\n" +
                    "        print \"oob:\", ie.getKind(), ie.getMessage().contains(\"index 7, list size 2\");\n" +
                    "    }\n" +
                    "    try {\n" +
                    "        String s = null;\n" +
                    "        print s.length;\n" +
                    "    } catch NullReferenceError as ne {\n" +
                    "        print \"null:\", ne.getKind(), ne.getMessage().contains(\"null\");\n" +
                    "    }\n" +
                    "}\n";
                string tryPath = ws.WriteFile("try_compat.era", trySrc);
                ErabModule tryMod = CompileRoundTrip(trySrc, tryPath, true);
                StringWriter sw = new StringWriter();
                new VirtualMachine(tryMod, sw).Execute();
                Assert.Equal(
                    "div: ArithmeticError true true\n" +
                    "oob: IndexOutOfBoundsError true\n" +
                    "null: NullReferenceError true\n",
                    NormalizeLines(sw.ToString()),
                    "Catchable runtime traps work with v1.6 enriched messages and file:line stackTrace");
            }
        }
    }
}
