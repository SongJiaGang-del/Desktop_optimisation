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
    public static DesktopLayer? Desk { get; private set; }
    static readonly List<TopBar> bars = []; static Dock? dock; static SearchWindow? search; static SettingsWindow? settings; static ToastWindow? toast;
    static HwndSource hub = null!; static uint shellMsg, taskbarMsg; static bool locked, quitting, gfxPending;
    readonly DispatcherTimer poll = new(DispatcherPriority.Render), pulse = new(DispatcherPriority.Background), rebuild = new(), refresh = new(); DateTime lively; int beats;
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

        Store.Changed += () => { foreach (var t in Themes.Values) t.Apply(); Relayout(); Loop.RedrawAll(); };
        SystemEvents.SessionSwitch += (_, x) => Dispatcher.BeginInvoke(() => { if (x.Reason == SessionSwitchReason.SessionLock) locked = true; else if (x.Reason == SessionSwitchReason.SessionUnlock) locked = false; Pulse(); });
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(() => Later(rebuild)); SystemEvents.UserPreferenceChanged += (_, x) => { if (x.Category == UserPreferenceCategory.Desktop) Dispatcher.BeginInvoke(() => { if (!quitting && Wall is { Still: true }) { Wall.UseStill(); Loop.RedrawAll(); } }); }; SystemEvents.PowerModeChanged += (_, x) => { if (x.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(() => { Later(rebuild); Weather.Pulse(true); }); };
        SessionEnding += (_, _) => Exit();
        rebuild.Interval = TimeSpan.FromMilliseconds(900); rebuild.Tick += (_, _) => { rebuild.Stop(); Rebuild(); }; refresh.Interval = TimeSpan.FromMilliseconds(120); refresh.Tick += (_, _) => { refresh.Stop(); Pulse(); };
        poll.Interval = TimeSpan.FromMilliseconds(50); poll.Tick += (_, _) => PollWall(); poll.Start(); pulse.Interval = TimeSpan.FromMilliseconds(500); pulse.Tick += (_, _) => Pulse(); pulse.Start();
        if (!Store.S.Welcomed) Dispatcher.BeginInvoke(() => { Store.S.Welcomed = true; Store.Touch(false); ShowSettings("system"); }, DispatcherPriority.ApplicationIdle);
    }
    void Listen(string name, Action a) { var h = new EventWaitHandle(false, EventResetMode.AutoReset, name); ThreadPool.RegisterWaitForSingleObject(h, (_, _) => Dispatcher.BeginInvoke(a), null, -1, false); }
    static void Later(DispatcherTimer t) { t.Stop(); t.Start(); }

    // ---- Windows ----
    static void Build()
    {
        Mons = Native.Monitors(); foreach (var m in Mons) if (!Themes.ContainsKey(m.Device)) Themes[m.Device] = new Theme();
        Wall?.Dispose(); Wall = new Wallpaper(Mons, Themes); Wall.Start(); for (int i = 0; i < 40 && !Wall.Poll() && !Wall.Failed; i++) Thread.Sleep(20); if (Wall.View == null) Wall.UseStill(); Dev.Mark("wallpaper");
        foreach (var m in Mons) Themes[m.Device].Apply();
        var main = Mons[0]; Desk = new DesktopLayer(main, Themes[main.Device]); Desk.Show(); Dev.Mark("desktop layer");
        foreach (var m in Mons) { var b = new TopBar(m, Themes[m.Device]); bars.Add(b); b.Show(); Dev.Mark("bar " + m.Device); }
        PlaceDock();
    }
    static void Teardown()
    {
        search?.Close(); settings?.Close(); toast?.Close(); search = null; settings = null; toast = null; foreach (var b in bars) b.Close(); bars.Clear(); dock?.Close(); Desk?.Close(); dock = null; Desk = null; Themes.Clear();   // old windows listen to old themes; dropping both lets them be freed
    }
    static void Rebuild() { if (quitting) return; try { Teardown(); if (gfxPending) { gfxPending = false; Gfx.Init(); } Build(); Shell.Apply(); Current.Dispatcher.BeginInvoke(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Gfx.Ctx.Flush(); }, DispatcherPriority.ApplicationIdle); } catch (Exception e) { Log.Write("rebuild", e); Later(Me.rebuild); } }
    public static void GraphicsFailed() { if (gfxPending) return; gfxPending = true; Later(Me.rebuild); }
    static void Relayout() { Desk?.Arrange(); foreach (var b in bars) b.Arrange(); }
    public static new void Exit()
    {
        if (quitting) return; quitting = true; Store.Flush(); Tray.Hide(); try { Teardown(); } catch (Exception e) { Log.Write("close", e); }
        if (!Shell.Safe) Shell.Restore(); Wall?.Dispose(); Current.Shutdown();
    }

    // ---- Heartbeat ----
    void PollWall()
    {
        if (Wall == null || Resting) return; if (Wall.Poll()) { lively = DateTime.Now; Loop.RedrawAll(); }
        // Follow a moving wallpaper closely, check a still one rarely.
        bool moving = (DateTime.Now - lively).TotalSeconds < 2; int ms = !Full ? 2000 : Desk?.Scene.Paused == true ? 1000 : moving ? (Store.S.Perf == "fx" ? 33 : 66) : 400; if (poll.Interval.TotalMilliseconds != ms) poll.Interval = TimeSpan.FromMilliseconds(ms);
    }
    void Pulse()
    {
        try
        {
            WinList.Update(); bool all = true; Native.SHQueryUserNotificationState(out var q);
            foreach (var b in bars) { bool f = q is 3 or 4 && b.Mon.Primary || WinList.FullScreen(b.Mon); b.Conceal(f); all &= f; if (b.Mon.Primary) dock?.Conceal(f); }
            bool rest = locked || all; if (rest != Resting) { Resting = rest; if (rest) Wall?.Stop(); else { Wall?.Start(); Loop.RedrawAll(); } } else if (!rest && Wall is { Running: false } && beats % 10 == 0) Wall.Start();
            Desk?.SetPaused(!Dev.On && (rest || WinList.Covered(Desk.Mon))); dock?.Look(); Shell.Keep(); search?.Check(); if (beats % 2 == 0) { foreach (var b in bars) b.Verify(); dock?.Verify(); } if (beats++ % 10 == 0) Weather.Pulse();
        }
        catch (Exception e) { Log.Write("pulse", e); }
    }
    nint Proc(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == shellMsg) Later(refresh);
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
        for (int i = 1; i < 5; i++) Native.UnregisterHotKey(hub.Handle, i); var k = HotkeyChoices.FirstOrDefault(x => x.key == Store.S.Hotkey); if (k.key == null) k = HotkeyChoices[0]; if (k.vk == 0) { HotkeyOk = true; return; }
        HotkeyOk = Native.RegisterHotKey(hub.Handle, 1, k.mod | 0x4000, k.vk); for (uint i = 0; i < 3; i++) Native.RegisterHotKey(hub.Handle, 2 + (int)i, 3 | 0x4000, 0x31 + i);
    }
    static void Hot(int id) { if (id == 1) ToggleSearch(); else SetMode(Modes.All[id - 2].id); }
    /// <summary>The menu behind the drop in the top bar and the tray icon. Leaving is always one of its entries.</summary>
    public static void MainMenu(bool above, RECT? anchor)
    {
        var t = Themes[Mons[0].Device]; MenuWindow.Show(t, [("search", "搜索", () => ToggleSearch()), .. Modes.All.Where(m => m.id != Store.S.Mode).Select(m => (m.icon, $"切换到{m.name}模式", (Action)(() => SetMode(m.id)))), ("gear", "设置", () => ShowSettings()), ("task", "任务管理器", () => Apps.Open("taskmgr.exe")), ("exit", "还原并退出", Exit)], above, anchor, key: "main");
    }
    public static void SetMode(string m) { Store.S.Mode = m; Store.Touch(); }
    public static void SetDetail(int d) { Store.S.Now.Detail = Math.Clamp(d, 0, 100); Store.Touch(); }
    /// <param name="desk">Start with everything that is on the desktop instead of the pinned apps.</param>
    public static void ToggleSearch(bool desk = false)
    {
        if (search is { IsVisible: true }) { bool same = search.Desk == desk; search.Dismiss(); if (same) return; } if (search == null) { var m = Mons[0]; search = new SearchWindow(m, Themes[m.Device]); } search.Open(desk);
    }
    /// <summary>The search window as a picker: what is chosen goes into the large folder, and choosing it again takes it out.</summary>
    public static void PickFor(Zone z) { if (search is { IsVisible: true }) search.Dismiss(); if (search == null) { var m = Mons[0]; search = new SearchWindow(m, Themes[m.Device]); } search.Open(true, z); }
    internal static string DevState() => $"hotkey ok {HotkeyOk}; tray {Tray.Shown}; resting {Resting}; capture {Wall?.Running} ({Wall?.DevState}); desktop paused {Desk?.Scene.Paused}; bars hidden {string.Join(",", bars.Select(b => b.Concealed))}; dock hidden {dock?.Concealed}; windows {Current.Windows.Count}";
    internal static string DevDock() => dock!.DevList();
    internal static void DevRebuild() => Rebuild();
    internal static void DevWheel(int d) => bars[0].DevWheel(d);
    internal static void DevVolume() => bars[0].VolumeMenu();
    internal static void DevTime() => bars[0].TimeMenu();
    internal static void DevWindows() => bars[0].ListWindows();
    internal static void DevHover(string v) { if (v == "mid") bars[0].DevOpen(); else dock?.DevPoint(v); }
    internal static string DevPick(string q) => search!.DevPick(q);
    internal static void DevSearch(string q) { if (search is not { IsVisible: true }) ToggleSearch(); search!.Type(q); }
    public static void ShowSettings(string? tab = null, bool toggle = false)
    {
        if (toggle && settings is { IsVisible: true }) { settings.Dismiss(); return; } if (settings == null) { var m = Mons[0]; settings = new SettingsWindow(m, Themes[m.Device]); } settings.Open(tab);
    }
    public static void Toast(string s) => Current?.Dispatcher.BeginInvoke(() => { if (quitting || Mons.Count == 0) return; toast ??= new ToastWindow(Mons[0], Themes[Mons[0].Device]); toast.Say(s); });
    /// <summary>Builds the Dock for the chosen side.</summary>
    public static void PlaceDock() { dock?.Close(); dock = new Dock(Mons[0], Themes[Mons[0].Device]); dock.Show(); foreach (var b in bars) b.Raise(); DockMoved(); }
    /// <summary>The Dock takes up a different part of the screen now; the desktop makes room.</summary>
    public static void DockMoved() { Desk?.Arrange(); toast?.Close(); toast = null; }
    public static void DockChanged() => dock?.Rebuild();
    public static void DockResized() => dock?.Resize();
}

public static class Modes
{
    public static readonly (string id, string name, string icon)[] All = [("work", "工作", "work"), ("focus", "专注", "focus"), ("fun", "娱乐", "fun")];
    public static (string id, string name, string icon) Now => All.First(m => m.id == Store.S.Mode);
    public static string Word(int d) => d < 5 ? "只看时间" : d < 30 ? "少量" : d < 56 ? "适中" : d < 84 ? "丰富" : "全部细节";
}
