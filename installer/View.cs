using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IOPath = System.IO.Path;
using Path = System.Windows.Shapes.Path;

namespace EXray.Setup
{
    /// <summary>The setup window. On the left, the amber beam crosses the blue one as the work goes on; it arrives when the work is done.</summary>
    public sealed class View
    {
        static readonly Color Film = Rgb(0x0D1821), Sheet = Rgb(0x13222D), Raise = Rgb(0x1A2D3A), Press = Rgb(0x243A49), Edge = Rgb(0x35505F), Bone = Rgb(0xE3ECEF), Dim = Rgb(0x93A9B5), Amber = Rgb(0xFFB24D), Cold = Rgb(0x7FB4D0), Bad = Rgb(0xFF8D78);
        static Color Rgb(int v) { return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); }
        static SolidColorBrush B(Color c, double a = 1) { var b = new SolidColorBrush(c) { Opacity = a }; b.Freeze(); return b; }

        readonly Options o; readonly Application app; readonly Window win; readonly StackPanel body = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; readonly Canvas art = new Canvas { Width = 300, Height = 460, ClipToBounds = true }; Line beam, glow; Ellipse hot; bool fa, busy, picked; int result = 2; string dir; CheckBox desk, launch, data; TextBox path; TextBlock status;
        string T(string en, string f) { return fa ? f : en; }

