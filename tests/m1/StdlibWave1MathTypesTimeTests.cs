using System;
using System.IO;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class StdlibWave1MathTypesTimeTests
    {
        private static string CompileRoundTripAndRun(string source, string virtualPath)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, virtualPath);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] bytes = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(bytes);
            ErabValidator.Validate(loaded);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw, new DefaultVmHost());
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        [Test]
        public void Math_Combinatorics_Isqrt_And_Primes()
        {
            string src =
                "use Math\n" +
                "print Math.comb(0, 0), Math.comb(5, 0), Math.comb(5, 2), Math.comb(5, 5), Math.comb(5, 6);\n" +
                "print Math.comb(30, 15);\n" +
                "print Math.perm(0, 0), Math.perm(5, 0), Math.perm(5, 2), Math.perm(5, 5), Math.perm(5, 6);\n" +
                "print Math.isqrt(0L), Math.isqrt(1L), Math.isqrt(2L), Math.isqrt(3L), Math.isqrt(4L), Math.isqrt(15L), Math.isqrt(16L);\n" +
                "print Math.isqrt(9223372036854775807L);\n" +
                "print Math.isPrime(-5L), Math.isPrime(0L), Math.isPrime(1L), Math.isPrime(2L), Math.isPrime(3L);\n" +
                "print Math.isPrime(4L), Math.isPrime(25L), Math.isPrime(97L), Math.isPrime(104729L), Math.isPrime(104730L);\n" +
                "\n" +
                "bool caughtCombNegN = false;\n" +
                "try { Math.comb(-1, 0); } catch InvalidArgumentError as e { caughtCombNegN = true; }\n" +
                "bool caughtCombNegK = false;\n" +
                "try { Math.comb(5, -1); } catch InvalidArgumentError as e { caughtCombNegK = true; }\n" +
                "bool caughtPermNeg = false;\n" +
                "try { Math.perm(4, -2); } catch InvalidArgumentError as e { caughtPermNeg = true; }\n" +
                "bool caughtIsqrtNeg = false;\n" +
                "try { Math.isqrt(-1L); } catch InvalidArgumentError as e { caughtIsqrtNeg = true; }\n" +
                "print caughtCombNegN, caughtCombNegK, caughtPermNeg, caughtIsqrtNeg;\n";

            string expected =
                "1 1 10 1 0\n" +
                "155117520\n" +
                "1 1 20 120 0\n" +
                "0 1 1 1 2 3 4\n" +
                "3037000499\n" +
                "false false false true true\n" +
                "false false true true false\n" +
                "true true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_math_int.era"), "Math integer helpers");
        }

        [Test]
        public void Math_Floating_Clamp_And_Hyperbolic()
        {
            string src =
                "use Math\n" +
                "print Math.expm1(0.0) == 0.0;\n" +
                "print Math.abs(Math.expm1(0.00000001) - 0.00000001) < 0.0000000000001;\n" +
                "print Math.abs(Math.expm1(1.0) - (Math.E - 1.0)) < 0.000000000001;\n" +
                "print Math.log1p(0.0) == 0.0;\n" +
                "print Math.abs(Math.log1p(0.00000001) - 0.00000001) < 0.0000000000001;\n" +
                "print Math.abs(Math.log1p(Math.E - 1.0) - 1.0) < 0.000000000001;\n" +
                "print Math.abs(Math.log1p(-0.05) - Math.log(0.95)) < 0.000000000001;\n" +
                "print Math.lerp(10.0, 20.0, 0.0), Math.lerp(10.0, 20.0, 0.5), Math.lerp(10.0, 20.0, 1.0);\n" +
                "print Math.clampInt(-5, 0, 10), Math.clampInt(5, 0, 10), Math.clampInt(25, 0, 10);\n" +
                "print Math.clampDouble(-1.5, 0.0, 2.5), Math.clampDouble(1.25, 0.0, 2.5), Math.clampDouble(9.0, 0.0, 2.5);\n" +
                "print Math.sinh(0.0) == 0.0, Math.cosh(0.0) == 1.0, Math.tanh(0.0) == 0.0;\n" +
                "double ch = Math.cosh(1.5);\n" +
                "double sh = Math.sinh(1.5);\n" +
                "print Math.abs((ch * ch - sh * sh) - 1.0) < 0.000000000001;\n" +
                "print Math.abs(Math.tanh(1.5) - (sh / ch)) < 0.000000000001;\n" +
                "print Math.abs(Math.sinh(0.0001) - 0.0001) < 0.000000001;\n" +
                "print Math.abs(Math.tanh(0.0001) - 0.0001) < 0.000000001;\n" +
                "print Math.tanh(100.0), Math.tanh(-100.0);\n" +
                "\n" +
                "bool caughtClampInt = false;\n" +
                "try { Math.clampInt(5, 10, 0); } catch InvalidArgumentError as e { caughtClampInt = true; }\n" +
                "bool caughtClampDbl = false;\n" +
                "try { Math.clampDouble(5.0, 10.0, 0.0); } catch InvalidArgumentError as e { caughtClampDbl = true; }\n" +
                "print caughtClampInt, caughtClampDbl;\n";

            string expected =
                "true\n" +
                "true\n" +
                "true\n" +
                "true\n" +
                "true\n" +
                "true\n" +
                "true\n" +
                "10 15 20\n" +
                "0 5 10\n" +
                "0 1.25 2.5\n" +
                "true true true\n" +
                "true\n" +
                "true\n" +
                "true\n" +
                "true\n" +
                "1 -1\n" +
                "true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_math_dbl.era"), "Math floating helpers");
        }

        [Test]
        public void Types_Fraction_Arithmetic_Comparison_And_Errors()
        {
            string src =
                "use Types\n" +
                "Fraction a = new Fraction(2L, 4L);\n" +
                "Fraction b = new Fraction(1L, -3L);\n" +
                "Fraction z = new Fraction(0L, -7L);\n" +
                "Fraction whole = new Fraction(6L, 3L);\n" +
                "print a.getNumerator(), a.getDenominator(), a.toString();\n" +
                "print b.getNumerator(), b.getDenominator(), b.toString();\n" +
                "print z.getNumerator(), z.getDenominator(), z.toString();\n" +
                "print whole.toString();\n" +
                "print a.add(b).toString();\n" +
                "print a.subtract(b).toString();\n" +
                "print a.multiply(b).toString();\n" +
                "print a.divide(b).toString();\n" +
                "print b.negate().toString(), b.abs().toString();\n" +
                "print a.toDouble();\n" +
                "print a.equals(new Fraction(3L, 6L)), a.equals(b), a.equals(null);\n" +
                "print b.compareTo(a), a.compareTo(b), a.compareTo(new Fraction(1L, 2L));\n" +
                "\n" +
                "bool caughtZeroDen = false;\n" +
                "try { new Fraction(1L, 0L); } catch ArithmeticError as e { caughtZeroDen = true; }\n" +
                "bool caughtDivZero = false;\n" +
                "try { a.divide(z); } catch ArithmeticError as e { caughtDivZero = true; }\n" +
                "print caughtZeroDen, caughtDivZero;\n";

            string expected =
                "1 2 1/2\n" +
                "-1 3 -1/3\n" +
                "0 1 0\n" +
                "2\n" +
                "1/6\n" +
                "5/6\n" +
                "-1/6\n" +
                "-3/2\n" +
                "1/3 1/3\n" +
                "0.5\n" +
                "true false false\n" +
                "-1 1 0\n" +
                "true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_fraction.era"), "Fraction type");
        }

        [Test]
        public void Types_Complex_Arithmetic_Magnitude_And_Errors()
        {
            string src =
                "use Types\n" +
                "Complex c1 = new Complex(3.0, 4.0);\n" +
                "Complex c2 = new Complex(1.0, -2.0);\n" +
                "Complex pureReal = new Complex(5.0, 0.0);\n" +
                "Complex zero = new Complex(0.0, 0.0);\n" +
                "print c1.getReal(), c1.getImag(), c1.toString();\n" +
                "print c2.toString(), pureReal.toString();\n" +
                "print c1.add(c2).toString();\n" +
                "print c1.subtract(c2).toString();\n" +
                "print c1.multiply(c2).toString();\n" +
                "Complex q = c1.divide(c2);\n" +
                "print q.getReal(), q.getImag();\n" +
                "print c1.conjugate().toString();\n" +
                "print c1.magnitudeSquared(), c1.magnitude();\n" +
                "\n" +
                "bool caughtDivZero = false;\n" +
                "try { c1.divide(zero); } catch ArithmeticError as e { caughtDivZero = true; }\n" +
                "print caughtDivZero;\n";

            string expected =
                "3 4 3 + 4i\n" +
                "1 - 2i 5\n" +
                "4 + 2i\n" +
                "2 + 6i\n" +
                "11 - 2i\n" +
                "-1 2\n" +
                "3 - 4i\n" +
                "25 5\n" +
                "true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_complex.era"), "Complex type");
        }

        [Test]
        public void Time_Duration_And_Stopwatch()
        {
            string src =
                "use Time\n" +
                "Duration ms = Duration.ofMillis(1500L);\n" +
                "Duration sec = Duration.ofSeconds(2L);\n" +
                "Duration min = Duration.ofMinutes(1L);\n" +
                "Duration hr = Duration.ofHours(1L);\n" +
                "Duration neg = Duration.ofMillis(-250L);\n" +
                "Duration z = Duration.ofMillis(0L);\n" +
                "print ms.toMillis(), ms.toSeconds(), ms.toString();\n" +
                "print sec.toMillis(), min.toMillis(), hr.toMillis();\n" +
                "print ms.plus(sec).toMillis(), ms.minus(sec).toMillis();\n" +
                "print neg.isNegative(), z.isNegative(), ms.isNegative();\n" +
                "print z.isZero(), ms.isZero(), neg.isZero();\n" +
                "print neg.compareTo(z), z.compareTo(z), ms.compareTo(sec), sec.compareTo(ms);\n" +
                "print neg.toString(), z.toString();\n" +
                "\n" +
                "Stopwatch sw = new Stopwatch();\n" +
                "print sw.isRunning(), sw.elapsedMillis();\n" +
                "sw.start();\n" +
                "print sw.isRunning();\n" +
                "Time.sleep(25L);\n" +
                "long mid = sw.elapsedMillis();\n" +
                "sw.stop();\n" +
                "long stopped = sw.elapsedMillis();\n" +
                "sw.stop();\n" +
                "print !sw.isRunning(), mid >= 10L, stopped >= mid, sw.elapsedMillis() == stopped;\n" +
                "sw.reset();\n" +
                "print !sw.isRunning(), sw.elapsedMillis();\n";

            string expected =
                "1500 1.5 1500ms\n" +
                "2000 60000 3600000\n" +
                "3500 -500\n" +
                "true false false\n" +
                "true false false\n" +
                "-1 0 -1 1\n" +
                "-250ms 0ms\n" +
                "false 0\n" +
                "true\n" +
                "true true true true\n" +
                "true 0\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave1_time.era"), "Duration and Stopwatch");
        }
    }
}
