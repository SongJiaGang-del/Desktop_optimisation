using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Droplet;

/// <summary>An app that is running with an icon in the notification area.</summary>
/// <param name="Exes">The program files with a tray icon. An app can consist of several.</param>
public sealed record TrayApp(AppEntry App, List<string> Exes);

/// <summary>
/// Apps that are running with an icon in the notification area. Windows keeps a list of every icon that was ever shown;
/// here it is compared with what is running, and Explorer is asked whether the icon is there right now.
/// </summary>
public static class TrayApps
{
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(in Guid id, uint f, nint t, out nint p);
    static readonly Regex Helper = new(@"\\(explorer|SecurityHealthSystray|droplet|[^\\]*(container|helper|crash|update)[^\\]*)\.exe$", RegexOptions.IgnoreCase | RegexOptions.Compiled), Package = new(@"\\WindowsApps\\([\w.\-]+?)_[^\\]*?__([a-z0-9]{13})\\", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<TrayApp> Running()
    {
        var list = new List<TrayApp>();
        try
        {
            using var root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"); var known = new Dictionary<string, List<(uint, Guid)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in root?.GetSubKeyNames() ?? []) { using var k = root!.OpenSubKey(n); if (k?.GetValue("ExecutablePath") is not string p) continue; p = Expand(p); if (!known.TryGetValue(p, out var l)) known[p] = l = []; l.Add((k.GetValue("UID") is int u ? (uint)u : 0, Guid.TryParse(k.GetValue("IconGuid") as string, out var g) ? g : default)); }
            var found = new Dictionary<string, HashSet<uint>>(StringComparer.OrdinalIgnoreCase); int session = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    if (p.SessionId != session || p.Id == Environment.ProcessId) continue; var exe = Native.ExeOf((uint)p.Id); if (exe == null || Helper.IsMatch(exe) || !known.ContainsKey(exe) || exe.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) continue; if (!found.TryGetValue(exe, out var ids)) found[exe] = ids = []; ids.Add((uint)p.Id);
                }
            // Explorer may be busy. Then the list is better too long than late.
            var ask = Task.Run(() => TrayMenus.Present(found.Select(f => (f.Key, f.Value, known[f.Key])))); var there = ask.Wait(600) ? ask.Result : null; if (there is { Count: 0 }) there = null;
            foreach (var (exe, ids) in found)
                if (there?.Contains(exe) != false)
                {
                    var a = Which(ids.First(), exe); if (list.FirstOrDefault(x => Apps.Same(x.App, a)) is { } same) same.Exes.Add(exe); else list.Add(new TrayApp(a, [exe]));
                }
        }
        catch (Exception e) { Log.Write("tray apps", e); }
        return list.OrderBy(a => a.App.Name, StringComparer.CurrentCulture).ToList();
    }
    static AppEntry Which(uint pid, string exe)
    {
        var id = Native.PackageAumid(pid); if (Apps.PinFor(id, exe) is { } pin) return pin; if (Apps.Find(id, exe) is { } a) return a;
        // A helper inside a store app: open the app it belongs to.
        if (Package.Match(exe) is { Success: true } m && Apps.All.FirstOrDefault(x => x.Aumid?.StartsWith($"{m.Groups[1].Value}_{m.Groups[2].Value}!", StringComparison.OrdinalIgnoreCase) == true) is { } s) return s;
        return Apps.ForExe(id, exe, Path.GetFileNameWithoutExtension(exe));
    }
    /// <summary>Paths are stored with a folder id in front, such as {6D809377-...}\App\app.exe.</summary>
    static string Expand(string p)
    {
        if (p.Length < 39 || p[0] != '{' || !Guid.TryParse(p[..38], out var g) || SHGetKnownFolderPath(g, 0, 0, out var s) != 0) return p;
        var d = Marshal.PtrToStringUni(s)!; Marshal.FreeCoTaskMem(s); return d + p[38..];
    }
    /// <summary>Brings the app up: its window if it has one, otherwise by starting it again, which running apps answer by showing themselves.</summary>
    public static void Show(AppEntry a) { WinList.Update(); var w = WinList.All.FirstOrDefault(x => Dock.Entry(x) == a || Apps.Same(Dock.Entry(x), a)); if (w != null) WinList.Activate(w.H); else Apps.Open(a.Link ?? a.Target); }
    /// <summary>The menu the app has for its own icon, beside the list it was called from. If it cannot be had from here, the real icons are shown instead.</summary>
    public static async void Menu(TrayApp a)
    {
        try
        {
            if (MenuWindow.Current is not { } list) return; var m = await TrayMenus.Open(a.Exes, () => App.Toast($"正在取得 {a.App.Name} 的菜单…"), list.Hold);
            if (m == null) { if (!list.Up) return; list.Let(); App.Toast($"没有取到 {a.App.Name} 的菜单，请在系统托盘里右键点它的图标"); if (!Dev.On) Shell.Peek(); return; }
            // If the app was told to leave, it leaves the list as well.
            await list.Beside(m); for (int i = 0; i < 20 && list.Up; i++) { if (!TrayMenus.Runs(a.Exes)) { list.TakeOut(a.App); return; } await Task.Delay(300); }
        }
        catch (Exception e) { Log.Write("tray menu " + a.App.Name, e); }
    }
}
