using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Droplet;

/// <summary>One block of information on the desktop. Detail 0..100 decides how much of it is shown.</summary>
public abstract class Widget(Theme t, string id, string name, string icon, int from)
{
    public readonly string Id = id, Name = name, Icon = icon; public readonly int From = from; protected readonly Theme T = t; public Panel P = null!; public int Level { get; private set; }
    public static readonly (string id, string name, string icon)[] Kinds = [("weather", "天气", "cloudsun"), ("agenda", "日程和待办", "check"), ("media", "音乐", "media"), ("system", "系统状态", "system")];
    public event Action? Resized; protected Action? Undo; public void Release() { Undo?.Invoke(); Undo = null; }
    public abstract FrameworkElement Build();
    public abstract void Refresh();
    public void Show(int level) { Level = level; Refresh(); P.Reveal(level); }
    protected void Grow() => Resized?.Invoke();
    /// <summary>How many steps taller this widget would like to be, and how many the layout gave it.</summary>
    public int Wish { get; protected set; } public int Given { get; private set; } public double Step { get; protected init; }
    public void Give(int steps) { if (steps == Given) return; Given = steps; Stretched(); }
    protected virtual void Stretched() { }
    /// <summary>The mouse wheel over this widget. False if there is nothing to scroll.</summary>
    public virtual bool Wheel(int delta) => false;
    protected static Border Pad(FrameworkElement c) => new() { Padding = new Thickness(20, 18, 20, 18), Child = c };
}

public sealed class WeatherWidget(Theme t) : Widget(t, "weather", "天气", "cloudsun", 10)
{
    internal static int Deg(double v) => (int)Math.Round(v);   // never "-0"
    Icon icon = null!; TextBlock temp = null!, word = null!, range = null!, city = null!; HourCurve curve = null!; Grid days = null!, now = null!; Btn pick = null!; StackPanel more = null!;
    public override FrameworkElement Build()
    {
        icon = Kit.Icon("cloudsun", 36, T.Ink, 1.35); temp = Kit.Text("", 36, T.Ink, null, true).M(12, 0, 12); word = Kit.Text("", 14, T.Ink, Kit.Bold); range = P.At(30, Kit.Text("", 12, T.Ink2)); city = Kit.Text("", 12, T.Ink2); city.VerticalAlignment = VerticalAlignment.Top; city.MaxWidth = 90; var mid = Kit.Stack(word, range); mid.VerticalAlignment = VerticalAlignment.Center;
        now = Kit.Row("aa*a", icon, temp, mid, city); curve = P.At(52, new HourCurve(T) { Height = 82 }.M(0, 13)); days = P.At(78, new Grid()).M(0, 14); more = Kit.Stack(curve, days);
        pick = new Btn(T, Kit.Line(Kit.Icon("cloudsun", 20, T.Ink).M(0, 0, 10), Kit.Text("选择城市后显示天气", 14, T.Ink)), () => App.ShowSettings("widgets")) { HorizontalContentAlignment = HorizontalAlignment.Left, Height = 32 };
        Weather.Changed += Refresh; Undo = () => Weather.Changed -= Refresh; return Pad(Kit.Stack(pick, now, more));
    }
    public override void Refresh()
    {
        var d = Weather.Data; bool ok = d != null; pick.Visibility = ok ? Visibility.Collapsed : Visibility.Visible; now.Visibility = more.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        if (d == null) { ((TextBlock)((StackPanel)pick.Content).Children[1]).Text = Store.S.City == null ? "选择城市后显示天气" : Weather.Problem ?? "正在获取天气…"; Grow(); return; }
        var (w, i) = Weather.Describe(d.Code, d.Day); icon.Kind = i; temp.Text = $"{Deg(d.Now)}°"; word.Text = w; city.Text = d.City; if (d.Days.Count > 0) range.Text = $"最高 {Deg(d.Days[0].Hi)}°，最低 {Deg(d.Days[0].Lo)}°，体感 {Deg(d.Feels)}°"; city.VerticalAlignment = Level >= 30 ? VerticalAlignment.Top : VerticalAlignment.Center; curve.Set(d);
        days.Children.Clear(); days.ColumnDefinitions.Clear();
        for (int k = 0; k < d.Days.Count; k++) { var y = d.Days[k]; days.ColumnDefinitions.Add(new ColumnDefinition()); var s = Kit.Stack(Kit.Text(y.Date.Date == DateTime.Today ? "今天" : "周" + "日一二三四五六"[(int)y.Date.DayOfWeek], 12, T.Ink2), Kit.Icon(Weather.Describe(y.Code).icon, 20, T.Ink).M(0, 5, 0, 5), Kit.Text($"{Deg(y.Hi)}°", 14, T.Ink, Kit.Bold, true), Kit.Text($"{Deg(y.Lo)}°", 12, T.Ink2, null, true)); foreach (FrameworkElement e in s.Children) e.HorizontalAlignment = HorizontalAlignment.Center; days.Children.Add(s.Col(k)); }
        Grow();
    }
}

