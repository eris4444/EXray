using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using EXray.Core;
using EXray.Sys;

namespace EXray.App
{
    /// <summary>Answers the interface. Requests are {id, m, a}; answers are {id, r} or {id, e}; events are {ev, d}.</summary>
    public sealed class Bridge
    {
        readonly MainForm form; readonly Store store; readonly Engine engine; readonly Paths paths; readonly Action<string> post; readonly SynchronizationContext ui = SynchronizationContext.Current;
        readonly System.Windows.Forms.Timer flush = new System.Windows.Forms.Timer { Interval = 250 }, minute = new System.Windows.Forms.Timer { Interval = 60000 };
        readonly Queue<string> log = new Queue<string>(); readonly List<string> newLog = new List<string>(); readonly List<JObj> newAct = new List<JObj>(); readonly Dictionary<string, JObj> newTests = new Dictionary<string, JObj>(); CancellationTokenSource test; JObj lastTraffic, update; long lastCheck;

        public Bridge(MainForm form, Store store, Engine engine, Paths paths, Action<string> post)
        {
            this.form = form; this.store = store; this.engine = engine; this.paths = paths; this.post = post;
            engine.Changed += () => Emit("state", State()); engine.Traffic += t => { lastTraffic = t; Emit("traffic", t); }; engine.Tested += s => Mark(s);
            engine.Log += l => { log.Enqueue(l); if (log.Count > 1500) log.Dequeue(); newLog.Add(l); if (newLog.Count > 1500) newLog.RemoveAt(0); }; engine.Activity += a => { newAct.Add(a); if (newAct.Count > 400) newAct.RemoveAt(0); };
            flush.Tick += (s, e) =>
            {
                if (newLog.Count > 0) { Emit("log", new JArr(newLog)); newLog.Clear(); } if (newAct.Count > 0) { Emit("activity", new JArr(newAct)); newAct.Clear(); } if (newTests.Count > 0) { Emit("tests", new JArr(newTests.Values)); newTests.Clear(); }
            }; flush.Start(); minute.Tick += (s, e) => Minute();
        }
        public bool Persian { get { return (store.Set.lang != "" ? store.Set.lang : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) == "fa"; } }
        public string T(string en, string fa) { return Persian ? fa : en; }
        void Emit(string ev, object d) { post(Json.Write(new JObj { { "ev", ev }, { "d", d } })); }
        void Toast(string kind, string text) { Emit("toast", new JObj { { "kind", kind }, { "text", text } }); }
        public void Resync() { Emit("state", State()); if (lastTraffic != null && engine.On) Emit("traffic", lastTraffic); }
        JObj State() { return Json.ToObj(engine.Now); }
        JArr Servers() { return new JArr(store.Servers.Select(s => { JObj o = Json.ToObj(s); if (s.raw.Length > 0) o["raw"] = "1"; return o; })); }
        JArr Subs() { return new JArr(store.Subs.Select(Json.ToObj)); }
        void Lists() { Emit("lists", new JObj { { "servers", Servers() }, { "subs", Subs() }, { "selected", store.Set.selected } }); }

        /// <summary>Runs a task started outside a request and shows its failure.</summary>
        public async void Guard(Task t) { try { await t; } catch (OperationCanceledException) { } catch (Exception e) when (!(e is OutOfMemoryException)) { Toast("error", e.Message); } }

        public async void Receive(string text)
        {
            JObj q; try { q = Json.ParseObj(text); } catch (JsonException) { return; }
            long id = q.Long("id"); JObj r = new JObj { { "id", id } };
            try { r["r"] = await Handle(q.Str("m"), q.Obj("a") ?? new JObj()); }
            catch (OperationCanceledException) { r["r"] = null; }
            catch (Exception e) when (!(e is OutOfMemoryException)) { if (!(e is FormatException || e is CoreException || e is HttpRequestException || e is IOException)) Program.Report(paths.Data, e); Exception d = e; if (e is HttpRequestException) while (d.InnerException != null) d = d.InnerException; r["e"] = d.Message; }
            post(Json.Write(r));
        }

        int Port { get { return engine.Now.state == "on" ? engine.Now.port : -1; } }
        static List<string> Ids(JObj a) { JArr l = a.Arr("ids"); return l == null ? new List<string>() : l.Strings(); }

