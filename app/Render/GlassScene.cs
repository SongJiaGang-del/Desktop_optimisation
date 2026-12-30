using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Droplet;

/// <summary>A piece of glass with spring motion, and optionally the WPF content that sits on it.</summary>
public sealed class Panel
{
    public double X, Y, W, H, TX, TY, TW, TH, R = 27, Extra, K, A = .3, TA = .3, Opacity = 1;
    double vx, vy, vw, vh;
    public bool On, Free;                          // Free: position is set directly, no springs
    public Point? Origin;
    public Canvas? Host;
    public FrameworkElement? Body;
    public readonly List<(FrameworkElement el, int at)> Reveals = [];
    readonly RectangleGeometry clip = new();

    public T At<T>(int level, T el) where T : FrameworkElement { Reveals.Add((el, level)); return el; }
    public void Reveal(int level)
    {
        foreach (var (el, at) in Reveals)
        {
            var v = level >= at ? Visibility.Visible : Visibility.Collapsed; if (el.Visibility == v) continue;
            el.Visibility = v; if (v == Visibility.Visible) Kit.FadeIn(el);
        }
    }
    public Size Natural(double? width = null)
    {
        if (width is { } w) Body!.Width = w;
        // Settle pending changes deep inside first; measuring the outer element alone would return its old size.
        Body!.UpdateLayout(); Body.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return Body.DesiredSize;
    }
    public void Target(double x, double y, double w, double h)
    {
        if (!On)
        {
            On = true;
            if (W < 2) { var o = Origin ?? new Point(x + w / 2, y); X = o.X - 14; Y = o.Y; W = 28; H = 14; vx = vy = vw = vh = 0; }
        }
        TX = x; TY = y; TW = w; TH = h;
    }
    public void Leave(double x, double y) { if (On) { On = false; TX = x - 8; TY = y; TW = 16; TH = 8; } }
    public void Snap() { X = TX; Y = TY; W = TW; H = TH; vx = vy = vw = vh = 0; K = 0; A = TA; if (!On) W = H = 0; Place(); }

    public double Step(double dt, bool lite)
    {
        if (Free) { A = TA; return 0; }
        double st = lite ? 420 : 230, da = lite ? 41 : 23, move = 0, h = dt / 3;
        for (int i = 0; i < 3; i++) { move += Spring(ref X, ref vx, TX, st, da, h) + Spring(ref Y, ref vy, TY, st, da, h) + Spring(ref W, ref vw, TW, st, da, h) + Spring(ref H, ref vh, TH, st, da, h); }
        if (Math.Abs(TA - A) > .002) { A += (TA - A) * Math.Min(1, dt * 10); move += .1; } else A = TA;
        // Moving glass turns liquid: neighbours merge, then part again as it comes to rest.
        K += (Math.Clamp(move * 5 - .4, 0, 46) - K) * Math.Min(1, dt * 14); if (K < .3) K = 0; else move += .01;
        if (!On && W <= 18) W = H = 0;
        Place(); return move;
    }
    static double Spring(ref double p, ref double v, double t, double st, double da, double dt)
    {
        v += ((t - p) * st - v * da) * dt; p += v * dt;
        if (Math.Abs(v) < .6 && Math.Abs(t - p) < .06) { p = t; v = 0; return 0; }
        return Math.Abs(v) * .016 + Math.Abs(t - p) * .1;
    }
    public bool Shown => W > 2 && H > 2 && (On || W > 18);
    void Place()
    {
        if (Host == null) return;
        var vis = Shown ? Visibility.Visible : Visibility.Hidden; if (Host.Visibility != vis) Host.Visibility = vis; if (!Shown) return;
        Canvas.SetLeft(Host, X); Canvas.SetTop(Host, Y); Host.Width = Math.Max(W, 0); Host.Height = Math.Max(H, 0);
        clip.Rect = new Rect(0, 0, Math.Max(W, 0), Math.Max(H, 0)); clip.RadiusX = clip.RadiusY = Math.Min(R, Math.Min(W, H) / 2); Host.Clip ??= clip;
    }
}

