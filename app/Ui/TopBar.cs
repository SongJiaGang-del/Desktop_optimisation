using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Droplet;

/// <summary>Three glass capsules: current window, mode and detail, machine status. Another one comes up beside the first while apps have a new message, and one beside the last holds the large folders that are kept up here. Other monitors get a short version.</summary>
public sealed class TopBar : SceneWindow
{
    public const double Reserve = 48; const double Y = 7, Ht = 36;
    readonly Panel left, right, folders; readonly Panel? mid, note; readonly StackPanel chips = Kit.Line(); string chipped = ""; readonly StackPanel calls = Kit.Line(); readonly Tile icon = new(20); readonly TextBlock title, cpu, down, date, time, batt; readonly Border battFill; readonly Icon wifi, speaker; readonly TextBlock loud; readonly Btn volume; readonly DispatcherTimer quiet = new() { Interval = TimeSpan.FromSeconds(1.4) }; int heard = -1, wheel; AppBar? bar;
    TextBlock word = null!, modeName = null!; Icon modeIcon = null!; StackPanel drops = null!, full = null!; FrameworkElement mini = null!; Switch keep = null!; FrameworkElement amount = null!, docked = null!, lifted = null!, pieces = null!, ways = null!; readonly List<(string id, Btn b, Icon i)> parts = []; Segment way = null!; GlassSlider lift = null!; TextBlock height = null!, fromWhere = null!; readonly HashSet<FrameworkElement> extras = []; GlassSlider dial = null!; Segment modes = null!; bool open; readonly DispatcherTimer hover = new(); DateTime clock;

