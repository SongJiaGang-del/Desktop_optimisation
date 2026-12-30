using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Droplet;

/// <summary>An app icon prepared for a rounded tile: square artwork fills it, anything else sits on a light base.</summary>
public sealed record TileArt(ImageSource Image, bool Full, Color Base);

public sealed class AppEntry
{
    public required string Name { get; init; }
    public required string Target { get; init; }      // shell path: a shortcut, an .exe, or shell:AppsFolder\id
    public string? Exe { get; init; }
    public string? Aumid { get; init; }
    public bool HasArgs { get; init; }                // the shortcut opens something specific, so it does not stand for the whole program
    public string Initials = "";
    TileArt? art; bool asked;
    public event Action? ArtReady;
    public TileArt? Art
    {
        get
        {
            if (art == null && !asked) { asked = true; var d = Application.Current.Dispatcher; Apps.IconQueue(() => { var a = Apps.LoadArt(Target) ?? (Exe != null ? Apps.LoadArt(Exe) : null); if (a != null) d.BeginInvoke(() => { art = a; ArtReady?.Invoke(); }); }); }
            return art;
        }
    }
    public Pin ToPin() => new() { Name = Name, Target = Target, Exe = Exe, Aumid = Aumid };
}

/// <summary>Everything that can be launched: Start menu entries, store apps and desktop shortcuts.</summary>
public static class Apps
{
    public static List<AppEntry> All { get; private set; } = [];
    public static event Action? Loaded;
    static readonly System.Collections.Concurrent.BlockingCollection<Action> queue = [];
    static readonly Regex Junk = new(@"卸载|uninstall|帮助|\bhelp\b|手册|documentation|readme|release notes|官网|网站|website|更新日志|license", RegexOptions.IgnoreCase);

