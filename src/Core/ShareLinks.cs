using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace EXray.Core
{
    /// <summary>Reads and writes share links for every supported protocol.</summary>
    public static class ShareLinks
    {
        // ---------- helpers ----------
        sealed class Link
        {
            public string Scheme, User, Host, Path, Name; public string Port;
            public Dictionary<string, string> Q = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string G(params string[] names) { foreach (string n in names) { string v; if (Q.TryGetValue(n, out v) && v.Length > 0) return v; } return ""; }
            public bool B(params string[] names) { string v = G(names).ToLowerInvariant(); return v == "1" || v == "true"; }
            public int I(params string[] names)
            {
                string v = new string(G(names).TakeWhile(char.IsDigit).ToArray()); int r;
                return int.TryParse(v, out r) ? r : 0;
            }
            public int PortNum(int def)
            {
                string p = Port; int c = p.IndexOfAny(new[] { ',', '-' }); if (c > 0) p = p.Substring(0, c);
                int r; if (p == "") return def;
                if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out r) || r < 1 || r > 65535) throw new FormatException("Invalid port \"" + Port + "\"");
                return r;
            }
        }

        public static string Dec(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('%') < 0) return s ?? "";
            try { return Uri.UnescapeDataString(s); } catch { return s; }
        }
        static string Enc(string s) { return Uri.EscapeDataString(s ?? ""); }

        public static string B64(string s)
        {
            string r = B64OrNull(s);
            if (r == null) throw new FormatException("Invalid Base64 text");
            return r;
        }
        public static string B64OrNull(string s)
        {
            byte[] d = B64Bytes(s); if (d == null) return null;
            try { return new UTF8Encoding(false, true).GetString(d); } catch { return null; }
        }
        public static byte[] B64Bytes(string s)
        {
            if (s == null) return null;
            var b = new StringBuilder(s.Length + 3);
            foreach (char c in s) { if (c == '-') b.Append('+'); else if (c == '_') b.Append('/'); else if (c == '=' || char.IsWhiteSpace(c)) continue; else b.Append(c); }
            if (b.Length == 0 || b.Length % 4 == 1) return null;
            while (b.Length % 4 != 0) b.Append('=');
            try { return Convert.FromBase64String(b.ToString()); } catch { return null; }
        }
        static string ToB64(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s)); }
        static string ToB64Url(string s) { return ToB64(s).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        static Link Split(string link)
        {
            int p = link.IndexOf("://", StringComparison.Ordinal);
            var u = new Link { Scheme = link.Substring(0, p).ToLowerInvariant(), User = "", Path = "", Port = "", Name = "" };
            string r = link.Substring(p + 3);
            int h = r.IndexOf('#'); if (h >= 0) { u.Name = Dec(r.Substring(h + 1)).Trim(); r = r.Substring(0, h); }
            int q = r.IndexOf('?');
            if (q >= 0)
            {
                foreach (string kv in r.Substring(q + 1).Replace("&amp;", "&").Split('&'))
                {
                    if (kv.Length == 0) continue;
                    int e = kv.IndexOf('=');
                    string k = e < 0 ? kv : kv.Substring(0, e), v = e < 0 ? "" : Dec(kv.Substring(e + 1));
                    if (!u.Q.ContainsKey(k)) u.Q[k] = v;
                }
                r = r.Substring(0, q);
            }
            int at = r.LastIndexOf('@'); if (at >= 0) { u.User = r.Substring(0, at); r = r.Substring(at + 1); }
            int sl = r.IndexOf('/'); if (sl >= 0) { u.Path = r.Substring(sl); r = r.Substring(0, sl); }
            if (r.StartsWith("["))
            {
                int e = r.IndexOf(']'); if (e < 0) throw new FormatException("Invalid IPv6 address");
                u.Host = r.Substring(1, e - 1); r = r.Substring(e + 1);
                if (r.StartsWith(":")) u.Port = r.Substring(1);
            }
            else
            {
                int c = r.IndexOf(':');
                if (c >= 0 && r.IndexOf(':', c + 1) >= 0 && Util.IsIp(r)) u.Host = r;
                else if (c >= 0) { u.Host = r.Substring(0, c); u.Port = r.Substring(c + 1); }
                else u.Host = r;
            }
            u.Host = Dec(u.Host).Trim(); u.Port = Dec(u.Port).Trim();
            return u;
        }
        static string HostPort(string h, int port) { return (h.Contains(":") ? "[" + h + "]" : h) + ":" + port.ToString(CultureInfo.InvariantCulture); }

        public static string NormNet(string n)
        {
            switch ((n ?? "").Trim().ToLowerInvariant())
            {
                case "": case "tcp": case "raw": return "raw";
                case "ws": case "websocket": return "ws";
                case "grpc": case "gun": return "grpc";
                case "xhttp": case "splithttp": return "xhttp";
                case "httpupgrade": return "httpupgrade";
                case "kcp": case "mkcp": return "kcp";
                case "h2": case "http": return "h2";
                case "quic": return "quic";
                default: throw new FormatException("Unsupported transport \"" + n + "\"");
            }
        }

        // ---------- reading ----------
        /// <summary>Parses one link. Throws FormatException with a readable reason when it is not usable.</summary>
        public static Server Parse(string link)
        {
            link = (link ?? "").Trim();
            int p = link.IndexOf("://", StringComparison.Ordinal);
            if (p <= 0) throw new FormatException("This is not a share link");
            Server s;
            switch (link.Substring(0, p).ToLowerInvariant())
            {
                case "vmess": s = Vmess(link); break;
                case "vless": s = Xray(link, "vless"); break;
                case "trojan": s = Xray(link, "trojan"); break;
                case "ss": s = Ss(link); break;
                case "socks": case "socks5": s = UserPass(link, "socks", 1080); break;
                case "http": case "https": s = UserPass(link, "http", 80); break;
                case "wireguard": case "wg": s = Wg(link); break;
                case "hysteria2": case "hy2": s = Hy2(link); break;
                case "hysteria": case "hy": s = Hy1(link); break;
                case "tuic": s = Tuic(link); break;
                case "anytls": s = AnyTls(link); break;
                default: throw new FormatException("Unsupported link type \"" + link.Substring(0, p) + "\"");
            }
            if (string.IsNullOrWhiteSpace(s.addr)) throw new FormatException("The link has no server address");
            if (s.port < 1 || s.port > 65535) throw new FormatException("Invalid port");
            if (s.name == "") s.name = s.addr + ":" + s.port;
            return s;
        }

        static Server Xray(string link, string proto)
        {
            Link u = Split(link);
            if (u.User == "") throw new FormatException("The link has no " + (proto == "trojan" ? "password" : "UUID"));
            var s = new Server { proto = proto, addr = u.Host, port = u.PortNum(443), name = u.Name };
            if (proto == "trojan") s.pass = Dec(u.User); else s.uuid = Dec(u.User);
            s.enc = proto == "vless" ? Util.First(u.G("encryption"), "none") : proto == "vmess" ? Util.First(u.G("encryption"), "auto") : "";
            s.flow = u.G("flow");
            if (s.flow == "none") s.flow = "";
            ReadStream(s, u, proto == "trojan" ? "tls" : "");
            return s;
        }

        static void ReadStream(Server s, Link u, string defSecurity)
        {
            s.net = NormNet(u.G("type"));
            string hdr = u.G("headerType").ToLowerInvariant(); s.htype = hdr == "none" ? "" : hdr;
            s.host = u.G("host"); s.path = u.G("path"); s.mode = u.G("mode"); s.extra = u.G("extra"); s.authority = u.G("authority");
            if (s.net == "grpc") s.path = Util.First(u.G("serviceName"), s.path);
            s.seed = u.G("seed");
            string sec = u.G("security").ToLowerInvariant();
            s.tls = sec == "reality" ? "reality" : sec == "tls" || sec == "xtls" ? "tls" : u.Q.ContainsKey("security") ? "" : defSecurity;
            s.sni = u.G("sni", "peer", "serverName"); s.alpn = u.G("alpn"); s.fp = u.G("fp", "fingerprint");
            s.pbk = u.G("pbk", "publicKey"); s.sid = u.G("sid", "shortId"); s.spx = u.G("spx"); s.pqv = u.G("pqv");
            s.pcs = u.G("pcs", "pinSHA256"); s.vcn = u.G("vcn"); s.ech = u.G("ech"); s.fm = u.G("fm");
            s.insecure = u.B("allowInsecure", "insecure", "allow_insecure");
            Finish(s);
        }

        /// <summary>Maps transports that newer cores dropped onto their closest supported equivalent.</summary>
        public static void Finish(Server s)
        {
            if (s.net == "h2") { s.net = "xhttp"; s.mode = Util.First(s.mode, "stream-one"); if (s.alpn == "") s.alpn = "h2"; }
            if (s.net == "quic") throw new FormatException("The QUIC transport was removed from Xray and is not supported");
            if (s.fp == "none") s.fp = "";
        }

        static Server Vmess(string link)
        {
            string body = link.Substring(8), name = "";
            if (body.IndexOf('@') > 0) return Xray(link, "vmess");
            int h = body.IndexOf('#'); if (h >= 0) { name = Dec(body.Substring(h + 1)); body = body.Substring(0, h); }
            int q = body.IndexOf('?'); if (q >= 0) body = body.Substring(0, q);
            object v;
            if (!Json.TryParse(B64(body), out v) || !(v is JObj)) throw new FormatException("The VMess link is damaged");
            var o = (JObj)v;
            var s = new Server
            {
                proto = "vmess", name = Util.First(o.Str("ps"), name).Trim(), addr = o.Str("add").Trim(), port = o.Int("port", 443),
                uuid = o.Str("id").Trim(), aid = o.Int("aid"), enc = Util.First(o.Str("scy"), o.Str("security"), "auto")
            };
            if (s.uuid == "") throw new FormatException("The link has no UUID");
            s.net = NormNet(o.Str("net"));
            string type = o.Str("type").ToLowerInvariant(); if (type == "none") type = "";
            s.host = o.Str("host"); s.path = o.Str("path");
            if (s.net == "grpc") s.mode = type == "multi" ? "multi" : "";
            else if (s.net == "xhttp") s.mode = type;
            else if (s.net == "kcp") { s.htype = type; s.seed = s.path; s.path = ""; }
            else s.htype = type;
            string tls = o.Str("tls").ToLowerInvariant(); s.tls = tls == "tls" || tls == "reality" ? tls : "";
            s.sni = o.Str("sni"); s.alpn = o.Str("alpn"); s.fp = o.Str("fp");
            s.insecure = o.Bool("insecure") || o.Bool("allowInsecure") || !o.Bool("verify_cert", true);
            s.pbk = o.Str("pbk"); s.sid = o.Str("sid"); s.spx = o.Str("spx"); s.pcs = o.Str("pcs"); s.extra = o.Str("extra");
            Finish(s);
            return s;
        }

        static Server Ss(string link)
        {
            string body = link.Substring(5);
            if (body.IndexOf('@') < 0)
            {
                // legacy form: everything before '#' is Base64
                string tail = ""; int c = body.IndexOfAny(new[] { '#', '?' });
                if (c >= 0) { tail = body.Substring(c); body = body.Substring(0, c); }
                string plain = B64(body.TrimEnd('/'));
                int at = plain.LastIndexOf('@'), col = plain.IndexOf(':');
                if (at < 0 || col <= 0 || col > at) throw new FormatException("The Shadowsocks link is damaged");
                Link l = Split("ss://x@" + plain.Substring(at + 1) + tail);
                return new Server { proto = "ss", addr = l.Host, port = l.PortNum(8388), name = l.Name, enc = plain.Substring(0, col).ToLowerInvariant(), pass = plain.Substring(col + 1, at - col - 1) };
            }
            Link u = Split(link); string ui = Dec(u.User);
            if (ui.IndexOf(':') < 0) ui = B64(ui);
            int i = ui.IndexOf(':'); if (i <= 0) throw new FormatException("The Shadowsocks link has no method");
            var s = new Server { proto = "ss", addr = u.Host, port = u.PortNum(8388), name = u.Name, enc = ui.Substring(0, i).ToLowerInvariant(), pass = ui.Substring(i + 1) };
            s.plugin = u.G("plugin");
            if (s.plugin.StartsWith("none", StringComparison.OrdinalIgnoreCase)) s.plugin = "";
            if (u.G("type") != "" || u.G("security") != "") ReadStream(s, u, "");
            return s;
        }

        static Server UserPass(string link, string proto, int def)
        {
            Link u = Split(link);
            string ui = Dec(u.User);
            if (ui.Length > 0 && ui.IndexOf(':') < 0) ui = B64OrNull(ui) ?? ui;
            if (ui == "" && u.Port == "" && u.Host.IndexOf('.') < 0)
            {
                string inner = B64OrNull(u.Host);
                if (inner != null && inner.IndexOf(':') > 0) return UserPass(proto + "://" + inner + (u.Name == "" ? "" : "#" + Enc(u.Name)), proto, def);
            }
            int i = ui.IndexOf(':');
            var s = new Server { proto = proto, addr = u.Host, port = u.PortNum(u.Scheme == "https" ? 443 : def), name = u.Name, user = i < 0 ? ui : ui.Substring(0, i), pass = i < 0 ? "" : ui.Substring(i + 1) };
            if (u.Scheme == "https" || u.G("security") == "tls") { s.tls = "tls"; s.sni = u.G("sni"); s.insecure = u.B("allowInsecure", "insecure"); }
            return s;
        }

        static Server Wg(string link)
        {
            Link u = Split(link);
            var s = new Server
            {
                proto = "wireguard", addr = u.Host, port = u.PortNum(51820), name = u.Name, net = "",
                wgKey = Util.First(Dec(u.User), u.G("privatekey", "pk", "secretKey")).Replace(' ', '+'),
                wgPub = u.G("publickey", "public_key", "peer_pk", "pub").Replace(' ', '+'),
                wgPsk = u.G("presharedkey", "pre_shared_key", "psk").Replace(' ', '+'),
                wgLocal = u.G("address", "ip", "local_address"), wgReserved = u.G("reserved"), mtu = u.I("mtu")
            };
            if (s.wgKey == "" || s.wgPub == "") throw new FormatException("The WireGuard link needs a private key and a public key");
            return s;
        }

        static Server Hy2(string link)
        {
            Link u = Split(link);
            var s = new Server { proto = "hysteria2", addr = u.Host, port = u.PortNum(443), name = u.Name, pass = Util.First(Dec(u.User), u.G("auth", "password")), net = "", tls = "tls" };
            s.ports = Util.First(u.G("mport", "ports"), u.Port.IndexOfAny(new[] { ',', '-' }) > 0 ? u.Port : "");
            s.sni = u.G("sni", "peer"); s.insecure = u.B("insecure", "allowInsecure", "allow_insecure");
            s.pcs = u.G("pinSHA256", "pcs"); s.alpn = u.G("alpn");
            s.obfs = u.G("obfs"); s.obfsPass = u.G("obfs-password", "obfsPassword", "obfs_password");
            if (s.obfs == "none") s.obfs = "";
            s.up = u.I("upmbps", "up"); s.down = u.I("downmbps", "down");
            return s;
        }

        static Server Hy1(string link)
        {
            Link u = Split(link);
            var s = new Server { proto = "hysteria", addr = u.Host, port = u.PortNum(443), name = u.Name, net = "", tls = "tls", pass = Util.First(u.G("auth", "auth_str"), Dec(u.User)) };
            s.ports = u.G("mport"); s.sni = u.G("peer", "sni"); s.insecure = u.B("insecure", "allowInsecure"); s.alpn = u.G("alpn");
            s.obfsPass = u.G("obfsParam");
            if (s.obfsPass == "" && u.G("obfs") != "xplus") s.obfsPass = u.G("obfs");
            s.up = u.I("upmbps", "up"); s.down = u.I("downmbps", "down");
            if (u.G("protocol") != "" && u.G("protocol") != "udp") throw new FormatException("Hysteria over \"" + u.G("protocol") + "\" is not supported");
            return s;
        }

        static Server Tuic(string link)
        {
            Link u = Split(link); string ui = Dec(u.User); int i = ui.IndexOf(':');
            var s = new Server { proto = "tuic", addr = u.Host, port = u.PortNum(443), name = u.Name, net = "", tls = "tls", uuid = i < 0 ? ui : ui.Substring(0, i), pass = i < 0 ? u.G("password") : ui.Substring(i + 1) };
            if (s.uuid == "") throw new FormatException("The link has no UUID");
            s.congestion = u.G("congestion_control", "congestion"); s.udpRelay = u.G("udp_relay_mode", "udp-relay-mode");
            s.alpn = u.G("alpn"); s.sni = u.G("sni", "peer"); s.insecure = u.B("allow_insecure", "insecure", "allowInsecure");
            return s;
        }

        static Server AnyTls(string link)
        {
            Link u = Split(link);
            if (u.User == "") throw new FormatException("The link has no password");
            var s = new Server { proto = "anytls", addr = u.Host, port = u.PortNum(443), name = u.Name, net = "", pass = Dec(u.User), tls = u.G("security") == "reality" || u.G("pbk") != "" ? "reality" : "tls" };
            s.sni = u.G("sni", "peer"); s.alpn = u.G("alpn"); s.fp = u.G("fp"); s.pbk = u.G("pbk"); s.sid = u.G("sid");
            s.insecure = u.B("insecure", "allowInsecure", "allow_insecure");
            return s;
        }

        /// <summary>Parses a wg-quick .conf file.</summary>
        public static Server WgConf(string text, string name)
        {
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); string section = ""; int peers = 0;
            foreach (string raw in text.Split('\n'))
            {
                string l = raw.Trim(); int c = l.IndexOf('#'); if (c >= 0) l = l.Substring(0, c).Trim();
                if (l == "") continue;
                if (l.StartsWith("[")) { section = l.Trim('[', ']').ToLowerInvariant(); if (section == "peer") peers++; continue; }
                int e = l.IndexOf('='); if (e < 0 || peers > 1) continue;
                string k = section + "." + l.Substring(0, e).Trim(), v = l.Substring(e + 1).Trim();
                kv[k] = kv.ContainsKey(k) ? kv[k] + "," + v : v;
            }
            Func<string, string> g = k => { string v; return kv.TryGetValue(k, out v) ? v : ""; };
            string ep = g("peer.Endpoint"); int col = ep.LastIndexOf(':');
            if (g("interface.PrivateKey") == "" || g("peer.PublicKey") == "" || col < 0) throw new FormatException("The WireGuard file needs PrivateKey, PublicKey and Endpoint");
            int port, mtu;
            if (!int.TryParse(ep.Substring(col + 1), out port)) throw new FormatException("Invalid WireGuard endpoint");
            int.TryParse(g("interface.MTU"), out mtu);
            string host = ep.Substring(0, col).Trim('[', ']');
            return new Server
            {
                proto = "wireguard", net = "", name = Util.First(name, "WireGuard " + host), addr = host, port = port,
                wgKey = g("interface.PrivateKey"), wgPub = g("peer.PublicKey"), wgPsk = g("peer.PresharedKey"),
                wgLocal = g("interface.Address").Replace(" ", ""), wgReserved = g("peer.Reserved").Trim('[', ']').Replace(" ", ""), mtu = mtu
            };
        }

        // ---------- writing ----------
        sealed class Query
        {
            readonly StringBuilder b = new StringBuilder();
            public Query Add(string k, string v) { if (!string.IsNullOrEmpty(v)) b.Append(b.Length == 0 ? '?' : '&').Append(k).Append('=').Append(Enc(v)); return this; }
            public Query Add(string k, int v) { return v > 0 ? Add(k, v.ToString(CultureInfo.InvariantCulture)) : this; }
            public Query Flag(string k, bool v) { return v ? Add(k, "1") : this; }
            public override string ToString() { return b.ToString(); }
        }

        /// <summary>Returns a share link, or null for entries that have no link form (full JSON configs).</summary>
        public static string Export(Server s)
        {
            string tail = "#" + Enc(s.name), hp = HostPort(s.addr, s.port); var q = new Query();
            switch (s.proto)
            {
                case "vmess":
                    // ECH and similar fields only exist in the URI form
                    if (s.ech == "" && s.vcn == "" && s.pqv == "" && s.authority == "" && s.fm == "")
                    {
                        var o = new JObj
                        {
                            { "v", "2" }, { "ps", s.name }, { "add", s.addr }, { "port", s.port.ToString() }, { "id", s.uuid }, { "aid", s.aid.ToString() },
                            { "scy", Util.First(s.enc, "auto") }, { "net", s.net == "raw" || s.net == "" ? "tcp" : s.net },
                            { "type", s.net == "grpc" ? (s.mode == "multi" ? "multi" : "gun") : s.net == "xhttp" ? Util.First(s.mode, "auto") : Util.First(s.htype, "none") },
                            { "host", s.host }, { "path", s.net == "kcp" ? s.seed : s.path }, { "tls", s.tls }, { "sni", s.sni }, { "alpn", s.alpn }, { "fp", s.fp }
                        };
                        if (s.insecure) o["insecure"] = "1";
                        if (s.tls == "reality") { o["pbk"] = s.pbk; o["sid"] = s.sid; o["spx"] = s.spx; }
                        if (s.pcs != "") o["pcs"] = s.pcs;
                        if (s.extra != "") o["extra"] = s.extra;
                        return "vmess://" + ToB64(Json.Write(o));
                    }
                    q.Add("encryption", Util.First(s.enc, "auto")); WriteStream(q, s);
                    return "vmess://" + Enc(s.uuid) + "@" + hp + q + tail;
                case "vless":
                    q.Add("encryption", Util.First(s.enc, "none")).Add("flow", s.flow); WriteStream(q, s);
                    return "vless://" + Enc(s.uuid) + "@" + hp + q + tail;
                case "trojan":
                    q.Add("flow", s.flow); WriteStream(q, s);
                    return "trojan://" + Enc(s.pass) + "@" + hp + q + tail;
                case "ss":
                    string cred = s.enc.StartsWith("2022-") ? Enc(s.enc) + ":" + Enc(s.pass) : ToB64Url(s.enc + ":" + s.pass);
                    q.Add("plugin", s.plugin);
                    if (s.tls != "" || (s.net != "raw" && s.net != "") || s.htype != "") WriteStream(q, s);
                    return "ss://" + cred + "@" + hp + (s.plugin != "" ? "/" : "") + q + tail;
                case "socks":
                    return "socks://" + (s.user != "" ? ToB64Url(s.user + ":" + s.pass) + "@" : "") + hp + tail;
                case "http":
                    if (s.tls == "tls") q.Add("sni", s.sni).Flag("allowInsecure", s.insecure);
                    return (s.tls == "tls" ? "https://" : "http://") + (s.user != "" ? Enc(s.user) + ":" + Enc(s.pass) + "@" : "") + hp + q + tail;
                case "wireguard":
                    q.Add("publickey", s.wgPub).Add("presharedkey", s.wgPsk).Add("address", s.wgLocal).Add("reserved", s.wgReserved).Add("mtu", s.mtu);
                    return "wireguard://" + Enc(s.wgKey) + "@" + hp + q + tail;
                case "hysteria2":
                    q.Add("sni", s.sni).Add("obfs", s.obfs).Add("obfs-password", s.obfsPass).Flag("insecure", s.insecure).Add("pinSHA256", s.pcs).Add("alpn", s.alpn).Add("mport", s.ports).Add("upmbps", s.up).Add("downmbps", s.down);
                    return "hysteria2://" + Enc(s.pass) + "@" + hp + q + tail;
                case "hysteria":
                    q.Add("auth", s.pass).Add("peer", s.sni).Flag("insecure", s.insecure).Add("alpn", s.alpn).Add("obfs", s.obfsPass != "" ? "xplus" : "").Add("obfsParam", s.obfsPass).Add("mport", s.ports).Add("upmbps", s.up).Add("downmbps", s.down);
                    return "hysteria://" + hp + q + tail;
                case "tuic":
                    q.Add("sni", s.sni).Add("alpn", s.alpn).Add("congestion_control", s.congestion).Add("udp_relay_mode", s.udpRelay).Flag("allow_insecure", s.insecure);
                    return "tuic://" + Enc(s.uuid) + ":" + Enc(s.pass) + "@" + hp + q + tail;
                case "anytls":
                    q.Add("security", s.tls).Add("sni", s.sni).Add("alpn", s.alpn).Add("fp", s.fp).Add("pbk", s.pbk).Add("sid", s.sid).Flag("insecure", s.insecure);
                    return "anytls://" + Enc(s.pass) + "@" + hp + q + tail;
                default: return null;
            }
        }

        static void WriteStream(Query q, Server s)
        {
            q.Add("type", s.net == "raw" || s.net == "" ? "tcp" : s.net).Add("headerType", s.htype).Add("host", s.host);
            if (s.net == "grpc") q.Add("serviceName", s.path).Add("authority", s.authority); else q.Add("path", s.path);
            q.Add("mode", s.mode).Add("extra", s.extra).Add("seed", s.seed).Add("fm", s.fm).Add("security", s.tls == "" ? "none" : s.tls);
            if (s.tls == "") return;
            q.Add("sni", s.sni).Add("alpn", s.alpn).Add("fp", s.fp).Add("pbk", s.pbk).Add("sid", s.sid).Add("spx", s.spx).Add("pqv", s.pqv).Add("pcs", s.pcs).Add("vcn", s.vcn).Add("ech", s.ech).Flag("allowInsecure", s.insecure);
        }
    }
}