public sealed class HourCurve(Theme t) : FrameworkElement
{
    WeatherData? d; public void Set(WeatherData w) { d = w; InvalidateVisual(); }
    protected override void OnRender(DrawingContext g)
    {
        if (d == null || d.Hours.Count < 2) return; double w = ActualWidth, lo = d.Hours.Min(), hi = Math.Max(d.Hours.Max(), lo + 3), st = (w - 20) / (d.Hours.Count - 1); Point At(int i) => new(10 + st * i, 52 - (d.Hours[i] - lo) / (hi - lo) * 30);
        var s = new StreamGeometry(); using (var c = s.Open()) { c.BeginFigure(At(0), false, false); for (int i = 1; i < d.Hours.Count; i++) { Point a = At(i - 1), b = At(i); double m = (a.X + b.X) / 2; c.BezierTo(new Point(m, a.Y), new Point(m, b.Y), b, true, true); } }
        g.DrawGeometry(null, new Pen(t.Accent, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, s);
        for (int i = 0; i < d.Hours.Count; i++) { var f = Kit.Fmt(this, $"{WeatherWidget.Deg(d.Hours[i])}°", 12.5, t.Ink); var p = At(i); g.DrawText(f, new Point(p.X - f.Width / 2, p.Y - 21)); f = Kit.Fmt(this, i == 0 ? "现在" : $"{d.HoursFrom.AddHours(i * 2):HH}时", 12, t.Ink2); g.DrawText(f, new Point(Math.Clamp(p.X - f.Width / 2, 0, w - f.Width), 65)); }
    }
}

public sealed class AgendaWidget(Theme t) : Widget(t, "agenda", "日程和待办", "check", 5)
{
    TextBlock left = null!; StackPanel list = null!; string sig = "";
    public override FrameworkElement Build()
    {
        left = Kit.Text("", 12, T.Ink2); var head = P.At(34, Kit.Row("*a", Kit.Text("今天", 15, T.Ink, Kit.Bold), left)).M(0, 0, 0, 9); list = new StackPanel(); var add = Input.Make(T, "添加待办，按 Enter 保存", 14, out var box); box.Padding = new Thickness(0, 0, 0, 1);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter && box.Text.Trim() != "") { Todos.Add(box.Text.Trim()); box.Text = ""; } else if (e.Key == Key.Escape) { box.Text = ""; Keyboard.ClearFocus(); } };
        var wrap = P.At(48, new Border { Height = 36, CornerRadius = new CornerRadius(12), Background = T.Fill, Padding = new Thickness(11, 0, 11, 0), Child = add }).M(0, 7); Todos.Changed += Refresh; Undo = () => Todos.Changed -= Refresh; return Pad(Kit.Stack(head, list, wrap));
    }
    public override void Refresh()
    {
        var all = Todos.Current(); var open = all.Where(x => !x.Done).ToList(); int n = Level < 20 ? 1 : Math.Min(6, 2 + (Level - 20) / 15); var show = n == 1 ? open.Take(1).ToList() : all.Take(n).ToList(); left.Text = all.Count == 0 ? "" : open.Count == 0 ? "都完成了" : $"还有 {open.Count} 项";
        var s = $"{n}|{Level >= 70}|" + string.Join("|", show.Select(x => $"{x.Text}{x.Done}{x.Due:d}{x.Source}")) + open.Count + Todos.AnySource; if (s == sig) return; sig = s; list.Children.Clear();
        if (show.Count == 0) list.Children.Add(Kit.Text(!Todos.AnySource ? "还没有选择待办来源，请到设置里打开" : "今天没有待办", 14, T.Ink2).M(0, 4, 0, 5));
        foreach (var x in show) list.Children.Add(Row(x, open.Count > 0 && x == open[0], Level >= 70)); Grow();
    }
    Grid Row(Todo x, bool next, bool src)
    {
        var mark = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1.6), BorderBrush = x.Done ? T.Accent : T.Ink2, Background = x.Done ? T.Accent : Brushes.Transparent, Child = x.Done ? Kit.Icon("check", 15, T.OnAccent, 2.6) : null };
        var b = new Btn(T, mark, () => Todos.Toggle(x)) { Width = 30, Height = 30, Radius = 10 }.Name((x.Done ? "取消完成：" : "完成：") + x.Text).M(-5, 0, 6); var t = Kit.Text(x.Text, next ? 15 : 14, x.Done ? T.Ink2 : T.Ink, next ? Kit.Bold : null); if (x.Done) t.TextDecorations = TextDecorations.Strikethrough; if (x.Text.Length > 18) t.ToolTip = x.Text;
        int days = x.Due is { } d ? (d.Date - DateTime.Today).Days : 0; string due = x.Due == null ? "" : days < 0 ? $"逾期 {-days} 天" : days == 0 ? "今天" : "明天"; return Kit.Row("a*aa", b, t, Kit.Text(src ? x.Source : "", 12, T.Ink2).M(src ? 8 : 0), Kit.Text(due, 12, days < 0 ? T.Accent : T.Ink2, days < 0 ? Kit.Bold : null).M(due == "" ? 0 : 9)).M(0, 2, 0, 2);
    }
}

