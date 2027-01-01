using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Droplet;

/// <summary>Clock, widgets and the large folders. Sits above the wallpaper and below every app window. The clock is only on the main monitor; the others show what was dragged there.</summary>
public sealed class DesktopLayer : SceneWindow
{
    const double Gap = 14, Top0 = 46; internal const double Edge = 26;
    public readonly ZoneBoard Zones; readonly List<Widget> widgets = []; readonly List<Panel> gone = []; readonly bool main; readonly TextBlock date; readonly ClockGlyph glyph = new(); readonly DropShadowEffect halo; internal DropShadowEffect Halo => halo; readonly DispatcherTimer clock = new(DispatcherPriority.Normal); string? hauled; bool arranging, queued, bare;

    public DesktopLayer(Monitor m, Theme t) : base(m, t, m.Bounds, floats: false)
    {
        main = m.Primary; bare = !Store.S.Clock; halo = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 10, Opacity = .55, Color = t.Halo.Color }; date = Kit.Text("", 17, t.Sky, Kit.Mid); date.Effect = halo; date.CacheMode = new BitmapCache(m.Scale); date.TextTrimming = TextTrimming.None; t.Changed += Shine; if (bare) { Scene.ClockShown = 0; date.Opacity = 0; }
        if (main) { Scene.Root.Children.Add(date); Scene.Clock = glyph; Scene.Extra = dt => { double to = bare ? 0 : 1, was = Scene.ClockShown, n = was + (to - was) * Math.Min(1, dt * 14); if (Math.Abs(n - to) < .01) n = to; Scene.ClockShown = n; return Math.Abs(n - was); }; }
        Scene.Root.Background = Brushes.Transparent;
        MouseMove += (_, _) => Haul.Now?.Move(); MouseLeftButtonUp += (_, _) => Haul.Finish(); LostMouseCapture += (_, e) => { if (e.OriginalSource == this) Haul.Finish(); };
        Zones = new ZoneBoard(this); PreviewMouseDown += (_, e) => { if (Keyboard.FocusedElement is TextBox box && !box.IsMouseOver) Keyboard.ClearFocus(); };   // a click elsewhere ends typing
        MouseRightButtonUp += (_, e) => { var at = e.GetPosition(this); if (!Zones.Menu(at)) Menu(widgets.FirstOrDefault(w => w.P.Host!.IsMouseOver), at); }; PreviewMouseMove += (_, e) => { double x = GlassScene.LightX; Light(e, this); if (x != GlassScene.LightX) Scene.Redraw(); }; if (main) { clock.Tick += (_, _) => Tick(); Tick(); } Arrange(); foreach (var p in Scene.Panels) p.Snap();
    }
    void Shine() => halo.Color = T.Halo.Color;
    Widget Make(string id)
    {
        Widget w = id switch { "weather" => new WeatherWidget(T), "agenda" => new AgendaWidget(T), "media" => new MediaWidget(T), _ => new SystemWidget(T) };
        w.P = Scene.Add(27); Scene.Fill(w.P, w.Build()).MouseWheel += (_, e) => { if (w.Wheel(e.Delta)) e.Handled = true; }; w.Resized += Queue; Wire(w); return w;
    }
    /// <summary>Takes in the widgets that are on this screen now and lets go of the others.</summary>
    void Sync()
    {
        bool Here(string id) => App.Home(Store.S.Spots[id].Screen) == Mon;
        foreach (var w in widgets.Where(w => !Here(w.Id)).ToList()) { widgets.Remove(w); w.Release(); w.P.Leave(w.P.TX + w.P.TW / 2, w.P.TY + w.P.TH / 2); gone.Add(w.P); }
        foreach (var (id, _, _) in Widget.Kinds) if (Here(id) && !widgets.Any(w => w.Id == id)) widgets.Add(Make(id));
        foreach (var x in gone.Where(x => !x.Shown).ToList()) { gone.Remove(x); Scene.Panels.Remove(x); Scene.Root.Children.Remove(x.Host!); }
    }
    void Tick() { var n = DateTime.Now; glyph.Update(n.ToString("HH:mm", CultureInfo.InvariantCulture)); clock.Interval = TimeSpan.FromMilliseconds(60_020 - n.Second * 1000 - n.Millisecond); clock.Start(); if (IsLoaded) Arrange(); }
    void Queue() { if (arranging || queued) return; queued = true; Dispatcher.BeginInvoke(() => { queued = false; Arrange(); }, DispatcherPriority.Loaded); }

    public void Arrange()
    {
        if (arranging) return; arranging = true;
        try
        {
            Sync(); var s = Store.S; int d = s.Now.Detail; if (bare == s.Clock) { bare = !s.Clock; Kit.Fade(date, bare ? 0 : 1, 200); } double size = 168 + (104 - 168) * d / 100.0, cx = Edge + 8 + Dock.Room("left", Mon), cy = 60 + Dock.Room("top", Mon), top = Top0 + 20 + Dock.Room("top", Mon); if (main) glyph.Update(DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture)); bool timed = main && !bare;
            // A clock that is fading away stays as it is.
            if (!bare) { Scene.ClockRect = new Rect(cx - size * .12, cy - size * .1, glyph.Ratio * size + size * .24, size * 1.2); Canvas.SetLeft(date, cx + 3); Canvas.SetTop(date, cy + size * .97); date.Text = DateLine(d); } double col = 322 + (356 - 322) * d / 100.0; double[] x = [Edge + Dock.Room("left", Mon), Mon.Width - Edge - col - Dock.Room("right", Mon)], first = [timed ? cy + size * .97 + 46 : top, top];
            // The large folders stay where the user put them, and the widgets flow around them.
            date.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); Zones.Arrange(timed ? new Rect(cx - 4, cy, Math.Max(glyph.Ratio * size, date.DesiredSize.Width) + 8, size * .97 + 28) : new Rect(-9999, -9999, 0, 0)); var taken = Zones.Taken; double floor = Mon.Height - 10 - Dock.Room("bottom", Mon);
            var order = new List<(Widget w, int k, bool show, double h)>();
            foreach (var w in widgets.OrderBy(w => s.Spots[w.Id].Order))
            {
                int lv = s.Level(w.Id); bool show = s.Now.On.GetValueOrDefault(w.Id) && lv >= (s.Lock.ContainsKey(w.Id) ? 0 : w.From); if (show || !w.P.Shown) w.Show(lv); if (w.Given > w.Wish) w.Give(w.Wish);
                order.Add((w, s.Spots[w.Id].Right ? 1 : 0, show, show ? w.P.Natural(col).Height - w.Given * w.Step : 0));
            }
            double Past(int k, double at, double h) { for (bool again = true; again;) { again = false; foreach (var z in taken) if (z.Right + Gap > x[k] + .1 && z.X - Gap < x[k] + col - .1 && z.Bottom + Gap > at + .1 && z.Y - Gap < at + h - .1) { at = z.Bottom + Gap; again = true; } } return at; }
            // Places all widgets, each up to so many steps taller than it has to be. Tells who had to go past a folder or to the other side, and how far down they reach.
            (string way, double low) Flow(int more, bool real)
            {
                double[] y = [.. first]; var way = ""; double low = 0; var spare = new List<(Widget w, int k, double h)>();
                void Set(Widget w, int k, double at, double h) { way += $"{w.Id}{k}{(at > y[k] + .1 ? $"@{at:F0}" : "")} "; low = Math.Max(low, at + h); if (real) { w.P.Origin = new Point(x[k] + col / 2, Math.Max(at - Gap - 16, 40)); w.P.Target(x[k], at, col, h); } y[k] = at + h + Gap; }
                foreach (var (w, k, show, least) in order)
                {
                    if (!show) { if (real) w.P.Leave(x[k] + col / 2, Math.Max(y[k] - Gap - 14, 40)); continue; }
                    double h = least + Math.Min(more, w.Wish) * w.Step; if (w.Id == hauled) { if (real) { w.P.TW = col; w.P.TH = h; } y[k] += h + Gap; continue; }
                    double at = Past(k, y[k], h); if (at > y[k] && at + h > floor) spare.Add((w, k, h)); else Set(w, k, at, h);
                }
                // A folder pushed these below the screen; the other side takes them if it has room.
                foreach (var (w, k, h) in spare) { double other = Past(1 - k, y[1 - k], h); if (other + h <= floor) Set(w, 1 - k, other, h); else Set(w, k, Past(k, y[k], h), h); }
                return (way, low);
            }
            // A list grows only into free room: it never sends a widget past a folder, to the other side or off the screen.
            int more = order.Select(o => o.show ? o.w.Wish : 0).DefaultIfEmpty().Max(); if (more > 0) { var least = Flow(0, false); for (; more > 0; more--) { var f = Flow(more, false); if (f.way == least.way && f.low <= Math.Max(floor, least.low) + .1) break; } }
            foreach (var o in order) if (o.show) o.w.Give(Math.Min(more, o.w.Wish)); Flow(more, true);
            Scene.Retint(); Scene.Wake();
        }
        finally { arranging = false; }
    }
    internal string DevList() => $"{Mon.Width:F0}x{Mon.Height:F0} paused {Scene.Paused}: " + string.Join(" ", widgets.Select(w => $"{w.Id} {(w.P.On ? $"{w.P.TX:F0},{w.P.TY:F0} {w.P.TW:F0}x{w.P.TH:F0}" : "off")}")) + $" | leaving {gone.Count} | panels {Scene.Panels.Count(p => p.Shown && !p.Hollow)} | {Zones.DevRun("list")}";
    internal string DevMemory(string v) => widgets.OfType<SystemWidget>().First().Dev(v) + " || " + string.Join(" ", widgets.Select(w => $"{w.Id} {(w.P.On ? $"{w.P.TX:F0},{w.P.TY:F0} {w.P.TW:F0}x{w.P.TH:F0}" : "off")}"));
    static readonly ChineseLunisolarCalendar Lunar = new();
    static string DateLine(int d)
    {
        var n = DateTime.Now; var s = $"{n.Month}月{n.Day}日 星期{"日一二三四五六"[(int)n.DayOfWeek]}"; if (d < 26) return s; const string U = "一二三四五六七八九十";
        int y = Lunar.GetYear(n), m = Lunar.GetMonth(n), dd = Lunar.GetDayOfMonth(n), leap = Lunar.GetLeapMonth(y); bool isLeap = leap > 0 && m == leap; if (leap > 0 && m >= leap) m--; var mn = m switch { 1 => "正", 11 => "冬", 12 => "腊", _ => U[m - 1].ToString() }; var dn = dd <= 10 ? "初" + U[dd - 1] : dd < 20 ? "十" + U[dd - 11] : dd == 20 ? "二十" : dd < 30 ? "廿" + U[dd - 21] : "三十"; return $"{s}，农历{(isLeap ? "闰" : "")}{mn}月{dn}";
    }
    /// <summary>
    /// Shadow of a bar that lives in another window. Drawn here so that it falls on the wallpaper only and never reaches over an app.
    /// It is slightly smaller than the glass, which covers its edge.
    /// </summary>
    public void Shade(string id, Panel of, double dx, double dy)
    {
        if (!shades.TryGetValue(id, out var p)) { shades[id] = p = Scene.Add(of.R); p.Free = p.Hollow = true; }
        double x = of.X + dx + 1, y = of.Y + dy + 1, w = Math.Max(of.W - 2, 0), h = Math.Max(of.H - 2, 0); bool on = of.Shown && w > 8 && h > 8; if (!on) w = h = 0;
        if (Math.Abs(p.X - x) + Math.Abs(p.Y - y) + Math.Abs(p.W - w) + Math.Abs(p.H - h) < .05) return; p.On = on; p.X = p.TX = x; p.Y = p.TY = y; p.W = p.TW = w; p.H = p.TH = h; p.R = of.R; p.A = p.TA = of.A; Scene.Redraw();
    }
    readonly Dictionary<string, Panel> shades = [];
    public void SetPaused(bool v) { if (Scene.Paused == v) return; Scene.Paused = v; if (!v) Scene.Wake(); }

    // ---- Moving widgets: up and down, to the other side, to another screen ----
    void Wire(Widget w)
    {
        var h = w.P.Host!; h.Cursor = Cursors.Arrow; Point from = default; Vector grab = default; bool down = false;
        h.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is DependencyObject o && Inside(o)) return; down = true; from = e.GetPosition(this); grab = from - new Point(w.P.X, w.P.Y); h.CaptureMouse(); };
        h.MouseMove += (_, e) => { if (!down || (e.GetPosition(this) - from).Length < 7) return; down = false; Haul.Start(this, grab, w.Id, null); };
        h.MouseLeftButtonUp += (_, _) => { down = false; h.ReleaseMouseCapture(); }; h.LostMouseCapture += (_, _) => down = false;
    }
    /// <summary>A widget is dragged over this screen. The others make room where it would go.</summary>
    /// <param name="to">Where its top left corner is.</param>
    public void Carry(string id, Point to)
    {
        hauled = id; Sync(); var w = widgets.First(x => x.Id == id); System.Windows.Controls.Panel.SetZIndex(w.P.Host!, 5); var pl = Store.S.Spots; bool right = to.X + (w.P.On ? w.P.W : 340) / 2 > Mon.Width / 2; double mid = to.Y + 30;
        var side = widgets.Where(o => o != w && pl[o.Id].Right == right).OrderBy(o => pl[o.Id].Order).ToList(); side.Insert(side.Count(o => o.P.On && o.P.TY + o.P.TH / 2 < mid), w); pl[id].Right = right; for (int i = 0; i < side.Count; i++) pl[side[i].Id].Order = i;
        Arrange(); if (!w.P.On) { w.P.Origin = new Point(to.X + w.P.TW / 2, to.Y + 20); w.P.Target(to.X, to.Y, w.P.TW, w.P.TH); } w.P.TX = to.X; w.P.TY = to.Y; Scene.Wake();
    }
    /// <summary>What was dragged is on another screen now, or stays here for good.</summary>
    public void LetGo() { if (widgets.Find(w => w.Id == hauled) is { } w) System.Windows.Controls.Panel.SetZIndex(w.P.Host!, 0); hauled = null; Zones.LetGo(); Arrange(); }
    internal static bool Inside(DependencyObject? o) { for (; o != null; o = o is Visual ? VisualTreeHelper.GetParent(o) : null) if (o is ButtonBase or RangeBase or TextBoxBase) return true; return false; }
    /// <summary>The pointer is on this layer, and not on an app above it.</summary>
    internal bool Touched { get { Native.GetCursorPos(out var p); return Native.GetAncestor(Native.WindowFromPoint(p), 2) == H; } }
    /// <summary>Takes the keyboard for typing a name or for a dialog. The window stays below all others.</summary>
    public void Front() { Activate(); Native.SetForegroundWindow(H); }
    void Menu(Widget? w, Point at)
    {
        var s = Store.S; if (w != null)
        {
            bool l = s.Lock.ContainsKey(w.Id);
            MenuWindow.Show(T, [(l ? "unlock" : "lock", l ? "跟随信息度滑杆" : "锁定详细程度", () => { if (l) s.Lock.Remove(w.Id); else s.Lock[w.Id] = s.Now.Detail; Store.Touch(); }), ("hide", $"在{Modes.Now.name}模式中隐藏", () => { s.Now.On[w.Id] = false; Store.Touch(); App.Toast($"已隐藏{w.Name}，可在设置里重新打开"); }), .. App.Moves(Mon, to => s.Spots[w.Id].Screen = to), ("gear", "设置", () => App.ShowSettings("widgets"))]); return;
        }
        MenuWindow.Show(T, [("search", "搜索", () => App.ToggleSearch()), .. Modes.Choices.Where(m => m.id != Modes.Current).Select(m => (m.icon, $"切换到{m.name}模式", (Action)(() => App.SetMode(m.id)))), ("files", "查看桌面上的全部项目", () => App.ToggleSearch(true)), .. Store.S.Now.Folders == "none" ? [] : new (string, string, Action)[] { ("grid", "新建大文件夹", () => Zones.New(new Point(at.X - 40, at.Y - 24))) }, ("gear", "设置", () => App.ShowSettings()), ("exit", "还原并退出", App.Exit)]);
    }

    // ---- Staying at the bottom ----
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e); Native.SetWindowLongPtr(H, Native.GWLP_OWNER, Native.FindWindow("Progman", null));   // owned by the desktop, so "Show desktop" does not hide it
        Native.SetWindowPos(H, 1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }
    protected override nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x46) { var p = Marshal.PtrToStructure<WINDOWPOS>(l); if ((p.Flags & Native.SWP_NOZORDER) == 0) { p.After = 1; Marshal.StructureToPtr(p, l, false); } }
        return base.Hook(h, msg, w, l, ref handled);
    }
    protected override void OnClosed(EventArgs e) { clock.Stop(); T.Changed -= Shine; glyph.Dispose(); foreach (var w in widgets) w.Release(); base.OnClosed(e); }
}
