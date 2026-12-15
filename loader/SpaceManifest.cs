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
    // Era Spaces: manifest, lockfile, index, path and catalog primitives.
    // Pure BCL, C# 5. Shared by erac (module resolution), era (runtime
    // bridge + CLI) and the UDE. No network or process access in this file.
    // ------------------------------------------------------------------

    public class SpaceJsonException : Exception
    {
        public SpaceJsonException(string message)
            : base(message)
        {
        }

        public SpaceJsonException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public class SpaceManifestException : Exception
    {
        public SpaceManifestException(string message)
            : base(message)
        {
        }

        public SpaceManifestException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    /// <summary>
    /// Insertion-ordered JSON object. Parsed objects preserve source order;
    /// serialization writes keys in insertion order (deterministic).
    /// </summary>
    public sealed class SpaceJsonObject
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

        public SpaceJsonObject GetObject(string key)
        {
            object value;
            if (TryGetValue(key, out value))
            {
                return value as SpaceJsonObject;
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
            SpaceJsonObject obj = GetObject(key);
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
    /// Objects parse to <see cref="SpaceJsonObject"/>, arrays to List&lt;object&gt;,
    /// integers to long (double when out of range or fractional), plus string/bool/null.
    /// </summary>
    public static class SpaceJson
    {
        private const int MaxDepth = 128;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static object Parse(string text)
        {
            if (text == null)
            {
                throw new SpaceJsonException("JSON text is null.");
            }
            var parser = new Parser(text);
            return parser.ParseDocument();
        }

        public static SpaceJsonObject ParseObject(string text)
        {
            object value = Parse(text);
            var obj = value as SpaceJsonObject;
            if (obj == null)
            {
                throw new SpaceJsonException("Expected a JSON object at the document root.");
            }
            return obj;
        }

        public static SpaceJsonObject ReadObjectFile(string path)
        {
            string text;
            try
            {
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (IOException ex)
            {
                throw new SpaceJsonException("Cannot read '" + path + "': " + ex.Message, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new SpaceJsonException("Cannot read '" + path + "': " + ex.Message, ex);
            }
            try
            {
                return ParseObject(text);
            }
            catch (SpaceJsonException ex)
            {
                throw new SpaceJsonException("Invalid JSON in '" + path + "': " + ex.Message, ex);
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
                throw new SpaceJsonException("JSON nesting too deep.");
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
            var obj = value as SpaceJsonObject;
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

            private SpaceJsonException Error(string message)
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
                return new SpaceJsonException(string.Format(CultureInfo.InvariantCulture, "{0} at line {1}, column {2}.", message, line, col));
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

            private SpaceJsonObject ParseObject(int depth)
            {
                var obj = new SpaceJsonObject();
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

    public sealed class SpaceVersion : IComparable<SpaceVersion>
    {
        public readonly int Major;
        public readonly int Minor;
        public readonly int Patch;
        public readonly string Prerelease;
        public readonly string Original;

        public SpaceVersion(int major, int minor, int patch, string prerelease)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
            Prerelease = prerelease ?? string.Empty;
            Original = string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}", major, minor, patch) +
                (Prerelease.Length > 0 ? "-" + Prerelease : string.Empty);
        }

        private SpaceVersion(int major, int minor, int patch, string prerelease, string original)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
            Prerelease = prerelease ?? string.Empty;
            Original = original;
        }

        /// <summary>Parses "1", "1.2", "1.2.3", optional leading 'v', "-prerelease" and ignored "+build".</summary>
        public static bool TryParse(string text, out SpaceVersion version)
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
            version = new SpaceVersion(nums[0], nums[1], nums[2], pre, text.Trim());
            return true;
        }

        public static bool IsValid(string text)
        {
            SpaceVersion v;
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

        public int CompareTo(SpaceVersion other)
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
            SpaceVersion va;
            SpaceVersion vb;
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
    public static class SpaceVersionConstraint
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
                SpaceVersion lower;
                SpaceVersion upper;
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
            SpaceVersion v;
            if (!SpaceVersion.TryParse(version, out v))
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
                SpaceVersion lower;
                SpaceVersion upper;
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

        private static bool TryParseComparator(string token, out SpaceVersion lower, out bool lowerInclusive, out SpaceVersion upper, out bool upperInclusive)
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
                if (!SpaceVersion.IsDigits(p) || !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out nums[i]))
                {
                    return false;
                }
                specified++;
            }
            if (specified == 0)
            {
                return op.Length == 0;
            }
            var baseVersion = new SpaceVersion(nums[0], nums[1], nums[2], specified == 3 ? pre : string.Empty);
            SpaceVersion wildcardUpper = null;
            if (specified == 1)
            {
                wildcardUpper = new SpaceVersion(nums[0] + 1, 0, 0, null);
            }
            else if (specified == 2)
            {
                wildcardUpper = new SpaceVersion(nums[0], nums[1] + 1, 0, null);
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
                        upper = new SpaceVersion(nums[0] + 1, 0, 0, null);
                    }
                    else if (nums[1] > 0 || specified == 2)
                    {
                        upper = new SpaceVersion(0, nums[1] + 1, 0, null);
                    }
                    else
                    {
                        upper = new SpaceVersion(0, 0, nums[2] + 1, null);
                    }
                    return true;
                case "~":
                    lower = baseVersion;
                    if (specified >= 2)
                    {
                        upper = new SpaceVersion(nums[0], nums[1] + 1, 0, null);
                    }
                    else
                    {
                        upper = new SpaceVersion(nums[0] + 1, 0, 0, null);
                    }
                    return true;
                default:
                    return false;
            }
        }
    }

    // ------------------------------------------------------------------
    // space.json (per-Space package manifest)
    // ------------------------------------------------------------------

    public sealed class SpacePlatformArtifact
    {
        public string Platform;
        public string Path;
        public string Sha256;
        public string Url;
        public long Size;

        public static SpacePlatformArtifact FromJson(SpaceJsonObject o)
        {
            var a = new SpacePlatformArtifact();
            a.Platform = o.GetString("platform");
            a.Path = o.GetString("path");
            a.Sha256 = o.GetString("sha256");
            a.Url = o.GetString("url");
            a.Size = o.GetInt64("size", 0);
            return a;
        }

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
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

    public sealed class SpaceAdapterSpec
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
        public List<SpacePlatformArtifact> Platforms = new List<SpacePlatformArtifact>();

        /// <summary>Unrecognized adapter keys, preserved verbatim for adapter-specific options.</summary>
        public SpaceJsonObject Extra = new SpaceJsonObject();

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

        public static SpaceAdapterSpec FromJson(SpaceJsonObject o)
        {
            var a = new SpaceAdapterSpec();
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
                    var po = plats[i] as SpaceJsonObject;
                    if (po != null)
                    {
                        a.Platforms.Add(SpacePlatformArtifact.FromJson(po));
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

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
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

        public SpacePlatformArtifact FindArtifact(string platformId)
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

        public SpacePlatformArtifact FindArtifactForCurrentPlatform()
        {
            return FindArtifact(SpacePlatformArtifact.CurrentPlatformId());
        }
    }

    public sealed class SpaceManifest
    {
        public const string FileName = "space.json";
        public const string CurrentAbiVersion = "space-abi-1";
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
        public SpaceAdapterSpec Adapter;

        /// <summary>Alternative adapters ("adapters" key), selectable with --adapter.</summary>
        public List<SpaceAdapterSpec> Adapters = new List<SpaceAdapterSpec>();

        /// <summary>Era module name (e.g. "EchoSpace", "era.space.echo") to facade path relative to the Space root.</summary>
        public SortedDictionary<string, string> Exports = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Space id to version constraint.</summary>
        public SortedDictionary<string, string> Dependencies = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Optional integrity map: relative file path to lowercase SHA-256 hex.</summary>
        public SortedDictionary<string, string> Files = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Unrecognized top-level keys (preserved).</summary>
        public SpaceJsonObject Extra = new SpaceJsonObject();

        /// <summary>Directory containing space.json (set by Load/LoadFromDirectory; not serialized).</summary>
        public string RootDirectory;

        public static SpaceManifest Parse(string json)
        {
            SpaceJsonObject o;
            try
            {
                o = SpaceJson.ParseObject(json);
            }
            catch (SpaceJsonException ex)
            {
                throw new SpaceManifestException("Invalid space.json: " + ex.Message, ex);
            }
            return FromJson(o);
        }

        public static SpaceManifest FromJson(SpaceJsonObject o)
        {
            var m = new SpaceManifest();
            m.SchemaVersion = (int)o.GetInt64("schemaVersion", CurrentSchemaVersion);
            m.Id = o.GetString("id");
            m.Version = o.GetString("version");
            m.AbiVersion = o.GetString("abiVersion");
            m.DisplayName = o.GetString("name");
            m.Description = o.GetString("description");
            m.License = o.GetString("license");
            m.Homepage = o.GetString("homepage");
            m.Experimental = o.GetBool("experimental", false);
            m.Aliases = o.GetStringList("aliases");
            m.Tags = o.GetStringList("tags");
            m.Capabilities = o.GetStringList("capabilities");
            SpaceJsonObject adapter = o.GetObject("adapter");
            if (adapter != null)
            {
                m.Adapter = SpaceAdapterSpec.FromJson(adapter);
            }
            List<object> adapters = o.GetArray("adapters");
            if (adapters != null)
            {
                for (int i = 0; i < adapters.Count; i++)
                {
                    var ao = adapters[i] as SpaceJsonObject;
                    if (ao != null)
                    {
                        m.Adapters.Add(SpaceAdapterSpec.FromJson(ao));
                    }
                }
            }
            if (m.Adapter == null && m.Adapters.Count > 0)
            {
                m.Adapter = m.Adapters[0];
                m.Adapters.RemoveAt(0);
            }
            m.Exports = o.GetStringMap("exports");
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

        public static SpaceManifest Load(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            if (!File.Exists(full))
            {
                throw new SpaceManifestException("Space manifest not found: " + full);
            }
            SpaceJsonObject o;
            try
            {
                o = SpaceJson.ReadObjectFile(full);
            }
            catch (SpaceJsonException ex)
            {
                throw new SpaceManifestException(ex.Message, ex);
            }
            SpaceManifest m = FromJson(o);
            m.RootDirectory = System.IO.Path.GetDirectoryName(full);
            return m;
        }

        public static SpaceManifest LoadFromDirectory(string directory)
        {
            return Load(System.IO.Path.Combine(directory, FileName));
        }

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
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
            o.Set("exports", Exports ?? new SortedDictionary<string, string>(StringComparer.Ordinal));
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
            return SpaceJson.Serialize(ToJsonObject());
        }

        /// <summary>All adapters, primary first.</summary>
        public List<SpaceAdapterSpec> AllAdapters()
        {
            var list = new List<SpaceAdapterSpec>();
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
        public SpaceAdapterSpec SelectAdapter(string preferredKind)
        {
            if (string.IsNullOrEmpty(preferredKind))
            {
                return Adapter;
            }
            List<SpaceAdapterSpec> all = AllAdapters();
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Kind, preferredKind, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }
            return null;
        }

        /// <summary>True when the Space or the given adapter (primary when null) is flagged experimental.</summary>
        public bool IsExperimental(SpaceAdapterSpec adapter)
        {
            SpaceAdapterSpec a = adapter ?? Adapter;
            return Experimental || (a != null && a.Experimental);
        }

        public bool MatchesName(string nameOrAlias)
        {
            if (string.IsNullOrEmpty(nameOrAlias))
            {
                return false;
            }
            string n = nameOrAlias.Trim();
            if (n.StartsWith(SpaceProjectIndex.ModulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                n = n.Substring(SpaceProjectIndex.ModulePrefix.Length);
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
            if (Exports != null)
            {
                foreach (KeyValuePair<string, string> kv in Exports)
                {
                    if (string.Equals(kv.Key, nameOrAlias.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Absolute facade path for an export name (exact, then case-insensitive), or null.</summary>
        public string ResolveExport(string exportName)
        {
            if (Exports == null || string.IsNullOrEmpty(RootDirectory) || string.IsNullOrEmpty(exportName))
            {
                return null;
            }
            string rel;
            if (!Exports.TryGetValue(exportName, out rel))
            {
                rel = null;
                foreach (KeyValuePair<string, string> kv in Exports)
                {
                    if (string.Equals(kv.Key, exportName, StringComparison.OrdinalIgnoreCase))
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
            return SpacePathResolver.CombineRelative(RootDirectory, rel);
        }

        /// <summary>Validates schema; returns human-readable errors (empty when valid).</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (SchemaVersion != CurrentSchemaVersion)
            {
                errors.Add(string.Format(CultureInfo.InvariantCulture, "Unsupported schemaVersion {0} (expected {1}).", SchemaVersion, CurrentSchemaVersion));
            }
            if (!SpaceCatalog.IsValidSpaceId(Id))
            {
                errors.Add("Invalid or missing 'id' (lowercase letters, digits, '.', '-', '_'; e.g. \"space.echo\").");
            }
            if (!SpaceVersion.IsValid(Version))
            {
                errors.Add("Invalid or missing 'version' (expected semantic version such as \"1.0.0\").");
            }
            if (!string.Equals(AbiVersion, CurrentAbiVersion, StringComparison.Ordinal))
            {
                errors.Add("Unsupported 'abiVersion' '" + (AbiVersion ?? "<missing>") + "' (expected \"" + CurrentAbiVersion + "\").");
            }
            if (Adapter == null)
            {
                errors.Add("Missing 'adapter' object.");
            }
            List<SpaceAdapterSpec> all = AllAdapters();
            for (int i = 0; i < all.Count; i++)
            {
                SpaceAdapterSpec a = all[i];
                if (!SpaceAdapterSpec.IsKnownKind(a.Kind))
                {
                    errors.Add("Unknown adapter kind '" + (a.Kind ?? "<missing>") + "' (expected one of: " + string.Join(", ", new List<string>(SpaceAdapterSpec.KnownKinds).ToArray()) + ").");
                    continue;
                }
                if (a.Kind == SpaceAdapterSpec.KindLocalRuntime && string.IsNullOrEmpty(a.Command) && string.IsNullOrEmpty(a.Entry))
                {
                    errors.Add("Adapter 'local_runtime' requires 'command' or 'entry'.");
                }
                if (a.Kind == SpaceAdapterSpec.KindService && string.IsNullOrEmpty(a.Url))
                {
                    errors.Add("Adapter 'service' requires 'url'.");
                }
                if (a.Kind == SpaceAdapterSpec.KindNativeFfi && string.IsNullOrEmpty(a.Library) && (a.Platforms == null || a.Platforms.Count == 0))
                {
                    errors.Add("Adapter 'native_ffi' requires 'library' or 'platforms'.");
                }
                if (a.Platforms != null)
                {
                    for (int p = 0; p < a.Platforms.Count; p++)
                    {
                        SpacePlatformArtifact art = a.Platforms[p];
                        if (string.IsNullOrEmpty(art.Platform))
                        {
                            errors.Add("Adapter platform artifact is missing 'platform'.");
                        }
                        if (!string.IsNullOrEmpty(art.Path) && !SpacePathResolver.IsSafeRelativePath(art.Path))
                        {
                            errors.Add("Adapter platform artifact path '" + art.Path + "' must be a safe relative path.");
                        }
                        if (!string.IsNullOrEmpty(art.Sha256) && !SpaceJson.IsSha256Hex(art.Sha256))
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
            if (Exports != null)
            {
                foreach (KeyValuePair<string, string> kv in Exports)
                {
                    if (string.IsNullOrEmpty(kv.Key))
                    {
                        errors.Add("Export names must not be empty.");
                    }
                    if (!SpacePathResolver.IsSafeRelativePath(kv.Value) || !kv.Value.EndsWith(".era", StringComparison.OrdinalIgnoreCase))
                    {
                        errors.Add("Export '" + kv.Key + "' must map to a safe relative '.era' facade path (got '" + kv.Value + "').");
                    }
                }
            }
            if (Dependencies != null)
            {
                foreach (KeyValuePair<string, string> kv in Dependencies)
                {
                    if (!SpaceCatalog.IsValidSpaceId(kv.Key))
                    {
                        errors.Add("Invalid dependency id '" + kv.Key + "'.");
                    }
                    if (!SpaceVersionConstraint.IsValid(kv.Value))
                    {
                        errors.Add("Invalid version constraint '" + kv.Value + "' for dependency '" + kv.Key + "'.");
                    }
                    if (string.Equals(kv.Key, Id, StringComparison.Ordinal))
                    {
                        errors.Add("A Space cannot depend on itself.");
                    }
                }
            }
            if (Files != null)
            {
                foreach (KeyValuePair<string, string> kv in Files)
                {
                    if (!SpacePathResolver.IsSafeRelativePath(kv.Key))
                    {
                        errors.Add("Integrity entry '" + kv.Key + "' must be a safe relative path.");
                    }
                    if (!SpaceJson.IsSha256Hex(kv.Value))
                    {
                        errors.Add("Integrity hash for '" + kv.Key + "' is not a 64-character hex SHA-256 digest.");
                    }
                }
            }
            return errors;
        }
    }

    // ------------------------------------------------------------------
    // era.space.json (project manifest)
    // ------------------------------------------------------------------

    public sealed class SpaceProjectManifest
    {
        public const string FileName = "era.space.json";
        public const int CurrentSchemaVersion = 1;

        public int SchemaVersion = CurrentSchemaVersion;
        public string Name;

        /// <summary>Direct Space dependencies: id to version constraint ("*" for any).</summary>
        public SortedDictionary<string, string> Spaces = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Optional adapter kind override per Space id.</summary>
        public SortedDictionary<string, string> Adapters = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Optional explicit source per Space id (directory, .zip path or https URL).</summary>
        public SortedDictionary<string, string> Sources = new SortedDictionary<string, string>(StringComparer.Ordinal);

        public bool AllowExperimental = true;
        public SpaceJsonObject Extra = new SpaceJsonObject();

        public static SpaceProjectManifest Parse(string json)
        {
            SpaceJsonObject o;
            try
            {
                o = SpaceJson.ParseObject(json);
            }
            catch (SpaceJsonException ex)
            {
                throw new SpaceManifestException("Invalid " + FileName + ": " + ex.Message, ex);
            }
            return FromJson(o);
        }

        public static SpaceProjectManifest FromJson(SpaceJsonObject o)
        {
            var m = new SpaceProjectManifest();
            m.SchemaVersion = (int)o.GetInt64("schemaVersion", CurrentSchemaVersion);
            m.Name = o.GetString("name");
            m.Spaces = o.GetStringMap("spaces");
            m.Adapters = o.GetStringMap("adapters");
            m.Sources = o.GetStringMap("sources");
            m.AllowExperimental = o.GetBool("allowExperimental", true);
            IList<string> keys = o.Keys;
            for (int i = 0; i < keys.Count; i++)
            {
                switch (keys[i])
                {
                    case "schemaVersion":
                    case "name":
                    case "spaces":
                    case "adapters":
                    case "sources":
                    case "allowExperimental":
                        break;
                    default:
                        m.Extra.Set(keys[i], o[keys[i]]);
                        break;
                }
            }
            return m;
        }

        public static SpaceProjectManifest Load(string path)
        {
            try
            {
                return FromJson(SpaceJson.ReadObjectFile(path));
            }
            catch (SpaceJsonException ex)
            {
                throw new SpaceManifestException(ex.Message, ex);
            }
        }

        public void Save(string path)
        {
            SpaceJson.WriteFileAtomic(path, ToJsonObject());
        }

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
            o.Set("schemaVersion", (long)SchemaVersion);
            o.Set("name", Name ?? string.Empty);
            o.Set("spaces", Spaces);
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
            return SpaceJson.Serialize(ToJsonObject());
        }
    }

    // ------------------------------------------------------------------
    // era.space.lock
    // ------------------------------------------------------------------

    public sealed class SpaceLockEntry
    {
        public string Id;
        public string Version;
        public string Requested;
        public string Source;

        /// <summary>Deterministic SHA-256 tree hash of the installed Space directory.</summary>
        public string Sha256;

        /// <summary>SHA-256 of the downloaded/archived artifact (zip or URL), when applicable.</summary>
        public string ArchiveSha256;

        public string Adapter;
        public string AbiVersion;
        public bool Experimental;
        public bool Direct;
        public List<string> Dependencies = new List<string>();

        public static SpaceLockEntry FromJson(SpaceJsonObject o)
        {
            var e = new SpaceLockEntry();
            e.Id = o.GetString("id");
            e.Version = o.GetString("version");
            e.Requested = o.GetString("requested", "*");
            e.Source = o.GetString("source");
            e.Sha256 = o.GetString("sha256");
            e.ArchiveSha256 = o.GetString("archiveSha256");
            e.Adapter = o.GetString("adapter");
            e.AbiVersion = o.GetString("abiVersion", SpaceManifest.CurrentAbiVersion);
            e.Experimental = o.GetBool("experimental", false);
            e.Direct = o.GetBool("direct", true);
            e.Dependencies = o.GetStringList("dependencies");
            return e;
        }

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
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
            o.Set("abiVersion", AbiVersion ?? SpaceManifest.CurrentAbiVersion);
            o.Set("experimental", Experimental);
            o.Set("direct", Direct);
            var deps = new List<string>(Dependencies ?? new List<string>());
            deps.Sort(StringComparer.Ordinal);
            o.Set("dependencies", deps);
            return o;
        }
    }

    public sealed class SpaceLockfile
    {
        public const string FileName = "era.space.lock";
        public const int CurrentLockfileVersion = 1;

        public int LockfileVersion = CurrentLockfileVersion;
        public List<SpaceLockEntry> Entries = new List<SpaceLockEntry>();

        public static SpaceLockfile Parse(string json)
        {
            SpaceJsonObject o;
            try
            {
                o = SpaceJson.ParseObject(json);
            }
            catch (SpaceJsonException ex)
            {
                throw new SpaceManifestException("Invalid " + FileName + ": " + ex.Message, ex);
            }
            return FromJson(o);
        }

        public static SpaceLockfile FromJson(SpaceJsonObject o)
        {
            var l = new SpaceLockfile();
            l.LockfileVersion = (int)o.GetInt64("lockfileVersion", CurrentLockfileVersion);
            if (l.LockfileVersion != CurrentLockfileVersion)
            {
                throw new SpaceManifestException(string.Format(CultureInfo.InvariantCulture, "Unsupported lockfileVersion {0}.", l.LockfileVersion));
            }
            List<object> spaces = o.GetArray("spaces");
            if (spaces != null)
            {
                for (int i = 0; i < spaces.Count; i++)
                {
                    var so = spaces[i] as SpaceJsonObject;
                    if (so != null)
                    {
                        l.Entries.Add(SpaceLockEntry.FromJson(so));
                    }
                }
            }
            return l;
        }

        public static SpaceLockfile Load(string path)
        {
            try
            {
                return FromJson(SpaceJson.ReadObjectFile(path));
            }
            catch (SpaceJsonException ex)
            {
                throw new SpaceManifestException(ex.Message, ex);
            }
        }

        public static SpaceLockfile LoadOrEmpty(string path)
        {
            if (!File.Exists(path))
            {
                return new SpaceLockfile();
            }
            return Load(path);
        }

        public void Save(string path)
        {
            SpaceJson.WriteFileAtomic(path, ToJsonObject());
        }

        public SpaceJsonObject ToJsonObject()
        {
            var sorted = new List<SpaceLockEntry>(Entries);
            sorted.Sort(CompareEntries);
            var o = new SpaceJsonObject();
            o.Set("lockfileVersion", (long)LockfileVersion);
            o.Set("abiVersion", SpaceManifest.CurrentAbiVersion);
            var list = new List<object>();
            for (int i = 0; i < sorted.Count; i++)
            {
                list.Add(sorted[i].ToJsonObject());
            }
            o.Set("spaces", list);
            return o;
        }

        public string ToJson()
        {
            return SpaceJson.Serialize(ToJsonObject());
        }

        private static int CompareEntries(SpaceLockEntry a, SpaceLockEntry b)
        {
            return string.CompareOrdinal(a.Id, b.Id);
        }

        public SpaceLockEntry Find(string id)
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

        public void Upsert(SpaceLockEntry entry)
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
    // .era/space/index.json (project) and <home>/active.json (global)
    // ------------------------------------------------------------------

    public sealed class SpaceIndexEntry
    {
        public string Id;
        public string Version;

        /// <summary>Absolute path of the installed Space directory (store/&lt;id&gt;/&lt;version&gt;).</summary>
        public string Path;

        /// <summary>Selected adapter kind.</summary>
        public string Adapter;

        public bool Experimental;
        public List<string> Aliases = new List<string>();
        public SortedDictionary<string, string> Exports = new SortedDictionary<string, string>(StringComparer.Ordinal);

        public static SpaceIndexEntry FromJson(SpaceJsonObject o)
        {
            var e = new SpaceIndexEntry();
            e.Id = o.GetString("id");
            e.Version = o.GetString("version");
            e.Path = o.GetString("path");
            e.Adapter = o.GetString("adapter");
            e.Experimental = o.GetBool("experimental", false);
            e.Aliases = o.GetStringList("aliases");
            e.Exports = o.GetStringMap("exports");
            return e;
        }

        public static SpaceIndexEntry FromManifest(SpaceManifest manifest, string installedPath, string adapterKind)
        {
            var e = new SpaceIndexEntry();
            e.Id = manifest.Id;
            e.Version = manifest.Version;
            e.Path = installedPath;
            SpaceAdapterSpec a = manifest.SelectAdapter(adapterKind) ?? manifest.Adapter;
            e.Adapter = a != null ? a.Kind : adapterKind;
            e.Experimental = manifest.IsExperimental(a);
            e.Aliases = new List<string>(manifest.Aliases ?? new List<string>());
            e.Exports = new SortedDictionary<string, string>(manifest.Exports ?? new SortedDictionary<string, string>(StringComparer.Ordinal), StringComparer.Ordinal);
            return e;
        }

        public SpaceJsonObject ToJsonObject()
        {
            var o = new SpaceJsonObject();
            o.Set("id", Id ?? string.Empty);
            o.Set("version", Version ?? string.Empty);
            o.Set("path", Path ?? string.Empty);
            o.Set("adapter", Adapter ?? string.Empty);
            o.Set("experimental", Experimental);
            o.Set("aliases", new List<string>(Aliases ?? new List<string>()));
            o.Set("exports", Exports ?? new SortedDictionary<string, string>(StringComparer.Ordinal));
            return o;
        }

        /// <summary>Loads the installed space.json (RootDirectory = Path).</summary>
        public SpaceManifest LoadManifest()
        {
            if (string.IsNullOrEmpty(Path))
            {
                throw new SpaceManifestException("Space '" + Id + "' has no installed path in the index.");
            }
            return SpaceManifest.LoadFromDirectory(Path);
        }

        public bool MatchesName(string nameOrAlias)
        {
            if (string.IsNullOrEmpty(nameOrAlias))
            {
                return false;
            }
            string n = nameOrAlias.Trim();
            if (n.StartsWith(SpaceProjectIndex.ModulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                n = n.Substring(SpaceProjectIndex.ModulePrefix.Length);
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

        /// <summary>Absolute facade path for an export (exact then case-insensitive), or null.</summary>
        public string ResolveExportPath(string exportName)
        {
            if (Exports == null || string.IsNullOrEmpty(Path) || string.IsNullOrEmpty(exportName))
            {
                return null;
            }
            string rel;
            if (Exports.TryGetValue(exportName, out rel))
            {
                return SpacePathResolver.CombineRelative(Path, rel);
            }
            foreach (KeyValuePair<string, string> kv in Exports)
            {
                if (string.Equals(kv.Key, exportName, StringComparison.OrdinalIgnoreCase))
                {
                    return SpacePathResolver.CombineRelative(Path, kv.Value);
                }
            }
            return null;
        }

        /// <summary>Default facade: export "era.space.&lt;id&gt;" when present, else the first export by name.</summary>
        public string DefaultFacadePath()
        {
            if (Exports == null || Exports.Count == 0 || string.IsNullOrEmpty(Path))
            {
                return null;
            }
            string rel;
            if (Exports.TryGetValue(SpaceProjectIndex.ModulePrefix + Id, out rel))
            {
                return SpacePathResolver.CombineRelative(Path, rel);
            }
            foreach (KeyValuePair<string, string> kv in Exports)
            {
                return SpacePathResolver.CombineRelative(Path, kv.Value);
            }
            return null;
        }
    }

    public sealed class SpaceProjectIndex
    {
        public const string ModulePrefix = "era.space.";
        public const int CurrentIndexVersion = 1;

        public int IndexVersion = CurrentIndexVersion;
        public List<SpaceIndexEntry> Spaces = new List<SpaceIndexEntry>();

        public static SpaceProjectIndex FromJson(SpaceJsonObject o)
        {
            var idx = new SpaceProjectIndex();
            idx.IndexVersion = (int)o.GetInt64("indexVersion", CurrentIndexVersion);
            List<object> spaces = o.GetArray("spaces");
            if (spaces != null)
            {
                for (int i = 0; i < spaces.Count; i++)
                {
                    var so = spaces[i] as SpaceJsonObject;
                    if (so != null)
                    {
                        idx.Spaces.Add(SpaceIndexEntry.FromJson(so));
                    }
                }
            }
            return idx;
        }

        /// <summary>Loads an index file; returns an empty index when the file does not exist.</summary>
        public static SpaceProjectIndex Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return new SpaceProjectIndex();
            }
            try
            {
                return FromJson(SpaceJson.ReadObjectFile(path));
            }
            catch (SpaceJsonException ex)
            {
                throw new SpaceManifestException(ex.Message, ex);
            }
        }

        public static SpaceProjectIndex LoadForProject(string projectRoot)
        {
            return Load(SpacePathResolver.GetProjectIndexPath(projectRoot));
        }

        public void Save(string path)
        {
            SpaceJson.WriteFileAtomic(path, ToJsonObject());
        }

        public SpaceJsonObject ToJsonObject()
        {
            var sorted = new List<SpaceIndexEntry>(Spaces);
            sorted.Sort(CompareEntries);
            var o = new SpaceJsonObject();
            o.Set("indexVersion", (long)IndexVersion);
            o.Set("abiVersion", SpaceManifest.CurrentAbiVersion);
            var list = new List<object>();
            for (int i = 0; i < sorted.Count; i++)
            {
                list.Add(sorted[i].ToJsonObject());
            }
            o.Set("spaces", list);
            return o;
        }

        private static int CompareEntries(SpaceIndexEntry a, SpaceIndexEntry b)
        {
            return string.CompareOrdinal(a.Id, b.Id);
        }

        public void Upsert(SpaceIndexEntry entry)
        {
            for (int i = 0; i < Spaces.Count; i++)
            {
                if (string.Equals(Spaces[i].Id, entry.Id, StringComparison.Ordinal))
                {
                    Spaces[i] = entry;
                    return;
                }
            }
            Spaces.Add(entry);
        }

        public bool Remove(string id)
        {
            for (int i = 0; i < Spaces.Count; i++)
            {
                if (string.Equals(Spaces[i].Id, id, StringComparison.Ordinal))
                {
                    Spaces.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>Finds an entry by id, alias, "era.space.&lt;id&gt;", or a catalog alias of its id.</summary>
        public bool TryFindSpace(string idOrAlias, out SpaceIndexEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(idOrAlias))
            {
                return false;
            }
            for (int i = 0; i < Spaces.Count; i++)
            {
                if (Spaces[i].MatchesName(idOrAlias))
                {
                    entry = Spaces[i];
                    return true;
                }
            }
            SpaceCatalogEntry cat;
            if (SpaceCatalog.TryResolve(idOrAlias, out cat))
            {
                for (int i = 0; i < Spaces.Count; i++)
                {
                    if (string.Equals(Spaces[i].Id, cat.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        entry = Spaces[i];
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Resolves an Era module spec ("EchoSpace", "era.space.echo", "echo", "space.echo")
        /// to an existing facade .era file of an indexed Space.
        /// </summary>
        public bool TryResolveModule(string moduleSpec, out string facadePath, out SpaceIndexEntry entry)
        {
            facadePath = null;
            entry = null;
            if (string.IsNullOrEmpty(moduleSpec))
            {
                return false;
            }
            string spec = moduleSpec.Trim();
            // 1. Exact export name match.
            for (int i = 0; i < Spaces.Count; i++)
            {
                SpaceIndexEntry e = Spaces[i];
                string rel;
                if (e.Exports != null && e.Exports.TryGetValue(spec, out rel))
                {
                    string p = SpacePathResolver.CombineRelative(e.Path, rel);
                    if (p != null && File.Exists(p))
                    {
                        facadePath = p;
                        entry = e;
                        return true;
                    }
                }
            }
            // 2. Case-insensitive export name match.
            for (int i = 0; i < Spaces.Count; i++)
            {
                SpaceIndexEntry e = Spaces[i];
                string p = e.ResolveExportPath(spec);
                if (p != null && File.Exists(p))
                {
                    facadePath = p;
                    entry = e;
                    return true;
                }
            }
            // 3. Id / alias / era.space.<id> / catalog alias -> default facade.
            SpaceIndexEntry found;
            if (TryFindSpace(spec, out found))
            {
                string p = found.DefaultFacadePath();
                if (p != null && File.Exists(p))
                {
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

    public static class SpacePathResolver
    {
        public const string SpaceHomeEnvVar = "ERA_SPACE_HOME";
        public const string ActiveIndexFileName = "active.json";
        public const string ProjectSpaceDirectory = ".era";

        public static bool IsWindows
        {
            get { return Path.DirectorySeparatorChar == '\\'; }
        }

        /// <summary>ERA_SPACE_HOME, else %LOCALAPPDATA%\Era\spaces (Windows) or ~/.era/spaces (Unix).</summary>
        public static string GetSpaceHome()
        {
            string env = Environment.GetEnvironmentVariable(SpaceHomeEnvVar);
            if (!string.IsNullOrEmpty(env) && env.Trim().Length > 0)
            {
                return Path.GetFullPath(env.Trim());
            }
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
                return Path.Combine(Path.Combine(local, "Era"), "spaces");
            }
            string home = Environment.GetEnvironmentVariable("HOME");
            if (string.IsNullOrEmpty(home))
            {
                home = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            }
            if (string.IsNullOrEmpty(home))
            {
                home = Path.GetTempPath();
            }
            return Path.Combine(Path.Combine(home, ".era"), "spaces");
        }

        public static string GetStoreDirectory(string spaceHome)
        {
            return Path.Combine(spaceHome, "store");
        }

        public static string GetStagingDirectory(string spaceHome)
        {
            return Path.Combine(spaceHome, "staging");
        }

        public static string GetCacheDirectory(string spaceHome)
        {
            return Path.Combine(spaceHome, "cache");
        }

        public static string GetActiveIndexPath(string spaceHome)
        {
            return Path.Combine(spaceHome, ActiveIndexFileName);
        }

        public static string GetInstallDirectory(string spaceHome, string id, string version)
        {
            return Path.Combine(Path.Combine(GetStoreDirectory(spaceHome), id), version);
        }

        public static string GetProjectManifestPath(string projectRoot)
        {
            return Path.Combine(projectRoot, SpaceProjectManifest.FileName);
        }

        public static string GetLockfilePath(string projectRoot)
        {
            return Path.Combine(projectRoot, SpaceLockfile.FileName);
        }

        public static string GetProjectIndexPath(string projectRoot)
        {
            return Path.Combine(Path.Combine(Path.Combine(projectRoot, ProjectSpaceDirectory), "space"), "index.json");
        }

        /// <summary>Walks up from startDir for era.space.json or .era/space/index.json; null if none.</summary>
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
                if (File.Exists(GetProjectManifestPath(dir)) || File.Exists(GetProjectIndexPath(dir)))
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
        /// Resolves an Era module spec to a Space facade file using the project index
        /// (found by walking up from baseDir) and then the global active.json.
        /// Never throws for malformed index files (returns false).
        /// </summary>
        public static bool TryResolveSpaceModule(string moduleSpec, string baseDir, out string facadePath, out SpaceIndexEntry entry)
        {
            facadePath = null;
            entry = null;
            if (string.IsNullOrEmpty(moduleSpec))
            {
                return false;
            }
            string root = FindProjectRoot(baseDir);
            if (root != null && TryResolveInIndex(GetProjectIndexPath(root), moduleSpec, out facadePath, out entry))
            {
                return true;
            }
            string active;
            try
            {
                active = GetActiveIndexPath(GetSpaceHome());
            }
            catch (ArgumentException)
            {
                return false;
            }
            return TryResolveInIndex(active, moduleSpec, out facadePath, out entry);
        }

        /// <summary>Finds an installed Space (project index first, then active.json) by id or alias.</summary>
        public static bool TryFindInstalledSpace(string idOrAlias, string workingDirectory, out SpaceIndexEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(idOrAlias))
            {
                return false;
            }
            string root = FindProjectRoot(workingDirectory);
            if (root != null && TryFindInIndex(GetProjectIndexPath(root), idOrAlias, out entry))
            {
                return true;
            }
            string active;
            try
            {
                active = GetActiveIndexPath(GetSpaceHome());
            }
            catch (ArgumentException)
            {
                return false;
            }
            return TryFindInIndex(active, idOrAlias, out entry);
        }

        private static bool TryResolveInIndex(string indexPath, string moduleSpec, out string facadePath, out SpaceIndexEntry entry)
        {
            facadePath = null;
            entry = null;
            SpaceProjectIndex idx = TryLoadIndexQuietly(indexPath);
            return idx != null && idx.TryResolveModule(moduleSpec, out facadePath, out entry);
        }

        private static bool TryFindInIndex(string indexPath, string idOrAlias, out SpaceIndexEntry entry)
        {
            entry = null;
            SpaceProjectIndex idx = TryLoadIndexQuietly(indexPath);
            return idx != null && idx.TryFindSpace(idOrAlias, out entry);
        }

        private static SpaceProjectIndex TryLoadIndexQuietly(string indexPath)
        {
            if (string.IsNullOrEmpty(indexPath) || !File.Exists(indexPath))
            {
                return null;
            }
            try
            {
                return SpaceProjectIndex.Load(indexPath);
            }
            catch (SpaceManifestException)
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

    public sealed class SpaceCatalogEntry
    {
        public readonly string Id;
        public readonly string PreferredAlias;
        public readonly string[] Aliases;

        /// <summary>Era module names the Space facade is expected to export (e.g. "MatPlot").</summary>
        public readonly string[] Exports;

        public readonly string Category;
        public readonly string Description;
        public readonly bool Experimental;

        /// <summary>True when shipped with the Era repository as a reference Space (spaces/&lt;id&gt;).</summary>
        public readonly bool Builtin;

        public readonly string DefaultAdapterKind;

        public SpaceCatalogEntry(string id, string preferredAlias, string[] aliases, string[] exports, string category, string description, bool experimental, bool builtin, string defaultAdapterKind)
        {
            Id = id;
            PreferredAlias = preferredAlias;
            Aliases = aliases ?? new string[0];
            Exports = exports ?? new string[0];
            Category = category;
            Description = description;
            Experimental = experimental;
            Builtin = builtin;
            DefaultAdapterKind = defaultAdapterKind;
        }
    }

    public sealed class SpaceBundle
    {
        public readonly string Name;
        public readonly string Description;
        public readonly string[] SpaceIds;

        public SpaceBundle(string name, string description, string[] spaceIds)
        {
            Name = name;
            Description = description;
            SpaceIds = spaceIds ?? new string[0];
        }
    }

    public static class SpaceCatalog
    {
        private static readonly SpaceCatalogEntry[] EntryList = BuildEntries();
        private static readonly SpaceBundle[] BundleList = BuildBundles();

        private static SpaceCatalogEntry[] BuildEntries()
        {
            const string Local = SpaceAdapterSpec.KindLocalRuntime;
            const string Service = SpaceAdapterSpec.KindService;
            return new SpaceCatalogEntry[]
            {
                new SpaceCatalogEntry("space.echo", "echo", new string[] { "echo" }, new string[] { "EchoSpace", "era.space.echo" },
                    "reference", "Deterministic reference Space (echo, vector math, stats) used to verify the Space bridge.", false, true, SpaceAdapterSpec.KindInprocReference),
                new SpaceCatalogEntry("num.numpy", "numpy", new string[] { "numpy", "np" }, new string[] { "NumPy" },
                    "numeric", "N-dimensional arrays and vectorized numerics.", true, false, Local),
                new SpaceCatalogEntry("num.scipy", "scipy", new string[] { "scipy" }, new string[] { "SciPy" },
                    "numeric", "Scientific computing: optimization, integration, signal, statistics.", true, false, Local),
                new SpaceCatalogEntry("data.pandas", "pandas", new string[] { "pandas", "pd" }, new string[] { "Pandas", "DataFrame" },
                    "data", "Tabular data frames, IO and group-by analytics.", true, false, Local),
                new SpaceCatalogEntry("data.polars", "polars", new string[] { "polars", "pl" }, new string[] { "Polars" },
                    "data", "Fast columnar data frames.", true, false, Local),
                new SpaceCatalogEntry("viz.matplotlib", "matplotlib", new string[] { "matplotlib", "matplot", "mpl", "plt" }, new string[] { "MatPlot", "Matplotlib" },
                    "visualization", "2D plotting and charts.", true, false, Local),
                new SpaceCatalogEntry("viz.seaborn", "seaborn", new string[] { "seaborn", "sns" }, new string[] { "Seaborn" },
                    "visualization", "Statistical data visualization.", true, false, Local),
                new SpaceCatalogEntry("viz.plotly", "plotly", new string[] { "plotly" }, new string[] { "Plotly" },
                    "visualization", "Interactive charts.", true, false, Local),
                new SpaceCatalogEntry("ml.sklearn", "sklearn", new string[] { "sklearn", "scikit", "scikit-learn" }, new string[] { "SkLearn", "ScikitLearn" },
                    "ml", "Classical machine learning: models, pipelines, metrics.", true, false, Local),
                new SpaceCatalogEntry("ml.lightgbm", "lightgbm", new string[] { "lightgbm", "lgbm" }, new string[] { "LightGBM" },
                    "ml", "Gradient boosting with LightGBM.", true, false, Local),
                new SpaceCatalogEntry("ml.xgboost", "xgboost", new string[] { "xgboost", "xgb" }, new string[] { "XGBoost" },
                    "ml", "Gradient boosting with XGBoost.", true, false, Local),
                new SpaceCatalogEntry("dl.torch", "torch", new string[] { "torch", "pytorch" }, new string[] { "Torch", "PyTorch" },
                    "deep-learning", "Tensors and neural networks with PyTorch.", true, false, Local),
                new SpaceCatalogEntry("dl.tensorflow", "tensorflow", new string[] { "tensorflow", "tf" }, new string[] { "TensorFlow" },
                    "deep-learning", "Tensors and neural networks with TensorFlow.", true, false, Local),
                new SpaceCatalogEntry("dl.jax", "jax", new string[] { "jax" }, new string[] { "Jax" },
                    "deep-learning", "Composable transformations of numerical programs.", true, false, Local),
                new SpaceCatalogEntry("genai.transformers", "transformers", new string[] { "transformers", "hf" }, new string[] { "Transformers" },
                    "genai", "Pretrained transformer models.", true, false, Local),
                new SpaceCatalogEntry("genai.tokenizers", "tokenizers", new string[] { "tokenizers" }, new string[] { "Tokenizers" },
                    "genai", "Fast text tokenization.", true, false, Local),
                new SpaceCatalogEntry("genai.langchain", "langchain", new string[] { "langchain" }, new string[] { "LangChain" },
                    "genai", "LLM application orchestration.", true, false, Local),
                new SpaceCatalogEntry("genai.openai", "openai", new string[] { "openai" }, new string[] { "OpenAI" },
                    "genai", "Hosted LLM API client (service adapter).", true, false, Service),
                new SpaceCatalogEntry("cv.opencv", "opencv", new string[] { "opencv", "cv2" }, new string[] { "OpenCV" },
                    "vision", "Computer vision and image processing.", true, false, Local)
            };
        }

        private static SpaceBundle[] BuildBundles()
        {
            return new SpaceBundle[]
            {
                new SpaceBundle("DataScience", "NumPy, SciPy, pandas, Matplotlib and scikit-learn.",
                    new string[] { "num.numpy", "num.scipy", "data.pandas", "viz.matplotlib", "ml.sklearn" }),
                new SpaceBundle("DeepLearning", "NumPy, PyTorch, TensorFlow and Matplotlib.",
                    new string[] { "num.numpy", "dl.torch", "dl.tensorflow", "viz.matplotlib" }),
                new SpaceBundle("GenAI", "Transformers, tokenizers, LangChain, OpenAI client and PyTorch.",
                    new string[] { "genai.transformers", "genai.tokenizers", "genai.langchain", "genai.openai", "dl.torch" })
            };
        }

        public static IList<SpaceCatalogEntry> Entries
        {
            get { return Array.AsReadOnly(EntryList); }
        }

        public static IList<SpaceBundle> Bundles
        {
            get { return Array.AsReadOnly(BundleList); }
        }

        /// <summary>Lowercase segments of [a-z0-9_-] separated by '.', 1..128 chars.</summary>
        public static bool IsValidSpaceId(string id)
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

        /// <summary>Resolves a canonical id, alias, export module name or "era.space.&lt;id|alias&gt;" (case-insensitive).</summary>
        public static bool TryResolve(string nameOrAlias, out SpaceCatalogEntry entry)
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
                    SpaceCatalogEntry e = EntryList[i];
                    if (string.Equals(e.Id, n, StringComparison.OrdinalIgnoreCase) ||
                        ContainsIgnoreCase(e.Aliases, n) ||
                        ContainsIgnoreCase(e.Exports, n))
                    {
                        entry = e;
                        return true;
                    }
                }
                if (pass == 0 && n.StartsWith(SpaceProjectIndex.ModulePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    n = n.Substring(SpaceProjectIndex.ModulePrefix.Length);
                }
                else
                {
                    break;
                }
            }
            return false;
        }

        public static SpaceCatalogEntry Find(string nameOrAlias)
        {
            SpaceCatalogEntry e;
            return TryResolve(nameOrAlias, out e) ? e : null;
        }

        /// <summary>Bundle lookup ignoring case, '-', '_' and spaces ("DataScience", "data-science").</summary>
        public static bool TryGetBundle(string name, out SpaceBundle bundle)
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
            SpaceCatalogEntry e;
            SpaceBundle b;
            return TryResolve(name, out e) || TryGetBundle(name, out b);
        }

        /// <summary>Preferred user-facing alias ("echo" for space.echo); falls back to the input.</summary>
        public static string GetPreferredAlias(string nameOrAlias)
        {
            SpaceCatalogEntry e;
            if (TryResolve(nameOrAlias, out e))
            {
                return string.IsNullOrEmpty(e.PreferredAlias) ? e.Id : e.PreferredAlias;
            }
            return nameOrAlias;
        }

        /// <summary>"era load &lt;alias&gt; to Space".</summary>
        public static string GetLoadHint(string nameOrAlias)
        {
            return "era load " + GetPreferredAlias(nameOrAlias) + " to Space";
        }

        /// <summary>Compiler diagnostic for a recognized-but-not-loaded Space import, or null when unrecognized.</summary>
        public static string FormatMissingSpaceMessage(string moduleSpec)
        {
            SpaceCatalogEntry e;
            if (!TryResolve(moduleSpec, out e))
            {
                return null;
            }
            return "Cannot find Space '" + moduleSpec + "' (canonical: '" + e.Id + "'). Load it first with: " + GetLoadHint(moduleSpec);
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

        /// <summary>Closest catalog names (aliases, ids, exports, bundles) by case-insensitive Levenshtein distance.</summary>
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
                names.AddRange(EntryList[i].Exports);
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

        /// <summary>"Unknown Space 'numpi'. Did you mean 'numpy'?" (+ search hint).</summary>
        public static string FormatUnknownSpaceMessage(string input)
        {
            var sb = new StringBuilder();
            sb.Append("Unknown Space '").Append(input).Append("'.");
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
            sb.Append(" Run 'era space search <term>' to browse available Spaces.");
            return sb.ToString();
        }

        /// <summary>Catalog entries whose id, alias, export, category or description contains the query (empty query = all).</summary>
        public static List<SpaceCatalogEntry> Search(string query)
        {
            var result = new List<SpaceCatalogEntry>();
            string q = (query ?? string.Empty).Trim();
            for (int i = 0; i < EntryList.Length; i++)
            {
                SpaceCatalogEntry e = EntryList[i];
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
                    SpaceCatalogEntry e;
                    if (TryResolve(suggestions[s], out e) && !result.Contains(e))
                    {
                        result.Add(e);
                    }
                }
            }
            return result;
        }

        private static bool MatchesQuery(SpaceCatalogEntry e, string q)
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
            for (int i = 0; i < e.Exports.Length; i++)
            {
                if (IndexOfIgnoreCase(e.Exports[i], q))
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
