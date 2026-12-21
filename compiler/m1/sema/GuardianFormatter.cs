using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Era.M1.Compiler.Lexer;

namespace Era.M1.Compiler.Sema
{
    public static class GuardianFormatter
    {
        public static string Format(
            Diagnostic diagnostic,
            string primaryFilePath,
            string primarySourceText,
            DiagnosticSeverity effectiveSeverity)
        {
            return Format(diagnostic, primaryFilePath, primarySourceText, effectiveSeverity, null);
        }

        public static string Format(
            Diagnostic diagnostic,
            string primaryFilePath,
            string primarySourceText,
            DiagnosticSeverity effectiveSeverity,
            Dictionary<string, string[]> lineCache)
        {
            if (diagnostic == null)
            {
                return string.Empty;
            }

            string file = string.IsNullOrEmpty(diagnostic.Span.File) ? "<input>" : diagnostic.Span.File;
            int line = diagnostic.Span.Line > 0 ? diagnostic.Span.Line : 1;
            int col = diagnostic.Span.Column > 0 ? diagnostic.Span.Column : 1;
            string level = effectiveSeverity == DiagnosticSeverity.Warning ? "warning" : "error";

            var sb = new StringBuilder();
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "{0}:{1}:{2}  {3}: {4}",
                file,
                line,
                col,
                level,
                diagnostic.Message);

            string sourceLine = TryGetSourceLine(diagnostic.Span, primaryFilePath, primarySourceText, lineCache);
            if (sourceLine != null)
            {
                sb.AppendLine();
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "    {0} |  {1}",
                    diagnostic.Span.Line,
                    sourceLine);
            }

            if (!string.IsNullOrEmpty(diagnostic.Hint))
            {
                sb.AppendLine();
                sb.Append(diagnostic.Hint);
            }

            return sb.ToString();
        }

        private static string TryGetSourceLine(
            SourceSpan span,
            string primaryFilePath,
            string primarySourceText,
            Dictionary<string, string[]> lineCache)
        {
            if (span.Line < 1)
            {
                return null;
            }

            string[] lines = null;
            if (primarySourceText != null && PathsMatch(span.File, primaryFilePath))
            {
                string cacheKey = primaryFilePath ?? string.Empty;
                if (lineCache != null)
                {
                    if (!lineCache.TryGetValue(cacheKey, out lines))
                    {
                        lines = SplitLines(primarySourceText);
                        lineCache[cacheKey] = lines;
                    }
                }
                else
                {
                    lines = SplitLines(primarySourceText);
                }
            }
            else if (!string.IsNullOrEmpty(span.File))
            {
                if (lineCache != null && lineCache.TryGetValue(span.File, out lines))
                {
                    // Cached (may be null if unreadable).
                }
                else
                {
                    lines = TryReadFileLines(span.File);
                    if (lineCache != null)
                    {
                        lineCache[span.File] = lines;
                    }
                }
            }

            if (lines == null || span.Line > lines.Length)
            {
                return null;
            }

            return lines[span.Line - 1];
        }

        private static bool PathsMatch(string spanFile, string primaryFilePath)
        {
            if (string.IsNullOrEmpty(spanFile) || string.IsNullOrEmpty(primaryFilePath))
            {
                return string.Equals(spanFile ?? string.Empty, primaryFilePath ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }

            if (string.Equals(spanFile, primaryFilePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string fullSpan = TryGetFullPath(spanFile);
            string fullPrimary = TryGetFullPath(primaryFilePath);
            if (fullSpan != null && fullPrimary != null)
            {
                return string.Equals(fullSpan, fullPrimary, StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        private static string TryGetFullPath(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
            catch (PathTooLongException)
            {
                return null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static string[] TryReadFileLines(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }
                string text = File.ReadAllText(path, Encoding.UTF8);
                return SplitLines(text);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
            catch (PathTooLongException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static string[] SplitLines(string text)
        {
            if (text == null)
            {
                return new string[0];
            }

            var result = new List<string>();
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r')
                {
                    result.Add(text.Substring(start, i - start));
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }
                    start = i + 1;
                }
                else if (ch == '\n')
                {
                    result.Add(text.Substring(start, i - start));
                    start = i + 1;
                }
            }
            result.Add(text.Substring(start));
            return result.ToArray();
        }
    }
}