/// <summary>Draws all panels of one window in a single pass and shows the result through WPF.</summary>
public sealed unsafe class GlassScene : Grid
{
    const int N = 32;                              // the same number as in Glass.hlsl
    [StructLayout(LayoutKind.Sequential)]
    struct Data
    {
        public float ResX, ResY, OrgX, OrgY, WallX, WallY, LightX, LightY;
        public fixed float Clock[4]; public fixed float Tint[4]; public fixed float Ink[4];
        public float Px, Blur, Refract, Full; public int Count; public float LodBias, Shadow, P1;
        public fixed float Rect[N * 4]; public fixed float Prop[N * 4];
    }
    readonly D3DImage image = new(); readonly Image view;
    RECT place; readonly double scale; readonly Monitor mon;
    public readonly Canvas Root = new();
    public readonly List<Panel> Panels = [];
    public readonly Theme Theme;
    public Func<double, double>? Extra;            // extra motion each frame (the Dock); returns how much moved
    public ClockGlyph? Clock; public Rect ClockRect;
    internal double last; internal string Label => $"{place.W}x{place.H}";
    /// <summary>Windows that float above apps must not draw a shadow: even a faint pixel takes the clicks meant for the app below.</summary>
    public bool Shadow = true;
    public bool Paused, Dirty = true, Awake = true;
    ID3D11Texture2D? tex; ID3D11RenderTargetView? rtv; ID3D11Buffer? cb; Vortice.Direct3D9.IDirect3DTexture9? tex9; int gen;
    public static double LightX = -.55, LightY = -.83;

    /// <param name="place">Window rectangle in physical screen pixels.</param>
    public GlassScene(Theme theme, Monitor mon, RECT place)
    {
        Theme = theme; this.mon = mon; this.place = place; scale = mon.Scale;
        view = new Image { Source = image, Stretch = Stretch.Fill, IsHitTestVisible = false }; Children.Add(view); Children.Add(Root);
        theme.Changed += OnTheme; image.IsFrontBufferAvailableChanged += (_, _) => { if (image.IsFrontBufferAvailable) { Release(); Wake(); } };
        Loop.Add(this);
    }
    public Panel Add(double r, FrameworkElement? body = null, double extra = 0)
    {
        var p = new Panel { R = r, Extra = extra };
        if (body != null) { p.Body = body; p.Host = new Canvas { Visibility = Visibility.Hidden, Background = Brushes.Transparent }; p.Host.Children.Add(body); Root.Children.Add(p.Host); }
        Panels.Add(p); return p;
    }
    /// <summary>The window was dragged; keep refraction lined up with the wallpaper.</summary>
    public void MovedTo(int l, int t) { place = new RECT(l, t, l + place.W, t + place.H); Redraw(); }
    void OnTheme() { if (Retint()) Wake(); else Redraw(); }
    /// <summary>Works out how much tint each panel needs. Returns true if any of them changed noticeably.</summary>
    public bool Retint()
    {
        bool any = false;
        double ox = (place.L - mon.Bounds.L) / scale, oy = (place.T - mon.Bounds.T) / scale;
        foreach (var p in Panels) { double a = Theme.TintFor((ox + p.TX) / mon.Width, (oy + p.TY) / mon.Height, p.TW / mon.Width, p.TH / mon.Height, p.Extra); if (Math.Abs(a - p.TA) > .015) { p.TA = a; any = true; } }
        return any;
    }
    public void Wake() { Awake = Dirty = true; Loop.Kick(); }
    public void Redraw() { Dirty = true; Loop.Kick(); }

