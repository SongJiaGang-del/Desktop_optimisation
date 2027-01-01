using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Droplet;

/// <summary>Small building blocks shared by every surface: text, icons, buttons, sliders, switches.</summary>
public static class Kit
{
    public static readonly FontFamily Sans = new("MiSans, Microsoft YaHei UI, Segoe UI");
    public static readonly FontFamily Num = new("Bahnschrift, Segoe UI, Microsoft YaHei UI");
    public static readonly FontWeight Bold = FontWeights.SemiBold, Mid = FontWeights.Medium;

    public static TextBlock Text(string s, double size, Brush b, FontWeight? w = null, bool num = false) => new()
    {
        Text = s, FontSize = size, Foreground = b, FontWeight = w ?? FontWeights.Normal, FontFamily = num ? Num : Sans,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };
    public static T M<T>(this T e, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
    public static T Col<T>(this T e, int c) where T : UIElement { Grid.SetColumn(e, c); return e; }
    public static T Name<T>(this T e, string name, bool tip = false) where T : FrameworkElement { AutomationProperties.SetName(e, name); if (tip) e.ToolTip = name; return e; }
    /// <summary>A row: widths are "a" (auto) or "*" per child.</summary>
    public static Grid Row(string cols, params FrameworkElement[] kids)
    {
        var g = new Grid(); for (int i = 0; i < kids.Length; i++) { g.ColumnDefinitions.Add(new ColumnDefinition { Width = cols[i] == '*' ? new GridLength(1, GridUnitType.Star) : GridLength.Auto }); g.Children.Add(kids[i].Col(i)); }
        return g;
    }
    public static StackPanel Stack(params FrameworkElement[] kids) { var s = new StackPanel(); foreach (var k in kids) s.Children.Add(k); return s; }
    public static StackPanel Line(params FrameworkElement[] kids) { var s = Stack(kids); s.Orientation = Orientation.Horizontal; return s; }
    public static Border Rule(Theme t, double top = 0, double bottom = 0) => new Border { Height = 1, Background = t.Line }.M(0, top, 0, bottom);
    public static Border Box(double size, double radius, Brush bg, FrameworkElement? child = null) => new() { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = bg, Child = child };

    public static void FadeIn(FrameworkElement e)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut }; var d = TimeSpan.FromMilliseconds(380); var t = new TranslateTransform(); e.RenderTransform = t;
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-5, 0, d) { EasingFunction = ease }); e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = ease });
    }
    // ---- Smooth scrolling of a ScrollViewer ----
    static readonly DependencyProperty At = DependencyProperty.RegisterAttached("At", typeof(double), typeof(Kit), new PropertyMetadata(0.0, (o, e) => ((ScrollViewer)o).ScrollToVerticalOffset((double)e.NewValue))), Goal = DependencyProperty.RegisterAttached("Goal", typeof(double), typeof(Kit), new PropertyMetadata(-1.0)), Run = DependencyProperty.RegisterAttached("Run", typeof(object), typeof(Kit));
    static readonly CubicEase Out = new() { EasingMode = EasingMode.EaseOut };
    /// <summary>The wheel moves the list with a short glide. Several notches in a row add up.</summary>
    public static void Glide(ScrollViewer s) => s.PreviewMouseWheel += (_, e) => { e.Handled = true; Move(s, Heading(s) - e.Delta * .8, 220); };
    /// <summary>Where the list is, or where it is gliding to.</summary>
    public static double Heading(ScrollViewer s) => (double)s.GetValue(Goal) is >= 0 and var goal ? goal : s.VerticalOffset;
    static void Move(ScrollViewer s, double to, int ms)
    {
        // It holds its last value: falling back to 0 would send the list to the top. A glide that was replaced ends as well, and at the end of
        // the list it had the same goal as the next one, so only the glide itself tells which one has ended.
        to = Math.Clamp(to, 0, s.ScrollableHeight); s.SetValue(Goal, to); var a = new DoubleAnimation(s.VerticalOffset, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out }; var run = new object(); s.SetValue(Run, run); a.Completed += (_, _) => { if (s.GetValue(Run) == run) s.SetValue(Goal, -1.0); }; s.BeginAnimation(At, a);
    }
    public static void Jump(ScrollViewer s, double to) { s.BeginAnimation(At, null); s.SetValue(Run, null); s.SetValue(Goal, -1.0); s.UpdateLayout(); s.ScrollToVerticalOffset(to); }
    /// <summary>Scrolls just far enough to show this element of the list.</summary>
    public static void Show(ScrollViewer s, FrameworkElement e)
    {
        s.UpdateLayout(); if (!e.IsDescendantOf(s)) return; double y = e.TranslatePoint(new Point(), s).Y + s.VerticalOffset; if (y < s.VerticalOffset) Move(s, y - 8, 140); else if (y + e.ActualHeight > s.VerticalOffset + s.ViewportHeight) Move(s, y + e.ActualHeight - s.ViewportHeight + 8, 140);
    }
    public static void Fade(UIElement e, double to, int ms = 160) => e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)));

    // ---- Calling for attention ----
    sealed record Caller(TranslateTransform Move, UIElement Plate, Vector Jump);
    static readonly Dictionary<object, Caller> callers = []; static readonly DispatcherTimer beat = Beat(); static DateTime fresh;
    static DispatcherTimer Beat() { var t = new DispatcherTimer(); t.Tick += (_, _) => Hop(); return t; }
    /// <summary>
    /// Lets an icon hop, with a colour flashing up behind it, until it is told to stop. All of them hop together, quickly at first and calmer
    /// after ten seconds. In between nothing is drawn: an animation that simply goes on for ever would cost several times as much.
    /// </summary>
    /// <param name="jump">How far, and in which direction.</param>
    public static void Call(object key, TranslateTransform move, UIElement plate, Vector jump)
    {
        if (!callers.TryAdd(key, new Caller(move, plate, jump))) return; fresh = DateTime.Now; if (!beat.IsEnabled || beat.Interval.TotalMilliseconds > 1500) Hop();
    }
    public static void Calm(object key)
    {
        if (!callers.Remove(key, out var c)) return; if (callers.Count == 0) beat.Stop(); Fade(c.Plate, 0); foreach (var p in new[] { TranslateTransform.XProperty, TranslateTransform.YProperty }) c.Move.BeginAnimation(p, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));
    }
    static void Hop()
    {
        beat.Stop(); beat.Interval = TimeSpan.FromMilliseconds((DateTime.Now - fresh).TotalSeconds < 10 ? 1300 : 3600); beat.Start();
        DoubleAnimationUsingKeyFrames Frames(int fps, params (int t, double v, EasingMode m)[] l) { var k = new DoubleAnimationUsingKeyFrames(); Timeline.SetDesiredFrameRate(k, fps); foreach (var (t, v, m) in l) k.KeyFrames.Add(new EasingDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(t)), new QuadraticEase { EasingMode = m })); return k; }
        const EasingMode Up = EasingMode.EaseOut, Down = EasingMode.EaseIn;
        foreach (var c in callers.Values)
        {
            // Up, down, and once more a little. Something of the colour stays until the next time, so that one look is enough to see who calls.
            foreach (var (p, d) in new[] { (TranslateTransform.XProperty, c.Jump.X), (TranslateTransform.YProperty, c.Jump.Y) }) if (d != 0) c.Move.BeginAnimation(p, Frames(60, (170, d, Up), (340, 0, Down), (430, d * .35, Up), (520, 0, Down)));
            c.Plate.BeginAnimation(UIElement.OpacityProperty, Frames(30, (120, .95, Up), (300, .95, Up), (620, .3, Down)));
        }
    }

    // ---- Icons, drawn on a 24 x 24 grid ----
    static string C(double x, double y, double r) => FormattableString.Invariant($"M{x - r},{y} A{r},{r} 0 1 1 {x + r},{y} A{r},{r} 0 1 1 {x - r},{y} ");
    const string CloudBody = "M7.5,18 H16.7 A3.9,3.9 0 0 0 17.2,10.2 A5.7,5.7 0 0 0 6.3,11.7 A3.2,3.2 0 0 0 7.5,18 Z ", CloudHigh = "M7.5,14.5 H16.7 A3.5,3.5 0 0 0 17.2,7.5 A5.7,5.7 0 0 0 6.3,8.7 A3,3 0 0 0 7.5,14.5 Z ";
    static readonly Dictionary<string, (string stroke, string fill)> Paths = new()
    {
        ["none"] = ("", ""), ["search"] = (C(10.5, 10.5, 6) + "M15,15 L20,20", ""),
        ["gear"] = ("M4,7 H12.8 M17.2,7 H20 M4,17 H6.8 M11.2,17 H20 " + C(15, 7, 2.2) + C(9, 17, 2.2), ""),
        ["drop"] = ("M12,3.2 C11.2,5.6 5.8,10.4 5.8,14.6 A6.2,6.2 0 0 0 18.2,14.6 C18.2,10.4 12.8,5.6 12,3.2 Z M8.9,14.8 A3.2,3.2 0 0 0 10.6,17.5", ""), ["task"] = ("M5,19 V13 M10,19 V8 M15,19 V11 M20,19 V5", ""),
        ["slim"] = ("M5,12 H19 M12,3.5 V8.8 M9.2,6.2 L12,9 L14.8,6.2 M12,20.5 V15.2 M9.2,17.8 L12,15 L14.8,17.8", ""),
        ["up"] = ("M6,14 L12,8 L18,14", ""), ["back"] = ("M14.5,6 L8.5,12 L14.5,18", ""), ["check"] = ("M6,12.5 L10,16.5 L18,7.5", ""), ["close"] = ("M7,7 L17,17 M17,7 L7,17", ""), ["plus"] = ("M12,6 V18 M6,12 H18", ""),
        ["lock"] = ("M8.5,11 H15.5 A2.5,2.5 0 0 1 18,13.5 V17.5 A2.5,2.5 0 0 1 15.5,20 H8.5 A2.5,2.5 0 0 1 6,17.5 V13.5 A2.5,2.5 0 0 1 8.5,11 Z M8.5,11 V8 A3.5,3.5 0 0 1 15.5,8 V11", ""),
        ["unlock"] = ("M8.5,11 H15.5 A2.5,2.5 0 0 1 18,13.5 V17.5 A2.5,2.5 0 0 1 15.5,20 H8.5 A2.5,2.5 0 0 1 6,17.5 V13.5 A2.5,2.5 0 0 1 8.5,11 Z M8.5,11 V8 A3.5,3.5 0 0 1 15.2,6.6", ""),
        ["wifi"] = ("M4,10 A12,12 0 0 1 20,10 M7,13.3 A7.5,7.5 0 0 1 17,13.3 M10,16.5 A3,3 0 0 1 14,16.5", ""),
        ["wifioff"] = ("M4,10 A12,12 0 0 1 20,10 M7,13.3 A7.5,7.5 0 0 1 17,13.3 M10,16.5 A3,3 0 0 1 14,16.5 M5,5 L19,19", ""),
        ["vol0"] = ("M3.8,9.3 H7.2 L11.8,5.2 V18.8 L7.2,14.7 H3.8 Z", ""), ["vol1"] = ("M3.8,9.3 H7.2 L11.8,5.2 V18.8 L7.2,14.7 H3.8 Z M15,8.9 A4.4,4.4 0 0 1 15,15.1", ""), ["vol2"] = ("M3.8,9.3 H7.2 L11.8,5.2 V18.8 L7.2,14.7 H3.8 Z M15,8.9 A4.4,4.4 0 0 1 15,15.1 M17.8,6.2 A8.2,8.2 0 0 1 17.8,17.8", ""), ["mute"] = ("M3.8,9.3 H7.2 L11.8,5.2 V18.8 L7.2,14.7 H3.8 Z M15.4,9.4 L20.6,14.6 M20.6,9.4 L15.4,14.6", ""),
        ["prev"] = ("", "M18,6.5 V17.5 L9.5,12 Z M6.5,6.5 H8.3 V17.5 H6.5 Z"), ["next"] = ("", "M6,6.5 V17.5 L14.5,12 Z M15.7,6.5 H17.5 V17.5 H15.7 Z"),
        ["play"] = ("", "M8,5.5 V18.5 L18.5,12 Z"), ["pause"] = ("", "M7,6 H10.5 V18 H7 Z M13.5,6 H17 V18 H13.5 Z"),
        ["work"] = ("M6.5,8 H17.5 A2.5,2.5 0 0 1 20,10.5 V16.5 A2.5,2.5 0 0 1 17.5,19 H6.5 A2.5,2.5 0 0 1 4,16.5 V10.5 A2.5,2.5 0 0 1 6.5,8 Z M9,8 V6.5 A1.5,1.5 0 0 1 10.5,5 H13.5 A1.5,1.5 0 0 1 15,6.5 V8 M4,13 H20", ""),
        ["focus"] = (C(12, 12, 7.5) + C(12, 12, 2.5), ""),
        ["fun"] = ("M8,8 H16 A5,5 0 0 1 21,13.5 C20.7,16.5 18.3,17.5 16.5,15.5 L15,14 H9 L7.5,15.5 C5.7,17.5 3.3,16.5 3,13.5 A5,5 0 0 1 8,8 Z M8,10 V12.5 M6.8,11.2 H9.3 M15.5,11.2 H15.51 M17.5,12 H17.51", ""),
        ["clock"] = (C(12, 12, 7.5) + "M12,7.8 V12.2 L14.8,14", ""),
        ["sun"] = (C(12, 12, 4) + "M12,3.5 V5.5 M12,18.5 V20.5 M3.5,12 H5.5 M18.5,12 H20.5 M6,6 L7.4,7.4 M16.6,16.6 L18,18 M6,18 L7.4,16.6 M16.6,7.4 L18,6", ""),
        ["moon"] = ("M19,14.5 A8,8 0 1 1 9.5,5 A6.5,6.5 0 0 0 19,14.5 Z", ""),
        ["cloudsun"] = ("M8,7.2 A3.6,3.6 0 0 1 14.8,8 M9,3 V4.3 M4.3,5.3 L5.3,6.3 M13.8,5.3 L12.9,6.2 M3,10 H4.3 M8.5,19 H16.5 A3.5,3.5 0 0 0 16.9,12 A5,5 0 0 0 7.4,13.2 A3,3 0 0 0 8.5,19 Z", ""),
        ["cloud"] = (CloudBody, ""), ["rain"] = (CloudHigh + "M9,17.5 L8.2,19.5 M13,17.5 L12.2,19.5 M17,17.5 L16.2,19.5", ""),
        ["snow"] = (CloudHigh + "M9,18.5 H9.01 M12.5,18 H12.51 M16,18.5 H16.01 M10.8,20.8 H10.81 M14.3,20.8 H14.31", ""),
        ["storm"] = (CloudHigh + "M13,12.5 L10.5,17 H13.5 L11.5,21", ""), ["fog"] = (CloudHigh + "M6,17.5 H18 M8,20.5 H16", ""),
        ["files"] = ("M4,8.5 A2.5,2.5 0 0 1 6.5,6 H9.5 L11.5,8.5 H17.5 A2.5,2.5 0 0 1 20,11 V16.5 A2.5,2.5 0 0 1 17.5,19 H6.5 A2.5,2.5 0 0 1 4,16.5 Z", ""),
        ["bin"] = ("M5,7.5 H19 M9.5,7.5 V5.5 H14.5 V7.5 M7,7.5 L7.8,18.5 A1.5,1.5 0 0 0 9.3,19.9 H14.7 A1.5,1.5 0 0 0 16.2,18.5 L17,7.5 M10.5,11 V16.5 M13.5,11 V16.5", ""),
        ["media"] = ("M9,17.5 V6.5 L19,4.5 V15.5 " + C(6.8, 17.5, 2.3) + C(16.8, 15.5, 2.3), ""), ["system"] = ("M3.5,13 H7.5 L10,6 L14,18 L16.5,13 H20.5", ""),
        ["doc"] = ("M7,4 H14 L18,8 V20 H7 Z M14,4 V8 H18 M10,13 H15 M10,16.5 H15", ""), ["calc"] = ("M6,9 H18 M6,15 H18", ""), ["pin"] = ("M9,4.5 H15 L14.5,10 L17.5,13.5 H6.5 L9.5,10 Z M12,13.5 V20", ""),
        ["edit"] = ("M5,19 L5.9,15.3 L15.7,5.5 A1.9,1.9 0 0 1 18.5,8.3 L8.7,18.1 Z M13.9,7.3 L16.7,10.1", ""), ["grid"] = ("M6,5 H9 A1,1 0 0 1 10,6 V9 A1,1 0 0 1 9,10 H6 A1,1 0 0 1 5,9 V6 A1,1 0 0 1 6,5 Z M15,5 H18 A1,1 0 0 1 19,6 V9 A1,1 0 0 1 18,10 H15 A1,1 0 0 1 14,9 V6 A1,1 0 0 1 15,5 Z M6,14 H9 A1,1 0 0 1 10,15 V18 A1,1 0 0 1 9,19 H6 A1,1 0 0 1 5,18 V15 A1,1 0 0 1 6,14 Z M15,14 H18 A1,1 0 0 1 19,15 V18 A1,1 0 0 1 18,19 H15 A1,1 0 0 1 14,18 V15 A1,1 0 0 1 15,14 Z", ""),
        ["window"] = ("M6.5,5 H17.5 A2.5,2.5 0 0 1 20,7.5 V16.5 A2.5,2.5 0 0 1 17.5,19 H6.5 A2.5,2.5 0 0 1 4,16.5 V7.5 A2.5,2.5 0 0 1 6.5,5 Z M4,9 H20", ""), ["hide"] = ("M5,12 H19", ""), ["exit"] = ("M10,5 H7 A2,2 0 0 0 5,7 V17 A2,2 0 0 0 7,19 H10 M14,8 L18,12 L14,16 M18,12 H10", ""),
    };
    static readonly Dictionary<string, (Geometry?, Geometry?)> cache = [];
    static (Geometry? s, Geometry? f) Geo(string n)
    {
        if (cache.TryGetValue(n, out var g)) return g; var (s, f) = Paths[n];
        Geometry? P(string d) { if (d == "") return null; var q = Geometry.Parse(d); q.Freeze(); return q; }
        return cache[n] = (P(s), P(f));
    }
    public static Icon Icon(string name, double size, Brush b, double stroke = 1.7) => new() { Kind = name, Width = size, Height = size, Brush = b, Stroke = stroke, VerticalAlignment = VerticalAlignment.Center };
    public static void DrawIcon(DrawingContext d, string name, Rect r, Brush b, double stroke = 1.7)
    {
        var (s, f) = Geo(name); d.PushTransform(new MatrixTransform(r.Width / 24, 0, 0, r.Height / 24, r.X, r.Y));
        if (s != null) d.DrawGeometry(null, new Pen(b, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, s);
        if (f != null) d.DrawGeometry(b, null, f); d.Pop();
    }
    public static FormattedText Fmt(Visual v, string s, double size, Brush b, FontWeight? w = null, bool num = true) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(num ? Num : Sans, FontStyles.Normal, w ?? FontWeights.Normal, FontStretches.Normal), size, b, VisualTreeHelper.GetDpi(v).PixelsPerDip);
}

