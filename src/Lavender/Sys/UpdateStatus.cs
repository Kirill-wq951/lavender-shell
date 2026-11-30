namespace Lavender;

/// <summary>
/// «Нужна перезагрузка, чтобы завершить обновление» — значок системного трея (стрелки с точкой), который на скрытой
/// панели не виден. Признаки Windows: ключи HKLM …\WindowsUpdate\Auto Update\RebootRequired и
/// …\Component Based Servicing\RebootPending. Изменения — RegNotifyChangeKeyValue (без опроса), чтение HKLM без админа.
/// </summary>
public sealed class UpdateStatus
{
    static readonly IntPtr HKLM = unchecked((IntPtr)(int)0x80000002);
    const string AutoUpdate = @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update";
    const string Cbs = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing";
    const int REG_NOTIFY_CHANGE_NAME = 1;

    readonly Action<Action> _dispatch;
    readonly List<(IntPtr Key, AutoResetEvent Event)> _watches = [];

    public bool RebootNeeded { get; private set; }
    public Action? Changed;

    public UpdateStatus(Action<Action> dispatch)
    {
        _dispatch = dispatch;
        foreach (var path in new[] { AutoUpdate, Cbs })
            if (Native.RegOpenKeyEx(HKLM, path, 0, Native.KEY_NOTIFY | 0x1 /* QUERY_VALUE */, out var key) == 0)
            {
                var ev = new AutoResetEvent(false);
                _watches.Add((key, ev));
                Arm(key, ev);
            }
        RebootNeeded = Read();
    }

    void Arm(IntPtr key, AutoResetEvent ev)
    {
        // Появление или исчезновение подключа RebootRequired/RebootPending — изменение имён у родительского ключа.
        Native.RegNotifyChangeKeyValue(key, false, REG_NOTIFY_CHANGE_NAME | Native.REG_NOTIFY_THREAD_AGNOSTIC, ev.SafeWaitHandle.DangerousGetHandle(), true);
        ThreadPool.RegisterWaitForSingleObject(ev, (_, _) => _dispatch(() =>
        {
            Arm(key, ev);
            bool now = Read();
            if (now == RebootNeeded) return;
            RebootNeeded = now;
            Log.Info("обновление", now ? "Windows ждёт перезагрузки для обновления" : "перезагрузка для обновления больше не нужна");
            Changed?.Invoke();
        }), null, -1, true);
    }

    static bool Read() =>
        Exists(AutoUpdate + @"\RebootRequired") || Exists(Cbs + @"\RebootPending");

    static bool Exists(string path)
    {
        if (Native.RegOpenKeyEx(HKLM, path, 0, 0x1, out var k) != 0) return false;
        Native.RegCloseKey(k);
        return true;
    }
}
