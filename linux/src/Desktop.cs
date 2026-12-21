using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EXray.Core;
using EXray.Gui;
using EXray.Sys;

namespace EXray.App
{
    /// <summary>The window: GTK with the interface in WebKitGTK, its own title bar drawn by the page, and the tray indicator.</summary>
    sealed class Desktop : IHost
    {
        const string Origin = "exray-app://app/";
        readonly string data, startLink, web; readonly bool hidden; readonly Store store; readonly Engine engine; readonly Bridge bridge; readonly Paths paths; readonly LinuxLink link; readonly SynchronizationContext ui = SynchronizationContext.Current;
        readonly IntPtr win, view; IntPtr indicator; bool quitting, uiReady, started, shown, cleaned, maxed, active, told;
        readonly Dictionary<IntPtr, Action> menuActions = new Dictionary<IntPtr, Action>(); string menuKey = "";

        public Desktop(string data, bool hidden, string link, string lang)
        {
            this.data = data; this.hidden = hidden; startLink = link; web = Path.Combine(Program.AppDir, "web");
            store = new Store(data); if ((lang == "fa" || lang == "en") && store.Set.lang == "") { store.Set.lang = lang; store.SettingsChanged(); }
            paths = new Paths(Program.AppDir, data); this.link = new LinuxLink(paths, data); this.link.Recover(); engine = new Engine(store, paths, this.link);
            bridge = new Bridge(this, store, engine, paths, Post);
            engine.Changed += Tray; engine.Notice += (k, t) => Notify(bridge.T(k == "lost" ? "Connection lost" : "Switched server", k == "lost" ? "اتصال قطع شد" : "سرور عوض شد"), t);

            win = N.gtk_window_new(0); N.AddClass(win, "exray"); N.Title(win, "EXray"); N.WmClass(win, "exray", "EXray"); IconSetup();
            N.gtk_widget_set_size_request(win, 920, 600); Settings s = store.Set; N.gtk_window_set_default_size(win, s.winW > 0 ? Math.Max(920, s.winW) : 1200, s.winH > 0 ? Math.Max(600, s.winH) : 780);
            if (s.winX != int.MinValue && X11) N.gtk_window_move(win, s.winX, s.winY); if (s.winMax) N.gtk_window_maximize(win);
            // The page draws the title bar. An empty one keeps the system's resize borders and shadow.
            IntPtr bar = N.gtk_event_box_new(); N.gtk_widget_set_size_request(bar, -1, 0); N.gtk_window_set_titlebar(win, bar);
            Theme();

            IntPtr ucm = N.webkit_user_content_manager_new(); N.Handler(ucm, "exray"); N.On(ucm, "script-message-received::exray", new N.Cb1(OnMessage));
            IntPtr wc = N.webkit_web_context_get_default(); N.webkit_web_context_set_cache_model(wc, 0); N.Scheme(wc, "exray-app", Serve);
            view = N.webkit_web_view_new_with_user_content_manager(ucm); IntPtr st = N.webkit_web_view_get_settings(view);
            N.webkit_settings_set_enable_back_forward_navigation_gestures(st, false); N.webkit_settings_set_javascript_can_access_clipboard(st, true);
            N.webkit_settings_set_enable_developer_extras(st, Environment.GetEnvironmentVariable("EXRAY_DEVTOOLS") == "1");
            if (Environment.GetEnvironmentVariable("EXRAY_SOFTWARE") == "1") N.webkit_settings_set_hardware_acceleration_policy(st, 2);
            N.webkit_web_view_set_background_color(view, N.Rgba(Back()));
            N.On(view, "decide-policy", new N.CbB2(OnPolicy)); N.On(view, "create", new N.CbP1((v, a, d) => IntPtr.Zero)); N.On(view, "context-menu", new N.CbB2((v, m, e, d) => true)); // the page has its own menus
            N.On(view, "web-process-terminated", new N.Cb1((v, r, d) => { uiReady = false; N.webkit_web_view_reload(view); }));
            N.gtk_container_add(win, view);
            N.On(win, "delete-event", new N.CbB1((w, e, d) => { Close(); return true; }));
            N.On(win, "window-state-event", new N.CbB1(OnState)); N.On(win, "configure-event", new N.CbB1((w, e, d) => { Remember(); return false; }));
            N.On(win, "notify::is-active", new N.Cb1((w, p, d) => { bool a = N.gtk_window_is_active(win); if (a != active) { active = a; SendWindow(); } }));
            N.LoadUri(view, Origin + "index.html");
            if (!hidden) Show(); else N.gtk_widget_show(view);
            TrayStart(); Debugger.Start(this);
        }
        static bool X11 { get { return N.DisplayKind().Contains("X11"); } }
        string Back() { return store.Set.theme == "lightbox" ? "#DFE8EB" : "#0D1821"; }
        void Theme()
        {
            N.SetBool(N.gtk_settings_get_default(), "gtk-application-prefer-dark-theme", store.Set.theme != "lightbox");
            // Without a compositor GTK has no shadow to draw, and paints the frame in the colours of the system theme instead: here it takes the page's colours.
            string edge = store.Set.theme == "lightbox" ? "#B4C4CB" : "#2A3D4B";
            N.Css("window.exray { background-color: " + Back() + "; }" + (N.Composited ? "" : " window.exray decoration { box-shadow: none; border: 1px solid " + edge + "; border-radius: 0; margin: 0; background-color: " + Back() + "; } window.exray.solid-csd { padding: 0; background-color: " + Back() + "; }"));
        }
        void IconSetup()
        {
            string png = Path.Combine(Program.AppDir, "img", "exray-256.png"); if (File.Exists(png)) N.IconFile(win, png); else N.IconName(win, "exray");
        }