public sealed class Icon : FrameworkElement
{
    string kind = "search"; Brush? brush;
    public string Kind { get => kind; set { if (kind == value) return; kind = value; InvalidateVisual(); } }
    public Brush? Brush { get => brush; set { brush = value; InvalidateVisual(); } }
    public double Stroke = 1.7;
    protected override void OnRender(DrawingContext d) { if (brush != null) Kit.DrawIcon(d, kind, new Rect(0, 0, ActualWidth, ActualHeight), brush, Stroke); }
}

/// <summary>One centred line of text in a box of known size. Lists with hundreds of entries use it, because a TextBlock works its line out several times over.</summary>
public sealed class Caption : FrameworkElement
{
    readonly string text; readonly double size; readonly Brush ink; FormattedText? line;
    public Caption(string text, double size, Brush ink, double width) { this.text = text; this.size = size; this.ink = ink; Width = width; Height = Math.Ceiling(size * 1.36); HorizontalAlignment = HorizontalAlignment.Center; IsHitTestVisible = false; }
    static readonly Typeface Face = new(Kit.Sans, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    /// <summary>Where the letters are, for the glass behind them.</summary>
    public Rect Ink { get { double w = Math.Min(line?.Width ?? 0, Width); return new Rect((Width - w) / 2, 0, w, Height); } }
    protected override void OnRender(DrawingContext d)
    {
        line ??= new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = Width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center }; d.DrawText(line, new Point(0, (Height - line.Height) / 2));
    }
}

