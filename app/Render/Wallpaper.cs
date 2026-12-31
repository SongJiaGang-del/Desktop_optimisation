using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Droplet;

/// <summary>Pictures that come from Windows: opened in the background, asked for again after a failure.</summary>
public abstract class Source(nint handle, bool monitor) : IDisposable
{
    public readonly Picture Pic = new(); protected IFeed? Live; Task<IFeed>? opening; protected int Fails; protected DateTime Next; protected bool Given; double every = 33;
    public bool Running => Live != null || opening != null;
    protected virtual nint Handle => handle;
    /// <summary>
    /// Asks Windows for the live picture. The request runs on another thread, because a broken capture service can take minutes to answer.
    /// After a failure each further attempt waits longer.
    /// </summary>
    public void Start()
    {
        if (Running || Given || DateTime.Now < Next) return; var h = Handle; if (h == 0) { Miss(null); return; }
        var dev = Gfx.Dev; var ui = Dispatcher.CurrentDispatcher; double e = every; var t = opening = Task.Run<IFeed>(() => { if (Dev.CaptureError != 0) Marshal.ThrowExceptionForHR(Dev.CaptureError); return monitor ? Mirror.Open(h, dev, ui, e, Lose) : Feed.Open(h, dev, ui, e); }); t.ContinueWith(_ => ui.BeginInvoke(DispatcherPriority.Render, Adopt));
    }
    void Lose(Exception e) { Stop(); Miss(e); Loop.Below(null); Loop.RedrawAll(); }
    /// <summary>5 seconds after the first failure, then twice as long each time up to 5 minutes. A disabled Windows service will not come back by itself, so that ends the attempts.</summary>
    void Miss(Exception? e)
    {
        Fails++; Next = DateTime.Now.AddSeconds(Math.Min(300, 5 * Math.Pow(2, Math.Min(Fails, 7) - 1))); Given = e?.HResult == unchecked((int)0x80070422);
        if (Fails == 1 || Given) Log.Write($"no live picture of the {(monitor ? "screen" : "wallpaper")}" + (Given ? "; the Windows capture service is disabled" : ""), e);
    }
    /// <summary>Ends the capture but keeps the last picture, so glass still has something to show.</summary>
    public virtual void Stop()
    {
        Live?.Dispose(); Live = null;
        opening?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; }); opening = null;
    }
    protected void Adopt()
    {
        if (opening is not { IsCompleted: true } t) return; opening = null;
        if (t.IsCompletedSuccessfully) { Live = t.Result; Live.Every = every; Fails = 0; Next = default; Live.Ready += Pull; Pull(); } else Miss(t.Exception?.GetBaseException());
    }
    /// <summary>Shortest time between two pictures, in milliseconds.</summary>
    public double Every { get => every; set { if (Math.Abs(value - every) < 1) return; every = value; if (Live != null) Live.Every = value; } }
    protected abstract void Pull();
    internal string DevState => $"live {Live != null} opening {opening != null} frames {Live?.Frames} every {every:F0} ms fails {Fails} next in {Math.Max(0, (Next - DateTime.Now).TotalSeconds):F0}s given up {Given} picture {Pic.View != null}";
    public virtual void Dispose() { Stop(); Pic.Dispose(); }
}

/// <summary>
/// Live copy of the desktop wallpaper, whatever draws it (Windows itself or Wallpaper Engine).
/// Captures the shell's own "Progman" window, so app windows never appear in it.
/// </summary>
public sealed class Wallpaper(List<Monitor> mons, Dictionary<string, Theme> themes) : Source(0, false)
{
    protected override nint Handle => Native.FindWindow("Progman", null);
    /// <summary>The picture is the still wallpaper file (or a plain colour), because Windows gives no live one.</summary>
    public bool Still { get; private set; }
    /// <summary>The first attempt is over and there will be no live picture for now.</summary>
    public bool Failed => Fails > 0;
    readonly Probe probe = new(mons.Count); DateTime asked; byte[]? last;

