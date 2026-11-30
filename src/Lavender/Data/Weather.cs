using System.Globalization;
using System.Text.Json;

namespace Lavender;

/// <summary>
/// Погода Open-Meteo (без ключа, CC BY 4.0 — атрибуция в design/LICENSES.md и подсказке карточки).
/// Координаты города — геокодером Open-Meteo один раз, дальше из кэша, пока город в конфиге тот же.
/// </summary>
public static class Weather
{
    public static string GeocodeUrl(string city) =>
        "https://geocoding-api.open-meteo.com/v1/search?count=1&language=ru&name=" + Uri.EscapeDataString(city);

    public static string ForecastUrl(double lat, double lon) => string.Create(CultureInfo.InvariantCulture,
        $"https://api.open-meteo.com/v1/forecast?latitude={lat:0.####}&longitude={lon:0.####}&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day&timezone=auto");

    /// <summary>Первый результат геокодера: широта, долгота; null — город не найден.</summary>
    public static (double Lat, double Lon)? ParseGeocode(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var res) || res.GetArrayLength() == 0) return null;
        var r = res[0];
        return (r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble());
    }

    public static void ParseForecast(string json, WeatherData into)
    {
        using var doc = JsonDocument.Parse(json);
        var c = doc.RootElement.GetProperty("current");
        into.Temp = c.GetProperty("temperature_2m").GetDouble();
        into.Feels = c.GetProperty("apparent_temperature").GetDouble();
        into.Humidity = (int)Math.Round(c.GetProperty("relative_humidity_2m").GetDouble());
        into.Code = c.GetProperty("weather_code").GetInt32();
        into.IsDay = c.GetProperty("is_day").GetInt32() == 1;
    }

    /// <summary>Код погоды WMO → иконка Tabler и подпись по-русски.</summary>
    public static (string Icon, string Text) Describe(int code, bool day) => code switch
    {
        0 => (day ? "sun" : "moon", "Ясно"),
        1 => (day ? "sun" : "moon", "Малооблачно"),
        2 => ("cloud", "Переменная облачность"),
        3 => ("cloud", "Облачно"),
        45 or 48 => ("cloud-fog", "Туман"),
        51 or 53 or 55 => ("cloud-rain", "Морось"),
        56 or 57 => ("cloud-rain", "Ледяная морось"),
        61 or 63 => ("cloud-rain", "Дождь"),
        65 => ("cloud-rain", "Сильный дождь"),
        66 or 67 => ("cloud-rain", "Ледяной дождь"),
        71 or 73 => ("cloud-snow", "Снег"),
        75 => ("cloud-snow", "Сильный снег"),
        77 => ("cloud-snow", "Снежная крупа"),
        80 or 81 => ("cloud-rain", "Ливень"),
        82 => ("cloud-rain", "Сильный ливень"),
        85 or 86 => ("cloud-snow", "Снегопад"),
        95 => ("cloud-storm", "Гроза"),
        96 or 99 => ("cloud-storm", "Гроза с градом"),
        _ => ("cloud", "—"),
    };

    /// <summary>Температура как в моке: +4°, −3°, 0°.</summary>
    public static string Degrees(double t)
    {
        int v = (int)Math.Round(t, MidpointRounding.AwayFromZero);
        return v > 0 ? $"+{v}°" : v < 0 ? $"−{-v}°" : "0°";
    }
}

/// <summary>
/// Когда запрашивать данные (погода, календарь): по плану раз в интервал; без сети и под окнами — не запрашивать,
/// запомнить «должен» и сделать один запрос, когда появится сеть или откроется рабочий стол. Не чаще раза в 60 с.
/// Нарастающих повторов нет: неудача ждёт следующего планового срока или появления сети.
/// </summary>
public sealed class FetchPlan
{
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(60);
    public TimeSpan Interval;
    public DateTimeOffset? LastAttempt, LastSuccess;
    /// <summary>Срок наступил, но запрос отложен (нет сети или рабочий стол перекрыт).</summary>
    public bool Pending;

    public bool LastFailed => LastAttempt != null && (LastSuccess == null || LastSuccess < LastAttempt);

    /// <summary>Сколько ждать до планового запроса.</summary>
    public TimeSpan Wait(DateTimeOffset now) =>
        LastAttempt is { } a && a + Interval > now ? a + Interval - now : TimeSpan.Zero;

    /// <summary>Можно ли запросить по событию (сеть появилась, стол открылся): есть что догонять и прошло ≥ 60 с.</summary>
    public bool CatchUp(DateTimeOffset now) =>
        (Pending || LastFailed || LastAttempt == null) && (LastAttempt == null || now - LastAttempt >= MinGap);
}
