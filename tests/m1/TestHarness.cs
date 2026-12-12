using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;

namespace Era.M1.Tests
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class TestAttribute : Attribute
    {
    }

    public sealed class TestFailureException : Exception
    {
        public TestFailureException(string message)
            : base(message)
        {
        }
    }

    public static class Assert
    {
        public static void Fail(string message)
        {
            throw new TestFailureException(message);
        }

        public static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new TestFailureException(message);
            }
        }

        public static void False(bool condition, string message)
        {
            if (condition)
            {
                throw new TestFailureException(message);
            }
        }

        public static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected <{1}>, actual <{2}>",
                    message,
                    FormatValue(expected),
                    FormatValue(actual)));
            }
        }

        public static void NotEqual<T>(T notExpected, T actual, string message)
        {
            if (EqualityComparer<T>.Default.Equals(notExpected, actual))
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: did not expect <{1}>",
                    message,
                    FormatValue(actual)));
            }
        }

        public static void Near(double expected, double actual, double tolerance, string message)
        {
            if (double.IsNaN(actual) || double.IsInfinity(actual) || Math.Abs(expected - actual) > tolerance)
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected <{1}> +/- {2}, actual <{3}>",
                    message,
                    expected,
                    tolerance,
                    actual));
            }
        }

        public static void Contains(string substring, string actual, string message)
        {
            if (actual == null || actual.IndexOf(substring, StringComparison.Ordinal) < 0)
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected to contain <{1}>, actual <{2}>",
                    message,
                    substring,
                    actual ?? "<null>"));
            }
        }

        public static void NotContains(string substring, string actual, string message)
        {
            if (actual != null && actual.IndexOf(substring, StringComparison.Ordinal) >= 0)
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: did not expect to contain <{1}>, actual <{2}>",
                    message,
                    substring,
                    actual));
            }
        }

        public static void StartsWith(string prefix, string actual, string message)
        {
            if (actual == null || !actual.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected to start with <{1}>, actual <{2}>",
                    message,
                    prefix,
                    actual ?? "<null>"));
            }
        }

        public static void NotNull(object value, string message)
        {
            if (value == null)
            {
                throw new TestFailureException(message + ": expected non-null value");
            }
        }

        public static TException Throws<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException ex)
            {
                return ex;
            }
            catch (Exception ex)
            {
                throw new TestFailureException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected {1}, but threw {2}: {3}",
                    message,
                    typeof(TException).Name,
                    ex.GetType().Name,
                    ex.Message));
            }

            throw new TestFailureException(string.Format(
                CultureInfo.InvariantCulture,
                "{0}: expected {1}, but no exception was thrown",
                message,
                typeof(TException).Name));
        }

        private static string FormatValue(object value)
        {
            return value == null ? "<null>" : Convert.ToString(value, CultureInfo.InvariantCulture);
        }
    }

    internal sealed class TestCaseEntry
    {
        public readonly Type DeclaringType;
        public readonly MethodInfo Method;
        public readonly string FullName;

        public TestCaseEntry(Type declaringType, MethodInfo method)
        {
            DeclaringType = declaringType;
            Method = method;
            FullName = declaringType.Name + "." + method.Name;
        }
    }

    public static class TestRunner
    {
        public static int Main(string[] args)
        {
            string filter = (args != null && args.Length > 0) ? args[0] : null;
            List<TestCaseEntry> tests = DiscoverTests(filter);

            if (tests.Count == 0)
            {
                Console.Error.WriteLine("No tests matched.");
                return 1;
            }

            int passed = 0;
            int failed = 0;
            Stopwatch totalWatch = Stopwatch.StartNew();

            for (int i = 0; i < tests.Count; i++)
            {
                TestCaseEntry entry = tests[i];
                Stopwatch caseWatch = Stopwatch.StartNew();
                try
                {
                    object instance = null;
                    if (!entry.Method.IsStatic)
                    {
                        instance = Activator.CreateInstance(entry.DeclaringType);
                    }
                    entry.Method.Invoke(instance, null);
                    caseWatch.Stop();
                    passed++;
                    Console.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "[PASS] {0} ({1} ms)",
                        entry.FullName,
                        caseWatch.ElapsedMilliseconds));
                }
                catch (TargetInvocationException tie)
                {
                    caseWatch.Stop();
                    failed++;
                    Exception inner = tie.InnerException ?? tie;
                    Console.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "[FAIL] {0} ({1} ms): {2}",
                        entry.FullName,
                        caseWatch.ElapsedMilliseconds,
                        inner.Message));
                    if (!(inner is TestFailureException))
                    {
                        Console.WriteLine(inner.ToString());
                    }
                }
                catch (Exception ex)
                {
                    caseWatch.Stop();
                    failed++;
                    Console.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "[FAIL] {0} ({1} ms): {2}",
                        entry.FullName,
                        caseWatch.ElapsedMilliseconds,
                        ex.Message));
                    Console.WriteLine(ex.ToString());
                }
            }

            totalWatch.Stop();
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "Summary: {0} passed, {1} failed, {2} total ({3} ms)",
                passed,
                failed,
                tests.Count,
                totalWatch.ElapsedMilliseconds));

            return failed == 0 ? 0 : 1;
        }

        private static List<TestCaseEntry> DiscoverTests(string filter)
        {
            List<TestCaseEntry> entries = new List<TestCaseEntry>();
            Type[] types = Assembly.GetExecutingAssembly().GetTypes();
            Array.Sort(types, CompareTypesByName);

            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                MethodInfo[] methods = t.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                Array.Sort(methods, CompareMethodsByName);

                for (int j = 0; j < methods.Length; j++)
                {
                    MethodInfo m = methods[j];
                    object[] attrs = m.GetCustomAttributes(typeof(TestAttribute), false);
                    if (attrs != null && attrs.Length > 0 && m.GetParameters().Length == 0)
                    {
                        TestCaseEntry entry = new TestCaseEntry(t, m);
                        if (string.IsNullOrEmpty(filter) ||
                            entry.FullName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            entries.Add(entry);
                        }
                    }
                }
            }

            return entries;
        }

        private static int CompareTypesByName(Type a, Type b)
        {
            return string.CompareOrdinal(a.FullName, b.FullName);
        }

        private static int CompareMethodsByName(MethodInfo a, MethodInfo b)
        {
            return string.CompareOrdinal(a.Name, b.Name);
        }
    }
}
