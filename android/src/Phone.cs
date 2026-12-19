using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Net;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using EXray.App;
using EXray.Core;
using EXray.Sys;

namespace EXray.Droid
{
    /// <summary>What the interface can ask of an Android phone. The window is optional: it may be closed while the tunnel runs.</summary>
    sealed class Phone : IHost
    {
        readonly Context ctx; public MainActivity Window; bool ready, started; public string Link = "";
        public Phone(Context c) { ctx = c; }
        public static int Res(Context c, string type, string name) { return c.Resources.GetIdentifier(name, type, c.PackageName); }

        public string Platform { get { return "android"; } }
        public bool Visible { get { return Window != null && Window.Shown; } }
        public string Language { get { return Java.Util.Locale.Default.Language; } }
        public void UiOpen() { ready = true; }
        public void UiReady()
        {
            Deliver(); if (started) return; started = true; if (Hub.Store.Set.autoConnect) Hub.ConnectLast();
        }
        public void UiGone() { ready = false; }
        /// <summary>A link another app sent, as soon as the page can ask about it.</summary>
        public void Deliver() { if (Link == "" || !ready || !Visible) return; string l = Link; Link = ""; Hub.Bridge.Link(l); }
        /// <summary>Events are dropped while nobody looks; Bridge.Resync brings the page up to date afterwards. Answers always arrive.</summary>
        public void Post(string json) { if (Window != null && ready && (Visible || !json.StartsWith("{\"ev\""))) Window.Send(json); }
        public JObj WindowState2() { return new JObj { { "max", false }, { "active", Visible } }; }
        public void Win(string op) { }
        public void ThemeChanged() { if (Window != null) Window.Colours(); }
        public void Quit() { if (Window != null) Window.MoveTaskToBack(true); }
        public void OpenFolder(string path) { }
        public void Autostart(bool on) { } // the receiver reads the setting itself
        public Task<string> Scan() { return Task.FromResult<string>(null); } // the page reads the camera itself

