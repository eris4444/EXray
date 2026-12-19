using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using EXray.Core;
using EXray.Sys;

namespace EXray.App
{
    public sealed class UiTimer : System.Windows.Forms.Timer { }

    /// <summary>The Windows proxy setting or the TUN adapter.</summary>
    public sealed class WindowsLink : ILink
    {
        readonly Paths paths; readonly SystemProxy proxy; readonly Tun tun; string tunKey = "";
        public event Action<string> Died;
        public WindowsLink(Paths paths, string exe)
        {
            this.paths = paths; SynchronizationContext ui = SynchronizationContext.Current; proxy = new SystemProxy(paths.Data); tun = new Tun(exe, paths.SingBox, paths.Run);
            tun.Died += () => ui.Post(_ => { if (Died != null) Died("The TUN adapter stopped"); }, null);
        }
        public bool Inside { get { return tun.Running; } }
        public void Recover() { try { proxy.Restore(); } catch (Exception e) when (e is IOException || e is System.ComponentModel.Win32Exception || e is UnauthorizedAccessException) { } }
        public Task Prepare(Settings set, RunContext c, CancellationToken ct) { c.Tun = set.mode == "tun"; c.SystemDns = Net.SystemDns(); return Task.FromResult(0); }
        public async Task Up(Settings set, RunContext c, CancellationToken ct)
        {
            if (set.mode == "tun")
            {
                // Another program's proxy would take the browsers past the tunnel, or into nothing once that program is closed.
                try { proxy.Clear(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception) { }
                JObj t = SingBoxConfig.Tun(set, c, new[] { paths.Xray, paths.SingBox }); string key = Json.Write(t);
                if (!tun.Running || tunKey != key) { tunKey = ""; await tun.Start(t, ct); tunKey = key; }
                return;
            }
            if (tun.Running) { tun.Stop(); tunKey = ""; }
            if (set.mode == "system") proxy.Set(c.MixedPort); else proxy.Restore();
        }
        public void Down(Action<string> say)
        {
            tun.Stop(); tunKey = ""; try { proxy.Restore(); } catch (Exception e) when (e is IOException || e is System.ComponentModel.Win32Exception) { say("The Windows proxy setting could not be restored: " + e.Message); }
        }
    }

    public sealed partial class MainForm : IHost
    {
        public string Platform { get { return "windows"; } }
        public string Language { get { return System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName; } }
        public void Open(string url) { Program.Open(url); }
        public void OpenFolder(string path) { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        public string LanAddress() { return Net.LanAddress(); }
        public void Autostart(bool on) { Program.Autostart(on); }
        public bool IsUpdate(string file) { return file.StartsWith("EXray-Setup-") && file.EndsWith(".exe"); }
        public void Install(string file) { Process.Start(new ProcessStartInfo(file, "/update \"/D=" + Program.AppDir + "\"") { UseShellExecute = true }); Quit(); }
        public Task<object> More(string m, JObj a) { throw new FormatException("Unknown request " + m); }

        public string Clip() { for (int i = 0; i < 4; i++) try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch (ExternalException) { Thread.Sleep(40); } return ""; }
        public void SetClip(string t) { if (t != "") Clipboard.SetDataObject(t, true, 5, 60); }

        public Task<List<PickedFile>> Pick(string title, bool many)
        {
            List<PickedFile> r = null; var d = new OpenFileDialog { Title = title, Filter = many ? "Servers|*.txt;*.json;*.yaml;*.yml;*.conf|All files|*.*" : "EXray backup|*.json", Multiselect = many };
            if (d.ShowDialog(this) == DialogResult.OK) r = d.FileNames.Select(f => new PickedFile { Name = Path.GetFileNameWithoutExtension(f), Text = new FileInfo(f).Length > 20000000 ? "" : File.ReadAllText(f) }).ToList();
            return Task.FromResult(r);
        }
        public Task<bool> Save(string title, string name, string text)
        {
            var d = new SaveFileDialog { Title = title, Filter = "EXray backup|*.json", FileName = name }; if (d.ShowDialog(this) != DialogResult.OK) return Task.FromResult(false);
            File.WriteAllText(d.FileName, text); return Task.FromResult(true);
        }

        /// <summary>Hides the window for a moment and looks for a code on every screen.</summary>
        public async Task<string> Scan()
        {
            bool hide = WindowState != FormWindowState.Minimized; if (hide) { Hide(); await Task.Delay(350); } string found = null;
            try
            {
                foreach (Screen sc in Screen.AllScreens)
                {
                    Rectangle b = sc.Bounds; byte[] g = new byte[b.Width * b.Height];
                    using (var bmp = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppRgb))
                    {
                        using (Graphics gr = Graphics.FromImage(bmp)) gr.CopyFromScreen(b.Location, Point.Empty, b.Size); BitmapData d = bmp.LockBits(new Rectangle(Point.Empty, b.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); var row = new byte[d.Stride];
                        for (int y = 0; y < b.Height; y++) { Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, row.Length); for (int x = 0; x < b.Width; x++) g[y * b.Width + x] = (byte)((row[x * 4] * 29 + row[x * 4 + 1] * 150 + row[x * 4 + 2] * 77) >> 8); } bmp.UnlockBits(d);
                    }
                    found = await Task.Run(() => Qr.Decode(g, b.Width, b.Height)); if (found != null) break;
                }
            }
            finally { if (hide) ShowWindow(); }
            if (found == null) throw new FormatException(bridge.T("No QR code was found on the screen", "کد QR روی صفحه پیدا نشد")); return found;
        }
    }
}
