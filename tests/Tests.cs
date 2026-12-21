using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EXray.Core;
using EXray.Sys;

static class Tests
{
    static int passed, failed;
    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) { passed++; return; }
        failed++; Console.ForegroundColor = ConsoleColor.Red; Console.WriteLine("FAIL " + name + (detail == "" ? "" : "  ->  " + detail)); Console.ResetColor();
    }
    static void Eq(string name, object want, object got) { Check(name, Equals(want, got), "wanted [" + want + "] got [" + got + "]"); }
    static void Throws(string name, Action a)
    {
        try { a(); Check(name, false, "no error"); } catch (FormatException e) { Check(name, e.Message.Length > 5); } catch (JsonException) { Check(name, true); } catch (Exception e) { Check(name, false, e.GetType().Name + " " + e.Message); }
    }

    static int Main(string[] a)
    {
        Console.OutputEncoding = Encoding.UTF8; ThreadPool.SetMinThreads(64, 64);
        string mode = a.Length > 0 ? a[0] : "unit";
        if (mode == "unit" || mode == "all") foreach (var m in typeof(Tests).GetMethods(BindingFlags.NonPublic | BindingFlags.Static).Where(x => x.Name.StartsWith("T_")))
                try { m.Invoke(null, null); } catch (TargetInvocationException e) { Check(m.Name, false, e.InnerException.ToString()); }
        if (mode == "e2e" || mode == "all") E2E.Run(a[1], Check).GetAwaiter().GetResult();
        Console.WriteLine(passed + " passed, " + failed + " failed"); return failed == 0 ? 0 : 1;
    }

#if LINUX
    // ---------- Linux: the program behind a local connection, for the activity list ----------
    static void T_ProcessByPort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start();
        using (var c = new System.Net.Sockets.TcpClient())
        {
            c.Connect(IPAddress.Loopback, ((IPEndPoint)l.LocalEndpoint).Port); int port = ((IPEndPoint)c.Client.LocalEndPoint).Port; string me = File.ReadAllText("/proc/self/comm").Trim();
            Eq("program behind a port", me, Net.ProcessByPort(port)); Thread.Sleep(300); Eq("asked again", me, Net.ProcessByPort(port));
        }
        l.Stop(); Check("SystemDns is a real server", Net.SystemDns() == "" || !Net.SystemDns().StartsWith("127."), Net.SystemDns());
    }
