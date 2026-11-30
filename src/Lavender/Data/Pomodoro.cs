using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lavender;

public enum PomoPhase { Focus, Short, Long }

/// <summary>
/// Помодоро — состояние без таймеров (их ставит островок). Цикл идёт сам (решение владельца 2026-11-01):
/// фокус → короткий перерыв → … → после Cycles фокусов длинный перерыв → снова фокус № 1; остановка — только паузой.
/// Время окончания хранится моментом (UTC), поэтому переживает перезапуск оболочки и сон:
/// CatchUp досчитывает фазы, закончившиеся без нас.
/// </summary>
public sealed class Pomodoro
{
    public PomoPhase Phase { get; set; } = PomoPhase.Focus;
    /// <summary>Номер фокуса в наборе, 1…Cycles.</summary>
    public int Cycle { get; set; } = 1;
    public bool Running { get; set; }
    /// <summary>Когда кончится текущая фаза (если идёт).</summary>
    public DateTimeOffset? EndsAt { get; set; }
    /// <summary>Остаток на паузе или до старта, секунды.</summary>
    public double Remaining { get; set; } = -1;

    public TimeSpan Length(PomoPhase p, PomodoroConfig c) => TimeSpan.FromMinutes(p switch
    {
        PomoPhase.Focus => c.Focus, PomoPhase.Short => c.Short, _ => c.Long,
    });

    public TimeSpan Left(DateTimeOffset now, PomodoroConfig c)
    {
        if (Running && EndsAt is { } end) return end > now ? end - now : TimeSpan.Zero;
        return Remaining >= 0 ? TimeSpan.FromSeconds(Remaining) : Length(Phase, c);
    }

    /// <summary>Доля прошедшего в текущей фазе, 0…1.</summary>
    public double Progress(DateTimeOffset now, PomodoroConfig c)
    {
        var len = Length(Phase, c).TotalSeconds;
        return len <= 0 ? 0 : Math.Clamp(1 - Left(now, c).TotalSeconds / len, 0, 1);
    }

    public void Start(DateTimeOffset now, PomodoroConfig c)
    {
        if (Running) return;
        EndsAt = now + Left(now, c);
        Remaining = -1;
        Running = true;
    }

    public void Pause(DateTimeOffset now, PomodoroConfig c)
    {
        if (!Running) return;
        Remaining = Left(now, c).TotalSeconds;
        EndsAt = null;
        Running = false;
    }

    public void Reset()
    {
        Phase = PomoPhase.Focus;
        Cycle = 1;
        Running = false;
        EndsAt = null;
        Remaining = -1;
    }

    /// <summary>Пропустить фазу: следующая начинается сейчас (если таймер шёл) или ждёт старта.</summary>
    public void Skip(DateTimeOffset now, PomodoroConfig c)
    {
        Next(c);
        if (Running) EndsAt = now + Length(Phase, c);
        else Remaining = -1;
    }

    /// <summary>
    /// Досчитать фазы, которые кончились к моменту now. Следующая фаза отсчитывается от конца предыдущей, а не от now:
    /// цикл не «уплывает», если оболочка проснулась позже. Возвращает законченные фазы по порядку.
    /// </summary>
    public List<PomoPhase> CatchUp(DateTimeOffset now, PomodoroConfig c)
    {
        var done = new List<PomoPhase>();
        while (Running && EndsAt is { } end && end <= now && done.Count < 1000)
        {
            done.Add(Phase);
            Next(c);
            EndsAt = end + Length(Phase, c);
        }
        return done;
    }

    void Next(PomodoroConfig c)
    {
        switch (Phase)
        {
            case PomoPhase.Focus: Phase = Cycle >= c.Cycles ? PomoPhase.Long : PomoPhase.Short; break;
            case PomoPhase.Short: Phase = PomoPhase.Focus; Cycle = Math.Min(Cycle + 1, c.Cycles); break;
            default: Phase = PomoPhase.Focus; Cycle = 1; break;
        }
    }

    public static Pomodoro Parse(string json) => JsonSerializer.Deserialize(json, DataJson.Default.Pomodoro) ?? new Pomodoro();
    public string Serialize() => JsonSerializer.Serialize(this, DataJson.Default.Pomodoro);
}

/// <summary>Последняя погода (кэш для старта и работы без сети).</summary>
public sealed class WeatherData
{
    public string City { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double Temp { get; set; }
    public double Feels { get; set; }
    public int Humidity { get; set; }
    public int Code { get; set; }
    public bool IsDay { get; set; } = true;
    public DateTimeOffset Updated { get; set; }
}

/// <summary>Последние события календаря (без адресов календарей) и метки ответа для условных запросов.</summary>
public sealed class CalendarData
{
    public List<CalEventData> Events { get; set; } = [];
    public DateTimeOffset Updated { get; set; }
    public int Calendars { get; set; }
}

public sealed class CalEventData
{
    public string Title { get; set; } = "";
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public bool AllDay { get; set; }
}

/// <summary>VPN: когда оболочка увидела включение прокси Happ (переживает перезапуск оболочки).</summary>
public sealed class VpnData
{
    public bool On { get; set; }
    public string? Connection { get; set; }
    public DateTimeOffset Since { get; set; }
    public string Country { get; set; } = "";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(Pomodoro))]
[JsonSerializable(typeof(WeatherData))]
[JsonSerializable(typeof(CalendarData))]
[JsonSerializable(typeof(VpnData))]
internal partial class DataJson : JsonSerializerContext;
