using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Lavender;

/// <summary>
/// VPN по системному прокси (Happ) или активному адаптеру sing-tun (Sota).
/// Реестр и сетевые адреса отслеживаются по событиям Windows. Таймер хранится между запусками.
/// Страна определяется по адресу выхода запроса Cloudflare.
/// </summary>
public sealed partial class Vpn
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    static readonly string StateFile = Path.Combine(Paths.Local, "vpn.json");

    readonly Action<Action> _dispatch;
    IntPtr _key;
    AutoResetEvent? _event;
    bool _closed;
    string _connection = "";
    int _generation;

    public bool On { get; private set; }
    public DateTimeOffset Since { get; private set; }
    /// <summary>Код страны выхода (DE) или "" — ещё не узнали.</summary>
    public string Country { get; private set; } = "";
    public Action? Changed;

    public Vpn(Action<Action> dispatch)
    {
        _dispatch = dispatch;
        VpnData? saved = null;
        try { if (File.Exists(StateFile)) saved = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(StateFile), DataJson.Default.VpnData); }
        catch (Exception e) { Log.Warn("vpn", "состояние не прочитано: " + e.GetType().Name); }
        _connection = ReadConnection();
        On = _connection.Length != 0;
        if (On)
        {
            // Был включён и при прошлом запуске — прежнее время; иначе — время последней записи ключа.
            bool same = saved is { On: true } && (saved.Connection ?? "proxy") == _connection;
            Since = same ? saved!.Since
                : (_connection == "proxy" ? KeyWriteTime() : null) ?? DateTimeOffset.Now;
            Country = same ? saved!.Country : "";
        }
        Save();
        if (Native.RegOpenKeyEx(Native.HKEY_CURRENT_USER, KeyPath, 0, Native.KEY_NOTIFY | 0x1 /* QUERY_VALUE */, out _key) == 0)
        {
            _event = new AutoResetEvent(false);
            Arm();
        }
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged; // guard: _dispatch через Shell.Post
        Refresh();
    }

    void OnNetworkAddressChanged(object? sender, EventArgs args) =>
        _dispatch(() => Refresh());

    void Arm()
    {
        if (_event == null || _closed) return;
        Native.RegNotifyChangeKeyValue(_key, false, Native.REG_NOTIFY_CHANGE_LAST_SET | Native.REG_NOTIFY_THREAD_AGNOSTIC,
            _event.SafeWaitHandle.DangerousGetHandle(), true);
        ThreadPool.RegisterWaitForSingleObject(_event, (_, _) => _dispatch(() => { Arm(); Refresh(); }), null, -1, true);
    }

    /// <summary>Проверить прокси и туннель после системного события. true — состояние изменилось.</summary>
    public bool Refresh()
    {
        if (_closed) return false;
        string connection = ReadConnection();
        if (connection == _connection) return false;
        _connection = connection;
        _generation++;
        On = connection.Length != 0;
        Since = DateTimeOffset.Now;
        Country = "";
        Log.Info("vpn", On ? "включён" : "выключен");
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Узнать страну выхода (в пуле потоков); результат — в UI-поток.</summary>
    public async Task LookupCountry()
    {
        if (!On || _closed) return;
        int generation = _generation;
        string text;
        // Сбой сети — не авария: предупреждение, а не исключение в Guard (там лимит 5 в минуту — выход оболочки).
        try { text = await Http.Get("https://www.cloudflare.com/cdn-cgi/trace"); }
        catch (Exception e) { Log.Warn("vpn", "страна не узнана: " + e.GetType().Name); return; }
        var loc = text.Split('\n').FirstOrDefault(l => l.StartsWith("loc="))?[4..].Trim() ?? "";
        if (_closed || generation != _generation || loc.Length != 2 || loc == Country) return;
        Country = loc;
        Log.Info("vpn", "страна выхода " + loc);
        Save();
        Changed?.Invoke();
    }

    static string ReadConnection()
    {
        if (HasLoopbackProxy()) return "proxy";
        try
        {
            var tunnel = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(adapter =>
                adapter.OperationalStatus == OperationalStatus.Up &&
                adapter.Description.Equals("sing-tun Tunnel", StringComparison.OrdinalIgnoreCase));
            return tunnel == null ? "" : "sing-tun:" + tunnel.Id;
        }
        catch (NetworkInformationException e)
        {
            Log.Warn("vpn", "сетевые адаптеры не прочитаны: " + e.GetType().Name);
            return "";
        }
    }

    static bool HasLoopbackProxy()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(KeyPath);
            if (k?.GetValue("ProxyEnable") is not int enable || enable == 0) return false;
            var server = k.GetValue("ProxyServer") as string ?? "";
            return server.Contains("127.0.0.1") || server.Contains("localhost", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    [LibraryImport("advapi32.dll", EntryPoint = "RegQueryInfoKeyW")]
    private static partial int RegQueryInfoKey(IntPtr key, IntPtr cls, IntPtr clsLen, IntPtr reserved, IntPtr subKeys, IntPtr maxSub,
        IntPtr maxCls, IntPtr values, IntPtr maxName, IntPtr maxValue, IntPtr secDesc, out long lastWrite);

    DateTimeOffset? KeyWriteTime()
    {
        if (Native.RegOpenKeyEx(Native.HKEY_CURRENT_USER, KeyPath, 0, 0x1, out var k) != 0) return null;
        try
        {
            return RegQueryInfoKey(k, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, out var ft) == 0 ? DateTimeOffset.FromFileTime(ft) : null;
        }
        finally { Native.RegCloseKey(k); }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Paths.Local);
            File.WriteAllText(StateFile, System.Text.Json.JsonSerializer.Serialize(new VpnData { On = On, Since = Since, Country = Country, Connection = _connection }, DataJson.Default.VpnData));
        }
        catch (Exception e) { Log.Warn("vpn", "состояние не записано: " + e.GetType().Name); }
    }

    public void Close()
    {
        _closed = true;
        NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        if (_key != IntPtr.Zero) Native.RegCloseKey(_key);
    }

    /// <summary>Название страны по-русски; неизвестный код — сам код.</summary>
    public static string CountryName(string code) => code.ToUpperInvariant() switch
    {
        "" => "",
        "DE" => "Германия", "NL" => "Нидерланды", "FI" => "Финляндия", "SE" => "Швеция", "NO" => "Норвегия", "DK" => "Дания",
        "US" => "США", "CA" => "Канада", "GB" => "Великобритания", "IE" => "Ирландия", "FR" => "Франция", "BE" => "Бельгия",
        "LU" => "Люксембург", "CH" => "Швейцария", "AT" => "Австрия", "CZ" => "Чехия", "PL" => "Польша", "LV" => "Латвия",
        "LT" => "Литва", "EE" => "Эстония", "TR" => "Турция", "KZ" => "Казахстан", "AM" => "Армения", "GE" => "Грузия",
        "AE" => "ОАЭ", "IL" => "Израиль", "JP" => "Япония", "KR" => "Корея", "SG" => "Сингапур", "HK" => "Гонконг",
        "IN" => "Индия", "ES" => "Испания", "PT" => "Португалия", "IT" => "Италия", "GR" => "Греция", "CY" => "Кипр",
        "RS" => "Сербия", "MD" => "Молдова", "BG" => "Болгария", "RO" => "Румыния", "HU" => "Венгрия", "IS" => "Исландия",
        "RU" => "Россия", "BY" => "Беларусь", "UA" => "Украина", "AU" => "Австралия", "BR" => "Бразилия",
        var c => c,
    };
}