        async Task<object> Handle(string m, JObj a)
        {
            switch (m)
            {
                case "init":
                    form.UiOpen(); // the answer to this request is the first thing the page may receive
                    var o = new JObj { { "version", Program.Version }, { "persian", Persian }, { "settings", Json.ToObj(store.Set) }, { "servers", Servers() }, { "subs", Subs() }, { "state", State() }, { "traffic", lastTraffic }, { "log", new JArr(log) }, { "window", form.WindowState2() }, { "dataDir", paths.Data }, { "lanIp", Net.LanAddress() }, { "recovered", store.Recovered }, { "update", update } };
                    ui.Post(_ => form.UiReady(), null); return o;
                case "win": form.Win(a.Str("op")); return null;
                case "open": Program.Open(a.Str("url")); return null;
                case "copy": SetClip(a.Str("text")); return null;
                case "clip": return Clip();
                case "connect": { string id = Util.First(a.Str("id"), store.Set.selected); if (store.Find(id) == null && store.Servers.Count > 0) id = store.Servers[0].id; await engine.Connect(id); return null; }
                case "disconnect": await engine.Disconnect(); return null;
                case "check": await engine.Check(); return null;
                case "best": return await Best(a.Str("sub"), a.Bool("all"));
                case "test": await Test(Ids(a), a.Str("kind")); return null;
                case "stopTest": if (test != null) test.Cancel(); return null;
                case "settings": return await SaveSettings(a);

                case "paste": { string t = Clip(); if (t.Trim() == "") throw new FormatException(T("The clipboard is empty", "کلیپ‌بورد خالی است")); return Import(t); }
                case "import": return Import(a.Str("text"));
                case "importFile": { var d = new OpenFileDialog { Title = T("Import servers", "وارد کردن سرورها"), Filter = "Servers|*.txt;*.json;*.yaml;*.yml;*.conf|All files|*.*", Multiselect = true }; if (d.ShowDialog(form) != DialogResult.OK) return null; return Import(string.Join("\n", d.FileNames.Select(f => new FileInfo(f).Length > 20000000 ? "" : File.ReadAllText(f))), d.FileNames); }
                case "scan": return await Scan();
                case "saveServer": return SaveServer(a.Obj("server"));
                case "server": { Server s = Need(a); JObj j = Json.ToObj(s); if (s.proto == "custom") j["raw"] = Json.Write(Json.Parse(s.raw), true); return j; }
                case "deleteServers": { var ids = new HashSet<string>(Ids(a)); if (engine.On && ids.Contains(engine.Now.server)) await engine.Disconnect(); store.Servers.RemoveAll(x => ids.Contains(x.id)); store.ServersChanged(); Lists(); return null; }
                case "duplicate": { Server s = Need(a), c = s.Copy(); c.id = Util.NewId(); c.sub = ""; c.name += " 2"; store.Servers.Insert(store.Servers.IndexOf(s) + 1, c); store.ServersChanged(); Lists(); return c.id; }
                case "fav": { Server s = Need(a); s.fav = a.Bool("on"); store.ServersChanged(); return null; }
                case "select": { Server s = Need(a); store.Set.selected = s.id; store.SettingsChanged(); return null; }
                case "cleanDead": { int n = store.Servers.RemoveAll(x => x.ping < 0 && x.sub == a.Str("sub") && !(engine.On && x.id == engine.Now.server)); store.ServersChanged(); Lists(); return n; }
                case "export": { var l = store.Servers.Where(x => Ids(a).Contains(x.id)).Select(x => x.proto == "custom" ? x.raw : ShareLinks.Export(x)).Where(x => x != null).ToList(); if (l.Count == 0) throw new FormatException(T("Nothing to copy", "چیزی برای کپی نیست")); SetClip(string.Join("\r\n", l)); return l.Count; }
                case "qr": { string t = a.Str("text"); if (t == "") { Server s = Need(a); t = ShareLinks.Export(s); if (t == null) throw new FormatException(T("A full JSON configuration has no share link", "کانفیگ کامل JSON لینک اشتراک ندارد")); } bool[,] b = Qr.Encode(t); int n = b.GetLength(0); var rows = new JArr(); for (int y = 0; y < n; y++) { var c = new char[n]; for (int x = 0; x < n; x++) c[x] = b[y, x] ? '1' : '0'; rows.Add(new string(c)); } return new JObj { { "text", t }, { "rows", rows } }; }
                case "config": { Server s = Need(a); Plan p = Plan.For(s); var c = new RunContext { MixedPort = store.Set.port, MetricsPort = 20001, SingBoxPort = 20002, RelayPort = 20003 }; string t = Json.Write(XrayConfig.Build(s, store.Set, c), true); return p.SingBox ? "// Xray\n" + t + "\n\n// sing-box\n" + Json.Write(SingBoxConfig.Build(new[] { s }, new[] { c.SingBoxPort }, store.Set, c, "warning"), true) : t; }

                case "saveSub": return await SaveSub(a);
                case "deleteSub": { string id = a.Str("id"); if (engine.On && store.Servers.Any(x => x.sub == id && x.id == engine.Now.server)) await engine.Disconnect(); store.Servers.RemoveAll(x => x.sub == id); store.Subs.RemoveAll(x => x.id == id); store.ServersChanged(); Lists(); return null; }
                case "updateSubs": { List<string> ids = Ids(a); return await UpdateSubs(store.Subs.Where(x => ids.Count == 0 ? x.enabled : ids.Contains(x.id)).ToList()); }

                case "clearLog": log.Clear(); newLog.Clear(); return null;
                case "dataFolder": Process.Start(new ProcessStartInfo(paths.Data) { UseShellExecute = true }); return null;
                case "backup": { var d = new SaveFileDialog { Title = T("Save a backup", "ذخیره‌ی پشتیبان"), Filter = "EXray backup|*.json", FileName = "EXray-backup-" + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".json" }; if (d.ShowDialog(form) != DialogResult.OK) return false; JObj b = store.Data(); b["settings"] = Json.ToObj(store.Set); File.WriteAllText(d.FileName, Json.Write(b, true)); return true; }
                case "restore": { var d = new OpenFileDialog { Title = T("Restore a backup", "بازگردانی پشتیبان"), Filter = "EXray backup|*.json" }; if (d.ShowDialog(form) != DialogResult.OK) return false; JObj b; try { b = Json.ParseObj(File.ReadAllText(d.FileName)); } catch (JsonException) { throw new FormatException("This file is not an EXray backup"); } await engine.Disconnect(); store.RestoreBackup(b); Program.Autostart(store.Set.autostart); form.ThemeChanged(); Emit("settings", Json.ToObj(store.Set)); Lists(); return true; }
                case "resetTotals": store.Set.totalUp = store.Set.totalDown = 0; store.SettingsChanged(); return null;
                case "terminal": { int p = engine.Now.port > 0 ? engine.Now.port : store.Set.port; string u = "http://127.0.0.1:" + p; SetClip(a.Str("shell") == "cmd" ? "set HTTP_PROXY=" + u + "& set HTTPS_PROXY=" + u : a.Str("shell") == "bash" ? "export HTTP_PROXY=" + u + " HTTPS_PROXY=" + u : "$env:HTTP_PROXY='" + u + "'; $env:HTTPS_PROXY='" + u + "'"); return null; }
                case "geo": await Updater.UpdateGeo(paths.Data, Port, p => ui.Post(_ => Emit("progress", new JObj { { "what", "geo" }, { "p", p } }), null)); paths.Assets = Path.Combine(paths.Data, "geo"); if (engine.On) await engine.Reconnect(); return null;
                case "checkUpdate": update = await Updater.Check(Port); lastCheck = Util.Now(); return update;
                case "installUpdate": { if (update == null) return null; string f = await Updater.Download(update, Path.Combine(paths.Data, "update"), Port, p => ui.Post(_ => Emit("progress", new JObj { { "what", "app" }, { "p", p } }), null)); Updater.Install(f); form.Quit(); return null; }
                default: throw new FormatException("Unknown request " + m);
            }
        }
        Server Need(JObj a) { Server s = store.Find(a.Str("id")); if (s == null) throw new FormatException(T("This server no longer exists", "این سرور دیگر وجود ندارد")); return s; }