/// <summary>Flat button: only its fill changes on hover, press or selection, with a short transition.</summary>
public class Btn : Button
{
    static readonly ControlTemplate Tpl = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/></ControlTemplate>");
    public double Radius = 9; readonly Theme t; bool selected; public Brush? Rest, SelectedFill;
    static readonly DependencyProperty Over = Level("Over"), Chosen = Level("Chosen"); static DependencyProperty Level(string n) => DependencyProperty.Register(n, typeof(double), typeof(Btn), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    void To(DependencyProperty p, bool on, int ms) { double v = on ? 1 : 0; if (IsVisible) BeginAnimation(p, new DoubleAnimation(v, TimeSpan.FromMilliseconds(ms))); else { BeginAnimation(p, null); SetValue(p, v); } }
    public bool Selected { get => selected; set { if (selected == value) return; selected = value; To(Chosen, value, value ? 90 : 160); } }
    public Btn(Theme t, object? content = null, Action? click = null)
    {
        // The system style adds 1px of padding, which would clip content that fills the button.
        this.t = t; Template = Tpl; Padding = new Thickness(0); BorderThickness = new Thickness(0); Content = content; FocusVisualStyle = null; Cursor = Cursors.Hand; HorizontalContentAlignment = HorizontalAlignment.Center; VerticalContentAlignment = VerticalAlignment.Center;
        FontFamily = Kit.Sans; FontSize = 14; Foreground = t.Ink; if (click != null) Click += (_, _) => click();
    }
    protected override void OnRender(DrawingContext d)
    {
        var r = new Rect(0, 0, ActualWidth, ActualHeight); double k = Math.Min(Radius, ActualHeight / 2);
        double on = (double)GetValue(Chosen), over = (double)GetValue(Over) * (1 - on); d.DrawRoundedRectangle(Rest ?? Brushes.Transparent, null, r, k, k);
        if (over > 0) { d.PushOpacity(over); d.DrawRoundedRectangle(t.Fill2, null, r, k, k); d.Pop(); } if (on > 0) { d.PushOpacity(on); d.DrawRoundedRectangle(SelectedFill ?? t.Fill2, null, r, k, k); d.Pop(); }
        if (IsPressed) d.DrawRoundedRectangle(t.Groove, null, r, k, k);
        if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice) d.DrawRoundedRectangle(null, new Pen(t.Accent, 2), new Rect(1, 1, Math.Max(r.Width - 2, 0), Math.Max(r.Height - 2, 0)), k, k);
    }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsMouseOverProperty) To(Over, IsMouseOver, IsMouseOver ? 80 : 180); else if (e.Property == IsKeyboardFocusedProperty || e.Property == IsPressedProperty) InvalidateVisual(); }
}

