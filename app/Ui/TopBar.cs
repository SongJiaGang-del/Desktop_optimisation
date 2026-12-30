using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Droplet;

/// <summary>Three glass capsules: current window, mode and detail, machine status. Other monitors get a short version.</summary>
public sealed class TopBar : SceneWindow
{
    public const double Reserve = 48; const double Y = 7, Ht = 36;
    readonly Panel left, right; readonly Panel? mid; readonly Tile icon = new(20); readonly TextBlock title, cpu, down, time, batt; readonly Border battFill; readonly Icon wifi; AppBar? bar;
    TextBlock word = null!, modeName = null!; Icon modeIcon = null!; StackPanel drops = null!, full = null!; FrameworkElement mini = null!; GlassSlider dial = null!; Segment modes = null!; bool open; readonly DispatcherTimer hover = new(); DateTime clock;

    public TopBar(Monitor m, Theme t) : base(m, t, Region(m, 0, 0, m.Width, m.Primary ? 190 : 66))
    {
        title = Kit.Text("桌面", 14, t.Ink, Kit.Mid); title.MaxWidth = 260;
        var name = new Btn(t, Kit.Line(icon, title.M(9)), ListWindows) { Height = 28, Padding = new Thickness(7, 0, 8, 0), Radius = 14 }.Name("打开的窗口"); Scene.Shadow = false;
        left = Scene.Add(18, Cap(m.Primary ? Kit.Line(new Btn(t, Kit.Icon("drop", 20, t.Ink), () => App.MainMenu(false, Under(left!))) { Width = 32, Height = 28, Radius = 14 }.Name("水滴菜单：设置、退出", true), name) : name, m.Primary ? 5 : 8), .06);
        cpu = Num("", 34); down = Num("", 66); time = Num("", double.NaN); time.FontSize = 15.5; batt = Num("", double.NaN); battFill = new Border { CornerRadius = new CornerRadius(1.5), Background = t.Ink, HorizontalAlignment = HorizontalAlignment.Left }; wifi = Kit.Icon("wifi", 20, t.Ink);
        var body = new Border { BorderBrush = t.Ink, BorderThickness = new Thickness(1.4), CornerRadius = new CornerRadius(4), Padding = new Thickness(1.4), Width = 24, Height = 12, Child = battFill, VerticalAlignment = VerticalAlignment.Center };
        var row = Kit.Line(); right = Scene.Add(18, Cap(row, 9), .06); void At(int lv, FrameworkElement e) => row.Children.Add(lv > 0 ? right.At(lv, e) : e);
        if (m.Primary) { At(66, Stat("CPU", cpu)); At(46, Stat("下行", down)); At(0, Small("up", "后台应用和系统托盘", TrayMenu)); }
        var net = new Btn(t, Kit.Line(wifi), () => Native.Chord(0x5B, 0x41)) { Height = 26, Padding = new Thickness(5, 0, 5, 0) }.Name("网络和快速设置", true); At(8, net);
        var bt = new Btn(t, Kit.Line(body, right.At(30, batt.M(6))), () => Native.Chord(0x5B, 0x41)) { Height = 26, Padding = new Thickness(5, 0, 5, 0) }.Name("电池", true); if (SystemStats.Battery >= 0) At(0, bt);
        if (m.Primary) At(0, Small("gear", "设置", () => App.ShowSettings(null, true))); At(0, new Btn(t, time, () => Native.Chord(0x5B, 0x4E)) { Height = 26, Padding = new Thickness(6, 0, 6, 0) }.Name("日历和通知", true));
        if (m.Primary) { mid = Scene.Add(18, BuildMid(), .06); var h = mid.Host!; h.MouseEnter += (_, _) => Expect(true, 90); h.MouseLeave += (_, e) => { if (!dial.IsMouseCaptured) Expect(false, 420); }; h.MouseWheel += (_, e) => App.SetDetail(Store.S.Now.Detail + Math.Sign(e.Delta) * 4); hover.Tick += (_, _) => { hover.Stop(); if (open != want) { open = want; Kit.Fade(full, open ? 1 : 0, 200); Kit.Fade(mini, open ? 0 : 1, 160); full.IsHitTestVisible = open; mini.IsHitTestVisible = !open; Arrange(); } }; }
        MouseMove += (_, e) => { double x = GlassScene.LightX; Light(e, this); if (x != GlassScene.LightX) Scene.Redraw(); }; if (m.Primary) Scene.Extra = _ => { if (App.Desk is { } k) { k.Shade("left", left, 0, 0); k.Shade("right", right, 0, 0); k.Shade("mid", mid!, 0, 0); } return 0; };
        WinList.Changed += Caption; SystemStats.Tick += Tick; Apps.Loaded += Caption; Caption(); Tick(); Arrange(); foreach (var p in Scene.Panels) p.Snap();
    }
    internal void DevOpen() => Expect(true, 10);
    bool want; void Expect(bool v, int ms) { want = v; hover.Interval = TimeSpan.FromMilliseconds(ms); hover.Stop(); hover.Start(); }
    static Border Cap(FrameworkElement e, double pad) => new() { Height = Ht, Padding = new Thickness(pad, 0, pad, 0), Child = e };
    TextBlock Num(string s, double w) { var x = Kit.Text(s, 14.5, T.Ink, Kit.Bold, true); x.Width = w; return x; }
    FrameworkElement Stat(string n, TextBlock v) => Kit.Line(Kit.Text(n, 12, T.Ink2), v.M(6)).M(6, 0, 5);
    Btn Small(string i, string n, Action a) => new Btn(T, Kit.Icon(i, 20, T.Ink), a) { Width = 28, Height = 26 }.Name(n, true).M(1, 0, 1);

