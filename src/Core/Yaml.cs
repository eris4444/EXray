using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EXray.Core
{
    /// <summary>The YAML subset used by Clash profiles: block and flow maps/lists, quoted and plain scalars, comments, anchors, aliases.</summary>
    public sealed class Yaml
    {
        sealed class Line { public int Indent; public string Text; }
        readonly List<Line> lines = new List<Line>();
        readonly Dictionary<string, object> anchors = new Dictionary<string, object>();
        int n;

        public static JObj Parse(string text)
        {
            var y = new Yaml();
            foreach (string raw in text.Replace("\r", "").Replace("\t", "  ").Split('\n'))
            {
                string t = StripComment(raw);
                if (t.Trim().Length == 0) continue;
                string tr = t.TrimStart(' ');
                if (tr == "---" || tr == "..." || tr.StartsWith("%")) continue;
                y.lines.Add(new Line { Indent = t.Length - tr.Length, Text = tr.TrimEnd() });
            }
            if (y.lines.Count == 0) return new JObj();
            return y.Block(y.lines[0].Indent, 0) as JObj ?? new JObj();
        }

        static string StripComment(string s)
        {
            char q = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (q != '\0') { if (c == '\\' && q == '"') i++; else if (c == q) { if (q == '\'' && i + 1 < s.Length && s[i + 1] == q) i++; else q = '\0'; } }
                else if ((c == '"' || c == '\'') && (i == 0 || " [{,:-".IndexOf(s[i - 1]) >= 0)) q = c;
                else if (c == '#' && (i == 0 || s[i - 1] == ' ')) return s.Substring(0, i);
            }
            return s;
        }

        object Block(int indent, int depth)
        {
            if (depth > 60) throw new FormatException("YAML is nested too deeply");
            if (IsItem(lines[n].Text))
            {
                var a = new JArr();
                while (n < lines.Count && lines[n].Indent == indent && IsItem(lines[n].Text))
                {
                    string rest = lines[n].Text.Substring(1), body = rest.TrimStart(' ');
                    if (body == "") { n++; a.Add(n < lines.Count && lines[n].Indent > indent ? Block(lines[n].Indent, depth + 1) : null); continue; }
                    int inner = indent + 1 + (rest.Length - body.Length);
                    if (IsItem(body) || KeyEnd(body) > 0) { lines[n] = new Line { Indent = inner, Text = body }; a.Add(Block(inner, depth + 1)); }
                    else { n++; a.Add(Scalar(Continue(body))); }
                }
                return a;
            }
            var o = new JObj();
            while (n < lines.Count && lines[n].Indent == indent && !IsItem(lines[n].Text))
            {
                string t = lines[n].Text; int c = KeyEnd(t);
                if (c < 0) throw new FormatException("Unexpected YAML line: " + t);
                string key = Convert.ToString(Scalar(t.Substring(0, c)), CultureInfo.InvariantCulture), val = t.Substring(c + 1).Trim();
                n++;
                string anchor = null;
                if (val.StartsWith("&"))
                {
                    int sp = val.IndexOf(' ');
                    anchor = sp < 0 ? val.Substring(1) : val.Substring(1, sp - 1);
                    val = sp < 0 ? "" : val.Substring(sp + 1).Trim();
                }
                object v;
                if (val == "")
                {
                    bool child = n < lines.Count && (lines[n].Indent > indent || (lines[n].Indent == indent && IsItem(lines[n].Text)));
                    v = child ? Block(lines[n].Indent, depth + 1) : null;
                }
                else if (val[0] == '|' || val[0] == '>')
                {
                    var b = new StringBuilder();
                    while (n < lines.Count && lines[n].Indent > indent) b.Append(lines[n++].Text).Append(val[0] == '|' ? '\n' : ' ');
                    v = b.ToString().TrimEnd();
                }
                else v = Scalar(Continue(val));
                if (anchor != null) anchors[anchor] = v;
                if (key == "<<") { JObj m = v as JObj; if (m != null) foreach (var kv in m) if (!o.Has(kv.Key)) o[kv.Key] = kv.Value; }
                else o[key] = v;
            }
            if (n < lines.Count && lines[n].Indent > indent) throw new FormatException("Bad YAML indentation: " + lines[n].Text);
            return o;
        }

        // Flow collections may span several lines.
        string Continue(string v)
        {
            if (v[0] != '{' && v[0] != '[') return v;
            var b = new StringBuilder(v); int d = Depth(v);
            while (d > 0 && n < lines.Count) { string t = lines[n++].Text; b.Append(' ').Append(t); d += Depth(t); }
            return b.ToString();
        }
        static int Depth(string s)
        {
            int d = 0; char q = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (q != '\0') { if (c == '\\' && q == '"') i++; else if (c == q) { if (q == '\'' && i + 1 < s.Length && s[i + 1] == q) i++; else q = '\0'; } }
                else if ((c == '"' || c == '\'') && (i == 0 || " [{,:".IndexOf(s[i - 1]) >= 0)) q = c;
                else if (c == '{' || c == '[') d++;
                else if (c == '}' || c == ']') d--;
            }
            return d;
        }
        static bool IsItem(string t) { return t == "-" || t.StartsWith("- "); }
        static int KeyEnd(string t)
        {
            if (t[0] == '{' || t[0] == '[') return -1;
            int i = 0;
            if (t[0] == '"' || t[0] == '\'') { i = t.IndexOf(t[0], 1); if (i < 0) return -1; i++; return i < t.Length && t[i] == ':' ? i : -1; }
            for (; i < t.Length; i++) if (t[i] == ':' && (i + 1 == t.Length || t[i + 1] == ' ')) return i;
            return -1;
        }

        object Scalar(string t)
        {
            t = t.Trim(); if (t == "") return "";
            if (t[0] == '*') { object v; return anchors.TryGetValue(t.Substring(1), out v) ? v : null; }
            int i = 0;
            if (t[0] == '{' || t[0] == '[') return Flow(t, ref i, 0);
            if (t[0] == '"' || t[0] == '\'') return Quoted(t, ref i);
            return Plain(t);
        }
        static object Plain(string t)
        {
            switch (t)
            {
                case "true": case "True": case "yes": return true;
                case "false": case "False": case "no": return false;
                case "null": case "~": return null;
            }
            long l;
            // numbers with a leading zero or '+' stay text: they are short IDs or passwords
            if (t.Length < 16 && t[0] != '+' && !(t.Length > 1 && t[0] == '0') && long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return l;
            return t;
        }
        static string Quoted(string s, ref int i)
        {
            char q = s[i++]; var b = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("Unclosed YAML string");
                char c = s[i++];
                if (c == q)
                {
                    if (q == '\'' && i < s.Length && s[i] == '\'') { b.Append('\''); i++; continue; }
                    return b.ToString();
                }
                if (c == '\\' && q == '"' && i < s.Length)
                {
                    c = s[i++]; int len = c == 'x' ? 2 : c == 'u' ? 4 : c == 'U' ? 8 : 0;
                    if (len == 0) { b.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c); continue; }
                    int code;
                    if (i + len > s.Length || !int.TryParse(s.Substring(i, len), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code) || code < 0 || code > 0x10ffff) throw new FormatException("Bad YAML escape");
                    if (code >= 0xd800 && code < 0xe000) b.Append((char)code); else b.Append(char.ConvertFromUtf32(code));
                    i += len; continue;
                }
                b.Append(c);
            }
        }
        object Flow(string s, ref int i, int depth)
        {
            if (depth > 60) throw new FormatException("YAML is nested too deeply");
            Sp(s, ref i); if (i >= s.Length) throw new FormatException("Unclosed YAML value");
            if (s[i] == '{')
            {
                var o = new JObj(); i++;
                while (true)
                {
                    Sp(s, ref i); if (i >= s.Length) throw new FormatException("Unclosed YAML map");
                    if (s[i] == '}') { i++; return o; }
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') throw new FormatException("Unexpected ']' in YAML map");
                    string k = s[i] == '"' || s[i] == '\'' ? Quoted(s, ref i) : Until(s, ref i, true);
                    Sp(s, ref i);
                    if (i < s.Length && s[i] == ':')
                    {
                        i++; Sp(s, ref i);
                        o[k] = i < s.Length && (s[i] == ',' || s[i] == '}') ? null : Flow(s, ref i, depth + 1);
                    }
                    else o[k] = null;
                }
            }
            if (s[i] == '[')
            {
                var a = new JArr(); i++;
                while (true)
                {
                    Sp(s, ref i); if (i >= s.Length) throw new FormatException("Unclosed YAML list");
                    if (s[i] == ']') { i++; return a; }
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') throw new FormatException("Unexpected '}' in YAML list");
                    a.Add(Flow(s, ref i, depth + 1));
                }
            }
            if (s[i] == '"' || s[i] == '\'') return Quoted(s, ref i);
            string p = Until(s, ref i, false);
            return p == "" ? "" : p[0] == '*' ? Scalar(p) : Plain(p);
        }
        static void Sp(string s, ref int i) { while (i < s.Length && s[i] == ' ') i++; }
        static string Until(string s, ref int i, bool key)
        {
            int st = i;
            while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']' && !(key && s[i] == ':' && (i + 1 == s.Length || s[i + 1] == ' ' || s[i + 1] == '"'))) i++;
            return s.Substring(st, i - st).Trim();
        }
    }
}
