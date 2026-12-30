using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace Droplet;

/// <summary>Whatever is playing in any app that talks to the Windows media controls.</summary>
public static class Media
{
    public static bool Has, Playing; public static string Title = "", Artist = ""; public static ImageSource? Cover; public static TimeSpan Length;
    public static event Action? Changed;
    static GlobalSystemMediaTransportControlsSessionManager? man; static GlobalSystemMediaTransportControlsSession? cur; static TimeSpan pos; static DateTimeOffset at; static double rate = 1; static string key = ""; static int turn;

    public static async void Start()
    {
        try { man = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); man.CurrentSessionChanged += (_, _) => Ui(Pick); man.SessionsChanged += (_, _) => Ui(Pick); Ui(Pick); } catch (Exception e) { Log.Write("media", e); }
    }
    static void Ui(Action a) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(a);
    static void Pick()
    {
        try
        {
            var s = man?.GetSessions().FirstOrDefault(x => x.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) ?? man?.GetCurrentSession();
            if (cur != null) { cur.MediaPropertiesChanged -= OnProps; cur.PlaybackInfoChanged -= OnPlay; cur.TimelinePropertiesChanged -= OnTime; }
            cur = s; Has = s != null; if (s == null) { Title = Artist = key = ""; Cover = null; Playing = false; Changed?.Invoke(); return; }
            s.MediaPropertiesChanged += OnProps; s.PlaybackInfoChanged += OnPlay; s.TimelinePropertiesChanged += OnTime; ReadPlay(); ReadTime(); _ = ReadProps();
        }
        catch (Exception e) { Log.Write("media session", e); }
    }
    static void OnProps(GlobalSystemMediaTransportControlsSession s, object e) => Ui(() => _ = ReadProps());
    static void OnPlay(GlobalSystemMediaTransportControlsSession s, object e) => Ui(() => { bool was = Playing; ReadPlay(); if (was && !Playing) Pick(); });
    static void OnTime(GlobalSystemMediaTransportControlsSession s, object e) => Ui(ReadTime);
    static void ReadPlay() { try { var p = cur?.GetPlaybackInfo(); Playing = p?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; rate = p?.PlaybackRate ?? 1; Changed?.Invoke(); } catch { } }
    static void ReadTime() { try { var t = cur?.GetTimelineProperties(); if (t == null) return; pos = t.Position; at = t.LastUpdatedTime; Length = t.EndTime - t.StartTime; Changed?.Invoke(); } catch { } }
    static async Task ReadProps()
    {
        int my = ++turn; var s = cur; if (s == null) return;
        try
        {
            var p = await s.TryGetMediaPropertiesAsync(); if (my != turn || p == null) return; Title = p.Title; Artist = string.IsNullOrEmpty(p.Artist) ? p.AlbumTitle : p.Artist; var k = Title + "|" + Artist; if (k != key) Cover = null; key = k; Changed?.Invoke();
            if (p.Thumbnail == null) return; using var r = await p.Thumbnail.OpenReadAsync(); using var m = new MemoryStream(); await r.AsStreamForRead().CopyToAsync(m); if (my != turn || m.Length == 0) return;
            m.Position = 0; var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 160; b.StreamSource = m; b.EndInit(); b.Freeze(); Cover = b; Changed?.Invoke();
        }
        catch { }
    }
    public static TimeSpan Position { get { var p = pos; if (Playing && at.Year > 2000) p += (DateTimeOffset.Now - at) * rate; return p < TimeSpan.Zero ? TimeSpan.Zero : Length > TimeSpan.Zero && p > Length ? Length : p; } }
    public static async void Do(string a) { var s = cur; if (s == null) return; try { _ = a switch { "play" => await s.TryTogglePlayPauseAsync(), "next" => await s.TrySkipNextAsync(), _ => await s.TrySkipPreviousAsync() }; } catch { } }
    public static async void Seek(double k) { var s = cur; if (s == null || Length <= TimeSpan.Zero) return; try { var t = Length * k; if (await s.TryChangePlaybackPositionAsync(t.Ticks)) { pos = t; at = DateTimeOffset.Now; } } catch { } }
}