/// <summary>A window onto a longer list, with a slim bar beside it. The bar looks and works like the one of the large folders.</summary>
public sealed class Scroller : Grid
{
    readonly Grid rail; readonly Border thumb; readonly TranslateTransform slide = new(); double length;
    public double Offset { get; private set; }
    double Far => Math.Max(length - Height, 0);
    /// <param name="aside">How far the bar stands outside the list, in the margin of the glass.</param>
    public Scroller(Theme t, FrameworkElement list, double aside)
    {
        // A canvas, because any other panel would cut the list off at its own height before it is moved.
        list.RenderTransform = slide; var port = new Canvas { ClipToBounds = true, Children = { list } }; port.SizeChanged += (_, e) => list.Width = e.NewSize.Width;
        thumb = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = t.Ink2, Opacity = .55, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center };
        rail = new Grid { Width = 14, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -aside, 0), Children = { thumb }, Visibility = Visibility.Collapsed }; Children.Add(port); Children.Add(rail); Height = 0;
        double held = 0; void Slide(double y) => To((y - held) / Math.Max(Height - thumb.Height, 1) * Far, 0);
        rail.MouseLeftButtonDown += (_, e) => { e.Handled = true; double y = e.GetPosition(rail).Y, top = thumb.Margin.Top; held = y >= top && y <= top + thumb.Height ? y - top : thumb.Height / 2; rail.CaptureMouse(); Slide(y); };
        rail.MouseMove += (_, e) => { if (rail.IsMouseCaptured) Slide(e.GetPosition(rail).Y); }; rail.MouseLeftButtonUp += (_, e) => { e.Handled = true; rail.ReleaseMouseCapture(); };
        rail.MouseEnter += (_, _) => Kit.Fade(thumb, .9); rail.MouseLeave += (_, _) => Kit.Fade(thumb, .55);
    }
    public void Fit(double height, double length) { Height = height; this.length = length; To(Offset, 0); }
    /// <summary>Scrolls to this offset, as far as the list goes.</summary>
    public void To(double to, int ms = 170)
    {
        double far = Far; to = Math.Clamp(to, 0, far); rail.Visibility = far > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (far > 1) { thumb.Height = Math.Min(Math.Max(Height * Height / length, 22), Height); thumb.Margin = new Thickness(0, (Height - thumb.Height) * to / far, 0, 0); } if (Math.Abs(to - Offset) < .01) return;
        Offset = to; (Window.GetWindow(this) as SceneWindow)?.Scene.Stir(ms); slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
    /// <summary>False if there is nothing to scroll.</summary>
    public bool Wheel(double by) { if (Far <= 1) return false; To(Offset + by); return true; }
}

