namespace Droplet;

public sealed record Win(nint H, string Title, string? Exe, string? Aumid, RECT Frame, bool Min, nint Mon, bool Fills = true) { public string Key => (Aumid ?? Exe ?? H.ToString()).ToLowerInvariant(); }

/// <summary>Open app windows in front-to-back order, and what they cover.</summary>
public static class WinList
{
    public static List<Win> All { get; private set; } = []; public static nint Front { get; private set; }
    public static event Action? Changed;
    static readonly Dictionary<nint, (string? exe, string? aumid)> ids = []; static string sig = ""; static readonly uint me = (uint)Environment.ProcessId;

    public static void Update()
    {
        var l = new List<Win>();
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h)) return true; long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE); if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
            if (Native.GetWindow(h, 4) != 0 && (ex & Native.WS_EX_APPWINDOW) == 0) return true; if ((ex & Native.WS_EX_NOACTIVATE) != 0 && (ex & Native.WS_EX_APPWINDOW) == 0) return true;
            Native.GetWindowThreadProcessId(h, out var pid); if (pid == me || (Dev.OnlyPid != 0 && pid != Dev.OnlyPid)) return true; if (Native.DwmGetWindowAttribute(h, 14, out var cloak, 4) == 0 && cloak != 0) return true;
            var t = Native.TitleOf(h); if (Native.ClassOf(h) is "Progman" or "WorkerW") return true;
            if (t == "") { if (Native.GetWindow(h, 4) != 0 || (!Native.IsIconic(h) && Native.GetWindowRect(h, out var z) && (z.W < 160 || z.H < 100))) return true; t = "（无标题窗口）"; }
            if (!ids.TryGetValue(h, out var id)) { var exe = Native.ExeOf(pid); ids[h] = id = (exe, Native.AumidOf(h) ?? Native.PackageAumid(pid) ?? (exe != null && exe.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase) ? "Microsoft.Windows.Explorer" : null)); }
            if (IsSystem(id.exe)) return true; if (Native.DwmGetFrame(h, 9, out var r, 16) != 0) Native.GetWindowRect(h, out r);
            l.Add(new Win(h, t, id.exe, id.aumid, r, Native.IsIconic(h), Native.MonitorFromWindow(h, 2), CanFill(ex, Native.GetWindowLongPtr(h, Native.GWL_STYLE), Native.IsZoomed(h), id.exe, Native.ClassOf(h)))); return true;
        }, 0);
        foreach (var k in ids.Keys.Where(k => !Native.IsWindow(k)).ToList()) ids.Remove(k);
        var f = Native.GetForegroundWindow(); f = l.Any(w => w.H == f) ? f : Native.GetAncestor(f, 3); if (l.Any(w => w.H == f)) Front = f; else if (!l.Any(w => w.H == Front && !w.Min)) Front = 0;
        All = l; var s = Front + ";" + string.Join(";", l.OrderBy(w => w.H).Select(w => $"{w.H}{w.Title}{w.Min}")); if (s != sig) { sig = s; Changed?.Invoke(); }
    }
    /// <summary>Whether a window from the list has moved, closed or been minimised since. Takes a tiny part of the time a new list takes.</summary>
    public static bool Stale()
    {
        foreach (var w in All) { if (!Native.IsWindowVisible(w.H) || Native.IsIconic(w.H) != w.Min) return true; if (!w.Min && Native.DwmGetFrame(w.H, 9, out var r, 16) == 0 && !r.Equals(w.Frame)) return true; } return false;
    }
    static bool Hit(RECT a, RECT b) => a.L < b.R && a.R > b.L && a.T < b.B && a.B > b.T;
    static bool Named(string? exe, params string[] names) => exe != null && names.Any(n => exe.EndsWith("\\" + n + ".exe", StringComparison.OrdinalIgnoreCase));
    /// <summary>Panels of Windows itself: Start, search, emoji and clipboard, notifications. Some are as large as the screen, and none is an app.</summary>
    static bool IsSystem(string? exe) => Named(exe, "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "ShellHost", "ScreenClippingHost", "LockApp");
    /// <summary>
    /// Whether covering the whole screen would mean "full screen" for this window. It does not for overlays that let clicks through, for the
    /// screenshot tool and Task View, nor for a maximised window with its normal frame: that one covers everything only while no space is reserved.
    /// </summary>
    static bool CanFill(long ex, long style, bool zoomed, string? exe, string cls)
    {
        if ((ex & 0x20) != 0 || Named(exe, "SnippingTool") || (Named(exe, "explorer") && cls is not ("CabinetWClass" or "ExploreWClass" or "ApplicationFrameWindow"))) return false;
        bool popup = (style & 0x80000000) != 0, frame = (style & 0x40000) != 0 || (style & 0xC00000) == 0xC00000; return !(zoomed && frame && !popup);
    }
    /// <summary>True when the front window on this monitor covers all of it: a game, a video, a presentation.</summary>
    public static bool FullScreen(Monitor m)
    {
        foreach (var w in All) if (!w.Min && Hit(w.Frame, m.Bounds) && !Overlay(w)) return w.Fills && Fill(w.Frame, m.Bounds);
        return false;
    }
    static bool Fill(RECT a, RECT b) => a.L <= b.L && a.T <= b.T && a.R >= b.R && a.B >= b.B;
    /// <summary>Lies over a whole screen without being an app that took it; whatever is below still counts.</summary>
    static bool Overlay(Win w) => !w.Fills && !Native.IsZoomed(w.H) && App.Mons.Any(m => Fill(w.Frame, m.Bounds));
    internal static IEnumerable<string> DevFull() => App.Mons.Select(m => $"{m.Device}: full screen {FullScreen(m)}, covered {Covered(m)}").Concat(All.Where(w => App.Mons.Any(m => Fill(w.Frame, m.Bounds))).Select(w => $"  {w.Title}: fills {w.Fills} overlay {Overlay(w)}"));
    public static bool Covered(Monitor m) => All.Any(w => !w.Min && !Overlay(w) && w.Mon == m.Handle && (double)w.Frame.W * w.Frame.H > .9 * m.Bounds.W * m.Bounds.H);
    public static bool Touches(RECT r) => All.Any(w => !w.Min && Hit(w.Frame, r) && !Overlay(w));
    // Programs running as administrator refuse ShowWindow and WM_CLOSE from an ordinary one, but accept the matching system command.
    // SetForegroundWindow claims success for them even while they stay minimised, so its answer alone is not enough.
    static void Command(nint h, int show, nint command) { if (!Native.ShowWindowAsync(h, show) && !Native.PostMessage(h, 0x112, command, 0)) Log.Write($"window refused command {command:X}: {Native.ClassOf(h)}"); }
    public static void Activate(nint h) { if (Native.IsIconic(h)) Command(h, 9, 0xF120); if (!Native.SetForegroundWindow(h)) Native.SwitchToThisWindow(h, true); }
    public static void Minimize(nint h) => Command(h, 6, 0xF020);
    public static void Close(nint h) { if (!Native.PostMessage(h, 0x10, 0, 0)) Native.PostMessage(h, 0x112, 0xF060, 0); }
}
