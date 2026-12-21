using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using EXray.Core;
using EXray.Sys;

namespace EXray.App
{
    /// <summary>The desktop's proxy setting (GNOME and its relatives through gsettings, KDE through kioslaverc), or the TUN adapter of sing-box.</summary>
    public sealed class LinuxLink : ILink
    {
        readonly Paths paths; readonly string data; readonly SynchronizationContext ui = SynchronizationContext.Current; CoreProcess tun; string tunKey = ""; int tunEpoch;
        public event Action<string> Died;
        public LinuxLink(Paths paths, string data) { this.paths = paths; this.data = data; }
        public bool Inside { get { return tun != null && tun.Running; } }
        public void Recover() { try { CleanupProxy(data); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } }
        public Task Prepare(Settings set, RunContext c, CancellationToken ct)
        {
            c.Tun = set.mode == "tun"; c.SystemDns = Net.SystemDns();
            if (set.mode == "system" && !Proxy.Available) throw new CoreException("This desktop has no proxy setting that EXray can change. Use the full tunnel, or set the local port in each program.");
            return Task.FromResult(0);
        }
        public async Task Up(Settings set, RunContext c, CancellationToken ct)
        {
            if (set.mode == "tun")
            {
                Proxy.Restore(data);
                JObj t = SingBoxConfig.Tun(set, c, new[] { paths.Xray, paths.SingBox }); if (!Ipv6) NoIpv6(t); string key = Json.Write(t);
                if (!Inside || tunKey != key) { StopTun(); await StartTun(t, ct); tunKey = key; }
                return;
            }
            StopTun();
            if (set.mode == "system") Proxy.Set(data, c.MixedPort); else Proxy.Restore(data);
        }
        public void Down(Action<string> say)
        {
            StopTun(); try { Proxy.Restore(data); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { say("The desktop proxy setting could not be restored: " + e.Message); }
        }
        public static void CleanupProxy(string data) { Proxy.Restore(data); }

        // ---------- TUN ----------
        async Task StartTun(JObj config, CancellationToken ct)
        {
            await Permission(ct);
            string cfg = Path.Combine(paths.Run, "tun.json"); File.WriteAllText(cfg, Json.Write(config, true)); int me = ++tunEpoch;
            CoreProcess p = CoreProcess.Start(paths.SingBox, "run -c \"" + cfg + "\"", paths.Assets, null, () => ui.Post(_ => { if (me == tunEpoch && Died != null) Died("The TUN adapter stopped"); }, null));
            tun = p; var sw = Stopwatch.StartNew();
            while (!Net.HasAdapter(SingBoxConfig.TunName))
            {
                if (ct.IsCancellationRequested) { StopTun(); ct.ThrowIfCancellationRequested(); }
                if (!p.Running || sw.ElapsedMilliseconds > 20000)
                {
                    await Task.Delay(150); string why = p.Reason(); StopTun();
                    if (why.Contains("operation not permitted", StringComparison.OrdinalIgnoreCase) || why.Contains("permission denied", StringComparison.OrdinalIgnoreCase)) why = "The full tunnel is not allowed to create a network card. Reinstall EXray, or run: sudo setcap cap_net_admin,cap_net_raw,cap_net_bind_service+ep " + paths.SingBox;
                    throw new CoreException(why);
                }
                await Task.Delay(150);
            }
        }
        /// <summary>A system can have IPv6 turned off entirely; the network card then cannot get its IPv6 address, and would not start.</summary>
        static bool Ipv6
        {
            get { try { return File.Exists("/proc/net/if_inet6") && File.ReadAllText("/proc/sys/net/ipv6/conf/all/disable_ipv6").Trim() == "0"; } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; } }
        }
        static void NoIpv6(JObj t)
        {
            foreach (JObj i in (t.Arr("inbounds") ?? new JArr()).Objects()) { JArr a = i.Arr("address"); if (a != null) i["address"] = new JArr(a.Strings().Where(x => !x.Contains(":"))); }
        }
        void StopTun() { tunEpoch++; tunKey = ""; if (tun != null) { tun.Dispose(); tun = null; } }

        const string Caps = "cap_net_admin,cap_net_raw,cap_net_bind_service+ep";
        [DllImport("libc", SetLastError = true)] static extern IntPtr getxattr(string path, string name, byte[] value, IntPtr size);
        [DllImport("libc")] static extern uint geteuid();
        static bool HasCaps(string file) { return getxattr(file, "security.capability", null, IntPtr.Zero).ToInt64() > 0; }
        /// <summary>The installer gives sing-box the right to make a network card. If that was lost (a copy without the installer), the system asks for the password once to give it again.</summary>
        async Task Permission(CancellationToken ct)
        {
            if (geteuid() == 0 || HasCaps(paths.SingBox)) return;
            string setcap = Program.Which("setcap"), pk = Program.Which("pkexec");
            if (setcap == null || pk == null) throw new CoreException("The full tunnel needs permission to create a network card. Run: sudo setcap " + Caps + " " + paths.SingBox);
            var r = await Task.Run(() => Program.Run(pk, 120000, setcap, Caps, paths.SingBox)); ct.ThrowIfCancellationRequested();
            if (r.code != 0 || !HasCaps(paths.SingBox)) throw new CoreException(r.code == 126 || r.code == 127 ? "The full tunnel needs your permission. Enter your password in the system prompt, or use the system proxy." : "The full tunnel could not get permission: " + r.output);
        }
    }

