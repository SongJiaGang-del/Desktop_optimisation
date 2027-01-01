using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Droplet;

/// <summary>
/// Pinned and running apps, along any side of the screen. The glass swells around the icon under the pointer.
/// Layout is worked out in two directions that do not depend on the side: "along" the Dock, and "depth", the distance
/// from the screen edge (from the top bar when the Dock is at the top). <see cref="Box"/> turns them into window coordinates.
/// </summary>
public sealed class Dock : SceneWindow
{
    // Drawn at this size, then scaled by u.
    const double Size = 50, Gap = 10, PadX = 13, High = 70, Rest = 10;
    public const int Min = 36, Max = 76, MinGap = 4, MaxGap = 80, MaxFloat = 200;
    sealed class Item { public string Key = "", Label = ""; public FrameworkElement El = null!; public bool Sep; public double S = 1, Cx; public AppEntry? App; public bool Pinned; public Ellipse? Dot; public Tile? Face; public Border? Plate; public bool Calls; public Action? Act; public readonly ScaleTransform Sc = new(); public readonly TranslateTransform Tr = new(); public double W => Sep ? 9 : Size; }

    readonly string side; readonly bool flat; readonly double deep, edge, mid, room; readonly Point root;
    readonly Panel glass, bulge; readonly Canvas tipBox; readonly TextBlock tip; readonly Border tipBg; readonly Rectangle catcher, strip; List<Item> items = [];
    double u = 1, gap = Rest, hover, hide, tipA, reserved, asked; DateTime askedAt; string pinSig = "";
    double px = -1e4, py = -1e4, dragAt; bool over, inside, hidden, shownBulge, dragged; Item? drag; AppBar? bar;
    readonly DispatcherTimer dwell = new(), linger = new() { Interval = TimeSpan.FromMilliseconds(550) };
    static readonly Dictionary<string, AppEntry> cache = [];
    static double Wanted => Math.Clamp(Store.S.DockSize, Min, Max) / Size;
    static bool Fixed_ => Hiding == "always";
    /// <summary>On a slim desktop there is no Dock, not even at the screen edge, unless the user wants to keep it.</summary>
    static bool Gone => Store.S.Slim && !Store.S.SlimDock;
    /// <summary>
    /// A Dock that is kept on a slim desktop floats at a height of its own and is always there while the desktop is free. A window that reaches
    /// that place makes it leave. The screen edge brings it back over the window, then close to the edge, where the pointer is.
    /// </summary>
    static bool Kept => Store.S.Slim && Store.S.SlimDock; bool low; static DateTime tuned;
    static int Float => Math.Clamp(Store.S.SlimGap, (int)Rest, MaxFloat);
    /// <summary>It is there and makes way for windows, so it matters where they are.</summary>
    public bool Dodges => !Concealed && Hiding == "dodge";
    static string Hiding => Gone ? "none" : Kept ? "dodge" : Store.S.DockHide;
    /// <summary>A Dock that always stays reserves its place, so its distance is not adjustable.</summary>
    double WantedGap => Kept ? low ? Rest : Float : Fixed_ ? Rest : Math.Clamp(Store.S.DockGap, MinGap, MaxGap);

    /// <summary>How long the pointer must rest on the edge: 0.8 s at the calm end, 0.08 s at the quick end, about 0.25 s in the middle.</summary>
    public static double CallMs => 800 * Math.Pow(10, -Math.Clamp(Store.S.DockCall, 0, 100) / 100.0);
    /// <summary>Thickness of the edge that reacts. It stays thin because an app cannot be clicked there.</summary>
    static double CallEdge => 2 + 4 * Math.Max(Store.S.DockCall - 50, 0) / 50.0;
    /// <summary>
    /// Distance at which a window makes the Dock leave. In the middle a window has to touch it. Above, it leaves while the window is
    /// still that far away; below, the value is negative and the window may cover that much of it first.
    /// </summary>
    public static double ShyBy => Math.Clamp(Store.S.DockShy, 0, 100) is var v && v >= 50 ? (v - 50) / 50.0 * 60 : -(50 - v) / 50.0 * High * Wanted * .5;

