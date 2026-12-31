using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Droplet;

/// <summary>
/// Something to look at through the glass: the wallpaper, or a whole screen with its windows. Kept at half size in linear light, together with
/// a blurred version. That one is made once for each new picture, so the glass itself has little to do while it moves.
/// </summary>
public sealed class Picture : IDisposable
{
    public const float LodBias = 1;                // half size
    /// <summary>What it covers, in screen pixels.</summary>
    public RECT Bounds;
    public ID3D11ShaderResourceView? View { get; private set; }
    /// <summary>The blurred versions: one for ordinary glass, and a stronger one for windows full of text.</summary>
    public sealed class Blurred { public ID3D11ShaderResourceView? View; public int W, H; internal readonly ID3D11Texture2D?[] Tex = new ID3D11Texture2D?[2]; internal readonly ID3D11RenderTargetView?[] To = new ID3D11RenderTargetView?[2]; internal ID3D11ShaderResourceView? Half; internal float Sigma = -1; internal int Level; internal bool Stale; internal bool Whole; }   // Whole: all of it was made once, so parts can be renewed
    readonly Blurred light = new(), strong = new();
    public int Width { get; private set; } public int Height { get; private set; }
    ID3D11Texture2D? tex; ID3D11RenderTargetView? rtv; int gen;

    static ID3D11Texture2D Make(int w, int h, bool mips) => Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)w, (uint)h, 1, mips ? 0u : 1u, BindFlags.ShaderResource | BindFlags.RenderTarget, miscFlags: mips ? ResourceOptionFlags.GenerateMips : ResourceOptionFlags.None));
    static ID3D11RenderTargetView To(ID3D11Texture2D t) => Gfx.Dev.CreateRenderTargetView(t, new RenderTargetViewDescription(RenderTargetViewDimension.Texture2D, Format.R16G16B16A16_Float, 0));
    /// <summary>Takes over a new picture, given at full or half size.</summary>
    /// <param name="white">See <see cref="IFeed.White"/>.</param>
    /// <param name="only">The parts that are needed, in screen pixels from the corner of the picture. The others stay as they were. Null: everything.</param>
    public void Take(ID3D11ShaderResourceView from, int fullW, int fullH, float white = 0, List<RECT>? only = null)
    {
        int w = Math.Max(fullW / 2, 1), h = Math.Max(fullH / 2, 1);
        if (tex == null || Width != w || Height != h || gen != Gfx.Generation) { Dispose(); gen = Gfx.Generation; Width = w; Height = h; tex = Make(w, h, true); View = Gfx.Dev.CreateShaderResourceView(tex); rtv = To(tex); }
        else if (only != null && Fits(only)) { parts = only; Gfx.Take(from, rtv!, w, h, white, Scaled(only, 1, w, h)); Gfx.Ctx.GenerateMips(View!); light.Stale = strong.Stale = true; return; }
        parts = null; Gfx.Take(from, rtv!, w, h, white); Gfx.Ctx.GenerateMips(View!); light.Stale = strong.Stale = true;
    }
    List<RECT>? parts;
    /// <summary>Everything in this area is as new as the last frame.</summary>
    public bool Has(RECT r) => parts == null || parts.Any(p => p.L <= r.L && p.T <= r.T && p.R >= r.R && p.B >= r.B);
    /// <summary>Taking parts only pays if they are much smaller than the whole.</summary>
    bool Fits(List<RECT> l) => l.Sum(r => (double)r.W * r.H) < .6 * Bounds.W * Bounds.H;
    /// <param name="level">How often the target was halved.</param>
    static IEnumerable<RECT>? Scaled(List<RECT>? l, int level, int w, int h) => l?.Select(r => new RECT(Math.Clamp(r.L >> level, 0, w), Math.Clamp(r.T >> level, 0, h), Math.Clamp((r.R >> level) + 1, 0, w), Math.Clamp((r.B >> level) + 1, 0, h)));
    internal void Touch() { Gfx.Ctx.GenerateMips(View!); light.Stale = strong.Stale = true; }
    public bool Current => View != null && gen == Gfx.Generation;
    /// <summary>How far from the glass, in screen pixels, a change can still be seen in it. Its brightness follows an average made of cells of 64 pixels and more, and up to three and a half of them count. Stronger blurs get
    /// one more, because the cells do not fit a picture of odd size exactly.</summary>
    public int Reach(bool deep) { int l = Math.Max((deep ? strong : light).Level, 1); return (l > 1 ? 144 : 112) << l; }
    /// <summary>How much further the blur itself looks.</summary>
    public int Spread(bool deep) { var b = deep ? strong : light; return (int)(Math.Max(b.Sigma, 1) * 3) + (8 << Math.Max(b.Level, 1)); }
    /// <summary>The blurred version of this picture with this strength, made only if it is not there yet.</summary>
    /// <param name="sigma">In screen pixels.</param>
    public Blurred Blur(float sigma, bool deep)
    {
        var b = deep ? strong : light; if (!Current || (!b.Stale && Math.Abs(sigma - b.Sigma) < .05f)) return b; b.Stale = false; b.Sigma = sigma;
        // On a smaller copy a wide blur needs fewer samples; one that is too small would lose detail the glass should show.
        int l = Math.Clamp((int)Math.Floor(Math.Log2(Math.Max(sigma, 1) / 1.6)), 1, 4), w = Math.Max(Width * 2 >> l, 1), h = Math.Max(Height * 2 >> l, 1);
        if (b.View == null || l != b.Level) { Free(b); b.Sigma = sigma; b.Level = l; b.W = w; b.H = h; for (int i = 0; i < 2; i++) { b.Tex[i] = Make(w, h, i == 1); b.To[i] = To(b.Tex[i]!); } b.Half = Gfx.Dev.CreateShaderResourceView(b.Tex[0]!); b.View = Gfx.Dev.CreateShaderResourceView(b.Tex[1]!); }
        // Shrinking and enlarging blur a little by themselves.
        float s = MathF.Sqrt(MathF.Max(sigma * sigma / (1 << 2 * l) - .42f, .09f)); var only = b.Whole ? Scaled(parts, l, w, h)?.ToList() : null; Gfx.Blur(View!, b.To[0]!, w, h, l - 1, s, false, only); Gfx.Blur(b.Half!, b.To[1]!, w, h, 0, s, true, only); b.Whole = true; Gfx.Ctx.GenerateMips(b.View); return b;
    }
    static void Free(Blurred b) { b.View?.Dispose(); b.Half?.Dispose(); for (int i = 0; i < 2; i++) { b.To[i]?.Dispose(); b.Tex[i]?.Dispose(); b.To[i] = null; b.Tex[i] = null; } b.View = null; b.Half = null; b.Sigma = -1; b.Whole = false; }
    public void Dispose() { Free(light); Free(strong); View?.Dispose(); rtv?.Dispose(); tex?.Dispose(); View = null; rtv = null; tex = null; }
}

