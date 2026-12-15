using System;
using System.Globalization;
using System.IO;

namespace Era.M1.Vm
{
    public static class BuiltinPrint
    {
        public static string FormatNumber(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return value.ToString(CultureInfo.InvariantCulture);
            }

            if (value == 0.0)
            {
                value = 0.0;
            }

            if (Math.Abs(value) < 1e15 && Math.Floor(value) == value)
            {
                return ((long)value).ToString(CultureInfo.InvariantCulture);
            }

            return value.ToString("G15", CultureInfo.InvariantCulture);
        }

        public static string FormatInt32(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        public static string FormatInt64(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        public static string FormatFloat(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return value.ToString(CultureInfo.InvariantCulture);
            }

            if (value == 0.0f)
            {
                return "0";
            }

            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        public static void PrintNumber(double value, TextWriter writer)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            writer.WriteLine(FormatNumber(value));
        }

        public static void PrintInt32(int value, TextWriter writer)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            writer.WriteLine(FormatInt32(value));
        }

        public static void PrintInt64(long value, TextWriter writer)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            writer.WriteLine(FormatInt64(value));
        }

        public static void PrintFloat(float value, TextWriter writer)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            writer.WriteLine(FormatFloat(value));
        }

        public static void PrintBool(bool value, TextWriter writer)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            writer.WriteLine(value ? "true" : "false");
        }

        public static string FormatChar(int value)
        {
            return ((char)(value & 0xFFFF)).ToString();
        }

        public static void PrintChar(int value, TextWriter writer)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            writer.WriteLine((char)(value & 0xFFFF));
        }

        public static void PrintText(string value, TextWriter writer)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            writer.WriteLine(value ?? "null");
        }
    }
}