    /// <summary>For the start, when windows are not up yet and nothing arrives by itself.</summary>
    public bool Wait(int ms) { for (int i = 0; i < ms / 10 && !Pic.Current && !Failed; i++) { Thread.Sleep(10); Adopt(); if (Live != null && !Pic.Current) Pull(); } return Pic.Current; }

    /// <summary>Draws the wallpaper file Windows is set to, so that the glass keeps its look without a live picture.</summary>
    public void UseStill()
    {
        int l = mons.Min(m => m.Bounds.L), t = mons.Min(m => m.Bounds.T), r = mons.Max(m => m.Bounds.R), b = mons.Max(m => m.Bounds.B); var all = Pic.Bounds = new RECT(l, t, r, b);
        int w = Math.Max(all.W / 2, 1), h = Math.Max(all.H / 2, 1); var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var g = v.RenderOpen()) if (Dev.Picture is { } own) g.DrawImage(own, new Rect(0, 0, w, h)); else StillWallpaper.Draw(g, mons, all);
        var o = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); o.Render(v); var px = new byte[w * h * 4]; o.CopyPixels(px, w * 4, 0);
        unsafe { fixed (byte* p = px) { using var tex = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource), [new SubresourceData((nint)p, (uint)(w * 4))]); using var sv = Gfx.Dev.CreateShaderResourceView(tex); Pic.Take(sv, all.W, all.H); } }
        Still = true; last = null; Sample(true);
    }
    protected override void Pull()
    {
        if (Dev.Picture != null) return; bool all = last == null || (DateTime.Now - asked).TotalMilliseconds >= 250;   // the colours are judged by the whole picture, a few times a second
        // A change away from all glass is not worth a copy of three screens, and for the others the parts around the glass are enough.
        if (Pic.Current && !Still && !all && Live?.Waiting is { } wait && !Loop.Flows(Pic, Shift(wait))) { Live.Skip(); behind = true; return; }
        behind = false; List<RECT>? dirty = null; if (Live?.Take((from, w, h, d) =>
        {
            dirty = d; if (Still || Pic.Bounds.W != w || Pic.Bounds.H != h || !Pic.Current) { Still = false; Pic.Bounds = Native.GetWindowRect(Handle, out var b) && b.W > 0 ? b : mons[0].Bounds; last = null; dirty = null; }
            Pic.Take(from, w, h, 0, all || dirty == null ? null : Loop.Parts(Pic, Shift(dirty)));
        }) != true) return;
        if (all) Sample(last == null); Loop.Flow(Pic, dirty == null ? null : Shift(dirty));
    }
    bool behind;
    /// <summary>Before this glass is drawn: brings the picture up to date, unless what it shows is so already.</summary>
    public void Renew(GlassScene s)
    {
        bool Ready(RECT r) { var q = new RECT(Math.Max(r.L - Pic.Bounds.L, 0), Math.Max(r.T - Pic.Bounds.T, 0), Math.Min(r.R - Pic.Bounds.L, Pic.Bounds.W), Math.Min(r.B - Pic.Bounds.T, Pic.Bounds.H)); return q.W <= 0 || q.H <= 0 || Pic.Has(q); }
        if (behind || !s.Needs(Pic).All(Ready)) Renew();
    }
    /// <summary>Takes all of the last frame.</summary>
    public void Renew() { behind = false; Live?.Again((from, w, h) => { if (Pic.Bounds.W == w && Pic.Bounds.H == h) Pic.Take(from, w, h); else last = null; }); }
    /// <summary>What was left out has to be fetched while there still is a frame.</summary>
    public override void Stop() { if (Pic.Current && (behind || !Pic.Has(new RECT(0, 0, Pic.Bounds.W, Pic.Bounds.H)))) Renew(); base.Stop(); }
    List<RECT> Shift(List<RECT> l) => l.Select(r => new RECT(r.L + Pic.Bounds.L, r.T + Pic.Bounds.T, r.R + Pic.Bounds.L, r.B + Pic.Bounds.T)).ToList();
    internal void DevAgain(List<RECT>? where = null) { Pic.Touch(); Loop.Flow(Pic, where); }
    /// <summary>Tells the themes about the colours, a few times a second at most.</summary>
    void Sample(bool now)
    {
        if (!now && (DateTime.Now - asked).TotalMilliseconds < 250) return; asked = DateTime.Now; var a = Pic.Bounds;
        if (probe.Read(Pic, mons.Select(m => ((m.Bounds.L - a.L) / (float)a.W, (m.Bounds.T - a.T) / (float)a.H, m.Bounds.W / (float)a.W, m.Bounds.H / (float)a.H)).ToList(), now) is not { } px) return;
        int one = Theme.GW * Theme.GH * 4; for (int i = 0; i < mons.Count; i++) { int diff = last == null ? 999 : 0; for (int k = i * one; last != null && k < (i + 1) * one; k++) diff = Math.Max(diff, Math.Abs(px[k] - last[k])); if (diff > 1) themes[mons[i].Device].Sample(px.AsSpan(i * one, one)); } last = px;
    }
    public override void Dispose() { base.Dispose(); probe.Dispose(); }
}

