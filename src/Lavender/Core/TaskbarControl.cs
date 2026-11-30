using System.Diagnostics;

namespace Lavender;

/// <summary>
/// Скрытая системная панель задач: сторож, скрытие, повторное скрытие, если Explorer снова её показал.
/// Слежение — WinEvent EVENT_OBJECT_SHOW только по процессу Explorer (без опроса). Пока открывается
/// список скрытых значков трея (TrayFlyout), панель показывается намеренно — AllowShown.
/// </summary>
public static unsafe class TaskbarControl
{
    static IntPtr _hook;
    static uint _hookedPid;

    /// <summary>Панель показана намеренно — не прятать.</summary>
    public static bool AllowShown { get; set; }

    /// <summary>Сторож ждёт завершения ядра и возвращает панель при любом выходе, включая taskkill /F.</summary>
    public static Process? StartWatchdog()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "lavender-helper.exe");
        if (!File.Exists(exe)) { Log.Error("панель", "сторож не найден: " + exe); return null; }
        var p = Process.Start(new ProcessStartInfo(exe, Environment.ProcessId.ToString()) { UseShellExecute = false, CreateNoWindow = true });
        Log.Info("панель", $"сторож запущен, PID {p?.Id}");
        return p;
    }

    public static void Hide()
    {
        if (AllowShown) return;
        SystemTaskbar.Hide();
        HookExplorer();
    }

    public static void Restore()
    {
        if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        _hookedPid = 0;
        SystemTaskbar.Show();
    }

    static void HookExplorer()
    {
        var tray = SystemTaskbar.Main;
        if (tray == IntPtr.Zero) return;
        Native.GetWindowThreadProcessId(tray, out var pid);
        if (pid == _hookedPid && _hook != IntPtr.Zero) return;
        if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook);
        _hook = Native.SetWinEventHook(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW, IntPtr.Zero, &OnShow, pid, 0, 0 /* OUTOFCONTEXT */);
        _hookedPid = pid;
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static void OnShow(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 /* OBJID_WINDOW */ || AllowShown) return;
        try
        {
            var cls = Native.ClassName(hwnd);
            if (cls is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) return;
            Native.ShowWindow(hwnd, Native.SW_HIDE);
            Log.Info("панель", $"Explorer снова показал {cls} — спрятана");
        }
        catch (Exception e) { Guard.Report("слежение за панелью", e); }
    }
}

/// <summary>
/// Резерв рабочей области под док. Explorer держит резерв скрытой панели задач (48 px), обычный appbar встаёт над ним.
/// Поэтому appbar занимает только недостающее: от верха дока до верха чужого резерва (проверено в фазе 4: 1018 из 1080).
/// Если ядро убито, Explorer снимает резерв сам. Даёт ABN_FULLSCREENAPP — сигнал прятать док.
/// </summary>
public sealed class AppBar(IntPtr hwnd)
{
    public const int CallbackMessage = Native.WM_APP + 1;
    bool _registered;
    Native.RECT _monitor, _last;
    int _dockTop;

    public Action<bool>? FullScreenChanged;

    Native.APPBARDATA Data() => new() { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.APPBARDATA>(), Hwnd = hwnd, CallbackMessage = CallbackMessage, Edge = Native.ABE_BOTTOM };

    public void Set(Native.RECT monitor, int dockTop)
    {
        _monitor = monitor; _dockTop = dockTop;
        var d = Data();
        if (!_registered)
        {
            _registered = Native.SHAppBarMessage(Native.ABM_NEW, ref d) != UIntPtr.Zero;
            if (!_registered) { Log.Error("appbar", "ABM_NEW не удался"); return; }
        }
        d.Rc = new Native.RECT { Left = monitor.Left, Top = dockTop, Right = monitor.Right, Bottom = monitor.Bottom };
        Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref d); // Explorer опускает Bottom до верха чужих резервов
        d.Rc.Top = Math.Min(dockTop, d.Rc.Bottom);
        if (d.Rc.Equals(_last)) return;
        Native.SHAppBarMessage(Native.ABM_SETPOS, ref d);
        _last = d.Rc;
        Log.Info("appbar", $"резерв {d.Rc.Bottom - d.Rc.Top} px: {d.Rc.Top}…{d.Rc.Bottom}");
    }

    /// <summary>После перезапуска Explorer регистрация потеряна.</summary>
    public void Reset() { _registered = false; _last = default; }

    public void Remove()
    {
        if (!_registered) return;
        var d = Data();
        Native.SHAppBarMessage(Native.ABM_REMOVE, ref d);
        _registered = false;
        _last = default;
    }

    public bool OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != CallbackMessage) return false;
        switch ((int)wParam)
        {
            case Native.ABN_POSCHANGED: if (_registered) Set(_monitor, _dockTop); break;
            case Native.ABN_FULLSCREENAPP: FullScreenChanged?.Invoke(lParam != IntPtr.Zero); break;
        }
        return true;
    }
}
