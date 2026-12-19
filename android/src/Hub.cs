using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Runtime;
using EXray.Core;
using EXray.Droid;
using EXray.Sys;

namespace EXray.App
{
    /// <summary>The counterpart of the Windows timer: ticks on the UI thread, never twice at once.</summary>
    public sealed class UiTimer
    {
        readonly Handler h = new Handler(Looper.MainLooper); readonly Action run; bool on;
        public int Interval = 1000; public event EventHandler Tick;
        public UiTimer() { run = () => { if (!on) return; if (Tick != null) Tick(this, EventArgs.Empty); if (on) h.PostDelayed(run, Interval); }; }
        public void Start() { if (on) return; on = true; h.PostDelayed(run, Interval); }
        public void Stop() { on = false; h.RemoveCallbacks(run); }
    }

    static class Program
    {
        public static string Version = "";
        public static void Report(string data, Exception e)
        {
            if (e == null) return; Android.Util.Log.Error("EXray", e.ToString());
            try { string f = Path.Combine(data, "errors.log"); if (File.Exists(f) && new FileInfo(f).Length > 500000) File.Delete(f); File.AppendAllText(f, DateTime.Now.ToString("s") + " " + Version + " " + e + "\n\n"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

namespace EXray.Droid
{
    using EXray.App;

    [Register("ir.eris.exray.App")]
    public sealed class MainApp : Application
    {
        public MainApp(IntPtr h, JniHandleOwnership o) : base(h, o) { }
        public override void OnCreate() { base.OnCreate(); Hub.Start(this); }
    }

    /// <summary>Everything that lives as long as the process: the window may come and go while the tunnel runs.</summary>
    static class Hub
    {
        public static Context Ctx; public static Store Store; public static Engine Engine; public static Bridge Bridge; public static Paths Paths; public static Phone Phone; public static VpnLink Link;
        /// <summary>The routing lists, unpacked from the package after an installation or update.</summary>
        public static Task Lists; static ISharedPreferences pref;

        public static void Start(Context c)
        {
            Ctx = c; SynchronizationContext.SetSynchronizationContext(Application.SynchronizationContext); ThreadPool.SetMinThreads(32, 32);
            // Numbers in configurations must look the same on a phone set to Persian.
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            string data = c.FilesDir.AbsolutePath, lib = c.ApplicationInfo.NativeLibraryDir, lists = Path.Combine(data, "lists"); Directory.CreateDirectory(lists); pref = c.GetSharedPreferences("run", FileCreationMode.Private);
            Program.Version = c.PackageManager.GetPackageInfo(c.PackageName, 0).VersionName;
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Program.Report(data, e.ExceptionObject as Exception); AndroidEnvironment.UnhandledExceptionRaiser += (s, e) => Program.Report(data, e.Exception);
            TaskScheduler.UnobservedTaskException += (s, e) => { Program.Report(data, e.Exception); e.SetObserved(); };
            Paths = new Paths(Path.Combine(lib, "libxray.so"), Path.Combine(lib, "libsingbox.so"), lists, data); foreach (string f in Directory.GetFiles(Paths.Run, "test-*.json")) File.Delete(f);
            Store = new Store(data); if (Store.Set.mode == "system") { Store.Set.mode = "tun"; Store.SettingsChanged(); }
            Lists = Task.Run(() => Unpack(c, lists)); Link = new VpnLink(c); Net.Dns = Link.Dns; Engine = new Engine(Store, Paths, Link); Phone = new Phone(c); Bridge = new Bridge(Phone, Store, Engine, Paths, Phone.Post);
            Engine.Pace = () => Phone.Visible ? 1000 : Tunnel.ScreenOn ? 3000 : 20000;
            Engine.Changed += () => { Remember(Engine.Now.state != "off"); Tunnel.Refresh(); Tile.Refresh(c); }; Engine.Traffic += Tunnel.Traffic;
            Engine.Notice += (k, t) => Phone.Notify(Bridge.T(k == "lost" ? "Connection lost" : "Switched server", k == "lost" ? "اتصال قطع شد" : "سرور عوض شد"), t);
            Bridge.StartTimers(); Link.Watch();
        }
        static void Unpack(Context c, string dir)
        {
            string mark = Path.Combine(dir, "version"); long stamp = c.PackageManager.GetPackageInfo(c.PackageName, 0).LastUpdateTime; string want = stamp.ToString(CultureInfo.InvariantCulture); if (File.Exists(mark) && File.ReadAllText(mark) == want) return;
            foreach (string f in new[] { "geoip.dat", "geosite.dat" }) { string t = Path.Combine(dir, f); using (Stream s = c.Assets.Open("lists/" + f)) using (var o = new FileStream(t + ".new", FileMode.Create)) s.CopyTo(o, 131072); File.Move(t + ".new", t, true); }
            File.WriteAllText(mark, want);
        }

        // ---------- connecting without the window: tile, start of the phone, always-on VPN ----------
        static bool saved; static void Remember(bool on) { if (on == saved) return; saved = on; pref.Edit().PutBoolean("on", on).Apply(); }
        public static bool WasOn { get { return pref.GetBoolean("on", false); } }
        public static void ConnectLast()
        {
            if (Engine.Now.state != "off" || Store.Servers.Count == 0) return; string id = Store.Find(Store.Set.selected) != null ? Store.Set.selected : Store.Servers[0].id; Bridge.Guard(Engine.Connect(id));
        }
        public static void Off() { Bridge.Guard(Engine.Disconnect()); }
    }
}
