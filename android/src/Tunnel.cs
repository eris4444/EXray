using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;
using Android.Runtime;
using Android.Service.QuickSettings;
using EXray.App;
using EXray.Core;
using EXray.Sys;

namespace EXray.Droid
{
    /// <summary>Turns the packets of the VPN interface into connections to the local port (hev-socks5-tunnel, inside this process).</summary>
    static class Packets
    {
        static readonly IntPtr cls = JNIEnv.FindClass("hev/htproxy/TProxyService");
        static IntPtr Method(string n, string sig) { return JNIEnv.GetStaticMethodID(cls, n, sig); }
        public static bool Start(string config, int fd)
        {
            IntPtr s = JNIEnv.NewString(config); try { return JNIEnv.CallStaticBooleanMethod(cls, Method("TProxyStartService", "(Ljava/lang/String;I)Z"), new JValue(s), new JValue(fd)); } finally { JNIEnv.DeleteLocalRef(s); }
        }
        public static void Stop() { JNIEnv.CallStaticBooleanMethod(cls, Method("TProxyStopService", "()Z")); }
    }

    /// <summary>The VPN interface of Android. EXray itself stays outside of it, so its cores reach the servers directly.</summary>
    sealed class VpnLink : ILink
    {
        readonly Context ctx; ParcelFileDescriptor tun; string tunKey = ""; int tunPort;
        public event Action<string> Died;
        public VpnLink(Context c) { ctx = c; }
        public bool Inside { get { return false; } }
        public void Recover() { }
        public void Lost(string why) { if (Died != null) Died(why); }

        public async Task Prepare(Settings set, RunContext c, CancellationToken ct)
        {
            await Hub.Lists; ct.ThrowIfCancellationRequested(); c.AnswerDns = set.mode == "tun"; c.Phone = true; c.SystemDns = Net.SystemDns();
            if (set.mode == "tun") await Hub.Phone.AllowVpn(); Hub.Phone.AllowNotifications(); ct.ThrowIfCancellationRequested(); await Tunnel.Begin(ctx);
        }
        public Task Up(Settings set, RunContext c, CancellationToken ct)
        {
            if (set.mode != "tun") { Close(); return Task.CompletedTask; }
            int mtu = Math.Max(1280, Math.Min(9000, set.tunMtu)); string key = string.Join("|", mtu, set.ipv6, set.bypassLan, set.appMode, string.Join(",", set.apps));
            if (tun != null && tunKey == key && tunPort == c.MixedPort) return Task.CompletedTask;
            Tunnel s = Tunnel.Current; if (s == null) throw new CoreException("Android stopped the VPN service. Try again.");
            // A changed interface replaces the old one at once, so nothing slips past the tunnel in between.
            ParcelFileDescriptor old = tun; if (old != null) Packets.Stop(); ParcelFileDescriptor now = tun != null && tunKey == key ? tun : s.Establish(set, mtu);
            if (now == null) { tun = old; Close(); throw new CoreException("Android did not allow the VPN. Another VPN app may be set to always on."); }
            if (old != null && old != now) old.Close(); tun = now; tunKey = key; tunPort = c.MixedPort;
            string f = Path.Combine(Hub.Paths.Run, "packets.yml");
            File.WriteAllText(f, "tunnel:\n  mtu: " + mtu + "\n  ipv4: " + Tunnel.Address + (set.ipv6 ? "\n  ipv6: '" + Tunnel.Address6 + "'" : "") + "\nsocks5:\n  port: " + c.MixedPort + "\n  address: 127.0.0.1\n  udp: 'udp'\nmisc:\n  log-level: error\n");
            if (!Packets.Start(f, tun.Fd)) { Close(); throw new CoreException("The VPN interface could not be started"); }
            return Task.CompletedTask;
        }
        void Close() { if (tun == null) return; Packets.Stop(); try { tun.Close(); } catch (Java.IO.IOException) { } tun = null; tunKey = ""; }
        public void Down(Action<string> say) { Close(); Tunnel.End(); }

