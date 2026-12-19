using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using EXray.Core;
using EXray.Sys;

namespace EXray.App
{
    /// <summary>Updates of the app (GitHub releases) and of the routing lists. Every download is checked against its published SHA-256.</summary>
    public static class Updater
    {
        public const string Repo = "eris4444/EXray";
        const string Geo = "https://github.com/Loyalsoldier/v2ray-rules-dat/releases/latest/download/";

        static HttpClient Client(int port, int timeout) { HttpClient c = Http.Client(port, timeout); c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "EXray/" + Program.Version); return c; }

        public static bool Newer(string a, string b)
        {
            Version x, y; return Version.TryParse(a.TrimStart('v'), out x) && Version.TryParse(b.TrimStart('v'), out y) && x > y;
        }

        /// <summary>Returns { version, notes, url, sha, size } when a newer release exists, otherwise null.</summary>
        public static async Task<JObj> Check(int port)
        {
            using (HttpClient c = Client(port, 15000))
            {
                JObj r = Json.ParseObj(await c.GetStringAsync("https://api.github.com/repos/" + Repo + "/releases/latest")); string v = r.Str("tag_name").TrimStart('v'); if (!Newer(v, Program.Version)) return null;
                JObj a = (r.Arr("assets") ?? new JArr()).Objects().FirstOrDefault(x => x.Str("name").StartsWith("EXray-Setup-") && x.Str("name").EndsWith(".exe")); if (a == null) return null;
                string d = a.Str("digest"); return new JObj { { "version", v }, { "notes", r.Str("body") }, { "url", a.Str("browser_download_url") }, { "sha", d.StartsWith("sha256:") ? d.Substring(7) : "" }, { "size", a.Long("size") } };
            }
        }

        public static async Task<string> Download(JObj u, string dir, int port, Action<int> progress)
        {
            if (u.Str("sha").Length != 64 || !u.Str("url").StartsWith("https://github.com/" + Repo + "/releases/download/")) throw new FormatException("The release has no checksum, so it cannot be installed automatically");
            Directory.CreateDirectory(dir); string f = Path.Combine(dir, "EXray-Setup-" + u.Str("version") + ".exe"); await Save(u.Str("url"), f, u.Str("sha"), port, progress); return f;
        }

        public static async Task UpdateGeo(string data, int port, Action<int> progress)
        {
            string dir = Path.Combine(data, "geo"); Directory.CreateDirectory(dir); int n = 0; string[] files = { "geoip.dat", "geosite.dat" };
            using (HttpClient c = Client(port, 20000))
                foreach (string f in files)
                {
                    string sum = (await c.GetStringAsync(Geo + f + ".sha256sum")).Trim().Split(' ')[0]; int k = n++; await Save(Geo + f, Path.Combine(dir, f + ".new"), sum, port, p => progress((k * 100 + p) / 2));
                }
            foreach (string f in files) { string t = Path.Combine(dir, f); if (File.Exists(t)) File.Delete(t); File.Move(t + ".new", t); }
        }

        static async Task Save(string url, string file, string sha, int port, Action<int> progress)
        {
            string part = file + ".part";
            try
            {
                using (HttpClient c = Client(port, 900000)) using (var r = await c.GetAsync(url, HttpCompletionOption.ResponseHeadersRead)) using (var h = SHA256.Create())
                {
                    r.EnsureSuccessStatusCode(); long size = r.Content.Headers.ContentLength ?? 0, done = 0; int shown = -1; var buf = new byte[131072];
                    using (Stream s = await r.Content.ReadAsStreamAsync()) using (var o = new FileStream(part, FileMode.Create))
                        while (true)
                        {
                            Task<int> rd = s.ReadAsync(buf, 0, buf.Length); if (await Task.WhenAny(rd, Task.Delay(30000)) != rd) throw new IOException("The download stalled");
                            int n = await rd; if (n == 0) break; h.TransformBlock(buf, 0, n, null, 0); await o.WriteAsync(buf, 0, n); done += n; int p = size > 0 ? (int)(done * 100 / size) : 0; if (p != shown) progress(shown = p);
                        }
                    h.TransformFinalBlock(buf, 0, 0); if (!string.Equals(BitConverter.ToString(h.Hash).Replace("-", ""), sha, StringComparison.OrdinalIgnoreCase)) throw new IOException("The downloaded file is damaged (checksum mismatch)");
                }
                if (File.Exists(file)) File.Delete(file); File.Move(part, file);
            }
            finally { if (File.Exists(part)) try { File.Delete(part); } catch (IOException) { } }
        }

        public static void Install(string setup) { Process.Start(new ProcessStartInfo(setup, "/update \"/D=" + Program.AppDir + "\"") { UseShellExecute = true }); }
    }
}
