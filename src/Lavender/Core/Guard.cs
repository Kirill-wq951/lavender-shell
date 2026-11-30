namespace Lavender;

/// <summary>
/// Обёртка всех колбэков: таймеров, событий XAML, оконных процедур, системных уведомлений.
/// В WinUI 3 исключение в колбэке DispatcherQueue завершает процесс аварийно мимо UnhandledException,
/// и до смерти процесса проходит ≈ 2,2 с (Windows Error Reporting) — панель задач вернулась бы поздно.
/// Здесь исключение пишется в лог, действие пропускается, оболочка живёт.
/// Больше 5 исключений за минуту — оболочка сломана: выход с возвратом панели (Fatal).
/// Тест GuardCoverageTests проверяет, что подписки в исходниках идут через Guard.
/// </summary>
public static class Guard
{
    const int Limit = 5;
    static readonly Queue<long> Faults = new();

    /// <summary>Что делать при превышении лимита; ставит ядро (выход с возвратом панели).</summary>
    public static Action<string>? Fatal;

    public static void Run(string where, Action action)
    {
        try { action(); }
        catch (Exception e) { Report(where, e); }
    }

    public static T Run<T>(string where, Func<T> func, T fallback)
    {
        try { return func(); }
        catch (Exception e) { Report(where, e); return fallback; }
    }

    /// <summary>Для мест со своим try/catch (горячие пути без замыканий).</summary>
    public static void Report(string where, Exception e)
    {
        Log.Error("guard", $"{where}: {e}");
        bool fatal;
        lock (Faults)
        {
            var now = Environment.TickCount64;
            Faults.Enqueue(now);
            while (Faults.Peek() < now - 60_000) Faults.Dequeue();
            fatal = Faults.Count > Limit;
        }
        if (fatal) Fatal?.Invoke($"больше {Limit} исключений за минуту");
    }
}