        public void Notify(string title, string text, Action click = null)
        {
            if (!Hub.Store.Set.notify) return; Notification n = Tunnel.Note(ctx, "events", Hub.Bridge.T("Events", "رویدادها"), NotificationImportance.Default).SetSmallIcon(Res(ctx, "drawable", "ic_tunnel")).SetContentTitle(title).SetContentText(text).SetContentIntent(Tunnel.Open(ctx)).SetAutoCancel(true).Build();
            ((NotificationManager)ctx.GetSystemService(Context.NotificationService)).Notify(2, n);
        }
        public void Open(string url)
        {
            System.Uri u; if (!System.Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http" && u.Scheme != "tg")) return;
            Go(new Intent(Intent.ActionView, Android.Net.Uri.Parse(u.AbsoluteUri)));
        }
        void Go(Intent i) { try { ctx.StartActivity(i.AddFlags(ActivityFlags.NewTask)); } catch (ActivityNotFoundException) { throw new FormatException(Hub.Bridge.T("No app on this phone can open that", "برنامه‌ای برای باز کردن آن روی گوشی نیست")); } }

        ClipboardManager Board { get { return (ClipboardManager)ctx.GetSystemService(Context.ClipboardService); } }
        public string Clip() { ClipData d = Board.PrimaryClip; return d == null || d.ItemCount == 0 ? "" : d.GetItemAt(0).CoerceToText(ctx) ?? ""; }
        public void SetClip(string t) { if (t != "") Board.PrimaryClip = ClipData.NewPlainText("EXray", t); }
        public string LanAddress()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus != OperationalStatus.Down && (n.Name.StartsWith("wlan") || n.Name.StartsWith("ap") || n.Name.StartsWith("swlan") || n.Name.StartsWith("eth")))
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Select(a => a.Address.ToString()).FirstOrDefault() ?? "";
            }
            catch (NetworkInformationException) { return ""; }
        }

        // ---------- files ----------
        MainActivity Need() { if (Window == null) throw new FormatException("Open EXray first"); return Window; }
        public async Task<List<PickedFile>> Pick(string title, bool many)
        {
            Intent r = await Need().Ask(new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable).SetType("*/*").PutExtra(Intent.ExtraAllowMultiple, many)); if (r == null) return null;
            var l = new List<Android.Net.Uri>(); if (r.ClipData != null) for (int i = 0; i < r.ClipData.ItemCount; i++) l.Add(r.ClipData.GetItemAt(i).Uri); else if (r.Data != null) l.Add(r.Data);
            return await Task.Run(() => l.Select(Read).ToList());
        }
        PickedFile Read(Android.Net.Uri u)
        {
            var f = new PickedFile(); using (var c = ctx.ContentResolver.Query(u, new[] { IOpenableColumns.DisplayName }, null, null, null)) if (c != null && c.MoveToFirst()) f.Name = System.IO.Path.GetFileNameWithoutExtension(c.GetString(0) ?? "");
            using (Stream s = ctx.ContentResolver.OpenInputStream(u)) using (var m = new MemoryStream()) { var b = new byte[65536]; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, n); if (m.Length > 20000000) return f; } m.Position = 0; using (var t = new StreamReader(m, Encoding.UTF8, true)) f.Text = t.ReadToEnd(); }
            return f;
        }
        public async Task<bool> Save(string title, string name, string text)
        {
            Intent r = await Need().Ask(new Intent(Intent.ActionCreateDocument).AddCategory(Intent.CategoryOpenable).SetType("application/json").PutExtra(Intent.ExtraTitle, name)); if (r == null || r.Data == null) return false;
            await Task.Run(() => { using (Stream s = ctx.ContentResolver.OpenOutputStream(r.Data, "wt")) { byte[] b = new UTF8Encoding(false).GetBytes(text); s.Write(b, 0, b.Length); } }); return true;
        }

        // ---------- permissions ----------
        public async Task AllowVpn()
        {
            Intent i = VpnService.Prepare(ctx); if (i == null) return; if (Window == null) throw new CoreException("Open EXray once and connect there, so Android can ask you about the VPN.");
            if (await Window.Ask(i) == null && VpnService.Prepare(ctx) != null) throw new CoreException("EXray needs your permission to set up a VPN. Connect again and choose OK.");
        }
        bool asked;
        public void AllowNotifications()
        {
            if (asked || Build.VERSION.SdkInt < BuildVersionCodes.Tiramisu || Window == null) return; asked = true; if (ctx.CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted) Window.RequestPermissions(new[] { Android.Manifest.Permission.PostNotifications }, 5);
        }

        // ---------- requests of the phone interface ----------
        public async Task<object> More(string m, JObj a)
        {
            switch (m)
            {
                case "apps": return await Task.Run(() => Apps());
                case "phone": return new JObj { { "battery", Battery.IsIgnoringBatteryOptimizations(ctx.PackageName) }, { "model", Build.Manufacturer + " " + Build.Model }, { "android", Build.VERSION.Release } };
                case "battery": await Need().Ask(new Intent(Settings2.ActionRequestIgnoreBatteryOptimizations, Android.Net.Uri.Parse("package:" + ctx.PackageName))); return Battery.IsIgnoringBatteryOptimizations(ctx.PackageName);
                case "vpnSettings": Go(new Intent(Settings2.ActionVpnSettings)); return null;
                case "camera": return await Need().AllowCamera();
                default: throw new FormatException("Unknown request " + m);
            }
        }
        PowerManager Battery { get { return (PowerManager)ctx.GetSystemService(Context.PowerService); } }
        static class Settings2 { public const string ActionRequestIgnoreBatteryOptimizations = "android.settings.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS", ActionVpnSettings = "android.net.vpn.SETTINGS"; }

        /// <summary>Installed apps that use the internet.</summary>
        JArr Apps()
        {
            PackageManager pm = ctx.PackageManager; var l = new JArr();
            foreach (PackageInfo p in pm.GetInstalledPackages(PackageInfoFlags.Permissions))
            {
                if (p.PackageName == ctx.PackageName || p.ApplicationInfo == null || p.RequestedPermissions == null || !p.RequestedPermissions.Contains("android.permission.INTERNET")) continue;
                l.Add(new JObj { { "id", p.PackageName }, { "name", p.ApplicationInfo.LoadLabel(pm) ?? p.PackageName }, { "system", (p.ApplicationInfo.Flags & ApplicationInfoFlags.System) != 0 && pm.GetLaunchIntentForPackage(p.PackageName) == null } });
            }
            return l;
        }
        public Stream Icon(string package)
        {
            try
            {
                var d = ctx.PackageManager.GetApplicationIcon(package); const int n = 96; using (Bitmap b = Bitmap.CreateBitmap(n, n, Bitmap.Config.Argb8888)) { d.SetBounds(0, 0, n, n); d.Draw(new Canvas(b)); var m = new MemoryStream(); b.Compress(Bitmap.CompressFormat.Png, 100, m); m.Position = 0; return m; }
            }
            catch (PackageManager.NameNotFoundException) { return null; }
        }

        // ---------- updates ----------
        public bool IsUpdate(string file) { return file.StartsWith("EXray-Android-") && file.EndsWith("-" + Abi + ".apk"); }
        static string Abi { get { switch (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture) { case System.Runtime.InteropServices.Architecture.Arm64: return "arm64"; case System.Runtime.InteropServices.Architecture.Arm: return "arm32"; default: return "x64"; } } }
        /// <summary>Hands the package to Android, which checks its signature and asks the user.</summary>
        public void Install(string file)
        {
            PackageInstaller pi = ctx.PackageManager.PackageInstaller; var p = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall); p.SetAppPackageName(ctx.PackageName);
            using (PackageInstaller.Session s = pi.OpenSession(pi.CreateSession(p)))
            {
                using (Stream o = s.OpenWrite("EXray", 0, new FileInfo(file).Length)) { using (var f = File.OpenRead(file)) f.CopyTo(o, 131072); s.Fsync(o); }
                var flags = PendingIntentFlags.UpdateCurrent; if (Build.VERSION.SdkInt >= BuildVersionCodes.S) flags |= PendingIntentFlags.Mutable; // the installer adds its result
                s.Commit(PendingIntent.GetActivity(ctx, 4, new Intent(ctx, typeof(MainActivity)).SetAction("installed").AddFlags(ActivityFlags.SingleTop), flags).IntentSender);
            }
            File.Delete(file);
        }
    }

    [Register("ir.eris.exray.MainActivity")]
    public sealed class MainActivity : Activity
    {
        const string Home = "https://app.exray/"; WebView web; FrameLayout box; public bool Shown; int seq = 10; readonly Dictionary<int, TaskCompletionSource<Intent>> asks = new Dictionary<int, TaskCompletionSource<Intent>>(); TaskCompletionSource<bool> camera;
        Phone Host { get { return Hub.Phone; } }

        protected override void OnCreate(Bundle b)
        {
            base.OnCreate(b); Host.Window = this; Host.UiGone(); box = new FrameLayout(this); SetContentView(box); box.SetOnApplyWindowInsetsListener(new Edges()); Colours();
            // Set over adb by the tests. An app cannot write this itself.
            WebView.SetWebContentsDebuggingEnabled(Android.Provider.Settings.Global.GetInt(ContentResolver, "exray_devtools", 0) == 1);
            if (b == null) Take(Intent); if (Modern()) Load();
        }
        /// <summary>The interface needs a WebView from 2023 or newer. It is updated like any other app.</summary>
        bool Modern()
        {
            int v; var m = System.Text.RegularExpressions.Regex.Match(WebSettings.GetDefaultUserAgent(this) ?? "", @"Chrome/(\d+)"); if (!m.Success || !int.TryParse(m.Groups[1].Value, out v) || v >= 105) return true; PackageInfo p = Build.VERSION.SdkInt < BuildVersionCodes.O ? null : WebView.CurrentWebViewPackage;
            new AlertDialog.Builder(this).SetTitle("EXray").SetMessage(Hub.Bridge.T("EXray needs a newer Android System WebView. Update it in the app store and open EXray again.", "EXray به نسخه‌ی تازه‌تری از Android System WebView نیاز دارد. آن را در فروشگاه برنامه به‌روز کنید و دوباره EXray را باز کنید.")).SetPositiveButton(Hub.Bridge.T("Open the store", "باز کردن فروشگاه"), (s, e) => { try { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse("market://details?id=" + (p == null ? "com.google.android.webview" : p.PackageName)))); } catch (ActivityNotFoundException) { } Finish(); }).SetOnCancelListener(null).SetCancelable(false).Show(); return false;
        }
        void Load()
        {
            web = new WebView(this); WebSettings s = web.Settings; s.JavaScriptEnabled = s.DomStorageEnabled = true; s.AllowFileAccess = s.AllowContentAccess = false; s.MediaPlaybackRequiresUserGesture = false; s.SetSupportZoom(false); s.TextZoom = Math.Min(115, s.TextZoom); web.OverScrollMode = OverScrollMode.Never; web.VerticalScrollBarEnabled = false; web.SetBackgroundColor(Back()); web.HapticFeedbackEnabled = true;
            web.SetWebViewClient(new Pages(this)); web.SetWebChromeClient(new Chrome(this)); web.AddJavascriptInterface(Port(), "exrayHost"); box.AddView(web, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)); web.LoadUrl(Home + "index.html");
        }
        public void Reload() { Host.UiGone(); if (web != null) { box.RemoveView(web); web.Destroy(); web = null; } if (!IsFinishing) Load(); }
        public void Send(string json) { if (web != null) web.EvaluateJavascript("window.exrayIn&&exrayIn(" + json + ")", null); }

        protected override void OnResume() { base.OnResume(); Shown = true; if (web != null) web.OnResume(); Hub.Bridge.Resync(true); Host.Deliver(); }
        protected override void OnPause() { Shown = false; if (web != null) web.OnPause(); base.OnPause(); }
        protected override void OnStop() { Hub.Store.Flush(); base.OnStop(); }
        protected override void OnDestroy()
        {
            if (Host.Window == this) { Host.Window = null; Host.UiGone(); } foreach (var t in asks.Values.ToList()) t.TrySetResult(null); asks.Clear(); if (camera != null) camera.TrySetResult(false); if (web != null) { box.RemoveView(web); web.Destroy(); web = null; } base.OnDestroy();
        }
