using System.Runtime.InteropServices;

namespace Lavender;

/// <summary>
/// Скрытое окно верхнего уровня для системных сообщений: питание, дисплеи, настройки, TaskbarCreated
/// (рассылается окнам верхнего уровня, окну HWND_MESSAGE не приходит), shell hook (окна приложений), WM_CLOSE.
/// Сообщения приходят через цикл сообщений UI-потока. Каждый вызов обработчика — через Guard.
/// </summary>
public sealed unsafe partial class MsgWindow
{
    public delegate void Handler(int msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct WNDCLASSEXW
    {
        public int Size; public uint Style; public IntPtr WndProc; public int ClsExtra, WndExtra;
        public IntPtr Instance, Icon, Cursor, Background, MenuName, ClassName, IconSm;
    }

    [LibraryImport("user32.dll")] private static partial ushort RegisterClassExW(WNDCLASSEXW* wc);
    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")] private static partial IntPtr DefWindowProc(IntPtr h, int m, IntPtr w, IntPtr l);
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")] private static partial IntPtr GetModuleHandle(IntPtr name);

    public static readonly int TaskbarCreated = (int)Native.RegisterWindowMessage("TaskbarCreated");
    public static readonly int ShellHook = (int)Native.RegisterWindowMessage("SHELLHOOK");

    static MsgWindow? _instance;
    readonly Handler _handler;
    public IntPtr Handle { get; }

    public MsgWindow(Handler handler)
    {
        _handler = handler;
        _instance = this;
        const string cls = "lavender-shell-msg";
        var wc = new WNDCLASSEXW
        {
            Size = sizeof(WNDCLASSEXW),
            WndProc = (IntPtr)(delegate* unmanaged<IntPtr, int, IntPtr, IntPtr, IntPtr>)&Proc,
            Instance = GetModuleHandle(IntPtr.Zero),
            ClassName = Marshal.StringToHGlobalUni(cls), // живёт до конца процесса
        };
        RegisterClassExW(&wc);
        Handle = CreateWindowEx((int)Native.WS_EX_TOOLWINDOW, cls, cls, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.Instance, IntPtr.Zero);
        var acdc = Native.GUID_ACDC_POWER_SOURCE;
        Native.RegisterPowerSettingNotification(Handle, ref acdc, 0);
        var battery = Native.GUID_BATTERY_PERCENTAGE_REMAINING;
        Native.RegisterPowerSettingNotification(Handle, ref battery, 0);
        var display = Native.GUID_CONSOLE_DISPLAY_STATE;
        Native.RegisterPowerSettingNotification(Handle, ref display, 0);
        Native.WTSRegisterSessionNotification(Handle, 0 /* NOTIFY_FOR_THIS_SESSION */);
        Native.RegisterShellHookWindow(Handle);
    }

    static bool Wants(int msg) =>
        msg is Native.WM_POWERBROADCAST or Native.WM_DISPLAYCHANGE or Native.WM_SETTINGCHANGE or Native.WM_CLOSE or Native.WM_ENDSESSION
            or Native.WM_WTSSESSION_CHANGE or Native.WM_HOTKEY
        || msg == TaskbarCreated || msg == ShellHook;

    [UnmanagedCallersOnly]
    static IntPtr Proc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        var me = _instance;
        if (me != null && Wants(msg))
        {
            Guard.Run("сообщение " + msg, () => me._handler(msg, wParam, lParam));
            // WM_CLOSE не передаётся DefWindowProc: окно не должно разрушиться молча — ядро выходит само.
            if (msg == Native.WM_CLOSE) return IntPtr.Zero;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }
}

/// <summary>
/// Подкласс окна WinUI: свои сообщения до WinUI. Обработчик вернул true — сообщение съедено.
/// Окна с подклассом (док, островок) не сворачиваются — NoMinimize.
/// </summary>
public static unsafe class WindowHook
{
    public delegate bool Handler(int msg, IntPtr wParam, IntPtr lParam);
    static readonly Dictionary<IntPtr, Handler> Handlers = [];

    public static void Attach(IntPtr hwnd, Handler handler)
    {
        Handlers[hwnd] = handler;
        Native.SetWindowSubclass(hwnd, &Proc, 1, 0);
    }

    [UnmanagedCallersOnly]
    static IntPtr Proc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
    {
        // Сюда идут все сообщения окна, включая движение мыши: без замыкания на каждое сообщение.
        try
        {
            switch (NoMinimize.For(msg, wParam))
            {
                case NoMinimize.Action.Eat: return IntPtr.Zero;
                case NoMinimize.Action.Restore:
                    // Асинхронно: разворот уйдёт в очередь окна после этого WM_SIZE, без вложенного SetWindowPos
                    Log.Warn("окно", "свёрнуто извне — разворачиваю");
                    Native.ShowWindowAsync(hwnd, Native.SW_SHOWNOACTIVATE);
                    break;
            }
            if (Handlers.TryGetValue(hwnd, out var h) && h(msg, wParam, lParam)) return IntPtr.Zero;
        }
        catch (Exception e) { Guard.Report("окно, сообщение " + msg, e); }
        return Native.DefSubclassProc(hwnd, msg, wParam, lParam);
    }
}
