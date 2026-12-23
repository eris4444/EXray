using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace EXray.Core
{
    /// <summary>Configurations for sing-box: protocols Xray does not speak, and the TUN adapter.</summary>
    public static class SingBoxConfig
    {
        static JObj Log(string level) { return new JObj { { "level", level == "none" ? "panic" : level == "warning" ? "warn" : level }, { "timestamp", false } }; }

        static JObj Resolver(Settings set, RunContext c)
        {
            string ip = Util.IsIp(set.directDns) ? set.directDns : c.Tun || c.Phone ? Util.First(c.SystemDns, "8.8.8.8") : "";
            return ip == "" ? new JObj { { "type", "local" }, { "tag", "local" } } : new JObj { { "type", "udp" }, { "tag", "local" }, { "server", ip } };
        }

        /// <summary>One local SOCKS/HTTP port per server.</summary>
        public static JObj Build(IList<Server> list, IList<int> ports, Settings set, RunContext c, string level)
        {
            JArr ins = new JArr(), outs = new JArr(), rules = new JArr();
            for (int i = 0; i < list.Count; i++)
            {
                string t = i.ToString(CultureInfo.InvariantCulture);
                ins.Add(new JObj { { "type", "mixed" }, { "tag", "i" + t }, { "listen", "127.0.0.1" }, { "listen_port", ports[i] } });
                outs.Add(Outbound(list[i], set, "o" + t));
                rules.Add(new JObj { { "inbound", JArr.Of("i" + t) }, { "outbound", "o" + t } });
            }
            outs.Add(new JObj { { "type", "direct" }, { "tag", "direct" } });
            return new JObj
            {
                { "log", Log(level) },
                { "dns", new JObj { { "servers", JArr.Of(Resolver(set, c)) }, { "final", "local" }, { "strategy", set.ipv6 ? "prefer_ipv4" : "ipv4_only" } } },
                { "inbounds", ins }, { "outbounds", outs },
                { "route", new JObj { { "rules", rules }, { "final", "direct" }, { "auto_detect_interface", !c.Phone }, { "default_domain_resolver", "local" } } }
            };
        }

        public static JObj Outbound(Server s, Settings set, string tag)
        {
            var o = new JObj { { "type", s.proto }, { "tag", tag }, { "server", s.addr }, { "server_port", s.port } };
            bool quic = false;
            switch (s.proto)
            {
                case "hysteria2":
                    quic = true; o["password"] = s.pass; Hop(o, s);
                    if (s.up > 0) o["up_mbps"] = s.up;
                    if (s.down > 0) o["down_mbps"] = s.down;
                    if (s.obfs != "") o["obfs"] = new JObj { { "type", s.obfs }, { "password", s.obfsPass } };
                    break;
                case "hysteria":
                    quic = true; o["up_mbps"] = s.up > 0 ? s.up : 20; o["down_mbps"] = s.down > 0 ? s.down : 100; Hop(o, s);
                    if (s.pass != "") o["auth_str"] = s.pass;
                    if (s.obfsPass != "") o["obfs"] = s.obfsPass;
                    break;
                case "tuic":
                    quic = true; o["uuid"] = s.uuid; o["password"] = s.pass; o["congestion_control"] = Util.First(s.congestion, "bbr");
                    if (s.udpRelay == "native" || s.udpRelay == "quic") o["udp_relay_mode"] = s.udpRelay;
                    break;
                case "anytls": o["password"] = s.pass; break;
                case "ss":
                    o["type"] = "shadowsocks"; o["method"] = XrayConfig.SsMethod(s.enc); o["password"] = s.pass;
                    if (s.plugin != "")
                    {
                        int i = s.plugin.IndexOf(';'); string n = i < 0 ? s.plugin : s.plugin.Substring(0, i);
                        if (n == "simple-obfs" || n == "obfs") n = "obfs-local";
                        if (n != "obfs-local" && n != "v2ray-plugin") throw new FormatException("Unsupported Shadowsocks plugin \"" + n + "\"");
                        o["plugin"] = n; o["plugin_opts"] = i < 0 ? "" : s.plugin.Substring(i + 1);
                    }
                    return o;
                case "vless":
                    o["uuid"] = s.uuid; o["packet_encoding"] = "xudp"; if (s.flow != "") o["flow"] = s.flow; break;
                case "vmess":
                    // "auto" means no body encryption over TLS here, which Xray servers refuse
                    o["uuid"] = s.uuid; o["security"] = s.enc == "" || s.enc == "auto" ? "aes-128-gcm" : s.enc; o["alter_id"] = s.aid; o["packet_encoding"] = "xudp"; break;
                case "trojan": o["password"] = s.pass; break;
                case "socks": case "http":
                    if (s.user != "") { o["username"] = s.user; o["password"] = s.pass; }
                    break;
                default: throw new FormatException("\"" + s.proto + "\" cannot run on sing-box");
            }
            if (s.tls != "") o["tls"] = Tls(s, set, quic);
            JObj tr = Transport(s); if (tr != null) o["transport"] = tr;
            return o;
        }

        static void Hop(JObj o, Server s)
        {
            if (s.ports == "") return;
            o["server_ports"] = new JArr(Util.Split(s.ports).Select(x => x.Contains("-") ? x.Replace('-', ':') : x.Contains(":") ? x : x + ":" + x));
        }

        static JObj Tls(Server s, Settings set, bool quic)
        {
            var t = new JObj { { "enabled", true } }; string sni = XrayConfig.Sni(s);
            if (sni != "") t["server_name"] = sni;
            // without a name there is nothing to verify the certificate against
            if (s.insecure) t["insecure"] = true;
            if (s.alpn != "") t["alpn"] = new JArr(Util.Split(s.alpn)); else if (quic && s.proto != "hysteria") t["alpn"] = JArr.Of("h3");
            if (!quic) t["utls"] = new JObj { { "enabled", true }, { "fingerprint", SbPrint(Util.First(s.fp, set.fingerprint, "chrome")) } };
            if (s.tls == "reality") t["reality"] = new JObj { { "enabled", true }, { "public_key", s.pbk }, { "short_id", s.sid } };
            return t;
        }
        static string SbPrint(string fp)
        {
            string[] ok = { "chrome", "firefox", "edge", "safari", "360", "qq", "ios", "android", "random", "randomized" };
            return ok.Contains(fp) ? fp : "chrome";
        }

        /// <summary>Without this sing-box introduces itself as a Go program, which some CDNs turn away.</summary>
        public const string Browser = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36";

        static JObj Transport(Server s)
        {
            string host = XrayConfig.HostOf(s), path = Util.First(s.path, "/");
            switch (s.net)
            {
                case "ws":
                    int ed = 0; int q = path.IndexOf('?');
                    if (q >= 0)
                    {
                        var keep = new List<string>();
                        foreach (string kv in path.Substring(q + 1).Split('&')) if (!(kv.StartsWith("ed=") && int.TryParse(kv.Substring(3), out ed))) keep.Add(kv);
                        path = path.Substring(0, q) + (keep.Count > 0 ? "?" + string.Join("&", keep) : "");
                    }
                    var w = new JObj { { "type", "ws" }, { "path", path }, { "headers", new JObj { { "Host", host }, { "User-Agent", Browser } } } };
                    if (ed > 0) { w["max_early_data"] = ed; w["early_data_header_name"] = "Sec-WebSocket-Protocol"; }
                    return w;
                case "httpupgrade": return new JObj { { "type", "httpupgrade" }, { "host", host }, { "path", path }, { "headers", new JObj { { "User-Agent", Browser } } } };
                case "grpc": return new JObj { { "type", "grpc" }, { "service_name", s.path } };
                default: return null;
            }
        }

        // ---------- TUN ----------
        public const string TunName = "EXray";
        /// <summary>Sends all system traffic into the local Xray port. It does not depend on the selected server, so switching servers never drops the adapter.</summary>
        public static JObj Tun(Settings set, RunContext c, IEnumerable<string> ownExecutables)
        {
            var dnsServers = JArr.Of(Resolver(set, new RunContext { Tun = true, SystemDns = c.SystemDns }), RemoteDns(set.remoteDns));
            var dnsRules = new JArr();
            if (set.routing == "country") dnsRules.Add(new JObj { { "domain_suffix", JArr.Of(set.country.ToLowerInvariant() == "gb" ? "uk" : set.country.ToLowerInvariant()) }, { "server", "local" } });
            var rules = new JArr
            {
                new JObj { { "process_path", new JArr(ownExecutables) }, { "outbound", "direct" } },
                new JObj { { "action", "sniff" } },
                new JObj { { "type", "logical" }, { "mode", "or" }, { "rules", JArr.Of(new JObj { { "protocol", "dns" } }, new JObj { { "port", 53 } }) }, { "action", "hijack-dns" } }
            };
            if (set.bypassLan) rules.Add(new JObj { { "ip_is_private", true }, { "outbound", "direct" } });
            // Xray only sees sing-box as the sender, so rules for programs have to be decided here.
            if (set.routing != "global")
                foreach (Rule r in set.rules.Where(x => x.enabled && x.outbound != "proxy"))
                {
                    List<string> names = Util.Split(r.process); if (names.Count == 0 || Util.Split(r.domains).Count + Util.Split(r.ips).Count > 0) continue;
                    var o = new JObj { { "process_name", new JArr(names.Select(Exe)) } };
                    if (r.network == "tcp" || r.network == "udp") o["network"] = r.network;
                    AddPorts(o, r.ports);
                    if (r.outbound == "block") o["action"] = "reject"; else o["outbound"] = "direct";
                    rules.Add(o);
                }
            if (set.blockQuic) rules.Insert(1, NoQuic(set));
            if (!set.ipv6) rules.Insert(1, NoIpv6(set));
            return new JObj
            {
                { "log", Log("warning") },
                { "dns", new JObj { { "servers", dnsServers }, { "rules", dnsRules }, { "final", "remote" }, { "strategy", set.ipv6 ? "prefer_ipv4" : "ipv4_only" } } },
                { "inbounds", JArr.Of(new JObj
                    {
                        { "type", "tun" }, { "tag", "tun" }, { "interface_name", TunName }, { "address", JArr.Of("172.19.0.1/30", "fdfe:dcba:9876::1/126") },
                        { "mtu", Math.Max(1280, Math.Min(9000, set.tunMtu)) }, { "auto_route", true }, { "strict_route", true }, { "stack", set.tunStack == "system" || set.tunStack == "gvisor" ? set.tunStack : "mixed" }
                    }) },
                { "outbounds", JArr.Of(new JObj { { "type", "socks" }, { "tag", "proxy" }, { "server", "127.0.0.1" }, { "server_port", c.MixedPort }, { "version", "5" } }, new JObj { { "type", "direct" }, { "tag", "direct" } }) },
                { "route", new JObj { { "rules", rules }, { "final", "proxy" }, { "auto_detect_interface", true }, { "default_domain_resolver", "local" } } }
            };
        }

        /// <summary>
        /// Refuses QUIC before anything is read from the connection. Only there does sing-box answer "port unreachable", which lets
        /// programs give up on QUIC at once (if the Windows firewall passes the answer on); later it would just fall silent. The local network and programs sent past the server keep it.
        /// </summary>
        static JObj NoQuic(Settings set)
        {
            var all = JArr.Of(new JObj { { "network", "udp" }, { "port", 443 } }); if (set.bypassLan) all.Add(new JObj { { "ip_is_private", true }, { "invert", true } });
            var past = set.routing == "global" ? new List<string>() : set.rules.Where(x => x.enabled && x.outbound == "direct" && x.network != "tcp" && Util.Split(x.domains).Count + Util.Split(x.ips).Count == 0).SelectMany(x => Util.Split(x.process)).ToList();
            if (past.Count > 0) all.Add(new JObj { { "process_name", new JArr(past.Select(Exe)) }, { "invert", true } });
            return new JObj { { "type", "logical" }, { "mode", "and" }, { "rules", all }, { "action", "reject" }, { "no_drop", true } };
        }
        /// <summary>Program names as the system shows them: with ".exe" on Windows, without on Linux (a rule from a Windows backup still works there).</summary>
        /// <summary>
        /// Refuses IPv6 before anything is read from the connection, so the program is told "refused" and takes the IPv4 address. Reading first means
        /// accepting first: a browser that finds IPv6 addresses with its own secure DNS then keeps that connection and shows "The connection was reset".
        /// Names (port 53) are answered further on, and the local network keeps IPv6.
        /// </summary>
        static JObj NoIpv6(Settings set)
        {
            var all = JArr.Of(new JObj { { "ip_version", 6 } }, new JObj { { "port", 53 }, { "invert", true } }); if (set.bypassLan) all.Add(new JObj { { "ip_is_private", true }, { "invert", true } });
            return new JObj { { "type", "logical" }, { "mode", "and" }, { "rules", all }, { "action", "reject" }, { "no_drop", true } };
        }
        static object Exe(string name)
        {
            bool exe = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase); if (Path.DirectorySeparatorChar == '/') return exe ? name.Substring(0, name.Length - 4) : name;
            return exe ? name : name + ".exe";
        }

        static void AddPorts(JObj o, string ports)
        {
            JArr single = new JArr(), range = new JArr(); int p;
            foreach (string x in Util.Split(ports)) { if (int.TryParse(x, out p)) single.Add(p); else if (x.Contains("-")) range.Add(x.Replace('-', ':')); }
            if (single.Count > 0) o["port"] = single;
            if (range.Count > 0) o["port_range"] = range;
        }

        static JObj RemoteDns(string v)
        {
            v = Util.First(v, "https://1.1.1.1/dns-query").Trim(); Uri u;
            var o = new JObj { { "tag", "remote" }, { "detour", "proxy" } };
            if (v.Contains("://") && Uri.TryCreate(v.Replace("+local", ""), UriKind.Absolute, out u))
            {
                string type = u.Scheme == "https" || u.Scheme == "h2" ? "https" : u.Scheme == "tls" ? "tls" : u.Scheme == "tcp" ? "tcp" : "udp";
                o["type"] = type; o["server"] = u.Host.Trim('[', ']');
                if (u.Port > 0 && !u.IsDefaultPort) o["server_port"] = u.Port;
                if (type == "https" && u.AbsolutePath != "/" && u.AbsolutePath != "/dns-query") o["path"] = u.AbsolutePath;
                if (!Util.IsIp(u.Host)) o["domain_resolver"] = "local";
                return o;
            }
            o["type"] = "tcp"; o["server"] = Util.IsIp(v) ? v : "1.1.1.1";
            return o;
        }
    }
}
