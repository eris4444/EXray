using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EXray.Core;
using EXray.Sys;

namespace EXray.App
{
    /// <summary>The connection: starts the cores, switches the Windows proxy or TUN, watches health and traffic. All members run on the UI thread.</summary>
    public sealed class Engine
    {
        public sealed class Status
        {
            public string state = "off";           // off | connecting | on | reconnecting
            public string server = "", mode = "", error = "", ip = "", cc = "", core = "";
            public int port, lanPort, ping;
            public long since;
            public bool checking, plain;
        }

        readonly Store store; readonly Paths paths; readonly SynchronizationContext ui; readonly SystemProxy proxy; readonly Tun tun; readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        readonly List<CoreProcess> cores = new List<CoreProcess>(); CancellationTokenSource op = new CancellationTokenSource(), life = new CancellationTokenSource(); string tunKey = ""; int epoch;
        public readonly Status Now = new Status();
        public event Action Changed; public event Action<JObj> Traffic; public event Action<string> Log; public event Action<JObj> Activity; public event Action<string, string> Notice; // kind, text

        public Engine(Store store, Paths paths, string exe)
        {
            this.store = store; this.paths = paths; ui = SynchronizationContext.Current;
            proxy = new SystemProxy(paths.Data); tun = new Tun(exe, paths.SingBox, paths.Run);
            tun.Died += () => ui.Post(_ => { if (Now.state == "on") Crash("The TUN adapter stopped"); }, null);
        }
        /// <summary>Repairs the Windows proxy if the previous run ended without cleaning up.</summary>
        public void Recover() { try { proxy.Restore(); } catch (Exception e) when (e is IOException || e is System.ComponentModel.Win32Exception || e is UnauthorizedAccessException) { } }

        public bool On { get { return Now.state == "on" || Now.state == "reconnecting"; } }
        public bool TunActive { get { return tun.Running; } }
        void Fire() { if (Changed != null) Changed(); }

        // ---------- connect ----------
        public async Task Connect(string id)
        {
            Server s = store.Find(id); if (s == null) throw new FormatException("Choose a server first");
            op.Cancel(); var mine = op = new CancellationTokenSource(); Now.state = "connecting"; Now.server = s.id; Now.error = ""; Now.ip = Now.cc = ""; Now.ping = 0; Now.checking = false; Fire();
            if (store.Set.selected != s.id) { store.Set.selected = s.id; store.SettingsChanged(); }
            await gate.WaitAsync();
            try { mine.Token.ThrowIfCancellationRequested(); await Start(s, mine.Token); }
            catch (OperationCanceledException) { if (op == mine) { Down(true); SetOff(""); } }
            catch (Exception e) when (!(e is OutOfMemoryException)) { if (op == mine) { Down(true); SetOff(e.Message); } else StopCores(); }
            finally { gate.Release(); }
        }
        public async Task Disconnect()
        {
            op.Cancel(); op = new CancellationTokenSource(); await gate.WaitAsync();
            try { Down(true); SetOff(""); } finally { gate.Release(); }
        }
        public Task Reconnect() { return Now.state == "off" ? Task.FromResult(0) : Connect(Now.server); }
        void SetOff(string error) { Now.state = "off"; Now.error = error; Now.since = 0; Now.ip = Now.cc = ""; Now.ping = 0; Now.checking = false; Now.port = Now.lanPort = 0; Fire(); }

        void StopCores() { life.Cancel(); life = new CancellationTokenSource(); epoch++; foreach (CoreProcess c in cores) c.Dispose(); cores.Clear(); }
        void Down(bool restoreSystem)
        {
            StopCores(); if (!restoreSystem) return;
            tun.Stop(); tunKey = ""; try { proxy.Restore(); } catch (Exception e) when (e is IOException || e is System.ComponentModel.Win32Exception) { Say("The Windows proxy setting could not be restored: " + e.Message); }
        }
        void Say(string t) { if (Log != null) Log("EXray: " + t); }

