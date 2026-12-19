using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace EXray.Core
{
    /// <summary>Insertion-ordered JSON object. Keeps configs readable and diffs stable.</summary>
    public sealed class JObj : IEnumerable<KeyValuePair<string, object>>
    {
        readonly List<string> keys = new List<string>();
        readonly Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.Ordinal);

        public object this[string key]
        {
            get { object v; return map.TryGetValue(key, out v) ? v : null; }
            set { if (!map.ContainsKey(key)) keys.Add(key); map[key] = value; }
        }
        // Collection-initializer support: new JObj { { "a", 1 } }
        public void Add(string key, object value) { this[key] = value; }
        public bool Has(string key) { return map.ContainsKey(key); }
        public bool Remove(string key) { if (!map.Remove(key)) return false; keys.Remove(key); return true; }
        public int Count { get { return keys.Count; } }
        public IList<string> Keys { get { return keys; } }

        public string Str(string key, string def = "")
        {
            object v = this[key];
            if (v == null) return def;
            if (v is string) return (string)v;
            if (v is bool) return (bool)v ? "true" : "false";
            if (v is JObj || v is JArr) return Json.Write(v);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }
        public long Long(string key, long def = 0)
        {
            object v = this[key];
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is double) { double d = (double)v; return d >= long.MinValue && d <= long.MaxValue ? (long)d : def; }
            long r;
            return v is string && long.TryParse(((string)v).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : def;
        }
        public int Int(string key, int def = 0)
        {
            long l = Long(key, def);
            return l > int.MaxValue || l < int.MinValue ? def : (int)l;
        }
        public bool Bool(string key, bool def = false)
        {
            object v = this[key];
            if (v is bool) return (bool)v;
            if (v is long) return (long)v != 0;
            if (v is int) return (int)v != 0;
            if (v is string) { string s = ((string)v).Trim().ToLowerInvariant(); if (s == "1" || s == "true") return true; if (s == "0" || s == "false" || s == "") return false; }
            return def;
        }
        public JObj Obj(string key) { return this[key] as JObj; }
        public JArr Arr(string key) { return this[key] as JArr; }

        public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
        {
            foreach (string k in keys) yield return new KeyValuePair<string, object>(k, map[k]);
        }
        IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
    }

    public sealed class JArr : List<object>
    {
        public JArr() { }
        public JArr(IEnumerable items) { foreach (object o in items) Add(o); }
        public static JArr Of(params object[] items) { return new JArr(items); }
        public IEnumerable<JObj> Objects() { foreach (object o in this) { JObj j = o as JObj; if (j != null) yield return j; } }
        public List<string> Strings()
        {
            var r = new List<string>();
            foreach (object o in this) if (o != null && !(o is JObj) && !(o is JArr)) r.Add(Convert.ToString(o, CultureInfo.InvariantCulture));
            return r;
        }
    }

    public sealed class JsonException : Exception { public JsonException(string m) : base(m) { } }

    public static class Json
    {
        // ---------- reading (tolerates comments and trailing commas, which hand-written Xray configs use) ----------
        public static object Parse(string text)
        {
            if (text == null) throw new JsonException("Empty JSON");
            var p = new Parser(text);
            object v = p.Value(0);
            p.Skip();
            if (!p.End) throw new JsonException("Unexpected text after JSON at position " + p.Pos);
            return v;
        }
        public static JObj ParseObj(string text)
        {
            var o = Parse(text) as JObj;
            if (o == null) throw new JsonException("A JSON object was expected");
            return o;
        }
        public static bool TryParse(string text, out object value)
        {
            try { value = Parse(text); return true; } catch (JsonException) { value = null; return false; }
        }
        public static JObj Clone(JObj o) { return ParseObj(Write(o)); }

        sealed class Parser
        {
            readonly string s; int i;
            public Parser(string text) { s = text; if (s.Length > 0 && s[0] == '\uFEFF') i = 1; }
            public int Pos { get { return i; } }
            public bool End { get { return i >= s.Length; } }

            public void Skip()
            {
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') i++;
                    else if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; }
                    else if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
                    {
                        int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        if (e < 0) throw new JsonException("Unclosed comment");
                        i = e + 2;
                    }
                    else break;
                }
            }

            public object Value(int depth)
            {
                if (depth > 200) throw new JsonException("JSON is nested too deeply");
                Skip();
                if (End) throw new JsonException("Unexpected end of JSON");
                char c = s[i];
                if (c == '{') return Object(depth);
                if (c == '[') return Array(depth);
                if (c == '"') return String();
                if (c == '-' || (c >= '0' && c <= '9')) return Number();
                if (Word("true")) return true;
                if (Word("false")) return false;
                if (Word("null")) return null;
                throw new JsonException("Unexpected character '" + c + "' at position " + i);
            }
            bool Word(string w)
            {
                if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) return false;
                i += w.Length; return true;
            }
            JObj Object(int depth)
            {
                var o = new JObj(); i++;
                while (true)
                {
                    Skip();
                    if (End) throw new JsonException("Unclosed object");
                    if (s[i] == '}') { i++; return o; }
                    if (s[i] != '"') throw new JsonException("A property name was expected at position " + i);
                    string k = String(); Skip();
                    if (End || s[i] != ':') throw new JsonException("':' was expected at position " + i);
                    i++;
                    o[k] = Value(depth + 1); Skip();
                    if (End) throw new JsonException("Unclosed object");
                    if (s[i] == ',') i++;
                    else if (s[i] != '}') throw new JsonException("',' or '}' was expected at position " + i);
                }
            }
            JArr Array(int depth)
            {
                var a = new JArr(); i++;
                while (true)
                {
                    Skip();
                    if (End) throw new JsonException("Unclosed array");
                    if (s[i] == ']') { i++; return a; }
                    a.Add(Value(depth + 1)); Skip();
                    if (End) throw new JsonException("Unclosed array");
                    if (s[i] == ',') i++;
                    else if (s[i] != ']') throw new JsonException("',' or ']' was expected at position " + i);
                }
            }
            string String()
            {
                var b = new StringBuilder(); i++;
                while (true)
                {
                    if (End) throw new JsonException("Unclosed string");
                    char c = s[i++];
                    if (c == '"') return b.ToString();
                    if (c != '\\') { b.Append(c); continue; }
                    if (End) throw new JsonException("Unclosed string");
                    c = s[i++];
                    switch (c)
                    {
                        case 'n': b.Append('\n'); break;
                        case 't': b.Append('\t'); break;
                        case 'r': b.Append('\r'); break;
                        case 'b': b.Append('\b'); break;
                        case 'f': b.Append('\f'); break;
                        case 'u':
                            int code;
                            if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                                throw new JsonException("Bad \\u escape at position " + i);
                            b.Append((char)code); i += 4; break;
                        case '"': case '\\': case '/': b.Append(c); break;
                        default: throw new JsonException("Bad escape at position " + i);
                    }
                }
            }
            object Number()
            {
                int st = i; bool frac = false;
                if (s[i] == '-') i++;
                while (i < s.Length && ((s[i] >= '0' && s[i] <= '9') || s[i] == '.' || s[i] == 'e' || s[i] == 'E' || s[i] == '+' || s[i] == '-'))
                { if (s[i] == '.' || s[i] == 'e' || s[i] == 'E') frac = true; i++; }
                string t = s.Substring(st, i - st); long l; double d;
                if (!frac && long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return l;
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
                throw new JsonException("Bad number at position " + st);
            }
        }

        // ---------- writing ----------
        public static string Write(object v, bool pretty = false)
        {
            var b = new StringBuilder(); W(b, v, pretty, 0); return b.ToString();
        }
        static void NL(StringBuilder b, int d) { b.Append('\n').Append(' ', d * 2); }
        static void W(StringBuilder b, object v, bool p, int d)
        {
            if (v == null) { b.Append("null"); return; }
            if (v is string) { S(b, (string)v); return; }
            if (v is bool) { b.Append((bool)v ? "true" : "false"); return; }
            if (v is double || v is float)
            {
                double x = Convert.ToDouble(v);
                b.Append(double.IsNaN(x) || double.IsInfinity(x) ? "0" : x.ToString("R", CultureInfo.InvariantCulture)); return;
            }
            if (v is IFormattable && v.GetType().IsPrimitive) { b.Append(((IFormattable)v).ToString(null, CultureInfo.InvariantCulture)); return; }
            var o = v as JObj;
            if (o != null)
            {
                if (o.Count == 0) { b.Append("{}"); return; }
                b.Append('{'); bool first = true;
                foreach (var kv in o)
                {
                    if (!first) b.Append(','); first = false;
                    if (p) NL(b, d + 1);
                    S(b, kv.Key); b.Append(p ? ": " : ":"); W(b, kv.Value, p, d + 1);
                }
                if (p) NL(b, d); b.Append('}'); return;
            }
            var list = v as IEnumerable;
            if (list != null)
            {
                b.Append('['); bool first = true;
                foreach (object x in list)
                {
                    if (!first) b.Append(','); first = false;
                    if (p) NL(b, d + 1);
                    W(b, x, p, d + 1);
                }
                if (p && !first) NL(b, d); b.Append(']'); return;
            }
            W(b, ToObj(v), p, d);
        }
        static void S(StringBuilder b, string s)
        {
            b.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (c < 32 || c == '\u2028' || c == '\u2029') b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c);
                        break;
                }
            }
            b.Append('"');
        }

        // ---------- typed mapping over public fields ----------
        public static JObj ToObj(object x)
        {
            var o = new JObj();
            foreach (FieldInfo f in x.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object v = f.GetValue(x);
                if (v == null || v is string || v is JObj || v is JArr || v.GetType().IsPrimitive) { o[f.Name] = v; continue; }
                var e = v as IEnumerable;
                if (e == null) { o[f.Name] = ToObj(v); continue; }
                var a = new JArr();
                foreach (object it in e) a.Add(it == null || it is string || it.GetType().IsPrimitive ? it : ToObj(it));
                o[f.Name] = a;
            }
            return o;
        }
        public static T To<T>(JObj o) where T : new() { return (T)Fill(new T(), o); }
        /// <summary>Copies matching keys onto an object; missing or mistyped keys keep their defaults.</summary>
        public static object Fill(object x, JObj o)
        {
            if (o == null) return x;
            foreach (FieldInfo f in x.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!o.Has(f.Name)) continue;
                Type t = f.FieldType;
                if (t == typeof(string)) f.SetValue(x, o.Str(f.Name));
                else if (t == typeof(int)) f.SetValue(x, o.Int(f.Name, (int)f.GetValue(x)));
                else if (t == typeof(long)) f.SetValue(x, o.Long(f.Name, (long)f.GetValue(x)));
                else if (t == typeof(bool)) f.SetValue(x, o.Bool(f.Name, (bool)f.GetValue(x)));
                else if (t == typeof(List<string>)) { if (o.Arr(f.Name) != null) f.SetValue(x, o.Arr(f.Name).Strings()); }
                else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
                {
                    if (o.Arr(f.Name) == null) continue;
                    var l = (IList)Activator.CreateInstance(t); Type et = t.GetGenericArguments()[0];
                    foreach (JObj j in o.Arr(f.Name).Objects()) l.Add(Fill(Activator.CreateInstance(et), j));
                    f.SetValue(x, l);
                }
            }
            return x;
        }
    }
}