#endif

    // ---------- JSON ----------
    static void T_Json()
    {
        JObj o = Json.ParseObj("{ // note\n \"a\":1, \"b\":[true,null,-2.5e1,\"x\\u0633\\n\"], /* c */ \"c\":{\"d\":\"\"},}");
        Eq("json int", 1, o.Int("a")); Eq("json str", "x\u0633\n", o.Arr("b")[3]); Eq("json dbl", -25.0, o.Arr("b")[2]);
        Eq("json round", "{\"a\":1,\"b\":[true,null,-25,\"x\u0633\\n\"],\"c\":{\"d\":\"\"}}", Json.Write(o));
        foreach (string bad in new[] { "", "{", "{\"a\"}", "[1,", "\"abc", "{\"a\":1}x", "tru", "[\"\\u12\"]", "{\"a\":\"\\q\"}" }) { object v; Check("json rejects " + bad, !Json.TryParse(bad, out v)); }
        object deep; Check("json depth", !Json.TryParse(new string('[', 5000), out deep));
        var s = new Settings { port = 1234, lang = "fa" }; s.rules.Add(new Rule { name = "r", domains = "a.com" });
        Settings t = Json.To<Settings>(Json.ParseObj(Json.Write(s)));
        Eq("map port", 1234, t.port); Eq("map rules", "a.com", t.rules[0].domains); Eq("map default", "system", t.mode);
        Settings old = Json.To<Settings>(Json.ParseObj("{\"blockQuic\":false}")); Eq("old settings block QUIC once", true, old.Upgrade() && old.blockQuic && !old.Upgrade()); Settings kept = Json.To<Settings>(Json.ParseObj("{\"blockQuic\":false,\"rev\":1}")); kept.Upgrade(); Eq("a choice is kept", false, kept.blockQuic);
        Eq("map bad type keeps default", 20808, Json.To<Settings>(Json.ParseObj("{\"port\":\"abc\",\"rules\":5}")).port);
        Check("pretty parses", Json.Write(Json.ParseObj(Json.Write(s, true))) == Json.Write(s));
    }

    // ---------- links ----------
    static void Round(string link, Action<Server> check)
    {
        Server s = ShareLinks.Parse(link); check(s); string ex = ShareLinks.Export(s); Server t = ShareLinks.Parse(ex); t.id = s.id;
        Eq("round trip " + s.proto + " " + s.net, Json.Write(s), Json.Write(t));
    }
    static string B(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s)); }
    const string U = "b831381d-6324-4d53-ad4f-8cda48b30811";
    static void T_Links()
    {
        Round("vless://" + U + "@example.com:443?encryption=none&security=reality&sni=www.microsoft.com&fp=chrome&pbk=abc_DEF-1&sid=6ba85179&spx=%2F&type=tcp&flow=xtls-rprx-vision#%F0%9F%87%A9%F0%9F%87%AA%20Berlin", s => { Eq("vless flow", "xtls-rprx-vision", s.flow); Eq("vless name", "\U0001F1E9\U0001F1EA Berlin", s.name); Eq("vless tls", "reality", s.tls); Eq("vless pbk", "abc_DEF-1", s.pbk); });
        Round("vless://" + U + "@[2001:db8::1]:8443?type=ws&security=tls&path=%2Fws%3Fed%3D2560&host=h.com&allowInsecure=1&alpn=h2%2Chttp%2F1.1#v6", s => { Eq("v6 host", "2001:db8::1", s.addr); Eq("ws path", "/ws?ed=2560", s.path); Eq("insecure", true, s.insecure); Eq("alpn", "h2,http/1.1", s.alpn); });
        Round("vless://" + U + "@a.com:443?type=xhttp&mode=packet-up&path=%2Fx&extra=%7B%22xPaddingBytes%22%3A%22100-1000%22%7D&security=tls&ech=AAAA&pcs=ab%7Ecd&vcn=x.com&pqv=zz#x", s => { Eq("xhttp extra", "{\"xPaddingBytes\":\"100-1000\"}", s.extra); Eq("ech", "AAAA", s.ech); });
        Round("vless://" + U + "@a.com:443?type=grpc&serviceName=my%2Fsvc&mode=multi&authority=au.com&security=tls#g", s => { Eq("grpc svc", "my/svc", s.path); Eq("grpc mode", "multi", s.mode); });
        Round("vless://" + U + "@a.com:1?type=kcp&headerType=srtp&seed=abc#k", s => { Eq("kcp seed", "abc", s.seed); Eq("kcp hdr", "srtp", s.htype); Eq("kcp tls", "", s.tls); });
        Round("trojan://p%40ss%23w@t.com:443?sni=s.com&type=tcp#T", s => { Eq("trojan pass", "p@ss#w", s.pass); Eq("trojan default tls", "tls", s.tls); });
        Round("trojan://pw@t.com:80?security=none&type=ws&path=/#T", s => Eq("trojan none", "", s.tls));
        Round("vmess://" + B("{\"v\":\"2\",\"ps\":\"\u062A\u0633\u062A\",\"add\":\"v.com\",\"port\":\"443\",\"id\":\"" + U + "\",\"aid\":\"0\",\"scy\":\"auto\",\"net\":\"ws\",\"type\":\"none\",\"host\":\"h.com\",\"path\":\"/p\",\"tls\":\"tls\",\"sni\":\"s.com\",\"alpn\":\"\",\"fp\":\"\"}"), s => { Eq("vmess name", "\u062A\u0633\u062A", s.name); Eq("vmess port", 443, s.port); Eq("vmess host", "h.com", s.host); });
        Round("vmess://" + B("{\"ps\":\"n\",\"add\":\"v.com\",\"port\":8080,\"id\":\"" + U + "\",\"aid\":2,\"net\":\"tcp\",\"type\":\"http\",\"host\":\"h.com\",\"path\":\"/\",\"tls\":\"\"}"), s => { Eq("vmess aid", 2, s.aid); Eq("vmess http", "http", s.htype); Eq("vmess raw", "raw", s.net); });
        Round("vmess://" + B("{\"ps\":\"n\",\"add\":\"v.com\",\"port\":1,\"id\":\"" + U + "\",\"net\":\"kcp\",\"type\":\"wechat\",\"path\":\"sd\"}").TrimEnd('='), s => { Eq("vmess kcp", "sd", s.seed); Eq("vmess kcp type", "wechat", s.htype); });
        Round("vmess://" + U + "@v.com:443?type=ws&security=tls&path=/a#uri", s => { Eq("vmess uri", "vmess", s.proto); Eq("vmess uri enc", "auto", s.enc); });
        Round("ss://" + B("aes-256-gcm:pa:ss@x").TrimEnd('=') + "@s.com:8388#SS", s => { Eq("ss pass", "pa:ss@x", s.pass); Eq("ss enc", "aes-256-gcm", s.enc); });
        Round("ss://" + B("chacha20-ietf-poly1305:p@w@1.2.3.4:99") + "#old", s => { Eq("ss old pass", "p@w", s.pass); Eq("ss old host", "1.2.3.4", s.addr); Eq("ss old port", 99, s.port); });
        Round("ss://2022-blake3-aes-256-gcm:YctPZ6U7xPPcU%2Bgp3u%2B0tx%2FtRizJN9K8y%2BuKlW2qjlI%3D@s.com:8888#n22", s => Eq("ss22", "YctPZ6U7xPPcU+gp3u+0tx/tRizJN9K8y+uKlW2qjlI=", s.pass));
        Round("ss://" + B("aes-128-gcm:x").TrimEnd('=') + "@s.com:8388/?plugin=obfs-local%3Bobfs%3Dhttp%3Bobfs-host%3Dbing.com#p", s => Eq("ss plugin", "obfs-local;obfs=http;obfs-host=bing.com", s.plugin));
        Round("socks://" + B("u:p") + "@1.1.1.1:1080#S", s => { Eq("socks user", "u", s.user); Eq("socks pass", "p", s.pass); });
        Round("socks5://u:p@1.1.1.1:1080#S", s => Eq("socks5", "p", s.pass));
        Round("http://u:p@1.1.1.1:8080#H", s => Eq("http", "http", s.proto));
        Round("hysteria2://pa%3Ass@h.com:443,5000-6000?sni=s.com&obfs=salamander&obfs-password=op&insecure=1&pinSHA256=aa#H2", s => { Eq("hy2 ports", "443,5000-6000", s.ports); Eq("hy2 port", 443, s.port); Eq("hy2 pass", "pa:ss", s.pass); Eq("hy2 obfs", "op", s.obfsPass); });
        Round("hy2://x@h.com?mport=1000-2000#d", s => { Eq("hy2 default port", 443, s.port); Eq("hy2 mport", "1000-2000", s.ports); });
        Round("hysteria://h.com:999?auth=aa&peer=p.com&insecure=1&upmbps=50&downmbps=200&alpn=h3&obfs=xplus&obfsParam=oo#H1", s => { Eq("hy1 up", 50, s.up); Eq("hy1 obfs", "oo", s.obfsPass); });
        Round("tuic://" + U + ":pw@t.com:443?congestion_control=bbr&udp_relay_mode=native&alpn=h3&sni=s.com&allow_insecure=1#TU", s => { Eq("tuic uuid", U, s.uuid); Eq("tuic pass", "pw", s.pass); });
        Round("anytls://pw@a.com:443?sni=s.com&insecure=1#A", s => Eq("anytls", "pw", s.pass));
        Round("wireguard://kGFqOHR5+bWBlk4Zk%2F1234567890abcdefghijklmnop%3D@w.com:51820?publickey=bmXOC%2BF1FxEMF9dyiK2H5%2F1SUtzH0JuVo51h2wPfgyo%3D&address=10.0.0.2%2F32%2Cfd00%3A%3A2%2F128&reserved=1%2C2%2C3&mtu=1280#WG", s => { Eq("wg reserved", "1,2,3", s.wgReserved); Eq("wg mtu", 1280, s.mtu); Eq("wg pub", "bmXOC+F1FxEMF9dyiK2H5/1SUtzH0JuVo51h2wPfgyo=", s.wgPub); });

        foreach (string bad in new[] { "", "hello", "foo://x", "vless://@a.com:443", "vless://" + U + "@:443", "vless://" + U + "@a.com:99999", "vless://" + U + "@a.com:abc", "vmess://!!!", "vmess://" + B("{}"), "vmess://" + B("[1]"), "ss://" + B("nothing"), "ss://abc@a.com:1", "trojan://@x:1", "wireguard://a@b:1", "vless://" + U + "@a.com:443?type=quic", "vless://" + U + "@a.com:443?type=banana", "vless://", "ss://", "vmess://", "tuic://@a:1" })
            Throws("rejects " + (bad.Length > 40 ? bad.Substring(0, 40) : bad), () => ShareLinks.Parse(bad));
    }

    // ---------- whole documents ----------
    static void T_Import()
    {
        string two = "vless://" + U + "@a.com:443?security=tls#1\r\n# comment\n\ntrojan://p@b.com:443#2\nvless://broken\n";
        ImportResult r = Importer.Parse(two, true); Eq("lines", 2, r.Servers.Count); Eq("lines failed", 1, r.Failed);
        Eq("base64", 2, Importer.Parse(B(two), true).Servers.Count);
        Eq("base64 wrapped", 2, Importer.Parse(string.Join("\n", Enumerable.Range(0, B(two).Length / 60 + 1).Select(i => new string(B(two).Skip(i * 60).Take(60).ToArray()))), true).Servers.Count);
        Eq("url", "https://panel.example.com/sub/abc", Importer.Parse("https://panel.example.com/sub/abc", true).Urls.Single());
        Eq("url off", 0, Importer.Parse("https://panel.example.com/sub/abc", false).Urls.Count);
        Eq("proxy url", "http", Importer.Parse("http://u:p@1.2.3.4:8080", true).Servers.Single().proto);
        Check("html", Importer.Parse("<html><body>x</body></html>", false).FirstError.Contains("web page"));
        Eq("empty", 0, Importer.Parse("", true).Servers.Count);
        Server s = Importer.Parse("{\"version\":1,\"servers\":[{\"server\":\"1.1.1.1\",\"server_port\":8388,\"password\":\"p\",\"method\":\"aes-256-gcm\",\"remarks\":\"R\"}]}", true).Servers.Single(); Eq("sip008", "R", s.name);
        s = Importer.Parse("[{\"remarks\":\"Full\",\"outbounds\":[{\"protocol\":\"freedom\"},{\"tag\":\"proxy\",\"protocol\":\"vless\",\"settings\":{\"vnext\":[{\"address\":\"z.com\",\"port\":443,\"users\":[{\"id\":\"x\"}]}]},\"streamSettings\":{\"network\":\"ws\",\"security\":\"tls\"}}]}]", true).Servers.Single();
        Eq("xray json", "custom", s.proto); Eq("xray json addr", "z.com", s.addr); Eq("xray json name", "Full", s.name); Eq("xray json net", "ws", s.net);
        s = Importer.Parse("{\"outbounds\":[{\"type\":\"direct\"},{\"type\":\"hysteria2\",\"tag\":\"h\",\"server\":\"h.com\",\"server_port\":443,\"password\":\"p\",\"tls\":{\"enabled\":true,\"server_name\":\"s\"}}]}", true).Servers.Single(); Eq("sing-box json", "hysteria2", s.proto);
        s = Importer.Parse("[Interface]\nPrivateKey = aaa=\nAddress = 10.0.0.2/32, fd00::2/128\nDNS = 1.1.1.1\nMTU = 1400\n\n[Peer]\nPublicKey = bbb=\nEndpoint = 1.2.3.4:51820\nAllowedIPs = 0.0.0.0/0\n", true).Servers.Single();
        Eq("wg conf", "10.0.0.2/32,fd00::2/128", s.wgLocal); Eq("wg conf key", "aaa=", s.wgKey); Eq("wg conf mtu", 1400, s.mtu);

        string clash = "port: 7890\nmode: rule # x\nproxies:\n  - {name: \"\\U0001F1E9\\U0001F1EA DE: 1\", type: vless, server: a.com, port: 443, uuid: " + U + ", tls: true, servername: s.com, client-fingerprint: chrome, network: ws, ws-opts: {path: \"/w\", headers: {Host: h.com}}, reality-opts: {public-key: pk, short-id: 0123}}\n"
            + "  - name: SS # two\n    type: ss\n    server: b.com\n    port: 8388\n    cipher: aes-128-gcm\n    password: 'it''s #1'\n    plugin: obfs\n    plugin-opts:\n      mode: tls\n      host: bing.com\n"
            + "  -\n    name: hy\n    type: hysteria2\n    server: c.com\n    port: 443\n    password: p\n    up: \"30 Mbps\"\n    alpn:\n      - h3\n    skip-cert-verify: true\n"
            + "  - name: old\n    type: snell\n    server: x\n    port: 1\n"
            + "proxy-groups:\n  - name: auto\n    type: url-test\n    proxies:\n      - SS\nrules:\n  - MATCH,auto\n";
        r = Importer.Parse(clash, true); Eq("clash count", 3, r.Servers.Count); Eq("clash failed", 1, r.Failed);
        Eq("clash name", "\U0001F1E9\U0001F1EA DE: 1", r.Servers[0].name); Eq("clash reality", "reality", r.Servers[0].tls); Eq("clash sid", "0123", r.Servers[0].sid); Eq("clash host", "h.com", r.Servers[0].host);
        Eq("clash quote", "it's #1", r.Servers[1].pass); Eq("clash plugin", "obfs-local;obfs=tls;obfs-host=bing.com", r.Servers[1].plugin); Eq("clash up", 30, r.Servers[2].up); Eq("clash alpn", "h3", r.Servers[2].alpn);

        // nothing a server sends may crash the app
        var rnd = new Random(7); string all = two + clash + "{\"outbounds\":[{\"type\":\"vmess\"}]}";
        for (int i = 0; i < 4000; i++)
        {
            char[] c = all.Substring(rnd.Next(all.Length / 2), rnd.Next(1, all.Length / 2)).ToCharArray();
            for (int k = 0; k < 6; k++) c[rnd.Next(c.Length)] = "{}[]\"':,#&*-\n \\%@/"[rnd.Next(18)];
            string t = new string(c); try { Importer.Parse(t, true); Importer.Parse("proxies:\n" + t, true); } catch (Exception e) { Check("fuzz", false, e.GetType().Name + " " + e.Message + "\n" + e.StackTrace.Split('\n')[0] + "\n" + t); break; }
        }
    }

    // ---------- decisions ----------
    static void T_Plan()
    {
        Func<string, Plan> p = q => Plan.For(ShareLinks.Parse("vless://" + U + "@" + q));
        Check("tls -> xray", !p("a.com:443?security=tls&type=ws").SingBox);
        Check("insecure ws -> sing-box", p("a.com:443?security=tls&type=ws&allowInsecure=1").SingBox);
        Check("insecure xhttp -> pin", p("a.com:443?security=tls&type=xhttp&allowInsecure=1").Pin);
        Check("bare ws -> sing-box", p("a.com:80?type=ws").SingBox); Check("bare is not encrypted", Plan.Unencrypted(ShareLinks.Parse("vless://" + U + "@a.com:80?type=ws")) && !Plan.Unencrypted(ShareLinks.Parse("vless://" + U + "@a.com:80?type=ws&security=tls")));
        Check("bare xhttp -> relay", p("a.com:80?type=xhttp").Relay);
        Check("bare private", !p("192.168.1.5:80?type=xhttp").Relay);
        Check("vless encryption", !p("a.com:80?type=xhttp&encryption=mlkem768x25519plus.native.0rtt.x").Relay);
        Check("pinned -> xray", !p("a.com:443?security=tls&type=ws&allowInsecure=1&pcs=aa").SingBox);
        Check("vmess plain -> xray", !Plan.For(new Server { proto = "vmess", addr = "a.com", net = "ws" }).SingBox);
        Check("ss none -> sing-box", Plan.For(new Server { proto = "ss", enc = "none", addr = "a.com" }).SingBox); Check("trojan bare", Plan.For(new Server { proto = "trojan", addr = "a.com", net = "ws" }).SingBox);
        Eq("sni from host", "h.com", XrayConfig.Sni(ShareLinks.Parse("vless://" + U + "@1.2.3.4:443?security=tls&type=ws&host=h.com")));
        Eq("no sni for ip", "", XrayConfig.Sni(ShareLinks.Parse("vless://" + U + "@1.2.3.4:443?security=tls")));
        Eq("reserved b64", "[1,2,3]", Json.Write(XrayConfig.Reserved("AQID"))); Eq("reserved list", "[1,2,3]", Json.Write(XrayConfig.Reserved("1, 2,3"))); Check("reserved bad", XrayConfig.Reserved("999,1,2") == null);
    }

    static void T_Net()
    {
        List<int> p = Net.FreePorts(60); Eq("ports distinct", 60, p.Distinct().Count());
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, p[0]); l.Start(); Check("port busy", Net.FreePort(p[0]) != p[0]); Check("listening", Net.IsListening(p[0])); l.Stop();
        Check("private", Util.IsPrivateHost("192.168.0.1") && Util.IsPrivateHost("::1") && Util.IsPrivateHost("172.20.1.1") && !Util.IsPrivateHost("172.40.1.1") && !Util.IsPrivateHost("google.com"));
    }

    static void T_Qr()
    {
        var rnd = new Random(3);
        foreach (int len in new[] { 1, 17, 18, 60, 150, 300, 600, 1000, 1500, 2300 })
        {
            string t = new string(Enumerable.Range(0, len).Select(i => (char)rnd.Next(33, 126)).ToArray());
            bool[,] m = Qr.Encode(t); Check("qr size " + len, (m.GetLength(0) - 17) % 4 == 0);
            foreach (int scale in new[] { 3, 4, 7 })
            {
                int n = m.GetLength(0), w = (n + 8) * scale + 90, ht = (n + 8) * scale + 41; var g = new byte[w * ht];
                for (int y = 0; y < ht; y++) for (int x = 0; x < w; x++) { int mx = (x - 50) / scale - 4, my = (y - 20) / scale - 4; bool inside = x >= 50 && y >= 20; bool dark = inside && mx >= 0 && my >= 0 && mx < n && my < n && x - 50 >= 4 * scale && y - 20 >= 4 * scale && m[my, mx]; g[y * w + x] = (byte)(dark ? 20 + rnd.Next(30) : 225 + rnd.Next(30)); }
                Eq("qr " + len + " x" + scale, t, Qr.Decode(g, w, ht));
            }
        }
        Eq("qr utf8", "\u0633\u0644\u0627\u0645 EXray", QrRound("\u0633\u0644\u0627\u0645 EXray", 5));
        // version 1-L mask reference: total dark modules must match a spec-conformant symbol
        Check("qr blank image", Qr.Decode(new byte[10000], 100, 100) == null);
        var noise = new byte[40000]; rnd.NextBytes(noise); Check("qr noise", Qr.Decode(noise, 200, 200) == null);
    }
    static string QrRound(string t, int scale)
    {
        bool[,] m = Qr.Encode(t); int n = m.GetLength(0), w = (n + 8) * scale; var g = new byte[w * w];
        for (int y = 0; y < w; y++) for (int x = 0; x < w; x++) { int mx = x / scale - 4, my = y / scale - 4; g[y * w + x] = (byte)(mx >= 0 && my >= 0 && mx < n && my < n && m[my, mx] ? 0 : 255); }
        return Qr.Decode(g, w, w);
    }
}

