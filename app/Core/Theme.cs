using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Droplet;

/// <summary>
/// Colours for one monitor, taken from its wallpaper. Brushes are shared and animated in place,
/// so every element that uses them follows a wallpaper change without being rebuilt.
/// A new visual theme would supply its own palette here and its own pixel shader.
/// </summary>
public sealed class Theme
{
    public const int GW = 48, GH = 30;
    public readonly SolidColorBrush Ink = new(), Ink2 = new(), Accent = new(), OnAccent = new(), Line = new(), Fill = new(), Fill2 = new(), Groove = new(), Solid = new(), Sky = new(), Halo = new();
    public bool Dark { get; private set; }
    public float[] Tint = [1, 1, 1], ClockInk = [.1f, .2f, .2f];
    public event Action? Changed;
    readonly float[] lum = new float[GW * GH];
    double hue = 150, chroma = .1, mean = -1;
    double usedHue, usedMean = -9; DateTime applied; bool skyDark, ready;

    /// <summary>Feed a GW x GH grid of BGRA pixels, top row first.</summary>
    public void Sample(ReadOnlySpan<byte> px)
    {
        Span<double> w = stackalloc double[24], a = stackalloc double[24], b = stackalloc double[24];
        w.Clear(); a.Clear(); b.Clear(); double sum = 0;
        for (int i = 0; i < lum.Length; i++)
        {
            double B = px[i * 4] / 255.0, G = px[i * 4 + 1] / 255.0, R = px[i * 4 + 2] / 255.0;
            lum[i] = (float)(.299 * R + .587 * G + .114 * B); sum += lum[i];
            var (_, x, y) = OkLab(R, G, B); double c = Math.Sqrt(x * x + y * y), h = (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
            double k = Math.Pow(Math.Max(c - .022, 0), 1.5); int n = (int)(h / 15) % 24; w[n] += k; a[n] += x * k; b[n] += y * k;
        }
        int best = 0; for (int i = 1; i < 24; i++) if (w[i] > w[best]) best = i;
        if (w[best] > 1e-4)
        {
            hue = (Math.Atan2(b[best], a[best]) * 180 / Math.PI + 360) % 360;
            chroma = Math.Clamp(Math.Sqrt(a[best] * a[best] + b[best] * b[best]) / w[best] * 1.8, .10, .15);
            if (hue is > 95 and < 150) hue += (152 - hue) * .75;   // yellow-greens turn muddy once darkened for text
        }
        else { chroma = .04; hue = 230; }
        mean = sum / lum.Length;
        // A moving wallpaper changes a little on every frame. Following each step would keep the whole interface repainting,
        // so recolour at once for a real change and otherwise only every few seconds.
        double turn = Math.Abs((hue - usedHue + 540) % 360 - 180);
        if (!ready || Math.Abs(mean - usedMean) > .06 || (DateTime.Now - applied).TotalSeconds > (turn > 12 ? 1.5 : 4)) Apply();
    }

    public void Apply()
    {
        if (mean < 0) mean = .6; usedHue = hue; usedMean = mean; applied = DateTime.Now;
        var tone = Store.S.Tone;
        // A small dead zone stops the look from flipping back and forth on mid-grey wallpapers.
        Dark = tone == "dark" || (tone != "light" && mean < (ready ? (Dark ? .56 : .48) : .52));
        double sky = Under(0, .05, .24, .2); skyDark = sky < (ready ? (skyDark ? .60 : .50) : .55);
        double h = hue, c = chroma;
        if (Dark)
        {
            Set(Ink, .975, .008, h); Set(Ink2, .85, .02, h); Set(Accent, .82, c, h); Set(OnAccent, .22, .04, h);
            Set(Line, 1, 0, h, .14); Set(Fill, 1, 0, h, .09); Set(Fill2, 1, 0, h, .20); Set(Groove, 1, 0, h, .18); Set(Solid, .25, .02, h, .95);
            Tint = Rgb(.19, .022, h);
        }
        else
        {
            Set(Ink, .27, .035, h); Set(Ink2, .41, .03, h); Set(Accent, .53, c, h); Set(OnAccent, 1, 0, h);
            Set(Line, .30, .03, h, .13); Set(Fill, 1, 0, h, .40); Set(Fill2, 1, 0, h, .72); Set(Groove, .30, .04, h, .15); Set(Solid, .985, .006, h, .95);
            Tint = Rgb(.985, .008, h);
        }
        if (skyDark) { Set(Sky, .985, .008, h); Set(Halo, .1, 0, h); } else { Set(Sky, .25, .035, h); Set(Halo, 1, 0, h); }
        ClockInk = skyDark ? Rgb(.99, .012, h) : Rgb(.34, .075, h); ClockDark = skyDark;
        ready = true; Changed?.Invoke();
    }
    public bool ClockDark { get; private set; }

    /// <summary>Average wallpaper brightness under a rectangle, all values 0..1 of the monitor.</summary>
    public double Under(double x, double y, double w, double h)
    {
        int x0 = Math.Clamp((int)(x * GW), 0, GW - 1), x1 = Math.Clamp((int)((x + w) * GW), 0, GW - 1), y0 = Math.Clamp((int)(y * GH), 0, GH - 1), y1 = Math.Clamp((int)((y + h) * GH), 0, GH - 1);
        double s = 0; int n = 0;
        for (int j = y0; j <= y1; j++) for (int i = x0; i <= x1; i++) { s += lum[j * GW + i]; n++; }
        return s / Math.Max(n, 1);
    }
    /// <summary>How much tint a panel needs there so that its text stays readable.</summary>
    public double TintFor(double x, double y, double w, double h, double extra)
    {
        double b = .66 + (.10 - .66) * Store.S.Clarity / 100.0 + extra, L = Under(x, y, w, h);
        double need = Dark ? (L - .25) / Math.Max(L - .07, .01) : (.76 - L) / (.98 - L);
        return Math.Clamp(Math.Max(b, need), 0, .92);
    }

    void Set(SolidColorBrush b, double L, double C, double h, double alpha = 1)
    {
        var c = Rgb(L, C, h); var to = Color.FromArgb((byte)(alpha * 255), (byte)(c[0] * 255), (byte)(c[1] * 255), (byte)(c[2] * 255));
        if (!ready) { b.Color = to; return; }
        var now = b.Color; if (Math.Max(Math.Max(Math.Abs(now.R - to.R), Math.Abs(now.G - to.G)), Math.Max(Math.Abs(now.B - to.B), Math.Abs(now.A - to.A))) > 5) b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(450)));
    }
    static double Lin(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
    static (double, double, double) OkLab(double r, double g, double b)
    {
        r = Lin(r); g = Lin(g); b = Lin(b);
        double l = Math.Cbrt(.4122 * r + .5363 * g + .0515 * b), m = Math.Cbrt(.2119 * r + .6807 * g + .1074 * b), s = Math.Cbrt(.0883 * r + .2817 * g + .6300 * b);
        return (.2105 * l + .7936 * m - .0041 * s, 1.978 * l - 2.4286 * m + .4506 * s, .0259 * l + .7828 * m - .8087 * s);
    }
    static float[] Rgb(double L, double C, double h)
    {
        double a = C * Math.Cos(h * Math.PI / 180), b = C * Math.Sin(h * Math.PI / 180);
        double l = Math.Pow(L + .3963 * a + .2158 * b, 3), m = Math.Pow(L - .1056 * a - .0639 * b, 3), s = Math.Pow(L - .0895 * a - 1.2915 * b, 3);
        static float G(double c) => (float)Math.Clamp(c <= .0031 ? 12.92 * c : 1.055 * Math.Pow(Math.Max(c, 0), 1 / 2.4) - .055, 0, 1);
        return [G(4.0767 * l - 3.3077 * m + .2310 * s), G(-1.2684 * l + 2.6098 * m - .3413 * s), G(-.0042 * l - .7034 * m + 1.7076 * s)];
    }
}
