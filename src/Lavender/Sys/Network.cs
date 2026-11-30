using System.Runtime.InteropServices;

namespace Lavender;

/// <summary>
/// Значок сети в капсуле дока (как в моке: Wi-Fi). Без опроса:
/// связность — NotifyNetworkConnectivityHintChange (iphlpapi), сила сигнала Wi-Fi — WlanRegisterNotification (wlanapi).
/// Колбэки приходят в потоках пула — Changed через dispatch (UI-поток, Guard).
/// </summary>
public sealed unsafe partial class Network
{
    readonly Action<Action> _dispatch;
    IntPtr _hintHandle, _wlan;
    static Network? _instance;

    /// <summary>Имя иконки Tabler: wifi-0…wifi (по сигналу), network (проводная), world-off (нет интернета), wifi-off.</summary>
    public string Icon { get; private set; } = "wifi-off";
    /// <summary>Есть интернет (по оценке Windows). Без него островок не делает запросов.</summary>
    public bool Internet { get; private set; } = true;
    public Action? Changed;

    public Network(Action<Action> dispatch)
    {
        _dispatch = dispatch;
        _instance = this;
        if (WlanOpenHandle(2, IntPtr.Zero, out _, out _wlan) == 0)
            WlanRegisterNotification(_wlan, 0x8 | 0x10 /* ACM | MSM */, true, &OnWlan, IntPtr.Zero, IntPtr.Zero, out _);
        else _wlan = IntPtr.Zero;
        NotifyNetworkConnectivityHintChange(&OnHint, IntPtr.Zero, true, out _hintHandle);
        Refresh();
    }

    // NL_NETWORK_CONNECTIVITY_HINT: уровень, стоимость, три BOOLEAN — 12 байт.
    [StructLayout(LayoutKind.Sequential, Size = 12)] struct Hint { public int Level, Cost; }
    const int LevelInternet = 3, LevelConstrained = 4;

    [LibraryImport("iphlpapi.dll")]
    private static partial int NotifyNetworkConnectivityHintChange(delegate* unmanaged<IntPtr, Hint, void> cb, IntPtr ctx,
        [MarshalAs(UnmanagedType.U1)] bool initial, out IntPtr handle);
    [LibraryImport("iphlpapi.dll")] private static partial int GetNetworkConnectivityHint(out Hint hint);

    [LibraryImport("wlanapi.dll")] private static partial int WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [LibraryImport("wlanapi.dll")]
    private static partial int WlanRegisterNotification(IntPtr h, uint source, [MarshalAs(UnmanagedType.Bool)] bool ignoreDuplicate,
        delegate* unmanaged<IntPtr, IntPtr, void> cb, IntPtr ctx, IntPtr reserved, out uint prev);
    [LibraryImport("wlanapi.dll")] private static partial int WlanEnumInterfaces(IntPtr h, IntPtr reserved, out IntPtr list);
    [LibraryImport("wlanapi.dll")]
    private static partial int WlanQueryInterface(IntPtr h, Guid* iface, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr type);
    [LibraryImport("wlanapi.dll")] private static partial void WlanFreeMemory(IntPtr p);

    [UnmanagedCallersOnly]
    static void OnHint(IntPtr ctx, Hint hint) => Post();

    [UnmanagedCallersOnly]
    static void OnWlan(IntPtr data, IntPtr ctx) => Post();

    static void Post()
    {
        try
        {
            var me = _instance;
            me?._dispatch(() => { if (me.Refresh()) me.Changed?.Invoke(); });
        }
        catch (Exception e) { Guard.Report("сеть", e); }
    }

    /// <summary>Пересчитать значок; true — изменился.</summary>
    bool Refresh()
    {
        var old = Icon;
        bool oldInternet = Internet;
        GetNetworkConnectivityHint(out var hint);
        bool internet = Internet = hint.Level is LevelInternet or LevelConstrained;
        int? signal = WifiSignal();
        Icon = signal is int q
            ? (!internet ? "world-off" : q <= 25 ? "wifi-0" : q <= 50 ? "wifi-1" : q <= 75 ? "wifi-2" : "wifi")
            : internet ? "network" : "wifi-off";
        return Icon != old || internet != oldInternet;
    }

    /// <summary>Качество сигнала 0…100 подключённого Wi-Fi или null, если Wi-Fi не подключён.</summary>
    int? WifiSignal()
    {
        if (_wlan == IntPtr.Zero || WlanEnumInterfaces(_wlan, IntPtr.Zero, out var list) != 0) return null;
        try
        {
            // WLAN_INTERFACE_INFO_LIST: DWORD число, DWORD индекс, затем элементы по 532 байта:
            // GUID (16), WCHAR описание[256] (512), состояние (4); 1 = подключено.
            int n = Marshal.ReadInt32(list);
            for (int i = 0; i < n; i++)
            {
                var item = list + 8 + i * 532;
                if (Marshal.ReadInt32(item, 528) != 1) continue;
                var guid = Marshal.PtrToStructure<Guid>(item);
                if (WlanQueryInterface(_wlan, &guid, 7 /* current_connection */, IntPtr.Zero, out _, out var attr, IntPtr.Zero) != 0) continue;
                // WLAN_CONNECTION_ATTRIBUTES: состояние, режим, имя профиля (512), затем атрибуты связи;
                // wlanSignalQuality — смещение 576.
                int q = Marshal.ReadInt32(attr, 576);
                WlanFreeMemory(attr);
                return Math.Clamp(q, 0, 100);
            }
            return null;
        }
        finally { WlanFreeMemory(list); }
    }
}
