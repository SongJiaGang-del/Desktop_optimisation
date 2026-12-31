using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Droplet;

/// <summary>
/// Closes programs from the memory list. A program is asked first, the way its own close button and a shutdown of Windows would ask it,
/// so it can save or refuse. Ending it by force is a separate choice.
/// </summary>
public static class Leave
{
    static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
    static bool Named(string? exe, string n) => exe != null && exe.EndsWith("\\" + n + ".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>What can be done about a row of the list, which may stand for several processes.</summary>
    /// <param name="names">The process names behind the row.</param>
    public static List<MenuItem> Menu(string name, string[] names)
    {
        MenuItem Only(string s) => new("lock", s, () => { });
        if (names.Contains(Process.GetCurrentProcess().ProcessName, StringComparer.OrdinalIgnoreCase)) return [new("exit", "还原并退出水滴桌面", App.Exit)];
        var ids = Ids(names); if (ids.Count == 0) return [Only("系统在后台运行的服务，不能在这里退出")]; if (ids.Values.Any(e => Named(e, "msedgewebview2"))) return [Only("其他程序正在用它显示界面，退出那些程序后它会自己关闭")];
        WinList.Update(); var w = Of(ids); if (ids.Values.Any(e => Named(e, "explorer"))) return w.Count > 0 ? [new("close", $"关闭 {w.Count} 个文件夹窗口", () => { foreach (var x in w) WinList.Close(x.H); }), Only("它还负责桌面和任务栏，不能退出")] : [Only("它负责桌面和任务栏，不能退出")];
        // Programs of Windows itself, such as the Task Manager, may be closed if they have a window. Without one they are part of the system.
        if (ids.Values.All(e => e == null || e.StartsWith(Windows, StringComparison.OrdinalIgnoreCase))) return w.Count > 0 ? [new("exit", $"退出 {name}", () => Ask(name, names))] : [Only("Windows 的组成部分，不能退出")];
        return [new("exit", $"退出 {name}", () => Ask(name, names)), new("close", "强制结束，未保存的内容会丢失", () => Force(name, names))];
    }
    /// <summary>The running processes with these names that belong to the user, and their files.</summary>
    static Dictionary<uint, string?> Ids(string[] names)
    {
        var o = new Dictionary<uint, string?>(); int session = Process.GetCurrentProcess().SessionId;
        foreach (var n in names) foreach (var p in Process.GetProcessesByName(n)) using (p) if (p.SessionId == session && p.Id != Environment.ProcessId) o[(uint)p.Id] = Native.ExeOf((uint)p.Id);
        return o;
    }
    /// <summary>Their app windows. The window of a store app belongs to another process, so its identity counts too.</summary>
    static List<Win> Of(Dictionary<uint, string?> ids)
    {
        var apps = ids.Keys.Select(Native.PackageAumid).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase); return WinList.All.Where(w => { Native.GetWindowThreadProcessId(w.H, out var p); return ids.ContainsKey(p) || w.Aumid != null && apps.Contains(w.Aumid); }).ToList();
    }
    static async Task<bool> Gone(string[] names, int ms) { for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms; await Task.Delay(120)) if (Ids(names).Count == 0) return true; return false; }

    static async void Ask(string name, string[] names)
    {
        try
        {
            WinList.Update(); var w = Of(Ids(names)); foreach (var x in w) WinList.Close(x.H);
            if (w.Count == 0 || !await Gone(names, 4000))
            {
                // A window that is still there wants an answer, usually whether to save. That is for the user to give.
                WinList.Update(); var left = Of(Ids(names)); if (left.Count > 0) { WinList.Activate(left[0].H); return; }
                // Many programs only withdraw to the background when their window is closed. The end of a session is what they do leave for.
                await Task.Run(() => End(Ids(names).Keys.ToHashSet())); if (!await Gone(names, 4000)) { App.Toast($"{name} 没有退出，可以再右键选「强制结束」"); return; }
            }
            App.Toast($"已退出 {name}"); SystemStats.Again = true;
        }
        catch (Exception e) { Log.Write("leave " + name, e); }
    }
    /// <summary>Tells programs that they have to close, with the messages Windows uses for updates. One "no" is enough to leave that program alone.</summary>
    static void End(HashSet<uint> ids)
    {
        var all = new List<(nint h, uint pid)>(); Native.EnumWindows((h, _) => { Native.GetWindowThreadProcessId(h, out var p); if (ids.Contains(p)) all.Add((h, p)); return true; }, 0); const nint Close = 1; const uint IfHung = 2;
        foreach (var g in all.GroupBy(x => x.pid))
        {
            if (g.Any(x => Native.SendMessageTimeout(x.h, 0x11, 0, Close, IfHung, 2000, out var yes) != 0 && yes == 0)) continue;
            foreach (var x in g) Native.SendMessageTimeout(x.h, 0x16, 1, Close, IfHung, 2000, out _); foreach (var x in g) Native.PostMessage(x.h, 0x10, 0, 0);
        }
    }
    static async void Force(string name, string[] names)
    {
        try
        {
            bool denied = false; foreach (var (id, exe) in Ids(names)) if (exe?.StartsWith(Windows, StringComparison.OrdinalIgnoreCase) != true) try { using var p = Process.GetProcessById((int)id); p.Kill(); } catch (Win32Exception) { denied = true; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
            bool gone = await Gone(names, 2500); App.Toast(gone ? $"已结束 {name}" : denied ? $"没有权限结束 {name}，请用任务管理器" : $"{name} 又自己启动了，或还在关闭"); SystemStats.Again = true;
        }
        catch (Exception e) { Log.Write("end " + name, e); }
    }
    /// <summary>For tests: the entries for this process name, and "exit" or "close" to choose one of them.</summary>
    internal static IEnumerable<string> Dev(string way, string name) { var l = Menu(name, [name]); if (way != "") l.First(i => i.Icon == way).Act(); return l.Select(i => i.Text); }
}
