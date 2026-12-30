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
    public const double CellW = 84, CellH = 88, Pad = 16, Head = 48, Foot = 14, Gap = 14;
    public const double MinW = Pad * 2 + CellW * 2, MinH = Head + CellH + Foot, NewW = Pad * 2 + CellW * 4, NewH = Head + CellH * 2 + Foot;
    const double Slack = 6;                       // icons may stand this much closer than their full cells
    /// <summary>The largest a folder may grow by itself. Follows the screen.</summary>
    public static Size Limit = new(1200, 700);

    public static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    public static bool Has(Zone z, string target) => z.Items.Any(i => Same(i.Target, target));
    static Rect Cell(ZoneItem i) => new(i.X, i.Y, CellW, CellH);
    static Rect Area(Zone z) => new(0, 0, Math.Max(z.W - Pad * 2, CellW), Math.Max(z.H - Head - Foot, CellH));
    /// <summary>The smallest size that still shows every icon where it is.</summary>
    public static Size Least(Zone z) => z.Items.Count == 0 ? new(MinW, MinH) : new(Math.Max(MinW, z.Items.Max(i => i.X) + CellW + Pad * 2), Math.Max(MinH, z.Items.Max(i => i.Y) + CellH + Head + Foot));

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

    /// <summary>Adds an entry, or moves the one for the same target. Without a position a new one takes the first free place, reading left to right.</summary>
    public static ZoneItem Put(Zone z, Pin p, Point? at = null)
    {
        var i = z.Items.FirstOrDefault(x => Same(x.Target, p.Target)); if (i != null && at == null) return i; if (i != null) z.Items.Remove(i);
        i ??= p as ZoneItem ?? new ZoneItem { Name = p.Name, Target = p.Target, Exe = p.Exe, Aumid = p.Aumid }; var q = Spot(z, at); i.X = Math.Round(q.X, 1); i.Y = Math.Round(q.Y, 1); z.Items.Add(i); return i;
    }
    static Point Spot(Zone z, Point? at)
    {
        var taken = z.Items.Select(Cell).ToList(); var room = Area(z);
        if (at == null) for (double y = 0; y + CellH <= room.Height + 1; y += CellH) for (double x = 0; x + CellW <= room.Width + 1; x += CellW) if (Free(x, y, new Size(CellW, CellH), taken, -Slack)) return new Point(x, y);
        var p = at ?? default; if (at != null) p = new Point(Snap(p.X, z.Items.Select(i => i.X).Append(0), 7), Snap(p.Y, z.Items.Select(i => i.Y).Append(0), 7));
        if (Nearest(new Rect(p, new Size(CellW, CellH)), taken, room, 0, -Slack) is { } q) return q;
        // Full: one more row, or one more column once the screen is not high enough.
        double low = taken.Max(t => t.Bottom), h = low + CellH + Head + Foot; if (h <= Limit.Height || z.W + CellW > Limit.Width) { z.H = Math.Max(z.H, h); return new Point(0, low); }
        double side = Math.Max(taken.Max(t => t.Right), room.Width); z.W = side + CellW + Pad * 2; return new Point(side, 0);
    }
    /// <summary>Lines the icons up in rows, in the order they are seen now.</summary>
    public static void Tidy(Zone z)
    {
        int n = z.Items.Count, cols = 1, rows = 1; if (n == 0) return; void Count() { cols = Math.Max(1, (int)((Area(z).Width + 1) / CellW)); rows = (n + cols - 1) / cols; }
        for (Count(); rows * CellH + Head + Foot > Limit.Height && z.W + CellW <= Limit.Width; Count()) z.W += CellW;
        int k = 0; foreach (var i in z.Items.OrderBy(i => Math.Round(i.Y / CellH)).ThenBy(i => i.X).ToList()) { i.X = k % cols * CellW; i.Y = k / cols * CellH; k++; }
        z.H = Math.Max(z.H, rows * CellH + Head + Foot);
    }
    public static void Remove(Zone z) { Store.S.Zones.Remove(z); foreach (var m in Store.S.Modes.Values) m.On.Remove(z.Key); Store.Touch(); }
    /// <summary>Removes an empty folder at once and asks first if there is something in it.</summary>
    public static void AskRemove(Theme t, Zone z)
    {
        if (z.Items.Count == 0) Remove(z); else MenuWindow.Show(t, [("bin", $"删除「{z.Name}」，里面的文件不受影响", () => Remove(z)), ("close", "取消", () => { })]);
    }
}