        // ---------- clipboard and import ----------
        static string Clip() { for (int i = 0; i < 4; i++) try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch (ExternalException) { Thread.Sleep(40); } return ""; }
        static void SetClip(string t) { if (t != "") Clipboard.SetDataObject(t, true, 5, 60); }

        JObj Import(string text, string[] files = null)
        {
            ImportResult r = Importer.Parse(text, true); if (files != null && files.Length == 1) foreach (Server s in r.Servers.Where(x => x.proto == "wireguard" && x.name.StartsWith("WireGuard "))) s.name = Path.GetFileNameWithoutExtension(files[0]);
            int dup, n = store.Add(r.Servers, out dup); var subs = new List<Subscription>();
            foreach (string u in r.Urls.Distinct()) { if (store.Subs.Any(x => x.url == u)) { dup++; subs.Add(store.Subs.First(x => x.url == u)); continue; } string name = ""; Uri uri; string url = u; int h = u.IndexOf('#'); if (h > 0) { name = ShareLinks.Dec(u.Substring(h + 1)); url = u.Substring(0, h); } if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) { r.Fail("Invalid address"); continue; } var s = new Subscription { id = Util.NewId(), url = url, name = name }; store.Subs.Add(s); subs.Add(s); }
            if (n == 0 && dup == 0 && subs.Count == 0) throw new FormatException(r.FirstError != "" ? r.FirstError : "No servers were found in this text");
            if (subs.Count > 0) { store.ServersChanged(); Guard(UpdateSubs(subs)); } Lists(); return new JObj { { "added", n }, { "dup", dup }, { "failed", r.Failed }, { "error", r.FirstError }, { "subs", subs.Count } };
        }
        /// <summary>exray://import/&lt;link&gt; from a web page, or a plain share link.</summary>
        public void Link(string l)
        {
            foreach (string p in new[] { "exray://install-sub?url=", "exray://import?url=", "exray://import/", "exray://" }) if (l.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { l = ShareLinks.Dec(l.Substring(p.Length)); break; }
            Emit("link", l); // the interface asks before adding anything a web page sent
        }

        async Task<object> Scan()
        {
            bool hide = form.WindowState != FormWindowState.Minimized; double o = form.Opacity; if (hide) { form.Hide(); await Task.Delay(350); } string found = null;
            try
            {
                foreach (Screen sc in Screen.AllScreens)
                {
                    Rectangle b = sc.Bounds; byte[] g = new byte[b.Width * b.Height];
                    using (var bmp = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppRgb))
                    {
                        using (Graphics gr = Graphics.FromImage(bmp)) gr.CopyFromScreen(b.Location, Point.Empty, b.Size); BitmapData d = bmp.LockBits(new Rectangle(Point.Empty, b.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); var row = new byte[d.Stride];
                        for (int y = 0; y < b.Height; y++) { Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, row.Length); for (int x = 0; x < b.Width; x++) g[y * b.Width + x] = (byte)((row[x * 4] * 29 + row[x * 4 + 1] * 150 + row[x * 4 + 2] * 77) >> 8); } bmp.UnlockBits(d);
                    }
                    found = await Task.Run(() => Qr.Decode(g, b.Width, b.Height)); if (found != null) break;
                }
            }
            finally { if (hide) form.ShowWindow(); }
            if (found == null) throw new FormatException(T("No QR code was found on the screen", "کد QR روی صفحه پیدا نشد")); return Import(found);
        }