        public View(Options o)
        {
            this.o = o; fa = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" || CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "fa"; dir = o.Uninstall ? o.From : o.Dir != "" ? o.Dir : Work.DefaultDir();
            app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            win = new Window { Title = o.Uninstall ? "EXray" : "EXray Setup", Width = 800, Height = 500, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.CanMinimize, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = new FontFamily("Bahnschrift, Segoe UI"), FontSize = 14, Foreground = B(Bone), UseLayoutRounding = true };
            using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("exray.ico")) if (s != null) win.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            TextOptions.SetTextFormattingMode(win, TextFormattingMode.Ideal);
            var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) }); grid.ColumnDefinitions.Add(new ColumnDefinition()); Draw(); grid.Children.Add(art);
            var right = new Grid { Margin = new Thickness(44, 50, 44, 34) }; right.Children.Add(body); Grid.SetColumn(right, 1); grid.Children.Add(right);
            var x = Bare("M1,1 L11,11 M11,1 L1,11", "Close"); x.Click += (s, e) => win.Close(); x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top; x.Margin = new Thickness(0, 10, 10, 0); Grid.SetColumn(x, 1); grid.Children.Add(x);
            var lang = new Button { Content = fa ? "English" : "فارسی", Template = Flat(8), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = B(Dim), Padding = new Thickness(10, 5, 10, 5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(34, 12, 0, 0), Cursor = Cursors.Hand, FontSize = 13 }; lang.Click += (s, e) => { if (busy) return; fa = !fa; picked = true; lang.Content = fa ? "English" : "فارسی"; Keep(); First(); }; Grid.SetColumn(lang, 1); if (!o.Go) grid.Children.Add(lang);
            win.Content = new Border { Margin = new Thickness(20), CornerRadius = new CornerRadius(16), Background = B(Sheet), BorderBrush = B(Edge), BorderThickness = new Thickness(1), Child = grid, Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 5, Opacity = .5 } };
            win.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) win.DragMove(); }; win.KeyDown += (s, e) => { if (e.Key == Key.Escape && !busy) win.Close(); };
            win.Closing += (s, e) => { if (busy) e.Cancel = true; };
        }
        public int Start() { First(); if (o.Go) win.Loaded += async (s, e) => await Begin(); app.Run(win); return result; }

        // ---------- picture ----------
        void Draw()
        {
            var back = new Border { Width = 300, Height = 460, CornerRadius = new CornerRadius(15, 0, 0, 15), Background = B(Film) }; art.Children.Add(back); const double cx = 150, cy = 222, r = 104;
            var plate = new Ellipse { Width = r * 2, Height = r * 2, Stroke = B(Rgb(0x96BED0), .5), StrokeThickness = 1, Fill = new RadialGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0x50, 0x1A, 0x30, 0x3F), 0), new GradientStop(Color.FromArgb(0x50, 0x1A, 0x30, 0x3F), .72), new GradientStop(Color.FromArgb(0x78, 0x54, 0x7F, 0x96), 1) }) }; Canvas.SetLeft(plate, cx - r); Canvas.SetTop(plate, cy - r); art.Children.Add(plate);
            for (int i = 1; i < 4; i++) { var m = new Ellipse { Width = r * 2 * Math.Cos(i * .42), Height = r * 2, Stroke = B(Rgb(0xB9D0DB), .16), StrokeThickness = 1 }; Canvas.SetLeft(m, cx - m.Width / 2); Canvas.SetTop(m, cy - r); art.Children.Add(m); double y = r * Math.Sin(i * .42), w = r * Math.Cos(i * .42); foreach (int k in new[] { 1, -1 }) art.Children.Add(new Line { X1 = cx - w, X2 = cx + w, Y1 = cy + y * k, Y2 = cy + y * k, Stroke = B(Rgb(0xB9D0DB), .12), StrokeThickness = 1 }); }
            foreach (double[] v in new[] { new[] { 16, .1 }, new[] { 3.2, .9 } }) art.Children.Add(new Line { X1 = cx + 128, Y1 = cy - 128, X2 = cx - 128, Y2 = cy + 128, Stroke = B(Cold, v[1]), StrokeThickness = v[0], StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            glow = new Line { X1 = cx - 128, Y1 = cy - 128, X2 = cx - 128, Y2 = cy - 128, Stroke = B(Amber, .16), StrokeThickness = 20, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round }; beam = new Line { X1 = glow.X1, Y1 = glow.Y1, X2 = glow.X1, Y2 = glow.Y1, Stroke = B(Amber), StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round }; art.Children.Add(glow); art.Children.Add(beam);
            hot = new Ellipse { Width = 54, Height = 54, Opacity = 0, Fill = new RadialGradientBrush(Color.FromArgb(255, 255, 250, 238), Color.FromArgb(0, 255, 178, 77)) }; Canvas.SetLeft(hot, cx - 27); Canvas.SetTop(hot, cy - 27); art.Children.Add(hot);
            art.Children.Add(new TextBlock { Text = "EXray", FontSize = 22, FontWeight = FontWeights.SemiBold, Width = 300, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 370, 0, 0) }); art.Children.Add(new TextBlock { Text = Work.Version, FontSize = 13, Foreground = B(Dim), Width = 300, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 400, 0, 0) });
        }
        void Reach(double p)
        {
            double t = 22 + 256 * p, y = 94 + 256 * p; var d = TimeSpan.FromMilliseconds(220); foreach (Line l in new[] { beam, glow }) { l.BeginAnimation(Line.X2Property, new DoubleAnimation(t, d)); l.BeginAnimation(Line.Y2Property, new DoubleAnimation(y, d)); } if (p > .5 && hot.Opacity == 0) hot.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.95, TimeSpan.FromMilliseconds(500)));
        }

        // ---------- pages ----------
        void Keep() { if (path != null) dir = path.Text; }
        void Clear() { body.Children.Clear(); body.FlowDirection = fa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight; win.FontFamily = new FontFamily(fa ? "Segoe UI" : "Bahnschrift, Segoe UI"); }
        TextBlock Text(string t, double size, Color c, FontWeight w, double bottom) { var b = new TextBlock { Text = t, FontSize = size, Foreground = B(c), FontWeight = w, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, bottom), LineHeight = size * 1.5 }; body.Children.Add(b); return b; }
        void First()
        {
            Clear();
            if (o.Uninstall)
            {
                Text(T("Remove EXray", "حذف EXray"), 27, Bone, FontWeights.SemiBold, 8); Text(T("EXray disconnects, puts the Windows proxy back and leaves this computer.", "EXray قطع می‌شود، پراکسی ویندوز را به حالت قبل برمی‌گرداند و از این کامپیوتر پاک می‌شود."), 14, Dim, FontWeights.Normal, 22);
                data = Check(T("Also delete my servers, subscriptions and settings", "سرورها، اشتراک‌ها و تنظیمات من هم پاک شود"), o.DeleteData, 30); Buttons(T("Remove", "حذف"), T("Cancel", "انصراف")); return;
            }
            bool up = Work.Installed() != "";
            Text(up ? T("Update EXray", "به‌روزرسانی EXray") : T("Install EXray", "نصب EXray"), 27, Bone, FontWeights.SemiBold, 8); Text(up ? T("Your servers and settings stay as they are.", "سرورها و تنظیمات شما دست‌نخورده می‌ماند.") : T("Everything it needs is inside this file. No administrator rights, no internet.", "همه‌چیز داخل همین فایل است؛ نه دسترسی مدیر می‌خواهد و نه اینترنت."), 14, Dim, FontWeights.Normal, 22);
            Text(T("Folder", "پوشه"), 13, Dim, FontWeights.Normal, 4); var row = new Grid { Margin = new Thickness(0, 0, 0, 18), FlowDirection = FlowDirection.LeftToRight }; row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            path = new TextBox { Text = dir, Background = B(Film), Foreground = B(Bone), CaretBrush = B(Amber), BorderBrush = B(Edge), BorderThickness = new Thickness(1), Padding = new Thickness(9, 8, 9, 8), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 13, SelectionBrush = B(Amber) }; AutomationProperties.SetName(path, T("Folder", "پوشه")); row.Children.Add(path); var br = Btn(T("Change", "تغییر"), false); br.Margin = new Thickness(8, 0, 0, 0); br.Click += (s, e) => Browse(); Grid.SetColumn(br, 1); row.Children.Add(br); body.Children.Add(row);
            desk = Check(T("Put a shortcut on the desktop", "میان‌بر روی دسکتاپ"), o.Desktop && (!up || File.Exists(Work.DesktopLink)), 10); launch = Check(T("Open EXray when finished", "باز کردن EXray بعد از پایان"), o.Launch, 28); Buttons(up ? T("Update", "به‌روزرسانی") : T("Install", "نصب"), T("Cancel", "انصراف"));
        }
        void Buttons(string main, string other) { var p = new StackPanel { Orientation = Orientation.Horizontal }; var a = Btn(main, true); a.IsDefault = true; a.Click += async (s, e) => await Begin(); p.Children.Add(a); var b = Btn(other, false); b.Margin = new Thickness(10, 0, 0, 0); b.Click += (s, e) => win.Close(); p.Children.Add(b); body.Children.Add(p); }
        void Browse()
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = T("Choose where EXray is installed", "محل نصب EXray را انتخاب کنید"), SelectedPath = Directory.Exists(path.Text) ? path.Text : "" }) if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) path.Text = File.Exists(IOPath.Combine(d.SelectedPath, "EXray.exe")) || d.SelectedPath.EndsWith("\\EXray", StringComparison.OrdinalIgnoreCase) ? d.SelectedPath : IOPath.Combine(d.SelectedPath, "EXray");
        }
        async Task Begin()
        {
            if (busy) return; Keep(); bool dk = desk == null ? o.Desktop : desk.IsChecked == true, run = launch == null ? o.Launch : launch.IsChecked == true, del = data != null && data.IsChecked == true; if (o.Update) dk = false; string d;
            try
            {
                d = o.Uninstall ? dir : Work.Target(dir);
                if (!o.Uninstall && !Work.CanWrite(d))
                {
                    if (Work.Elevated) throw new IOException(T("This folder cannot be written to.", "در این پوشه نمی‌شود چیزی نوشت."));
                    try { Process.Start(new ProcessStartInfo(Work.Me, "/go \"/D=" + d + "\"" + (dk ? "" : " /nodesktop") + (run ? "" : " /nolaunch")) { UseShellExecute = true, Verb = "runas" }); result = 0; win.Close(); } catch (Win32Exception) { Failed(T("This folder needs administrator rights. Choose another folder or allow the Windows prompt.", "این پوشه دسترسی مدیر می‌خواهد. پوشه‌ی دیگری انتخاب کنید یا در پنجره‌ی ویندوز اجازه بدهید.")); } return;
                }
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException) { Failed(e.Message); return; }
            busy = true; Clear(); Text(o.Uninstall ? T("Removing…", "در حال حذف…") : T("Installing…", "در حال نصب…"), 27, Bone, FontWeights.SemiBold, 8); status = Text("", 14, Dim, FontWeights.Normal, 0);
            Action<double, string> p = (v, s) => win.Dispatcher.BeginInvoke(new Action(() => { if (!busy) return; Reach(v); status.Text = Step(s); }));
            try { if (o.Uninstall) await Task.Run(() => Work.Remove(d, del, p)); else await Task.Run(() => Work.Install(d, dk, p)); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { busy = false; Reach(0); Failed(e.Message); return; }
            Reach(1); busy = false; result = 0; if (run && !o.Uninstall) Work.Launch(d, o.Update ? "" : fa ? "--fa" : picked ? "--en" : ""); if (o.Update) { await Task.Delay(700); win.Close(); return; }
            Clear(); Text(o.Uninstall ? T("EXray is removed", "EXray حذف شد") : T("EXray is ready", "EXray آماده است"), 27, Bone, FontWeights.SemiBold, 8); Text(o.Uninstall ? (del ? T("Your servers and settings are deleted too.", "سرورها و تنظیمات هم پاک شد.") : T("Your servers and settings are kept for the next time.", "سرورها و تنظیمات برای دفعه‌ی بعد مانده است.")) : T("You will find it in the Start menu.", "از منوی استارت هم باز می‌شود."), 14, Dim, FontWeights.Normal, 26);
            var ok = Btn(T("Close", "بستن"), true); ok.IsDefault = true; ok.HorizontalAlignment = HorizontalAlignment.Left; ok.Click += (s, e) => win.Close(); body.Children.Add(ok);
        }
        string Step(string s)
        {
            switch (s) { case "copy": return T("Copying files", "کپی فایل‌ها"); case "close": return T("Closing EXray", "بستن EXray"); case "replace": case "register": return T("Putting everything in place", "چیدن همه‌چیز سر جایش"); case "webview": return T("Checking the WebView2 runtime", "بررسی WebView2"); case "cleanup": return T("Restoring the Windows proxy", "برگرداندن پراکسی ویندوز"); case "files": case "data": return T("Deleting files", "پاک کردن فایل‌ها"); default: return ""; }
        }
        void Failed(string why)
        {
            Clear(); Text(T("That did not work", "انجام نشد"), 27, Bone, FontWeights.SemiBold, 8); Text(why, 14, Bad, FontWeights.Normal, 6); Text(o.Uninstall ? "" : T("Nothing on this computer was changed.", "چیزی روی این کامپیوتر عوض نشد."), 14, Dim, FontWeights.Normal, 24); var b = Btn(T("Back", "برگشت"), true); b.HorizontalAlignment = HorizontalAlignment.Left; b.Click += (s, e) => First(); body.Children.Add(b);
        }

        // ---------- controls ----------
        static ControlTemplate Flat(double r)
        {
            var t = new ControlTemplate(typeof(Button)); var b = new FrameworkElementFactory(typeof(Border), "b"); b.SetValue(Border.CornerRadiusProperty, new CornerRadius(r)); b.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty)); b.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty)); b.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty)); b.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var c = new FrameworkElementFactory(typeof(ContentPresenter)); c.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center); c.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); b.AppendChild(c); t.VisualTree = b;
            var h = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; h.Setters.Add(new Setter(UIElement.OpacityProperty, .82, "b")); t.Triggers.Add(h); return t;
        }
        Button Btn(string t, bool main) { var b = new Button { Content = t, Template = Flat(10), Background = B(main ? Amber : Raise), Foreground = B(main ? Rgb(0x1D1303) : Bone), BorderBrush = B(main ? Amber : Edge), BorderThickness = new Thickness(1), Padding = new Thickness(main ? 28 : 18, 9, main ? 28 : 18, 9), FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, Cursor = Cursors.Hand }; return b; }
        Button Bare(string p, string name) { var b = new Button { Template = Flat(8), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Width = 34, Height = 34, Content = new Path { Data = Geometry.Parse(p), Stroke = B(Dim), StrokeThickness = 1.4 } }; AutomationProperties.SetName(b, name); return b; }
        CheckBox Check(string t, bool on, double bottom)
        {
            var tp = new ControlTemplate(typeof(CheckBox)); var row = new FrameworkElementFactory(typeof(StackPanel)); row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal); row.SetValue(Panel.BackgroundProperty, Brushes.Transparent); var box = new FrameworkElementFactory(typeof(Border), "x"); box.SetValue(FrameworkElement.WidthProperty, 20.0); box.SetValue(FrameworkElement.HeightProperty, 20.0); box.SetValue(Border.CornerRadiusProperty, new CornerRadius(6)); box.SetValue(Border.BorderThicknessProperty, new Thickness(1.4)); box.SetValue(Border.BorderBrushProperty, B(Edge)); box.SetValue(Border.BackgroundProperty, B(Film)); box.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 11, 0)); box.SetValue(FrameworkElement.FlowDirectionProperty, FlowDirection.LeftToRight);
            var tick = new FrameworkElementFactory(typeof(Path), "t"); tick.SetValue(Path.DataProperty, Geometry.Parse("M4,9 L7.5,12.5 L13.5,5")); tick.SetValue(Shape.StrokeProperty, B(Rgb(0x1D1303))); tick.SetValue(Shape.StrokeThicknessProperty, 2.0); tick.SetValue(UIElement.VisibilityProperty, Visibility.Hidden); box.AppendChild(tick); row.AppendChild(box); var c = new FrameworkElementFactory(typeof(ContentPresenter)); c.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); row.AppendChild(c); tp.VisualTree = row;
            var g = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true }; g.Setters.Add(new Setter(Border.BackgroundProperty, B(Amber), "x")); g.Setters.Add(new Setter(Border.BorderBrushProperty, B(Amber), "x")); g.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "t")); tp.Triggers.Add(g); var f = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true }; f.Setters.Add(new Setter(Border.BorderBrushProperty, B(Bone), "x")); tp.Triggers.Add(f);
            var k = new CheckBox { Template = tp, Content = t, IsChecked = on, Foreground = B(Bone), Margin = new Thickness(0, 0, 0, bottom), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left }; body.Children.Add(k); return k;
        }
    }
}
