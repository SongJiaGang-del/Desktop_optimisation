using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Droplet;

/// <summary>
/// Live copy of the desktop wallpaper, whatever draws it (Windows itself or Wallpaper Engine).
/// Captures the shell's own "Progman" window, so app windows never appear in it.
/// </summary>
public sealed class Wallpaper : IDisposable
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInterop { nint CreateForWindow(nint w, in Guid iid); nint CreateForMonitor(nint m, in Guid iid); }
    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAccess { nint GetInterface(in Guid iid); }
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint d, out nint o);

    public RECT Bounds;
    public ID3D11ShaderResourceView? View { get; private set; }
    public const float LodBias = 1;                 // the kept copy is half size
    readonly List<Monitor> mons; readonly Dictionary<string, Theme> themes;
    ID3D11Texture2D? tex, probe, staging; ID3D11RenderTargetView? rtv, probeRtv;
    byte[]? last; int gen;

    /// <summary>A running capture. It can be opened on any thread.</summary>
    sealed record Live(IDirect3DDevice Device, GraphicsCaptureItem Item, Direct3D11CaptureFramePool Pool, GraphicsCaptureSession Session)
    {
        public void Close() { try { Session.Dispose(); Pool.Dispose(); Device.Dispose(); } catch { } }
    }
    Live? live; Task<Live>? opening; int fails; DateTime next; bool given;

    public Wallpaper(List<Monitor> monitors, Dictionary<string, Theme> themes) { mons = monitors; this.themes = themes; }
    public bool Running => live != null || opening != null;
    /// <summary>The picture is the still wallpaper file (or a plain colour), because Windows gives no live one.</summary>
    public bool Still { get; private set; }
    /// <summary>The first attempt is over and there will be no live picture for now.</summary>
    public bool Failed => fails > 0;
    internal string DevState => $"live {live != null} opening {opening != null} fails {fails} next in {Math.Max(0, (next - DateTime.Now).TotalSeconds):F0}s given up {given} still {Still} picture {View != null}";

    /// <summary>
    /// Asks Windows for the live picture. The request runs on another thread, because a broken capture service can take minutes to answer;
    /// <see cref="Poll"/> picks up the result. After a failure each further attempt waits longer.
    /// </summary>
    public void Start()
    {
        if (Running || given || DateTime.Now < next) return;
        var h = Native.FindWindow("Progman", null); if (h == 0) { Miss(null); return; }
        if (gen != Gfx.Generation) { Free(); gen = Gfx.Generation; }
        Native.GetWindowRect(h, out var r); if (r.W > 0 && r.H > 0 && !Still) Bounds = r;
        var dev = Gfx.Dev; opening = Task.Run(() => Open(h, dev));
    }
    static Live Open(nint h, ID3D11Device dev)
    {
        if (Dev.CaptureError != 0) Marshal.ThrowExceptionForHR(Dev.CaptureError);
        IDirect3DDevice device; using (var dx = dev.QueryInterface<IDXGIDevice>()) { Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dx.NativePointer, out var p)); device = MarshalInterface<IDirect3DDevice>.FromAbi(p); Marshal.Release(p); }
        using var f = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var io = (IInterop)Marshal.GetObjectForIUnknown(f.ThisPtr);
        var ip = io.CreateForWindow(h, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760")); var item = GraphicsCaptureItem.FromAbi(ip); Marshal.Release(ip);
        var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
        var session = pool.CreateCaptureSession(item); var l = new Live(device, item, pool, session);
        try { session.IsCursorCaptureEnabled = false; session.IsBorderRequired = false; } catch { }
        try { session.StartCapture(); return l; } catch { l.Close(); throw; }
    }
    /// <summary>5 seconds after the first failure, then twice as long each time up to 5 minutes. A disabled Windows service will not come back by itself, so that ends the attempts.</summary>
    void Miss(Exception? e)
    {
        fails++; next = DateTime.Now.AddSeconds(Math.Min(300, 5 * Math.Pow(2, Math.Min(fails, 7) - 1))); given = e?.HResult == unchecked((int)0x80070422);
        if (fails == 1 || given) Log.Write("no live wallpaper, using the still one" + (given ? "; the Windows capture service is disabled" : ""), e);
    }
    /// <summary>Ends the capture but keeps the last picture, so glass still has something to show.</summary>
    public void Stop()
    {
        live?.Close(); live = null;
        opening?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Close(); else _ = t.Exception; }); opening = null;
    }
    void Adopt()
    {
        if (opening is not { IsCompleted: true } t) return; opening = null;
        if (t.IsCompletedSuccessfully) { live = t.Result; fails = 0; next = default; } else Miss(t.Exception?.GetBaseException());
    }

    /// <summary>Draws the wallpaper file Windows is set to, so that the glass keeps its look without a live picture.</summary>
    public void UseStill()
    {
        if (gen != Gfx.Generation) { Free(); gen = Gfx.Generation; }
        int l = mons.Min(m => m.Bounds.L), t = mons.Min(m => m.Bounds.T), r = mons.Max(m => m.Bounds.R), b = mons.Max(m => m.Bounds.B); Bounds = new RECT(l, t, r, b);
        int w = Math.Max(Bounds.W / 2, 1), h = Math.Max(Bounds.H / 2, 1); var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var g = v.RenderOpen()) StillWallpaper.Draw(g, mons, Bounds);
        var o = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); o.Render(v); var px = new byte[w * h * 4]; o.CopyPixels(px, w * 4, 0);
        if (tex == null || tex.Description.Width != w || tex.Description.Height != h) Alloc(w, h);
        unsafe { fixed (byte* p = px) Gfx.Ctx.UpdateSubresource(tex!, 0, null, (nint)p, (uint)(w * 4), 0); }
        Gfx.Ctx.GenerateMips(View!); Still = true; last = null; Probe();
    }

    /// <summary>Takes the newest frame if there is one. Returns true when the picture visibly changed.</summary>
    public unsafe bool Poll()
    {
        Adopt(); if (live == null) return false;
        Direct3D11CaptureFrame? fr = null;
        while (live.Pool.TryGetNextFrame() is { } n) { fr?.Dispose(); fr = n; }
        if (fr == null) return false;
        using (fr)
        {
            var id = typeof(ID3D11Texture2D).GUID; var acc = fr.Surface.As<IAccess>(); using var src = new ID3D11Texture2D(acc.GetInterface(id));
            var d = src.Description; int w = Math.Max((int)d.Width / 2, 1), h = Math.Max((int)d.Height / 2, 1);
            if (tex == null || tex.Description.Width != w || tex.Description.Height != h) Alloc(w, h);
            using (var sv = Gfx.Dev.CreateShaderResourceView(src)) Gfx.Copy(sv, rtv!, 0, 0, w, h, 0, 0, 1, 1, 0);
            Gfx.Ctx.GenerateMips(View!);
            if (Still) { Still = false; if (Native.GetWindowRect(Native.FindWindow("Progman", null), out var b)) Bounds = b; last = null; }
        }
        return Probe();
    }
    void Alloc(int w, int h)
    {
        Free();
        tex = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 0, BindFlags.ShaderResource | BindFlags.RenderTarget, miscFlags: ResourceOptionFlags.GenerateMips));
        View = Gfx.Dev.CreateShaderResourceView(tex); rtv = Gfx.Dev.CreateRenderTargetView(tex, new RenderTargetViewDescription(RenderTargetViewDimension.Texture2D, Format.B8G8R8A8_UNorm, 0));
        uint ph = (uint)(Theme.GH * mons.Count);
        probe = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, Theme.GW, ph, 1, 1, BindFlags.RenderTarget)); probeRtv = Gfx.Dev.CreateRenderTargetView(probe);
        staging = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, Theme.GW, ph, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read)); last = null;
    }
    unsafe bool Probe()
    {
        for (int i = 0; i < mons.Count; i++)
        {
            var b = mons[i].Bounds;
            Gfx.Copy(View!, probeRtv!, 0, i * Theme.GH, Theme.GW, Theme.GH, (b.L - Bounds.L) / (float)Bounds.W, (b.T - Bounds.T) / (float)Bounds.H, b.W / (float)Bounds.W, b.H / (float)Bounds.H, MathF.Log2(b.W / 2f / Theme.GW));
        }
        Gfx.Ctx.CopyResource(staging!, probe!); var m = Gfx.Ctx.Map(staging!, 0, MapMode.Read);
        int row = Theme.GW * 4, one = row * Theme.GH; var px = new byte[one * mons.Count];
        for (int y = 0; y < Theme.GH * mons.Count; y++) Marshal.Copy(m.DataPointer + y * (int)m.RowPitch, px, y * row, row);
        Gfx.Ctx.Unmap(staging!, 0);
        bool any = false;
        for (int i = 0; i < mons.Count; i++)
        {
            int diff = 0; if (last == null) diff = 999; else for (int k = i * one; k < (i + 1) * one; k++) diff = Math.Max(diff, Math.Abs(px[k] - last[k]));
            if (diff < 2) continue;
            any = true; themes[mons[i].Device].Sample(px.AsSpan(i * one, one));
        }
        if (any) last = px;
        return any;
    }
    void Free() { foreach (var d in new IDisposable?[] { View, rtv, tex, probeRtv, probe, staging }) d?.Dispose(); View = null; rtv = null; tex = null; probeRtv = null; probe = null; staging = null; last = null; }
    public void Dispose() { Stop(); Free(); }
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
