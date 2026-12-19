using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EXray.Sys
{
#if ANDROID
    static class KillJob { public static void Add(Process p) { } } // Android ends the children of an app together with it
#else
    /// <summary>Child processes in this job die with the app, even if the app is killed, so a core can never be left running.</summary>
    static class KillJob
    {
        static readonly IntPtr job = Create();

        static IntPtr Create()
        {
            IntPtr h = CreateJobObject(IntPtr.Zero, null);
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION(); info.Basic.LimitFlags = 0x2000; // KILL_ON_JOB_CLOSE
            int len = Marshal.SizeOf(info); IntPtr p = Marshal.AllocHGlobal(len);
            try { Marshal.StructureToPtr(info, p, false); SetInformationJobObject(h, 9, p, (uint)len); } finally { Marshal.FreeHGlobal(p); }
            return h;
        }
        public static void Add(Process p) { try { AssignProcessToJobObject(job, p.Handle); } catch (InvalidOperationException) { } catch (Win32Exception) { } }

        [StructLayout(LayoutKind.Sequential)] struct BASIC { public long PerProcess, PerJob; public uint LimitFlags; public UIntPtr Min, Max; public uint Active; public UIntPtr Affinity; public uint Priority, Scheduling; }
        [StructLayout(LayoutKind.Sequential)] struct IO { public ulong a, b, c, d, e, f; }
        [StructLayout(LayoutKind.Sequential)] struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION { public BASIC Basic; public IO Io; public UIntPtr a, b, c, d; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr h, int c, IntPtr i, uint l);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
    }

#endif
    /// <summary>One running xray.exe or sing-box.exe.</summary>
    public sealed class CoreProcess : IDisposable
    {
        readonly Process p = new Process();
        readonly Queue<string> tail = new Queue<string>();
        volatile bool stopping; bool started;
        public event Action<string> Line;      // raised on a worker thread
        public event Action Exited;            // only when the process ends on its own
        public bool Running { get { try { return started && !p.HasExited; } catch (InvalidOperationException) { return false; } } }

        public static CoreProcess Start(string exe, string args, string assetDir, Action<string> onLine = null, Action onExit = null)
        {
            if (!File.Exists(exe)) throw new FileNotFoundException("A program file is missing: " + Path.GetFileName(exe) + ". Reinstall EXray to repair it.");
            var c = new CoreProcess(); if (onLine != null) c.Line += onLine; if (onExit != null) c.Exited += onExit;
            ProcessStartInfo i = c.p.StartInfo;
            i.FileName = exe; i.Arguments = args; i.UseShellExecute = false; i.CreateNoWindow = true; i.WorkingDirectory = Path.GetDirectoryName(exe);
            i.RedirectStandardOutput = i.RedirectStandardError = true; i.StandardOutputEncoding = i.StandardErrorEncoding = Encoding.UTF8;
            i.EnvironmentVariables["XRAY_LOCATION_ASSET"] = assetDir;
            // A proxy set for the whole system must not be applied to the core itself.
            foreach (string k in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy" }) i.EnvironmentVariables.Remove(k);
            c.p.EnableRaisingEvents = true;
            c.p.OutputDataReceived += (s, e) => c.OnLine(e.Data); c.p.ErrorDataReceived += (s, e) => c.OnLine(e.Data);
            c.p.Exited += (s, e) => { if (!c.stopping && c.Exited != null) c.Exited(); };
            c.p.Start(); c.started = true; KillJob.Add(c.p);
            c.p.BeginOutputReadLine(); c.p.BeginErrorReadLine();
            return c;
        }
        void OnLine(string l)
        {
            if (string.IsNullOrEmpty(l)) return;
            lock (tail) { tail.Enqueue(l); if (tail.Count > 40) tail.Dequeue(); }
            if (!stopping && Line != null) Line(l);
        }

        /// <summary>Waits until the port accepts connections. Throws with the core's own error when it stops first.</summary>
        public async Task WaitReady(int port, CancellationToken ct, int timeoutMs = 12000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                ct.ThrowIfCancellationRequested();
                if (!Running) { await Task.Delay(120); throw new CoreException(Reason()); }
                if (Net.IsListening(port)) return;
                await Task.Delay(40, ct);
            }
            throw new CoreException("The core did not start in time");
        }

        /// <summary>The last meaningful line the core printed, without its nested prefixes.</summary>
        public string Reason()
        {
            string[] l; lock (tail) l = tail.ToArray();
            string best = l.LastOrDefault(x => x.IndexOf("Failed", StringComparison.OrdinalIgnoreCase) >= 0 || x.IndexOf("FATAL", StringComparison.Ordinal) >= 0 || x.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0) ?? l.LastOrDefault();
            if (best == null) return "The core stopped without a message";
            int i = best.LastIndexOf(" > ", StringComparison.Ordinal); if (i > 0) best = best.Substring(i + 3);
            return best.Length > 400 ? best.Substring(0, 400) : best;
        }

        public void Dispose()
        {
            stopping = true;
            try { if (started && !p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch (InvalidOperationException) { } catch (Win32Exception) { }
            p.Dispose();
        }
    }

    public sealed class CoreException : Exception { public CoreException(string m) : base(m) { } }

    public static class Net
    {
        static int cursor;
#if ANDROID
        // Apps may not read the list of open ports, so it has to be tried.
        public static bool IsListening(int port)
        {
            using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) try { s.Connect(IPAddress.Loopback, port); return true; } catch (SocketException) { return false; }
        }
        static HashSet<int> Busy() { return new HashSet<int>(); }
        public const bool Phone = true; public static Func<string> Dns;
        public static string SystemDns() { return Dns == null ? "" : Dns(); }
        public static string ProcessByPort(int port) { return ""; }
#else
        public const bool Phone = false;
        static HashSet<int> Busy() { return new HashSet<int>(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(x => x.Port)); }
        public static bool IsListening(int port)
        {
            foreach (IPEndPoint e in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()) if (e.Port == port) return true;
            return false;
        }

#endif
        /// <summary>Returns the wanted port, or the next one that is free for both TCP and UDP.</summary>
        public static int FreePort(int wanted)
        {
            for (int i = 0; i < 200; i++) { int p = wanted + i * 2; if (p > 65534) p = 20000 + p % 40000; if (CanBind(p)) return p; }
            return FreePorts(1)[0];
        }
        /// <summary>Distinct free ports. A moving start avoids handing the same port to two tests that overlap.</summary>
        public static List<int> FreePorts(int count)
        {
            HashSet<int> used = Busy(); var r = new List<int>();
            for (int tries = 0; tries < 20000 && r.Count < count; tries++)
            {
                int p = 21000 + (int)((uint)Interlocked.Increment(ref cursor) % 26000);
                if (!used.Contains(p) && !r.Contains(p) && CanBind(p)) r.Add(p);
            }
            if (r.Count < count) throw new CoreException("No free network ports are left");
            return r;
        }
        static Net() { cursor = (Process.GetCurrentProcess().Id * 977) % 26000; }
        static bool CanBind(int port)
        {
            if (IsListening(port)) return false;
            try
            {
                // Not exclusive: connections still closing after a server switch must not count as "in use", or the port would drift.
                var t = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = false }; t.Start(); t.Stop();
                using (var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, port))) { }
                return true;
            }
            catch (SocketException) { return false; }
        }

