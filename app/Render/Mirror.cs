using System.Diagnostics;
using System.Windows.Threading;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Droplet;

/// <summary>
/// Frames of a whole monitor, taken with desktop duplication. Our floating windows are left out of this one way of copying the screen and of
/// no other (see <see cref="Native.Unseen"/>), so the glass does not see itself and screenshots still show it.
/// Works on a thread and a graphics device of its own: waiting for a frame locks the device, which would hold up the drawing.
/// </summary>
public sealed class Mirror : IFeed
{
    readonly nint monitor; readonly ID3D11Device draw, dev; readonly ID3D11DeviceContext ctx; readonly Dispatcher ui; readonly Action<Exception> lost; readonly Luid card;
    readonly ManualResetEvent stop = new(false); readonly object gate = new(), hold = new();   // gate: the notes about the frame that waits; hold: its picture
    IDXGIOutputDuplication? dup; Sheet? sheet; string name = ""; List<RECT>? dirty = []; bool fresh, asked, whole; volatile bool closed; float white; long measured; int frames;
    public event Action? Ready;
    public int Frames => frames;
    public double Every { get; set; }
    public float White => white;

    /// <summary>The copy of the screen, in a texture that both devices can use.</summary>
    sealed class Sheet : IDisposable
    {
        public readonly ID3D11Texture2D Mine, Theirs; public readonly IDXGIKeyedMutex MyTurn, TheirTurn; public readonly ID3D11ShaderResourceView View; public readonly int W, H; public readonly Format Kind;
        public Sheet(ID3D11Device dev, ID3D11Device draw, int w, int h, Format f)
        {
            W = w; H = h; Kind = f; Mine = dev.CreateTexture2D(new Texture2DDescription(f, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource, miscFlags: ResourceOptionFlags.SharedKeyedMutex)); MyTurn = Mine.QueryInterface<IDXGIKeyedMutex>();
            using (var r = Mine.QueryInterface<IDXGIResource>()) Theirs = draw.OpenSharedResource<ID3D11Texture2D>(r.SharedHandle); TheirTurn = Theirs.QueryInterface<IDXGIKeyedMutex>(); View = draw.CreateShaderResourceView(Theirs);
        }
        public void Dispose() { View.Dispose(); TheirTurn.Dispose(); Theirs.Dispose(); MyTurn.Dispose(); Mine.Dispose(); }
    }

