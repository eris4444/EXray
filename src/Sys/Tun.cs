using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using EXray.Core;

namespace EXray.Sys
{
    /// <summary>
    /// Creating a network adapter needs administrator rights. Instead of running the whole app elevated, a small helper
    /// (this same exe with --tun-host) is started through UAC. It runs sing-box and stops it when asked, or when the app ends.
    /// </summary>
    public sealed class Tun : IDisposable
    {
        readonly string exe, singBox, runDir; Process helper; EventWaitHandle stop; CancellationTokenSource watch;
        public event Action Died;
        public bool Running { get { return helper != null; } }
        public string LogFile { get { return Path.Combine(runDir, "tun.log"); } }

        public Tun(string exe, string singBox, string runDir) { this.exe = exe; this.singBox = singBox; this.runDir = runDir; }

        public async Task Start(JObj config, CancellationToken ct)
        {
            Stop();
            string cfg = Path.Combine(runDir, "tun.json"), ev = "EXray-tun-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(cfg, Json.Write(config, true)); try { File.Delete(LogFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            stop = new EventWaitHandle(false, EventResetMode.ManualReset, ev);
            var i = new ProcessStartInfo(exe, "--tun-host " + ev + " " + Process.GetCurrentProcess().Id + " \"" + singBox + "\" \"" + cfg + "\" \"" + LogFile + "\"") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            if (!IsAdmin()) i.Verb = "runas";
            try { helper = await Task.Run(() => Process.Start(i)); }
            catch (Win32Exception e) { helper = null; if (e.NativeErrorCode == 1223) throw new CoreException("TUN mode needs your permission. Choose Yes in the Windows prompt, or use system proxy mode."); throw; }
            if (helper == null) throw new CoreException("The TUN helper did not start");
            var sw = Stopwatch.StartNew();
            while (!Net.HasAdapter(SingBoxConfig.TunName))
            {
                if (ct.IsCancellationRequested) { Stop(); ct.ThrowIfCancellationRequested(); }
                if (helper.WaitForExit(0) || sw.ElapsedMilliseconds > 20000) { string why = LastError(); Stop(); throw new CoreException(why); }
                await Task.Delay(150);
            }
            watch = new CancellationTokenSource(); Watch(helper, watch.Token);
        }

        async void Watch(Process p, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                bool dead; try { dead = p.WaitForExit(0); } catch (InvalidOperationException) { return; } catch (Win32Exception) { return; }
                if (dead) { if (!ct.IsCancellationRequested && Died != null) Died(); return; }
                await Task.Delay(1000);
            }
        }

        string LastError()
        {
            try
            {
                string[] l; using (var f = new StreamReader(new FileStream(LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) l = f.ReadToEnd().Split('\n');
                for (int i = l.Length - 1; i >= 0; i--) if (l[i].Contains("FATAL") || l[i].Contains("ERROR")) return l[i].Trim();
            }
            catch (IOException) { }
            return "The TUN adapter did not start. Another VPN program may be using it.";
        }

        public void Stop()
        {
            if (watch != null) { watch.Cancel(); watch = null; }
            if (stop != null) { stop.Set(); }
            if (helper != null) { try { helper.WaitForExit(6000); } catch (Win32Exception) { } catch (InvalidOperationException) { } helper.Dispose(); helper = null; }
            if (stop != null) { stop.Dispose(); stop = null; }
        }
        public void Dispose() { Stop(); }

        public static bool IsAdmin()
        {
            using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }

        // ---------- the elevated side ----------
        /// <summary>--tun-host event parentPid sing-box config log</summary>
        public static int Host(string[] a)
        {
            if (a.Length < 6) return 2;
            string core = Path.GetFullPath(a[3]);
            // The elevated process only ever starts the sing-box that was installed next to it.
            string expected = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Assembly.GetExecutingAssembly().Location)), "core", "sing-box.exe");
            if (!string.Equals(core, expected, StringComparison.OrdinalIgnoreCase)) return 3;
            EventWaitHandle stop; if (!EventWaitHandle.TryOpenExisting(a[1], out stop)) return 4;
            Process parent; try { parent = Process.GetProcessById(int.Parse(a[2])); } catch (ArgumentException) { return 5; }
            using (var log = new StreamWriter(new FileStream(a[5], FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true })
            using (var died = new ManualResetEvent(false))
            {
                long written = 0;
                Action<string> line = l => { lock (log) { if (written < 2000000) { log.WriteLine(l); written += l.Length; } } };
                try
                {
                    using (CoreProcess c = CoreProcess.Start(core, "run -c \"" + a[4] + "\"", Path.GetDirectoryName(core), line, () => died.Set()))
                        while (!stop.WaitOne(500)) if (parent.HasExited || died.WaitOne(0)) break;
                }
                catch (Exception e) { line("ERROR " + e.Message); return 6; }
                if (died.WaitOne(0)) { Thread.Sleep(200); return 7; }
            }
            return 0;
        }
    }
}
