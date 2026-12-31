using System.IO;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Direct3D9;
using Vortice.DXGI;

namespace Droplet;

/// <summary>One Direct3D 11 device for drawing, and one Direct3D 9 device that hands the result to WPF.</summary>
public static unsafe class Gfx
{
    public static ID3D11Device Dev = null!;
    public static ID3D11DeviceContext Ctx = null!;
    public static IDirect3DDevice9Ex D9 = null!;
    static IDirect3D9Ex d9 = null!;
    static ID3D11VertexShader vs = null!;
    static readonly string[] Pixel = ["PSTake", "PSProbe", "PSBlur", "PSMark", "PSShadow", "PSGlass", "PSClock"]; static readonly ID3D11PixelShader[] ps = new ID3D11PixelShader[7];
    static ID3D11VertexShader vsMark = null!;
    static ID3D11SamplerState sampler = null!;
    static ID3D11BlendState noBlend = null!, over = null!, most = null!;   // replace; lay on top; keep the stronger value
    static ID3D11RasterizerState cutter = null!;
    static ID3D11Buffer copyCb = null!, partCb = null!, markCb = null!;
    static ID3D11Fence fence = null!; static ID3D11DeviceContext4 ctx4 = null!; static ulong ticket; static readonly AutoResetEvent done = new(false);
    static readonly ID3D11RenderTargetView? None = null;
    static readonly Dictionary<string, byte[]> code = [];
    public static int Generation { get; private set; }

    [StructLayout(LayoutKind.Sequential)] struct CopyData { public float U, V, Du, Dv, Lod, Sigma, DirX, DirY; }
    [StructLayout(LayoutKind.Sequential)] struct PartData { public int From, To; public float A, B; }
    public const int MaxMarks = 512;
    [DllImport("user32.dll")] static extern nint GetDesktopWindow();