        // ---------- the page ----------
        void Serve(IntPtr req, IntPtr d)
        {
            string p = N.Str(N.webkit_uri_scheme_request_get_path(req)) ?? "/"; p = Uri.UnescapeDataString(p.Split('?', '#')[0]).TrimStart('/'); if (p == "") p = "index.html";
            string f = Path.GetFullPath(Path.Combine(web, p));
            if (!f.StartsWith(web + "/", StringComparison.Ordinal) || !File.Exists(f)) { N.Refuse(req, "Not found"); return; }
            string ext = Path.GetExtension(f).ToLowerInvariant(); string mime = ext == ".html" ? "text/html" : ext == ".js" || ext == ".mjs" ? "text/javascript" : ext == ".css" ? "text/css" : ext == ".png" ? "image/png" : ext == ".svg" ? "image/svg+xml" : ext == ".woff" ? "font/woff" : ext == ".woff2" ? "font/woff2" : ext == ".json" ? "application/json" : "application/octet-stream";
            try { N.Answer(req, File.ReadAllBytes(f), mime); } catch (IOException e) { N.Refuse(req, e.Message); }
        }
        void OnMessage(IntPtr m, IntPtr result, IntPtr d)
        {
            string t = N.Take(N.jsc_value_to_string(N.webkit_javascript_result_get_js_value(result)));
            if (t == null) return; if (t.StartsWith("{\"dbg\":", StringComparison.Ordinal)) { Debugger.Answer(t); return; } bridge.Receive(t);
        }
        bool OnPolicy(IntPtr v, IntPtr decision, int type, IntPtr d)
        {
            if (type != 0 && type != 1) return false; // navigation or a new window: the interface never leaves its own pages
            string u = N.Str(N.webkit_uri_request_get_uri(N.webkit_navigation_action_get_request(N.webkit_navigation_policy_decision_get_navigation_action(decision)))) ?? "";
            if (u.StartsWith(Origin, StringComparison.Ordinal)) return false; N.webkit_policy_decision_ignore(decision); Program.Open(u); return true;
        }
        void Post(string json) { if (uiReady) N.Eval(view, "exrayIn(" + json + ")"); }
        public void Eval(string js) { N.Eval(view, js); }
        public void UiOpen() { uiReady = true; }
        public void UiReady()
        {
            if (started) return; started = true; if (startLink != "") Command(startLink); else if (store.Set.autoConnect && store.Find(store.Set.selected) != null) bridge.Guard(engine.Connect(store.Set.selected)); bridge.StartTimers();
        }
        public void Command(string t)
        {
            if (t == "quit") { Quit(); return; }
            Show(); if (t.IndexOf("://", StringComparison.Ordinal) > 0) bridge.Link(t);
        }