        async Task Start(Server s, CancellationToken ct)
        {
            StopCores(); Settings set = store.Set;
            List<int> free = Net.FreePorts(3); var c = new RunContext { MixedPort = Net.FreePort(set.port), MetricsPort = free[0], SingBoxPort = free[1], RelayPort = free[2], Tun = set.mode == "tun", SystemDns = Net.SystemDns(), Spare = Net.FreePorts(CustomConfig.PortsNeeded(s)) };
            foreach (Server v in CustomConfig.NeedPin(s)) c.Pins[v.id] = await Tester.FetchPin(v); ct.ThrowIfCancellationRequested();
            JObj cfg = XrayConfig.Build(s, set, c); string inTag = XrayConfig.InboundTag(cfg); int me = ++epoch; Action died = () => ui.Post(_ => { if (epoch == me && Now.state == "on") Crash("The core stopped"); }, null);
            if (c.SideServers.Count > 0)
            {
                CoreProcess b = Run(paths.SingBox, "sing-box.json", SingBoxConfig.Build(c.SideServers, c.SidePorts, set, c, set.logLevel), died); await b.WaitReady(c.SidePorts.Last(), ct);
            }
            CoreProcess x = Run(paths.Xray, "xray.json", cfg, died); await x.WaitReady(c.MixedPort, ct);

            if (set.mode == "tun")
            {
                // Another program's proxy would take the browsers past the tunnel, or into nothing once that program is closed.
                try { proxy.Clear(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception) { Say("The Windows proxy setting could not be changed: " + e.Message); }
                JObj t = SingBoxConfig.Tun(set, c, new[] { paths.Xray, paths.SingBox }); string key = Json.Write(t);
                if (!tun.Running || tunKey != key) { tunKey = ""; await tun.Start(t, ct); tunKey = key; }
            }
            else
            {
                if (tun.Running) { tun.Stop(); tunKey = ""; }
                if (set.mode == "system") proxy.Set(c.MixedPort); else proxy.Restore();
            }
            ct.ThrowIfCancellationRequested();
            Now.state = "on"; Now.mode = set.mode; Now.port = c.MixedPort; Now.lanPort = set.lan ? XrayConfig.LanPort(c.MixedPort) : 0; Now.since = Util.Now(); Now.core = c.SideServers.Count > 0 ? "sing-box" : "Xray"; Now.plain = c.Plain; Fire();
            Count(c.MetricsPort, inTag, s.proto == "custom", life.Token); Health(s.id, life.Token);
        }
        CoreProcess Run(string exe, string file, JObj cfg, Action died)
        {
            string f = Path.Combine(paths.Run, file); File.WriteAllText(f, Json.Write(cfg, true)); CoreProcess p = CoreProcess.Start(exe, "run -c \"" + f + "\"", paths.Assets, OnLine, died); cores.Add(p); return p;
        }

        async void Crash(string why)
        {
            string id = Now.server; Say(why + ", reconnecting"); var mine = op; StopCores();
            for (int i = 0; i < 5; i++)
            {
                Now.state = "reconnecting"; Now.checking = false; Fire(); await Task.Delay(Math.Min(15000, 1000 << i)); if (op != mine) return;
                Server s = store.Find(id); if (s == null) break;
                await gate.WaitAsync();
                try { if (op != mine) return; await Start(s, mine.Token); return; }
                catch (OperationCanceledException) { return; }
                catch (Exception e) when (!(e is OutOfMemoryException)) { why = e.Message; Say(why); }
                finally { gate.Release(); }
            }
            if (op != mine) return; Down(true); SetOff(why); if (Notice != null) Notice("lost", why);
        }

        // ---------- health ----------
        async void Health(string id, CancellationToken ct)
        {
            int bad = 0;
            try
            {
                await Check(ct);
                while (true)
                {
                    await Task.Delay(Now.ping > 0 ? 60000 : 12000, ct);
                    int ms = await Http.Delay(Now.port, store.Set.testUrl, 8000, ct); ct.ThrowIfCancellationRequested(); bool was = Now.ping > 0; Now.ping = ms; Fire();
                    if (ms > 0) { bad = 0; if (!was) await Check(ct); continue; }
                    if (++bad < 2 || !store.Set.autoSwitch) continue;
                    Server cur = store.Find(id); Server best = await FindBest(store.Servers.Where(x => x.id != id && (cur == null || x.sub == cur.sub)).Take(80).ToList(), ct); if (best == null) { bad = 0; continue; }
                    if (Notice != null) Notice("switched", best.name); var _ = Connect(best.id); return;
                }
            }
            catch (OperationCanceledException) { }
        }
        public async Task Check(CancellationToken ct = default(CancellationToken))
        {
            if (Now.state != "on") return; int port = Now.port; Now.checking = true; Fire();
            int ms = await Http.Delay(port, store.Set.testUrl, 8000, ct); if (ct.IsCancellationRequested || Now.port != port) return; Now.ping = ms; Now.checking = false; Fire(); if (ms <= 0) return;
            Server s = store.Find(Now.server); if (s != null && s.ping != ms) { s.ping = ms; store.ServersChanged(); }
            try
            {
                string t; using (HttpClient c = Http.Client(port, 8000)) t = await c.GetStringAsync("https://www.cloudflare.com/cdn-cgi/trace"); if (ct.IsCancellationRequested || Now.port != port || Now.state != "on") return;
                foreach (string l in t.Split('\n')) { if (l.StartsWith("ip=")) Now.ip = l.Substring(3).Trim(); if (l.StartsWith("loc=")) Now.cc = l.Substring(4).Trim().ToUpperInvariant(); }
                if (s != null && Now.cc.Length == 2 && s.cc != Now.cc) { s.cc = Now.cc; store.ServersChanged(); } Fire();
            }
            catch (HttpRequestException) { } catch (TaskCanceledException) { }
        }

        public async Task<Server> FindBest(List<Server> list, CancellationToken ct)
        {
            Server best = null; object l = new object(); var t = new Tester(paths);
            await t.Latency(list, store.Set, tun.Running, (s, ms) => { lock (l) { s.ping = ms; if (ms > 0 && (best == null || ms < best.ping)) best = s; } ui.Post(_ => { if (Tested != null) Tested(s); }, null); }, ct); store.ServersChanged(); return best;
        }
        public event Action<Server> Tested;

        // ---------- traffic ----------
        async void Count(int port, string inTag, bool whole, CancellationToken ct)
        {
            long pu = 0, pd = 0, su = 0, sd = 0, du0 = 0, dd0 = 0; var sw = System.Diagnostics.Stopwatch.StartNew();
            using (HttpClient c = Http.Client(0, 3000))
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        JObj v = Json.ParseObj(await c.GetStringAsync("http://127.0.0.1:" + port + "/debug/vars")); if (ct.IsCancellationRequested) return;
                        JObj st = v.Obj("stats") ?? new JObj(), o = whole ? Get(st, "inbound", inTag) : Get(st, "outbound", "proxy"), d = Get(st, "outbound", "direct");
                        long u = o.Long("uplink"), n = o.Long("downlink"), du = whole ? 0 : d.Long("uplink"), dd = whole ? 0 : d.Long("downlink"); double sec = Math.Max(0.2, sw.Elapsed.TotalSeconds); sw.Restart();
                        long a = Math.Max(0, u - pu), b = Math.Max(0, n - pd); pu = u; pd = n; su += a; sd += b; store.Set.totalUp += a; store.Set.totalDown += b; if (a + b > 0) store.SettingsChanged();
                        if (Traffic != null) Traffic(new JObj { { "up", (long)(a / sec) }, { "down", (long)(b / sec) }, { "sup", su }, { "sdown", sd }, { "direct", (long)((Math.Max(0, du - du0) + Math.Max(0, dd - dd0)) / sec) }, { "tup", store.Set.totalUp }, { "tdown", store.Set.totalDown } }); du0 = du; dd0 = dd;
                    }
                    catch (HttpRequestException) { } catch (TaskCanceledException) { } catch (JsonException) { }
                    try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { return; }
                }
        }
        static JObj Get(JObj o, params string[] path) { foreach (string p in path) { o = o == null ? null : o.Obj(p); } return o ?? new JObj(); }

