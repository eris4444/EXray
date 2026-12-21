using System;
using System.Collections.Generic;
using System.Net;

namespace EXray.Core
{
    /// <summary>One server. Field names are shared with the UI and the data file.</summary>
    public sealed class Server
    {
        public string id = "", sub = "", name = "", proto = "vless", addr = "";
        public int port = 443;
        // credentials
        public string uuid = "", user = "", pass = "", enc = "", flow = "";
        public int aid;
        // transport
        public string net = "raw", htype = "", host = "", path = "", mode = "", extra = "", authority = "", seed = "", fm = "";
        // security
        public string tls = "", sni = "", alpn = "", fp = "", pcs = "", vcn = "", ech = "", pbk = "", sid = "", spx = "", pqv = "";
        public bool insecure;
        // hysteria / tuic
        public string obfs = "", obfsPass = "", ports = "", congestion = "", udpRelay = "";
        public int up, down;
        // wireguard
        public string wgKey = "", wgPub = "", wgPsk = "", wgLocal = "", wgReserved = "";
        public int mtu;
        // shadowsocks plugin, "name;opt=value"
        public string plugin = "";
        // "", "xray" or "singbox"
        public string core = "";
        // complete Xray configuration when proto == "custom"
        public string raw = "";
        // user state
        public bool fav;
        public int ping;          // ms, -1 = failed, 0 = not tested
        public long speed;        // bytes per second
        public string cc = "";    // exit country seen on the last connection

        /// <summary>Identity used to carry ping, favourites and the selection across subscription updates.</summary>
        public string Key()
        {
            return string.Join("|", proto, addr.ToLowerInvariant(), port.ToString(), uuid, user, pass, net, host, path, tls, sni, pbk, sid, wgKey, raw);
        }
        public Server Copy() { return (Server)MemberwiseClone(); }
    }

    public sealed class Subscription
    {
        public string id = "", name = "", url = "", ua = "";
        public bool enabled = true;
        public long updated;               // unix seconds
        public long used, total, expire;   // from the subscription-userinfo header, 0 = no limit
        public bool info;                  // the provider sent that header
        public string web = "", support = "", error = "";
        public int hours;                  // update interval requested by the provider
    }

    public sealed class Rule
    {
        public string id = "", name = "", outbound = "proxy"; // proxy | direct | block
        public string domains = "", ips = "", ports = "", process = "", network = "";
        public bool enabled = true;
    }

    public sealed class Settings
    {
        public string lang = "", theme = "film", accent = "safelight";
        public int port = 20808;
        public bool lan;
        public string lanUser = "", lanPass = "";
        public string mode = "system";      // system | tun | manual
        public string routing = "global";   // global | country | custom
        public string country = "ir";
        public bool blockAds, blockQuic = true, bypassLan = true;
        public int rev;                     // which defaults this file has seen, see Upgrade
        public string domainStrategy = "";
        public List<Rule> rules = new List<Rule>();
        public string remoteDns = "https://1.1.1.1/dns-query", directDns = "";
        public bool ipv6;
        public bool fragment;
        public string fragPackets = "tlshello", fragLength = "100-200", fragDelay = "10-20";
        public bool mux;
        public int muxConcurrency = 8;
        public string fingerprint = "chrome";
        public string tunStack = "mixed";
        public int tunMtu = 1500;
        public string testUrl = "https://www.gstatic.com/generate_204";
        public string speedUrl = "https://speed.cloudflare.com/__down?bytes=50000000";
        public string appMode = "";         // Android: "" every app | only | except
        public List<string> apps = new List<string>(); // package names for appMode
        public bool autostart, startHidden, autoConnect, closeToTray = true, autoSwitch;
        public int subHours = 12;
        public bool checkUpdates = true;
        public bool notify = true;
        public string logLevel = "warning";
        public string selected = "";        // last used server id
        public int sideW;                                               // width of the server list on the home page, 0 = automatic
        public int winW, winH, winX = int.MinValue, winY = int.MinValue;
        public bool winMax;
        public long totalUp, totalDown;

        /// <summary>1.1.1: QUIC is blocked unless someone turns it on. Before that it was off in every file, so nobody had chosen it.</summary>
        public bool Upgrade() { if (rev >= 1) return false; rev = 1; blockQuic = true; return true; }
    }

    public static class Util
    {
        public static string NewId() { return Guid.NewGuid().ToString("N").Substring(0, 12); }
        public static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }

        public static bool IsPrivateHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            string h = host.Trim('[', ']').ToLowerInvariant();
            if (h == "localhost" || h.EndsWith(".localhost") || h.EndsWith(".local") || h.EndsWith(".lan")) return true;
            IPAddress ip;
            if (!IPAddress.TryParse(h, out ip)) return false;
            return IsPrivate(ip);
        }
        public static bool IsPrivate(IPAddress ip)
        {
            if (!ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip)) return true; // newer .NET also counts ::ffff:127.0.0.1, .NET Framework does not: the same answer everywhere
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4) return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
            return (b[0] & 0xfe) == 0xfc || (b[0] == 0xfe && (b[1] & 0xc0) == 0x80);
        }
        public static bool IsIp(string host) { IPAddress ip; return IPAddress.TryParse((host ?? "").Trim('[', ']'), out ip) && ((host ?? "").Contains(".") || (host ?? "").Contains(":")); }

        public static List<string> Split(string s)
        {
            var r = new List<string>();
            foreach (string x in (s ?? "").Split(new[] { ',', '\n', '\r', ';' }, StringSplitOptions.RemoveEmptyEntries))
            { string t = x.Trim(); if (t.Length > 0 && !t.StartsWith("#")) r.Add(t); }
            return r;
        }
        public static string First(params string[] v) { foreach (string s in v) if (!string.IsNullOrEmpty(s)) return s; return ""; }
    }
}