/// <summary>Starts a local server for every protocol and reaches a web page through the exact configuration the app generates.</summary>
static class E2E
{
    static string core, work;
    static string Cmd(string exe, string args)
    {
        var i = new ProcessStartInfo(Path.Combine(core, exe), args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        using (Process p = Process.Start(i)) { Task<string> er = p.StandardError.ReadToEndAsync(); string o = p.StandardOutput.ReadToEnd() + er.Result; p.WaitForExit(); return o; }
    }
    static string After(string text, params string[] keys)
    {
        foreach (string k in keys) { int i = text.IndexOf(k, StringComparison.Ordinal); if (i < 0) continue; string r = text.Substring(i + k.Length); int e = r.IndexOf('\n'); return (e < 0 ? r : r.Substring(0, e)).Trim(' ', '"', ',', '\r', ':'); }
        throw new Exception("Missing " + keys[0] + " in " + text);
    }

    /// <summary>Runs one server again with full logs, so a failure in CI explains itself.</summary>
    /// <summary>UDP through a no-TLS server of a complete configuration: port 443 only where QUIC is allowed, every other port always.</summary>
    static async Task<string> Quic443(Paths paths, string work, Server s, string how, int web, string core)
    {
        s = s.Copy(); if (how == "refused by the configuration") { string r = s.raw; s.raw = Regex.Replace(r, "\"mux\":\\s*\\{[^}]*\\}", "\"mux\":{\"enabled\":true,\"concurrency\":8,\"xudpProxyUDP443\":\"reject\"}"); if (r == s.raw) return "mux not found"; }
        var set = new Settings { blockQuic = how == "blocked" }; var pp = Net.FreePorts(3); var ctx = new RunContext { MixedPort = pp[0], MetricsPort = pp[1], SingBoxPort = pp[2], Spare = Net.FreePorts(CustomConfig.PortsNeeded(s)) }; var procs = new List<CoreProcess>();
        using (var echo = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, web)))
            try
            {
                var _ = Task.Run(async () => { try { while (true) { var d = await echo.ReceiveAsync(); await echo.SendAsync(d.Buffer, d.Buffer.Length, d.RemoteEndPoint); } } catch (ObjectDisposedException) { } catch (System.Net.Sockets.SocketException) { } });
                JObj cfg = XrayConfig.Build(s, set, ctx); string f = Path.Combine(work, "quic.json"), g = Path.Combine(work, "quicsb.json"); File.WriteAllText(f, Json.Write(cfg, true)); File.WriteAllText(g, Json.Write(SingBoxConfig.Build(ctx.SideServers, ctx.SidePorts, set, ctx, "warning")));
                procs.Add(CoreProcess.Start(paths.SingBox, "run -c \"" + g + "\"", core)); await procs[0].WaitReady(ctx.SidePorts.Last(), CancellationToken.None); procs.Add(CoreProcess.Start(paths.Xray, "run -c \"" + f + "\"", core)); await procs[1].WaitReady(pp[0], CancellationToken.None);
                Func<int, Task<bool>> ask = async port =>
                {
                    // a socket of its own for each address, as browsers do: Xray chooses the way once per socket
                    using (var ctl = new System.Net.Sockets.TcpClient()) using (var u = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                    {
                    await ctl.ConnectAsync(IPAddress.Loopback, pp[0]); var n = ctl.GetStream(); var b = new byte[64]; await n.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3); await n.ReadAsync(b, 0, 64); await n.WriteAsync(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, 0, 10); await n.ReadAsync(b, 0, 64); int relay = b[8] << 8 | b[9];
                    byte[] q = { 0, 0, 0, 1, 203, 0, 113, 7, (byte)(port >> 8), (byte)port, 1, 2, 3 }; for (int i = 0; i < 3; i++) { await u.SendAsync(q, q.Length, new IPEndPoint(IPAddress.Loopback, relay)); for (int k = 0; k < 10; k++) { await Task.Delay(100); if (u.Available > 0) { IPEndPoint from = null; byte[] a = u.Receive(ref from); return a.Length > 3 && a[a.Length - 1] == 3; } } } return false;
                    }
                };
                bool other = await ask(8443), quic = await ask(443); return !other ? "UDP does not work at all" : quic != (how == "allowed") ? "UDP 443 " + (quic ? "passes" : "does not pass") : "";
            }
            catch (Exception e) { return e.Message; }
            finally { foreach (var p in procs) p.Dispose(); }
    }
    static async Task Debug(Paths paths, Server s, Settings set)
    {
        var log = new List<string>(); int port = Net.FreePorts(1)[0]; var ctx = new RunContext { MixedPort = port, MetricsPort = Net.FreePorts(1)[0], Spare = Net.FreePorts(CustomConfig.PortsNeeded(s)) }; Plan p = Plan.For(s); foreach (Server v in CustomConfig.NeedPin(s)) ctx.Pins[v.id] = await Tester.FetchPin(v);
        JObj cfg = s.proto == "custom" ? XrayConfig.Build(s, set, ctx) : p.SingBox ? SingBoxConfig.Build(new[] { s }, new[] { port }, set, ctx, "trace") : XrayConfig.BuildTest(new[] { s }, new[] { port }, Net.FreePorts(1), set, ctx);
        if (!p.SingBox) cfg["log"] = new JObj { { "loglevel", "debug" } }; if (s.proto == "custom") Console.WriteLine(Json.Write(cfg));
        string f = Path.Combine(work, "debug.json"); File.WriteAllText(f, Json.Write(cfg)); Console.WriteLine("  ---- " + s.name);
        using (CoreProcess c = CoreProcess.Start(p.SingBox ? paths.SingBox : paths.Xray, "run -c \"" + f + "\"", core, l => { lock (log) log.Add(l); }))
        {
            try { await c.WaitReady(port, CancellationToken.None); Console.WriteLine("  delay " + await Http.Delay(port, set.testUrl, 8000, CancellationToken.None)); } catch (CoreException e) { Console.WriteLine("  " + e.Message); }
        }
        lock (log) foreach (string l in log.Skip(Math.Max(0, log.Count - 14))) Console.WriteLine("    " + (l.Length > 260 ? l.Substring(0, 260) : l));
    }

    /// <summary>A name server over TCP that knows one address for every name.</summary>
    static async Task NameServer(System.Net.Sockets.TcpListener l)
    {
        while (true)
        {
            System.Net.Sockets.TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch (Exception) { return; }
            var _ = Task.Run(async () =>
            {
                try
                {
                    using (c) using (var st = c.GetStream())
                        while (true)
                        {
                            var h = new byte[2]; if (!await Fill(st, h)) return; var q = new byte[h[0] << 8 | h[1]]; if (!await Fill(st, q)) return; int e = 12; while (q[e] != 0) e += q[e] + 1; e += 5; bool v4 = q[e - 3] == 1;
                            var r = new List<byte>(q.Take(e)); r[2] = 0x81; r[3] = 0x80; r[7] = (byte)(v4 ? 1 : 0); r[8] = r[9] = r[10] = r[11] = 0; if (v4) r.AddRange(new byte[] { 0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 198, 51, 100, 7 });
                            r.Insert(0, (byte)r.Count); r.Insert(0, 0); await st.WriteAsync(r.ToArray(), 0, r.Count);
                        }
                }
                catch (IOException) { } catch (ObjectDisposedException) { }
            });
        }
    }
    static async Task<bool> Fill(Stream s, byte[] b) { int n = 0; while (n < b.Length) { int r = await s.ReadAsync(b, n, b.Length - n); if (r == 0) return false; n += r; } return true; }
    /// <summary>Sends a DNS question to 172.19.0.2 through the SOCKS port, as the VPN does.</summary>
    static async Task<byte[]> Ask(int port, string name, int type)
    {
        using (var c = new System.Net.Sockets.TcpClient()) using (var u = new System.Net.Sockets.UdpClient(0, System.Net.Sockets.AddressFamily.InterNetwork))
        {
            await c.ConnectAsync(IPAddress.Loopback, port); var s = c.GetStream(); var b = new byte[2]; await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3); if (!await Fill(s, b)) return null;
            await s.WriteAsync(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, 0, 10); var r = new byte[10]; if (!await Fill(s, r) || r[1] != 0) return null; int relay = r[8] << 8 | r[9];
            var q = new List<byte> { 0, 0, 0, 1, 172, 19, 0, 2, 0, 53, 0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 }; foreach (string p in name.Split('.')) { q.Add((byte)p.Length); q.AddRange(Encoding.ASCII.GetBytes(p)); } q.AddRange(new byte[] { 0, 0, (byte)type, 0, 1 });
            await u.SendAsync(q.ToArray(), q.Count, new IPEndPoint(IPAddress.Loopback, relay)); var got = u.ReceiveAsync(); return await Task.WhenAny(got, Task.Delay(5000)) == got ? got.Result.Buffer.Skip(10).ToArray() : null;
        }
    }

    static async Task Serve(System.Net.Sockets.TcpClient c)
    {
        try
        {
            using (c) using (var st = c.GetStream())
            {
                var buf = new byte[4096]; string acc = "";
                while (true)
                {
                    int n = await st.ReadAsync(buf, 0, buf.Length); if (n == 0) return; acc += Encoding.ASCII.GetString(buf, 0, n);
                    while (acc.Contains("\r\n\r\n")) { bool close = acc.IndexOf("connection: close", StringComparison.OrdinalIgnoreCase) >= 0; acc = acc.Substring(acc.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4); byte[] r = Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nX-EXray: 1\r\n\r\n"); await st.WriteAsync(r, 0, r.Length); if (close) return; }
                }
            }
        }
        catch (IOException) { } catch (ObjectDisposedException) { }
    }

    public static async Task Run(string coreDir, Action<string, bool, string> check)
    {
        core = Path.GetFullPath(coreDir); work = Path.Combine(Path.GetTempPath(), "exray-e2e-" + Process.GetCurrentProcess().Id); Directory.CreateDirectory(work);
        var paths = new Paths(Path.GetDirectoryName(core), work); if (!File.Exists(paths.Xray)) { paths.Xray = Path.Combine(core, "xray" + Paths.Ext); paths.SingBox = Path.Combine(core, "sing-box" + Paths.Ext); paths.Assets = core; }
        List<int> P = Net.FreePorts(45); int n = 0; Func<int> next = () => P[n++];
        string pem = Cmd("sing-box" + Paths.Ext, "generate tls-keypair local.test --months 3"); int ci = pem.IndexOf("-----BEGIN CERT", StringComparison.Ordinal), ki = pem.IndexOf("-----BEGIN PRIVATE", StringComparison.Ordinal);
        string certF = Path.Combine(work, "c.pem"), keyF = Path.Combine(work, "k.pem"); File.WriteAllText(certF, pem.Substring(Math.Max(ci, 0), ci < ki ? ki - ci : pem.Length - ci)); File.WriteAllText(keyF, pem.Substring(ki, ki < ci ? ci - ki : pem.Length - ki));
        byte[] der = Convert.FromBase64String(string.Concat(File.ReadAllLines(certF).Where(x => !x.StartsWith("---")))); string pin; using (var sha = System.Security.Cryptography.SHA256.Create()) pin = BitConverter.ToString(sha.ComputeHash(der)).Replace("-", "").ToLowerInvariant();
        string rk = Cmd("sing-box" + Paths.Ext, "generate reality-keypair"), rPriv = After(rk, "PrivateKey:"), rPub = After(rk, "PublicKey:");
        string ve = Cmd("xray" + Paths.Ext, "vlessenc"), vDec = After(ve, "\"decryption\":"), vEnc = After(ve, "\"encryption\":");
        string w1 = Cmd("sing-box" + Paths.Ext, "generate wg-keypair"), w2 = Cmd("sing-box" + Paths.Ext, "generate wg-keypair");
        const string U = "b831381d-6324-4d53-ad4f-8cda48b30811", K22 = "YctPZ6U7xPPcU+gp3u+0tx/tRizJN9K8y+uKlW2qjlI=";

        // target page
        // A plain socket server: .NET never sends loopback addresses through a proxy, so the tests ask for a documentation
        // address (203.0.113.7) and the test servers redirect it here. Reaching it proves the tunnel was used.
        int web = next(); var hl = new System.Net.Sockets.TcpListener(IPAddress.Loopback, web); hl.Start();
        var _ = Task.Run(async () => { while (true) { System.Net.Sockets.TcpClient c; try { c = await hl.AcceptTcpClientAsync(); } catch { return; } var __ = Serve(c); } });

        var ins = new JArr(); var sbin = new JArr(); var list = new List<Server>();
        Func<JObj> tls = () => new JObj { { "certificates", JArr.Of(new JObj { { "certificateFile", certF }, { "keyFile", keyF } }) } };
        Func<string, string, JObj, JObj, int> inb = (proto, net, settings, stream) =>
        {
            int p = next(); var o = new JObj { { "listen", "127.0.0.1" }, { "port", p }, { "protocol", proto }, { "settings", settings } };
            if (stream != null) { stream["network"] = net; o["streamSettings"] = stream; } ins.Add(o); return p;
        };
        Func<JObj> vl = () => new JObj { { "clients", JArr.Of(new JObj { { "id", U } }) }, { "decryption", "none" } };
        Action<string, string> add = (name, link) => { Server s = ShareLinks.Parse(link); s.name = name; s.id = name; list.Add(s); };
        string at = U + "@127.0.0.1:";
        add("vless raw", "vless://" + at + inb("vless", "raw", vl(), new JObj()));
        int tlsPort = inb("vless", "raw", vl(), new JObj { { "security", "tls" }, { "tlsSettings", tls() } });
        add("vless raw tls insecure (sing-box)", "vless://" + at + tlsPort + "?security=tls&sni=local.test&allowInsecure=1");
        add("vless raw tls pinned (xray)", "vless://" + at + tlsPort + "?security=tls&sni=local.test&pcs=" + pin);
        JObj vv = new JObj { { "clients", JArr.Of(new JObj { { "id", U }, { "flow", "xtls-rprx-vision" } }) }, { "decryption", "none" } };
        int re = inb("vless", "raw", vv, new JObj { { "security", "reality" }, { "realitySettings", new JObj { { "target", "127.0.0.1:" + tlsPort }, { "serverNames", JArr.Of("local.test") }, { "privateKey", rPriv }, { "shortIds", JArr.Of("6ba85179") } } } });
        add("vless reality vision", "vless://" + at + re + "?security=reality&sni=local.test&fp=chrome&pbk=" + rPub + "&sid=6ba85179&flow=xtls-rprx-vision");
        add("vless reality ignores the sing-box choice", "vless://" + at + re + "?security=reality&sni=local.test&fp=chrome&pbk=" + rPub + "&sid=6ba85179&flow=xtls-rprx-vision"); list.Last().core = "singbox";
        add("vless ws tls insecure early data", "vless://" + at + inb("vless", "ws", vl(), new JObj { { "security", "tls" }, { "tlsSettings", tls() }, { "wsSettings", new JObj { { "path", "/w" } } } }) + "?type=ws&path=%2Fw%3Fed%3D2560&security=tls&sni=local.test&allowInsecure=1");
        int wsp = inb("vless", "ws", vl(), new JObj { { "wsSettings", new JObj { { "path", "/w" } } } });
        add("vless ws plain (xray)", "vless://" + at + wsp + "?type=ws&path=/w");
        add("vless ws plain public address (sing-box)", "vless://" + U + "@[::ffff:127.0.0.1]:" + wsp + "?type=ws&path=/w&host=x.com");
        add("vless grpc tls insecure", "vless://" + at + inb("vless", "grpc", vl(), new JObj { { "security", "tls" }, { "tlsSettings", new JObj { { "alpn", JArr.Of("h2") }, { "certificates", tls()["certificates"] } } }, { "grpcSettings", new JObj { { "serviceName", "svc" } } } }) + "?type=grpc&serviceName=svc&security=tls&sni=local.test&allowInsecure=1&alpn=h2");
        add("vless grpc plain (xray)", "vless://" + at + inb("vless", "grpc", vl(), new JObj { { "grpcSettings", new JObj { { "serviceName", "svc" } } } }) + "?type=grpc&serviceName=svc&mode=multi");
        add("vless httpupgrade", "vless://" + at + inb("vless", "httpupgrade", vl(), new JObj { { "httpupgradeSettings", new JObj { { "path", "/h" } } } }) + "?type=httpupgrade&path=/h");
        int xp = inb("vless", "xhttp", vl(), new JObj { { "xhttpSettings", new JObj { { "path", "/x" } } } });
        add("vless xhttp plain", "vless://" + at + xp + "?type=xhttp&path=/x");
        add("vless xhttp plain public address (relay)", "vless://" + U + "@[::ffff:127.0.0.1]:" + xp + "?type=xhttp&path=/x&host=x.com");
        add("vless xhttp tls insecure (auto pin)", "vless://" + at + inb("vless", "xhttp", vl(), new JObj { { "security", "tls" }, { "tlsSettings", new JObj { { "alpn", JArr.Of("h2") }, { "certificates", tls()["certificates"] } } }, { "xhttpSettings", new JObj { { "path", "/x" } } } }) + "?type=xhttp&path=/x&security=tls&sni=local.test&allowInsecure=1&alpn=h2");
        add("vless raw http header", "vless://" + at + inb("vless", "raw", vl(), new JObj { { "rawSettings", new JObj { { "header", new JObj { { "type", "http" } } } } } }) + "?type=tcp&headerType=http&host=x.com");
        add("vless kcp", "vless://" + at + inb("vless", "kcp", vl(), new JObj { { "finalmask", new JObj { { "udp", JArr.Of(new JObj { { "type", "mkcp-legacy" }, { "settings", new JObj() } }) } } } }) + "?type=kcp");
        add("vless kcp header seed", "vless://" + at + inb("vless", "kcp", vl(), new JObj { { "finalmask", new JObj { { "udp", JArr.Of(new JObj { { "type", "mkcp-legacy" }, { "settings", new JObj { { "header", "srtp" } } } }, new JObj { { "type", "mkcp-legacy" }, { "settings", new JObj { { "value", "seed1" } } } }) } } } }) + "?type=kcp&headerType=srtp&seed=seed1");
        add("vless encryption", "vless://" + at + inb("vless", "raw", new JObj { { "clients", JArr.Of(new JObj { { "id", U } }) }, { "decryption", vDec } }, new JObj()) + "?encryption=" + Uri.EscapeDataString(vEnc));
        Func<JObj> vm = () => new JObj { { "clients", JArr.Of(new JObj { { "id", U } }) } };
        add("vmess raw", "vmess://" + at + inb("vmess", "raw", vm(), new JObj()));
        add("vmess ws tls insecure", "vmess://" + at + inb("vmess", "ws", vm(), new JObj { { "security", "tls" }, { "tlsSettings", tls() }, { "wsSettings", new JObj { { "path", "/v" } } } }) + "?type=ws&path=/v&security=tls&sni=local.test&allowInsecure=1");
        Func<JObj> tj = () => new JObj { { "clients", JArr.Of(new JObj { { "password", "pw" } }) } };
        int tp = inb("trojan", "raw", tj(), new JObj { { "security", "tls" }, { "tlsSettings", tls() } });
        add("trojan tls insecure", "trojan://pw@127.0.0.1:" + tp + "?sni=local.test&allowInsecure=1"); add("trojan tls pinned", "trojan://pw@127.0.0.1:" + tp + "?sni=local.test&pcs=" + pin);
        add("shadowsocks", "ss://" + Convert.ToBase64String(Encoding.UTF8.GetBytes("aes-256-gcm:pw")) + "@127.0.0.1:" + inb("shadowsocks", "raw", new JObj { { "method", "aes-256-gcm" }, { "password", "pw" }, { "network", "tcp,udp" } }, null));
        add("shadowsocks 2022", "ss://2022-blake3-aes-256-gcm:" + Uri.EscapeDataString(K22) + "@127.0.0.1:" + inb("shadowsocks", "raw", new JObj { { "method", "2022-blake3-aes-256-gcm" }, { "password", K22 }, { "network", "tcp,udp" } }, null));
        add("socks", "socks5://u:p@127.0.0.1:" + inb("socks", "raw", new JObj { { "auth", "password" }, { "accounts", JArr.Of(new JObj { { "user", "u" }, { "pass", "p" } }) } }, null));
        add("http", "http://u:p@127.0.0.1:" + inb("http", "raw", new JObj { { "accounts", JArr.Of(new JObj { { "user", "u" }, { "pass", "p" } }) } }, null));
        add("wireguard", "wireguard://" + Uri.EscapeDataString(After(w1, "PrivateKey:")) + "@127.0.0.1:" + inb("wireguard", "raw", new JObj { { "secretKey", After(w2, "PrivateKey:") }, { "noKernelTun", true }, { "peers", JArr.Of(new JObj { { "publicKey", After(w1, "PublicKey:") }, { "allowedIPs", JArr.Of("10.0.0.2/32") } }) } }, null) + "?publickey=" + Uri.EscapeDataString(After(w2, "PublicKey:")) + "&address=10.0.0.2/32");

        Func<string, JObj, int> sb = (type, o) => { int p = next(); o["type"] = type; o["tag"] = type + p; o["listen"] = "127.0.0.1"; o["listen_port"] = p; sbin.Add(o); return p; };
        Func<string, JObj> stls = alpn => { var t = new JObj { { "enabled", true }, { "certificate_path", certF }, { "key_path", keyF } }; if (alpn != "") t["alpn"] = JArr.Of(alpn); return t; };
        int h2 = sb("hysteria2", new JObj { { "users", JArr.Of(new JObj { { "password", "pw" } }) }, { "obfs", new JObj { { "type", "salamander" }, { "password", "obfs1" } } }, { "tls", stls("h3") } });
        add("hysteria2 obfs (sing-box)", "hy2://pw@127.0.0.1:" + h2 + "?sni=local.test&insecure=1&obfs=salamander&obfs-password=obfs1");
        add("hysteria2 obfs pinned (xray)", "hy2://pw@127.0.0.1:" + h2 + "?sni=local.test&pinSHA256=" + pin + "&obfs=salamander&obfs-password=obfs1");
        add("hysteria2 port hopping", "hy2://pw@127.0.0.1:" + h2 + "?sni=local.test&insecure=1&obfs=salamander&obfs-password=obfs1&mport=" + h2 + "-" + h2);
        add("hysteria2 pinned port hopping", "hy2://pw@127.0.0.1:" + h2 + "?sni=local.test&pinSHA256=" + pin + "&obfs=salamander&obfs-password=obfs1&upmbps=50&downmbps=100&mport=" + h2 + "-" + h2);
        add("hysteria", "hysteria://127.0.0.1:" + sb("hysteria", new JObj { { "up_mbps", 100 }, { "down_mbps", 100 }, { "obfs", "ob" }, { "users", JArr.Of(new JObj { { "auth_str", "pw" } }) }, { "tls", stls("hysteria") } }) + "?auth=pw&peer=local.test&insecure=1&obfs=xplus&obfsParam=ob&alpn=hysteria&upmbps=50&downmbps=50");
        add("tuic", "tuic://" + U + ":pw@127.0.0.1:" + sb("tuic", new JObj { { "users", JArr.Of(new JObj { { "uuid", U }, { "password", "pw" } }) }, { "congestion_control", "bbr" }, { "tls", stls("h3") } }) + "?sni=local.test&allow_insecure=1&congestion_control=bbr&udp_relay_mode=native");
        add("anytls", "anytls://pw@127.0.0.1:" + sb("anytls", new JObj { { "users", JArr.Of(new JObj { { "password", "pw" } }) }, { "tls", stls("") } }) + "?sni=local.test&insecure=1");
        Server cust = Importer.Parse("{\"remarks\":\"custom json\",\"outbounds\":[{\"tag\":\"proxy\",\"protocol\":\"vless\",\"settings\":{\"vnext\":[{\"address\":\"127.0.0.1\",\"port\":" + wsp + ",\"users\":[{\"id\":\"" + U + "\",\"encryption\":\"none\"}]}]},\"streamSettings\":{\"network\":\"ws\",\"wsSettings\":{\"path\":\"/w\"}}},{\"tag\":\"direct\",\"protocol\":\"freedom\"}]}", false).Servers[0]; cust.id = "cust"; list.Add(cust);
        // ---------- everything without TLS, at an address Xray takes for a public one ----------
        string host6 = "[::ffff:127.0.0.1]:", pub = U + "@" + host6;
        int gp = inb("vless", "grpc", vl(), new JObj { { "grpcSettings", new JObj { { "serviceName", "svc" } } } }), hp = inb("vless", "httpupgrade", vl(), new JObj { { "httpupgradeSettings", new JObj { { "path", "/h" } } } }), rp = inb("vless", "raw", vl(), new JObj()), tb = inb("trojan", "raw", tj(), new JObj()), tw = inb("trojan", "ws", tj(), new JObj { { "wsSettings", new JObj { { "path", "/t" } } } }), vw = inb("vmess", "ws", vm(), new JObj { { "wsSettings", new JObj { { "path", "/v" } } } });
        int op = inb("vless", "raw", vl(), new JObj { { "rawSettings", new JObj { { "header", new JObj { { "type", "http" } } } } } }), kp = inb("vless", "kcp", vl(), new JObj { { "finalmask", new JObj { { "udp", JArr.Of(new JObj { { "type", "mkcp-legacy" }, { "settings", new JObj() } }) } } } });
        int wt = inb("vless", "ws", vl(), new JObj { { "security", "tls" }, { "tlsSettings", tls() }, { "wsSettings", new JObj { { "path", "/w" } } } }), xt = inb("vless", "xhttp", vl(), new JObj { { "security", "tls" }, { "tlsSettings", new JObj { { "alpn", JArr.Of("h2") }, { "certificates", tls()["certificates"] } } }, { "xhttpSettings", new JObj { { "path", "/x" } } } });
        int sn = sb("shadowsocks", new JObj { { "method", "none" }, { "password", "" } });
        add("bare vless raw", "vless://" + pub + rp + "?type=tcp&security=none"); add("bare vless grpc", "vless://" + pub + gp + "?type=grpc&serviceName=svc"); add("bare vless httpupgrade", "vless://" + pub + hp + "?type=httpupgrade&path=/h&host=x.com");
        add("bare vless http header", "vless://" + pub + op + "?type=tcp&headerType=http&host=x.com"); add("bare vless kcp", "vless://" + pub + kp + "?type=kcp"); add("bare trojan raw", "trojan://pw@" + host6 + tb + "?security=none"); add("bare trojan ws", "trojan://pw@" + host6 + tw + "?security=none&type=ws&path=/t&host=x.com");
        add("bare vmess ws", "vmess://" + pub + vw + "?type=ws&path=/v&host=x.com"); add("bare shadowsocks none", "ss://" + Convert.ToBase64String(Encoding.UTF8.GetBytes("none:")) + "@" + host6 + sn);

        // the same as complete configurations, the way panels send them
        Action<string, string, string, int, string, string> full = (name, proto, user, port, stream, more) =>
        {
            string st = proto == "trojan" || proto == "shadowsocks" ? "{\"servers\":[{\"address\":\"::ffff:127.0.0.1\",\"port\":" + port + "," + user + "}]}" : "{\"vnext\":[{\"address\":\"::ffff:127.0.0.1\",\"port\":" + port + ",\"users\":[{\"id\":\"" + U + "\"" + user + "}]}]}";
            Server s = Importer.Parse("{\"remarks\":\"x\",\"log\":{},\"inbounds\":[{\"tag\":\"socks\",\"port\":10808,\"protocol\":\"socks\"},{\"tag\":\"http\",\"port\":10809,\"protocol\":\"http\"}],\"outbounds\":[{\"tag\":\"proxy\",\"protocol\":\"" + proto + "\",\"settings\":" + st + ",\"streamSettings\":{" + stream + "},\"mux\":{\"enabled\":false}},{\"tag\":\"frag\",\"protocol\":\"freedom\",\"settings\":{\"fragment\":{\"packets\":\"1-1\",\"length\":\"20-40\",\"interval\":\"1-2\"}}}]" + more + "}", false).Servers.Single();
            s.name = s.id = name; list.Add(s);
        };
        const string E = ",\"encryption\":\"none\"", W = "\"network\":\"ws\",\"wsSettings\":{\"path\":\"/w\",\"headers\":{\"Host\":\"x.com\"}}";
        full("json bare vless ws", "vless", E, wsp, W, ",\"routing\":{\"rules\":[]}"); full("json bare vless ws old style", "vless", ",\"flow\":\"none\"", wsp, W + ",\"security\":\"none\"", "");
        full("json bare vless ws balancer", "vless", E, wsp, W, ",\"burstObservatory\":{\"subjectSelector\":[\"proxy\"],\"pingConfig\":{\"destination\":\"http://203.0.113.7/ok\",\"interval\":\"1m\",\"timeout\":\"3s\",\"sampling\":1}},\"routing\":{\"balancers\":[{\"tag\":\"b\",\"selector\":[\"proxy\"],\"fallbackTag\":\"proxy\",\"strategy\":{\"type\":\"leastLoad\"}}],\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"socks\",\"http\"],\"balancerTag\":\"b\"}]}");
        full("json bare vless raw", "vless", E, rp, "\"network\":\"tcp\"", ""); full("json bare vless grpc", "vless", E, gp, "\"network\":\"grpc\",\"grpcSettings\":{\"serviceName\":\"svc\"}", ""); full("json bare vless httpupgrade", "vless", E, hp, "\"network\":\"httpupgrade\",\"httpupgradeSettings\":{\"path\":\"/h\"}", "");
        full("json bare vless xhttp", "vless", E, xp, "\"network\":\"xhttp\",\"xhttpSettings\":{\"path\":\"/x\"}", ",\"routing\":{\"rules\":[{\"type\":\"field\",\"network\":\"tcp,udp\",\"outboundTag\":\"proxy\"}]}"); full("json bare vless http header", "vless", E, op, "\"network\":\"tcp\",\"tcpSettings\":{\"header\":{\"type\":\"http\",\"request\":{\"path\":[\"/\"],\"headers\":{\"Host\":[\"x.com\"]}}}}", "");
        full("json bare vless kcp", "vless", E, kp, "\"network\":\"kcp\",\"finalmask\":{\"udp\":[{\"type\":\"mkcp-legacy\",\"settings\":{}}]}", ""); full("json bare vless ws fragment", "vless", E, wsp, W + ",\"sockopt\":{\"dialerProxy\":\"frag\"}", "");
        full("json bare trojan ws", "trojan", "\"password\":\"pw\"", tw, "\"network\":\"ws\",\"wsSettings\":{\"path\":\"/t\"}", ""); full("json bare vmess ws", "vmess", ",\"security\":\"auto\"", vw, "\"network\":\"ws\",\"wsSettings\":{\"path\":\"/v\"}", ""); full("json shadowsocks none", "shadowsocks", "\"method\":\"none\",\"password\":\"\"", sn, "\"network\":\"tcp\"", "");
        full("json insecure vless ws", "vless", E, wt, W + ",\"security\":\"tls\",\"tlsSettings\":{\"serverName\":\"local.test\",\"allowInsecure\":true}", ""); full("json insecure vless xhttp", "vless", E, xt, "\"network\":\"xhttp\",\"xhttpSettings\":{\"path\":\"/x\"},\"security\":\"tls\",\"tlsSettings\":{\"serverName\":\"local.test\",\"alpn\":[\"h2\"],\"allowInsecure\":true}", "");
        int bad = list.Count; add("BROKEN key", "vless://" + at + "1?security=reality&pbk=notakey&sni=a"); add("BROKEN port closed", "vless://" + at + next());

        JObj allow = new JObj { { "redirect", "127.0.0.1:" + web }, { "finalRules", JArr.Of(new JObj { { "action", "allow" } }) } };
        File.WriteAllText(Path.Combine(work, "xs.json"), Json.Write(new JObj { { "log", new JObj { { "loglevel", "warning" } } }, { "inbounds", ins }, { "outbounds", JArr.Of(new JObj { { "protocol", "freedom" }, { "settings", allow } }) } }, true));
        File.WriteAllText(Path.Combine(work, "ss.json"), Json.Write(new JObj { { "log", new JObj { { "level", "warn" } } }, { "inbounds", sbin }, { "outbounds", JArr.Of(new JObj { { "type", "direct" }, { "tag", "d" } }) }, { "route", new JObj { { "rules", JArr.Of(new JObj { { "action", "route-options" }, { "override_address", "127.0.0.1" }, { "override_port", web } }) }, { "final", "d" } } } }, true));
        using (CoreProcess xs = CoreProcess.Start(paths.Xray, "run -c \"" + Path.Combine(work, "xs.json") + "\"", core), ss = CoreProcess.Start(paths.SingBox, "run -c \"" + Path.Combine(work, "ss.json") + "\"", core))
        {
            try { await xs.WaitReady(tlsPort, CancellationToken.None); } catch (CoreException e) { check("xray test server", false, e.Message); return; }
            await Task.Delay(300); if (!ss.Running) { check("sing-box test server", false, ss.Reason()); return; }
            var t = new Tester(paths); var res = new Dictionary<string, int>(); var set = new Settings { testUrl = "http://203.0.113.7/ok" };
            var sw = Stopwatch.StartNew(); await t.Latency(list, set, false, (s, ms) => { lock (res) res[s.name] = ms; }, CancellationToken.None);
            foreach (Server s in list) { int ms; bool got = res.TryGetValue(s.name, out ms); bool want = !s.name.StartsWith("BROKEN"); check("e2e " + s.name, got && (ms > 0) == want, "delay " + ms); Console.WriteLine("  " + (ms > 0 == want ? "ok  " : "BAD ") + s.name + "  " + ms + " ms"); }
            foreach (Server s in list.Where(x => !x.name.StartsWith("BROKEN") && !(res.ContainsKey(x.name) && res[x.name] > 0))) await Debug(paths, s, set);
            Console.WriteLine("  tested " + list.Count + " servers in " + sw.ElapsedMilliseconds + " ms");

            // the same servers with fragment, mux and the full routing configuration
            foreach (string routing in new[] { "global", "country" })
                foreach (Server s in list.Where(x => x.name == "vless raw tls pinned (xray)" || x.name == "tuic" || x.name == "vless xhttp plain public address (relay)" || x.name == "vmess raw" || x.name == "wireguard" || x.name == "custom json" || x.name == "json bare vless ws" || x.name == "json bare vless xhttp"))
                {
                    var st = new Settings { routing = routing, fragment = true, mux = true, blockAds = true, blockQuic = true, bypassLan = false, lan = true, lanUser = "a", lanPass = "b", country = routing == "country" ? "ir" : "cn" };
                    st.rules.Add(new Rule { domains = "example.org, *.foo.com, word", ips = "8.8.8.8, 10.9.0.0/16", ports = "80,1000-2000", outbound = "block", process = "curl.exe" });
                    var pp = Net.FreePorts(4); var ctx = new RunContext { MixedPort = pp[0], MetricsPort = pp[1], SingBoxPort = pp[2], RelayPort = pp[3], Spare = Net.FreePorts(CustomConfig.PortsNeeded(s)) }; var procs = new List<CoreProcess>(); string err = ""; int ms = -1; long up = 0;
                    try
                    {
                        JObj cfg = XrayConfig.Build(s, st, ctx); string f = Path.Combine(work, "full.json"); File.WriteAllText(f, Json.Write(cfg, true));
                        if (ctx.SideServers.Count > 0) { string g = Path.Combine(work, "fsb.json"); File.WriteAllText(g, Json.Write(SingBoxConfig.Build(ctx.SideServers, ctx.SidePorts, st, ctx, "warning"))); procs.Add(CoreProcess.Start(paths.SingBox, "run -c \"" + g + "\"", core)); await procs[0].WaitReady(ctx.SidePorts.Last(), CancellationToken.None); }
                        procs.Add(CoreProcess.Start(paths.Xray, "run -c \"" + f + "\"", core)); await procs.Last().WaitReady(pp[0], CancellationToken.None);
                        ms = await Http.Delay(pp[0], set.testUrl, 8000, CancellationToken.None);
                        using (var c = Http.Client(0, 4000)) { JObj v = Json.ParseObj(await c.GetStringAsync("http://127.0.0.1:" + pp[1] + "/debug/vars")); up = v.Obj("stats").Obj("inbound").Obj(XrayConfig.InboundTag(cfg)).Long("uplink"); }
                    }
                    catch (Exception e) { err = e.Message; }
                    finally { foreach (var p in procs) p.Dispose(); }
                    check("full " + routing + " " + s.name, ms > 0 && up > 0, err + " delay " + ms + " up " + up);
                }
            foreach (string how in new[] { "blocked", "refused by the configuration", "allowed" }) { string e; try { e = await Quic443(paths, work, list.First(x => x.name == "json bare vless ws"), how, web, core); } catch (Exception x) { e = x.ToString(); } check("quic " + how, e == "", e); }
            check("tcp ping ipv6", await Tester.TcpPing(new Server { addr = "::ffff:127.0.0.1", port = wsp }, CancellationToken.None) > 0 || !System.Net.Sockets.Socket.OSSupportsIPv6, ""); check("tcp ping", await Tester.TcpPing(new Server { addr = "127.0.0.1", port = wsp }, CancellationToken.None) > 0, "");
            // what the TUN helper will be given
            string tf = Path.Combine(work, "tun.json"); var ts = new Settings { routing = "country", remoteDns = "https://dns.google/dns-query" }; ts.rules.Add(new Rule { process = "steam.exe", outbound = "direct", ports = "27015-27030" }); ts.rules.Add(new Rule { process = "ads", outbound = "block" });
            File.WriteAllText(tf, Json.Write(SingBoxConfig.Tun(ts, new RunContext { MixedPort = 20808, SystemDns = "192.168.1.1" }, new[] { paths.Xray, paths.SingBox }), true)); string chk = Cmd("sing-box" + Paths.Ext, "check -c \"" + tf + "\""); check("tun config", chk.Trim() == "", chk);
            // a phone: its DNS questions arrive as UDP packets to an address nobody has, and the "dns" section answers them
            var ns = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); ns.Start(); int nsPort = ((IPEndPoint)ns.LocalEndpoint).Port; var nameServer = NameServer(ns);
            foreach (Server s in list.Where(x => x.name == "vless raw" || x.name == "tuic" || x.name == "custom json" || x.name == "json bare vless ws" || x.name == "json bare vless xhttp"))
            {
                var pp = Net.FreePorts(4); var ctx = new RunContext { AnswerDns = true, MixedPort = pp[0], MetricsPort = pp[1], SingBoxPort = pp[2], RelayPort = pp[3], Spare = Net.FreePorts(CustomConfig.PortsNeeded(s)) }; var st = new Settings { routing = "country", remoteDns = "tcp+local://127.0.0.1:" + nsPort, bypassLan = false }; string err = ""; byte[] a4 = null, a6 = null, https = null; int ms = -1; var procs = new List<CoreProcess>();
                try
                {
                    string f = Path.Combine(work, "phone.json"); File.WriteAllText(f, Json.Write(XrayConfig.Build(s, st, ctx), true));
                    if (ctx.SideServers.Count > 0) { string g = Path.Combine(work, "phsb.json"); File.WriteAllText(g, Json.Write(SingBoxConfig.Build(ctx.SideServers, ctx.SidePorts, st, ctx, "warning"))); procs.Add(CoreProcess.Start(paths.SingBox, "run -c \"" + g + "\"", core)); await procs[0].WaitReady(ctx.SidePorts.Last(), CancellationToken.None); }
                    procs.Add(CoreProcess.Start(paths.Xray, "run -c \"" + f + "\"", core)); await procs.Last().WaitReady(pp[0], CancellationToken.None);
                    a4 = await Ask(pp[0], "www.example.com", 1); a6 = await Ask(pp[0], "www.example.com", 28); https = await Ask(pp[0], "www.example.com", 65); ms = await Http.Delay(pp[0], set.testUrl, 8000, CancellationToken.None);
                }
                catch (Exception e) { err = e.ToString(); }
                finally { foreach (var p in procs) p.Dispose(); }
                check("phone dns A " + s.name, a4 != null && a4.Length > 16 && a4[7] == 1 && a4.Skip(a4.Length - 4).SequenceEqual(new byte[] { 198, 51, 100, 7 }), err + (a4 == null ? "no answer" : BitConverter.ToString(a4)));
                check("phone dns AAAA is empty " + s.name, a6 != null && a6[7] == 0, a6 == null ? "no answer" : BitConverter.ToString(a6)); check("phone dns HTTPS does not hang " + s.name, https != null, "no answer"); check("phone traffic " + s.name, ms > 0, err);
            }
            ns.Stop();
            int sp = -1; await t.One(list[0], set, false, port => { sp = port; return Task.FromResult(0); }, () => { }, CancellationToken.None); check("single instance", sp > 0, "");
        }
        hl.Stop(); try { Directory.Delete(work, true); } catch (IOException) { }
    }
}
