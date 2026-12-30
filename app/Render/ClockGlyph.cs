using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Droplet;

/// <summary>The time as a texture: sharp digits in the top half, a blurred copy (used as height) below.</summary>
public sealed class ClockGlyph
{
    const double Px = 256;
    public ID3D11ShaderResourceView? View { get; private set; }
    public double Ratio { get; private set; } = 2.2;     // width divided by font size
    string shown = ""; int gen;

    public bool Update(string text)
    {
        if (text == shown && gen == Gfx.Generation) return false; shown = text; gen = Gfx.Generation;
        var face = new Typeface(Kit.Num, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal); double colon = Px * .27, w = 0;
        var parts = text.Select(c => (c, t: new FormattedText(c.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, Px, Brushes.White, 1))).ToList();
        double Adv(char c, FormattedText t) => c == ':' ? colon : t.WidthIncludingTrailingWhitespace * (c == '1' ? .92 : .985);
        foreach (var (c, t) in parts) w += Adv(c, t);
        Ratio = w / Px; int cw = (int)(w + Px * .24), ch = (int)(Px * 1.2);
        var v = new DrawingVisual();
        using (var g = v.RenderOpen())
        {
            g.DrawRectangle(Brushes.Black, null, new Rect(0, 0, cw, ch)); double x = Px * .12;
            foreach (var (c, t) in parts)
            {
                double a = Adv(c, t);
                if (c == ':') { foreach (var k in new[] { .36, .66 }) g.DrawEllipse(Brushes.White, null, new Point(x + a / 2, Px * (.1 + k)), Px * .058, Px * .058); }
                else g.DrawText(t, new Point(x + (a - t.WidthIncludingTrailingWhitespace) / 2, Px * .96 - t.Baseline));
                x += a;
            }
        }
        var bmp = new RenderTargetBitmap(cw, ch, 96, 96, PixelFormats.Pbgra32); bmp.Render(v);
        var px = new byte[cw * ch * 4]; bmp.CopyPixels(px, cw * 4, 0);
        var o = new byte[cw * ch * 2]; var f = new float[cw * ch];
        for (int i = 0; i < f.Length; i++) { o[i] = px[i * 4]; f[i] = px[i * 4]; }
        for (int i = 0; i < 3; i++) { Box(f, cw, ch, 6, true); Box(f, cw, ch, 6, false); }
        for (int i = 0; i < f.Length; i++) o[cw * ch + i] = (byte)Math.Clamp(f[i], 0, 255);
        View?.Dispose();
        var pin = GCHandle.Alloc(o, GCHandleType.Pinned);
        try
        {
            using var t = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, (uint)cw, (uint)ch * 2, 1, 1, BindFlags.ShaderResource), [new SubresourceData(pin.AddrOfPinnedObject(), (uint)cw)]);
            View = Gfx.Dev.CreateShaderResourceView(t);
        }
        finally { pin.Free(); }
        return true;
    }
    public void Dispose() { View?.Dispose(); View = null; }
    static void Box(float[] f, int w, int h, int r, bool horizontal)
    {
        int n = horizontal ? w : h, m = horizontal ? h : w, st = horizontal ? 1 : w; var line = new float[n]; float k = 1f / (2 * r + 1);
        for (int j = 0; j < m; j++)
        {
            int b = horizontal ? j * w : j; float s = 0;
            for (int i = -r; i <= r; i++) s += f[b + Math.Clamp(i, 0, n - 1) * st];
            for (int i = 0; i < n; i++) { line[i] = s * k; s += f[b + Math.Min(i + r + 1, n - 1) * st] - f[b + Math.Max(i - r, 0) * st]; }
            for (int i = 0; i < n; i++) f[b + i * st] = line[i];
        }
    }
}
