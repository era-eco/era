using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Era.Ude.Desktop
{
    public sealed class EditorEditResult
    {
        public bool Handled { get; private set; }
        public string Text { get; private set; }
        public int CaretIndex { get; private set; }

        public EditorEditResult(bool handled, string text, int caretIndex)
        {
            Handled = handled;
            Text = text ?? string.Empty;
            CaretIndex = caretIndex;
        }
    }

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

        public static EditorEditResult ComputeTabEdit(string text, int selectionStart, int selectionLength, bool unindent)
        {
            string source = text ?? string.Empty;
            int start = Math.Max(0, Math.Min(selectionStart, source.Length));
            int len = Math.Max(0, Math.Min(selectionLength, source.Length - start));
            const string TabSpaces = "    ";

            if (len == 0 && !unindent)
            {
                string updated = source.Substring(0, start) + TabSpaces + source.Substring(start);
                return new EditorEditResult(true, updated, start + TabSpaces.Length);
            }

            if (len == 0 && unindent)
            {
                int lineStart = FindLineStart(source, start);
                int removeCount = CountIndentToRemove(source, lineStart);
                if (removeCount == 0)
                {
                    return new EditorEditResult(true, source, start);
                }
                string updated = source.Substring(0, lineStart) + source.Substring(lineStart + removeCount);
                int newCaret = Math.Max(lineStart, start - removeCount);
                return new EditorEditResult(true, updated, newCaret);
            }

            int blockStart = FindLineStart(source, start);
            int endIdx = start + len;
            int blockEnd = endIdx;
            if (endIdx > blockStart && source[endIdx - 1] == '\n')
            {
                blockEnd = endIdx - 1;
            }
            blockEnd = FindLineEnd(source, blockEnd);

            string slice = source.Substring(blockStart, blockEnd - blockStart);
            var sb = new StringBuilder(slice.Length + 32);
            int pos = 0;
            int caretDelta = 0;
            int lineNum = 0;
            while (pos <= slice.Length)
            {
                int nlPos = slice.IndexOf('\n', pos);
                int segEnd = nlPos >= 0 ? nlPos : slice.Length;
                string lineContent = slice.Substring(pos, segEnd - pos);

                if (!unindent)
                {
                    if (lineContent.Length > 0 || segEnd > pos || lineNum == 0)
                    {
                        sb.Append(TabSpaces);
                        sb.Append(lineContent);
                        caretDelta += TabSpaces.Length;
                    }
                    else
                    {
                        sb.Append(lineContent);
                    }
                }
                else
                {
                    int rm = CountIndentToRemove(lineContent, 0);
                    sb.Append(lineContent.Substring(rm));
                    caretDelta -= rm;
                }

                if (nlPos < 0)
                {
                    break;
                }
                sb.Append('\n');
                pos = nlPos + 1;
                lineNum++;
            }

            string resultText = source.Substring(0, blockStart) + sb.ToString() + source.Substring(blockEnd);
            int nextCaret = Math.Max(blockStart, Math.Min(resultText.Length, endIdx + caretDelta));
            return new EditorEditResult(true, resultText, nextCaret);
        }

        public static EditorEditResult ComputeEnterEdit(string text, int selectionStart, int selectionLength)
        {
            string source = text ?? string.Empty;
            int start = Math.Max(0, Math.Min(selectionStart, source.Length));
            int len = Math.Max(0, Math.Min(selectionLength, source.Length - start));
            int afterStart = start + len;

            string nl = source.IndexOf('\n') >= 0 && source.IndexOf("\r\n", StringComparison.Ordinal) < 0 ? "\n" : "\r\n";
            int lineStart = FindLineStart(source, start);
            string baseIndent = ExtractLeadingWhitespace(source, lineStart, start);

            string beforeOnLine = source.Substring(lineStart, start - lineStart).TrimEnd(' ', '\t');
            int lineEnd = FindLineEnd(source, afterStart);
            string afterOnLine = source.Substring(afterStart, lineEnd - afterStart).TrimStart(' ', '\t');

            bool opensBrace = beforeOnLine.EndsWith("{", StringComparison.Ordinal);
            bool closesBraceImmediately = opensBrace && afterOnLine.StartsWith("}", StringComparison.Ordinal);

            if (closesBraceImmediately)
            {
                string innerIndent = baseIndent + "    ";
                string insertion = nl + innerIndent + nl + baseIndent;
                string updated = source.Substring(0, start) + insertion + source.Substring(afterStart);
                return new EditorEditResult(true, updated, start + nl.Length + innerIndent.Length);
            }

            if (opensBrace)
            {
                string innerIndent = baseIndent + "    ";
                string insertion = nl + innerIndent;
                string updated = source.Substring(0, start) + insertion + source.Substring(afterStart);
                return new EditorEditResult(true, updated, start + insertion.Length);
            }

            if (baseIndent.Length > 0)
            {
                string insertion = nl + baseIndent;
                string updated = source.Substring(0, start) + insertion + source.Substring(afterStart);
                return new EditorEditResult(true, updated, start + insertion.Length);
            }

            string plainInsertion = nl;
            string plainUpdated = source.Substring(0, start) + plainInsertion + source.Substring(afterStart);
            return new EditorEditResult(true, plainUpdated, start + plainInsertion.Length);
        }

        public static EditorEditResult ComputeBraceInputEdit(string text, int selectionStart, int selectionLength, char ch)
        {
            string source = text ?? string.Empty;
            int start = Math.Max(0, Math.Min(selectionStart, source.Length));
            int len = Math.Max(0, Math.Min(selectionLength, source.Length - start));
            int afterStart = start + len;

            if (ch == '{')
            {
                if (IsInsideStringOrComment(source, start))
                {
                    return new EditorEditResult(false, source, start);
                }

                if (len > 0)
                {
                    string wrapped = "{" + source.Substring(start, len) + "}";
                    string updatedWrap = source.Substring(0, start) + wrapped + source.Substring(afterStart);
                    return new EditorEditResult(true, updatedWrap, start + wrapped.Length);
                }

                if (afterStart < source.Length)
                {
                    char nextCh = source[afterStart];
                    if (nextCh != '\r' && nextCh != '\n' && nextCh != ' ' && nextCh != '\t' &&
                        nextCh != ')' && nextCh != ']' && nextCh != '}' && nextCh != ',' && nextCh != ';')
                    {
                        return new EditorEditResult(false, source, start);
                    }
                }

                string updatedPair = source.Substring(0, start) + "{}" + source.Substring(afterStart);
                return new EditorEditResult(true, updatedPair, start + 1);
            }

            if (ch == '}' && len == 0 && start < source.Length && source[start] == '}' && !IsInsideStringOrComment(source, start))
            {
                return new EditorEditResult(true, source, start + 1);
            }

            return new EditorEditResult(false, source, start);
        }

        public static EditorEditResult ComputePairBackspaceEdit(string text, int selectionStart, int selectionLength)
        {
            string source = text ?? string.Empty;
            if (selectionLength != 0 || selectionStart <= 0 || selectionStart >= source.Length)
            {
                return new EditorEditResult(false, source, selectionStart);
            }

            if (source[selectionStart - 1] == '{' && source[selectionStart] == '}' && !IsInsideStringOrComment(source, selectionStart))
            {
                string updated = source.Substring(0, selectionStart - 1) + source.Substring(selectionStart + 1);
                return new EditorEditResult(true, updated, selectionStart - 1);
            }

            return new EditorEditResult(false, source, selectionStart);
        }

        private static bool IsInsideStringOrComment(string source, int index)
        {
            bool inString = false;
            bool inLineComment = false;
            bool inBlockComment = false;
            bool escaped = false;
            int limit = Math.Min(index, source.Length);

            for (int i = 0; i < limit; i++)
            {
                char c = source[i];
                char next = (i + 1 < limit) ? source[i + 1] : '\0';

                if (inLineComment)
                {
                    if (c == '\n')
                    {
                        inLineComment = false;
                    }
                    continue;
                }
                if (inBlockComment)
                {
                    if (c == '*' && next == '/')
                    {
                        inBlockComment = false;
                        i++;
                    }
                    continue;
                }
                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                        continue;
                    }
                    if (c == '\\')
                    {
                        escaped = true;
                        continue;
                    }
                    if (c == '"')
                    {
                        inString = false;
                    }
                    else if (c == '\n')
                    {
                        inString = false;
                    }
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }
                else if (c == '/' && next == '/')
                {
                    inLineComment = true;
                    i++;
                }
                else if (c == '/' && next == '*')
                {
                    inBlockComment = true;
                    i++;
                }
            }

            return inString || inLineComment || inBlockComment;
        }

        private static int FindLineStart(string text, int pos)
        {
            int idx = Math.Max(0, Math.Min(pos, text.Length));
            while (idx > 0 && text[idx - 1] != '\n')
            {
                idx--;
            }
            return idx;
        }

        private static int FindLineEnd(string text, int pos)
        {
            int idx = Math.Max(0, Math.Min(pos, text.Length));
            while (idx < text.Length && text[idx] != '\r' && text[idx] != '\n')
            {
                idx++;
            }
            return idx;
        }

        private static string ExtractLeadingWhitespace(string text, int lineStart, int limit)
        {
            int idx = lineStart;
            while (idx < limit && (text[idx] == ' ' || text[idx] == '\t'))
            {
                idx++;
            }
            return text.Substring(lineStart, idx - lineStart);
        }

        private static int CountIndentToRemove(string text, int lineStart)
        {
            if (lineStart >= text.Length)
            {
                return 0;
            }
            if (text[lineStart] == '\t')
            {
                return 1;
            }
            int spaces = 0;
            while (spaces < 4 && (lineStart + spaces) < text.Length && text[lineStart + spaces] == ' ')
            {
                spaces++;
            }
            return spaces;
        }
    }
}