/// <summary>
/// Live copy of everything on one monitor except our own floating windows: what really lies behind the top bar and the Dock.
/// </summary>
public sealed class ScreenView : Source
{
    readonly Monitor mon; readonly Probe probe = new(1); readonly float[] lum = new float[Theme.GW * Theme.GH]; DateTime asked; bool known; public bool Known => known;
    public ScreenView(Monitor m) : base(m.Handle, true) { mon = m; Pic.Bounds = m.Bounds; }
    protected override void Pull()
    {
        // Copying the screen is only worth it if something changed near the glass. Otherwise the frame waits until the glass moves.
        if (Pic.Current && Live?.Waiting is { } w && !Loop.Wants(Pic, Shift(w))) { Live.Skip(); behind = true; return; }
        var dirty = Take(); if (taken) Loop.Seen(Pic, dirty);
    }
    bool behind, taken;
    /// <summary>For glass that moves to another place: brings the picture up to date there.</summary>
    public void Renew() { if (behind) Take(); }
    List<RECT> Shift(List<RECT> l) => l.Select(r => new RECT(r.L + mon.Bounds.L, r.T + mon.Bounds.T, r.R + mon.Bounds.L, r.B + mon.Bounds.T)).ToList();
    List<RECT>? Take()
    {
        behind = false; List<RECT>? dirty = null; taken = Live?.Take((from, w, h, d) => { bool same = Pic.Current; Pic.Take(from, w, h, Live.White); dirty = same ? d : null; }) == true; if (!taken) return null;
        if ((DateTime.Now - asked).TotalMilliseconds > 250) { bool first = !known; asked = DateTime.Now; if (probe.Read(Pic, [(0, 0, 1, 1)], first) is { } px) { known = true; for (int i = 0; i < lum.Length; i++) lum[i] = (.114f * px[i * 4] + .587f * px[i * 4 + 1] + .299f * px[i * 4 + 2]) / 255; Loop.Below(this); } }
        return dirty == null ? null : Shift(dirty);
    }
    /// <summary>Average brightness of a part of the screen, given in screen pixels.</summary>
    public double Light(RECT r)
    {
        var b = mon.Bounds; int x0 = Math.Clamp((r.L - b.L) * Theme.GW / b.W, 0, Theme.GW - 1), x1 = Math.Clamp((r.R - b.L) * Theme.GW / b.W, x0, Theme.GW - 1), y0 = Math.Clamp((r.T - b.T) * Theme.GH / b.H, 0, Theme.GH - 1), y1 = Math.Clamp((r.B - b.T) * Theme.GH / b.H, y0, Theme.GH - 1); double s = 0;
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) s += lum[y * Theme.GW + x]; return s / ((x1 - x0 + 1) * (y1 - y0 + 1));
    }
    public override void Dispose() { base.Dispose(); probe.Dispose(); }
}