#pragma warning disable CS0672, CA1422 // the old back key is still what works the same on every version
        public override void OnBackPressed() { if (web == null) base.OnBackPressed(); else web.EvaluateJavascript("window.exrayBack?exrayBack():false", new Answer(r => { if (r != "true") MoveTaskToBack(true); })); }
#pragma warning restore CS0672, CA1422

        // ---------- links and shared text ----------
        protected override void OnNewIntent(Intent i) { base.OnNewIntent(i); Take(i); }
        void Take(Intent i)
        {
            string a = i == null ? null : i.Action; if (a == "connect") { Hub.ConnectLast(); return; }
            if (a == "installed")
            {
                int st = i.GetIntExtra(PackageInstaller.ExtraStatus, -100); if (st == -1) { var next = (Intent)i.GetParcelableExtra(Intent.ExtraIntent); if (next != null) StartActivity(next); }
                else if (st > 0 && st != 3) Toast.MakeText(this, i.GetStringExtra(PackageInstaller.ExtraStatusMessage) ?? Hub.Bridge.T("The update could not be installed", "به‌روزرسانی نصب نشد"), ToastLength.Long).Show(); return; // 3: the user said no
            }
            string t = a == Intent.ActionView ? i.DataString : a == Intent.ActionSend ? i.GetStringExtra(Intent.ExtraText) : null; if (string.IsNullOrEmpty(t)) return; Host.Link = t; Host.Deliver();
        }

        // ---------- questions to Android ----------
        /// <summary>Starts another screen and returns its answer, or null when the user left it.</summary>
        public Task<Intent> Ask(Intent i)
        {
            var t = new TaskCompletionSource<Intent>(); int id = ++seq; asks[id] = t; try { StartActivityForResult(i, id); } catch (ActivityNotFoundException) { asks.Remove(id); throw new FormatException(Hub.Bridge.T("No app on this phone can open that", "برنامه‌ای برای باز کردن آن روی گوشی نیست")); } return t.Task;
        }
        protected override void OnActivityResult(int id, Result r, Intent d) { base.OnActivityResult(id, r, d); TaskCompletionSource<Intent> t; if (!asks.TryGetValue(id, out t)) return; asks.Remove(id); t.TrySetResult(r == Result.Ok ? d ?? new Intent() : null); }
        public Task<bool> AllowCamera()
        {
            if (CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted) return Task.FromResult(true); camera = new TaskCompletionSource<bool>(); RequestPermissions(new[] { Android.Manifest.Permission.Camera }, 6); return camera.Task;
        }
        public override void OnRequestPermissionsResult(int id, string[] p, Permission[] r) { base.OnRequestPermissionsResult(id, p, r); if (id == 6 && camera != null) camera.TrySetResult(r.Length > 0 && r[0] == Permission.Granted); }

        // ---------- look ----------
        static bool Light { get { return Hub.Store.Set.theme == "lightbox"; } }
        static Color Back() { return Light ? Color.Rgb(0xDF, 0xE8, 0xEB) : Color.Rgb(0x0D, 0x18, 0x21); }
