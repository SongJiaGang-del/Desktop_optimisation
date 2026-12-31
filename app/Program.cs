using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Droplet;

public static class Program
{
    static readonly string Own = Environment.GetCommandLineArgs().Contains("--dev") ? ".Dev" : "";   // a development copy keeps out of the way of the one in use
    public static readonly string Quit = @"Local\Droplet.Quit" + Own, ShowUp = @"Local\Droplet.Show" + Own, One = @"Local\Droplet.One" + Own;

    /// <summary>
    /// (none)          run the desktop
    /// --restore       close it and bring the Windows taskbar and icons back
    /// --safe          run without touching taskbar, icons or work area
    /// --guard PID     internal: wait for the main process and clean up after a crash
    /// --icons         internal: read icons for the main process
    /// </summary>
    [STAThread]
    public static int Main(string[] a)
    {
        if (a.Length == 2 && a[0] == "--guard") { try { using var p = Process.GetProcessById(int.Parse(a[1])); p.WaitForExit(); } catch (ArgumentException) { } Thread.Sleep(400); Shell.Restore(); return 0; }
        if (a.Length == 1 && a[0] == "--icons") return IconReader.Serve();
        if (a.Contains("--restore"))
        {
            if (EventWaitHandle.TryOpenExisting(Quit, out var q)) { q.Set(); for (int i = 0; i < 30 && Mutex.TryOpenExisting(One, out var m); i++) { m.Dispose(); Thread.Sleep(100); } }
            Shell.Restore(); return 0;
        }
        using var one = new Mutex(true, One, out bool first);
        if (!first) { if (EventWaitHandle.TryOpenExisting(ShowUp, out var s)) s.Set(); return 0; }
        Shell.Safe = a.Contains("--safe"); Dev.On = a.Contains("--dev"); return RunApp();
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static int RunApp() => new App().Run();
}
