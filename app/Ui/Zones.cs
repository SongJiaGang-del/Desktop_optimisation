using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Path = System.Windows.Shapes.Path;
using System.Windows.Threading;

namespace Droplet;

/// <summary>
/// Large folders the user makes: the same glass as the widgets, holding apps, folders and files. The folder and every icon
/// in it stay where they were put. They are only entries, so nothing here moves or deletes a file. This part is the arithmetic.
/// </summary>
public static class Zones
{
    public const int Max = 12;
    /// <summary>What can become of them, chosen for each mode.</summary>
    public static readonly (string id, string name, string hint)[] Ways =
    [
        ("show", "一直显示", "放在桌面上，可以拖动图标、调整大小"), ("auto", "自动隐藏", "平时收起，鼠标移到它原来的位置就浮现，移开后收回"),
        ("top", "收到顶部", "变成顶栏里的小图标，点一下展开，窗口最大化时也能用"), ("none", "不显示", "只是不显示，里面的东西都还在"),
    ];
    public const double CellW = 84, CellH = 88, Pad = 16, Head = 48, Foot = 14, Gap = 14;
    public const double MinW = Pad * 2 + CellW * 2, MinH = Head + CellH + Foot, NewW = Pad * 2 + CellW * 4, NewH = Head + CellH * 2 + Foot;
    const double Slack = 6;                       // icons may stand this much closer than their full cells
    static readonly Size One = new(CellW, CellH);

    public static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    public static bool Has(Zone z, string target) => z.Items.Any(i => Same(i.Target, target));
    static Point Spot(ZoneItem i) => new(i.X, i.Y);
    static double Wide(Zone z) => Math.Max(z.W - Pad * 2, CellW * 2);
    /// <summary>Height of the part that shows icons. What lies further down is reached by scrolling.</summary>
    public static double Tall(Zone z) => Math.Max(z.H - Head - Foot, CellH);
    /// <summary>How far down the icons go.</summary>
    public static double Length(Zone z) => z.Items.Count == 0 ? 0 : z.Items.Max(i => i.Y) + CellH;

    static bool Free(double x, double y, Size s, IEnumerable<Rect> taken, double gap) => !taken.Any(t => x < t.Right + gap - .1 && x + s.Width > t.X - gap + .1 && y < t.Bottom + gap - .1 && y + s.Height > t.Y - gap + .1);
    /// <summary>The free place closest to where something was put, or null if nothing fits.</summary>
    /// <param name="gap">Distance to keep when it has to move aside.</param>
    /// <param name="close">Distance that is still accepted where it is.</param>
    public static Point? Nearest(Rect r, IReadOnlyList<Rect> taken, Rect room, double gap, double close)
    {
        double X(double v) => Math.Clamp(v, room.X, Math.Max(room.Right - r.Width, room.X)); double Y(double v) => Math.Clamp(v, room.Y, Math.Max(room.Bottom - r.Height, room.Y));
        double x0 = X(r.X), y0 = Y(r.Y); if (Free(x0, y0, r.Size, taken, close)) return new Point(x0, y0);
        var xs = taken.SelectMany(t => new[] { t.X - gap - r.Width, t.Right + gap }).Append(x0).Select(X).Distinct().ToList(); var ys = taken.SelectMany(t => new[] { t.Y - gap - r.Height, t.Bottom + gap }).Append(y0).Select(Y).Distinct().ToList();
        Point? best = null; double far = double.MaxValue; foreach (var x in xs) foreach (var y in ys) { double d = (x - x0) * (x - x0) + (y - y0) * (y - y0); if (d < far && Free(x, y, r.Size, taken, close)) { far = d; best = new Point(x, y); } }
        return best;
    }
    /// <summary>Lines up with something that is almost level already.</summary>
    public static double Snap(double v, IEnumerable<double> lines, double reach) => lines.Where(l => Math.Abs(l - v) <= reach).OrderBy(l => Math.Abs(l - v)).Cast<double?>().FirstOrDefault() ?? v;

    /// <summary>The order the icons are read in: row by row.</summary>
    public static List<ZoneItem> Read(IEnumerable<ZoneItem> l) => l.OrderBy(i => Math.Round(i.Y / CellH)).ThenBy(i => i.X).ToList();
    /// <summary>The place after this one: to the right, or at the start of the next row.</summary>
    public static Point Next(Zone z, Point p) => p.X + CellW * 2 <= Wide(z) + 1 ? new(p.X + CellW, p.Y) : new(0, p.Y + CellH);

    /// <summary>
    /// Where every icon stands once this one is let go. Over an empty place it stays exactly there and nothing else moves. Over another icon it
    /// takes that place: within a folder, those in between move up into the place it left; coming from elsewhere, the following ones move on until one finds a gap.
    /// </summary>
    public static Dictionary<ZoneItem, Point> Plan(Zone z, ZoneItem i, Point at)
    {
        at = new Point(Math.Clamp(at.X, 0, Wide(z) - CellW), Math.Max(at.Y, 0)); var rest = z.Items.Where(x => x != i).ToList(); var plan = rest.ToDictionary(x => x, Spot);
        var hit = rest.Select(x => (x, d: Math.Max(Math.Abs(x.X - at.X) / CellW, Math.Abs(x.Y - at.Y) / CellH))).Where(t => t.d <= .51).OrderBy(t => t.d).FirstOrDefault().x;
        if (hit == null) { plan[i] = Near(z, new Point(Snap(at.X, rest.Select(x => x.X).Append(Math.Round(at.X / CellW) * CellW), 7), Snap(at.Y, rest.Select(x => x.Y).Append(Math.Round(at.Y / CellH) * CellH), 7)), rest.Select(Spot)); return plan; }
        plan[i] = Spot(hit); if (z.Items.Contains(i)) { var l = Read(z.Items); int a = l.IndexOf(i), b = l.IndexOf(hit), s = Math.Sign(b - a); for (int k = a; k != b; k += s) plan[l[k + s]] = Spot(l[k]); return plan; }
        for (rest.Remove(hit); ;)
        {
            var q = Next(z, Spot(hit)); var next = rest.Select(x => (x, r: Rect.Intersect(new Rect(q, One), new Rect(Spot(x), One)))).Where(t => !t.r.IsEmpty && t.r.Width > Slack && t.r.Height > Slack).OrderByDescending(t => t.r.Width * t.r.Height).FirstOrDefault().x;
            if (next == null) { plan[hit] = Near(z, q, plan.Where(x => x.Key != hit).Select(x => x.Value)); return plan; }
            plan[hit] = Spot(next); rest.Remove(next); hit = next;
        }
    }
    static Point Near(Zone z, Point p, IEnumerable<Point> others) { var l = others.Select(o => new Rect(o, One)).ToList(); return Nearest(new Rect(p, One), l, new Rect(0, 0, Wide(z), Math.Max(p.Y, l.Count == 0 ? 0 : l.Max(r => r.Bottom)) + CellH * 2), 0, -Slack) ?? First(z, l, 0); }
    /// <summary>The first empty place, reading from this height down.</summary>
    static Point First(Zone z, List<Rect> taken, double from) { for (double y = from; ; y += CellH) for (double x = 0; x + CellW <= Wide(z) + 1; x += CellW) if (Free(x, y, One, taken, -Slack)) return new Point(x, y); }
    public static void Apply(Zone z, Dictionary<ZoneItem, Point> plan) { foreach (var (i, p) in plan) { i.X = Math.Round(p.X, 1); i.Y = Math.Round(p.Y, 1); if (!z.Items.Contains(i)) { i.HomeX = i.HomeY = null; z.Items.Add(i); } } }