/// <summary>The large folders on the desktop layer: where they stand, and everything that is dragged.</summary>
public sealed class ZoneBoard
{
    public const double Round = 27;               // corner radius, as the widgets have
    public readonly DesktopLayer Win; readonly List<ZoneView> views = []; ZoneView? active, over; bool sizing; Rect clock; static Settings S => Store.S;
    ZoneIcon? held, ghost; Vector grab;
    public ZoneBoard(DesktopLayer w) { Win = w; w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && held != null) { Cancel(); e.Handled = true; } }; }

    /// <summary>The part of the screen a folder may use.</summary>
    Rect Room { get { double l = 10 + Dock.Room("left"), t = TopBar.Reserve + 6 + Dock.Room("top"); return new Rect(l, t, Math.Max(Win.Mon.Width - l - 10 - Dock.Room("right"), 300), Math.Max(Win.Mon.Height - t - 10 - Dock.Room("bottom"), 300)); } }
    /// <summary>What the widgets have to keep clear of.</summary>
    public List<Rect> Taken => views.Where(v => v.P.On).Select(v => v.Box).ToList();

    /// <summary>Brings the views in line with the settings. A saved position is only changed by the user: if the screen or the clock leaves no room there, the folder stands aside for the time being.</summary>
    public void Arrange(Rect clock)
    {
        this.clock = clock; var room = Room; Zones.Limit = room.Size;
        foreach (var v in views.Where(v => !S.Zones.Contains(v.Z)).ToList()) if (v.P.On) v.Leave(); else if (!v.P.Shown) { Win.Scene.Panels.Remove(v.P); Win.Scene.Root.Children.Remove(v.P.Host!); views.Remove(v); }
        foreach (var z in S.Zones) if (!views.Any(v => v.Z == z)) views.Add(new ZoneView(this, z));
        var done = new List<Rect> { clock };
        foreach (var v in views.Where(v => S.Zones.Contains(v.Z)).OrderBy(v => v == active && sizing ? -1 : S.Zones.IndexOf(v.Z)).ToList())
        {
            if (!S.Shows(v.Z)) { v.Leave(); continue; } v.Refresh(); if (v == active && !sizing) { v.P.TW = v.Z.W; v.P.TH = v.Z.H; continue; }
            var want = new Rect(v.Z.X, v.Z.Y, v.Z.W, v.Z.H); var at = v == active ? want.TopLeft : Zones.Nearest(want, done, room, Zones.Gap, 6) ?? Within(want, room);
            v.P.Origin = new Point(at.X + want.Width / 2, at.Y + want.Height / 2); v.P.Target(at.X, at.Y, want.Width, want.Height); done.Add(v.Box);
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
        var z = new Zone { Name = name }; var others = Taken; others.Add(clock); var q = Zones.Nearest(new Rect(p.X, p.Y, z.W, z.H), others, room, Zones.Gap, 6) ?? Within(new Rect(p.X, p.Y, z.W, z.H), room); z.X = q.X; z.Y = q.Y; S.Zones.Add(z); Store.Touch();
        if (!S.Shows(z)) App.Toast("已新建。把信息度调高一点就能看到它"); else if (rename) Win.Dispatcher.BeginInvoke(() => views.FirstOrDefault(v => v.Z == z)?.Rename(), DispatcherPriority.Input); return z;
    }
    /// <summary>Opens the menu of the folder at this point. False if there is none.</summary>
    public bool Menu(Point p) { if (At(p) is not { } v) return false; v.Menu(); return true; }
    public void Move(ZoneView v, Point to) { active = v; sizing = false; Raise(v.P.Host!, 5); var p = Within(new Rect(to.X, to.Y, v.Z.W, v.Z.H), Room); v.P.TX = p.X; v.P.TY = p.Y; Win.Arrange(); }
    public void Moved(ZoneView v)
    {
        active = null; Raise(v.P.Host!, 0); var room = Room; var o = views.Where(x => x != v && x.P.On).Select(x => x.Box).ToList(); var z = v.Z; double l = DesktopLayer.Edge + Dock.Room("left"), r = Win.Mon.Width - DesktopLayer.Edge - Dock.Room("right");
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
        foreach (var o in views.Where(x => x != v && x.P.On)) { if (Zones.Nearest(o.Box, done, room, Zones.Gap, 6) is not { } q) return false; plan.Add((o, q)); done.Add(new Rect(q, o.Box.Size)); }
        foreach (var (o, q) in plan) Save(o, q); return true;
    }
    public void Resize(ZoneView v, double w, double h)
    {
        if (active != v) { active = v; sizing = true; v.Z.X = v.P.TX; v.Z.Y = v.P.TY; } var room = Room; var min = Zones.Least(v.Z);
        v.Z.W = Math.Round(Math.Clamp(w, min.Width, Math.Max(room.Right - v.Z.X, min.Width))); v.Z.H = Math.Round(Math.Clamp(h, min.Height, Math.Max(room.Bottom - v.Z.Y, min.Height))); Win.Arrange();
    }
    /// <summary>Neighbours that made way for the larger folder keep their new places.</summary>
    public void Resized() { if (active == null) return; active = null; sizing = false; foreach (var v in views.Where(v => v.P.On)) Save(v, new Point(v.P.TX, v.P.TY)); Store.Touch(); }

    // ---- The icons ----
    ZoneView? At(Point p) => views.LastOrDefault(v => v.P.On && v.Box.Contains(p));
    void Aim(ZoneView? v) { if (over == v) return; over?.Glow(false); over = v; v?.Glow(true); }
    /// <summary>The icon leaves its place. A copy follows the pointer, because a folder clips what is inside it.</summary>
    public void Lift(ZoneIcon i, Point p)
    {
        held = i; var o = i.View.Origin; grab = p - new Point(o.X + i.Item.X, o.Y + i.Item.Y); ghost = new ZoneIcon(i.View, i.Item) { IsHitTestVisible = false, Focusable = false, RenderTransformOrigin = new Point(.5, .4), RenderTransform = new ScaleTransform(1.08, 1.08) };
        Win.Scene.Root.Children.Add(ghost); Raise(ghost, 20); Kit.Fade(i, .22, 120); Carry(p);
    }
    public void Carry(Point p) { if (ghost == null) return; Canvas.SetLeft(ghost, p.X - grab.X); Canvas.SetTop(ghost, p.Y - grab.Y); Aim(At(p)); }
    /// <summary>Let go over a folder, the icon stays there. Anywhere else it goes back.</summary>
    public void Drop(Point p)
    {
        if (held is not { } i) return; var to = At(p); if (to == null) { Cancel(); return; } var q = p - grab - (Vector)to.Origin; var from = i.View;
        if (to == from) i.Jump(q); else from.Z.Items.Remove(i.Item); Zones.Put(to.Z, i.Item, q); Cancel(); Store.Touch();
    }
    public void Cancel() { if (ghost != null) Win.Scene.Root.Children.Remove(ghost); if (held != null) Kit.Fade(held, 1, 120); held = ghost = null; Aim(null); }

    // ---- From folder windows ----
    static bool Files(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) && (e.AllowedEffects & (DragDropEffects.Link | DragDropEffects.Copy)) != 0;
    /// <summary>Never answers "move": the files stay where they are.</summary>
    public void Hover(ZoneView v, DragEventArgs e) { bool ok = Files(e); e.Effects = !ok ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy; e.Handled = true; Aim(ok ? v : null); }
    public void Gone() => Aim(null);
    public void Receive(ZoneView v, DragEventArgs e)
    {
        Hover(v, e); Aim(null); if (!Files(e) || e.Data.GetData(DataFormats.FileDrop) is not string[] l) return; var p = e.GetPosition(Win); Win.Dispatcher.BeginInvoke(() => Add(v.Z, l, p - (Vector)v.Origin - new Vector(Zones.CellW / 2, Zones.CellH * .4)));
    }
    public static void Add(Zone z, IReadOnlyList<string> paths, Point? at = null)
    {
        int n = z.Items.Count; for (int k = 0; k < paths.Count; k++) Zones.Put(z, Apps.FromPath(paths[k]), at is { } p ? new Point(p.X + k * Zones.CellW, p.Y) : null); Store.Touch(); if (z.Items.Count == n && at == null) App.Toast($"「{z.Name}」里已经有了");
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
            case "cancel": Cancel(); active = null; Win.Arrange(); break;
            case "tidy": Zones.Tidy(V().Z); Store.Touch(); break;
            case "rename": V().Rename(); break;
            case "menu": V().Menu(); break;
            case "imenu": I().Menu(); break;
            case "pick": App.PickFor(V().Z); break;
            case "del": Zones.Remove(V().Z); break;
            case "hide": S.Now.On[V().Z.Key] = false; Store.Touch(); break;
            case "clear": S.Zones.Clear(); Store.Touch(); break;
        }
        return string.Join("; ", views.Select(v => $"{v.Z.Name} saved {v.Z.X:F0},{v.Z.Y:F0} shown {v.P.On} at {v.P.TX:F0},{v.P.TY:F0} {v.Z.W:F0}x{v.Z.H:F0} [{string.Join(" ", v.Z.Items.Select(i => $"{i.Name}@{i.X:F0},{i.Y:F0}"))}]")) + $" clock {clock.X:F0},{clock.Y:F0} {clock.Width:F0}x{clock.Height:F0} room {Room}";
    }
}