        // ---------- changes of network ----------
        /// <summary>The DNS server of the network underneath. EXray is outside of its own VPN, so the active network is the real one.</summary>
        public string Dns()
        {
            var m = (ConnectivityManager)ctx.GetSystemService(Context.ConnectivityService); Network n = m.ActiveNetwork; LinkProperties p = n == null ? null : m.GetLinkProperties(n); if (p == null) return "";
            var l = p.DnsServers.Where(a => !a.IsLinkLocalAddress).OrderBy(a => a is Java.Net.Inet4Address ? 0 : 1).Select(a => a.HostAddress).ToList(); return l.Count == 0 ? "" : l[0];
        }
        public void Watch() { var m = (ConnectivityManager)ctx.GetSystemService(Context.ConnectivityService); m.RegisterNetworkCallback(new NetworkRequest.Builder().AddCapability(NetCapability.Internet).AddCapability(NetCapability.NotVpn).Build(), new Nets(this)); }
        int turn; Network last;
        /// <summary>Connections of the old network are dead. If the server does not answer over the new one, the cores start afresh.</summary>
        async void Moved(Network n)
        {
            if (last != null && last.Equals(n)) return; bool first = last == null; last = n; if (first) return; int me = ++turn; await Task.Delay(1500); if (me != turn || Hub.Engine.Now.state != "on") return;
            try { await Hub.Engine.Check(); if (me == turn && Hub.Engine.Now.state == "on" && Hub.Engine.Now.ping < 0) await Hub.Engine.Reconnect(); } catch (System.OperationCanceledException) { }
        }
        sealed class Nets : ConnectivityManager.NetworkCallback
        {
            readonly VpnLink l; public Nets(VpnLink l) { this.l = l; }
            public override void OnAvailable(Network n) { Application.SynchronizationContext.Post(_ => l.Moved(n), null); }
        }
    }

    /// <summary>Keeps EXray running in the background and owns the VPN interface. Declared in AndroidManifest.xml.</summary>
    [Register("ir.eris.exray.Tunnel")]
    public sealed class Tunnel : VpnService
    {
        public const string Address = "172.19.0.1", Dns = "172.19.0.2", Address6 = "fdfe:dcba:9876::1"; const string Stop = "ir.eris.exray.STOP"; const int Id = 1;
        public static Tunnel Current; static TaskCompletionSource<bool> waiting; static bool shown; static JObj rate;
        public static bool ScreenOn { get { return ((PowerManager)Hub.Ctx.GetSystemService(PowerService)).IsInteractive; } }

        public static async Task Begin(Context c)
        {
            if (Current != null && shown) return; waiting = new TaskCompletionSource<bool>(); var i = new Intent(c, typeof(Tunnel));
            try { if (Build.VERSION.SdkInt >= BuildVersionCodes.O) c.StartForegroundService(i); else c.StartService(i); }
            catch (Java.Lang.IllegalStateException) { throw new CoreException("Android does not let EXray start in the background. Open EXray and connect there."); }
            if (await Task.WhenAny(waiting.Task, Task.Delay(8000)) != waiting.Task) throw new CoreException("Android stopped the VPN service. Try again.");
        }
        public static void End() { rate = null; if (Current == null) return; shown = false; Current.StopForeground(StopForegroundFlags.Remove); Current.StopSelf(); }

        public override StartCommandResult OnStartCommand(Intent i, StartCommandFlags f, int id)
        {
            Current = this; Show(); if (waiting != null) waiting.TrySetResult(true); string a = i == null ? "" : i.Action ?? "start";
            if (a == Stop) Hub.Off();
            // Android starts the service itself after ending the process (no intent) and for an always-on VPN.
            else if ((a == "" || a == ServiceInterface) && Hub.Engine.Now.state == "off") { if (Hub.Store.Servers.Count == 0) End(); else Hub.ConnectLast(); }
            return StartCommandResult.Sticky;
        }
        public override void OnRevoke() { Hub.Off(); } // another VPN app took over
        public override void OnDestroy() { if (Current == this) { Current = null; shown = false; } base.OnDestroy(); }