    public static void IconQueue(Action a) => queue.Add(a);
    static Thread Sta(ThreadStart a, string name) { var t = new Thread(a) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal }; t.SetApartmentState(ApartmentState.STA); t.Start(); return t; }
    public static void Start()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Sta(() => { foreach (var a in queue.GetConsumingEnumerable()) try { a(); } catch (Exception e) { Log.Write("icon", e); } }, "icons");
        Refresh();
    }
    public static void Refresh() => Sta(() =>
    {
        try { var l = Scan(); Application.Current?.Dispatcher.BeginInvoke(() => { All = l; Loaded?.Invoke(); }); } catch (Exception e) { Log.Write("app list", e); }
    }, "apps");

    static List<AppEntry> Scan()
    {
        var list = new List<AppEntry>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(AppEntry a) { if (Junk.IsMatch(a.Name) || !names.Add(a.Name)) return; a.Initials = Pinyin.Initials(a.Name); list.Add(a); }
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!, ws = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        foreach (var dir in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            foreach (var f in Directory.EnumerateFiles(Environment.GetFolderPath(dir), "*.lnk"))
                try
                {
                    dynamic lnk = ws.CreateShortcut(f); string target = lnk.TargetPath ?? "", args = lnk.Arguments ?? "";
                    if (target != "" && !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    var n = Regex.Replace(Path.GetFileNameWithoutExtension(f), @"(\.exe)?\s*-\s*快捷方式$|\.exe$", "").Trim();
                    Add(new AppEntry { Name = n, Target = f, Exe = target == "" ? null : target, HasArgs = args != "" });
                }
                catch { }
        foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
            try
            {
                string id = i.Path, name = i.Name; string? exe = i.ExtendedProperty("System.Link.TargetParsingPath") as string;
                if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase) || (exe != null && Regex.IsMatch(exe, @"\.(chm|txt|url|html?|pdf|rtf|md)$|^https?:", RegexOptions.IgnoreCase))) continue;
                Add(new AppEntry { Name = name, Target = @"shell:AppsFolder\" + id, Exe = exe, Aumid = id, HasArgs = i.ExtendedProperty("System.Link.Arguments") is string { Length: > 0 } });
            }
            catch { }
        return list;
    }
    static bool Same(string? a, string? b) => a != null && b != null && a.Equals(b, StringComparison.OrdinalIgnoreCase);
    public static bool Same(AppEntry a, AppEntry b) => a == b || Same(a.Target, b.Target) || Same(a.Aumid, b.Aumid) || (Same(a.Exe, b.Exe) && !IsHost(a.Exe) && !(a.HasArgs && b.HasArgs)) || Same(a.Name, b.Name);
    /// <summary>Programs that merely run something else, so their path says nothing about which app it is.</summary>
    public static bool IsHost(string? exe) => exe != null && (exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(exe, @"\\(powershell|pwsh|javaw?|pythonw?|chrome_proxy|0install-win)\.exe$", RegexOptions.IgnoreCase));
    public static AppEntry? Find(string? aumid, string? exe) =>
        All.FirstOrDefault(a => Same(a.Aumid, aumid)) ?? All.FirstOrDefault(a => Same(a.Exe, exe) && !a.HasArgs) ?? (exe != null && !IsHost(exe) && All.Where(a => Same(a.Exe, exe)).Take(2).ToList() is [var only] ? only : null);
    static readonly Dictionary<string, AppEntry> pinned = [];
    /// <summary>Always the same object for the same pin, so windows can be matched to it.</summary>
    public static AppEntry FromPin(Pin p)
    {
        if (All.FirstOrDefault(a => Same(a.Target, p.Target)) is { } known) return known;
        return pinned.TryGetValue(p.Target, out var e) ? e : pinned[p.Target] = new AppEntry { Name = p.Name, Target = p.Target, Exe = p.Exe, Aumid = p.Aumid };
    }
    /// <summary>
    /// The pinned app a window belongs to. Some apps are pinned as a small launcher while the window belongs to another
    /// program in the same installation, so the folder and the name count too when nothing more exact fits.
    /// </summary>
    public static AppEntry? PinFor(string? aumid, string? exe)
    {
        var l = (Store.S.Pins ?? []).Select(FromPin).ToList(); if (l.FirstOrDefault(a => Same(a.Aumid, aumid)) is { } id) return id; if (exe == null || IsHost(exe)) return null;
        if (l.FirstOrDefault(a => Same(a.Exe, exe)) is { } same) return same; if (Find(aumid, exe) is { } other) return l.FirstOrDefault(a => Same(a.Name, other.Name));
        var name = Describe(exe); return l.FirstOrDefault(a => Same(a.Name, name)) ?? l.FirstOrDefault(a => a.Exe != null && !IsHost(a.Exe) && Path.GetDirectoryName(a.Exe) is { } d && d.Trim('\\').Count(c => c == '\\') >= 1 && !d.EndsWith("Program Files", StringComparison.OrdinalIgnoreCase) && !d.EndsWith("Program Files (x86)", StringComparison.OrdinalIgnoreCase) && exe.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase));
    }
    static string? Describe(string exe) { try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileDescription?.Trim(); } catch { return null; } }
    /// <summary>Target program of a shortcut, and whether it passes arguments.</summary>
    public static (string? exe, bool args) ReadLink(string file)
    {
        try { dynamic ws = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!; dynamic l = ws.CreateShortcut(file); string t = l.TargetPath ?? "", a = l.Arguments ?? ""; return (t == "" ? null : t, a != ""); } catch { return (null, false); }
    }
    /// <summary>A known app for this program file, or one made up from the file's own description.</summary>
    public static AppEntry ForExe(string? aumid, string? exe, string fallback)
    {
        if (Find(aumid, exe) is { } a) return a; var n = fallback;
        try { if (exe != null) { var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe); n = !string.IsNullOrWhiteSpace(v.FileDescription) ? v.FileDescription.Trim() : Path.GetFileNameWithoutExtension(exe); } } catch { }
        return new AppEntry { Name = n, Target = exe ?? "", Exe = exe, Aumid = aumid };
    }

    /// <summary>First-run Dock: well-known everyday apps that exist here, then whatever is on the desktop.</summary>
    public static List<Pin> DefaultPins()
    {
        string[] want = ["Google Chrome", "Microsoft Edge", "Firefox", "Visual Studio Code", "Obsidian", "Codex", "Claude", "微信", "QQ", "QQ音乐", "网易云音乐", "Spotify", "剪映专业版", "绘世启动器", "Photoshop", "Steam"];
        var l = want.Select(w => All.FirstOrDefault(a => a.Name.Equals(w, StringComparison.OrdinalIgnoreCase))).OfType<AppEntry>().ToList();
        if (l.Any(a => a.Name == "Google Chrome")) l.RemoveAll(a => a.Name == "Microsoft Edge");
        foreach (var a in All.Where(a => a.Target.EndsWith(".lnk"))) if (l.Count < 6 && !l.Contains(a)) l.Add(a);
        return l.Take(10).Select(a => a.ToPin()).ToList();
    }

    public static void Open(string target, string? args = null)
    {
        try
        {
            var p = target.StartsWith("shell:") ? new System.Diagnostics.ProcessStartInfo("explorer.exe", target) : new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true };
            if (!target.StartsWith("shell:")) { if (args != null) p.Arguments = args; if (File.Exists(target)) p.WorkingDirectory = Path.GetDirectoryName(target); }
            System.Diagnostics.Process.Start(p)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { }   // the user said no to the admin prompt
        catch (Exception e) { Log.Write("open " + target, e); App.Toast("打不开，可能已被移动或删除"); }
    }

    /// <summary>Crops the icon to its visible part and decides whether it already fills a square.</summary>
    public static TileArt? LoadArt(string target)
    {
        var px = Native.ShellIcon(target, 256, out int w, out int h); if (px == null) return null;
        int l = w, t = h, r = -1, b = -1; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[(y * w + x) * 4 + 3] > 24) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
        if (r < l) return null; int cw = r - l + 1, ch = b - t + 1, solid = 0;
        for (int y = t; y <= b; y++) for (int x = l; x <= r; x++) if (px[(y * w + x) * 4 + 3] >= 200) solid++;
        bool full = solid > .90 * cw * ch && (double)cw / ch is > .93 and < 1.07; int side = Math.Max(cw, ch); var o = new byte[side * side * 4]; int dx = (side - cw) / 2, dy = (side - ch) / 2;
        for (int y = 0; y < ch; y++) Buffer.BlockCopy(px, ((t + y) * w + l) * 4, o, ((dy + y) * side + dx) * 4, cw * 4);
        Color At(int x, int y) { int i = ((t + y) * w + l + x) * 4; return Color.FromRgb(px[i + 2], px[i + 1], px[i]); }
        var e = new[] { At(cw / 2, 3), At(3, ch / 2), At(cw - 4, ch / 2) }; static byte Med(params byte[] v) { Array.Sort(v); return v[1]; }
        var bmp = BitmapSource.Create(side, side, 96, 96, PixelFormats.Pbgra32, null, o, side * 4); var img = new TransformedBitmap(bmp, new ScaleTransform(Math.Min(1, 160.0 / side), Math.Min(1, 160.0 / side))); var flat = new WriteableBitmap(img); flat.Freeze();
        return new TileArt(flat, full, Color.FromRgb(Med(e[0].R, e[1].R, e[2].R), Med(e[0].G, e[1].G, e[2].G), Med(e[0].B, e[1].B, e[2].B)));
    }
}