    /// <summary>Adds an entry, or moves the one for the same target. Without a position a new one takes the first empty place.</summary>
    public static ZoneItem Put(Zone z, Pin p, Point? at = null)
    {
        var i = z.Items.FirstOrDefault(x => Same(x.Target, p.Target)); if (i != null && at == null) return i; i ??= new ZoneItem { Name = p.Name, Target = p.Target, Exe = p.Exe, Aumid = p.Aumid };
        Apply(z, at is { } q ? Plan(z, i, q) : new() { [i] = First(z, z.Items.Select(x => new Rect(Spot(x), One)).ToList(), 0) }); return i;
    }
    static int Cols(double wide) => Math.Max(1, (int)((wide + 1) / CellW));
    /// <summary>
    /// The icons at another width. While everything still fits, all stay where the user put them. Once something does not, all of them move on in reading
    /// order, left to right and top to bottom; and a wider folder pulls them back up in the same order, if a full row had pushed them down.
    /// </summary>
    static Dictionary<ZoneItem, Point> Flow(Dictionary<ZoneItem, Point> home, double from, double to)
    {
        int was = Cols(from), now = Cols(to); var rows = home.GroupBy(h => Math.Round(h.Value.Y / CellH)).OrderBy(g => g.Key).ToList(); bool pushed = rows.SkipLast(1).Any(g => g.Count() >= was);
        if (now > was ? !pushed : home.Values.All(p => p.X + CellW <= to + 1)) return home; int k = 0;
        // A few units narrower, but still as many beside each other: moving in from the edge is enough, unless that covers another icon.
        if (now == was) { var near = home.ToDictionary(h => h.Key, h => new Point(Math.Min(h.Value.X, to - CellW), h.Value.Y)); if (near.All(n => Free(n.Value.X, n.Value.Y, One, near.Where(o => o.Key != n.Key).Select(o => new Rect(o.Value, One)), -Slack))) return near; }
        return rows.SelectMany(g => g.OrderBy(h => h.Value.X)).ToDictionary(h => h.Key, _ => new Point(k % now * CellW, k++ / now * CellH));
    }
    static Dictionary<ZoneItem, Point>? Home(Zone z) => z.HomeW == null || z.Items.Any(i => i.HomeX == null || i.HomeY == null) ? null : z.Items.ToDictionary(i => i, i => new Point(i.HomeX!.Value, i.HomeY!.Value));
    /// <summary>Before a change of width. If the icons are not where the last change left them, the user has arranged them since, and that is what counts from now on.</summary>
    public static void Keep(Zone z)
    {
        if (Home(z) is { } h) { var now = Flow(h, z.HomeW!.Value, Wide(z)); if (now.All(n => Math.Abs(n.Value.X - n.Key.X) < 1 && Math.Abs(n.Value.Y - n.Key.Y) < 1)) return; }
        z.HomeW = Wide(z); foreach (var i in z.Items) { i.HomeX = i.X; i.HomeY = i.Y; }
    }
    /// <summary>After a change of width.</summary>
    public static void Fit(Zone z) { if (Home(z) is { } h) Apply(z, Flow(h, z.HomeW!.Value, Wide(z))); }
    /// <summary>Lines the icons up in rows, in the order they are seen now.</summary>
    public static void Tidy(Zone z) { int cols = Math.Max(1, (int)((Wide(z) + 1) / CellW)), k = 0; foreach (var i in Read(z.Items)) { i.X = k % cols * CellW; i.Y = k / cols * CellH; k++; } }
    public static void Remove(Zone z) { Store.S.Zones.Remove(z); foreach (var m in Store.S.Modes.Values) m.On.Remove(z.Key); Store.Touch(); }
    /// <summary>Removes an empty folder at once and asks first if there is something in it.</summary>
    public static void AskRemove(Theme t, Zone z)
    {
        if (z.Items.Count == 0) Remove(z); else MenuWindow.Show(t, [("bin", $"删除「{z.Name}」，里面的文件不受影响", () => Remove(z)), ("close", "取消", () => { })]);
    }
}