        public ParcelFileDescriptor Establish(Settings set, int mtu)
        {
            var b = new Builder(this); b.SetSession("EXray").SetMtu(mtu).AddAddress(Address, 30).AddDnsServer(Dns).SetConfigureIntent(Open(this)); if (Build.VERSION.SdkInt >= BuildVersionCodes.Q) b.SetMetered(false);
            if (set.bypassLan) foreach (string r in Public4) { int s = r.IndexOf('/'); b.AddRoute(r.Substring(0, s), int.Parse(r.Substring(s + 1))); } else b.AddRoute("0.0.0.0", 0);
            b.AddRoute(Dns, 32); // Android 7 and 8 make no route for the subnet of the interface: names would be asked outside of the tunnel
            // Without an IPv6 address Android blocks IPv6 for the apps in the tunnel, so it cannot leak.
            if (set.ipv6) { b.AddAddress(Address6, 126); if (set.bypassLan) b.AddRoute("2000::", 3); else b.AddRoute("::", 0); }
            bool only = set.appMode == "only" && set.apps.Any(Installed);
            if (only) { foreach (string p in set.apps.Where(x => x != PackageName && Installed(x))) b.AddAllowedApplication(p); }
            else { b.AddDisallowedApplication(PackageName); if (set.appMode == "except") foreach (string p in set.apps.Where(x => x != PackageName && Installed(x))) b.AddDisallowedApplication(p); }
            return b.Establish();
        }
        bool Installed(string p) { try { PackageManager.GetPackageInfo(p, 0); return true; } catch (PackageManager.NameNotFoundException) { return false; } }
        /// <summary>All of IPv4 except private, link-local and multicast addresses.</summary>
        public static readonly string[] Public4 = ("0.0.0.0/5 8.0.0.0/7 11.0.0.0/8 12.0.0.0/6 16.0.0.0/4 32.0.0.0/3 64.0.0.0/3 96.0.0.0/4 112.0.0.0/5 120.0.0.0/6 124.0.0.0/7 126.0.0.0/8 128.0.0.0/3 160.0.0.0/5 168.0.0.0/8 169.0.0.0/9 169.128.0.0/10 169.192.0.0/11 169.224.0.0/12 169.240.0.0/13 169.248.0.0/14 169.252.0.0/15 169.255.0.0/16 170.0.0.0/7 172.0.0.0/12 172.32.0.0/11 172.64.0.0/10 172.128.0.0/9 173.0.0.0/8 174.0.0.0/7 176.0.0.0/4 " +
            "192.0.0.0/9 192.128.0.0/11 192.160.0.0/13 192.169.0.0/16 192.170.0.0/15 192.172.0.0/14 192.176.0.0/12 192.192.0.0/10 193.0.0.0/8 194.0.0.0/7 196.0.0.0/6 200.0.0.0/5 208.0.0.0/4").Split(' ');

