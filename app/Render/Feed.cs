using System.Runtime.InteropServices;
using System.Windows.Threading;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Droplet;

/// <summary>
/// Frames as Windows delivers them. Nothing happens while the picture stands still. The newest frame is always kept until it is wanted,
/// so the last change before a pause is never lost.
/// </summary>
public interface IFeed : IDisposable
{
    /// <summary>On the interface thread: there is a new frame, to be fetched with <see cref="Take"/>.</summary>
    event Action? Ready;
    int Frames { get; }
    /// <summary>Shortest time between two frames, in milliseconds.</summary>
    double Every { get; set; }
    /// <summary>For frames in linear light: the value of ordinary white. 0 if they hold ordinary screen values.</summary>
    float White { get; }
    /// <summary>What changed up to the frame that waits. Null: anything may have, or there is none.</summary>
    List<RECT>? Waiting { get; }
    /// <summary>The waiting frame does not matter now. It is kept, or replaced by the next one, until somebody asks for it.</summary>
    void Skip();
    /// <summary>Hands over the newest frame.</summary>
    /// <param name="use">Gets the picture, and what changed since the last time in pixels of it (null: anything may have).</param>
    bool Take(Action<ID3D11ShaderResourceView, int, int, List<RECT>?> use);
    /// <summary>Hands over the frame that was taken last once more, or a newer one. False if it is gone.</summary>
    bool Again(Action<ID3D11ShaderResourceView, int, int> use) => false;
}

/// <summary>Frames of a single window, wherever it is and whatever covers it.</summary>
public sealed class Feed : IFeed
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInterop { nint CreateForWindow(nint w, in Guid iid); nint CreateForMonitor(nint m, in Guid iid); }
    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAccess { nint GetInterface(in Guid iid); }
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint d, out nint o);
    static readonly Guid Regions = new("37869cfa-2b48-5ebf-9afb-dffd805defdb"), Interval = new("67c0ea62-1f85-5061-925a-239be0ac09cb");   // newer than the SDK this is built with

    readonly IDirect3DDevice device; readonly Direct3D11CaptureFramePool pool; readonly GraphicsCaptureSession session; readonly Dispatcher ui; readonly Timer later;
    readonly object gate = new(); Direct3D11CaptureFrame? held; List<RECT>? dirty = []; bool fresh, asked, closed; long taken; double every = 16; int frames;
    public event Action? Ready;
    public int Frames => frames;
    public float White => 0;

    Feed(nint window, ID3D11Device dev, Dispatcher ui)
    {
        this.ui = ui; later = new Timer(_ => Tell()); using (var dx = dev.QueryInterface<IDXGIDevice>()) { Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dx.NativePointer, out var p)); device = MarshalInterface<IDirect3DDevice>.FromAbi(p); Marshal.Release(p); }
        using var f = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem"); var io = (IInterop)Marshal.GetObjectForIUnknown(f.ThisPtr); var id = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        var ip = io.CreateForWindow(window, id); var item = GraphicsCaptureItem.FromAbi(ip); Marshal.Release(ip);
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size); session = pool.CreateCaptureSession(item); pool.FrameArrived += Arrived;
        try { session.IsCursorCaptureEnabled = false; session.IsBorderRequired = false; } catch { }
    }
    /// <summary>Slow, and very slow if the capture service is broken, so not for the interface thread.</summary>
    public static Feed Open(nint window, ID3D11Device dev, Dispatcher ui, double every)
    {
        var f = new Feed(window, dev, ui); try { f.Every = every; f.session.StartCapture(); return f; } catch { f.Dispose(); throw; }
    }
    /// <summary>Windows itself keeps to it where it can, which saves the copying as well.</summary>
    public unsafe double Every
    {
        get => every;
        set
        {
            every = value; if (Marshal.QueryInterface(((IWinRTObject)session).NativeObject.ThisPtr, Interval, out var q) != 0) return;
            try { long ticks = (long)(value * 10_000 * .9); _ = ((delegate* unmanaged<nint, long, int>)(*(nint**)q)[7])(q, ticks); } finally { Marshal.Release(q); }
        }
    }
    void Arrived(Direct3D11CaptureFramePool p, object _)
    {
        lock (gate)
        {
            if (closed) return; Direct3D11CaptureFrame? n; try { n = p.TryGetNextFrame(); } catch (ObjectDisposedException) { return; } if (n == null) return; frames++;
            var d = Changed(n); if (d == null) dirty = null; else if (dirty != null) { dirty.AddRange(d); if (dirty.Count > 400) dirty = null; }
            held?.Dispose(); held = n; fresh = true; if (asked) return; asked = true;
        }
        double wait = every - System.Diagnostics.Stopwatch.GetElapsedTime(taken).TotalMilliseconds; if (wait < every * .4) Tell(); else later.Change((int)wait, Timeout.Infinite);
    }
    void Tell() => ui.BeginInvoke(DispatcherPriority.Render, () => { if (!closed) Ready?.Invoke(); });
    public List<RECT>? Waiting { get { lock (gate) return !fresh || dirty == null ? null : [.. dirty]; } }
    public void Skip() { lock (gate) { if (dirty != null) dirty = []; asked = false; } }
    public bool Take(Action<ID3D11ShaderResourceView, int, int, List<RECT>?> use)
    {
        List<RECT>? d; lock (gate) { if (!fresh) return false; d = dirty; dirty = []; fresh = asked = false; } taken = System.Diagnostics.Stopwatch.GetTimestamp(); return Again((v, w, h) => use(v, w, h, d));
    }
    /// <summary>The frame stays until the next one is there. Of the two there are, Windows always has one to draw into.</summary>
    public bool Again(Action<ID3D11ShaderResourceView, int, int> use)
    {
        Direct3D11CaptureFrame? f; lock (gate) { f = held; held = null; } if (f == null) return false;
        try { var acc = f.Surface.As<IAccess>(); using var src = new ID3D11Texture2D(acc.GetInterface(typeof(ID3D11Texture2D).GUID)); using var sv = Gfx.Dev.CreateShaderResourceView(src); var s = src.Description; use(sv, (int)s.Width, (int)s.Height); return true; }
        finally { lock (gate) { if (held == null && !closed) held = f; else f.Dispose(); } }
    }
    /// <summary>The parts of the picture that differ from the frame before, or null if this version of Windows does not tell.</summary>
    static unsafe List<RECT>? Changed(Direct3D11CaptureFrame f)
    {
        if (Marshal.QueryInterface(((IWinRTObject)f).NativeObject.ThisPtr, Regions, out var q) != 0) return null; nint v = 0;
        try
        {
            if (((delegate* unmanaged<nint, nint*, int>)(*(nint**)q)[6])(q, &v) != 0 || v == 0) return null; uint n; var t = *(nint**)v; if (((delegate* unmanaged<nint, uint*, int>)t[7])(v, &n) != 0) return null; var l = new List<RECT>((int)n); int* r = stackalloc int[4];
            for (uint i = 0; i < n; i++) if (((delegate* unmanaged<nint, uint, int*, int>)t[6])(v, i, r) == 0) l.Add(new RECT(r[0], r[1], r[0] + r[2], r[1] + r[3])); return l;
        }
        finally { if (v != 0) Marshal.Release(v); Marshal.Release(q); }
    }
    public void Dispose()
    {
        lock (gate) { if (closed) return; closed = true; held?.Dispose(); held = null; } later.Dispose(); try { pool.FrameArrived -= Arrived; session.Dispose(); pool.Dispose(); device.Dispose(); } catch { }
    }
}