#if !ANDROID
        static NetworkInterface Physical()
        {
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces().OrderBy(x => x.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1))
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                string d = (n.Description + " " + n.Name).ToLowerInvariant();
                if (d.Contains("tun") || d.Contains("tap-") || d.Contains("wireguard") || d.Contains("vmware") || d.Contains("virtualbox") || d.Contains("hyper-v") || d.Contains("wintun")) continue;
                if (n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) return n;
            }
            return null;
        }
        /// <summary>IPv4 DNS server of the real network adapter.</summary>
        public static string SystemDns()
        {
            try
            {
                NetworkInterface n = Physical(); if (n == null) return "";
                IPAddress a = n.GetIPProperties().DnsAddresses.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork); return a == null ? "" : a.ToString();
            }
            catch (NetworkInformationException) { return ""; }
        }
        public static string LanAddress()
        {
            try
            {
                NetworkInterface n = Physical(); if (n == null) return "";
                var a = n.GetIPProperties().UnicastAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork); return a == null ? "" : a.Address.ToString();
            }
            catch (NetworkInformationException) { return ""; }
        }
        public static bool HasAdapter(string name)
        {
            try { return NetworkInterface.GetAllNetworkInterfaces().Any(x => x.Name == name && x.OperationalStatus == OperationalStatus.Up); } catch (NetworkInformationException) { return false; }
        }

        // ---------- which program owns a local TCP port ----------
        [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr t, ref int size, bool order, int af, int cls, uint r);
        static Dictionary<int, int> owners = new Dictionary<int, int>(); static int ownersAt;
        static readonly Dictionary<int, string> names = new Dictionary<int, string>();
        public static string ProcessByPort(int port)
        {
            lock (names)
            {
                int pid; int now = Environment.TickCount;
                if (!owners.TryGetValue(port, out pid))
                {
                    if (unchecked(now - ownersAt) < 150 && owners.Count > 0) return "";
                    owners = ReadOwners(); ownersAt = now; names.Clear();
                    if (!owners.TryGetValue(port, out pid)) return "";
                }
                string n; if (names.TryGetValue(pid, out n)) return n;
                try { using (Process p = Process.GetProcessById(pid)) n = p.ProcessName; } catch (ArgumentException) { n = ""; } catch (InvalidOperationException) { n = ""; }
                return names[pid] = n;
            }
        }
        static Dictionary<int, int> ReadOwners()
        {
            var r = new Dictionary<int, int>(); int size = 0; GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 5, 0);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                size += 4096; IntPtr b = Marshal.AllocHGlobal(size);
                try
                {
                    if (GetExtendedTcpTable(b, ref size, false, 2, 5, 0) != 0) continue;
                    int n = Marshal.ReadInt32(b);
                    for (int i = 0; i < n; i++) { int o = 4 + i * 24, raw = Marshal.ReadInt32(b, o + 8); r[((raw & 0xff) << 8) | ((raw >> 8) & 0xff)] = Marshal.ReadInt32(b, o + 20); }
                    return r;
                }
                finally { Marshal.FreeHGlobal(b); }
            }
            return r;
        }
#endif
    }
}