/// <summary>The large folders on one screen: where they stand, and everything that is dragged. An icon may be dragged to a folder on another screen, so what is held is known to all of them.</summary>
public sealed class ZoneBoard
{
    public const double Round = 27;               // corner radius, as the widgets have
    public readonly DesktopLayer Win; readonly List<ZoneView> views = []; ZoneView? active; bool sizing; Rect clock; static Settings S => Store.S;
    static ZoneIcon? held, ghost; static Vector grab; static Point last; static ZoneView? shown, over; static ZoneBoard? under; static readonly DispatcherTimer edge = Scroller();
    static DispatcherTimer Scroller() { var t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) }; t.Tick += (_, _) => { if (over != null && held != null && Edge(over, last, 6)) over.Board.Carry(last); }; return t; }
    readonly DispatcherTimer watch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    public ZoneBoard(DesktopLayer w) { Win = w; watch.Tick += (_, _) => Watch(); w.Closed += (_, _) => watch.Stop(); w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && held != null) { Cancel(); e.Handled = true; } }; }
    bool Here(Zone z) => App.Home(z.Screen) == Win.Mon;

    /// <summary>The part of the screen a folder may use.</summary>
    Rect Room { get { double l = 10 + Dock.Room("left", Win.Mon), t = TopBar.Reserve + 6 + Dock.Room("top", Win.Mon); return new Rect(l, t, Math.Max(Win.Mon.Width - l - 10 - Dock.Room("right", Win.Mon), 300), Math.Max(Win.Mon.Height - t - 10 - Dock.Room("bottom", Win.Mon), 300)); } }
    /// <summary>What the widgets have to keep clear of.</summary>
    public List<Rect> Taken => views.Where(v => v.Placed).Select(v => v.Box).ToList();

    // ---- Folders that only come out under the pointer ----
    static bool Shy => S.Now.Folders == "auto";
    /// <summary>Brings a folder out. Its place was kept free, so nothing else moves.</summary>
    public void Open(ZoneView v) { if (!Shy || v.Out || !v.Placed) return; v.Out = true; v.Away = 0; Win.Arrange(); watch.Start(); }
    /// <summary>Takes it back once the pointer has been somewhere else for a moment, unless the user is still busy with it. Runs only while one is out.</summary>
    void Watch()
    {
        var l = views.Where(v => v.Out).ToList(); if (!Shy || l.Count == 0) { foreach (var v in l) v.Out = false; watch.Stop(); return; }
        bool busy = held != null || active != null || Haul.Now != null || MenuWindow.Current != null, back = false; Point? at = Dev.At != null ? Dev.At : Win.Touched && App.Pointer() is { } p && p.on == Win.Mon ? p.at : null;
        foreach (var v in l) if (busy || v.Editing || App.Picking == v.Z || at is { } q && Rect.Inflate(v.Box, 8, 8).Contains(q)) v.Away = 0; else if (++v.Away > 2) { v.Out = false; back = true; } if (back) Win.Arrange();
    }

    /// <summary>Brings the views in line with the settings. A saved position is only changed by the user: if the screen or the clock leaves no room there, the folder stands aside for the time being.</summary>
    public void Arrange(Rect clock)
    {
        this.clock = clock; var room = Room;
        foreach (var v in views.Where(v => !S.Zones.Contains(v.Z) || !Here(v.Z)).ToList()) { v.Placed = v.Out = false; v.Mark(false); if (v.P.On) v.Leave(); else if (!v.P.Shown) { Win.Scene.Panels.Remove(v.P); Win.Scene.Root.Children.Remove(v.P.Host!); v.Drop(); views.Remove(v); } }
        foreach (var z in S.Zones) if (Here(z) && !views.Any(v => v.Z == z)) views.Add(new ZoneView(this, z));
        var done = new List<Rect> { clock };
        foreach (var v in views.Where(v => S.Zones.Contains(v.Z) && Here(v.Z)).OrderBy(v => v == active && sizing ? -1 : S.Zones.IndexOf(v.Z)).ToList())
        {
            if (!S.Shows(v.Z)) { v.Placed = v.Out = false; v.Mark(false); v.Leave(); continue; } v.Refresh(); v.Placed = true; if (v == active && !sizing) { v.Mark(false); v.P.TW = v.Z.W; v.P.TH = v.Z.H; continue; }
            var want = new Rect(v.Z.X, v.Z.Y, v.Z.W, v.Z.H); var at = v == active ? want.TopLeft : Zones.Nearest(want, done, room, Zones.Gap, 6) ?? Within(want, room);
            v.Spot = at; bool away = Shy && !v.Out && v != active; v.Mark(away); if (away) v.Leave(); else { v.P.Origin = new Point(at.X + want.Width / 2, at.Y + want.Height / 2); v.P.Target(at.X, at.Y, want.Width, want.Height); } done.Add(v.Box);
        }
    }
    static Point Within(Rect r, Rect room) => new(Math.Clamp(r.X, room.X, Math.Max(room.Right - r.Width, room.X)), Math.Clamp(r.Y, room.Y, Math.Max(room.Bottom - r.Height, room.Y)));
    static void Raise(UIElement e, int z) => System.Windows.Controls.Panel.SetZIndex(e, z);

    // ---- The folders ----
    /// <param name="at">Where its top left corner should go; the middle of the screen if not given.</param>
    public Zone? New(Point? at = null, bool rename = true)
    {
        if (S.Zones.Count >= Zones.Max) { App.Toast($"最多可以有 {Zones.Max} 个大文件夹"); return null; }
        var room = Room; var p = at ?? new Point(room.X + (room.Width - Zones.NewW) / 2, room.Y + (room.Height - Zones.NewH) / 2); var name = "大文件夹"; for (int i = 2; S.Zones.Any(x => x.Name == name); i++) name = $"大文件夹 {i}";
        var z = new Zone { Name = name, Screen = App.Mark(Win.Mon) }; var others = Taken; others.Add(clock); var q = Zones.Nearest(new Rect(p.X, p.Y, z.W, z.H), others, room, Zones.Gap, 6) ?? Within(new Rect(p.X, p.Y, z.W, z.H), room); z.X = q.X; z.Y = q.Y; S.Zones.Add(z); Store.Touch();
        if (S.Tops(z)) App.Toast($"「{name}」在顶栏里，点它的图标展开"); else if (!S.Shows(z)) App.Toast(S.Now.Folders == "none" ? "已新建。这个模式现在不显示大文件夹，可在设置的「组件」里打开" : "已新建。把信息度调高一点就能看到它"); else if (rename) Win.Dispatcher.BeginInvoke(() => views.FirstOrDefault(v => v.Z == z)?.Rename(), DispatcherPriority.Input); return z;
    }
    /// <summary>Opens the menu of the folder at this point. False if there is none.</summary>
    public bool Menu(Point p) { if (At(p) is not { } v) return false; v.Menu(); return true; }
    public void Move(ZoneView v, Point to) { active = v; sizing = false; Raise(v.P.Host!, 5); var p = Within(new Rect(to.X, to.Y, v.Z.W, v.Z.H), Room); v.P.TX = p.X; v.P.TY = p.Y; Win.Arrange(); }
    /// <summary>A folder is dragged over this screen, maybe coming from another one.</summary>
    public void Carry(Zone z, Point to)
    {
        var v = views.Find(x => x.Z == z); if (v == null) views.Add(v = new ZoneView(this, z)); Move(v, to); if (!v.P.On) { var p = new Point(v.P.TX, v.P.TY); v.P.Origin = new Point(p.X + z.W / 2, p.Y + 20); v.P.Target(p.X, p.Y, z.W, z.H); Win.Scene.Wake(); }
    }
    /// <summary>It was let go here.</summary>
    public void Put(Zone z) { if (views.Find(x => x.Z == z) is { } v) Moved(v); else Store.Touch(); }
    /// <summary>It has gone on to another screen.</summary>
    public void LetGo() { if (active != null && !sizing) { Raise(active.P.Host!, 0); active = null; } }
    public void Moved(ZoneView v)
    {
        active = null; Raise(v.P.Host!, 0); if (Shy) { v.Out = true; v.Away = 0; watch.Start(); } var room = Room; var o = views.Where(x => x != v && x.Placed).Select(x => x.Box).ToList(); var z = v.Z; double l = DesktopLayer.Edge + Dock.Room("left", Win.Mon), r = Win.Mon.Width - DesktopLayer.Edge - Dock.Room("right", Win.Mon);
        // Lines up with the widget columns and with other folders when it is almost there.
        double x = Zones.Snap(v.P.TX, o.SelectMany(b => new[] { b.X, b.Right - z.W, b.Right + Zones.Gap, b.X - Zones.Gap - z.W }).Append(l).Append(r - z.W), 8), y = Zones.Snap(v.P.TY, o.SelectMany(b => new[] { b.Y, b.Bottom - z.H, b.Bottom + Zones.Gap, b.Y - Zones.Gap - z.H }), 8);
        o.Add(clock); var want = new Rect(x, y, z.W, z.H); var p = Zones.Nearest(want, o, room, Zones.Gap, 6); if (p is not { } q || (q - want.TopLeft).Length > 160) { if (Yield(v, want, room)) { Store.Touch(); return; } }
        Save(v, p ?? Within(want, room)); Store.Touch();
    }
    static void Save(ZoneView v, Point p) { v.Z.X = Math.Round(p.X, 1); v.Z.Y = Math.Round(p.Y, 1); }
    /// <summary>Stepping aside would carry the folder far from where it was dropped, so it stays there and the others step aside. Changes nothing if they cannot.</summary>
    bool Yield(ZoneView v, Rect want, Rect room)
    {
        if (Zones.Nearest(want, [clock], room, Zones.Gap, 6) is not { } p) return false; var done = new List<Rect> { clock, new(p, want.Size) }; var plan = new List<(ZoneView v, Point p)> { (v, p) };
        foreach (var o in views.Where(x => x != v && x.Placed)) { if (Zones.Nearest(o.Box, done, room, Zones.Gap, 6) is not { } q) return false; plan.Add((o, q)); done.Add(new Rect(q, o.Box.Size)); }
        foreach (var (o, q) in plan) Save(o, q); return true;
    }
    public void Resize(ZoneView v, double w, double h)
    {
        if (active != v) { active = v; sizing = true; v.Z.X = v.P.TX; v.Z.Y = v.P.TY; Zones.Keep(v.Z); } var room = Room; double wide = Math.Round(Math.Clamp(w, Zones.MinW, Math.Max(room.Right - v.Z.X, Zones.MinW)));
        v.Z.H = Math.Round(Math.Clamp(h, Zones.MinH, Math.Max(room.Bottom - v.Z.Y, Zones.MinH))); if (wide != v.Z.W) { v.Z.W = wide; Zones.Fit(v.Z); } Win.Arrange();
    }
    /// <summary>Neighbours that made way for the larger folder keep their new places.</summary>
    public void Resized() { if (active == null) return; active = null; sizing = false; foreach (var v in views.Where(v => v.Placed)) Save(v, v.Box.TopLeft); Store.Touch(); }

    // ---- The icons ----
    ZoneView? At(Point p) => views.LastOrDefault(v => v.P.On && v.Box.Contains(p));
    static void Aim(ZoneView? v) { if (over == v) return; over?.Glow(false); over = v; v?.Glow(true); }
    /// <summary>The icon leaves its place. A copy follows the pointer, because a folder clips what is inside it.</summary>
    public void Lift(ZoneIcon i, Point p)
    {
        held = i; var o = i.View.Origin; grab = p - new Point(o.X + i.Item.X, o.Y + i.Item.Y); ghost = new ZoneIcon(i.View, i.Item) { IsHitTestVisible = false, Focusable = false, RenderTransformOrigin = new Point(.5, .4), RenderTransform = new ScaleTransform(1.08, 1.08) };
        Kit.Fade(i, .22, 120); Carry(p); edge.Start();
    }
    /// <summary>The pointer has moved, and may be over another screen by now.</summary>
    public static void Follow() { if (held != null && App.Pointer() is { } p) if (App.Board(p.on) is { } b) b.Carry(p.at); else under?.Carry(new Point(-9999, -9999)); }   // nothing to drop it on over there
    public static void Release() { if (held != null) under?.Drop(last); }
    /// <summary>The icons already show where they will stand. The faded one marks the place the held icon would take.</summary>
    public void Carry(Point p)
    {
        if (ghost == null || held == null) return; last = p; if (under != this) { under?.Win.Scene.Root.Children.Remove(ghost); under = this; Win.Scene.Root.Children.Add(ghost); Raise(ghost, 20); } Canvas.SetLeft(ghost, p.X - grab.X); Canvas.SetTop(ghost, p.Y - grab.Y); var to = At(p); Aim(to); if (shown != to) shown?.Show(null); shown = to; to?.Show(Zones.Plan(to.Z, Entry(to), Land(to, p)));
    }
    /// <summary>The entry that moves: the held one, or the one the other folder already has for the same thing.</summary>
    static ZoneItem Entry(ZoneView to) => to == held!.View ? held.Item : to.Z.Items.FirstOrDefault(x => Zones.Same(x.Target, held.Item.Target)) ?? held.Item;
    /// <summary>Where the held icon is over this folder, kept inside the part that can be seen.</summary>
    static Point Land(ZoneView v, Point p) { var q = p - grab - (Vector)v.Origin; return new Point(q.X, Math.Clamp(q.Y, v.Offset, v.Offset + Zones.Tall(v.Z) - Zones.CellH)); }
    /// <summary>Let go over a folder, the icon stays there. Anywhere else it goes back.</summary>
    public void Drop(Point p)
    {
        if (held is not { } i) return; var to = At(p); if (to == null) { Cancel(); return; } var it = Entry(to); var plan = Zones.Plan(to.Z, it, Land(to, p)); var from = i.View;
        if (to == from) i.Jump(p - grab - (Vector)to.Origin); else from.Z.Items.Remove(i.Item); Zones.Apply(to.Z, plan); Cancel(); Store.Touch();
    }
    public static void Cancel() { edge.Stop(); if (ghost != null) under?.Win.Scene.Root.Children.Remove(ghost); under = null; if (held != null) Kit.Fade(held, 1, 120); held = ghost = null; Aim(null); shown?.Show(null); shown = null; }
    /// <summary>Near the upper or lower end, a folder scrolls by itself while something is dragged over it.</summary>
    static bool Edge(ZoneView v, Point p, double step) { double y = p.Y - v.P.TY; return y < Zones.Head + 14 ? v.Scroll(v.Offset - step, 0) : y > v.Z.H - 34 && v.Scroll(v.Offset + step, 0); }
    public bool Wheel(ZoneView v, int delta) { v = held != null && over != null ? over : v; bool moved = v.Scroll(v.Offset - delta * .7); if (moved && held != null) under?.Carry(last); return moved || v.Overflows; }

    // ---- From folder windows ----
    static bool Files(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) && (e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy)) != 0;
    /// <summary>Never answers "move": the files stay where they are.</summary>
    public void Hover(ZoneView v, DragEventArgs e) { bool ok = Files(e); e.Effects = !ok ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy; e.Handled = true; Aim(ok ? v : null); if (ok) Edge(v, e.GetPosition(Win), 12); }
    public static void Gone() => Aim(null);
    public void Receive(ZoneView v, DragEventArgs e)
    {
        Hover(v, e); Aim(null); if (!Files(e) || e.Data.GetData(DataFormats.FileDrop) is not string[] l) return; var p = e.GetPosition(Win); Win.Dispatcher.BeginInvoke(() => Add(v.Z, l, p - (Vector)v.Origin - new Vector(Zones.CellW / 2, Zones.CellH * .4)));
    }
    public static void Add(Zone z, IReadOnlyList<string> paths, Point? at = null)
    {
        int n = z.Items.Count; foreach (var f in paths) { var i = Zones.Put(z, Apps.FromPath(f), at); if (at != null) at = Zones.Next(z, new Point(i.X, i.Y)); } Store.Touch(); if (z.Items.Count == n && at == null && paths.Count > 0) App.Toast($"「{z.Name}」里已经有了");
    }

    /// <summary>For tests: the same steps the mouse handlers take.</summary>
    internal string DevRun(string c)
    {
        var a = c.Split(' ', 2); var r = a.Length > 1 ? a[1] : ""; var n = r.Split(' '); double D(int i) => double.Parse(n[i], System.Globalization.CultureInfo.InvariantCulture); ZoneView V() => views.First(v => v.Z == S.Zones[int.Parse(n[0])]); ZoneIcon I() => V().Icon(int.Parse(n[1]));
        switch (a[0])
        {
            case "new": New(new Point(D(0), D(1)), false); break;
            case "name": V().Z.Name = n[1]; Store.Touch(); break;
            case "add": Add(V().Z, r.Split(' ', 2)[1].Split('|')); break;
            case "drop": Add(V().Z, r.Split(' ', 4)[3].Split('|'), new Point(D(1), D(2))); break;
            // The events a drag from a folder window raises: over the folder, then let go. Answers with the effect Windows would be told.
            case "ole":
            {
                var v = V(); var data = new DataObject(DataFormats.FileDrop, r.Split(' ', 4)[3].Split('|')); var said = ""; foreach (var ev in new[] { DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DropEvent })
                { var e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, [data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link, v.P.Host!, new Point(D(1), D(2))], null)!; e.RoutedEvent = ev; v.P.Host!.RaiseEvent(e); said += $"{ev.Name} {e.Effects} {e.Handled}; "; }
                return said;
            }
            case "app": Zones.Put(V().Z, Apps.All.First(x => x.Name == r.Split(' ', 2)[1]).ToPin()); Store.Touch(); break;
            case "move": { var v = V(); for (int i = 1; i <= 5; i++) Move(v, new Point(v.P.TX + (D(1) - v.P.TX) * i / 5, v.P.TY + (D(2) - v.P.TY) * i / 5)); if (n.Length < 4) Moved(v); break; }
            case "size": Resize(V(), D(1), D(2)); if (n.Length < 4) Resized(); break;
            case "carry": { var i = I(); var o = i.View.Origin; Lift(i, new Point(o.X + i.Item.X + 42, o.Y + i.Item.Y + 30)); Carry(new Point(D(2), D(3))); if (n.Length < 5) Drop(new Point(D(2), D(3))); break; }
            // An icon to another screen: folder, icon, screen, and where on it.
            case "cross": { var i = I(); var o = i.View.Origin; Lift(i, new Point(o.X + i.Item.X + 42, o.Y + i.Item.Y + 30)); if (App.Board(App.Mons[(int)D(2)]) is { } b) b.Carry(new Point(D(3), D(4))); else Carry(new Point(-9999, -9999)); Release(); break; }
            case "cancel": Cancel(); active = null; Win.Arrange(); break;
            case "scroll": V().Scroll(D(1), 0); break;
            case "wheel": { var h = V().P.Host!; var e = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, (int)D(1)) { RoutedEvent = UIElement.MouseWheelEvent }; h.RaiseEvent(e); return $"handled {e.Handled} offset {V().Offset:F0}"; }
            case "press": Resize(V(), D(1), D(2)); Resize(V(), D(3), D(4)); Resized(); break;   // two steps of one pull at the corner
            case "tidy": Zones.Tidy(V().Z); Store.Touch(); break;
            case "rename": V().Rename(); break;
            case "out": Open(V()); return $"out {V().Out}";
            case "marks": return string.Join("; ", views.Select(v => $"{v.Z.Name} placed {v.Placed} out {v.Out} glass {v.P.On} {v.DevMark()}"));
            case "menu": V().Menu(); break;
            case "imenu": I().Menu(); break;
            case "pick": App.PickFor(V().Z); break;
            case "del": Zones.Remove(V().Z); break;
            case "hide": S.Now.On[V().Z.Key] = false; Store.Touch(); break;
            case "clear": S.Zones.Clear(); Store.Touch(); break;
        }
        return string.Join("; ", views.Select(v => $"{v.Z.Name} saved {v.Z.X:F0},{v.Z.Y:F0} shown {v.P.On} at {v.P.TX:F0},{v.P.TY:F0} {v.Z.W:F0}x{v.Z.H:F0} offset {v.Offset:F0} length {Zones.Length(v.Z):F0} [{string.Join(" ", v.Z.Items.Select(i => $"{i.Name}@{i.X:F0},{i.Y:F0}"))}]")) + $" clock {clock.X:F0},{clock.Y:F0} {clock.Width:F0}x{clock.Height:F0} room {Room}";
    }
}

