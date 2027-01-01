using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Windows.Threading;

namespace Droplet;

public sealed class ModeState
{
    public int Detail { get; set; } public Dictionary<string, bool> On { get; set; } = [];
    public string Folders { get; set; } = "show";    // what becomes of the large folders: show, auto (come out under the pointer), top (buttons in the top bar), none; see Zones.Ways
}
/// <summary>Where a widget is: on which side, and which one from the top.</summary>
public sealed class Place { public bool Right { get; set; } public int Order { get; set; } public string? Screen { get; set; } }   // Screen: see Monitor.Id; none is the main one
public sealed class City { public string Name { get; set; } = ""; public double Lat { get; set; } public double Lon { get; set; } }
public class Pin { public string Name { get; set; } = ""; public string Target { get; set; } = ""; public string? Exe { get; set; } public string? Aumid { get; set; } }
/// <summary>An entry in a large folder, and where the user put it (from the top left of the icon area).</summary>
public sealed class ZoneItem : Pin { public double X { get; set; } public double Y { get; set; } public double? HomeX { get; set; } public double? HomeY { get; set; } }   // Home: see Zone.HomeW
/// <summary>A large folder on the desktop. Position and size are in the units of the monitor it is on.</summary>
public sealed class Zone
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8]; public string Name { get; set; } = ""; public double X { get; set; } public double Y { get; set; } public double W { get; set; } = Zones.NewW; public double H { get; set; } = Zones.NewH; public List<ZoneItem> Items { get; set; } = [];
    public string? Screen { get; set; }              // see Monitor.Id; none is the main one
    /// <summary>Width of the icon area when the user last arranged the icons, whose places then are in HomeX and HomeY. Any other width is laid out from there.</summary>
    public double? HomeW { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string Key => "zone:" + Id;   // its switch in ModeState.On; shown unless switched off
}

public sealed class Settings
{
    public string Mode { get; set; } = "work";
    public Dictionary<string, ModeState> Modes { get; set; } = new()
    {
        ["work"] = new() { Detail = 64, On = new() { ["weather"] = true, ["agenda"] = true, ["media"] = true, ["system"] = true } },
        ["focus"] = new() { Detail = 12, On = new() { ["weather"] = false, ["agenda"] = true, ["media"] = false, ["system"] = false } },
        ["fun"] = new() { Detail = 58, On = new() { ["weather"] = true, ["agenda"] = false, ["media"] = true, ["system"] = true } },
        ["slim"] = new() { Detail = 50, On = new() { ["clock"] = false, ["weather"] = false, ["agenda"] = false, ["media"] = false, ["system"] = false }, Folders = "none" },
    };
    /// <summary>The main monitor has only a short top bar, like the others, and on the desktop what the user chose for it: nothing at first. It has settings of its own, so leaving it brings everything back as it was.</summary>
    public bool Slim { get; set; }
    public bool SlimDock { get; set; }               // whether the Dock stays on a slim desktop; it is always shown there
    public int SlimGap { get; set; } = 75;           // how far from the screen edge it floats then, 10 to 200
    public Dictionary<string, int> Lock { get; set; } = [];
    public Dictionary<string, Place> Places { get; set; } = new()
    {
        ["weather"] = new() { Order = 0 }, ["agenda"] = new() { Order = 1 },
        ["media"] = new() { Right = true, Order = 0 }, ["system"] = new() { Right = true, Order = 1 },
    };
    public Dictionary<string, Place>? SlimPlaces { get; set; }   // the same on a slim desktop, once it was used; see Spots
    public int Clarity { get; set; } = 56;
    public int Refract { get; set; } = 70;
    public string Look { get; set; } = "clear";      // clear, thick, frost; see Look.All
    public string Behind { get; set; } = "real";     // what floating glass shows: real (the windows below it) or wall (the wallpaper)
    public int Rate { get; set; } = 30;              // how often per second the picture behind the glass is renewed
    public string Tone { get; set; } = "auto";       // auto, light, dark
    public string TimeStyle { get; set; } = "full";  // in the top bar: time, day, full (with the year), week (with year and weekday)
    public bool Percent { get; set; } = true;        // the charge beside the battery, where the detail has room for it
    public string Perf { get; set; } = "auto";       // auto, fx, lite
    public City? City { get; set; }
    public bool LocalTodos { get; set; } = true;
    public bool Obsidian { get; set; }
    public List<string> TodoFolders { get; set; } = [];
    public List<Pin>? Pins { get; set; }
    public List<Zone> Zones { get; set; } = [];      // large folders made by the user
    public bool TaskbarRead { get; set; }            // the Windows taskbar's pins have been taken over
    public bool DockAll { get; set; } = true;        // the other monitors have a Dock as well
    public int DockSize { get; set; } = 50;          // icon size, 36 to 76
    public string DockSide { get; set; } = "bottom"; // top, left, bottom, right
    public int DockGap { get; set; } = 10;           // distance from the screen edge, not used while the Dock always stays
    public int DockCall { get; set; } = 50;          // how readily the screen edge brings a hidden Dock back, 0 to 100
    public int DockShy { get; set; } = 50;           // how early it makes way for a window, 0 to 100
    public string DockHide { get; set; } = "dodge";  // dodge, always, auto
    public bool HideTaskbar { get; set; } = true;
    public bool HideIcons { get; set; } = true;
    public string Hotkey { get; set; } = "Alt+Space";
    public bool Alerts { get; set; } = true;         // apps with a new message hop in the Dock and beside the window name
    public List<string> Muted { get; set; } = [];    // the targets of apps that may not do that
    public bool Welcomed { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public ModeState Now => Modes[Slim ? "slim" : Mode];
    /// <summary>Where the widgets are now. A slim desktop starts with the places they have otherwise and then keeps its own.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Dictionary<string, Place> Spots => !Slim ? Places : SlimPlaces ??= Places.ToDictionary(p => p.Key, p => new Place { Right = p.Value.Right, Order = p.Value.Order, Screen = p.Value.Screen });
    /// <summary>The clock can only be left out on a slim desktop.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Clock => !Slim || Now.On.GetValueOrDefault("clock");
    /// <summary>Whether there is anything the detail slider would change.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Dials => !Slim || Widget.Kinds.Any(k => Now.On.GetValueOrDefault(k.id));
    public int Level(string w) => Lock.TryGetValue(w, out var v) ? v : Now.Detail;
    /// <summary>Whether this large folder has its place on the desktop, even if it only comes out under the pointer.</summary>
    public bool Shows(Zone z) => Now.On.GetValueOrDefault(z.Key, true) && (Now.Folders == "auto" || Now.Folders == "show" && (Slim || Now.Detail >= 5));   // below 5 the slider reads "only the time"
    /// <summary>Whether it is a button in the top bar.</summary>
    public bool Tops(Zone z) => Now.On.GetValueOrDefault(z.Key, true) && Now.Folders == "top";
}

/// <summary>Settings file and the "something changed" signal every window listens to.</summary>
public static class Store
{
    public static readonly string Dir = PickDir();
    static readonly string FilePath = Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
    static DispatcherTimer? timer;
    public static Settings S { get; private set; } = new();
    public static event Action? Changed;

