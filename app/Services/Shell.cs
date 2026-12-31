using System.IO;
using System.Runtime.InteropServices;

namespace Droplet;

public sealed class ShellState { public int Taskbar { get; set; } public bool TaskbarHidden { get; set; } public bool IconsHidden { get; set; } }

/// <summary>
/// Hides the Windows taskbar and desktop icons, and puts them back.
/// Only shows and hides existing windows; the original state is written to disk first so that
/// a second process can restore it even if this one crashes.
/// </summary>
public static class Shell
{
    const string FileName = "shell-state.json"; static ShellState? st; static DateTime peekUntil;
    // Explorer can take a second to answer app bar calls, so they run in order on their own thread.
    // They start only once our own windows are up (the gate), otherwise a busy Explorer slows those down.
    public static readonly ManualResetEventSlim Gate = new(Environment.GetCommandLineArgs().Any(a => a is "--guard" or "--restore"));
    static readonly System.Collections.Concurrent.BlockingCollection<Action> work = Start();
    static System.Collections.Concurrent.BlockingCollection<Action> Start() { var q = new System.Collections.Concurrent.BlockingCollection<Action>(); new Thread(() => { Gate.Wait(8000); foreach (var a in q.GetConsumingEnumerable()) try { a(); } catch (Exception e) { Log.Write("shell", e); } }) { IsBackground = true, Name = "shell" }.Start(); return q; }
    public static void Later(Action a) => work.Add(a);
    /// <summary>Waits until everything queued so far has reached Explorer.</summary>
    public static void Drain() { Gate.Set(); var e = new ManualResetEventSlim(); work.Add(e.Set); e.Wait(6000); }
    public static bool Safe;                       // started with --safe: leave the shell alone
    static IEnumerable<nint> Bars() => Found().Where(h => h != TrayMenus.Stand);
    static IEnumerable<nint> Found() { for (nint h = 0; (h = Native.FindWindowEx(0, h, "Shell_TrayWnd", null)) != 0;) yield return h; for (nint h = 0; (h = Native.FindWindowEx(0, h, "Shell_SecondaryTrayWnd", null)) != 0;) yield return h; }
    /// <summary>For tests, which run without hiding anything: go through the real steps with the taskbar only, or veil and unveil it directly.</summary>
    internal static string DevBars(string v) { if (v == "apply") { Safe = false; Apply(); Drain(); } if (v == "peek") Uncover(); foreach (var h in Bars()) { if (v == "veil") Veil.Put(h); if (v == "lift") Veil.Lift(h); } return string.Join("; ", Bars().Select(Veil.State)); }
    static nint Icons()
    {
        nint view = Native.FindWindowEx(Native.FindWindow("Progman", null), 0, "SHELLDLL_DefView", null);
        for (nint w = 0; view == 0 && (w = Native.FindWindowEx(0, w, "WorkerW", null)) != 0;) view = Native.FindWindowEx(w, 0, "SHELLDLL_DefView", null);
        return view == 0 ? 0 : Native.FindWindowEx(view, 0, "SysListView32", null);
    }
    static int BarState(int? set = null)
    {
        var d = new Native.APPBARDATA { Size = Marshal.SizeOf<Native.APPBARDATA>(), Hwnd = Native.FindWindow("Shell_TrayWnd", null) }; if (set is { } v) { d.Param = v; Native.SHAppBarMessage(10, ref d); return v; }
        return (int)Native.SHAppBarMessage(4, ref d);
    }

    public static void Apply()
    {
        if (Safe) return; st ??= Store.ReadJson<ShellState>(FileName) ?? new ShellState { Taskbar = BarState() };
        bool bar = Store.S.HideTaskbar, ico = Store.S.HideIcons;
        if (bar || ico || st.TaskbarHidden || st.IconsHidden) Store.WriteJson(FileName, new ShellState { Taskbar = st.Taskbar, TaskbarHidden = bar || st.TaskbarHidden, IconsHidden = ico || st.IconsHidden });
        if (bar) { st.TaskbarHidden = true; Hide(); int want = st.Taskbar | 1; Later(() => { if ((BarState() & 1) == 0) { BarState(want); Hide(); } }); } else if (st.TaskbarHidden) { Drain(); ShowBars(st.Taskbar); st.TaskbarHidden = false; }
        if (ico) { var h = Icons(); if (h != 0 && Native.IsWindowVisible(h)) { Native.ShowWindowAsync(h, 0); st.IconsHidden = true; } } else if (st.IconsHidden) { Native.ShowWindow(Icons(), 5); st.IconsHidden = false; }
        if (st.TaskbarHidden || st.IconsHidden) Store.WriteJson(FileName, st); else Forget();
    }
    static volatile bool veiling;
    static void Hide()
    {
        foreach (var h in Bars()) if (Native.IsWindowVisible(h)) Native.ShowWindowAsync(h, 0);
        if (veiling || Bars().All(Veil.On)) return; veiling = true;
        Later(() => { try { if (st?.TaskbarHidden == true && DateTime.Now >= peekUntil) foreach (var h in Bars()) Veil.Put(h); } finally { veiling = false; } });
    }
    static void Reveal() { foreach (var h in Bars()) { Veil.Lift(h); Native.ShowWindow(h, 5); } }
    static void ShowBars(int state) { Reveal(); BarState(state); }
    static void Forget() { try { File.Delete(Path.Combine(Store.Dir, FileName)); } catch { } }