/// <summary>A groove with a drop of glass riding in it.</summary>
public sealed class GlassSlider : RangeBase
{
    readonly Theme t; readonly bool thin; public event Action<double>? Moved;
    static readonly Brush Shade = Freeze(new SolidColorBrush(Color.FromArgb(46, 0, 0, 0))), Bead = Freeze(new LinearGradientBrush(Colors.White, Color.FromRgb(232, 236, 240), 90));
    static Brush Freeze(Brush b) { b.Freeze(); return b; }
    public GlassSlider(Theme t, bool thin = false) { this.t = t; this.thin = thin; Maximum = 100; Height = thin ? 18 : 24; Focusable = true; FocusVisualStyle = null; Cursor = Cursors.Hand; SmallChange = 2; IsEnabledChanged += (_, _) => { Opacity = IsEnabled ? 1 : .4; }; }
    double Tw => thin ? 14 : 34; double Th => thin ? 14 : 22;
    protected override AutomationPeer OnCreateAutomationPeer() => new RangeBaseAutomationPeer(this);
    protected override void OnValueChanged(double a, double b) { base.OnValueChanged(a, b); InvalidateVisual(); }
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight, k = Maximum > Minimum ? (Value - Minimum) / (Maximum - Minimum) : 0, x = Tw / 2 + (w - Tw) * k, g = thin ? 5 : 8; if (w < Tw) return;
        d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        d.DrawRoundedRectangle(t.Groove, null, new Rect(0, (h - g) / 2, w, g), g / 2, g / 2); d.DrawRoundedRectangle(t.Accent, null, new Rect(0, (h - g) / 2, x, g), g / 2, g / 2);
        double s = IsMouseCaptured ? 1.12 : 1; var r = new Rect(x - Tw * s / 2, (h - Th * s) / 2, Tw * s, Th * s);
        d.DrawRoundedRectangle(Shade, null, new Rect(r.X - .5, r.Y + 1, r.Width + 1, r.Height + .5), r.Height / 2, r.Height / 2); d.DrawRoundedRectangle(Bead, null, r, r.Height / 2, r.Height / 2);
        if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice) d.DrawRoundedRectangle(null, new Pen(t.Accent, 2), Rect.Inflate(r, 3, 3), r.Height / 2 + 3, r.Height / 2 + 3);
    }
    void To(double v) { v = Math.Clamp(Math.Round(v), Minimum, Maximum); if (v == Value) return; Value = v; Moved?.Invoke(v); }
    void At(MouseEventArgs e) => To(Minimum + Math.Clamp((e.GetPosition(this).X - Tw / 2) / Math.Max(ActualWidth - Tw, 1), 0, 1) * (Maximum - Minimum));
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Focus(); At(e); InvalidateVisual(); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) At(e); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); InvalidateVisual(); }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnKeyDown(KeyEventArgs e)
    {
        double s = (Maximum - Minimum) / 50; double? v = e.Key switch { Key.Left or Key.Down => Value - s, Key.Right or Key.Up => Value + s, Key.PageDown => Value - s * 5, Key.PageUp => Value + s * 5, Key.Home => Minimum, Key.End => Maximum, _ => null };
        if (v is { } n) { To(n); e.Handled = true; }
    }
}

