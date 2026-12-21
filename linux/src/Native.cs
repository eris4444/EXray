using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace EXray.Gui
{
    /// <summary>GTK 3, WebKitGTK and the tray indicator, loaded at run time so one build serves WebKitGTK 4.0 and 4.1.</summary>
    static unsafe class N
    {
        const string Gtk = "gtk", Gdk = "gdk", GLib = "glib", GObj = "gobject", Web = "webkit", Jsc = "jsc", Ind = "indicator", Pix = "pixbuf";
        static readonly Dictionary<string, string[]> Names = new Dictionary<string, string[]>
        {
            [Gtk] = new[] { "libgtk-3.so.0" }, [Gdk] = new[] { "libgdk-3.so.0" }, [GLib] = new[] { "libglib-2.0.so.0" }, [GObj] = new[] { "libgobject-2.0.so.0" }, [Pix] = new[] { "libgdk_pixbuf-2.0.so.0" }, ["gio"] = new[] { "libgio-2.0.so.0" },
            [Web] = new[] { "libwebkit2gtk-4.1.so.0", "libwebkit2gtk-4.0.so.37" }, [Jsc] = new[] { "libjavascriptcoregtk-4.1.so.0", "libjavascriptcoregtk-4.0.so.18" },
            [Ind] = new[] { "libayatana-appindicator3.so.1", "libappindicator3.so.1" },
        };
        static readonly Dictionary<string, IntPtr> loaded = new Dictionary<string, IntPtr>();
        public static void Setup() { NativeLibrary.SetDllImportResolver(typeof(N).Assembly, (name, asm, path) => Load(name)); }
        public static IntPtr Load(string name)
        {
            lock (loaded)
            {
                IntPtr h; if (loaded.TryGetValue(name, out h)) return h; string[] l; if (!Names.TryGetValue(name, out l)) return IntPtr.Zero;
                foreach (string f in l) if (NativeLibrary.TryLoad(f, out h)) break; loaded[name] = h; return h;
            }
        }
        /// <summary>The name of the first library of the list that could not be loaded, or null.</summary>
        public static string Missing(params string[] libs) { foreach (string l in libs) if (Load(l) == IntPtr.Zero) return Names[l][0]; return null; }
        public static bool Has(string lib) { return Load(lib) != IntPtr.Zero; }
        public const string LibWeb = Web, LibIndicator = Ind;

        // ---------- strings ----------
        public static IntPtr S(string s) { if (s == null) return IntPtr.Zero; byte[] b = Encoding.UTF8.GetBytes(s + "\0"); IntPtr p = Marshal.AllocHGlobal(b.Length); Marshal.Copy(b, 0, p, b.Length); return p; }
        public static string Str(IntPtr p) { return p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p); }
        public static string Take(IntPtr p) { string s = Str(p); if (p != IntPtr.Zero) g_free(p); return s; }
        sealed class U : IDisposable { public IntPtr P; public void Dispose() { if (P != IntPtr.Zero) Marshal.FreeHGlobal(P); P = IntPtr.Zero; } }

        // ---------- signals: callbacks are kept alive for the whole run ----------
        static readonly List<object> keep = new List<object>();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void Cb0(IntPtr self, IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void Cb1(IntPtr self, IntPtr a, IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate bool CbB1(IntPtr self, IntPtr a, IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate bool CbB2(IntPtr self, IntPtr a, int b, IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr CbP1(IntPtr self, IntPtr a, IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate bool Source(IntPtr data);
        public static ulong On(IntPtr obj, string sig, Delegate d)
        {
            lock (keep) keep.Add(d); using (var s = new U { P = S(sig) }) return g_signal_connect_data(obj, s.P, Marshal.GetFunctionPointerForDelegate(d), IntPtr.Zero, IntPtr.Zero, 0);
        }

        // ---------- GLib ----------
        [DllImport(GLib)] public static extern void g_free(IntPtr p);
        [DllImport(GLib)] public static extern uint g_idle_add(IntPtr fn, IntPtr data);
        [DllImport(GLib)] public static extern uint g_timeout_add(uint ms, IntPtr fn, IntPtr data);
        [DllImport(GLib)] public static extern void g_error_free(IntPtr e);
        [DllImport(GObj)] static extern ulong g_signal_connect_data(IntPtr obj, IntPtr sig, IntPtr fn, IntPtr data, IntPtr destroy, int flags);
        [DllImport(GObj)] public static extern void g_object_set_data(IntPtr obj, IntPtr key, IntPtr v);
        [DllImport(GObj)] public static extern IntPtr g_object_ref(IntPtr o);
        [DllImport(GObj)] public static extern void g_object_unref(IntPtr o);
        [DllImport(GObj)] static extern void g_object_set(IntPtr o, IntPtr name, int v, IntPtr end);
        public static void SetBool(IntPtr o, string prop, bool v) { using (var s = new U { P = S(prop) }) g_object_set(o, s.P, v ? 1 : 0, IntPtr.Zero); }
        public static string ErrorText(IntPtr err) { if (err == IntPtr.Zero) return ""; string m = Str(Marshal.ReadIntPtr(err, 8)); g_error_free(err); return m; }

        // ---------- GTK ----------
        [DllImport(Gtk)] public static extern bool gtk_init_check(IntPtr argc, IntPtr argv);
        [DllImport(Gtk)] public static extern void gtk_main();
        [DllImport(Gtk)] public static extern void gtk_main_quit();
        [DllImport(Gtk)] public static extern IntPtr gtk_window_new(int type);
        [DllImport(Gtk)] static extern void gtk_window_set_title(IntPtr w, IntPtr t);
        public static void Title(IntPtr w, string t) { using (var s = new U { P = S(t) }) gtk_window_set_title(w, s.P); }
        [DllImport(Gtk)] public static extern void gtk_window_set_default_size(IntPtr w, int x, int y);
        [DllImport(Gtk)] public static extern void gtk_window_resize(IntPtr w, int x, int y);
        [DllImport(Gtk)] public static extern void gtk_window_move(IntPtr w, int x, int y);
        [DllImport(Gtk)] public static extern void gtk_window_get_size(IntPtr w, out int x, out int y);
        [DllImport(Gtk)] public static extern void gtk_window_get_position(IntPtr w, out int x, out int y);
        [DllImport(Gtk)] public static extern void gtk_widget_set_size_request(IntPtr w, int x, int y);
        [DllImport(Gtk)] public static extern void gtk_window_set_titlebar(IntPtr w, IntPtr bar);
        [DllImport(Gtk)] static extern void gtk_window_set_icon_name(IntPtr w, IntPtr n);
        public static void IconName(IntPtr w, string n) { using (var s = new U { P = S(n) }) gtk_window_set_icon_name(w, s.P); }
        [DllImport(Gtk)] static extern bool gtk_window_set_icon_from_file(IntPtr w, IntPtr f, IntPtr err);
        public static void IconFile(IntPtr w, string f) { using (var s = new U { P = S(f) }) gtk_window_set_icon_from_file(w, s.P, IntPtr.Zero); }
        [DllImport(Gtk)] static extern void gtk_window_set_wmclass(IntPtr w, IntPtr a, IntPtr b);
        [DllImport(Gtk)] public static extern void gtk_window_present(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_window_present_with_time(IntPtr w, uint t);
        [DllImport(Gtk)] public static extern void gtk_window_iconify(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_window_deiconify(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_window_maximize(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_window_unmaximize(IntPtr w);
        [DllImport(Gtk)] public static extern bool gtk_window_is_maximized(IntPtr w);
        [DllImport(Gtk)] public static extern bool gtk_window_is_active(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_window_begin_move_drag(IntPtr w, int button, int x, int y, uint time);
        [DllImport(Gtk)] public static extern void gtk_window_begin_resize_drag(IntPtr w, int edge, int button, int x, int y, uint time);
        [DllImport(Gtk)] public static extern uint gtk_get_current_event_time();
        [DllImport(Gtk)] public static extern void gtk_container_add(IntPtr c, IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_widget_show_all(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_widget_show(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_widget_hide(IntPtr w);
        [DllImport(Gtk)] public static extern bool gtk_widget_get_visible(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_widget_grab_focus(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_widget_destroy(IntPtr w);
        [DllImport(Gtk)] public static extern void gtk_widget_set_sensitive(IntPtr w, bool on);
        [DllImport(Gtk)] public static extern IntPtr gtk_widget_get_window(IntPtr w);
        [DllImport(Gtk)] public static extern int gtk_widget_get_scale_factor(IntPtr w);
        [DllImport(Gtk)] public static extern IntPtr gtk_event_box_new();
        [DllImport(Gtk)] public static extern IntPtr gtk_settings_get_default();
        public static void WmClass(IntPtr w, string name, string cls) { using (var a = new U { P = S(name) }) using (var b = new U { P = S(cls) }) gtk_window_set_wmclass(w, a.P, b.P); }
        [DllImport(GLib)] static extern void g_set_prgname(IntPtr n);
        [DllImport(Gdk)] static extern void gdk_set_program_class(IntPtr n);
        public static void ProgramName(string n) { g_set_prgname(S(n)); gdk_set_program_class(S(n)); }
        [DllImport(GLib)] static extern void g_set_application_name(IntPtr n);
        public static void AppName(string n) { g_set_application_name(S(n)); }

        // style
        [DllImport(Gtk)] static extern IntPtr gtk_css_provider_new();
        [DllImport(Gtk)] static extern bool gtk_css_provider_load_from_data(IntPtr p, IntPtr data, IntPtr len, IntPtr err);
        [DllImport(Gtk)] static extern void gtk_style_context_add_provider_for_screen(IntPtr screen, IntPtr p, uint priority);
        [DllImport(Gtk)] static extern void gtk_style_context_remove_provider_for_screen(IntPtr screen, IntPtr p);
        [DllImport(Gdk)] static extern IntPtr gdk_screen_get_default();
        [DllImport(Gdk)] public static extern bool gdk_screen_is_composited(IntPtr s);
        public static bool Composited { get { IntPtr s = gdk_screen_get_default(); return s != IntPtr.Zero && gdk_screen_is_composited(s); } }
        static IntPtr css;
        /// <summary>Replaces the style sheet EXray adds to GTK's own.</summary>
        public static void Css(string text)
        {
            IntPtr s = gdk_screen_get_default(); if (s == IntPtr.Zero) return; if (css != IntPtr.Zero) gtk_style_context_remove_provider_for_screen(s, css);
            css = gtk_css_provider_new(); using (var t = new U { P = S(text) }) gtk_css_provider_load_from_data(css, t.P, (IntPtr)(-1), IntPtr.Zero); gtk_style_context_add_provider_for_screen(s, css, 800);
        }

        [DllImport(Gtk)] static extern IntPtr gtk_widget_get_style_context(IntPtr w);
        [DllImport(Gtk)] static extern void gtk_style_context_add_class(IntPtr c, IntPtr n);
        public static void AddClass(IntPtr w, string c) { using (var t = new U { P = S(c) }) gtk_style_context_add_class(gtk_widget_get_style_context(w), t.P); }

        // menu
        [DllImport(Gtk)] public static extern IntPtr gtk_menu_new();
        [DllImport(Gtk)] static extern IntPtr gtk_menu_item_new_with_label(IntPtr l);
        [DllImport(Gtk)] static extern IntPtr gtk_check_menu_item_new_with_label(IntPtr l);
        [DllImport(Gtk)] public static extern void gtk_check_menu_item_set_active(IntPtr i, bool on);
        [DllImport(Gtk)] public static extern void gtk_check_menu_item_set_draw_as_radio(IntPtr i, bool on);
        [DllImport(Gtk)] public static extern IntPtr gtk_separator_menu_item_new();
        [DllImport(Gtk)] public static extern void gtk_menu_shell_append(IntPtr m, IntPtr i);
        [DllImport(Gtk)] public static extern void gtk_menu_item_set_submenu(IntPtr i, IntPtr m);
        [DllImport(Gtk)] public static extern void gtk_container_foreach(IntPtr c, IntPtr fn, IntPtr data);
        public static IntPtr MenuItem(string label, bool check) { using (var s = new U { P = S(label) }) return check ? gtk_check_menu_item_new_with_label(s.P) : gtk_menu_item_new_with_label(s.P); }

        // clipboard
        [DllImport(Gdk)] static extern IntPtr gdk_atom_intern(IntPtr name, bool only);
        [DllImport(Gtk)] static extern IntPtr gtk_clipboard_get(IntPtr atom);
        [DllImport(Gtk)] public static extern IntPtr gtk_clipboard_wait_for_text(IntPtr c);
        [DllImport(Gtk)] static extern void gtk_clipboard_set_text(IntPtr c, IntPtr t, int len);
        [DllImport(Gtk)] public static extern void gtk_clipboard_store(IntPtr c);
        public static IntPtr Clipboard() { using (var s = new U { P = S("CLIPBOARD") }) return gtk_clipboard_get(gdk_atom_intern(s.P, false)); }
        public static void SetClipText(IntPtr c, string t) { using (var s = new U { P = S(t) }) gtk_clipboard_set_text(c, s.P, -1); }

        // file chooser
        [DllImport(Gtk)] static extern IntPtr gtk_file_chooser_native_new(IntPtr title, IntPtr parent, int action, IntPtr accept, IntPtr cancel);
        [DllImport(Gtk)] public static extern int gtk_native_dialog_run(IntPtr d);
        [DllImport(Gtk)] public static extern void gtk_native_dialog_set_modal(IntPtr d, bool m);
        [DllImport(Gtk)] public static extern void gtk_file_chooser_set_select_multiple(IntPtr d, bool m);
        [DllImport(Gtk)] public static extern void gtk_file_chooser_set_do_overwrite_confirmation(IntPtr d, bool m);
        [DllImport(Gtk)] static extern void gtk_file_chooser_set_current_name(IntPtr d, IntPtr n);
        [DllImport(Gtk)] public static extern IntPtr gtk_file_chooser_get_filenames(IntPtr d);
        [DllImport(Gtk)] public static extern IntPtr gtk_file_chooser_get_filename(IntPtr d);
        [DllImport(Gtk)] static extern IntPtr gtk_file_filter_new();
        [DllImport(Gtk)] static extern void gtk_file_filter_set_name(IntPtr f, IntPtr n);
        [DllImport(Gtk)] static extern void gtk_file_filter_add_pattern(IntPtr f, IntPtr p);
        [DllImport(Gtk)] static extern void gtk_file_chooser_add_filter(IntPtr d, IntPtr f);
        [DllImport(GLib)] public static extern void g_slist_free(IntPtr l);
        public static IntPtr Chooser(string title, IntPtr parent, bool save, string accept, string cancel)
        {
            using (var t = new U { P = S(title) }) using (var a = new U { P = S(accept) }) using (var c = new U { P = S(cancel) }) return gtk_file_chooser_native_new(t.P, parent, save ? 1 : 0, a.P, c.P);
        }
        public static void CurrentName(IntPtr d, string n) { using (var s = new U { P = S(n) }) gtk_file_chooser_set_current_name(d, s.P); }
        public static void Filter(IntPtr d, string name, params string[] patterns)
        {
            IntPtr f = gtk_file_filter_new(); using (var s = new U { P = S(name) }) gtk_file_filter_set_name(f, s.P);
            foreach (string p in patterns) using (var s = new U { P = S(p) }) gtk_file_filter_add_pattern(f, s.P); gtk_file_chooser_add_filter(d, f);
        }
        public static List<string> SList(IntPtr l)
        {
            var r = new List<string>(); for (IntPtr i = l; i != IntPtr.Zero; i = Marshal.ReadIntPtr(i, IntPtr.Size)) r.Add(Take(Marshal.ReadIntPtr(i))); if (l != IntPtr.Zero) g_slist_free(l); return r;
        }

        // ---------- GDK: screen and pointer ----------
        [DllImport(Gdk)] public static extern IntPtr gdk_display_get_default();
        [DllImport(Gdk)] public static extern IntPtr gdk_display_get_default_seat(IntPtr d);
        [DllImport(Gdk)] public static extern IntPtr gdk_seat_get_pointer(IntPtr s);
        [DllImport(Gdk)] public static extern void gdk_device_get_position(IntPtr dev, IntPtr screen, out int x, out int y);
        [DllImport(Gdk)] public static extern IntPtr gdk_get_default_root_window();
        [DllImport(Gdk)] public static extern int gdk_window_get_width(IntPtr w);
        [DllImport(Gdk)] public static extern int gdk_window_get_height(IntPtr w);
        [DllImport(Gdk)] public static extern IntPtr gdk_pixbuf_get_from_window(IntPtr w, int x, int y, int width, int height);
        [DllImport(Gdk)] static extern IntPtr gdk_display_get_name(IntPtr d);
        public static string DisplayKind() { IntPtr d = gdk_display_get_default(); if (d == IntPtr.Zero) return ""; IntPtr t = Marshal.ReadIntPtr(d); IntPtr cls = Marshal.ReadIntPtr(t); return Str(g_type_name(cls)) ?? ""; }
        [DllImport(GObj)] static extern IntPtr g_type_name(IntPtr type);
        [DllImport(Gdk)] public static extern bool gdk_rgba_parse(byte[] rgba, IntPtr spec);
        public static byte[] Rgba(string spec) { var b = new byte[32]; using (var s = new U { P = S(spec) }) gdk_rgba_parse(b, s.P); return b; }

        // pixbuf
        [DllImport(Pix)] static extern IntPtr gdk_pixbuf_new_from_file(IntPtr f, out IntPtr err);
        [DllImport(Pix)] public static extern int gdk_pixbuf_get_width(IntPtr p);
        [DllImport(Pix)] public static extern int gdk_pixbuf_get_height(IntPtr p);
        [DllImport(Pix)] public static extern int gdk_pixbuf_get_rowstride(IntPtr p);
        [DllImport(Pix)] public static extern int gdk_pixbuf_get_n_channels(IntPtr p);
        [DllImport(Pix)] public static extern IntPtr gdk_pixbuf_get_pixels(IntPtr p);
        public static IntPtr PixbufFile(string f) { IntPtr e; using (var s = new U { P = S(f) }) { IntPtr p = gdk_pixbuf_new_from_file(s.P, out e); if (e != IntPtr.Zero) g_error_free(e); return p; } }
        /// <summary>Grey levels of a picture, for the QR reader.</summary>
        public static byte[] Grey(IntPtr pix, out int w, out int h)
        {
            w = gdk_pixbuf_get_width(pix); h = gdk_pixbuf_get_height(pix); int st = gdk_pixbuf_get_rowstride(pix), ch = gdk_pixbuf_get_n_channels(pix); byte* px = (byte*)gdk_pixbuf_get_pixels(pix); var g = new byte[w * h];
            for (int y = 0; y < h; y++) { byte* r = px + (long)y * st; for (int x = 0; x < w; x++) { byte* p = r + x * ch; g[y * w + x] = (byte)((p[0] * 77 + p[1] * 150 + p[2] * 29) >> 8); } }
            return g;
        }

        // ---------- WebKitGTK ----------
        [DllImport(Web)] public static extern uint webkit_get_major_version();
        [DllImport(Web)] public static extern uint webkit_get_minor_version();
        [DllImport(Web)] public static extern IntPtr webkit_user_content_manager_new();
        [DllImport(Web)] static extern bool webkit_user_content_manager_register_script_message_handler(IntPtr m, IntPtr name);
        public static void Handler(IntPtr m, string name) { using (var s = new U { P = S(name) }) webkit_user_content_manager_register_script_message_handler(m, s.P); }
        [DllImport(Web)] public static extern IntPtr webkit_web_view_new_with_user_content_manager(IntPtr m);
        [DllImport(Web)] public static extern IntPtr webkit_web_view_get_settings(IntPtr v);
        [DllImport(Web)] public static extern IntPtr webkit_web_view_get_context(IntPtr v);
        [DllImport(Web)] static extern void webkit_web_view_load_uri(IntPtr v, IntPtr uri);
        public static void LoadUri(IntPtr v, string u) { using (var s = new U { P = S(u) }) webkit_web_view_load_uri(v, s.P); }
        [DllImport(Web)] public static extern void webkit_web_view_reload(IntPtr v);
        [DllImport(Web)] static extern void webkit_web_view_evaluate_javascript(IntPtr v, IntPtr script, IntPtr len, IntPtr world, IntPtr uri, IntPtr cancel, IntPtr cb, IntPtr data);
        public static void Eval(IntPtr v, string js) { using (var s = new U { P = S(js) }) webkit_web_view_evaluate_javascript(v, s.P, (IntPtr)(-1), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); }
        [DllImport(Web)] public static extern void webkit_web_view_set_background_color(IntPtr v, byte[] rgba);
        [DllImport(Web)] public static extern void webkit_settings_set_enable_developer_extras(IntPtr s, bool on);
        [DllImport(Web)] public static extern void webkit_settings_set_allow_file_access_from_file_urls(IntPtr s, bool on);
        [DllImport(Web)] public static extern void webkit_settings_set_enable_back_forward_navigation_gestures(IntPtr s, bool on);
        [DllImport(Web)] public static extern void webkit_settings_set_hardware_acceleration_policy(IntPtr s, int p);
        [DllImport(Web)] public static extern void webkit_settings_set_enable_smooth_scrolling(IntPtr s, bool on);
        [DllImport(Web)] public static extern void webkit_settings_set_javascript_can_access_clipboard(IntPtr s, bool on);
        [DllImport(Web)] static extern void webkit_settings_set_user_agent(IntPtr s, IntPtr ua);
        [DllImport(Web)] public static extern IntPtr webkit_javascript_result_get_js_value(IntPtr r);
        [DllImport(Jsc)] public static extern IntPtr jsc_value_to_string(IntPtr v);
        [DllImport(Web)] public static extern IntPtr webkit_navigation_policy_decision_get_navigation_action(IntPtr d);
        [DllImport(Web)] public static extern IntPtr webkit_navigation_action_get_request(IntPtr a);
        [DllImport(Web)] public static extern IntPtr webkit_uri_request_get_uri(IntPtr r);
        [DllImport(Web)] public static extern void webkit_policy_decision_ignore(IntPtr d);
        [DllImport(Web)] public static extern IntPtr webkit_web_context_get_security_manager(IntPtr c);
        [DllImport(Web)] static extern void webkit_web_context_register_uri_scheme(IntPtr c, IntPtr scheme, IntPtr cb, IntPtr data, IntPtr destroy);
        [DllImport(Web)] static extern void webkit_security_manager_register_uri_scheme_as_secure(IntPtr m, IntPtr scheme);
        [DllImport(Web)] static extern void webkit_security_manager_register_uri_scheme_as_cors_enabled(IntPtr m, IntPtr scheme);
        [DllImport(Web)] public static extern IntPtr webkit_uri_scheme_request_get_path(IntPtr r);
        [DllImport(Web)] static extern void webkit_uri_scheme_request_finish(IntPtr r, IntPtr stream, long len, IntPtr mime);
        [DllImport(Web)] public static extern void webkit_uri_scheme_request_finish_error(IntPtr r, IntPtr err);
        [DllImport(GLib)] static extern IntPtr g_error_new_literal(uint domain, int code, IntPtr msg);
        [DllImport(GLib)] static extern uint g_quark_from_string(IntPtr s);
        [DllImport("gio")] static extern IntPtr g_memory_input_stream_new_from_data(IntPtr data, IntPtr len, IntPtr destroy);
        [DllImport(Web)] public static extern void webkit_web_context_set_cache_model(IntPtr c, int m);
        [DllImport(Web)] public static extern IntPtr webkit_web_context_get_default();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void SchemeCb(IntPtr request, IntPtr data);
        public static void Scheme(IntPtr ctx, string scheme, SchemeCb cb)
        {
            lock (keep) keep.Add(cb); using (var s = new U { P = S(scheme) })
            {
                webkit_web_context_register_uri_scheme(ctx, s.P, Marshal.GetFunctionPointerForDelegate(cb), IntPtr.Zero, IntPtr.Zero); IntPtr sm = webkit_web_context_get_security_manager(ctx);
                webkit_security_manager_register_uri_scheme_as_secure(sm, s.P); webkit_security_manager_register_uri_scheme_as_cors_enabled(sm, s.P);
            }
        }
        static IntPtr freeFn = (IntPtr)0;
        public static void Answer(IntPtr req, byte[] body, string mime)
        {
            if (freeFn == IntPtr.Zero) freeFn = NativeLibrary.GetExport(Load(GLib), "g_free"); // the stream frees the copy when WebKit is done with it
            IntPtr gmem = g_malloc((UIntPtr)Math.Max(1, body.Length)); Marshal.Copy(body, 0, gmem, body.Length);
            IntPtr st = g_memory_input_stream_new_from_data(gmem, (IntPtr)body.Length, freeFn); using (var m = new U { P = S(mime) }) webkit_uri_scheme_request_finish(req, st, body.Length, m.P); g_object_unref(st);
        }
        [DllImport(GLib)] static extern IntPtr g_malloc(UIntPtr n);
        public static void Refuse(IntPtr req, string why)
        {
            using (var d = new U { P = S("exray-error") }) using (var m = new U { P = S(why) }) { IntPtr e = g_error_new_literal(g_quark_from_string(d.P), 1, m.P); webkit_uri_scheme_request_finish_error(req, e); g_error_free(e); }
        }
        public static void UserAgent(IntPtr settings, string ua) { using (var s = new U { P = S(ua) }) webkit_settings_set_user_agent(settings, s.P); }

        // ---------- tray indicator ----------
        [DllImport(Ind)] static extern IntPtr app_indicator_new(IntPtr id, IntPtr icon, int category);
        [DllImport(Ind)] public static extern void app_indicator_set_status(IntPtr i, int status);
        [DllImport(Ind)] public static extern void app_indicator_set_menu(IntPtr i, IntPtr menu);
        [DllImport(Ind)] static extern void app_indicator_set_icon_full(IntPtr i, IntPtr icon, IntPtr desc);
        [DllImport(Ind)] static extern void app_indicator_set_title(IntPtr i, IntPtr t);
        [DllImport(Ind)] static extern void app_indicator_set_icon_theme_path(IntPtr i, IntPtr p);
        public static IntPtr Indicator(string id, string icon, string themePath)
        {
            using (var a = new U { P = S(id) }) using (var b = new U { P = S(icon) }) using (var c = new U { P = S(themePath) }) { IntPtr i = app_indicator_new(a.P, b.P, 0); app_indicator_set_icon_theme_path(i, c.P); return i; }
        }
        public static void IndicatorIcon(IntPtr i, string icon, string desc) { using (var a = new U { P = S(icon) }) using (var b = new U { P = S(desc) }) app_indicator_set_icon_full(i, a.P, b.P); }
        public static void IndicatorTitle(IntPtr i, string t) { using (var a = new U { P = S(t) }) app_indicator_set_title(i, a.P); }
    }

    /// <summary>Runs posted work on the GTK main loop, so async code continues on the UI thread as it does on Windows and Android.</summary>
    sealed class GLibContext : SynchronizationContext
    {
        readonly ConcurrentQueue<(SendOrPostCallback, object)> queue = new ConcurrentQueue<(SendOrPostCallback, object)>(); readonly N.Source drain; readonly IntPtr fn; int scheduled;
        public static int MainThread;
        public GLibContext() { drain = Drain; fn = Marshal.GetFunctionPointerForDelegate(drain); }
        public override void Post(SendOrPostCallback d, object state) { queue.Enqueue((d, state)); if (Interlocked.Exchange(ref scheduled, 1) == 0) N.g_idle_add(fn, IntPtr.Zero); }
        public override void Send(SendOrPostCallback d, object state)
        {
            if (Environment.CurrentManagedThreadId == MainThread) { d(state); return; }
            using (var done = new ManualResetEventSlim()) { Exception err = null; Post(_ => { try { d(state); } catch (Exception e) { err = e; } finally { done.Set(); } }, null); done.Wait(); if (err != null) throw err; }
        }
        public override SynchronizationContext CreateCopy() { return this; }
        bool Drain(IntPtr data)
        {
            Volatile.Write(ref scheduled, 0); int n = 0;
            while (n++ < 200 && queue.TryDequeue(out var w)) { try { w.Item1(w.Item2); } catch (Exception e) { EXray.App.Program.Crash(e); } }
            if (!queue.IsEmpty && Interlocked.Exchange(ref scheduled, 1) == 0) N.g_idle_add(fn, IntPtr.Zero);
            return false;
        }
    }
}

namespace EXray.App
{
    /// <summary>The counterpart of the Windows timer: ticks on the UI thread, never twice at once.</summary>
    public sealed class UiTimer
    {
        bool on; int gen; public int Interval = 1000; public event EventHandler Tick;
        readonly SynchronizationContext ui = SynchronizationContext.Current;
        public void Start() { if (on) return; on = true; Next(++gen); }
        public void Stop() { on = false; gen++; }
        async void Next(int g)
        {
            while (on && g == gen) { await System.Threading.Tasks.Task.Delay(Interval); if (!on || g != gen) return; if (Tick != null) Tick(this, EventArgs.Empty); }
        }
    }
}