/// <summary>Average colours of a picture on a coarse grid, read back without waiting for the graphics card: the answer comes with the next request.</summary>
public sealed class Probe : IDisposable
{
    readonly int parts; ID3D11Texture2D? tex, staging; ID3D11RenderTargetView? rtv; int gen; bool asked;
    public Probe(int parts) => this.parts = parts;
    /// <param name="ask">For each part, the area of the picture (0..1) it stands for.</param>
    /// <param name="wait">Wait for the answer to this very request.</param>
    /// <returns>Theme.GW x Theme.GH BGRA pixels for each part, one after the other, or null if there is no answer yet.</returns>
    public byte[]? Read(Picture p, IReadOnlyList<(float u, float v, float w, float h)> ask, bool wait = false)
    {
        if (gen != Gfx.Generation) { Dispose(); gen = Gfx.Generation; }
        uint ph = (uint)(Theme.GH * parts); if (tex == null) { tex = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, Theme.GW, ph, 1, 1, BindFlags.RenderTarget)); rtv = Gfx.Dev.CreateRenderTargetView(tex); staging = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, Theme.GW, ph, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read)); }
        var px = asked && !wait ? Map() : null;
        for (int i = 0; i < ask.Count; i++) { var a = ask[i]; Gfx.Probe(p.View!, rtv!, 0, i * Theme.GH, Theme.GW, Theme.GH, a.u, a.v, a.w, a.h, Math.Max(MathF.Log2(a.w * p.Width / Theme.GW), 0)); }
        Gfx.Ctx.CopyResource(staging!, tex); asked = true; return wait ? Map() : px;
    }
    byte[] Map()
    {
        var m = Gfx.Ctx.Map(staging!, 0, MapMode.Read); int row = Theme.GW * 4; var px = new byte[row * Theme.GH * parts];
        for (int y = 0; y < Theme.GH * parts; y++) System.Runtime.InteropServices.Marshal.Copy(m.DataPointer + y * (int)m.RowPitch, px, y * row, row); Gfx.Ctx.Unmap(staging!, 0); return px;
    }
    public void Dispose() { tex?.Dispose(); staging?.Dispose(); rtv?.Dispose(); tex = staging = null; rtv = null; asked = false; }
}