/// <summary>One large folder: a name, a plus button and the icons.</summary>
public sealed class ZoneView
{
    public readonly Zone Z; public readonly Panel P; public readonly ZoneBoard Board; public Theme T => Board.Win.T; readonly Grid body; readonly Canvas area = new(); readonly TextBlock title, hint; readonly TextBox box; readonly FrameworkElement edit; readonly Border glow; readonly List<ZoneIcon> icons = []; bool editing;
    public Rect Box => new(P.TX, P.TY, Z.W, Z.H);
    /// <summary>Top left of the icon area in the window.</summary>
    public Point Origin => new(P.TX + Zones.Pad, P.TY + Zones.Head);
    internal ZoneIcon Icon(int i) => icons.First(x => x.Item == Z.Items[i]);

    public ZoneView(ZoneBoard b, Zone z)
    {
        Board = b; Z = z; var t = b.Win.T; title = Kit.Text(z.Name, 15, t.Ink, Kit.Bold); edit = Input.Make(t, "名称", 15, out box); box.FontWeight = Kit.Bold; box.MaxLength = 20; edit.Visibility = Visibility.Collapsed; edit.Margin = new Thickness(-2, 0, 0, 0);
        var plus = new Btn(t, Kit.Icon("plus", 19, t.Ink2), () => App.PickFor(z)) { Width = 30, Height = 30, Radius = 15 }.Name("添加应用、文件夹或文件"); plus.ToolTip = "添加应用、文件夹或文件"; var head = Kit.Row("*a", new Grid { Children = { title, edit } }, plus).M(20, 6, 13, 0); head.Height = Zones.Head - 6; head.VerticalAlignment = VerticalAlignment.Top;
        hint = Kit.Text("把文件夹或应用拖到这里\n也可以点右上角的加号", 13, t.Ink2).M(20, Zones.Head - 14, 20, 0); hint.TextWrapping = TextWrapping.Wrap; hint.TextAlignment = TextAlignment.Center; hint.LineHeight = 21; hint.IsHitTestVisible = false; hint.HorizontalAlignment = HorizontalAlignment.Center;
        glow = new Border { CornerRadius = new CornerRadius(ZoneBoard.Round), BorderThickness = new Thickness(2), BorderBrush = t.Accent, Background = t.Fill, Opacity = 0, IsHitTestVisible = false }; area.Margin = new Thickness(Zones.Pad, Zones.Head, 0, 0);
        var arc = new Path { Data = Geometry.Parse("M0,13 A13,13 0 0 0 13,0"), Stroke = t.Ink2, StrokeThickness = 2.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 9, 9), Opacity = 0 };
        var grip = new Grid { Width = 28, Height = 28, Background = Brushes.Transparent, Cursor = Cursors.SizeNWSE, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Children = { arc } }.Name("调整大小");
        body = new Grid { Children = { glow, hint, area, head, grip } }; P = b.Win.Scene.Add(ZoneBoard.Round); P.Body = body; P.Host = new Canvas { Visibility = Visibility.Hidden, Background = Brushes.Transparent, AllowDrop = true, Cursor = Cursors.Arrow }; P.Host.Children.Add(body); b.Win.Scene.Root.Children.Add(P.Host);

