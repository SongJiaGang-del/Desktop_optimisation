using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Droplet;

/// <summary>
/// Reads icons in a small process of its own. To make them, Windows loads its icon components into the program that asks and never lets go of
/// them again; that cost several times as much memory as the icons themselves. One process always stands by, because starting it takes half a
/// second and a new icon should not have to wait. After a number of icons a fresh one takes its place.
/// </summary>
public static class IconReader
{
    const int Quiet = 2500, Limit = 20_000, Many = 40, Few = 12;   // ms without a request; ms for one icon; icons after which a process is replaced while busy, and when it is quiet
    static readonly object gate = new(); static Worker? now; static Task<Worker?>? next; static readonly Timer clock = new(_ => Settle());

    /// <summary>The work of the small process: answers until the program that started it closes the line or is gone.</summary>
    public static int Serve()
    {
        using var r = new BinaryReader(Console.OpenStandardInput()); using var w = new BinaryWriter(new BufferedStream(Console.OpenStandardOutput(), 1 << 18));
        try
        {
            while (true)
            {
                int px = r.ReadInt32(); var b = Native.ShellIcon(r.ReadString(), px, out int x, out int y); if (b == null) x = y = 0;
                w.Write(x); w.Write(y); if (b != null) w.Write(b); w.Flush();
            }
        }
        catch (IOException) { return 0; }   // the end of the line is one as well
    }

    sealed class Worker : IDisposable
    {
        readonly Process p; readonly BinaryWriter to; readonly BinaryReader from; readonly Timer limit; public int Served; public volatile bool Late;
        public Worker()
        {
            p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--icons") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("no process");
            to = new(p.StandardInput.BaseStream); from = new(p.StandardOutput.BaseStream); limit = new(_ => { Late = true; Try(() => p.Kill()); }); Try(() => p.PriorityClass = ProcessPriorityClass.BelowNormal);
        }
        public byte[]? Ask(string target, int px, out int w, out int h)
        {
            Late = false; limit.Change(Limit, Timeout.Infinite);
            try { to.Write(px); to.Write(target); to.Flush(); w = from.ReadInt32(); h = from.ReadInt32(); if (w == 0) return null; var b = from.ReadBytes(w * h * 4); return b.Length == w * h * 4 ? b : throw new EndOfStreamException(); }
            finally { limit.Change(Timeout.Infinite, Timeout.Infinite); Served++; }
        }
        static void Try(Action a) { try { a(); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { } }
        /// <summary>Closing the line is what ends the process.</summary>
        public void Dispose() { limit.Dispose(); try { to.Dispose(); from.Dispose(); } catch (IOException) { } p.Dispose(); }
    }

    /// <summary>A process that has already loaded what it needs, by reading an icon of each kind.</summary>
    static Worker? Fresh()
    {
        Worker? w = null;
        try { w = new Worker(); foreach (var t in new[] { @"shell:AppsFolder\Microsoft.Windows.Explorer", Environment.ProcessPath! }) w.Ask(t, 256, out _, out _); w.Served = 0; return w; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException) { Log.Write("icon process", e); w?.Dispose(); return null; }
    }
    /// <summary>Gets the first one ready before anybody asks.</summary>
    public static void Prepare() { lock (gate) now ??= Fresh(); }

    /// <summary>The icon as BGRA pixels, or null if there is none.</summary>
    public static byte[]? Read(string target, int px, out int w, out int h)
    {
        lock (gate)
        {
            // An icon that makes the process fail gets a second chance, but never one in this program, which it could take down as well.
            for (int i = 0; i < 2; i++)
            {
                if ((now ??= Fresh()) is not { } one) return Native.ShellIcon(target, px, out w, out h);   // processes cannot be started here
                try { return one.Ask(target, px, out w, out h); }
                catch (IOException e) { Log.Write($"icon of {target}{(one.Late ? " took too long" : "")}", e); one.Dispose(); now = null; if (one.Late) break; }
                finally { Swap(); if (next == null && now?.Served >= Many) next = Task.Run(Fresh); clock.Change(Quiet, Timeout.Infinite); }
            }
            w = h = 0; return null;
        }
    }
    /// <summary>The fresh process takes over as soon as it is ready.</summary>
    static void Swap() { if (next is not { IsCompleted: true } t) return; next = null; if (t.Result is { } f) { now?.Dispose(); now = f; } else if (now != null) now.Served = 0; }
    /// <summary>Nothing was asked for a while: one that has grown is replaced, and what the icons left behind is given back.</summary>
    static void Settle()
    {
        if (!System.Threading.Monitor.TryEnter(gate)) return;   // busy again, which sets the clock again
        try { Swap(); if (next == null && now?.Served > Few) next = Task.Run(Fresh); if (next != null) { clock.Change(500, Timeout.Infinite); return; } } finally { System.Threading.Monitor.Exit(gate); }
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(App.Tidy);
    }
}
