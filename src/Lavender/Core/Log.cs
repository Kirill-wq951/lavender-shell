using System.Text;

namespace Lavender;

/// <summary>
/// Лог ядра: %LOCALAPPDATA%\lavender-shell\logs\lavender.log, ротация 1 МБ × 3 (RotatingLog).
/// Строки копятся в памяти и пишутся разовым таймером через 5 с после первой записи — в простое процесс не просыпается.
/// Ошибки пишутся сразу. Секреты, адреса и содержимое окон в лог не пишутся.
/// </summary>
public static class Log
{
    static readonly RotatingLog File = new(Paths.Logs);
    static readonly object Gate = new();
    static readonly StringBuilder Buffer = new();
    static Timer? _timer;

    public static void Info(string module, string message) => Write("INF", module, message, false);
    public static void Warn(string module, string message) => Write("WRN", module, message, false);
    public static void Error(string module, string message) => Write("ERR", module, message, true);

    static void Write(string level, string module, string message, bool now)
    {
        lock (Gate)
        {
            Buffer.Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {module}: {message}\r\n");
            if (now) FlushLocked();
            else _timer ??= new Timer(_ => Flush(), null, 5000, Timeout.Infinite);
        }
    }

    public static void Flush() { lock (Gate) FlushLocked(); }

    static void FlushLocked()
    {
        _timer?.Dispose();
        _timer = null;
        if (Buffer.Length == 0) return;
        try { File.Append(Buffer.ToString()); }
        catch { /* лог не должен ронять оболочку */ }
        Buffer.Clear();
    }
}