        var h = P.Host; h.MouseEnter += (_, _) => Kit.Fade(arc, .75); h.MouseLeave += (_, _) => Kit.Fade(arc, 0);
        h.DragEnter += (_, e) => b.Hover(this, e); h.DragOver += (_, e) => b.Hover(this, e); h.DragLeave += (_, _) => b.Gone(); h.Drop += (_, e) => b.Receive(this, e);
        box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Escape) { e.Handled = true; Done(e.Key == Key.Enter); } }; box.LostKeyboardFocus += (_, _) => Done(true);

        // Dragging the glass moves the folder, dragging its corner changes the size.
        Point from = default; Vector off = default; bool down = false, moved = false; h.MouseLeftButtonDown += (_, e) =>
        {
            if (DesktopLayer.Inside(e.OriginalSource as DependencyObject)) return; if (e.ClickCount == 2 && e.GetPosition(h).Y < Zones.Head) { Rename(); return; }
            down = true; moved = false; from = e.GetPosition(b.Win); off = from - new Point(P.X, P.Y); h.CaptureMouse();
        };
        h.MouseMove += (_, e) => { if (!down) return; var p = e.GetPosition(b.Win); if (!moved && (p - from).Length < 7) return; moved = true; b.Move(this, p - off); };
        void End() { if (!down) return; down = false; if (moved) b.Moved(this); } h.MouseLeftButtonUp += (_, _) => { if (down) h.ReleaseMouseCapture(); End(); }; h.LostMouseCapture += (_, e) => { if (e.OriginalSource == h) End(); };
        Point start = default; Size was = default; bool pull = false; grip.MouseLeftButtonDown += (_, e) => { e.Handled = true; pull = true; start = e.GetPosition(b.Win); was = new Size(Z.W, Z.H); grip.CaptureMouse(); };
        grip.MouseMove += (_, e) => { if (!pull) return; var d = e.GetPosition(b.Win) - start; b.Resize(this, was.Width + d.X, was.Height + d.Y); }; grip.MouseLeftButtonUp += (_, e) => { e.Handled = true; grip.ReleaseMouseCapture(); }; grip.LostMouseCapture += (_, _) => { if (!pull) return; pull = false; b.Resized(); };
    }
    public void Glow(bool on) => Kit.Fade(glow, on ? 1 : 0, 140);
    public void Leave() { if (P.On) P.Leave(P.TX + P.TW / 2, P.TY + P.TH / 2); }
    public void Refresh()
    {
        body.Width = Z.W; body.Height = Z.H; if (title.Text != Z.Name) title.Text = Z.Name; hint.Visibility = Z.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var i in icons.Where(i => !Z.Items.Contains(i.Item)).ToList()) { icons.Remove(i); area.Children.Remove(i); }
        foreach (var it in Z.Items) { var i = icons.Find(x => x.Item == it); if (i == null) { icons.Add(i = new ZoneIcon(this, it)); i.Wire(); i.Jump(new Point(it.X, it.Y)); area.Children.Add(i); if (Board.Win.IsLoaded) Kit.FadeIn(i); } else i.Glide(new Point(it.X, it.Y)); }
    }

    public void Rename() { editing = true; box.Text = Z.Name; edit.Visibility = Visibility.Visible; title.Visibility = Visibility.Hidden; Board.Win.Front(); box.Focus(); box.SelectAll(); }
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
        l.AddRange([("hide", $"在{Modes.Now.name}模式中隐藏", () => { Store.S.Now.On[Z.Key] = false; Store.Touch(); App.Toast($"已隐藏「{Z.Name}」，可在设置里重新打开"); }), ("bin", "删除大文件夹", () => Zones.AskRemove(T, Z)), ("gear", "设置", () => App.ShowSettings("zones"))]); MenuWindow.Show(T, l);
    }
}

