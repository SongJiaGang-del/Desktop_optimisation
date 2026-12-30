namespace Droplet;

public sealed record Win(nint H, string Title, string? Exe, string? Aumid, RECT Frame, bool Min, nint Mon) { public string Key => (Aumid ?? Exe ?? H.ToString()).ToLowerInvariant(); }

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
            Native.GetWindowThreadProcessId(h, out var pid); if (pid == me) return true; if (Native.DwmGetWindowAttribute(h, 14, out var cloak, 4) == 0 && cloak != 0) return true;
            var t = Native.TitleOf(h); if (t == "" || Native.ClassOf(h) is "Progman" or "WorkerW") return true;
            if (!ids.TryGetValue(h, out var id)) { var exe = Native.ExeOf(pid); ids[h] = id = (exe, Native.AumidOf(h) ?? Native.PackageAumid(pid) ?? (exe != null && exe.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase) ? "Microsoft.Windows.Explorer" : null)); }
            if (Native.DwmGetFrame(h, 9, out var r, 16) != 0) Native.GetWindowRect(h, out r); l.Add(new Win(h, t, id.exe, id.aumid, r, Native.IsIconic(h), Native.MonitorFromWindow(h, 2))); return true;
        }, 0);
        foreach (var k in ids.Keys.Where(k => !Native.IsWindow(k)).ToList()) ids.Remove(k);
        var f = Native.GetForegroundWindow(); f = l.Any(w => w.H == f) ? f : Native.GetAncestor(f, 3); if (l.Any(w => w.H == f)) Front = f; else if (!l.Any(w => w.H == Front && !w.Min)) Front = 0;
        All = l; var s = Front + ";" + string.Join(";", l.OrderBy(w => w.H).Select(w => $"{w.H}{w.Title}{w.Min}")); if (s != sig) { sig = s; Changed?.Invoke(); }
    }
    static bool Hit(RECT a, RECT b) => a.L < b.R && a.R > b.L && a.T < b.B && a.B > b.T;
    /// <summary>True when the front window on this monitor covers all of it: a game, a video, a presentation.</summary>
    public static bool FullScreen(Monitor m)
    {
        foreach (var w in All) { if (w.Min || !Hit(w.Frame, m.Bounds)) continue; var b = m.Bounds; return w.Frame.L <= b.L && w.Frame.T <= b.T && w.Frame.R >= b.R && w.Frame.B >= b.B; }
        return false;
    }
    public static bool Covered(Monitor m) => All.Any(w => !w.Min && w.Mon == m.Handle && (double)w.Frame.W * w.Frame.H > .9 * m.Bounds.W * m.Bounds.H);
    public static bool Touches(RECT r) => All.Any(w => !w.Min && Hit(w.Frame, r));
    public static void Activate(nint h) { if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9); if (!Native.SetForegroundWindow(h)) Native.SwitchToThisWindow(h, true); }
}
