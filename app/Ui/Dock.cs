using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Droplet;

/// <summary>Pinned and running apps. The glass swells around the icon under the pointer.</summary>
public sealed class Dock : SceneWindow
{
    const double Size = 50, Gap = 10, PadX = 13, High = 70, Low = 10, WinH = 226;   // drawn at this size, then scaled by u
    public const int Min = 36, Max = 76; double u = 1, reserved, asked; DateTime askedAt; string pinSig = ""; static double Wanted => Math.Clamp(Store.S.DockSize, Min, Max) / Size;
    sealed class Item { public string Key = "", Label = ""; public FrameworkElement El = null!; public bool Sep; public double S = 1, Cx; public AppEntry? App; public bool Pinned; public Ellipse? Dot; public Action? Act; public readonly ScaleTransform Sc = new(); public readonly TranslateTransform Tr = new(); public double W => Sep ? 9 : Size; }
    readonly Panel glass, bulge; readonly Canvas tipBox; readonly TextBlock tip; readonly Border tipBg; readonly Rectangle catcher; List<Item> items = []; double px = -1e4, py = -1e4, hover, hide, tipA; bool inside, hidden, shownBulge; Item? drag; readonly DispatcherTimer dwell = new() { Interval = TimeSpan.FromMilliseconds(260) }; double dragX; bool dragged; AppBar? bar;
    static readonly Dictionary<string, AppEntry> cache = [];