/// <summary>One large folder: a name, a plus button and the icons.</summary>
public sealed class ZoneView
{
    public readonly Zone Z; public readonly Panel P; public readonly ZoneBoard Board; public Theme T => Board.Win.T; readonly Grid body, port, rail; readonly Border thumb; readonly Canvas area = new(); readonly TranslateTransform slide = new(); Dictionary<ZoneItem, Point>? plan; readonly TextBlock title, hint; readonly TextBox box; readonly FrameworkElement edit; readonly Border glow; readonly List<ZoneIcon> icons = []; bool editing, filled;
    public Rect Box => P.On ? new(P.TX, P.TY, Z.W, Z.H) : new(Spot.X, Spot.Y, Z.W, Z.H);
    /// <summary>It has a place on the desktop, which is kept free while it is out of sight. Spot is where.</summary>
    public bool Placed; public Point Spot;
    /// <summary>It has come out under the pointer. Away counts how often the pointer was found elsewhere since.</summary>
    public bool Out; public int Away; public bool Editing => editing;
    /// <summary>Where the icons count from, in the window. Above the visible part once they are scrolled.</summary>
    public Point Origin => new(P.TX + Zones.Pad, P.TY + Zones.Head - Offset);
    /// <summary>How far the icons are scrolled.</summary>
    public double Offset { get; private set; }
    double Far => Math.Max(Zones.Length(Z) - Zones.Tall(Z), 0);
    public bool Overflows => Far > 1;
    internal ZoneIcon Icon(int i) => icons.First(x => x.Item == Z.Items[i]);