        object SaveServer(JObj o)
        {
            if (o == null) throw new FormatException("Nothing to save"); Server s = Json.To<Server>(o), old = store.Find(s.id); s.addr = s.addr.Trim().Trim('[', ']'); s.name = s.name.Trim();
            if (s.proto == "custom") { List<Server> l = Importer.Parse(s.raw, false).Servers; if (l.Count != 1 || l[0].proto != "custom") throw new FormatException(T("This is not a complete Xray configuration", "این یک کانفیگ کامل Xray نیست")); Server c = l[0]; c.id = s.id; c.name = s.name != "" ? s.name : c.name; c.sub = s.sub; c.fav = s.fav; s = c; }
            else
            {
                if (s.addr == "") throw new FormatException(T("Enter the server address", "آدرس سرور را وارد کنید")); if (s.port < 1 || s.port > 65535) throw new FormatException(T("The port must be between 1 and 65535", "پورت باید بین ۱ تا ۶۵۵۳۵ باشد"));
                object ex; if (s.extra.Trim() != "" && !(Json.TryParse(s.extra, out ex) && ex is JObj)) throw new FormatException(T("The XHTTP extra field is not valid JSON", "فیلد extra یک JSON معتبر نیست")); if (s.fm.Trim() != "" && !(Json.TryParse(s.fm, out ex) && ex is JObj)) throw new FormatException(T("The final mask field is not valid JSON", "فیلد final mask یک JSON معتبر نیست"));
                if (s.name == "") s.name = s.addr + ":" + s.port;
            }
            if (old == null) { s.id = Util.NewId(); store.Servers.Add(s); } else { if (old.Key() != s.Key()) { s.ping = 0; s.speed = 0; } store.Servers[store.Servers.IndexOf(old)] = s; }
            store.ServersChanged(); Lists(); if (engine.On && engine.Now.server == s.id && old != null && Json.Write(Json.ToObj(old)) != Json.Write(Json.ToObj(s))) Guard(engine.Reconnect()); return s.id;
        }

