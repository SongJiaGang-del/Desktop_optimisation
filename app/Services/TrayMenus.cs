using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Droplet;

/// <summary>
/// Opens the menu a program has for its own tray icon, as if that icon had been right-clicked.
/// Only Explorer knows where such a click has to be sent, and it does not tell. But programs name the place themselves when they hand
/// in their icon, and they do that again when they hear that the taskbar was started anew. So this one program is told so, while a
/// window of ours stands in front of the taskbar, notes the address and passes everything on. After a moment the window is gone again.
/// </summary>
public static class TrayMenus
{
    /// <param name="Away">Taken off the tray for the moment.</param>
    sealed record Icon(nint H, uint Id, uint Msg, uint Version, uint Pid, bool Away = false);
    static readonly List<Icon> known = [];         // newest last
    /// <summary>The stand-in, while there is one. It must not be taken for a taskbar.</summary>
    public static volatile nint Stand;

    /// <summary>A menu that a program has opened.</summary>
    /// <param name="windows">The menu, foremost part first, and what belongs to it.</param>
    /// <param name="before">What was on the screen before it.</param>
    /// <param name="Pids">The program and whoever shows the menu for it.</param>
    public sealed class Menu(List<nint> windows, HashSet<nint> before, HashSet<uint> Pids)
    {
        public nint Top => windows[0]; public bool Open => windows.Any(Native.IsWindowVisible);
        /// <summary>Whether this window is part of the menu. Submenus come later than the menu itself.</summary>
        public bool Has(nint h) => windows.Contains(h) || !before.Contains(h) && Of(h);
        /// <summary>Whether this window belongs to the program.</summary>
        public bool Of(nint h) { Native.GetWindowThreadProcessId(h, out var p); return Pids.Contains(p); }
        public bool Around(POINT p) => windows.Any(h => Native.GetWindowRect(h, out var r) && p.X >= r.L && p.X < r.R && p.Y >= r.T && p.Y < r.B);
    }
    /// <summary>Null if the program did not show a menu.</summary>
    /// <param name="late">Called if it takes a few seconds.</param>
    /// <param name="ready">Called right before the menu opens. False if the user is not waiting any more; then nothing opens.</param>
    public static async Task<Menu?> Open(IReadOnlyCollection<string> exes, Action? late = null, Func<bool>? ready = null)
    {
        var ids = Ids(exes);
        Icon? Known() { lock (known) { known.RemoveAll(i => !Native.IsWindow(i.H)); return known.LastOrDefault(i => ids.Contains(i.Pid)); } }
        for (int turn = 0; turn < 2; turn++)
        {
            var i = Known(); bool old = i != null; if (i == null) { await Listen(ids); i = Known(); }
            if (i == null) return null; if (i.Away) { late?.Invoke(); for (var w = Stopwatch.StartNew(); !There(i) && w.ElapsedMilliseconds < 5000;) await Task.Delay(100); lock (known) { known.Remove(i); known.Add(i = i with { Away = false }); } }
            if (ready?.Invoke() == false) return null; var before = Seen(ids); Click(i); for (var w = Stopwatch.StartNew(); w.ElapsedMilliseconds < 3500;) { await Task.Delay(40); if (New() is { Count: > 0 } l) { await Front(i, l[0]); if (New() is { Count: > 0 } all) l = all; return new Menu(l, before.Select(x => x.Item1).ToHashSet(), [.. ids, .. l.Select(Pid)]); } }
            // Something else may have come up at the same moment. It only counts if the program itself shows nothing.
            List<nint> New() { var n = Seen(ids).Except(before).Select(x => x.Item1).ToList(); return n.Where(h => ids.Contains(Pid(h))).ToList() is { Count: > 0 } own ? own : n; }
            lock (known) known.Remove(i); if (!old) return null;   // the address may have changed since it was noted
        }
        return null;
    }
    static uint Pid(nint h) { Native.GetWindowThreadProcessId(h, out var p); return p; }
    public static bool Runs(IReadOnlyCollection<string> exes) => Ids(exes).Count > 0;
    static HashSet<uint> Ids(IReadOnlyCollection<string> exes)
    {
        var ids = new HashSet<uint>(); int session = Process.GetCurrentProcess().SessionId; foreach (var p in Process.GetProcesses()) using (p) if (p.SessionId == session && p.Id != Environment.ProcessId && Native.ExeOf((uint)p.Id) is { } e && exes.Contains(e, StringComparer.OrdinalIgnoreCase)) ids.Add((uint)p.Id); return ids;
    }
    static Task Listen(HashSet<uint> ids) { var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); Shell.Later(() => { try { Learn(ids); } finally { t.TrySetResult(); } }); return t.Task; }
    /// <summary>All windows on the screen that are not ours, to notice a new one. Those of the program count as new when they moved, because some keep one window for their menu.</summary>
    static HashSet<(nint, RECT)> Seen(HashSet<uint> ids)
    {
        var o = new HashSet<(nint, RECT)>(); Native.EnumWindows((h, _) => { if (Native.IsWindowVisible(h) && Native.GetWindowRect(h, out var r) && r.W > 20 && r.H > 20 && (Native.DwmGetWindowAttribute(h, 14, out var cloak, 4) != 0 || cloak == 0)) { Native.GetWindowThreadProcessId(h, out var p); if (p != Environment.ProcessId) o.Add((h, ids.Contains(p) ? r : default)); } return true; }, 0); return o;
    }
    /// <summary>A menu goes away when it loses the front, so it has to have it. Most programs see to that themselves, a moment after showing it.</summary>
    static async Task Front(Icon i, nint menu)
    {
        await Task.Delay(200); Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var by); Native.GetWindowThreadProcessId(menu, out var of); if (by == Environment.ProcessId && of == i.Pid) Native.SetForegroundWindow(Native.ClassOf(menu) == "#32768" ? i.H : menu);
    }
    static bool There(Icon i) => There(i.H, i.Id, default);
    static bool There(nint h, uint id, Guid guid) { var n = new NAME { Size = Marshal.SizeOf<NAME>(), H = h, Id = id, Guid = guid }; return Shell_NotifyIconGetRect(ref n, out _) == 0; }
    /// <summary>Which of these programs have an icon on the tray right now.</summary>
    /// <param name="programs">The file, its processes, and the numbers or ids of the icons it has ever shown.</param>
    public static HashSet<string> Present(IEnumerable<(string exe, HashSet<uint> ids, List<(uint id, Guid guid)> icons)> programs)
    {
        // An icon belongs to a window, which may be of the kind that never shows (below -3).
        var all = new List<(nint h, uint pid)>(); void Add(nint h) { Native.GetWindowThreadProcessId(h, out var p); all.Add((h, p)); } Native.EnumWindows((h, _) => { Add(h); return true; }, 0); for (nint h = 0; (h = Native.FindWindowEx(-3, h, null, null)) != 0;) Add(h);
        return programs.Where(x => x.icons.Distinct().Any(i => i.guid != default ? There(0, 0, i.guid) : all.Any(w => x.ids.Contains(w.pid) && Numbers(i.id).Any(n => There(w.h, n, default))))).Select(x => x.exe).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
    /// <summary>For some programs, such as the Task Manager, Windows did not note the number. It is a small one then.</summary>
    static IEnumerable<uint> Numbers(uint id) => id == uint.MaxValue ? Enumerable.Range(0, 16).Select(n => (uint)n) : [id];
    /// <summary>The same messages in the same order as from the taskbar. How they are packed depends on the version the program asked for.</summary>
    static void Click(Icon i)
    {
        AllowSetForegroundWindow(i.Pid); Native.GetCursorPos(out var p); bool four = i.Version >= 4; nint w = four ? (p.X & 0xFFFF) | p.Y << 16 : (nint)i.Id; void Send(uint m) => SendNotifyMessage(i.H, i.Msg, w, four ? (nint)(m | i.Id << 16) : (nint)m);
        Send(0x204); Send(0x205); if (i.Version >= 3) Send(0x7B);
    }

    // ---- Standing in for the taskbar ----
    static nint real; static long heard; static bool gone; static HashSet<uint> asked = [];
    /// <summary>Runs on the thread that talks to Explorer, so none of our own calls to the taskbar can end up here.</summary>
    static unsafe void Learn(HashSet<uint> ids)
    {
        real = Native.FindWindow("Shell_TrayWnd", null); if (real == 0) return; asked = ids; heard = 0; gone = false; nint me = GetModuleHandle(0);
        fixed (char* name = "Shell_TrayWnd") { var c = new CLASS { Size = sizeof(CLASS), Proc = &Proc, Instance = me, Name = name }; RegisterClassEx(&c); }   // stays registered; a second time does nothing
        var h = CreateWindowEx(0x08000088, "Shell_TrayWnd", null, 0x80000000, 0, 0, 0, 0, 0, 0, me, 0); if (h == 0) { Log.Write($"tray stand-in: error {Marshal.GetLastWin32Error()}"); return; }
        try
        {
            Stand = h; ChangeWindowMessageFilterEx(h, 0x4A, 1, 0); Native.SetWindowPos(h, -1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE); if (Native.FindWindow("Shell_TrayWnd", null) != h) { Log.Write("tray stand-in: the taskbar stayed in front"); return; }
            uint again = Native.RegisterWindowMessage("TaskbarCreated"); Native.EnumWindows((w, _) => { Native.GetWindowThreadProcessId(w, out var p); if (ids.Contains(p)) Native.PostMessage(w, again, 0, 0); return true; }, 0);
            // The version comes in a message of its own, right after the icon.
            var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 1500 && (heard == 0 || Stopwatch.GetElapsedTime(heard).TotalMilliseconds < (gone ? 300 : 90))) { while (PeekMessage(out var m, 0, 0, 0, 1)) DispatchMessage(m); MsgWaitForMultipleObjectsEx(0, 0, 20, 0x4FF, 4); }
        }
        finally { DestroyWindow(h); Stand = 0; }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static unsafe nint Proc(nint h, uint msg, nint w, nint l)
    {
        try
        {
            if (msg != 0x4A) return DefWindowProc(h, msg, w, l); var c = (COPY*)l; bool icon = c->Kind == 1 && c->Size >= 32; nint Pass(nint what) => Native.SendMessageTimeout(real, 0x4A, w, what, 2, 3000, out var r) == 0 ? 0 : r; if (!icon) return Pass(l);
            // A number, what to do (0 add, 1 change, 2 remove, 4 set version), then the icon's data in its 32-bit form.
            var d = (uint*)c->Data; uint what = d[1], id = d[4], flags = d[5]; nint owner = (nint)(int)d[3]; var r = Pass(l);
            if (what == 0 && r == 0) { var copy = new Span<byte>(c->Data, (int)c->Size).ToArray(); fixed (byte* b = copy) { ((uint*)b)[1] = 1; var again = *c; again.Data = b; r = Pass((nint)(&again)); } }   // it never left, so it is changed instead of added
            Native.GetWindowThreadProcessId(owner, out var pid); lock (known)
            {
                int at = known.FindIndex(i => i.H == owner && i.Id == id); var was = at >= 0 ? known[at] : null; if (at >= 0) known.RemoveAt(at); bool hidden = (flags & 8) != 0 && c->Size >= 296 && (d[73] & 1) != 0 && (d[72] & 1) != 0;
                // Some, such as Steam, take their icon away first and bring it back seconds later. They name the place then too, but show no menu until it is back.
                if ((what is 0 or 1 || what == 2 && asked.Contains(pid)) && (flags & 1) != 0 && !hidden) known.Add(new Icon(owner, id, d[6], was?.Version ?? 0, pid, what == 2)); else if (what == 4 && was != null && c->Size >= 812) known.Add(was with { Version = d[202] }); else if (what != 2 && was != null) known.Insert(at, was);
            }
            if (asked.Contains(pid)) { heard = Stopwatch.GetTimestamp(); gone = what == 2; } return r;
        }
        catch (Exception e) { Log.Write("tray stand-in", e); return 0; }
    }
    /// <summary>For tests: only asks where the icons are, without opening a menu.</summary>
    internal static async Task<string> DevAsk(IReadOnlyCollection<string> exes) { var ids = Ids(exes); var t = Stopwatch.StartNew(); await Listen(ids); lock (known) return $"{t.ElapsedMilliseconds} ms " + string.Join(", ", known.Where(i => ids.Contains(i.Pid)).Select(i => $"{i.H:X} id {i.Id} msg {i.Msg:X} v{i.Version} {Native.ClassOf(i.H)}")); }
    internal static string Dev() { lock (known) return string.Join(" | ", known.Select(i => $"{System.IO.Path.GetFileName(Native.ExeOf(i.Pid))} {i.H:X} id {i.Id} msg {i.Msg:X} v{i.Version}")); }

    [StructLayout(LayoutKind.Sequential)] unsafe struct COPY { public nint Kind; public uint Size; public void* Data; }
    [StructLayout(LayoutKind.Sequential)] unsafe struct CLASS { public int Size; public uint Style; public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> Proc; public int A, B; public nint Instance, Icon, Cursor, Back; public char* Menu, Name; public nint Small; }
    [StructLayout(LayoutKind.Sequential)] struct NAME { public int Size; public nint H; public uint Id; public Guid Guid; }
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref NAME n, out RECT r);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public nint H; public uint M; public nint W, L; public uint Time; public POINT P; public uint Pad; }
    [DllImport("user32.dll", EntryPoint = "RegisterClassExW")] static extern unsafe ushort RegisterClassEx(CLASS* c);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint CreateWindowEx(uint ex, string cls, string? name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint p);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] static extern nint DefWindowProc(nint h, uint m, nint w, nint l);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] static extern bool PeekMessage(out MSG m, nint h, uint a, uint b, uint remove);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] static extern nint DispatchMessage(in MSG m);
    [DllImport("user32.dll")] static extern uint MsgWaitForMultipleObjectsEx(uint n, nint handles, uint ms, uint mask, uint f);
    [DllImport("user32.dll", EntryPoint = "SendNotifyMessageW")] static extern bool SendNotifyMessage(nint h, uint m, nint w, nint l);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(nint h, uint m, uint action, nint info);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW")] static extern nint GetModuleHandle(nint name);
}
