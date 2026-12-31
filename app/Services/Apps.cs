using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Droplet;

/// <summary>An app icon prepared for a rounded tile: square artwork fills it, anything else sits on a light base.</summary>
public sealed record TileArt(ImageSource Image, bool Full, Color Base)
{
    /// <summary>The finished tiles, by size in pixels.</summary>
    public readonly System.Collections.Concurrent.ConcurrentDictionary<int, BitmapSource> Faces = [];
}

public sealed class AppEntry
{
    public required string Name { get; init; }
    public required string Target { get; init; }      // shell path: a shortcut, an .exe, or shell:AppsFolder\id
    public string? Exe { get; set; }
    public string? Aumid { get; set; }
    public string? Link { get; init; }                // web-style address, such as steam://rungameid/431960
    public bool HasArgs { get; init; }                // the shortcut opens something specific, so it does not stand for the whole program
    public string Kind { get; init; } = "应用";         // or 桌面, 文件夹, 文件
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
    /// <summary>Everything the classic desktop would show: system icons, shortcuts, folders and files.</summary>
    public static List<AppEntry> Desk { get; private set; } = [];
    public static event Action? Loaded;
    static readonly System.Collections.Concurrent.BlockingCollection<Action> queue = [];
    static readonly Regex Junk = new(@"^(卸载|uninstall\b)|帮助|\bhelp\b|手册|documentation|readme|release notes|官网|网站|website|更新日志|license", RegexOptions.IgnoreCase);