        // ---------- window ----------
        public bool Visible { get { return shown && N.gtk_widget_get_visible(win); } }
        void Show()
        {
            bool was = Visible; shown = true; N.gtk_widget_show_all(win); N.gtk_window_deiconify(win); N.gtk_window_present_with_time(win, N.gtk_get_current_event_time()); N.gtk_widget_grab_focus(view);
            if (!was && uiReady) bridge.Resync();
        }
        void Hide() { Remember(); N.gtk_widget_hide(win); shown = false; }
        bool OnState(IntPtr w, IntPtr ev, IntPtr d)
        {
            int st = Marshal.ReadInt32(ev, IntPtr.Size == 8 ? 24 : 16); // GdkEventWindowState.new_window_state
            bool m = (st & 4) != 0; if (m != maxed) { maxed = m; if (shown) { store.Set.winMax = m; store.SettingsChanged(); } SendWindow(); }
            return false;
        }
        void SendWindow() { if (uiReady) Post(Json.Write(new JObj { { "ev", "window" }, { "d", WindowState2() } })); }
        void Remember()
        {
            if (!shown || maxed || !N.gtk_widget_get_visible(win)) return; int w, h, x, y; N.gtk_window_get_size(win, out w, out h); Settings s = store.Set;
            if (w == s.winW && h == s.winH && !X11) return; s.winW = w; s.winH = h; if (X11) { N.gtk_window_get_position(win, out x, out y); s.winX = x; s.winY = y; } store.SettingsChanged();
        }
        public JObj WindowState2() { return new JObj { { "max", N.gtk_window_is_maximized(win) }, { "active", N.gtk_window_is_active(win) } }; }
        public void Win(string op)
        {
            if (op == "min") N.gtk_window_iconify(win);
            else if (op == "max") { if (N.gtk_window_is_maximized(win)) N.gtk_window_unmaximize(win); else N.gtk_window_maximize(win); }
            else if (op == "close") Close(); else if (op == "quit") Quit();
            else if (op == "drag" || op == "top")
            {
                int x, y; N.gdk_device_get_position(N.gdk_seat_get_pointer(N.gdk_display_get_default_seat(N.gdk_display_get_default())), IntPtr.Zero, out x, out y); uint t = N.gtk_get_current_event_time();
                if (op == "drag") N.gtk_window_begin_move_drag(win, 1, x, y, t); else if (!N.gtk_window_is_maximized(win)) N.gtk_window_begin_resize_drag(win, 1, 1, x, y, t);
            }
        }
        void Close()
        {
            if (!quitting && store.Set.closeToTray)
            {
                Hide();
                if (!told && !File.Exists(Path.Combine(data, "tray-hint"))) { told = true; try { File.WriteAllText(Path.Combine(data, "tray-hint"), ""); } catch (IOException) { } Notify("EXray", indicator != IntPtr.Zero ? bridge.T("EXray keeps running in the tray. Use its menu to quit.", "EXray در سینی سیستم روشن می‌ماند. برای خروج از منوی آن استفاده کنید.") : bridge.T("EXray keeps running. Open it again from the app menu to quit.", "EXray روشن می‌ماند. برای خروج، دوباره آن را از منوی برنامه‌ها باز کنید.")); }
                return;
            }
            Quit();
        }
        public void ThemeChanged() { Theme(); N.webkit_web_view_set_background_color(view, N.Rgba(Back())); }
        public string Platform { get { return "linux"; } }
        public string Language
        {
            get { foreach (string k in new[] { "LC_ALL", "LC_MESSAGES", "LANGUAGE", "LANG" }) { string v = Environment.GetEnvironmentVariable(k); if (!string.IsNullOrEmpty(v)) return v.Length >= 2 ? v.Substring(0, 2).ToLowerInvariant() : v; } return "en"; }
        }

        public void Quit()
        {
            if (quitting) return; quitting = true; Cleanup(); N.gtk_main_quit();
        }
        public void Cleanup()
        {
            if (cleaned) return; cleaned = true; Remember(); try { engine.Shutdown(); } catch (Exception e) { Program.Report(data, e); } store.Flush();
            if (indicator != IntPtr.Zero) N.app_indicator_set_status(indicator, 0);
        }

