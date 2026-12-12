using System;
using System.Globalization;
using System.Text;

namespace Era.Ude.Desktop
{
    // Pure helpers for line-number gutter text, cursor coordinates, and sample snippets.
    public static class EditorHelper
    {
        public const string DefaultSampleCode =
            "// ERA Milestone 1 Sample\r\n" +
            "function add using A and B returns number.\r\n" +
            "    return A + B.\r\n" +
            "\r\n" +
            "function main.\r\n" +
            "    total = add(15, 27).\r\n" +
            "    print total.\r\n";

        public static string BuildLineNumbersText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "1";
            }

            int lines = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    lines++;
                }
            }

            var sb = new StringBuilder(lines * 4);
            for (int line = 1; line <= lines; line++)
            {
                if (line > 1)
                {
                    sb.Append('\n');
                }
                sb.Append(line.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static int ComputeCharOffset(string text, int targetLine, int targetColumn)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            int line = Math.Max(1, targetLine);
            int col = Math.Max(1, targetColumn);

            int curLine = 1;
            int idx = 0;
            while (idx < text.Length && curLine < line)
            {
                if (text[idx] == '\n')
                {
                    curLine++;
                }
                idx++;
            }

            int offset = idx + (col - 1);
            if (offset > text.Length)
            {
                offset = text.Length;
            }
            return offset;
        }

        public static void GetLineColumn(string text, int caretIndex, out int line, out int column)
        {
            line = 1;
            column = 1;
            if (string.IsNullOrEmpty(text) || caretIndex <= 0)
            {
                return;
            }

            int limit = Math.Min(caretIndex, text.Length);
            for (int i = 0; i < limit; i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                    column = 1;
                }
                else if (text[i] != '\r')
                {
                    column++;
                }
            }
        }
    }
}
