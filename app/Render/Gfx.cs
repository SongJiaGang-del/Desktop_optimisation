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
    static ID3D11PixelShader psGlass = null!, psCopy = null!;
    static ID3D11SamplerState sampler = null!;
    static ID3D11BlendState noBlend = null!;
    static ID3D11Buffer copyCb = null!;
    static ID3D11Fence fence = null!; static ID3D11DeviceContext4 ctx4 = null!; static ulong ticket; static readonly AutoResetEvent done = new(false);
    static readonly ID3D11RenderTargetView? None = null;
    static byte[]? vsCode, glassCode, copyCode;
    public static int Generation { get; private set; }

    [StructLayout(LayoutKind.Sequential)] struct CopyData { public float U, V, Du, Dv, Lod, A, B, C; }
    [DllImport("user32.dll")] static extern nint GetDesktopWindow();

    public static void Init()
    {
        Generation++;
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out var dev, out _, out var ctx).CheckError();
        Dev = dev!; Ctx = ctx!;
        using (var mt = Ctx.QueryInterfaceOrNull<ID3D11Multithread>()) mt?.SetMultithreadProtected(true);
        if (vsCode == null)
        {
            using var s = typeof(Gfx).Assembly.GetManifestResourceStream("Glass.hlsl")!; using var r = new StreamReader(s); var src = r.ReadToEnd();
            vsCode = Compile(src, "VS", "vs_5_0"); glassCode = Compile(src, "PSGlass", "ps_5_0"); copyCode = Compile(src, "PSCopy", "ps_5_0");
        }
        vs = Dev.CreateVertexShader(vsCode); psGlass = Dev.CreatePixelShader(glassCode!); psCopy = Dev.CreatePixelShader(copyCode!);
        sampler = Dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Mirror));
        noBlend = Dev.CreateBlendState(BlendDescription.Opaque);
        copyCb = Dev.CreateBuffer(new BufferDescription((uint)sizeof(CopyData), BindFlags.ConstantBuffer));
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

    static void Begin(ID3D11RenderTargetView rtv, int x, int y, int w, int h, ID3D11PixelShader ps)
    {
        Ctx.OMSetRenderTargets(rtv); Ctx.OMSetBlendState(noBlend); Ctx.RSSetViewport(x, y, w, h);
        Ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList); Ctx.IASetInputLayout(null);
        Ctx.VSSetShader(vs); Ctx.PSSetShader(ps); Ctx.PSSetSampler(0, sampler);
    }
    /// <summary>Draws a region of a texture (given in 0..1) into a viewport of the target.</summary>
    public static void Copy(ID3D11ShaderResourceView from, ID3D11RenderTargetView to, int x, int y, int w, int h, float u, float v, float uw, float vh, float lod)
    {
        var d = new CopyData { Du = uw / w, Dv = vh / h, Lod = lod }; d.U = u - x * d.Du; d.V = v - y * d.Dv;
        Ctx.UpdateSubresource(d, copyCb);
        Begin(to, x, y, w, h, psCopy); Ctx.PSSetConstantBuffer(1, copyCb); Ctx.PSSetShaderResource(0, from);
        Ctx.Draw(3, 0); Ctx.PSUnsetShaderResource(0); Ctx.OMSetRenderTargets(None!);
    }
    public static void Glass(ID3D11RenderTargetView to, int w, int h, ID3D11Buffer cb, ID3D11ShaderResourceView bg, ID3D11ShaderResourceView? clock)
    {
        Begin(to, 0, 0, w, h, psGlass); Ctx.PSSetConstantBuffer(0, cb); Ctx.PSSetShaderResource(0, bg); if (clock != null) Ctx.PSSetShaderResource(1, clock);
        Ctx.Draw(3, 0); Ctx.PSUnsetShaderResource(0); Ctx.OMSetRenderTargets(None!);
    }
    /// <summary>Blocks without using the CPU until everything drawn so far is finished.</summary>
    public static void Finish()
    {
        // WPF must not read the shared surface before the GPU has finished with it.
        ctx4.Signal(fence, ++ticket); Ctx.Flush(); if (fence.CompletedValue >= ticket) return; fence.SetEventOnCompletion(ticket, done.SafeWaitHandle.DangerousGetHandle()); done.WaitOne(30);
    }
}
