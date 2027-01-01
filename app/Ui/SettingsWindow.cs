using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Droplet;

/// <summary>Everything adjustable. Changes apply at once, there is no save button.</summary>
public sealed class SettingsWindow : SceneWindow
{
    const double Wd = 660, MaxH = 640; readonly Panel p; readonly ContentControl body = new() { Focusable = false }; readonly Segment tabs; string tab = "widgets"; TextBox? cityBox; StackPanel? cityHits; static Settings S => Store.S;

    public SettingsWindow(Monitor m, Theme t) : base(m, t, Region(m, (m.Width - Wd) / 2 - 40, Math.Max((m.Height - MaxH) / 2 - 30, 60) - Head + 22, Wd + 80, MaxH + 38 + Head), true, true)
    {
        Topmost = false; Movable = true; Scene.Deep = true; LocationChanged += (_, _) => { if (Native.GetWindowRect(H, out var r)) Scene.MovedTo(r.L, r.T); }; tabs = new Segment(t, [("widgets", "组件", null), ("zones", "大文件夹", null), ("sources", "待办来源", null), ("look", "外观", null), ("dock", "Dock", null), ("perf", "性能", null), ("system", "系统", null)], tab, v => { tab = v; Fill(); }); var close = new Btn(t, Kit.Icon("close", 18, t.Ink), Dismiss) { Width = 34, Height = 34, Radius = 17 }.Name("关闭").M(10);
        var scroll = new ScrollViewer { Content = body, MaxHeight = MaxH - 100, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }.M(6, 14, 6, 2); Kit.Glide(scroll); var inner = Kit.Stack(Kit.Row("*a", tabs, close), scroll).M(18, 18, 18, 18); inner.Width = Wd - 36; p = Scene.Add(30, inner, .34); p.Origin = new Point(Wd / 2 + 40, Head - 14);
        p.Host!.MouseLeftButtonDown += (_, e) => { if (e.GetPosition(p.Host).Y < 66 && e.OriginalSource is not TextBlock) try { DragMove(); } catch (InvalidOperationException) { } }; PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Dismiss(); }; Store.Changed += Sync; SystemStats.Tick += Power;
    }
    bool ac = true; void Power() { if (Up && ac != SystemStats.OnAc && tab == "perf") Fill(); }
    string mode = "", style = ""; static string Chosen => $"{S.TimeStyle} {S.Percent}"; void Sync() { if (Up && (mode != Modes.Current || tab == "look" && style != Chosen || tab == "zones" || tab == "widgets" && !typing && !sliding)) Fill(); } bool typing => cityBox?.IsKeyboardFocused == true; bool sliding;
    public void Prepare() { if (IsVisible) return; Fill(); Warm(p, () => { }); }
    public void Open(string? t = null) { if (t != null) { tab = t; tabs.Set(t); } Fill(); Rise(); }
    public void Dismiss() => Sink(p, new Point(Wd / 2 + 40, Head), () => { Hide(); Scene.Paused = true; });
    void Fill() { mode = Modes.Current; style = Chosen; ac = SystemStats.OnAc; body.Content = tab switch { "zones" => Folders(), "sources" => Sources(), "look" => Looks(), "dock" => DockPage(), "perf" => Perf(), "system" => Sys(), _ => Items() }; Fit(); }
    void Fit() { var z = p.Natural(); p.Target(40, Head, Wd, z.Height); Scene.Retint(); Scene.Wake(); }

    // ---- Rows ----
    TextBlock Note(string s) { var t = Kit.Text(s, 13, T.Ink2).M(0, 0, 0, 8); t.TextWrapping = TextWrapping.Wrap; t.LineHeight = 20; return t; }
    FrameworkElement Set(FrameworkElement? icon, string name, string? hint, params FrameworkElement[] ctl)
    {
        var n = Kit.Stack(Kit.Text(name, 15, T.Ink, Kit.Mid)); if (hint != null) { var h = Kit.Text(hint, 12, T.Ink2).M(0, 1); h.TextWrapping = TextWrapping.Wrap; n.Children.Add(h); } n.VerticalAlignment = VerticalAlignment.Center; n.Margin = new Thickness(icon == null ? 0 : 14, 0, 12, 0); foreach (var c in ctl) c.VerticalAlignment = VerticalAlignment.Center;
        var r = Kit.Row("a*a", icon ?? new Border(), n, Kit.Line(ctl)); r.MinHeight = 46; r.Margin = new Thickness(0, 5, 0, 5); return Kit.Stack(Kit.Rule(T), r);
    }
    GlassSlider Bar(int v, double w, string name, Action<int> f, int min = 0, int max = 100) { var s = new GlassSlider(T, true) { Width = w, Maximum = max, Minimum = min, Value = v }.Name(name); s.Moved += x => { sliding = true; f((int)x); sliding = false; }; return s; }
    static StackPanel Page(params FrameworkElement[] k) => Kit.Stack(k);

    StackPanel Items()
    {
        var s = Page(Note($"开关只影响当前的「{Modes.Now.name}」模式。锁定后，这个组件不再跟随信息度滑杆。"));
        s.Children.Add(Set(Kit.Icon("slim", 21, T.Ink), "精简时保留 Dock", "「精简」模式只留一条短顶栏。打开后 Dock 浮在桌面上，有窗口时自动躲开。高度在顶部中间的面板里调", new Switch(T, S.SlimDock, "精简时保留 Dock", App.SetSlimDock)));
        if (S.Slim) s.Children.Add(Set(Kit.Icon("clock", 21, T.Ink), "时间和日期", "其他模式里一直显示", new Switch(T, S.Clock, "时间和日期", v => { S.Now.On["clock"] = v; Store.Touch(); })));
        foreach (var (id, name, icon) in Widget.Kinds)
        {
            bool l = S.Lock.ContainsKey(id); var bar = Bar(S.Level(id), 140, name + "的详细程度", v => { S.Lock[id] = v; Store.Touch(); }).M(14, 0, 16); bar.IsEnabled = l;
            var lk = new Btn(T, Kit.Line(Kit.Icon(l ? "lock" : "unlock", 16, l ? T.OnAccent : T.Ink).M(0, 0, 6), Kit.Text(l ? "已锁定" : "跟随滑杆", 13, l ? T.OnAccent : T.Ink)), () => { if (l) S.Lock.Remove(id); else S.Lock[id] = S.Now.Detail; Store.Touch(); }) { Width = 104, Height = 31, Radius = 11, Rest = T.Fill, Selected = l, SelectedFill = T.Accent }.Name(name + (l ? "：取消锁定" : "：锁定详细程度"));
            s.Children.Add(Set(Kit.Icon(icon, 21, T.Ink), name, null, lk, bar, new Switch(T, S.Now.On.GetValueOrDefault(id), name, v => { S.Now.On[id] = v; Store.Touch(); })));
        }
        s.Children.Add(Ways());
        var f = Input.Make(T, "输入城市名，按 Enter 查找", 14, out var box); cityBox = box; cityHits = new StackPanel(); box.KeyDown += (_, e) => { if (e.Key == Key.Enter) FindCity(box.Text.Trim()); }; var wrap = new Border { Width = 260, Height = 36, CornerRadius = new CornerRadius(12), Background = T.Fill, Padding = new Thickness(11, 0, 11, 0), Child = f };
        s.Children.Add(Set(null, "天气城市", S.City == null ? "还没有选择。天气数据来自 Open-Meteo，只会发送你选择的城市" : $"当前：{S.City.Name}。天气数据来自 Open-Meteo", wrap)); s.Children.Add(cityHits); return s;
    }
    /// <summary>What becomes of the large folders in this mode.</summary>
    FrameworkElement Ways() => Set(Kit.Icon("grid", 21, T.Ink), "大文件夹", Zones.Ways.First(w => w.id == S.Now.Folders).hint, new Segment(T, Zones.Ways.Select(w => (w.id, w.name, (string?)null)), S.Now.Folders, App.SetFolders, 29) { Width = 336 });
    async void FindCity(string q)
    {
        if (q == "" || cityHits is not { } h) return; h.Children.Clear(); h.Children.Add(Kit.Text("正在查找…", 13, T.Ink2).M(0, 4)); Fit();
        try { var r = await Weather.Find(q); h.Children.Clear(); if (r.Count == 0) h.Children.Add(Kit.Text("没有找到这个城市，可以试试拼音或英文名", 13, T.Ink2).M(0, 4)); foreach (var (label, city) in r) h.Children.Add(new Btn(T, Kit.Text(label, 14, T.Ink), () => { Keyboard.ClearFocus(); Weather.SetCity(city); Fill(); }) { Height = 34, Radius = 11, Padding = new Thickness(11, 0, 11, 0), HorizontalContentAlignment = HorizontalAlignment.Left }.Name(label)); }
        catch (Exception e) { Log.Write("city: " + e.Message); h.Children.Clear(); h.Children.Add(Kit.Text("暂时连不上天气服务，请检查网络后再试", 13, T.Ink2).M(0, 4)); }
        Fit();
    }
    StackPanel Folders()
    {
        Btn Act(string text, string name, Action a, double w = 64) => new Btn(T, Kit.Text(text, 13, T.Ink), a) { Width = w, Height = 31, Radius = 11, Rest = T.Fill }.Name(name);
        var s = Page(Note($"大文件夹放在桌面上，可以装应用、文件夹和文件，位置随意拖动。里面放的只是入口，文件本身不会移动。开关和显示方式只影响当前的「{Modes.Now.name}」模式。")); if (S.Zones.Count > 0) s.Children.Add(Ways());
        foreach (var z in S.Zones) s.Children.Add(Set(Tile.Glyph(T, "grid", 34), z.Name, z.Items.Count == 0 ? "还是空的" : $"{z.Items.Count} 项", Act("添加", $"往「{z.Name}」里添加", () => App.PickFor(z)), Act("删除", $"删除「{z.Name}」", () => Zones.AskRemove(T, z)).M(8, 0, 16), new Switch(T, S.Now.On.GetValueOrDefault(z.Key, true), z.Name, v => { S.Now.On[z.Key] = v; Store.Touch(); })));
        s.Children.Add(Set(Tile.Glyph(T, "plus", 34), "新建大文件夹", "也可以在桌面空白处点右键", Act("新建", "新建大文件夹", () => { if (App.Desk?.Zones.New(rename: false) is { } z) App.Toast($"「{z.Name}」已放到桌面上，双击名称可以改名"); }))); return s;
    }
    StackPanel Sources()
    {
        var s = Page(Note("只有你打开的来源才会被读取。在桌面上勾选笔记里的待办时，会把那一行的 [ ] 改成 [x]，其他内容不动。")); var ob = Apps.All.FirstOrDefault(a => a.Name.Equals("Obsidian", StringComparison.OrdinalIgnoreCase)); FrameworkElement oi = ob != null ? new Tile(34, ob) : Tile.Glyph(T, "doc", 34);
        s.Children.Add(Todos.Vaults.Count > 0 ? Set(oi, "Obsidian", $"已识别到 {Todos.Vaults.Count} 个仓库，读取笔记里的「- [ ]」任务", new Switch(T, S.Obsidian, "Obsidian", v => { S.Obsidian = v; Store.Touch(); })) : Set(oi, "Obsidian", "没有在这台电脑上识别到 Obsidian 仓库"));
        s.Children.Add(Set(Tile.Glyph(T, "check", 34), "本地清单", "直接在桌面上添加，只保存在这台电脑", new Switch(T, S.LocalTodos, "本地清单", v => { S.LocalTodos = v; Store.Touch(); })));
        foreach (var d in S.TodoFolders.ToList()) s.Children.Add(Set(Tile.Glyph(T, "files", 34), System.IO.Path.GetFileName(d.TrimEnd('\\')), d, new Btn(T, Kit.Text("移除", 13, T.Ink), () => { S.TodoFolders.Remove(d); Store.Touch(); Fill(); }) { Width = 64, Height = 31, Radius = 11, Rest = T.Fill }.Name("移除 " + d)));
        s.Children.Add(Set(Tile.Glyph(T, "plus", 34), "其他 Markdown 文件夹", "Typora、Logseq 等软件的笔记也可以这样加入", new Btn(T, Kit.Text("选择文件夹", 13, T.Ink), () => { var d = new Microsoft.Win32.OpenFolderDialog { Title = "选择存放笔记的文件夹" }; if (d.ShowDialog(this) == true && !S.TodoFolders.Contains(d.FolderName)) { S.TodoFolders.Add(d.FolderName); Store.Touch(); } Fill(); }) { Width = 104, Height = 31, Radius = 11, Rest = T.Fill }.Name("选择文件夹"))); return s;
    }
    StackPanel Looks() => Page([
        Set(null, "质感", Droplet.Look.Now.Hint, new Segment(T, Droplet.Look.All.Select(l => (l.Id, l.Name, (string?)null)), Droplet.Look.Now.Id, v => { S.Look = v; Store.Touch(); Fill(); }, 29) { Width = 250 }),
        Set(null, "浮在应用上方时", S.Behind == "real" ? "透出下面真实的窗口，使用电池时改为显示壁纸。截图里能看到顶栏和 Dock，少数录屏和远程控制软件看不到" : "始终显示壁纸，更省电。所有录屏和远程控制软件都能看到顶栏和 Dock", new Segment(T, [("real", "真实窗口", null), ("wall", "壁纸", null)], S.Behind == "real" ? "real" : "wall", v => { S.Behind = v; Store.Touch(); Fill(); }, 29) { Width = 250 }),
        Set(null, "通透度", "越高越能看清后面的画面，文字不清楚时会自动调整", Bar(S.Clarity, 250, "通透度", v => { S.Clarity = v; Store.Touch(); })), Set(null, "边缘折射", "玻璃边缘弯曲背景的强度，轻量效果下不生效", Bar(S.Refract, 250, "边缘折射", v => { S.Refract = v; Store.Touch(); })),
        Set(null, "明暗", "自动时，桌面按壁纸判断，顶栏和 Dock 按下面的画面判断", new Segment(T, [("auto", "自动", null), ("light", "浅色", null), ("dark", "深色", null)], S.Tone, v => { S.Tone = v; Store.Touch(); }, 29) { Width = 250 }), Set(null, "顶栏时间", $"现在显示为 {TopBar.TimeSample(TopBar.TimeStyle)}，在时间上点右键也能切换", new Segment(T, TopBar.TimeStyles.Select(x => (x.id, x.name, (string?)null)), TopBar.TimeStyle, v => { S.TimeStyle = v; Store.Touch(); Fill(); }, 29) { Width = 320 }), .. SystemStats.Battery < 0 ? [] : new[] { Set(null, "电量百分比", "关掉后顶栏只留电池图标。信息度低于 30 时也只有图标", new Switch(T, S.Percent, "电量百分比", v => { S.Percent = v; Store.Touch(); })) }, Set(null, "强调色", "从当前壁纸里取色，换壁纸时跟着变", new Ellipse { Width = 28, Height = 28, Fill = T.Accent })]);
    StackPanel Perf()
    {
        var s = Page(Note($"当前{(SystemStats.OnAc ? "已接通电源" : "正在使用电池")}，{(App.Full ? "使用完整效果" : "使用轻量效果")}。全屏游戏或视频时会自动隐藏并暂停。")); foreach (var (id, n, h) in new[] { ("auto", "自动平衡", "接通电源时用完整效果，使用电池时降为普通磨砂"), ("fx", "效果优先", "始终开启折射、色散和动态高光，更耗电"), ("lite", "轻量优先", "只保留磨砂和简短动画，占用最低") }) s.Children.Add(Choice(n, h, S.Perf == id, () => { S.Perf = id; Store.Touch(); Fill(); }));
        s.Children.Add(Set(null, "玻璃后面的画面", "动态壁纸和窗口在玻璃里每秒更新多少次。越高越连贯，也越耗电，画面不动时不占用", new Segment(T, [("15", "15 次", null), ("30", "30 次", null), ("60", "60 次", null)], $"{(S.Rate <= 20 ? 15 : S.Rate <= 45 ? 30 : 60)}", v => { S.Rate = int.Parse(v); Store.Touch(); }, 29) { Width = 250 })); return s;
    }
    FrameworkElement Choice(string n, string h, bool on, Action a) { var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderBrush = on ? T.Accent : T.Ink2, BorderThickness = new Thickness(on ? 7 : 1.6) }; return new Btn(T, Set(dot, n, h), a) { HorizontalContentAlignment = HorizontalAlignment.Stretch, Radius = 12 }.Name(n + (on ? "，已选择" : "")); }
    /// <summary>A slider that says in plain words what its current position means.</summary>
    FrameworkElement Tuned(string name, string hint, int value, bool on, Action<int> set, Func<string> says)
    {
        var word = Kit.Text(says(), 13, T.Ink2); word.Width = 78; word.TextAlignment = TextAlignment.Right; word.Visibility = on ? Visibility.Visible : Visibility.Hidden; var bar = Bar(value, 220, name, v => { set(v); word.Text = says(); Store.Touch(false); App.DockResized(); }).M(12); bar.IsEnabled = on; return Set(null, name, hint, word, bar);
    }
    StackPanel DockPage()
    {
        bool stay = S.DockHide == "always"; var gap = Bar(S.DockGap, 220, "离屏幕边缘的距离", v => { S.DockGap = v; Store.Touch(false); App.DockResized(); }, Dock.MinGap, Dock.MaxGap); gap.IsEnabled = !stay; if (stay) gap.Value = 10;
        return Page(
            Set(null, "位置", "放在上方时，会排在顶栏下面", new Segment(T, [("top", "上", null), ("left", "左", null), ("bottom", "下", null), ("right", "右", null)], S.DockSide, v => { S.DockSide = v; Store.Touch(false); App.PlaceDock(); }, 29) { Width = 262 }),
            Set(null, "显示方式", "避让：窗口盖到它时滑走，鼠标在屏幕边缘停一下再出现", new Segment(T, [("dodge", "避让", null), ("always", "常驻", null), ("auto", "自动隐藏", null)], S.DockHide, v => { S.DockHide = v; Store.Touch(false); App.DockResized(); Fill(); }, 29) { Width = 262 }),
            Set(null, "副屏也显示 Dock", App.Mons.Count > 1 ? "每块屏幕各有一个，效果和主屏一样，各自躲开自己屏幕上的窗口" : "接上其他屏幕后生效，效果和主屏一样", new Switch(T, S.DockAll, "副屏也显示 Dock", v => { S.DockAll = v; Store.Touch(false); App.PlaceDock(); })),
            Set(null, "来消息时提醒", S.Muted.Count > 0 ? $"软件有新消息时，它在 Dock 和左上角的图标会跳动。已关闭提醒：{string.Join("、", S.Muted.Select(m => Apps.All.FirstOrDefault(a => a.Target == m)?.Name ?? System.IO.Path.GetFileNameWithoutExtension(m)))}" : "软件有新消息时，它在 Dock 和左上角的图标会跳动，点左上角的图标直接打开", [.. S.Muted.Count > 0 ? new FrameworkElement[] { new Btn(T, Kit.Text("全部恢复", 13, T.Ink), () => { S.Muted.Clear(); Store.Touch(false); Fill(); }) { Width = 76, Height = 31, Radius = 11, Rest = T.Fill }.Name("恢复所有软件的提醒").M(0, 0, 12) } : [], new Switch(T, S.Alerts, "来消息时提醒", v => { S.Alerts = v; if (!v) Alerts.Clear(); Store.Touch(false); })]),
            Set(null, "离屏幕边缘的距离", stay ? "常驻时固定在默认位置，不能调整" : "只能在一定范围内调整，避免离边缘太远", gap),
            Tuned("唤出灵敏度", stay ? "常驻时一直显示，不需要唤出" : "鼠标在屏幕边缘停多久才出现，太快容易误触", S.DockCall, !stay, v => S.DockCall = v, () => $"停 {Dock.CallMs / 1000:F2} 秒"),
            Tuned("避让灵敏度", S.DockHide == "dodge" ? "窗口靠多近时让开" : "只在「避让」时生效", S.DockShy, S.DockHide == "dodge", v => S.DockShy = v, () => Dock.ShyBy is var d && d > .5 ? $"相距 {d:F0} 时" : d < -.5 ? $"盖住 {-d:F0} 时" : "碰到时"),
            Set(null, "大小", "按住 Ctrl 在 Dock 上滚滚轮也能调，放不下时会自动缩小", Bar(S.DockSize, 220, "Dock 大小", v => { S.DockSize = v; Store.Touch(false); App.DockResized(); }, Dock.Min, Dock.Max)),
            Set(null, "固定的应用", "沿用 Windows 任务栏原来固定的应用。你另外固定的会保留在后面", new Btn(T, Kit.Text("重新读取", 13, T.Ink), () => { bool ok = TaskbarPins.Import(); if (ok) { S.TaskbarRead = true; Store.Touch(false); App.DockChanged(); } App.Toast(ok ? "已按 Windows 任务栏更新 Dock" : "Windows 任务栏上没有找到固定的应用"); }) { Width = 104, Height = 31, Radius = 11, Rest = T.Fill }.Name("重新读取任务栏固定的应用")));
    }
    StackPanel Sys()
    {
        var s = Page(Note("这些改动都能随时还原，不修改系统文件。程序退出或意外关闭时，任务栏和图标会自动恢复。"),
            Set(null, "隐藏 Windows 任务栏", "用顶栏和 Dock 代替，托盘图标在顶栏的箭头里", new Switch(T, S.HideTaskbar, "隐藏 Windows 任务栏", v => { S.HideTaskbar = v; Store.Touch(false); Shell.Apply(); })), Set(null, "隐藏桌面图标", "文件不会移动，可以从 Dock 的文件夹图标或搜索里打开", new Switch(T, S.HideIcons, "隐藏桌面图标", v => { S.HideIcons = v; Store.Touch(false); Shell.Apply(); })),
            Set(null, "搜索快捷键", S.Hotkey == "Off" ? "所有快捷键都已关闭，搜索在 Dock 最左边" : App.HotkeyOk ? "Ctrl+Alt+1、2、3、4 可以切换工作、专注、娱乐、精简" : "已被其他软件占用，请换一个", new Segment(T, App.HotkeyChoices.Select(k => (k.key, k.key == "Off" ? "关闭" : k.key.Replace("Space", "空格"), (string?)null)), S.Hotkey, v => { S.Hotkey = v; Store.Touch(false); App.Hotkeys(); Fill(); }, 29) { Width = 392 }),
            Set(null, "开机自动启动", null, new Switch(T, Autostart.On, "开机自动启动", v => { try { Autostart.Set(v); } catch (Exception e) { Log.Write("autostart", e); App.Toast("没能修改开机启动，可能被安全软件拦住了"); Fill(); } })));
        s.Children.Add(Set(null, "还原并退出", "恢复 Windows 原来的任务栏和桌面图标", new Btn(T, Kit.Text("还原并退出", 13, T.Ink), App.Exit) { Width = 104, Height = 31, Radius = 11, Rest = T.Fill }.Name("还原并退出"))); return s;
    }
    protected override void OnClosed(EventArgs e) { Store.Changed -= Sync; SystemStats.Tick -= Power; base.OnClosed(e); }
}
