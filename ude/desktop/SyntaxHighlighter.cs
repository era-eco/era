using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Era.Ude.Desktop
{
    public enum HighlightCategory
    {
        Plain = 0,
        Keyword = 1,
        Type = 2,
        String = 3,
        Number = 4,
        Function = 5,
        Comment = 6,
        Operator = 7
    }

    public sealed class HighlightedSpan
    {
        public int Start { get; private set; }
        public int Length { get; private set; }
        public HighlightCategory Category { get; private set; }

        public HighlightedSpan(int start, int length, HighlightCategory category)
        {
            Start = start;
            Length = length;
            Category = category;
        }
    }

    public static class SyntaxHighlighter
    {
        private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "function",
            "using",
            "and",
            "returns",
            "return",
            "print",
            "int",
            "long",
            "float",
            "double",
            "bool",
            "void",
            "end",
            "true",
            "false",
            "if",
            "else",
            "loop",
            "for",
            "while",
            "break",
            "continue",
            "type",
            "interface",
            "implements",
            "extends",
            "abstract",
            "override",
            "super",
            "final",
            "match",
            "enum",
            "public",
            "private",
            "protected",
            "is",
            "as",
            "set",
            "new",
            "null",
            "use",
            "static",
            "const",
            "try",
            "catch",
            "finally",
            "throw",
            "throws",
            "fail",
            "of",
            "byte",
            "short",
            "char"
        };

        private static readonly HashSet<string> StrictKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "function",
            "using",
            "and",
            "returns",
            "return",
            "print",
            "int",
            "long",
            "float",
            "double",
            "bool",
            "void",
            "end",
            "true",
            "false",
            "if",
            "else",
            "loop",
            "for",
            "while",
            "break",
            "continue",
            "type",
            "interface",
            "implements",
            "extends",
            "abstract",
            "override",
            "super",
            "final",
            "match",
            "enum",
            "public",
            "private",
            "protected",
            "set",
            "new",
            "null",
            "use",
            "static",
            "const",
            "try",
            "catch",
            "finally",
            "throw",
            "throws",
            "fail",
            "byte",
            "short",
            "char"
        };

        private static readonly HashSet<string> BuiltInTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "String",
            "Integer",
            "Boolean",
            "Map",
            "List",
            "Set",
            "Logger",
            "LogLevel",
            "Json",
            "JsonValue",
            "Csv",
            "Hash",
            "Base64",
            "Uuid",
            "SecureRandom",
            "Http",
            "Collections",
            "Stream",
            "Math",
            "Io",
            "System",
            "Regex",
            "Convert",
            "Time",
            "DateTime",
            "Optional",
            "Stack",
            "StringBuilder"
        };

        public static List<HighlightedSpan> HighlightToSpans(string sourceText)
        {
            var spans = new List<HighlightedSpan>();
            if (string.IsNullOrEmpty(sourceText))
            {
                return spans;
            }

            int len = sourceText.Length;
            int pos = 0;
            bool expectFunctionName = false;
            bool expectTypeName = false;

            while (pos < len)
            {
                char ch = sourceText[pos];
                char next = (pos + 1 < len) ? sourceText[pos + 1] : '\0';

                // Line comment: // ... (up to newline, preserving newline in Plain)
                if (ch == '/' && next == '/')
                {
                    int start = pos;
                    pos += 2;
                    while (pos < len && sourceText[pos] != '\r' && sourceText[pos] != '\n')
                    {
                        pos++;
                    }
                    AddSpan(spans, start, pos - start, HighlightCategory.Comment);
                    continue;
                }

                // Block comment: /* ... */ (handles unterminated cleanly at EOF)
                if (ch == '/' && next == '*')
                {
                    int start = pos;
                    pos += 2;
                    while (pos < len)
                    {
                        if (sourceText[pos] == '*' && (pos + 1 < len) && sourceText[pos + 1] == '/')
                        {
                            pos += 2;
                            break;
                        }
                        if (sourceText[pos] == '\r' || sourceText[pos] == '\n')
                        {
                            expectFunctionName = false;
                            expectTypeName = false;
                        }
                        pos++;
                    }
                    AddSpan(spans, start, pos - start, HighlightCategory.Comment);
                    continue;
                }

                // String literal: "..." (handles escapes & unterminated strings cleanly)
                if (ch == '"')
                {
                    expectFunctionName = false;
                    expectTypeName = false;
                    int start = pos;
                    pos++;
                    while (pos < len)
                    {
                        char sc = sourceText[pos];
                        if (sc == '"')
                        {
                            pos++;
                            break;
                        }
                        if (sc == '\r' || sc == '\n')
                        {
                            break;
                        }
                        if (sc == '\\')
                        {
                            pos++;
                            if (pos < len && sourceText[pos] != '\r' && sourceText[pos] != '\n')
                            {
                                pos++;
                            }
                            continue;
                        }
                        pos++;
                    }
                    AddSpan(spans, start, pos - start, HighlightCategory.String);
                    continue;
                }

                // Number literal: int, long, float, double (aligned with Era.M1.Compiler.Lexer)
                if (IsDigit(ch))
                {
                    expectFunctionName = false;
                    expectTypeName = false;
                    int start = pos;
                    while (pos < len && IsDigit(sourceText[pos]))
                    {
                        pos++;
                    }

                    // Dot-disambiguation invariant: consume '.' only when followed by a digit.
                    if (pos < len && sourceText[pos] == '.' && (pos + 1 < len) && IsDigit(sourceText[pos + 1]))
                    {
                        pos++;
                        while (pos < len && IsDigit(sourceText[pos]))
                        {
                            pos++;
                        }
                    }

                    // Optional scientific exponent
                    if (pos < len && (sourceText[pos] == 'e' || sourceText[pos] == 'E'))
                    {
                        char expNext = (pos + 1 < len) ? sourceText[pos + 1] : '\0';
                        char expAfter = (pos + 2 < len) ? sourceText[pos + 2] : '\0';
                        if (IsDigit(expNext) || ((expNext == '+' || expNext == '-') && IsDigit(expAfter)))
                        {
                            pos++;
                            if (pos < len && (sourceText[pos] == '+' || sourceText[pos] == '-'))
                            {
                                pos++;
                            }
                            while (pos < len && IsDigit(sourceText[pos]))
                            {
                                pos++;
                            }
                        }
                    }

                    // Optional numeric suffix: L/l, f/F, d/D (when not followed by identifier chars)
                    if (pos < len && IsNumberSuffix(sourceText[pos]))
                    {
                        char afterSuffix = (pos + 1 < len) ? sourceText[pos + 1] : '\0';
                        if (!IsIdentPart(afterSuffix))
                        {
                            pos++;
                        }
                    }

                    AddSpan(spans, start, pos - start, HighlightCategory.Number);
                    continue;
                }

                // Identifier, Keyword, Type, or Function
                if (IsIdentStart(ch))
                {
                    int start = pos;
                    pos++;
                    while (pos < len && IsIdentPart(sourceText[pos]))
                    {
                        pos++;
                    }

                    string ident = sourceText.Substring(start, pos - start);
                    HighlightCategory category = ClassifyIdentifier(
                        sourceText,
                        ident,
                        pos,
                        ref expectFunctionName,
                        ref expectTypeName);

                    AddSpan(spans, start, pos - start, category);
                    continue;
                }

                // Two-character operators
                if (IsTwoCharOperator(ch, next))
                {
                    expectFunctionName = false;
                    expectTypeName = false;
                    AddSpan(spans, pos, 2, HighlightCategory.Operator);
                    pos += 2;
                    continue;
                }

                // Single-character operators
                if (IsSingleCharOperator(ch))
                {
                    expectFunctionName = false;
                    expectTypeName = false;
                    AddSpan(spans, pos, 1, HighlightCategory.Operator);
                    pos++;
                    continue;
                }

                // Horizontal whitespace keeps declaration context intact; newlines/punctuation clear it
                if (ch != ' ' && ch != '\t' && ch != '\f')
                {
                    expectFunctionName = false;
                    expectTypeName = false;
                }

                AddSpan(spans, pos, 1, HighlightCategory.Plain);
                pos++;
            }

            return spans;
        }

        public static void ApplyHighlighting(
            TextBlock targetTextBlock,
            string sourceText,
            SyntaxPalette syntaxPalette,
            UiPalette uiPalette)
        {
            if (targetTextBlock == null)
            {
                return;
            }

            targetTextBlock.Inlines.Clear();
            if (string.IsNullOrEmpty(sourceText))
            {
                return;
            }

            SyntaxPalette syn = syntaxPalette ?? ThemeManager.GetSyntaxPalette(SyntaxThemeKind.EraNeon);
            UiPalette ui = uiPalette ?? ThemeManager.GetUiPalette(UiColorMode.Dark);
            List<HighlightedSpan> spans = HighlightToSpans(sourceText);

            int count = spans.Count;
            int idx = 0;
            while (idx < count)
            {
                HighlightCategory category = spans[idx].Category;
                int runStart = spans[idx].Start;
                int runLength = spans[idx].Length;
                idx++;

                while (idx < count && spans[idx].Category == category && spans[idx].Start == runStart + runLength)
                {
                    runLength += spans[idx].Length;
                    idx++;
                }

                string segment = sourceText.Substring(runStart, runLength);
                var run = new Run(segment);
                run.Foreground = ResolveBrush(category, syn, ui);
                if (category == HighlightCategory.Comment)
                {
                    run.FontStyle = FontStyles.Italic;
                }
                else if (category == HighlightCategory.Keyword)
                {
                    run.FontWeight = FontWeights.SemiBold;
                }

                targetTextBlock.Inlines.Add(run);
            }
        }

        private static HighlightCategory ClassifyIdentifier(
            string sourceText,
            string ident,
            int endPos,
            ref bool expectFunctionName,
            ref bool expectTypeName)
        {
            if (expectFunctionName)
            {
                expectFunctionName = false;
                expectTypeName = false;
                if (!StrictKeywords.Contains(ident))
                {
                    return HighlightCategory.Function;
                }
                return HighlightCategory.Keyword;
            }

            if (expectTypeName)
            {
                expectTypeName = false;
                if (!StrictKeywords.Contains(ident))
                {
                    return HighlightCategory.Type;
                }
                return HighlightCategory.Keyword;
            }

            if (Keywords.Contains(ident))
            {
                if (string.Equals(ident, "function", StringComparison.Ordinal))
                {
                    expectFunctionName = true;
                }
                else if (string.Equals(ident, "type", StringComparison.Ordinal) ||
                         string.Equals(ident, "new", StringComparison.Ordinal) ||
                         string.Equals(ident, "of", StringComparison.Ordinal))
                {
                    expectTypeName = true;
                }
                return HighlightCategory.Keyword;
            }

            bool isImmediateCall = endPos < sourceText.Length && sourceText[endPos] == '(';
            if (isImmediateCall)
            {
                return HighlightCategory.Function;
            }

            if (BuiltInTypes.Contains(ident) || IsUpperAscii(ident[0]))
            {
                return HighlightCategory.Type;
            }

            if (IsFollowedByUsingKeyword(sourceText, endPos) ||
                IsBareMemberCall(sourceText, endPos - ident.Length, endPos))
            {
                return HighlightCategory.Function;
            }

            if (string.Equals(ident, "to", StringComparison.Ordinal) &&
                IsContextualRangeTo(sourceText, endPos - ident.Length, endPos))
            {
                return HighlightCategory.Keyword;
            }

            if (string.Equals(ident, "it", StringComparison.Ordinal) &&
                IsContextualImplicitIt(sourceText, endPos - ident.Length, endPos))
            {
                return HighlightCategory.Keyword;
            }

            return HighlightCategory.Plain;
        }

        private static bool IsContextualRangeTo(string sourceText, int identStart, int endPos)
        {
            int leftIdx = identStart - 1;
            int leftSpaces = 0;
            while (leftIdx >= 0 && (sourceText[leftIdx] == ' ' || sourceText[leftIdx] == '\t'))
            {
                leftIdx--;
                leftSpaces++;
            }

            if (leftSpaces == 0 || leftIdx < 0)
            {
                return false;
            }

            char leftCh = sourceText[leftIdx];
            if (!IsDigit(leftCh) && !IsIdentPart(leftCh) && leftCh != ')' && leftCh != ']')
            {
                return false;
            }

            if (IsIdentPart(leftCh))
            {
                int wStart = leftIdx;
                while (wStart > 0 && IsIdentPart(sourceText[wStart - 1]))
                {
                    wStart--;
                }
                string prevWord = sourceText.Substring(wStart, leftIdx - wStart + 1);
                if (StrictKeywords.Contains(prevWord) ||
                    string.Equals(prevWord, "of", StringComparison.Ordinal) ||
                    string.Equals(prevWord, "String", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            int len = sourceText.Length;
            int rightIdx = endPos;
            int rightSpaces = 0;
            while (rightIdx < len && (sourceText[rightIdx] == ' ' || sourceText[rightIdx] == '\t'))
            {
                rightIdx++;
                rightSpaces++;
            }

            if (rightSpaces == 0 || rightIdx >= len)
            {
                return false;
            }

            char rightCh = sourceText[rightIdx];
            if (IsDigit(rightCh) || rightCh == '(' || rightCh == '"' || rightCh == '-' || rightCh == '!' || rightCh == '[')
            {
                return true;
            }

            if (IsIdentStart(rightCh))
            {
                int wEnd = rightIdx + 1;
                while (wEnd < len && IsIdentPart(sourceText[wEnd]))
                {
                    wEnd++;
                }
                string nextWord = sourceText.Substring(rightIdx, wEnd - rightIdx);
                if (string.Equals(nextWord, "and", StringComparison.Ordinal) ||
                    string.Equals(nextWord, "returns", StringComparison.Ordinal) ||
                    string.Equals(nextWord, "using", StringComparison.Ordinal) ||
                    string.Equals(nextWord, "else", StringComparison.Ordinal))
                {
                    return false;
                }
                return true;
            }

            return false;
        }

        private static bool IsContextualImplicitIt(string sourceText, int identStart, int endPos)
        {
            if (identStart > 0 && sourceText[identStart - 1] == '.')
            {
                return false;
            }

            int leftIdx = identStart - 1;
            while (leftIdx >= 0 && (sourceText[leftIdx] == ' ' || sourceText[leftIdx] == '\t'))
            {
                leftIdx--;
            }

            if (leftIdx >= 0 && IsIdentPart(sourceText[leftIdx]))
            {
                int wStart = leftIdx;
                while (wStart > 0 && IsIdentPart(sourceText[wStart - 1]))
                {
                    wStart--;
                }
                string prevWord = sourceText.Substring(wStart, leftIdx - wStart + 1);
                if (StrictKeywords.Contains(prevWord) ||
                    string.Equals(prevWord, "of", StringComparison.Ordinal) ||
                    string.Equals(prevWord, "String", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            int len = sourceText.Length;
            int rightIdx = endPos;
            while (rightIdx < len && (sourceText[rightIdx] == ' ' || sourceText[rightIdx] == '\t'))
            {
                rightIdx++;
            }

            if (rightIdx < len)
            {
                char rightCh = sourceText[rightIdx];
                if (rightCh == '(')
                {
                    return false;
                }
                if (rightCh == '=')
                {
                    char afterEq = (rightIdx + 1 < len) ? sourceText[rightIdx + 1] : '\0';
                    if (afterEq != '=' && afterEq != '>')
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool IsBareMemberCall(string sourceText, int identStart, int pos)
        {
            if (identStart <= 0 || sourceText[identStart - 1] != '.')
            {
                return false;
            }

            int len = sourceText.Length;
            int idx = pos;
            int spaces = 0;
            while (idx < len && (sourceText[idx] == ' ' || sourceText[idx] == '\t'))
            {
                idx++;
                spaces++;
            }

            if (spaces == 0 || idx >= len)
            {
                return false;
            }

            char ch = sourceText[idx];
            return ch == '"' || IsDigit(ch) || IsIdentStart(ch);
        }

        private static bool IsFollowedByUsingKeyword(string sourceText, int pos)
        {
            int len = sourceText.Length;
            int idx = pos;
            int spaces = 0;
            while (idx < len && (sourceText[idx] == ' ' || sourceText[idx] == '\t'))
            {
                idx++;
                spaces++;
            }

            if (spaces == 0 || idx + 5 > len)
            {
                return false;
            }

            if (sourceText[idx] == 'u' &&
                sourceText[idx + 1] == 's' &&
                sourceText[idx + 2] == 'i' &&
                sourceText[idx + 3] == 'n' &&
                sourceText[idx + 4] == 'g')
            {
                int after = idx + 5;
                return after >= len || !IsIdentPart(sourceText[after]);
            }

            return false;
        }

        private static void AddSpan(List<HighlightedSpan> spans, int start, int length, HighlightCategory category)
        {
            if (length <= 0)
            {
                return;
            }

            if (category == HighlightCategory.Plain && spans.Count > 0)
            {
                HighlightedSpan prev = spans[spans.Count - 1];
                if (prev.Category == HighlightCategory.Plain && prev.Start + prev.Length == start)
                {
                    spans[spans.Count - 1] = new HighlightedSpan(prev.Start, prev.Length + length, HighlightCategory.Plain);
                    return;
                }
            }

            spans.Add(new HighlightedSpan(start, length, category));
        }

        private static Brush ResolveBrush(HighlightCategory category, SyntaxPalette syn, UiPalette ui)
        {
            switch (category)
            {
                case HighlightCategory.Keyword:
                    return syn.Keyword;
                case HighlightCategory.Type:
                    return syn.Type;
                case HighlightCategory.String:
                    return syn.String;
                case HighlightCategory.Number:
                    return syn.Number;
                case HighlightCategory.Function:
                    return syn.Function;
                case HighlightCategory.Comment:
                    return syn.Comment;
                case HighlightCategory.Operator:
                    return syn.Operator;
                case HighlightCategory.Plain:
                default:
                    return ui.Text;
            }
        }

        private static bool IsTwoCharOperator(char ch, char next)
        {
            if (ch == '+' && next == '+') return true;
            if (ch == '-' && (next == '-' || next == '>')) return true;
            if (ch == '=' && (next == '=' || next == '>')) return true;
            if (ch == '!' && next == '=') return true;
            if (ch == '<' && next == '=') return true;
            if (ch == '>' && next == '=') return true;
            if (ch == '&' && next == '&') return true;
            if (ch == '|' && next == '|') return true;
            return false;
        }

        private static bool IsSingleCharOperator(char ch)
        {
            return ch == '+'
                || ch == '-'
                || ch == '*'
                || ch == '/'
                || ch == '%'
                || ch == '='
                || ch == '!'
                || ch == '<'
                || ch == '>'
                || ch == '?'
                || ch == ':';
        }

        private static bool IsDigit(char ch)
        {
            return ch >= '0' && ch <= '9';
        }

        private static bool IsUpperAscii(char ch)
        {
            return ch >= 'A' && ch <= 'Z';
        }

        private static bool IsIdentStart(char ch)
        {
            return (ch >= 'A' && ch <= 'Z')
                || (ch >= 'a' && ch <= 'z')
                || ch == '_';
        }

        private static bool IsIdentPart(char ch)
        {
            return IsIdentStart(ch) || IsDigit(ch);
        }

        private static bool IsNumberSuffix(char ch)
        {
            return ch == 'L' || ch == 'l'
                || ch == 'f' || ch == 'F'
                || ch == 'd' || ch == 'D';
        }
    }
}
