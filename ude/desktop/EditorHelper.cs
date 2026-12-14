using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Era.Ude.Desktop
{
    // Pure helpers for line-number gutter text, cursor coordinates, breadcrumbs, status text, and sample snippets.
    public static class EditorHelper
    {
        public const double MinFontSize = 11.0;
        public const double MaxFontSize = 18.0;
        public const double DefaultFontSize = 14.0;

        public const string DefaultSampleCode =
            "// ERA v0.2.0 Sample\r\n" +
            "// Tip: import standard library modules with: use Math\r\n" +
            "function add using int a and int b returns int {\r\n" +
            "    return a + b;\r\n" +
            "}\r\n" +
            "\r\n" +
            "function main {\r\n" +
            "    int total = add using 15 and 27;\r\n" +
            "    long big = 3000000000L;\r\n" +
            "    float ratio = 0.5f;\r\n" +
            "    double exact = ratio + 1.5;\r\n" +
            "    bool ready = big > 0L && exact > 1.0;\r\n" +
            "    List of String tags = new List of String;\r\n" +
            "    tags.add using \"ERA\";\r\n" +
            "    loop int i = 0; i < tags.size; i++ {\r\n" +
            "        if ready {\r\n" +
            "            print tags.get(i), total;\r\n" +
            "        }\r\n" +
            "    }\r\n" +
            "}\r\n";

        public const string EdkSampleCode =
            "// ERA EDK v0.3.0 Showcase\r\n" +
            "use era.base.*\r\n" +
            "use era.data\r\n" +
            "use era.security\r\n" +
            "use era.logging\r\n" +
            "use era.compiler\r\n" +
            "\r\n" +
            "type Main {\r\n" +
            "    function main {\r\n" +
            "        Logger log = Logger.getLogger(\"demo\");\r\n" +
            "        log.info(\"Starting ERA EDK v0.3.0 showcase\");\r\n" +
            "\r\n" +
            "        JsonValue payload = Json.parse(\"{\\\"sdk\\\":\\\"ERA EDK\\\",\\\"version\\\":\\\"0.3.0\\\"}\");\r\n" +
            "        print payload.get(\"sdk\").asString(), payload.get(\"version\").asString();\r\n" +
            "\r\n" +
            "        String digest = Hash.sha256(\"era-0.3.0\");\r\n" +
            "        print \"sha256=\" + digest;\r\n" +
            "\r\n" +
            "        SimpleEraFileObject srcObj = SimpleEraFileObject.fromSource(\"Hello.era\", \"print 42;\");\r\n" +
            "        print srcObj.getName(), srcObj.lineCount();\r\n" +
            "    }\r\n" +
            "}\r\n";

        public static double ClampFontSize(double size)
        {
            if (size < MinFontSize)
            {
                return MinFontSize;
            }
            if (size > MaxFontSize)
            {
                return MaxFontSize;
            }
            return size;
        }

        public static string FormatStatusRight(int line, int column, SyntaxThemeKind syntaxTheme, UiColorMode colorMode)
        {
            int safeLine = line > 0 ? line : 1;
            int safeCol = column > 0 ? column : 1;
            return string.Format(
                CultureInfo.InvariantCulture,
                "Ln {0}, Col {1} \u2022 UTF-8 \u2022 .erab v1.3 \u2022 Theme: {2} ({3})",
                safeLine,
                safeCol,
                ThemeManager.GetDisplayName(syntaxTheme),
                ThemeManager.GetModeName(colorMode));
        }

        public static List<string> BuildBreadcrumbSegments(string workspaceRoot, string filePath, bool isReadOnlyEdk, string activeSymbol)
        {
            var segments = new List<string>();
            string workspaceName = "Workspace";
            if (!string.IsNullOrEmpty(workspaceRoot))
            {
                string trimmedRoot = workspaceRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string dirName = Path.GetFileName(trimmedRoot);
                if (!string.IsNullOrEmpty(dirName))
                {
                    workspaceName = dirName;
                }
            }

            if (string.IsNullOrEmpty(filePath))
            {
                segments.Add(workspaceName);
                segments.Add("<untitled.era>");
            }
            else if (isReadOnlyEdk)
            {
                segments.Add("External Libraries");
                segments.Add("< ERA EDK 0.3 >");
                string parentDir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(parentDir))
                {
                    string modName = Path.GetFileName(parentDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (!string.IsNullOrEmpty(modName))
                    {
                        segments.Add(modName);
                    }
                }
                segments.Add(Path.GetFileName(filePath) + " [RO]");
            }
            else
            {
                string fullRoot = string.IsNullOrEmpty(workspaceRoot)
                    ? string.Empty
                    : Path.GetFullPath(workspaceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string fullPath = filePath;
                try
                {
                    fullPath = Path.GetFullPath(filePath);
                }
                catch (Exception)
                {
                    fullPath = filePath;
                }

                if (!string.IsNullOrEmpty(fullRoot) &&
                    fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    segments.Add(workspaceName);
                    string rel = fullPath.Substring(fullRoot.Length + 1);
                    string[] parts = rel.Split(new char[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < parts.Length; i++)
                    {
                        segments.Add(parts[i]);
                    }
                }
                else
                {
                    string parentDir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        string parentName = Path.GetFileName(parentDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        if (!string.IsNullOrEmpty(parentName))
                        {
                            segments.Add(parentName);
                        }
                    }
                    segments.Add(Path.GetFileName(fullPath));
                }
            }

            if (!string.IsNullOrEmpty(activeSymbol))
            {
                segments.Add(activeSymbol);
            }

            return segments;
        }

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
