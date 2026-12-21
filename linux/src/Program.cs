using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EXray.Gui;
using EXray.Sys;

namespace EXray.App
{
    static class Program
    {
        public static readonly string Exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "exray");
        public static readonly string AppDir = AppContext.BaseDirectory.TrimEnd('/');
        public static string Version { get { return Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion.Split('+')[0]; } }
        public static string Arch { get { return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64"; } }
        static string data = "";

        static int Main(string[] a)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            if (a.Contains("--version")) { Console.WriteLine("EXray " + Version + " (" + Arch + ")"); return 0; }
            if (a.Contains("--help") || a.Contains("-h")) { Console.WriteLine("EXray " + Version + "\n  exray [--hidden] [--data DIR] [--fa|--en] [exray://...|share link]\n  exray --quit       close the running copy\n  exray --cleanup    restore the desktop proxy and remove autostart\n  exray --version"); return 0; }
            data = DataDir(a); Directory.CreateDirectory(data); string key = Key(data);
            if (a.Contains("--quit")) return Instance.Send(key, "quit") ? Instance.WaitGone(key) : 0;
            if (a.Contains("--cleanup")) { Autostart(false); try { LinuxLink.CleanupProxy(data); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } return 0; }

            string link = a.FirstOrDefault(x => x.IndexOf("://", StringComparison.Ordinal) > 0) ?? "";
            using (var inst = Instance.Claim(key))
            {
                if (inst == null) { if (Instance.Send(key, link == "" ? "show" : link)) return 0; Console.Error.WriteLine("EXray is already running, but does not answer."); return 1; }
                N.Setup(); string miss = N.Missing("glib", "gobject", "gtk", "gdk", N.LibWeb);
                if (miss != null) { Console.Error.WriteLine("EXray needs GTK 3 and WebKitGTK (4.1 or 4.0). Missing: " + miss + "\nInstall it with the one-line installer, or: sudo apt install libwebkit2gtk-4.1-0 libgtk-3-0"); return 3; }
                if (Environment.GetEnvironmentVariable("WEBKIT_DISABLE_DMABUF_RENDERER") == null && Directory.Exists("/proc/driver/nvidia")) Environment.SetEnvironmentVariable("WEBKIT_DISABLE_DMABUF_RENDERER", "1"); // a blank window with the closed NVIDIA driver otherwise
                N.ProgramName("exray"); N.AppName("EXray");
                if (!N.gtk_init_check(IntPtr.Zero, IntPtr.Zero)) { Console.Error.WriteLine("EXray needs a graphical desktop (no display was found)."); return 4; }
                if (N.webkit_get_major_version() < 2 || (N.webkit_get_major_version() == 2 && N.webkit_get_minor_version() < 40)) { Console.Error.WriteLine("EXray needs WebKitGTK 2.40 or newer; this system has 2." + N.webkit_get_minor_version() + ". Update the system."); return 3; }
                GLibContext.MainThread = Environment.CurrentManagedThreadId; var ctx = new GLibContext(); SynchronizationContext.SetSynchronizationContext(ctx); ThreadPool.SetMinThreads(48, 48);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => { Report(data, e.ExceptionObject as Exception); try { LinuxLink.CleanupProxy(data); } catch (Exception) { } };
                TaskScheduler.UnobservedTaskException += (s, e) => { Report(data, e.Exception); e.SetObserved(); };
                var d = new Desktop(data, a.Contains("--hidden"), link, a.Contains("--fa") ? "fa" : a.Contains("--en") ? "en" : "");
                inst.Listen(t => ctx.Post(_ => d.Command(t), null));
                using (PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; ctx.Post(_ => d.Quit(), null); }))
                using (PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; ctx.Post(_ => d.Quit(), null); }))
                using (PosixSignalRegistration.Create(PosixSignal.SIGHUP, c => { c.Cancel = true; ctx.Post(_ => d.Quit(), null); }))
                    N.gtk_main();
                d.Cleanup();
            }
            return 0;
        }
        public static void Crash(Exception e) { Report(data, e); }

        /// <summary>--data folder, a "data" folder next to a portable copy, or ~/.local/share/EXray.</summary>
        static string DataDir(string[] a)
        {
            int i = Array.IndexOf(a, "--data"); if (i >= 0 && i + 1 < a.Length) return Path.GetFullPath(a[i + 1]);
            if (File.Exists(Path.Combine(AppDir, "portable.txt"))) return Path.Combine(AppDir, "data");
            string x = Environment.GetEnvironmentVariable("XDG_DATA_HOME"); if (string.IsNullOrEmpty(x) || !Path.IsPathRooted(x)) x = Path.Combine(Home, ".local", "share");
            return Path.Combine(x, "EXray");
        }
        public static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }
        static string Key(string data) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(Environment.UserName + "|" + data)), 0, 8).Replace("-", ""); }

        public static void Report(string data, Exception e)
        {
            if (e == null) return; Console.Error.WriteLine(e);
            try { string f = Path.Combine(data, "errors.log"); if (File.Exists(f) && new FileInfo(f).Length > 500000) File.Delete(f); File.AppendAllText(f, DateTime.Now.ToString("s") + " " + Version + " " + e + "\n\n"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // ---------- start with the desktop ----------
        static string AutostartFile { get { string c = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"); if (string.IsNullOrEmpty(c)) c = Path.Combine(Home, ".config"); return Path.Combine(c, "autostart", "exray.desktop"); } }
        public static void Autostart(bool on)
        {
            string f = AutostartFile;
            if (!on) { if (File.Exists(f)) File.Delete(f); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, "[Desktop Entry]\nType=Application\nName=EXray\nComment=Starts EXray quietly in the tray\nExec=" + Quote(Exe) + " --hidden\nIcon=exray\nTerminal=false\nX-GNOME-Autostart-enabled=true\nX-GNOME-Autostart-Delay=3\n");
        }
        static string Quote(string p) { return p.IndexOfAny(new[] { ' ', '"', '\\', '$', '`' }) < 0 ? p : "\"" + p.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "\\$").Replace("`", "\\`") + "\""; }

        public static void Open(string url)
        {
            Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http" && u.Scheme != "tg")) return; Start("xdg-open", u.AbsoluteUri);
        }
        /// <summary>Starts a program and forgets it. Its output is thrown away.</summary>
        public static bool Start(string file, params string[] args)
        {
            try
            {
                var i = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true }; foreach (string x in args) i.ArgumentList.Add(x);
                foreach (string k in new[] { "LD_LIBRARY_PATH", "DOTNET_BUNDLE_EXTRACT_BASE_DIR" }) i.Environment.Remove(k);
                Process p = Process.Start(i); if (p == null) return false; p.StandardInput.Close(); p.OutputDataReceived += (s, e) => { }; p.ErrorDataReceived += (s, e) => { }; p.BeginOutputReadLine(); p.BeginErrorReadLine(); p.EnableRaisingEvents = true; p.Exited += (s, e) => p.Dispose(); return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }
        /// <summary>Runs a program to its end and returns its exit code and output, or -1 when it could not be started.</summary>
        public static (int code, string output) Run(string file, int timeoutMs, params string[] args)
        {
            try
            {
                var i = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true }; foreach (string x in args) i.ArgumentList.Add(x);
                using (Process p = Process.Start(i))
                {
                    p.StandardInput.Close(); Task<string> o = p.StandardOutput.ReadToEndAsync(), e = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch (InvalidOperationException) { } return (-1, "timed out"); }
                    p.WaitForExit(); return (p.ExitCode, (o.Result + e.Result).Trim());
                }
            }
            catch (System.ComponentModel.Win32Exception e) { return (-1, e.Message); }
        }
        public static string Which(string name)
        {
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Concat(new[] { "/usr/local/sbin", "/usr/local/bin", "/usr/sbin", "/usr/bin", "/sbin", "/bin" }))
                if (d != "" && File.Exists(Path.Combine(d, name))) return Path.Combine(d, name);
            return null;
        }
    }

    /// <summary>One running copy per user and data folder: a lock file, and a socket the next copy talks to.</summary>
    sealed class Instance : IDisposable
    {
        readonly FileStream lockFile; readonly Socket server; readonly string path;
        Instance(FileStream l, Socket s, string p) { lockFile = l; server = s; path = p; }
        static string Dir { get { string r = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"); return !string.IsNullOrEmpty(r) && Directory.Exists(r) ? r : Path.GetTempPath(); } }
        static string Sock(string key) { return Path.Combine(Dir, "exray-" + key + ".sock"); }
        static string Lock(string key) { return Path.Combine(Dir, "exray-" + key + ".lock"); }

        public static Instance Claim(string key)
        {
            FileStream l; try { l = new FileStream(Lock(key), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); } catch (IOException) { return null; }
            string p = Sock(key); try { File.Delete(p); } catch (IOException) { }
            var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified); s.Bind(new UnixDomainSocketEndPoint(p)); s.Listen(8); return new Instance(l, s, p);
        }
        public void Listen(Action<string> got)
        {
            new Thread(() =>
            {
                while (true)
                {
                    Socket c; try { c = server.Accept(); } catch (SocketException) { return; } catch (ObjectDisposedException) { return; }
                    try { using (c) using (var st = new NetworkStream(c)) using (var r = new StreamReader(st, Encoding.UTF8)) { c.ReceiveTimeout = 3000; string t = r.ReadToEnd(); if (t.Length > 0) got(t); } }
                    catch (IOException) { } catch (SocketException) { }
                }
            }) { IsBackground = true, Name = "instance" }.Start();
        }
        public static bool Send(string key, string text)
        {
            try
            {
                using (var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
                {
                    s.SendTimeout = 2000; s.Connect(new UnixDomainSocketEndPoint(Sock(key))); byte[] b = Encoding.UTF8.GetBytes(text); s.Send(b, 0, Math.Min(b.Length, 60000), SocketFlags.None); s.Shutdown(SocketShutdown.Send); return true;
                }
            }
            catch (SocketException) { return false; } catch (IOException) { return false; }
        }
        public static int WaitGone(string key)
        {
            for (int i = 0; i < 150; i++) { try { using (new FileStream(Lock(key), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) return 0; } catch (IOException) { Thread.Sleep(100); } }
            return 1;
        }
        public void Dispose() { try { server.Dispose(); File.Delete(path); } catch (IOException) { } lockFile.Dispose(); }
    }
}