        // ---------- tray ----------
        void TrayStart()
        {
            if (Environment.GetEnvironmentVariable("EXRAY_NO_TRAY") == "1" || !N.Has(N.LibIndicator)) return;
            try { indicator = N.Indicator("exray", "tray-off", Path.Combine(Program.AppDir, "img")); N.IndicatorTitle(indicator, "EXray"); N.app_indicator_set_status(indicator, 1); Tray(); }
            catch (Exception e) when (e is EntryPointNotFoundException || e is DllNotFoundException) { indicator = IntPtr.Zero; }
        }
        void Tray()
        {
            if (indicator == IntPtr.Zero) return; string st = engine.Now.state; N.IndicatorIcon(indicator, st == "on" ? "tray-on" : st == "off" ? "tray-off" : "tray-busy", "EXray");
            var list = store.Servers.Where(x => x.fav).Concat(store.Servers.Where(x => !x.fav && x.ping > 0).OrderBy(x => x.ping)).Take(12).ToList(); Server sel = store.Find(store.Set.selected);
            string key = string.Join("|", st, engine.Now.server, store.Set.mode, bridge.Persian, sel == null ? "" : sel.id + sel.name, string.Join(",", list.Select(x => x.id + x.name + x.ping)));
            if (key == menuKey) return; menuKey = key; menuActions.Clear();
            IntPtr m = N.gtk_menu_new();
            if (st == "off") Item(m, bridge.T("Connect", "اتصال") + (sel != null ? "   " + Short(sel.name) : ""), () => bridge.Guard(engine.Connect(store.Set.selected)), false, sel != null);
            else Item(m, bridge.T("Disconnect", "قطع اتصال"), () => bridge.Guard(engine.Disconnect()));
            if (list.Count > 0)
            {
                IntPtr sub = N.gtk_menu_new(), si = N.MenuItem(bridge.T("Servers", "سرورها"), false);
                foreach (Server s in list) { string id = s.id; Item(sub, Short(s.name) + (s.ping > 0 ? "   " + s.ping + " ms" : ""), () => bridge.Guard(engine.Connect(id)), engine.On && engine.Now.server == id); }
                N.gtk_menu_item_set_submenu(si, sub); N.gtk_menu_shell_append(m, si);
            }
            N.gtk_menu_shell_append(m, N.gtk_separator_menu_item_new());
            Item(m, bridge.T("System proxy", "پراکسی سیستم"), () => bridge.SetMode("system"), store.Set.mode == "system", true, true); Item(m, bridge.T("Full tunnel (TUN)", "تونل کامل (TUN)"), () => bridge.SetMode("tun"), store.Set.mode == "tun", true, true); Item(m, bridge.T("Local port only", "فقط پورت محلی"), () => bridge.SetMode("manual"), store.Set.mode == "manual", true, true);
            N.gtk_menu_shell_append(m, N.gtk_separator_menu_item_new());
            Item(m, bridge.T("Open EXray", "باز کردن EXray"), Show); Item(m, bridge.T("Quit", "خروج"), Quit);
            N.gtk_widget_show_all(m); N.app_indicator_set_menu(indicator, m); // the indicator owns its menu and lets go of the old one
        }
        N.Cb0 click;
        void Item(IntPtr menu, string text, Action a, bool check = false, bool enabled = true, bool radio = false)
        {
            IntPtr i = N.MenuItem(text, radio || check); if (radio || check) { N.gtk_check_menu_item_set_draw_as_radio(i, true); N.gtk_check_menu_item_set_active(i, check); }
            N.gtk_widget_set_sensitive(i, enabled); menuActions[i] = a;
            if (click == null) click = (self, d) => { Action f; if (!menuActions.TryGetValue(self, out f)) return; ui.Post(_ => { f(); menuKey = ""; Tray(); }, null); };
            N.On(i, "activate", click);
            N.gtk_menu_shell_append(menu, i);
        }
        static string Short(string s) { return s.Length > 34 ? s.Substring(0, 33) + "…" : s; }
        public void Notify(string title, string text, Action click = null)
        {
            if (!store.Set.notify) return; string icon = Path.Combine(Program.AppDir, "img", "exray-128.png");
            if (Program.Which("notify-send") != null) Program.Start("notify-send", "-a", "EXray", "-i", icon, title, string.IsNullOrEmpty(text) ? " " : text);
            else Program.Start("gdbus", "call", "--session", "--dest", "org.freedesktop.Notifications", "--object-path", "/org/freedesktop/Notifications", "--method", "org.freedesktop.Notifications.Notify", "EXray", "0", icon, title, text ?? "", "[]", "{}", "5000");
        }

