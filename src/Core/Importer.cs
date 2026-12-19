using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace EXray.Core
{
    public sealed class ImportResult
    {
        public List<Server> Servers = new List<Server>();
        public List<string> Urls = new List<string>();     // subscription addresses found in the text
        public int Failed; public string FirstError = "";
        public void Fail(string why) { Failed++; if (FirstError == "") FirstError = why; }
    }

    /// <summary>Recognises whatever the user pastes or a subscription returns: links, Base64, Clash YAML, SIP008, Xray JSON, sing-box JSON, WireGuard files.</summary>
    public static class Importer
    {
        public static ImportResult Parse(string text, bool allowUrls)
        {
            var r = new ImportResult();
            Read((text ?? "").Trim().TrimStart('\uFEFF'), r, allowUrls, 0);
            return r;
        }

        static void Read(string t, ImportResult r, bool allowUrls, int depth)
        {
            if (t == "") return;
            if (t[0] == '{' || t[0] == '[')
            {
                object v;
                if (Json.TryParse(t, out v)) { ReadJson(v, r); return; }
                if (t[0] == '{') { r.Fail("The JSON is damaged"); return; }
            }
            if (t.StartsWith("[Interface]", StringComparison.OrdinalIgnoreCase))
            {
                try { r.Servers.Add(ShareLinks.WgConf(t, "")); } catch (FormatException e) { r.Fail(e.Message); }
                return;
            }
            if (t.IndexOf("://", StringComparison.Ordinal) < 0 || HasYamlProxies(t))
            {
                if (HasYamlProxies(t)) { ReadClash(t, r); return; }
                string d = depth < 2 ? ShareLinks.B64OrNull(t) : null;
                if (d != null && d.Trim() != "") { Read(d.Trim(), r, allowUrls, depth + 1); return; }
                r.Fail(t.TrimStart().StartsWith("<") ? "The server sent a web page instead of a server list" : "No servers were found in this text");
                return;
            }
            foreach (string raw in t.Split('\n'))
            {
                string l = raw.Trim(); if (l == "" || l[0] == '#' || l.StartsWith("//")) continue;
                int p = l.IndexOf("://", StringComparison.Ordinal);
                if (p < 0)
                {
                    string d = depth < 2 && l.Length > 24 ? ShareLinks.B64OrNull(l) : null;
                    if (d != null && d.Contains("://")) Read(d.Trim(), r, allowUrls, depth + 1);
                    continue;
                }
                string scheme = l.Substring(0, p).ToLowerInvariant();
                if ((scheme == "http" || scheme == "https") && !IsProxyUrl(l)) { if (allowUrls) r.Urls.Add(l); continue; }
                try { r.Servers.Add(ShareLinks.Parse(l)); }
                catch (FormatException e) { r.Fail(e.Message); }
                catch (ArgumentException e) { r.Fail(e.Message); }
            }
        }

        /// <summary>http://user:pass@host:port is a proxy; any other http address is a subscription.</summary>
        static bool IsProxyUrl(string l)
        {
            Uri u; if (!Uri.TryCreate(l, UriKind.Absolute, out u)) return false;
            return u.UserInfo != "" && u.AbsolutePath == "/" && l.IndexOf(':', l.LastIndexOf('@') < 0 ? 0 : l.LastIndexOf('@')) > 0;
        }
        static bool HasYamlProxies(string t)
        {
            return t.StartsWith("proxies:", StringComparison.Ordinal) || t.IndexOf("\nproxies:", StringComparison.Ordinal) >= 0;
        }

        // ---------- JSON ----------
        static void ReadJson(object v, ImportResult r)
        {
            var a = v as JArr;
            if (a != null)
            {
                foreach (object x in a) { if (x is JObj) ReadJson(x, r); else if (x is string && ((string)x).Contains("://")) Read((string)x, r, false, 1); }
                if (a.Count == 0) r.Fail("The list is empty");
                return;
            }
            var o = (JObj)v;
            JArr outs = o.Arr("outbounds");
            if (outs != null)
            {
                if (outs.Objects().Any(x => x.Has("protocol"))) { ReadXrayConfig(o, r); return; }
                foreach (JObj x in outs.Objects()) Try(r, () => SingBox(x));
                JArr eps = o.Arr("endpoints"); if (eps != null) foreach (JObj x in eps.Objects()) Try(r, () => SingBox(x));
                if (r.Servers.Count == 0 && r.Failed == 0) r.Fail("The configuration has no proxy servers");
                return;
            }
            if (o.Arr("servers") != null && o.Arr("servers").Objects().Any(x => x.Has("server")))
            {
                foreach (JObj x in o.Arr("servers").Objects())
                    r.Servers.Add(new Server
                    {
                        proto = "ss", name = Util.First(x.Str("remarks"), x.Str("server")), addr = x.Str("server"), port = x.Int("server_port", 8388), enc = x.Str("method").ToLowerInvariant(), pass = x.Str("password"),
                        plugin = x.Str("plugin") == "" ? "" : x.Str("plugin") + (x.Str("plugin_opts") == "" ? "" : ";" + x.Str("plugin_opts"))
                    });
                return;
            }
            if (o.Has("server") && o.Has("method")) { ReadJson(new JObj { { "servers", JArr.Of(o) } }, r); return; }
            if (o.Has("protocol") && o.Has("settings")) { ReadXrayConfig(new JObj { { "outbounds", JArr.Of(o) } }, r); return; }
            r.Fail("This JSON is not a server configuration");
        }

        static void Try(ImportResult r, Func<Server> f)
        {
            try { Server s = f(); if (s != null) r.Servers.Add(s); } catch (FormatException e) { r.Fail(e.Message); }
        }

        static readonly string[] NotProxy = { "freedom", "blackhole", "dns", "loopback" };
        static void ReadXrayConfig(JObj o, ImportResult r)
        {
            JObj first = o.Arr("outbounds").Objects().FirstOrDefault(x => !NotProxy.Contains(x.Str("protocol")));
            if (first == null) { r.Fail("The configuration has no proxy server"); return; }
            string addr = ""; int port = 0; JObj st = first.Obj("settings");
            if (st != null)
            {
                JObj t = st;
                JArr l = st.Arr("vnext") ?? st.Arr("servers"); if (l != null && l.Count > 0 && l[0] is JObj) t = (JObj)l[0];
                addr = t.Str("address"); port = t.Int("port");
                JArr peers = st.Arr("peers");
                if (addr == "" && peers != null && peers.Count > 0 && peers[0] is JObj)
                {
                    string ep = ((JObj)peers[0]).Str("endpoint"); int c = ep.LastIndexOf(':');
                    if (c > 0) { addr = ep.Substring(0, c).Trim('[', ']'); int.TryParse(ep.Substring(c + 1), out port); }
                }
            }
            JObj ss = first.Obj("streamSettings") ?? new JObj();
            r.Servers.Add(new Server
            {
                proto = "custom", name = Util.First(o.Str("remarks"), o.Str("remark"), addr, "JSON"), addr = addr, port = port, raw = Json.Write(o),
                user = first.Str("protocol"), net = SafeNet(Util.First(ss.Str("method"), ss.Str("network"))), tls = ss.Str("security") == "none" ? "" : ss.Str("security")
            });
        }
        static string SafeNet(string n) { try { return ShareLinks.NormNet(n); } catch (FormatException) { return n; } }

        // ---------- Clash ----------
        static void ReadClash(string t, ImportResult r)
        {
            JObj y;
            try { y = Yaml.Parse(t); } catch (FormatException e) { r.Fail(e.Message); return; }
            JArr ps = y.Arr("proxies");
            if (ps == null || ps.Count == 0) { r.Fail("The Clash profile has no servers"); return; }
            foreach (JObj p in ps.Objects()) Try(r, () => Clash(p));
        }

        static string Join(JObj o, string key)
        {
            JArr a = o.Arr(key); return a != null ? string.Join(",", a.Strings()) : o.Str(key);
        }
        static string Header(JObj o, string name)
        {
            if (o == null) return "";
            foreach (var kv in o)
                if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
                { var a = kv.Value as JArr; return a != null ? (a.Count > 0 ? Convert.ToString(a[0]) : "") : Convert.ToString(kv.Value); }
            return "";
        }
        static int Mbps(string v) { int r; return int.TryParse(new string((v ?? "").Trim().TakeWhile(char.IsDigit).ToArray()), NumberStyles.None, CultureInfo.InvariantCulture, out r) ? r : 0; }

        static Server Clash(JObj p)
        {
            string type = p.Str("type").ToLowerInvariant();
            var s = new Server { name = p.Str("name"), addr = p.Str("server"), port = p.Int("port", 443), net = "" };
            switch (type)
            {
                case "ss":
                    s.proto = "ss"; s.enc = p.Str("cipher").ToLowerInvariant(); s.pass = p.Str("password"); s.net = "raw";
                    JObj po = p.Obj("plugin-opts");
                    if (p.Str("plugin") == "obfs" && po != null) s.plugin = "obfs-local;obfs=" + po.Str("mode", "http") + (po.Str("host") != "" ? ";obfs-host=" + po.Str("host") : "");
                    else if (p.Str("plugin") == "v2ray-plugin" && po != null) s.plugin = "v2ray-plugin;mode=websocket" + (po.Bool("tls") ? ";tls" : "") + (po.Str("host") != "" ? ";host=" + po.Str("host") : "") + (po.Str("path") != "" ? ";path=" + po.Str("path") : "");
                    else if (p.Str("plugin") != "") throw new FormatException("Unsupported Shadowsocks plugin \"" + p.Str("plugin") + "\"");
                    break;
                case "vmess": case "vless": case "trojan":
                    s.proto = type; s.uuid = p.Str("uuid"); s.pass = p.Str("password"); s.aid = p.Int("alterId"); s.flow = p.Str("flow");
                    s.enc = type == "vless" ? Util.First(p.Str("encryption"), "none") : type == "vmess" ? p.Str("cipher", "auto") : "";
                    s.net = ShareLinks.NormNet(p.Str("network"));
                    bool httpObfs = p.Str("network") == "http"; if (httpObfs) { s.net = "raw"; s.htype = "http"; }
                    if (type == "trojan" || p.Bool("tls")) s.tls = "tls";
                    JObj ws = p.Obj("ws-opts"), gr = p.Obj("grpc-opts"), h2 = p.Obj("h2-opts"), ho = p.Obj("http-opts"), xh = p.Obj("xhttp-opts");
                    if (ws != null && s.net == "ws")
                    {
                        s.path = ws.Str("path"); s.host = Header(ws.Obj("headers"), "Host");
                        if (ws.Bool("v2ray-http-upgrade")) s.net = "httpupgrade";
                        else if (ws.Int("max-early-data") > 0 && !s.path.Contains("ed=")) s.path += (s.path.Contains("?") ? "&" : "?") + "ed=" + ws.Int("max-early-data");
                    }
                    if (gr != null && s.net == "grpc") s.path = gr.Str("grpc-service-name");
                    if (h2 != null && s.net == "h2") { s.path = h2.Str("path"); s.host = Join(h2, "host"); }
                    if (ho != null && httpObfs) { s.path = Join(ho, "path"); s.host = Header(ho.Obj("headers"), "Host"); }
                    if (xh != null && s.net == "xhttp") { s.path = xh.Str("path"); s.host = xh.Str("host"); s.mode = xh.Str("mode"); }
                    break;
                case "socks5": s.proto = "socks"; s.user = p.Str("username"); s.pass = p.Str("password"); if (p.Bool("tls")) throw new FormatException("SOCKS over TLS is not supported"); break;
                case "http": s.proto = "http"; s.user = p.Str("username"); s.pass = p.Str("password"); if (p.Bool("tls")) s.tls = "tls"; break;
                case "hysteria2": case "hy2":
                    s.proto = "hysteria2"; s.tls = "tls"; s.pass = Util.First(p.Str("password"), p.Str("auth")); s.obfs = p.Str("obfs"); s.obfsPass = p.Str("obfs-password"); s.ports = p.Str("ports"); s.up = Mbps(p.Str("up")); s.down = Mbps(p.Str("down")); break;
                case "hysteria":
                    s.proto = "hysteria"; s.tls = "tls"; s.pass = Util.First(p.Str("auth-str"), p.Str("auth_str")); s.obfsPass = p.Str("obfs"); s.ports = p.Str("ports"); s.up = Mbps(p.Str("up")); s.down = Mbps(p.Str("down")); break;
                case "tuic":
                    s.proto = "tuic"; s.tls = "tls"; s.uuid = p.Str("uuid"); s.pass = p.Str("password"); s.congestion = p.Str("congestion-controller"); s.udpRelay = p.Str("udp-relay-mode");
                    if (s.uuid == "") throw new FormatException("TUIC v4 is not supported"); break;
                case "anytls": s.proto = "anytls"; s.tls = "tls"; s.pass = p.Str("password"); break;
                case "wireguard":
                    s.proto = "wireguard"; JArr peers = p.Arr("peers"); JObj pe = peers != null && peers.Count > 0 && peers[0] is JObj ? (JObj)peers[0] : p;
                    if (s.addr == "") { s.addr = pe.Str("server"); s.port = pe.Int("port", 51820); }
                    s.wgKey = p.Str("private-key"); s.wgPub = pe.Str("public-key"); s.wgPsk = Util.First(pe.Str("pre-shared-key"), pe.Str("preshared-key"));
                    s.wgLocal = string.Join(",", new[] { p.Str("ip"), p.Str("ipv6") }.Where(x => x != "")); s.wgReserved = Join(pe, "reserved"); s.mtu = p.Int("mtu"); break;
                default: throw new FormatException("Unsupported server type \"" + type + "\"");
            }
            s.sni = Util.First(p.Str("servername"), p.Str("sni")); s.alpn = Join(p, "alpn"); s.fp = p.Str("client-fingerprint"); s.insecure = p.Bool("skip-cert-verify");
            JObj re = p.Obj("reality-opts"); if (re != null && re.Str("public-key") != "") { s.tls = "reality"; s.pbk = re.Str("public-key"); s.sid = re.Str("short-id"); }
            ShareLinks.Finish(s);
            return Check(s);
        }

        // ---------- sing-box ----------
        static Server SingBox(JObj o)
        {
            string type = o.Str("type");
            var s = new Server { name = o.Str("tag"), addr = o.Str("server"), port = o.Int("server_port", 443), net = "" };
            switch (type)
            {
                case "direct": case "block": case "dns": case "selector": case "urltest": return null;
                case "shadowsocks": s.proto = "ss"; s.net = "raw"; s.enc = o.Str("method"); s.pass = o.Str("password"); s.plugin = o.Str("plugin") == "" ? "" : o.Str("plugin") + ";" + o.Str("plugin_opts"); break;
                case "vmess": case "vless": case "trojan":
                    s.proto = type; s.net = "raw"; s.uuid = o.Str("uuid"); s.pass = o.Str("password"); s.flow = o.Str("flow"); s.aid = o.Int("alter_id"); s.enc = type == "vmess" ? o.Str("security", "auto") : type == "vless" ? "none" : ""; break;
                case "socks": s.proto = "socks"; s.user = o.Str("username"); s.pass = o.Str("password"); break;
                case "http": s.proto = "http"; s.user = o.Str("username"); s.pass = o.Str("password"); break;
                case "hysteria2": s.proto = type; s.pass = o.Str("password"); if (o.Obj("obfs") != null) { s.obfs = o.Obj("obfs").Str("type"); s.obfsPass = o.Obj("obfs").Str("password"); } s.up = o.Int("up_mbps"); s.down = o.Int("down_mbps"); s.ports = Join(o, "server_ports").Replace(':', '-'); break;
                case "hysteria": s.proto = type; s.pass = o.Str("auth_str"); s.obfsPass = o.Str("obfs"); s.up = o.Int("up_mbps"); s.down = o.Int("down_mbps"); break;
                case "tuic": s.proto = type; s.uuid = o.Str("uuid"); s.pass = o.Str("password"); s.congestion = o.Str("congestion_control"); s.udpRelay = o.Str("udp_relay_mode"); break;
                case "anytls": s.proto = type; s.pass = o.Str("password"); break;
                case "wireguard":
                    s.proto = type; JArr peers = o.Arr("peers"); JObj pe = peers != null && peers.Count > 0 && peers[0] is JObj ? (JObj)peers[0] : o;
                    s.addr = Util.First(pe.Str("address"), s.addr); s.port = pe.Has("port") ? pe.Int("port") : s.port;
                    s.wgKey = o.Str("private_key"); s.wgPub = Util.First(pe.Str("public_key"), o.Str("peer_public_key")); s.wgPsk = pe.Str("pre_shared_key"); s.wgLocal = Util.First(Join(o, "address"), Join(o, "local_address")); s.wgReserved = Join(pe, "reserved"); s.mtu = o.Int("mtu"); break;
                default: throw new FormatException("Unsupported server type \"" + type + "\"");
            }
            JObj t = o.Obj("tls");
            if (t != null && t.Bool("enabled"))
            {
                s.tls = "tls"; s.sni = t.Str("server_name"); s.insecure = t.Bool("insecure"); s.alpn = Join(t, "alpn"); if (t.Obj("utls") != null) s.fp = t.Obj("utls").Str("fingerprint");
                JObj re = t.Obj("reality"); if (re != null && re.Bool("enabled")) { s.tls = "reality"; s.pbk = re.Str("public_key"); s.sid = re.Str("short_id"); }
            }
            JObj tr = o.Obj("transport");
            if (tr != null)
            {
                s.net = ShareLinks.NormNet(tr.Str("type")); s.path = Util.First(tr.Str("service_name"), tr.Str("path")); s.host = Util.First(Join(tr, "host"), Header(tr.Obj("headers"), "Host"));
                if (s.net == "ws" && tr.Int("max_early_data") > 0) s.path += (s.path.Contains("?") ? "&" : "?") + "ed=" + tr.Int("max_early_data");
            }
            ShareLinks.Finish(s);
            return Check(s);
        }

        static Server Check(Server s)
        {
            if (s.addr == "") throw new FormatException("A server has no address");
            if (s.port < 1 || s.port > 65535) throw new FormatException("A server has an invalid port");
            if (s.name == "") s.name = s.addr + ":" + s.port;
            return s;
        }
    }
}
