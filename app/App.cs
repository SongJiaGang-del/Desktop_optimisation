using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Droplet;

/// <summary>Owns the monitors, the wallpaper copy and all windows, and reacts to what Windows does around them.</summary>
public sealed class App : Application
{
    public static Wallpaper? Wall { get; private set; }
    public static List<Monitor> Mons { get; private set; } = [];
    public static readonly Dictionary<string, Theme> Themes = [];
    public static bool Full => Store.S.Perf == "fx" || (Store.S.Perf == "auto" && SystemStats.OnAc);
    /// <summary>Nothing of ours can be seen: locked, or full-screen everywhere.</summary>
    public static bool Resting { get; private set; }
    /// <summary>The desktop layer of the main monitor. The others only have one while there is something on it.</summary>
    public static DesktopLayer? Desk { get; private set; }
    static readonly Dictionary<nint, DesktopLayer> sides = []; static IEnumerable<DesktopLayer> Layers => Desk == null ? [] : [Desk, .. sides.Values];
    static readonly List<TopBar> bars = []; static readonly List<Dock> docks = []; static SearchWindow? search; static SettingsWindow? settings; static ToastWindow? toast;
    static HwndSource hub = null!; static uint shellMsg, taskbarMsg; static bool locked, quitting, gfxPending;
    readonly DispatcherTimer pulse = new(DispatcherPriority.Background), rebuild = new(), refresh = new(), warm = new(DispatcherPriority.ApplicationIdle), tidy = new(DispatcherPriority.ApplicationIdle), eye = new(DispatcherPriority.Background); int beats; static bool spare;
    public static nint Hub => hub.Handle; static App Me => (App)Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e); ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, x) => { Log.Write("ui", x.Exception); x.Handled = true; }; AppDomain.CurrentDomain.UnhandledException += (_, x) => Log.Write("fatal", x.ExceptionObject as Exception); TaskScheduler.UnobservedTaskException += (_, x) => { Log.Write("task", x.Exception); x.SetObserved(); };
        Dev.Mark("start"); Store.Load(); Gfx.Init(); Dev.Mark("gfx");
        hub = new HwndSource(new HwndSourceParameters("Droplet.Hub") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 }); hub.AddHook(Proc);
        shellMsg = Native.RegisterWindowMessage("SHELLHOOK"); taskbarMsg = Native.RegisterWindowMessage("TaskbarCreated"); Native.RegisterShellHookWindow(hub.Handle);
        if (!Shell.Safe) { try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--guard {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true })?.Dispose(); } catch (Exception x) { Log.Write("guard", x); Shell.Safe = true; } }
        Listen(Program.Quit, Exit); Listen(Program.ShowUp, () => ShowSettings()); if (Dev.On) Listen(Dev.Signal, Dev.Run);
        Apps.Start(); SystemStats.Start(); Media.Start(); Sound.Start(); Weather.Start(); Todos.Start(); WinList.Update(); Dev.Mark("services");
        Build(); Shell.Apply(); Shell.Gate.Set(); Tray.Show(); Hotkeys(); Dev.Mark("shell applied");

        Store.Changed += () => { foreach (var t in Themes.Values) t.Apply(); Watch(); Relayout(); Loop.RedrawAll(); };
        SystemEvents.SessionSwitch += (_, x) => Dispatcher.BeginInvoke(() => { if (x.Reason == SessionSwitchReason.SessionLock) locked = true; else if (x.Reason == SessionSwitchReason.SessionUnlock) locked = false; Pulse(); });
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(() => Later(rebuild)); SystemEvents.UserPreferenceChanged += (_, x) => { if (x.Category == UserPreferenceCategory.Desktop) Dispatcher.BeginInvoke(() => { if (!quitting && Wall is { Still: true }) { Wall.UseStill(); Loop.RedrawAll(); } }); }; SystemEvents.PowerModeChanged += (_, x) => { if (x.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(() => { Later(rebuild); Weather.Pulse(true); }); };
        SessionEnding += (_, _) => Exit();
        rebuild.Interval = TimeSpan.FromMilliseconds(900); rebuild.Tick += (_, _) => { rebuild.Stop(); Rebuild(); }; refresh.Interval = TimeSpan.FromMilliseconds(120); refresh.Tick += (_, _) => { refresh.Stop(); Pulse(); };
        tidy.Interval = TimeSpan.FromMilliseconds(2500); tidy.Tick += (_, _) => { if (Loop.Busy || search is { Up: true } || settings is { Up: true }) return; tidy.Stop(); var t = Stopwatch.GetTimestamp(); GC.Collect(2, GCCollectionMode.Aggressive, true, true); Native.Trim(); Loop.Sleep(); if (spare) { spare = false; Gfx.Trim(); } Dev.Mark($"tidied in {Stopwatch.GetElapsedTime(t).TotalMilliseconds:F0} ms"); };
        pulse.Interval = TimeSpan.FromMilliseconds(500); pulse.Tick += (_, _) => Pulse(false); pulse.Start(); eye.Interval = TimeSpan.FromMilliseconds(120); eye.Tick += (_, _) => Eye(); eye.Start();
        warm.Interval = TimeSpan.FromSeconds(4); warm.Tick += (_, _) => { if (Resting || Current.Windows.OfType<Window>().Any(w => w.IsActive)) return; if (search == null) (search = new SearchWindow(Mons[0], Over(Mons[0]))).Prepare(); else { warm.Stop(); if (settings == null) (settings = new SettingsWindow(Mons[0], Over(Mons[0]))).Prepare(); Tidy(); } }; warm.Start();
        if (!Store.S.Welcomed) Dispatcher.BeginInvoke(() => { Store.S.Welcomed = true; Store.Touch(false); ShowSettings("system"); }, DispatcherPriority.ApplicationIdle);
    }
    void Listen(string name, Action a) { var h = new EventWaitHandle(false, EventResetMode.AutoReset, name); ThreadPool.RegisterWaitForSingleObject(h, (_, _) => Dispatcher.BeginInvoke(a), null, -1, false); }
    static void Later(DispatcherTimer t) { t.Stop(); t.Start(); }
    /// <summary>Gives back what was only needed for a moment. Takes a few milliseconds, so it waits until nothing moves and no window is open.</summary>
    public static void Tidy() { if (!quitting) Later(Me.tidy); }

    // ---- Windows ----
    static void Build()
    {
        Mons = Native.Monitors(); foreach (var m in Mons) if (!Themes.ContainsKey(m.Device)) Themes[m.Device] = new Theme();
        Wall?.Dispose(); Wall = new Wallpaper(Mons, Themes); Wall.Start(); if (!Wall.Wait(800)) Wall.UseStill(); Dev.Mark("wallpaper");
        foreach (var m in Mons) Themes[m.Device].Apply();
        var main = Mons[0]; Desk = new DesktopLayer(main, Themes[main.Device]); Desk.Show(); Sides(); Dev.Mark("desktop layer");
        foreach (var m in Mons) { var b = new TopBar(m, Over(m)); bars.Add(b); b.Show(); Dev.Mark("bar " + m.Device); }
        PlaceDock(); Watch();
    }
    /// <summary>Colours for a window that floats above apps.</summary>
    internal static Theme Over(Monitor m, RECT? at = null) => new(Themes[m.Device], at is { } r ? Light(m, r) : null);
    /// <summary>How bright it is on this part of the screen, if that is known and matters.</summary>
    public static double? Light(Monitor m, RECT r) => Real && screens.TryGetValue(m.Handle, out var v) && v is { Running: true, Known: true } ? v.Light(r) : null;
    static void Teardown()
    {
        foreach (var v in screens.Values) v.Dispose(); screens.Clear();         search?.Close(); settings?.Close(); toast?.Close(); search = null; settings = null; toast = null; foreach (var b in bars) b.Close(); bars.Clear(); foreach (var k in docks) k.Close(); docks.Clear(); foreach (var d in sides.Values) d.Close(); sides.Clear(); Desk?.Close(); Desk = null; Themes.Clear();   // old windows listen to old themes; dropping both lets them be freed
    }
    static void Rebuild() { if (quitting) return; try { Teardown(); if (gfxPending) { gfxPending = false; Gfx.Init(); } Build(); Shell.Apply(); Current.Dispatcher.BeginInvoke(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Gfx.Ctx.Flush(); }, DispatcherPriority.ApplicationIdle); } catch (Exception e) { Log.Write("rebuild", e); Later(Me.rebuild); } }
    public static void GraphicsFailed() { if (gfxPending) return; gfxPending = true; Later(Me.rebuild); }
    static void Relayout() { Sides(); foreach (var d in Layers.ToList()) d.Arrange(); foreach (var b in bars) b.Arrange(); DockResized(); }

    // ---- What is on which screen ----
    /// <summary>The monitor something was put on. While that one is not there, it is shown on the main one.</summary>
    public static Monitor Home(string? screen) => Mons.FirstOrDefault(m => m.Id == screen) ?? Mons[0];
    /// <summary>How the settings remember a monitor.</summary>
    public static string? Mark(Monitor m) => m.Primary ? null : m.Id;
    static string Called(Monitor m) => m.Primary ? "主屏" : Mons.Count == 2 ? "副屏" : $"副屏 {Mons.IndexOf(m)}";
    /// <summary>Menu entries that send something from this monitor to another one.</summary>
    public static IEnumerable<(string, string, Action)> Moves(Monitor from, Action<string?> put) => Mons.Where(m => m != from).Select(m => ("window", $"移到{Called(m)}", (Action)(() => { put(Mark(m)); Store.Touch(); })));
    /// <summary>The desktop layer of this monitor, made if there is none yet.</summary>
    public static DesktopLayer Layer(Monitor m) { if (m.Primary) return Desk!; if (!sides.TryGetValue(m.Handle, out var d)) { var t = Stopwatch.GetTimestamp(); sides[m.Handle] = d = new DesktopLayer(m, Themes[m.Device]); d.Show(); Dev.Mark($"layer for {m.Device} in {Stopwatch.GetElapsedTime(t).TotalMilliseconds:F0} ms"); } return d; }
    public static ZoneBoard? Board(Monitor m) => m.Primary ? Desk?.Zones : sides.GetValueOrDefault(m.Handle)?.Zones;
    static bool Used(Monitor m) => Store.S.Spots.Values.Any(p => Home(p.Screen) == m) || Store.S.Zones.Any(z => Home(z.Screen) == m);
    static void Sides() { foreach (var m in Mons) if (!m.Primary && Used(m)) Layer(m); }
    /// <summary>Closes the layers that have become empty, once their glass is gone.</summary>
    static void Clear() { if (Haul.Now != null) return; foreach (var (h, d) in sides.ToList()) if (!Used(d.Mon) && !d.Scene.Awake) { sides.Remove(h); d.Close(); spare = true; Tidy(); } }
    /// <summary>The monitor under the pointer, and where on it, in its own units. Null between monitors.</summary>
    public static (Monitor on, Point at)? Pointer() { Native.GetCursorPos(out var p); return Mons.FirstOrDefault(m => p.X >= m.Bounds.L && p.X < m.Bounds.R && p.Y >= m.Bounds.T && p.Y < m.Bounds.B) is { } m ? (m, new Point((p.X - m.Bounds.L) / m.Scale, (p.Y - m.Bounds.T) / m.Scale)) : null; }
    public static new void Exit()
    {
        if (quitting) return; quitting = true; Store.Flush(); Tray.Hide(); try { Teardown(); } catch (Exception e) { Log.Write("close", e); }
        if (!Shell.Safe) Shell.Restore(); Wall?.Dispose(); Current.Shutdown();
    }

    // ---- Heartbeat ----
    static readonly Dictionary<nint, ScreenView> screens = []; static bool refused; static bool? shown;
    /// <summary>Whether floating glass shows the windows below it instead of the wallpaper. Not on battery, because it takes a copy of the screen whenever something changes, and not over Remote Desktop, where every change would have to travel.</summary>
    public static bool Real => Store.S.Behind == "real" && Full && !refused && !SystemParameters.IsRemoteSession;
    public static Picture? Behind(Monitor m) => Real && screens.TryGetValue(m.Handle, out var v) && v is { Running: true, Pic.Current: true } ? v.Pic : Wall?.Pic;
    public static void Renew(Picture p, GlassScene s) { if (Wall?.Pic == p) Wall.Renew(s); else foreach (var v in screens.Values) if (v.Pic == p) v.Renew(); }
    /// <summary>Leaves a window out of the copy of the screen that the glass shows: it must not see itself. Screenshots are not affected.</summary>
    public static void Veil(nint h)
    {
        if (h == 0 || Native.Unseen(h, Real) || !Real) return; refused = true; Log.Write("this version of Windows cannot leave windows out of the copy of the screen; glass shows the wallpaper"); Current.Dispatcher.BeginInvoke(Watch);
    }
    /// <summary>Captures what is needed right now, as often as wanted.</summary>
    static void Watch()
    {
        if (Wall == null) return; double every = 1000.0 / Math.Clamp(Store.S.Rate, 5, 120); Wall.Every = !Full ? 2000 : Desk != null && Layers.All(d => d.Scene.Paused) ? 1000 : every;
        if (shown != Real) { shown = Real; foreach (var w in Current.Windows.OfType<SceneWindow>()) w.Veil(); if (!Real) { Loop.Below(null); if (screens.Count > 0) { foreach (var v in screens.Values) v.Dispose(); screens.Clear(); Loop.RedrawAll(); spare = true; Tidy(); } } }
        foreach (var b in bars) b.Scene.Slow = WinList.Covered(b.Mon); foreach (var k in docks) k.Scene.Slow = WinList.Covered(k.Mon);
        foreach (var m in Mons)
        {
            bool need = Real && !Resting && bars.Any(b => b.Mon == m && !b.Concealed); if (!screens.TryGetValue(m.Handle, out var v)) { if (!need) continue; screens[m.Handle] = v = new ScreenView(m); } v.Every = every;
            if (need && !v.Running) v.Start(); else if (!need && v.Running) { v.Stop(); Loop.RedrawAll(); }
        }
    }
    bool unused; long since;
    /// <summary>While windows cover the desktop and floating glass shows those, nobody sees the wallpaper. After a while its capture ends, which
    /// frees over 100 MB of graphics memory. An open desktop always keeps it, because all colours are taken from the wallpaper.</summary>
    void Use(bool rest)
    {
        if (Wall == null || rest) { unused = false; since = 0; return; }
        if (Desk == null || Layers.Any(d => !d.Scene.Paused) || Loop.Shown(Wall.Pic)) { since = 0; if (unused) { unused = false; Wall.Start(); } } else if (since == 0) since = Environment.TickCount64; else if (!unused && Wall is { Running: true, Pic.Current: true } && Environment.TickCount64 - since > 10_000) { unused = true; Wall.Stop(); spare = true; Tidy(); }
    }
    nint front; RECT frame; long looked; int quiet;
    /// <summary>
    /// Sees at once when another window comes to the front, or the one there moves or changes its size, so the Dock leaves as a window arrives
    /// and not a second later. Costs next to nothing, unlike a look at all windows.
    /// </summary>
    void Eye()
    {
        var f = Native.GetForegroundWindow(); if (Native.DwmGetFrame(f, 9, out var r, 16) != 0 || (f == front && r.Equals(frame))) return;
        bool moved = f == front && r.W == frame.W && r.H == frame.H; front = f; frame = r; if (!moved || docks.Any(k => k.Dodges)) Pulse();   // where it is only matters to a Dock that makes way
    }
    /// <param name="look">Look at all windows now, not only when one of them has changed or the last time is a second ago.</param>
    void Pulse(bool look = true)
    {
        try
        {
            if (look || Environment.TickCount64 - looked > 900 || WinList.Stale()) { looked = Environment.TickCount64; WinList.Update(); Native.SHQueryUserNotificationState(out quiet); } bool all = true; int q = quiet;
            foreach (var b in bars) { bool f = q is 3 or 4 && b.Mon.Primary || WinList.FullScreen(b.Mon); b.Conceal(f); all &= f; foreach (var k in docks) if (k.Mon == b.Mon) k.Conceal(f); }
            bool rest = locked || all; if (rest != Resting) { Resting = rest; if (rest) Wall?.Stop(); else { Wall?.Start(); Loop.RedrawAll(); } } else if (!rest && !unused && Wall is { Running: false } && beats % 10 == 0) Wall.Start();
            foreach (var d in Layers) d.SetPaused(!Dev.On && (rest || WinList.Covered(d.Mon))); Clear(); Watch(); Alerts.Look(); DockLook(); Loop.Pay(); Use(rest); Shell.Keep(); search?.Check(); if (beats % 2 == 0) { foreach (var b in bars) b.Verify(); foreach (var k in docks) k.Verify(); } if (beats++ % 10 == 0) Weather.Pulse();
        }
        catch (Exception e) { Log.Write("pulse", e); }
    }
    nint Proc(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == shellMsg) { if ((int)w == 0x8006) Alerts.Raise(l); else Later(refresh); }   // a window flashes; or windows came, went or changed
        else if (msg == taskbarMsg) { Shell.ExplorerRestarted(); Tray.Show(); Later(rebuild); }
        else if (msg == Tray.Message) { handled = true; Tray.On((int)(l & 0xFFFF)); }
        else if (msg == 0x312) { handled = true; Hot((int)w); }
        else if (msg == 0x4A && Everything.OnCopyData(l)) { handled = true; return 1; }
        return 0;
    }

    // ---- Shortcuts ----
    public static bool HotkeyOk { get; private set; } = true;
    public static readonly (string key, uint mod, uint vk)[] HotkeyChoices = [("Alt+Space", 1, 0x20), ("Ctrl+Alt+Space", 3, 0x20), ("Win+`", 8, 0xC0), ("Off", 0, 0)];
    public static void Hotkeys()
    {
        for (int i = 1; i < 6; i++) Native.UnregisterHotKey(hub.Handle, i); var k = HotkeyChoices.FirstOrDefault(x => x.key == Store.S.Hotkey); if (k.key == null) k = HotkeyChoices[0]; if (k.vk == 0) { HotkeyOk = true; return; }
        HotkeyOk = Native.RegisterHotKey(hub.Handle, 1, k.mod | 0x4000, k.vk); for (uint i = 0; i < 4; i++) Native.RegisterHotKey(hub.Handle, 2 + (int)i, 3 | 0x4000, 0x31 + i);
    }
    static void Hot(int id) { if (id == 1) ToggleSearch(); else SetMode(Modes.Choices[id - 2].id); }
    /// <summary>The menu behind the drop in the top bar and the tray icon. Leaving is always one of its entries.</summary>
    public static void MainMenu(bool above, RECT? anchor)
    {
        var t = Themes[Mons[0].Device]; MenuWindow.Show(t, [("search", "搜索", () => ToggleSearch()), .. Modes.Choices.Where(m => m.id != Modes.Current).Select(m => (m.icon, $"切换到{m.name}模式", (Action)(() => SetMode(m.id)))), ("gear", "设置", () => ShowSettings()), ("task", "任务管理器", () => Apps.Open("taskmgr.exe")), ("exit", "还原并退出", Exit)], above, anchor, key: "main");
    }
    public static void SetSlimGap(int v) { Store.S.SlimGap = v; Store.Touch(false); foreach (var k in docks) k.Lift(); }
    public static void SetSlimDock(bool v) { Store.S.SlimDock = v; Store.Touch(); DockLook(); }
    /// <summary>"slim" lies on top of the other modes: it hides what they show, and they are found again as they were.</summary>
    public static void SetMode(string m) { if (m == "slim") Store.S.Slim = true; else { Store.S.Slim = false; Store.S.Mode = m; } Store.Touch(); DockLook(); }
    /// <summary>What the large folders do in this mode; see Zones.Ways.</summary>
    public static void SetFolders(string way) { Store.S.Now.Folders = way; Store.Touch(); }
    public static void SetDetail(int d) { Store.S.Now.Detail = Math.Clamp(d, 0, 100); Store.Touch(); }
    /// <param name="desk">Start with everything that is on the desktop instead of the pinned apps.</param>
    /// <param name="on">The monitor to open it on; the main one if not given.</param>
    public static void ToggleSearch(bool desk = false, Monitor? on = null)
    {
        if (search is { Up: true }) { bool same = search.Desk == desk && (on == null || search.Mon == on); search.Dismiss(); if (same) return; } Finder(on ?? Mons[0]).Open(desk);
    }
    static SearchWindow Finder(Monitor m) { if (search != null && search.Mon != m) { search.Close(); search = null; } return search ??= new SearchWindow(m, Over(m)); }
    /// <summary>The large folder that things are being chosen for right now.</summary>
    public static Zone? Picking => search is { Up: true } s ? s.Into : null;
    /// <summary>The search window as a picker: what is chosen goes into the large folder, and choosing it again takes it out.</summary>
    public static void PickFor(Zone z) { if (search is { Up: true }) search.Dismiss(); Finder(Home(z.Screen)).Open(true, z); }
    internal static string DevState() => $"hotkey ok {HotkeyOk}; tray {Tray.Shown}; resting {Resting}; wallpaper ({Wall?.DevState}, still {Wall?.Still}); real {Real} {string.Join(" ", screens.Values.Select(v => $"({v.DevState})"))}; desktop paused {Desk?.Scene.Paused}; bars hidden {string.Join(",", bars.Select(b => b.Concealed))}; docks hidden {string.Join(",", docks.Select(k => k.Concealed))}; windows {Current.Windows.Count}";
    internal static string DevLayers() => string.Join("\n", Layers.Select(d => $"screen {Mons.IndexOf(d.Mon)} {d.DevList()}"));
    internal static string DevAlerts(string v) { if (Alerts.Waiting.FirstOrDefault() is { } a) { if (v == "drop") Alerts.Drop(a); if (v == "mute") Alerts.Mute(a); } return $"waiting [{string.Join(", ", Alerts.Waiting.Select(x => x.Name))}]; {bars[0].DevCalls(v)}; {string.Join("; ", docks.Select(k => k.DevCalls()))}; muted {Store.S.Muted.Count}"; }
    internal static string DevDock() => string.Join("\n", docks.Select(k => k.DevList()));
    internal static void DevPress(string v) => bars[0].DevPress(v);
    internal static string DevBar() => bars[0].DevMid() + $", slim {Store.S.Slim}, keeps dock {Store.S.SlimDock}, menus {Current.Windows.OfType<MenuWindow>().Count(w => w.Up)}";
    internal static string DevChips() => string.Join("\n", bars.Select(b => b.DevChips()));
    internal static void DevClose() { MenuWindow.Dismiss(); search?.Dismiss(); settings?.Dismiss(); }
    internal static void DevRebuild() => Rebuild();
    internal static void DevWheel(int d) => bars[0].DevWheel(d);
    internal static void DevVolume() => bars[0].VolumeMenu();
    internal static void DevTime() => bars[0].TimeMenu();
    internal static void DevWindows() => bars[0].ListWindows();
    internal static void DevTray() => bars[0].TrayMenu();
    internal static void DevHover(string v) { if (v == "mid") bars[0].DevOpen(); else if (v.Split(':') is [var n, var icon]) docks[int.Parse(n)].DevPoint(icon); else docks[0].DevPoint(v); }
    internal static string DevPick(string q) => search!.DevPick(q);
    internal static void DevSearch(string q) { if (search is not { Up: true }) ToggleSearch(); search!.Type(q); }
    public static void ShowSettings(string? tab = null, bool toggle = false)
    {
        if (toggle && settings is { Up: true }) { settings.Dismiss(); return; } if (settings == null) { settings = new SettingsWindow(Mons[0], Over(Mons[0])); } settings.Open(tab);
    }
    public static void Toast(string s) => Current?.Dispatcher.BeginInvoke(() => { if (quitting || Mons.Count == 0) return; toast ??= new ToastWindow(Mons[0], Over(Mons[0])); toast.Say(s); });
    /// <summary>Builds the Docks for the chosen side: one for the main monitor, and one for each of the others if wanted.</summary>
    public static void PlaceDock()
    {
        foreach (var k in docks) k.Close(); docks.Clear(); foreach (var m in Mons) if (m.Primary || Store.S.DockAll) { var k = new Dock(m, Over(m)); docks.Add(k); k.Show(); } Dock.Only(docks); foreach (var b in bars) b.Raise(); DockMoved();
    }
    static void DockLook() { foreach (var k in docks) k.Look(); }
    /// <summary>The Dock takes up a different part of the screen now; the desktop makes room.</summary>
    public static void DockMoved() { foreach (var d in Layers.ToList()) d.Arrange(); toast?.Close(); toast = null; }
    public static void DockChanged() { foreach (var k in docks) k.Rebuild(); }
    public static void DockResized() { foreach (var k in docks) k.Resize(); }
}

public static class Modes
{
    public static readonly (string id, string name, string icon)[] All = [("work", "工作", "work"), ("focus", "专注", "focus"), ("fun", "娱乐", "fun")];
    /// <summary>What can be chosen. The slim desktop is chosen like a mode, but lies on top of the one before.</summary>
    public static readonly (string id, string name, string icon)[] Choices = [.. All, ("slim", "精简", "slim")];
    public static string Current => Store.S.Slim ? "slim" : Store.S.Mode;
    public static (string id, string name, string icon) Now => Choices.First(m => m.id == Current);
    public static string Word(int d) => d < 5 ? Store.S.Slim ? "最少" : "只看时间" : d < 30 ? "少量" : d < 56 ? "适中" : d < 84 ? "丰富" : "全部细节";
}
