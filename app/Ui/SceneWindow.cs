using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Droplet;

/// <summary>
/// Borderless window with a glass scene. "Layered" windows let clicks through where nothing is drawn;
/// the full-screen desktop layer uses the cheaper DWM transparency instead.
/// </summary>
public class SceneWindow : Window
{
    public readonly Monitor Mon; public readonly Theme T; public readonly GlassScene Scene; protected readonly RECT Place; readonly bool layered, focus; protected nint H; public bool Concealed { get; private set; }
    public static RECT Region(Monitor m, double x, double y, double w, double h) { int l = m.Bounds.L + (int)Math.Round(x * m.Scale), t = m.Bounds.T + (int)Math.Round(y * m.Scale); return new RECT(l, t, l + (int)Math.Round(w * m.Scale), t + (int)Math.Round(h * m.Scale)); }

    protected SceneWindow(Monitor mon, Theme t, RECT place, bool layered = true, bool focus = false)
    {
        Mon = mon; T = t; Place = place; this.layered = layered; this.focus = focus; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = focus; Background = Brushes.Transparent; AllowsTransparency = layered; Topmost = layered; Title = "水滴桌面"; FontFamily = Kit.Sans; UseLayoutRounding = false; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        WindowStartupLocation = WindowStartupLocation.Manual; Left = place.L / mon.Scale; Top = place.T / mon.Scale; Width = place.W / mon.Scale; Height = place.H / mon.Scale; Content = Scene = new GlassScene(t, mon, place); PreviewMouseDown += (_, _) => MenuWindow.Press(); PreviewMouseUp += (_, _) => Dispatcher.BeginInvoke(MenuWindow.Release);
    }
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e); H = new WindowInteropHelper(this).Handle; var s = HwndSource.FromHwnd(H); s.AddHook(Hook);
        long ex = Native.GetWindowLongPtr(H, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW; if (!focus && layered) ex |= Native.WS_EX_NOACTIVATE; Native.SetWindowLongPtr(H, Native.GWL_EXSTYLE, (nint)ex);
        if (!layered) { s.CompositionTarget.BackgroundColor = Colors.Transparent; var m = new Native.MARGINS { L = -1, R = -1, T = -1, B = -1 }; _ = Native.DwmExtendFrameIntoClientArea(H, ref m); int off = 1; _ = Native.DwmSetWindowAttribute(H, 33, ref off, 4); int none = unchecked((int)0xFFFFFFFE); _ = Native.DwmSetWindowAttribute(H, 34, ref none, 4); }
        Put();
    }
    protected void Put() { if (H != 0) Native.SetWindowPos(H, 0, Place.L, Place.T, Place.W, Place.H, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); }
    protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(Put, DispatcherPriority.Loaded); }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] protected struct WINDOWPOS { public nint H, After; public int X, Y, W, Hh; public uint Flags; }
    protected bool Movable; 
    protected virtual nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        // Windows and WPF both try to rescale a window that lands on another monitor; the size is already right.
        if (msg == 0x46) { var p = System.Runtime.InteropServices.Marshal.PtrToStructure<WINDOWPOS>(l); if ((p.Flags & Native.SWP_NOSIZE) == 0) { p.W = Place.W; p.Hh = Place.H; } if (!Movable && (p.Flags & Native.SWP_NOMOVE) == 0) { p.X = Place.L; p.Y = Place.T; } System.Runtime.InteropServices.Marshal.StructureToPtr(p, l, false); }
        if (msg == 0x21 && !focus && layered) { handled = true; return 3; } return 0;
    }
    public virtual void Conceal(bool v) { if (v == Concealed) return; Concealed = v; Scene.Paused = v; Native.ShowWindow(H, v ? 0 : 8); if (!v) Scene.Wake(); }
    protected override void OnClosed(EventArgs e) { Scene.Close(); base.OnClosed(e); }
    protected static void Light(MouseEventArgs e, FrameworkElement on)
    {
        if (!App.Full) return; double a = Math.Atan2(-.83, -.55) + (e.GetPosition(on).X / Math.Max(on.ActualWidth, 1) - .5) * .9; if (Math.Abs(Math.Cos(a) - GlassScene.LightX) < .004) return; GlassScene.LightX = Math.Cos(a); GlassScene.LightY = Math.Sin(a);
    }
}

public sealed record MenuItem(string Icon, string Text, Action Act, AppEntry? App = null);

