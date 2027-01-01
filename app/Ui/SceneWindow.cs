using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Droplet;

/// <summary>
/// Borderless window with a glass scene, made see-through by the desktop compositor. (The usual way in WPF, a layered window, copies the
/// whole picture back into main memory for every frame, which is too slow for a fast screen.) Windows that float above apps are cut
/// to the shape of their glass, so that clicks beside it reach the app below.
/// </summary>
public class SceneWindow : Window
{
    public readonly Monitor Mon; public readonly Theme T; public readonly GlassScene Scene; protected readonly RECT Place; readonly bool floats, focus; protected nint H; public bool Concealed { get; private set; }
    public static RECT Region(Monitor m, double x, double y, double w, double h) { int l = m.Bounds.L + (int)Math.Round(x * m.Scale), t = m.Bounds.T + (int)Math.Round(y * m.Scale); return new RECT(l, t, l + (int)Math.Round(w * m.Scale), t + (int)Math.Round(h * m.Scale)); }

    protected SceneWindow(Monitor mon, Theme t, RECT place, bool floats = true, bool focus = false)
    {
        Mon = mon; T = t; Place = place; this.floats = floats; this.focus = focus; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = focus && !Dev.Quiet; Background = floats ? null : Brushes.Transparent; Topmost = floats; Title = "水滴桌面"; FontFamily = Kit.Sans; UseLayoutRounding = false; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        WindowStartupLocation = WindowStartupLocation.Manual; Left = place.L / mon.Scale; Top = place.T / mon.Scale; Width = place.W / mon.Scale; Height = place.H / mon.Scale; Content = Scene = new GlassScene(t, mon, place); PreviewMouseDown += (_, _) => { if (this is not MenuWindow { Roomy: true }) MenuWindow.Press(); }; PreviewMouseUp += (_, _) => Dispatcher.BeginInvoke(MenuWindow.Release); if (floats) { Scene.Moved = Cut; Scene.Behind = () => App.Behind(mon); }
    }
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e); H = new WindowInteropHelper(this).Handle; var s = HwndSource.FromHwnd(H); s.AddHook(Hook);
        long ex = Native.GetWindowLongPtr(H, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW; if (!focus && floats) ex |= Native.WS_EX_NOACTIVATE; Native.SetWindowLongPtr(H, Native.GWL_EXSTYLE, (nint)ex);
        s.CompositionTarget.BackgroundColor = Colors.Transparent; var m = new Native.MARGINS { L = -1, R = -1, T = -1, B = -1 }; _ = Native.DwmExtendFrameIntoClientArea(H, ref m); int off = 1; _ = Native.DwmSetWindowAttribute(H, 33, ref off, 4); int none = unchecked((int)0xFFFFFFFE); _ = Native.DwmSetWindowAttribute(H, 34, ref none, 4);
        Put(); if (floats) { Cut(); Veil(); }
    }
    public void Veil() { if (floats) App.Veil(H); }
    /// <summary>Areas besides the glass that must show or take the pointer.</summary>
    protected virtual IEnumerable<Rect> Also => [];
    List<(RECT at, int round)>? cut;
    /// <summary>While something moves, the shape only grows, and a little ahead of the glass: a new shape shows at once, the new picture only with the next frame.</summary>
    void Cut()
    {
        if (H == 0) return; bool still = !Scene.Awake; double k = Mon.Scale, m = Scene.Shadow ? 44 : still ? GlassScene.Line : 18; var want = new List<(RECT at, int round)>();
        void Add(Rect r, double by, double round) { r.Inflate(by, by); var q = new RECT(Math.Max((int)Math.Floor(r.Left * k), 0), Math.Max((int)Math.Floor(r.Top * k), 0), Math.Min((int)Math.Ceiling(r.Right * k), Place.W), Math.Min((int)Math.Ceiling(r.Bottom * k), Place.H)); if (q.W > 0 && q.H > 0) want.Add((q, (int)(round * k))); }
        foreach (var p in Scene.Panels) if (p.Shown) { var r = new Rect(p.X, p.Y, p.W, p.H); if (!still && !p.Free) r.Union(new Rect(p.TX, p.TY, p.TW, p.TH)); bool melts = p.K > 0; Add(r, melts ? Math.Max(m, p.K * .35) : m, still && !melts && !Scene.Shadow ? p.R * .86 + m : 0); }
        foreach (var r in Also) if (!r.IsEmpty) Add(r, 0, 0); if (warming) want.Clear();
        if (cut != null && (still ? want.SequenceEqual(cut) : want.All(w => cut.Any(c => c.round == 0 && c.at.L <= w.at.L + 8 && c.at.T <= w.at.T + 8 && c.at.R >= w.at.R - 8 && c.at.B >= w.at.B - 8)))) return; if (!still && cut != null) want.AddRange(cut.Where(c => want.All(w => !w.Equals(c))));
        Native.Shape(H, cut = want);
    }
    protected void Put() { if (H != 0) Native.SetWindowPos(H, 0, Place.L, Place.T, Place.W, Place.H, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); }
    protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(Put, DispatcherPriority.Loaded); }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] protected struct WINDOWPOS { public nint H, After; public int X, Y, W, Hh; public uint Flags; }
    protected bool Movable; 
    /// <summary>Whether this window is open for the user. It stays on the screen a little longer, until its glass has closed.</summary>
    public bool Up { get; private set; }
    /// <summary>Distance of the glass from the top of the window. The shadow needs it.</summary>
    protected const double Head = 52;
    protected void Rise()
    {
        Up = true; IsHitTestVisible = true; Scene.Rested = null; if (!IsVisible) Show(); Scene.Paused = false; Scene.Judge(); Scene.Wake(); if (!focus || Dev.Quiet) return; Activate(); Native.SetForegroundWindow(H);
    }
    /// <summary>A first opening that nobody sees, while nobody is waiting: fonts, icons and textures are ready afterwards. The window is cut down to nothing for it.</summary>
    protected void Warm(Panel p, Action done)
    {
        if (IsVisible) return; warming = true; ShowActivated = false; p.Snap(); Show(); Scene.Wake();   // without ever taking the focus from the app in use
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => { ShowActivated = focus; warming = false; if (Up) return; p.On = false; p.Snap(); Hide(); Scene.Paused = true; done(); });
    }
    bool warming;
    /// <summary>Closes the glass towards a point and then hides or closes the window. The keyboard goes back at once.</summary>
    protected void Sink(Panel p, Point to, Action done)
    {
        if (!Up) return; Up = false; IsHitTestVisible = false; if (focus && Native.GetForegroundWindow() == H) { WinList.Update(); Native.SetForegroundWindow(WinList.All.FirstOrDefault(w => !w.Min)?.H ?? Native.FindWindow("Progman", null)); } p.Quick = true; p.Leave(to.X, to.Y);
        // Whatever happens to the motion, the window must go: an invisible one that stays takes the clicks meant for the apps below.
        bool ended = false; void End() { if (ended || Up) return; ended = true; Scene.Rested = null; done(); App.Tidy(); }
        Scene.Rested = () => Dispatcher.BeginInvoke(End); var limit = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) }; limit.Tick += (_, _) => { limit.Stop(); End(); }; limit.Start(); Scene.Wake();
    }
    protected virtual nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        // Windows and WPF both try to rescale a window that lands on another monitor; the size is already right.
        if (msg == 0x46) { var p = System.Runtime.InteropServices.Marshal.PtrToStructure<WINDOWPOS>(l); if ((p.Flags & Native.SWP_NOSIZE) == 0) { p.W = Place.W; p.Hh = Place.H; } if (!Movable && (p.Flags & Native.SWP_NOMOVE) == 0) { p.X = Place.L; p.Y = Place.T; } System.Runtime.InteropServices.Marshal.StructureToPtr(p, l, false); }
        if (msg == 0x84 && floats && Scene.Shadow && Through(new POINT { X = (short)l, Y = (short)(l >> 16) })) { handled = true; return -1; }
        if (msg == 0x21 && !focus && floats) { handled = true; return 3; } return 0;
    }
    /// <summary>
    /// The shadow around the glass belongs to the window and would take the clicks there. Where it lies on another window of ours, such as the top bar,
    /// they go through. Windows only allows that within one program, so over an app the click stays here, where it closes a menu.
    /// </summary>
    bool Through(POINT p)
    {
        double k = Mon.Scale; var q = new Point((p.X - Place.L) / k, (p.Y - Place.T) / k); if (Scene.Panels.Any(g => g.Shown && new Rect(g.X, g.Y, g.W, g.H).Contains(q)) || Also.Any(r => r.Contains(q))) return false;
        var ours = Application.Current.Windows.OfType<SceneWindow>().Where(w => w != this && w.H != 0).ToDictionary(w => w.H); for (nint h = H; (h = Native.GetWindow(h, 2)) != 0;)
        {
            if (!Native.IsWindowVisible(h) || !Native.GetWindowRect(h, out var r) || p.X < r.L || p.X >= r.R || p.Y < r.T || p.Y >= r.B) continue; if (ours.TryGetValue(h, out var w)) { if (w.Takes(p)) return true; continue; }
            if ((Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) & 0x20) == 0 && (Native.DwmGetWindowAttribute(h, 14, out var cloak, 4) != 0 || cloak == 0)) return false;
        }
        return false;
    }
    bool Takes(POINT p) => !floats || cut?.Any(c => p.X >= Place.L + c.at.L && p.X < Place.L + c.at.R && p.Y >= Place.T + c.at.T && p.Y < Place.T + c.at.B) == true;
    public virtual void Conceal(bool v) { if (v == Concealed) return; Concealed = v; Scene.Paused = v; Native.ShowWindow(H, v ? 0 : 8); if (!v) Scene.Wake(); }
    protected override void OnClosed(EventArgs e) { Scene.Close(); T.Drop(); base.OnClosed(e); }
    protected static void Light(MouseEventArgs e, FrameworkElement on)
    {
        if (!App.Full) return; double a = Math.Atan2(-.83, -.55) + (e.GetPosition(on).X / Math.Max(on.ActualWidth, 1) - .5) * .9; if (Math.Abs(Math.Cos(a) - GlassScene.LightX) < .004) return; GlassScene.LightX = Math.Cos(a); GlassScene.LightY = Math.Sin(a);
    }
}