    FrameworkElement BuildMid()
    {
        modeIcon = Kit.Icon("work", 20, T.Ink); modeName = Kit.Text("", 14, T.Ink, Kit.Mid); drops = Kit.Line(); for (int i = 0; i < 5; i++) drops.Children.Add(new Ellipse { Width = 6, Height = 6 }.M(i == 0 ? 0 : 3.5)); drops.VerticalAlignment = VerticalAlignment.Center;
        mini = new Border { Height = Ht, Padding = new Thickness(16, 0, 16, 0), Child = Kit.Line(modeIcon, modeName.M(9), drops.M(11)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        modes = new Segment(T, Modes.All.Select(m => (m.id, m.name, (string?)m.icon)), Store.S.Mode, App.SetMode); word = Kit.Text("", 14, T.Ink2); dial = new GlassSlider(T).Name("信息度"); dial.Moved += v => App.SetDetail((int)v); dial.LostMouseCapture += (_, _) => { if (!mid!.Host!.IsMouseOver) Expect(false, 420); };
        full = Kit.Stack(modes, Kit.Row("*a", Kit.Text("信息度", 14, T.Ink, Kit.Mid), word).M(5, 14, 5, 8), dial.M(5, 0, 5)).M(18, 16, 18, 18); full.Width = 394; full.Opacity = 0; full.IsHitTestVisible = false; var g = new Grid(); g.Children.Add(mini); g.Children.Add(full); return g;
    }
    public void Arrange()
    {
        int d = Store.S.Now.Detail; foreach (var p in new[] { left, right }) { p.Reveal(d); double w = p.Natural().Width; p.Target(p == left ? 18 : Mon.Width - 18 - w, Y, w, Ht); }
        if (mid != null)
        {
            var m = Modes.Now; modeIcon.Kind = m.icon; modeName.Text = m.name; modes.Set(m.id); dial.Value = d; word.Text = Modes.Word(d); int[] at = [0, 20, 40, 60, 84]; for (int i = 0; i < 5; i++) ((Ellipse)drops.Children[i]).Fill = d >= at[i] ? T.Accent : T.Groove;
            mid.Natural(); mini.Measure(new Size(999, 99)); full.Measure(new Size(999, 999)); double w = open ? 430 : mini.DesiredSize.Width, h = open ? full.DesiredSize.Height : Ht; mid.R = open ? 27 : 18; mid.Target((Mon.Width - w) / 2, Y, w, h);
        }
        Scene.Retint(); Scene.Wake();
    }
    void Caption()
    {
        var w = WinList.All.FirstOrDefault(x => x.H == WinList.Front && x.Mon == Mon.Handle) ?? (Mon.Primary ? null : WinList.All.FirstOrDefault(x => x.Mon == Mon.Handle && !x.Min)); string s = "桌面"; if (w != null) { var a = Dock.Entry(w); s = a.Name; icon.Show(a); }
        icon.Visibility = w == null ? Visibility.Collapsed : Visibility.Visible; title.Margin = new Thickness(w == null ? 2 : 9, 0, 0, 0); if (title.Text == s) return; title.Text = s; Arrange();
    }
    void Tick()
    {
        cpu.Text = $"{SystemStats.Cpu.Value:F0}%"; down.Text = SystemStats.Rate(SystemStats.Down); var n = DateTime.Now; bool grow = n.Minute != clock.Minute || clock == default; clock = n; time.Text = n.ToString("HH:mm"); var k = SystemStats.Online ? "wifi" : "wifioff"; wifi.Kind = k;
        if (SystemStats.Battery >= 0) { var s = $"{SystemStats.Battery}%"; grow |= batt.Text != s; batt.Text = s; battFill.Width = 18.4 * SystemStats.Battery / 100; } if (grow) Arrange();
    }
    /// <summary>What used to sit in the notification area. The real one is one click further, for its own menus.</summary>
    void TrayMenu() => MenuWindow.List(T, [.. TrayApps.Running().Take(18).Select(a => new MenuItem("", a.Name, () => TrayApps.Show(a), a)), new MenuItem("up", "显示系统托盘", Shell.Peek)], false, Under(right));
    void ListWindows()
    {
        var l = WinList.All.Take(14).ToList(); if (l.Count == 0) { App.Toast("没有打开的窗口"); return; } MenuWindow.Show(T, l.Select(w => ("window", w.Title, (Action)(() => WinList.Activate(w.H)))), false, Under(left));
    }
    RECT Under(Panel p) { double k = Mon.Scale; return new RECT(Place.L + (int)(p.X * k), Place.T + (int)(Y * k), Place.L + (int)((p.X + p.W) * k), Place.T + (int)((Y + Ht) * k)); }
    protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); bar = new AppBar(H, 0x8001); Claim(); }
    void Claim() => bar?.Set(new RECT(Mon.Bounds.L, Mon.Bounds.T, Mon.Bounds.R, Mon.Bounds.T + (int)(Reserve * Mon.Scale)));
    public void Verify() => bar?.Verify(Mon.Handle);
    /// <summary>The top bar opens over the Dock, not under it.</summary>
    public void Raise() => Native.SetWindowPos(H, -1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    protected override void OnClosed(EventArgs e) { bar?.Remove(); hover.Stop(); WinList.Changed -= Caption; SystemStats.Tick -= Tick; Apps.Loaded -= Caption; base.OnClosed(e); }
}