        // ---------- services ----------
        public void Open(string url) { Program.Open(url); }
        public void OpenFolder(string path) { if (Directory.Exists(path)) Program.Start("xdg-open", path); }
        public string LanAddress() { return Net.LanAddress(); }
        public void Autostart(bool on) { Program.Autostart(on); }
        public string Clip() { return N.Take(N.gtk_clipboard_wait_for_text(N.Clipboard())) ?? ""; }
        public void SetClip(string t) { if (t == "") return; IntPtr c = N.Clipboard(); N.SetClipText(c, t); N.gtk_clipboard_store(c); }
        public Task<List<PickedFile>> Pick(string title, bool many)
        {
            IntPtr d = N.Chooser(title, win, false, bridge.T("Open", "باز کردن"), bridge.T("Cancel", "انصراف")); N.gtk_native_dialog_set_modal(d, true); N.gtk_file_chooser_set_select_multiple(d, many);
            if (many) N.Filter(d, bridge.T("Servers", "سرورها"), "*.txt", "*.json", "*.yaml", "*.yml", "*.conf"); else N.Filter(d, bridge.T("EXray backup", "پشتیبان EXray"), "*.json"); N.Filter(d, bridge.T("All files", "همه‌ی فایل‌ها"), "*");
            List<PickedFile> r = null;
            try { if (N.gtk_native_dialog_run(d) == -3) r = N.SList(N.gtk_file_chooser_get_filenames(d)).Where(File.Exists).Select(f => new PickedFile { Name = Path.GetFileNameWithoutExtension(f), Text = new FileInfo(f).Length > 20000000 ? "" : File.ReadAllText(f) }).ToList(); }
            finally { N.g_object_unref(d); }
            return Task.FromResult(r);
        }
        public Task<bool> Save(string title, string name, string text)
        {
            IntPtr d = N.Chooser(title, win, true, bridge.T("Save", "ذخیره"), bridge.T("Cancel", "انصراف")); N.gtk_native_dialog_set_modal(d, true); N.gtk_file_chooser_set_do_overwrite_confirmation(d, true); N.CurrentName(d, name); N.Filter(d, bridge.T("EXray backup", "پشتیبان EXray"), "*.json");
            try { if (N.gtk_native_dialog_run(d) != -3) return Task.FromResult(false); string f = N.Take(N.gtk_file_chooser_get_filename(d)); if (f == null) return Task.FromResult(false); File.WriteAllText(f, text); return Task.FromResult(true); }
            finally { N.g_object_unref(d); }
        }

        /// <summary>X11: hides the window for a moment and reads the screen. Wayland does not let programs read the screen, so a picture of the code is opened instead.</summary>
        public async Task<string> Scan()
        {
            string found = null;
            if (X11)
            {
                bool was = Visible; if (was) { N.gtk_widget_hide(win); await Task.Delay(400); }
                try
                {
                    IntPtr root = N.gdk_get_default_root_window(); IntPtr pix = N.gdk_pixbuf_get_from_window(root, 0, 0, N.gdk_window_get_width(root), N.gdk_window_get_height(root));
                    if (pix != IntPtr.Zero) { int w, h; byte[] g = N.Grey(pix, out w, out h); N.g_object_unref(pix); found = await Task.Run(() => Qr.Decode(g, w, h)); }
                }
                finally { if (was) Show(); }
                if (found != null) return found;
            }
            IntPtr d = N.Chooser(X11 ? bridge.T("No QR code is on the screen. Choose a picture of it", "کد QR روی صفحه نیست؛ تصویرش را انتخاب کنید") : bridge.T("Choose a picture of the QR code", "تصویر کد QR را انتخاب کنید"), win, false, bridge.T("Open", "باز کردن"), bridge.T("Cancel", "انصراف"));
            N.gtk_native_dialog_set_modal(d, true); N.Filter(d, bridge.T("Pictures", "تصویرها"), "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif", "*.PNG", "*.JPG", "*.JPEG");
            string file = null; try { if (N.gtk_native_dialog_run(d) == -3) file = N.Take(N.gtk_file_chooser_get_filename(d)); } finally { N.g_object_unref(d); }
            if (file == null) return null;
            IntPtr p = N.PixbufFile(file); if (p == IntPtr.Zero) throw new FormatException(bridge.T("This picture could not be opened", "این تصویر باز نشد"));
            int pw, ph; byte[] gr = N.Grey(p, out pw, out ph); N.g_object_unref(p); found = await Task.Run(() => Qr.Decode(gr, pw, ph));
            if (found == null) throw new FormatException(bridge.T("No QR code was found in the picture", "کد QR در تصویر پیدا نشد")); return found;
        }