    /// <summary>The desktop proxy setting. What was there before is kept in a file until it is put back, so a crash cannot leave it pointing at a closed port.</summary>
    static class Proxy
    {
        static readonly string[] Gnome = { "org.gnome.system.proxy mode", "org.gnome.system.proxy ignore-hosts", "org.gnome.system.proxy.http host", "org.gnome.system.proxy.http port", "org.gnome.system.proxy.https host", "org.gnome.system.proxy.https port", "org.gnome.system.proxy.socks host", "org.gnome.system.proxy.socks port" };
        static readonly string[] Kde = { "ProxyType", "httpProxy", "httpsProxy", "socksProxy", "NoProxyFor" };
        static string Backup(string data) { return Path.Combine(data, "proxy-backup.json"); }
        static string KWrite { get { return Program.Which("kwriteconfig6") ?? Program.Which("kwriteconfig5"); } }
        static string KRead { get { return Program.Which("kreadconfig6") ?? Program.Which("kreadconfig5"); } }
        static bool IsKde { get { return (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Split(':').Any(x => x.Equals("KDE", StringComparison.OrdinalIgnoreCase)) && KWrite != null; } }
        static bool HasGnome { get { return Program.Which("gsettings") != null && Program.Run("gsettings", 5000, "get", "org.gnome.system.proxy", "mode").code == 0; } }
        public static bool Available { get { return IsKde || HasGnome; } }

        public static void Set(string data, int port)
        {
            string f = Backup(data);
            if (!File.Exists(f))
            {
                var b = new JObj(); if (HasGnome) { var g = new JObj(); foreach (string k in Gnome) { string[] p = k.Split(' '); var r = Program.Run("gsettings", 5000, "get", p[0], p[1]); if (r.code == 0) g[k] = r.output; } b["gnome"] = g; }
                if (IsKde) { var k = new JObj(); foreach (string n in Kde) k[n] = Program.Run(KRead, 5000, "--file", "kioslaverc", "--group", "Proxy Settings", "--key", n).output; b["kde"] = k; }
                File.WriteAllText(f + ".tmp", Json.Write(b, true)); File.Move(f + ".tmp", f, true);
            }
            string h = "127.0.0.1", ps = port.ToString(System.Globalization.CultureInfo.InvariantCulture); bool done = false;
            if (HasGnome)
            {
                foreach (string s in new[] { "http", "https", "socks" }) { G("org.gnome.system.proxy." + s, "host", h); G("org.gnome.system.proxy." + s, "port", ps); }
                G("org.gnome.system.proxy", "ignore-hosts", "['localhost', '127.0.0.0/8', '::1', '10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16', '*.local']"); G("org.gnome.system.proxy", "mode", "manual");
                done = Program.Run("gsettings", 5000, "get", "org.gnome.system.proxy", "mode").output.Contains("manual");
            }
            if (IsKde)
            {
                K("ProxyType", "1"); K("httpProxy", "http://" + h + " " + ps); K("httpsProxy", "http://" + h + " " + ps); K("socksProxy", "socks://" + h + " " + ps); K("NoProxyFor", "localhost,127.0.0.0/8,::1,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16,.local"); KdeReload(); done = true;
            }
            if (!done) throw new CoreException("The desktop proxy setting could not be changed");
        }
        public static void Restore(string data)
        {
            string f = Backup(data); if (!File.Exists(f)) return; JObj b;
            try { b = Json.ParseObj(File.ReadAllText(f)); } catch (JsonException) { File.Delete(f); return; }
            JObj g = b.Obj("gnome"); if (g != null && Program.Which("gsettings") != null)
            {
                foreach (string k in Gnome.Where(x => x != Gnome[0])) { string v = g.Str(k); if (v != "") { string[] p = k.Split(' '); G(p[0], p[1], v.Trim('\'')); } }
                string m = g.Str(Gnome[0]).Trim('\''); G("org.gnome.system.proxy", "mode", m == "" ? "none" : m);
            }
            JObj k2 = b.Obj("kde"); if (k2 != null && KWrite != null) { foreach (string n in Kde) K(n, k2.Str(n) == "" && n == "ProxyType" ? "0" : k2.Str(n)); KdeReload(); }
            File.Delete(f);
        }
        static void G(string schema, string key, string value)
        {
            // Lists keep their GVariant text, everything else is given as plain text.
            Program.Run("gsettings", 5000, "set", schema, key, value);
        }
        static void K(string key, string value) { Program.Run(KWrite, 5000, "--file", "kioslaverc", "--group", "Proxy Settings", "--key", key, value); }
        static void KdeReload() { Program.Run("dbus-send", 5000, "--type=signal", "/KIO/Scheduler", "org.kde.KIO.Scheduler.reparseSlaveConfiguration", "string:"); }
    }
}