public sealed class MediaWidget(Theme t) : Widget(t, "media", "音乐", "media", 24)
{
    Border cover = null!; TextBlock title = null!, artist = null!, now = null!, len = null!; Icon play = null!; GlassSlider seek = null!; FrameworkElement times = null!; StackPanel ctl = null!; Icon note = null!;
    public override FrameworkElement Build()
    {
        note = Kit.Icon("media", 24, T.Ink2); cover = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(14), Background = T.Fill, Child = note }.M(0, 0, 13); title = Kit.Text("", 14, T.Ink, Kit.Bold); artist = Kit.Text("", 12, T.Ink2).M(0, 1); var txt = Kit.Stack(title, artist); txt.VerticalAlignment = VerticalAlignment.Center;
        Btn B(string i, string a, string n) { var ic = Kit.Icon(i, 20, T.Ink); if (a == "play") play = ic; return new Btn(T, ic, () => Media.Do(a)) { Width = 34, Height = 34, Radius = 17, Rest = a == "play" ? T.Fill : null }.Name(n); }
        ctl = Kit.Line(P.At(42, B("prev", "prev", "上一首")), B("pause", "play", "播放或暂停"), B("next", "next", "下一首")); ctl.VerticalAlignment = VerticalAlignment.Center; now = Kit.Text("0:00", 13, T.Ink2, null, true); len = Kit.Text("0:00", 13, T.Ink2, null, true); seek = new GlassSlider(T) { Maximum = 1000 }.Name("播放进度").M(11, 0, 11); seek.Moved += v => Media.Seek(v / 1000);
        times = P.At(50, Kit.Row("a*a", now, seek, len)).M(0, 11); Media.Changed += Refresh; SystemStats.Tick += Time; Undo = () => { Media.Changed -= Refresh; SystemStats.Tick -= Time; }; return Pad(Kit.Stack(Kit.Row("a*a", cover, txt, ctl), times));
    }
    public override void Refresh()
    {
        bool h = Media.Has; title.Text = !h ? "没有正在播放的内容" : Media.Title == "" ? "未知曲目" : Media.Title; title.FontWeight = h ? Kit.Bold : FontWeights.Normal; artist.Text = h ? Media.Artist : ""; artist.Visibility = artist.Text == "" ? Visibility.Collapsed : Visibility.Visible; ctl.Visibility = h ? Visibility.Visible : Visibility.Collapsed; play.Kind = Media.Playing ? "pause" : "play";
        cover.Background = Media.Cover is { } c ? new ImageBrush(c) { Stretch = Stretch.UniformToFill } : T.Fill; note.Visibility = Media.Cover == null ? Visibility.Visible : Visibility.Hidden; double s = h ? 52 : 34; cover.Width = cover.Height = s; ((FrameworkElement)times).MaxHeight = h && Media.Length > TimeSpan.Zero ? 60 : 0; times.Margin = new Thickness(0, times.MaxHeight > 0 ? 11 : 0, 0, 0); Time(); Grow();
    }
    static string F(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    void Time() { if (!Media.Has || seek.IsMouseCaptured) return; now.Text = F(Media.Position); len.Text = F(Media.Length); if (Media.Length > TimeSpan.Zero) seek.Value = Media.Position / Media.Length * 1000; }
}