/// <param name="More">What a right click does. The menu stays open for it.</param>
/// <param name="Window">An open window. These entries are shown as pictures of it, side by side above the others, with the text below.</param>
/// <param name="Brief">A shorter text to show, where there is little room.</param>
public sealed record MenuItem(string Icon, string Text, Action Act, AppEntry? App = null, Action? More = null, nint Window = 0, string? Brief = null);

/// <summary>Right-click and list menus.</summary>
public sealed class MenuWindow : SceneWindow
{
    static MenuWindow? open; readonly Panel p; readonly Point spot; string? key; static string? pressed; static MenuWindow? under; const double Air = 14, Room = 28;   // around the menu: how far it keeps from what opened it, and space for its shadow
    /// <summary>
    /// The top bar and the Dock never take the focus, so an open menu does not notice clicks on them and has to be told. The click
    /// itself comes first: on the same spot it only closes the menu, on another button it opens the next one. Anywhere else, the menu closes afterwards.
    /// </summary>
    internal static void Dismiss() => open?.Shut();
    internal static MenuWindow? Current => open;
    internal static void Press() { under = open; pressed = open?.key; }
    internal static void Release() { if (under != null && under == open) open.Shut(); under = null; pressed = null; }
    public static void Show(Theme t, IEnumerable<(string icon, string text, Action act)> items, bool above = false, RECT? anchor = null, string? dock = null, string? key = null) => List(t, items.Select(i => new MenuItem(i.icon, i.text, i.act)), above, anchor, dock, key);
    /// <param name="key">Which button or icon this menu belongs to. Asking for it again while it is open closes it.</param>
    public static void List(Theme _, IEnumerable<MenuItem> items, bool above = false, RECT? anchor = null, string? dock = null, string? key = null) => Open((t, mon, run) => { var l = new List<Card>(); return (Rows(t, items, run, l, (int)((mon.Width - 60) / Card.Wide)), l, []); }, above, anchor, dock, key);
    /// <summary>What is in a large folder that is kept in the top bar, below its button. It is for opening things; they are arranged on the desktop.</summary>
    public static void Folder(Zone z, RECT anchor, string key) => Open((t, mon, run) => { var l = new List<Btn>(); return (Inside(t, z, mon, run, l), [], l); }, false, anchor, "top", key);
    static void Open(Func<Theme, Monitor, Action<Action>, (Border body, List<Card> cards, List<Btn> icons)> make, bool above, RECT? anchor, string? dock, string? key)
    {
        bool same = key != null && (key == pressed || key == open?.key); pressed = null; open?.Shut(); if (same) return; Native.GetCursorPos(out var p); var mon = App.Mons.FirstOrDefault(m => p.X >= m.Bounds.L && p.X < m.Bounds.R && p.Y >= m.Bounds.T && p.Y < m.Bounds.B) ?? App.Mons[0];
        // The size has to be known before there is a window. The colours follow what is below, about where the pointer is.
        var t = App.Over(mon, new RECT(p.X - 60, p.Y - 60, p.X + 60, p.Y + 60)); MenuWindow? w = null; var (body, cards, icons) = make(t, mon, a => { w!.Shut(); a(); }); body.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); int W = (int)Math.Ceiling((body.DesiredSize.Width + Air * 2) * mon.Scale), h = (int)Math.Ceiling((body.DesiredSize.Height + Air * 2) * mon.Scale), x = p.X - 14, y = above ? p.Y - h : p.Y - 14; var from = p;
        if (anchor is { } a)
        {
            x = above ? (a.L + a.R) / 2 - W / 2 : a.L - 14; y = above ? a.T - h : a.B - 8; from = new POINT { X = (a.L + a.R) / 2, Y = above ? a.T : a.B };
            // From a Dock icon: open away from the side it sits on, centred on the icon.
            if (dock != null) { x = dock switch { "left" => a.R - 8, "right" => a.L - W + 8, _ => (a.L + a.R - W) / 2 }; y = dock switch { "top" => a.B - 8, "bottom" => a.T - h + 8, _ => (a.T + a.B - h) / 2 }; from = new POINT { X = dock switch { "left" => a.R, "right" => a.L, _ => (a.L + a.R) / 2 }, Y = dock switch { "top" => a.B, "bottom" => a.T, _ => (a.T + a.B) / 2 } }; }
        }
        x = Math.Clamp(x, mon.Bounds.L + 4, Math.Max(mon.Bounds.R - W - 4, mon.Bounds.L + 4)); y = Math.Clamp(y, mon.Bounds.T + 4, Math.Max(mon.Bounds.B - h - 4, mon.Bounds.T + 4)); double k = mon.Scale;
        int room = (int)(Room * k); open = w = new MenuWindow(mon, t, new RECT(x - room, y - room, x + W + room, y + h + room), body, new Point(Room + Math.Clamp((from.X - x) / k, Air + 14, W / k - Air - 14), Room + Math.Clamp((from.Y - y) / k, Air, h / k - Air - 8))) { key = key, cards = cards, icons = icons, Roomy = icons.Count > 0 }; w.Begin();
        // Without focus the menu would not notice clicks elsewhere and could stay on top of an app.
        var guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) }; guard.Tick += (_, _) => { if (!w.Up) guard.Stop(); else if (!w.IsActive && !w.held) { guard.Stop(); w.Shut(); } }; guard.Start();
    }
    /// <summary>An open window in a menu: its picture, and the title below.</summary>
    sealed class Card : Btn
    {
        const double W = 196, H = 122, Pad = 7; public const double Wide = W + Pad * 2, Round = 8; public readonly nint Of; readonly Canvas box = new() { Width = W, Height = H }; readonly FrameworkElement? icon; readonly Border edge;
        public Card(Theme t, MenuItem i, Action click) : base(t, null, click)
        {
            // All keep their shape, and very small windows are not blown up to fill the card. A thin line around the picture sets white windows off from light glass.
            Of = i.Window; Radius = 13; Padding = new Thickness(Pad, Pad, Pad, 6); var px = Previews.SizeOf(Of) ?? new Size(W * 4, H * 4); double k = Math.Min(Math.Min(W / px.Width, H / px.Height), 1); double w = Math.Round(px.Width * k), h = Math.Round(px.Height * k);
            edge = new Border { Width = w + 2, Height = h + 2, CornerRadius = new CornerRadius(Round + 1), Background = t.Fill, BorderBrush = t.Line, BorderThickness = new Thickness(1) }; Canvas.SetLeft(edge, Math.Round((W - w) / 2) - 1); Canvas.SetTop(edge, Math.Round((H - h) / 2) - 1); box.Children.Add(edge);
            if (i.App != null) { icon = new Tile(44, i.App); Canvas.SetLeft(icon, (W - 44) / 2); Canvas.SetTop(icon, (H - 44) / 2); box.Children.Add(icon); }
            var title = Kit.Text(i.Brief ?? i.Text, 13, t.Ink).M(0, 6); title.Width = W; title.TextAlignment = TextAlignment.Center; Content = Kit.Stack(box, title); this.Name(i.Text);
        }
        /// <summary>Puts the picture in. Where there is none, the icon of the app stays.</summary>
        public void Show(Previews on, UIElement body, double scale)
        {
            var at = edge.TranslatePoint(new Point(1, 1), body); if (on.Add(Of, new Rect(at.X * scale, at.Y * scale, (edge.Width - 2) * scale, (edge.Height - 2) * scale), Round * scale)) { if (icon != null) icon.Visibility = Visibility.Hidden; }
        }
    }
    static Border Inside(Theme t, Zone z, Monitor mon, Action<Action> run, List<Btn> icons)
    {
        var l = Zones.Read(z.Items); var plus = new Btn(t, Kit.Icon("plus", 19, t.Ink2), () => run(() => App.PickFor(z))) { Width = 30, Height = 30, Radius = 15 }.Name("添加应用、文件夹或文件", true); var head = Kit.Row("*a", Kit.Text(z.Name, 15, t.Ink, Kit.Bold), plus).M(5, 0, 0, 6);
        if (l.Count == 0) { var empty = Kit.Text("还是空的，点右上角的加号添加", 13, t.Ink2).M(5, 4, 5, 10); empty.Width = 230; return new Border { Padding = new Thickness(Zones.Pad, 9, 12, 8), Child = Kit.Stack(head, empty) }; }
        // Wide rather than high, and never higher than most of the screen. The rest is reached by scrolling.
        int cols = Math.Clamp((int)Math.Ceiling(Math.Sqrt(l.Count * 1.7)), Math.Min(l.Count, 3), Math.Max((int)((mon.Width - 120) / Zones.CellW), 3)), rows = (l.Count + cols - 1) / cols, seen = Math.Clamp((int)((mon.Height * .72 - 120) / Zones.CellH), 1, rows); var g = new UniformGrid { Columns = cols }; var list = new Scroller(t, g, 13) { Width = cols * Zones.CellW };
        foreach (var i in l)
        {
            var b = ZoneIcon.Dress(new Btn(t, null, () => run(() => Apps.Open(i.Target))), t, i); int row = icons.Count / cols; icons.Add(b); g.Children.Add(b); b.MouseRightButtonUp += (_, e) => { e.Handled = true; ZoneIcon.Menu(t, z, i); };
            b.GotKeyboardFocus += (_, _) => { if (InputManager.Current.MostRecentInputDevice is KeyboardDevice) list.To(Math.Clamp(list.Offset, (row + 1 - seen) * Zones.CellH, row * Zones.CellH)); };
        }
        list.Fit(seen * Zones.CellH, rows * Zones.CellH); var body = new Border { Padding = new Thickness(Zones.Pad, 9, Zones.Pad, 10), Background = Brushes.Transparent, Child = Kit.Stack(head, list) }; body.MouseWheel += (_, e) => e.Handled = list.Wheel(-e.Delta * .7); return body;
    }
    /// <param name="most">How many pictures fit beside each other.</param>
    static Border Rows(Theme t, IEnumerable<MenuItem> items, Action<Action> run, List<Card> cards, int most)
    {
        var s = new StackPanel(); foreach (var i in items) if (i.Window != 0) cards.Add(new Card(t, i, () => run(i.Act)));
        if (cards.Count > 0)
        {
            // Up to three in one row, more in two rows.
            var g = new UniformGrid { Columns = Math.Clamp(cards.Count <= 3 ? cards.Count : (cards.Count + 1) / 2, 1, Math.Max(most, 1)) }; foreach (var c in cards) g.Children.Add(c); s.Children.Add(g); s.Children.Add(Kit.Rule(t, 6, 6));
        }
        foreach (var (icon, text, act, app, more, _, _) in items.Where(i => i.Window == 0))
        {
            var b = new Btn(t, Kit.Line((app != null ? new Tile(20, app) : (FrameworkElement)Kit.Icon(icon, 18, t.Ink)).M(0, 0, 10), Kit.Text(text.Length > 40 ? text[..40] + "…" : text, 14, t.Ink)), () => run(act)) { Height = 35, Radius = 11, Padding = new Thickness(13, 0, 16, 0), HorizontalContentAlignment = HorizontalAlignment.Left, Tag = app }.Name(text); s.Children.Add(b);
            // Closing now would hand the keyboard to another app, and the menu that is about to open would close with it.
            if (more != null) b.MouseRightButtonUp += (_, e) => { e.Handled = true; under = null; more(); };
        }
        return new Border { Padding = new Thickness(7), Child = s };
    }
    MenuWindow(Monitor m, Theme t, RECT place, Border body, Point from) : base(m, t, place, true, true)
    {
        Title = "菜单"; Scene.Deep = true; spot = from; p = Scene.Add(18, body, .5); p.Origin = from; p.Target(Air + Room, Air + Room, Math.Ceiling(body.DesiredSize.Width), Math.Ceiling(body.DesiredSize.Height)); Scene.Retint(); body.Width = p.TW;
        Deactivated += (_, _) => { if (!held) Shut(); }; PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Shut(); else if (e.Key is Key.Down or Key.Up) { bool down = e.Key == Key.Down; e.Handled = true; var on = Keyboard.FocusedElement as UIElement ?? this; if ((cards.Count > 0 || icons.Count > 0) && on is Btn && on.MoveFocus(new TraversalRequest(down ? FocusNavigationDirection.Down : FocusNavigationDirection.Up))) return; on.MoveFocus(new TraversalRequest(down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous)); } };
    }
    /// <summary>More than a list of choices: a click beside its buttons does not close it.</summary>
    internal bool Roomy { get; private init; }
    List<Card> cards = []; List<Btn> icons = []; Previews? views; Rect rest, was;
    void Begin()
    {
        Rise(); if (cards.Count == 0) return; p.Body!.UpdateLayout(); rest = new Rect(p.TX, p.TY, p.TW, p.TH); views = new Previews(H); foreach (var c in cards) c.Show(views, p.Body, Mon.Scale); Scene.Moved += Follow;
    }
    /// <summary>
    /// The pictures are not part of what this window draws, so they have to be told where the glass is. Windows shows them a frame or two before the
    /// glass that was drawn for the same moment, so they stay one step behind, and they only show while the glass is close to where it opens to.
    /// </summary>
    void Follow()
    {
        double k = Mon.Scale; double Off(Rect r) => Math.Max(Math.Max(Math.Abs(r.X - rest.X), Math.Abs(r.Y - rest.Y)), Math.Max(Math.Abs(r.Width - rest.Width), Math.Abs(r.Height - rest.Height)));
        var now = new Rect(p.X, p.Y, Math.Max(p.W, 0), Math.Max(p.H, 0)); bool still = now == rest; var at = still ? now : was; double off = Math.Max(Off(now), Off(at)); was = now;
        views!.Move(still ? Math.Round(at.X * k) : at.X * k, still ? Math.Round(at.Y * k) : at.Y * k, new Rect(at.X * k, at.Y * k, at.Width * k, at.Height * k), Math.Clamp(1.1 - off / 36, 0, 1));
    }
    protected override void OnClosed(EventArgs e) { views?.Dispose(); base.OnClosed(e); }
    internal string DevPick(string text) { var l = cards.Concat(icons).Concat(((StackPanel)((Border)p.Body!).Child).Children.OfType<Btn>()).ToList(); string N(Btn b) => System.Windows.Automation.AutomationProperties.GetName(b); l.FirstOrDefault(b => N(b) == text)?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); return $"active {IsActive}: " + string.Join(" / ", l.Select(N)); }
    // ---- Staying open beside the menu of another program, like the tray of Windows ----
    bool held; int turn;
    /// <summary>From now on it stays open although it loses the keyboard. False if it is closed already.</summary>
    internal bool Hold() { if (!Up) return false; held = true; turn++; return true; }
    internal void Let() { held = false; if (!IsActive) Shut(); }
    /// <summary>Waits until that menu is gone. A click beside both closes the list as well; a choice in the menu does not, unless the program opens a window for it.</summary>
    internal async Task Beside(TrayMenus.Menu m)
    {
        int my = turn; bool down = Native.Pressed, on = false; Native.SetWindowPos(H, m.Top, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);   // under the menu, not over it
        var front = WinList.Front; bool open = true, pressed = false; POINT at; while (open)
        {
            await Task.Delay(30); if (!Up || my != turn) return; Native.GetCursorPos(out at); bool now = Native.Pressed, fresh = now && !down; down = now; open = m.Open;
            // Presses on programs with administrator rights cannot be seen. For those it counts where the pointer is when the menu goes.
            if (fresh || !open && !pressed) { pressed |= fresh; var h = Native.GetAncestor(Native.WindowFromPoint(at), 2); on = h == H || m.Has(h) || !fresh && m.Around(at); if (!on) { Shut(); return; } }
        }
        for (int i = 0; i < 10 && !IsActive; i++) { await Task.Delay(40); if (!Up || my != turn) return; var f = Native.GetForegroundWindow(); if (f != front && m.Of(f) && Native.IsWindowVisible(f)) { Shut(); return; } }
        held = false; if (!IsActive && (!Native.SetForegroundWindow(H) || Native.GetForegroundWindow() != H)) Native.SwitchToThisWindow(H, true);
    }
    /// <summary>Takes the row of an app out.</summary>
    internal void TakeOut(AppEntry app) { var s = (StackPanel)((Border)p.Body!).Child; if (s.Children.OfType<Btn>().FirstOrDefault(b => b.Tag == app) is not { } row) return; s.Children.Remove(row); p.Target(p.TX, p.TY, p.TW, Math.Ceiling(p.Natural().Height)); Scene.Retint(); Scene.Wake(); }
    void Shut() { if (!Up) return; if (open == this) open = null; Sink(p, spot, () => { views?.Dispose(); Close(); }); }
}

public sealed class ToastWindow : SceneWindow
{
    readonly TextBlock text; readonly Panel p; readonly DispatcherTimer t = new() { Interval = TimeSpan.FromSeconds(2.6) };
    public ToastWindow(Monitor m, Theme th) : base(m, th, Region(m, m.Width / 2 - 260, m.Height - Math.Max(190, Dock.Room("bottom", m) + 100), 520, 76))
    {
        IsHitTestVisible = false; text = Kit.Text("", 14, th.Ink, Kit.Mid); p = Scene.Add(18, new Border { Child = text, Padding = new Thickness(20, 9, 20, 10) }, .34); t.Tick += (_, _) => { t.Stop(); p.Leave(260, 40); Scene.Wake(); };
    }
    public void Say(string s) { text.Text = s; if (!IsVisible) Show(); var z = p.Natural(); p.Origin = new Point(260, 44); p.Target(260 - z.Width / 2, 16, z.Width, z.Height); Scene.Retint(); Scene.Judge(); Scene.Wake(); t.Stop(); t.Start(); }
}
