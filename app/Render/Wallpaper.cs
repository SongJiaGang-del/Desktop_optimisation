using System.Runtime.InteropServices;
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
    GraphicsCaptureItem? item; Direct3D11CaptureFramePool? pool; GraphicsCaptureSession? session; IDirect3DDevice? device;
    byte[]? last; int gen;

    public Wallpaper(List<Monitor> monitors, Dictionary<string, Theme> themes) { mons = monitors; this.themes = themes; }
    public bool Running => session != null;

    public void Start()
    {
        if (session != null) return;
        var h = Native.FindWindow("Progman", null); if (h == 0) return;
        try
        {
            if (gen != Gfx.Generation) { Free(); gen = Gfx.Generation; }
            Native.GetWindowRect(h, out Bounds);
            using (var dx = Gfx.Dev.QueryInterface<IDXGIDevice>()) { Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dx.NativePointer, out var p)); device = MarshalInterface<IDirect3DDevice>.FromAbi(p); Marshal.Release(p); }
            using var f = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
            var io = (IInterop)Marshal.GetObjectForIUnknown(f.ThisPtr);
            var ip = io.CreateForWindow(h, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760")); item = GraphicsCaptureItem.FromAbi(ip); Marshal.Release(ip);
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
            session = pool.CreateCaptureSession(item);
            try { session.IsCursorCaptureEnabled = false; session.IsBorderRequired = false; } catch { }
            session.StartCapture();
        }
        catch (Exception e) { Log.Write("wallpaper capture", e); Stop(); }
    }
    /// <summary>Ends the capture but keeps the last picture, so glass still has something to show.</summary>
    public void Stop()
    {
        try { session?.Dispose(); pool?.Dispose(); device?.Dispose(); } catch { }
        session = null; pool = null; item = null; device = null;
    }

    /// <summary>Takes the newest frame if there is one. Returns true when the picture visibly changed.</summary>
    public unsafe bool Poll()
    {
        if (pool == null) return false;
        Direct3D11CaptureFrame? fr = null;
        while (pool.TryGetNextFrame() is { } n) { fr?.Dispose(); fr = n; }
        if (fr == null) return false;
        using (fr)
        {
            var id = typeof(ID3D11Texture2D).GUID; var acc = fr.Surface.As<IAccess>(); using var src = new ID3D11Texture2D(acc.GetInterface(id));
            var d = src.Description; int w = Math.Max((int)d.Width / 2, 1), h = Math.Max((int)d.Height / 2, 1);
            if (tex == null || tex.Description.Width != w || tex.Description.Height != h) Alloc(w, h);
            using (var sv = Gfx.Dev.CreateShaderResourceView(src)) Gfx.Copy(sv, rtv!, 0, 0, w, h, 0, 0, 1, 1, 0);
            Gfx.Ctx.GenerateMips(View!);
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