    public TopBar(Monitor m, Theme t) : base(m, t, Region(m, 0, 0, m.Width, m.Primary ? 430 : 66))
    {
        title = Kit.Text("桌面", 14, t.Ink, Kit.Mid); title.MaxWidth = 260;
        var name = new Btn(t, Kit.Line(icon, title.M(9)), ListWindows) { Height = 28, Padding = new Thickness(7, 0, 8, 0), Radius = 14 }.Name("打开的窗口"); Scene.Shadow = false;
        var menu = new Btn(t, Kit.Icon("drop", 20, t.Ink), () => App.MainMenu(false, Under(left!))) { Width = 32, Height = 28, Radius = 14 }.Name("水滴菜单：设置、退出", true); left = Scene.Add(18, Cap(m.Primary ? Kit.Line(menu, name) : name, m.Primary ? 5 : 8), .06); if (m.Primary) { Extra(left, 0, menu); note = Scene.Add(18, Cap(calls, 5), .06); Alerts.Changed += Called; }
        cpu = Num("", 34); down = Num("", 66); time = Num("", double.NaN); date = Num("", double.NaN); Rows(time, 16, 17); Rows(date, 11, 12.5); batt = Num("", double.NaN); battFill = new Border { CornerRadius = new CornerRadius(1.5), Background = t.Ink, HorizontalAlignment = HorizontalAlignment.Left }; wifi = Kit.Icon("wifi", 20, t.Ink);
        var body = new Border { BorderBrush = t.Ink, BorderThickness = new Thickness(1.4), CornerRadius = new CornerRadius(4), Padding = new Thickness(1.4), Width = 24, Height = 12, Child = battFill, VerticalAlignment = VerticalAlignment.Center };
        var row = Kit.Line(); right = Scene.Add(18, Cap(row, 9), .06); right.Without = Spared; folders = Scene.Add(18, Cap(chips, 5), .06); void At(int lv, FrameworkElement e) => row.Children.Add(lv > 0 ? right.At(lv, e) : e);
        // What only the main monitor has. A slim desktop leaves it out.
        void Extra(Panel p, int lv, FrameworkElement e) { extras.Add(p.At(lv, e)); p.Without = Spared; } void Only(int lv, FrameworkElement e) { Extra(right, lv, e); row.Children.Add(e); }
        if (m.Primary) { Only(66, Stat("CPU", cpu)); Only(46, Stat("下行", down)); Only(0, Small("up", "后台应用和系统托盘", TrayMenu)); }
        var net = new Btn(t, Kit.Line(wifi), () => Native.Chord(0x5B, 0x41)) { Height = 26, Padding = new Thickness(5, 0, 5, 0) }.Name("网络和快速设置", true); At(8, net);
        speaker = Kit.Icon("vol2", 20, t.Ink); loud = Num("", 36).M(4); loud.Visibility = Visibility.Collapsed; volume = new Btn(t, Kit.Line(speaker, loud), () => Native.Chord(0x5B, 0x41)) { Height = 26, Padding = new Thickness(5, 0, 5, 0) }; At(8, new Grid { Children = { volume } });
        volume.MouseWheel += (_, e) => { e.Handled = true; Turn(e.Delta); }; volume.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; Sound.Mute(!Sound.Muted); } }; volume.MouseRightButtonUp += (_, e) => { e.Handled = true; VolumeMenu(); };
        // The number shows only while the volume is being changed, and does not leave from under the pointer.
        quiet.Tick += (_, _) => { if (volume.IsMouseOver) return; quiet.Stop(); loud.Visibility = Visibility.Collapsed; Arrange(); };
        var bt = new Btn(t, Kit.Line(body, right.At(30, batt.M(6))), () => Native.Chord(0x5B, 0x41)) { Height = 26, Padding = new Thickness(5, 0, 5, 0) }.Name("电池\n右键选择是否显示百分比", true); bt.MouseRightButtonUp += (_, e) => { e.Handled = true; BatteryMenu(bt); }; if (SystemStats.Battery >= 0) At(0, bt);
        // The way to the settings is there in every mode, however little else is.
        if (m.Primary) At(0, Small("gear", "设置", () => App.ShowSettings(null, true))); var when = new Btn(t, Kit.Stack(time, date), () => Native.Chord(0x5B, 0x4E)) { Height = 32, Padding = new Thickness(7, 0, 7, 0) }.Name("日历和通知\n右键选择时间的显示方式", true); At(0, when); when.MouseRightButtonUp += (_, e) => { e.Handled = true; TimeMenu(when); };
        if (m.Primary) { mid = Scene.Add(18, BuildMid(), .06); var h = mid.Host!; h.MouseEnter += (_, _) => Expect(true, 90); h.MouseRightButtonUp += (_, e) => { e.Handled = true; DockMenu(); }; h.MouseLeave += (_, e) => { if (!dial.IsMouseCaptured && !lift.IsMouseCaptured) Expect(false, 420); }; h.MouseWheel += (_, e) => { if (Store.S.Dials) App.SetDetail(Store.S.Now.Detail + Math.Sign(e.Delta) * 4); }; hover.Tick += (_, _) => { hover.Stop(); if (open != want) { open = want; Kit.Fade(full, open ? 1 : 0, 200); Kit.Fade(mini, open ? 0 : 1, 160); full.IsHitTestVisible = open; mini.IsHitTestVisible = !open; Arrange(); } }; }
        MouseMove += (_, e) => { double x = GlassScene.LightX; Light(e, this); if (x != GlassScene.LightX) Scene.Redraw(); }; if (m.Primary) Scene.Extra = _ => { if (App.Desk is { } k) { k.Shade("left", left, 0, 0); k.Shade("right", right, 0, 0); k.Shade("folders", folders, 0, 0); k.Shade("mid", mid!, 0, 0); k.Shade("note", note!, 0, 0); } return 0; };
        WinList.Changed += Caption; SystemStats.Tick += Tick; Apps.Loaded += Caption; Sound.Changed += Hear; Caption(); Tick(); Hear(); Arrange(); foreach (var p in Scene.Panels) p.Snap();
    }
    /// <summary>What is left out although the detail would show it.</summary>
    bool Spared(FrameworkElement e) => Store.S.Slim && extras.Contains(e) || e == batt && !Store.S.Percent;
    internal void BatteryMenu(FrameworkElement? at = null)
    {
        bool on = Store.S.Percent; void Set(bool v) { Store.S.Percent = v; Store.Touch(); if (v && Store.S.Now.Detail < 30) App.Toast("信息度到 30 以上才显示百分比"); }
        MenuWindow.Show(T, [(on ? "check" : "none", "显示电量百分比", () => Set(true)), (on ? "none" : "check", "只显示电池图标", () => Set(false)), ("gear", "外观设置", () => App.ShowSettings("look"))], false, Below(at ?? batt), key: "battery");
    }
    /// <summary>A button for each large folder that is kept here, or a single one for all of them if there is no room.</summary>
    /// <param name="w">Width of the capsule beside it.</param>
    void Chips(double w)
    {
        var l = Store.S.Zones.Where(z => Store.S.Tops(z) && App.Home(z.Screen) == Mon).ToList(); double x = Mon.Width - 18 - w; folders.Origin = new Point(x + 10, Y + 10); if (l.Count == 0) { folders.Leave(x, Y); chipped = ""; return; }
        // The open panel in the middle must not cover them.
        double room = x - 8 - (mid != null ? Mon.Width / 2 + 215 : 18 + left.TW) - 8; bool one = l.Count > 1 && l.Count * 36 + 10 > room; var now = one + string.Join("|", l.Select(z => $"{z.Id} {z.Name} {string.Join(" ", Zones.Read(z.Items).Take(4).Select(i => i.Target))}"));
        if (now != chipped)
        {
            chipped = now; chips.Children.Clear();
            if (one) { var b = new Btn(T, Kit.Icon("grid", 20, T.Ink)) { Width = 34, Height = 28, Radius = 12 }.Name($"{l.Count} 个大文件夹", true); b.Click += (_, _) => MenuWindow.Show(T, l.Select(z => ("grid", z.Name, (Action)(() => MenuWindow.Folder(z, Below(b), "zone " + z.Id)))), false, Below(b), key: "zones"); chips.Children.Add(b); }
            else foreach (var z in l)
            {
                var b = new Btn(T, Mini(z)) { Width = 34, Height = 28, Radius = 10 }.Name(z.Name, true).M(1, 0, 1); b.Click += (_, _) => MenuWindow.Folder(z, Below(b), "zone " + z.Id); chips.Children.Add(b);
                b.MouseRightButtonUp += (_, e) => { e.Handled = true; MenuWindow.Show(T, [("grid", $"展开「{z.Name}」", () => MenuWindow.Folder(z, Below(b), "zone " + z.Id)), ("window", "大文件夹都放回桌面", () => App.SetFolders("show")), ("hide", $"在{Modes.Now.name}模式中隐藏", () => { Store.S.Now.On[z.Key] = false; Store.Touch(); App.Toast($"已隐藏「{z.Name}」，可在设置里重新打开"); }), ("gear", "设置", () => App.ShowSettings("zones"))], false, Below(b), key: "chip " + z.Id); };
            }
        }
        double wide = folders.Natural().Width; folders.Target(x - 8 - wide, Y, wide, Ht);
    }
    /// <summary>The first four things in it, as small as they get.</summary>
    FrameworkElement Mini(Zone z)
    {
        var l = Zones.Read(z.Items).Take(4).ToList(); if (l.Count == 0) return Kit.Icon("grid", 20, T.Ink); var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Width = 24, Height = 24 }; foreach (var i in l) g.Children.Add(new Tile(10, Apps.FromPin(i)) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }); return g;
    }
    internal string DevChips() => $"folders {folders.On} at {folders.TX:F0} wide {folders.TW:F0} [{string.Join(", ", chips.Children.Cast<Btn>().Select(b => System.Windows.Automation.AutomationProperties.GetName(b)))}], right from {right.TX:F0}: [{string.Join(", ", ((StackPanel)((Border)right.Body!).Child).Children.Cast<FrameworkElement>().Where(e => e.Visibility == Visibility.Visible).Select(e => System.Windows.Automation.AutomationProperties.GetName(e).Split('\n')[0]))}], percent {batt.Visibility}";
    /// <summary>One hopping icon for each app with a new message. A click opens the app.</summary>
    void Called()
    {
        var now = Alerts.Waiting; foreach (var b in calls.Children.Cast<Btn>().Where(b => !now.Contains((AppEntry)b.Tag)).ToList()) { if (now.Count == 0) break; Kit.Calm(b); calls.Children.Remove(b); }
        foreach (var a in now) if (!calls.Children.Cast<Btn>().Any(b => b.Tag == a))
        {
            var hop = new TranslateTransform(); var plate = new Border { Background = T.Accent, CornerRadius = new CornerRadius(10), Width = 30, Height = 28, Opacity = 0 }; var face = new Tile(20, a) { RenderTransform = hop, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; var b = new Btn(T, new Grid { Children = { plate, face } }, () => Alerts.Open(a)) { Width = 32, Height = 28, Radius = 14, Tag = a }.Name($"{a.Name} 有新消息，点击打开", true); b.MouseRightButtonUp += (_, e) => { e.Handled = true; MenuWindow.Show(T, [("window", $"打开 {a.Name}", () => Alerts.Open(a)), ("check", "忽略这次提醒", () => Alerts.Drop(a)), ("mute", $"不再提醒 {a.Name}", () => { Alerts.Mute(a); App.Toast($"不再提醒 {a.Name}，可在 Dock 设置里恢复"); })], false, Below(b), key: "call " + a.Target); };
            calls.Children.Add(b); Kit.Call(b, hop, plate, new Vector(0, -5));
        }
        // The last one leaves together with its glass.
        if (now.Count == 0) { note!.Leave(18 + left.TW, Y); Scene.Wake(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; t.Tick += (_, _) => { t.Stop(); if (Alerts.Waiting.Count > 0) return; foreach (var b in calls.Children.Cast<Btn>()) Kit.Calm(b); calls.Children.Clear(); }; t.Start(); } else Arrange();
    }
    internal string DevCalls(string v)
    {
        if (v == "open" && calls.Children.Count > 0) ((Btn)calls.Children[0]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); return $"beside the window name: glass {note!.On} at {note.X:F0} wide {note.W:F0}, [{string.Join(", ", calls.Children.Cast<Btn>().Select(b => ((AppEntry)b.Tag).Name))}]";
    }
    internal void DevOpen() => Expect(true, 10);
    internal void DevPress(string v)
    {
        if (v == "away") Expect(false, 420); else if (v == "right") mid!.Host!.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right) { RoutedEvent = MouseRightButtonUpEvent });
        else if (v.StartsWith("lift ")) { int n = int.Parse(v[5..]); lift.Value = n; App.SetSlimGap(n); height.Text = v[5..]; } else if (v == "keep") { keep.IsChecked = !keep.IsChecked; keep.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); } else modes.DevPick(v);
    }
    internal string DevMid() => $"middle {mid!.TW:F0}x{mid.TH:F0} open {open}, shows {modeName.Text}, slider {amount.IsVisible}, parts [{string.Join(", ", parts.Where(p => p.b.Selected).Select(p => p.id))}] {pieces.IsVisible}, folders {ways.IsVisible}, dock switch {docked.IsVisible} {keep.IsChecked}";
    /// <summary>What happens to the Dock on a slim desktop. The choice is kept.</summary>
    void DockMenu()
    {
        bool k = Store.S.SlimDock; void Keep(bool v) { App.SetSlimDock(v); App.Toast(v ? "已记住：精简时保留 Dock" : "已记住：精简时隐藏 Dock"); }
        MenuWindow.Show(T, [(k ? "check" : "none", "精简时保留 Dock", () => Keep(true)), (k ? "none" : "check", "精简时隐藏 Dock", () => Keep(false))], false, Under(mid!), key: "slim");
    }
    bool want; void Expect(bool v, int ms) { want = v; hover.Interval = TimeSpan.FromMilliseconds(ms); hover.Stop(); hover.Start(); }
    static Border Cap(FrameworkElement e, double pad) => new() { Height = Ht, Padding = new Thickness(pad, 0, pad, 0), Child = e };
    /// <summary>The time stands above the date, both centred, with lines close enough together to fit the bar.</summary>
    static void Rows(TextBlock b, double size, double line) { b.FontSize = size; b.LineHeight = line; b.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; b.HorizontalAlignment = HorizontalAlignment.Center; b.TextAlignment = TextAlignment.Center; }
    TextBlock Num(string s, double w) { var x = Kit.Text(s, 14.5, T.Ink, Kit.Bold, true); x.Width = w; return x; }
    FrameworkElement Stat(string n, TextBlock v) => Kit.Line(Kit.Text(n, 12, T.Ink2), v.M(6)).M(6, 0, 5);
    Btn Small(string i, string n, Action a) => new Btn(T, Kit.Icon(i, 20, T.Ink), a) { Width = 28, Height = 26 }.Name(n, true).M(1, 0, 1);

    FrameworkElement BuildMid()
    {
        modeIcon = Kit.Icon("work", 20, T.Ink); modeName = Kit.Text("", 14, T.Ink, Kit.Mid); drops = Kit.Line(); for (int i = 0; i < 5; i++) drops.Children.Add(new Ellipse { Width = 6, Height = 6 }.M(i == 0 ? 0 : 3.5)); drops.VerticalAlignment = VerticalAlignment.Center;
        mini = new Border { Height = Ht, Padding = new Thickness(16, 0, 16, 0), Child = Kit.Line(modeIcon, modeName.M(9), drops.M(11)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        modes = new Segment(T, Modes.Choices.Select(m => (m.id, m.name, (string?)m.icon)), Modes.Current, App.SetMode); word = Kit.Text("", 14, T.Ink2); dial = new GlassSlider(T).Name("信息度"); dial.Moved += v => App.SetDetail((int)v); dial.LostMouseCapture += (_, _) => { if (!mid!.Host!.IsMouseOver) Expect(false, 420); };
        amount = Kit.Stack(Kit.Row("*a", Kit.Text("信息度", 14, T.Ink, Kit.Mid), word).M(5, 14, 5, 8), dial.M(5, 0, 5)); keep = new Switch(T, Store.S.SlimDock, "精简时保留 Dock", App.SetSlimDock);
        // Only for a slim desktop, which starts out empty: what to put on it.
        var row = Kit.Line(); foreach (var (id, name, icon) in Widget.Kinds.Prepend(("clock", "时间和日期", "clock"))) { var i = Kit.Icon(icon, 19, T.Ink); var b = new Btn(T, i, () => { var on = Store.S.Now.On; on[id] = !on.GetValueOrDefault(id); Store.Touch(); }) { Width = 40, Height = 31, Radius = 11, Rest = T.Fill, SelectedFill = T.Accent }.Name(name, true).M(6); parts.Add((id, b, i)); row.Children.Add(b); }
        pieces = Kit.Row("*a", Kit.Text("桌面组件", 14, T.Ink, Kit.Mid), row).M(5, 14, 5); way = new Segment(T, Zones.Ways.Select(w => (w.id, w.name, (string?)null)), Store.S.Now.Folders, App.SetFolders, 29); ways = Kit.Stack(Kit.Text("大文件夹", 14, T.Ink, Kit.Mid).M(5, 14, 5, 7), way);
        height = Kit.Text("", 14, T.Ink2); fromWhere = Kit.Text("", 14, T.Ink, Kit.Mid); lift = new GlassSlider(T) { Minimum = 10, Maximum = Dock.MaxFloat, Value = Store.S.SlimGap }.Name("Dock 的高度"); lift.Moved += v => { App.SetSlimGap((int)v); height.Text = $"{v:F0}"; }; lift.LostMouseCapture += (_, _) => { if (!mid!.Host!.IsMouseOver) Expect(false, 420); };
        lifted = Kit.Stack(Kit.Row("*a", fromWhere, height).M(5, 12, 5, 8), lift.M(5, 0, 5));
        docked = Kit.Stack(Kit.Row("*a", Kit.Stack(Kit.Text("保留 Dock", 14, T.Ink, Kit.Mid), Kit.Text("桌面空着时一直显示，有窗口时躲开，碰屏幕边缘唤出", 12, T.Ink2).M(0, 1)), keep).M(5, 14, 5), lifted); full = Kit.Stack(modes, pieces, amount, ways, docked).M(18, 16, 18, 18); full.Width = 394; full.Opacity = 0; full.IsHitTestVisible = false; var g = new Grid(); g.Children.Add(mini); g.Children.Add(full); return g;
    }
    public void Arrange()
    {
        int d = Store.S.Now.Detail; bool few = mid != null && Store.S.Slim;
        foreach (var p in new[] { left, right }) { p.Reveal(d); double w = p == right ? Dated() : p.Natural().Width; p.Target(p == left ? 18 : Mon.Width - 18 - w, Y, w, Ht); if (p == right) Chips(w); }
        if (note != null) { note.Origin = new Point(18 + left.TW - 10, Y + 10); if (Alerts.Waiting.Count > 0) note.Target(18 + left.TW + 8, Y, note.Natural().Width, Ht); else note.Leave(18 + left.TW, Y); }
        if (mid != null)
        {
            // On a slim desktop the capsule is only a small drop with the icon, and the slider has nothing to do until there is a widget.
            static Visibility If(bool v) => v ? Visibility.Visible : Visibility.Collapsed; modeName.Visibility = drops.Visibility = If(!few); amount.Visibility = If(Store.S.Dials); pieces.Visibility = If(few); ways.Visibility = If(few && Store.S.Zones.Count > 0); way.Set(Store.S.Now.Folders);
            foreach (var (id, b, i) in parts) { b.Selected = Store.S.Now.On.GetValueOrDefault(id); i.Brush = b.Selected ? T.OnAccent : T.Ink; } docked.Visibility = few ? Visibility.Visible : Visibility.Collapsed; keep.Show(Store.S.SlimDock); lifted.Visibility = Store.S.SlimDock ? Visibility.Visible : Visibility.Collapsed; if (!lift.IsMouseCaptured) lift.Value = Store.S.SlimGap; height.Text = $"{Store.S.SlimGap}"; fromWhere.Text = Store.S.DockSide switch { "bottom" => "离屏幕底部的高度", "top" => "离顶栏的距离", _ => "离屏幕边缘的距离" }; ((Border)mini).Padding = new Thickness(few ? 8 : 16, 0, few ? 8 : 16, 0);
            var m = Modes.Choices.First(x => x.id == Modes.Current); modeIcon.Kind = m.icon; modeName.Text = m.name; modes.Set(m.id); dial.Value = d; word.Text = Modes.Word(d); int[] at = [0, 20, 40, 60, 84]; for (int i = 0; i < 5; i++) ((Ellipse)drops.Children[i]).Fill = d >= at[i] ? T.Accent : T.Groove;
            mid.Natural(); mini.Measure(new Size(999, 99)); full.Measure(new Size(999, 999)); double w = open ? 430 : mini.DesiredSize.Width, h = open ? full.DesiredSize.Height : Ht; mid.R = open ? 27 : 18; mid.Target((Mon.Width - w) / 2, Y, w, h);
        }
        Scene.Retint(); Scene.Wake();
    }
    /// <summary>The ways to show the time, from short to long, with the date part each of them has right now.</summary>
    public static readonly (string id, string name)[] TimeStyles = [("time", "时间"), ("day", "月日"), ("full", "年月日"), ("week", "加星期")];
    public static string TimeStyle => TimeStyles.Any(x => x.id == Store.S.TimeStyle) ? Store.S.TimeStyle : "full";
    static string DatePart(string style, DateTime n) => style switch { "time" => "", "day" => $"{n.Month}/{n.Day}", "week" => $"{n.Year}/{n.Month}/{n.Day} 周{"日一二三四五六"[(int)n.DayOfWeek]}", _ => $"{n.Year}/{n.Month}/{n.Day}" };
    public static string TimeSample(string style) { var n = DateTime.Now; return $"{DatePart(style, n)} {n:HH:mm}".Trim(); }
    /// <summary>Fills in the date and returns the width of the right capsule. On a narrow screen the date gets shorter before it reaches its neighbour.</summary>
    double Dated()
    {
        double room; if (mid != null) { mini.Measure(new Size(999, 99)); room = (Mon.Width - mini.DesiredSize.Width) / 2 - 32; } else room = Mon.Width - 50 - left.TW; if (Dev.Room > 0) room = Dev.Room; double w = 0; var n = DateTime.Now;
        for (int i = Array.FindIndex(TimeStyles, x => x.id == TimeStyle); i >= 0; i--) { var s = DatePart(TimeStyles[i].id, n); date.Text = s; date.Visibility = s == "" ? Visibility.Collapsed : Visibility.Visible; time.M(0, s == "" ? 0 : 1.5); w = right.Natural().Width; if (w <= room) break; }
        return w;
    }
    internal void TimeMenu(FrameworkElement? at = null) => MenuWindow.Show(T, [.. TimeStyles.Select(x => (x.id == TimeStyle ? "check" : "none", TimeSample(x.id), (Action)(() => { Store.S.TimeStyle = x.id; Store.Touch(); }))), ("gear", "外观设置", () => App.ShowSettings("look"))], false, Below(at ?? time), key: "time");
    RECT Below(FrameworkElement e) { double k = Mon.Scale; var p = e.TranslatePoint(new Point(), this); int x = Place.L + (int)(p.X * k); return new RECT(x, Place.T + (int)(Y * k), x + (int)(e.ActualWidth * k), Place.T + (int)((Y + Ht) * k)); }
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
    void Hear()
    {
        bool first = heard < 0, moved = heard != Sound.Level; heard = Sound.Has ? Sound.Level : -1; volume.Visibility = Sound.Has ? Visibility.Visible : Visibility.Collapsed;
        speaker.Kind = Sound.Muted ? "mute" : Sound.Level == 0 ? "vol0" : Sound.Level < 50 ? "vol1" : "vol2"; loud.Text = Sound.Muted && !moved ? "静音" : $"{Sound.Level}%"; volume.Name(Sound.Muted ? $"已静音，音量 {Sound.Level}%\n滚轮调节，中键取消静音" : $"音量 {Sound.Level}%\n滚轮调节，中键静音", true);
        if (!first && Sound.Has) { loud.Visibility = Visibility.Visible; quiet.Stop(); quiet.Start(); } Arrange();
    }
    /// <summary>Two percent per notch, like the Windows taskbar. Touchpads send fractions of a notch, which are added up.</summary>
    void Turn(int delta) { if (Math.Sign(delta) != Math.Sign(wheel)) wheel = 0; wheel += delta; int n = wheel / 60; if (n == 0) return; wheel -= n * 60; Sound.Set(Sound.Level + n); }
    internal void DevWheel(int d) => volume.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, d) { RoutedEvent = MouseWheelEvent });
    internal void VolumeMenu()
    {
        MenuWindow.Show(T, [(Sound.Muted ? "vol2" : "mute", Sound.Muted ? "取消静音" : "静音", () => Sound.Mute(!Sound.Muted)), ("system", "音量合成器", () => Apps.Open("ms-settings:apps-volume")), ("gear", "声音设置", () => Apps.Open("ms-settings:sound"))], false, Below(volume), key: "volume");
    }
    /// <summary>What used to sit in the notification area: a click opens the app, a right click the menu of its icon. The real area is one click further.</summary>
    internal void TrayMenu() { if (!Shell.EndPeek()) MenuWindow.List(T, [.. TrayApps.Running().Take(18).Select(a => new MenuItem("", a.App.Name, () => TrayApps.Show(a.App), a.App, () => TrayApps.Menu(a))), new MenuItem("up", "显示系统托盘", Shell.Peek)], false, Under(right), key: "tray"); }
    internal void ListWindows()
    {
        var l = WinList.All.Take(14).ToList(); if (l.Count == 0) { App.Toast("没有打开的窗口"); return; } MenuWindow.List(T, l.Select(w => new MenuItem("window", w.Title, () => WinList.Activate(w.H), Dock.Entry(w))), false, Under(left), key: "windows");
    }
    RECT Under(Panel p) { double k = Mon.Scale; return new RECT(Place.L + (int)(p.X * k), Place.T + (int)(Y * k), Place.L + (int)((p.X + p.W) * k), Place.T + (int)((Y + Ht) * k)); }
    protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); bar = new AppBar(H, 0x8001); Claim(); }
    void Claim() => bar?.Set(new RECT(Mon.Bounds.L, Mon.Bounds.T, Mon.Bounds.R, Mon.Bounds.T + (int)(Reserve * Mon.Scale)));
    public void Verify() => bar?.Verify(Mon.Handle);
    /// <summary>The top bar opens over the Dock, not under it.</summary>
    public void Raise() => Native.SetWindowPos(H, -1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    protected override void OnClosed(EventArgs e) { bar?.Remove(); hover.Stop(); quiet.Stop(); Sound.Changed -= Hear; WinList.Changed -= Caption; SystemStats.Tick -= Tick; Apps.Loaded -= Caption; Alerts.Changed -= Called; foreach (var b in calls.Children.Cast<Btn>()) Kit.Calm(b); base.OnClosed(e); }
}