    /// <summary>Windows brings its taskbar back from time to time; this keeps it away unless the user asked for it.</summary>
    public static void Keep()
    {
        if (Safe || st?.TaskbarHidden != true) return; var f = Native.GetForegroundWindow(); var c = Native.ClassOf(f);
        if (DateTime.Now < peekUntil) return;
        if (peekUntil != default) { Native.GetCursorPos(out var p); if (c is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow" || Bars().Any(h => Native.GetWindowRect(h, out var r) && p.X >= r.L && p.X < r.R && p.Y >= r.T - 8 && p.Y < r.B)) return; peekUntil = default; }
        Hide();
    }
    static void Uncover() { peekUntil = DateTime.Now.AddSeconds(4); Drain(); Reveal(); }
    /// <summary>Shows the real taskbar for a moment, so tray icons can be reached.</summary>
    public static void Peek()
    {
        if (Safe || st?.TaskbarHidden != true) { Native.Chord(0x5B, 0x42); return; }
        Uncover(); Native.SetForegroundWindow(Native.FindWindow("Shell_TrayWnd", null)); Native.Chord(0x5B, 0x42);
    }
    /// <summary>Puts the taskbar away again if it is being shown. Returns false if it was not.</summary>
    public static bool EndPeek() { if (Safe || st?.TaskbarHidden != true || peekUntil == default) return false; peekUntil = default; Hide(); return true; }
    public static void Restore()
    {
        var s = Store.ReadJson<ShellState>(FileName);
        // Without a record there is normally nothing to do, but a taskbar that still carries our mark must never stay invisible.
        if (s == null) { foreach (var h in Bars().Where(Veil.On).ToList()) { Veil.Lift(h); Native.ShowWindow(h, 5); } return; }
        Drain(); if (s.TaskbarHidden) ShowBars(s.Taskbar); if (s.IconsHidden) { var h = Icons(); if (h != 0) Native.ShowWindow(h, 5); } Forget(); st = null;
    }
    public static void ExplorerRestarted() { if (st != null) { st.IconsHidden = false; Apply(); } }
}

/// <summary>
/// Makes a taskbar fully transparent and lets clicks through it, so that it cannot flash up in the moment between Windows showing it and us hiding it.
/// What it looked like before is written on the window itself: any later run of this program can undo it, even after a crash.
/// </summary>
public static class Veil
{
    const string Mark = "Droplet.Veil"; const long Layered = 0x80000, Through = 0x20;
    public static bool On(nint h) => Native.GetProp(h, Mark) != 0;
    public static void Put(nint h)
    {
        if (On(h)) return; long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE); byte alpha = 255; uint flags = 0;
        // Another program's colour key cannot be carried along, so such a taskbar is only hidden, not made transparent.
        if ((ex & Layered) != 0 && (!Native.GetLayeredWindowAttributes(h, out _, out alpha, out flags) || (flags & 1) != 0)) return;
        if (!Native.SetProp(h, Mark, 1 | ((ex & Layered) != 0 ? 2 : 0) | ((ex & Through) != 0 ? 4 : 0) | ((flags & 2) != 0 ? 8 : 0) | alpha << 8)) return;
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, (nint)(ex | Layered | Through)); Native.SetLayeredWindowAttributes(h, 0, 0, 2);
    }
    public static void Lift(nint h)
    {
        long m = Native.GetProp(h, Mark); if (m == 0) return; long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
        Native.SetLayeredWindowAttributes(h, 0, (m & 8) != 0 ? (byte)(m >> 8) : (byte)255, 2);
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, (nint)(ex & ~(((m & 2) == 0 ? Layered : 0) | ((m & 4) == 0 ? Through : 0)))); Native.RemoveProp(h, Mark);
    }
    internal static string State(nint h) { byte a = 255; uint f = 0; bool l = Native.GetLayeredWindowAttributes(h, out _, out a, out f); return $"{Native.ClassOf(h)} ex {Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE):X} mark {Native.GetProp(h, Mark):X} layered {l} alpha {a} visible {Native.IsWindowVisible(h)}"; }
}

/// <summary>Reserves a strip of screen so maximised windows stay clear of the top bar or the Dock.</summary>
/// <param name="edge">0 left, 1 top, 2 right, 3 bottom</param>
public sealed class AppBar(nint hwnd, uint message, uint edge = 1)
{
    bool on; int wrong; RECT want; static readonly int Size = Marshal.SizeOf<Native.APPBARDATA>();
    /// <summary>
    /// Explorer forgets reservations when monitors come and go. Compare with what it really keeps free and register again if needed.
    /// Checking the result, rather than answering its messages, avoids two bars endlessly re-registering because of each other.
    /// </summary>
    public void Verify(nint monitor)
    {
        if (!on || Shell.Safe) return; var w = Native.WorkArea(monitor); if (w.H <= 0) return; bool ok = edge switch { 0 => w.L >= want.R - 2, 1 => w.T >= want.B - 2, 2 => w.R <= want.L + 2, _ => w.B <= want.T + 2 };
        if (ok) { wrong = 0; return; } if (++wrong < 3) return; wrong = 0; Log.Write($"work area {w.L},{w.T} {w.R},{w.B}: edge {edge} missing, reserving again"); Remove(); Set(want);
    }
    public void Set(RECT r)
    {
        want = r; if (Shell.Safe && !Dev.Reserve) return; bool first = !on; on = true;
        Shell.Later(() => { var d = new Native.APPBARDATA { Size = Size, Hwnd = hwnd, Msg = message, Edge = edge, Rc = r }; if (first) Native.SHAppBarMessage(0, ref d); Native.SHAppBarMessage(2, ref d); d.Rc = r; Native.SHAppBarMessage(3, ref d); });
    }
    public void Remove() { if (!on) return; on = false; Shell.Later(() => { var d = new Native.APPBARDATA { Size = Size, Hwnd = hwnd }; Native.SHAppBarMessage(1, ref d); }); }
}

public static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool On { get { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue("Droplet") is string; } }
    public static void Set(bool on) { using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key); if (on) k.SetValue("Droplet", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("Droplet", false); }
}
