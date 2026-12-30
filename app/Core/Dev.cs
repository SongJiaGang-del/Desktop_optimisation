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
    public static uint OnlyPid;                   // for tests: pretend this process owns the only windows
    public static int CaptureError;                // for tests: pretend Windows refuses to capture the wallpaper
    public static double Room;                    // for tests: how wide the right part of the top bar may get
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
                    case "rebuild": App.DevRebuild(); break;
                    case "pins": res.AddRange(Store.S.Pins!.Select(p => $"{p.Name} | {p.Target.Replace(Store.Dir, "data")} | {p.Aumid} | {p.Exe}")); break;
                    case "dock": res.Add(App.DevDock()); break;
                    case "pid": OnlyPid = uint.Parse(v); WinList.Update(); break;
                    case "side": Store.S.DockSide = v; App.PlaceDock(); break;
                    case "who": res.Add($"{Path.GetFileName(v)} -> {Apps.PinFor(null, v)?.Name ?? "(own icon)"}"); break;
                    case "tray": res.Add(string.Join(" | ", TrayApps.Running().Select(x => $"{x.Name} -> {x.Target}"))); break;
                    case "desk": App.ToggleSearch(true); res.Add($"desktop {Apps.Desk.Count}, apps {Apps.All.Count}: " + string.Join(" ", Apps.Desk.GroupBy(x => x.Kind).Select(g => g.Key + g.Count()))); break;
                    case "memory": res.Add(App.Desk!.DevMemory(v)); break;
                    case "zone": res.Add(App.Desk!.Zones.DevRun(v)); break;
                    case "pick": res.Add(App.DevPick(v)); break;
                    case "icons": res.Add(await Icons(v)); break;
                    case "timing": res.Add(Loop.Report()); break;
                    case "shot": Shot(v); break;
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
    static unsafe void Shot(string path)
    {
        var w = App.Wall!; var m = App.Mons[0]; using var tex = w.View!.Resource.QueryInterface<ID3D11Texture2D>(); var d = tex.Description; d.MipLevels = 1; d.Usage = ResourceUsage.Staging; d.BindFlags = 0; d.CPUAccessFlags = CpuAccessFlags.Read; d.MiscFlags = 0; using var st = Gfx.Dev.CreateTexture2D(d); Gfx.Ctx.CopySubresourceRegion(st, 0, 0, 0, 0, tex, 0); var map = Gfx.Ctx.Map(st, 0, MapMode.Read);
        var bg = BitmapSource.Create((int)d.Width, (int)d.Height, 96, 96, PixelFormats.Bgr32, null, map.DataPointer, (int)(map.RowPitch * d.Height), (int)map.RowPitch); bg.Freeze(); Gfx.Ctx.Unmap(st, 0);
        double k = m.Scale; var v = new DrawingVisual(); using (var g = v.RenderOpen())
        {
            g.DrawImage(bg, new Rect((w.Bounds.L - m.Bounds.L) / k, (w.Bounds.T - m.Bounds.T) / k, w.Bounds.W / k, w.Bounds.H / k));
            foreach (var s in Application.Current.Windows.OfType<SceneWindow>().Where(s => s.IsVisible && s.Mon.Primary).OrderBy(s => s is DesktopLayer ? 0 : s is SearchWindow or SettingsWindow ? 2 : 1)) { var r = new RenderTargetBitmap((int)(s.ActualWidth * k), (int)(s.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32); r.Render((Visual)s.Content); g.DrawImage(r, new Rect(s.Left, s.Top, s.ActualWidth, s.ActualHeight)); }
            foreach (var s in Application.Current.Windows.OfType<MenuWindow>()) { var r = new RenderTargetBitmap((int)(s.ActualWidth * k), (int)(s.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32); r.Render((Visual)s.Content); g.DrawImage(r, new Rect(s.Left, s.Top, s.ActualWidth, s.ActualHeight)); }
        }
        var o = new RenderTargetBitmap((int)m.Width, (int)m.Height, 96, 96, PixelFormats.Pbgra32); o.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(o)); using var fs = File.Create(path); e.Save(fs);
    }
}
