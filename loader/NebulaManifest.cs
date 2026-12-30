using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Era.M1.Loader
{
    // ------------------------------------------------------------------
    // Era Cosmos / Nebula / Star: manifest, lockfile, index, path and
    // catalog primitives. Pure BCL, C# 5. Shared by erac (module resolution),
    // era (runtime bridge + CLI) and the UDE. No network or process access.
    // ------------------------------------------------------------------

    /// <summary>
    /// Thread-scoped collector for one-line legacy-name notes printed to stderr.
    /// Deduplicates identical notes within a scope and lets tests capture stderr cleanly.
    /// Inside a scope, notes about old file names and keys that 'era cosmos migrate'
    /// can fix are gathered and printed as one line when the scope ends.
    /// </summary>
    public static class CosmosDeprecation
    {
        private const string MigrateSuffix = " (run 'era cosmos migrate')";
        private const string NotePrefix = "note: '";

        [ThreadStatic]
        private static TextWriter _writer;
        [ThreadStatic]
        private static HashSet<string> _emitted;
        [ThreadStatic]
        private static bool _suppress;
        [ThreadStatic]
        private static List<string> _pendingMigrate;

        public static bool HasActiveScope
        {
            get { return _emitted != null; }
        }

        public static IDisposable BeginScope(TextWriter writer)
        {
            return new Scope(writer, false);
        }

        public static IDisposable BeginSuppressScope()
        {
            return new Scope(null, true);
        }

        public static void EmitNote(string message)
        {
            if (string.IsNullOrEmpty(message) || _suppress)
            {
                return;
            }
            if (_pendingMigrate != null && message.EndsWith(MigrateSuffix, StringComparison.Ordinal))
            {
                string oldName = ExtractOldName(message);
                if (!_pendingMigrate.Contains(oldName))
                {
                    _pendingMigrate.Add(oldName);
                }
                return;
            }
            if (_emitted != null && !_emitted.Add(message))
            {
                return;
            }
            TextWriter w = _writer ?? Console.Error;
            if (w != null)
            {
                w.WriteLine(message);
            }
        }

        // "note: 'era.space.json' is now ..." -> "'era.space.json'"
        private static string ExtractOldName(string message)
        {
            if (message.StartsWith(NotePrefix, StringComparison.Ordinal))
            {
                int end = message.IndexOf('\'', NotePrefix.Length);
                if (end > NotePrefix.Length)
                {
                    return message.Substring(NotePrefix.Length - 1, end - NotePrefix.Length + 2);
                }
            }
            return message.Substring(0, message.Length - MigrateSuffix.Length);
        }

        private static void FlushPendingMigrate()
        {
            if (_pendingMigrate == null || _pendingMigrate.Count == 0)
            {
                return;
            }
            string line = "note: older Space names found (" + string.Join(", ", _pendingMigrate.ToArray()) +
                "); run 'era cosmos migrate' to update them";
            _pendingMigrate.Clear();
            TextWriter w = _writer ?? Console.Error;
            if (w != null)
            {
                w.WriteLine(line);
            }
        }

        private sealed class Scope : IDisposable
        {
            private readonly TextWriter _prevWriter;
            private readonly HashSet<string> _prevEmitted;
            private readonly List<string> _prevPendingMigrate;
            private readonly bool _prevSuppress;
            private readonly bool _isSuppressScope;
            private bool _disposed;

            public Scope(TextWriter writer, bool suppress)
            {
                _prevWriter = _writer;
                _prevEmitted = _emitted;
                _prevPendingMigrate = _pendingMigrate;
                _prevSuppress = _suppress;
                _isSuppressScope = suppress;
                if (suppress)
                {
                    _suppress = true;
                }
                else
                {
                    _writer = writer;
                    _emitted = new HashSet<string>(StringComparer.Ordinal);
                    _pendingMigrate = new List<string>();
                    _suppress = false;
                }
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                if (!_isSuppressScope)
                {
                    FlushPendingMigrate();
                }
                _writer = _prevWriter;
                _emitted = _prevEmitted;
                _pendingMigrate = _prevPendingMigrate;
                _suppress = _prevSuppress;
            }
        }
    }

    public class NebulaJsonException : Exception
    {
        public NebulaJsonException(string message)
            : base(message)
        {
        }

        public NebulaJsonException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public class NebulaManifestException : Exception
    {
        public NebulaManifestException(string message)
            : base(message)
        {
        }

        public NebulaManifestException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    /// <summary>
    /// Insertion-ordered JSON object. Parsed objects preserve source order;
    /// serialization writes keys in insertion order (deterministic).
    /// </summary>
    public sealed class NebulaJsonObject
    {
        private readonly List<string> _keys = new List<string>();
        private readonly Dictionary<string, object> _values = new Dictionary<string, object>(StringComparer.Ordinal);

        public int Count
        {
            get { return _keys.Count; }
        }

        public IList<string> Keys
        {
            get { return _keys.AsReadOnly(); }
        }

        public object this[string key]
        {
            get
            {
                object value;
                return _values.TryGetValue(key, out value) ? value : null;
            }
            set
            {
                Set(key, value);
            }
        }

        public void Set(string key, object value)
        {
            if (key == null)
            {
                throw new ArgumentNullException("key");
            }
            if (!_values.ContainsKey(key))
            {
                _keys.Add(key);
            }
            _values[key] = value;
        }

        public bool Remove(string key)
        {
            if (key == null || !_values.ContainsKey(key))
            {
                return false;
            }
            _values.Remove(key);
            _keys.Remove(key);
            return true;
        }

        public bool ContainsKey(string key)
        {
            return key != null && _values.ContainsKey(key);
        }

        public bool TryGetValue(string key, out object value)
        {
            if (key == null)
            {
                value = null;
                return false;
            }
            return _values.TryGetValue(key, out value);
        }

        public string GetString(string key)
        {
            return GetString(key, null);
        }

        public string GetString(string key, string defaultValue)
        {
            object value;
            if (TryGetValue(key, out value) && value is string)
            {
                return (string)value;
            }
            return defaultValue;
        }

        public bool GetBool(string key, bool defaultValue)
        {
            object value;
            if (TryGetValue(key, out value) && value is bool)
            {
                return (bool)value;
            }
            return defaultValue;
        }

        public long GetInt64(string key, long defaultValue)
        {
            object value;
            if (!TryGetValue(key, out value) || value == null)
            {
                return defaultValue;
            }
            if (value is long)
            {
                return (long)value;
            }
            if (value is int)
            {
                return (int)value;
            }
            if (value is double)
            {
                double d = (double)value;
                if (d >= long.MinValue && d <= long.MaxValue && Math.Floor(d) == d)
                {
                    return (long)d;
                }
            }
            return defaultValue;
        }

        public double GetDouble(string key, double defaultValue)
        {
            object value;
            if (!TryGetValue(key, out value) || value == null)
            {
                return defaultValue;
            }
            if (value is double)
            {
                return (double)value;
            }
            if (value is long)
            {
                return (long)value;
            }
            if (value is int)
            {
                return (int)value;
            }
            return defaultValue;
        }

        public NebulaJsonObject GetObject(string key)
        {
            object value;
            if (TryGetValue(key, out value))
            {
                return value as NebulaJsonObject;
            }
            return null;
        }

        public List<object> GetArray(string key)
        {
            object value;
            if (TryGetValue(key, out value))
            {
                return value as List<object>;
            }
            return null;
        }

        /// <summary>Array of strings (non-strings skipped); a single string becomes a one-element list.</summary>
        public List<string> GetStringList(string key)
        {
            var result = new List<string>();
            object value;
            if (!TryGetValue(key, out value) || value == null)
            {
                return result;
            }
            string single = value as string;
            if (single != null)
            {
                result.Add(single);
                return result;
            }
            var list = value as List<object>;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    string s = list[i] as string;
                    if (s != null)
                    {
                        result.Add(s);
                    }
                }
            }
            return result;
        }

        /// <summary>Object whose values are strings (non-string values skipped), sorted ordinally.</summary>
        public SortedDictionary<string, string> GetStringMap(string key)
        {
            var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
            NebulaJsonObject obj = GetObject(key);
            if (obj == null)
            {
                return result;
            }
            for (int i = 0; i < obj._keys.Count; i++)
            {
                string k = obj._keys[i];
                string v = obj._values[k] as string;
                if (v != null)
                {
                    result[k] = v;
                }
            }
            return result;
        }
    }

    /// <summary>
    /// Lightweight JSON parser and deterministic pretty writer.
    /// Objects parse to <see cref="NebulaJsonObject"/>, arrays to List&lt;object&gt;,
    /// integers to long (double when out of range or fractional), plus string/bool/null.
    /// </summary>
    public static class NebulaJson
    {
        private const int MaxDepth = 128;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static object Parse(string text)
        {
            if (text == null)
            {
                throw new NebulaJsonException("JSON text is null.");
            }
            var parser = new Parser(text);
            return parser.ParseDocument();
        }

        public static NebulaJsonObject ParseObject(string text)
        {
            object value = Parse(text);
            var obj = value as NebulaJsonObject;
            if (obj == null)
            {
                throw new NebulaJsonException("Expected a JSON object at the document root.");
            }
            return obj;
        }

        public static NebulaJsonObject ReadObjectFile(string path)
        {
            string text;
            try
            {
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (IOException ex)
            {
                throw new NebulaJsonException("Cannot read '" + path + "': " + ex.Message, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new NebulaJsonException("Cannot read '" + path + "': " + ex.Message, ex);
            }
            try
            {
                return ParseObject(text);
            }
            catch (NebulaJsonException ex)
            {
                throw new NebulaJsonException("Invalid JSON in '" + path + "': " + ex.Message, ex);
            }
        }

        /// <summary>Pretty-prints with two-space indentation and '\n' newlines (no trailing newline).</summary>
        public static string Serialize(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, 0);
            return sb.ToString();
        }

        /// <summary>Writes UTF-8 (no BOM) JSON plus trailing newline, via a temp file and replace.</summary>
        public static void WriteFileAtomic(string path, object value)
        {
            WriteTextAtomic(path, Serialize(value) + "\n");
        }

        public static void WriteTextAtomic(string path, string text)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string tmp = full + ".tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            File.WriteAllText(tmp, text, Utf8NoBom);
            try
            {
                if (File.Exists(full))
                {
                    File.Copy(tmp, full, true);
                    File.Delete(tmp);
                }
                else
                {
                    File.Move(tmp, full);
                }
            }
            finally
            {
                if (File.Exists(tmp))
                {
                    try
                    {
                        File.Delete(tmp);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }

        public static string Quote(string value)
        {
            if (value == null)
            {
                return "null";
            }
            return "\"" + Escape(value) + "\"";
        }

        public static string Escape(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }
            var sb = new StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c == '\u2028' || c == '\u2029')
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            return sb.ToString();
        }

        public static string FormatNumber(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return "null";
            }
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        public static string Sha256Hex(byte[] data)
        {
            if (data == null)
            {
                data = new byte[0];
            }
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(data));
            }
        }

        public static string Sha256HexOfString(string text)
        {
            return Sha256Hex(Utf8NoBom.GetBytes(text ?? string.Empty));
        }

        public static string Sha256HexOfFile(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(fs));
            }
        }

        public static bool IsSha256Hex(string value)
        {
            if (value == null || value.Length != 64)
            {
                return false;
            }
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex)
                {
                    return false;
                }
            }
            return true;
        }

        public static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static void WriteIndent(StringBuilder sb, int depth)
        {
            for (int i = 0; i < depth; i++)
            {
                sb.Append("  ");
            }
        }

        private static void WriteValue(StringBuilder sb, object value, int depth)
        {
            if (depth > MaxDepth)
            {
                throw new NebulaJsonException("JSON nesting too deep.");
            }
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            string s = value as string;
            if (s != null)
            {
                sb.Append(Quote(s));
                return;
            }
            if (value is bool)
            {
                sb.Append((bool)value ? "true" : "false");
                return;
            }
            if (value is int)
            {
                sb.Append(((int)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is long)
            {
                sb.Append(((long)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is double)
            {
                sb.Append(FormatNumber((double)value));
                return;
            }
            if (value is float)
            {
                sb.Append(FormatNumber((float)value));
                return;
            }
            var obj = value as NebulaJsonObject;
            if (obj != null)
            {
                if (obj.Count == 0)
                {
                    sb.Append("{}");
                    return;
                }
                sb.Append("{\n");
                IList<string> keys = obj.Keys;
                for (int i = 0; i < keys.Count; i++)
                {
                    WriteIndent(sb, depth + 1);
                    sb.Append(Quote(keys[i]));
                    sb.Append(": ");
                    WriteValue(sb, obj[keys[i]], depth + 1);
                    if (i + 1 < keys.Count)
                    {
                        sb.Append(',');
                    }
                    sb.Append('\n');
                }
                WriteIndent(sb, depth);
                sb.Append('}');
                return;
            }
            var dict = value as IDictionary;
            if (dict != null)
            {
                var dkeys = new List<string>();
                foreach (object k in dict.Keys)
                {
                    dkeys.Add(Convert.ToString(k, CultureInfo.InvariantCulture));
                }
                dkeys.Sort(StringComparer.Ordinal);
                if (dkeys.Count == 0)
                {
                    sb.Append("{}");
                    return;
                }
                sb.Append("{\n");
                for (int i = 0; i < dkeys.Count; i++)
                {
                    WriteIndent(sb, depth + 1);
                    sb.Append(Quote(dkeys[i]));
                    sb.Append(": ");
                    WriteValue(sb, dict[dkeys[i]], depth + 1);
                    if (i + 1 < dkeys.Count)
                    {
                        sb.Append(',');
                    }
                    sb.Append('\n');
                }
                WriteIndent(sb, depth);
                sb.Append('}');
                return;
            }
            var seq = value as IEnumerable;
            if (seq != null)
            {
                var items = new List<object>();
                foreach (object item in seq)
                {
                    items.Add(item);
                }
                if (items.Count == 0)
                {
                    sb.Append("[]");
                    return;
                }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    WriteIndent(sb, depth + 1);
                    WriteValue(sb, items[i], depth + 1);
                    if (i + 1 < items.Count)
                    {
                        sb.Append(',');
                    }
                    sb.Append('\n');
                }
                WriteIndent(sb, depth);
                sb.Append(']');
                return;
            }
            sb.Append(Quote(Convert.ToString(value, CultureInfo.InvariantCulture)));
        }

        private sealed class Parser
        {
            private readonly string _text;
            private int _pos;

            public Parser(string text)
            {
                _text = text;
                _pos = 0;
                if (_text.Length > 0 && _text[0] == '\uFEFF')
                {
                    _pos = 1;
                }
            }

            public object ParseDocument()
            {
                SkipWhitespace();
                object value = ParseValue(0);
                SkipWhitespace();
                if (_pos < _text.Length)
                {
                    throw Error("Unexpected trailing content");
                }
                return value;
            }

            private NebulaJsonException Error(string message)
            {
                int line = 1;
                int col = 1;
                for (int i = 0; i < _pos && i < _text.Length; i++)
                {
                    if (_text[i] == '\n')
                    {
                        line++;
                        col = 1;
                    }
                    else
                    {
                        col++;
                    }
                }
                return new NebulaJsonException(string.Format(CultureInfo.InvariantCulture, "{0} at line {1}, column {2}.", message, line, col));
            }

            private void SkipWhitespace()
            {
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                    {
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            private object ParseValue(int depth)
            {
                if (depth > MaxDepth)
                {
                    throw Error("JSON nesting too deep");
                }
                if (_pos >= _text.Length)
                {
                    throw Error("Unexpected end of JSON");
                }
                char c = _text[_pos];
                switch (c)
                {
                    case '{':
                        return ParseObject(depth);
                    case '[':
                        return ParseArray(depth);
                    case '"':
                        return ParseString();
                    case 't':
                        ExpectLiteral("true");
                        return true;
                    case 'f':
                        ExpectLiteral("false");
                        return false;
                    case 'n':
                        ExpectLiteral("null");
                        return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                        {
                            return ParseNumber();
                        }
                        throw Error("Unexpected character '" + c + "'");
                }
            }

            private void ExpectLiteral(string literal)
            {
                if (string.CompareOrdinal(_text, _pos, literal, 0, literal.Length) != 0)
                {
                    throw Error("Invalid literal");
                }
                _pos += literal.Length;
            }

            private NebulaJsonObject ParseObject(int depth)
            {
                var obj = new NebulaJsonObject();
                _pos++;
                SkipWhitespace();
                if (_pos < _text.Length && _text[_pos] == '}')
                {
                    _pos++;
                    return obj;
                }
                while (true)
                {
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] != '"')
                    {
                        throw Error("Expected object key string");
                    }
                    string key = ParseString();
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] != ':')
                    {
                        throw Error("Expected ':' after object key");
                    }
                    _pos++;
                    SkipWhitespace();
                    object value = ParseValue(depth + 1);
                    if (obj.ContainsKey(key))
                    {
                        throw Error("Duplicate object key '" + key + "'");
                    }
                    obj.Set(key, value);
                    SkipWhitespace();
                    if (_pos >= _text.Length)
                    {
                        throw Error("Unterminated object");
                    }
                    char c = _text[_pos];
                    if (c == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (c == '}')
                    {
                        _pos++;
                        return obj;
                    }
                    throw Error("Expected ',' or '}' in object");
                }
            }

            private List<object> ParseArray(int depth)
            {
                var list = new List<object>();
                _pos++;
                SkipWhitespace();
                if (_pos < _text.Length && _text[_pos] == ']')
                {
                    _pos++;
                    return list;
                }
                while (true)
                {
                    SkipWhitespace();
                    list.Add(ParseValue(depth + 1));
                    SkipWhitespace();
                    if (_pos >= _text.Length)
                    {
                        throw Error("Unterminated array");
                    }
                    char c = _text[_pos];
                    if (c == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (c == ']')
                    {
                        _pos++;
                        return list;
                    }
                    throw Error("Expected ',' or ']' in array");
                }
            }

            private string ParseString()
            {
                _pos++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (_pos >= _text.Length)
                    {
                        throw Error("Unterminated string");
                    }
                    char c = _text[_pos++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }
                    if (c == '\\')
                    {
                        if (_pos >= _text.Length)
                        {
                            throw Error("Unterminated escape");
                        }
                        char e = _text[_pos++];
                        switch (e)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                {
                                    if (_pos + 4 > _text.Length)
                                    {
                                        throw Error("Truncated \\u escape");
                                    }
                                    int code;
                                    if (!int.TryParse(_text.Substring(_pos, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                                    {
                                        throw Error("Invalid \\u escape");
                                    }
                                    sb.Append((char)code);
                                    _pos += 4;
                                    break;
                                }
                            default:
                                throw Error("Invalid escape '\\" + e + "'");
                        }
                        continue;
                    }
                    if (c < 0x20)
                    {
                        throw Error("Control character in string");
                    }
                    sb.Append(c);
                }
            }

            private object ParseNumber()
            {
                int start = _pos;
                bool isInteger = true;
                if (_text[_pos] == '-')
                {
                    _pos++;
                }
                if (_pos >= _text.Length)
                {
                    throw Error("Invalid number");
                }
                if (_text[_pos] == '0')
                {
                    _pos++;
                }
                else if (_text[_pos] >= '1' && _text[_pos] <= '9')
                {
                    while (_pos < _text.Length && _text[_pos] >= '0' && _text[_pos] <= '9')
                    {
                        _pos++;
                    }
                }
                else
                {
                    throw Error("Invalid number");
                }
                if (_pos < _text.Length && _text[_pos] == '.')
                {
                    isInteger = false;
                    _pos++;
                    int digits = 0;
                    while (_pos < _text.Length && _text[_pos] >= '0' && _text[_pos] <= '9')
                    {
                        _pos++;
                        digits++;
                    }
                    if (digits == 0)
                    {
                        throw Error("Invalid number fraction");
                    }
                }
                if (_pos < _text.Length && (_text[_pos] == 'e' || _text[_pos] == 'E'))
                {
                    isInteger = false;
                    _pos++;
                    if (_pos < _text.Length && (_text[_pos] == '+' || _text[_pos] == '-'))
                    {
                        _pos++;
                    }
                    int digits = 0;
                    while (_pos < _text.Length && _text[_pos] >= '0' && _text[_pos] <= '9')
                    {
                        _pos++;
                        digits++;
                    }
                    if (digits == 0)
                    {
                        throw Error("Invalid number exponent");
                    }
                }
                string token = _text.Substring(start, _pos - start);
                if (isInteger)
                {
                    long l;
                    if (long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l))
                    {
                        return l;
                    }
                }
                double d;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                {
                    throw Error("Invalid number");
                }
                return d;
            }
        }
    }

    // ------------------------------------------------------------------
    // Versions and constraints
    // ------------------------------------------------------------------

    public sealed class NebulaVersion : IComparable<NebulaVersion>
    {
        public readonly int Major;
        public readonly int Minor;
        public readonly int Patch;
        public readonly string Prerelease;
        public readonly string Original;

        public NebulaVersion(int major, int minor, int patch, string prerelease)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
            Prerelease = prerelease ?? string.Empty;
            Original = string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}", major, minor, patch) +
                (Prerelease.Length > 0 ? "-" + Prerelease : string.Empty);
        }

        private NebulaVersion(int major, int minor, int patch, string prerelease, string original)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
            Prerelease = prerelease ?? string.Empty;
            Original = original;
        }

        /// <summary>Parses "1", "1.2", "1.2.3", optional leading 'v', "-prerelease" and ignored "+build".</summary>
        public static bool TryParse(string text, out NebulaVersion version)
        {
            version = null;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            string t = text.Trim();
            if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                t = t.Substring(1);
            }
            int plus = t.IndexOf('+');
            if (plus >= 0)
            {
                t = t.Substring(0, plus);
            }
            string pre = string.Empty;
            int dash = t.IndexOf('-');
            if (dash >= 0)
            {
                pre = t.Substring(dash + 1);
                t = t.Substring(0, dash);
                if (pre.Length == 0)
                {
                    return false;
                }
            }
            string[] parts = t.Split('.');
            if (parts.Length < 1 || parts.Length > 3)
            {
                return false;
            }
            int[] nums = new int[3];
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0 || !IsDigits(parts[i]) ||
                    !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out nums[i]))
                {
                    return false;
                }
            }
            version = new NebulaVersion(nums[0], nums[1], nums[2], pre, text.Trim());
            return true;
        }

        public static bool IsValid(string text)
        {
            NebulaVersion v;
            return TryParse(text, out v);
        }

        internal static bool IsDigits(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] < '0' || s[i] > '9')
                {
                    return false;
                }
            }
            return s.Length > 0;
        }

        public int CompareTo(NebulaVersion other)
        {
            if (other == null)
            {
                return 1;
            }
            int c = Major.CompareTo(other.Major);
            if (c != 0)
            {
                return c;
            }
            c = Minor.CompareTo(other.Minor);
            if (c != 0)
            {
                return c;
            }
            c = Patch.CompareTo(other.Patch);
            if (c != 0)
            {
                return c;
            }
            if (Prerelease.Length == 0 && other.Prerelease.Length == 0)
            {
                return 0;
            }
            if (Prerelease.Length == 0)
            {
                return 1;
            }
            if (other.Prerelease.Length == 0)
            {
                return -1;
            }
            return string.CompareOrdinal(Prerelease, other.Prerelease);
        }

        /// <summary>Compares two version strings; unparsable versions sort before parsable ones, then ordinally.</summary>
        public static int Compare(string a, string b)
        {
            NebulaVersion va;
            NebulaVersion vb;
            bool okA = TryParse(a, out va);
            bool okB = TryParse(b, out vb);
            if (okA && okB)
            {
                return va.CompareTo(vb);
            }
            if (okA)
            {
                return 1;
            }
            if (okB)
            {
                return -1;
            }
            return string.CompareOrdinal(a, b);
        }

        public override string ToString()
        {
            return Original;
        }
    }

    /// <summary>
    /// Version constraints: "", "*", "latest", "1.2.3" (exact), "1.2" / "1.x" (wildcard),
    /// "^1.2.3", "~1.2.3", "&gt;=1.0.0", "&gt;1", "&lt;2", "&lt;=1.5", "=1.0.0".
    /// Space- or comma-separated comparators are AND-ed.
    /// </summary>
    public static class NebulaVersionConstraint
    {
        public static bool IsAny(string constraint)
        {
            if (constraint == null)
            {
                return true;
            }
            string c = constraint.Trim();
            return c.Length == 0 || c == "*" || c == "x" || c == "X" ||
                string.Equals(c, "latest", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsValid(string constraint)
        {
            if (IsAny(constraint))
            {
                return true;
            }
            string[] parts = Split(constraint);
            for (int i = 0; i < parts.Length; i++)
            {
                NebulaVersion lower;
                NebulaVersion upper;
                bool lowerInclusive;
                bool upperInclusive;
                if (!TryParseComparator(parts[i], out lower, out lowerInclusive, out upper, out upperInclusive))
                {
                    return false;
                }
            }
            return parts.Length > 0;
        }

        public static bool Satisfies(string version, string constraint)
        {
            NebulaVersion v;
            if (!NebulaVersion.TryParse(version, out v))
            {
                return IsAny(constraint) || string.Equals((constraint ?? string.Empty).Trim(), version, StringComparison.Ordinal);
            }
            if (IsAny(constraint))
            {
                return true;
            }
            string[] parts = Split(constraint);
            if (parts.Length == 0)
            {
                return true;
            }
            for (int i = 0; i < parts.Length; i++)
            {
                NebulaVersion lower;
                NebulaVersion upper;
                bool lowerInclusive;
                bool upperInclusive;
                if (!TryParseComparator(parts[i], out lower, out lowerInclusive, out upper, out upperInclusive))
                {
                    return false;
                }
                if (lower != null)
                {
                    int c = v.CompareTo(lower);
                    if (c < 0 || (c == 0 && !lowerInclusive))
                    {
                        return false;
                    }
                }
                if (upper != null)
                {
                    int c = v.CompareTo(upper);
                    if (c > 0 || (c == 0 && !upperInclusive))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private static string[] Split(string constraint)
        {
            return constraint.Split(new char[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool TryParseComparator(string token, out NebulaVersion lower, out bool lowerInclusive, out NebulaVersion upper, out bool upperInclusive)
        {
            lower = null;
            upper = null;
            lowerInclusive = true;
            upperInclusive = false;
            string t = token.Trim();
            if (IsAny(t))
            {
                return true;
            }
            string op = string.Empty;
            if (t.StartsWith(">=", StringComparison.Ordinal) || t.StartsWith("<=", StringComparison.Ordinal))
            {
                op = t.Substring(0, 2);
                t = t.Substring(2);
            }
            else if (t.StartsWith(">", StringComparison.Ordinal) || t.StartsWith("<", StringComparison.Ordinal) ||
                     t.StartsWith("=", StringComparison.Ordinal) || t.StartsWith("^", StringComparison.Ordinal) ||
                     t.StartsWith("~", StringComparison.Ordinal))
            {
                op = t.Substring(0, 1);
                t = t.Substring(1);
            }
            t = t.Trim();
            if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                t = t.Substring(1);
            }
            string pre = string.Empty;
            string core = t;
            int plus = core.IndexOf('+');
            if (plus >= 0)
            {
                core = core.Substring(0, plus);
            }
            int dash = core.IndexOf('-');
            if (dash >= 0)
            {
                pre = core.Substring(dash + 1);
                core = core.Substring(0, dash);
            }
            string[] parts = core.Split('.');
            if (parts.Length < 1 || parts.Length > 3)
            {
                return false;
            }
            int[] nums = new int[3];
            int specified = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (p == "x" || p == "X" || p == "*")
                {
                    for (int j = i + 1; j < parts.Length; j++)
                    {
                        string q = parts[j];
                        if (q != "x" && q != "X" && q != "*")
                        {
                            return false;
                        }
                    }
                    break;
                }
                if (!NebulaVersion.IsDigits(p) || !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out nums[i]))
                {
                    return false;
                }
                specified++;
            }
            if (specified == 0)
            {
                return op.Length == 0;
            }
            var baseVersion = new NebulaVersion(nums[0], nums[1], nums[2], specified == 3 ? pre : string.Empty);
            NebulaVersion wildcardUpper = null;
            if (specified == 1)
            {
                wildcardUpper = new NebulaVersion(nums[0] + 1, 0, 0, null);
            }
            else if (specified == 2)
            {
                wildcardUpper = new NebulaVersion(nums[0], nums[1] + 1, 0, null);
            }

            switch (op)
            {
                case "":
                case "=":
                    lower = baseVersion;
                    if (wildcardUpper != null)
                    {
                        upper = wildcardUpper;
                    }
                    else
                    {
                        upper = baseVersion;
                        upperInclusive = true;
                    }
                    return true;
                case ">=":
                    lower = baseVersion;
                    return true;
                case ">":
                    if (wildcardUpper != null)
                    {
                        lower = wildcardUpper;
                    }
                    else
                    {
                        lower = baseVersion;
                        lowerInclusive = false;
                    }
                    return true;
                case "<":
                    upper = baseVersion;
                    return true;
                case "<=":
                    if (wildcardUpper != null)
                    {
                        upper = wildcardUpper;
                    }
                    else
                    {
                        upper = baseVersion;
                        upperInclusive = true;
                    }
                    return true;
                case "^":
                    lower = baseVersion;
                    if (nums[0] > 0 || specified == 1)
                    {
                        upper = new NebulaVersion(nums[0] + 1, 0, 0, null);
                    }
                    else if (nums[1] > 0 || specified == 2)
                    {
                        upper = new NebulaVersion(0, nums[1] + 1, 0, null);
                    }
                    else
                    {
                        upper = new NebulaVersion(0, 0, nums[2] + 1, null);
                    }
                    return true;
                case "~":
                    lower = baseVersion;
                    if (specified >= 2)
                    {
                        upper = new NebulaVersion(nums[0], nums[1] + 1, 0, null);
                    }
                    else
                    {
                        upper = new NebulaVersion(nums[0] + 1, 0, 0, null);
                    }
                    return true;
                default:
                    return false;
            }
        }
    }

    // ------------------------------------------------------------------
    // nebula.json (per-Nebula package manifest; legacy space.json accepted)
    // ------------------------------------------------------------------

    public sealed class NebulaPlatformArtifact
    {
        public string Platform;
        public string Path;
        public string Sha256;
        public string Url;
        public long Size;

        public static NebulaPlatformArtifact FromJson(NebulaJsonObject o)
        {
            var a = new NebulaPlatformArtifact();
            a.Platform = o.GetString("platform");
            a.Path = o.GetString("path");
            a.Sha256 = o.GetString("sha256");
            a.Url = o.GetString("url");
            a.Size = o.GetInt64("size", 0);
            return a;
        }

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
            o.Set("platform", Platform ?? string.Empty);
            if (!string.IsNullOrEmpty(Path))
            {
                o.Set("path", Path);
            }
            if (!string.IsNullOrEmpty(Url))
            {
                o.Set("url", Url);
            }
            if (!string.IsNullOrEmpty(Sha256))
            {
                o.Set("sha256", Sha256);
            }
            if (Size > 0)
            {
                o.Set("size", Size);
            }
            return o;
        }

        /// <summary>"win-x64", "win-x86", "win-arm64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64".</summary>
        public static string CurrentPlatformId()
        {
            string os;
            if (System.IO.Path.DirectorySeparatorChar == '\\')
            {
                os = "win";
            }
            else if (File.Exists("/System/Library/CoreServices/SystemVersion.plist"))
            {
                os = "osx";
            }
            else
            {
                os = "linux";
            }
            string arch = IntPtr.Size == 8 ? "x64" : "x86";
#if NET5_0_OR_GREATER
            System.Runtime.InteropServices.Architecture pa = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;
            if (pa == System.Runtime.InteropServices.Architecture.Arm64)
            {
                arch = "arm64";
            }
            else if (pa == System.Runtime.InteropServices.Architecture.Arm)
            {
                arch = "arm";
            }
#else
            string envArch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE");
            if (string.Equals(envArch, "ARM64", StringComparison.OrdinalIgnoreCase))
            {
                arch = "arm64";
            }
#endif
            return os + "-" + arch;
        }
    }

    public sealed class NebulaAdapterSpec
    {
        public const string KindInprocReference = "inproc_reference";
        public const string KindLocalRuntime = "local_runtime";
        public const string KindService = "service";
        public const string KindNativeFfi = "native_ffi";

        private static readonly string[] KnownKindList = new string[]
        {
            KindInprocReference, KindLocalRuntime, KindService, KindNativeFfi
        };

        public string Kind;
        public string Entry;
        public string Command;
        public List<string> Args = new List<string>();
        public string Url;
        public string Library;
        public string Symbol;
        public string Protocol;
        public int TimeoutMs;
        public bool Experimental;
        public SortedDictionary<string, string> Env = new SortedDictionary<string, string>(StringComparer.Ordinal);
        public List<NebulaPlatformArtifact> Platforms = new List<NebulaPlatformArtifact>();

        /// <summary>Unrecognized adapter keys, preserved verbatim for adapter-specific options.</summary>
        public NebulaJsonObject Extra = new NebulaJsonObject();

        public static IList<string> KnownKinds
        {
            get { return Array.AsReadOnly(KnownKindList); }
        }

        public static bool IsKnownKind(string kind)
        {
            for (int i = 0; i < KnownKindList.Length; i++)
            {
                if (string.Equals(KnownKindList[i], kind, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        public static NebulaAdapterSpec FromJson(NebulaJsonObject o)
        {
            var a = new NebulaAdapterSpec();
            if (o == null)
            {
                return a;
            }
            a.Kind = o.GetString("kind");
            a.Entry = o.GetString("entry");
            a.Command = o.GetString("command");
            a.Args = o.GetStringList("args");
            a.Url = o.GetString("url");
            a.Library = o.GetString("library");
            a.Symbol = o.GetString("symbol");
            a.Protocol = o.GetString("protocol");
            long timeout = o.GetInt64("timeoutMs", 0);
            a.TimeoutMs = timeout < 0 ? 0 : (timeout > int.MaxValue ? int.MaxValue : (int)timeout);
            a.Experimental = o.GetBool("experimental", false);
            a.Env = o.GetStringMap("env");
            List<object> plats = o.GetArray("platforms");
            if (plats != null)
            {
                for (int i = 0; i < plats.Count; i++)
                {
                    var po = plats[i] as NebulaJsonObject;
                    if (po != null)
                    {
                        a.Platforms.Add(NebulaPlatformArtifact.FromJson(po));
                    }
                }
            }
            IList<string> keys = o.Keys;
            for (int i = 0; i < keys.Count; i++)
            {
                switch (keys[i])
                {
                    case "kind":
                    case "entry":
                    case "command":
                    case "args":
                    case "url":
                    case "library":
                    case "symbol":
                    case "protocol":
                    case "timeoutMs":
                    case "experimental":
                    case "env":
                    case "platforms":
                        break;
                    default:
                        a.Extra.Set(keys[i], o[keys[i]]);
                        break;
                }
            }
            return a;
        }

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
            o.Set("kind", Kind ?? string.Empty);
            if (!string.IsNullOrEmpty(Entry))
            {
                o.Set("entry", Entry);
            }
            if (!string.IsNullOrEmpty(Command))
            {
                o.Set("command", Command);
            }
            if (Args != null && Args.Count > 0)
            {
                o.Set("args", new List<string>(Args));
            }
            if (!string.IsNullOrEmpty(Url))
            {
                o.Set("url", Url);
            }
            if (!string.IsNullOrEmpty(Library))
            {
                o.Set("library", Library);
            }
            if (!string.IsNullOrEmpty(Symbol))
            {
                o.Set("symbol", Symbol);
            }
            if (!string.IsNullOrEmpty(Protocol))
            {
                o.Set("protocol", Protocol);
            }
            if (TimeoutMs > 0)
            {
                o.Set("timeoutMs", (long)TimeoutMs);
            }
            if (Experimental)
            {
                o.Set("experimental", true);
            }
            if (Env != null && Env.Count > 0)
            {
                o.Set("env", Env);
            }
            if (Platforms != null && Platforms.Count > 0)
            {
                var list = new List<object>();
                for (int i = 0; i < Platforms.Count; i++)
                {
                    list.Add(Platforms[i].ToJsonObject());
                }
                o.Set("platforms", list);
            }
            if (Extra != null)
            {
                IList<string> keys = Extra.Keys;
                for (int i = 0; i < keys.Count; i++)
                {
                    o.Set(keys[i], Extra[keys[i]]);
                }
            }
            return o;
        }

        public NebulaPlatformArtifact FindArtifact(string platformId)
        {
            if (Platforms == null)
            {
                return null;
            }
            for (int i = 0; i < Platforms.Count; i++)
            {
                if (string.Equals(Platforms[i].Platform, platformId, StringComparison.OrdinalIgnoreCase))
                {
                    return Platforms[i];
                }
            }
            return null;
        }

        public NebulaPlatformArtifact FindArtifactForCurrentPlatform()
        {
            return FindArtifact(NebulaPlatformArtifact.CurrentPlatformId());
        }
    }

    public sealed class NebulaManifest
    {
        public const string FileName = "nebula.json";
        public const string LegacyFileName = "space.json";
        public const string CurrentAbiVersion = "nebula-abi-1";
        public const string LegacyAbiVersion = "space-abi-1";
        public const int CurrentSchemaVersion = 1;

        public int SchemaVersion = CurrentSchemaVersion;
        public string Id;
        public string Version;
        public string AbiVersion;
        public string DisplayName;
        public string Description;
        public string License;
        public string Homepage;
        public bool Experimental;
        public List<string> Aliases = new List<string>();
        public List<string> Tags = new List<string>();
        public List<string> Capabilities = new List<string>();

        /// <summary>Primary adapter ("adapter" key).</summary>
        public NebulaAdapterSpec Adapter;

        /// <summary>Alternative adapters ("adapters" key), selectable with --adapter.</summary>
        public List<NebulaAdapterSpec> Adapters = new List<NebulaAdapterSpec>();

        /// <summary>Era Star (module) name (e.g. "EchoSpace", "era.nebula.echo") to facade path relative to the Nebula root.</summary>
        public SortedDictionary<string, string> Stars = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Nebula id to version constraint.</summary>
        public SortedDictionary<string, string> Dependencies = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Optional integrity map: relative file path to lowercase SHA-256 hex.</summary>
        public SortedDictionary<string, string> Files = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Unrecognized top-level keys (preserved).</summary>
        public NebulaJsonObject Extra = new NebulaJsonObject();

        /// <summary>Directory containing nebula.json (set by Load/LoadFromDirectory; not serialized).</summary>
        public string RootDirectory;

        public static bool IsSupportedAbiVersion(string abiVersion)
        {
            return string.Equals(abiVersion, CurrentAbiVersion, StringComparison.Ordinal) ||
                   string.Equals(abiVersion, LegacyAbiVersion, StringComparison.Ordinal);
        }

        public static string FindManifestPath(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return null;
            }
            string primary = System.IO.Path.Combine(directory, FileName);
            if (File.Exists(primary))
            {
                return primary;
            }
            string legacy = System.IO.Path.Combine(directory, LegacyFileName);
            if (File.Exists(legacy))
            {
                return legacy;
            }
            return null;
        }

        public static NebulaManifest Parse(string json)
        {
            NebulaJsonObject o;
            try
            {
                o = NebulaJson.ParseObject(json);
            }
            catch (NebulaJsonException ex)
            {
                throw new NebulaManifestException("Invalid nebula.json: " + ex.Message, ex);
            }
            return FromJson(o);
        }

        public static NebulaManifest FromJson(NebulaJsonObject o)
        {
            var m = new NebulaManifest();
            m.SchemaVersion = (int)o.GetInt64("schemaVersion", CurrentSchemaVersion);
            m.Id = o.GetString("id");
            m.Version = o.GetString("version");
            m.AbiVersion = o.GetString("abiVersion");
            if (string.Equals(m.AbiVersion, LegacyAbiVersion, StringComparison.Ordinal))
            {
                CosmosDeprecation.EmitNote("note: 'space-abi-1' is now 'nebula-abi-1' (run 'era cosmos migrate')");
            }
            m.DisplayName = o.GetString("name");
            m.Description = o.GetString("description");
            m.License = o.GetString("license");
            m.Homepage = o.GetString("homepage");
            m.Experimental = o.GetBool("experimental", false);
            m.Aliases = o.GetStringList("aliases");
            m.Tags = o.GetStringList("tags");
            m.Capabilities = o.GetStringList("capabilities");
            NebulaJsonObject adapter = o.GetObject("adapter");
            if (adapter != null)
            {
                m.Adapter = NebulaAdapterSpec.FromJson(adapter);
                if (string.Equals(m.Adapter.Protocol, LegacyAbiVersion, StringComparison.Ordinal))
                {
                    CosmosDeprecation.EmitNote("note: 'space-abi-1' is now 'nebula-abi-1' (run 'era cosmos migrate')");
                }
            }
            List<object> adapters = o.GetArray("adapters");
            if (adapters != null)
            {
                for (int i = 0; i < adapters.Count; i++)
                {
                    var ao = adapters[i] as NebulaJsonObject;
                    if (ao != null)
                    {
                        NebulaAdapterSpec spec = NebulaAdapterSpec.FromJson(ao);
                        if (string.Equals(spec.Protocol, LegacyAbiVersion, StringComparison.Ordinal))
                        {
                            CosmosDeprecation.EmitNote("note: 'space-abi-1' is now 'nebula-abi-1' (run 'era cosmos migrate')");
                        }
                        m.Adapters.Add(spec);
                    }
                }
            }
            if (m.Adapter == null && m.Adapters.Count > 0)
            {
                m.Adapter = m.Adapters[0];
                m.Adapters.RemoveAt(0);
            }
            if (o.ContainsKey("stars"))
            {
                m.Stars = o.GetStringMap("stars");
            }
            else if (o.ContainsKey("exports"))
            {
                CosmosDeprecation.EmitNote("note: '\"exports\"' in nebula.json is now '\"stars\"' (run 'era cosmos migrate')");
                m.Stars = o.GetStringMap("exports");
            }
            else
            {
                m.Stars = new SortedDictionary<string, string>(StringComparer.Ordinal);
            }
            m.Dependencies = o.GetStringMap("dependencies");
            m.Files = o.GetStringMap("files");
            IList<string> keys = o.Keys;
            for (int i = 0; i < keys.Count; i++)
            {
                switch (keys[i])
                {
                    case "schemaVersion":
                    case "id":
                    case "version":
                    case "abiVersion":
                    case "name":
                    case "description":
                    case "license":
                    case "homepage":
                    case "experimental":
                    case "aliases":
                    case "tags":
                    case "capabilities":
                    case "adapter":
                    case "adapters":
                    case "stars":
                    case "exports":
                    case "dependencies":
                    case "files":
                        break;
                    default:
                        m.Extra.Set(keys[i], o[keys[i]]);
                        break;
                }
            }
            return m;
        }

        public static NebulaManifest Load(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            if (!File.Exists(full))
            {
                throw new NebulaManifestException("Nebula manifest not found: " + full);
            }
            if (string.Equals(System.IO.Path.GetFileName(full), LegacyFileName, StringComparison.OrdinalIgnoreCase))
            {
                CosmosDeprecation.EmitNote("note: 'space.json' is now 'nebula.json' (run 'era cosmos migrate')");
            }
            NebulaJsonObject o;
            try
            {
                o = NebulaJson.ReadObjectFile(full);
            }
            catch (NebulaJsonException ex)
            {
                throw new NebulaManifestException(ex.Message, ex);
            }
            NebulaManifest m = FromJson(o);
            m.RootDirectory = System.IO.Path.GetDirectoryName(full);
            return m;
        }

        public static NebulaManifest LoadFromDirectory(string directory)
        {
            string found = FindManifestPath(directory);
            return Load(found ?? System.IO.Path.Combine(directory, FileName));
        }

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
            o.Set("schemaVersion", (long)SchemaVersion);
            o.Set("id", Id ?? string.Empty);
            o.Set("version", Version ?? string.Empty);
            o.Set("abiVersion", AbiVersion ?? CurrentAbiVersion);
            if (!string.IsNullOrEmpty(DisplayName))
            {
                o.Set("name", DisplayName);
            }
            if (!string.IsNullOrEmpty(Description))
            {
                o.Set("description", Description);
            }
            if (!string.IsNullOrEmpty(License))
            {
                o.Set("license", License);
            }
            if (!string.IsNullOrEmpty(Homepage))
            {
                o.Set("homepage", Homepage);
            }
            if (Experimental)
            {
                o.Set("experimental", true);
            }
            o.Set("aliases", new List<string>(Aliases ?? new List<string>()));
            if (Tags != null && Tags.Count > 0)
            {
                o.Set("tags", new List<string>(Tags));
            }
            if (Capabilities != null && Capabilities.Count > 0)
            {
                o.Set("capabilities", new List<string>(Capabilities));
            }
            if (Adapter != null)
            {
                o.Set("adapter", Adapter.ToJsonObject());
            }
            if (Adapters != null && Adapters.Count > 0)
            {
                var list = new List<object>();
                for (int i = 0; i < Adapters.Count; i++)
                {
                    list.Add(Adapters[i].ToJsonObject());
                }
                o.Set("adapters", list);
            }
            o.Set("stars", Stars ?? new SortedDictionary<string, string>(StringComparer.Ordinal));
            if (Dependencies != null && Dependencies.Count > 0)
            {
                o.Set("dependencies", Dependencies);
            }
            if (Files != null && Files.Count > 0)
            {
                o.Set("files", Files);
            }
            if (Extra != null)
            {
                IList<string> keys = Extra.Keys;
                for (int i = 0; i < keys.Count; i++)
                {
                    o.Set(keys[i], Extra[keys[i]]);
                }
            }
            return o;
        }

        public string ToJson()
        {
            return NebulaJson.Serialize(ToJsonObject());
        }

        /// <summary>All adapters, primary first.</summary>
        public List<NebulaAdapterSpec> AllAdapters()
        {
            var list = new List<NebulaAdapterSpec>();
            if (Adapter != null)
            {
                list.Add(Adapter);
            }
            if (Adapters != null)
            {
                list.AddRange(Adapters);
            }
            return list;
        }

        /// <summary>Returns the primary adapter when <paramref name="preferredKind"/> is null/empty, otherwise the adapter of that kind (or null).</summary>
        public NebulaAdapterSpec SelectAdapter(string preferredKind)
        {
            if (string.IsNullOrEmpty(preferredKind))
            {
                return Adapter;
            }
            List<NebulaAdapterSpec> all = AllAdapters();
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Kind, preferredKind, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }
            return null;
        }

        /// <summary>True when the Nebula or the given adapter (primary when null) is flagged experimental.</summary>
        public bool IsExperimental(NebulaAdapterSpec adapter)
        {
            NebulaAdapterSpec a = adapter ?? Adapter;
            return Experimental || (a != null && a.Experimental);
        }

        public bool MatchesName(string nameOrAlias)
        {
            if (string.IsNullOrEmpty(nameOrAlias))
            {
                return false;
            }
            string n = nameOrAlias.Trim();
            if (n.StartsWith(CosmosProjectIndex.ModulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                n = n.Substring(CosmosProjectIndex.ModulePrefix.Length);
            }
            else if (n.StartsWith(CosmosProjectIndex.LegacyModulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                n = n.Substring(CosmosProjectIndex.LegacyModulePrefix.Length);
            }
            if (string.Equals(Id, n, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (Aliases != null)
            {
                for (int i = 0; i < Aliases.Count; i++)
                {
                    if (string.Equals(Aliases[i], n, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            if (Stars != null)
            {
                foreach (KeyValuePair<string, string> kv in Stars)
                {
                    if (string.Equals(kv.Key, nameOrAlias.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Absolute facade path for a Star (module) name (exact, then case-insensitive), or null.</summary>
        public string ResolveStar(string starName)
        {
            if (Stars == null || string.IsNullOrEmpty(RootDirectory) || string.IsNullOrEmpty(starName))
            {
                return null;
            }
            string rel;
            if (!Stars.TryGetValue(starName, out rel))
            {
                rel = null;
                foreach (KeyValuePair<string, string> kv in Stars)
                {
                    if (string.Equals(kv.Key, starName, StringComparison.OrdinalIgnoreCase))
                    {
                        rel = kv.Value;
                        break;
                    }
                }
            }
            if (rel == null)
            {
                return null;
            }
            return CosmosPathResolver.CombineRelative(RootDirectory, rel);
        }

        /// <summary>Validates schema; returns human-readable errors (empty when valid).</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (SchemaVersion != CurrentSchemaVersion)
            {
                errors.Add(string.Format(CultureInfo.InvariantCulture, "Unsupported schemaVersion {0} (expected {1}).", SchemaVersion, CurrentSchemaVersion));
            }
            if (!NebulaCatalog.IsValidNebulaId(Id))
            {
                errors.Add("Invalid or missing 'id' (lowercase letters, digits, '.', '-', '_'; e.g. \"space.echo\").");
            }
            if (!NebulaVersion.IsValid(Version))
            {
                errors.Add("Invalid or missing 'version' (expected semantic version such as \"1.0.0\").");
            }
            if (!IsSupportedAbiVersion(AbiVersion))
            {
                errors.Add("Unsupported 'abiVersion' '" + (AbiVersion ?? "<missing>") + "' (expected \"" + CurrentAbiVersion + "\" or legacy \"" + LegacyAbiVersion + "\").");
            }
            if (Adapter == null)
            {
                errors.Add("Missing 'adapter' object.");
            }
            List<NebulaAdapterSpec> all = AllAdapters();
            for (int i = 0; i < all.Count; i++)
            {
                NebulaAdapterSpec a = all[i];
                if (!NebulaAdapterSpec.IsKnownKind(a.Kind))
                {
                    errors.Add("Unknown adapter kind '" + (a.Kind ?? "<missing>") + "' (expected one of: " + string.Join(", ", new List<string>(NebulaAdapterSpec.KnownKinds).ToArray()) + ").");
                    continue;
                }
                if (a.Kind == NebulaAdapterSpec.KindLocalRuntime && string.IsNullOrEmpty(a.Command) && string.IsNullOrEmpty(a.Entry))
                {
                    errors.Add("Adapter 'local_runtime' requires 'command' or 'entry'.");
                }
                if (a.Kind == NebulaAdapterSpec.KindService && string.IsNullOrEmpty(a.Url))
                {
                    errors.Add("Adapter 'service' requires 'url'.");
                }
                if (a.Kind == NebulaAdapterSpec.KindNativeFfi && string.IsNullOrEmpty(a.Library) && (a.Platforms == null || a.Platforms.Count == 0))
                {
                    errors.Add("Adapter 'native_ffi' requires 'library' or 'platforms'.");
                }
                if (a.Platforms != null)
                {
                    for (int p = 0; p < a.Platforms.Count; p++)
                    {
                        NebulaPlatformArtifact art = a.Platforms[p];
                        if (string.IsNullOrEmpty(art.Platform))
                        {
                            errors.Add("Adapter platform artifact is missing 'platform'.");
                        }
                        if (!string.IsNullOrEmpty(art.Path) && !CosmosPathResolver.IsSafeRelativePath(art.Path))
                        {
                            errors.Add("Adapter platform artifact path '" + art.Path + "' must be a safe relative path.");
                        }
                        if (!string.IsNullOrEmpty(art.Sha256) && !NebulaJson.IsSha256Hex(art.Sha256))
                        {
                            errors.Add("Adapter platform artifact sha256 for '" + art.Platform + "' is not a 64-character hex digest.");
                        }
                    }
                }
            }
            if (Aliases != null)
            {
                for (int i = 0; i < Aliases.Count; i++)
                {
                    if (string.IsNullOrEmpty(Aliases[i]) || Aliases[i].IndexOfAny(new char[] { ' ', '/', '\\', '@', ',' }) >= 0)
                    {
                        errors.Add("Invalid alias '" + Aliases[i] + "'.");
                    }
                }
            }
            if (Stars != null)
            {
                foreach (KeyValuePair<string, string> kv in Stars)
                {
                    if (string.IsNullOrEmpty(kv.Key))
                    {
                        errors.Add("Star names must not be empty.");
                    }
                    if (!CosmosPathResolver.IsSafeRelativePath(kv.Value) || !kv.Value.EndsWith(".era", StringComparison.OrdinalIgnoreCase))
                    {
                        errors.Add("Star '" + kv.Key + "' must map to a safe relative '.era' facade path (got '" + kv.Value + "').");
                    }
                }
            }
            if (Dependencies != null)
            {
                foreach (KeyValuePair<string, string> kv in Dependencies)
                {
                    if (!NebulaCatalog.IsValidNebulaId(kv.Key))
                    {
                        errors.Add("Invalid dependency id '" + kv.Key + "'.");
                    }
                    if (!NebulaVersionConstraint.IsValid(kv.Value))
                    {
                        errors.Add("Invalid version constraint '" + kv.Value + "' for dependency '" + kv.Key + "'.");
                    }
                    if (string.Equals(kv.Key, Id, StringComparison.Ordinal))
                    {
                        errors.Add("A Nebula cannot depend on itself.");
                    }
                }
            }
            if (Files != null)
            {
                foreach (KeyValuePair<string, string> kv in Files)
                {
                    if (!CosmosPathResolver.IsSafeRelativePath(kv.Key))
                    {
                        errors.Add("Integrity entry '" + kv.Key + "' must be a safe relative path.");
                    }
                    if (!NebulaJson.IsSha256Hex(kv.Value))
                    {
                        errors.Add("Integrity hash for '" + kv.Key + "' is not a 64-character hex SHA-256 digest.");
                    }
                }
            }
            return errors;
        }
    }

    // ------------------------------------------------------------------
    // era.cosmos.json (project manifest; legacy era.space.json accepted)
    // ------------------------------------------------------------------

    public sealed class CosmosProjectManifest
    {
        public const string FileName = "era.cosmos.json";
        public const string LegacyFileName = "era.space.json";
        public const int CurrentSchemaVersion = 1;

        public int SchemaVersion = CurrentSchemaVersion;
        public string Name;

        /// <summary>Direct Nebula dependencies: id to version constraint ("*" for any).</summary>
        public SortedDictionary<string, string> Nebulae = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Optional adapter kind override per Nebula id.</summary>
        public SortedDictionary<string, string> Adapters = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Optional explicit source per Nebula id (directory, .zip path or https URL).</summary>
        public SortedDictionary<string, string> Sources = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Project import name to canonical package ID. Never written to the shared store.</summary>
        public SortedDictionary<string, string> Aliases = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool AllowExperimental = true;
        public NebulaJsonObject Extra = new NebulaJsonObject();

        public static CosmosProjectManifest Parse(string json)
        {
            NebulaJsonObject o;
            try
            {
                o = NebulaJson.ParseObject(json);
            }
            catch (NebulaJsonException ex)
            {
                throw new NebulaManifestException("Invalid " + FileName + ": " + ex.Message, ex);
            }
            return FromJson(o);
        }

        public static CosmosProjectManifest FromJson(NebulaJsonObject o)
        {
            var m = new CosmosProjectManifest();
            m.SchemaVersion = (int)o.GetInt64("schemaVersion", CurrentSchemaVersion);
            m.Name = o.GetString("name");
            if (o.ContainsKey("nebulae"))
            {
                m.Nebulae = o.GetStringMap("nebulae");
            }
            else if (o.ContainsKey("spaces"))
            {
                CosmosDeprecation.EmitNote("note: '\"spaces\"' in era.cosmos.json is now '\"nebulae\"' (run 'era cosmos migrate')");
                m.Nebulae = o.GetStringMap("spaces");
            }
            else
            {
                m.Nebulae = new SortedDictionary<string, string>(StringComparer.Ordinal);
            }
            m.Adapters = o.GetStringMap("adapters");
            m.Sources = o.GetStringMap("sources");
            foreach (var pair in o.GetStringMap("aliases"))
            {
                if (m.Aliases.ContainsKey(pair.Key))
                    throw new NebulaManifestException("Duplicate project alias '" + pair.Key + "'.");
                m.Aliases.Add(pair.Key, pair.Value);
            }
            m.AllowExperimental = o.GetBool("allowExperimental", true);
            IList<string> keys = o.Keys;
            for (int i = 0; i < keys.Count; i++)
            {
                switch (keys[i])
                {
                    case "schemaVersion":
                    case "name":
                    case "nebulae":
                    case "spaces":
                    case "adapters":
                    case "sources":
                    case "aliases":
                    case "allowExperimental":
                        break;
                    default:
                        m.Extra.Set(keys[i], o[keys[i]]);
                        break;
                }
            }
            return m;
        }

        public static CosmosProjectManifest Load(string path)
        {
            if (string.Equals(Path.GetFileName(path), LegacyFileName, StringComparison.OrdinalIgnoreCase))
            {
                CosmosDeprecation.EmitNote("note: 'era.space.json' is now '.space/cosmos/cosmos.json' (run 'era cosmos migrate')");
            }
            try
            {
                return FromJson(NebulaJson.ReadObjectFile(path));
            }
            catch (NebulaJsonException ex)
            {
                throw new NebulaManifestException(ex.Message, ex);
            }
        }

        public void Save(string path)
        {
            NebulaJson.WriteFileAtomic(path, ToJsonObject());
        }

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
            o.Set("schemaVersion", (long)SchemaVersion);
            o.Set("name", Name ?? string.Empty);
            o.Set("nebulae", Nebulae);
            if (Aliases.Count > 0) o.Set("aliases", Aliases);
            if (Adapters != null && Adapters.Count > 0)
            {
                o.Set("adapters", Adapters);
            }
            if (Sources != null && Sources.Count > 0)
            {
                o.Set("sources", Sources);
            }
            if (!AllowExperimental)
            {
                o.Set("allowExperimental", false);
            }
            IList<string> keys = Extra.Keys;
            for (int i = 0; i < keys.Count; i++)
            {
                o.Set(keys[i], Extra[keys[i]]);
            }
            return o;
        }

        public string ToJson()
        {
            return NebulaJson.Serialize(ToJsonObject());
        }
    }

    // ------------------------------------------------------------------
    // era.cosmos.lock (legacy era.space.lock accepted)
    // ------------------------------------------------------------------

    public sealed class CosmosLockEntry
    {
        public string Id;
        public string Version;
        public string Requested;
        public string Source;

        /// <summary>Deterministic SHA-256 tree hash of the installed Nebula directory.</summary>
        public string Sha256;

        /// <summary>SHA-256 of the downloaded/archived artifact (zip or URL), when applicable.</summary>
        public string ArchiveSha256;

        public string Adapter;
        public string AbiVersion;
        public bool Experimental;
        public bool Direct;
        public List<string> Dependencies = new List<string>();

        public static CosmosLockEntry FromJson(NebulaJsonObject o)
        {
            var e = new CosmosLockEntry();
            e.Id = o.GetString("id");
            e.Version = o.GetString("version");
            e.Requested = o.GetString("requested", "*");
            e.Source = o.GetString("source");
            e.Sha256 = o.GetString("sha256");
            e.ArchiveSha256 = o.GetString("archiveSha256");
            e.Adapter = o.GetString("adapter");
            e.AbiVersion = o.GetString("abiVersion", NebulaManifest.CurrentAbiVersion);
            if (string.Equals(e.AbiVersion, NebulaManifest.LegacyAbiVersion, StringComparison.Ordinal))
            {
                CosmosDeprecation.EmitNote("note: 'space-abi-1' is now 'nebula-abi-1' (run 'era cosmos migrate')");
            }
            e.Experimental = o.GetBool("experimental", false);
            e.Direct = o.GetBool("direct", true);
            e.Dependencies = o.GetStringList("dependencies");
            return e;
        }

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
            o.Set("id", Id ?? string.Empty);
            o.Set("version", Version ?? string.Empty);
            o.Set("requested", string.IsNullOrEmpty(Requested) ? "*" : Requested);
            o.Set("source", Source ?? string.Empty);
            o.Set("sha256", Sha256 ?? string.Empty);
            if (!string.IsNullOrEmpty(ArchiveSha256))
            {
                o.Set("archiveSha256", ArchiveSha256);
            }
            o.Set("adapter", Adapter ?? string.Empty);
            o.Set("abiVersion", AbiVersion ?? NebulaManifest.CurrentAbiVersion);
            o.Set("experimental", Experimental);
            o.Set("direct", Direct);
            var deps = new List<string>(Dependencies ?? new List<string>());
            deps.Sort(StringComparer.Ordinal);
            o.Set("dependencies", deps);
            return o;
        }
    }

    public sealed class CosmosLockfile
    {
        public const string FileName = "era.cosmos.lock";
        public const string LegacyFileName = "era.space.lock";
        public const int CurrentLockfileVersion = 1;

        public int LockfileVersion = CurrentLockfileVersion;
        public List<CosmosLockEntry> Entries = new List<CosmosLockEntry>();

        public static CosmosLockfile Parse(string json)
        {
            NebulaJsonObject o;
            try
            {
                o = NebulaJson.ParseObject(json);
            }
            catch (NebulaJsonException ex)
            {
                throw new NebulaManifestException("Invalid " + FileName + ": " + ex.Message, ex);
            }
            return FromJson(o);
        }

        public static CosmosLockfile FromJson(NebulaJsonObject o)
        {
            var l = new CosmosLockfile();
            l.LockfileVersion = (int)o.GetInt64("lockfileVersion", CurrentLockfileVersion);
            if (l.LockfileVersion != CurrentLockfileVersion)
            {
                throw new NebulaManifestException(string.Format(CultureInfo.InvariantCulture, "Unsupported lockfileVersion {0}.", l.LockfileVersion));
            }
            if (string.Equals(o.GetString("abiVersion"), NebulaManifest.LegacyAbiVersion, StringComparison.Ordinal))
            {
                CosmosDeprecation.EmitNote("note: 'space-abi-1' is now 'nebula-abi-1' (run 'era cosmos migrate')");
            }
            List<object> items = o.GetArray("nebulae");
            if (items == null && o.ContainsKey("spaces"))
            {
                CosmosDeprecation.EmitNote("note: '\"spaces\"' in era.cosmos.lock is now '\"nebulae\"' (run 'era cosmos migrate')");
                items = o.GetArray("spaces");
            }
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var so = items[i] as NebulaJsonObject;
                    if (so != null)
                    {
                        l.Entries.Add(CosmosLockEntry.FromJson(so));
                    }
                }
            }
            return l;
        }

        public static CosmosLockfile Load(string path)
        {
            if (string.Equals(Path.GetFileName(path), LegacyFileName, StringComparison.OrdinalIgnoreCase))
            {
                CosmosDeprecation.EmitNote("note: 'era.space.lock' is now '.space/cosmos/cosmos.lock' (run 'era cosmos migrate')");
            }
            try
            {
                return FromJson(NebulaJson.ReadObjectFile(path));
            }
            catch (NebulaJsonException ex)
            {
                throw new NebulaManifestException(ex.Message, ex);
            }
        }

        public static CosmosLockfile LoadOrEmpty(string path)
        {
            if (!File.Exists(path))
            {
                return new CosmosLockfile();
            }
            return Load(path);
        }

        public void Save(string path)
        {
            NebulaJson.WriteFileAtomic(path, ToJsonObject());
        }

        public NebulaJsonObject ToJsonObject()
        {
            var sorted = new List<CosmosLockEntry>(Entries);
            sorted.Sort(CompareEntries);
            var o = new NebulaJsonObject();
            o.Set("lockfileVersion", (long)LockfileVersion);
            o.Set("abiVersion", NebulaManifest.CurrentAbiVersion);
            var list = new List<object>();
            for (int i = 0; i < sorted.Count; i++)
            {
                list.Add(sorted[i].ToJsonObject());
            }
            o.Set("nebulae", list);
            return o;
        }

        public string ToJson()
        {
            return NebulaJson.Serialize(ToJsonObject());
        }

        private static int CompareEntries(CosmosLockEntry a, CosmosLockEntry b)
        {
            return string.CompareOrdinal(a.Id, b.Id);
        }

        public CosmosLockEntry Find(string id)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (string.Equals(Entries[i].Id, id, StringComparison.Ordinal))
                {
                    return Entries[i];
                }
            }
            return null;
        }

        public void Upsert(CosmosLockEntry entry)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (string.Equals(Entries[i].Id, entry.Id, StringComparison.Ordinal))
                {
                    Entries[i] = entry;
                    return;
                }
            }
            Entries.Add(entry);
        }

        public bool Remove(string id)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (string.Equals(Entries[i].Id, id, StringComparison.Ordinal))
                {
                    Entries.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }
    }

    // ------------------------------------------------------------------
    // .era/cosmos/index.json (project; legacy .era/space/index.json accepted)
    // and <home>/active.json (global)
    // ------------------------------------------------------------------

    public sealed class CosmosIndexEntry
    {
        public string Id;
        public string Version;

        /// <summary>Absolute path of the installed Nebula directory (store/&lt;id&gt;/&lt;version&gt;).</summary>
        public string Path;

        /// <summary>Selected adapter kind.</summary>
        public string Adapter;

        public bool Experimental;
        public List<string> Aliases = new List<string>();
        public SortedDictionary<string, string> Stars = new SortedDictionary<string, string>(StringComparer.Ordinal);

        public static CosmosIndexEntry FromJson(NebulaJsonObject o)
        {
            var e = new CosmosIndexEntry();
            e.Id = o.GetString("id");
            e.Version = o.GetString("version");
            e.Path = o.GetString("path");
            e.Adapter = o.GetString("adapter");
            e.Experimental = o.GetBool("experimental", false);
            e.Aliases = o.GetStringList("aliases");
            if (o.ContainsKey("stars"))
            {
                e.Stars = o.GetStringMap("stars");
            }
            else if (o.ContainsKey("exports"))
            {
                CosmosDeprecation.EmitNote("note: '\"exports\"' in cosmos index is now '\"stars\"' (run 'era cosmos migrate')");
                e.Stars = o.GetStringMap("exports");
            }
            else
            {
                e.Stars = new SortedDictionary<string, string>(StringComparer.Ordinal);
            }
            return e;
        }

        public static CosmosIndexEntry FromManifest(NebulaManifest manifest, string installedPath, string adapterKind)
        {
            var e = new CosmosIndexEntry();
            e.Id = manifest.Id;
            e.Version = manifest.Version;
            e.Path = installedPath;
            NebulaAdapterSpec a = manifest.SelectAdapter(adapterKind) ?? manifest.Adapter;
            e.Adapter = a != null ? a.Kind : adapterKind;
            e.Experimental = manifest.IsExperimental(a);
            e.Aliases = new List<string>(manifest.Aliases ?? new List<string>());
            e.Stars = new SortedDictionary<string, string>(manifest.Stars ?? new SortedDictionary<string, string>(StringComparer.Ordinal), StringComparer.Ordinal);
            return e;
        }

        public NebulaJsonObject ToJsonObject()
        {
            var o = new NebulaJsonObject();
            o.Set("id", Id ?? string.Empty);
            o.Set("version", Version ?? string.Empty);
            o.Set("path", Path ?? string.Empty);
            o.Set("adapter", Adapter ?? string.Empty);
            o.Set("experimental", Experimental);
            o.Set("aliases", new List<string>(Aliases ?? new List<string>()));
            o.Set("stars", Stars ?? new SortedDictionary<string, string>(StringComparer.Ordinal));
            return o;
        }

        /// <summary>Loads the installed nebula.json (or legacy space.json) with RootDirectory = Path.</summary>
        public NebulaManifest LoadManifest()
        {
            if (string.IsNullOrEmpty(Path))
            {
                throw new NebulaManifestException("Nebula '" + Id + "' has no installed path in the index.");
            }
            return NebulaManifest.LoadFromDirectory(Path);
        }

        public bool MatchesName(string nameOrAlias)
        {
            if (string.IsNullOrEmpty(nameOrAlias))
            {
                return false;
            }
            string n = nameOrAlias.Trim();
            if (n.StartsWith(CosmosProjectIndex.ModulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                n = n.Substring(CosmosProjectIndex.ModulePrefix.Length);
            }
            else if (n.StartsWith(CosmosProjectIndex.LegacyModulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                n = n.Substring(CosmosProjectIndex.LegacyModulePrefix.Length);
            }
            if (string.Equals(Id, n, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (Aliases != null)
            {
                for (int i = 0; i < Aliases.Count; i++)
                {
                    if (string.Equals(Aliases[i], n, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Absolute facade path for a Star (exact then case-insensitive), or null.</summary>
        public string ResolveStarPath(string starName)
        {
            if (Stars == null || string.IsNullOrEmpty(Path) || string.IsNullOrEmpty(starName))
            {
                return null;
            }
            string rel;
            if (Stars.TryGetValue(starName, out rel))
            {
                return CosmosPathResolver.CombineRelative(Path, rel);
            }
            foreach (KeyValuePair<string, string> kv in Stars)
            {
                if (string.Equals(kv.Key, starName, StringComparison.OrdinalIgnoreCase))
                {
                    return CosmosPathResolver.CombineRelative(Path, kv.Value);
                }
            }
            return null;
        }

        /// <summary>Default facade: Star "era.nebula.&lt;id&gt;" (or legacy "era.space.&lt;id&gt;") when present, else the first Star by name.</summary>
        public string DefaultFacadePath()
        {
            if (Stars == null || Stars.Count == 0 || string.IsNullOrEmpty(Path))
            {
                return null;
            }
            string rel;
            if (Stars.TryGetValue(CosmosProjectIndex.ModulePrefix + Id, out rel))
            {
                return CosmosPathResolver.CombineRelative(Path, rel);
            }
            if (Stars.TryGetValue(CosmosProjectIndex.LegacyModulePrefix + Id, out rel))
            {
                return CosmosPathResolver.CombineRelative(Path, rel);
            }
            foreach (KeyValuePair<string, string> kv in Stars)
            {
                return CosmosPathResolver.CombineRelative(Path, kv.Value);
            }
            return null;
        }
    }

    public sealed class CosmosProjectIndex
    {
        public const string ModulePrefix = "era.nebula.";
        public const string LegacyModulePrefix = "era.space.";
        public const int CurrentIndexVersion = 1;

        public int IndexVersion = CurrentIndexVersion;
        public List<CosmosIndexEntry> Nebulae = new List<CosmosIndexEntry>();
        public SortedDictionary<string, string> ProjectAliases = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static CosmosProjectIndex FromJson(NebulaJsonObject o)
        {
            var idx = new CosmosProjectIndex();
            idx.IndexVersion = (int)o.GetInt64("indexVersion", CurrentIndexVersion);
            foreach (var pair in o.GetStringMap("aliases"))
                idx.ProjectAliases[pair.Key] = pair.Value;
            if (string.Equals(o.GetString("abiVersion"), NebulaManifest.LegacyAbiVersion, StringComparison.Ordinal))
            {
                CosmosDeprecation.EmitNote("note: 'space-abi-1' is now 'nebula-abi-1' (run 'era cosmos migrate')");
            }
            List<object> items = o.GetArray("nebulae");
            if (items == null && o.ContainsKey("spaces"))
            {
                CosmosDeprecation.EmitNote("note: '\"spaces\"' in cosmos index is now '\"nebulae\"' (run 'era cosmos migrate')");
                items = o.GetArray("spaces");
            }
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var so = items[i] as NebulaJsonObject;
                    if (so != null)
                    {
                        idx.Nebulae.Add(CosmosIndexEntry.FromJson(so));
                    }
                }
            }
            return idx;
        }

        /// <summary>Loads an index file; returns an empty index when the file does not exist.</summary>
        public static CosmosProjectIndex Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return new CosmosProjectIndex();
            }
            string normalized = path.Replace('\\', '/');
            if (normalized.EndsWith("/.era/space/index.json", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, ".era/space/index.json", StringComparison.OrdinalIgnoreCase))
            {
                CosmosDeprecation.EmitNote("note: '.era/space/index.json' is now '.space/cosmos/index.json' (run 'era cosmos migrate')");
            }
            try
            {
                return FromJson(NebulaJson.ReadObjectFile(path));
            }
            catch (NebulaJsonException ex)
            {
                throw new NebulaManifestException(ex.Message, ex);
            }
        }

        public static CosmosProjectIndex LoadForProject(string projectRoot)
        {
            return Load(CosmosPathResolver.ResolveProjectIndexPath(projectRoot));
        }

        public void Save(string path)
        {
            NebulaJson.WriteFileAtomic(path, ToJsonObject());
        }

        public NebulaJsonObject ToJsonObject()
        {
            var sorted = new List<CosmosIndexEntry>(Nebulae);
            sorted.Sort(CompareEntries);
            var o = new NebulaJsonObject();
            o.Set("indexVersion", (long)IndexVersion);
            if (ProjectAliases.Count > 0) o.Set("aliases", ProjectAliases);
            o.Set("abiVersion", NebulaManifest.CurrentAbiVersion);
            var list = new List<object>();
            for (int i = 0; i < sorted.Count; i++)
            {
                list.Add(sorted[i].ToJsonObject());
            }
            o.Set("nebulae", list);
            return o;
        }

        private static int CompareEntries(CosmosIndexEntry a, CosmosIndexEntry b)
        {
            return string.CompareOrdinal(a.Id, b.Id);
        }

        public void Upsert(CosmosIndexEntry entry)
        {
            for (int i = 0; i < Nebulae.Count; i++)
            {
                if (string.Equals(Nebulae[i].Id, entry.Id, StringComparison.Ordinal))
                {
                    Nebulae[i] = entry;
                    return;
                }
            }
            Nebulae.Add(entry);
        }

        public bool Remove(string id)
        {
            for (int i = 0; i < Nebulae.Count; i++)
            {
                if (string.Equals(Nebulae[i].Id, id, StringComparison.Ordinal))
                {
                    Nebulae.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>Finds an entry by id, alias, "era.nebula.&lt;id&gt;", "era.space.&lt;id&gt;", or a catalog alias of its id.</summary>
        public bool TryFindNebula(string idOrAlias, out CosmosIndexEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(idOrAlias))
            {
                return false;
            }
            string target;
            if (ProjectAliases.TryGetValue(idOrAlias.Trim(), out target)) idOrAlias = target;
            for (int i = 0; i < Nebulae.Count; i++)
            {
                if (Nebulae[i].MatchesName(idOrAlias))
                {
                    entry = Nebulae[i];
                    return true;
                }
            }
            NebulaCatalogEntry cat;
            if (NebulaCatalog.TryResolve(idOrAlias, out cat))
            {
                for (int i = 0; i < Nebulae.Count; i++)
                {
                    if (string.Equals(Nebulae[i].Id, cat.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        entry = Nebulae[i];
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Resolves an Era Star (module) spec ("EchoSpace", "era.nebula.echo", "era.space.echo", "echo", "space.echo")
        /// to an existing facade .era file of an indexed Nebula.
        /// </summary>
        public bool TryResolveModule(string moduleSpec, out string facadePath, out CosmosIndexEntry entry)
        {
            facadePath = null;
            entry = null;
            if (string.IsNullOrEmpty(moduleSpec))
            {
                return false;
            }
            string spec = moduleSpec.Trim();
            bool isLegacyPrefix = spec.StartsWith(LegacyModulePrefix, StringComparison.OrdinalIgnoreCase);
            string altSpec = isLegacyPrefix
                ? (ModulePrefix + spec.Substring(LegacyModulePrefix.Length))
                : (spec.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase)
                    ? (LegacyModulePrefix + spec.Substring(ModulePrefix.Length))
                    : null);
            // 1. Exact Star name match.
            for (int i = 0; i < Nebulae.Count; i++)
            {
                CosmosIndexEntry e = Nebulae[i];
                string rel;
                if (e.Stars != null && e.Stars.TryGetValue(spec, out rel))
                {
                    string p = CosmosPathResolver.CombineRelative(e.Path, rel);
                    if (p != null && File.Exists(p))
                    {
                        if (isLegacyPrefix)
                        {
                            CosmosDeprecation.EmitNote("note: '" + spec + "' is now '" + altSpec + "'");
                        }
                        facadePath = p;
                        entry = e;
                        return true;
                    }
                }
            }
            // 2. Case-insensitive Star name match (and prefix-swapped fallback).
            for (int i = 0; i < Nebulae.Count; i++)
            {
                CosmosIndexEntry e = Nebulae[i];
                string p = e.ResolveStarPath(spec);
                if (p == null && altSpec != null)
                {
                    p = e.ResolveStarPath(altSpec);
                }
                if (p != null && File.Exists(p))
                {
                    if (isLegacyPrefix)
                    {
                        CosmosDeprecation.EmitNote("note: '" + spec + "' is now '" + altSpec + "'");
                    }
                    facadePath = p;
                    entry = e;
                    return true;
                }
            }
            // 3. Id / alias / era.nebula.<id> / era.space.<id> / catalog alias -> default facade.
            CosmosIndexEntry found;
            if (TryFindNebula(spec, out found))
            {
                string p = found.DefaultFacadePath();
                if (p != null && File.Exists(p))
                {
                    if (isLegacyPrefix)
                    {
                        CosmosDeprecation.EmitNote("note: '" + spec + "' is now '" + altSpec + "'");
                    }
                    facadePath = p;
                    entry = found;
                    return true;
                }
            }
            return false;
        }
    }

    // ------------------------------------------------------------------
    // Paths
    // ------------------------------------------------------------------

    public static class CosmosPathResolver
    {
        public const string CosmosHomeEnvVar = "ERA_COSMOS_HOME";
        public const string LegacySpaceHomeEnvVar = "ERA_SPACE_HOME";
        public const string ActiveIndexFileName = "active.json";
        public const string ProjectSpaceDirectory = ".space";
        public const string ProjectCosmosManifestFileName = "cosmos.json";
        public const string ProjectCosmosLockFileName = "cosmos.lock";
        public const string ProjectCosmosIndexFileName = "index.json";
        public const string ProjectEraDirectory = ".era";

        public static bool IsWindows
        {
            get { return Path.DirectorySeparatorChar == '\\'; }
        }

        /// <summary>
        /// ERA_COSMOS_HOME (or legacy ERA_SPACE_HOME with note), else %LOCALAPPDATA%\Era\nebulae (Windows)
        /// or ~/.era/nebulae (Unix), falling back to an existing legacy spaces folder when nebulae does not exist.
        /// </summary>
        public static string GetCosmosHome()
        {
            string env = Environment.GetEnvironmentVariable(CosmosHomeEnvVar);
            if (!string.IsNullOrEmpty(env) && env.Trim().Length > 0)
            {
                return Path.GetFullPath(env.Trim());
            }
            string legacyEnv = Environment.GetEnvironmentVariable(LegacySpaceHomeEnvVar);
            if (!string.IsNullOrEmpty(legacyEnv) && legacyEnv.Trim().Length > 0)
            {
                CosmosDeprecation.EmitNote("note: 'ERA_SPACE_HOME' is now 'ERA_COSMOS_HOME'");
                return Path.GetFullPath(legacyEnv.Trim());
            }
            string baseDir;
            if (IsWindows)
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local))
                {
                    local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                }
                if (string.IsNullOrEmpty(local))
                {
                    local = Path.GetTempPath();
                }
                baseDir = Path.Combine(local, "Era");
            }
            else
            {
                string home = Environment.GetEnvironmentVariable("HOME");
                if (string.IsNullOrEmpty(home))
                {
                    home = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
                }
                if (string.IsNullOrEmpty(home))
                {
                    home = Path.GetTempPath();
                }
                baseDir = Path.Combine(home, ".era");
            }
            string preferred = Path.Combine(baseDir, "nebulae");
            string legacy = Path.Combine(baseDir, "spaces");
            if (!Directory.Exists(preferred) && Directory.Exists(legacy))
            {
                CosmosDeprecation.EmitNote("note: cache folder '" + legacy + "' is now '" + preferred + "'");
                return legacy;
            }
            return preferred;
        }

        public static string GetStoreDirectory(string cosmosHome)
        {
            return Path.Combine(cosmosHome, "store");
        }

        public static string GetStagingDirectory(string cosmosHome)
        {
            return Path.Combine(cosmosHome, "staging");
        }

        public static string GetCacheDirectory(string cosmosHome)
        {
            return Path.Combine(cosmosHome, "cache");
        }

        public static string GetActiveIndexPath(string cosmosHome)
        {
            return Path.Combine(cosmosHome, ActiveIndexFileName);
        }

        public static string GetInstallDirectory(string cosmosHome, string id, string version)
        {
            return Path.Combine(Path.Combine(GetStoreDirectory(cosmosHome), id), version);
        }

        public static string GetProjectCosmosDirectory(string projectRoot)
        {
            return Path.Combine(Path.Combine(projectRoot, ProjectSpaceDirectory), "cosmos");
        }

        public static string GetProjectNebulaeDirectory(string projectRoot)
        {
            return Path.Combine(GetProjectCosmosDirectory(projectRoot), "nebulae");
        }

        public static string GetProjectNebulaInstallDirectory(string projectRoot, string id, string version)
        {
            return Path.Combine(Path.Combine(GetProjectNebulaeDirectory(projectRoot), id), version);
        }

        public static string GetProjectManifestPath(string projectRoot)
        {
            return Path.Combine(GetProjectCosmosDirectory(projectRoot), ProjectCosmosManifestFileName);
        }

        public static string GetPreviousProjectManifestPath(string projectRoot)
        {
            return Path.Combine(projectRoot, CosmosProjectManifest.FileName);
        }

        public static string GetLegacyProjectManifestPath(string projectRoot)
        {
            return Path.Combine(projectRoot, CosmosProjectManifest.LegacyFileName);
        }

        public static string ResolveProjectManifestPath(string projectRoot)
        {
            string primary = GetProjectManifestPath(projectRoot);
            if (File.Exists(primary))
            {
                return primary;
            }
            string previous = GetPreviousProjectManifestPath(projectRoot);
            if (File.Exists(previous))
            {
                return previous;
            }
            string legacy = GetLegacyProjectManifestPath(projectRoot);
            if (File.Exists(legacy))
            {
                return legacy;
            }
            return primary;
        }

        public static string GetLockfilePath(string projectRoot)
        {
            return Path.Combine(GetProjectCosmosDirectory(projectRoot), ProjectCosmosLockFileName);
        }

        public static string GetPreviousLockfilePath(string projectRoot)
        {
            return Path.Combine(projectRoot, CosmosLockfile.FileName);
        }

        public static string GetLegacyLockfilePath(string projectRoot)
        {
            return Path.Combine(projectRoot, CosmosLockfile.LegacyFileName);
        }

        public static string ResolveLockfilePath(string projectRoot)
        {
            string primary = GetLockfilePath(projectRoot);
            if (File.Exists(primary))
            {
                return primary;
            }
            string previous = GetPreviousLockfilePath(projectRoot);
            if (File.Exists(previous))
            {
                return previous;
            }
            string legacy = GetLegacyLockfilePath(projectRoot);
            if (File.Exists(legacy))
            {
                return legacy;
            }
            return primary;
        }

        public static string GetProjectIndexPath(string projectRoot)
        {
            return Path.Combine(GetProjectCosmosDirectory(projectRoot), ProjectCosmosIndexFileName);
        }

        public static string GetPreviousProjectIndexPath(string projectRoot)
        {
            return Path.Combine(Path.Combine(Path.Combine(projectRoot, ProjectEraDirectory), "cosmos"), "index.json");
        }

        public static string GetLegacyProjectIndexPath(string projectRoot)
        {
            return Path.Combine(Path.Combine(Path.Combine(projectRoot, ProjectEraDirectory), "space"), "index.json");
        }

        public static string ResolveProjectIndexPath(string projectRoot)
        {
            string primary = GetProjectIndexPath(projectRoot);
            if (File.Exists(primary))
            {
                return primary;
            }
            string previous = GetPreviousProjectIndexPath(projectRoot);
            if (File.Exists(previous))
            {
                return previous;
            }
            string legacy = GetLegacyProjectIndexPath(projectRoot);
            if (File.Exists(legacy))
            {
                return legacy;
            }
            return primary;
        }

        /// <summary>True when a project uses (or should initialize) the unified .space/cosmos/ layout.</summary>
        public static bool UsesSpaceCosmosLayout(string projectRoot)
        {
            if (File.Exists(GetProjectManifestPath(projectRoot)) ||
                File.Exists(GetLockfilePath(projectRoot)) ||
                File.Exists(GetProjectIndexPath(projectRoot)))
            {
                return true;
            }
            if (HasPreviousRootLayout(projectRoot) || HasLegacyRootLayout(projectRoot))
            {
                return false;
            }
            return true;
        }

        public static bool HasPreviousRootLayout(string projectRoot)
        {
            return File.Exists(GetPreviousProjectManifestPath(projectRoot)) ||
                File.Exists(GetPreviousLockfilePath(projectRoot)) ||
                File.Exists(GetPreviousProjectIndexPath(projectRoot));
        }

        public static bool HasLegacyRootLayout(string projectRoot)
        {
            return File.Exists(GetLegacyProjectManifestPath(projectRoot)) ||
                File.Exists(GetLegacyLockfilePath(projectRoot)) ||
                File.Exists(GetLegacyProjectIndexPath(projectRoot));
        }

        public static bool HasProjectMarker(string projectRoot)
        {
            return File.Exists(GetProjectManifestPath(projectRoot)) ||
                File.Exists(GetProjectIndexPath(projectRoot)) ||
                File.Exists(GetPreviousProjectManifestPath(projectRoot)) ||
                File.Exists(GetPreviousProjectIndexPath(projectRoot)) ||
                File.Exists(GetLegacyProjectManifestPath(projectRoot)) ||
                File.Exists(GetLegacyProjectIndexPath(projectRoot));
        }

        public static string GetWriteProjectManifestPath(string projectRoot)
        {
            if (UsesSpaceCosmosLayout(projectRoot))
            {
                return GetProjectManifestPath(projectRoot);
            }
            if (HasPreviousRootLayout(projectRoot))
            {
                return GetPreviousProjectManifestPath(projectRoot);
            }
            return GetLegacyProjectManifestPath(projectRoot);
        }

        public static string GetWriteLockfilePath(string projectRoot)
        {
            if (UsesSpaceCosmosLayout(projectRoot))
            {
                return GetLockfilePath(projectRoot);
            }
            if (HasPreviousRootLayout(projectRoot))
            {
                return GetPreviousLockfilePath(projectRoot);
            }
            return GetLegacyLockfilePath(projectRoot);
        }

        public static string GetWriteProjectIndexPath(string projectRoot)
        {
            if (UsesSpaceCosmosLayout(projectRoot))
            {
                return GetProjectIndexPath(projectRoot);
            }
            if (HasPreviousRootLayout(projectRoot))
            {
                return GetPreviousProjectIndexPath(projectRoot);
            }
            return GetLegacyProjectIndexPath(projectRoot);
        }

        /// <summary>Walks up from startDir for .space/cosmos/{cosmos.json,index.json}, root era.cosmos.json / .era/cosmos/index.json, or legacy equivalents; null if none.</summary>
        public static string FindProjectRoot(string startDir)
        {
            if (string.IsNullOrEmpty(startDir))
            {
                startDir = Directory.GetCurrentDirectory();
            }
            string dir;
            try
            {
                dir = Path.GetFullPath(startDir);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
            if (File.Exists(dir))
            {
                dir = Path.GetDirectoryName(dir);
            }
            int guard = 0;
            while (!string.IsNullOrEmpty(dir) && guard++ < 256)
            {
                if (HasProjectMarker(dir))
                {
                    return dir;
                }
                DirectoryInfo parent = Directory.GetParent(dir);
                if (parent == null)
                {
                    break;
                }
                dir = parent.FullName;
            }
            return null;
        }

        /// <summary>
        /// Resolves an Era Star (module) spec to a Nebula facade file using the project index
        /// (found by walking up from baseDir) and then the global active.json.
        /// Never throws for malformed index files (returns false).
        /// </summary>
        public static bool TryResolveNebulaModule(string moduleSpec, string baseDir, out string facadePath, out CosmosIndexEntry entry)
        {
            facadePath = null;
            entry = null;
            if (string.IsNullOrEmpty(moduleSpec))
            {
                return false;
            }
            string root = FindProjectRoot(baseDir);
            if (root != null && TryResolveInIndex(ResolveProjectIndexPath(root), moduleSpec, out facadePath, out entry))
            {
                return true;
            }
            string active;
            try
            {
                active = GetActiveIndexPath(GetCosmosHome());
            }
            catch (ArgumentException)
            {
                return false;
            }
            return TryResolveInIndex(active, moduleSpec, out facadePath, out entry);
        }

        /// <summary>Finds an installed Nebula (project index first, then active.json) by id or alias.</summary>
        public static bool TryFindInstalledNebula(string idOrAlias, string workingDirectory, out CosmosIndexEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(idOrAlias))
            {
                return false;
            }
            string root = FindProjectRoot(workingDirectory);
            if (root != null && TryFindInIndex(ResolveProjectIndexPath(root), idOrAlias, out entry))
            {
                return true;
            }
            string active;
            try
            {
                active = GetActiveIndexPath(GetCosmosHome());
            }
            catch (ArgumentException)
            {
                return false;
            }
            return TryFindInIndex(active, idOrAlias, out entry);
        }

        private static bool TryResolveInIndex(string indexPath, string moduleSpec, out string facadePath, out CosmosIndexEntry entry)
        {
            facadePath = null;
            entry = null;
            CosmosProjectIndex idx = TryLoadIndexQuietly(indexPath);
            return idx != null && idx.TryResolveModule(moduleSpec, out facadePath, out entry);
        }

        private static bool TryFindInIndex(string indexPath, string idOrAlias, out CosmosIndexEntry entry)
        {
            entry = null;
            CosmosProjectIndex idx = TryLoadIndexQuietly(indexPath);
            return idx != null && idx.TryFindNebula(idOrAlias, out entry);
        }

        private static CosmosProjectIndex TryLoadIndexQuietly(string indexPath)
        {
            if (string.IsNullOrEmpty(indexPath) || !File.Exists(indexPath))
            {
                return null;
            }
            try
            {
                return CosmosProjectIndex.Load(indexPath);
            }
            catch (NebulaManifestException)
            {
                return null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>True for non-empty relative paths without rooted segments, drive letters or "..".</summary>
        public static bool IsSafeRelativePath(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
            {
                return false;
            }
            string p = relativePath.Replace('\\', '/');
            if (p.StartsWith("/", StringComparison.Ordinal) || p.IndexOf(':') >= 0 || p.IndexOf('\0') >= 0)
            {
                return false;
            }
            string[] segments = p.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                if (segments[i] == "..")
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Combines root with a '/'-separated relative path; null when unsafe.</summary>
        public static string CombineRelative(string root, string relativePath)
        {
            if (string.IsNullOrEmpty(root) || !IsSafeRelativePath(relativePath))
            {
                return null;
            }
            string rel = relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            try
            {
                return Path.GetFullPath(Path.Combine(root, rel));
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
        }
    }

    // ------------------------------------------------------------------
    // Built-in catalog (names, aliases, bundles, suggestions)
    // ------------------------------------------------------------------

    public sealed class NebulaCatalogEntry
    {
        public readonly string Id;
        public readonly string PreferredAlias;
        public readonly string[] Aliases;

        /// <summary>Era Star (module) names the Nebula facade is expected to provide (e.g. "MatPlot").</summary>
        public readonly string[] Stars;

        public readonly string Category;
        public readonly string Description;
        public readonly bool Experimental;

        /// <summary>True when shipped with the Era repository as a reference Nebula (nebulae/&lt;id&gt;).</summary>
        public readonly bool Builtin;

        public readonly string DefaultAdapterKind;
        public readonly bool Planned;

        public NebulaCatalogEntry(string id, string preferredAlias, string[] aliases, string[] stars, string category, string description, bool experimental, bool builtin, string defaultAdapterKind, bool planned = false)
        {
            Id = id;
            PreferredAlias = preferredAlias;
            Aliases = aliases ?? new string[0];
            Stars = stars ?? new string[0];
            Category = category;
            Description = description;
            Experimental = experimental;
            Builtin = builtin;
            DefaultAdapterKind = defaultAdapterKind;
            Planned = planned;
        }
    }

    public sealed class NebulaBundle
    {
        public readonly string Name;
        public readonly string Description;
        public readonly string[] NebulaIds;
        public readonly bool Planned;

        public NebulaBundle(string name, string description, string[] nebulaIds, bool planned = false)
        {
            Name = name;
            Description = description;
            NebulaIds = nebulaIds ?? new string[0];
            Planned = planned;
        }
    }

    public static partial class NebulaCatalog
    {
        private static readonly NebulaCatalogEntry[] EntryList = BuildEntries();
        private static readonly NebulaBundle[] BundleList = BuildBundles();

        public static IList<NebulaCatalogEntry> Entries
        {
            get { return Array.AsReadOnly(EntryList); }
        }

        public static IList<NebulaBundle> Bundles
        {
            get { return Array.AsReadOnly(BundleList); }
        }

        /// <summary>Lowercase segments of [a-z0-9_-] separated by '.', 1..128 chars.</summary>
        public static bool IsValidNebulaId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 128)
            {
                return false;
            }
            string[] segments = id.Split('.');
            for (int s = 0; s < segments.Length; s++)
            {
                string seg = segments[s];
                if (seg.Length == 0)
                {
                    return false;
                }
                for (int i = 0; i < seg.Length; i++)
                {
                    char c = seg[i];
                    bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || ((c == '-' || c == '_') && i > 0);
                    if (!ok)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>Resolves a canonical id, alias, Star name or "era.nebula.&lt;id|alias&gt;" / "era.space.&lt;id|alias&gt;" (case-insensitive).</summary>
        public static bool TryResolve(string nameOrAlias, out NebulaCatalogEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(nameOrAlias))
            {
                return false;
            }
            string n = nameOrAlias.Trim();
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < EntryList.Length; i++)
                {
                    NebulaCatalogEntry e = EntryList[i];
                    if (string.Equals(e.Id, n, StringComparison.OrdinalIgnoreCase) ||
                        ContainsIgnoreCase(e.Aliases, n) ||
                        ContainsIgnoreCase(e.Stars, n))
                    {
                        entry = e;
                        return true;
                    }
                }
                if (pass == 0 && n.StartsWith(CosmosProjectIndex.ModulePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    n = n.Substring(CosmosProjectIndex.ModulePrefix.Length);
                }
                else if (pass == 0 && n.StartsWith(CosmosProjectIndex.LegacyModulePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    n = n.Substring(CosmosProjectIndex.LegacyModulePrefix.Length);
                }
                else
                {
                    break;
                }
            }
            return false;
        }

        public static NebulaCatalogEntry Find(string nameOrAlias)
        {
            NebulaCatalogEntry e;
            return TryResolve(nameOrAlias, out e) ? e : null;
        }

        /// <summary>Bundle lookup ignoring case, '-', '_' and spaces ("DataScience", "data-science").</summary>
        public static bool TryGetBundle(string name, out NebulaBundle bundle)
        {
            bundle = null;
            string key = NormalizeBundleName(name);
            if (key.Length == 0)
            {
                return false;
            }
            for (int i = 0; i < BundleList.Length; i++)
            {
                if (NormalizeBundleName(BundleList[i].Name) == key)
                {
                    bundle = BundleList[i];
                    return true;
                }
            }
            return false;
        }

        public static string NormalizeBundleName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }
            var sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c == '-' || c == '_' || c == ' ' || c == '.')
                {
                    continue;
                }
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        public static bool IsKnownName(string name)
        {
            NebulaCatalogEntry e;
            NebulaBundle b;
            return TryResolve(name, out e) || TryGetBundle(name, out b);
        }

        /// <summary>Preferred user-facing alias ("echo" for space.echo); falls back to the input.</summary>
        public static string GetPreferredAlias(string nameOrAlias)
        {
            NebulaCatalogEntry e;
            if (TryResolve(nameOrAlias, out e))
            {
                return string.IsNullOrEmpty(e.PreferredAlias) ? e.Id : e.PreferredAlias;
            }
            return nameOrAlias;
        }

        /// <summary>"era load &lt;alias&gt;".</summary>
        public static string GetLoadHint(string nameOrAlias)
        {
            return "era load " + GetPreferredAlias(nameOrAlias);
        }

        /// <summary>Compiler diagnostic for a recognized-but-not-loaded Nebula import, or null when unrecognized.</summary>
        public static string FormatMissingNebulaMessage(string moduleSpec)
        {
            NebulaCatalogEntry e;
            if (!TryResolve(moduleSpec, out e))
            {
                return null;
            }
            if (e.Planned)
            {
                return "Nebula '" + e.Id + "' is planned and is not bundled with this EDK.";
            }
            string alias = string.IsNullOrEmpty(e.PreferredAlias) ? e.Id : e.PreferredAlias;
            string trimmed = moduleSpec.Trim();
            if (string.Equals(trimmed, alias, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, e.Id, StringComparison.OrdinalIgnoreCase))
            {
                return "Nebula '" + alias + "' (package) is not loaded. Run: " + GetLoadHint(moduleSpec);
            }
            return "Nebula '" + alias + "' (package) is not loaded (needed for Star '" + trimmed + "'). Run: " + GetLoadHint(moduleSpec);
        }

        public static int Levenshtein(string a, string b)
        {
            a = a ?? string.Empty;
            b = b ?? string.Empty;
            if (a.Length == 0)
            {
                return b.Length;
            }
            if (b.Length == 0)
            {
                return a.Length;
            }
            int[] prev = new int[b.Length + 1];
            int[] cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++)
            {
                prev[j] = j;
            }
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                char ca = char.ToLowerInvariant(a[i - 1]);
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = ca == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                    int v = prev[j] + 1;
                    if (cur[j - 1] + 1 < v)
                    {
                        v = cur[j - 1] + 1;
                    }
                    if (prev[j - 1] + cost < v)
                    {
                        v = prev[j - 1] + cost;
                    }
                    cur[j] = v;
                }
                int[] tmp = prev;
                prev = cur;
                cur = tmp;
            }
            return prev[b.Length];
        }

        private sealed class Candidate
        {
            public string Name;
            public int Distance;
        }

        private static int CompareCandidates(Candidate x, Candidate y)
        {
            int c = x.Distance.CompareTo(y.Distance);
            if (c != 0)
            {
                return c;
            }
            return string.CompareOrdinal(x.Name, y.Name);
        }

        /// <summary>Closest catalog names (aliases, ids, stars, bundles) by case-insensitive Levenshtein distance.</summary>
        public static List<string> Suggest(string input, int maxResults)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(input) || maxResults <= 0)
            {
                return result;
            }
            string n = input.Trim();
            int threshold = n.Length <= 3 ? 1 : Math.Max(2, n.Length / 3);
            var best = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
            var names = new List<string>();
            for (int i = 0; i < EntryList.Length; i++)
            {
                names.AddRange(EntryList[i].Aliases);
                names.Add(EntryList[i].Id);
                names.AddRange(EntryList[i].Stars);
            }
            for (int i = 0; i < BundleList.Length; i++)
            {
                names.Add(BundleList[i].Name);
            }
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                int d = Levenshtein(n, name);
                if (d > threshold || d == 0)
                {
                    continue;
                }
                Candidate existing;
                if (!best.TryGetValue(name, out existing) || d < existing.Distance)
                {
                    var c = new Candidate();
                    c.Name = name;
                    c.Distance = d;
                    best[name] = c;
                }
            }
            var list = new List<Candidate>(best.Values);
            list.Sort(CompareCandidates);
            for (int i = 0; i < list.Count && result.Count < maxResults; i++)
            {
                result.Add(list[i].Name);
            }
            return result;
        }

        /// <summary>"Unknown Nebula 'numpi' (package). Did you mean 'numpy'?" (+ search hint).</summary>
        public static string FormatUnknownNebulaMessage(string input)
        {
            var sb = new StringBuilder();
            sb.Append("Unknown Nebula '").Append(input).Append("' (package).");
            List<string> suggestions = Suggest(input, 3);
            if (suggestions.Count == 1)
            {
                sb.Append(" Did you mean '").Append(suggestions[0]).Append("'?");
            }
            else if (suggestions.Count > 1)
            {
                sb.Append(" Did you mean ");
                for (int i = 0; i < suggestions.Count; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(i == suggestions.Count - 1 ? " or " : ", ");
                    }
                    sb.Append('\'').Append(suggestions[i]).Append('\'');
                }
                sb.Append('?');
            }
            sb.Append(" Run 'era cosmos search <term>' to browse available Nebulae.");
            return sb.ToString();
        }

        /// <summary>Catalog entries whose id, alias, Star, category or description contains the query (empty query = all).</summary>
        public static List<NebulaCatalogEntry> Search(string query)
        {
            var result = new List<NebulaCatalogEntry>();
            string q = (query ?? string.Empty).Trim();
            for (int i = 0; i < EntryList.Length; i++)
            {
                NebulaCatalogEntry e = EntryList[i];
                if (q.Length == 0 || MatchesQuery(e, q))
                {
                    result.Add(e);
                }
            }
            if (result.Count == 0 && q.Length > 0)
            {
                List<string> suggestions = Suggest(q, 5);
                for (int s = 0; s < suggestions.Count; s++)
                {
                    NebulaCatalogEntry e;
                    if (TryResolve(suggestions[s], out e) && !result.Contains(e))
                    {
                        result.Add(e);
                    }
                }
            }
            return result;
        }

        private static bool MatchesQuery(NebulaCatalogEntry e, string q)
        {
            if (IndexOfIgnoreCase(e.Id, q) || IndexOfIgnoreCase(e.Category, q) || IndexOfIgnoreCase(e.Description, q))
            {
                return true;
            }
            for (int i = 0; i < e.Aliases.Length; i++)
            {
                if (IndexOfIgnoreCase(e.Aliases[i], q))
                {
                    return true;
                }
            }
            for (int i = 0; i < e.Stars.Length; i++)
            {
                if (IndexOfIgnoreCase(e.Stars[i], q))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IndexOfIgnoreCase(string haystack, string needle)
        {
            return haystack != null && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool ContainsIgnoreCase(string[] values, string value)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (string.Equals(values[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