    Mirror(nint monitor, ID3D11Device draw, Dispatcher ui, double every, Action<Exception> lost)
    {
        this.monitor = monitor; this.draw = draw; this.ui = ui; this.lost = lost; Every = every; using var dx = draw.QueryInterface<IDXGIDevice>(); using var ad = dx.GetAdapter(); card = ad.Description.Luid;
        D3D11.D3D11CreateDevice(ad, DriverType.Unknown, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out var d, out _, out var c).CheckError(); dev = d!; ctx = c!;
    }
    /// <summary>Slow, so not for the interface thread.</summary>
    /// <param name="lost">Called on the interface thread if the picture is gone for good.</param>
    public static Mirror Open(nint monitor, ID3D11Device draw, Dispatcher ui, double every, Action<Exception> lost)
    {
        var m = new Mirror(monitor, draw, ui, every, lost);
        // Windows allows one of these for each screen and program, and the one before may still be on its way out.
        for (int i = 0; ; i++) { try { m.Connect(); break; } catch when (i < 8) { Thread.Sleep(100); } catch { m.Free(); throw; } }
        new Thread(m.Run) { IsBackground = true, Name = "screen" }.Start(); return m;
    }
    void Connect()
    {
        using var all = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint i = 0; all.EnumAdapters1(i, out var a).Success; i++) using (a) for (uint k = 0; a.EnumOutputs(k, out var o).Success; k++) using (o)
        {
            var d = o.Description; if (d.Monitor != monitor) continue; if (!a.Description1.Luid.Equals(card)) throw new NotSupportedException("the screen belongs to another graphics card"); if (d.Rotation is not (ModeRotation.Identity or ModeRotation.Unspecified)) throw new NotSupportedException("the screen is turned");
            // A screen in HDR mode is only true to colour in its own format; Windows' conversion to the ordinary one is too bright.
            name = d.DeviceName; measured = 0; using var o5 = o.QueryInterface<IDXGIOutput5>(); dup = o5.DuplicateOutput1(dev, [Format.R16G16B16A16_Float, Format.B8G8R8A8_UNorm]); whole = true; return;
        }
        throw new InvalidOperationException("the screen is not there");
    }
    void Run()
    {
        bool held = false; long at = 0; int misses = 0; using var alarm = new Native.Alarm(); WaitHandle[] either = [stop, alarm];
        try
        {
            while (!closed)
            {
                // A frame is kept until the next one is due. What changes meanwhile is gathered by Windows, without copying anything.
                double rest = Every * .9 - Stopwatch.GetElapsedTime(at).TotalMilliseconds; if (at != 0 && rest > .5) { alarm.Set(rest); if (WaitHandle.WaitAny(either) == 0) break; }
                try
                {
                    if (Dev.Drops > 0) { Dev.Drops--; throw new InvalidOperationException("test"); } if (dup == null) Connect(); if (held) { held = false; dup!.ReleaseFrame(); }
                    var r = dup!.AcquireNextFrame(250, out var info, out var res); if (r.Code == unchecked((int)0x887A0027)) continue; r.CheckError();
                    held = true; at = Stopwatch.GetTimestamp(); misses = 0; using (res) if (info.LastPresentTime != 0) Keep(res!, info);   // otherwise only the pointer moved
                }
                catch (Exception e)
                {
                    // Happens when the resolution changes, or while Windows asks for permission on its own dark screen.
                    dup?.Dispose(); dup = null; held = false; if (++misses > 40) { ui.BeginInvoke(() => { if (!stop.WaitOne(0)) lost(e); }); break; } stop.WaitOne(250);
                }
            }
        }
        finally { Free(); }
    }
    void Keep(IDXGIResource res, OutduplFrameInfo info)
    {
        using var from = res.QueryInterface<ID3D11Texture2D>(); var s = from.Description; int w = (int)s.Width, h = (int)s.Height; var l = Changed(info);
        if (s.Format != Format.R16G16B16A16_Float) white = 0; else if (white == 0 || measured == 0 || Stopwatch.GetElapsedTime(measured).TotalSeconds > 2) { measured = Stopwatch.GetTimestamp(); float n = Native.White(name); if (n != white) { white = n; l = null; } }
        lock (hold)
        {
            if (sheet == null || sheet.W != w || sheet.H != h || sheet.Kind != s.Format) { sheet?.Dispose(); sheet = null; sheet = new Sheet(dev, draw, w, h, s.Format); whole = true; } if (whole) l = null;
            sheet.MyTurn.AcquireSync(0, 1000);
            try { if (l == null || l.Count > 60) ctx.CopyResource(sheet.Mine, from); else foreach (var r in l) if (r.W > 0 && r.H > 0) ctx.CopySubresourceRegion(sheet.Mine, 0, (uint)r.L, (uint)r.T, 0, from, 0, new Vortice.Mathematics.Box(r.L, r.T, 0, r.R, r.B, 1)); } finally { sheet.MyTurn.ReleaseSync(0); } whole = false;
        }
        lock (gate) { frames++; fresh = true; if (l == null) dirty = null; else if (dirty != null) { dirty.AddRange(l); if (dirty.Count > 400) dirty = null; } if (asked) return; asked = true; }
        ui.BeginInvoke(DispatcherPriority.Render, () => { if (!closed) Ready?.Invoke(); });
    }
    /// <summary>The parts of the screen that differ from the frame before, or null if that is not known.</summary>
    List<RECT>? Changed(OutduplFrameInfo info)
    {
        if (info.TotalMetadataBufferSize == 0) return null; var l = new List<RECT>();
        var m = new OutduplMoveRect[info.TotalMetadataBufferSize / 24 + 1]; if (dup!.GetFrameMoveRects((uint)m.Length * 24, m, out var n).Failure) return null; for (int i = 0; i < n / 24; i++) { var r = m[i].DestinationRect; l.Add(new RECT(r.Left, r.Top, r.Right, r.Bottom)); }
        var d = new RawRect[info.TotalMetadataBufferSize / 16 + 1]; if (dup.GetFrameDirtyRects((uint)d.Length * 16, d, out n).Failure) return null; for (int i = 0; i < n / 16; i++) l.Add(new RECT(d[i].Left, d[i].Top, d[i].Right, d[i].Bottom)); return l;
    }
    public List<RECT>? Waiting { get { lock (gate) return !fresh || dirty == null ? null : [.. dirty]; } }
    public void Skip() { lock (gate) { if (dirty != null) dirty = []; asked = false; } }
    public bool Take(Action<ID3D11ShaderResourceView, int, int, List<RECT>?> use)
    {
        List<RECT>? d; lock (gate) { if (!fresh) return false; d = dirty; dirty = []; fresh = asked = false; }
        lock (hold) { if (closed || sheet == null) return false; sheet.TheirTurn.AcquireSync(0, 1000); try { use(sheet.View, sheet.W, sheet.H, d); } finally { sheet.TheirTurn.ReleaseSync(0); } return true; }
    }
    /// <summary>Only gives the sign; the thread cleans up when it gets there.</summary>
    public void Dispose() { closed = true; stop.Set(); }
    void Free() { lock (hold) { closed = true; sheet?.Dispose(); sheet = null; } dup?.Dispose(); dup = null; ctx.Dispose(); dev.Dispose(); }
}