        // ---------- subscriptions ----------
        async Task<object> SaveSub(JObj a)
        {
            string url = a.Str("url").Trim(); Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) throw new FormatException(T("The address must start with http:// or https://", "آدرس باید با http://‎ یا https://‎ شروع شود"));
            Subscription s = store.Subs.FirstOrDefault(x => x.id == a.Str("id")); bool changed = s == null || s.url != url || s.ua != a.Str("ua").Trim(); if (s == null) { if (store.Subs.Any(x => x.url == url)) throw new FormatException(T("This subscription is already here", "این اشتراک قبلاً اضافه شده")); s = new Subscription { id = Util.NewId() }; store.Subs.Add(s); }
            s.name = a.Str("name").Trim(); s.url = url; s.ua = a.Str("ua").Trim(); s.enabled = a.Bool("enabled", true); store.ServersChanged(); Lists(); return changed ? await UpdateSubs(new List<Subscription> { s }) : null;
        }
        readonly HashSet<string> updating = new HashSet<string>();
        async Task<JObj> UpdateSubs(List<Subscription> list)
        {
            int ok = 0, servers = 0; var errors = new JArr(); list = list.Where(x => updating.Add(x.id)).ToList(); Emit("updating", new JArr(updating));
            await Task.WhenAll(list.Select(async s =>
            {
                try
                {
                    var routes = engine.Now.state == "on" ? new[] { engine.Now.port, 0 } : new[] { -1, 0 }; List<Server> l = await SubUpdater.Fetch(s, routes, Program.Version); if (!store.Subs.Contains(s)) return;
                    store.ReplaceSub(s, l); s.updated = Util.Now(); s.error = ""; ok++; servers += l.Count; if (s.name == "") s.name = new Uri(s.url).Host;
                }
                catch (Exception e) when (e is FormatException || e is IOException || e is ArgumentException) { s.error = e.Message; if (s.name == "") { Uri u; s.name = Uri.TryCreate(s.url, UriKind.Absolute, out u) ? u.Host : "Subscription"; } errors.Add(s.name + ": " + e.Message); }
                finally { updating.Remove(s.id); tried[s.id] = Util.Now(); }
            }));
            store.ServersChanged(); Emit("updating", new JArr(updating)); Lists(); var r = new JObj { { "ok", ok }, { "servers", servers }, { "errors", errors } }; Emit("subsDone", r); return r;
        }
        readonly Dictionary<string, long> tried = new Dictionary<string, long>();

        // ---------- tests ----------
        void Mark(Server s) { newTests[s.id] = new JObj { { "id", s.id }, { "ping", s.ping }, { "speed", s.speed } }; }
        async Task Test(List<string> ids, string kind)
        {
            if (test != null) test.Cancel(); var mine = test = new CancellationTokenSource(); CancellationToken ct = mine.Token; var want = new HashSet<string>(ids); List<Server> list = store.Servers.Where(x => want.Contains(x.id)).ToList(); bool tun = engine.TunActive; Emit("testing", new JObj { { "on", true }, { "kind", kind }, { "ids", new JArr(list.Select(x => x.id)) } });
            try
            {
                var t = new Tester(paths);
                if (kind == "speed") foreach (Server s in list) { long v = await t.Speed(s, store.Set, tun, p => ui.Post(_ => { if (test == mine) { s.speed = p; Mark(s); } }, null), ct); s.speed = v; Mark(s); }
                else if (kind == "tcp") { using (var gate = new SemaphoreSlim(32)) await Task.WhenAll(list.Select(async s => { await gate.WaitAsync(ct); try { s.ping = await Tester.TcpPing(s, ct); Mark(s); } finally { gate.Release(); } })); }
                else await t.Latency(list, store.Set, tun, (s, ms) => ui.Post(_ => { s.ping = ms; Mark(s); }, null), ct);
            }
            catch (OperationCanceledException) { }
            finally { store.ServersChanged(); if (test == mine) { test = null; await Task.Delay(260); Emit("testing", new JObj { { "on", false } }); } }
        }
        async Task<object> Best(string sub, bool all)
        {
            if (test != null) test.Cancel(); var mine = test = new CancellationTokenSource(); List<Server> l = store.Servers.Where(x => all || x.sub == sub).ToList(); if (l.Count == 0) throw new FormatException(T("There are no servers to test", "سروری برای تست نیست")); Emit("testing", new JObj { { "on", true }, { "kind", "best" }, { "ids", new JArr(l.Select(x => x.id)) } }); Server b;
            try { b = await engine.FindBest(l, mine.Token); } finally { if (test == mine) { test = null; Emit("testing", new JObj { { "on", false } }); } }
            if (b == null) throw new FormatException(T("None of these servers answered", "هیچ‌کدام از این سرورها جواب ندادند")); await engine.Connect(b.id); return b.name;
        }

        // ---------- settings ----------
        static readonly string[] Live = { "port", "lan", "lanUser", "lanPass", "mode", "routing", "country", "blockAds", "blockQuic", "bypassLan", "domainStrategy", "rules", "remoteDns", "directDns", "ipv6", "fragment", "fragPackets", "fragLength", "fragDelay", "mux", "muxConcurrency", "fingerprint", "tunStack", "tunMtu", "logLevel" };
        async Task<object> SaveSettings(JObj a)
        {
            JObj before = Json.ToObj(store.Set); Settings n = Json.To<Settings>(before); foreach (string k in new[] { "totalUp", "totalDown", "selected", "winW", "winH", "winX", "winY", "winMax" }) a.Remove(k); Json.Fill(n, a); foreach (Rule r in n.rules) if (r.id == "") r.id = Util.NewId();
            if (n.port < 1024 || n.port > 65000) throw new FormatException(T("The port must be between 1024 and 65000", "پورت باید بین ۱۰۲۴ تا ۶۵۰۰۰ باشد")); if (n.lanUser != "" != (n.lanPass != "")) throw new FormatException(T("Enter both a user name and a password, or neither", "نام کاربری و رمز را با هم وارد کنید یا هر دو را خالی بگذارید"));
            Uri u; if (!Uri.TryCreate(n.testUrl, UriKind.Absolute, out u) || !u.Scheme.StartsWith("http")) n.testUrl = new Settings().testUrl; if (!Uri.TryCreate(n.speedUrl, UriKind.Absolute, out u) || !u.Scheme.StartsWith("http")) n.speedUrl = new Settings().speedUrl;
            System.Text.RegularExpressions.Regex range = new System.Text.RegularExpressions.Regex(@"^\d+(-\d+)?$"); if (!range.IsMatch(n.fragLength) || n.fragLength.StartsWith("0")) n.fragLength = new Settings().fragLength; if (!range.IsMatch(n.fragDelay)) n.fragDelay = new Settings().fragDelay; if (n.fragPackets != "tlshello" && !System.Text.RegularExpressions.Regex.IsMatch(n.fragPackets, @"^[1-9]\d*-\d+$")) n.fragPackets = "tlshello";
            n.muxConcurrency = Math.Max(1, Math.Min(1024, n.muxConcurrency)); n.subHours = Math.Max(0, Math.Min(720, n.subHours)); store.Set = n; store.SettingsChanged(); JObj after = Json.ToObj(n);
            if (before.Bool("autostart") != n.autostart) Program.Autostart(n.autostart); if (before.Str("theme") != n.theme) form.ThemeChanged(); Emit("settings", after);
            if (engine.Now.state != "off" && Live.Any(k => Json.Write(before[k]) != Json.Write(after[k]))) await engine.Reconnect(); return after;
        }
        public void SetMode(string mode) { Guard(SaveSettings(new JObj { { "mode", mode } })); }

        // ---------- background work ----------
        public void StartTimers() { minute.Start(); ui.Post(async _ => { await Task.Delay(8000); Minute(); }, null); }
        void Minute()
        {
            long now = Util.Now(); Settings s = store.Set;
            if (s.subHours > 0) { var due = store.Subs.Where(x => { long t; tried.TryGetValue(x.id, out t); return x.enabled && now - x.updated > (x.hours > 0 ? x.hours : s.subHours) * 3600L && now - t > 1800; }).ToList(); if (due.Count > 0) Guard(UpdateSubs(due)); }
            if (s.checkUpdates && now - lastCheck > 12 * 3600) { lastCheck = now; Guard(AutoCheck()); }
        }
        async Task AutoCheck()
        {
            try { JObj u = await Updater.Check(Port); if (u == null) return; bool fresh = update == null; update = u; Emit("update", u); if (fresh && !form.Visible) form.Notify(T("EXray " + u.Str("version") + " is available", "نسخه‌ی " + u.Str("version") + " آماده است"), T("Open EXray to install it.", "برای نصب، EXray را باز کنید.")); }
            catch (HttpRequestException) { } catch (TaskCanceledException) { } catch (JsonException) { }
        }
    }
}
