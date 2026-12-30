using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Droplet;

public sealed class Todo
{
    public string Text { get; set; } = ""; public bool Done { get; set; } public DateTime? Due { get; set; } public string Source { get; set; } = "本地清单"; public DateTime Stamp { get; set; } = DateTime.Now;
    [System.Text.Json.Serialization.JsonIgnore] public string? File; [System.Text.Json.Serialization.JsonIgnore] public int Line; [System.Text.Json.Serialization.JsonIgnore] public string Raw = "";
}

/// <summary>To-dos from the sources the user switched on: a local list, Obsidian vaults, any Markdown folder.</summary>
public static class Todos
{
    static readonly Regex Task = new(@"^(\s*(?:>\s*)*(?:[-*+]|\d+[.)])\s+\[)([ xX])(\]\s+)(.+?)\s*$", RegexOptions.Compiled);
    static readonly Regex Due = new(@"(?:📅|🗓|⏳|due::|截止[:：]?)\uFE0F?\s*(\d{4}-\d{2}-\d{2})", RegexOptions.Compiled);
    // Emoji are surrogate pairs, so they must be alternatives here, never members of a [...] class.
    static readonly Regex Noise = new(@"\s*(?:(?:📅|🗓|⏳|🛫|➕|✅|❌)\uFE0F?\s*\d{4}-\d{2}-\d{2}|(?:🔺|⏫|🔼|🔽|⏬)\uFE0F?|🔁(?:(?!📅|⏳|🛫|➕|✅).)*|\[\w+::[^\]]*\]|(?<=\s)\^[\w-]+$)", RegexOptions.Compiled);
    static List<Todo> local = [], files = []; static readonly List<FileSystemWatcher> watch = []; static Timer? timer; static string sig = "";
    public static event Action? Changed;
    public static List<string> Vaults { get; private set; } = [];

