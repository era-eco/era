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

        public static void PrintNumber(double value, TextWriter writer)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            writer.WriteLine(FormatNumber(value));
        }

        public static void PrintBool(bool value, TextWriter writer)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            writer.WriteLine(value ? "true" : "false");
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
