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
    static IEnumerable<nint> Bars() { for (nint h = 0; (h = Native.FindWindowEx(0, h, "Shell_TrayWnd", null)) != 0;) yield return h; for (nint h = 0; (h = Native.FindWindowEx(0, h, "Shell_SecondaryTrayWnd", null)) != 0;) yield return h; }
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
        if (bar) { st.TaskbarHidden = true; Hide(); int want = st.Taskbar | 1; Later(() => { if ((BarState() & 1) == 0) { BarState(want); Hide(); } }); } else if (st.TaskbarHidden) { ShowBars(st.Taskbar); st.TaskbarHidden = false; }
        if (ico) { var h = Icons(); if (h != 0 && Native.IsWindowVisible(h)) { Native.ShowWindowAsync(h, 0); st.IconsHidden = true; } } else if (st.IconsHidden) { Native.ShowWindow(Icons(), 5); st.IconsHidden = false; }
        if (st.TaskbarHidden || st.IconsHidden) Store.WriteJson(FileName, st); else Forget();
    }
    static void Hide() { foreach (var h in Bars()) if (Native.IsWindowVisible(h)) Native.ShowWindowAsync(h, 0); }
    static void ShowBars(int state) { foreach (var h in Bars()) Native.ShowWindow(h, 5); BarState(state); }
    static void Forget() { try { File.Delete(Path.Combine(Store.Dir, FileName)); } catch { } }

    /// <summary>Windows brings its taskbar back from time to time; this keeps it away unless the user asked for it.</summary>
    public static void Keep()
    {
        if (Safe || st?.TaskbarHidden != true) return; var f = Native.GetForegroundWindow(); var c = Native.ClassOf(f);
        if (DateTime.Now < peekUntil) return;
        if (peekUntil != default) { Native.GetCursorPos(out var p); if (c is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow" || Bars().Any(h => Native.GetWindowRect(h, out var r) && p.X >= r.L && p.X < r.R && p.Y >= r.T - 8 && p.Y < r.B)) return; peekUntil = default; }
        Hide();
    }
    /// <summary>Shows the real taskbar for a moment, so tray icons can be reached.</summary>
    public static void Peek()
    {
        if (Safe || st?.TaskbarHidden != true) { Native.Chord(0x5B, 0x42); return; }
        peekUntil = DateTime.Now.AddSeconds(4); foreach (var h in Bars()) Native.ShowWindow(h, 5); Native.SetForegroundWindow(Native.FindWindow("Shell_TrayWnd", null)); Native.Chord(0x5B, 0x42);
    }
    public static void Restore()
    {
        var s = Store.ReadJson<ShellState>(FileName); if (s == null) return;
        Drain(); if (s.TaskbarHidden) ShowBars(s.Taskbar); if (s.IconsHidden) { var h = Icons(); if (h != 0) Native.ShowWindow(h, 5); } Forget(); st = null;
    }
    public static void ExplorerRestarted() { if (st != null) { st.IconsHidden = false; Apply(); } }
}

/// <summary>Reserves a strip of screen so maximised windows stay clear of the top bar or the Dock.</summary>
public sealed class AppBar(nint hwnd, uint message, bool bottom = false)
{
    bool on; int wrong; RECT want; static readonly int Size = Marshal.SizeOf<Native.APPBARDATA>();
    /// <summary>
    /// Explorer forgets reservations when monitors come and go. Compare with what it really keeps free and register again if needed.
    /// Checking the result, rather than answering its messages, avoids two bars endlessly re-registering because of each other.
    /// </summary>
    public void Verify(nint monitor)
    {
        if (!on || Shell.Safe) return; var w = Native.WorkArea(monitor); if (w.H <= 0) return; bool ok = bottom ? w.B <= want.T + 2 : w.T >= want.B - 2;
        if (ok) { wrong = 0; return; } if (++wrong < 3) return; wrong = 0; Log.Write($"work area {w.T}-{w.B}, reserving again"); Remove(); Set(want);
    }
    public void Set(RECT r)
    {
        want = r; if (Shell.Safe) return; bool first = !on; on = true;
        Shell.Later(() => { var d = new Native.APPBARDATA { Size = Size, Hwnd = hwnd, Msg = message, Edge = bottom ? 3u : 1u, Rc = r }; if (first) Native.SHAppBarMessage(0, ref d); Native.SHAppBarMessage(2, ref d); d.Rc = r; Native.SHAppBarMessage(3, ref d); });
    }
    public void Remove() { if (!on) return; on = false; Shell.Later(() => { var d = new Native.APPBARDATA { Size = Size, Hwnd = hwnd }; Native.SHAppBarMessage(1, ref d); }); }
}

public static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool On { get { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue("Droplet") is string; } }
    public static void Set(bool on) { using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key); if (on) k.SetValue("Droplet", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("Droplet", false); }
}