public sealed class SystemWidget : Widget
{
    /// <summary>Rows of the memory list: always this many in view, and this many to scroll through. The layout adds more to the view where the column has room.</summary>
    const int Few = 3, Many = 20;
    readonly List<Cell> cells = []; TextBlock down = null!, up = null!; NetLine net = null!; readonly StackPanel list = new(); readonly List<MemoryRow> rows = []; Scroller scroll = null!; FrameworkElement block = null!; object? seen; int count; readonly Dictionary<string, AppEntry> names = [];
    public SystemWidget(Theme t) : base(t, "system", "系统状态", "system", 38) => Step = MemoryRow.High;
    public override FrameworkElement Build()
    {
        var g = new Grid(); void Add(string n, Metric m) { var c = new Cell(T, n, m); if (cells.Count > 0) c.M(9); g.ColumnDefinitions.Add(new ColumnDefinition()); g.Children.Add(c.Col(cells.Count)); cells.Add(c); } Add("CPU", SystemStats.Cpu); Add("显卡", SystemStats.Gpu); Add("内存", SystemStats.Mem);
        down = Kit.Text("", 14, T.Ink, Kit.Bold, true); up = Kit.Text("", 14, T.Ink, Kit.Bold, true); down.Width = up.Width = 76; up.TextAlignment = TextAlignment.Right; var ul = Kit.Text("上行", 12, T.Ink2); ul.HorizontalAlignment = HorizontalAlignment.Right; net = new NetLine(T) { Height = 36 }.M(10, 0, 10);
        var row = P.At(70, Kit.Row("a*a", Kit.Stack(Kit.Text("下行", 12, T.Ink2), down), net, Kit.Stack(ul, up))).M(0, 13); scroll = new Scroller(T, list, 19); block = Kit.Stack(Kit.Rule(T, 13, 8), scroll); block.Visibility = Visibility.Collapsed; var top = P.At(88, Kit.Stack(block));
        SystemStats.Tick += Refresh; Apps.Loaded += Again; Undo = () => { SystemStats.Tick -= Refresh; Apps.Loaded -= Again; }; return Pad(Kit.Stack(g, row, top));
    }
    void Again() { names.Clear(); seen = null; }   // the installed apps are known now, so better names and icons may be too
    public override void Refresh()
    {
        SystemStats.WantTop = Level >= 88 && P.On; foreach (var c in cells) c.Update(Level >= 58); down.Text = SystemStats.Rate(SystemStats.Down); up.Text = SystemStats.Rate(SystemStats.Up); net.InvalidateVisual();
        bool more = false; if (Level >= 88 && !ReferenceEquals(seen, SystemStats.Top)) { seen = SystemStats.Top; int was = count; Fill(); more = was != count; }
        Wish = Level >= 88 ? Math.Max(Math.Min(count, 4 + (Level - 88) / 3) - Few, 0) : 0; if (more) { Stretched(); Grow(); }
    }
    void Fill()
    {
        AppEntry? App(string n, string? exe) => exe == null ? null : names.TryGetValue(exe, out var e) ? e : names[exe] = Apps.ForExe(null, exe, n);
        // Steps of 10 MB, so that the figures and the order do not flicker.
        var l = SystemStats.Top.Select(x => (app: App(x.name, x.exe), x.name, x.mb)).GroupBy(x => x.app?.Name ?? x.name).Select(g => (name: g.Key, g.First().app, mb: Math.Round(g.Sum(x => x.mb) / 10) * 10, all: g.Select(x => x.name).ToArray())).OrderByDescending(x => x.mb).ThenBy(x => x.name, StringComparer.Ordinal).Take(Many).ToList();
        while (rows.Count < l.Count) { var r = new MemoryRow(T, Menu); rows.Add(r); list.Children.Add(r); } for (int i = 0; i < rows.Count; i++) { rows[i].Visibility = i < l.Count ? Visibility.Visible : Visibility.Collapsed; if (i < l.Count) rows[i].Show(l[i].name, l[i].app, l[i].mb, l[i].all); }
        count = l.Count; block.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    /// <summary>Opens beside the widget, level with the row, so that all other rows stay within reach.</summary>
    void Menu(MemoryRow r)
    {
        Point a = P.Host!.PointToScreen(new Point()), b = P.Host.PointToScreen(new Point(P.W, 0)), t = r.PointToScreen(new Point()), u = r.PointToScreen(new Point(0, r.ActualHeight)); MenuWindow.List(T, Leave.Menu(r.Title, r.Names), false, new RECT((int)a.X, (int)t.Y, (int)b.X, (int)u.Y), Store.S.Places[Id].Right ? "right" : "left");
    }
    protected override void Stretched() => scroll.Fit(Math.Min(count, Few + Given) * MemoryRow.High, count * MemoryRow.High);
    public override bool Wheel(int delta) => Level >= 88 && scroll.Wheel(-delta / 120.0 * 3 * MemoryRow.High);
    internal string Dev(string v)
    {
        if (v.StartsWith("wheel ")) Wheel(int.Parse(v[6..])); if (v == "cold") { names.Clear(); var w = System.Diagnostics.Stopwatch.StartNew(); Fill(); double a = w.Elapsed.TotalMilliseconds; Fill(); return $"first {a:F1} ms, again {w.Elapsed.TotalMilliseconds - a:F1} ms"; } return $"level {Level} in view {scroll.Height / MemoryRow.High:F0} of {count}, wish {Wish}, given {Given}, offset {scroll.Offset:F0}, box {P.TX:F0},{P.TY:F0} {P.TW:F0}x{P.TH:F0}: {string.Join(" / ", rows.Take(count).Select(r => r.Label))}";
    }
}

/// <summary>A program and the memory it uses.</summary>
public sealed class MemoryRow : Grid
{
    public const double High = 24; readonly Tile tile = new(18); readonly Border none; readonly TextBlock name, size; AppEntry? app; public string Title => name.Text; public string[] Names { get; private set; } = [];
    internal string Label => $"{name.Text} {size.Text}{(app == null ? " (no icon)" : "")}";
    public MemoryRow(Theme t, Action<MemoryRow> menu)
    {
        Height = High; Background = Brushes.Transparent; MouseRightButtonUp += (_, e) => { e.Handled = true; menu(this); };
        name = Kit.Text("", 14, t.Ink).M(10, 0, 10); size = Kit.Text("", 12, t.Ink2, null, true); none = Tile.Glyph(t, "system", 18); Children.Add(Kit.Row("a*a", new Grid { Children = { none, tile } }, name, size));
    }
    /// <param name="names">The names of the processes this row adds up.</param>
    public void Show(string n, AppEntry? a, double mb, string[] names) { name.Text = n; Names = names; size.Text = mb >= 1000 ? $"{mb / 1024:F1} GB" : $"{mb:F0} MB"; tile.Visibility = a != null ? Visibility.Visible : Visibility.Hidden; none.Visibility = a == null ? Visibility.Visible : Visibility.Hidden; if (a != null && a != app) tile.Show(a); app = a; }
}

/// <summary>A reading whose recent history fills the cell like liquid.</summary>
public sealed class Cell(Theme t, string name, Metric m) : FrameworkElement
{
    bool sub; public void Update(bool s) { sub = s; Height = s ? 104 : 86; InvalidateVisual(); }
    protected override void OnRender(DrawingContext g)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 4) return; g.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 15, 15)); g.DrawRectangle(t.Fill, null, new Rect(0, 0, w, h)); Point At(int i) => new(w * i / (m.Hist.Length - 1.0), h - h * .46 * m.Hist[i] / 100);
        StreamGeometry S(bool fill) { var s = new StreamGeometry(); using var c = s.Open(); c.BeginFigure(At(0), fill, fill); for (int i = 1; i < m.Hist.Length; i++) { Point a = At(i - 1), b = At(i); double x = (a.X + b.X) / 2; c.BezierTo(new Point(x, a.Y), new Point(x, b.Y), b, true, true); } if (fill) { c.LineTo(new Point(w, h + 2), false, false); c.LineTo(new Point(0, h + 2), false, false); } return s; }
        g.PushOpacity(.30); g.DrawGeometry(t.Accent, null, S(true)); g.Pop(); g.PushOpacity(.9); g.DrawGeometry(null, new Pen(t.Accent, 1.6), S(false)); g.Pop();
        g.DrawText(Kit.Fmt(this, name, 12, t.Ink2, null, false), new Point(12, 11)); var v = Kit.Fmt(this, $"{m.Value:F0}", 25, t.Ink); g.DrawText(v, new Point(12, 28)); g.DrawText(Kit.Fmt(this, "%", 13, t.Ink), new Point(14 + v.Width, 38)); var n = m.Temp is { } c2 ? $"{c2:F0}°C" : m.Note; if (sub && n != "") g.DrawText(Kit.Fmt(this, n, 12, t.Ink), new Point(12, 58)); g.Pop();
    }
}
public sealed class NetLine(Theme t) : FrameworkElement
{
    protected override void OnRender(DrawingContext g)
    {
        var a = SystemStats.Net; double w = ActualWidth, h = ActualHeight, top = Math.Max(a.Max(), 200_000); Point At(int i) => new(w * i / (a.Length - 1.0), h - 2 - (h - 5) * Math.Sqrt(a[i] / top)); var s = new StreamGeometry(); using (var c = s.Open()) { c.BeginFigure(At(0), false, false); for (int i = 1; i < a.Length; i++) { Point p = At(i - 1), q = At(i); double x = (p.X + q.X) / 2; c.BezierTo(new Point(x, p.Y), new Point(x, q.Y), q, true, true); } } g.DrawGeometry(null, new Pen(t.Accent, 1.8), s);
    }
}