    /// <summary>Advances motion and submits drawing. Returns true if <see cref="Present"/> must follow.</summary>
    public bool Frame(double dt)
    {
        if (Awake)
        {
            bool lite = !App.Full; double move = 0;
            foreach (var p in Panels) move += p.Step(dt, lite);
            if (Extra != null) move += Extra(dt);
            last = move; if (move < .002) Awake = false; Dirty = true;
        }
        if (!Dirty || Paused) return false; Dirty = false;
        try { return Draw(); } catch (Exception e) { Log.Write("draw", e); App.GraphicsFailed(); return false; }
    }
    void Alloc()
    {
        Release(); gen = Gfx.Generation; uint w = (uint)Math.Max(place.W, 1), h = (uint)Math.Max(place.H, 1);
        tex = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, w, h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource, miscFlags: ResourceOptionFlags.Shared));
        rtv = Gfx.Dev.CreateRenderTargetView(tex); cb = Gfx.Dev.CreateBuffer(new BufferDescription((uint)sizeof(Data), BindFlags.ConstantBuffer));
        nint share; using (var r = tex.QueryInterface<IDXGIResource>()) share = r.SharedHandle;
        tex9 = Gfx.D9.CreateTexture(w, h, 1, Vortice.Direct3D9.Usage.RenderTarget, Vortice.Direct3D9.Format.A8R8G8B8, Vortice.Direct3D9.Pool.Default, ref share);
        using var surf = tex9.GetSurfaceLevel(0);
        image.Lock(); image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, surf.NativePointer, true); image.Unlock();
    }
    void Release()
    {
        if (tex == null) return;
        image.Lock(); image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, 0); image.Unlock();
        tex9?.Dispose(); rtv?.Dispose(); cb?.Dispose(); tex.Dispose(); tex = null;
    }
    bool Draw()
    {
        var wall = App.Wall; if (wall?.View == null || !image.IsFrontBufferAvailable) return false; bool all = false;
        if (tex == null || gen != Gfx.Generation) { Alloc(); all = true; }
        bool full = App.Full; var s = Store.S; float k = (float)scale; Data d = default;
        d.ResX = place.W; d.ResY = place.H; d.OrgX = place.L - wall.Bounds.L; d.OrgY = place.T - wall.Bounds.T; d.WallX = wall.Bounds.W; d.WallY = wall.Bounds.H;
        double l = Math.Sqrt(LightX * LightX + LightY * LightY); d.LightX = (float)(LightX / l); d.LightY = (float)(LightY / l);
        for (int i = 0; i < 3; i++) { d.Tint[i] = Theme.Tint[i]; d.Ink[i] = Theme.ClockInk[i]; }
        d.Tint[3] = Theme.Dark ? 1 : 0; d.Ink[3] = Theme.ClockDark ? 1 : 0;
        d.Px = k; d.Blur = 34 + (9 - 34) * s.Clarity / 100f; d.Refract = full ? s.Refract / 100f : 0; d.Full = full ? 1 : 0; d.LodBias = Wallpaper.LodBias; d.Shadow = Shadow ? 1 : 0;
        if (Clock?.View != null) { d.Clock[0] = (float)ClockRect.X * k; d.Clock[1] = (float)ClockRect.Y * k; d.Clock[2] = (float)ClockRect.Width * k; d.Clock[3] = (float)ClockRect.Height * k; }
        foreach (var p in Panels)
        {
            if (d.Count >= N || !p.Shown || p.Opacity < .004) continue; int i = d.Count++ * 4;
            d.Rect[i] = (float)(p.X + p.W / 2) * k; d.Rect[i + 1] = (float)(p.Y + p.H / 2) * k; d.Rect[i + 2] = (float)p.W / 2 * k; d.Rect[i + 3] = (float)p.H / 2 * k;
            d.Prop[i] = (float)p.R * k; d.Prop[i + 1] = (float)p.A; d.Prop[i + 2] = (float)p.K * k; d.Prop[i + 3] = (float)p.Opacity;
        }
        Gfx.Ctx.UpdateSubresource(d, cb!);
        Gfx.Glass(rtv!, place.W, place.H, cb!, wall.View, Clock?.View);
        // Refresh only the glass and its shadow: copying whole windows is what costs time.
        now.Clear(); if (all) now.Add(new Int32Rect(0, 0, place.W, place.H)); else { for (int i = 0; i < d.Count; i++) { float m = (30 + d.Prop[i * 4 + 2] / k * .3f) * k; Mark(d.Rect[i * 4] - d.Rect[i * 4 + 2] - m, d.Rect[i * 4 + 1] - d.Rect[i * 4 + 3] - m, d.Rect[i * 4] + d.Rect[i * 4 + 2] + m, d.Rect[i * 4 + 1] + d.Rect[i * 4 + 3] + m + 10 * k); } if (d.Clock[2] > 0) Mark(d.Clock[0], d.Clock[1], d.Clock[0] + d.Clock[2], d.Clock[1] + d.Clock[3]); }
        return true;
    }
    readonly List<Int32Rect> now = [], old = [];
    void Mark(float l, float t, float r, float b) { int x = Math.Clamp((int)l, 0, place.W), y = Math.Clamp((int)t, 0, place.H), w = Math.Clamp((int)r + 1, 0, place.W) - x, h = Math.Clamp((int)b + 1, 0, place.H) - y; if (w > 0 && h > 0) now.Add(new Int32Rect(x, y, w, h)); }
    public void Present()
    {
        if (tex == null) return; image.Lock(); foreach (var r in now) image.AddDirtyRect(r); foreach (var r in old) if (!now.Contains(r)) image.AddDirtyRect(r); image.Unlock(); old.Clear(); old.AddRange(now);
    }
    public void Close() { Loop.Remove(this); Theme.Changed -= OnTheme; Release(); }
}

