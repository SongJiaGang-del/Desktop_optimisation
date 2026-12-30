using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Droplet;

/// <summary>One box for apps, files, sums, modes and detail. Also used to choose what goes into a large folder.</summary>
public sealed class SearchWindow : SceneWindow
{
    sealed record Hit(string Text, string Kind, Action Go, AppEntry? App = null, string Glyph = "doc", string? Hint = null, string? Path = null) { public Pin? Pin => App?.ToPin() ?? (Path != null ? Apps.FromPath(Path) : null); public string? Target => App?.Target ?? Path; }
    Zone? into; readonly TextBlock ask, end; readonly List<(Hit h, Border mark)> marks = [];
    const double Wd = 640; readonly Panel p; readonly TextBox box; readonly ContentControl list = new() { Focusable = false }; readonly ScrollViewer scroll; List<Hit> hits = []; List<Hit> files = []; readonly List<Btn> rows = []; int sel; bool grid; readonly DispatcherTimer wait = new() { Interval = TimeSpan.FromMilliseconds(70) }; int turn, retry;

    public SearchWindow(Monitor m, Theme t) : base(m, t, Region(m, (m.Width - Wd) / 2 - 40, m.Height * .15, Wd + 80, 620), true, true)
    {
        var f = Input.Make(t, "搜索应用和文件，或输入算式、模式名", 21, out box); var esc = new Border { CornerRadius = new CornerRadius(7), Background = t.Fill, Padding = new Thickness(8, 3, 8, 3), Child = end = Kit.Text("Esc", 12, t.Ink2), VerticalAlignment = VerticalAlignment.Center }; esc.MouseLeftButtonUp += (_, _) => Dismiss(); ask = (TextBlock)f.Children[0];
        scroll = new ScrollViewer { Content = list, MaxHeight = 474, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        p = Scene.Add(30, Kit.Stack(Kit.Row("a*a", Kit.Icon("search", 25, t.Ink), f.M(13, 0, 13), esc).M(8, 2, 8, 14), scroll).M(18, 18, 18, 18), .30); ((FrameworkElement)p.Body!).Width = Wd - 36; p.Origin = new Point(Wd / 2 + 40, 0);
        box.TextChanged += (_, _) => { files = []; sel = 0; Fill(); wait.Stop(); wait.Start(); }; wait.Tick += (_, _) => { wait.Stop(); FindFiles(); }; PreviewKeyDown += Keys; Deactivated += (_, _) => { if (!Dev.On) Dismiss(); }; Apps.Loaded += Fill;
    }
    public bool Desk { get; private set; }
    /// <param name="zone">Choose for this large folder instead of opening things.</param>
    public void Open(bool desk, Zone? zone = null) { Desk = desk; into = zone; ask.Text = zone == null ? "搜索应用和文件，或输入算式、模式名" : $"搜索，点一下放进「{zone.Name}」，再点取出"; end.Text = zone == null ? "Esc" : "完成"; scroll.ScrollToTop(); box.Text = ""; files = []; sel = 0; Fill(); if (!IsVisible) Show(); Scene.Paused = false; Activate(); Native.SetForegroundWindow(H); box.Focus(); Fill(); }
    internal void Type(string q) => box.Text = q;
    /// <summary>Never stay on top of an app that has taken over.</summary>
    public void Check() { if (IsVisible && !IsActive && !Dev.On) Dismiss(); }
    public void Dismiss() { if (!IsVisible) return; wait.Stop(); p.On = false; p.W = p.H = 0; Hide(); Scene.Paused = true; }

    void FindFiles()
    {
        var q = box.Text.Trim(); if (q.Length < 2) return; int my = ++turn; if (!Everything.Available) { if (Everything.Wake() && retry++ < 12) { wait.Interval = TimeSpan.FromMilliseconds(350); wait.Start(); } return; } retry = 0; wait.Interval = TimeSpan.FromMilliseconds(70);
        Everything.Query(App.Hub, q + " !\"$Recycle.Bin\" !\\Windows\\ !\\node_modules\\", 40, r => { if (my != turn || !IsVisible) return; files = r.Where(x => !Apps.Desk.Any(d => d.Target.Equals(x.path, StringComparison.OrdinalIgnoreCase))).OrderBy(x => Rank(x.path, q)).Take(5).Select(x => new Hit(Path.GetFileName(x.path.TrimEnd('\\')) is { Length: > 0 } n ? n : x.path, x.folder ? "文件夹" : "文件", () => Apps.Open(x.path), null, x.folder ? "files" : "doc", Path.GetDirectoryName(x.path), x.path)).ToList(); Fill(); });
    }
    static int Rank(string p, string q) { var n = Path.GetFileNameWithoutExtension(p); return (n.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0 : n.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 40 : 90) + Math.Min(p.Count(c => c == '\\') * 3, 40) + (p.Contains("AppData", StringComparison.OrdinalIgnoreCase) ? 60 : 0); }
    static int Score(AppEntry a, string s) => a.Name.StartsWith(s, StringComparison.OrdinalIgnoreCase) ? 4 : a.Initials.StartsWith(s) ? 3 : a.Name.Contains(s, StringComparison.OrdinalIgnoreCase) ? 2 : a.Exe != null && Path.GetFileNameWithoutExtension(a.Exe).StartsWith(s, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    List<Hit> Look(string q)
    {
        var o = new List<Hit>(); var s = q.ToLowerInvariant(); if (into != null) { Known(); return o.Take(9).ToList(); } if (Calc.Try(q, out var v)) { var r = v.ToString("0.##########"); o.Add(new Hit($"{q} = {r}", "复制结果", () => { try { Clipboard.SetText(r); App.Toast("结果已复制"); } catch { } }, null, "calc")); }
        if (int.TryParse(s.Replace("信息度", "").Trim().TrimEnd('%'), out var d) && d is >= 0 and <= 100) o.Add(new Hit($"把信息度调到 {d}", "操作", () => App.SetDetail(d), null, "gear")); foreach (var m in Modes.All) if (m.name.Contains(s) || "模式".Contains(s) || Pinyin.Initials(m.name + "模式").StartsWith(s) && s.Length > 1) o.Add(new Hit($"切换到{m.name}模式", "操作", () => App.SetMode(m.id), null, m.icon));
        if ("设置".Contains(s) || s == "sz") o.Add(new Hit("打开设置", "操作", () => App.ShowSettings(), null, "gear")); Known(); return o.Take(9).ToList();
        void Known() { o.AddRange(Apps.All.Concat(Apps.Desk.Where(a => a.Kind is not ("应用" or "桌面"))).Select(a => (k: Score(a, s) * 2 - (a.Kind == "应用" ? 0 : 1), a)).Where(x => x.k > 0).OrderByDescending(x => x.k).ThenBy(x => x.a.Name.Length).Take(6).Select(x => new Hit(x.a.Name, x.a.Kind, () => Apps.Open(x.a.Target), x.a))); o.AddRange(files); }
    }
    void Fill()
    {
        var q = box.Text.Trim(); rows.Clear(); marks.Clear(); grid = q == "";
        if (grid)
        {
            var st = new StackPanel(); hits = []; var pins = (Store.S.Pins ?? []).Select(Apps.FromPin).ToList(); var rest = Apps.Desk.Where(a => Desk || !pins.Any(p => a.Kind == "应用" && Apps.Same(p, a))).ToList();
            void Section(string title, List<AppEntry> l, FrameworkElement? side = null)
            {
                if (l.Count == 0) return; var head = Kit.Row("*a", Kit.Text(title, 13, T.Ink2), side ?? new Border()).M(10, hits.Count > 0 ? 14 : 0, 10, 4); st.Children.Add(head); var g = new UniformGrid { Columns = 6 }; st.Children.Add(g);
                foreach (var a in l) { var h = new Hit(a.Name, a.Kind, () => Apps.Open(a.Target), a); hits.Add(h); var n = Kit.Text(a.Name, 12.5, T.Ink).M(0, 8); n.TextAlignment = TextAlignment.Center; n.MaxWidth = 92; g.Children.Add(Row(h, Kit.Stack(Face(h, new Tile(50, a)), n), 17, new Thickness(2, 12, 2, 10))); }
            }
            var open = new Btn(T, Kit.Text("在文件夹中打开", 13, T.Ink), () => { Dismiss(); Apps.Open(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); }) { Height = 26, Padding = new Thickness(10, 0, 10, 0), Radius = 9, Focusable = false }.Name("在文件夹中打开");
            if (!Desk) Section("固定的应用", pins); Section($"桌面，共 {rest.Count} 项", rest, into == null ? open : null); if (into != null) Section("全部应用", Apps.All.Except(rest).OrderBy(a => a.Name, StringComparer.CurrentCulture).ToList()); list.Content = st;
        }
        else
        {
            hits = Look(q); var st = new StackPanel(); foreach (var h in hits) { FrameworkElement face = h.App != null ? new Tile(36, h.App) : Tile.Glyph(T, h.Glyph, 36); var txt = Kit.Stack(Kit.Text(h.Text, 15, T.Ink)); if (h.Hint != null) txt.Children.Add(Kit.Text(h.Hint, 12, T.Ink2)); txt.VerticalAlignment = VerticalAlignment.Center; var b = Row(h, Kit.Row("a*a", Face(h, face), txt.M(13, 0, 13), Kit.Text(h.Kind, 12, T.Ink2)), 15, new Thickness(11, 7, 13, 7)); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; st.Children.Add(b); }
            if (hits.Count == 0) { var e = Kit.Text(Everything.Available ? "没有找到。可以换个关键词，或输入拼音首字母，例如 wx。" : "没有找到。打开 Everything 后，这里也能搜索文件。", 14, T.Ink2).M(12, 16, 12, 18); st.Children.Add(e); } list.Content = st;
        }
        sel = Math.Clamp(sel, 0, Math.Max(hits.Count - 1, 0)); Mark(); Ticks(); var z = p.Natural(Wd - 36); p.Target(40, 22, Wd, z.Height); Scene.Retint(); Scene.Wake();
    }
    /// <summary>While choosing for a large folder, a tick shows what is already in it.</summary>
    FrameworkElement Face(Hit h, FrameworkElement tile)
    {
        tile.HorizontalAlignment = HorizontalAlignment.Center; if (into == null) return tile; var m = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = T.Accent, Child = Kit.Icon("check", 14, T.OnAccent, 2.6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -5, -4), Visibility = Visibility.Collapsed }; marks.Add((h, m)); return new Grid { HorizontalAlignment = HorizontalAlignment.Center, Children = { tile, m } };
    }
    void Ticks() { if (into == null) return; foreach (var (h, m) in marks) m.Visibility = h.Target is { } t && Zones.Has(into, t) ? Visibility.Visible : Visibility.Collapsed; }
    Btn Row(Hit h, FrameworkElement c, double r, Thickness pad)
    {
        var b = new Btn(T, c, () => Go(h)) { Radius = r, Padding = pad, Focusable = false }.Name(h.Text); b.ToolTip = h.Text.Length > 12 ? h.Text : null; if (into == null && h.App is { } a) b.MouseRightButtonUp += (_, _) => { Dock.Pin(a); App.Toast($"已把 {a.Name} 固定到 Dock"); }; rows.Add(b); return b;
    }
    void Mark(bool show = false) { for (int i = 0; i < rows.Count; i++) rows[i].Selected = i == sel; if (show && sel < rows.Count) rows[sel].BringIntoView(); }
    void Go(Hit h)
    {
        if (into is not { } z) { Dismiss(); h.Go(); return; } if (h.Target is not { } t || !Store.S.Zones.Contains(z)) return;
        if (z.Items.RemoveAll(i => Zones.Same(i.Target, t)) == 0) Zones.Put(z, h.Pin!); Store.Touch(); Ticks();
    }
    internal void DevPick(string name) => Go(hits.First(h => h.Text == name));
    void Keys(object o, KeyEventArgs e)
    {
        int mv = e.Key switch { Key.Down => grid ? 6 : 1, Key.Up => grid ? -6 : -1, Key.Right when grid => 1, Key.Left when grid => -1, Key.Tab => (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1, _ => 0 };
        if (mv != 0) { sel = Math.Clamp(sel + mv, 0, Math.Max(hits.Count - 1, 0)); Mark(true); e.Handled = true; } else if (e.Key == Key.Enter && hits.Count > 0) { e.Handled = true; Go(hits[sel]); } else if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); }
    }
    protected override void OnClosed(EventArgs e) { Apps.Loaded -= Fill; base.OnClosed(e); }
}

