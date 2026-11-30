using System.Diagnostics;
using Lavender;

// Сторож. Аргумент — PID ядра. Ожидание завершения процесса — WaitForSingleObject, CPU не тратится.
// Панель возвращается в finally: сторож не должен падать мимо SystemTaskbar.Show() ни при каком исключении.
// Код выхода ядра не читается: у процесса из GetProcessById ExitCode бросает исключение (найдено в фазе 3).
// Резерв рабочей области под док (appbar) Explorer снимает сам, когда окно ядра исчезло (проверено в фазе 4).
if (args.Length < 1 || !int.TryParse(args[0], out var pid)) return 2;
var sw = new Stopwatch();
try
{
    using var core = Process.GetProcessById(pid);
    core.WaitForExit();
    sw.Start();
    Write($"ядро {pid} завершилось, возвращаю панель задач");
}
catch (Exception e)
{
    Write($"{e.GetType().Name} при ожидании ядра {pid}, возвращаю панель задач");
}
finally
{
    SystemTaskbar.Show();
}
Write($"панель задач показана через {sw.ElapsedMilliseconds} мс");
return 0;

static void Write(string line)
{
    try
    {
        Directory.CreateDirectory(Paths.Logs);
        var path = Path.Combine(Paths.Logs, "helper.log");
        // Две строки на каждый выход ядра; файл не растёт больше 256 КБ.
        if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path);
        File.AppendAllText(path,
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.ProcessId}] {line}{Environment.NewLine}");
    }
    catch { /* лог не должен ронять сторожа */ }
}