/// <summary>Frame clock shared by all windows. It detaches from WPF when nothing moves, so idle cost is zero.</summary>
public static class Loop
{
    static readonly List<GlassScene> scenes = [], ready = []; static bool on; static TimeSpan last; static int idle;
    public static void Add(GlassScene s) { scenes.Add(s); Kick(); }
    public static void Remove(GlassScene s) => scenes.Remove(s);
    public static void Kick() { idle = 0; if (!on) { on = true; last = default; CompositionTarget.Rendering += Tick; } }
    /// <summary>One redraw for a new wallpaper frame. While nothing else moves it stays out of WPF's per-refresh loop, which would compose every window many times over.</summary>
    public static void RedrawAll() { foreach (var s in scenes) if (!s.Paused) s.Dirty = true; if (on || scenes.Any(s => s.Awake)) Kick(); else Pass(0); }
    static int frames, draws; static double ms; static DateTime since = DateTime.Now;
    internal static void DevOnly(string names) { foreach (var s in scenes) s.Paused = names != "" && !names.Split(',').Contains(s.Label); }
    public static string Report() { double s = (DateTime.Now - since).TotalSeconds; var r = $"{frames / s:F0} ticks/s, {draws / s:F0} window draws/s, {ms / Math.Max(frames, 1):F2} ms per tick, {ms / s / 10:F1}% ui thread; awake: {string.Join(",", scenes.Where(x => x.Awake).Select(x => $"{x.Label} move {x.last:F4}"))}"; frames = draws = 0; ms = 0; since = DateTime.Now; return r; }
    static void Tick(object? o, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime; if (t == last) return;
        double dt = last == default ? .008 : Math.Clamp((t - last).TotalSeconds, .001, .034); last = t;
        if (Pass(dt)) idle = 0; else if (++idle > 0) { on = false; CompositionTarget.Rendering -= Tick; }
    }
    static bool Pass(double dt)
    {
        long at = System.Diagnostics.Stopwatch.GetTimestamp(); bool busy = false;
        ready.Clear(); foreach (var s in scenes.ToArray()) { if (s.Frame(dt)) ready.Add(s); busy |= s.Awake || (s.Dirty && !s.Paused); }
        if (ready.Count > 0) { Gfx.Finish(); foreach (var s in ready) s.Present(); }
        frames++; draws += ready.Count; ms += System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds;
        return busy;
    }
}