public sealed class Switch : ToggleButton
{
    readonly Theme t; static readonly DependencyProperty KProp = DependencyProperty.Register("K", typeof(double), typeof(Switch), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public Switch(Theme t, bool on, string name, Action<bool> changed)
    {
        this.t = t; Template = null; Width = 46; Height = 28; FocusVisualStyle = null; Cursor = Cursors.Hand; IsChecked = on; SetValue(KProp, on ? 1.0 : 0.0); this.Name(name);
        Click += (_, _) => { BeginAnimation(KProp, new DoubleAnimation(IsChecked == true ? 1 : 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase() }); changed(IsChecked == true); };
    }
    /// <summary>Follows a choice that was made elsewhere.</summary>
    public void Show(bool on) { if (IsChecked == on) return; IsChecked = on; BeginAnimation(KProp, null); SetValue(KProp, on ? 1.0 : 0.0); }
    protected override void OnRender(DrawingContext d)
    {
        double k = (double)GetValue(KProp); var r = new Rect(0, 0, 46, 28);
        d.DrawRoundedRectangle(t.Groove, null, r, 14, 14); d.PushOpacity(k); d.DrawRoundedRectangle(t.Accent, null, r, 14, 14); d.Pop(); d.DrawEllipse(Brushes.White, null, new Point(14 + 18 * k, 14), 11, 11);
        if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice) d.DrawRoundedRectangle(null, new Pen(t.Ink, 2), new Rect(1, 1, 44, 26), 13, 13);
    }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsKeyboardFocusedProperty) InvalidateVisual(); }
}

