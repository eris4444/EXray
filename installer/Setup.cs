using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace EXray.Setup
{
    /// <summary>What to do, read from the command line.</summary>
    public sealed class Options
    {
        public bool Silent, Update, Uninstall, Go, DeleteData; public bool Desktop = true, Launch = true; public string Dir = "", From = "";
        public Options(string[] a)
        {
            Uninstall = !Work.HasPayload;
            foreach (string x in a)
            {
                string l = x.ToLowerInvariant();
                if (l == "/s" || l == "/silent") Silent = true; else if (l == "/update") Update = Go = true; else if (l == "/go") Go = true; else if (l == "/nodesktop") Desktop = false; else if (l == "/nolaunch") Launch = false; else if (l == "/deletedata") DeleteData = true;
                else if (l.StartsWith("/d=")) Dir = x.Substring(3).Trim().Trim('"'); else if (l.StartsWith("/from=")) From = x.Substring(6).Trim().Trim('"');
            }
            if (Silent && !a.Any(x => x.Equals("/launch", StringComparison.OrdinalIgnoreCase)) && !Update) Launch = false;
        }
    }

    /// <summary>Installing and removing, without any interface.</summary>
    public static class Work
    {
        public static readonly string Me = Assembly.GetExecutingAssembly().Location;
        public static string Version { get { return ((AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(Assembly.GetExecutingAssembly(), typeof(AssemblyInformationalVersionAttribute))).InformationalVersion; } }
        public static bool HasPayload { get { return Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("payload.zip"); } }
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\EXray", SchemeKey = @"Software\Classes\exray";
        static readonly string[] Top = { "EXray.exe", "EXray.exe.config", "LICENSE.txt", "THIRD-PARTY.md", "Microsoft.Web.WebView2.Core.dll", "WebView2Loader.dll", "Uninstall.exe" }, Folders = { "core", "web" };

        public static string Installed()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey)) { string d = k == null ? null : k.GetValue("InstallLocation") as string; return !string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "EXray.exe")) ? d : ""; }
        }
        public static string DefaultDir() { string d = Installed(); return d != "" ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "EXray"); }
        public static string DataDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EXray"); } }

        /// <summary>Full path of the target. A folder that already holds other things gets an EXray folder inside it.</summary>
        public static string Target(string dir)
        {
            string d = Path.GetFullPath(Environment.ExpandEnvironmentVariables(dir)).TrimEnd('\\'); if (d.EndsWith(":")) d += "\\";
            bool ours = File.Exists(Path.Combine(d, "EXray.exe")); if (!ours && Directory.Exists(d) && Directory.EnumerateFileSystemEntries(d).Any()) d = Path.Combine(d, "EXray"); return d;
        }
        public static bool CanWrite(string dir)
        {
            string made = null;
            try
            {
                string p = dir; while (!Directory.Exists(p)) { made = p; p = Path.GetDirectoryName(p); if (p == null) return false; } if (made != null) Directory.CreateDirectory(dir);
                string f = Path.Combine(dir, ".write-" + Process.GetCurrentProcess().Id); File.WriteAllText(f, ""); File.Delete(f); if (made != null) Directory.Delete(made, true); return true;
            }
            catch (UnauthorizedAccessException) { return false; }
        }
        public static bool Elevated { get { using (WindowsIdentity i = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(i).IsInRole(WindowsBuiltInRole.Administrator); } }
        public static long PayloadSize() { using (Stream s = Payload()) using (var z = new ZipArchive(s)) return z.Entries.Sum(e => e.Length); }
        static Stream Payload() { return Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"); }

        // ---------- install ----------
        public static void Install(string dir, bool desktop, Action<double, string> progress)
        {
            var drive = new DriveInfo(Path.GetPathRoot(dir)); long need = PayloadSize(); if (drive.AvailableFreeSpace < need + 60000000) throw new IOException(string.Format("There is not enough free space on drive {0} ({1} MB needed)", drive.Name, (need + 60000000) / 1000000));
            bool made = !Directory.Exists(dir); Directory.CreateDirectory(dir); string tag = Process.GetCurrentProcess().Id.ToString(), stage = Path.Combine(dir, ".new-" + tag), old = Path.Combine(dir, ".old-" + tag); var done = new List<string>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (Stream s = Payload()) using (var z = new ZipArchive(s))
                {
                    long n = 0; var buf = new byte[262144]; string root = Path.GetFullPath(stage) + "\\";
                    foreach (ZipArchiveEntry e in z.Entries)
                    {
                        string rel = e.FullName.Replace('/', '\\'); if (rel.EndsWith("\\")) continue; string f = Path.GetFullPath(Path.Combine(stage, rel)); if (!f.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The package is damaged");
                        Directory.CreateDirectory(Path.GetDirectoryName(f)); names.Add(rel); using (Stream i = e.Open()) using (var o = new FileStream(f, FileMode.Create)) { int r; while ((r = i.Read(buf, 0, buf.Length)) > 0) { o.Write(buf, 0, r); n += r; progress(0.8 * n / need, "copy"); } }
                    }
                }
                progress(0.82, "close"); Close(dir);
                progress(0.86, "replace");
                foreach (string rel in names)
                {
                    string t = Path.Combine(dir, rel), b = Path.Combine(old, rel); Directory.CreateDirectory(Path.GetDirectoryName(t)); if (File.Exists(t)) { Directory.CreateDirectory(Path.GetDirectoryName(b)); Retry(() => File.Move(t, b)); } done.Add(rel); File.Move(Path.Combine(stage, rel), t);
                }
            }
            catch
            {
                foreach (string rel in Enumerable.Reverse(done)) { string t = Path.Combine(dir, rel), b = Path.Combine(old, rel); try { if (File.Exists(t)) File.Delete(t); if (File.Exists(b)) File.Move(b, t); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
                Wipe(stage); Wipe(old); if (made) try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
            foreach (string d in Folders) foreach (string f in Directory.Exists(Path.Combine(dir, d)) ? Directory.GetFiles(Path.Combine(dir, d), "*", SearchOption.AllDirectories) : new string[0]) if (!names.Contains(f.Substring(dir.TrimEnd('\\').Length + 1))) try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Wipe(stage); Wipe(old); foreach (string d in Directory.GetDirectories(dir, ".old-*").Concat(Directory.GetDirectories(dir, ".new-*"))) Wipe(d);
            progress(0.93, "register"); string before = Installed(); Register(dir, names); Shortcut(StartMenu, dir); if (desktop) Shortcut(DesktopLink, dir);
            if (before != "" && !string.Equals(before.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) { Close(before); RemoveFiles(before); if (File.Exists(DesktopLink)) Shortcut(DesktopLink, dir); } // moved to another folder
            progress(0.96, "webview"); WebView(); progress(1, "done");
        }
        static void Retry(Action a) { for (int i = 0; ; i++) try { a(); return; } catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && i < 20) { Thread.Sleep(200); } }
        static void Wipe(string d) { for (int i = 0; i < 5 && Directory.Exists(d); i++) try { Directory.Delete(d, true); } catch (IOException) { Thread.Sleep(150); } catch (UnauthorizedAccessException) { Thread.Sleep(150); } }

        /// <summary>Asks a running copy to disconnect and quit, then ends whatever still runs from the folder.</summary>
        public static void Close(string dir)
        {
            string exe = Path.Combine(dir, "EXray.exe"); if (File.Exists(exe)) Run(exe, "--quit", 15000);
            string root = dir.TrimEnd('\\') + "\\"; foreach (string n in new[] { "EXray", "xray", "sing-box" }) foreach (Process p in Process.GetProcessesByName(n)) using (p)
                try { if (PathOf(p).StartsWith(root, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } } catch (System.ComponentModel.Win32Exception) { } catch (InvalidOperationException) { }
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder b, ref int n); [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int a, bool i, int pid); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        static string PathOf(Process p) { IntPtr h = OpenProcess(0x1000, false, p.Id); if (h == IntPtr.Zero) return ""; try { var b = new StringBuilder(1024); int n = b.Capacity; return QueryFullProcessImageName(h, 0, b, ref n) ? b.ToString() : ""; } finally { CloseHandle(h); } }
        static int Run(string exe, string args, int ms) { try { using (Process p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() })) return p.WaitForExit(ms) ? p.ExitCode : -1; } catch (System.ComponentModel.Win32Exception) { return -1; } }

        static void Register(string dir, IEnumerable<string> names)
        {
            string exe = Path.Combine(dir, "EXray.exe"), un = Path.Combine(dir, "Uninstall.exe"); long size = names.Sum(n => new FileInfo(Path.Combine(dir, n)).Length);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "EXray"); k.SetValue("DisplayVersion", Version); k.SetValue("Publisher", "ERIS Tech"); k.SetValue("DisplayIcon", exe + ",0"); k.SetValue("InstallLocation", dir); k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)); k.SetValue("UninstallString", "\"" + un + "\""); k.SetValue("QuietUninstallString", "\"" + un + "\" /S");
                k.SetValue("URLInfoAbout", "https://github.com/eris4444/EXray"); k.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord); k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(SchemeKey)) { k.SetValue("", "URL:EXray"); k.SetValue("URL Protocol", ""); using (RegistryKey i = k.CreateSubKey("DefaultIcon")) i.SetValue("", exe + ",0"); using (RegistryKey c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", "\"" + exe + "\" \"%1\""); }
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null && k.GetValue("EXray") != null) k.SetValue("EXray", "\"" + exe + "\" --hidden"); // the folder may have changed
        }

        // ---------- shortcuts ----------
        public static string StartMenu { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "EXray.lnk"); } }
        public static string DesktopLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "EXray.lnk"); } }
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder f, int n, IntPtr d, uint fl); void GetIDList(out IntPtr p); void SetIDList(IntPtr p); void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s); void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetHotkey(out short k); void SetHotkey(short k); void GetShowCmd(out int c); void SetShowCmd(int c); void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, out int i); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint r); void Resolve(IntPtr h, uint f); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
        }
        static void Shortcut(string lnk, string dir)
        {
            var l = (IShellLinkW)new ShellLink(); l.SetPath(Path.Combine(dir, "EXray.exe")); l.SetWorkingDirectory(dir); l.SetDescription("EXray"); l.SetIconLocation(Path.Combine(dir, "EXray.exe"), 0); Directory.CreateDirectory(Path.GetDirectoryName(lnk)); ((IPersistFile)l).Save(lnk, true); Marshal.FinalReleaseComObject(l);
        }

        // ---------- WebView2 runtime: part of Windows 11, sometimes missing on Windows 10 ----------
        static bool HasWebView()
        {
            const string id = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"; Func<RegistryKey, string, bool> has = (r, p) => { using (RegistryKey k = r.OpenSubKey(p + id)) { string v = k == null ? null : k.GetValue("pv") as string; return !string.IsNullOrEmpty(v) && v != "0.0.0.0"; } };
            return has(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\") || has(Registry.LocalMachine, @"SOFTWARE\") || has(Registry.CurrentUser, @"Software\");
        }
        static void WebView()
        {
            if (HasWebView()) return; string f = Path.Combine(Path.GetTempPath(), "EXray-WebView2-" + Process.GetCurrentProcess().Id + ".exe");
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; using (var c = new WebClient()) c.DownloadFile("https://go.microsoft.com/fwlink/p/?LinkId=2124703", f); Run(f, "/silent /install", 600000); }
            catch (WebException) { } // EXray explains what is missing when it starts
            finally { try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        public static void Launch(string dir, string args = "")
        {
            string exe = Path.Combine(dir, "EXray.exe"); // through the shell, so that an elevated setup does not start an elevated EXray
            try { if (Elevated) Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + exe + "\"") { UseShellExecute = false }); else Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, WorkingDirectory = dir }); } catch (System.ComponentModel.Win32Exception) { }
        }

        // ---------- uninstall ----------
        public static void Remove(string dir, bool data, Action<double, string> progress)
        {
            string exe = Path.Combine(dir, "EXray.exe"); if (!File.Exists(exe) && !File.Exists(Path.Combine(dir, "Uninstall.exe"))) throw new IOException("EXray is not in " + dir);
            progress(0.15, "close"); Close(dir); progress(0.4, "cleanup"); if (File.Exists(exe)) Run(exe, "--cleanup", 10000);
            progress(0.55, "files"); RemoveFiles(dir);
            foreach (string l in new[] { StartMenu, DesktopLink }) if (File.Exists(l)) try { File.Delete(l); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); Registry.CurrentUser.DeleteSubKeyTree(SchemeKey, false); using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null) k.DeleteValue("EXray", false);
            progress(0.85, "data"); if (data) Wipe(DataDir); progress(1, "done");
        }
        public static bool waited; // a silent uninstall is waited for by the original Uninstall.exe, which then deletes itself
        static void RemoveFiles(string dir)
        {
            foreach (string f in Top) { string p = Path.Combine(dir, f); if (File.Exists(p)) try { if (f == "Uninstall.exe" && waited) File.Delete(p); else Retry(() => File.Delete(p)); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            foreach (string d in Folders) Wipe(Path.Combine(dir, d)); try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        /// <summary>The uninstaller cannot delete itself while it runs, so it continues from a copy in the temporary folder.</summary>
        public static int Relocate(string[] args, bool wait)
        {
            string dir = Path.GetDirectoryName(Me), t = Path.Combine(Path.GetTempPath(), "EXray-Uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe"); File.Copy(Me, t);
            using (Process p = Process.Start(new ProcessStartInfo(t, string.Join(" ", args.Select(a => "\"" + a + "\"")) + " \"/from=" + dir + "\"") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })) { if (!wait) return 0; p.WaitForExit(); if (p.ExitCode == 0) DeleteLater(Me, dir); return p.ExitCode; }
        }
        public static void DeleteMe() { if (Path.GetFileName(Me).StartsWith("EXray-Uninstall-")) DeleteLater(Me, ""); }
        /// <summary>Deletes a program file as soon as it has ended, then its folder if nothing else is in it.</summary>
        static void DeleteLater(string file, string dir) { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c for /l %i in (1,1,20) do @(if exist \"" + file + "\" (ping -n 2 127.0.0.1 >nul & del /f /q \"" + file + "\" 2>nul))" + (dir == "" ? "" : " & rmdir \"" + dir + "\"")) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() }); }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] a)
        {
            var o = new Options(a);
            if (o.Uninstall && o.From == "") return Work.Relocate(a, o.Silent);
            bool first; using (var m = new Mutex(true, "EXray-Setup", out first))
            {
                if (!first && !m.WaitOne(o.Silent || o.Update ? 60000 : 0)) return 2;
                try
                {
                    if (!o.Silent) return new View(o).Start();
                    if (o.Uninstall) Work.waited = true; if (o.Uninstall) Work.Remove(o.From, o.DeleteData, (p, s) => { }); else { string d = Work.Target(o.Dir != "" ? o.Dir : Work.DefaultDir()); Work.Install(d, o.Desktop, (p, s) => { }); if (o.Launch) Work.Launch(d); }
                    return 0;
                }
                catch (Exception e) when (o.Silent) { Console.Error.WriteLine(e.Message); try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "EXray-Setup.log"), e.ToString()); } catch (IOException) { } return 1; }
                finally { if (o.Uninstall) Work.DeleteMe(); }
            }
        }
    }
}