        // ---------- output of the cores ----------
        static readonly Regex Access = new Regex(@"from (?:tcp:|udp:)?(\S+):(\d+) accepted (?:(tcp|udp):)?(\S+) \[(\S+) (?:->|>>|==) ?(\S+?)\]", RegexOptions.Compiled);
        void OnLine(string l)
        {
            Match m = Access.Match(l);
            if (!m.Success) { if (!l.Contains("from DNS accepted") && !l.StartsWith("Xray ") && !l.StartsWith("A unified")) ui.Post(_ => { if (Log != null) Log(l); }, null); return; }
            string tag = m.Groups[5].Value; if (tag.StartsWith("relay") || tag.StartsWith("dns-")) return;
            string t = m.Groups[4].Value; string net = m.Groups[3].Value == "udp" ? "udp" : "tcp"; int i = t.IndexOf("//", StringComparison.Ordinal); if (i >= 0) { t = t.Substring(i + 2); int e = t.IndexOf('/'); if (e >= 0) t = t.Substring(0, e); }
            int p; string app = tag != "lan" && int.TryParse(m.Groups[2].Value, out p) && net == "tcp" ? Net.ProcessByPort(p) : tag == "lan" ? m.Groups[1].Value : ""; if (app == "sing-box") app = "";
            var o = new JObj { { "t", DateTimeOffset.Now.ToUnixTimeMilliseconds() }, { "app", app }, { "net", net }, { "to", t }, { "out", m.Groups[6].Value } }; ui.Post(_ => { if (Activity != null) Activity(o); }, null);
        }

        /// <summary>Called when the program ends. Must not wait on the UI thread's own work.</summary>
        public void Shutdown() { op.Cancel(); Down(true); Now.state = "off"; }
    }
}
