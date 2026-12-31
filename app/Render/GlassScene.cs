using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Droplet;

/// <summary>A piece of glass with spring motion, and optionally the WPF content that sits on it.</summary>
public sealed class Panel
{
    public double X, Y, W, H, TX, TY, TW, TH, R = 27, Extra, K, A = .3, TA = .3, Opacity = 1;
    double vx, vy, vw, vh;
    public bool On, Free;                          // Free: position is set directly, no springs
    public bool Quick;                             // closes faster, because it lies in the way of an app
    public bool Hollow;                            // only its shadow is drawn
    public Point? Origin;
    public Canvas? Host;
    public FrameworkElement? Body;
    public readonly List<(FrameworkElement el, int at)> Reveals = [];
    readonly RectangleGeometry clip = new(); readonly TranslateTransform at = new(); internal double Dpi = 1;

    public T At<T>(int level, T el) where T : FrameworkElement { Reveals.Add((el, level)); return el; }
    /// <summary>Parts that are left out for the time being, whatever the level.</summary>
    public Func<FrameworkElement, bool>? Without;
    public void Reveal(int level)
    {
        foreach (var (el, at) in Reveals)
        {
            var v = level >= at && Without?.Invoke(el) != true ? Visibility.Visible : Visibility.Collapsed; if (el.Visibility == v) continue;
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
            On = true; coming = W < 40;
            if (W < 2) { var o = Origin ?? new Point(x + w / 2, y); X = o.X - 14; Y = o.Y; W = 28; H = 14; vx = vy = vw = vh = 0; }
        }
        TX = x; TY = y; TW = w; TH = h;
    }
    bool coming; double left = 1; float alpha = 1;
    public void Leave(double x, double y) { if (On) { On = false; left = Math.Max(W, 40); TX = x - 8; TY = y; TW = 16; TH = 8; } }
    public void Snap() { X = TX; Y = TY; W = TW; H = TH; vx = vy = vw = vh = 0; K = 0; A = TA; if (!On) W = H = 0; Place(); }

