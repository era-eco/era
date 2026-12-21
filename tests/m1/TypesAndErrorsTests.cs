using System;
using System.Collections.Generic;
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
    public sealed class TypesAndErrorsTests
    {
        private static ErabModule CompileViaLoader(string source, string fileName)
        {
            return CompileViaLoader(source, fileName, true);
        }

        private static ErabModule CompileViaLoader(string source, string fileName, bool includeLineTable)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, fileName);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            return BytecodeEmitter.Emit(resolved, true, includeLineTable);
        }

        private static string CompileViaLoaderAndRun(string source, string fileName)
        {
            ErabModule compiled = CompileViaLoader(source, fileName);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw, new DefaultVmHost());
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        [Test]
        public void Primitives_AllNineLowercaseTypes_CharLiterals_Arithmetic_And_NarrowingRejection()
        {
            string src =
                "use Io\n" +
                "\n" +
                "function sayDone returns void {\n" +
                "    print \"void-ok\";\n" +
                "}\n" +
                "\n" +
                "function main {\n" +
                "    byte b = 120;\n" +
                "    byte bNeg = -128;\n" +
                "    short s = b;\n" +
                "    short sMax = 32767;\n" +
                "    int i = s;\n" +
                "    long l = i;\n" +
                "    float f = i;\n" +
                "    double d = f;\n" +
                "    bool flag = true;\n" +
                "\n" +
                "    char chA = 'A';\n" +
                "    char chEsc = '\\'';\n" +
                "    char chSlash = '\\\\';\n" +
                "    char chTab = '\\t';\n" +
                "    char chNl = '\\n';\n" +
                "    char chZero = '\\0';\n" +
                "    char chHex = '\\u0042';\n" +
                "    int chCode = chA;\n" +
                "\n" +
                "    print b, bNeg, s, sMax, i, l, f, d, flag;\n" +
                "    print chA;\n" +
                "    print chHex;\n" +
                "    print chEsc, chSlash, chCode;\n" +
                "    print \"str:\" + chA + chHex;\n" +
                "    print (300).toByte(), (70000).toShort(), (67).toChar();\n" +
                "    print \"ERA\".charCodeAt(1);\n" +
                "    print chZero.toInt(), chTab.toInt(), chNl.toInt();\n" +
                "\n" +
                "    StringBuilder sb = new StringBuilder;\n" +
                "    sb.append(\"\" + 'X').append(String.fromChar('Y'));\n" +
                "    print sb.toString();\n" +
                "    Io.print(String.fromChar('Z'));\n" +
                "    Io.println(\"\");\n" +
                "    sayDone();\n" +
                "}\n";

            string expected =
                "120 -128 120 32767 120 120 120 120 true\n" +
                "A\n" +
                "B\n" +
                "' \\ 65\n" +
                "str:AB\n" +
                "44 4464 C\n" +
                "R\n" +
                "0 9 10\n" +
                "XY\n" +
                "Z\n" +
                "void-ok\n";

            Assert.Equal(expected, CompileViaLoaderAndRun(src, "primitives_and_chars.era"), "Lowercase primitives and chars");

            string[] badNarrowing = new string[]
            {
                "byte b = 128;\n",
                "byte b = -129;\n",
                "short s = 32768;\n",
                "short s = -32769;\n",
                "int x = 10;\nbyte b = x;\n",
                "int x = 10;\nshort s = x;\n",
                "int x = 65;\nchar c = x;\n",
                "short s = 10;\nbyte b = s;\n",
                "long l = 10L;\nfloat f = l;\n"
            };

            for (int k = 0; k < badNarrowing.Length; k++)
            {
                string bad = badNarrowing[k];
                Assert.Throws<SemanticException>(
                    delegate() { CompileViaLoader(bad, "bad_narrow_" + k + ".era"); },
                    "Narrowing or out-of-range assignment should fail: " + bad);
            }
        }

        [Test]
        public void CapitalizedTypes_Wrappers_Collections_Number_BigInt_BigDecimal()
        {
            string src =
                "use Types\n" +
                "use Errors\n" +
                "use Stream\n" +
                "\n" +
                "function main {\n" +
                "    print Byte.MIN_VALUE, Byte.MAX_VALUE, Byte.SIZE;\n" +
                "    print Short.MIN_VALUE, Short.MAX_VALUE, Short.SIZE;\n" +
                "    print Integer.MIN_VALUE, Integer.MAX_VALUE, Integer.SIZE;\n" +
                "    print Long.MAX_VALUE, Long.SIZE, Float.SIZE, Double.SIZE;\n" +
                "    print Boolean.TRUE, Boolean.FALSE, Boolean.parse(\"true\");\n" +
                "    print Byte.parse(\"-42\"), Short.parse(\"1234\"), Integer.parse(\"567\"), Integer.toHexString(255);\n" +
                "    print Character.isDigit('7'), Character.isLetter('E'), Character.toUpperCase('a'), Character.codeOf('A');\n" +
                "    print String.isNullOrEmpty(String.EMPTY), String.fromChar('Q');\n" +
                "\n" +
                "    Number n1 = Number.ofInt(42);\n" +
                "    Number n2 = Number.ofDouble(3.5);\n" +
                "    Number n3 = Number.ofByte(10);\n" +
                "    print n1.intValue(), n2.doubleValue(), n3.byteValue();\n" +
                "\n" +
                "    BigInt a = BigInt.of(\"123456789012345678901234567890\");\n" +
                "    BigInt b = BigInt.of(\"987654321098765432109876543210\");\n" +
                "    BigInt sum = a.add(b);\n" +
                "    BigInt prod = BigInt.of(\"1000000000000\").multiply(BigInt.of(\"1000000000000\"));\n" +
                "    BigInt neg = BigInt.of(\"-250\").divide(BigInt.of(\"12\"));\n" +
                "    print sum.toString();\n" +
                "    print prod.toString();\n" +
                "    print neg.toString(), BigInt.of(\"48\").gcd(BigInt.of(\"18\")).toString();\n" +
                "\n" +
                "    BigDecimal d1 = BigDecimal.of(\"0.1\");\n" +
                "    BigDecimal d2 = BigDecimal.of(\"0.2\");\n" +
                "    BigDecimal dSum = d1.add(d2);\n" +
                "    BigDecimal dDiv = BigDecimal.of(\"1\").divideWithScale(BigDecimal.of(\"3\"), 4);\n" +
                "    print dSum.toString(), dSum.equals(BigDecimal.of(\"0.3\"));\n" +
                "    print dDiv.toString();\n" +
                "\n" +
                "    List of String listItems = [\"a\", \"b\"];\n" +
                "    Set of String setItems = new Set of String;\n" +
                "    setItems.add(\"x\"); setItems.add(\"x\"); setItems.add(\"y\");\n" +
                "    Map of String and Integer mapItems = new Map of String and Integer;\n" +
                "    mapItems.put(\"k\", 9);\n" +
                "    Queue of int q = new Queue of int;\n" +
                "    q.enqueue(11); q.enqueue(22);\n" +
                "    Deque of int dq = new Deque of int;\n" +
                "    dq.addFirst(1); dq.addLast(2);\n" +
                "    Stack of String st = new Stack of String;\n" +
                "    st.push(\"bottom\"); st.push(\"top\");\n" +
                "    Optional of String opt = Optional.of(\"present\");\n" +
                "    int evenCount = Stream.range(1 to 7).filter((v) => v % 2 == 0).toList.size;\n" +
                "    Error baseErr = new Error(\"e0\");\n" +
                "    Exception baseEx = new Exception(\"ex0\");\n" +
                "    print listItems.size, setItems.size(), mapItems.get(\"k\"), q.dequeue(), dq.removeFirst(), st.pop(), opt.get(), evenCount;\n" +
                "    print baseErr.toString(), baseEx.toString();\n" +
                "}\n";

            string expected =
                "-128 127 8\n" +
                "-32768 32767 16\n" +
                "-2147483648 2147483647 32\n" +
                "9223372036854775807 64 32 64\n" +
                "true false true\n" +
                "-42 1234 567 ff\n" +
                "true true A 65\n" +
                "true Q\n" +
                "42 3.5 10\n" +
                "1111111110111111111011111111100\n" +
                "1000000000000000000000000\n" +
                "-20 6\n" +
                "0.3 true\n" +
                "0.3333\n" +
                "2 2 9 11 1 top present 3\n" +
                "Error: e0 Exception: ex0\n";

            Assert.Equal(expected, CompileViaLoaderAndRun(src, "capitalized_types.era"), "Capitalized types and wrappers");
        }

        [Test]
        public void ErrorHandling_Throws_TryCatchFinally_Nested_Unwinding_And_TypedMatching()
        {
            string src =
                "type CustomDomainError {\n" +
                "    String message;\n" +
                "    String kind;\n" +
                "    String stackTrace;\n" +
                "    CustomDomainError using String message {\n" +
                "        set message = message;\n" +
                "        set kind = \"CustomDomainError\";\n" +
                "        set stackTrace = \"\";\n" +
                "    }\n" +
                "    function getMessage returns String { return message; }\n" +
                "    function getKind returns String { return kind; }\n" +
                "    function toString returns String { return kind + \": \" + message; }\n" +
                "}\n" +
                "\n" +
                "function parseAge using String raw returns int throws ParseError, InvalidArgumentError {\n" +
                "    int age = Integer.parse(raw);\n" +
                "    if age < 0 {\n" +
                "        throw new InvalidArgumentError(\"negative age\");\n" +
                "    }\n" +
                "    return age;\n" +
                "}\n" +
                "\n" +
                "function level3 returns void throws CustomDomainError {\n" +
                "    throw new CustomDomainError(\"boom-at-3\");\n" +
                "}\n" +
                "\n" +
                "function level2 using List of String log returns void throws CustomDomainError {\n" +
                "    try {\n" +
                "        level3();\n" +
                "    } finally {\n" +
                "        log.add(\"level2-finally\");\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "function tryReturnWithFinally using List of String log returns int {\n" +
                "    int value = 10;\n" +
                "    try {\n" +
                "        value = 42;\n" +
                "        return value;\n" +
                "    } finally {\n" +
                "        value = 99;\n" +
                "        log.add(\"return-finally\");\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "function rethrowSample returns void throws StateError {\n" +
                "    try {\n" +
                "        throw new StateError(\"bad-state\");\n" +
                "    } catch StateError as s {\n" +
                "        print \"rethrow-seen:\", s.getMessage();\n" +
                "        throw;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "function main {\n" +
                "    // 1. Multiple catch clauses + finally on normal and error paths\n" +
                "    try {\n" +
                "        print parseAge(\"25\");\n" +
                "    } catch ParseError as pe {\n" +
                "        print \"unexpected-parse\", pe.getMessage();\n" +
                "    } finally {\n" +
                "        print \"normal-finally\";\n" +
                "    }\n" +
                "\n" +
                "    try {\n" +
                "        print parseAge(\"abc\");\n" +
                "    } catch ParseError as pe {\n" +
                "        print \"caught-parse:\", pe.getKind();\n" +
                "    } catch InvalidArgumentError iae {\n" +
                "        print \"caught-arg:\", iae.getMessage();\n" +
                "    }\n" +
                "\n" +
                "    // 2. catch RuntimeError matches InvalidArgumentError\n" +
                "    try {\n" +
                "        print parseAge(\"-5\");\n" +
                "    } catch ParseError as pe {\n" +
                "        print \"wrong-parse\";\n" +
                "    } catch RuntimeError as re {\n" +
                "        print \"caught-runtime:\", re.getKind(), re.getMessage();\n" +
                "    }\n" +
                "\n" +
                "    // 3. Call-stack unwinding through finally + stackTrace populated\n" +
                "    List of String log = new List;\n" +
                "    try {\n" +
                "        level2(log);\n" +
                "    } catch CustomDomainError cde {\n" +
                "        print cde.toString(), cde.stackTrace.contains(\"level3\");\n" +
                "    }\n" +
                "    print \"log0:\" + log[0];\n" +
                "\n" +
                "    // 4. return inside try runs finally while preserving returned value\n" +
                "    int ret = tryReturnWithFinally(log);\n" +
                "    print \"ret:\" + ret, \"log1:\" + log[1];\n" +
                "\n" +
                "    // 5. fail string + untyped catch + rethrow\n" +
                "    try {\n" +
                "        fail \"direct-failure\";\n" +
                "    } catch err {\n" +
                "        print \"caught-fail:\", err.getMessage();\n" +
                "    }\n" +
                "\n" +
                "    try {\n" +
                "        rethrowSample();\n" +
                "    } catch Exception ex {\n" +
                "        print \"caught-rethrow:\", ex.getKind(), ex.getMessage();\n" +
                "    }\n" +
                "\n" +
                "    // 6. VM internal trap caught by ArithmeticError\n" +
                "    try {\n" +
                "        int z = 0;\n" +
                "        print 10 / z;\n" +
                "    } catch ArithmeticError ae {\n" +
                "        print \"caught-div0:\", ae.getKind();\n" +
                "    }\n" +
                "\n" +
                "    // 7. Nested try/catch/finally\n" +
                "    try {\n" +
                "        try {\n" +
                "            throw new NotFoundError(\"missing-file\");\n" +
                "        } catch ParseError as p {\n" +
                "            print \"inner-wrong\";\n" +
                "        } finally {\n" +
                "            print \"inner-finally\";\n" +
                "        }\n" +
                "    } catch NotFoundError nfe {\n" +
                "        print \"outer-caught:\", nfe.getMessage();\n" +
                "    } finally {\n" +
                "        print \"outer-finally\";\n" +
                "    }\n" +
                "}\n";

            string expected =
                "25\n" +
                "normal-finally\n" +
                "caught-parse: ParseError\n" +
                "caught-runtime: InvalidArgumentError negative age\n" +
                "CustomDomainError: boom-at-3 true\n" +
                "log0:level2-finally\n" +
                "ret:42 log1:return-finally\n" +
                "caught-fail: direct-failure\n" +
                "rethrow-seen: bad-state\n" +
                "caught-rethrow: StateError bad-state\n" +
                "caught-div0: ArithmeticError\n" +
                "inner-finally\n" +
                "outer-caught: missing-file\n" +
                "outer-finally\n";

            Assert.Equal(expected, CompileViaLoaderAndRun(src, "errors_comprehensive.era"), "Error handling comprehensive");
        }

        [Test]
        public void UncaughtException_CleanDiagnostic_And_NonZeroCliExit()
        {
            string src =
                "function boom returns void throws InvalidArgumentError {\n" +
                "    throw new InvalidArgumentError(\"bad-input\");\n" +
                "}\n" +
                "function main {\n" +
                "    boom();\n" +
                "}\n";

            VmUncaughtException ex = Assert.Throws<VmUncaughtException>(
                delegate() { CompileViaLoaderAndRun(src, "uncaught.era"); },
                "Uncaught ERA error must raise VmUncaughtException");
            Assert.Equal("InvalidArgumentError", ex.ErrorTypeName, "ErrorTypeName");
            Assert.Equal("bad-input", ex.ErrorMessage, "ErrorMessage");
            Assert.Contains("boom", ex.EraStackTrace, "Stack trace includes throwing function");

            string tempDir = Path.Combine(Path.GetTempPath(), "era_v14_cli_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string eraPath = Path.Combine(tempDir, "uncaught_cli.era");
                string erabPath = Path.Combine(tempDir, "uncaught_cli.erab");
                File.WriteAllText(eraPath, src, new UTF8Encoding(false));

                ToolResult compileRes = TestToolRunner.RunTool("erac", tempDir, eraPath);
                Assert.Equal(0, compileRes.ExitCode, "erac failed: " + compileRes.StdErr);
                Assert.True(File.Exists(erabPath), "Expected .erab output");

                ToolResult runRes = TestToolRunner.RunTool("era", tempDir, erabPath);
                Assert.NotEqual(0, runRes.ExitCode, "Uncaught exception must exit non-zero");
                Assert.Contains("era: runtime error in ", runRes.StdErr, "CLI stderr uses readable runtime error header");
                Assert.Contains("uncaught_cli.era:2", runRes.StdErr, "CLI stderr includes file and line");
                Assert.Contains("throw new InvalidArgumentError(\"bad-input\");", runRes.StdErr, "CLI stderr includes source line");
                Assert.Contains("InvalidArgumentError", runRes.StdErr, "CLI stderr includes error type");
                Assert.Contains("bad-input", runRes.StdErr, "CLI stderr includes error message");
                Assert.Contains("Call stack:", runRes.StdErr, "CLI stderr includes call stack");
                Assert.Contains("at boom", runRes.StdErr, "CLI stderr call stack includes throwing function");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Test]
        public void BackwardCompatibility_V10ToV13_Preserved_And_V14_Validation()
        {
            // 1. Default emit produces v1.6 with line tables; without line tables, v1.3 program stays < v1.4
            string legacySrc =
                "function add using int a and int b returns int {\n" +
                "    return a + b;\n" +
                "}\n" +
                "print add(20, 22);\n";
            ErabModule defaultMod = CompileViaLoader(legacySrc, "legacy_v13.era");
            Assert.Equal(ErabModule.V16MinorVersion, defaultMod.MinorVersion,
                "Default compilation emits v1.6 with line tables");
            ErabModule legacyMod = CompileViaLoader(legacySrc, "legacy_v13.era", false);
            Assert.True(legacyMod.MinorVersion < ErabModule.V14MinorVersion,
                "Program without v1.4 features must keep minor version < 4 when line tables omitted");
            byte[] legacyRaw = ErabWriter.Serialize(legacyMod);
            ErabModule legacyBack = ErabReader.Deserialize(legacyRaw);
            ErabValidator.Validate(legacyBack);

            // 2. Program with v1.4 features bumps minimum MinorVersion to 4 (and emits v1.6 with line tables)
            string v14Src =
                "try {\n" +
                "    char c = 'K';\n" +
                "    print c;\n" +
                "} catch Error as e {\n" +
                "    print e.getMessage();\n" +
                "}\n";
            Assert.Equal(ErabModule.V16MinorVersion, CompileViaLoader(v14Src, "v14_feature.era").MinorVersion, "Default v1.4 feature program emits v1.6");
            ErabModule v14Mod = CompileViaLoader(v14Src, "v14_feature.era", false);
            Assert.Equal(ErabModule.V14MinorVersion, v14Mod.MinorVersion, "Program with v1.4 features must emit v1.4 without line tables");
            ErabValidator.Validate(ErabReader.Deserialize(ErabWriter.Serialize(v14Mod)));

            // 3. Hand-constructed v1.0..v1.5 modules serialize, load, validate, and execute identically
            ushort[] oldMinors = new ushort[] { 0, 1, 2, 3, 4, 5 };
            for (int m = 0; m < oldMinors.Length; m++)
            {
                ErabModule mod = new ErabModule();
                mod.MinorVersion = oldMinors[m];
                uint mainName = mod.InternSymbol("main");
                ushort k7 = mod.AddNumberConstant(7.0);
                mod.Functions.Add(new FunctionEntry(mainName, 0, ReturnKind.Void, 1, 0, 3));
                mod.Instructions.Add(new Instruction(Opcode.LOADK, 0, k7));
                mod.Instructions.Add(new Instruction(Opcode.PRINT, 0));
                mod.Instructions.Add(new Instruction(Opcode.RET));
                mod.EntryFuncIndex = 0;

                byte[] bytes = ErabWriter.Serialize(mod);
                ErabModule loaded = ErabReader.Deserialize(bytes);
                Assert.Equal(oldMinors[m], loaded.MinorVersion, "Minor version preserved for v1." + oldMinors[m]);
                ErabValidator.Validate(loaded);

                StringWriter sw = new StringWriter();
                new VirtualMachine(loaded, sw).Execute();
                Assert.Equal("7\n", sw.ToString().Replace("\r\n", "\n"), "v1." + oldMinors[m] + " execution");
            }

            // 4. Validator rejects corrupt v1.4 ExceptionHandler entries
            ErabModule badHandlerMod = new ErabModule();
            badHandlerMod.MinorVersion = ErabModule.V14MinorVersion;
            uint fnName = badHandlerMod.InternSymbol("main");
            badHandlerMod.Functions.Add(new FunctionEntry(fnName, 0, ReturnKind.Void, 2, 0, 2));
            badHandlerMod.Instructions.Add(new Instruction(Opcode.NOP));
            badHandlerMod.Instructions.Add(new Instruction(Opcode.RET));
            badHandlerMod.EntryFuncIndex = 0;
            badHandlerMod.ExceptionHandlers.Add(new ErabExceptionHandler(0, 1, 1, 1, -1, 0)); // TryStart >= TryEnd

            Assert.Throws<ErabLoadException>(
                delegate() { ErabValidator.Validate(badHandlerMod); },
                "Validator must reject ExceptionHandler with TryStartOffset >= TryEndOffset");
        }
    }
}