#pragma warning disable CA1422, CS0618
        public void Colours()
        {
            box.SetBackgroundColor(Back()); if (web != null) web.SetBackgroundColor(Back()); Window.SetStatusBarColor(Color.Transparent); Window.SetNavigationBarColor(Color.Transparent); if (Build.VERSION.SdkInt >= BuildVersionCodes.Q) Window.NavigationBarContrastEnforced = false;
            var f = SystemUiFlags.LayoutStable | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation; if (Light) f |= SystemUiFlags.LightStatusBar | (Build.VERSION.SdkInt >= BuildVersionCodes.O ? SystemUiFlags.LightNavigationBar : 0); Window.DecorView.SystemUiFlags = f;
        }
        /// <summary>The page fills what the system bars, the camera hole and the keyboard leave free.</summary>
        sealed class Edges : Java.Lang.Object, View.IOnApplyWindowInsetsListener
        {
            public WindowInsets OnApplyWindowInsets(View v, WindowInsets i)
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.R) { var e = i.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout() | WindowInsets.Type.Ime()); v.SetPadding(e.Left, e.Top, e.Right, e.Bottom); return WindowInsets.Consumed; }
                v.SetPadding(i.SystemWindowInsetLeft, i.SystemWindowInsetTop, i.SystemWindowInsetRight, i.SystemWindowInsetBottom); return i.ConsumeSystemWindowInsets();
            }
        }
