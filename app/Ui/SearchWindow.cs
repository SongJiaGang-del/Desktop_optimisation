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
    sealed record Hit(string Text, string Kind, Action Go, AppEntry? App = null, string Glyph = "doc", string? Hint = null, string? Path = null) { public Pin? Pin => Path != null ? Apps.FromPath(Path) : App?.ToPin(); public string? Target => App?.Target ?? Path; }
    // Choosing for a large folder: which one, what is shown, and the folders opened on the way (with the list position to return to).
    Zone? into; string show = "all"; readonly List<(string path, string name, double at)> trail = []; List<AppEntry>? inside; int reading; readonly TextBlock ask, end; readonly ContentControl bar = new() { Focusable = false }; readonly List<(Hit h, Border mark)> marks = [];
    // A single click waits a moment, because a second one means "open this folder" instead.
    readonly DispatcherTimer tap = new(); Hit? tapped; long tapAt; Action? undo; const int Most = 300;
    const double Wd = 640; readonly Panel p; readonly TextBox box; readonly ContentControl list = new() { Focusable = false }; readonly ScrollViewer scroll; List<Hit> hits = []; List<Hit> files = []; readonly List<Btn> rows = []; int sel; bool grid; readonly DispatcherTimer wait = new() { Interval = TimeSpan.FromMilliseconds(70) }; int turn, retry;

    public SearchWindow(Monitor m, Theme t) : base(m, t, Region(m, (m.Width - Wd) / 2 - 40, m.Height * .15 - Head + 22, Wd + 80, 598 + Head), true, true)
    {
        Scene.Deep = true; var f = Input.Make(t, "搜索应用和文件，或输入算式、模式名", 21, out box); var esc = new Border { CornerRadius = new CornerRadius(7), Background = t.Fill, Padding = new Thickness(8, 3, 8, 3), Child = end = Kit.Text("Esc", 12, t.Ink2), VerticalAlignment = VerticalAlignment.Center }; esc.MouseLeftButtonUp += (_, _) => Dismiss(); ask = (TextBlock)f.Children[0];
        scroll = new ScrollViewer { Content = list, MaxHeight = 474, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }; Kit.Glide(scroll);
        p = Scene.Add(30, Kit.Stack(Kit.Row("a*a", Kit.Icon("search", 25, t.Ink), f.M(13, 0, 13), esc).M(8, 2, 8, 14), bar, scroll).M(18, 18, 18, 18), .30); ((FrameworkElement)p.Body!).Width = Wd - 36; p.Origin = new Point(Wd / 2 + 40, Head - 14);
        box.TextChanged += (_, _) => { if (quiet) return; files = []; sel = 0; Fill(); To(0); wait.Stop(); wait.Start(); }; wait.Tick += (_, _) => { wait.Stop(); FindFiles(); }; PreviewKeyDown += Keys; Deactivated += (_, _) => { if (!Dev.On) Dismiss(); }; Apps.Loaded += Again;
        tap.Tick += (_, _) => { tap.Stop(); Go(tapped!); }; later.Tick += (_, _) => { later.Stop(); building = false; Build(6); }; MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) Back(); };
    }
    public bool Desk { get; private set; } public Zone? Into => into;
    /// <param name="zone">Choose for this large folder instead of opening things.</param>
    public void Open(bool desk, Zone? zone = null) { Desk = desk; into = zone; trail.Clear(); inside = null; reading++; tapped = null; scroll.MaxHeight = zone == null ? 474 : 430; ask.Text = zone == null ? "搜索应用和文件，或输入算式、模式名" : $"搜索，点一下放进「{zone.Name}」，再点取出"; end.Text = zone == null ? "Esc" : "完成"; quiet = true; box.Text = ""; quiet = false; files = []; sel = 0; Fill(); To(0); Rise(); box.Focus(); }
    bool quiet; void Again() { if (Up) Refill(); }
    /// <summary>The same list with news in it. Whoever is scrolling through it stays where they are.</summary>
    void Refill() { double at = Kit.Heading(scroll); Fill(); To(at); }
    /// <summary>Takes the old entries apart now, not when the window is wanted again.</summary>
    void Empty() => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => { if (Up) return; todo.Clear(); list.Content = null; scroll.UpdateLayout(); });
    /// <summary>A first opening without anybody seeing it: loads fonts and icons.</summary>
    public void Prepare() { if (IsVisible) return; Fill(); Warm(p, Empty); }
    internal void Type(string q) => box.Text = q;
    /// <summary>Never stay on top of an app that has taken over.</summary>
    public void Check() { if (Up && !IsActive && !Dev.On) Dismiss(); }
    public void Dismiss() { if (!Up) return; wait.Stop(); if (tap.IsEnabled) { tap.Stop(); Go(tapped!); } Sink(p, new Point(Wd / 2 + 40, Head), () => { Hide(); Scene.Paused = true; Empty(); }); }

    void FindFiles()
    {
        var q = box.Text.Trim(); if (q.Length < 2 || trail.Count > 0) return; int my = ++turn; if (!Everything.Available) { if (Everything.Wake() && retry++ < 12) { wait.Interval = TimeSpan.FromMilliseconds(350); wait.Start(); } return; } retry = 0; wait.Interval = TimeSpan.FromMilliseconds(70);
        // Without "path:" or a backslash Everything compares only the name of the file, not the folders it is in.
        Everything.Query(App.Hub, q + " !path:$Recycle.Bin !\\Windows\\ !\\node_modules\\", 40, r => { if (my != turn || !Up) return; files = r.Where(x => !Apps.Desk.Any(d => d.Target.Equals(x.path, StringComparison.OrdinalIgnoreCase))).OrderBy(x => Rank(x.path, q)).Take(5).Select(x => new Hit(Path.GetFileName(x.path.TrimEnd('\\')) is { Length: > 0 } n ? n : x.path, x.folder ? "文件夹" : "文件", () => Apps.Open(x.path), null, x.folder ? "files" : "doc", Path.GetDirectoryName(x.path), x.path)).ToList(); Refill(); });
    }
    static int Rank(string p, string q) { var n = Path.GetFileNameWithoutExtension(p); return (n.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0 : n.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 40 : 90) + Math.Min(p.Count(c => c == '\\') * 3, 40) + (p.Contains("AppData", StringComparison.OrdinalIgnoreCase) ? 60 : 0); }
    static int Score(AppEntry a, string s) => a.Name.StartsWith(s, StringComparison.OrdinalIgnoreCase) ? 4 : a.Initials.StartsWith(s) ? 3 : a.Name.Contains(s, StringComparison.OrdinalIgnoreCase) ? 2 : a.Exe != null && Path.GetFileNameWithoutExtension(a.Exe).StartsWith(s, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    List<Hit> Look(string q)
    {
        var o = new List<Hit>(); var s = q.ToLowerInvariant(); if (into != null)
        {
            // Only what the filter lets through. Inside a folder, only what is in it.
            if (trail.Count == 0 && show != "in") { Known(); return o; } var l = trail.Count > 0 ? (inside ?? []).Where(a => Want(a.Target)) : Store.S.Zones.SelectMany(z => z.Items).Select(Entry).DistinctBy(a => a.Target);
            return l.Select(a => (k: Score(a, s), a)).Where(x => x.k > 0).OrderByDescending(x => x.k).ThenBy(x => x.a.Name.Length).Take(60).Select(x => Of(x.a)).ToList();
        }
        if (Calc.Try(q, out var v)) { var r = v.ToString("0.##########"); o.Add(new Hit($"{q} = {r}", "复制结果", () => { try { Clipboard.SetText(r); App.Toast("结果已复制"); } catch { } }, null, "calc")); }
        if (int.TryParse(s.Replace("信息度", "").Trim().TrimEnd('%'), out var d) && d is >= 0 and <= 100) o.Add(new Hit($"把信息度调到 {d}", "操作", () => App.SetDetail(d), null, "gear")); foreach (var m in Modes.Choices) if (m.name.Contains(s) || "模式".Contains(s) || Pinyin.Initials(m.name + "模式").StartsWith(s) && s.Length > 1) o.Add(new Hit($"切换到{m.name}模式", "操作", () => App.SetMode(m.id), null, m.icon));
        if ("设置".Contains(s) || s == "sz") o.Add(new Hit("打开设置", "操作", () => App.ShowSettings(), null, "gear")); Known(); return o.Take(9).ToList();
        void Known() { o.AddRange(Apps.All.Concat(Apps.Desk.Where(a => a.Kind is not ("应用" or "桌面"))).Select(a => (k: Score(a, s) * 2 - (a.Kind == "应用" ? 0 : 1), a)).Where(x => x.k > 0 && Want(x.a.Target)).OrderByDescending(x => x.k).ThenBy(x => x.a.Name.Length).Take(into == null ? 6 : 24).Select(x => Of(x.a))); o.AddRange(files.Where(f => Want(f.Target))); }
    }
    /// <summary>Things found inside a folder are looked at once more when they are chosen, to learn which program a shortcut starts.</summary>
    Hit Of(AppEntry a) => new(a.Name, a.Kind, () => Apps.Open(a.Target), a, Path: trail.Count > 0 && trail[^1].path != "" ? a.Target : null);
    static AppEntry Entry(Pin p) { var a = Apps.FromPin(p); if (a.Initials == "") a.Initials = Pinyin.Initials(a.Name); return a; }
    /// <summary>Whether the filter shows this. "Added" counts every large folder, not only the one being filled.</summary>
    bool Want(string? t) => into == null || show == "all" || t != null && Store.S.Zones.Any(z => Zones.Has(z, t)) == (show == "in");
    /// <summary>The other large folders that have it already.</summary>
    string? Where(string? t) => into == null || t == null ? null : Store.S.Zones.Where(z => z != into && Zones.Has(z, t)).Select(z => z.Name).ToList() switch { [] => null, [var one] => $"在「{one}」", var l => $"在 {l.Count} 个大文件夹" };

    // ---- Looking into folders ----
    /// <summary>The folder behind an entry, "" for This PC, or null if it is something else.</summary>
    static string? Folder(Hit h)
    {
        var t = h.Target; if (t == null) return null; if (t == Apps.ThisPc) return ""; if (t == Apps.Home) return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); if (t.StartsWith("shell:")) return null;
        if (t.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) { if (h.App?.Exe != null) return null; t = Apps.ReadLink(t).exe; } return t != null && Directory.Exists(t) ? t : null;
    }
    /// <summary>One click chooses, a double click opens a folder. If the second click comes late, the choice made in between is taken back.</summary>
    void Tap(Hit h)
    {
        if (into == null) { Go(h); return; } long now = Environment.TickCount64; if (tapped?.Target == h.Target && now - tapAt <= Native.GetDoubleClickTime())
        {
            if (Folder(h) is not { } dir) return; if (tap.IsEnabled) tap.Stop(); else { undo?.Invoke(); Store.Touch(); } tapped = null; Enter(dir, h.Text); return;
        }
        if (tap.IsEnabled) { tap.Stop(); Go(tapped!); } tapped = h; tapAt = now; undo = null; if (Folder(h) == null) Go(h); else { tap.Interval = TimeSpan.FromMilliseconds(Math.Min(Native.GetDoubleClickTime(), 280)); tap.Start(); }
    }
    void Enter(string dir, string name) { trail.Add((dir, name, scroll.VerticalOffset)); Read(); }
    void Back() { if (into == null || trail.Count == 0) return; double at = trail[^1].at; trail.RemoveAt(trail.Count - 1); Read(at); }
    void Read(double at = 0)
    {
        inside = null; files = []; sel = 0; int my = ++reading; quiet = true; box.Text = ""; quiet = false; box.Focus(); if (trail.Count == 0) { Fill(); To(at); return; } var dir = trail[^1].path; Fill(); To(0);
        Task.Run(() => { try { return Apps.Inside(dir); } catch (Exception e) { Log.Write("look into: " + e.Message); return null; } }).ContinueWith(t => Dispatcher.BeginInvoke(() => { if (my != reading) return; if (t.Result == null) { App.Toast("打不开这个文件夹，可能没有权限或已被移动"); Back(); return; } inside = t.Result; Fill(); To(at); }));
    }
    void To(double at) { while (todo.Count > 0 && at > 0 && Tall() < at + scroll.MaxHeight) Build(30); Kit.Jump(scroll, at); } double Tall() { scroll.UpdateLayout(); return scroll.ExtentHeight; }
    // A long grid is built in steps: first what can be seen, the rest whenever there is time. Three hundred entries at once would stop everything for a second.
    readonly Queue<Action> todo = new(); bool building;
    void Build(int n) { while (todo.Count > 0 && n-- > 0) todo.Dequeue()(); if (todo.Count > 0 && !building) { building = true; Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { building = false; if (!Scene.Awake) Build(6); else if (todo.Count > 0) { building = true; later.Start(); } }); } }
    readonly DispatcherTimer later = new() { Interval = TimeSpan.FromMilliseconds(40) };
    void Until(int row) { while (rows.Count <= row && todo.Count > 0) todo.Dequeue()(); }
    /// <summary>Above the list: the way back and the current folder on the left, the filter on the right.</summary>
    FrameworkElement? Bar()
    {
        if (into == null) return null; var seg = new Segment(T, [("all", "全部", null), ("out", "未添加", null), ("in", "已添加", null)], show, v => { show = v; sel = 0; Fill(); To(0); }, 27) { Width = 246 }; foreach (Btn b in ((UniformGrid)seg.Child).Children) b.Focusable = false;
        var names = trail.Select(t => t.name).ToList(); var text = Kit.Text(names.Count == 0 ? "双击文件夹，可以打开它挑选里面的东西" : (names.Count > 3 ? "… › " : "") + string.Join(" › ", names.TakeLast(3)), 13, names.Count == 0 ? T.Ink2 : T.Ink); text.ToolTip = names.Count == 0 || trail[^1].path == "" ? null : trail[^1].path;
        FrameworkElement left = names.Count == 0 ? new Border() : new Btn(T, Kit.Icon("back", 18, T.Ink), Back) { Width = 30, Height = 30, Radius = 15, Rest = T.Fill, Focusable = false }.Name("返回上一层", true).M(0, 0, 10); return Kit.Row("a*a", left, text, seg.M(12)).M(10, 0, 2, 10);
    }
    void Fill()
    {
        var q = box.Text.Trim(); todo.Clear(); rows.Clear(); marks.Clear(); grid = q == ""; bar.Content = Bar();
        if (grid)
        {
            var st = new StackPanel(); hits = []; var pins = (Store.S.Pins ?? []).Select(Apps.FromPin).ToList(); var rest = Apps.Desk.Where(a => Desk || !pins.Any(p => a.Kind == "应用" && Apps.Same(p, a))).ToList();
            void Section(string title, List<AppEntry> l, FrameworkElement? side = null)
            {
                if (l.Count == 0) return; var head = Kit.Row("*a", Kit.Text(title, 13, T.Ink2), side ?? new Border()).M(10, hits.Count > 0 ? 14 : 0, 10, 4); st.Children.Add(head); var g = new UniformGrid { Columns = 6 }; st.Children.Add(g);
                foreach (var a in l) { var h = Of(a); hits.Add(h); todo.Enqueue(() => Cell(a, h)); }
                void Cell(AppEntry a, Hit h)
                {
                    var n = new Caption(a.Name, 12.5, T.Ink, 92).M(0, 8); var face = Kit.Stack(Face(h, new Tile(50, a)), n); if (!(show == "in" && trail.Count == 0) && Where(a.Target) is { } other) { face.Children.Add(new Caption(other, 11, T.Ink2, 92).M(0, 1)); }
                    var b = Row(h, face, 17, new Thickness(2, 12, 2, 10)); b.VerticalContentAlignment = VerticalAlignment.Top; g.Children.Add(b); if (h.Target is { } t && into != null && marks.Count > 0 && marks[^1].h == h) marks[^1].mark.Visibility = Zones.Has(into, t) ? Visibility.Visible : Visibility.Collapsed; b.Selected = rows.Count - 1 == sel;
                }
            }
            void Say(string s) { if (hits.Count == 0) st.Children.Add(Kit.Text(s, 14, T.Ink2).M(12, 14, 12, 18)); }
            if (into != null)
            {
                if (trail.Count > 0)
                {
                    var l = (inside ?? []).Where(a => Want(a.Target)).ToList(); Section($"{trail[^1].name}，共 {l.Count} 项" + (l.Count > Most ? $"，先显示前 {Most} 项，其余的可以搜索" : ""), l.Take(Most).ToList()); Say(inside == null ? "正在读取…" : inside.Count == 0 ? "这个文件夹是空的" : show == "in" ? "这里的东西都还没有添加" : "这里的东西都已经添加了");
                }
                else if (show == "in") { foreach (var f in Store.S.Zones.OrderBy(f => f != into)) Section($"「{f.Name}」，共 {f.Items.Count} 项", f.Items.Select(Entry).ToList()); Say("大文件夹里还没有东西"); }
                else { var l = Apps.Desk.Where(a => Want(a.Target)).ToList(); Section($"桌面，共 {l.Count} 项", l); Section("全部应用", Apps.All.Except(Apps.Desk).Where(a => Want(a.Target)).OrderBy(a => a.Name, StringComparer.CurrentCulture).ToList()); Say("都已经添加了"); }
            }
            else
            {
                var open = new Btn(T, Kit.Text("在文件夹中打开", 13, T.Ink), () => { Dismiss(); Apps.Open(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); }) { Height = 26, Padding = new Thickness(10, 0, 10, 0), Radius = 9, Focusable = false }.Name("在文件夹中打开");
                if (!Desk) Section("固定的应用", pins); Section($"桌面，共 {rest.Count} 项", rest, open);
            }
            list.Content = st; Until(29); Build(0);
        }
        else
        {
            hits = Look(q); var st = new StackPanel(); foreach (var h in hits) { FrameworkElement face = h.App != null ? new Tile(36, h.App) : Tile.Glyph(T, h.Glyph, 36); var txt = Kit.Stack(Kit.Text(h.Text, 15, T.Ink)); if (h.Hint != null) txt.Children.Add(Kit.Text(h.Hint, 12, T.Ink2)); txt.VerticalAlignment = VerticalAlignment.Center; var b = Row(h, Kit.Row("a*a", Face(h, face), txt.M(13, 0, 13), Kit.Text(Where(h.Target) ?? h.Kind, 12, T.Ink2)), 15, new Thickness(11, 7, 13, 7)); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; st.Children.Add(b); }
            if (hits.Count == 0) { var e = Kit.Text(into != null && show != "all" ? "没有找到。可以换个关键词，或把上面的筛选改成「全部」。" : trail.Count > 0 ? "这个文件夹里没有找到。返回最外层可以搜索整台电脑。" : Everything.Available ? "没有找到。可以换个关键词，或输入拼音首字母，例如 wx。" : "没有找到。打开 Everything 后，这里也能搜索文件。", 14, T.Ink2).M(12, 16, 12, 18); st.Children.Add(e); } list.Content = st;
        }
        sel = Math.Clamp(sel, 0, Math.Max(hits.Count - 1, 0)); Mark(); Ticks(); var z = p.Natural(Wd - 36); p.Target(40, Head, Wd, z.Height); Scene.Retint(); Scene.Wake();
    }
    /// <summary>While choosing for a large folder, a tick shows what is already in it.</summary>
    FrameworkElement Face(Hit h, FrameworkElement tile)
    {
        tile.HorizontalAlignment = HorizontalAlignment.Center; if (into == null) return tile; var m = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = T.Accent, Child = Kit.Icon("check", 14, T.OnAccent, 2.6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -5, -4), Visibility = Visibility.Collapsed }; marks.Add((h, m)); return new Grid { HorizontalAlignment = HorizontalAlignment.Center, Children = { tile, m } };
    }
    void Ticks() { if (into == null) return; foreach (var (h, m) in marks) m.Visibility = h.Target is { } t && Zones.Has(into, t) ? Visibility.Visible : Visibility.Collapsed; }
    Btn Row(Hit h, FrameworkElement c, double r, Thickness pad)
    {
        var b = new Btn(T, c, () => Tap(h)) { Radius = r, Padding = pad, Focusable = false }.Name(h.Text); b.ToolTip = into != null && h.Kind == "文件夹" ? h.Text + "\n单击整个加入，双击打开" : h.Text.Length > 12 ? h.Text : null; if (into == null && h.App is { } a) b.MouseRightButtonUp += (_, _) => { Dock.Pin(a); App.Toast($"已把 {a.Name} 固定到 Dock"); }; rows.Add(b); return b;
    }
    void Mark(bool show = false) { Until(sel); for (int i = 0; i < rows.Count; i++) rows[i].Selected = i == sel; if (show && sel < rows.Count) Kit.Show(scroll, rows[sel]); }
    void Go(Hit h)
    {
        if (into is not { } z) { Dismiss(); h.Go(); return; } if (h.Target is not { } t || !Store.S.Zones.Contains(z)) return;
        if (z.Items.FirstOrDefault(i => Zones.Same(i.Target, t)) is { } had) { z.Items.Remove(had); undo = () => z.Items.Add(had); } else { var i = Zones.Put(z, h.Pin!); undo = () => z.Items.Remove(i); } Store.Touch(); Ticks();
    }
    /// <summary>For tests: "once NAME", "twice NAME", "late NAME" (second click after the first was acted on), "filter all|out|in", "back"; answers with what is shown.</summary>
    internal string DevPick(string c)
    {
        var a = c.Split(' ', 2); Hit H() => hits.First(h => h.Text == a[1]); switch (a[0]) { case "once": Tap(H()); break; case "twice": { var h = H(); Tap(h); Tap(h); break; } case "late": { var h = H(); Tap(h); tap.Stop(); Go(h); tapAt = Environment.TickCount64; Tap(h); break; } case "filter": show = a[1]; Fill(); break; case "back": Back(); break; }
        return $"{string.Join(" › ", trail.Select(t => t.name))} [{show}] {hits.Count}: " + string.Join(", ", hits.Take(12).Select(h => h.Text + (Where(h.Target) is { } w ? $" ({w})" : "")));
    }
    void Keys(object o, KeyEventArgs e)
    {
        int mv = e.Key switch { Key.Down => grid ? 6 : 1, Key.Up => grid ? -6 : -1, Key.Right when grid => 1, Key.Left when grid => -1, Key.Tab => (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1, _ => 0 };
        if (e.Key == Key.Back && box.Text == "" && trail.Count > 0) { e.Handled = true; Back(); return; }
        if (mv != 0) { sel = Math.Clamp(sel + mv, 0, Math.Max(hits.Count - 1, 0)); Mark(true); e.Handled = true; } else if (e.Key == Key.Enter && hits.Count > 0) { e.Handled = true; Go(hits[sel]); } else if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); }
    }
    protected override void OnClosed(EventArgs e) { Apps.Loaded -= Again; base.OnClosed(e); }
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
