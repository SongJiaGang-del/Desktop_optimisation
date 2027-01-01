using System.Runtime.InteropServices;
using System.Windows;

namespace Droplet;

/// <summary>
/// Live pictures of other windows on top of one of ours. The desktop compositor draws them itself, as for the previews of the Windows taskbar:
/// nothing is copied here, they follow the window they show, and those of minimised windows keep the last picture.
/// The documented way (DwmRegisterThumbnail) only makes hard corners. This one (exports 147 and 162 of dwmapi.dll, which Windows does not
/// document) hands over a picture that can be given round ones and can fade with the glass. Without it there are no pictures, see <see cref="Add"/>.
/// </summary>
public sealed unsafe class Previews : IDisposable
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PROPS { public uint Flags; public RECT To, From; public byte Opacity; public int Visible, ClientOnly; }
    [DllImport("dwmapi.dll", EntryPoint = "#147")] static extern int CreateSharedThumbnail(nint on, nint of, uint kind, PROPS* p, nint device, out nint visual, out nint thumb);
    [DllImport("dwmapi.dll", EntryPoint = "#162")] static extern int QuerySourceSize(nint of, bool clientOnly, out POINT size);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(nint thumb);
    [DllImport("dcomp.dll")] static extern int DCompositionCreateDevice3(nint graphics, in Guid iid, out nint device);
    static readonly Guid DesktopDevice = new("5F4633FE-1E08-4CB8-8C75-CE24333F5602"); static bool refused;

    readonly nint window, device, target, root, slide, fade; readonly List<nint> held = [], thumbs = []; bool closed;

    /// <param name="window">Which window they are shown on, above everything it draws itself. Clicks still go to that window.</param>
    public Previews(nint window)
    {
        this.window = window; if (refused) return;
        try
        {
            Check(DCompositionCreateDevice3(0, DesktopDevice, out device)); held.Add(device); nint o; Check(((delegate* unmanaged<nint, nint, int, nint*, int>)At(device, 24))(device, window, 1, &o)); held.Add(target = o);
            // The root stays where the window is and cuts everything off at the glass; what it holds moves along with the glass.
            root = Make(6); slide = Make(6); fade = Make(21); Check(((delegate* unmanaged<nint, nint, int>)At(root, 10))(root, fade)); Put(slide, root); Check(((delegate* unmanaged<nint, nint, int>)At(target, 3))(target, root));
        }
        catch (Exception e) { Refuse(e); }
    }
    static void Refuse(Exception e) { refused = true; Log.Write("this version of Windows does not hand out pictures of windows; menus show icons instead", e); }
    /// <summary>How large the picture of this window is, in pixels. Nothing if there is none.</summary>
    public static Size? SizeOf(nint of)
    {
        if (refused) return null; try { return QuerySourceSize(of, false, out var s) == 0 && s.X > 40 && s.Y > 40 ? new Size(s.X, s.Y) : null; } catch (EntryPointNotFoundException e) { Refuse(e); return null; }
    }
    /// <summary>Shows a window in this place, in pixels from the corner given to <see cref="Move"/>. False if that is not possible.</summary>
    public bool Add(nint of, Rect at, double round)
    {
        if (refused || closed) return false;
        try
        {
            // Shrunk in one go, thin text breaks up. So Windows makes it twice as large as needed, and the second half of the way is smooth.
            int w = (int)Math.Round(at.Width), h = (int)Math.Round(at.Height); var p = new PROPS { Flags = 1 | 4 | 8 | 0x4000000, To = new RECT(0, 0, w * 2, h * 2), Opacity = 255, Visible = 1 };
            if (CreateSharedThumbnail(window, of, 2, &p, device, out var picture, out var thumb) != 0) return false; held.Add(picture); thumbs.Add(thumb);
            nint clip = Make(22), box = Make(6), half = Make(6); var m = stackalloc float[6] { .5f, 0, 0, .5f, 0, 0 }; ((delegate* unmanaged<nint, float*, int>)At(half, 8))(half, m); foreach (var v in new[] { half, picture }) ((delegate* unmanaged<nint, int, int>)At(v, 11))(v, 1); ((delegate* unmanaged<nint, int, int>)At(box, 12))(box, 0); void Edge(int i, double v) => Set(clip, i, v); Edge(4, 0); Edge(6, 0); Edge(8, w); Edge(10, h); for (int i = 12; i <= 26; i += 2) Edge(i, round);
            Set(box, 4, Math.Round(at.X)); Set(box, 6, Math.Round(at.Y)); Check(((delegate* unmanaged<nint, nint, int>)At(box, 13))(box, clip)); Put(picture, half); Put(half, box); Put(box, slide); return true;
        }
        catch (Exception e) { Refuse(e); return false; }
    }
    /// <summary>Moves all of them along with the glass.</summary>
    /// <param name="port">The glass, in pixels of the window. Nothing shows outside it.</param>
    public void Move(double x, double y, Rect port, double opacity)
    {
        if (refused || closed || thumbs.Count == 0) return;
        Set(slide, 4, x); Set(slide, 6, y); Set(fade, 4, opacity); var c = stackalloc float[4] { (float)port.Left, (float)port.Top, (float)port.Right, (float)port.Bottom }; ((delegate* unmanaged<nint, float*, int>)At(root, 14))(root, c); Commit();
    }

    // ---- DirectComposition, by the place of each function in its interface ----
    static nint At(nint o, int i) => (*(nint**)o)[i];
    static void Check(int r) => Marshal.ThrowExceptionForHR(r);
    nint Make(int i) { nint o; Check(((delegate* unmanaged<nint, nint*, int>)At(device, i))(device, &o)); held.Add(o); return o; }
    static void Set(nint o, int i, double v) => ((delegate* unmanaged<nint, float, int>)At(o, i))(o, (float)v);
    static void Put(nint child, nint into) => Check(((delegate* unmanaged<nint, nint, int, nint, int>)At(into, 16))(into, child, 1, 0));
    void Commit() => ((delegate* unmanaged<nint, int>)At(device, 3))(device);

    public void Dispose()
    {
        if (closed) return; closed = true; if (target != 0) { ((delegate* unmanaged<nint, nint, int>)At(target, 3))(target, 0); Commit(); }
        foreach (var t in thumbs) _ = DwmUnregisterThumbnail(t); for (int i = held.Count - 1; i >= 0; i--) Marshal.Release(held[i]);
    }
}