    public ZoneView(ZoneBoard b, Zone z)
    {
        Board = b; Z = z; var t = b.Win.T; title = Kit.Text(z.Name, 15, t.Ink, Kit.Bold); edit = Input.Make(t, "名称", 15, out box); box.FontWeight = Kit.Bold; box.MaxLength = 20; edit.Visibility = Visibility.Collapsed; edit.Margin = new Thickness(-2, 0, 0, 0);
        var plus = new Btn(t, Kit.Icon("plus", 19, t.Ink2), () => App.PickFor(z)) { Width = 30, Height = 30, Radius = 15 }.Name("添加应用、文件夹或文件"); plus.ToolTip = "添加应用、文件夹或文件"; var head = Kit.Row("*a", new Grid { Children = { title, edit } }, plus).M(20, 6, 13, 0); head.Height = Zones.Head - 6; head.VerticalAlignment = VerticalAlignment.Top;
        hint = Kit.Text("把文件夹或应用拖到这里\n也可以点右上角的加号", 13, t.Ink2).M(20, Zones.Head - 14, 20, 0); hint.TextWrapping = TextWrapping.Wrap; hint.TextAlignment = TextAlignment.Center; hint.LineHeight = 21; hint.IsHitTestVisible = false; hint.HorizontalAlignment = HorizontalAlignment.Center;
        glow = new Border { CornerRadius = new CornerRadius(ZoneBoard.Round), BorderThickness = new Thickness(2), BorderBrush = t.Accent, Background = t.Fill, Opacity = 0, IsHitTestVisible = false }; area.RenderTransform = slide; port = new Grid { ClipToBounds = true, Margin = new Thickness(Zones.Pad, Zones.Head, Zones.Pad, Zones.Foot - 6), Children = { area } };
        thumb = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = t.Ink2, Opacity = .55, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center }; rail = new Grid { Width = 14, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, Zones.Head, 1, 32), Children = { thumb }, Visibility = Visibility.Collapsed };
        var arc = new Path { Data = Geometry.Parse("M0,13 A13,13 0 0 0 13,0"), Stroke = t.Ink2, StrokeThickness = 2.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 9, 9), Opacity = 0 };
        var grip = new Grid { Width = 28, Height = 28, Background = Brushes.Transparent, Cursor = Cursors.SizeNWSE, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Children = { arc } }.Name("调整大小");
        // A faint name in its place while it is hidden. The whole place answers to the pointer, but not to one that only passes.
        sign = Kit.Text(z.Name, 13, t.Sky, Kit.Mid).M(7); var faint = Kit.Line(Kit.Icon("grid", 17, t.Sky), sign); faint.Opacity = .5; faint.Effect = b.Win.Halo; faint.HorizontalAlignment = HorizontalAlignment.Center; faint.VerticalAlignment = VerticalAlignment.Center; faint.CacheMode = new BitmapCache(b.Win.Mon.Scale);
        spot = new Border { Background = Brushes.Transparent, Child = faint, Opacity = 0, IsHitTestVisible = false, AllowDrop = true }; System.Windows.Controls.Panel.SetZIndex(spot, -1); b.Win.Scene.Root.Children.Add(spot); dwell.Tick += (_, _) => { dwell.Stop(); if (spot.IsMouseOver) b.Open(this); };
        spot.MouseEnter += (_, _) => dwell.Start(); spot.MouseLeave += (_, _) => dwell.Stop(); spot.DragEnter += (_, _) => b.Open(this);
        body = new Grid { Children = { glow, hint, port, head, rail, grip } }; P = b.Win.Scene.Add(ZoneBoard.Round, body); P.Host!.AllowDrop = true; P.Host.Cursor = Cursors.Arrow;

        var h = P.Host; h.MouseEnter += (_, _) => Kit.Fade(arc, .75); h.MouseLeave += (_, _) => Kit.Fade(arc, 0);
        h.DragEnter += (_, e) => b.Hover(this, e); h.DragOver += (_, e) => b.Hover(this, e); h.DragLeave += (_, _) => ZoneBoard.Gone(); h.Drop += (_, e) => b.Receive(this, e);
        h.MouseWheel += (_, e) => { if (b.Wheel(this, e.Delta)) e.Handled = true; };
        double held = 0; rail.MouseLeftButtonDown += (_, e) => { e.Handled = true; double y = e.GetPosition(rail).Y, top = thumb.Margin.Top; held = y >= top && y <= top + thumb.Height ? y - top : thumb.Height / 2; rail.CaptureMouse(); Slide(y); };
        rail.MouseMove += (_, e) => { if (rail.IsMouseCaptured) Slide(e.GetPosition(rail).Y); }; rail.MouseLeftButtonUp += (_, e) => { e.Handled = true; rail.ReleaseMouseCapture(); }; void Slide(double y) => Scroll((y - held) / Math.Max(rail.ActualHeight - thumb.Height, 1) * Far, 0);
        rail.MouseEnter += (_, _) => Kit.Fade(thumb, .9); rail.MouseLeave += (_, _) => Kit.Fade(thumb, .55);
        box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Escape) { e.Handled = true; Done(e.Key == Key.Enter); } }; box.LostKeyboardFocus += (_, _) => Done(true);

        // Dragging the glass moves the folder, dragging its corner changes the size.
        Point from = default; Vector off = default; bool down = false; h.MouseLeftButtonDown += (_, e) =>
        {
            if (DesktopLayer.Inside(e.OriginalSource as DependencyObject)) return; if (e.ClickCount == 2 && e.GetPosition(h).Y < Zones.Head) { Rename(); return; }
            down = true; from = e.GetPosition(b.Win); off = from - new Point(P.X, P.Y); h.CaptureMouse();
        };
        h.MouseMove += (_, e) => { if (!down) return; var p = e.GetPosition(b.Win); if ((p - from).Length < 7) return; down = false; Haul.Start(b.Win, off, null, Z); };
        void End() => down = false; h.MouseLeftButtonUp += (_, _) => { if (down) h.ReleaseMouseCapture(); End(); }; h.LostMouseCapture += (_, e) => { if (e.OriginalSource == h) End(); };
        Point start = default; Size was = default; bool pull = false; grip.MouseLeftButtonDown += (_, e) => { e.Handled = true; pull = true; start = e.GetPosition(b.Win); was = new Size(Z.W, Z.H); grip.CaptureMouse(); };
        grip.MouseMove += (_, e) => { if (!pull) return; var d = e.GetPosition(b.Win) - start; b.Resize(this, was.Width + d.X, was.Height + d.Y); }; grip.MouseLeftButtonUp += (_, e) => { e.Handled = true; grip.ReleaseMouseCapture(); }; grip.LostMouseCapture += (_, _) => { if (!pull) return; pull = false; b.Resized(); };
    }
    readonly Border spot; readonly TextBlock sign; readonly DispatcherTimer dwell = new() { Interval = TimeSpan.FromMilliseconds(120) };
    /// <summary>Shows or hides the sign that stands in for the folder.</summary>
    public void Mark(bool on)
    {
        if (on) { Canvas.SetLeft(spot, Spot.X); Canvas.SetTop(spot, Spot.Y); spot.Width = Z.W; spot.Height = Z.H; sign.Text = Z.Name; } if (spot.IsHitTestVisible == on) return; spot.IsHitTestVisible = on; dwell.Stop(); Kit.Fade(spot, on ? 1 : 0, on ? 320 : 120);
    }
    public void Drop() { dwell.Stop(); Board.Win.Scene.Root.Children.Remove(spot); }
    internal string DevMark() => $"sign {spot.IsHitTestVisible} at {Canvas.GetLeft(spot):F0},{Canvas.GetTop(spot):F0} {spot.Width:F0}x{spot.Height:F0} hit {Board.Win.InputHitTest(new Point(Spot.X + 12, Spot.Y + 12)) == spot}";
    public void Glow(bool on) => Kit.Fade(glow, on ? 1 : 0, 140);
    public void Leave() { if (P.On) P.Leave(P.TX + P.TW / 2, P.TY + P.TH / 2); }
    /// <summary>Scrolls to this offset, as far as there are icons. False if it is there already.</summary>
    public bool Scroll(double to, int ms = 170)
    {
        to = Math.Clamp(to, 0, Far); double track = Math.Max(Z.H - Zones.Head - 32, 1), size = Math.Max(track * Zones.Tall(Z) / Math.Max(Zones.Length(Z), 1), 22); rail.Visibility = Overflows ? Visibility.Visible : Visibility.Collapsed;
        if (Overflows) { thumb.Height = Math.Min(size, track); thumb.Margin = new Thickness(0, (track - thumb.Height) * to / Far, 0, 0); } if (Math.Abs(to - Offset) < .01) return false;
        Offset = to; Board.Win.Scene.Stir(ms); slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }); return true;
    }
    /// <summary>Scrolls just far enough to show this icon.</summary>
    public void Reveal(ZoneItem i) { if (i.Y < Offset) Scroll(i.Y); else if (i.Y + Zones.CellH > Offset + Zones.Tall(Z)) Scroll(i.Y + Zones.CellH - Zones.Tall(Z)); }
    /// <summary>Shows how the icons would stand, without changing anything. Null puts them back.</summary>
    public void Show(Dictionary<ZoneItem, Point>? p) { plan = p; foreach (var i in icons) i.Glide(Place(i.Item)); }
    Point Place(ZoneItem i) => plan != null && plan.TryGetValue(i, out var p) ? p : new Point(i.X, i.Y);
    public void Refresh()
    {
        body.Width = Z.W; body.Height = Z.H; if (title.Text != Z.Name) title.Text = Z.Name; hint.Visibility = Z.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var i in icons.Where(i => !Z.Items.Contains(i.Item)).ToList()) { icons.Remove(i); area.Children.Remove(i); }
        ZoneItem? added = null; foreach (var it in Z.Items) { var i = icons.Find(x => x.Item == it); if (i == null) { icons.Add(i = new ZoneIcon(this, it)); i.Wire(); i.Jump(Place(it)); area.Children.Add(i); if (Board.Win.IsLoaded && filled) { Kit.FadeIn(i); added = it; } } else i.Glide(Place(it)); }
        filled = true; Scroll(Offset); if (added != null) Reveal(added);
    }

    public void Rename() { Board.Open(this); editing = true; box.Text = Z.Name; edit.Visibility = Visibility.Visible; title.Visibility = Visibility.Hidden; Board.Win.Front(); box.Focus(); box.SelectAll(); }
    void Done(bool keep)
    {
        if (!editing) return; editing = false; var n = box.Text.Trim(); edit.Visibility = Visibility.Collapsed; title.Visibility = Visibility.Visible; if (box.IsKeyboardFocused) Keyboard.ClearFocus(); if (keep && n != "" && n != Z.Name) { Z.Name = n; Store.Touch(); }
    }
    /// <summary>The Windows dialog for choosing folders. Opened after the menu has closed, so that it does not close with it.</summary>
    void PickFolder() => Board.Win.Dispatcher.BeginInvoke(() =>
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = $"选择要放进「{Z.Name}」的文件夹", Multiselect = true }; Board.Win.Front(); if (d.ShowDialog(Board.Win) == true && Store.S.Zones.Contains(Z)) ZoneBoard.Add(Z, d.FolderNames);
    }, DispatcherPriority.ApplicationIdle);
    public void Menu()
    {
        var l = new List<(string, string, Action)> { ("plus", "添加应用、文件夹或文件", () => App.PickFor(Z)), ("files", "从磁盘选择文件夹", PickFolder), ("edit", "重命名", Rename) }; if (Z.Items.Count > 1) l.Add(("grid", "整理图标", () => { Zones.Tidy(Z); Store.Touch(); }));
        l.AddRange([("hide", $"在{Modes.Now.name}模式中隐藏", () => { Store.S.Now.On[Z.Key] = false; Store.Touch(); App.Toast($"已隐藏「{Z.Name}」，可在设置里重新打开"); }), .. App.Moves(Board.Win.Mon, to => Z.Screen = to), ("bin", "删除大文件夹", () => Zones.AskRemove(T, Z)), ("gear", "设置", () => App.ShowSettings("zones"))]); MenuWindow.Show(T, l);
    }
}

