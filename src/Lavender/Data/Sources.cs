using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Lavender;

/// <summary>
/// HTTP островка: один клиент на процесс, системный прокси (Happ) — как у браузера, тайм-аут 15 с.
/// Запросы — в пуле потоков, ответ возвращается в UI-поток вызывающим.
/// </summary>
public static class Http
{
    static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30), // соединения не висят между редкими запросами
    })
    {
        Timeout = TimeSpan.FromSeconds(15),
        DefaultRequestHeaders = { { "User-Agent", "lavender-shell" } },
    };

    public static Task<string> Get(string url) => Client.GetStringAsync(url);

    public static Task<HttpResponseMessage> Send(HttpRequestMessage req) => Client.SendAsync(req);
}

/// <summary>Кэш данных островка: %LOCALAPPDATA%\lavender-shell\cache\*.json. Ошибка чтения — как будто кэша нет.</summary>
public static class Cache
{
    public static readonly string Dir = Path.Combine(Paths.Local, "cache");

    public static T? Load<T>(string name, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            var path = Path.Combine(Dir, name);
            return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), type) : null;
        }
        catch (Exception e) { Log.Warn("кэш", $"{name} не прочитан: {e.GetType().Name}"); return null; }
    }

    public static void Save<T>(string name, T value, JsonTypeInfo<T> type)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var path = Path.Combine(Dir, name);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, type));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception e) { Log.Warn("кэш", $"{name} не записан: {e.GetType().Name}"); }
    }
}

/// <summary>Погода: геокодер (один раз на город) и текущая погода.</summary>
public static class WeatherSource
{
    public static async Task<WeatherData> Load(string city, WeatherData? last)
    {
        var w = new WeatherData { City = city };
        if (last != null && last.City == city && (last.Lat != 0 || last.Lon != 0)) { w.Lat = last.Lat; w.Lon = last.Lon; }
        else
        {
            var geo = Weather.ParseGeocode(await Http.Get(Weather.GeocodeUrl(city)))
                ?? throw new InvalidOperationException("город не найден: " + city);
            (w.Lat, w.Lon) = geo;
        }
        Weather.ParseForecast(await Http.Get(Weather.ForecastUrl(w.Lat, w.Lon)), w);
        w.Updated = DateTimeOffset.Now;
        return w;
    }
}

/// <summary>
/// Календарь: секретные адреса iCal из диспетчера учётных данных, по одному на календарь.
/// Условный запрос (ETag / Last-Modified): если лента не менялась, разбирать её заново не нужно.
/// Адреса — только внутри этого класса, в лог — номер записи, размер, код ответа.
/// </summary>
public static class CalendarSource
{
    sealed class Feed
    {
        public string? ETag;
        public DateTimeOffset? Modified;
        public List<CalEvent> Events = [];
        public DateTimeOffset Until;
    }

    static readonly Dictionary<string, Feed> Feeds = [];

    /// <summary>Сколько записей календаря в диспетчере учётных данных.</summary>
    public static int Count(string prefix) => Credentials.List(prefix).Count;

    public static async Task<CalendarData> Load(string prefix, int days)
    {
        var creds = Credentials.List(prefix);
        var now = DateTimeOffset.Now;
        var to = new DateTimeOffset(now.Date.AddDays(days + 1));
        var all = new List<CalEvent>();
        int failed = 0;
        foreach (var (target, url) in creds)
        {
            var label = target.Length > prefix.Length ? target[prefix.Length..] : target;
            try { all.AddRange(await LoadOne(label, url, now, to)); }
            catch (Exception e)
            {
                failed++;
                // Сообщения HttpRequestException не содержат адреса, но пишем только тип и код — на всякий случай.
                Log.Warn("календарь", $"запись {label}: {e.GetType().Name}{(e is HttpRequestException h && h.StatusCode != null ? " " + (int)h.StatusCode : "")}");
            }
        }
        if (creds.Count > 0 && failed == creds.Count) throw new InvalidOperationException("ни один календарь не загружен");
        return new CalendarData
        {
            Updated = now,
            Calendars = creds.Count,
            Events = all.Where(e => e.End > now).OrderBy(e => e.Start)
                .Select(e => new CalEventData { Title = e.Title, Start = e.Start, End = e.End, AllDay = e.AllDay }).ToList(),
        };
    }

    static async Task<List<CalEvent>> LoadOne(string label, string url, DateTimeOffset now, DateTimeOffset to)
    {
        Feeds.TryGetValue(url, out var feed);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (feed != null && feed.Until >= to)
        {
            if (feed.ETag != null) req.Headers.TryAddWithoutValidation("If-None-Match", feed.ETag);
            if (feed.Modified != null) req.Headers.IfModifiedSince = feed.Modified;
        }
        using var resp = await Http.Send(req);
        if (resp.StatusCode == HttpStatusCode.NotModified && feed != null)
        {
            Log.Info("календарь", $"запись {label}: не менялась (304)");
            return feed.Events;
        }
        resp.EnsureSuccessStatusCode();
        var text = await resp.Content.ReadAsStringAsync();
        var res = ICal.Parse(text, now, to);
        foreach (var w in res.Warnings.Distinct()) Log.Warn("календарь", $"запись {label}: {w}");
        Log.Info("календарь", $"запись {label}: {text.Length / 1024} КБ, событий в окне {res.Events.Count}, ETag {(resp.Headers.ETag != null ? "есть" : "нет")}");
        Feeds[url] = new Feed { ETag = resp.Headers.ETag?.ToString(), Modified = resp.Content.Headers.LastModified, Events = res.Events, Until = to };
        return res.Events;
    }
}