    /// <summary>Where the content has text or fine lines, seen from its top left corner. The glass gets calmer there.</summary>
    internal List<Rect> Texts = [];
    internal bool Read()
    {
        var l = new List<Rect>(); if (Body != null) Walk(Body, new Vector(), Rect.Empty, l); if (l.SequenceEqual(Texts)) return false; Texts = l; return true;
    }
    static void Walk(Visual v, Vector at, Rect port, List<Rect> l)
    {
        if (v is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: < .05 }) return; at += VisualTreeHelper.GetOffset(v); if (VisualTreeHelper.GetTransform(v) is TranslateTransform t) at += new Vector(t.X, t.Y);
        Rect? r = null; if (v is FrameworkElement e)
        {
            if (e.ClipToBounds || e is ScrollContentPresenter) { var box = new Rect((Point)at, e.RenderSize); port = port.IsEmpty ? box : Rect.Intersect(port, box); if (port.IsEmpty) return; }
            if (e is TextBlock b) { if (b.Text != "") { double w = Math.Min(Math.Max(b.DesiredSize.Width - b.Margin.Left - b.Margin.Right, 0), b.ActualWidth); r = new Rect(b.TextAlignment switch { TextAlignment.Center => (b.ActualWidth - w) / 2, TextAlignment.Right => b.ActualWidth - w, _ => 0 }, 0, w, b.ActualHeight); } }
            else if (e is Caption c) r = c.Ink;
            else if (e is Icon or HourCurve or NetLine or Cell or System.Windows.Controls.Primitives.TextBoxBase) r = new Rect(e.RenderSize);
        }
        if (r is { } q) { q.Offset(at); if (!port.IsEmpty) q.Intersect(port); if (!q.IsEmpty && q.Width > 1) l.Add(q); return; }
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(v); i < n; i++) if (VisualTreeHelper.GetChild(v, i) is Visual k) Walk(k, at, port, l);
    }

    public double Step(double dt, bool lite)
    {
        if (Free) { A = TA; return 0; } if (!On && W <= 18) return Gone();
        bool calm = lite || !On; double st = Quick && !On ? 900 : calm ? 420 : 230, da = Quick && !On ? 60 : calm ? 41 : 23, move = 0, h = dt / 3;   // glass that leaves does not swing
        for (int i = 0; i < 3; i++) { move += Spring(ref X, ref vx, TX, st, da, h) + Spring(ref Y, ref vy, TY, st, da, h) + Spring(ref W, ref vw, TW, st, da, h) + Spring(ref H, ref vh, TH, st, da, h); }
        if (Math.Abs(TA - A) > .002) { A += (TA - A) * Math.Min(1, dt * 10); move += .1; } else A = TA;
        // Moving glass turns liquid: neighbours merge, then part again as it comes to rest.
        K += (Math.Clamp(move * 5 - .4, 0, 46) - K) * Math.Min(1, dt * 14); if (K < .3) K = 0; else move += .01;
        if (!On && W <= 18) return Gone();
        Place(); return move;
    }
    /// <summary>Glass that has closed is at rest. Its springs have to stop as well: left alone they would open it a little on every frame, and nothing would ever come to an end.</summary>
    double Gone() { W = H = 0; vx = vy = vw = vh = K = 0; A = TA; Place(); return 0; }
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
        // A transform moves the content without a new layout. The clip stays a plain rectangle: a rounded one costs more than everything else together,
        // and only shows while the glass is smaller than what it holds. At rest the content sits on whole pixels, so that text is sharp.
        // The content appears once there is room for it, and is gone before the glass is.
        float a = 1; if (!On) a = (float)Math.Clamp((W / left - .25) / .6, 0, 1); else if (coming) { double k = Math.Min(W / Math.Max(TW, 1), H / Math.Max(TH, 1)); a = (float)Math.Clamp((k - .45) / .45, 0, 1); if (k > .96) { coming = false; a = 1; } }
        if (a != alpha && Body != null) Body.Opacity = alpha = a;
        bool still = X == TX && Y == TY; double x = still ? Math.Round(X * Dpi) / Dpi : X, y = still ? Math.Round(Y * Dpi) / Dpi : Y; if (at.X != x) at.X = x; if (at.Y != y) at.Y = y; if (Host.RenderTransform != at) { Host.RenderTransform = at; Host.Clip = clip; }
        if (Host.Width != W) Host.Width = Math.Max(W, 0); if (Host.Height != H) Host.Height = Math.Max(H, 0); if (clip.Rect.Width != W || clip.Rect.Height != H) clip.Rect = new Rect(0, 0, Math.Max(W, 0), Math.Max(H, 0));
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
        public float Px, Refract, Full, LodBias, Bevel, Depth, Vivid, Ground, Mirror, Rim, Thick, Grain, SoftW, SoftH, Cast, Calm, Bright, Dim, Fade, P1;
        public fixed float Rect[N * 4]; public fixed float Prop[N * 4];
    }
    readonly D3DImage image = new(); readonly Image view;
    RECT place; readonly double scale; readonly Monitor mon;
    public readonly Canvas Root = new();
    public readonly List<Panel> Panels = [];
    public readonly Theme Theme;
    public Func<double, double>? Extra;            // extra motion each frame (the Dock); returns how much moved
    public ClockGlyph? Clock; public Rect ClockRect; public double ClockShown = 1;
    internal double last; internal string Label => $"{place.W}x{place.H}";
    /// <summary>Windows that float above apps must not draw a shadow: even a faint pixel takes the clicks meant for the app below.</summary>
    public bool Shadow = true;
    /// <summary>Blurs more than ordinary glass, for windows full of text.</summary>
    public bool Deep;
    public bool Paused, Dirty = true, Awake = true;
    /// <summary>A window covers this screen, so a moving wallpaper is followed only once a second.</summary>
    public bool Slow;
    /// <summary>There was a change that has not been drawn yet, because of <see cref="Slow"/>.</summary>
    internal bool Owes; internal bool Due => Stopwatch.GetElapsedTime(presented).TotalMilliseconds > 950;
    /// <summary>Called after the glass moved, and when it has come to rest.</summary>
    public Action? Moved, Rested;
    /// <summary>What lies behind this glass.</summary>
    /// <summary>All glass has a thin dark line around it, so that it stands out from a background of its own colour. Without a shadow it is all there is.</summary>
    public const double Line = 5;
    public Func<Picture?> Behind = () => App.Wall?.Pic;
    readonly float[] marks = new float[Gfx.MaxMarks * 4]; bool textStale = true, reading; long stirred;
    ID3D11Texture2D? textTex; ID3D11RenderTargetView? textTo; ID3D11ShaderResourceView? text;
    ID3D11Texture2D? tex; ID3D11RenderTargetView? rtv; ID3D11Buffer? cb; Vortice.Direct3D9.IDirect3DTexture9? tex9; int gen;
    public static double LightX = -.55, LightY = -.83;

    /// <param name="place">Window rectangle in physical screen pixels.</param>
    public GlassScene(Theme theme, Monitor mon, RECT place)
    {
        Theme = theme; this.mon = mon; this.place = place; scale = mon.Scale;
        view = new Image { Source = image, Stretch = Stretch.Fill, IsHitTestVisible = false }; Children.Add(view); Children.Add(Root);
        theme.Changed += OnTheme; image.IsFrontBufferAvailableChanged += (_, _) => { if (image.IsFrontBufferAvailable) { Release(); Wake(); } };
        Loop.Add(this); Root.LayoutUpdated += (_, _) =>
        {
            // Text may have come, gone or moved. While nothing is drawn anyway, look once, when there is time.
            textStale = true; if (reading || Awake || Dirty || Paused) return; reading = true; Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { reading = false; if (!textStale || Paused) return; textStale = false; bool any = false; foreach (var p in Panels) if (p.Shown) any |= p.Read(); if (any) Redraw(); });
        };
    }
    /// <summary>Content slides without a new layout for this long, so the text has to be looked for on every frame.</summary>
    public void Stir(int ms) { stirred = Math.Max(stirred, Environment.TickCount64 + ms + 40); Redraw(); }
    public Panel Add(double r, FrameworkElement? body = null, double extra = 0)
    {
        var p = new Panel { R = r, Extra = extra, Dpi = scale }; if (body != null) Fill(p, body); Panels.Add(p); return p;
    }
    /// <summary>Puts the content on the glass. It is kept as one picture, so moving it costs next to nothing.</summary>
    public Canvas Fill(Panel p, FrameworkElement body)
    {
        p.Body = body; body.CacheMode = new BitmapCache(scale) { SnapsToDevicePixels = false }; p.Host = new Canvas { Visibility = Visibility.Hidden, Background = Brushes.Transparent }; p.Host.Children.Add(body); Root.Children.Add(p.Host); return p.Host;
    }
    /// <summary>The window was dragged; keep refraction lined up with the wallpaper.</summary>
    public void MovedTo(int l, int t) { place = new RECT(l, t, l + place.W, t + place.H); Redraw(); }
    void OnTheme() { if (Retint()) Wake(); else Redraw(); }
    /// <summary>Works out how much tint each panel gets. Returns true if any of them changed noticeably.</summary>
    public bool Retint()
    {
        bool any = false; var look = Look.Now; foreach (var p in Panels) { double a = look.Base(p.Extra); if (Math.Abs(a - p.TA) > .002) { p.TA = a; any = true; } } return any;
    }
    /// <summary>Glass that is about to open chooses light or dark by what is below the place it will take.</summary>
    public void Judge()
    {
        var a = Rect.Empty; foreach (var p in Panels) if (p.On) a.Union(new Rect(p.TX, p.TY, p.TW, p.TH)); if (a.IsEmpty) return; var b = Box(a, 0); if (App.Light(mon, new RECT(b.L + place.L, b.T + place.T, b.R + place.L, b.B + place.T)) is { } l) Theme.Below(l, true);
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
            last = move; if (move < .002) Awake = false; Dirty = true; Moved?.Invoke(); if (!Awake) Rested?.Invoke();
        }
        if (!Dirty || Paused) return false; Dirty = stirred > Environment.TickCount64; textStale |= Dirty;
        try { return Draw(); } catch (Exception e) { Log.Write("draw", e); App.GraphicsFailed(); return false; }
    }
    void Alloc()
    {
        Release(); gen = Gfx.Generation; uint w = (uint)Math.Max(place.W, 1), h = (uint)Math.Max(place.H, 1);
        tex = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, w, h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource, miscFlags: ResourceOptionFlags.Shared));
        rtv = Gfx.Dev.CreateRenderTargetView(tex); cb = Gfx.Dev.CreateBuffer(new BufferDescription((uint)sizeof(Data), BindFlags.ConstantBuffer));
        uint tw = (w + 7) / 8, th = (h + 7) / 8; textTex = Gfx.Dev.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, tw, th, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource)); textTo = Gfx.Dev.CreateRenderTargetView(textTex); text = Gfx.Dev.CreateShaderResourceView(textTex);
        nint share; using (var r = tex.QueryInterface<IDXGIResource>()) share = r.SharedHandle;
        tex9 = Gfx.D9.CreateTexture(w, h, 1, Vortice.Direct3D9.Usage.RenderTarget, Vortice.Direct3D9.Format.A8R8G8B8, Vortice.Direct3D9.Pool.Default, ref share);
        using var surf = tex9.GetSurfaceLevel(0);
        image.Lock(); image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, surf.NativePointer, true); image.Unlock();
    }
    void Release()
    {
        if (tex == null) return;
        image.Lock(); image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, 0); image.Unlock();
        tex9?.Dispose(); rtv?.Dispose(); cb?.Dispose(); text?.Dispose(); textTo?.Dispose(); textTex?.Dispose(); tex.Dispose(); tex = null;
    }
    bool Draw()
    {
        var pic = Behind(); if (pic?.View == null || !pic.Current || !image.IsFrontBufferAvailable) return false; bool all = false;
        if (tex == null || gen != Gfx.Generation) { Alloc(); all = true; }
        App.Renew(pic, this); bool full = App.Full; var s = Store.S; var look = Look.Now; float k = (float)scale; Data d = default; var blur = pic.Blur((float)(Deep ? look.Deep : look.Sigma) * k, Deep);
        d.ResX = place.W; d.ResY = place.H; d.OrgX = place.L - pic.Bounds.L; d.OrgY = place.T - pic.Bounds.T; d.WallX = pic.Bounds.W; d.WallY = pic.Bounds.H;
        double l = Math.Sqrt(LightX * LightX + LightY * LightY); d.LightX = (float)(LightX / l); d.LightY = (float)(LightY / l);
        for (int i = 0; i < 3; i++) { d.Tint[i] = Theme.Tint[i]; d.Ink[i] = Theme.ClockInk[i]; }
        d.Tint[3] = Theme.Dark ? 1 : 0; d.Ink[3] = Theme.ClockDark ? 1 : 0;
        d.Px = k; d.Refract = full ? s.Refract / 100f : 0; d.Full = full ? 1 : 0; d.LodBias = Picture.LodBias; d.Bevel = look.Bevel; d.Depth = look.Depth; d.Vivid = look.Vivid; d.Ground = look.Ground; d.Mirror = look.Mirror; d.Rim = look.Rim; d.Thick = look.Thick; d.Grain = look.Grain; d.SoftW = blur.W; d.SoftH = blur.H; d.Cast = Shadow ? 1 : 0; d.Calm = look.Calm; d.Bright = look.Bright; d.Dim = look.Dim;
        RECT clock = default; if (Clock?.View != null && ClockShown > .004) { d.Fade = (float)ClockShown; d.Clock[0] = (float)ClockRect.X * k; d.Clock[1] = (float)ClockRect.Y * k; d.Clock[2] = (float)ClockRect.Width * k; d.Clock[3] = (float)ClockRect.Height * k; clock = Box(ClockRect, 0); }

        // Panels that touch or are melting together are drawn in one go, all others on their own and only where they are.
        now.Clear(); parts.Clear(); seen.Clear(); foreach (var p in Panels) if (seen.Count < N && p.Shown && p.Opacity >= .004) seen.Add(p);
        int count = 0, marked = 0; while (seen.Count > 0)
        {
            group.Clear(); group.Add(seen[0]); seen.RemoveAt(0); if (!group[0].Hollow) for (int i = 0; i < group.Count; i++) for (int j = 0; j < seen.Count; j++) if (!seen[j].Hollow && Close(group[i], seen[j])) { group.Add(seen[j]); seen.RemoveAt(j--); }
            if (group.Count > 1) group.Sort((a, b) => Panels.IndexOf(a) - Panels.IndexOf(b)); int first = count; var glass = Rect.Empty; double melt = 0;
            foreach (var p in group)
            {
                int i = count++ * 4; d.Rect[i] = (float)(p.X + p.W / 2) * k; d.Rect[i + 1] = (float)(p.Y + p.H / 2) * k; d.Rect[i + 2] = (float)p.W / 2 * k; d.Rect[i + 3] = (float)p.H / 2 * k;
                d.Prop[i] = (float)p.R * k; d.Prop[i + 1] = (float)p.A; d.Prop[i + 2] = (float)p.K * k; d.Prop[i + 3] = (float)p.Opacity; var r = new Rect(p.X, p.Y, p.W, p.H); glass.Union(r); melt = Math.Max(melt, p.K);
                if (p.Hollow || p.Body == null) continue; if (textStale) p.Read();
                foreach (var t in p.Texts) { if (marked >= Gfx.MaxMarks) break; var q = t; q.Offset(p.X, p.Y); q.Intersect(r); if (q.IsEmpty) continue; int m = marked++ * 4; marks[m] = (float)(q.X + q.Width / 2) * k; marks[m + 1] = (float)(q.Y + q.Height / 2) * k; marks[m + 2] = (float)(q.Width / 2 + 5) * k; marks[m + 3] = (float)(q.Height / 2 + 3) * k; }
            }
            var g = Box(glass, group.Count > 1 ? melt * .3 + 2 : 2); var around = glass; if (Shadow || group[0].Hollow) { around.Inflate(60, 60); around.Height += 9; } else around.Inflate(Line + melt * .3, Line + melt * .3); var sh = Box(around, 0);
            parts.Add(new Gfx.Part(first, count, group[0].Hollow ? default : g, sh)); if (sh.W > 0 && sh.H > 0) now.Add(new Int32Rect(sh.L, sh.T, sh.W, sh.H));
        }
        textStale = false; if (clock.W > 0) now.Add(new Int32Rect(clock.L, clock.T, clock.W, clock.H)); if (all) { now.Clear(); now.Add(new Int32Rect(0, 0, place.W, place.H)); }
        Gfx.Ctx.UpdateSubresource(d, cb!); Gfx.Text(textTo!, (place.W + 7) / 8, (place.H + 7) / 8, cb!, marks, marked);
        Gfx.Glass(rtv!, place.W, place.H, cb!, pic.View, blur.View!, text!, parts, Clock?.View, clock); return true;
    }
    readonly List<Gfx.Part> parts = []; readonly List<Panel> seen = [], group = [];
    static bool Close(Panel a, Panel b) { double k = Math.Max(a.K, b.K) + 1; return a.X - k < b.X + b.W && b.X - k < a.X + a.W && a.Y - k < b.Y + b.H && b.Y - k < a.Y + a.H; }
    RECT Box(Rect r, double by) => new(Math.Clamp((int)Math.Floor((r.Left - by) * scale), 0, place.W), Math.Clamp((int)Math.Floor((r.Top - by) * scale), 0, place.H), Math.Clamp((int)Math.Ceiling((r.Right + by) * scale), 0, place.W), Math.Clamp((int)Math.Ceiling((r.Bottom + by) * scale), 0, place.H));
    /// <summary>
    /// Whether a change there, in screen pixels, can be seen through any of the glass. Windows also reports the glass itself, right after it was
    /// drawn, although it is not in the picture. Taking that for a change would keep it drawing for ever.
    /// </summary>
    public bool Sees(List<RECT> dirty)
    {
        if (System.Diagnostics.Stopwatch.GetElapsedTime(presented).TotalMilliseconds < 110 && Area() is { } a) { int m = (int)(30 * scale); dirty = dirty.Where(r => r.L < a.L - m || r.T < a.T - m || r.R > a.R + m || r.B > a.B + m).ToList(); if (dirty.Count == 0) return false; }
        double reach = 30 + Look.Now.Sigma * 2.5; foreach (var p in Panels) if (p.Shown && !p.Hollow) { var b = Box(new Rect(p.X, p.Y, p.W, p.H), reach); foreach (var r in dirty) if (r.L - place.L < b.R && r.R - place.L > b.L && r.T - place.T < b.B && r.B - place.T > b.T) return true; } return false;
    }
    /// <summary>Whether a change of the wallpaper there, in screen pixels, makes any difference to this glass. Null: it may have changed anywhere.</summary>
    public bool Near(Picture pic, List<RECT>? dirty)
    {
        if (dirty == null) return Clock != null && ClockShown > 0 || Area() != null; foreach (var a in Needs(pic)) foreach (var d in dirty) if (d.L < a.R && d.R > a.L && d.T < a.B && d.B > a.T) return true; return false;
    }
    /// <summary>The areas of the wallpaper, in screen pixels, that make a difference to this glass.</summary>
    /// <param name="more">Pixels to add on every side.</param>
    public IEnumerable<RECT> Needs(Picture pic, int more = 0)
    {
        double by = pic.Reach(Deep) + 40 * scale + more; RECT Around(double x, double y, double w, double h) => new(place.L + (int)(x * scale - by), place.T + (int)(y * scale - by), place.L + (int)((x + w) * scale + by), place.T + (int)((y + h) * scale + by));
        if (Clock != null && ClockShown > 0) yield return Around(ClockRect.X, ClockRect.Y, ClockRect.Width, ClockRect.Height); foreach (var p in Panels) if (p.Shown && !p.Hollow) yield return Around(p.X, p.Y, p.W, p.H);
    }
    /// <summary>The screen area of the glass, or null if there is none.</summary>
    public RECT? Area() { var a = Rect.Empty; foreach (var p in Panels) if (p.Shown && !p.Hollow) a.Union(new Rect(p.X, p.Y, p.W, p.H)); if (a.IsEmpty) return null; var b = Box(a, 0); return b.W <= 0 || b.H <= 0 ? null : new RECT(b.L + place.L, b.T + place.T, b.R + place.L, b.B + place.T); }
    readonly List<Int32Rect> now = [], old = [];
    long presented;
    public void Present()
    {
        if (tex == null) return; Owes = false; presented = Stopwatch.GetTimestamp(); image.Lock(); foreach (var r in now) image.AddDirtyRect(r); foreach (var r in old) if (!now.Contains(r)) image.AddDirtyRect(r); image.Unlock(); old.Clear(); old.AddRange(now);
    }
    /// <summary>Gives up the surfaces while the window is closed. They are made again for the first picture.</summary>
    public void Sleep() { if (Paused && !IsVisible) Release(); }
    public void Close() { Loop.Remove(this); Theme.Changed -= OnTheme; Release(); }
}

