using System.Runtime.InteropServices;

namespace Lavender;

/// <summary>
/// Системная панель задач: скрытие только в памяти Explorer (ShowWindow), настройки не пишутся.
/// Общий код ядра и помощника-сторожа.
/// </summary>
public static partial class SystemTaskbar
{
    const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(IntPtr h, int cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(IntPtr h);
    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);

    public static IntPtr Main => FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);

    /// <summary>Основная панель и панели на дополнительных дисплеях.</summary>
    public static List<IntPtr> Windows()
    {
        var list = new List<IntPtr>();
        var main = Main;
        if (main != IntPtr.Zero) list.Add(main);
        for (var h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_SecondaryTrayWnd", null); h != IntPtr.Zero;
             h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null))
            list.Add(h);
        return list;
    }

    public static bool IsTaskbar(IntPtr h) => Windows().Contains(h);
    public static bool IsVisible(IntPtr h) => IsWindowVisible(h);

    public static void Hide() { foreach (var h in Windows()) if (IsWindowVisible(h)) ShowWindow(h, SW_HIDE); }

    /// <summary>Вернуть панель: сначала непрозрачность (на случай падения во время сеанса с прозрачной панелью), потом показ.</summary>
    public static void Show() { foreach (var h in Windows()) { ClearTransparent(h); ShowWindow(h, SW_SHOWNOACTIVATE); } }
    public static void Show(IntPtr h) => ShowWindow(h, SW_SHOWNOACTIVATE);

    // Прозрачность панели на время сеанса TaskbarSession: окно «видимо» для Windows и UI Automation (список значков,
    // список переходов работают), но на экране его нет — мелькания нет (проверено 2026-10-30: альфа 0 — только обои).
    // Исходный стиль панели — без WS_EX_LAYERED (0x88), поэтому возврат — снять флаг.
    const int GWL_EXSTYLE = -20;
    const long WS_EX_LAYERED = 0x80000;
    const uint LWA_ALPHA = 2;
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial long GetWindowLongPtr(IntPtr h, int i);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial long SetWindowLongPtr(IntPtr h, int i, long v);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

    public static bool MakeTransparent(IntPtr h)
    {
        SetWindowLongPtr(h, GWL_EXSTYLE, GetWindowLongPtr(h, GWL_EXSTYLE) | WS_EX_LAYERED);
        return SetLayeredWindowAttributes(h, 0, 0, LWA_ALPHA);
    }

    public static void ClearTransparent(IntPtr h)
    {
        var ex = GetWindowLongPtr(h, GWL_EXSTYLE);
        if ((ex & WS_EX_LAYERED) == 0) return;
        SetLayeredWindowAttributes(h, 0, 255, LWA_ALPHA);
        SetWindowLongPtr(h, GWL_EXSTYLE, ex & ~WS_EX_LAYERED);
    }
}

/// <summary>Папки данных оболочки.</summary>
public static class Paths
{
    public static readonly string Local = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "lavender-shell");
    public static readonly string Roaming = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "lavender-shell");
    public static readonly string Logs = Path.Combine(Local, "logs");
    public static readonly string Config = Path.Combine(Roaming, "config.json");
}
