using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Droplet;

/// <summary>
/// Apps that are running with an icon in the notification area. Windows keeps a list of every program that ever showed one;
/// here it is compared with what is running now.
/// </summary>
public static class TrayApps
{
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(in Guid id, uint f, nint t, out nint p);
    static readonly Regex Helper = new(@"\\(explorer|SecurityHealthSystray|droplet|[^\\]*(container|helper|crash|update)[^\\]*)\.exe$", RegexOptions.IgnoreCase | RegexOptions.Compiled), Package = new(@"\\WindowsApps\\([\w.\-]+?)_[^\\]*?__([a-z0-9]{13})\\", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<AppEntry> Running()
    {
        var list = new List<AppEntry>();
        try
        {
            using var root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"); var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in root?.GetSubKeyNames() ?? []) { using var k = root!.OpenSubKey(n); if (k?.GetValue("ExecutablePath") is string p) known.Add(Expand(p)); }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); int session = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    if (p.SessionId != session || p.Id == Environment.ProcessId) continue; var exe = Native.ExeOf((uint)p.Id); if (exe == null || Helper.IsMatch(exe) || !known.Contains(exe) || !seen.Add(exe) || exe.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) continue;
                    var a = Which((uint)p.Id, exe); if (!list.Any(x => Apps.Same(x, a))) list.Add(a);
                }
        }
        catch (Exception e) { Log.Write("tray apps", e); }
        return list.OrderBy(a => a.Name, StringComparer.CurrentCulture).ToList();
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
}
