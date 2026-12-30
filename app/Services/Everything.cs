using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Droplet;

/// <summary>File search through a running copy of Everything, using its window-message interface.</summary>
public static class Everything
{
    [StructLayout(LayoutKind.Sequential)] struct COPYDATA { public nint Data; public int Size; public nint Ptr; }
    [DllImport("user32.dll")] static extern nint SendMessageTimeout(nint h, uint m, nint w, ref COPYDATA l, uint f, uint ms, out nint r);
    static int id = 100; static Action<List<(string, bool)>>? waiting;
    static nint Server() { var h = Native.FindWindow("EVERYTHING_TASKBAR_NOTIFICATION", null); return h != 0 ? h : Native.FindWindow("EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)", null); }
    public static bool Available => Server() != 0;
    static DateTime tried; static bool starting;
    /// <summary>Everything may be installed with only its background service running; its window-less client answers searches.</summary>
    public static bool Wake()
    {
        if (Available) return true; if ((DateTime.Now - tried).TotalSeconds < 30) return starting; tried = DateTime.Now; starting = false;
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Everything"); var exe = System.Text.RegularExpressions.Regex.Match(k?.GetValue("ImagePath") as string ?? "", "^\"?(.+?\\.exe)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value;
            if (!File.Exists(exe)) exe = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(f => Path.Combine(Environment.GetFolderPath(f), "Everything", "Everything.exe")).FirstOrDefault(File.Exists) ?? ""; if (exe == "") return false;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-startup") { UseShellExecute = true })?.Dispose(); return starting = true;
        }
        catch (Exception e) { Log.Write("everything", e); return false; }
    }

    public static void Query(nint reply, string text, int max, Action<List<(string path, bool folder)>> done)
    {
        var h = Server(); if (h == 0 || text.Trim() == "") { done([]); return; }
        waiting = done; id++; var s = Encoding.Unicode.GetBytes(text + "\0"); var b = new byte[20 + s.Length];
        BitConverter.TryWriteBytes(b.AsSpan(0), (uint)reply); BitConverter.TryWriteBytes(b.AsSpan(4), id); BitConverter.TryWriteBytes(b.AsSpan(8), 0); BitConverter.TryWriteBytes(b.AsSpan(12), 0); BitConverter.TryWriteBytes(b.AsSpan(16), max); s.CopyTo(b, 20);
        var p = GCHandle.Alloc(b, GCHandleType.Pinned); try { var c = new COPYDATA { Data = 2, Size = b.Length, Ptr = p.AddrOfPinnedObject() }; SendMessageTimeout(h, 0x4A, reply, ref c, 2, 300, out _); } finally { p.Free(); }
    }
    /// <summary>Handles WM_COPYDATA. Returns true if it was an answer from Everything.</summary>
    public static bool OnCopyData(nint l)
    {
        var c = Marshal.PtrToStructure<COPYDATA>(l); if (c.Data != id || waiting == null || c.Size < 28) return false; var r = new List<(string, bool)>(); int n = Marshal.ReadInt32(c.Ptr, 20);
        for (int i = 0; i < n && 28 + (i + 1) * 12 <= c.Size; i++) { int o = 28 + i * 12, fl = Marshal.ReadInt32(c.Ptr, o); var name = Marshal.PtrToStringUni(c.Ptr + Marshal.ReadInt32(c.Ptr, o + 4))!; var dir = Marshal.PtrToStringUni(c.Ptr + Marshal.ReadInt32(c.Ptr, o + 8))!; r.Add((dir == "" ? name : Path.Combine(dir, name), (fl & 1) != 0)); }
        var w = waiting; waiting = null; w(r); return true;
    }
}
