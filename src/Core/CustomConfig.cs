using System;
using System.Collections.Generic;
using System.Linq;

namespace EXray.Core
{
    /// <summary>
    /// Complete Xray configurations, as many panels send them. Current Xray versions refuse outbounds that older ones accepted:
    /// VLESS and Trojan without TLS, "allowInsecure", and Shadowsocks without a cipher. One such outbound stops the whole
    /// configuration, so each of them is moved to sing-box or given another way, and everything else stays as it was written.
    /// </summary>
    public static class CustomConfig
    {
        const string DirectTag = "exray-direct", BlockTag = "exray-block";
        sealed class Out { public JObj Json; public Server Server; public Plan Plan; public string Via = ""; }

        /// <summary>The most local ports a configuration can need besides its own.</summary>
        public static int PortsNeeded(Server s)
        {
            if (s.proto != "custom") return 0;
            JArr a = Json.ParseObj(s.raw).Arr("outbounds"); return a == null ? 0 : a.Count;
        }

        /// <summary>The servers whose certificate has to be read before the configuration can be built.</summary>
        public static List<Server> NeedPin(Server s)
        {
            if (s.proto != "custom") return Plan.For(s).Pin ? new List<Server> { s } : new List<Server>();
            return Read(Json.ParseObj(s.raw)).Where(x => Plan.Blind(x.Server) && !Moves(x)).Select(x => x.Server).ToList();
        }

        static bool Moves(Out x) { return x.Plan.SingBox && x.Via == ""; }