    public static void Start()
    {
        local = Store.ReadJson<List<Todo>>("todos.json") ?? []; local.RemoveAll(t => t.Done && t.Stamp < DateTime.Today); Vaults = FindVaults(); Store.Changed += Sync; Sync();
    }
    /// <summary>Obsidian lists its vaults in its own config file; only the folder paths are read here.</summary>
    static List<string> FindVaults()
    {
        try
        {
            var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obsidian", "obsidian.json"); if (!File.Exists(p)) return [];
            using var j = JsonDocument.Parse(File.ReadAllText(p)); return j.RootElement.TryGetProperty("vaults", out var v) ? v.EnumerateObject().Select(x => x.Value.GetProperty("path").GetString()!).Where(Directory.Exists).ToList() : [];
        }
        catch (Exception e) { Log.Write("obsidian", e); return []; }
    }
    static List<(string dir, string source)> Folders() => [.. (Store.S.Obsidian ? Vaults : []).Select(v => (v, "Obsidian")), .. Store.S.TodoFolders.Where(Directory.Exists).Select(f => (f, Path.GetFileName(f.TrimEnd('\\', '/'))))];
    static void Sync()
    {
        var f = Folders(); var s = string.Join("|", f); if (s == sig) return; sig = s; foreach (var w in watch) w.Dispose(); watch.Clear();
        foreach (var (d, _) in f)
            try { var w = new FileSystemWatcher(d, "*.md") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName }; w.Changed += (_, _) => Later(); w.Created += (_, _) => Later(); w.Deleted += (_, _) => Later(); w.Renamed += (_, _) => Later(); w.EnableRaisingEvents = true; watch.Add(w); } catch (Exception e) { Log.Write("watch", e); }
        Later(50);
    }
    static void Later(int ms = 900) { timer ??= new Timer(_ => Scan()); timer.Change(ms, Timeout.Infinite); }
    static void Scan()
    {
        var l = new List<Todo>();
        foreach (var (dir, src) in Folders()) try { ScanDir(new DirectoryInfo(dir), src, l, 0); } catch (Exception e) { Log.Write("scan", e); }
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { files = l; Changed?.Invoke(); });
    }
    static void ScanDir(DirectoryInfo d, string src, List<Todo> l, int depth)
    {
        if (depth > 12) return;
        foreach (var f in d.EnumerateFiles("*.md")) if (f.Length < 4_000_000) try { l.AddRange(Parse(f.FullName, src, f.LastWriteTime)); } catch (IOException) { }
        foreach (var s in d.EnumerateDirectories()) if (!s.Name.StartsWith('.') && s.Name is not ("node_modules" or "templates" or "Templates" or "模板") && (s.Attributes & FileAttributes.ReparsePoint) == 0) try { ScanDir(s, src, l, depth + 1); } catch (UnauthorizedAccessException) { }
    }
    public static IEnumerable<Todo> Parse(string file, string src, DateTime stamp)
    {
        var lines = File.ReadAllLines(file); bool code = false;
        for (int i = 0; i < lines.Length; i++)
        {
            var t = lines[i].TrimStart(); if (t.StartsWith("```") || t.StartsWith("~~~")) { code = !code; continue; }
            if (code || Task.Match(lines[i]) is not { Success: true } m || m.Groups[2].Value != " ") continue;
            var raw = m.Groups[4].Value; var due = Due.Match(raw); var text = Noise.Replace(raw, "").Trim(); text = Regex.Replace(text, @"\[\[(?:[^\]|]*\|)?([^\]]+)\]\]|\[([^\]]+)\]\([^)]*\)", "$1$2"); text = Regex.Replace(text, @"\*\*|==|~~|`", ""); if (text == "") continue;
            yield return new Todo { Text = text, Source = src, File = file, Line = i, Raw = lines[i], Stamp = stamp, Due = due.Success && DateTime.TryParse(due.Groups[1].Value, out var dt) ? dt : null };
        }
    }
    /// <summary>What to show: dated items first (overdue, then soonest), then the most recently edited notes.</summary>
    public static List<Todo> Current()
    {
        var all = files.Concat(Store.S.LocalTodos ? local : []);
        return all.Where(t => t.Due == null || t.Due <= DateTime.Today.AddDays(1) || t.Done).OrderBy(t => t.Due ?? DateTime.MaxValue).ThenBy(t => t.File != null).ThenByDescending(t => t.Stamp).ToList();
    }
    public static bool AnySource => Store.S.LocalTodos || Folders().Count > 0;
    public static void Add(string text) { local.Insert(0, new Todo { Text = text }); Store.S.LocalTodos = true; Store.Touch(false); SaveLocal(); Changed?.Invoke(); }
    static void SaveLocal() => Store.WriteJson("todos.json", local);
    public static void Toggle(Todo t)
    {
        if (t.File == null) { t.Done = !t.Done; t.Stamp = DateTime.Now; SaveLocal(); }
        else if (Mark(t.File, t.Line, t.Raw, !t.Done, out var raw)) { t.Done = !t.Done; t.Raw = raw; }
        else { App.Toast("这条笔记刚被改动过，已重新读取"); Later(50); return; }
        Changed?.Invoke();
    }
    /// <summary>
    /// Changes one character in the note, and only if that exact line is still there.
    /// Works on bytes so encoding, line endings and everything else stay untouched.
    /// </summary>
    public static bool Mark(string file, int line, string expect, bool done, out string now)
    {
        now = expect;
        try
        {
            var b = File.ReadAllBytes(file); int at = 0; for (int i = 0; i < line; i++) { at = Array.IndexOf(b, (byte)'\n', at) + 1; if (at == 0) return false; }
            if (line == 0 && b.Length > 2 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) at = 3; int end = Array.IndexOf(b, (byte)'\n', at); if (end < 0) end = b.Length;
            if (Encoding.UTF8.GetString(b, at, end - at).TrimEnd('\r') != expect) return false; int k = at + Encoding.UTF8.GetByteCount(Task.Match(expect).Groups[1].Value); if (b[k] is not ((byte)' ' or (byte)'x' or (byte)'X')) return false;
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.Read)) { f.Position = k; f.WriteByte(done ? (byte)'x' : (byte)' '); }
            int c = Task.Match(expect).Groups[2].Index; now = expect[..c] + (done ? 'x' : ' ') + expect[(c + 1)..]; return true;
        }
        catch (Exception e) { Log.Write("mark", e); return false; }
    }
}