    public static void Init()
    {
        Generation++;
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out var dev, out _, out var ctx).CheckError();
        Dev = dev!; Ctx = ctx!;
        using (var mt = Ctx.QueryInterfaceOrNull<ID3D11Multithread>()) mt?.SetMultithreadProtected(true);
        using var s = typeof(Gfx).Assembly.GetManifestResourceStream("Glass.hlsl")!; using var r = new StreamReader(s); var src = r.ReadToEnd();
        byte[] Code(string entry, string profile) => code.TryGetValue(entry, out var c) ? c : code[entry] = Compile(src, entry, profile);
        vs = Dev.CreateVertexShader(Code("VS", "vs_5_0")); vsMark = Dev.CreateVertexShader(Code("VSMark", "vs_5_0")); for (int i = 0; i < ps.Length; i++) ps[i] = Dev.CreatePixelShader(Code(Pixel[i], "ps_5_0"));
        sampler = Dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Mirror));
        noBlend = Dev.CreateBlendState(BlendDescription.Opaque); over = Dev.CreateBlendState(BlendDescription.AlphaBlend);
        var max = new BlendDescription(Vortice.Direct3D11.Blend.One, Vortice.Direct3D11.Blend.One); max.RenderTarget[0].BlendOperation = max.RenderTarget[0].BlendOperationAlpha = Vortice.Direct3D11.BlendOperation.Max; most = Dev.CreateBlendState(max);
        cutter = Dev.CreateRasterizerState(new RasterizerDescription(CullMode.None, Vortice.Direct3D11.FillMode.Solid) { ScissorEnable = true });
        copyCb = Dev.CreateBuffer(new BufferDescription((uint)sizeof(CopyData), BindFlags.ConstantBuffer)); partCb = Dev.CreateBuffer(new BufferDescription((uint)sizeof(PartData), BindFlags.ConstantBuffer)); markCb = Dev.CreateBuffer(new BufferDescription(MaxMarks * 16, BindFlags.ConstantBuffer));
        using (var d5 = Dev.QueryInterface<ID3D11Device5>()) fence = d5.CreateFence(0, Vortice.Direct3D11.FenceFlags.None); ctx4 = Ctx.QueryInterface<ID3D11DeviceContext4>(); ticket = 0;
        d9 = Vortice.Direct3D9.D3D9.Direct3DCreate9Ex();
        var pp = new Vortice.Direct3D9.PresentParameters { Windowed = true, SwapEffect = Vortice.Direct3D9.SwapEffect.Discard, DeviceWindowHandle = GetDesktopWindow(), PresentationInterval = PresentInterval.Immediate, BackBufferWidth = 1, BackBufferHeight = 1, BackBufferFormat = Vortice.Direct3D9.Format.Unknown };
        D9 = d9.CreateDeviceEx(0, DeviceType.Hardware, 0, CreateFlags.HardwareVertexProcessing | CreateFlags.Multithreaded | CreateFlags.FpuPreserve, pp);
    }
    static byte[] Compile(string src, string entry, string profile)
    {
        var name = $"shader-{entry}-{src.GetHashCode2():x8}.bin"; var p = Path.Combine(Store.Dir, name);
        if (File.Exists(p)) return File.ReadAllBytes(p);
        var hr = Compiler.Compile(src, entry, "Glass.hlsl", profile, out Blob blob, out Blob err);
        if (hr.Failure) throw new InvalidOperationException(entry + ": " + (err != null ? err.AsString() : hr.ToString()));
        var code = blob.AsBytes().ToArray();
        foreach (var old in Directory.GetFiles(Store.Dir, $"shader-{entry}-*.bin")) try { File.Delete(old); } catch { }
        try { File.WriteAllBytes(p, code); } catch { }
        return code;
    }
    static uint GetHashCode2(this string s) { uint h = 2166136261; foreach (var c in s) h = (h ^ c) * 16777619; return h; }

    static void Begin(ID3D11RenderTargetView rtv, int x, int y, int w, int h, int shader, ID3D11BlendState blend, bool list = true)
    {
        Ctx.OMSetRenderTargets(rtv); Ctx.OMSetBlendState(blend); Ctx.RSSetState(null); Ctx.RSSetViewport(x, y, w, h);
        Ctx.IASetPrimitiveTopology(list ? PrimitiveTopology.TriangleList : PrimitiveTopology.TriangleStrip); Ctx.IASetInputLayout(null);
        Ctx.VSSetShader(list ? vs : vsMark); Ctx.PSSetShader(ps[shader]); Ctx.PSSetSampler(0, sampler);
    }
    /// <param name="only">The parts of the target to draw, in its pixels. Null: all of it.</param>
    static void Draw(ID3D11ShaderResourceView from, ID3D11RenderTargetView to, int x, int y, int w, int h, int shader, CopyData d, IEnumerable<RECT>? only = null)
    {
        Ctx.UpdateSubresource(d, copyCb); Begin(to, x, y, w, h, shader, noBlend); Ctx.PSSetConstantBuffer(1, copyCb); Ctx.PSSetShaderResource(0, from);
        if (only == null) Ctx.Draw(3, 0); else { Ctx.RSSetState(cutter); foreach (var r in only) { Ctx.RSSetScissorRect(r.L, r.T, r.W, r.H); Ctx.Draw(3, 0); } Ctx.RSSetState(null); } Ctx.PSUnsetShaderResource(0); Ctx.OMSetRenderTargets(None!);
    }
    /// <summary>Copies a picture as it is on the screen into one that holds linear light, or a part of such a one (given in 0..1) back into screen values.</summary>
    public static void Take(ID3D11ShaderResourceView from, ID3D11RenderTargetView to, int w, int h, float white, IEnumerable<RECT>? only = null) => Draw(from, to, 0, 0, w, h, 0, new CopyData { Du = 1f / w, Dv = 1f / h, Sigma = white }, only);
    public static void Probe(ID3D11ShaderResourceView from, ID3D11RenderTargetView to, int x, int y, int w, int h, float u, float v, float uw, float vh, float lod) => Draw(from, to, x, y, w, h, 1, new CopyData { Du = uw / w, Dv = vh / h, U = u - x * uw / w, V = v - y * vh / h, Lod = lod });
    /// <param name="sigma">In pixels of the target.</param>
    public static void Blur(ID3D11ShaderResourceView from, ID3D11RenderTargetView to, int w, int h, float lod, float sigma, bool down, IEnumerable<RECT>? only = null) => Draw(from, to, 0, 0, w, h, 2, new CopyData { Du = 1f / w, Dv = 1f / h, Lod = lod, Sigma = Math.Max(sigma, .3f), DirX = down ? 0 : 1f / w, DirY = down ? 1f / h : 0 }, only);

    /// <summary>Marks where there is text. <paramref name="to"/> is an eighth of the window's size.</summary>
    public static void Text(ID3D11RenderTargetView to, int w, int h, ID3D11Buffer glass, float[] marks, int count)
    {
        Ctx.ClearRenderTargetView(to, new Vortice.Mathematics.Color4(0, 0, 0, 0)); if (count == 0) return; fixed (float* p = marks) Ctx.UpdateSubresource(markCb, 0, null, (nint)p, 0, 0);
        Begin(to, 0, 0, w, h, 3, most, false); Ctx.VSSetConstantBuffer(0, glass); Ctx.PSSetConstantBuffer(0, glass); Ctx.VSSetConstantBuffer(3, markCb); Ctx.DrawInstanced(4, (uint)count, 0, 0); Ctx.OMSetRenderTargets(None!);
    }
    public readonly record struct Part(int From, int To, RECT Glass, RECT Shadow);
    /// <summary>Draws the panels group by group, each only where it is.</summary>
    public static void Glass(ID3D11RenderTargetView to, int w, int h, ID3D11Buffer cb, ID3D11ShaderResourceView bg, ID3D11ShaderResourceView soft, ID3D11ShaderResourceView text, List<Part> parts, ID3D11ShaderResourceView? clock, RECT clockAt)
    {
        Ctx.ClearRenderTargetView(to, new Vortice.Mathematics.Color4(0, 0, 0, 0)); Begin(to, 0, 0, w, h, 4, most); Ctx.RSSetState(cutter); Ctx.PSSetConstantBuffer(0, cb); Ctx.PSSetConstantBuffer(2, partCb);
        void Each(bool shadow) { foreach (var p in parts) { var r = shadow ? p.Shadow : p.Glass; if (r.W <= 0 || r.H <= 0) continue; Ctx.UpdateSubresource(new PartData { From = p.From, To = p.To }, partCb); Ctx.RSSetScissorRect(r.L, r.T, r.W, r.H); Ctx.Draw(3, 0); } }
        Each(true);
        Ctx.OMSetBlendState(over); Ctx.PSSetShaderResource(0, bg); Ctx.PSSetShaderResource(2, soft); Ctx.PSSetShaderResource(3, text); Ctx.PSSetShader(ps[5]); Each(false);
        if (clock != null && clockAt.W > 0 && clockAt.H > 0) { Ctx.PSSetShaderResource(1, clock); Ctx.PSSetShader(ps[6]); Ctx.RSSetScissorRect(clockAt.L, clockAt.T, clockAt.W, clockAt.H); Ctx.Draw(3, 0); }
        Ctx.PSUnsetShaderResource(0); Ctx.PSUnsetShaderResource(2); Ctx.PSUnsetShaderResource(3); Ctx.RSSetState(null); Ctx.OMSetRenderTargets(None!);
    }
    /// <summary>Has the driver give up the memory it keeps for later. Every pass sets all it needs, so nothing is lost by clearing.</summary>
    public static void Trim() { Ctx.ClearState(); Ctx.Flush(); using var d = Dev.QueryInterfaceOrNull<IDXGIDevice3>(); d?.Trim(); }
    /// <summary>Blocks without using the CPU until everything drawn so far is finished.</summary>
    public static void Finish()
    {
        // WPF must not read the shared surface before the GPU has finished with it.
        ctx4.Signal(fence, ++ticket); Ctx.Flush(); if (fence.CompletedValue >= ticket) return; fence.SetEventOnCompletion(ticket, done.SafeWaitHandle.DangerousGetHandle()); done.WaitOne(30);
    }
}
