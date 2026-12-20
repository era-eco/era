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
    public sealed class V02SyntaxAndTypesTests
    {
        private static ErabModule CompileSource(string source, string fileName)
        {
            List<Token> tokens = new Lexer(fileName, source).Tokenize();
            ProgramNode ast = new Parser(tokens).ParseProgram();
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            return BytecodeEmitter.Emit(resolved);
        }

        private static string CompileRoundTripAndExecute(string source)
        {
            return CompileRoundTripAndExecute(source, "v02_test.era");
        }

        private static string CompileRoundTripAndExecute(string source, string fileName)
        {
            ErabModule compiled = CompileSource(source, fileName);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw);
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        private static string CompileViaLoaderAndExecute(string source, string fileName)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, fileName);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] raw = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(raw);
            ErabValidator.Validate(loaded);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw);
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        private static void AssertVmTraps(string source, string expectedSubstring)
        {
            VmRuntimeException ex = Assert.Throws<VmRuntimeException>(
                delegate() { CompileRoundTripAndExecute(source); },
                "Expected VmRuntimeException for:\n" + source);
            Assert.Contains(
                expectedSubstring.ToLowerInvariant(),
                ex.Message.ToLowerInvariant(),
                "Trap message mismatch");
        }

        [Test]
        public void Int32_OverflowWrap_DivModTruncation_Traps_And_OutOfRangeLiteral()
        {
            string src =
                "int maxVal = 2147483647;\n" +
                "int wrapped = maxVal + 1;\n" +
                "int minVal = -2147483648;\n" +
                "int negOne = -1;\n" +
                "print wrapped;\n" +
                "print wrapped == minVal;\n" +
                "print 7 / 2;\n" +
                "print -7 / 2;\n" +
                "print -7 % 2;\n" +
                "print minVal / negOne;\n" +
                "print minVal % negOne;\n";

            string actual = CompileRoundTripAndExecute(src);
            Assert.Equal("-2147483648\ntrue\n3\n-3\n-1\n-2147483648\n0\n", actual, "Int32 arithmetic semantics");

            // Runtime int and long division/modulo by zero traps
            AssertVmTraps("int a = 10;\nint z = 0;\nprint a / z;\n", "division by zero");
            AssertVmTraps("int a = 10;\nint z = 0;\nprint a % z;\n", "modulo by zero");
            AssertVmTraps("long a = 10L;\nlong z = 0L;\nprint a / z;\n", "division by zero");
            AssertVmTraps("long a = 10L;\nlong z = 0L;\nprint a % z;\n", "modulo by zero");

            // Out-of-range int literal compile error with exact file:line:col span
            string oobSrc = "int ok = 1;\nint bad = 3000000000;\n";
            LexerException lexEx = Assert.Throws<LexerException>(
                delegate() { new Lexer("oob_int.era", oobSrc).Tokenize(); },
                "3000000000 should fail lexing as 32-bit int");
            Assert.Equal("oob_int.era:2:11", lexEx.Span.ToString(), "Out-of-range int literal span");
            Assert.Contains("3000000000", lexEx.Message, "Error message mentions offending literal");
        }

        [Test]
        public void Int64_ExactAbove2Pow53_And_MinValue()
        {
            string src =
                "long baseVal = 9007199254740993L;\n" +
                "long nextVal = baseVal + 1L;\n" +
                "long minLong = -9223372036854775808L;\n" +
                "long negOne = -1L;\n" +
                "print nextVal;\n" +
                "print nextVal == 9007199254740994L;\n" +
                "print minLong / negOne;\n" +
                "print minLong % negOne;\n";

            string actual = CompileRoundTripAndExecute(src);
            Assert.Equal("9007199254740994\ntrue\n-9223372036854775808\n0\n", actual, "Int64 exact arithmetic above 2^53");
        }

        [Test]
        public void Float32_Vs_Double_Precision_And_Ieee754Infinity()
        {
            string src =
                "float fsum = 0.1f + 0.2f;\n" +
                "double dsum = 0.1 + 0.2;\n" +
                "double fWidened = fsum;\n" +
                "print fWidened != dsum;\n" +
                "float fOne = 1.0f;\n" +
                "float fZero = 0.0f;\n" +
                "double dOne = 1.0;\n" +
                "double dZero = 0.0;\n" +
                "print dOne / dZero;\n" +
                "print -dOne / dZero;\n" +
                "print fOne / fZero;\n" +
                "print dZero / dZero;\n";

            string actual = CompileRoundTripAndExecute(src);
            Assert.Equal("true\nInfinity\n-Infinity\nInfinity\nNaN\n", actual, "Float vs double precision and IEEE-754 infinity");
        }

        [Test]
        public void NumericWidening_ExplicitConversions_And_NarrowingRejection()
        {
            string src =
                "int i = 42;\n" +
                "long l = i;\n" +
                "float f = i;\n" +
                "double dFromI = i;\n" +
                "double dFromL = l;\n" +
                "double dFromF = f;\n" +
                "print l, f, dFromI, dFromL, dFromF;\n" +
                "\n" +
                "double pi = 3.9;\n" +
                "print pi.toInt();\n" +
                "print pi.toInt;\n" +
                "print pi.toLong();\n" +
                "print (100L).toInt();\n" +
                "print (7).toLong();\n" +
                "print (7).toFloat();\n" +
                "print (7).toDouble();\n" +
                "print (42).toString() + \"!\" + (true).toString();\n" +
                "print \"123\".toInt() + 1;\n" +
                "print \"9007199254740994\".toLong();\n" +
                "print \"2.5\".toDouble() + 0.5;\n" +
                "print \"1.5\".toFloat() + 0.5f;\n";

            string actual = CompileRoundTripAndExecute(src);
            Assert.Equal(
                "42 42 42 42 42\n" +
                "3\n" +
                "3\n" +
                "3\n" +
                "100\n" +
                "7\n" +
                "7\n" +
                "7\n" +
                "42!true\n" +
                "124\n" +
                "9007199254740994\n" +
                "3\n" +
                "2\n",
                actual,
                "Widening and explicit conversion methods");

            // Implicit narrowing must be rejected at compile time
            string[] narrowingCases = new string[]
            {
                "int a = 3.14;\n",
                "int b = 10L;\n",
                "int c = 1.5f;\n",
                "float d = 1.5;\n",
                "float e = 10L;\n",
                "long f = 1.5;\n",
                "long g = 1.5f;\n"
            };

            for (int k = 0; k < narrowingCases.Length; k++)
            {
                string bad = narrowingCases[k];
                Assert.Throws<SemanticException>(
                    delegate() { CompileSource(bad, "narrow_" + k + ".era"); },
                    "Implicit narrowing must fail for: " + bad);
            }
        }

        [Test]
        public void GoldenBytecode_UsingCall_MatchesParenCall_ByteForByte()
        {
            string parenSrc =
                "function add using int a and int b returns int {\n" +
                "    return a + b;\n" +
                "}\n" +
                "print add(1, 2);\n";

            string usingSrc =
                "function add using int a and int b returns int {\n" +
                "    return a + b;\n" +
                "}\n" +
                "print add using 1 and 2;\n";

            byte[] parenBytes = ErabWriter.Serialize(CompileSource(parenSrc, "golden.era"));
            byte[] usingBytes = ErabWriter.Serialize(CompileSource(usingSrc, "golden.era"));

            Assert.Equal(parenBytes.Length, usingBytes.Length, "Serialized .erab byte length mismatch");
            for (int i = 0; i < parenBytes.Length; i++)
            {
                Assert.Equal(parenBytes[i], usingBytes[i], "Byte mismatch at offset " + i);
            }
        }

        [Test]
        public void NestedUsing_RequiresParentheses_And_All30ReservedKeywordsRejected()
        {
            string badNested =
                "function add using int a and int b returns int {\n" +
                "    return a + b;\n" +
                "}\n" +
                "print add using add using 1 and 2 and 3;\n";

            ParseException nestedEx = Assert.Throws<ParseException>(
                delegate() { CompileSource(badNested, "nested_using.era"); },
                "Nested using without parentheses must fail");
            Assert.Contains("parentheses", nestedEx.Message.ToLowerInvariant(), "Nested using error must mention parentheses");

            string goodNested =
                "function add using int a and int b returns int {\n" +
                "    return a + b;\n" +
                "}\n" +
                "print add using (add using 1 and 2) and 3;\n";
            Assert.Equal("6\n", CompileRoundTripAndExecute(goodNested), "Parenthesized nested using works");

            string[] reservedKeywords = new string[]
            {
                "class", "Class",
                "extends", "implements", "interface", "abstract", "override",
                "public", "private", "protected", "super", "enum", "match",
                "async", "await", "package", "import", "final",
                "own", "move", "borrow", "with", "this"
            };
            Assert.Equal(23, reservedKeywords.Length, "Expected 23 unassigned reserved keywords");

            for (int i = 0; i < reservedKeywords.Length; i++)
            {
                string kw = reservedKeywords[i];
                string src = "int " + kw + " = 1;\n";
                ParseException ex = Assert.Throws<ParseException>(
                    delegate() { CompileSource(src, "kw_" + kw + ".era"); },
                    "Reserved keyword '" + kw + "' must be rejected as identifier");
                Assert.Contains("reserved", ex.Message.ToLowerInvariant(), "Reserved keyword message for " + kw);
            }

            string[] promotedKeywords = new string[]
            {
                "try", "catch", "finally", "throw", "throws", "fail",
                "byte", "short", "char"
            };
            for (int i = 0; i < promotedKeywords.Length; i++)
            {
                string kw = promotedKeywords[i];
                string src = "int " + kw + " = 1;\n";
                ParseException ex = Assert.Throws<ParseException>(
                    delegate() { CompileSource(src, "promoted_kw_" + kw + ".era"); },
                    "Promoted keyword '" + kw + "' must not be used as ordinary variable identifier");
                Assert.True(ex.Message.Length > 0, "Promoted keyword error message for " + kw);
            }
        }

        [Test]
        public void BeginnerSyntax_ArbitraryTypeMain_ForwardType_CtorInference_UninitializedVars_And_MultiPrint()
        {
            string src =
                "type AppMain {\n" +
                "    function main {\n" +
                "        int roll;\n" +
                "        long big;\n" +
                "        double gpa;\n" +
                "        bool active;\n" +
                "        String empty;\n" +
                "        print roll, big, gpa, active;\n" +
                "        print empty;\n" +
                "\n" +
                "        roll = 10;\n" +
                "        String fullName = \"Gokulprasath\";\n" +
                "        Tag tag = new Tag using \"v0.2\";\n" +
                "        Student s = new Student using fullName and roll;\n" +
                "        Profile p = new Profile using fullName, roll, 9.5 and \"CS\";\n" +
                "        DefaultStudent blank = new DefaultStudent;\n" +
                "\n" +
                "        print \"Student:\", s.name, s.number;\n" +
                "        print \"Tag=\" + tag.label + \", roll=\" + s.number + \", ok=\" + true;\n" +
                "        print p.name, p.number, p.grade, p.dept;\n" +
                "        print blank.number;\n" +
                "        print blank.name;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "type DefaultStudent {\n" +
                "    int number;\n" +
                "    String name;\n" +
                "}\n" +
                "\n" +
                "type Tag {\n" +
                "    String label;\n" +
                "    Tag using label {\n" +
                "        set label = label;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "type Student {\n" +
                "    int number;\n" +
                "    String name;\n" +
                "    Student using name and number {\n" +
                "        set name = name;\n" +
                "        set number = number;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "type Profile {\n" +
                "    String name;\n" +
                "    int number;\n" +
                "    double grade;\n" +
                "    String dept;\n" +
                "    Profile using name, number, grade and dept {\n" +
                "        set name = name;\n" +
                "        set number = number;\n" +
                "        set grade = grade;\n" +
                "        set dept = dept;\n" +
                "    }\n" +
                "}\n";

            string expected =
                "0 0 0 false\n" +
                "null\n" +
                "Student: Gokulprasath 10\n" +
                "Tag=v0.2, roll=10, ok=true\n" +
                "Gokulprasath 10 9.5 CS\n" +
                "0\n" +
                "null\n";

            Assert.Equal(expected, CompileRoundTripAndExecute(src), "Beginner syntax showcase");

            // Duplicate main rejection: two types with main
            string dupTypeMain =
                "type A { function main { print 1; } }\n" +
                "type B { function main { print 2; } }\n";
            Assert.Throws<SemanticException>(
                delegate() { CompileSource(dupTypeMain, "dup_main1.era"); },
                "Duplicate main across two types must fail");

            // Duplicate main rejection: top-level main + type main
            string dupTopAndTypeMain =
                "function main { print 1; }\n" +
                "type A { function main { print 2; } }\n";
            Assert.Throws<SemanticException>(
                delegate() { CompileSource(dupTopAndTypeMain, "dup_main2.era"); },
                "Duplicate main across top-level and type must fail");
        }

        [Test]
        public void BeginnerSyntax_GenericsOf_CollectionsPolymorphic_And_OptionalAngles()
        {
            string src =
                "type Map of K and V {\n" +
                "    List of K ks;\n" +
                "    List of V vs;\n" +
                "    Map {\n" +
                "        set ks = new List of K;\n" +
                "        set vs = new List of V;\n" +
                "    }\n" +
                "    function put using K key and V val returns void {\n" +
                "        ks.add(key);\n" +
                "        vs.add(val);\n" +
                "    }\n" +
                "    function firstVal returns V {\n" +
                "        return vs.get(0);\n" +
                "    }\n" +
                "    function size returns int {\n" +
                "        return ks.size;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "type Entry {\n" +
                "    function main {\n" +
                "        List of String names = new List;\n" +
                "        names.add using \"Alice\";\n" +
                "        names.add using \"Bob\";\n" +
                "        names[0] = \"Alicia\";\n" +
                "        String first = names.get using 0;\n" +
                "        print names.size, first, names[1];\n" +
                "\n" +
                "        List of Integer nums = new List of Integer;\n" +
                "        nums.add using 10;\n" +
                "        nums.add using 20;\n" +
                "        print nums[0] + nums[1];\n" +
                "\n" +
                "        List of Boolean flags = new List of Boolean;\n" +
                "        flags.add using true;\n" +
                "        flags.add using false;\n" +
                "        print flags.get(0), flags.get(1);\n" +
                "\n" +
                "        List<String> angles = new List<String>();\n" +
                "        angles.add(\"ok\");\n" +
                "        print angles.get(0);\n" +
                "\n" +
                "        Collections colNames = new List of String;\n" +
                "        colNames.add using \"ERA\";\n" +
                "        print colNames.size, colNames.get(0);\n" +
                "\n" +
                "        Collections map = new Map of Integer and String;\n" +
                "        map.put using 1 and \"One\";\n" +
                "        print map.size(), map.firstVal();\n" +
                "    }\n" +
                "}\n";

            string expected =
                "2 Alicia Bob\n" +
                "30\n" +
                "true false\n" +
                "ok\n" +
                "1 ERA\n" +
                "1 One\n";

            Assert.Equal(expected, CompileRoundTripAndExecute(src), "Generics of, Collections polymorphic, and optional angles");
        }

        [Test]
        public void BeginnerSyntax_DottedUseImport_NamedCallbacks_And_TypoHints()
        {
            // 1. Dotted use helpers.student
            string tempDir = Path.Combine(Path.GetTempPath(), "era_v02_dotted_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string helpersDir = Path.Combine(tempDir, "helpers");
                Directory.CreateDirectory(helpersDir);
                string studentPath = Path.Combine(helpersDir, "student.era");
                string appPath = Path.Combine(tempDir, "app.era");

                File.WriteAllText(
                    studentPath,
                    "type Student {\n" +
                    "    String name;\n" +
                    "    int number;\n" +
                    "    Student using name and number {\n" +
                    "        set name = name;\n" +
                    "        set number = number;\n" +
                    "    }\n" +
                    "}\n",
                    new UTF8Encoding(false));

                string appSrc =
                    "use helpers.student\n" +
                    "type Main {\n" +
                    "    function main {\n" +
                    "        Student s = new Student using \"Asha\" and 7;\n" +
                    "        print s.name, s.number;\n" +
                    "    }\n" +
                    "}\n";
                File.WriteAllText(appPath, appSrc, new UTF8Encoding(false));

                ProgramNode ast = ModuleLoader.LoadFile(appPath);
                ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
                ErabModule mod = ErabReader.Deserialize(ErabWriter.Serialize(BytecodeEmitter.Emit(resolved)));
                StringWriter sw = new StringWriter();
                new VirtualMachine(mod, sw).Execute();
                Assert.Equal("Asha 7\n", sw.ToString().Replace("\r\n", "\n"), "Dotted use helpers.student output");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }

            // 2. Named function callback: filter(isEven)
            string callbackSrc =
                "function isEven using int n returns bool {\n" +
                "    return n % 2 == 0;\n" +
                "}\n" +
                "\n" +
                "function filterInts using List of int items and (int) -> bool pred returns List of int {\n" +
                "    List of int out = new List;\n" +
                "    loop int i = 0; i < items.size; i++ {\n" +
                "        int v = items.get(i);\n" +
                "        if pred(v) {\n" +
                "            out.add(v);\n" +
                "        }\n" +
                "    }\n" +
                "    return out;\n" +
                "}\n" +
                "\n" +
                "List of int nums = new List;\n" +
                "nums.add(1); nums.add(2); nums.add(3); nums.add(4); nums.add(5); nums.add(6);\n" +
                "List of int evens = filterInts(nums, isEven);\n" +
                "print evens.size, evens.get(0), evens.get(1), evens.get(2);\n";

            Assert.Equal("3 2 4 6\n", CompileRoundTripAndExecute(callbackSrc), "Named function callback filter(isEven)");

            // 3. Beginner typo hints
            ParseException printEx = Assert.Throws<ParseException>(
                delegate() { CompileSource("Print \"hi\";\n", "typo_print.era"); },
                "Capitalized Print should fail with hint");
            Assert.Contains("print", printEx.Message, "Print typo hint mentions lowercase print");

            ParseException stingEx = Assert.Throws<ParseException>(
                delegate() { CompileSource("Sting name = \"hi\";\n", "typo_sting.era"); },
                "Sting typo should fail with hint");
            Assert.Contains("String", stingEx.Message, "Sting typo hint mentions String");

            ParseException lowerStrEx = Assert.Throws<ParseException>(
                delegate() { CompileSource("string name = \"hi\";\n", "typo_string.era"); },
                "Lowercase string should fail with hint");
            Assert.Contains("String", lowerStrEx.Message, "lowercase string hint mentions String");

            ParseException lowerBoolEx = Assert.Throws<ParseException>(
                delegate() { CompileSource("boolean ok = true;\n", "typo_boolean.era"); },
                "Lowercase boolean should fail with hint");
            Assert.Contains("bool", lowerBoolEx.Message, "lowercase boolean hint mentions bool");

            ParseException numberEx = Assert.Throws<ParseException>(
                delegate() { CompileSource("number x = 1;\n", "typo_number.era"); },
                "Removed number type should fail with hint");
            Assert.Contains("int", numberEx.Message, "number hint mentions int");
        }

        [Test]
        public void StringBuiltins_AllMethods()
        {
            string src =
                "String raw = \"  Hello, ERA World!  \";\n" +
                "String trimmed = raw.trim;\n" +
                "print trimmed;\n" +
                "print trimmed.toUpperCase;\n" +
                "print trimmed.toLowerCase;\n" +
                "print trimmed.replace(\"World\", \"Lang\");\n" +
                "print trimmed.substring(7);\n" +
                "print trimmed.substring(7, 10);\n" +
                "print trimmed.contains(\"ERA\");\n" +
                "print trimmed.contains(\"Python\");\n" +
                "print trimmed.startsWith(\"Hello\");\n" +
                "print trimmed.endsWith(\"World!\");\n" +
                "print trimmed.indexOf(\"ERA\");\n" +
                "print \"banana\".lastIndexOf(\"na\");\n" +
                "print \"ERA\".charAt(1);\n" +
                "print \"\".isEmpty;\n" +
                "print \"ERA\".equals(\"ERA\");\n" +
                "List of String parts = \"a,b,c\".split(\",\");\n" +
                "print parts.size, parts[0], parts[1], parts[2];\n";

            string expected =
                "Hello, ERA World!\n" +
                "HELLO, ERA WORLD!\n" +
                "hello, era world!\n" +
                "Hello, ERA Lang!\n" +
                "ERA World!\n" +
                "ERA\n" +
                "true\n" +
                "false\n" +
                "true\n" +
                "true\n" +
                "7\n" +
                "4\n" +
                "R\n" +
                "true\n" +
                "true\n" +
                "3 a b c\n";

            Assert.Equal(expected, CompileRoundTripAndExecute(src), "String built-in methods");
        }

        [Test]
        public void MethodCalls_SingleArgBareUsingAndParens_AllWorkTogether()
        {
            string src =
                "type Box {\n" +
                "    List of String items;\n" +
                "    Box {\n" +
                "        set items = new List of String;\n" +
                "    }\n" +
                "    function put using String val {\n" +
                "        items.add val;\n" +
                "    }\n" +
                "    function getAt using int idx returns String {\n" +
                "        return items.get idx;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "function main {\n" +
                "    List of String tags = new List of String;\n" +
                "    tags.add using \"ERA\";\n" +
                "    tags.add \"Language\";\n" +
                "    tags.add \"Programming\".\n" +
                "    tags.add \"ERAB\"\n" +
                "    tags.add(\"ERAC\")\n" +
                "\n" +
                "    int firstIdx = 0;\n" +
                "    int lastIdx = 4;\n" +
                "    print tags.size;\n" +
                "    print tags.get 0, tags.get 1, tags.get 2, tags.get 3, tags.get lastIdx;\n" +
                "    print tags.get firstIdx == \"ERA\";\n" +
                "\n" +
                "    List of int nums = new List of int;\n" +
                "    nums.add 10;\n" +
                "    nums.add 20;\n" +
                "    print nums.get 1 + 5;\n" +
                "\n" +
                "    Box b = new Box;\n" +
                "    b.put \"Custom\";\n" +
                "    print b.getAt 0;\n" +
                "\n" +
                "    // Newline-separated member access remains property read, not a cross-line call\n" +
                "    int n = tags.size\n" +
                "    print n;\n" +
                "}\n";

            string expected =
                "5\n" +
                "ERA Language Programming ERAB ERAC\n" +
                "true\n" +
                "25\n" +
                "Custom\n" +
                "5\n";

            Assert.Equal(expected, CompileRoundTripAndExecute(src), "Single-argument method calls without using or parens");
        }

        [Test]
        public void TypeCar_FieldInitializers_ExplicitAndSynthesizedZeroArgConstructors_And_AddCar()
        {
            string src =
                "type Car {\n" +
                "    int id;\n" +
                "    String name.\n" +
                "    List of Car cars = new List;\n" +
                "    Car using name and id {\n" +
                "        set name = name;\n" +
                "        set id = id;\n" +
                "    }\n" +
                "    function addCar using Car car {\n" +
                "        cars.add car;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "type Garage {\n" +
                "    String label = \"Main\";\n" +
                "    int capacity = 12;\n" +
                "    List of Car cars = new List;\n" +
                "    function addCar using Car car {\n" +
                "        cars.add car;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "function main {\n" +
                "    Car c1 = new Car using \"Alpha\" and 1;\n" +
                "    Car c2 = new Car using \"Beta\" and 2;\n" +
                "    Car c3 = new Car(\"Gamma\", 3);\n" +
                "    print c1.id, c1.name, c1.cars.size;\n" +
                "\n" +
                "    c1.addCar c2;\n" +
                "    c1.addCar(c3);\n" +
                "    print c1.cars.size, c1.cars[0].name, c1.cars[1].id, c1.cars[1].name;\n" +
                "\n" +
                "    Garage g1 = new Garage;\n" +
                "    Garage g2 = new Garage();\n" +
                "    print g1.label, g1.capacity, g1.cars.size;\n" +
                "    g1.addCar c1;\n" +
                "    g2.addCar(c2);\n" +
                "    print g1.cars.size, g1.cars[0].name, g2.cars.size, g2.cars[0].name;\n" +
                "}\n";

            string expected =
                "1 Alpha 0\n" +
                "2 Beta 3 Gamma\n" +
                "Main 12 0\n" +
                "1 Alpha 1 Beta\n";

            Assert.Equal(expected, CompileRoundTripAndExecute(src), "type Car explicit + synthesized zero-arg ctors with field initializers");
        }

        [Test]
        public void BracketListLiterals_StreamPipelines_RangeTo_StaticMethodRef_And_OptionAB()
        {
            string src =
                "use Math\n" +
                "\n" +
                "type Car {\n" +
                "    int id;\n" +
                "    String name.\n" +
                "    List of Car cars = new List;\n" +
                "    Car using name and id {\n" +
                "        set name = name;\n" +
                "        set id = id;\n" +
                "    }\n" +
                "    function addCar using Car car {\n" +
                "        cars.add car;\n" +
                "    }\n" +
                "}\n" +
                "\n" +
                "function main {\n" +
                "    List of int nums = [1, 2, 3, 4, 5, 6, 7, 8, 9];\n" +
                "    List of String labels = [\"ERA\", \"EVM\"];\n" +
                "    List of Car empty = [];\n" +
                "    List of double mixed = [1, 2.5, 3];\n" +
                "    print nums.size, nums[0], nums[8];\n" +
                "    print labels.size, labels[0], labels[1];\n" +
                "    print empty.size, mixed[0], mixed[1], mixed[2];\n" +
                "\n" +
                "    empty.add(new Car using \"Roadster\" and 1);\n" +
                "    empty.add(new Car using \"Coupe\" and 2);\n" +
                "    List of String lowerLabels = labels.stream.filter(it == \"ERA\").map(it.toLowerCase).toList;\n" +
                "    print empty.size, empty[1].name, lowerLabels.size, lowerLabels[0];\n" +
                "\n" +
                "    List of int sqB = nums.stream.filter(Math.isEven).map(it * it).toList;\n" +
                "    print sqB.size, sqB[0], sqB[1], sqB[2], sqB[3];\n" +
                "\n" +
                "    Stream<int> evenBare = nums.stream.filter Math.isEven;\n" +
                "    List of int sqBare = evenBare.map(it * it).toList;\n" +
                "    print sqBare.size, sqBare[0], sqBare[3];\n" +
                "\n" +
                "    List of int sqA = Stream.range(1 to 10).filter(x => x % 2 == 0).map(x => x * x).toList;\n" +
                "    print sqA.size, sqA[0], sqA[1], sqA[2], sqA[3];\n" +
                "\n" +
                "    List of int sqIdx = Stream.range(0 until nums.size).map of int (it * it).toList;\n" +
                "    print sqIdx.size, sqIdx[0], sqIdx[1], sqIdx[8];\n" +
                "\n" +
                "    int it = 100;\n" +
                "    List of int shifted = Stream.range(1 to 4).map(x => x + it).toList;\n" +
                "    print shifted.size, shifted[0], shifted[1], shifted[2];\n" +
                "}\n";

            string expected =
                "9 1 9\n" +
                "2 ERA EVM\n" +
                "0 1 2.5 3\n" +
                "2 Coupe 1 era\n" +
                "4 4 16 36 64\n" +
                "4 4 64\n" +
                "5 4 16 36 64\n" +   // 'to' includes 10 (LOOP_SYNTAX_DECISION_2026-12-16)
                "9 0 1 64\n" +
                "4 101 102 103\n";   // range(1 to 4) is 1, 2, 3, 4

            Assert.Equal(expected, CompileViaLoaderAndExecute(src, "streams_and_lists_e2e.era"), "Bracket list literals and stream Option A/B pipelines");

            SemanticException emptyEx = Assert.Throws<SemanticException>(
                delegate() { CompileSource("print [];\n", "untyped_empty_list.era"); },
                "Untyped empty list literal must fail semantic analysis");
            Assert.Contains("empty list", emptyEx.Message.ToLowerInvariant(), "Untyped empty list error message");
        }
    }
}