/// <summary>Frame clock shared by all windows. It detaches from WPF when nothing moves, so idle cost is zero.</summary>
public static class Loop
{
    static readonly List<GlassScene> scenes = [], ready = []; static bool on; static TimeSpan last; static int idle;
    public static void Add(GlassScene s) { scenes.Add(s); Kick(); }
    public static void Remove(GlassScene s) => scenes.Remove(s);
    /// <summary>Something is moving right now.</summary>
    public static bool Busy => on;
    public static void Kick() { idle = 0; if (!on) { on = true; last = default; CompositionTarget.Rendering += Tick; } }
    /// <summary>One redraw for a new wallpaper frame. While nothing else moves it stays out of WPF's per-refresh loop, which would compose every window many times over.</summary>
    public static void RedrawAll() { foreach (var s in scenes) if (!s.Paused) s.Dirty = true; if (on || scenes.Any(s => s.Awake)) Kick(); else Pass(0); }
    /// <summary>There is a new picture. Only glass that shows something of the change is drawn again.</summary>
    public static bool Wants(Picture p, List<RECT> dirty) => scenes.Any(s => !s.Paused && s.Behind() == p && s.Sees(dirty));
    internal static int Looks, Uses; internal static string Last = "";
    public static void Seen(Picture p, List<RECT>? dirty) { bool any = false; Looks++; if (Dev.On) Last = dirty == null ? "all" : string.Join(" ", dirty.Take(12).Select(r => $"[{r.L},{r.T} {r.W}x{r.H}]")); foreach (var s in scenes) if (!s.Paused && s.Behind() == p && (dirty == null ? s.Clock != null && s.ClockShown > 0 || s.Area() != null : s.Sees(dirty))) any = s.Dirty = true; if (!any) return; Uses++; if (dirty != null) Settle(p); if (on || scenes.Any(s => s.Awake)) Kick(); else Pass(0); }
    /// <summary>The wallpaper moved. Glass that shows nothing of it stays as it is.</summary>
    public static void Flow(Picture p, List<RECT>? dirty)
    {
        bool any = false; Looks++; foreach (var s in scenes) if (!s.Paused && s.Behind() == p) { if (!s.Near(p, dirty)) Later(p); else if (s.Slow && !s.Due) s.Owes = true; else any = s.Dirty = true; }
        if (!any) return; Uses++; if (on || scenes.Any(s => s.Awake)) Kick(); else Pass(0);
    }
    /// <summary>The parts of the wallpaper that are about to be drawn, with overlapping ones put together. Null: anything may have changed.</summary>
    public static List<RECT>? Parts(Picture p, List<RECT>? dirty)
    {
        if (dirty == null) return null; int x = p.Bounds.L, y = p.Bounds.T, w = p.Bounds.W, h = p.Bounds.H; var l = new List<RECT>();
        foreach (var s in scenes) if (!s.Paused && s.Behind() == p && (s.Awake || s.Dirty || s.Near(p, dirty) && !(s.Slow && !s.Due))) foreach (var n in s.Needs(p, p.Spread(s.Deep))) { var r = new RECT(Math.Clamp(n.L - x, 0, w), Math.Clamp(n.T - y, 0, h), Math.Clamp(n.R - x, 0, w), Math.Clamp(n.B - y, 0, h)); if (r.W > 0 && r.H > 0) l.Add(r); }
        double Size(RECT r) => (double)r.W * r.H;
        for (int i = 0; i < l.Count; i++) for (int k = i + 1; k < l.Count; k++) { RECT a = l[i], b = l[k], u = new(Math.Min(a.L, b.L), Math.Min(a.T, b.T), Math.Max(a.R, b.R), Math.Max(a.B, b.B)); if (Size(u) > Size(a) + Size(b)) continue; l[i] = u; l.RemoveAt(k); k = i; }
        return l;
    }
    public static void Sleep() { foreach (var s in scenes) s.Sleep(); }
    /// <summary>Whether glass that is not at rest shows this picture.</summary>
    public static bool Shown(Picture p) => scenes.Any(s => !s.Paused && s.Behind() == p && s.Near(p, null));
    /// <summary>Whether any glass has to be drawn right now for a change there. Notes what has to be made up for later.</summary>
    public static bool Flows(Picture p, List<RECT> dirty) { bool any = false; foreach (var s in scenes) if (!s.Paused && s.Behind() == p) { if (!s.Near(p, dirty)) Later(p); else if (s.Slow && !s.Due) s.Owes = true; else any = true; } return any; }
    static DispatcherTimer? late;
    /// <summary>Glass was left as it is, relying on what Windows says has changed. When the wallpaper stands still, all of it is drawn once more, to be sure.</summary>
    static void Later(Picture p) { if (late == null) { late = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1500) }; late.Tick += (_, _) => { late.Stop(); if (App.Wall is { } w) { w.Renew(); Flow(w.Pic, null); } }; } late.Stop(); late.Start(); }
    /// <summary>Draws what is owed on covered screens.</summary>
    public static void Pay() { bool any = false; foreach (var s in scenes) if (s.Owes && !s.Paused && (!s.Slow || s.Due)) { s.Owes = false; any = s.Dirty = true; } if (!any) return; if (on || scenes.Any(s => s.Awake)) Kick(); else Pass(0); }
    static DispatcherTimer? calm; static Picture? calmed;
    /// <summary>Once a picture has come to rest, it is shown a last time: its final change may have been taken for one of our own.</summary>
    static void Settle(Picture p)
    {
        if (calm == null) { calm = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(160) }; calm.Tick += (_, _) => { calm.Stop(); if (calmed is { } q) Seen(q, null); }; } calmed = p; calm.Stop(); calm.Start();
    }
    /// <summary>Tells the windows on this monitor how bright it is below them.</summary>
    public static void Below(ScreenView? v) { foreach (var s in scenes) if (v == null) s.Theme.Below(-1); else if (!s.Paused && s.Behind() == v.Pic && s.Area() is { } a) s.Theme.Below(v.Light(a)); }
    static int frames, draws; static double ms; static DateTime since = DateTime.Now;
    internal static void DevOnly(string names) { foreach (var s in scenes) s.Paused = names != "" && !names.Split(',').Contains(s.Label); }
    public static string Report() { double s = (DateTime.Now - since).TotalSeconds; var r = $"{frames / s:F0} ticks/s, {draws / s:F0} window draws/s, {ms / Math.Max(frames, 1):F2} ms per tick, {ms / s / 10:F1}% ui thread; awake: {string.Join(",", scenes.Where(x => x.Awake).Select(x => $"{x.Label} move {x.last:F4}"))}"; frames = draws = 0; ms = 0; since = DateTime.Now; return r; }
    /// <summary>For tests: how evenly the frames came while something was moving.</summary>
    static readonly List<double> gaps = [];
    internal static string Smooth() { if (gaps.Count < 3) { gaps.Clear(); return "no motion"; } var g = gaps.Order().ToList(); var r = $"{1000 / g.Average():F0} fps over {g.Sum():F0} ms, middle {g[g.Count / 2]:F1} ms, slowest 5% {g[(int)(g.Count * .95)]:F1} ms, worst {g[^1]:F1} ms"; gaps.Clear(); return r; }
    static void Tick(object? o, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime; if (t == last) return;
        if (Dev.On && last != default) gaps.Add((t - last).TotalMilliseconds);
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
