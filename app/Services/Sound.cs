using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Droplet;

/// <summary>
/// Volume of the default output device. Windows reports every change, whoever makes it, so nothing is polled.
/// All audio objects live on one background thread: a device that is just being unplugged can take a while to answer.
/// </summary>
public static class Sound
{
    /// <summary>False while there is no output device.</summary>
    public static bool Has { get; private set; }
    public static bool Muted { get; private set; }
    public static int Level { get; private set; }
    public static event Action? Changed;

    static readonly BlockingCollection<Action> work = []; static readonly Guid me = Guid.NewGuid(); static int want = -1;
    static IMMDeviceEnumerator? devices; static IAudioEndpointVolume? volume; static readonly Listener listener = new(); static readonly Watcher watcher = new();

    public static void Start()
    {
        var t = new Thread(() => { foreach (var a in work.GetConsumingEnumerable()) try { a(); } catch (Exception e) { Log.Write("sound", e); } }) { IsBackground = true, Name = "sound" }; t.SetApartmentState(ApartmentState.MTA); t.Start();
        work.Add(() => { devices = (IMMDeviceEnumerator)new MMDeviceEnumerator(); devices.RegisterEndpointNotificationCallback(watcher); Open(); });
    }
    static void Open()
    {
        if (volume != null) { try { volume.UnregisterControlChangeNotify(listener); } catch { } Marshal.ReleaseComObject(volume); volume = null; }
        if (devices == null || devices.GetDefaultAudioEndpoint(0, 1, out var d) != 0 || d == null) { Tell(false, 0, false); return; }
        d.Activate(typeof(IAudioEndpointVolume).GUID, 23, 0, out var o); Marshal.ReleaseComObject(d); volume = (IAudioEndpointVolume)o; volume.RegisterControlChangeNotify(listener);
        volume.GetMasterVolumeLevelScalar(out var v); volume.GetMute(out var m); Tell(true, v, m);
    }
    static void Tell(bool has, float level, bool muted) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Now(has, (int)Math.Round(level * 100), muted));
    static void Now(bool has, int level, bool muted) { if (has == Has && level == Level && muted == Muted) return; Has = has; Level = level; Muted = muted; Changed?.Invoke(); }
    /// <summary>Runs a change; if the device has gone in the meantime, once more on its successor.</summary>
    static void Do(Action<IAudioEndpointVolume> a) => work.Add(() => { if (volume == null) return; try { a(volume); } catch (COMException) { Open(); if (volume != null) a(volume); } });

    /// <summary>Turning the volume up also ends muting, as the keys on a keyboard do.</summary>
    public static void Set(int level)
    {
        if (!Has) return; level = Math.Clamp(level, 0, 100); bool wake = Muted && level > Level; Now(true, level, Muted && !wake);
        if (wake) Do(v => v.SetMute(false, me));
        // A fast wheel asks for many steps; only the latest one matters.
        if (Interlocked.Exchange(ref want, level) < 0) Do(v => { int l = Interlocked.Exchange(ref want, -1); if (l >= 0) v.SetMasterVolumeLevelScalar(l / 100f, me); });
    }
    public static void Mute(bool on) { if (!Has) return; Now(true, Level, on); Do(v => v.SetMute(on, me)); }

    sealed class Listener : IAudioEndpointVolumeCallback
    {
        // Data: who made the change (16 bytes), muted, level. Our own changes are already on screen.
        public int OnNotify(nint p) { if (p != 0 && Marshal.PtrToStructure<Guid>(p) != me) Tell(true, BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, 20)), Marshal.ReadInt32(p, 16) != 0); return 0; }
    }
    sealed class Watcher : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string id, uint state) => 0;
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, string? id) { if (flow == 0 && role == 1) work.Add(Open); return 0; }
        public int OnPropertyValueChanged(string id, Key key) => 0;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] public struct Key { public Guid Id; public int Pid; }
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator;
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, uint mask, out nint list);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? d);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice d);
        void RegisterEndpointNotificationCallback(IMMNotificationClient c);
        void UnregisterEndpointNotificationCallback(IMMNotificationClient c);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { void Activate(in Guid iid, int context, nint p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IAudioEndpointVolumeCallback c);
        void UnregisterControlChangeNotify(IAudioEndpointVolumeCallback c);
        void GetChannelCount(out uint n);
        void SetMasterVolumeLevel(float db, in Guid who);
        void SetMasterVolumeLevelScalar(float v, in Guid who);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float v);
        void SetChannelVolumeLevel(uint c, float db, in Guid who);
        void SetChannelVolumeLevelScalar(uint c, float v, in Guid who);
        void GetChannelVolumeLevel(uint c, out float db);
        void GetChannelVolumeLevelScalar(uint c, out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool on, in Guid who);   // answers 1 when nothing changed
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool on);
    }
    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolumeCallback { [PreserveSig] int OnNotify(nint data); }
    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, uint state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, Key key);
    }
}