    /// <summary>Space the desktop of this monitor should leave free on one side. None if the Dock is normally out of sight.</summary>
    public static double Room(string side, Monitor m) => side == Store.S.DockSide ? insets.GetValueOrDefault(m.Device) : 0;
    static readonly Dictionary<string, double> insets = []; double inset => insets.GetValueOrDefault(Mon.Device);
    /// <summary>Only these monitors have a Dock now.</summary>
    public static void Only(IEnumerable<Dock> l) { var on = l.Select(k => k.Mon.Device).ToHashSet(); foreach (var d in insets.Keys.Where(d => !on.Contains(d)).ToList()) insets.Remove(d); }

    static double Deep(string side) => side switch { "left" or "right" => 560, "top" => 370 + TopBar.Reserve, _ => 370 };
    static RECT Where(Monitor m, string side) => side switch { "top" => Region(m, 0, 0, m.Width, Deep(side)), "left" => Region(m, 0, 0, Deep(side), m.Height), "right" => Region(m, m.Width - Deep(side), 0, Deep(side), m.Height), _ => Region(m, 0, m.Height - Deep(side), m.Width, Deep(side)) };

    public Dock(Monitor m, Theme t) : base(m, t, Where(m, Store.S.DockSide))
    {
        side = Store.S.DockSide; flat = side is "bottom" or "top"; deep = Deep(side); edge = side == "top" ? TopBar.Reserve : 0; gap = WantedGap;
        mid = flat ? m.Width / 2 : (TopBar.Reserve + m.Height) / 2; room = flat ? m.Width - 24 : m.Height - TopBar.Reserve - 20; root = side switch { "top" => new(.5, 0), "left" => new(0, .5), "right" => new(1, .5), _ => new(.5, 1) };
        Rectangle Clear() { var r = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) }; Scene.Root.Children.Add(r); return r; }
        Scene.Shadow = false; glass = Scene.Add(25); bulge = Scene.Add(38); glass.Free = bulge.Free = true; strip = Clear(); catcher = Clear();
        tip = Kit.Text("", 13, t.Ink, Kit.Mid); tip.MaxWidth = 220; tipBg = new Border { Background = t.Solid, CornerRadius = new CornerRadius(11), Padding = new Thickness(12, 5, 12, 6), Child = tip, IsHitTestVisible = false, Opacity = 0 }; tipBox = new Canvas { IsHitTestVisible = false }; tipBox.Children.Add(tipBg); Scene.Root.Children.Add(tipBox); System.Windows.Controls.Panel.SetZIndex(tipBox, 9);
        Scene.Extra = Motion; MouseMove += (_, e) => { var p = e.GetPosition(this); px = p.X; py = p.Y; Drag(); Light(e, this); Scene.Wake(); }; MouseWheel += (_, e) => { if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { Store.S.DockSize = Math.Clamp(Store.S.DockSize + Math.Sign(e.Delta) * 2, Min, Max); Store.Touch(false); App.DockResized(); } };
        // While an app is in the way, only a deliberate rest on the screen edge brings the Dock back. It then waits a moment
        // before leaving, so the pointer can cross the space between the edge and the Dock.
        void Come() { over = inside = true; Look(); Scene.Wake(); }
        MouseEnter += (_, _) => { if (Gone) return; linger.Stop(); if (hidden) { dwell.Interval = TimeSpan.FromMilliseconds(CallMs); dwell.Start(); } else Come(); }; dwell.Tick += (_, _) => { dwell.Stop(); Come(); };
        MouseLeave += (_, _) => { dwell.Stop(); over = false; if (inside) { linger.Stop(); linger.Start(); } Scene.Wake(); }; linger.Tick += (_, _) => { linger.Stop(); inside = false; Look(); Scene.Wake(); };
        sized.Tick += (_, _) => Sized(); WinList.Changed += Rebuild; Apps.Loaded += OnApps; Alerts.Changed += Call; Rebuild(); Look(); hide = hidden ? 1 : 0; Motion(1);
    }
    /// <summary>Window rectangle for a stretch along the Dock and a range of depths.</summary>
    Rect Box(double a0, double a1, double d0, double d1) => side switch { "top" => new(a0, edge + d0, a1 - a0, d1 - d0), "left" => new(d0, a0, d1 - d0, a1 - a0), "right" => new(deep - d1, a0, d1 - d0, a1 - a0), _ => new(a0, deep - d1, a1 - a0, d1 - d0) };
    RECT Screen(Rect r) { double k = Mon.Scale; return new RECT(Place.L + (int)(r.Left * k), Place.T + (int)(r.Top * k), Place.L + (int)(r.Right * k), Place.T + (int)(r.Bottom * k)); }
    double Along => flat ? px : py;
    double Depth => side switch { "top" => py - edge, "left" => px, "right" => deep - px, _ => deep - py };
    void OnApps()
    {
        if (!Store.S.TaskbarRead) { if (TaskbarPins.Import()) Store.S.TaskbarRead = true; else Store.S.Pins ??= Apps.DefaultPins(); Store.Touch(false); }
        cache.Clear(); foreach (var i in items.Where(i => i.App != null && !Apps.All.Contains(i.App)).ToList()) { Call(i, false); Scene.Root.Children.Remove(i.El); items.Remove(i); } Rebuild(); }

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
        Old("#search", () => Fixed("search", "搜索", () => App.ToggleSearch(false, Mon))); Old("#s1", Sep); var pins = (Store.S.Pins ?? []).Select(Apps.FromPin).ToList(); var run = WinList.All.GroupBy(Entry).ToDictionary(g => g.Key, g => g.Select(w => w.H).ToList());
        foreach (var a in pins) { var i = Old("a:" + a.Target.ToLowerInvariant(), () => Make(a)); i.Pinned = true; Lamp(i, run.Remove(a)); }
        if (run.Count > 0) { Old("#s2", Sep); foreach (var a in run.Keys.OrderBy(a => { int k = items.FindIndex(i => i.App == a); return k < 0 ? 999 : k; }).Take(Math.Max(2, (int)((room - 260) / ((Size + Gap) * Math.Min(Wanted, flat ? .84 : .64))) - pins.Count))) { var i = Old("a:" + a.Target.ToLowerInvariant(), () => Make(a)); i.Pinned = false; Lamp(i, true); } }
        Old("#s3", Sep); Old("#files", () => Fixed("files", "桌面", () => App.ToggleSearch(true, Mon))); Old("#bin", () => Fixed("bin", "回收站", () => Apps.Open("shell:RecycleBinFolder")));
        foreach (var i in items) if (!want.Contains(i)) { Call(i, false); Scene.Root.Children.Remove(i.El); } foreach (var i in want) if (!Scene.Root.Children.Contains(i.El)) Scene.Root.Children.Add(i.El); items = want; Call(); Scene.Wake();
    }
    /// <summary>The icons of apps with a new message hop, as long as the Dock can be seen. It does not come out for them.</summary>
    void Call() { foreach (var i in items) if (i.App != null) Call(i, !hidden && !Concealed && Alerts.Has(i.App)); }
    void Call(Item i, bool on)
    {
        if (on == i.Calls) return; i.Calls = on; if (!on) { Kit.Calm(i); return; }
        var hop = (Grid)((Grid)((Btn)i.El).Content).Tag; Kit.Call(i, (TranslateTransform)hop.RenderTransform, i.Plate!, side switch { "top" => new(0, 13), "left" => new(13, 0), "right" => new(-13, 0), _ => new Vector(0, -13) });
    }
    static void Lamp(Item i, bool on) => Kit.Fade(i.Dot!, on ? .85 : 0, 220);
    Item Sep() => new() { Sep = true, El = new Rectangle { Fill = T.Ink, Opacity = .2, IsHitTestVisible = false } };
    Item Wrap(Item i, FrameworkElement face)
    {
        i.Dot = new Ellipse { Width = 4, Height = 4, Fill = T.Ink, Opacity = 0, IsHitTestVisible = false, HorizontalAlignment = side switch { "left" => HorizontalAlignment.Left, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Center }, VerticalAlignment = side switch { "top" => VerticalAlignment.Top, "bottom" => VerticalAlignment.Bottom, _ => VerticalAlignment.Center } };
        i.Dot.Margin = side switch { "top" => new(0, -7, 0, 0), "left" => new(-7, 0, 0, 0), "right" => new(0, 0, -7, 0), _ => new(0, 0, 0, -7) };
        var hop = new Grid { Children = { face }, RenderTransform = new TranslateTransform() }; i.Plate = new Border { Background = T.Accent, CornerRadius = new CornerRadius(18), Margin = new Thickness(-5), Opacity = 0, IsHitTestVisible = false }; var g = new Grid { Width = Size, Height = Size, Children = { i.Plate, hop, i.Dot }, Tag = hop };
        var b = new Btn(T, g) { Width = Size, Height = Size, Radius = 14, Focusable = false, RenderTransformOrigin = root, RenderTransform = new TransformGroup { Children = { i.Sc, i.Tr } } }.Name(i.Label); b.Click += (_, _) => { if (!dragged) Click(i); }; b.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(i); };
        b.PreviewMouseLeftButtonDown += (_, e) => { dragged = false; if (i.Pinned) { drag = i; dragAt = Along; } }; b.PreviewMouseLeftButtonUp += (_, _) => { if (drag != null && dragged) { Store.Touch(false); Dispatcher.BeginInvoke(() => dragged = false, DispatcherPriority.Background); } drag = null; }; i.El = b; return i;
    }
    Item Fixed(string icon, string label, Action act) => Wrap(new Item { Label = label, Act = act }, Tile.Glyph(T, icon, Size));
    Item Make(AppEntry a) { var f = new Tile(Size, a, 1.42 * Wanted); return Wrap(new Item { Label = a.Name, App = a, Face = f }, f); }

    void Drag()
    {
        if (drag == null || Mouse.LeftButton != MouseButtonState.Pressed) { drag = null; return; } if (!dragged && Math.Abs(Along - dragAt) < 12) return; dragged = true; var p = Store.S.Pins!; int from = p.FindIndex(x => "a:" + x.Target.ToLowerInvariant() == drag.Key), to = items.Where(i => i.Pinned && i != drag).Count(i => i.Cx < Along); if (from < 0 || from == to || to >= p.Count) return; var q = p[from]; p.RemoveAt(from); p.Insert(to, q); App.DockChanged();
    }
    static List<Win> Of(AppEntry a) => WinList.All.Where(w => Entry(w) == a).ToList();
    void Click(Item i)
    {
        if (i.Act != null) { i.Act(); return; } var a = i.App!; WinList.Update(); var w = Of(a); if (w.Count == 0 || (Keyboard.Modifiers & ModifierKeys.Shift) != 0) { Hop(i); Apps.Open(a.Target); return; }
        int at = w.FindIndex(x => x.H == WinList.Front); if (at >= 0 && w.Count == 1) WinList.Minimize(w[0].H); else WinList.Activate(w[at >= 0 ? w.Count - 1 : 0].H);
    }
    /// <summary>A little jump away from the screen edge.</summary>
    void Hop(Item i)
    {
        var h = (Grid)((Grid)((Btn)i.El).Content).Tag; double dir = side is "bottom" or "right" ? -1 : 1; var k = new DoubleAnimationUsingKeyFrames(); foreach (var (t, v) in new[] { (0, 0.0), (200, 20), (400, 0), (510, 6), (620, 0) }) k.KeyFrames.Add(new EasingDoubleKeyFrame(v * dir, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(t)), new SineEase()));
        ((TranslateTransform)h.RenderTransform).BeginAnimation(flat ? TranslateTransform.YProperty : TranslateTransform.XProperty, k);
    }
    /// <summary>The titles without what all of them end with, which is the name of the app: "照片 - 文件资源管理器" becomes "照片".</summary>
    static List<string> Brief(List<Win> w)
    {
        static string End(string s) { int k = Math.Max(s.LastIndexOf(" - ", StringComparison.Ordinal), s.LastIndexOf(" — ", StringComparison.Ordinal)); return k > 0 ? s[k..] : ""; }
        var ends = w.Select(x => End(x.Title)).Distinct().ToList(); return w.Select(x => ends.Count == 1 ? x.Title[..^ends[0].Length] : x.Title).ToList();
    }
    void Menu(Item i)
    {
        var l = new List<(string, string, Action)>(); var open = new List<MenuItem>(); var p = Store.S.Pins ??= []; if (i.App is { } a)
        {
            // One window needs no picture to be told apart from others.
            var w = Of(a); var brief = Brief(w); foreach (var (x, n) in w.Take(8).Select((x, n) => (x, n))) open.Add(new MenuItem("window", x.Title, () => WinList.Activate(x.H), w.Count > 1 ? a : null, Window: w.Count > 1 ? x.H : 0, Brief: brief[n])); l.Add(("plus", w.Count > 0 ? "再打开一个" : "打开", () => Apps.Open(a.Target)));
            if (i.Pinned) l.Add(("hide", "从 Dock 移除", () => { p.RemoveAll(x => "a:" + x.Target.ToLowerInvariant() == i.Key); Store.Touch(false); App.DockChanged(); })); else if (a.Target != "") l.Add(("pin", "固定到 Dock", () => Pin(a)));
            if (a.Exe != null && File.Exists(a.Exe)) l.Add(("files", "打开所在文件夹", () => { try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{a.Exe}\"")?.Dispose(); } catch { } })); if (w.Count > 0) l.Add(("close", w.Count > 1 ? $"关闭全部 {w.Count} 个窗口" : "关闭窗口", () => { foreach (var x in w) WinList.Close(x.H); }));
        }
        else { if (i.Key == "#files") l.Add(("files", "在文件夹中打开", () => Apps.Open(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)))); if (i.Key == "#bin") l.Add(("bin", "打开回收站", () => Apps.Open("shell:RecycleBinFolder"))); l.Add(("gear", "Dock 设置", () => App.ShowSettings("dock"))); } MenuWindow.List(T, open.Concat(l.Select(x => new MenuItem(x.Item1, x.Item2, x.Item3))), false, Screen(Box(i.Cx - 25, i.Cx + 25, gap, gap + High * u)), side, "dock " + i.Key);
    }
    internal string DevCalls() => $"dock {Mon.Device} hidden {hidden}: [{string.Join(", ", items.Where(i => i.Calls).Select(i => i.Label))}]";
    internal string DevList() => $"{Mon.Device} {side} {Hiding}{(Kept ? low ? " (blocked)" : " (floats)" : "")} size {Store.S.DockSize} scale {u:F2} gap {gap:F0} glass [{glass.X:F0},{glass.Y:F0} {glass.W:F0}x{glass.H:F0}] hidden {hidden} inset {inset:F0} call {CallMs:F0}ms edge {strip.Height:F0}/{strip.Width:F0} shy {ShyBy:F0} reserved {(bar == null ? 0 : reserved):F0}: " + string.Join(" ", items.Select(i => i.Sep ? "|" : i.Label + (i.App != null && Of(i.App).Count > 0 ? "*" : "")));
    internal void DevPoint(string name) { var i = items.FirstOrDefault(x => x.Label == name); over = inside = i != null; if (i != null) { var p = Box(i.Cx, i.Cx, gap + 30, gap + 30); px = p.X; py = p.Y; } Look(); Scene.Wake(); }
    /// <summary>The change from one behaviour to another is over, animations included.</summary>
    bool Settled => (DateTime.Now - changed).TotalMilliseconds > 900; string behaved = ""; DateTime changed;
    double Half => Math.Max(flat ? glass.W : glass.H, 300) / 2;
    public void Lift() { tuned = DateTime.Now; Look(); Scene.Wake(); }
    public void Resize() { Scene.Wake(); sized.Stop(); sized.Start(); }
    readonly DispatcherTimer sized = new() { Interval = TimeSpan.FromMilliseconds(300) };
    /// <summary>The icons are painted again for their new size, once it is settled.</summary>
    void Sized() { sized.Stop(); foreach (var i in items) if (i.Face != null) i.Face.Swell = 1.42 * Wanted; }
    public void Verify() => bar?.Verify(Mon.Handle);
    public static void Pin(AppEntry a) { var p = Store.S.Pins ??= []; if (p.Any(x => Apps.Same(Apps.FromPin(x), a))) return; p.Add(a.ToPin()); Store.Touch(false); App.DockChanged(); }

    /// <summary>Decides whether to slide away, depending on the chosen behaviour and what is in the way.</summary>
    public void Look()
    {
        if (Hiding != behaved) { behaved = Hiding; changed = DateTime.Now; }
        // While its height is being chosen it shows the choice, even over a window.
        var m = Hiding; double half = Half; bool was = low, blocked = m == "dodge" && (DateTime.Now - tuned).TotalSeconds > 1.5 && WinList.Touches(Screen(Senses(half))); low = Kept && blocked; if (low != was) Scene.Wake();
        if (m == "always")
        {
            // Rounded up, so that a small change in the number of icons does not resize every maximised window.
            double keep = Math.Ceiling((High * u + Rest + 6) / 8) * 8, k = Mon.Scale; if (keep != asked) { asked = keep; askedAt = DateTime.Now; }
            // Reserving makes Windows lay out every maximised window again, and everything stutters meanwhile. So not while the desktop is changing over.
            if (H != 0 && Settled && (bar == null || (keep != reserved && (DateTime.Now - askedAt).TotalMilliseconds > 700)))
            {
                bar ??= new AppBar(H, 0x8002, side switch { "left" => 0u, "top" => 1u, "right" => 2u, _ => 3u }); reserved = keep; var b = Mon.Bounds; int d = (int)(keep * k), t = (int)(edge * k);
                bar.Set(side switch { "left" => new RECT(b.L, b.T, b.L + d, b.B), "top" => new RECT(b.L, b.T + t, b.R, b.T + t + d), "right" => new RECT(b.R - d, b.T, b.R, b.B), _ => new RECT(b.L, b.B - d, b.R, b.B) });
            }
        }
        else if (bar != null && Settled) { bar.Remove(); bar = null; reserved = 0; }
        if (Gone) { inside = over = false; drag = null; dwell.Stop(); linger.Stop(); } bool h = Gone || !inside && drag == null && (m == "auto" || blocked); if (h != hidden) { hidden = h; Scene.Wake(); } Call();
    }
    /// <summary>The area a window must not enter. Only the sides facing the desktop move with the sensitivity.</summary>
    Rect Senses(double half) { double by = ShyBy, at = Kept ? Float : gap; return Box(mid - half - by, mid + half + by, at, Math.Max(at + High * u + by, at + 4)); }
    bool Shared() { var b = Mon.Bounds; return App.Mons.Any(o => o != Mon && side switch { "left" => o.Bounds.R == b.L, "right" => o.Bounds.L == b.R, "top" => o.Bounds.B == b.T, _ => o.Bounds.T == b.B }); }
    static void Lay(FrameworkElement e, Rect r) { Canvas.SetLeft(e, r.X); Canvas.SetTop(e, r.Y); e.Width = r.Width; e.Height = r.Height; }

    protected override IEnumerable<Rect> Also
    {
        get
        {
            foreach (var e in new[] { catcher, strip }) if (e.Visibility == Visibility.Visible) yield return new Rect(Canvas.GetLeft(e), Canvas.GetTop(e), e.Width, e.Height);
            if (tipA > 0) yield return new Rect(Canvas.GetLeft(tipBg), Canvas.GetTop(tipBg), tipBg.DesiredSize.Width, tipBg.DesiredSize.Height);
            double deep0 = gap - hide * (High * u + gap + 14 + edge) + 10 * u; foreach (var i in items) if (i.S > 1.02) { double w = Size * i.S * u; yield return Box(i.Cx - w / 2, i.Cx + w / 2, deep0, deep0 + w); }
        }
    }
    double Motion(double dt)
    {
        double move = 0; double Ease(double a, double b, double rate, double weight) { double n = dt >= 1 ? b : a + (b - a) * Math.Min(1, dt * rate); if (Math.Abs(n - b) < .002) n = b; move += Math.Abs(n - a) * weight; return n; }
        // Size, distance and hiding. Too many icons shrink to fit, with room left for the swelling under the pointer.
        double natural = items.Sum(i => i.W + Gap) - Gap, fit = Math.Min(Wanted, room / (natural + PadX * 2 + 50)); u = Ease(u, fit, 16, 20); gap = Ease(gap, WantedGap, 16, .2); hide = Ease(hide, hidden ? 1 : 0, 13, 20);
        double high = High * u, base0 = gap - hide * (high + gap + 14 + edge), len = natural * u, al = Along;
        double need = Hiding is "auto" or "none" ? 0 : WantedGap + High * fit + 10; if (Math.Abs(need - inset) > 1) { insets[Mon.Device] = need; Dispatcher.BeginInvoke(App.DockMoved); }

        // Icons near the pointer grow.
        bool on = over && !hidden && Depth < gap + high + 40 && Math.Abs(al - mid) < len / 2 + 30; hover = Ease(hover, on ? 1 : 0, 14, 10); double c = mid - len / 2;
        foreach (var i in items) { double at = c + i.W * u / 2; c += (i.W + Gap) * u; double g = i.Sep || !App.Full ? 0 : Math.Exp(-Math.Pow((al - at) / (74 * u), 2)); i.S = Ease(i.S, 1 + .42 * g * hover, 24, 10); }
        double tot = (items.Sum(i => (i.Sep ? 9 : Size * i.S) + Gap) - Gap) * u, x = mid - tot / 2, best = 1e9; Item? near = null;
        foreach (var i in items)
        {
            double w = (i.Sep ? 9 : Size * i.S) * u; i.Cx = x + w / 2; x += w + Gap * u; if (i.Sep) { Lay(i.El, Box(i.Cx - .5, i.Cx + .5, base0 + 17 * u, base0 + 53 * u)); continue; }
            var p = Box(i.Cx, i.Cx, base0 + 10 * u, base0 + 10 * u); i.Sc.ScaleX = i.Sc.ScaleY = i.S * u; i.Tr.X = p.X - root.X * Size; i.Tr.Y = p.Y - root.Y * Size; double q = Math.Abs(al - i.Cx); if (q < best) { best = q; near = i; }
        }

        // The glass, and the swelling that follows the pointer.
        void Set(Panel p, Rect r) { p.X = r.X; p.Y = r.Y; p.W = r.Width; p.H = r.Height; }
        glass.On = true; glass.R = 25 * u; Set(glass, Box(mid - tot / 2 - PadX * u, mid + tot / 2 + PadX * u, base0, base0 + high));
        if (Math.Abs(glass.TX - glass.X) + Math.Abs(glass.TY - glass.Y) + Math.Abs(glass.TW - glass.W) + Math.Abs(glass.TH - glass.H) > 60) { glass.TX = glass.X; glass.TY = glass.Y; glass.TW = glass.W; glass.TH = glass.H; Scene.Retint(); }
        double k = near == null ? 0 : hover * Math.Clamp((near.S - 1) / .42, 0, 1), br = 38 * u; bulge.On = k > .02; bulge.R = br; bulge.K = 44 * k * u; bulge.TA = glass.TA;
        if (bulge.On) { double was = (flat ? bulge.X : bulge.Y) + br, to = shownBulge ? Ease(was, near!.Cx, 22, .1) : near!.Cx, depth = base0 + (26 + 30 * k) * u; Set(bulge, Box(to - br, to + br, depth - br, depth + br)); } else bulge.W = bulge.H = 0; shownBulge = bulge.On;

        bool named = on && near != null && best < 40 * u && drag == null; tipA = Ease(tipA, named ? 1 : 0, 16, 1); tipBg.Opacity = tipA;
        if (named)
        {
            if (tip.Text != near!.Label) tip.Text = near.Label; tipBg.Measure(new Size(400, 60)); double tw = tipBg.DesiredSize.Width, th = tipBg.DesiredSize.Height, half = (flat ? tw : th) / 2, d = base0 + high + 12 + 14 * k * u, at = Math.Clamp(near.Cx, half + 6, (flat ? Mon.Width : Mon.Height) - half - 6); var r = Box(at - half, at + half, d, d + (flat ? th : tw)); Canvas.SetLeft(tipBg, r.X); Canvas.SetTop(tipBg, r.Y);
        }

        // Almost invisible areas that keep the pointer "inside": the Dock itself, and the screen edge that brings a hidden one back.
        double cw = Math.Max(tot + PadX * 2 * u, 200) / 2; catcher.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible; Lay(catcher, Box(mid - cw, mid + cw, gap <= 14 ? 0 : gap, gap + high)); strip.Visibility = Fixed_ || Gone ? Visibility.Collapsed : Visibility.Visible; Lay(strip, Box(mid - cw, mid + cw, -edge, -edge + Math.Max(CallEdge, Shared() ? 10 : 0)));
        if (Mon.Primary) App.Desk?.Shade("dock", glass, (Place.L - Mon.Bounds.L) / Mon.Scale, (Place.T - Mon.Bounds.T) / Mon.Scale); return move;
    }
    protected override void OnClosed(EventArgs e) { bar?.Remove(); dwell.Stop(); linger.Stop(); sized.Stop(); WinList.Changed -= Rebuild; Apps.Loaded -= OnApps; Alerts.Changed -= Call; foreach (var i in items) Call(i, false); base.OnClosed(e); }
}
