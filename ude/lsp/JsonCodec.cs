using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Era.Ude.Lsp
{
    // Minimal dependency-free JSON parser and writer for LSP JSON-RPC 2.0 messages.
    public static class JsonCodec
    {
        public static object Parse(string json)
        {
            if (json == null)
            {
                throw new FormatException("JSON input is null.");
            }
            var parser = new JsonParser(json);
            object val = parser.ReadValue();
            parser.SkipWhitespace();
            if (!parser.IsAtEnd)
            {
                throw new FormatException("Unexpected trailing JSON characters.");
            }
            return val;
        }

        public static string Stringify(object value)
        {
            var sb = new StringBuilder();
            WriteValue(value, sb);
            return sb.ToString();
        }

        private static void WriteValue(object value, StringBuilder sb)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }

            var s = value as string;
            if (s != null)
            {
                WriteString(s, sb);
                return;
            }

            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }

            if (value is int || value is long || value is short || value is byte || value is uint || value is ulong)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }

            if (value is double || value is float || value is decimal)
            {
                double d = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d))
                {
                    sb.Append("null");
                }
                else
                {
                    sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                }
                return;
            }

            var dict = value as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry entry in dict)
                {
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    WriteString(Convert.ToString(entry.Key, CultureInfo.InvariantCulture), sb);
                    sb.Append(':');
                    WriteValue(entry.Value, sb);
                }
                sb.Append('}');
                return;
            }

            var list = value as IEnumerable;
            if (list != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    WriteValue(item, sb);
                }
                sb.Append(']');
                return;
            }

            WriteString(value.ToString(), sb);
        }

        private static void WriteString(string text, StringBuilder sb)
        {
            sb.Append('"');
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32)
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)ch);
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class JsonParser
        {
            private readonly string _text;
            private int _pos;

            public JsonParser(string text)
            {
                _text = text;
                _pos = 0;
            }

            public bool IsAtEnd
            {
                get { return _pos >= _text.Length; }
            }

            public void SkipWhitespace()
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

            public object ReadValue()
            {
                SkipWhitespace();
                if (IsAtEnd)
                {
                    throw new FormatException("Unexpected end of JSON.");
                }

                char c = _text[_pos];
                if (c == '{') return ReadObject();
                if (c == '[') return ReadArray();
                if (c == '"') return ReadString();
                if (c == 't') { ExpectLiteral("true"); return true; }
                if (c == 'f') { ExpectLiteral("false"); return false; }
                if (c == 'n') { ExpectLiteral("null"); return null; }
                if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();

                throw new FormatException("Unexpected JSON character '" + c + "'.");
            }

            private Dictionary<string, object> ReadObject()
            {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                _pos++; // '{'
                SkipWhitespace();
                if (!IsAtEnd && _text[_pos] == '}')
                {
                    _pos++;
                    return map;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (IsAtEnd || _text[_pos] != '"')
                    {
                        throw new FormatException("Expected object key string.");
                    }
                    string key = ReadString();
                    SkipWhitespace();
                    if (IsAtEnd || _text[_pos] != ':')
                    {
                        throw new FormatException("Expected ':' after object key.");
                    }
                    _pos++;
                    map[key] = ReadValue();
                    SkipWhitespace();
                    if (IsAtEnd)
                    {
                        throw new FormatException("Unterminated JSON object.");
                    }
                    if (_text[_pos] == '}')
                    {
                        _pos++;
                        return map;
                    }
                    if (_text[_pos] != ',')
                    {
                        throw new FormatException("Expected ',' or '}' in JSON object.");
                    }
                    _pos++;
                }
            }

            private List<object> ReadArray()
            {
                var list = new List<object>();
                _pos++; // '['
                SkipWhitespace();
                if (!IsAtEnd && _text[_pos] == ']')
                {
                    _pos++;
                    return list;
                }

                while (true)
                {
                    list.Add(ReadValue());
                    SkipWhitespace();
                    if (IsAtEnd)
                    {
                        throw new FormatException("Unterminated JSON array.");
                    }
                    if (_text[_pos] == ']')
                    {
                        _pos++;
                        return list;
                    }
                    if (_text[_pos] != ',')
                    {
                        throw new FormatException("Expected ',' or ']' in JSON array.");
                    }
                    _pos++;
                }
            }

            private string ReadString()
            {
                _pos++; // '"'
                var sb = new StringBuilder();
                while (_pos < _text.Length)
                {
                    char c = _text[_pos++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }
                    if (c == '\\')
                    {
                        if (_pos >= _text.Length)
                        {
                            throw new FormatException("Unterminated escape in JSON string.");
                        }
                        char esc = _text[_pos++];
                        switch (esc)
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
                                if (_pos + 4 > _text.Length)
                                {
                                    throw new FormatException("Invalid unicode escape in JSON string.");
                                }
                                string hex = _text.Substring(_pos, 4);
                                _pos += 4;
                                sb.Append((char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                                break;
                            default:
                                throw new FormatException("Unknown JSON escape '\\" + esc + "'.");
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated JSON string.");
            }

            private double ReadNumber()
            {
                int start = _pos;
                if (_text[_pos] == '-') _pos++;
                while (_pos < _text.Length && char.IsDigit(_text[_pos])) _pos++;
                if (_pos < _text.Length && _text[_pos] == '.')
                {
                    _pos++;
                    while (_pos < _text.Length && char.IsDigit(_text[_pos])) _pos++;
                }
                if (_pos < _text.Length && (_text[_pos] == 'e' || _text[_pos] == 'E'))
                {
                    _pos++;
                    if (_pos < _text.Length && (_text[_pos] == '+' || _text[_pos] == '-')) _pos++;
                    while (_pos < _text.Length && char.IsDigit(_text[_pos])) _pos++;
                }

                string slice = _text.Substring(start, _pos - start);
                return double.Parse(slice, NumberStyles.Float, CultureInfo.InvariantCulture);
            }

            private void ExpectLiteral(string lit)
            {
                if (_pos + lit.Length > _text.Length || !string.Equals(_text.Substring(_pos, lit.Length), lit, StringComparison.Ordinal))
                {
                    throw new FormatException("Invalid JSON literal; expected " + lit);
                }
                _pos += lit.Length;
            }
        }
    }
}