        // ---------- updates ----------
        public bool IsUpdate(string file) { return file.StartsWith("EXray-Linux-", StringComparison.Ordinal) && file.EndsWith("-" + Program.Arch + ".tar.gz", StringComparison.Ordinal); }
        /// <summary>The package's own installer replaces the program (with the system's password prompt), then the new version starts.</summary>
        public void Install(string file)
        {
            string dir = Path.Combine(paths.Data, "update", "unpacked"); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
            var x = Program.Run("tar", 120000, "-xzf", file, "-C", dir, "--strip-components=1"); string inst = Path.Combine(dir, "install.sh");
            if (x.code != 0 || !File.Exists(inst)) throw new IOException("The update could not be unpacked: " + x.output);
            bool system = Program.AppDir == "/opt/exray"; string pid = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string q(string s) => "'" + s.Replace("'", "'\\''") + "'";
            string script;
            if (system)
            {
                if (Program.Which("pkexec") == null) throw new IOException(bridge.T("Run the install command from the EXray page to update.", "برای به‌روزرسانی، دستور نصب را از صفحه‌ی EXray اجرا کنید."));
                script = "while kill -0 " + pid + " 2>/dev/null; do sleep 0.2; done; pkexec /bin/bash " + q(inst) + " --file " + q(file) + " --no-launch; exec /opt/exray/exray";
            }
            else script = "while kill -0 " + pid + " 2>/dev/null; do sleep 0.2; done; cp -a " + q(dir) + "/. " + q(Program.AppDir) + "/ && rm -rf " + q(dir) + "; exec " + q(Path.Combine(Program.AppDir, "exray"));
            if (!Program.Start("setsid", "-f", "/bin/sh", "-c", script) && !Program.Start("/bin/sh", "-c", script + " &")) throw new IOException("The installer could not be started");
            Quit();
        }
        public Task<object> More(string m, JObj a) { throw new FormatException("Unknown request " + m); }
    }

    /// <summary>For the automated tests: EXRAY_DEBUG_PORT runs JavaScript lines in the page and answers with the result.</summary>
    static class Debugger
    {
        static Desktop d; static readonly Dictionary<long, TaskCompletionSource<string>> waiting = new Dictionary<long, TaskCompletionSource<string>>(); static long seq;
        public static void Start(Desktop desk)
        {
            string p = Environment.GetEnvironmentVariable("EXRAY_DEBUG_PORT"); int port; if (string.IsNullOrEmpty(p) || !int.TryParse(p, out port)) return; d = desk; SynchronizationContext ui = SynchronizationContext.Current;
            var l = new TcpListener(IPAddress.Loopback, port); l.Start();
            new Thread(() =>
            {
                while (true)
                {
                    TcpClient c = l.AcceptTcpClient();
                    new Thread(() =>
                    {
                        try
                        {
                            using (c) using (NetworkStream s = c.GetStream()) using (var r = new StreamReader(s, new UTF8Encoding(false))) using (var w = new StreamWriter(s, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" })
                                for (string line; (line = r.ReadLine()) != null;)
                                {
                                    string js = (string)Json.Parse(line); long id = Interlocked.Increment(ref seq); var t = new TaskCompletionSource<string>(); lock (waiting) waiting[id] = t;
                                    ui.Post(_ => d.Eval("(async()=>{let r=null,e=null;try{r=await (" + js + ");if(r===undefined)r=null}catch(x){e=String(x&&x.stack||x)};window.webkit.messageHandlers.exray.postMessage(JSON.stringify({dbg:" + id + ",r,e}))})()"), null);
                                    w.WriteLine(t.Task.Wait(60000) ? t.Task.Result : "{\"e\":\"timeout\"}");
                                }
                        }
                        catch (IOException) { } catch (JsonException) { }
                    }) { IsBackground = true }.Start();
                }
            }) { IsBackground = true }.Start();
        }
        public static void Answer(string t) { JObj o = Json.ParseObj(t); TaskCompletionSource<string> w; lock (waiting) { if (!waiting.TryGetValue(o.Long("dbg"), out w)) return; waiting.Remove(o.Long("dbg")); } w.SetResult(t); }
    }
}