    public static void IconQueue(Action a) => queue.Add(a);
    static Thread Sta(ThreadStart a, string name) { var t = new Thread(a) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal }; t.SetApartmentState(ApartmentState.STA); t.Start(); return t; }
    public static void Start()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Sta(() => { IconReader.Prepare(); foreach (var a in queue.GetConsumingEnumerable()) try { a(); } catch (Exception e) { Log.Write("icon", e); } }, "icons");
        Refresh(); Watch();
    }
    static readonly List<FileSystemWatcher> watch = []; static Timer? later; static readonly string[] DeskDirs = [Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)];
    /// <summary>New software and new desktop items appear without a restart.</summary>
    static void Watch()
    {
        later = new Timer(_ => Refresh());
        foreach (var (d, deep) in DeskDirs.Select(d => (d, false)).Concat(new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu }.Select(f => (Environment.GetFolderPath(f), true))))
            try { var w = new FileSystemWatcher(d) { IncludeSubdirectories = deep, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName }; FileSystemEventHandler h = (_, _) => later.Change(1500, Timeout.Infinite); w.Created += h; w.Deleted += h; w.Renamed += (_, _) => later.Change(1500, Timeout.Infinite); w.EnableRaisingEvents = true; watch.Add(w); } catch (Exception e) { Log.Write("watch " + d, e); }
    }
    public static void Refresh() => Sta(() =>
    {
        try
        {
            var (l, d) = Scan(); Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                // Keep the objects that did not change, together with the icons they already loaded.
                var old = All.Concat(Desk).DistinctBy(a => a.Target).ToDictionary(a => a.Target); AppEntry Keep(AppEntry a) => old.TryGetValue(a.Target, out var o) && o.Name == a.Name && o.Exe == a.Exe ? o : a;
                All = l.Select(Keep).ToList(); var now = All.DistinctBy(a => a.Target).ToDictionary(a => a.Target); Desk = d.Select(a => now.GetValueOrDefault(a.Target) ?? Keep(a)).ToList(); Loaded?.Invoke();
            });
        }
        catch (Exception e) { Log.Write("app list", e); }
    }, "apps");

    static (List<AppEntry> apps, List<AppEntry> desk) Scan()
    {
        var list = new List<AppEntry>(); var desk = new List<AppEntry>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(AppEntry a)
        {
            if (Junk.IsMatch(a.Name)) return;
            // The same app on the desktop and in the Start menu: one entry that knows what both know.
            if (!names.Add(a.Name)) { if (list.FirstOrDefault(x => x.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase)) is { } x) { x.Aumid ??= a.Aumid; x.Exe ??= a.Exe; } return; }
            a.Initials = Pinyin.Initials(a.Name); list.Add(a);
        }
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!, ws = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        desk.AddRange(SystemIcons(shell));
        foreach (var f in DeskDirs.Where(Directory.Exists).SelectMany(d => Directory.EnumerateFileSystemEntries(d)).OrderBy(f => Path.GetFileName(f), StringComparer.CurrentCulture))
            try
            {
                if ((File.GetAttributes(f) & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue; bool dir = Directory.Exists(f); var ext = dir ? "" : Path.GetExtension(f).ToLowerInvariant(); string target = "", args = "";
                if (ext == ".lnk") { dynamic lnk = ws.CreateShortcut(f); target = lnk.TargetPath ?? ""; args = lnk.Arguments ?? ""; }
                bool app = ext is ".url" or ".exe" or ".bat" or ".cmd" or ".appref-ms" || (ext == ".lnk" && (target == "" || target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))), link = ext == ".lnk";
                var n = !dir && (app || link) ? Bare(f) : Path.GetFileName(f);
                var a = new AppEntry { Name = n, Target = f, Exe = link && app && target != "" ? target : ext == ".exe" ? f : null, HasArgs = args != "", Kind = app ? "应用" : link ? "桌面" : dir ? "文件夹" : "文件", Link = ext == ".url" ? File.ReadLines(f).FirstOrDefault(x => x.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))?[4..].Trim() : null }; a.Initials = Pinyin.Initials(n); desk.Add(a); if (app || link) Add(a);
            }
            catch { }
        foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
            try
            {
                string id = i.Path, name = i.Name; string? exe = i.ExtendedProperty("System.Link.TargetParsingPath") as string;
                if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase) || (exe != null && Regex.IsMatch(exe, @"\.(chm|txt|html?|pdf|rtf|md)$|^https?:", RegexOptions.IgnoreCase))) continue;
                Add(new AppEntry { Name = name, Target = @"shell:AppsFolder\" + id, Exe = exe, Aumid = id, Link = id.Contains("://") ? id : null, HasArgs = i.ExtendedProperty("System.Link.Arguments") is string { Length: > 0 } });
            }
            catch { }
        var rank = new[] { "系统", "应用", "桌面", "文件夹", "文件" }; return (list, desk.OrderBy(a => Array.IndexOf(rank, a.Kind)).ToList());
    }
    /// <summary>A shortcut's or program's name as people read it.</summary>
    static string Bare(string f) => Regex.Replace(Path.GetFileNameWithoutExtension(f), @"(\.exe)?\s*-\s*快捷方式$|\.exe$", "").Trim();
    /// <summary>An entry for something that was dropped here or picked in a dialog.</summary>
    public static Pin FromPath(string f)
    {
        if (Desk.Concat(All).FirstOrDefault(a => Same(a.Target, f)) is { } known) return known.ToPin();
        var ext = Directory.Exists(f) ? "" : Path.GetExtension(f).ToLowerInvariant(); var name = ext is ".lnk" or ".url" or ".exe" or ".appref-ms" ? Bare(f) : Path.GetFileName(f.TrimEnd('\\')); var exe = ext == ".exe" ? f : ext == ".lnk" ? ReadLink(f).exe : null;
        return new Pin { Name = name == "" ? f : name, Target = f, Exe = exe?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true ? exe : null };
    }
    public const string ThisPc = "shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", Home = "shell:::{59031A47-3F72-44A7-89C5-5595FE6B30EE}";
    /// <summary>What a folder holds, folders first. An empty path stands for the drives of this computer. Slow for large or distant folders, so not for the interface thread.</summary>
    public static List<AppEntry> Inside(string dir)
    {
        if (dir == "") return DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => new AppEntry { Name = $"{(d.VolumeLabel == "" ? "本地磁盘" : d.VolumeLabel)} ({d.Name.TrimEnd('\\')})", Target = d.Name, Kind = "文件夹" }).ToList();
        return new DirectoryInfo(dir).EnumerateFileSystemInfos().Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).Take(5000).OrderBy(f => f is FileInfo).ThenBy(f => f.Name, StringComparer.CurrentCulture).Select(f =>
        {
            bool file = f is FileInfo, app = file && f.Extension.ToLowerInvariant() is ".lnk" or ".url" or ".exe" or ".appref-ms"; var n = file && app ? Bare(f.FullName) : f.Name; return new AppEntry { Name = n, Target = f.FullName, Kind = !file ? "文件夹" : app ? "应用" : "文件", Initials = Pinyin.Initials(n) };
        }).ToList();
    }
    /// <summary>This PC, Recycle Bin and the like, but only those the user has switched on for the desktop.</summary>
    static IEnumerable<AppEntry> SystemIcons(dynamic shell)
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel"); var l = new List<AppEntry>();
        foreach (var (id, on) in new[] { ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", false), ("{59031A47-3F72-44A7-89C5-5595FE6B30EE}", false), ("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", false), ("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", false), ("{645FF040-5081-101B-9F08-00AA002F954E}", true) })
            try { var v = k?.GetValue(id) as int?; if (v is { } h ? h != 0 : !on) continue; string n = shell.NameSpace("shell:::" + id).Title; l.Add(new AppEntry { Name = n, Target = "shell:::" + id, Kind = "系统", Initials = Pinyin.Initials(n) }); } catch { }
        return l;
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
        if (l.FirstOrDefault(a => Same(a.Exe, exe)) is { } same) return same; if (Steam(exe) is { } g) return ByLink(l, g.link); if (Find(aumid, exe) is { } other) return l.FirstOrDefault(a => Same(a.Name, other.Name));
        var name = Describe(exe); return l.FirstOrDefault(a => Same(a.Name, name)) ?? l.FirstOrDefault(a => a.Exe != null && !IsHost(a.Exe) && Path.GetDirectoryName(a.Exe) is { } d && d.Trim('\\').Count(c => c == '\\') >= 1 && !d.EndsWith("Program Files", StringComparison.OrdinalIgnoreCase) && !d.EndsWith("Program Files (x86)", StringComparison.OrdinalIgnoreCase) && exe.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase));
    }
    static AppEntry? ByLink(IEnumerable<AppEntry> l, string link) => l.FirstOrDefault(a => a.Link != null && a.Link.TrimEnd('/').Equals(link, StringComparison.OrdinalIgnoreCase));
    static readonly Dictionary<string, (string name, string link)?> steam = [];
    /// <summary>Steam starts games by number; its manifests tell which number and name belong to a program's folder.</summary>
    static (string name, string link)? Steam(string? exe)
    {
        int i = exe?.IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) ?? -1; if (i < 0) return null; var lib = exe![..(i + 10)]; var dir = exe[(i + 18)..].Split('\\')[0]; if (steam.TryGetValue(lib + dir, out var hit)) return hit; (string, string)? r = null;
        try { foreach (var f in Directory.EnumerateFiles(lib, "appmanifest_*.acf")) { var t = File.ReadAllText(f); string? V(string k) => Regex.Match(t, $"\"{k}\"\\s+\"([^\"]*)\"") is { Success: true } m ? m.Groups[1].Value : null; if (V("installdir")?.Equals(dir, StringComparison.OrdinalIgnoreCase) == true && V("appid") is { } id) { r = (V("name") ?? dir, "steam://rungameid/" + id); break; } } } catch { }
        return steam[lib + dir] = r;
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
        if (Steam(exe) is { } g) return ByLink(All, g.link) ?? new AppEntry { Name = g.name, Target = exe!, Exe = exe, Aumid = aumid, Link = g.link };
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

    static bool Tiny(byte[] px, int w, int h)
    {
        int m = w / 32, l = w, t = h, r = -1, b = -1; for (int y = m; y < h - m; y++) for (int x = m; x < w - m; x++) if (px[(y * w + x) * 4 + 3] > 24) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
        return r >= l && Math.Max(r - l, b - t) < w * .42;
    }
    /// <summary>Crops the icon to its visible part and decides whether it already fills a square.</summary>
    public static TileArt? LoadArt(string target)
    {
        var px = IconReader.Read(target, 256, out int w, out int h); if (px == null) return null;
        // Programs with only small artwork come back as a tiny picture inside an empty frame; their real size looks better.
        if (Tiny(px, w, h) && IconReader.Read(target, 48, out int w2, out int h2) is { } small) { px = small; w = w2; h = h2; }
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

/// <summary>
/// Rounded tile that shows an app icon. The finished tile is painted once, on the icon thread, and then only copied to the screen:
/// clipping and scaling the artwork again on every frame is what used to halve the frame rate of everything that moves.
/// </summary>
public sealed class Tile : FrameworkElement
{
    AppEntry? app; ImageSource? face; double swell;
    /// <summary>How much larger than its size it may be drawn, so that it stays sharp there.</summary>
    public double Swell { set { if (Math.Abs(value - swell) < .01) return; swell = value; Draw(); } }
    public Tile(double size, double swell = 1) { Width = Height = size; this.swell = swell; Unloaded += (_, _) => { if (app != null) app.ArtReady -= Draw; }; }
    public Tile(double size, AppEntry a, double swell = 1) : this(size, swell) => Show(a);
    public void Show(AppEntry a) { if (app != null) app.ArtReady -= Draw; app = a; a.ArtReady += Draw; face = null; Draw(); }
    void Draw()
    {
        int px = (int)Math.Ceiling(Width * swell * VisualTreeHelper.GetDpi(this).PixelsPerDip); var a = app?.Art; var was = face;
        if (a != null && a.Faces.TryGetValue(px, out var f)) face = f; else { face ??= Blank(px); if (a != null) Apps.IconQueue(() => { a.Faces.TryAdd(px, Bake(a, px)); Dispatcher.BeginInvoke(DispatcherPriority.Background, Draw); }); }
        if (face != was) InvalidateVisual();
    }
    protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Draw(); }
    protected override void OnRender(DrawingContext d)
    {
        var r = new Rect(0, 0, ActualWidth, ActualHeight); if (swell > 1) { d.DrawImage(face, r); return; }
        d.PushGuidelineSet(Edges(r)); d.DrawImage(face, r); d.Pop();   // on whole pixels, or it would be blurred
    }
    static GuidelineSet Edges(Rect r) { var g = new GuidelineSet([r.Left, r.Right], [r.Top, r.Bottom]); g.Freeze(); return g; }
    static readonly Brush Light = Make(); static Brush Make() { var b = new LinearGradientBrush(Colors.White, Color.FromRgb(234, 238, 242), 90); b.Freeze(); return b; }
    static readonly Dictionary<int, BitmapSource> blanks = []; static BitmapSource Blank(int px) => blanks.TryGetValue(px, out var b) ? b : blanks[px] = Bake(null, px);
    static BitmapSource Bake(TileArt? a, int px)
    {
        var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); var r = new Rect(0, 0, px, px); double k = px * .28;
        using (var g = v.RenderOpen())
        {
            var back = Light; if (a is { Full: true }) { back = new SolidColorBrush(a.Base); back.Freeze(); } g.DrawRoundedRectangle(back, null, r, k, k); if (a != null) { var clip = new RectangleGeometry(r, k, k); clip.Freeze(); g.PushClip(clip); double s = a.Full ? px * 1.03 : px * .72; g.DrawImage(a.Image, new Rect((px - s) / 2, (px - s) / 2, s, s)); g.Pop(); }
        }
        var o = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32); o.Render(v); o.Freeze(); return o;
    }
    public static Border Glyph(Theme t, string icon, double size) => new() { Width = size, Height = size, CornerRadius = new CornerRadius(size * .28), Background = t.Fill2, Child = new Grid { Children = { Kit.Icon(icon, size * .54, t.Ink, 1.5) } } };
}