/// <summary>The picture chosen in the Windows settings, laid out the way Windows does it.</summary>
static class StillWallpaper
{
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string file);
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] out string? file);
        [PreserveSig] int GetMonitorDevicePathAt(uint i, [MarshalAs(UnmanagedType.LPWStr)] out string? id);
        [PreserveSig] int GetMonitorDevicePathCount(out uint n);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string id, out RECT r);
        void SetBackgroundColor(uint c);
        [PreserveSig] int GetBackgroundColor(out uint c);
        void SetPosition(int p);
        [PreserveSig] int GetPosition(out int p);
    }
    /// <param name="all">What the whole picture covers, in screen pixels. It is drawn at half size.</param>
    public static void Draw(DrawingContext g, List<Monitor> mons, RECT all)
    {
        Rect Half(RECT r) => new((r.L - all.L) / 2.0, (r.T - all.T) / 2.0, r.W / 2.0, r.H / 2.0);
        int fit = 4; uint back = 0; var files = new List<(RECT at, string? file)>(); string? first = null;
        try
        {
            var d = (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"))!)!;
            if (d.GetPosition(out var p) == 0) fit = p; if (d.GetBackgroundColor(out var c) == 0) back = c;
            d.GetMonitorDevicePathCount(out var n);
            for (uint i = 0; i < n; i++) if (d.GetMonitorDevicePathAt(i, out var id) == 0 && !string.IsNullOrEmpty(id) && d.GetMonitorRECT(id, out var r) == 0 && r.W > 0) { d.GetWallpaper(id, out var f); files.Add((r, f)); first ??= f; }
            Marshal.ReleaseComObject(d);
        }
        catch (Exception e) { Log.Write("wallpaper settings", e); }
        g.DrawRectangle(new SolidColorBrush(Color.FromRgb((byte)back, (byte)(back >> 8), (byte)(back >> 16))), null, Half(all));
        var copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");   // Windows' own converted copy
        if (fit == 5) { if ((Load(first) ?? Load(copy)) is { } i) Place(g, i, Half(all), 4); return; }
        foreach (var m in mons)
        {
            var file = files.FirstOrDefault(f => f.at.L == m.Bounds.L && f.at.T == m.Bounds.T).file; if (file == "") continue;   // a plain colour was chosen
            if ((Load(file) ?? Load(copy)) is { } i) Place(g, i, Half(m.Bounds), fit);
        }
    }
    static BitmapSource? Load(string? f)
    {
        if (string.IsNullOrEmpty(f) || !File.Exists(f)) return null;
        try { using var s = File.OpenRead(f); var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; b.StreamSource = s; b.EndInit(); b.Freeze(); return b; }
        catch (Exception e) { Log.Write("wallpaper file", e); return null; }
    }
    static void Place(DrawingContext g, BitmapSource i, Rect at, int fit)
    {
        double w = i.PixelWidth / 2.0, h = i.PixelHeight / 2.0, k = fit switch { 3 => Math.Min(at.Width / w, at.Height / h), 4 => Math.Max(at.Width / w, at.Height / h), _ => 1 };
        g.PushClip(new RectangleGeometry(at));
        if (fit == 2) g.DrawImage(i, at);
        else if (fit == 1) g.DrawRectangle(new ImageBrush(i) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(at.X, at.Y, w, h) }, null, at);
        else g.DrawImage(i, new Rect(at.X + (at.Width - w * k) / 2, at.Y + (at.Height - h * k) / 2, w * k, h * k));
        g.Pop();
    }
}