/// <summary>An app, folder or file inside a large folder. A click opens it, dragging moves it.</summary>
public sealed class ZoneIcon : Btn
{
    public readonly ZoneItem Item; public readonly ZoneView View; readonly AppEntry app; Point at;
    public ZoneIcon(ZoneView v, ZoneItem i) : base(v.T)
    {
        View = v; Item = i; app = Apps.FromPin(i); Width = Zones.CellW; Height = Zones.CellH; Radius = 17; var name = Kit.Text(i.Name, 12.5, v.T.Ink).M(0, 7); name.TextAlignment = TextAlignment.Center; name.MaxWidth = Zones.CellW - 6; Content = Kit.Stack(new Tile(50, app) { HorizontalAlignment = HorizontalAlignment.Center }, name); this.Name(i.Name); if (i.Name.Length > 6) ToolTip = i.Name;
    }
    public void Wire()
    {
        var b = View.Board; Point from = default; bool down = false, dragged = false; Click += (_, _) => { if (!dragged) Apps.Open(Item.Target); };
        PreviewMouseLeftButtonDown += (_, e) => { down = true; dragged = false; from = e.GetPosition(b.Win); };
        PreviewMouseMove += (_, e) => { if (!down || e.LeftButton != MouseButtonState.Pressed) return; var p = e.GetPosition(b.Win); if (!dragged) { if ((p - from).Length < 6) return; dragged = true; b.Lift(this, from); } b.Carry(p); };
        PreviewMouseLeftButtonUp += (_, e) => { down = false; if (!dragged) return; b.Drop(e.GetPosition(b.Win)); Dispatcher.BeginInvoke(() => dragged = false, DispatcherPriority.Background); };   // the click that follows must not open it
        LostMouseCapture += (_, _) => { down = false; if (dragged) b.Cancel(); }; MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(); };
    }
    public void Jump(Point p) { at = p; BeginAnimation(Canvas.LeftProperty, null); BeginAnimation(Canvas.TopProperty, null); Canvas.SetLeft(this, p.X); Canvas.SetTop(this, p.Y); }
    public void Glide(Point p) { if (p == at) return; at = p; foreach (var (k, v) in new[] { (Canvas.LeftProperty, p.X), (Canvas.TopProperty, p.Y) }) BeginAnimation(k, new DoubleAnimation(v, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }); }
    public void Menu()
    {
        var l = new List<(string, string, Action)> { ("window", "打开", () => Apps.Open(Item.Target)) }; var file = File.Exists(Item.Target) || Directory.Exists(Item.Target) ? Item.Target : File.Exists(Item.Exe) ? Item.Exe : null;
        if (file != null) l.Add(("files", "打开所在位置", () => { try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose(); } catch (Exception e) { Log.Write("show " + file, e); } }));
        l.Add(("pin", "固定到 Dock", () => { Dock.Pin(app); App.Toast($"已把 {Item.Name} 固定到 Dock"); })); l.Add(("hide", $"从「{View.Z.Name}」移出", () => { View.Z.Items.Remove(Item); Store.Touch(); })); MenuWindow.Show(T(), l);
    }
    Theme T() => View.T;
}