/// <summary>An app, folder or file inside a large folder. A click opens it, dragging moves it.</summary>
public sealed class ZoneIcon : Btn
{
    public readonly ZoneItem Item; public readonly ZoneView View; Point at;
    public ZoneIcon(ZoneView v, ZoneItem i) : base(v.T)
    {
        View = v; Item = i; Dress(this, v.T, i);
    }
    /// <summary>The picture and the name of an entry.</summary>
    public static Btn Dress(Btn b, Theme t, ZoneItem i)
    {
        b.Width = Zones.CellW; b.Height = Zones.CellH; b.Radius = 17; var name = Kit.Text(i.Name, 12.5, t.Ink).M(0, 7); name.TextAlignment = TextAlignment.Center; name.MaxWidth = Zones.CellW - 6; b.Content = Kit.Stack(new Tile(50, Apps.FromPin(i)) { HorizontalAlignment = HorizontalAlignment.Center }, name); b.Name(i.Name); if (i.Name.Length > 6) b.ToolTip = i.Name; return b;
    }
    public void Wire()
    {
        var b = View.Board; Point from = default; bool down = false, dragged = false; Click += (_, _) => { if (!dragged) Apps.Open(Item.Target); };
        PreviewMouseLeftButtonDown += (_, e) => { down = true; dragged = false; from = e.GetPosition(b.Win); };
        PreviewMouseMove += (_, e) => { if (!down || e.LeftButton != MouseButtonState.Pressed) return; var p = e.GetPosition(b.Win); if (!dragged) { if ((p - from).Length < 6) return; dragged = true; b.Lift(this, from); } ZoneBoard.Follow(); };
        PreviewMouseLeftButtonUp += (_, e) => { down = false; if (!dragged) return; ZoneBoard.Follow(); ZoneBoard.Release(); Dispatcher.BeginInvoke(() => dragged = false, DispatcherPriority.Background); };   // the click that follows must not open it
        LostMouseCapture += (_, _) => { down = false; if (dragged) ZoneBoard.Cancel(); }; MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(); };
        GotKeyboardFocus += (_, _) => { if (InputManager.Current.MostRecentInputDevice is KeyboardDevice) View.Reveal(Item); };
    }
    public void Jump(Point p) { at = p; BeginAnimation(Canvas.LeftProperty, null); BeginAnimation(Canvas.TopProperty, null); Canvas.SetLeft(this, p.X); Canvas.SetTop(this, p.Y); }
    public void Glide(Point p) { if (p == at) return; at = p; View.Board.Win.Scene.Stir(260); foreach (var (k, v) in new[] { (Canvas.LeftProperty, p.X), (Canvas.TopProperty, p.Y) }) BeginAnimation(k, new DoubleAnimation(v, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }); }
    public void Menu() => Menu(View.T, View.Z, Item);
    public static void Menu(Theme t, Zone z, ZoneItem i)
    {
        var l = new List<(string, string, Action)> { ("window", "打开", () => Apps.Open(i.Target)) }; var file = File.Exists(i.Target) || Directory.Exists(i.Target) ? i.Target : File.Exists(i.Exe) ? i.Exe : null;
        if (file != null) l.Add(("files", "打开所在位置", () => { try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose(); } catch (Exception e) { Log.Write("show " + file, e); } }));
        l.Add(("pin", "固定到 Dock", () => { Dock.Pin(Apps.FromPin(i)); App.Toast($"已把 {i.Name} 固定到 Dock"); })); l.Add(("hide", $"从「{z.Name}」移出", () => { z.Items.Remove(i); Store.Touch(); })); MenuWindow.Show(t, l);
    }
}
