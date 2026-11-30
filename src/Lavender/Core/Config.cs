using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lavender;

/// <summary>
/// Конфиг пользователя, %APPDATA%\lavender-shell\config.json. Комментарии разрешены.
/// Закреплённые приложения дока — это закреплённые на системной панели задач (решение владельца 2026-10-29),
/// в конфиге их нет; прежнее поле "pins" игнорируется.
/// </summary>
public sealed class ShellConfig
{
    /// <summary>Режим при старте: auto — по источнику питания, full, eco.</summary>
    public string Mode { get; set; } = "auto";
    /// <summary>Свои иконки Tabler: часть AppUserModelID или пути → имя иконки. Без совпадения — умолчания, потом родная иконка.</summary>
    public Dictionary<string, string> Icons { get; set; } = [];
    public WidgetsConfig Widgets { get; set; } = new();
    public WeatherConfig Weather { get; set; } = new();
    public CalendarConfig Calendar { get; set; } = new();
    public PomodoroConfig Pomodoro { get; set; } = new();
    public LauncherConfig Launcher { get; set; } = new();

    public static ShellConfig Parse(string json)
    {
        var c = JsonSerializer.Deserialize(json, ConfigJson.Default.ShellConfig) ?? new ShellConfig();
        if (c.Mode is not ("auto" or "full" or "eco")) c.Mode = "auto";
        c.Icons ??= [];
        c.Widgets ??= new();
        c.Widgets.Enabled ??= WidgetsConfig.All.ToList();
        c.Weather ??= new();
        if (string.IsNullOrWhiteSpace(c.Weather.City)) c.Weather.City = "Москва";
        c.Calendar ??= new();
        if (string.IsNullOrWhiteSpace(c.Calendar.CredentialPrefix)) c.Calendar.CredentialPrefix = CalendarConfig.DefaultPrefix;
        c.Calendar.Days = Math.Clamp(c.Calendar.Days, 1, 31);
        c.Pomodoro ??= new();
        c.Pomodoro.Focus = Math.Clamp(c.Pomodoro.Focus, 1, 180);
        c.Pomodoro.Short = Math.Clamp(c.Pomodoro.Short, 1, 60);
        c.Pomodoro.Long = Math.Clamp(c.Pomodoro.Long, 1, 120);
        c.Pomodoro.Cycles = Math.Clamp(c.Pomodoro.Cycles, 1, 12);
        c.Launcher ??= new();
        if (string.IsNullOrWhiteSpace(c.Launcher.Hotkey)) c.Launcher.Hotkey = Hotkey.Default;
        if (!WebSearch.Valid(c.Launcher.WebSearch)) c.Launcher.WebSearch = WebSearch.Default;
        return c;
    }

    /// <summary>Конфиг правится руками: кириллица пишется как есть, а не П….</summary>
    static readonly ConfigJson Writer = new(new JsonSerializerOptions(ConfigJson.Default.Options)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    public string Serialize() => JsonSerializer.Serialize(this, Writer.ShellConfig);
}

/// <summary>Островок виджетов: какие карточки показывать.</summary>
public sealed class WidgetsConfig
{
    public static readonly string[] All = ["clock", "weather", "sysmon", "calendar", "pomodoro"];
    public List<string> Enabled { get; set; } = All.ToList();
    public bool Has(string name) => Enabled.Contains(name, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Погода Open-Meteo: город (координаты — геокодером, кэш до смены города).</summary>
public sealed class WeatherConfig
{
    public string City { get; set; } = "Москва";
}

/// <summary>
/// Календарь: секретные адреса iCal — только в диспетчере учётных данных Windows (цели «префикс + номер»),
/// здесь — только префикс цели. Адресов в конфиге быть не должно.
/// </summary>
public sealed class CalendarConfig
{
    public const string DefaultPrefix = "lavender-shell/calendar/";
    public string CredentialPrefix { get; set; } = DefaultPrefix;
    public int Days { get; set; } = 7;
}

/// <summary>Помодоро, минуты: фокус, короткий и длинный перерыв; длинный — после Cycles фокусов.</summary>
public sealed class PomodoroConfig
{
    public int Focus { get; set; } = 25;
    public int Short { get; set; } = 5;
    public int Long { get; set; } = 15;
    public int Cycles { get; set; } = 4;
}

/// <summary>
/// Лаунчер: горячая клавиша («Alt+Space», «Win+Alt+Space»; неразобранная — лог и только кнопка «Поиск» в доке)
/// и адрес веб-поиска с {q} на месте запроса (только http/https).
/// </summary>
public sealed class LauncherConfig
{
    public string Hotkey { get; set; } = Lavender.Hotkey.Default;
    public string WebSearch { get; set; } = Lavender.WebSearch.Default;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ShellConfig))]
internal partial class ConfigJson : JsonSerializerContext;