        public static JObj Build(Server s, Settings set, RunContext c, JArr inbounds, JObj policy)
        {
            JObj o = Json.ParseObj(s.raw);
            foreach (string k in new[] { "remarks", "remark", "api", "metrics" }) o.Remove(k);
            o["log"] = new JObj { { "loglevel", set.logLevel } };
            // Keep the routing that refers to the original local inbounds working.
            string tag = "in"; JArr old = o.Arr("inbounds");
            if (old != null) foreach (JObj i in old.Objects()) if (i.Str("tag") != "" && (i.Str("protocol") == "socks" || i.Str("protocol") == "mixed" || i.Str("protocol") == "http")) { tag = i.Str("tag"); break; }
            ((JObj)inbounds[0])["tag"] = tag; o["inbounds"] = inbounds;
            o["stats"] = new JObj();
            o["metrics"] = new JObj { { "tag", "metrics" }, { "listen", "127.0.0.1:" + c.MetricsPort } };
            JObj pol = o.Obj("policy") ?? new JObj(); pol["system"] = policy; o["policy"] = pol;

            // QUIC over a proxy that itself runs on TCP is slow, and many servers pass it only in part, which leaves browsers waiting.
            // Most configurations refuse it with "xudpProxyUDP443", a setting that is lost when an outbound moves to sing-box.
            bool noQuic = set.blockQuic; JArr local = new JArr(inbounds.Objects().Select(x => (object)x.Str("tag")));
            int n = 0; bool direct = false; var rules = new JArr(); List<Out> outs = Read(o);
            if (outs.Count > 0) c.Plain = Plan.Unencrypted(outs[0].Server);
            foreach (Out x in outs)
            {
                bool bare = Plan.Bare(x.Server), blind = Plan.Blind(x.Server);
                if (Moves(x) && (bare || blind || Plan.NoCipher(x.Server)))
                {
                    int port = c.NextPort(n++); c.Side(x.Server, port); noQuic |= RefusesQuic(x.Json.Obj("mux"));
                    foreach (string k in new[] { "streamSettings", "mux", "proxySettings", "sendThrough" }) x.Json.Remove(k);
                    x.Json["protocol"] = "socks"; x.Json["settings"] = new JObj { { "servers", JArr.Of(new JObj { { "address", "127.0.0.1" }, { "port", port } }) } };
                    continue;
                }
                if (blind)
                {
                    JObj tls = x.Json.Obj("streamSettings").Obj("tlsSettings"); tls.Remove("allowInsecure");
                    string pin; if (c.Pins.TryGetValue(x.Server.id, out pin) && pin != "") tls["pinnedPeerCertSha256"] = pin;
                }
                if (!bare) continue;
                // Only Xray speaks this transport: dial it through a local port, which Xray accepts as a private address.
                int relay = c.NextPort(n++); string rt = "exray-relay-" + relay; inbounds.Add(XrayConfig.Relay(x.Server, relay, rt));
                JObj to = Endpoint(x.Json.Obj("settings")); to["address"] = "127.0.0.1"; to["port"] = relay; KeepHost(x);
                JObj st = x.Json.Obj("streamSettings"), so = st == null ? null : st.Obj("sockopt"); if (so != null) so.Remove("dialerProxy"); x.Json.Remove("proxySettings");
                rules.Add(new JObj { { "type", "field" }, { "inboundTag", JArr.Of(rt) }, { "outboundTag", Util.First(x.Via, DirectTag) } }); direct |= x.Via == "";
            }
            if (direct) o.Arr("outbounds").Add(new JObj { { "tag", DirectTag }, { "protocol", "freedom" }, { "settings", new JObj() } });
            if (c.AnswerDns && outs.Count > 0)
            {
                rules.Add(XrayConfig.DnsRule(tag)); o.Arr("outbounds").Add(XrayConfig.DnsOut());
                JObj d = o.Obj("dns"); if (d == null || d.Arr("servers") == null || d.Arr("servers").Count == 0) o["dns"] = new JObj { { "servers", JArr.Of(Util.First(set.remoteDns, "https://1.1.1.1/dns-query")) }, { "queryStrategy", set.ipv6 ? "UseIP" : "UseIPv4" } };
            }
            if (noQuic)
            {
                rules.Add(new JObj { { "type", "field" }, { "inboundTag", local }, { "network", "udp" }, { "port", "443" }, { "outboundTag", BlockTag } });
                JArr all = o.Arr("outbounds"); if (all != null && all.Count > 0) all.Add(new JObj { { "tag", BlockTag }, { "protocol", "blackhole" } }); else rules.RemoveAt(rules.Count - 1);
            }
            if (rules.Count > 0)
            {
                JObj r = o.Obj("routing") ?? new JObj(); JArr own = r.Arr("rules"); if (own != null) rules.AddRange(own);
                r["rules"] = rules; o["routing"] = r;
            }
            return o;
        }

        /// <summary>With mux on, Xray refuses UDP to port 443 unless the configuration allows it.</summary>
        static bool RefusesQuic(JObj mux) { return mux != null && mux.Bool("enabled") && (mux.Str("xudpProxyUDP443") == "" || mux.Str("xudpProxyUDP443") == "reject"); }

        /// <summary>The relay changes the address, so a name that was taken from the address has to be written down.</summary>
        static void KeepHost(Out x)
        {
            JObj st = x.Json.Obj("streamSettings"); if (st == null) return;
            string key = x.Server.net == "xhttp" ? (st.Has("splithttpSettings") ? "splithttpSettings" : "xhttpSettings") : x.Server.net == "ws" ? "wsSettings" : x.Server.net == "httpupgrade" ? "httpupgradeSettings" : x.Server.net == "grpc" ? "grpcSettings" : "";
            if (key == "" || x.Server.host != "") return;
            JObj t = st.Obj(key) ?? new JObj(); if (x.Server.net == "grpc") { if (t.Str("authority") == "") t["authority"] = XrayConfig.HostOf(x.Server); } else t["host"] = XrayConfig.HostOf(x.Server);
            st[key] = t;
        }

        /// <summary>Where address and port are written: in the first entry of "vnext" or "servers", or directly in the settings.</summary>
        static JObj Endpoint(JObj settings)
        {
            if (settings == null) return new JObj();
            JArr l = settings.Arr("vnext") ?? settings.Arr("servers"); return l != null && l.Count > 0 && l[0] is JObj ? (JObj)l[0] : settings;
        }