/// <summary>Right-click and list menus.</summary>
public sealed class MenuWindow : Window
{
    static MenuWindow? open; bool closing; string? key; static string? pressed; static MenuWindow? under;
    /// <summary>
    /// The top bar and the Dock never take the focus, so an open menu does not notice clicks on them and has to be told. The click
    /// itself comes first: on the same spot it only closes the menu, on another button it opens the next one. Anywhere else, the menu closes afterwards.
    /// </summary>
    internal static void Press() { under = open; pressed = open?.key; }
    internal static void Release() { if (under != null && under == open) open.Shut(); under = null; pressed = null; }
    public static void Show(Theme t, IEnumerable<(string icon, string text, Action act)> items, bool above = false, RECT? anchor = null, string? dock = null, string? key = null) => List(t, items.Select(i => new MenuItem(i.icon, i.text, i.act)), above, anchor, dock, key);
    /// <param name="key">Which button or icon this menu belongs to. Asking for it again while it is open closes it.</param>
    public static void List(Theme t, IEnumerable<MenuItem> items, bool above = false, RECT? anchor = null, string? dock = null, string? key = null)
    {
        bool same = key != null && (key == pressed || key == open?.key); pressed = null; open?.Shut(); if (same) return; Native.GetCursorPos(out var p); open = new MenuWindow(t, items.ToList()) { key = key }; var mon = App.Mons.FirstOrDefault(m => p.X >= m.Bounds.L && p.X < m.Bounds.R && p.Y >= m.Bounds.T && p.Y < m.Bounds.B) ?? App.Mons[0]; var w = open;
        w.Left = p.X / mon.Scale; w.Top = p.Y / mon.Scale; w.SourceInitialized += (_, _) => { var h = new WindowInteropHelper(w).Handle; Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, (nint)(Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW)); };
        w.Show(); w.UpdateLayout(); var hw = new WindowInteropHelper(w).Handle; Native.GetWindowRect(hw, out var r); int x = p.X, y = above ? p.Y - r.H : p.Y; if (anchor is { } a) { x = above ? (a.L + a.R) / 2 - r.W / 2 : a.L - 14; y = above ? a.T - r.H : a.B - 8;
            // From a Dock icon: open away from the side it sits on, centred on the icon.
            if (dock != null) { x = dock switch { "left" => a.R - 8, "right" => a.L - r.W + 8, _ => (a.L + a.R - r.W) / 2 }; y = dock switch { "top" => a.B - 8, "bottom" => a.T - r.H + 8, _ => (a.T + a.B - r.H) / 2 }; } }
        x = Math.Clamp(x, mon.Bounds.L + 4, Math.Max(mon.Bounds.R - r.W - 4, mon.Bounds.L + 4)); y = Math.Clamp(y, mon.Bounds.T + 4, Math.Max(mon.Bounds.B - r.H - 4, mon.Bounds.T + 4)); Native.SetWindowPos(hw, 0, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER); Native.SetForegroundWindow(hw); w.Activate();
        // Without focus the menu would not notice clicks elsewhere and could stay on top of an app.
        var guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) }; guard.Tick += (_, _) => { if (w.closing) guard.Stop(); else if (!w.IsActive) { guard.Stop(); w.Shut(); } }; guard.Start();
    }
    MenuWindow(Theme t, List<MenuItem> items)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize; Title = "菜单"; FontFamily = Kit.Sans;
        var s = new StackPanel(); foreach (var (icon, text, act, app) in items) { var b = new Btn(t, Kit.Line((app != null ? new Tile(20, app) : (FrameworkElement)Kit.Icon(icon, 18, t.Ink)).M(0, 0, 10), Kit.Text(text.Length > 40 ? text[..40] + "…" : text, 14, t.Ink)), () => { Shut(); act(); }) { Height = 35, Radius = 11, Padding = new Thickness(13, 0, 16, 0), HorizontalContentAlignment = HorizontalAlignment.Left }.Name(text); s.Children.Add(b); }
        Content = new Border { Margin = new Thickness(14), Padding = new Thickness(7), CornerRadius = new CornerRadius(17), Background = t.Solid, BorderBrush = t.Line, BorderThickness = new Thickness(1), Child = s, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = .22, Direction = 270 } };
        Deactivated += (_, _) => Shut(); PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Shut(); else if (e.Key is Key.Down or Key.Up) { (Keyboard.FocusedElement as UIElement ?? this).MoveFocus(new TraversalRequest(e.Key == Key.Down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous)); e.Handled = true; } };
    }
    void Shut() { if (closing) return; closing = true; if (open == this) open = null; Dispatcher.BeginInvoke(Close); }
}

public sealed class ToastWindow : SceneWindow
{
    readonly TextBlock text; readonly Panel p; readonly DispatcherTimer t = new() { Interval = TimeSpan.FromSeconds(2.6) };
    public ToastWindow(Monitor m, Theme th) : base(m, th, Region(m, m.Width / 2 - 260, m.Height - Math.Max(190, Dock.Room("bottom") + 100), 520, 76))
    {
        IsHitTestVisible = false; text = Kit.Text("", 14, th.Ink, Kit.Mid); p = Scene.Add(18, new Border { Child = text, Padding = new Thickness(20, 9, 20, 10) }, .34); t.Tick += (_, _) => { t.Stop(); p.Leave(260, 40); Scene.Wake(); };
    }
    public void Say(string s) { text.Text = s; if (!IsVisible) Show(); var z = p.Natural(); p.Origin = new Point(260, 44); p.Target(260 - z.Width / 2, 16, z.Width, z.Height); Scene.Retint(); Scene.Wake(); t.Stop(); t.Start(); }
}
