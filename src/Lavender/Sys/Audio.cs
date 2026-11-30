using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Lavender;

/// <summary>
/// Громкость устройства вывода по умолчанию. Без опроса: IAudioEndpointVolumeCallback (громкость, «без звука»)
/// и IMMNotificationClient (сменилось устройство по умолчанию). Колбэки приходят в потоках пула —
/// Changed вызывается через dispatch (UI-поток) и Guard.
/// COM — с генерацией кода (GeneratedComInterface), совместимо с NativeAOT.
/// </summary>
public sealed partial class Audio
{
    readonly Action<Action> _dispatch;
    readonly IMMDeviceEnumerator _enumerator;
    readonly VolumeCallback _volumeCallback;
    readonly DeviceCallback _deviceCallback;
    IAudioEndpointVolume? _volume;

    public float Level { get; private set; }
    public bool Muted { get; private set; }
    public bool Available => _volume != null;
    public Action? Changed;

    public Audio(Action<Action> dispatch)
    {
        _dispatch = dispatch;
        _volumeCallback = new VolumeCallback(this);
        _deviceCallback = new DeviceCallback(this);
        var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        var iid = typeof(IMMDeviceEnumerator).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(clsid, IntPtr.Zero, 1 /* CLSCTX_INPROC_SERVER */, iid, out var ptr));
        _enumerator = (IMMDeviceEnumerator)Wrappers.GetOrCreateObjectForComInstance(ptr, CreateObjectFlags.None);
        Marshal.Release(ptr);
        _enumerator.RegisterEndpointNotificationCallback(_deviceCallback);
        Attach();
    }

    static readonly StrategyBasedComWrappers Wrappers = new();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, IntPtr outer, int ctx, in Guid iid, out IntPtr ppv);

    void Attach()
    {
        if (_volume != null) { try { _volume.UnregisterControlChangeNotify(_volumeCallback); } catch { } }
        _volume = null;
        if (_enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out var device) != 0 || device == null)
        {
            Log.Warn("звук", "нет устройства вывода по умолчанию");
            return;
        }
        var iid = typeof(IAudioEndpointVolume).GUID;
        if (device.Activate(iid, 1, IntPtr.Zero, out var ptr) != 0) return;
        _volume = (IAudioEndpointVolume)Wrappers.GetOrCreateObjectForComInstance(ptr, CreateObjectFlags.None);
        Marshal.Release(ptr);
        _volume.RegisterControlChangeNotify(_volumeCallback);
        Read();
    }

    void Read()
    {
        if (_volume == null) return;
        _volume.GetMasterVolumeLevelScalar(out var level);
        _volume.GetMute(out var mute);
        Level = level; Muted = mute != 0;
    }

    /// <summary>Изменить громкость на delta (доля 0…1), снять «без звука» при увеличении.</summary>
    public void Step(float delta)
    {
        if (_volume == null) return;
        var ctx = Guid.Empty;
        _volume.SetMasterVolumeLevelScalar(Math.Clamp(Level + delta, 0, 1), ctx);
        if (delta > 0 && Muted) _volume.SetMute(0, ctx);
    }

    public void ToggleMute()
    {
        if (_volume == null) return;
        var ctx = Guid.Empty;
        _volume.SetMute(Muted ? 0 : 1, ctx);
    }

    void OnVolume(bool muted, float level) =>
        _dispatch(() => { Muted = muted; Level = level; Changed?.Invoke(); });

    void OnDefaultDevice() =>
        _dispatch(() => { Attach(); Changed?.Invoke(); });

    [GeneratedComClass]
    sealed partial class VolumeCallback(Audio owner) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr data)
        {
            // AUDIO_VOLUME_NOTIFICATION_DATA: Guid (16), BOOL bMuted (4), float fMasterVolume (4), …
            int muted = Marshal.ReadInt32(data, 16);
            float level = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20));
            owner.OnVolume(muted != 0, level);
            return 0;
        }
    }

    [GeneratedComClass]
    sealed partial class DeviceCallback(Audio owner) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(IntPtr id, int state) => 0;
        public int OnDeviceAdded(IntPtr id) => 0;
        public int OnDeviceRemoved(IntPtr id) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, IntPtr id)
        {
            if (flow == 0 && role == 1) owner.OnDefaultDevice();
            return 0;
        }
        public int OnPropertyValueChanged(IntPtr id, Native.PROPERTYKEY key) => 0;
    }
}

[GeneratedComInterface, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
internal partial interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device);
    [PreserveSig] int GetDevice(IntPtr id, out IMMDevice? device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[GeneratedComInterface, Guid("D666063F-1587-4E43-81F1-B948E807363F")]
internal partial interface IMMDevice
{
    [PreserveSig] int Activate(in Guid iid, int ctx, IntPtr activationParams, out IntPtr endpoint);
}

[GeneratedComInterface, Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
internal partial interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
    [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetMasterVolumeLevel(float db, in Guid ctx);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, in Guid ctx);
    [PreserveSig] int GetMasterVolumeLevel(out float db);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float db, in Guid ctx);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, in Guid ctx);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float db);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute(int mute, in Guid ctx);
    [PreserveSig] int GetMute(out int mute);
}

[GeneratedComInterface, Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
internal partial interface IAudioEndpointVolumeCallback
{
    [PreserveSig] int OnNotify(IntPtr data);
}

[GeneratedComInterface, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
internal partial interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged(IntPtr id, int state);
    [PreserveSig] int OnDeviceAdded(IntPtr id);
    [PreserveSig] int OnDeviceRemoved(IntPtr id);
    [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, IntPtr id);
    [PreserveSig] int OnPropertyValueChanged(IntPtr id, Native.PROPERTYKEY key);
}
