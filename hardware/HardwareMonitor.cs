// The one background program for both wallpapers. ClockPusher.cs feeds the clock, this file feeds the hardware wallpaper.
// Reads load, memory, network, drives (free space and how busy they are), the Windows volume and the GPU temperature once a second and answers on http://127.0.0.1:47810/ with JSON.
// Only this PC can reach it, and it only gives out these numbers. The hardware wallpaper asks it once a second.
//   DesktopWidgets.exe            runs hidden until it is stopped, one copy only
//   DesktopWidgets.exe --once out.json   two samples, writes the answer into a file, then ends (for tests)
// Settings come from config\<COMPUTERNAME>.ini, section [Hardware]. C# 5, built by helper\build.ps1.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static class HardwareMonitor
{
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [StructLayout(LayoutKind.Sequential)] class MemStatus { public uint size = 64; public uint load; public ulong total, avail, a, b, c, d, e; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MemStatus m);
    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] static extern int NvInit();
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] static extern int NvHandle(uint i, out IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct NvUtil { public uint gpu, mem; }
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")] static extern int NvUse(IntPtr h, out NvUtil u);
    [StructLayout(LayoutKind.Sequential)] struct NvMem { public ulong total, free, used; }
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")] static extern int NvMemory(IntPtr h, out NvMem m);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")] static extern int NvTemp(IntPtr h, int sensor, out uint t);

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly object Lock = new object();
    public static int port = 47810; static string[] fixedDrives = new string[0]; static bool pickDrives = true;       // no drives in the settings: the first three fixed ones, the drive with Windows first
    static double cpu = -1, mem = -1, gpu = -1, gpuTemp = -1, vram = -1, volume = -1, down, up;
    static string drives = "{}", extra = "null";
    static readonly List<string> seen = new List<string>();      // plugged in drives, newest last
    static Mutex only;          // has to stay in a field, or the garbage collector ends it and a second copy can start
    static bool nv, winGpu; static IntPtr nvDev;

    static void Config()
    {
        string f = Path.Combine(ClockPusher.Root, @"config\" + Environment.MachineName + ".ini"); if (!File.Exists(f)) f = Path.Combine(ClockPusher.Root, @"config\default.ini");
        if (!File.Exists(f)) return;
        string sec = "";
        foreach (string raw in File.ReadAllLines(f))
        {
            string l = raw.Trim(); if (l.StartsWith("[")) { sec = l; continue; }
            int i = l.IndexOf('='); if (sec != "[Hardware]" || i < 1 || l.StartsWith(";")) continue;
            string k = l.Substring(0, i).Trim(), v = l.Substring(i + 1).Trim();
            if (k == "drives" && v.Length > 0) { fixedDrives = v.ToUpperInvariant().Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries); pickDrives = false; }
            if (k == "port") int.TryParse(v, out port);
        }
    }
    static long pi, pk, pu;
    static void Cpu()
    {
        long i, k, u; if (!GetSystemTimes(out i, out k, out u)) return;
        long all = (k - pk) + (u - pu), idle = i - pi;                // kernel time includes idle time
        if (pk != 0 && all > 0) cpu = Math.Max(0, Math.Min(100, 100.0 * (all - idle) / all));
        pi = i; pk = k; pu = u;
        var m = new MemStatus(); if (GlobalMemoryStatusEx(m)) mem = 100.0 * (m.total - m.avail) / m.total;
    }
    static void Gpu()
    {
        if (winGpu) { WindowsGpu.Read(); gpu = WindowsGpu.Load; vram = WindowsGpu.Memory; gpuTemp = WindowsGpu.Temperature; }
        if (!nv) return; NvUtil u; uint t;
        double g = NvUse(nvDev, out u) == 0 ? (double)u.gpu : -1; gpu = g < 0 || gpu < 0 ? g : gpu + (g - gpu) * 0.25;    // average over about a second, the raw value jumps
        gpuTemp = NvTemp(nvDev, 0, out t) == 0 ? (double)t : -1;
        NvMem m; vram = NvMemory(nvDev, out m) == 0 && m.total > 0 ? 100.0 * m.used / m.total : -1;
    }
    static readonly Dictionary<string, long[]> net = new Dictionary<string, long[]>(); static DateTime netTime;
    static void Net()
    {
        DateTime now = DateTime.UtcNow; double s = (now - netTime).TotalSeconds, d = 0, u = 0;
        foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var st = n.GetIPStatistics(); long[] o, c = { st.BytesReceived, st.BytesSent };
            // the busiest adapter counts. A sum would count VPN traffic twice.
            if (net.TryGetValue(n.Id, out o) && s > 0 && s < 30) { d = Math.Max(d, (c[0] - o[0]) * 8e-6 / s); u = Math.Max(u, (c[1] - o[1]) * 8e-6 / s); }
            net[n.Id] = c;
        }
        netTime = now; down = Math.Max(0, d); up = Math.Max(0, u);
    }
    static void Drives()
    {
        var sb = new StringBuilder(); var now = new Dictionary<string, double>(); var inside = new List<string>();
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            try
            {
                // external hard drives report as Fixed, sticks as Removable. Network and optical drives are left out.
                if ((d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) || !d.IsReady || d.TotalSize == 0) continue;
                string l = d.Name.Substring(0, 1).ToUpperInvariant(); now[l] = 100.0 * d.TotalFreeSpace / d.TotalSize; if (d.DriveType == DriveType.Fixed) inside.Add(l);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        if (pickDrives)         // once chosen they keep their tubes, a drive that comes later goes into the fourth one
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).Substring(0, 1).ToUpperInvariant();
            inside.Sort(delegate(string a, string b) { return a == b ? 0 : a == win ? -1 : b == win ? 1 : string.CompareOrdinal(a, b); });
            if (inside.Count > 0) { fixedDrives = inside.GetRange(0, Math.Min(3, inside.Count)).ToArray(); pickDrives = false; }
        }
        foreach (string f in fixedDrives) { double v; sb.Append(sb.Length > 0 ? "," : "").Append('"').Append(f).Append("\":").Append(now.TryGetValue(f, out v) ? N(v) : "null"); now.Remove(f); }
        string x = "null";
        lock (Lock)
        {
            seen.RemoveAll(delegate(string l) { return !now.ContainsKey(l); });
            foreach (string l in now.Keys) if (!seen.Contains(l)) seen.Add(l);
            if (seen.Count > 0) { string l = seen[seen.Count - 1]; x = "{\"letter\":\"" + l + "\",\"free\":" + N(now[l]) + "}"; }
            drives = "{" + sb + "}"; extra = x;
        }
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint mode, uint flags, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr i, int il, byte[] o, int ol, out int n, IntPtr ov);
    static readonly Dictionary<string, long[]> diskWas = new Dictionary<string, long[]>(); static string busy = "{}";
    // Active time like in the Task Manager: the part of the last second in which the drive was not idle. Asks only for Windows' own
    // counter (IOCTL_DISK_PERFORMANCE), reads nothing from the drive and needs no admin rights.
    static void Busy()
    {
        var all = new List<string>(fixedDrives); lock (Lock) if (seen.Count > 0) all.Add(seen[seen.Count - 1]);
        var sb = new StringBuilder();
        foreach (string l in all)
        {
            double v = -1; long[] was; var b = new byte[256]; int n;
            using (var h = CreateFile("\\\\.\\" + l + ":", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                if (!h.IsInvalid && DeviceIoControl(h, 0x70020, IntPtr.Zero, 0, b, b.Length, out n, IntPtr.Zero))
                {
                    long[] now = { BitConverter.ToInt64(b, 32), BitConverter.ToInt64(b, 56) };      // idle time, time of the question
                    if (diskWas.TryGetValue(l, out was) && now[1] > was[1]) v = Math.Max(0, Math.Min(100, 100.0 * (1 - (double)(now[0] - was[0]) / (now[1] - was[1]))));
                    diskWas[l] = now;
                }
                else diskWas.Remove(l);
            sb.Append(sb.Length > 0 ? "," : "").Append('"').Append(l).Append("\":").Append(N(v));
        }
        lock (Lock) busy = "{" + sb + "}";
    }
    static void Sound() { double v = -1; try { v = Volume.Read(); } finally { volume = v; } }
    static string N(double v) { return v < 0 ? "null" : v.ToString("0.##", Inv); }
    static string Json()
    {
        lock (Lock) return "{\"cpu\":" + N(cpu) + ",\"mem\":" + N(mem) + ",\"gpu\":" + N(gpu) + ",\"gpuTemp\":" + N(gpuTemp) + ",\"vram\":" + N(vram)
            + ",\"volume\":" + N(volume) + ",\"down\":" + N(down) + ",\"up\":" + N(up) + ",\"drives\":" + drives + ",\"busy\":" + busy + ",\"extra\":" + extra + ",\"battery\":" + ClockPusher.Battery + "}";
    }
    static void Every(int ms, Action a)
    {
        var t = new Thread(delegate() { while (true) { try { a(); } catch (Exception) { } Thread.Sleep(ms); } }); t.IsBackground = true; t.Start();
    }
    static void Answer(object o)
    {
        using (var c = (TcpClient)o)
        {
            try
            {
                c.ReceiveTimeout = c.SendTimeout = 2000; var s = c.GetStream(); var buf = new byte[8192]; int n = 0;
                while (n < buf.Length) { int k = s.Read(buf, n, buf.Length - n); if (k <= 0) break; n += k; if (Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n\r\n")) break; }
                string q = Encoding.ASCII.GetString(buf, 0, n);
                // a wallpaper page is a local file and has no web origin. A website asking gets nothing.
                bool web = Regex.IsMatch(q, @"\r\nOrigin:\s*https?://(?!127\.0\.0\.1[:\r]|localhost[:\r])", RegexOptions.IgnoreCase);
                bool host = Regex.IsMatch(q, @"\r\nHost:\s*(127\.0\.0\.1|localhost)(:\d+)?\r", RegexOptions.IgnoreCase);
                bool ok = !web && host && (q.StartsWith("GET ") || q.StartsWith("OPTIONS "));
                byte[] body = Encoding.UTF8.GetBytes(ok ? Json() : "{}");
                string h = "HTTP/1.1 " + (ok ? "200 OK" : "403 Forbidden") + "\r\nContent-Type: application/json\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + body.Length
                    + (ok ? "\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Private-Network: true" : "") + "\r\n\r\n";
                byte[] hb = Encoding.ASCII.GetBytes(h); s.Write(hb, 0, hb.Length); s.Write(body, 0, body.Length);
            }
            catch (IOException) { } catch (SocketException) { }
        }
    }
    static int Main(string[] args)
    {
        Config();
        bool noNv = Array.IndexOf(args, "--windows-gpu") >= 0;                       // test: the way of a PC without an NVIDIA card
        if (!noNv) try { nv = NvInit() == 0 && NvHandle(0, out nvDev) == 0; } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
        if (!nv) try { winGpu = WindowsGpu.Start(); } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
        if (args.Length > 1 && args[0] == "--once")       // may be followed by --windows-gpu
        {
            Drives(); Cpu(); Net(); Busy(); Thread.Sleep(1000); Cpu(); Net(); Busy(); Gpu(); Sound(); try { ClockPusher.Read(); } catch (IOException) { } File.WriteAllText(args[1], Json()); return 0;
        }
        bool first; only = new Mutex(true, "DesktopWidgets.HardwareMonitor" + (port == 47810 ? "" : "." + port), out first); if (!first) return 0;
        ClockPusher.Start();
        Every(1000, delegate { Cpu(); Net(); }); Every(nv ? 250 : 1000, Gpu); Every(3000, Drives); Every(1000, Busy); Every(500, Sound);
        while (true)        // a busy port or a network hiccup must not end the program, the clock depends on it too
        {
            try { var l = new TcpListener(IPAddress.Loopback, port); l.Start(); try { while (true) { var c = l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(Answer, c); } } finally { l.Stop(); } }
            catch (SocketException) { Thread.Sleep(5000); }
        }
    }
}
