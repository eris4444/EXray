using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using EXray.Core;

namespace EXray.Sys
{
    /// <summary>File locations shared by everything that starts a core.</summary>
    public sealed class Paths
    {
        public string App, Core, Data, Run, Xray, SingBox, Assets;
        public Paths(string app, string data)
        {
            App = app; Data = data; Core = Path.Combine(app, "core"); Run = Path.Combine(data, "run"); Xray = Path.Combine(Core, "xray.exe"); SingBox = Path.Combine(Core, "sing-box.exe");
            Directory.CreateDirectory(Run);
            // Updated geo files live in the data folder, because the program folder may be read-only.
            string geo = Path.Combine(data, "geo"); Assets = File.Exists(Path.Combine(geo, "geoip.dat")) && File.Exists(Path.Combine(geo, "geosite.dat")) ? geo : Core;
        }
    }

    public static class Http
    {
        public static HttpClient Client(int proxyPort, int timeoutMs)
        {
            var h = new HttpClientHandler { AllowAutoRedirect = true, UseCookies = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            if (proxyPort > 0) { h.Proxy = new WebProxy("127.0.0.1", proxyPort); h.UseProxy = true; } else if (proxyPort == 0) h.UseProxy = false;
            return new HttpClient(h) { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
        }
        /// <summary>
        /// Time to fetch a page through a local proxy port in ms, or -1. The best of two, so one slow handshake does not count.
        /// It always opens a CONNECT tunnel: Xray holds back answers to plain HTTP proxy requests, which would add a false second.
        /// </summary>
        public static async Task<int> Delay(int port, string url, int timeoutMs, CancellationToken ct)
        {
            Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) return -1;
            int first = await Probe(port, u, timeoutMs, ct).ConfigureAwait(false); if (first < 0) return -1;
            int second = await Probe(port, u, timeoutMs, ct).ConfigureAwait(false); return second < 0 ? first : Math.Min(first, second);
        }

        static async Task<int> Probe(int port, Uri u, int timeoutMs, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            using (var c = new TcpClient { NoDelay = true })
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                limit.CancelAfter(timeoutMs);
                // Socket calls in .NET Framework ignore cancellation, closing the socket is what ends them.
                using (limit.Token.Register(() => c.Close()))
                    try
                    {
                        await c.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false); Stream s = c.GetStream();
                        string hp = (u.HostNameType == UriHostNameType.IPv6 ? "[" + u.DnsSafeHost + "]" : u.IdnHost) + ":" + u.Port;
                        if (await Ask(s, "CONNECT " + hp + " HTTP/1.1\r\nHost: " + hp + "\r\n\r\n", limit.Token).ConfigureAwait(false) != 200) return -1;
                        if (u.Scheme == "https") { var ssl = new SslStream(s, false); await ssl.AuthenticateAsClientAsync(u.IdnHost).ConfigureAwait(false); s = ssl; }
                        int code = await Ask(s, "GET " + u.PathAndQuery + " HTTP/1.1\r\nHost: " + u.Authority + "\r\nUser-Agent: EXray\r\nAccept: */*\r\nConnection: close\r\n\r\n", limit.Token).ConfigureAwait(false);
                        return code >= 200 && code < 400 ? Math.Max(1, (int)sw.ElapsedMilliseconds) : -1;
                    }
                    catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException || e is NullReferenceException || e is OperationCanceledException || e is System.Security.Authentication.AuthenticationException)
                    { ct.ThrowIfCancellationRequested(); return -1; }
            }
        }
        /// <summary>Sends a request and returns the status code once the whole header has arrived.</summary>
        static async Task<int> Ask(Stream s, string request, CancellationToken ct)
        {
            byte[] q = System.Text.Encoding.ASCII.GetBytes(request); await s.WriteAsync(q, 0, q.Length, ct).ConfigureAwait(false);
            var b = new byte[1]; var head = new System.Text.StringBuilder();
            while (head.Length < 16384)
            {
                if (await s.ReadAsync(b, 0, 1, ct).ConfigureAwait(false) == 0) break;
                head.Append((char)b[0]); int n = head.Length;
                if (n >= 4 && head[n - 1] == '\n' && head[n - 2] == '\r' && head[n - 3] == '\n' && head[n - 4] == '\r') break;
            }
            string h = head.ToString(); int code; return h.StartsWith("HTTP/1.") && h.Length > 12 && int.TryParse(h.Substring(9, 3), out code) ? code : -1;
        }
    }

    /// <summary>Tests servers on private core instances, without touching the active connection.</summary>
    public sealed class Tester
    {
        readonly Paths paths; static int seq;
        public Tester(Paths p) { paths = p; }

        /// <summary>For servers marked "allow insecure" on transports only Xray speaks: read the certificate once and pin it.</summary>
        public static async Task<string> FetchPin(Server s)
        {
            try
            {
                using (var t = new TcpClient())
                {
                    Task c = t.ConnectAsync(s.addr, s.port); if (await Task.WhenAny(c, Task.Delay(6000)).ConfigureAwait(false) != c) { Ignore(c); return ""; }
                    await c.ConfigureAwait(false); byte[] raw = null;
                    using (var ssl = new SslStream(t.GetStream(), false, (a, cert, b, e) => { raw = cert == null ? null : cert.GetRawCertData(); return true; }))
                    {
                        string sni = XrayConfig.Sni(s); Task h = ssl.AuthenticateAsClientAsync(sni == "" ? s.addr : sni);
                        if (await Task.WhenAny(h, Task.Delay(6000)).ConfigureAwait(false) != h) { Ignore(h); return ""; }
                        await h.ConfigureAwait(false);
                    }
                    if (raw == null) return "";
                    using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", "").ToLowerInvariant();
                }
            }
            catch (SocketException) { return ""; } catch (IOException) { return ""; } catch (System.Security.Authentication.AuthenticationException) { return ""; } catch (ObjectDisposedException) { return ""; }
        }
        static void Ignore(Task t) { t.ContinueWith(x => { var _ = x.Exception; }, TaskContinuationOptions.OnlyOnFaulted); }

        public async Task Latency(IList<Server> servers, Settings set, bool tun, Action<Server, int> result, CancellationToken ct)
        {
            for (int i = 0; i < servers.Count; i += 40) await Batch(servers.Skip(i).Take(40).ToList(), set, tun, result, ct).ConfigureAwait(false);
        }

        async Task Batch(List<Server> list, Settings set, bool tun, Action<Server, int> result, CancellationToken ct)
        {
            if (list.Count == 0) return; ct.ThrowIfCancellationRequested();
            // Complete configurations cannot share one process.
            foreach (Server s in list.Where(x => x.proto == "custom").ToList()) { list.Remove(s); await One(s, set, tun, async port => result(s, await Http.Delay(port, set.testUrl, 8000, ct).ConfigureAwait(false)), () => result(s, -1), ct).ConfigureAwait(false); }
            if (list.Count == 0) return;
            Running r = null;
            try
            {
                try { r = await Launch(list, set, tun, ct).ConfigureAwait(false); }
                catch (Exception e) when (e is CoreException || e is FormatException)
                {
                    // One broken server stops the whole instance: split until it is alone.
                    if (list.Count == 1) { result(list[0], -1); return; }
                }
                if (r == null)
                {
                    int h = list.Count / 2; await Batch(list.Take(h).ToList(), set, tun, result, ct).ConfigureAwait(false); await Batch(list.Skip(h).ToList(), set, tun, result, ct).ConfigureAwait(false); return;
                }
                using (var gate = new SemaphoreSlim(16))
                    await Task.WhenAll(list.Select(async (s, i) =>
                    {
                        await gate.WaitAsync(ct).ConfigureAwait(false);
                        try { result(s, await Http.Delay(r.Ports[i], set.testUrl, 8000, ct).ConfigureAwait(false)); } finally { gate.Release(); }
                    })).ConfigureAwait(false);
            }
            finally { if (r != null) r.Dispose(); }
        }

        /// <summary>Runs one server on a private instance for the length of an action.</summary>
        public async Task One(Server s, Settings set, bool tun, Func<int, Task> use, Action failed, CancellationToken ct)
        {
            Running r;
            try { r = await Launch(new List<Server> { s }, set, tun, ct).ConfigureAwait(false); }
            catch (Exception e) when (e is CoreException || e is FormatException || e is JsonException) { failed(); return; }
            using (r) await use(r.Ports[0]).ConfigureAwait(false);
        }

        public async Task<long> Speed(Server s, Settings set, bool tun, Action<long> progress, CancellationToken ct)
        {
            long result = -1;
            await One(s, set, tun, async port =>
            {
                try
                {
                    using (HttpClient c = Http.Client(port, 15000))
                    using (var resp = await c.GetAsync(set.speedUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) return;
                        using (Stream b = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        {
                            byte[] buf = new byte[65536]; long total = 0, shown = 0; var sw = Stopwatch.StartNew();
                            while (sw.ElapsedMilliseconds < 8000)
                            {
                                Task<int> rd = b.ReadAsync(buf, 0, buf.Length, ct);
                                if (await Task.WhenAny(rd, Task.Delay(4000, ct)).ConfigureAwait(false) != rd) { Ignore(rd); break; }
                                int n = await rd.ConfigureAwait(false); if (n == 0) break; total += n;
                                if (sw.ElapsedMilliseconds - shown > 300) { shown = sw.ElapsedMilliseconds; progress(total * 1000 / Math.Max(1, shown)); }
                            }
                            if (total > 0) result = total * 1000 / Math.Max(1, sw.ElapsedMilliseconds);
                        }
                    }
                }
                catch (HttpRequestException) { } catch (IOException) { } catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
            }, () => { }, ct).ConfigureAwait(false);
            return result;
        }

        public static async Task<int> TcpPing(Server s, CancellationToken ct)
        {
            using (var t = new TcpClient())
            {
                var sw = Stopwatch.StartNew(); Task c;
                try { c = t.ConnectAsync(s.addr, s.port); if (await Task.WhenAny(c, Task.Delay(4000, ct)).ConfigureAwait(false) != c) { Ignore(c); ct.ThrowIfCancellationRequested(); return -1; } await c.ConfigureAwait(false); return Math.Max(1, (int)sw.ElapsedMilliseconds); }
                catch (SocketException) { return -1; } catch (ArgumentException) { return -1; } catch (ObjectDisposedException) { return -1; }
            }
        }

        // ---------- private instances ----------
        sealed class Running : IDisposable
        {
            public int[] Ports; public List<CoreProcess> Procs = new List<CoreProcess>(); public List<string> Files = new List<string>();
            public void Dispose() { foreach (var p in Procs) p.Dispose(); foreach (string f in Files) try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        async Task<Running> Launch(List<Server> list, Settings set, bool tun, CancellationToken ct)
        {
            var r = new Running { Ports = Net.FreePorts(list.Count).ToArray() }; var ctx = new RunContext { Tun = tun, SystemDns = tun ? Net.SystemDns() : "" };
            try
            {
                var plans = list.Select(Plan.For).ToList();
                await Task.WhenAll(list.Where((s, i) => plans[i].Pin).Select(async s => { string p = await FetchPin(s).ConfigureAwait(false); lock (ctx.Pins) ctx.Pins[s.id] = p; })).ConfigureAwait(false);
                var sb = Enumerable.Range(0, list.Count).Where(i => plans[i].SingBox).ToList(); var xr = Enumerable.Range(0, list.Count).Where(i => !plans[i].SingBox).ToList();
                var waits = new List<Task>();
                if (sb.Count > 0)
                {
                    JObj cfg = SingBoxConfig.Build(sb.Select(i => list[i]).ToList(), sb.Select(i => r.Ports[i]).ToList(), set, ctx, "fatal");
                    CoreProcess p = Run(r, paths.SingBox, "run -c", cfg); waits.Add(p.WaitReady(r.Ports[sb[sb.Count - 1]], ct));
                }
                if (xr.Count > 0)
                {
                    JObj cfg;
                    if (xr.Count == 1 && list[xr[0]].proto == "custom") { ctx.MixedPort = r.Ports[xr[0]]; ctx.MetricsPort = Net.FreePorts(1)[0]; cfg = XrayConfig.Build(list[xr[0]], new Settings { logLevel = "error", routing = "global" }, ctx); }
                    else cfg = XrayConfig.BuildTest(xr.Select(i => list[i]).ToList(), xr.Select(i => r.Ports[i]).ToList(), Net.FreePorts(xr.Count), set, ctx);
                    CoreProcess p = Run(r, paths.Xray, "run -c", cfg); waits.Add(p.WaitReady(r.Ports[xr[xr.Count - 1]], ct));
                }
                await Task.WhenAll(waits).ConfigureAwait(false); return r;
            }
            catch { r.Dispose(); throw; }
        }
        CoreProcess Run(Running r, string exe, string args, JObj cfg)
        {
            string f = Path.Combine(paths.Run, "test-" + Process.GetCurrentProcess().Id + "-" + Interlocked.Increment(ref seq) + ".json");
            File.WriteAllText(f, Json.Write(cfg)); r.Files.Add(f);
            CoreProcess p = CoreProcess.Start(exe, args + " \"" + f + "\"", paths.Assets); r.Procs.Add(p); return p;
        }
    }
}
