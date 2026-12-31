namespace Droplet;

/// <summary>
/// Apps that ask for attention, usually because a message has come in. They do it by flashing their button on the taskbar. Windows tells that to
/// every shell that wants to know, even for a window that was closed to the notification area. An app stays on the list until somebody looks at it.
/// </summary>
public static class Alerts
{
    const int Most = 5, Pause = 4000;                // more would run into the middle of the top bar; ms without a flash after which a new one is a new message
    sealed class Call(AppEntry app) { public readonly AppEntry App = app; public nint H; public uint Pid; }
    static readonly List<Call> calls = []; static readonly Dictionary<AppEntry, long> ignored = [];
    /// <summary>On the interface thread: an app was added or has gone.</summary>
    public static event Action? Changed;
    public static List<AppEntry> Waiting => calls.Select(c => c.App).ToList();
    public static bool Has(AppEntry a) => calls.Any(c => c.App == a || Apps.Same(c.App, a));

    /// <summary>This window flashes. Windows says so again with every flash, about once a second.</summary>
    public static void Raise(nint h)
    {
        if (!Store.S.Alerts) return; Native.GetWindowThreadProcessId(h, out var pid); if (pid == 0 || pid == Environment.ProcessId || Front() == pid) return;
        if (calls.Find(c => c.Pid == pid) is { } old) { old.H = h; return; }
        var exe = Native.ExeOf(pid); var a = Dock.Entry(new Win(h, Native.TitleOf(h), exe, Native.AumidOf(h) ?? Native.PackageAumid(pid), default, false, 0)); if (a.Name == "" || Store.S.Muted.Contains(a.Target)) return;
        if (ignored.TryGetValue(a, out var last)) { if (Environment.TickCount64 - last < Pause) { ignored[a] = Environment.TickCount64; return; } ignored.Remove(a); }
        if (calls.Find(c => Apps.Same(c.App, a)) is { } same) { same.H = h; same.Pid = pid; return; }
        calls.Add(new Call(a) { H = h, Pid = pid }); if (calls.Count > Most) calls.RemoveAt(0); Changed?.Invoke();
    }
    static uint Front() { Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var p); return p; }
    /// <summary>Takes off the apps that are in front now, and those that are gone.</summary>
    public static void Look()
    {
        if (calls.Count == 0) return; var front = Front(); var shown = WinList.All.FirstOrDefault(w => w.H == WinList.Front && !w.Min) is { } f && front != Environment.ProcessId ? Dock.Entry(f) : null;
        if (calls.RemoveAll(c => c.Pid == front || shown != null && Apps.Same(c.App, shown) || Native.ExeOf(c.Pid) == null) > 0) Changed?.Invoke();
    }
    /// <summary>Brings the app up, if possible the very window that has the message.</summary>
    public static void Open(AppEntry a)
    {
        var c = calls.Find(x => x.App == a); Drop(a); if (c != null && Native.IsWindow(c.H) && Native.IsWindowVisible(c.H)) WinList.Activate(c.H); else TrayApps.Show(a);
    }
    /// <summary>Not now: nothing is shown until the app flashes for something new.</summary>
    public static void Drop(AppEntry a) { ignored[a] = Environment.TickCount64; if (calls.RemoveAll(c => c.App == a) > 0) Changed?.Invoke(); }
    /// <summary>Never again for this app.</summary>
    public static void Mute(AppEntry a) { Store.S.Muted.Add(a.Target); Drop(a); Store.Touch(false); }
    public static void Clear() { if (calls.Count == 0) return; calls.Clear(); Changed?.Invoke(); }
}
