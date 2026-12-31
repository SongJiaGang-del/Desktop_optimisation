using System.Windows;
using System.Windows.Input;

namespace Droplet;

/// <summary>
/// A widget or a large folder that is being dragged, maybe to another screen. Every screen has a window of its own, so at the border it leaves
/// one window and comes up in the next. The window where it was picked up keeps the mouse until the end.
/// </summary>
public sealed class Haul
{
    public static Haul? Now { get; private set; }
    readonly DesktopLayer from; DesktopLayer at; readonly Vector grab; readonly string? widget; readonly Zone? zone;
    Haul(DesktopLayer from, Vector grab, string? widget, Zone? zone) { this.from = at = from; this.grab = grab; this.widget = widget; this.zone = zone; }

    /// <param name="grab">Where it is held, from its top left corner.</param>
    public static void Start(DesktopLayer from, Vector grab, string? widget, Zone? zone) { Now = new Haul(from, grab, widget, zone); Mouse.Capture(from); Now.Move(); }
    /// <summary>The pointer has moved.</summary>
    public void Move() { if (App.Pointer() is { } p) To(p.on, p.at); }
    /// <param name="p">Where the pointer is on that screen.</param>
    internal void To(Monitor m, Point p)
    {
        if (m != at.Mon) { var was = at; at = App.Layer(m); if (widget != null) Store.S.Places[widget].Screen = App.Mark(m); else zone!.Screen = App.Mark(m); was.LetGo(); }
        if (widget != null) at.Carry(widget, p - grab); else at.Zones.Carry(zone!, p - grab);
    }
    /// <summary>For tests: the same steps without the mouse. What (a widget or the number of a folder), the number of the screen, and where on it.</summary>
    internal static async Task<string> DevRun(string what, int screen, Point to)
    {
        var z = int.TryParse(what, out var n) ? Store.S.Zones[n] : null; var home = App.Home(z != null ? z.Screen : Store.S.Places[what].Screen); var m = App.Mons[screen]; var start = z != null ? new Point(z.X, z.Y) : new Point(home.Width / 2, 300); var t = System.Diagnostics.Stopwatch.StartNew(); double slowest = 0;
        Now = new Haul(App.Layer(home), new Vector(40, 20), z == null ? what : null, z); for (int i = 1; i <= 24; i++) { double k = i / 12.0; double at = t.Elapsed.TotalMilliseconds; if (i <= 12 && m != home) Now.To(home, new Point(start.X + (home.Width / 2 - start.X) * k, start.Y)); else Now.To(m, new Point(to.X + 40 - (24 - i) * 6, to.Y + 20)); slowest = Math.Max(slowest, t.Elapsed.TotalMilliseconds - at); await Task.Delay(16); }
        Finish(); return $"{what} to screen {screen}: slowest step {slowest:F0} ms";
    }
    /// <summary>It stays where it is now.</summary>
    public static void Finish()
    {
        if (Now is not { } h) return; Now = null; if (h.from.IsMouseCaptured) h.from.ReleaseMouseCapture(); if (h.zone != null) h.at.Zones.Put(h.zone); else { h.at.LetGo(); Store.Touch(); }
    }
}
