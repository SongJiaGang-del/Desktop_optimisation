using System.Runtime.InteropServices;

namespace Droplet;

/// <summary>Notification-area icon, so the program can always be found and closed even if its own windows are out of reach.</summary>
public static class Tray
{
    public const int Message = 0x8003;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DATA
    {
        public int Size; public nint Hwnd; public uint Id, Flags, Msg; public nint Icon; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip; public uint State, Mask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info; public uint Version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle; public uint InfoFlags; public Guid Guid; public nint BalloonIcon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint m, ref DATA d);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint ExtractIconEx(string file, int i, out nint large, out nint small, uint n);
    static nint icon; public static bool Shown { get; private set; }
    static DATA Make() => new() { Size = Marshal.SizeOf<DATA>(), Hwnd = App.Hub, Id = 1, Flags = 0x1 | 0x2 | 0x4 | 0x80, Msg = Message, Icon = icon, Tip = "水滴桌面（右键可退出）", Info = "", InfoTitle = "", Version = 4 };
    public static void Show()
    {
        if (icon == 0) { ExtractIconEx(Environment.ProcessPath!, 0, out var big, out var small, 1); icon = small != 0 ? small : big; }
        var d = Make(); Shown = Shell_NotifyIcon(0, ref d); if (Shown) Shell_NotifyIcon(4, ref d);
    }
    public static void Hide() { if (!Shown) return; var d = Make(); Shell_NotifyIcon(2, ref d); Shown = false; }
    public static void On(int e) { if (e == 0x7B) App.MainMenu(true, null); else if (e is 0x400 or 0x401) App.ShowSettings(); }
}
