using System.Runtime.InteropServices;

namespace Lavender;

/// <summary>
/// Выполнение системных команд лаунчера. Админ не нужен: сон и блокировка — обычные вызовы, перезагрузка и выключение —
/// ExitWindowsEx с привилегией SeShutdownPrivilege, которая есть у обычного пользователя (включается в токене процесса).
/// Без EWX_FORCE: программы с несохранёнными данными (Word) спросят сами и могут отменить.
/// Подтверждение перезагрузки и выключения — в лаунчере (Commands.Confirm), здесь не повторяется.
/// </summary>
public static unsafe partial class SystemCommands
{
    [LibraryImport("powrprof.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force,
        [MarshalAs(UnmanagedType.U1)] bool disableWake);
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool LockWorkStation();
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ExitWindowsEx(uint flags, uint reason);
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool LookupPrivilegeValue(string? system, string name, out long luid);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustTokenPrivileges(IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool disableAll, TOKEN_PRIVILEGES* state, int len, IntPtr prev, IntPtr retLen);
    [LibraryImport("kernel32.dll")] private static partial IntPtr GetCurrentProcess();
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(IntPtr h);

    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct TOKEN_PRIVILEGES { public int Count; public long Luid; public uint Attributes; }

    const uint EWX_SHUTDOWN = 0x1, EWX_REBOOT = 0x2, EWX_POWEROFF = 0x8, EWX_HYBRID_SHUTDOWN = 0x400000;
    const uint SHTDN_REASON_FLAG_PLANNED = 0x80000000; // «плановое», без раздела причины — как из «Пуска»

    /// <summary>Выполнить команду; false — система отказала (в лог с кодом ошибки).</summary>
    public static bool Run(string id)
    {
        bool ok = id switch
        {
            "sleep" => SetSuspendState(false, false, false),
            "lock" => LockWorkStation(),
            // Как «Завершение работы» в «Пуске»: гибридное выключение, если включён быстрый запуск.
            "shutdown" => EnableShutdown() && ExitWindowsEx(EWX_SHUTDOWN | EWX_POWEROFF | EWX_HYBRID_SHUTDOWN, SHTDN_REASON_FLAG_PLANNED),
            "restart" => EnableShutdown() && ExitWindowsEx(EWX_REBOOT, SHTDN_REASON_FLAG_PLANNED),
            _ => false,
        };
        if (ok) Log.Info("лаунчер", "команда " + id);
        else Log.Error("лаунчер", $"команда {id} не выполнена: ошибка {Marshal.GetLastPInvokeError()}");
        return ok;
    }

    static bool EnableShutdown()
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x20 | 0x8 /* TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY */, out var token)) return false;
        try
        {
            if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out long luid)) return false;
            var tp = new TOKEN_PRIVILEGES { Count = 1, Luid = luid, Attributes = 2 /* SE_PRIVILEGE_ENABLED */ };
            return AdjustTokenPrivileges(token, false, &tp, 0, IntPtr.Zero, IntPtr.Zero) && Marshal.GetLastPInvokeError() == 0;
        }
        finally { CloseHandle(token); }
    }
}