    // Portable: keep data next to the program; fall back to the user profile if that folder is read-only.
    static string PickDir()
    {
        var d = Path.Combine(AppContext.BaseDirectory, "data");
        try { Directory.CreateDirectory(d); var t = Path.Combine(d, ".w"); File.WriteAllText(t, ""); File.Delete(t); return d; }
        catch { d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Droplet"); Directory.CreateDirectory(d); return d; }
    }
    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)); if (s == null) return;
            var d = new Settings();
            foreach (var (k, v) in d.Modes) s.Modes.TryAdd(k, v);
            foreach (var (k, v) in d.Places) { s.Places.TryAdd(k, v); s.SlimPlaces?.TryAdd(k, v); }
            foreach (var m in s.Modes.Values) if (!Zones.Ways.Any(w => w.id == m.Folders)) m.Folders = "show"; if (!s.Modes.ContainsKey(s.Mode) || s.Mode == "slim") s.Mode = "work"; if (s.DockSide is not ("top" or "left" or "right")) s.DockSide = "bottom";
            // The program folder may have been moved together with its data.
            s.Zones ??= []; foreach (var z in s.Zones) { z.W = Math.Max(z.W, Zones.MinW); z.H = Math.Max(z.H, Zones.MinH); }
            foreach (var p in (s.Pins ?? []).Concat(s.Zones.SelectMany(z => z.Items))) if (Path.GetFileName(Path.GetDirectoryName(p.Target)) == "pins" && !File.Exists(p.Target)) p.Target = Path.Combine(Dir, "pins", Path.GetFileName(p.Target));
            S = s;
        }
        catch (Exception e) { Log.Write("settings", e); try { File.Copy(FilePath, FilePath + ".bad", true); } catch { } }
    }
    public static void Touch(bool notify = true)
    {
        if (notify) Changed?.Invoke();
        timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => { timer!.Stop(); Flush(); }, Dispatcher.CurrentDispatcher);
        timer.Stop(); timer.Start();
    }
    public static void Flush() => WriteJson("settings.json", S);
    public static void WriteJson<T>(string name, T v)
    {
        try { var p = Path.Combine(Dir, name); File.WriteAllText(p + ".tmp", JsonSerializer.Serialize(v, Json)); File.Move(p + ".tmp", p, true); }
        catch (Exception e) { Log.Write("save " + name, e); }
    }
    public static T? ReadJson<T>(string name)
    {
        try { var p = Path.Combine(Dir, name); return File.Exists(p) ? JsonSerializer.Deserialize<T>(File.ReadAllText(p)) : default; }
        catch (Exception e) { Log.Write("read " + name, e); return default; }
    }
}

public static class Log
{
    static readonly object gate = new();
    public static void Write(string what, Exception? e = null)
    {
        try
        {
            lock (gate)
            {
                var p = Path.Combine(Store.Dir, "log.txt");
                if (File.Exists(p) && new FileInfo(p).Length > 400_000) File.Delete(p);
                File.AppendAllText(p, $"{DateTime.Now:MM-dd HH:mm:ss} {what}{(e == null ? "" : $": {e.GetType().Name} {e.Message}\n{e.StackTrace}")}\n");
            }
        }
        catch { }
    }
}
