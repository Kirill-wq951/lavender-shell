namespace Lavender;

/// <summary>Системная команда лаунчера. Confirm — выполнить только после подтверждения в панели.</summary>
public sealed record LauncherCommand(string Id, string Title, string Hint, string Icon, bool Confirm, string[] Aliases);

/// <summary>Сон, блокировка, перезагрузка, выключение: поиск по названию и синонимам. Чистая логика (тесты).</summary>
public static class Commands
{
    public static readonly LauncherCommand[] All =
    [
        new("sleep", "Сон", "Перевести компьютер в спящий режим", "moon", false, ["сон", "спящий режим", "sleep", "suspend"]),
        new("lock", "Блокировка", "Заблокировать компьютер", "lock", false, ["блокировка", "заблокировать", "lock"]),
        new("restart", "Перезагрузка", "Перезагрузить компьютер — с подтверждением", "refresh", true,
            ["перезагрузка", "перезагрузить", "restart", "reboot"]),
        new("shutdown", "Выключение", "Выключить компьютер — с подтверждением", "power", true,
            ["выключение", "выключить", "завершение работы", "shutdown", "power off"]),
    ];

    /// <summary>Подходящие команды с оценкой (лучший синоним), по убыванию.</summary>
    public static List<(LauncherCommand Cmd, int Score)> Match(string query) =>
        All.Select(c => (c, c.Aliases.Prepend(c.Title).Max(a => Ranking.Score(query, a))))
            .Where(x => x.Item2 > 0).OrderByDescending(x => x.Item2).ToList();

    /// <summary>Текст подтверждения: только для команд с Confirm.</summary>
    public static string ConfirmText(LauncherCommand c) => c.Id switch
    {
        "restart" => "Перезагрузить компьютер?",
        "shutdown" => "Выключить компьютер?",
        _ => c.Title + "?",
    };
}

/// <summary>Веб-поиск: шаблон адреса из конфига, {q} — запрос. Только http(s): ShellExecute с другой строкой запустил бы что угодно.</summary>
public static class WebSearch
{
    public const string Default = "https://www.google.com/search?q={q}";

    public static string Url(string? template, string query)
    {
        var t = Valid(template) ? template! : Default;
        return t.Replace("{q}", Uri.EscapeDataString(query.Trim()));
    }

    public static bool Valid(string? template) =>
        template != null && template.Contains("{q}") &&
        Uri.TryCreate(template.Replace("{q}", "x"), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);
}