/// <summary>First letters of Chinese text, so typing "wx" finds 微信. Uses the pinyin order of GB2312 level-1 characters.</summary>
public static class Pinyin
{
    static readonly int[] Start = [0xB0A1, 0xB0C5, 0xB2C1, 0xB4EE, 0xB6EA, 0xB7A2, 0xB8C1, 0xB9FE, 0xBBF7, 0xBFA6, 0xC0AC, 0xC2E8, 0xC4C3, 0xC5B6, 0xC5BE, 0xC6DA, 0xC8BB, 0xC8F6, 0xCBFA, 0xCDDA, 0xCEF4, 0xD1B9, 0xD4D1];
    const string Letters = "abcdefghjklmnopqrstwxyz"; static Encoding? gb;
    public static string Initials(string s)
    {
        gb ??= Encoding.GetEncoding(936); var o = new StringBuilder(); bool word = true;
        foreach (var c in s)
        {
            if (c < 128) { if (char.IsLetterOrDigit(c)) { if (word || char.IsUpper(c) || char.IsDigit(c)) o.Append(char.ToLowerInvariant(c)); word = false; } else word = true; continue; }
            var b = gb.GetBytes([c]); word = true; if (b.Length < 2) continue; int v = b[0] << 8 | b[1]; if (v > 0xD7F9) continue;
            for (int i = Start.Length - 1; i >= 0; i--) if (v >= Start[i]) { o.Append(Letters[i]); break; }
        }
        return o.ToString();
    }
}

/// <summary>Rounded tile that shows an app icon.</summary>
public sealed class Tile : Border
{
    static readonly Brush Light = Make(); static Brush Make() { var b = new LinearGradientBrush(Colors.White, Color.FromRgb(234, 238, 242), 90); b.Freeze(); return b; }
    readonly Image img = new() { Stretch = Stretch.Uniform };
    AppEntry? app;
    public Tile(double size) { Width = Height = size; CornerRadius = new CornerRadius(size * .28); Clip = new RectangleGeometry(new Rect(0, 0, size, size), size * .28, size * .28); Background = Light; Child = img; RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality); }
    public Tile(double size, AppEntry a) : this(size) => Show(a);
    public void Show(AppEntry a) { if (app != null) app.ArtReady -= Draw; app = a; a.ArtReady += Draw; Unloaded += (_, _) => a.ArtReady -= Draw; Draw(); }
    void Draw()
    {
        var a = app?.Art; img.Source = a?.Image; if (a == null) return;
        double s = a.Full ? Width * 1.03 : Width * .72; img.Width = img.Height = s; img.Margin = new Thickness((Width - s) / 2); Background = a.Full ? new SolidColorBrush(a.Base) : Light;
    }
    public static Border Glyph(Theme t, string icon, double size) => new() { Width = size, Height = size, CornerRadius = new CornerRadius(size * .28), Background = t.Fill2, Child = new Grid { Children = { Kit.Icon(icon, size * .54, t.Ink, 1.5) } } };
}