    public Dock(Monitor m, Theme t) : base(m, t, Region(m, 0, m.Height - WinH, m.Width, WinH))
    {
        Scene.Shadow = false; glass = Scene.Add(25); bulge = Scene.Add(38); glass.Free = bulge.Free = true; catcher = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) }; Scene.Root.Children.Add(catcher);
        tip = Kit.Text("", 13, t.Ink, Kit.Mid); tipBg = new Border { Background = t.Solid, CornerRadius = new CornerRadius(11), Padding = new Thickness(12, 5, 12, 6), Child = tip, IsHitTestVisible = false, Opacity = 0 }; tipBox = new Canvas { IsHitTestVisible = false }; tipBox.Children.Add(tipBg); Scene.Root.Children.Add(tipBox); System.Windows.Controls.Panel.SetZIndex(tipBox, 9);
        Scene.Extra = Motion; MouseMove += (_, e) => { var p = e.GetPosition(this); px = p.X; py = p.Y; Drag(); Light(e, this); Scene.Wake(); }; MouseWheel += (_, e) => { if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { Store.S.DockSize = Math.Clamp(Store.S.DockSize + Math.Sign(e.Delta) * 2, Min, Max); Store.Touch(false); Resize(); } };
        MouseEnter += (_, _) => { if (hidden) dwell.Start(); else { inside = true; Look(); Scene.Wake(); } }; MouseLeave += (_, _) => { dwell.Stop(); inside = false; Look(); Scene.Wake(); };
        // While an app is in the way, only a deliberate rest on the screen edge brings the Dock back.
        dwell.Tick += (_, _) => { dwell.Stop(); inside = true; Look(); Scene.Wake(); };
        WinList.Changed += Rebuild; Apps.Loaded += OnApps; Rebuild(); Look(); hide = hidden ? 1 : 0; Motion(1);
    }
    void OnApps()
    {
        if (!Store.S.TaskbarRead) { if (TaskbarPins.Import()) Store.S.TaskbarRead = true; else Store.S.Pins ??= Apps.DefaultPins(); Store.Touch(false); }
        cache.Clear(); foreach (var i in items) Scene.Root.Children.Remove(i.El); items = []; Rebuild(); }

    /// <summary>The app a window belongs to: a known app if there is one, otherwise its program file.</summary>
    public static AppEntry Entry(Win w)
    {
        if (cache.TryGetValue(w.Key, out var a)) return a; a = Apps.PinFor(w.Aumid, w.Exe) ?? Apps.ForExe(w.Aumid, w.Exe, w.Title);
        return Apps.All.Count > 0 ? cache[w.Key] = a : a;
    }
    public void Rebuild()
    {
        var sig = string.Join("|", (Store.S.Pins ?? []).Select(p => p.Target)); if (sig != pinSig) { pinSig = sig; cache.Clear(); }
        var want = new List<Item>(); Item Old(string k, Func<Item> make) { var o = items.FirstOrDefault(i => i.Key == k) ?? make(); o.Key = k; want.Add(o); return o; }
        Old("#search", () => Fixed("search", "搜索", App.ToggleSearch)); Old("#s1", Sep); var pins = (Store.S.Pins ?? []).Select(Apps.FromPin).ToList(); var run = WinList.All.GroupBy(Entry).ToDictionary(g => g.Key, g => g.Select(w => w.H).ToList());
        foreach (var a in pins) { var i = Old("a:" + a.Target.ToLowerInvariant(), () => Make(a)); i.Pinned = true; Lamp(i, run.Remove(a)); }
        if (run.Count > 0) { Old("#s2", Sep); foreach (var a in run.Keys.OrderBy(a => { int k = items.FindIndex(i => i.App == a); return k < 0 ? 999 : k; }).Take(Math.Max(2, (int)((Mon.Width - 320) / ((Size + Gap) * Math.Min(Wanted, .84))) - pins.Count))) { var i = Old("a:" + a.Target.ToLowerInvariant(), () => Make(a)); i.Pinned = false; Lamp(i, true); } }
        Old("#s3", Sep); Old("#files", () => Fixed("files", "桌面文件", () => Apps.Open(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)))); Old("#bin", () => Fixed("bin", "回收站", () => Apps.Open("shell:RecycleBinFolder")));
        foreach (var i in items) if (!want.Contains(i)) Scene.Root.Children.Remove(i.El); foreach (var i in want) if (!Scene.Root.Children.Contains(i.El)) Scene.Root.Children.Add(i.El); items = want; Scene.Wake();
    }
    static void Lamp(Item i, bool on) => Kit.Fade(i.Dot!, on ? .85 : 0, 220);
    Item Sep() => new() { Sep = true, El = new Rectangle { Width = 1, Height = 36, Fill = T.Ink, Opacity = .2, IsHitTestVisible = false } };
    Item Place2(Item i, FrameworkElement face)
    {
        i.Dot = new Ellipse { Width = 4, Height = 4, Fill = T.Ink, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false }.M(0, 0, 0, -7); var hop = new Grid { Children = { face }, RenderTransform = new TranslateTransform() }; var g = new Grid { Width = Size, Height = Size, Children = { hop, i.Dot } }; g.Tag = hop;
        var b = new Btn(T, g) { Width = Size, Height = Size, Radius = 14, Focusable = false, RenderTransformOrigin = new Point(.5, 1), RenderTransform = new TransformGroup { Children = { i.Sc, i.Tr } } }.Name(i.Label); b.Click += (_, _) => { if (!dragged) Click(i); }; b.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(i); };
        b.PreviewMouseLeftButtonDown += (_, e) => { dragged = false; if (i.Pinned) { drag = i; dragX = e.GetPosition(this).X; } }; b.PreviewMouseLeftButtonUp += (_, _) => { if (drag != null && dragged) { Store.Touch(false); Dispatcher.BeginInvoke(() => dragged = false, DispatcherPriority.Background); } drag = null; }; i.El = b; return i;
    }
    Item Fixed(string icon, string label, Action act) => Place2(new Item { Label = label, Act = act }, Tile.Glyph(T, icon, Size));
    Item Make(AppEntry a) => Place2(new Item { Label = a.Name, App = a }, new Tile(Size, a));

    void Drag()
    {
        if (drag == null || Mouse.LeftButton != MouseButtonState.Pressed) { drag = null; return; } if (!dragged && Math.Abs(px - dragX) < 12) return; dragged = true; var p = Store.S.Pins!; int from = p.FindIndex(x => "a:" + x.Target.ToLowerInvariant() == drag.Key), to = items.Where(i => i.Pinned && i != drag).Count(i => i.Cx < px); if (from < 0 || from == to || to >= p.Count) return; var q = p[from]; p.RemoveAt(from); p.Insert(to, q); Rebuild();
    }
    static List<Win> Of(AppEntry a) => WinList.All.Where(w => Entry(w) == a).ToList();
    void Click(Item i)
    {
        if (i.Act != null) { i.Act(); return; } var a = i.App!; WinList.Update(); var w = Of(a); if (w.Count == 0 || (Keyboard.Modifiers & ModifierKeys.Shift) != 0) { Hop(i); Apps.Open(a.Target); return; }
        int at = w.FindIndex(x => x.H == WinList.Front); if (at >= 0 && w.Count == 1) Native.ShowWindowAsync(w[0].H, 6); else WinList.Activate(w[at >= 0 ? w.Count - 1 : 0].H);
    }
    static void Hop(Item i) { var h = (Grid)((Grid)((Btn)i.El).Content).Tag; var k = new DoubleAnimationUsingKeyFrames(); foreach (var (t, v) in new[] { (0, 0.0), (200, -20), (400, 0), (510, -6), (620, 0) }) k.KeyFrames.Add(new EasingDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(t)), new SineEase())); ((TranslateTransform)h.RenderTransform).BeginAnimation(TranslateTransform.YProperty, k); }
    void Menu(Item i)
    {
        var l = new List<(string, string, Action)>(); var p = Store.S.Pins ??= []; if (i.App is { } a)
        {
            var w = Of(a); foreach (var x in w.Take(8)) l.Add(("window", x.Title, () => WinList.Activate(x.H))); l.Add(("plus", w.Count > 0 ? "再打开一个" : "打开", () => Apps.Open(a.Target)));
            if (i.Pinned) l.Add(("hide", "从 Dock 移除", () => { p.RemoveAll(x => "a:" + x.Target.ToLowerInvariant() == i.Key); Store.Touch(false); Rebuild(); })); else if (a.Target != "") l.Add(("pin", "固定到 Dock", () => Pin(a)));
            if (a.Exe != null && File.Exists(a.Exe)) l.Add(("files", "打开所在文件夹", () => { try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{a.Exe}\"")?.Dispose(); } catch { } })); if (w.Count > 0) l.Add(("close", w.Count > 1 ? $"关闭全部 {w.Count} 个窗口" : "关闭窗口", () => { foreach (var x in w) Native.PostMessage(x.H, 0x10, 0, 0); }));
        }
        else l.Add(("gear", "Dock 设置", () => App.ShowSettings("system"))); double k = Mon.Scale, y = WinH - Low - High * u; var r = new RECT(base.Place.L + (int)((i.Cx - 25) * k), base.Place.T + (int)(y * k), base.Place.L + (int)((i.Cx + 25) * k), base.Place.T + (int)(WinH * k)); MenuWindow.Show(T, l, true, r);
    }
    internal string DevList() => $"size {Store.S.DockSize} scale {u:F2} height {glass.H:F0} width {glass.W:F0}: " + string.Join(" ", items.Select(i => i.Sep ? "|" : i.Label + (i.App != null && Of(i.App).Count > 0 ? "*" : "")));
    internal void DevPoint(string name) { var i = items.FirstOrDefault(x => x.Label == name); inside = i != null; if (i != null) { px = i.Cx; py = WinH - 40; } Look(); Scene.Wake(); }
    public void Resize() => Scene.Wake();
    public void Verify() => bar?.Verify(Mon.Handle);
    public static void Pin(AppEntry a) { var p = Store.S.Pins ??= []; if (p.Any(x => Apps.Same(Apps.FromPin(x), a))) return; p.Add(a.ToPin()); Store.Touch(false); App.DockChanged(); }

    /// <summary>Decides whether to slide away, depending on the chosen behaviour and what is in the way.</summary>
    public void Look()
    {
        double w = Math.Max(glass.W, 300), k = Mon.Scale; var r = new RECT(Mon.Bounds.L + (int)((Mon.Width - w) / 2 * k), Mon.Bounds.B - (int)((High * u + Low) * k), Mon.Bounds.L + (int)((Mon.Width + w) / 2 * k), Mon.Bounds.B); var m = Store.S.DockHide; double keep = High * Wanted + Low + 6;
        if (m == "always") { if (keep != asked) { asked = keep; askedAt = DateTime.Now; }
            // Wait until the size stops changing: every new reservation resizes all maximised windows.
            if (H != 0 && (bar == null || (keep != reserved && (DateTime.Now - askedAt).TotalMilliseconds > 700))) { bar ??= new AppBar(H, 0x8002, true); reserved = keep; bar.Set(new RECT(Mon.Bounds.L, Mon.Bounds.B - (int)(keep * k), Mon.Bounds.R, Mon.Bounds.B)); } } else if (bar != null) { bar.Remove(); bar = null; }
        bool h = !inside && drag == null && (m == "auto" || (m == "dodge" && WinList.Touches(r))); if (h != hidden) { hidden = h; Scene.Wake(); }
    }
    double Motion(double dt)
    {
        double Ease(double a, double b, double rate) { double n = a + (b - a) * Math.Min(1, dt * rate); return Math.Abs(n - b) < .002 ? b : n; }
        double move = 0, n1 = Ease(hide, hidden ? 1 : 0, 13); move += Math.Abs(n1 - hide) * 20; hide = n1; double W = Mon.Width, natural = items.Sum(i => i.W + Gap) - Gap, u1 = Ease(u, Math.Min(Wanted, (W - 24) / (natural + PadX * 2 + 50)), dt >= 1 ? 1 : 16); move += Math.Abs(u1 - u) * 20; u = u1;   // too many icons shrink to fit, with room left for the swelling under the pointer
        double high = High * u, off = hide * (high + Low + 14), bw = natural * u, top = WinH - Low - high + off;
        bool on = inside && !hidden && py > top - 40 && px > W / 2 - bw / 2 - 30 && px < W / 2 + bw / 2 + 30; double n2 = Ease(hover, on ? 1 : 0, 14); move += Math.Abs(n2 - hover) * 10; hover = n2; double c = W / 2 - bw / 2;
        foreach (var i in items) { double mid = c + i.W * u / 2; c += (i.W + Gap) * u; double g = i.Sep || !App.Full ? 0 : Math.Exp(-Math.Pow((px - mid) / (74 * u), 2)), s = Ease(i.S, 1 + .42 * g * hover, 24); move += Math.Abs(s - i.S) * 10; i.S = s; }
        double tot = (items.Sum(i => (i.Sep ? 9 : Size * i.S) + Gap) - Gap) * u, x = W / 2 - tot / 2, best = 1e9; Item? near = null;
        foreach (var i in items) { double w = (i.Sep ? 9 : Size * i.S) * u; i.Cx = x + w / 2; if (i.Sep) { i.El.Height = 36 * u; Canvas.SetLeft(i.El, i.Cx); Canvas.SetTop(i.El, top + 17 * u); } else { i.Sc.ScaleX = i.Sc.ScaleY = i.S * u; i.Tr.X = i.Cx - Size / 2; i.Tr.Y = top + 60 * u - Size; double q = Math.Abs(px - i.Cx); if (q < best) { best = q; near = i; } } x += w + Gap * u; }
        glass.On = true; glass.R = 25 * u; glass.X = W / 2 - tot / 2 - PadX * u; glass.W = tot + PadX * 2 * u; glass.Y = top; glass.H = high; if (Math.Abs(glass.TW - glass.W) > 60) { glass.TX = glass.X; glass.TY = glass.Y; glass.TW = glass.W; glass.TH = high; Scene.Retint(); }
        double k = near == null ? 0 : hover * Math.Clamp((near.S - 1) / .42, 0, 1); bulge.On = k > .02; double br = 38 * u; bulge.R = br; bulge.K = 44 * k * u; bulge.TA = glass.TA; if (bulge.On) { double bx = shownBulge ? Ease(bulge.X + br, near!.Cx, 22) : near!.Cx; move += Math.Abs(bulge.X + br - bx) * .1; bulge.X = bx - br; bulge.W = bulge.H = br * 2; bulge.Y = top + (44 - 30 * k) * u - br; } else bulge.W = bulge.H = 0; shownBulge = bulge.On;
        bool tipOn = on && near != null && best < 40 * u && drag == null; double a = Ease(tipA, tipOn ? 1 : 0, 16); move += Math.Abs(a - tipA); tipA = a; tipBg.Opacity = a; if (tipOn) { if (tip.Text != near!.Label) tip.Text = near.Label; tipBg.Measure(new Size(400, 60)); Canvas.SetLeft(tipBg, near.Cx - tipBg.DesiredSize.Width / 2); Canvas.SetTop(tipBg, top - 42 - 14 * k * u); }
        // An almost invisible strip keeps the pointer "inside" below the glass, and wakes a hidden Dock from the screen edge.
        double cw = Math.Max(tot + PadX * 2 * u, 200); catcher.Width = cw; Canvas.SetLeft(catcher, (W - cw) / 2); double ct = hidden ? WinH - 2 : WinH - Low - high; catcher.Height = WinH - ct; Canvas.SetTop(catcher, ct); double dy = Mon.Height - WinH; App.Desk?.Shade("dock", glass, 0, dy); return move;
    }
    protected override void OnClosed(EventArgs e) { bar?.Remove(); dwell.Stop(); WinList.Changed -= Rebuild; Apps.Loaded -= OnApps; base.OnClosed(e); }
}