/// <summary>A row of mutually exclusive choices.</summary>
public sealed class Segment : Border
{
    readonly List<(string v, Btn b)> all = [];
    public Segment(Theme t, IEnumerable<(string v, string text, string? icon)> opts, string cur, Action<string> pick, double height = 32)
    {
        Background = t.Groove; CornerRadius = new CornerRadius(15); Padding = new Thickness(4); var g = new UniformGrid { Rows = 1 }; Child = g;
        foreach (var (v, text, icon) in opts)
        {
            var c = Kit.Line(); if (icon != null) c.Children.Add(Kit.Icon(icon, 19, t.Ink).M(0, 0, 7)); c.Children.Add(Kit.Text(text, 14, t.Ink, Kit.Mid));
            var b = new Btn(t, c) { Height = height, Radius = 11, Selected = v == cur }.Name(text); b.Click += (_, _) => { Set(v); pick(v); }; all.Add((v, b)); g.Children.Add(b);
        }
    }
    public void Set(string v) { foreach (var (k, b) in all) b.Selected = k == v; }
    internal void DevPick(string v) => all.First(x => x.v == v).b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
}

public static class Input
{
    static readonly ControlTemplate Tpl = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'><ScrollViewer x:Name='PART_ContentHost' Focusable='False' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden' VerticalAlignment='Center'/></ControlTemplate>");
    /// <summary>A text box with a hint. The TextBox is returned through <paramref name="box"/>.</summary>
    public static Grid Make(Theme t, string hint, double size, out TextBox box)
    {
        var b = new TextBox { Template = Tpl, FontSize = size, FontFamily = Kit.Sans, Foreground = t.Ink, CaretBrush = t.Accent, SelectionBrush = t.Accent, Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center }.Name(hint);
        var h = Kit.Text(hint, size, t.Ink2).M(2); h.IsHitTestVisible = false; b.TextChanged += (_, _) => h.Visibility = b.Text == "" ? Visibility.Visible : Visibility.Hidden;
        var g = new Grid { Background = Brushes.Transparent }; g.Children.Add(h); g.Children.Add(b); g.MouseLeftButtonDown += (_, _) => b.Focus(); box = b; return g;
    }
}
