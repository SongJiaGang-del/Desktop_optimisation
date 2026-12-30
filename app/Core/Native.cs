using System.Runtime.InteropServices;
using System.Text;

namespace Droplet;

[StructLayout(LayoutKind.Sequential)]
public struct RECT
{
    public int L, T, R, B;
    public readonly int W => R - L;
    public readonly int H => B - T;
    public RECT(int l, int t, int r, int b) { L = l; T = t; R = r; B = b; }
}
[StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

/// <summary>Win32 calls, grouped by what they are used for.</summary>
public static unsafe class Native
{
    public delegate bool EnumProc(nint h, nint l);

    // Windows
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, nint l);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(nint p, EnumProc cb, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindow(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindowEx(nint parent, nint after, string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(nint h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint h);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(nint h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] public static extern void SwitchToThisWindow(nint h, bool alt);
    [DllImport("user32.dll")] public static extern nint GetAncestor(nint h, uint f);
    [DllImport("user32.dll")] public static extern nint GetWindow(nint h, uint c);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint h, int c);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(nint h, int c);
    [DllImport("user32.dll")] public static extern bool PostMessage(nint h, uint m, nint w, nint l);
    [DllImport("user32.dll")] public static extern nint SendMessageTimeout(nint h, uint m, nint w, nint l, uint f, uint ms, out nint r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint f);
    [DllImport("user32.dll")] public static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32.dll")] public static extern nint SetWindowLongPtr(nint h, int i, nint v);
    [DllImport("user32.dll")] public static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint f);
    [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SetProp(nint h, string name, nint v);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint GetProp(nint h, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint RemoveProp(nint h, string name);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern uint GetDoubleClickTime();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string s);
    [DllImport("user32.dll")] public static extern bool RegisterShellHookWindow(nint h);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(nint h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(nint h, int id);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint f, nint x);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(nint h, int a, out int v, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] public static extern int DwmGetFrame(nint h, int a, out RECT v, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(nint h, int a, ref int v, int size);
    [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int L, R, T, B; }
    [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(nint h, ref MARGINS m);

    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20, GWLP_OWNER = -8;
    public const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

    public static string ClassOf(nint h) { var s = new StringBuilder(256); _ = GetClassName(h, s, 256); return s.ToString(); }
    public static string TitleOf(nint h) { var s = new StringBuilder(512); _ = GetWindowText(h, s, 512); return s.ToString(); }
    public static void Chord(params byte[] keys)
    {
        foreach (var k in keys) keybd_event(k, 0, 0, 0);
        foreach (var k in keys.Reverse()) keybd_event(k, 0, 2, 0);
    }

    // Monitors
    delegate bool MonProc(nint m, nint dc, ref RECT r, nint l);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonProc cb, nint l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX { public int Size; public RECT Mon, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(nint m, ref MONITORINFOEX i);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint m, int t, out uint x, out uint y);
    [DllImport("user32.dll")] public static extern nint MonitorFromWindow(nint h, uint f);

    /// <summary>The part of a monitor that maximised windows may use right now.</summary>
    public static RECT WorkArea(nint m) { var i = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() }; return GetMonitorInfo(m, ref i) ? i.Work : default; }
    public static List<Monitor> Monitors()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(0, 0, (nint m, nint dc, ref RECT r, nint l) =>
        {
            var i = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() };
            GetMonitorInfo(m, ref i);
            uint dpi = 96; try { _ = GetDpiForMonitor(m, 0, out dpi, out _); } catch { }
            list.Add(new Monitor(m, i.Mon, dpi / 96.0, (i.Flags & 1) != 0, i.Device));
            return true;
        }, 0);
        return list.OrderByDescending(m => m.Primary).ToList();
    }

    // App bar and taskbar
    [StructLayout(LayoutKind.Sequential)] public struct APPBARDATA { public int Size; public nint Hwnd; public uint Msg, Edge; public RECT Rc; public nint Param; }
    [DllImport("shell32.dll")] public static extern nint SHAppBarMessage(uint m, ref APPBARDATA d);

    // Machine state
    [StructLayout(LayoutKind.Sequential)] public struct MEMSTATUS { public uint Len, Load; public ulong Total, Avail, PageT, PageA, VirtT, VirtA, Ext; }
    [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MEMSTATUS m);
    [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [StructLayout(LayoutKind.Sequential)] public struct POWER { public byte Ac, Flag, Percent, Saver; public int Left, FullTime; }
    [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out POWER p);
    [DllImport("kernel32.dll")] static extern nint OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(nint h, uint f, StringBuilder s, ref int n);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(nint h, ref int n, StringBuilder s);
    /// <summary>Identity of a store app, or null for ordinary programs.</summary>
    public static string? PackageAumid(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid); if (h == 0) return null;
        try { int n = 512; var s = new StringBuilder(n); return GetApplicationUserModelId(h, ref n, s) == 0 ? s.ToString() : null; } finally { CloseHandle(h); }
    }
    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int s);

    public static string? ExeOf(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid); if (h == 0) return null;
        try { var s = new StringBuilder(1024); int n = 1024; return QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : null; }
        finally { CloseHandle(h); }
    }

    // Shell items: icons and app identity
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int X, Y; }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE s, int f, out nint bmp); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string p, nint bc, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? f);
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, W, H, Stride; public ushort Planes, Bpp; public nint Bits; }
    [DllImport("gdi32.dll")] static extern int GetObject(nint h, int n, out BITMAP b);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint h);

    /// <summary>Premultiplied BGRA pixels of a shell item's icon, top row first.</summary>
    public static byte[]? ShellIcon(string path, int px, out int w, out int h)
    {
        w = h = 0;
        try
        {
            if (SHCreateItemFromParsingName(path, 0, typeof(IShellItemImageFactory).GUID, out var f) != 0 || f == null) return null;
            int hr = f.GetImage(new SIZE { X = px, Y = px }, 0x4, out var bmp); Marshal.ReleaseComObject(f);
            if (hr != 0 || bmp == 0) return null;
            try
            {
                GetObject(bmp, sizeof(BITMAP), out var b); if (b.Bits == 0 || b.Bpp != 32) return null;
                w = b.W; h = Math.Abs(b.H); var o = new byte[w * h * 4];
                for (int y = 0; y < h; y++) Marshal.Copy(b.Bits + (h - 1 - y) * b.Stride, o, y * w * 4, w * 4);
                return o;
            }
            finally { DeleteObject(bmp); }
        }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PKEY { public Guid Id; public int Pid; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort Vt, A, B, C; public nint P, Q; }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { void GetCount(out uint n); void GetAt(uint i, out PKEY k); [PreserveSig] int GetValue(in PKEY k, out PROPVARIANT v); }
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(nint h, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? s);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);
    static readonly PKEY AppId = new() { Id = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 5 };

    public static string? AumidOf(nint h)
    {
        try
        {
            if (SHGetPropertyStoreForWindow(h, typeof(IPropertyStore).GUID, out var s) != 0 || s == null) return null;
            string? r = null;
            if (s.GetValue(AppId, out var v) == 0) { if (v.Vt == 31) r = Marshal.PtrToStringUni(v.P); PropVariantClear(ref v); }
            Marshal.ReleaseComObject(s); return string.IsNullOrEmpty(r) ? null : r;
        }
        catch { return null; }
    }
}

public sealed record Monitor(nint Handle, RECT Bounds, double Scale, bool Primary, string Device)
{
    public double Width => Bounds.W / Scale;
    public double Height => Bounds.H / Scale;
}