#pragma warning restore CA1422, CS0618

        sealed class Answer : Java.Lang.Object, IValueCallback { readonly Action<string> f; public Answer(Action<string> f) { this.f = f; } public void OnReceiveValue(Java.Lang.Object v) { f(v == null ? "" : v.ToString()); } }
        /// <summary>What the page can reach: Port.java with one function that takes a request. Only pages from the package are ever loaded.</summary>
        static Java.Lang.Object Port()
        {
            var to = new Answer(s => Application.SynchronizationContext.Post(_ => Hub.Bridge.Receive(s), null)); IntPtr c = JNIEnv.FindClass("ir/eris/exray/Port");
            return Java.Lang.Object.GetObject<Java.Lang.Object>(JNIEnv.NewObject(c, JNIEnv.GetMethodID(c, "<init>", "(Landroid/webkit/ValueCallback;)V"), new JValue(to)), JniHandleOwnership.TransferLocalRef);
        }

        sealed class Pages : WebViewClient
        {
            readonly MainActivity a; public Pages(MainActivity a) { this.a = a; }
            static string Mime(string f) { switch (System.IO.Path.GetExtension(f)) { case ".html": return "text/html"; case ".js": return "text/javascript"; case ".css": return "text/css"; case ".png": return "image/png"; case ".woff": return "font/woff"; default: return "application/octet-stream"; } }
            static WebResourceResponse Missing() { return new WebResourceResponse("text/plain", "utf-8", 404, "Not Found", new Dictionary<string, string>(), new MemoryStream()); }
            public override WebResourceResponse ShouldInterceptRequest(WebView v, IWebResourceRequest q)
            {
                string u = q.Url.ToString(); if (!u.StartsWith(Home)) return Missing(); string f = q.Url.Path.TrimStart('/');
                if (f.StartsWith("icon/")) { Stream i = Hub.Phone.Icon(f.Substring(5)); return i == null ? Missing() : new WebResourceResponse("image/png", null, i); }
                if (f.Contains("..")) return Missing(); try { return new WebResourceResponse(Mime(f), f.EndsWith(".png") || f.EndsWith(".woff") ? null : "utf-8", Hub.Ctx.Assets.Open("web/" + f)); } catch (Java.IO.IOException) { return Missing(); } catch (IOException) { return Missing(); }
            }
            public override bool ShouldOverrideUrlLoading(WebView v, IWebResourceRequest q) { if (q.Url.ToString().StartsWith(Home)) return false; Hub.Phone.Open(q.Url.ToString()); return true; }
            public override bool OnRenderProcessGone(WebView v, RenderProcessGoneDetail d) { a.Reload(); return true; }
        }
        sealed class Chrome : WebChromeClient
        {
            readonly MainActivity a; public Chrome(MainActivity a) { this.a = a; }
            public override void OnPermissionRequest(PermissionRequest r)
            {
                if (r.Origin.ToString().TrimEnd('/') == Home.TrimEnd('/') && r.GetResources().All(x => x == PermissionRequest.ResourceVideoCapture) && a.CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted) r.Grant(r.GetResources()); else r.Deny();
            }
            /// <summary>Choosing a picture of a QR code.</summary>
            public override bool OnShowFileChooser(WebView v, IValueCallback cb, FileChooserParams p) { Choose(cb, p); return true; }
            async void Choose(IValueCallback cb, FileChooserParams p)
            {
                Android.Net.Uri[] l = null; try { Intent r = await a.Ask(p.CreateIntent()); if (r != null && r.Data != null) l = new[] { r.Data }; } catch (FormatException) { }
                cb.OnReceiveValue(l == null ? null : (Java.Lang.Object)JavaArray(l));
            }
            static Java.Lang.Object JavaArray(Android.Net.Uri[] l) { return Java.Lang.Object.GetObject<Java.Lang.Object>(JNIEnv.NewArray(l), JniHandleOwnership.TransferLocalRef); }
        }
    }
}
