using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace EXray.Core
{
    /// <summary>Facts about the running environment that the configuration needs.</summary>
    public sealed class RunContext
    {
        public int MixedPort, MetricsPort, SingBoxPort, RelayPort;
        public bool Tun;
        public bool AnswerDns;                                          // answer the DNS questions of the device itself (Android)
        public bool Phone;                                              // Android: the cores may not look up network cards, and sing-box does not find the DNS server
        public string SystemDns = "";                                   // DNS server of the physical network
        public Dictionary<string, string> Pins = new Dictionary<string, string>(); // server id -> certificate SHA-256 read from the server
        public List<int> Spare = new List<int>();                       // free ports for complete configurations
        public int NextPort(int n) { return n < Spare.Count ? Spare[n] : 20010 + n; }

        // Filled in while building: what sing-box has to serve next to Xray.
        public List<Server> SideServers = new List<Server>(); public List<int> SidePorts = new List<int>();
        public void Side(Server s, int port) { SideServers.Add(s); SidePorts.Add(port); }
        public bool Plain;                                              // the server does not encrypt the traffic
    }

    /// <summary>How a server has to be run. New Xray versions refuse some setups that are still common, so those take another path.</summary>
    public sealed class Plan
    {
        public bool SingBox;   // run through sing-box
        public bool Relay;     // unencrypted transport that only Xray speaks: dial it through a local relay
        public bool Pin;       // "allow insecure" on a transport only Xray speaks: pin the certificate the server presents

        /// <summary>VLESS or Trojan without TLS to a public address, which Xray refuses to dial.</summary>
        public static bool Bare(Server s) { return s.tls == "" && (s.proto == "trojan" || (s.proto == "vless" && !VlessEnc(s))) && !Util.IsPrivateHost(s.addr); }
        /// <summary>"Allow insecure", which Xray no longer has.</summary>
        public static bool Blind(Server s) { return s.insecure && s.tls == "tls" && s.pcs == ""; }
        /// <summary>Shadowsocks without encryption, which only sing-box still speaks.</summary>
        public static bool NoCipher(Server s) { return s.proto == "ss" && XrayConfig.SsMethod(s.enc) == "none"; }
        public static bool Unencrypted(Server s) { return NoCipher(s) || (s.tls == "" && (s.proto == "trojan" || s.proto == "socks" || s.proto == "http" || (s.proto == "vless" && !VlessEnc(s)))); }
        static bool VlessEnc(Server s) { return s.enc != "" && s.enc != "none"; }

        public static Plan For(Server s)
        {
            var p = new Plan();
            if (s.proto == "custom") return p;
            if (s.proto == "tuic" || s.proto == "anytls" || s.proto == "hysteria") { p.SingBox = true; return p; }
            if (s.proto == "hysteria2") { p.SingBox = s.pcs == "" && s.core != "xray"; p.Pin = !p.SingBox && s.insecure && s.pcs == ""; return p; }
            if (s.proto == "wireguard") return p;
            if (s.proto == "ss" && (s.plugin != "" || NoCipher(s))) { p.SingBox = true; return p; }

            bool sb = SingBoxCan(s), blind = Blind(s), bare = Bare(s);
            if (s.core == "singbox" && sb) { p.SingBox = true; return p; }
            if (sb && (blind || bare) && s.core != "xray") { p.SingBox = true; return p; }
            p.Pin = blind; p.Relay = bare;
            return p;
        }

        static bool SingBoxCan(Server s)
        {
            // current Xray servers do not accept the REALITY handshake of sing-box
            if (s.tls == "reality" || s.net == "xhttp" || s.net == "kcp" || s.htype != "" || s.fm != "" || s.pqv != "" || s.vcn != "" || s.pcs != "" || s.ech != "") return false;
            if (s.proto == "vless") return (s.enc == "" || s.enc == "none") && (s.flow == "" || s.flow == "xtls-rprx-vision");
            if (s.proto == "ss") return (s.net == "raw" || s.net == "") && s.tls == "";
            if (s.proto == "trojan") return s.flow == "";
            return s.proto == "vmess" || s.proto == "socks" || s.proto == "http";
        }
    }

    public static class XrayConfig
    {
        // ---------- the configuration used while connected ----------
        public static JObj Build(Server s, Settings set, RunContext c)
        {
            if (s.proto == "custom") return CustomConfig.Build(s, set, c, Inbounds(set, c), (JObj)Policy()["system"]);
            Plan plan = Plan.For(s); c.Plain = Plan.Unencrypted(s); if (plan.SingBox) c.Side(s, c.SingBoxPort);
            var inbounds = Inbounds(set, c); var rules = new JArr();
            JObj proxy = plan.SingBox ? SocksTo(c.SingBoxPort, "proxy") : Outbound(s, set, "proxy", plan.Relay ? c.RelayPort : 0, Pin(c, s), c.Tun);
            if (plan.Relay && !plan.SingBox)
            {
                inbounds.Add(Relay(s, c.RelayPort, "relay"));
                rules.Add(new JObj { { "type", "field" }, { "inboundTag", JArr.Of("relay") }, { "outboundTag", "direct" } });
            }
            var outs = JArr.Of(proxy, Direct(), Block()); if (c.AnswerDns) { rules.Add(DnsRule("in")); outs.Add(DnsOut()); }
            rules.AddRange(Rules(set));
            return new JObj
            {
                { "log", new JObj { { "loglevel", set.logLevel } } },
                { "dns", Dns(s, set, c) },
                { "inbounds", inbounds },
                { "outbounds", outs },
                { "routing", new JObj { { "domainStrategy", Strategy(set) }, { "rules", rules } } },
                { "stats", new JObj() },
                { "metrics", new JObj { { "tag", "metrics" }, { "listen", "127.0.0.1:" + c.MetricsPort } } },
                { "policy", Policy() }
            };
        }

        static string Pin(RunContext c, Server s) { string v; return c.Pins.TryGetValue(s.id, out v) ? v : ""; }
        static JObj Policy()
        {
            return new JObj { { "system", new JObj { { "statsInboundUplink", true }, { "statsInboundDownlink", true }, { "statsOutboundUplink", true }, { "statsOutboundDownlink", true } } } };
        }
        static JObj Direct() { return new JObj { { "tag", "direct" }, { "protocol", "freedom" }, { "settings", new JObj() } }; }
        static JObj Block() { return new JObj { { "tag", "block" }, { "protocol", "blackhole" }, { "settings", new JObj() } }; }
        /// <summary>A phone sends its DNS questions to an address that does not exist. They are answered by the "dns" section.</summary>
        public const string DnsTag = "exray-dns";
        public static JObj DnsOut() { return new JObj { { "tag", DnsTag }, { "protocol", "dns" }, { "settings", new JObj() } }; }
        public static JObj DnsRule(string inbound) { return new JObj { { "type", "field" }, { "inboundTag", JArr.Of(inbound) }, { "port", "53" }, { "outboundTag", DnsTag } }; }
        static JObj SocksTo(int port, string tag)
        {
            return new JObj { { "tag", tag }, { "protocol", "socks" }, { "settings", new JObj { { "servers", JArr.Of(new JObj { { "address", "127.0.0.1" }, { "port", port } }) } } } };
        }
        public static JObj Relay(Server s, int port, string tag)
        {
            return new JObj
            {
                { "tag", tag }, { "listen", "127.0.0.1" }, { "port", port }, { "protocol", "dokodemo-door" },
                { "settings", new JObj { { "address", s.addr }, { "port", s.port }, { "network", "tcp,udp" } } }
            };
        }

        static JArr Inbounds(Settings set, RunContext c)
        {
            var a = JArr.Of(Mixed("in", "127.0.0.1", c.MixedPort, "", ""));
            if (set.lan) a.Add(Mixed("lan", "0.0.0.0", LanPort(c.MixedPort), set.lanUser, set.lanPass));
            return a;
        }
        /// <summary>Other devices use their own port, so a password there never gets in the way of this computer.</summary>
        public static int LanPort(int mixed) { return mixed < 65535 ? mixed + 1 : mixed - 1; }
        static JObj Mixed(string tag, string listen, int port, string user, string pass)
        {
            var st = new JObj { { "auth", user != "" ? "password" : "noauth" }, { "udp", true } };
            if (user != "") st["accounts"] = JArr.Of(new JObj { { "user", user }, { "pass", pass } });
            return new JObj
            {
                { "tag", tag }, { "listen", listen }, { "port", port }, { "protocol", "mixed" }, { "settings", st },
                { "sniffing", new JObj { { "enabled", true }, { "destOverride", JArr.Of("http", "tls", "quic") }, { "routeOnly", true } } }
            };
        }

        // ---------- routing ----------
        static string Strategy(Settings set)
        {
            if (set.domainStrategy != "") return set.domainStrategy;
            return set.routing == "country" ? "IPIfNonMatch" : "AsIs";
        }
        static JArr CountryDomains(string cc)
        {
            cc = cc.ToLowerInvariant();
            switch (cc)
            {
                case "ir": return JArr.Of("geosite:category-ir", "domain:ir");
                case "cn": return JArr.Of("geosite:cn", "domain:cn");
                case "ru": return JArr.Of("geosite:category-ru", "domain:ru", "domain:su", "domain:xn--p1ai");
                default: return JArr.Of("domain:" + (cc == "gb" ? "uk" : cc));
            }
        }
        static JArr Rules(Settings set)
        {
            var r = new JArr
            {
                new JObj { { "type", "field" }, { "inboundTag", JArr.Of("dns-direct") }, { "outboundTag", "direct" } },
                new JObj { { "type", "field" }, { "inboundTag", JArr.Of("dns-remote") }, { "outboundTag", "proxy" } }
            };
            if (set.blockQuic) r.Add(new JObj { { "type", "field" }, { "network", "udp" }, { "port", "443" }, { "outboundTag", "block" } });
            if (set.routing != "global") foreach (Rule u in set.rules) r.AddRange(UserRule(u));
            if (set.blockAds) r.Add(new JObj { { "type", "field" }, { "domain", JArr.Of("geosite:category-ads-all") }, { "outboundTag", "block" } });
            if (set.bypassLan)
            {
                r.Add(new JObj { { "type", "field" }, { "domain", JArr.Of("geosite:private") }, { "outboundTag", "direct" } });
                r.Add(new JObj { { "type", "field" }, { "ip", JArr.Of("geoip:private") }, { "outboundTag", "direct" } });
            }
            if (set.routing == "country")
            {
                r.Add(new JObj { { "type", "field" }, { "domain", CountryDomains(set.country) }, { "outboundTag", "direct" } });
                r.Add(new JObj { { "type", "field" }, { "ip", JArr.Of("geoip:" + set.country.ToLowerInvariant()) }, { "outboundTag", "direct" } });
            }
            r.Add(new JObj { { "type", "field" }, { "network", "tcp,udp" }, { "outboundTag", "proxy" } });
            return r;
        }
        /// <summary>Domains and IPs in one rule mean "either", while Xray joins them with "and", so they become separate rules.</summary>
        static IEnumerable<object> UserRule(Rule u)
        {
            if (!u.enabled) yield break;
#if ANDROID
            if (Util.Split(u.process).Count > 0) yield break; // from a Windows backup: without its programs the rule would catch everything
#endif
            string target = u.outbound == "direct" || u.outbound == "block" ? u.outbound : "proxy";
            List<string> d = Util.Split(u.domains), ip = Util.Split(u.ips), pr = Util.Split(u.process);
            string ports = string.Join(",", Util.Split(u.ports));
            Func<JObj> b = () =>
            {
                var o = new JObj { { "type", "field" }, { "outboundTag", target } };
                if (ports != "") o["port"] = ports;
                if (u.network == "tcp" || u.network == "udp") o["network"] = u.network;
                if (pr.Count > 0) o["process"] = new JArr(pr);
                return o;
            };
            if (d.Count > 0) { JObj o = b(); o["domain"] = new JArr(d.Select(DomainPattern)); yield return o; }
            if (ip.Count > 0) { JObj o = b(); o["ip"] = new JArr(ip); yield return o; }
            if (d.Count == 0 && ip.Count == 0 && (ports != "" || pr.Count > 0 || u.network == "tcp" || u.network == "udp")) yield return b();
        }
        /// <summary>A plain "example.com" should also cover its subdomains.</summary>
        static string DomainPattern(string d)
        {
            if (d.IndexOf(':') > 0) return d;
            if (d.StartsWith("*.")) d = d.Substring(2);
            return d.Contains(".") ? "domain:" + d.TrimStart('.') : "keyword:" + d;
        }

        // ---------- DNS ----------
        static JObj Dns(Server s, Settings set, RunContext c)
        {
            string direct = Util.First(set.directDns, c.Tun ? Util.First(c.SystemDns, "8.8.8.8") : "localhost");
            var servers = new JArr();
            if (!Util.IsIp(s.addr) && s.addr != "") servers.Add(DirectDns(direct, JArr.Of("full:" + s.addr)));
            if (set.routing == "country") servers.Add(DirectDns(direct, CountryDomains(set.country)));
            servers.Add(new JObj { { "tag", "dns-remote" }, { "address", Util.First(set.remoteDns, "https://1.1.1.1/dns-query") } });
            return new JObj { { "servers", servers }, { "queryStrategy", set.ipv6 ? "UseIP" : "UseIPv4" } };
        }
        static JObj DirectDns(string address, JArr domains)
        {
            return new JObj { { "tag", "dns-direct" }, { "address", address }, { "domains", domains }, { "skipFallback", true } };
        }

        // ---------- one server as an Xray outbound ----------
        public static JObj Outbound(Server s, Settings set, string tag, int relayPort, string pin, bool resolveInside)
        {
            string addr = relayPort > 0 ? "127.0.0.1" : s.addr; int port = relayPort > 0 ? relayPort : s.port;
            var o = new JObj { { "tag", tag } };
            switch (s.proto)
            {
                case "vless": case "vmess":
                    var user = new JObj { { "id", s.uuid } };
                    if (s.proto == "vless") { user["encryption"] = Util.First(s.enc, "none"); if (s.flow != "") user["flow"] = s.flow; }
                    else { user["security"] = Util.First(s.enc, "auto"); if (s.aid > 0) user["alterId"] = s.aid; }
                    o["protocol"] = s.proto;
                    o["settings"] = new JObj { { "vnext", JArr.Of(new JObj { { "address", addr }, { "port", port }, { "users", JArr.Of(user) } }) } };
                    break;
                case "trojan":
                    var t = new JObj { { "address", addr }, { "port", port }, { "password", s.pass } };
                    if (s.flow != "") t["flow"] = s.flow;
                    o["protocol"] = "trojan"; o["settings"] = new JObj { { "servers", JArr.Of(t) } };
                    break;
                case "ss":
                    o["protocol"] = "shadowsocks";
                    o["settings"] = new JObj { { "servers", JArr.Of(new JObj { { "address", addr }, { "port", port }, { "method", SsMethod(s.enc) }, { "password", s.pass } }) } };
                    break;
                case "socks": case "http":
                    var h = new JObj { { "address", addr }, { "port", port } };
                    if (s.user != "") h["users"] = JArr.Of(new JObj { { "user", s.user }, { "pass", s.pass } });
                    o["protocol"] = s.proto; o["settings"] = new JObj { { "servers", JArr.Of(h) } };
                    break;
                case "wireguard":
                    var peer = new JObj { { "publicKey", s.wgPub }, { "endpoint", (addr.Contains(":") ? "[" + addr + "]" : addr) + ":" + port } };
                    if (s.wgPsk != "") peer["preSharedKey"] = s.wgPsk;
                    var wg = new JObj { { "secretKey", s.wgKey }, { "address", new JArr(WgAddresses(s.wgLocal)) }, { "peers", JArr.Of(peer) }, { "mtu", s.mtu > 0 ? s.mtu : 1280 }, { "noKernelTun", true } };
                    JArr res = Reserved(s.wgReserved); if (res != null) wg["reserved"] = res;
                    o["protocol"] = "wireguard"; o["settings"] = wg;
                    if (resolveInside) o["streamSettings"] = new JObj { { "sockopt", new JObj { { "domainStrategy", "UseIP" } } } };
                    return o;
                case "hysteria2":
                    o["protocol"] = "hysteria"; o["settings"] = new JObj { { "version", 2 }, { "address", addr }, { "port", port } };
                    break;
                default: throw new FormatException("\"" + s.proto + "\" cannot run on Xray");
            }
            o["streamSettings"] = Stream(s, set, pin, resolveInside);
            bool muxable = set.mux && s.flow == "" && (s.net == "raw" || s.net == "ws" || s.net == "httpupgrade") && (s.proto == "vless" || s.proto == "vmess" || s.proto == "trojan" || s.proto == "ss");
            if (muxable) o["mux"] = new JObj { { "enabled", true }, { "concurrency", Math.Max(1, Math.Min(1024, set.muxConcurrency)) }, { "xudpConcurrency", 16 }, { "xudpProxyUDP443", "reject" } };
            return o;
        }

        public static string SsMethod(string m)
        {
            switch ((m ?? "").ToLowerInvariant())
            {
                case "aead_aes_128_gcm": return "aes-128-gcm";
                case "aead_aes_256_gcm": return "aes-256-gcm";
                case "aead_chacha20_poly1305": case "chacha20-poly1305": return "chacha20-ietf-poly1305";
                case "xchacha20-poly1305": return "xchacha20-ietf-poly1305";
                case "plain": return "none";
                default: return (m ?? "").ToLowerInvariant();
            }
        }
        static IEnumerable<string> WgAddresses(string v)
        {
            List<string> l = Util.Split(v); if (l.Count == 0) l.Add("172.16.0.2");
            return l.Select(x => x.Contains("/") ? x : x + (x.Contains(":") ? "/128" : "/32"));
        }
        public static JArr Reserved(string v)
        {
            v = (v ?? "").Trim().Trim('[', ']'); if (v == "") return null;
            var parts = Util.Split(v); var a = new JArr(); byte b;
            if (parts.Count == 3 && parts.All(x => byte.TryParse(x, out b))) { foreach (string x in parts) a.Add((long)byte.Parse(x)); return a; }
            byte[] raw = ShareLinks.B64Bytes(v); if (raw == null || raw.Length != 3) return null;
            foreach (byte x in raw) a.Add((long)x);
            return a;
        }

        public static string Sni(Server s)
        {
            if (s.sni != "") return s.sni;
            string h = s.host.Split(',')[0].Trim();
            if (h != "" && !Util.IsIp(h)) { int c = h.IndexOf(':'); return c > 0 ? h.Substring(0, c) : h; }
            return Util.IsIp(s.addr) ? "" : s.addr;
        }
        /// <summary>The name for HTTP requests. An IPv6 address needs brackets there.</summary>
        public static string HostOf(Server s) { return Util.First(s.host, s.tls != "" ? s.sni : "", s.addr.Contains(":") && s.addr[0] != '[' ? "[" + s.addr + "]" : s.addr); }

        static JObj Stream(Server s, Settings set, string pin, bool resolveInside)
        {
            bool hy = s.proto == "hysteria2"; string net = hy ? "hysteria" : Util.First(s.net, "raw");
            var o = new JObj { { "network", net }, { "security", s.tls == "" ? "none" : s.tls } };
            var udpMasks = new JArr(); var tcpMasks = new JArr(); JObj quic = null;
            switch (net)
            {
                case "raw":
                    if (s.htype == "http")
                    {
                        var req = new JObj { { "version", "1.1" }, { "method", "GET" }, { "path", new JArr(Util.Split(Util.First(s.path, "/"))) } };
                        req["headers"] = new JObj { { "Host", new JArr(Util.Split(HostOf(s))) }, { "User-Agent", JArr.Of("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36") }, { "Accept-Encoding", JArr.Of("gzip, deflate") }, { "Connection", JArr.Of("keep-alive") }, { "Pragma", "no-cache" } };
                        o["rawSettings"] = new JObj { { "header", new JObj { { "type", "http" }, { "request", req } } } };
                    }
                    break;
                case "ws": o["wsSettings"] = new JObj { { "path", Util.First(s.path, "/") }, { "host", HostOf(s) } }; break;
                case "httpupgrade": o["httpupgradeSettings"] = new JObj { { "path", Util.First(s.path, "/") }, { "host", HostOf(s) } }; break;
                case "grpc":
                    var g = new JObj { { "serviceName", s.path }, { "multiMode", s.mode == "multi" } };
                    if (s.authority != "") g["authority"] = s.authority;
                    o["grpcSettings"] = g; break;
                case "xhttp":
                    var x = new JObj { { "path", Util.First(s.path, "/") }, { "host", HostOf(s) }, { "mode", Util.First(s.mode, "auto") } };
                    if (s.extra != "") { object e; if (Json.TryParse(s.extra, out e) && e is JObj) x["extra"] = e; }
                    o["xhttpSettings"] = x; break;
                case "kcp":
                    o["kcpSettings"] = new JObj();
                    if (s.htype != "") udpMasks.Add(new JObj { { "type", "mkcp-legacy" }, { "settings", new JObj { { "header", s.htype } } } });
                    udpMasks.Add(new JObj { { "type", "mkcp-legacy" }, { "settings", s.seed != "" ? new JObj { { "value", s.seed } } : new JObj() } });
                    break;
                case "hysteria":
                    o["hysteriaSettings"] = new JObj { { "version", 2 }, { "auth", s.pass } };
                    if (s.obfs == "salamander") udpMasks.Add(new JObj { { "type", "salamander" }, { "settings", new JObj { { "password", s.obfsPass } } } });
                    if (s.ports != "") udpMasks.Add(new JObj { { "type", "udphop" }, { "settings", new JObj { { "mode", "intervalRemote" }, { "interval", 30 }, { "remotePorts", s.ports } } } });
                    if (s.up > 0 || s.down > 0) quic = new JObj { { "congestion", "brutal" }, { "brutalUp", s.up + " mbps" }, { "brutalDown", s.down + " mbps" } };
                    break;
            }
            string fp = Util.First(s.fp, set.fingerprint, "chrome");
            if (s.tls == "tls")
            {
                var t = new JObj(); string sni = Sni(s); if (sni != "") t["serverName"] = sni;
                if (!hy) t["fingerprint"] = fp;
                if (s.alpn != "") t["alpn"] = new JArr(Util.Split(s.alpn)); else if (hy) t["alpn"] = JArr.Of("h3");
                string p = Util.First(s.pcs, pin); if (p != "") t["pinnedPeerCertSha256"] = p.Replace("~", ",");
                if (s.vcn != "") t["verifyPeerCertByName"] = s.vcn;
                if (s.ech != "") t["echConfigList"] = s.ech;
                o["tlsSettings"] = t;
            }
            else if (s.tls == "reality")
            {
                var r = new JObj { { "serverName", Sni(s) }, { "fingerprint", fp }, { "publicKey", s.pbk }, { "shortId", s.sid }, { "spiderX", s.spx } };
                if (s.pqv != "") r["mldsa65Verify"] = s.pqv;
                o["realitySettings"] = r;
            }
            object fm;
            if (s.fm != "" && Json.TryParse(s.fm, out fm) && fm is JObj) o["finalmask"] = fm;
            else
            {
                if (set.fragment && s.tls != "" && net != "kcp" && !hy)
                    tcpMasks.Add(new JObj { { "type", "fragment" }, { "settings", new JObj { { "packets", Util.First(set.fragPackets, "tlshello") }, { "length", Util.First(set.fragLength, "100-200") }, { "delay", Util.First(set.fragDelay, "10-20") } } } });
                var m = new JObj(); if (tcpMasks.Count > 0) m["tcp"] = tcpMasks; if (udpMasks.Count > 0) m["udp"] = udpMasks; if (quic != null) m["quicParams"] = quic;
                if (m.Count > 0) o["finalmask"] = m;
            }
            if (resolveInside && !Util.IsIp(s.addr)) o["sockopt"] = new JObj { { "domainStrategy", "UseIP" } };
            return o;
        }

        /// <summary>The local inbound tag of a generated configuration, used to count all traffic of complete configs.</summary>
        public static string InboundTag(JObj config)
        {
            JArr a = config.Arr("inbounds"); return a != null && a.Count > 0 && a[0] is JObj ? ((JObj)a[0]).Str("tag") : "in";
        }

        // ---------- many servers at once, for latency tests ----------
        public static JObj BuildTest(IList<Server> list, IList<int> ports, IList<int> relays, Settings set, RunContext c)
        {
            JArr ins = new JArr(), outs = new JArr(), rules = new JArr(), dns = new JArr();
            string direct = Util.First(set.directDns, c.Tun ? Util.First(c.SystemDns, "8.8.8.8") : "localhost");
            for (int i = 0; i < list.Count; i++)
            {
                Server s = list[i]; Plan p = Plan.For(s); string t = i.ToString(CultureInfo.InvariantCulture);
                ins.Add(new JObj { { "tag", "i" + t }, { "listen", "127.0.0.1" }, { "port", ports[i] }, { "protocol", "mixed" }, { "settings", new JObj { { "auth", "noauth" }, { "udp", false } } } });
                if (p.Relay) { ins.Add(Relay(s, relays[i], "r" + t)); rules.Add(new JObj { { "type", "field" }, { "inboundTag", JArr.Of("r" + t) }, { "outboundTag", "direct" } }); }
                outs.Add(Outbound(s, set, "o" + t, p.Relay ? relays[i] : 0, Pin(c, s), c.Tun));
                rules.Add(new JObj { { "type", "field" }, { "inboundTag", JArr.Of("i" + t) }, { "outboundTag", "o" + t } });
            }
            outs.Add(Direct());
            rules.Insert(0, new JObj { { "type", "field" }, { "inboundTag", JArr.Of("dns-direct") }, { "outboundTag", "direct" } });
            dns.Add(new JObj { { "tag", "dns-direct" }, { "address", direct } });
            return new JObj
            {
                { "log", new JObj { { "loglevel", "error" }, { "access", "none" } } }, { "dns", new JObj { { "servers", dns }, { "queryStrategy", set.ipv6 ? "UseIP" : "UseIPv4" } } },
                { "inbounds", ins }, { "outbounds", outs }, { "routing", new JObj { { "domainStrategy", "AsIs" }, { "rules", rules } } }
            };
        }
    }
}
