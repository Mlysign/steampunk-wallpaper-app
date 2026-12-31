// Graphics card values from Windows itself, for AMD, Intel and anything else that has no nvml.dll. Same sources as the Task Manager, no admin rights.
// Usage: performance counters "GPU Engine", summed up per engine over all programs, the busiest engine counts. Memory: "GPU Adapter Memory".
// Size of the memory and temperature: the graphics kernel (D3DKMT). With several cards the one with the most memory of its own counts. C# 5.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

static class WindowsGpu
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
    [StructLayout(LayoutKind.Sequential)] struct Item { public IntPtr name; public uint status; public double value; }        // 8 + 4 + 4 empty + 8
    [StructLayout(LayoutKind.Sequential)] struct Adapter { public uint handle, luidLow; public int luidHigh; public uint sources; public int move; }
    [StructLayout(LayoutKind.Sequential)] struct Adapters { public uint count; public IntPtr list; }
    [StructLayout(LayoutKind.Sequential)] struct Query { public uint handle, type; public IntPtr data; public uint size; }
    [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref Adapters a);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Query q);

    static IntPtr query, engines, own, shared; static uint card; static string luid = ""; static double size, sharedSize; static bool useShared;
    public static double Load = -1, Memory = -1, Temperature = -1;

    static byte[] Ask(uint handle, uint type, int length)
    {
        IntPtr p = Marshal.AllocHGlobal(length);
        try
        {
            for (int i = 0; i < length; i++) Marshal.WriteByte(p, i, 0);
            var q = new Query { handle = handle, type = type, data = p, size = (uint)length }; if (D3DKMTQueryAdapterInfo(ref q) != 0) return null;
            var b = new byte[length]; Marshal.Copy(p, b, 0, length); return b;
        }
        finally { Marshal.FreeHGlobal(p); }
    }
    /// false: this PC has no card that Windows can report on
    public static bool Start()
    {
        int each = Marshal.SizeOf(typeof(Adapter)); IntPtr list = Marshal.AllocHGlobal(each * 32);
        try
        {
            var a = new Adapters { count = 32, list = list }; if (D3DKMTEnumAdapters2(ref a) != 0) return false; double best = -1;
            for (int i = 0; i < a.count; i++)
            {
                var ad = (Adapter)Marshal.PtrToStructure(new IntPtr(list.ToInt64() + i * each), typeof(Adapter));
                byte[] kind = Ask(ad.handle, 15, 4), mem = Ask(ad.handle, 3, 24); if (mem == null || kind != null && (kind[0] & 4) != 0) continue;       // 15: kind of adapter, bit 2 = drawn by the processor. 3: memory sizes
                double d = BitConverter.ToUInt64(mem, 0), s = BitConverter.ToUInt64(mem, 16); if (d <= best) continue;
                best = d; card = ad.handle; size = d; sharedSize = s; luid = string.Format("luid_0x{0:X8}_0x{1:X8}", ad.luidHigh, ad.luidLow);
            }
            if (best < 0) return false; useShared = size < 768e6;                  // graphics inside the processor use the memory of the PC
        }
        finally { Marshal.FreeHGlobal(list); }
        if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return false;
        PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out engines);
        PdhAddEnglishCounter(query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out own); PdhAddEnglishCounter(query, @"\GPU Adapter Memory(*)\Shared Usage", IntPtr.Zero, out shared);
        PdhCollectQueryData(query); return true;
    }
    static List<KeyValuePair<string, double>> Values(IntPtr counter)
    {
        var r = new List<KeyValuePair<string, double>>(); if (counter == IntPtr.Zero) return r; uint bytes = 0, n;
        if (PdhGetFormattedCounterArray(counter, 0x8200, ref bytes, out n, IntPtr.Zero) != 0x800007D2 || bytes == 0) return r;               // double, not capped at 100. The first call only asks for the size
        IntPtr p = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (PdhGetFormattedCounterArray(counter, 0x8200, ref bytes, out n, p) != 0) return r; int each = Marshal.SizeOf(typeof(Item));
            for (int i = 0; i < n; i++) { var it = (Item)Marshal.PtrToStructure(new IntPtr(p.ToInt64() + i * each), typeof(Item)); if (it.status <= 1) r.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(it.name), it.value)); }
            return r;
        }
        finally { Marshal.FreeHGlobal(p); }
    }
    static readonly Regex Engine = new Regex(@"phys_\d+_eng_\d+");
    /// Once a second. The counters need two readings, so the first call after Start may give nothing.
    public static void Read()
    {
        if (PdhCollectQueryData(query) != 0) { Load = Memory = -1; return; }
        var sum = new Dictionary<string, double>(); double most = -1;
        foreach (var v in Values(engines))
        {
            if (v.Key.IndexOf(luid, StringComparison.OrdinalIgnoreCase) < 0) continue; string e = Engine.Match(v.Key).Value; double was; sum.TryGetValue(e, out was); sum[e] = was + v.Value; most = Math.Max(most, sum[e]);
        }
        Load = most < 0 ? -1 : Math.Min(100, most);
        double used = -1; foreach (var v in Values(useShared ? shared : own)) if (v.Key.IndexOf(luid, StringComparison.OrdinalIgnoreCase) >= 0) used = Math.Max(used, 0) + v.Value;
        double all = useShared ? sharedSize : size; Memory = used < 0 || all <= 0 ? -1 : Math.Min(100, 100 * used / all);
        byte[] perf = Ask(card, 62, 64); double t = perf == null ? 0 : BitConverter.ToUInt32(perf, 56) / 10.0; Temperature = t > 0 && t < 150 ? t : -1;             // tenths of a degree, 0 = the driver does not say
    }
}
