using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using EXray.Core;

namespace EXray.Sys
{
    /// <summary>
    /// The Windows proxy setting. What was there before is written to disk first and put back on disconnect,
    /// also after a crash, so EXray never leaves the computer without internet or wipes another program's setting.
    /// </summary>
    public sealed class SystemProxy
    {
        public sealed class State { public int flags = 1; public string server = "", bypass = "", pac = ""; public bool cleared; }
        const int PER_CONN = 75, SETTINGS_CHANGED = 39, REFRESH = 37;
        const string Bypass = "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;192.168.*;<local>";
        readonly string backup;
        public SystemProxy(string dataDir) { backup = Path.Combine(dataDir, "proxy-backup.json"); }
        public bool Active { get { return File.Exists(backup); } }

        public void Set(int port)
        {
            if (File.Exists(backup) && Saved().cleared) Restore();
            if (!File.Exists(backup))
            {
                State old = Read();
                if (old.server.Contains("127.0.0.1:" + port)) old = new State();
                File.WriteAllText(backup, Json.Write(old));
            }
            Write(new State { flags = 1 | 2, server = "127.0.0.1:" + port, bypass = Bypass, pac = "" });
        }

        /// <summary>Turns off the proxy another program has set, for as long as the tunnel carries everything.</summary>
        public void Clear()
        {
            State now; if (File.Exists(backup)) { now = Read(); if (Saved().cleared && (now.flags & 6) == 0) return; Restore(); }
            now = Read(); if ((now.flags & 6) == 0) return;
            now.cleared = true; File.WriteAllText(backup, Json.Write(now)); Write(new State { flags = (now.flags & ~6) | 1 });
        }
        State Saved() { try { return Json.To<State>(Json.ParseObj(File.ReadAllText(backup))); } catch (JsonException) { return new State(); } }
        /// <summary>False when the setting points at a port of this computer where no program answers any more.</summary>
        static bool Alive(State s)
        {
            Match m = Regex.Match((s.flags & 2) != 0 ? s.server : (s.flags & 4) != 0 ? s.pac : "", @"(?:127\.0\.0\.1|localhost):(\d+)"); int p; if (!m.Success || !int.TryParse(m.Groups[1].Value, out p)) return true;
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(x => x.Port == p);
        }

        /// <summary>Restores the earlier setting, unless another program changed the proxy in the meantime.</summary>
        public void Restore()
        {
            if (!File.Exists(backup)) return;
            State old = Saved(), now = Read();
            bool mine = old.cleared ? (now.flags & 6) == 0 : (now.flags & 2) != 0 && now.server.StartsWith("127.0.0.1:") && now.bypass == Bypass;
            if (mine) Write(Alive(old) ? old : new State { flags = (old.flags & ~6) | 1 });
            File.Delete(backup);
        }

        // ---------- WinINET ----------
        [StructLayout(LayoutKind.Sequential)] struct Option { public int Id; public long Value; }
        [StructLayout(LayoutKind.Sequential)] struct OptionList { public int Size; public IntPtr Connection; public int Count, Error; public IntPtr Options; }
        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "InternetSetOptionW")] static extern bool InternetSetOption(IntPtr h, int o, IntPtr b, int l);
        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "InternetQueryOptionW")] static extern bool InternetQueryOption(IntPtr h, int o, IntPtr b, ref int l);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr p);

        public static State Read()
        {
            int size = Marshal.SizeOf(typeof(Option)), ls = Marshal.SizeOf(typeof(OptionList));
            IntPtr opts = Marshal.AllocHGlobal(size * 4), list = Marshal.AllocHGlobal(ls);
            try
            {
                int[] ids = { 1, 2, 3, 4 }; // flags, server, bypass, PAC address
                for (int i = 0; i < 4; i++) Marshal.StructureToPtr(new Option { Id = ids[i] }, opts + i * size, false);
                Marshal.StructureToPtr(new OptionList { Size = ls, Count = 4, Options = opts }, list, false);
                int l = ls; if (!InternetQueryOption(IntPtr.Zero, PER_CONN, list, ref l)) throw new Win32Exception();
                var r = new State(); string[] v = new string[3];
                r.flags = (int)((Option)Marshal.PtrToStructure(opts, typeof(Option))).Value;
                for (int i = 1; i < 4; i++) { IntPtr p = new IntPtr(((Option)Marshal.PtrToStructure(opts + i * size, typeof(Option))).Value); v[i - 1] = p == IntPtr.Zero ? "" : Marshal.PtrToStringUni(p); if (p != IntPtr.Zero) GlobalFree(p); }
                r.server = v[0]; r.bypass = v[1]; r.pac = v[2]; return r;
            }
            finally { Marshal.FreeHGlobal(opts); Marshal.FreeHGlobal(list); }
        }

        public static void Write(State s)
        {
            int size = Marshal.SizeOf(typeof(Option)), ls = Marshal.SizeOf(typeof(OptionList));
            IntPtr opts = Marshal.AllocHGlobal(size * 4), list = Marshal.AllocHGlobal(ls);
            IntPtr a = Marshal.StringToHGlobalUni(s.server), b = Marshal.StringToHGlobalUni(s.bypass), c = Marshal.StringToHGlobalUni(s.pac);
            try
            {
                Marshal.StructureToPtr(new Option { Id = 1, Value = s.flags }, opts, false);
                Marshal.StructureToPtr(new Option { Id = 2, Value = a.ToInt64() }, opts + size, false);
                Marshal.StructureToPtr(new Option { Id = 3, Value = b.ToInt64() }, opts + size * 2, false);
                Marshal.StructureToPtr(new Option { Id = 4, Value = c.ToInt64() }, opts + size * 3, false);
                Marshal.StructureToPtr(new OptionList { Size = ls, Count = 4, Options = opts }, list, false);
                if (!InternetSetOption(IntPtr.Zero, PER_CONN, list, ls)) throw new Win32Exception();
                InternetSetOption(IntPtr.Zero, SETTINGS_CHANGED, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, REFRESH, IntPtr.Zero, 0);
            }
            finally { foreach (IntPtr p in new[] { opts, list, a, b, c }) Marshal.FreeHGlobal(p); }
        }
    }
}