        // ---------- notification ----------
        public static PendingIntent Open(Context c) { return PendingIntent.GetActivity(c, 1, new Intent(c, typeof(MainActivity)).SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop), PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent); }
        public static Notification.Builder Note(Context c, string channel, string name, NotificationImportance level)
        {
            if (Build.VERSION.SdkInt < BuildVersionCodes.O) return new Notification.Builder(c);
            var m = (NotificationManager)c.GetSystemService(NotificationService); var ch = new NotificationChannel(channel, name, level); ch.SetShowBadge(false); m.CreateNotificationChannel(ch); return new Notification.Builder(c, channel);
        }
        Notification Make()
        {
            Engine.Status s = Hub.Engine.Now; Server v = Hub.Store.Find(s.server); Bridge b = Hub.Bridge; string text = s.state == "on" ? (rate == null ? b.T("Connected", "متصل") : "↓ " + Size(rate.Long("down")) + "/s   ↑ " + Size(rate.Long("up")) + "/s") : b.T("Connecting…", "در حال اتصال…");
            var n = Note(this, "tunnel", b.T("Connection", "اتصال"), NotificationImportance.Low).SetSmallIcon(Phone.Res(this, "drawable", "ic_tunnel")).SetContentTitle(v == null ? "EXray" : v.name).SetContentText(text).SetContentIntent(Open(this)).SetOngoing(true).SetOnlyAlertOnce(true).SetShowWhen(false).SetColor(unchecked((int)0xFFFFB24D)).SetVisibility(NotificationVisibility.Public);
            n.AddAction(new Notification.Action.Builder(Android.Graphics.Drawables.Icon.CreateWithResource(this, Phone.Res(this, "drawable", "ic_tunnel")), b.T("Disconnect", "قطع اتصال"), PendingIntent.GetService(this, 2, new Intent(this, typeof(Tunnel)).SetAction(Stop), PendingIntentFlags.Immutable)).Build());
            if (Build.VERSION.SdkInt >= BuildVersionCodes.S) n.SetForegroundServiceBehavior(1); return n.Build();
        }
        void Show()
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake) StartForeground(Id, Make(), ForegroundService.TypeSpecialUse); else StartForeground(Id, Make()); shown = true;
        }
        public static void Refresh() { if (Hub.Engine.Now.state != "on") rate = null; Draw(); }
        public static void Traffic(JObj t) { rate = t; if (ScreenOn) Draw(); }
        static void Draw() { if (Current != null && shown && Hub.Engine.Now.state != "off") ((NotificationManager)Current.GetSystemService(NotificationService)).Notify(Id, Current.Make()); }
        static string Size(long n) { string[] u = { "B", "KB", "MB", "GB" }; double v = n; int i = 0; while (v >= 999.5 && i < 3) { v /= 1000; i++; } return v.ToString(i == 0 || v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00", System.Globalization.CultureInfo.InvariantCulture) + " " + u[i]; }
    }

    /// <summary>The tile in the quick settings.</summary>
    [Register("ir.eris.exray.Tile")]
    public sealed class Tile : TileService
    {
        public static void Refresh(Context c) { try { RequestListeningState(c, new ComponentName(c, Java.Lang.Class.FromType(typeof(Tile)))); } catch (Java.Lang.Exception) { } } // thrown while the tile is not in use
        public override void OnStartListening()
        {
            base.OnStartListening(); var t = QsTile; if (t == null) return; Engine.Status s = Hub.Engine.Now; Server v = Hub.Store.Find(s.state == "off" ? Hub.Store.Set.selected : s.server); t.State = s.state == "off" ? TileState.Inactive : TileState.Active; t.Label = "EXray";
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q) t.Subtitle = s.state == "on" ? (v == null ? "" : v.name) : s.state == "off" ? Hub.Bridge.T("Off", "قطع") : Hub.Bridge.T("Connecting…", "در حال اتصال…"); t.UpdateTile();
        }
        public override void OnClick()
        {
            base.OnClick(); if (Hub.Engine.Now.state != "off") { Hub.Off(); return; }
            if (Hub.Store.Servers.Count > 0 && (Hub.Store.Set.mode != "tun" || VpnService.Prepare(this) == null)) { Hub.ConnectLast(); return; }
            // The VPN has not been allowed yet: only a window can ask for it.
            var i = new Intent(this, typeof(MainActivity)).SetAction("connect").SetFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake) StartActivityAndCollapse(PendingIntent.GetActivity(this, 3, i, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent));
            else
#pragma warning disable CA1422
                StartActivityAndCollapse(i);
#pragma warning restore CA1422
        }
    }

    /// <summary>After the phone starts (when chosen in the settings) and after an update of EXray that interrupted the tunnel.</summary>
    [Register("ir.eris.exray.Boot")]
    public sealed class Boot : BroadcastReceiver
    {
        public override void OnReceive(Context c, Intent i) { if (i.Action == Intent.ActionBootCompleted ? Hub.Store.Set.autostart : i.Action == Intent.ActionMyPackageReplaced && Hub.WasOn) Hub.ConnectLast(); }
    }
}
