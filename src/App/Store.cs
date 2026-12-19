using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using EXray.Core;
using EXray.Sys;

namespace EXray.App
{
    /// <summary>Servers, subscriptions and settings on disk. Used from the UI thread only.</summary>
    public sealed class Store
    {
        readonly string dir; readonly UiTimer timer = new UiTimer { Interval = 700 };
        bool dirtyServers, dirtySettings;
        public List<Server> Servers = new List<Server>(); public List<Subscription> Subs = new List<Subscription>(); public Settings Set = new Settings();
        public bool Recovered { get; private set; }

        public Store(string dir)
        {
            this.dir = dir; Directory.CreateDirectory(dir);
            JObj s = Load("settings.json"); if (s != null) Set = Json.To<Settings>(s); if (Set.Upgrade()) SettingsChanged();
            JObj d = Load("servers.json"); if (d != null) ReadData(d);
            timer.Tick += (a, b) => Flush();
        }
        void ReadData(JObj d)
        {
            Servers = List<Server>(d.Arr("servers")); Subs = List<Subscription>(d.Arr("subs"));
            var seen = new HashSet<string>(); foreach (Server x in Servers) if (x.id == "" || !seen.Add(x.id)) { x.id = Util.NewId(); seen.Add(x.id); }
            var known = new HashSet<string>(Subs.Select(x => x.id)); foreach (Server x in Servers) if (x.sub != "" && !known.Contains(x.sub)) x.sub = "";
        }
        static List<T> List<T>(JArr a) where T : new() { return a == null ? new List<T>() : a.Objects().Select(Json.To<T>).ToList(); }

        JObj Load(string name)
        {
            string f = Path.Combine(dir, name);
            foreach (string p in new[] { f, f + ".bak" })
            {
                if (!File.Exists(p)) continue;
                try { JObj o = Json.ParseObj(File.ReadAllText(p)); if (p != f) Recovered = true; return o; }
                catch (JsonException) { } catch (IOException) { }
            }
            return null;
        }
        /// <summary>Writes a new file first and swaps it in, so a power cut never leaves half a file. The previous version stays as .bak.</summary>
        static void Save(string f, string text)
        {
            string t = f + ".tmp"; using (var s = new FileStream(t, FileMode.Create, FileAccess.Write)) { byte[] b = new UTF8Encoding(false).GetBytes(text); s.Write(b, 0, b.Length); s.Flush(true); }
#if ANDROID
            if (File.Exists(f)) File.Copy(f, f + ".bak", true); File.Move(t, f, true); // Android does not allow the links File.Replace uses
#else
            if (File.Exists(f)) File.Replace(t, f, f + ".bak", true); else File.Move(t, f);
#endif
        }
        public JObj Data() { return new JObj { { "version", 1 }, { "subs", new JArr(Subs.Select(Json.ToObj)) }, { "servers", new JArr(Servers.Select(Json.ToObj)) } }; }
        public void ServersChanged() { dirtyServers = true; timer.Start(); }
        public void SettingsChanged() { dirtySettings = true; timer.Start(); }
        public void Flush()
        {
            timer.Stop();
            try
            {
                if (dirtyServers) { Save(Path.Combine(dir, "servers.json"), Json.Write(Data())); dirtyServers = false; }
                if (dirtySettings) { Save(Path.Combine(dir, "settings.json"), Json.Write(Set, true)); dirtySettings = false; }
            }
            catch (IOException) { timer.Start(); } catch (UnauthorizedAccessException) { timer.Start(); }
        }
        public void RestoreBackup(JObj o)
        {
            if (o.Arr("servers") == null) throw new FormatException("This file is not an EXray backup");
            ReadData(o); if (o.Obj("settings") != null) { Settings n = Json.To<Settings>(o.Obj("settings")); n.winW = Set.winW; n.winH = Set.winH; n.winX = Set.winX; n.winY = Set.winY; n.winMax = Set.winMax; n.Upgrade(); Set = n; SettingsChanged(); }
            ServersChanged();
        }
        public Server Find(string id) { return Servers.FirstOrDefault(x => x.id == id); }

        // ---------- adding ----------
        public int Add(IEnumerable<Server> list, out int duplicates)
        {
            var have = new HashSet<string>(Servers.Where(x => x.sub == "").Select(x => x.Key())); int added = 0; duplicates = 0;
            foreach (Server s in list) { if (!have.Add(s.Key())) { duplicates++; continue; } s.id = Util.NewId(); s.sub = ""; Servers.Add(s); added++; }
            if (added > 0) ServersChanged(); return added;
        }

