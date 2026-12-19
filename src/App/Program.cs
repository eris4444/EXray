using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using EXray.Sys;
using Microsoft.Win32;

namespace EXray.App
{
    static class Program
    {
        public static readonly string Exe = Assembly.GetExecutingAssembly().Location;
        public static readonly string AppDir = Path.GetDirectoryName(Exe);
        public static string Version { get { return ((AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(Assembly.GetExecutingAssembly(), typeof(AssemblyInformationalVersionAttribute))).InformationalVersion; } }

        [STAThread]
        static int Main(string[] a)
        {
            if (a.Length > 0 && a[0] == "--tun-host") return Tun.Host(a);
            string data = DataDir(a), key = Key(data);
            if (a.Contains("--quit")) return Send(key, "quit") ? WaitGone(key) : 0;
            if (a.Contains("--cleanup")) { Autostart(false); new SystemProxy(data).Restore(); return 0; }

            bool first; using (var mutex = new Mutex(true, "EXray-" + key, out first))
            {
                string link = a.FirstOrDefault(x => x.IndexOf("://", StringComparison.Ordinal) > 0) ?? "";
                if (!first) { Send(key, link == "" ? "show" : link); return 0; }
                ThreadPool.SetMinThreads(48, 48);
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Report(data, e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => { Report(data, e.ExceptionObject as Exception); try { new SystemProxy(data).Restore(); } catch (Exception) { } };
                System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { Report(data, e.Exception); e.SetObserved(); };
                using (var f = new MainForm(data, a.Contains("--hidden"), link, a.Contains("--fa") ? "fa" : a.Contains("--en") ? "en" : "")) { Listen(key, f); Application.Run(f); }
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        /// <summary>--data folder, a "data" folder next to a portable copy, or %APPDATA%\EXray.</summary>
        static string DataDir(string[] a)
        {
            int i = Array.IndexOf(a, "--data"); if (i >= 0 && i + 1 < a.Length) return Path.GetFullPath(a[i + 1]);
            if (File.Exists(Path.Combine(AppDir, "portable.txt"))) return Path.Combine(AppDir, "data");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EXray");
        }
        static string Key(string data) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(Environment.UserName + "|" + data.ToLowerInvariant())), 0, 8).Replace("-", ""); }

        public static void Report(string data, Exception e)
        {
            if (e == null) return;
            try { string f = Path.Combine(data, "errors.log"); if (File.Exists(f) && new FileInfo(f).Length > 500000) File.Delete(f); File.AppendAllText(f, DateTime.Now.ToString("s") + " " + Version + " " + e + "\r\n\r\n"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // ---------- one running copy per user and data folder ----------
        static bool Send(string key, string text)
        {
            try { using (var p = new NamedPipeClientStream(".", "EXray-" + key, PipeDirection.Out)) { p.Connect(1500); byte[] b = Encoding.UTF8.GetBytes(text); p.Write(b, 0, Math.Min(b.Length, 60000)); } return true; }
            catch (TimeoutException) { return false; } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }
        static int WaitGone(string key)
        {
            for (int i = 0; i < 100; i++) { Mutex m; if (!Mutex.TryOpenExisting("EXray-" + key, out m)) return 0; m.Dispose(); Thread.Sleep(100); } return 1;
        }
        static void Listen(string key, MainForm f)
        {
            new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using (var p = new NamedPipeServerStream("EXray-" + key, PipeDirection.In, 1))
                        {
                            p.WaitForConnection(); string t; using (var r = new StreamReader(p, Encoding.UTF8)) t = r.ReadToEnd();
                            if (f.IsHandleCreated && !f.IsDisposed) f.BeginInvoke(new Action(() => f.Command(t)));
                        }
                    }
                    catch (IOException) { Thread.Sleep(200); } catch (InvalidOperationException) { return; }
                }
            }) { IsBackground = true }.Start();
        }

        // ---------- start with Windows ----------
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static void Autostart(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey)) { if (on) k.SetValue("EXray", "\"" + Exe + "\" --hidden"); else k.DeleteValue("EXray", false); }
        }

        public static void Open(string url)
        {
            Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http" && u.Scheme != "tg")) return;
            try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
