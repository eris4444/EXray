using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using EXray.Core;
using EXray.Sys;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace EXray.App
{
    /// <summary>The window: a frameless Win32 form that hosts the interface in WebView2, plus the tray icon.</summary>
    public sealed partial class MainForm : Form
    {
        readonly string data, startLink; readonly bool hidden; readonly Store store; readonly Engine engine; readonly Bridge bridge; readonly Paths paths;
        readonly NotifyIcon tray = new NotifyIcon(); readonly ContextMenuStrip menu = new ContextMenuStrip(); readonly Icon iconOn, iconOff, iconBusy;
        CoreWebView2Controller view; bool quitting, shownOnce, uiReady; Action balloonClick;

        public MainForm(string data, bool hidden, string link, string lang)
        {
            this.data = data; this.hidden = hidden; startLink = link; AutoScaleMode = AutoScaleMode.None;
            store = new Store(data); if ((lang == "fa" || lang == "en") && store.Set.lang == "") { store.Set.lang = lang; store.SettingsChanged(); } paths = new Paths(Program.AppDir, data); var net = new WindowsLink(paths, Program.Exe); net.Recover(); engine = new Engine(store, paths, net);
            Text = "EXray"; BackColor = Back(); StartPosition = FormStartPosition.Manual; FormBorderStyle = FormBorderStyle.Sizable; string art = Path.Combine(Program.AppDir, "web", "img");
            iconOn = LoadIcon(Path.Combine(art, "tray-on.ico")); iconOff = LoadIcon(Path.Combine(art, "tray-off.ico")); iconBusy = LoadIcon(Path.Combine(art, "tray-busy.ico")); Icon = Icon.ExtractAssociatedIcon(Program.Exe);
            bridge = new Bridge(this, store, engine, paths, Post); Place();
            tray.Icon = iconOff; tray.Text = "EXray"; tray.Visible = true; tray.ContextMenuStrip = menu; tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) { if (Visible && Form.ActiveForm == this) HideToTray(); else ShowWindow(); } };
            tray.BalloonTipClicked += (s, e) => { Action a = balloonClick; balloonClick = null; if (a != null) a(); else ShowWindow(); };
            menu.Renderer = new MenuPaint(); menu.ShowImageMargin = false; menu.Opening += (s, e) => { BuildMenu(); e.Cancel = false; };
            engine.Changed += UpdateTray; engine.Notice += (k, t) => Notify(bridge.T(k == "lost" ? "Connection lost" : "Switched server", k == "lost" ? "اتصال قطع شد" : "سرور عوض شد"), t);
            SystemEvents.PowerModeChanged += OnPower; SystemEvents.SessionEnding += OnSessionEnd;
            IntPtr h = Handle; // create the window now: commands from other copies and the tray need it even while hidden
            var _ = Boot();
        }
        static Icon LoadIcon(string f) { try { return new Icon(f, SystemInformation.SmallIconSize); } catch (Exception e) when (e is IOException || e is ArgumentException) { return Icon.ExtractAssociatedIcon(Program.Exe); } }
        Color Back() { return store.Set.theme == "lightbox" ? Color.FromArgb(0xDF, 0xE8, 0xEB) : Color.FromArgb(0x0D, 0x18, 0x21); }

        // A hidden start still creates the window handle, but never shows it.
        protected override void SetVisibleCore(bool v) { if (v && hidden && !shownOnce) { shownOnce = true; v = false; } base.SetVisibleCore(v); }
        protected override void OnShown(EventArgs e) { base.OnShown(e); shownOnce = true; }

        void Place()
        {
            Settings s = store.Set; float k = DeviceDpi / 96f; Rectangle wa = Screen.PrimaryScreen.WorkingArea; MinimumSize = new Size((int)(920 * k), (int)(600 * k));
            int w = s.winW > 0 ? s.winW : (int)(1200 * k), h = s.winH > 0 ? s.winH : (int)(780 * k); var r = new Rectangle(s.winX, s.winY, w, h);
            if (s.winX == int.MinValue || !Screen.AllScreens.Any(x => { Rectangle i = Rectangle.Intersect(x.WorkingArea, r); return i.Width > 200 && i.Height > 100; })) { w = Math.Min(w, wa.Width); h = Math.Min(h, wa.Height); r = new Rectangle(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h); }
            Bounds = r; if (s.winMax) WindowState = FormWindowState.Maximized;
        }
        void Remember()
        {
            if (WindowState == FormWindowState.Minimized || !shownOnce) return; Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds; Settings s = store.Set;
            s.winX = r.X; s.winY = r.Y; s.winW = r.Width; s.winH = r.Height; s.winMax = WindowState == FormWindowState.Maximized; store.SettingsChanged();
        }

        // ---------- WebView2 ----------
        async Task Boot()
        {
            try
            {
                string ver = null; try { ver = CoreWebView2Environment.GetAvailableBrowserVersionString(); } catch (WebView2RuntimeNotFoundException) { }
                if (ver == null) { Fail("EXray needs the Microsoft Edge WebView2 Runtime, which is missing on this computer.\n\nOpen the download page?", "https://go.microsoft.com/fwlink/p/?LinkId=2124703"); return; }
                var opt = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = "--disable-features=msSmartScreenProtection,ElasticOverscroll --no-proxy-server" + (Environment.GetEnvironmentVariable("EXRAY_DEBUG_PORT") is string dp && dp != "" ? " --remote-debugging-port=" + int.Parse(dp) : "") };
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(data, "webview"), opt); view = await env.CreateCoreWebView2ControllerAsync(Handle);
                view.DefaultBackgroundColor = Back(); view.Bounds = ClientRectangle; view.IsVisible = Visible && WindowState != FormWindowState.Minimized; CoreWebView2 w = view.CoreWebView2; CoreWebView2Settings st = w.Settings;
                st.AreDefaultContextMenusEnabled = st.IsStatusBarEnabled = st.IsZoomControlEnabled = st.AreBrowserAcceleratorKeysEnabled = st.IsSwipeNavigationEnabled = st.IsPinchZoomEnabled = st.IsGeneralAutofillEnabled = st.IsPasswordAutosaveEnabled = st.AreDevToolsEnabled = false;
                w.SetVirtualHostNameToFolderMapping("app.exray", Path.Combine(Program.AppDir, "web"), CoreWebView2HostResourceAccessKind.Deny);
                // The interface never leaves its own pages: links open in the normal browser.
                w.NavigationStarting += (s, e) => { if (!e.Uri.StartsWith("https://app.exray/")) e.Cancel = true; }; w.NewWindowRequested += (s, e) => { e.Handled = true; Program.Open(e.Uri); };
                w.WebMessageReceived += (s, e) => { if (e.Source.StartsWith("https://app.exray/")) bridge.Receive(e.TryGetWebMessageAsString()); };
                w.ProcessFailed += (s, e) => { uiReady = false; if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited || e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) w.Reload(); else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) { view = null; BeginInvoke(new Action(() => { var _ = Boot(); })); } };
                w.Navigate("https://app.exray/index.html");
            }
            catch (Exception e) { Program.Report(data, e); Fail("The window could not be created:\n" + e.Message, null); }
        }
        void Fail(string text, string url)
        {
            if (url == null) MessageBox.Show(text, "EXray", MessageBoxButtons.OK, MessageBoxIcon.Error); else if (MessageBox.Show(text, "EXray", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes) Program.Open(url); Quit();
        }
        void Post(string json) { if (view != null && uiReady) try { view.CoreWebView2.PostWebMessageAsJson(json); } catch (COMException) { } catch (InvalidOperationException) { } }
        public void UiOpen() { uiReady = true; }
        /// <summary>Runs once, after the interface has its data.</summary>
        public void UiReady()
        {
            if (started) return; started = true; if (startLink != "") Command(startLink); else if (store.Set.autoConnect && store.Find(store.Set.selected) != null) bridge.Guard(engine.Connect(store.Set.selected)); bridge.StartTimers();
        }
        bool started;

        public void Command(string t)
        {
            if (t == "quit") { Quit(); return; }
            ShowWindow(); if (t.IndexOf("://", StringComparison.Ordinal) > 0) bridge.Link(t);
        }

        // ---------- window ----------
        public void ShowWindow() { shownOnce = true; if (!Visible) Show(); if (WindowState == FormWindowState.Minimized) WindowState = store.Set.winMax ? FormWindowState.Maximized : FormWindowState.Normal; Activate(); SetForegroundWindow(Handle); Awake(true); }
        void HideToTray() { Remember(); Hide(); Awake(false); }
        /// <summary>A hidden interface is suspended, which frees most of its memory and stops all drawing.</summary>
        async void Awake(bool on)
        {
            if (view == null) return;
            try { if (on) { view.IsVisible = true; view.CoreWebView2.Resume(); view.NotifyParentWindowPositionChanged(); bridge.Resync(); } else { view.IsVisible = false; await Task.Delay(400); if (view != null && !view.IsVisible) await view.CoreWebView2.TrySuspendAsync(); } }
            catch (COMException) { } catch (InvalidOperationException) { }
        }
        public void Win(string op)
        {
            if (op == "min") WindowState = FormWindowState.Minimized; else if (op == "max") WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            else if (op == "close") Close(); else if (op == "quit") Quit(); else if (op == "drag") { ReleaseCapture(); PostMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } else if (op == "top" && WindowState == FormWindowState.Normal) { ReleaseCapture(); PostMessage(Handle, 0xA1, (IntPtr)12, IntPtr.Zero); }
            else if (op == "menu") { ReleaseCapture(); PostMessage(Handle, 0x313, IntPtr.Zero, (IntPtr)((Cursor.Position.Y << 16) | (Cursor.Position.X & 0xffff))); }
        }
        public void ThemeChanged() { BackColor = Back(); if (view != null) view.DefaultBackgroundColor = Back(); Frame(); }
        public JObj WindowState2() { return new JObj { { "max", WindowState == FormWindowState.Maximized }, { "active", ContainsFocus || Form.ActiveForm == this } }; }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing && store.Set.closeToTray) { e.Cancel = true; HideToTray(); if (!told) { told = true; if (!File.Exists(Path.Combine(data, "tray-hint"))) { try { File.WriteAllText(Path.Combine(data, "tray-hint"), ""); } catch (IOException) { } Notify("EXray", bridge.T("EXray keeps running here. Right-click the icon to quit.", "EXray اینجا روشن می‌ماند. برای خروج، راست‌کلیک کنید.")); } } return; }
            base.OnFormClosing(e); if (!e.Cancel) Cleanup();
        }
        bool told, cleaned;
        void Cleanup() { if (cleaned) return; cleaned = true; Remember(); SystemEvents.PowerModeChanged -= OnPower; SystemEvents.SessionEnding -= OnSessionEnd; tray.Visible = false; engine.Shutdown(); store.Flush(); }
        public void Quit() { quitting = true; Close(); if (!IsDisposed && !cleaned) Cleanup(); Application.Exit(); }
        void OnSessionEnd(object s, SessionEndingEventArgs e) { if (IsHandleCreated) Invoke(new Action(() => { engine.Shutdown(); store.Flush(); })); }
        void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume && IsHandleCreated) BeginInvoke(new Action(async () => { await Task.Delay(4000); if (engine.Now.state == "on") bridge.Guard(engine.Reconnect()); })); }

        // ---------- frame: the system border stays for resizing, shadow and snapping, only the title bar is removed ----------
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int L, R, T, B; }
        [DllImport("user32.dll")] static extern bool ReleaseCapture(); [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l); [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f); [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int i, uint dpi); [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h); [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s); [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
        void Frame()
        {
            int dark = store.Set.theme == "lightbox" ? 0 : 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4); int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
            Color c = store.Set.theme == "lightbox" ? Color.FromArgb(0xB4, 0xC4, 0xCB) : Color.FromArgb(0x2A, 0x3D, 0x4B); int border = c.R | c.G << 8 | c.B << 16; DwmSetWindowAttribute(Handle, 34, ref border, 4);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Frame(); SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x27); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x83 && m.WParam != IntPtr.Zero) // WM_NCCALCSIZE
            {
                RECT before = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT)); base.WndProc(ref m); RECT r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT)); r.T = before.T;
                if (IsZoomed(Handle)) { uint d = GetDpiForWindow(Handle); r.T += GetSystemMetricsForDpi(33, d) + GetSystemMetricsForDpi(92, d); }
                Marshal.StructureToPtr(r, m.LParam, false); m.Result = IntPtr.Zero; return;
            }
            if (m.Msg == 0x2E0) // WM_DPICHANGED
            {
                RECT r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT)); float k = (m.WParam.ToInt32() & 0xffff) / 96f; MinimumSize = new Size((int)(920 * k), (int)(600 * k)); SetWindowPos(Handle, IntPtr.Zero, r.L, r.T, r.R - r.L, r.B - r.T, 0x14); return;
            }
            base.WndProc(ref m);
            if (m.Msg == 0x3 && view != null) view.NotifyParentWindowPositionChanged(); // WM_MOVE
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e); if (view == null) return;
            if (WindowState == FormWindowState.Minimized) { view.IsVisible = false; return; }
            if (Visible) view.IsVisible = true; view.Bounds = ClientRectangle; Post(Json.Write(new JObj { { "ev", "window" }, { "d", WindowState2() } }));
        }
        protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); Remember(); }
        protected override void OnActivated(EventArgs e) { base.OnActivated(e); if (view != null && view.IsVisible) try { view.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch (ArgumentException) { } catch (COMException) { } }

        // ---------- tray ----------
        void UpdateTray()
        {
            string st = engine.Now.state; tray.Icon = st == "on" ? iconOn : st == "off" ? iconOff : iconBusy; Server s = store.Find(engine.Now.server); string t = st == "on" && s != null ? "EXray\n" + s.name : "EXray"; tray.Text = t.Length > 62 ? t.Substring(0, 62) : t;
        }
        public void Notify(string title, string text, Action click = null) { if (!store.Set.notify) return; balloonClick = click; tray.ShowBalloonTip(4000, title, string.IsNullOrEmpty(text) ? " " : text, ToolTipIcon.None); }
        void BuildMenu()
        {
            menu.Items.Clear(); bool fa = bridge.Persian; menu.RightToLeft = fa ? RightToLeft.Yes : RightToLeft.No; menu.Font = new Font("Segoe UI", 9.5f); string st = engine.Now.state; Server sel = store.Find(store.Set.selected);
            if (st == "off") Item(menu.Items, bridge.T("Connect", "اتصال") + (sel != null ? "   " + Short(sel.name) : ""), () => bridge.Guard(engine.Connect(store.Set.selected)), false, sel != null); else Item(menu.Items, bridge.T("Disconnect", "قطع اتصال"), () => bridge.Guard(engine.Disconnect()));
            var list = store.Servers.Where(x => x.fav).Concat(store.Servers.Where(x => !x.fav && x.ping > 0).OrderBy(x => x.ping)).Take(12).ToList();
            if (list.Count > 0) { var sub = new ToolStripMenuItem(bridge.T("Servers", "سرورها")) { ForeColor = MenuPaint.Text }; sub.DropDown.RightToLeft = menu.RightToLeft; ((ToolStripDropDownMenu)sub.DropDown).ShowImageMargin = false; sub.DropDown.Renderer = menu.Renderer; foreach (Server s in list) { string id = s.id; Item(sub.DropDownItems, Short(s.name) + (s.ping > 0 ? "   " + s.ping + " ms" : ""), () => bridge.Guard(engine.Connect(id)), engine.On && engine.Now.server == id); } menu.Items.Add(sub); }
            menu.Items.Add(new ToolStripSeparator());
            Item(menu.Items, bridge.T("System proxy", "پراکسی سیستم"), () => bridge.SetMode("system"), store.Set.mode == "system"); Item(menu.Items, bridge.T("TUN, all programs", "تونل کامل (TUN)"), () => bridge.SetMode("tun"), store.Set.mode == "tun"); Item(menu.Items, bridge.T("Local port only", "فقط پورت محلی"), () => bridge.SetMode("manual"), store.Set.mode == "manual");
            menu.Items.Add(new ToolStripSeparator()); Item(menu.Items, bridge.T("Open EXray", "باز کردن EXray"), ShowWindow); Item(menu.Items, bridge.T("Quit", "خروج"), Quit);
        }
        static string Short(string s) { return (s.Length > 34 ? s.Substring(0, 33) + "…" : s).Replace("&", "&&"); }
        static void Item(ToolStripItemCollection c, string text, Action a, bool check = false, bool enabled = true) { var i = new ToolStripMenuItem((check ? "●  " : "") + text) { ForeColor = check ? MenuPaint.Accent : MenuPaint.Text, Enabled = enabled, Padding = new Padding(4, 3, 4, 3) }; i.Click += (s, e) => a(); c.Add(i); }

        sealed class MenuPaint : ToolStripProfessionalRenderer
        {
            public static readonly Color Text = Color.FromArgb(0xE3, 0xEC, 0xEF), Accent = Color.FromArgb(0xFF, 0xB2, 0x4D); static readonly Color Bg = Color.FromArgb(0x14, 0x23, 0x2E), Hot = Color.FromArgb(0x24, 0x38, 0x46), Line = Color.FromArgb(0x2A, 0x3D, 0x4B);
            public MenuPaint() { RoundedEdges = false; }
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Bg); }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { using (var p = new Pen(Line)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1); }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) { using (var b = new SolidBrush(e.Item.Selected && e.Item.Enabled ? Hot : Bg)) e.Graphics.FillRectangle(b, 2, 0, e.Item.Width - 3, e.Item.Height); }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) { using (var p = new Pen(Line)) e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2); }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Text; base.OnRenderArrow(e); }
        }
        protected override void Dispose(bool d) { if (d) { tray.Dispose(); menu.Dispose(); if (view != null) { view.Close(); view = null; } } base.Dispose(d); }
    }
}