        /// <summary>Replaces a subscription's servers, keeping test results, favourites and the selection of servers that are still there.</summary>
        public void ReplaceSub(Subscription sub, List<Server> fresh)
        {
            List<Server> old = Servers.Where(x => x.sub == sub.id).ToList(); int at = Servers.FindIndex(x => x.sub == sub.id); if (at < 0) at = Servers.Count;
            var byKey = old.GroupBy(x => x.Key()).ToDictionary(g => g.Key, g => new Queue<Server>(g)); var used = new HashSet<string>(); var later = new List<Server>();
            foreach (Server s in fresh)
            {
                s.sub = sub.id; s.id = ""; Queue<Server> q; if (!byKey.TryGetValue(s.Key(), out q) || q.Count == 0) { later.Add(s); continue; }
                Server o = q.Dequeue(); s.id = o.id; s.ping = o.ping; s.speed = o.speed; s.fav = o.fav; s.cc = o.cc; s.core = o.core; used.Add(o.id);
            }
            // a server whose credentials or address changed is recognised by its name
            foreach (Server s in later) { Server o = old.FirstOrDefault(x => !used.Contains(x.id) && x.name == s.name && x.proto == s.proto); if (o != null) { s.id = o.id; s.fav = o.fav; used.Add(o.id); } else s.id = Util.NewId(); }
            Servers.RemoveAll(x => x.sub == sub.id); Servers.InsertRange(Math.Min(at, Servers.Count), fresh); ServersChanged();
        }
    }

    public static class SubUpdater
    {
        /// <summary>Downloads a subscription. Tries the given proxy ports in order: n = local port, 0 = direct, -1 = Windows setting.</summary>
        public static async Task<List<Server>> Fetch(Subscription s, int[] routes, string version)
        {
            Uri u; if (!Uri.TryCreate(s.url.Trim(), UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) throw new FormatException("The subscription address must start with http:// or https://");
            Exception last = null;
            foreach (int route in routes)
            {
                try
                {
                    using (HttpClient c = Http.Client(route, 20000))
                    using (var q = new HttpRequestMessage(HttpMethod.Get, u))
                    {
                        c.MaxResponseContentBufferSize = 24 * 1024 * 1024;
                        q.Headers.TryAddWithoutValidation("User-Agent", s.ua != "" ? s.ua : "EXray/" + version); q.Headers.TryAddWithoutValidation("Accept", "*/*");
                        if (u.UserInfo != "") q.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.UnescapeDataString(u.UserInfo))));
                        using (HttpResponseMessage r = await c.SendAsync(q))
                        {
                            if (!r.IsSuccessStatusCode) throw new FormatException(r.StatusCode == HttpStatusCode.NotFound ? "The server does not know this subscription (404)" : "The server answered with error " + (int)r.StatusCode);
                            ImportResult res = Importer.Parse(await r.Content.ReadAsStringAsync(), false);
                            if (res.Servers.Count == 0) throw new FormatException(res.FirstError != "" ? res.FirstError : "The subscription is empty");
                            Info(s, r); return res.Servers;
                        }
                    }
                }
                catch (HttpRequestException e) { last = e; } catch (TaskCanceledException e) { last = e; }
            }
            Exception d = last; while (d != null && d.InnerException != null) d = d.InnerException;
            throw new FormatException(last is TaskCanceledException ? "The subscription server did not answer in time" : "Could not reach the subscription server: " + (d == null ? "" : d.Message));
        }

        static string Head(HttpResponseMessage r, string n)
        {
            IEnumerable<string> v; if (r.Headers.TryGetValues(n, out v) || r.Content.Headers.TryGetValues(n, out v)) return string.Join(",", v).Trim(); return "";
        }
        static void Info(Subscription s, HttpResponseMessage r)
        {
            s.used = s.total = s.expire = 0;
            s.info = Head(r, "subscription-userinfo").Contains("=");
            foreach (string kv in Head(r, "subscription-userinfo").Split(';'))
            {
                int e = kv.IndexOf('='); double v; if (e < 0 || !double.TryParse(kv.Substring(e + 1).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) || v < 0 || v > 9e18) continue;
                switch (kv.Substring(0, e).Trim().ToLowerInvariant()) { case "upload": case "download": s.used += (long)v; break; case "total": s.total = (long)v; break; case "expire": s.expire = (long)(v > 1e11 ? v / 1000 : v); break; }
            }
            string t = Head(r, "profile-title"); if (t.StartsWith("base64:")) t = ShareLinks.B64OrNull(t.Substring(7)) ?? "";
            if (s.name == "" && t != "") s.name = t.Trim();
            s.web = Web(Head(r, "profile-web-page-url")); s.support = Web(Head(r, "support-url"));
            double h; s.hours = double.TryParse(Head(r, "profile-update-interval"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out h) && h >= 1 && h <= 720 ? (int)h : 0;
        }
        static string Web(string v) { Uri u; return Uri.TryCreate(v, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https" || u.Scheme == "tg") ? v : ""; }
    }
}
