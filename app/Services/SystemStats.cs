using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Droplet;

public sealed class Metric { public double Value; public double? Temp; public string Note = ""; public readonly double[] Hist = new double[40]; bool any; public void Push(double v) { Value = v; if (!any) { any = true; Array.Fill(Hist, v); } Array.Copy(Hist, 1, Hist, 0, Hist.Length - 1); Hist[^1] = v; } }

/// <summary>CPU, GPU, memory, network, battery. Sampled off the UI thread, no administrator rights needed.</summary>
public static class SystemStats
{
    public static readonly Metric Cpu = new(), Gpu = new(), Mem = new();
    public static double Down, Up; public static readonly double[] Net = new double[50];
    public static int Battery = -1; public static bool OnAc = true, Online = true, HasGpu;
    /// <summary>The programs that use the most memory. A new list each time it is read.</summary>
    public static List<(string name, string? exe, double mb)> Top = []; public static bool WantTop;
    public static event Action? Tick;
    static long idle0, busy0, at0; static readonly Dictionary<string, (long r, long w)> nets = []; static NetworkInterface[] cards = []; static nint nv; static bool nvOk; static Pdh? temp, gpuUse; static int n;

    public static void Start()
    {
        Native.GetSystemPowerStatus(out var p); ReadPower(p);
        new Thread(Run) { IsBackground = true, Name = "stats", Priority = ThreadPriority.BelowNormal }.Start();
    }
    static void ReadPower(Native.POWER p) { OnAc = p.Ac != 0; Battery = (p.Flag & 128) != 0 || p.Percent > 100 ? -1 : p.Percent; }
    static void Run()
    {
        try { nvOk = nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out nv) == 0; } catch { nvOk = false; }
        temp = Pdh.Open(@"\Thermal Zone Information(*)\Temperature"); if (!nvOk) gpuUse = Pdh.Open(@"\GPU Engine(*engtype_3D)\Utilization Percentage"); HasGpu = nvOk || gpuUse != null;
        while (true)
        {
            try { Sample(); System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Tick?.Invoke()); } catch (Exception e) { Log.Write("stats", e); Thread.Sleep(5000); }
            Thread.Sleep(App.Resting ? 5000 : 1000);
        }
    }
    /// <summary>The file of a program. Windows does not tell it for services, but a program may also run without being one, and most others are parts of Windows.</summary>
    static string? Where(string name, List<uint> ids)
    {
        foreach (var i in ids) if (Native.ExeOf(i) is { } f) return f; var s = Path.Combine(Environment.SystemDirectory, name + ".exe"); return File.Exists(s) ? s : null;
    }
    static void Sample()
    {
        Native.GetSystemTimes(out var idle, out var k, out var u); long busy = k + u, db = busy - busy0, di = idle - idle0; if (busy0 != 0 && db > 0) Cpu.Push(Math.Clamp(100.0 * (db - di) / db, 0, 100)); idle0 = idle; busy0 = busy;
        if (n % 3 == 0 && temp?.Read() is { Count: > 0 } t) { var c = t.Max(x => x.v) - 273.15; Cpu.Temp = c is > 5 and < 120 ? c : null; }
        var m = new Native.MEMSTATUS { Len = (uint)Marshal.SizeOf<Native.MEMSTATUS>() }; Native.GlobalMemoryStatusEx(ref m); double used = (m.Total - m.Avail) / 1073741824.0; Mem.Push(100.0 * (m.Total - m.Avail) / m.Total); Mem.Note = $"{used:F1} GB";
        if (nvOk) { if (nvmlDeviceGetUtilizationRates(nv, out var r) == 0) Gpu.Push(r.Gpu); if (nvmlDeviceGetTemperature(nv, 0, out var g) == 0) Gpu.Temp = g; }
        else if (gpuUse?.Read() is { } e) Gpu.Push(Math.Clamp(e.Sum(x => x.v), 0, 100));
        // The busiest adapter: summing them would count traffic twice when a VPN adapter is active.
        long now = Stopwatch.GetTimestamp(), rx = 0, tx = 0; bool up = false; double sec = (now - at0) / (double)Stopwatch.Frequency;
        if (n % 20 == 0) cards = NetworkInterface.GetAllNetworkInterfaces();   // listing adapters is slow, reading one is not
        foreach (var i in cards)
        {
            if (i.OperationalStatus != OperationalStatus.Up || i.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue; IPInterfaceStatistics s; try { s = i.GetIPStatistics(); } catch (NetworkInformationException) { continue; } long r = s.BytesReceived, w = s.BytesSent; up |= r > 0;
            if (nets.TryGetValue(i.Id, out var o) && r >= o.r && w >= o.w && r - o.r + w - o.w > rx + tx) { rx = r - o.r; tx = w - o.w; } nets[i.Id] = (r, w);
        }
        if (at0 != 0) { Down = rx / sec; Up = tx / sec; Array.Copy(Net, 1, Net, 0, Net.Length - 1); Net[^1] = Down; } at0 = now; Online = up;
        Native.GetSystemPowerStatus(out var p); ReadPower(p);
        if (WantTop && (n % 5 == 0 || Top.Count == 0))
        {
            var g = new Dictionary<string, (double mb, List<uint> ids)>();
            foreach (var pr in Process.GetProcesses()) { using (pr) try { var mb = pr.WorkingSet64 / 1048576.0; var o = g.TryGetValue(pr.ProcessName, out var x) ? x : (mb: 0, ids: []); o.ids.Add((uint)pr.Id); g[pr.ProcessName] = (o.mb + mb, o.ids); } catch { } }
            Top = g.Where(x => x.Key is not ("Memory Compression" or "svchost" or "System" or "Secure System" or "Registry" or "Idle")).OrderByDescending(x => x.Value.mb).Take(32).Select(x => (x.Key == "MsMpEng" ? "Microsoft Defender" : x.Key, Where(x.Key, x.Value.ids), x.Value.mb)).ToList();
        }
        n++;
    }
    public static string Rate(double b) => b >= 1048576 * 99.5 ? $"{b / 1048576:F0} MB/s" : b >= 1048576 ? $"{b / 1048576:F1} MB/s" : $"{b / 1024:F0} KB/s";

    [StructLayout(LayoutKind.Sequential)] struct Util { public uint Gpu, Mem; }
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out nint d);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(nint d, out Util u);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(nint d, int s, out uint t);
}

