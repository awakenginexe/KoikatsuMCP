using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KoikatuMakerMCP.Core
{
    /// <summary>
    /// Minimal dependency-free JSON reader/writer, safe on the .NET 3.5 / Mono 2.0 runtime of Koikatsu.
    /// Parsed objects are Dictionary&lt;string,object&gt;, arrays List&lt;object&gt;, integers long, other numbers double.
    /// Kept free of Unity types so it can be unit-tested on a modern runtime.
    /// </summary>
    public static class Json
    {
        private const int MaxDepth = 64;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            return new Parser(text).ParseDocument();
        }

        public static string Serialize(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value, 0);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object v, int depth)
        {
            if (depth > MaxDepth) throw new ArgumentException("JSON value nested too deeply");
            if (v == null) { sb.Append("null"); return; }

            var s = v as string;
            if (s != null) { WriteString(sb, s); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is int || v is long || v is short || v is byte || v is sbyte || v is uint || v is ushort || v is ulong)
            {
                sb.Append(Convert.ToString(v, Inv));
                return;
            }
            if (v is float)
            {
                float f = (float)v;
                if (float.IsNaN(f) || float.IsInfinity(f)) sb.Append("null");
                else sb.Append(f.ToString("R", Inv));
                return;
            }
            if (v is double)
            {
                double d = (double)v;
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
                else sb.Append(d.ToString("R", Inv));
                return;
            }
            if (v is decimal) { sb.Append(((decimal)v).ToString(Inv)); return; }
            if (v is Enum) { WriteString(sb, v.ToString()); return; }

            var dict = v as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, Convert.ToString(e.Key, Inv));
                    sb.Append(':');
                    Write(sb, e.Value, depth + 1);
                }
                sb.Append('}');
                return;
            }

            var seq = v as IEnumerable;
            if (seq != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in seq)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, item, depth + 1);
                }
                sb.Append(']');
                return;
            }

            WriteString(sb, v.ToString());
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < ' ' || (int)c == 0x2028 || (int)c == 0x2029)
                            sb.Append("\\u").Append(((int)c).ToString("x4", Inv));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class Parser
        {
            private readonly string s;
            private int i;

            public Parser(string text) { s = text; }

            public object ParseDocument()
            {
                SkipWs();
                object v = ParseValue(0);
                SkipWs();
                if (i != s.Length) throw Error("unexpected trailing characters");
                return v;
            }

            private FormatException Error(string msg)
            {
                return new FormatException("JSON: " + msg + " at position " + i);
            }

            private void SkipWs()
            {
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r') i++;
                    else break;
                }
            }

            private object ParseValue(int depth)
            {
                if (depth > MaxDepth) throw Error("nesting too deep");
                if (i >= s.Length) throw Error("unexpected end of input");
                switch (s[i])
                {
                    case '{': return ParseObject(depth);
                    case '[': return ParseArray(depth);
                    case '"': return ParseString();
                    case 't': Literal("true"); return true;
                    case 'f': Literal("false"); return false;
                    case 'n': Literal("null"); return null;
                    default: return ParseNumber();
                }
            }

            private void Literal(string word)
            {
                if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) throw Error("invalid literal");
                i += word.Length;
            }

            private object ParseObject(int depth)
            {
                var result = new Dictionary<string, object>();
                i++; // {
                SkipWs();
                if (i < s.Length && s[i] == '}') { i++; return result; }
                while (true)
                {
                    SkipWs();
                    if (i >= s.Length || s[i] != '"') throw Error("expected string key");
                    string key = ParseString();
                    SkipWs();
                    if (i >= s.Length || s[i] != ':') throw Error("expected ':'");
                    i++;
                    SkipWs();
                    result[key] = ParseValue(depth + 1);
                    SkipWs();
                    if (i >= s.Length) throw Error("unterminated object");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return result; }
                    throw Error("expected ',' or '}'");
                }
            }

            private object ParseArray(int depth)
            {
                var result = new List<object>();
                i++; // [
                SkipWs();
                if (i < s.Length && s[i] == ']') { i++; return result; }
                while (true)
                {
                    SkipWs();
                    result.Add(ParseValue(depth + 1));
                    SkipWs();
                    if (i >= s.Length) throw Error("unterminated array");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return result; }
                    throw Error("expected ',' or ']'");
                }
            }

            private string ParseString()
            {
                i++; // opening quote
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= s.Length) throw Error("unterminated string");
                    char c = s[i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (i >= s.Length) throw Error("bad escape");
                    char e = s[i++];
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
                            if (i + 4 > s.Length) throw Error("bad \\u escape");
                            int code;
                            if (!int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, Inv, out code)) throw Error("bad \\u escape");
                            sb.Append((char)code);
                            i += 4;
                            break;
                        default: throw Error("bad escape");
                    }
                }
            }

            private object ParseNumber()
            {
                int start = i;
                bool isFloat = false;
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == '-' || c == '+' || (c >= '0' && c <= '9')) i++;
                    else if (c == '.' || c == 'e' || c == 'E') { isFloat = true; i++; }
                    else break;
                }
                if (i == start) throw Error("unexpected character '" + s[i] + "'");
                string tok = s.Substring(start, i - start);
                if (!isFloat)
                {
                    long l;
                    if (long.TryParse(tok, NumberStyles.AllowLeadingSign, Inv, out l)) return l;
                }
                double d;
                if (!double.TryParse(tok, NumberStyles.Float, Inv, out d)) throw Error("invalid number '" + tok + "'");
                return d;
            }
        }
    }
}
