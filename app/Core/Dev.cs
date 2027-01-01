using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.Direct3D11;

namespace Droplet;

/// <summary>Only active with --dev: runs commands from data/dev.txt so screens can be checked without touching the real desktop.</summary>
public static class Dev
{
    public static bool Reserve;                   // for tests: really keep room for the bars, although started with --safe
    public static uint OnlyPid;                   // for tests: pretend this process owns the only windows
    public static int CaptureError;                // for tests: pretend Windows refuses to capture the wallpaper
    public static volatile int Drops;             // for tests: the picture of the screen is lost this many times in a row
    public static BitmapSource? Picture;          // for tests: use this picture as the wallpaper
    public static double Room;                    // for tests: how wide the right part of the top bar may get
    public static Point? At;                      // for tests: where the pointer is on the desktop, as far as hidden folders are concerned
    public static bool Quiet;                     // for tests: menus and windows do not take the keyboard from the app in use
    public const string Signal = @"Local\Droplet.Dev"; public static bool On;
    public static void Mark(string s) { if (On) Log.Write($"{(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0} ms {s}"); }
    public static async void Run()
    {
        var f = Path.Combine(Store.Dir, "dev.txt"); var res = new List<string>();
        foreach (var line in File.ReadAllLines(f))
        {
            var a = line.Split(' ', 2); var v = a.Length > 1 ? a[1].Trim() : "";
            try
            {
                switch (a[0])
                {
                    case "detail": App.SetDetail(int.Parse(v)); break;
                    case "mode": App.SetMode(v); break;
                    case "set": { var k = v.Split('='); var p = typeof(Settings).GetProperty(k[0])!; p.SetValue(Store.S, p.PropertyType == typeof(int) ? int.Parse(k[1]) : p.PropertyType == typeof(bool) ? bool.Parse(k[1]) : k[1]); Store.Touch(); break; }
                    case "city": { var r = await Weather.Find(v); res.Add(string.Join(" / ", r.Select(x => x.label))); if (r.Count > 0) Weather.SetCity(r[0].city); break; }
                    case "folder": Store.S.TodoFolders = v == "" ? [] : [v]; Store.Touch(); break;
                    case "settings": App.ShowSettings(v); break;
                    case "search": App.DevSearch(v); break;
                    case "wait": await Task.Delay(int.Parse(v)); break;
                    case "todos": res.Add(string.Join(" | ", Todos.Current().Select(t => $"{t.Text} [{t.Source}] {t.Due:MM-dd} {t.Done}"))); break;
                    case "toggle": Todos.Toggle(Todos.Current()[int.Parse(v)]); break;
                    case "stats": res.Add($"cpu {SystemStats.Cpu.Value:F0}% {SystemStats.Cpu.Temp} gpu {SystemStats.Gpu.Value:F0}% {SystemStats.Gpu.Temp} mem {SystemStats.Mem.Value:F0}% {SystemStats.Mem.Note} down {SystemStats.Rate(SystemStats.Down)} up {SystemStats.Rate(SystemStats.Up)} bat {SystemStats.Battery} ac {SystemStats.OnAc} | apps {Apps.All.Count} | media {Media.Has} | weather {Weather.Data?.City} {Weather.Problem} | everything {Everything.Available} | top {string.Join(",", SystemStats.Top.Select(t => t.name))}"); break;
                    case "initials": res.Add(string.Join(" ", v.Split(' ').Select(x => $"{x}={Pinyin.Initials(x)}"))); break;
                    case "calc": res.Add(Calc.Try(v, out var d) ? $"{v} = {d}" : $"{v} : not a sum"); break;
                    case "wins": res.AddRange(WinList.All.Select(w => $"{Dock.Entry(w).Name} <- {w.Aumid} | {Path.GetFileName(w.Exe)}").Distinct()); break;
                    case "files": { var t = new TaskCompletionSource<string>(); Everything.Query(App.Hub, v, 5, r => t.TrySetResult($"{r.Count} files")); res.Add(await Task.WhenAny(t.Task, Task.Delay(2500)) == t.Task ? t.Task.Result : "no reply"); break; }
                    case "hover": App.DevHover(v); break;
                    case "only": Loop.DevOnly(v); break;
                    case "state": res.Add(App.DevState()); break;
                    case "sound": if (v == "menu") App.DevVolume(); else if (v == "mute") Sound.Mute(!Sound.Muted); else if (v != "") App.DevWheel(int.Parse(v)); res.Add($"has {Sound.Has} level {Sound.Level} muted {Sound.Muted}"); break;
                    case "room": Room = double.Parse(v); Store.Touch(false); App.SetDetail(Store.S.Now.Detail); break;
                    case "timemenu": App.DevTime(); break;
                    case "windows": App.DevWindows(); break;
                    case "taskbar": res.Add(Shell.DevBars(v)); break;
                    case "full": res.AddRange(WinList.DevFull()); break;
                    case "capture": CaptureError = v == "" ? 0 : Convert.ToInt32(v, 16); break;
                    case "drop": Drops = int.Parse(v); break;
                    case "rebuild": App.DevRebuild(); break;
                    case "pins": res.AddRange(Store.S.Pins!.Select(p => $"{p.Name} | {p.Target.Replace(Store.Dir, "data")} | {p.Aumid} | {p.Exe}")); break;
                    case "dock": res.Add(App.DevDock()); break;
                    case "pid": OnlyPid = uint.Parse(v); WinList.Update(); break;
                    case "side": Store.S.DockSide = v; App.PlaceDock(); break;
                    case "who": res.Add($"{Path.GetFileName(v)} -> {Apps.PinFor(null, v)?.Name ?? "(own icon)"}"); break;
                    case "tray": { var w = System.Diagnostics.Stopwatch.StartNew(); var l = TrayApps.Running(); res.Add($"{l.Count} in {w.ElapsedMilliseconds} ms: " + string.Join(" | ", l.Select(x => $"{x.App.Name} -> {string.Join(", ", x.Exes)}"))); break; }
                    // Asks the program with this file name for the menu of its icon; answers with what was learned about the icons.
                    case "traymenu": { var w = System.Diagnostics.Stopwatch.StartNew(); var exes = System.Diagnostics.Process.GetProcessesByName(v).Select(p => Native.ExeOf((uint)p.Id)).OfType<string>().Distinct().ToList(); bool ok = await TrayMenus.Open(exes) != null; res.Add($"menu {ok} after {w.ElapsedMilliseconds} ms: {TrayMenus.Dev()}"); break; }
                    case "trayask": foreach (var a3 in TrayApps.Running().Where(x => v == "" || v.Split(',').Contains(x.App.Name))) res.Add($"{a3.App.Name}: {await TrayMenus.DevAsk(a3.Exes)}"); break;
                    case "traylist": App.DevTray(); break;
                    case "right": res.Add(Right(v)); break;
                    // Which of our windows takes a click at the place of this button.
                    case "taker": { var e = Named(v)!; var at = e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2)); var h = Native.WindowFromPoint(new POINT { X = (int)at.X, Y = (int)at.Y }); res.Add($"{v}: " + (Application.Current.Windows.OfType<SceneWindow>().FirstOrDefault(w => new System.Windows.Interop.WindowInteropHelper(w).Handle == h)?.GetType().Name ?? $"other ({Native.ClassOf(h)})")); break; }
                    // Where a real mouse would have to click for that, in pixels.
                    case "where": { var e = Named(v); if (e == null) res.Add("not found"); else { var at = e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2)); res.Add($"{at.X:F0} {at.Y:F0}"); } break; }
                    case "leave": { var b = v.Split(' ', 2); res.Add(string.Join(" / ", Leave.Dev(b[0] == "?" ? "" : b[0], b[1]))); break; }
                    case "desk": App.ToggleSearch(true); res.Add($"desktop {Apps.Desk.Count}, apps {Apps.All.Count}: " + string.Join(" ", Apps.Desk.GroupBy(x => x.Kind).Select(g => g.Key + g.Count()))); break;
                    case "memory": res.Add(App.Desk!.DevMemory(v)); break;
                    case "zone": res.Add(App.Desk!.Zones.DevRun(v)); break;
                    // On another screen: its number, then as above.
                    case "zoneat": { var g = v.Split(' ', 2); res.Add(App.Board(App.Mons[int.Parse(g[0])])?.DevRun(g[1]) ?? "no layer there"); break; }
                    case "haul": { var g = v.Split(' '); res.Add(await Haul.DevRun(g[0], int.Parse(g[1]), new Point(double.Parse(g[2]), double.Parse(g[3])))); break; }
                    case "alerts": res.Add(App.DevAlerts(v)); break;
                    case "layers": res.Add(App.DevLayers()); break;
                    case "pick": res.Add(App.DevPick(v)); break;
                    case "icons": res.Add(await Icons(v)); break;
                    case "timing": res.Add(Loop.Report()); break; case "smooth": res.Add((v + ": " + Loop.Smooth()).TrimStart(' ', ':')); break;
                    case "shot": Shot(v); break;
                    case "close": App.DevClose(); break;
                    // The menu that is open, and which entry to choose, if any.
                    case "menu": { var m = Application.Current.Windows.OfType<MenuWindow>().FirstOrDefault(w => w.Up); res.Add(m == null ? "no menu" : m.DevPick(v)); break; }
                    case "at": At = v == "" ? null : Point.Parse(v); break;
                    case "quiet": Quiet = v != "off"; break;
                    case "press": if (Named(v) is Btn btn) btn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); else res.Add("not found"); break;
                    case "chips": res.Add(App.DevChips()); break;
                    case "folders": App.SetFolders(v); break;
                    // A widget, the clock or a large folder in the present mode: its key, then on or off.
                    case "on": { var g = v.Split(' '); Store.S.Now.On[g[0]] = g[1] == "on"; Store.Touch(); break; }
                    case "bar": if (v != "") App.DevPress(v); else res.Add(App.DevBar()); break;
                    case "slow": res.Add(Slow(v)); break;
                    case "reserve": Reserve = v == "on"; break;
                    // Stands in for a moving wallpaper: a new picture that often per second, for this many milliseconds.
                    case "play": { var a2 = v.Split(' '); var w = System.Diagnostics.Stopwatch.StartNew(); int n = 0; while (w.ElapsedMilliseconds < int.Parse(a2[1])) { App.Wall!.DevAgain(); n++; await Task.Delay(Math.Max(1, (int)(n * 1000.0 / int.Parse(a2[0]) - w.ElapsedMilliseconds))); } res.Add($"{n * 1000 / w.ElapsedMilliseconds} pictures/s"); break; }
                    case "dirty": res.Add($"seen {Loop.Looks}, used {Loop.Uses}, last {Loop.Last}"); Loop.Looks = Loop.Uses = 0; break;
                    case "wall": Picture = v == "" ? null : new BitmapImage(new Uri(v)); if (v != "") App.Wall!.UseStill(); Loop.RedrawAll(); break;
                    case "keep": { using var fs = File.Create(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(Grab(App.Wall!.Pic))); e.Save(fs); break; }
                    // Leaves out some of the content (by its place on the desktop), the glass or the other windows, to see what costs time.
                    case "without": { var r = App.Desk!.Scene.Root.Children; for (int i = 0; i < r.Count; i++) r[i].Opacity = v == "all" || v.Split(',').Contains(i.ToString()) ? 0 : 1; if (v == "") res.Add(string.Join(" ", r.Cast<FrameworkElement>().Select((e, i) => $"{i}:{e.GetType().Name} {e.ActualWidth:F0}x{e.ActualHeight:F0}"))); break; }
                    case "alone": foreach (var w in Application.Current.Windows.OfType<SceneWindow>()) if (w is not DesktopLayer) Native.ShowWindow(new System.Windows.Interop.WindowInteropHelper(w).Handle, v == "off" ? 8 : 0); break;
                }
            }
            catch (Exception e) { res.Add($"{line}: {e.GetType().Name} {e.Message}"); }
        }
        File.WriteAllLines(Path.Combine(Store.Dir, "dev-out.txt"), res);
    }
    /// <summary>Loads every icon once and draws them on one sheet, to spot missing or poor ones.</summary>
    static async Task<string> Icons(string path)
    {
        var all = Apps.All.Concat(Apps.Desk).Distinct().ToList(); foreach (var a in all) _ = a.Art; for (int i = 0; i < 150 && all.Any(a => a.Art == null); i++) await Task.Delay(100); int n = 26, k = 60; var v = new DrawingVisual();
        using (var g = v.RenderOpen()) { g.DrawRectangle(Brushes.SlateGray, null, new Rect(0, 0, n * k, (all.Count + n - 1) / n * k)); for (int i = 0; i < all.Count; i++) { var r = new Rect(i % n * k + 5, i / n * k + 5, 50, 50); if (all[i].Art is not { } t) { g.DrawRectangle(Brushes.Red, null, r); continue; } g.DrawRoundedRectangle(t.Full ? new SolidColorBrush(t.Base) : Brushes.White, null, r, 14, 14); g.DrawImage(t.Image, t.Full ? r : Rect.Inflate(r, -7, -7)); } }
        var o = new RenderTargetBitmap(n * k, (all.Count + n - 1) / n * k, 96, 96, PixelFormats.Pbgra32); o.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(o)); using var fs = File.Create(path); e.Save(fs); return $"{all.Count} icons, missing: " + string.Join(", ", all.Where(a => a.Art == null).Select(a => $"{a.Name} ({a.Target})"));
    }
    /// <summary>A right click on a button, or with "row" in front on a row of the memory list, with this text, with all the events a real one brings.</summary>
    static string Right(string text)
    {
        if (Named(text) is not { } at) return "not found";
        foreach (var ev in new[] { System.Windows.Input.Mouse.PreviewMouseDownEvent, System.Windows.Input.Mouse.MouseDownEvent, System.Windows.Input.Mouse.PreviewMouseUpEvent, System.Windows.Input.Mouse.MouseUpEvent }) at.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Right) { RoutedEvent = ev }); return "clicked " + at.GetType().Name;
    }
    static FrameworkElement? Named(string text)
    {
        bool row = text.StartsWith("row "); if (row) text = text[4..];
        static IEnumerable<FrameworkElement> All(DependencyObject o) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is FrameworkElement e) yield return e; foreach (var x in All(c)) yield return x; } }
        return Application.Current.Windows.OfType<SceneWindow>().Where(w => w.IsVisible).OrderBy(w => w is MenuWindow ? 0 : 1).SelectMany(All).FirstOrDefault(e => !row && e is Btn && System.Windows.Automation.AutomationProperties.GetName(e) == text || e is MemoryRow { IsVisible: true } r && r.Label.StartsWith(text + " "));
    }
    static readonly List<string> slow = []; static readonly Stack<long> began = []; static bool hooked;
    /// <summary>Everything that kept the interface thread busy for more than a few milliseconds since the last time.</summary>
    static string Slow(string min)
    {
        double least = min == "" ? 12 : double.Parse(min); var s = string.Join("\n  ", slow); slow.Clear(); if (hooked) return s; hooked = true; var h = Application.Current.Dispatcher.Hooks; var m = typeof(System.Windows.Threading.DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        h.OperationStarted += (_, _) => began.Push(System.Diagnostics.Stopwatch.GetTimestamp());
        h.OperationCompleted += (_, e) => { if (began.Count == 0) return; double ms = System.Diagnostics.Stopwatch.GetElapsedTime(began.Pop()).TotalMilliseconds; if (ms > least && m?.GetValue(e.Operation) is Delegate d) slow.Add($"{DateTime.Now:ss.fff} {ms:F0} ms {e.Operation.Priority} {d.Method.DeclaringType?.Name}.{d.Method.Name}"); }; return "watching";
    }
    static BitmapSource Grab(Picture p)
    {
        var d = new Texture2DDescription(Vortice.DXGI.Format.B8G8R8A8_UNorm, (uint)p.Width, (uint)p.Height, 1, 1, BindFlags.RenderTarget); using var tex = Gfx.Dev.CreateTexture2D(d); using var to = Gfx.Dev.CreateRenderTargetView(tex); Gfx.Probe(p.View!, to, 0, 0, p.Width, p.Height, 0, 0, 1, 1, 0);
        d.Usage = ResourceUsage.Staging; d.BindFlags = 0; d.CPUAccessFlags = CpuAccessFlags.Read; using var st = Gfx.Dev.CreateTexture2D(d); Gfx.Ctx.CopyResource(st, tex); var map = Gfx.Ctx.Map(st, 0, MapMode.Read); var o = BitmapSource.Create(p.Width, p.Height, 96, 96, PixelFormats.Bgr32, null, map.DataPointer, (int)(map.RowPitch * p.Height), (int)map.RowPitch); o.Freeze(); Gfx.Ctx.Unmap(st, 0); return o;
    }
    /// <param name="path">Where to save it; "1:path" is the second monitor, and so on.</param>
    static void Shot(string path)
    {
        int n = path[1] == ':' && char.IsDigit(path[0]) ? path[0] - '0' : 0; if (char.IsDigit(path[0])) path = path[2..]; var m = App.Mons[n]; var w = App.Behind(m)!; var bg = Grab(w);
        Rect At(Window x) { Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(x).Handle, out var r); return new Rect((r.L - m.Bounds.L) / m.Scale, (r.T - m.Bounds.T) / m.Scale, r.W / m.Scale, r.H / m.Scale); }
        double k = m.Scale; var v = new DrawingVisual(); using (var g = v.RenderOpen())
        {
            g.DrawImage(bg, new Rect((w.Bounds.L - m.Bounds.L) / k, (w.Bounds.T - m.Bounds.T) / k, w.Bounds.W / k, w.Bounds.H / k));
            foreach (var s in Application.Current.Windows.OfType<SceneWindow>().Where(s => s.IsVisible && s.Mon == m).OrderBy(s => s is DesktopLayer ? 0 : s is SearchWindow or SettingsWindow ? 2 : 1)) { var r = new RenderTargetBitmap((int)(s.ActualWidth * k), (int)(s.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32); r.Render((Visual)s.Content); g.DrawImage(r, At(s)); }
            foreach (var s in Application.Current.Windows.OfType<MenuWindow>().Where(s => s.Mon == m)) { var r = new RenderTargetBitmap((int)(s.ActualWidth * k), (int)(s.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32); r.Render((Visual)s.Content); g.DrawImage(r, At(s)); }
        }
        var o = new RenderTargetBitmap((int)m.Width, (int)m.Height, 96, 96, PixelFormats.Pbgra32); o.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(o)); using var fs = File.Create(path); e.Save(fs);
    }
}