/// <summary>Reads a Windows performance counter that may have many instances.</summary>
public sealed class Pdh
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string? s, nint u, out nint q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(nint q, string p, nint u, out nint c);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(nint q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(nint c, uint f, ref uint size, out uint n, nint b);
    [StructLayout(LayoutKind.Sequential)] struct Item { public nint Name; public uint Status; public uint Pad; public double V; }
    nint q, c;
    public static Pdh? Open(string path) { var p = new Pdh(); if (PdhOpenQuery(null, 0, out p.q) != 0 || PdhAddEnglishCounter(p.q, path, 0, out p.c) != 0) return null; return PdhCollectQueryData(p.q) == 0 ? p : null; }
    public List<(string n, double v)> Read()
    {
        var l = new List<(string, double)>(); if (PdhCollectQueryData(q) != 0) return l; uint size = 0; PdhGetFormattedCounterArray(c, 0x200, ref size, out _, 0); if (size == 0) return l;
        var b = Marshal.AllocHGlobal((int)size);
        try { if (PdhGetFormattedCounterArray(c, 0x200, ref size, out var n, b) == 0) for (int i = 0; i < n; i++) { var it = Marshal.PtrToStructure<Item>(b + i * Marshal.SizeOf<Item>()); if (it.Status <= 1) l.Add((Marshal.PtrToStringUni(it.Name) ?? "", it.V)); } }
        finally { Marshal.FreeHGlobal(b); }
        return l;
    }
}