        static List<Out> Read(JObj config)
        {
            var r = new List<Out>(); JArr a = config.Arr("outbounds"); if (a == null) return r;
            foreach (JObj o in a.Objects())
            {
                string p = o.Str("protocol").ToLowerInvariant(); if (p == "shadowsocks") p = "ss";
                if (p != "vless" && p != "vmess" && p != "trojan" && p != "ss") continue;
                JObj to = Endpoint(o.Obj("settings")), st = o.Obj("streamSettings") ?? new JObj(), so = st.Obj("sockopt") ?? new JObj(), user = to;
                JArr users = to.Arr("users"); if (users != null && users.Count > 0 && users[0] is JObj) user = (JObj)users[0];
                if (p == "vless")
                {
                    // Both were accepted by older versions.
                    if (user.Str("encryption") == "") user["encryption"] = "none";
                    if (user.Str("flow") == "none") user["flow"] = "";
                }
                string net; try { net = ShareLinks.NormNet(Util.First(st.Str("method"), st.Str("network"))); } catch (FormatException) { continue; }
                var s = new Server { proto = p, addr = to.Str("address"), port = to.Int("port"), net = net, tls = st.Str("security") == "none" ? "" : st.Str("security") };
                if (p == "vless" || p == "vmess") { s.uuid = user.Str("id"); s.flow = user.Str("flow"); s.enc = p == "vless" ? user.Str("encryption") : Util.First(user.Str("security"), "auto"); s.aid = user.Int("alterId"); }
                else { s.pass = to.Str("password"); s.enc = to.Str("method").ToLowerInvariant(); s.flow = to.Str("flow"); if (p == "trojan") s.enc = ""; }
                switch (net)
                {
                    case "raw":
                        JObj h = (st.Obj("rawSettings") ?? st.Obj("tcpSettings") ?? new JObj()).Obj("header"); string ht = h == null ? "" : h.Str("type"); s.htype = ht == "none" ? "" : ht; break;
                    case "ws": case "httpupgrade": case "xhttp":
                        JObj w = st.Obj(net == "xhttp" && !st.Has("xhttpSettings") ? "splithttpSettings" : net + "Settings") ?? new JObj(); s.path = w.Str("path"); s.host = Util.First(w.Str("host"), Header(w.Obj("headers"), "Host")); break;
                    case "grpc":
                        JObj g = st.Obj("grpcSettings") ?? new JObj(); s.path = g.Str("serviceName"); s.host = s.authority = g.Str("authority"); break;
                }
                JObj t = st.Obj(s.tls + "Settings");
                if (s.tls != "" && t != null)
                {
                    s.sni = t.Str("serverName"); s.fp = t.Str("fingerprint"); s.insecure = t.Bool("allowInsecure"); JArr al = t.Arr("alpn"); s.alpn = al != null ? string.Join(",", al.Strings()) : t.Str("alpn");
                    s.pcs = t.Str("pinnedPeerCertSha256"); s.vcn = t.Str("verifyPeerCertByName"); s.ech = t.Str("echConfigList");
                }
                JObj fm = st.Obj("finalmask"); if (fm != null && fm.Count > 0) s.fm = Json.Write(fm);
                s.id = s.addr + ":" + s.port + ":" + s.sni; JObj chain = o.Obj("proxySettings");
                r.Add(new Out { Json = o, Server = s, Plan = Plan.For(s), Via = Util.First(so.Str("dialerProxy"), chain == null ? "" : chain.Str("tag")) });
            }
            return r;
        }
        static string Header(JObj o, string name)
        {
            if (o != null) foreach (var kv in o) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) { var a = kv.Value as JArr; return a != null ? (a.Count > 0 ? Convert.ToString(a[0]) : "") : Convert.ToString(kv.Value); }
            return "";
        }
    }
}