/// <summary>Plain arithmetic: + - * / ^ % and brackets.</summary>
public static class Calc
{
    public static bool Try(string s, out double v)
    {
        v = 0; s = s.Replace(" ", "").Replace('×', '*').Replace('÷', '/').Replace('（', '(').Replace('）', ')').TrimEnd('='); if (s.Length < 3 || !s.Skip(1).Any("+-*/^%".Contains) || !s.Any(char.IsDigit) || s.Any(c => !char.IsDigit(c) && !"+-*/^%().".Contains(c))) return false; int i = 0; try { v = Sum(s, ref i); return i == s.Length && double.IsFinite(v); } catch (FormatException) { return false; }
    }
    static double Sum(string s, ref int i) { double a = Mul(s, ref i); while (i < s.Length && s[i] is '+' or '-') { char c = s[i++]; double b = Mul(s, ref i); a = c == '+' ? a + b : a - b; } return a; }
    static double Mul(string s, ref int i) { double a = Pow(s, ref i); while (i < s.Length && s[i] is '*' or '/') { char c = s[i++]; double b = Pow(s, ref i); a = c == '*' ? a * b : a / b; } return a; }
    static double Pow(string s, ref int i) { double a = One(s, ref i); if (i < s.Length && s[i] == '^') { i++; a = Math.Pow(a, Pow(s, ref i)); } return a; }
    static double One(string s, ref int i)
    {
        if (i >= s.Length) throw new FormatException(); if (s[i] == '-') { i++; return -Pow(s, ref i); } if (s[i] == '+') { i++; return One(s, ref i); } double v; if (s[i] == '(') { i++; v = Sum(s, ref i); if (i >= s.Length || s[i++] != ')') throw new FormatException(); } else { int b = i; while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++; if (!double.TryParse(s[b..i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) throw new FormatException(); }
        while (i < s.Length && s[i] == '%') { i++; v /= 100; } return v;
    }
}
