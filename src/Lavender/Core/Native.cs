using System.Runtime.InteropServices;

namespace Lavender;

/// <summary>Вызовы Win32. Только LibraryImport и указатели на функции — совместимо с NativeAOT.</summary>
public static unsafe partial class Native
{
    // Сообщения
    public const int WM_CLOSE = 0x0010, WM_SETTINGCHANGE = 0x001A, WM_DISPLAYCHANGE = 0x007E, WM_DPICHANGED = 0x02E0,
        WM_POWERBROADCAST = 0x0218, WM_ENDSESSION = 0x0016, WM_WINDOWPOSCHANGING = 0x0046, WM_APP = 0x8000;
    public const int PBT_APMSUSPEND = 0x4, PBT_APMRESUMEAUTOMATIC = 0x12, PBT_POWERSETTINGCHANGE = 0x8013;
    public const int SPI_SETWORKAREA = 0x2F, SPI_SETDESKWALLPAPER = 0x14;

    // Стили и показ окон
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20, GW_OWNER = 4;
    public const long WS_POPUP = 0x80000000, WS_CAPTION = 0xC00000, WS_THICKFRAME = 0x40000, WS_SYSMENU = 0x80000, WS_MINMAX = 0x30000;
    public const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    public const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4, SW_MINIMIZE = 6, SW_SHOWNA = 8, SW_RESTORE = 9;
    public static readonly IntPtr HWND_TOPMOST = new(-1), HWND_BOTTOM = new(1);
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;
    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPOS { public IntPtr Hwnd, InsertAfter; public int X, Y, Cx, Cy; public uint Flags; }

    // Сеанс (блокировка) и экран (погас/включился) — островок перестаёт рисовать.
    public const int WM_WTSSESSION_CHANGE = 0x02B1, WTS_SESSION_LOCK = 7, WTS_SESSION_UNLOCK = 8;
    [LibraryImport("wtsapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool WTSRegisterSessionNotification(IntPtr h, int flags);
    public static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new("6fe69556-704a-47a0-8f24-c28d936fda47");

    /// <summary>Данные PBT_POWERSETTINGCHANGE: первый DWORD после Guid (16) и DataLength (4).</summary>
    public static int PowerSettingValue(IntPtr lParam) => Marshal.ReadInt32(lParam, 20);

    // DWM
    public const int DWMWA_CLOAKED = 14, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWCP_DONOTROUND = 1;

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int L, R, T, B; }

    [LibraryImport("dwmapi.dll")] public static partial int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [LibraryImport("dwmapi.dll")] public static partial int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [LibraryImport("dwmapi.dll")] public static partial int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS m);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static partial long GetWindowLongPtr(IntPtr h, int i);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static partial long SetWindowLongPtr(IntPtr h, int i, long v);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ShowWindow(IntPtr h, int cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ShowWindowAsync(IntPtr h, int cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindowVisible(IntPtr h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindow(IntPtr h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsIconic(IntPtr h);
    [LibraryImport("user32.dll")] public static partial IntPtr GetWindow(IntPtr h, int cmd);
    [LibraryImport("user32.dll")] public static partial IntPtr GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetForegroundWindow(IntPtr h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetWindowRect(IntPtr h, out RECT r);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")] private static partial int GetWindowText(IntPtr h, char* buf, int n);
    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")] private static partial int GetClassName(IntPtr h, char* buf, int n);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterWindowMessage(string name);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool RegisterShellHookWindow(IntPtr h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool DeregisterShellHookWindow(IntPtr h);
    [LibraryImport("user32.dll")] public static partial IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid g, int flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumWindows(delegate* unmanaged<IntPtr, IntPtr, int> cb, IntPtr l);

    public static string WindowText(IntPtr h)
    {
        char* buf = stackalloc char[256];
        int n = GetWindowText(h, buf, 256);
        return new string(buf, 0, Math.Max(0, n));
    }

    public static string ClassName(IntPtr h)
    {
        char* buf = stackalloc char[256];
        int n = GetClassName(h, buf, 256);
        return new string(buf, 0, Math.Max(0, n));
    }

    /// <summary>Окно a выше окна b в порядке Z (идём от b вверх: GW_HWNDPREV).</summary>
    public static bool IsAbove(IntPtr a, IntPtr b)
    {
        for (var h = GetWindow(b, 3 /* GW_HWNDPREV */); h != IntPtr.Zero; h = GetWindow(h, 3))
            if (h == a) return true;
        return false;
    }

    public static bool IsCloaked(IntPtr h) => DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int c, 4) == 0 && c != 0;

    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);

    /// <summary>Видимые границы окна без невидимой рамки и тени (DWMWA_EXTENDED_FRAME_BOUNDS).</summary>
    public static RECT FrameBounds(IntPtr h)
    {
        if (DwmGetWindowAttribute(h, 9, out RECT r, sizeof(RECT)) == 0) return r;
        GetWindowRect(h, out r);
        return r;
    }

    /// <summary>Все окна верхнего уровня в порядке Z (сверху вниз).</summary>
    public static List<IntPtr> TopLevelWindows()
    {
        var list = new List<IntPtr>();
        var handle = GCHandle.Alloc(list);
        try { EnumWindows(&EnumCallback, GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); }
        return list;
    }

    [UnmanagedCallersOnly]
    static int EnumCallback(IntPtr hwnd, IntPtr state)
    {
        ((List<IntPtr>)GCHandle.FromIntPtr(state).Target!).Add(hwnd);
        return 1;
    }

    // Процессы
    [LibraryImport("kernel32.dll")] private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(IntPtr h);
    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(IntPtr h, int flags, char* buf, ref int size);
    [LibraryImport("kernel32.dll")] private static partial int GetApplicationUserModelId(IntPtr h, ref int length, char* buf);

    /// <summary>Путь к exe и AppUserModelID процесса (только у упакованных приложений).</summary>
    public static (string? Exe, string? Aumid) ProcessInfo(uint pid)
    {
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return (null, null);
        try
        {
            char* buf = stackalloc char[1024];
            int size = 1024;
            string? exe = QueryFullProcessImageName(h, 0, buf, ref size) ? new string(buf, 0, size) : null;
            int len = 1024;
            string? aumid = GetApplicationUserModelId(h, ref len, buf) == 0 ? new string(buf, 0, Math.Max(0, len - 1)) : null;
            return (exe, aumid);
        }
        finally { CloseHandle(h); }
    }

    // AppUserModelID окна: свойство окна, которое ставят Chrome, Telegram, Office, рамки приложений Store.
    [StructLayout(LayoutKind.Sequential)] public struct PROPERTYKEY { public Guid Fmtid; public uint Pid; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort Vt; ushort _1, _2, _3; public IntPtr P; IntPtr _4; }
    [LibraryImport("shell32.dll")] private static partial int SHGetPropertyStoreForWindow(IntPtr h, in Guid iid, out IntPtr store);
    [LibraryImport("ole32.dll")] private static partial int PropVariantClear(PROPVARIANT* pv);
    static readonly Guid IID_IPropertyStore = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    static readonly PROPERTYKEY PKEY_AppUserModel_ID = new() { Fmtid = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 5 };

    public static string? WindowAumid(IntPtr hwnd)
    {
        if (SHGetPropertyStoreForWindow(hwnd, IID_IPropertyStore, out var store) != 0 || store == IntPtr.Zero) return null;
        try
        {
            var key = PKEY_AppUserModel_ID;
            PROPVARIANT pv = default;
            var getValue = (delegate* unmanaged[Stdcall]<IntPtr, PROPERTYKEY*, PROPVARIANT*, int>)(*(*(void***)store + 5));
            if (getValue(store, &key, &pv) != 0) return null;
            string? s = pv.Vt == 31 /* VT_LPWSTR */ && pv.P != IntPtr.Zero ? Marshal.PtrToStringUni(pv.P) : null;
            PropVariantClear(&pv);
            return string.IsNullOrEmpty(s) ? null : s;
        }
        finally { Marshal.Release(store); }
    }

    // exe приложения из списка приложений Windows (shell:AppsFolder\AUMID → System.Link.TargetParsingPath):
    // окно Telegram не несёт своего AppUserModelID, а закреплено по нему — сопоставляем по exe, как панель задач.
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, IntPtr bc, in Guid iid, out IntPtr item);
    [LibraryImport("ole32.dll")] private static partial void CoTaskMemFree(IntPtr p);
    static readonly Guid IID_IShellItem2 = new("7E9FB0D3-919F-4307-AB2E-9B1860310C93");
    static readonly PROPERTYKEY PKEY_Link_TargetParsingPath = new() { Fmtid = new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Pid = 2 };
    static readonly Dictionary<string, string?> AppTargets = new(StringComparer.OrdinalIgnoreCase);

    public static string? AppTargetExe(string aumid)
    {
        if (AppTargets.TryGetValue(aumid, out var cached)) return cached;
        string? exe = null;
        if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + aumid, IntPtr.Zero, IID_IShellItem2, out var item) == 0)
        {
            try
            {
                var key = PKEY_Link_TargetParsingPath;
                IntPtr s = 0;
                var getString = (delegate* unmanaged[Stdcall]<IntPtr, PROPERTYKEY*, IntPtr*, int>)(*(*(void***)item + 17));
                if (getString(item, &key, &s) == 0 && s != 0) { exe = Marshal.PtrToStringUni(s); CoTaskMemFree(s); }
            }
            finally { Marshal.Release(item); }
        }
        // Только путь к exe: у Проводника, например, цель — shell-путь «::{…}», а не программа.
        AppTargets[aumid] = exe != null && exe.Length > 2 && exe[1] == ':' && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe : null;
        return AppTargets[aumid];
    }

    // Дисплеи
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
    [LibraryImport("user32.dll")] public static partial IntPtr MonitorFromPoint(POINT pt, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfo(IntPtr mon, ref MONITORINFO info);
    [LibraryImport("shcore.dll")] public static partial int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);

    /// <summary>Основной дисплей: прямоугольник в физических пикселях и масштаб (1,0 = 96 DPI).</summary>
    public static (RECT Bounds, double Scale) PrimaryMonitor()
    {
        var mon = MonitorFromPoint(default, 1 /* MONITOR_DEFAULTTOPRIMARY */);
        var info = new MONITORINFO { Size = sizeof(MONITORINFO) };
        GetMonitorInfo(mon, ref info);
        double scale = GetDpiForMonitor(mon, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1.0;
        return (info.Monitor, scale);
    }

    // Appbar
    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int Size; public IntPtr Hwnd; public uint CallbackMessage, Edge; public RECT Rc; public IntPtr LParam; }
    public const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABE_BOTTOM = 3;
    public const int ABN_POSCHANGED = 1, ABN_FULLSCREENAPP = 2;
    [LibraryImport("shell32.dll")] public static partial UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

    // Клавиатура: SendInput
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct INPUT
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(8)] public ushort Vk;
        [FieldOffset(12)] public uint Flags;
    }
    [LibraryImport("user32.dll")] private static partial uint SendInput(uint n, INPUT* inputs, int size);

    /// <summary>Нажать сочетание клавиш: все вниз по порядку, вверх в обратном порядке.</summary>
    public static void Keys(params ushort[] vks)
    {
        var inputs = stackalloc INPUT[vks.Length * 2];
        for (int i = 0; i < vks.Length; i++)
        {
            inputs[i] = new INPUT { Type = 1, Vk = vks[i] };
            inputs[vks.Length * 2 - 1 - i] = new INPUT { Type = 1, Vk = vks[i], Flags = 2 /* KEYEVENTF_KEYUP */ };
        }
        SendInput((uint)(vks.Length * 2), inputs, sizeof(INPUT));
    }
    public const ushort VK_LWIN = 0x5B, VK_A = 0x41, VK_N = 0x4E, VK_S = 0x53, VK_CONTROL = 0x11, VK_V = 0x56;

    // Горячая клавиша лаунчера: WM_HOTKEY окну сообщений ядра; снимается сама при выходе процесса.
    public const int WM_HOTKEY = 0x0312, ERROR_HOTKEY_ALREADY_REGISTERED = 1409;
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool UnregisterHotKey(IntPtr h, int id);

    // Питание
    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int LifeTime, FullLifeTime; }
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
    public static readonly Guid GUID_ACDC_POWER_SOURCE = new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548");
    public static readonly Guid GUID_BATTERY_PERCENTAGE_REMAINING = new("a7ad8041-b45a-4cae-87a3-eecbb468a9e1");
    public static bool OnAcPower() => GetSystemPowerStatus(out var s) && s.ACLineStatus == 1;

    /// <summary>GUID уведомления PBT_POWERSETTINGCHANGE (POWERBROADCAST_SETTING: Guid, DataLength, Data).</summary>
    public static Guid? PowerSettingGuid(IntPtr wParam, IntPtr lParam) =>
        (int)wParam == PBT_POWERSETTINGCHANGE ? Marshal.PtrToStructure<Guid>(lParam) : null;

    // Сбои: без окна «Программа не отвечает/завершена» — процесс умирает быстрее, сторож раньше возвращает панель.
    [LibraryImport("kernel32.dll")] public static partial IntPtr GetCurrentProcess();
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool TerminateProcess(IntPtr process, uint exitCode);
    [LibraryImport("kernel32.dll")] public static partial uint SetErrorMode(uint mode);
    [LibraryImport("kernel32.dll")] public static partial int WerSetFlags(uint flags);

    // Регион окна: окно реагирует на мышь только в прямоугольниках элементов.
    [LibraryImport("gdi32.dll")] private static partial IntPtr CreateRectRgn(int l, int t, int r, int b);
    [LibraryImport("gdi32.dll")] private static partial int CombineRgn(IntPtr dst, IntPtr a, IntPtr b, int mode);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(IntPtr o);
    [LibraryImport("user32.dll")] private static partial int SetWindowRgn(IntPtr h, IntPtr rgn, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    public static void SetHitRegion(IntPtr hwnd, IEnumerable<RECT> rects)
    {
        var rgn = CreateRectRgn(0, 0, 0, 0);
        foreach (var r in rects)
        {
            var one = CreateRectRgn(r.Left, r.Top, r.Right, r.Bottom);
            CombineRgn(rgn, rgn, one, 2 /* RGN_OR */);
            DeleteObject(one);
        }
        SetWindowRgn(hwnd, rgn, true); // регион переходит во владение системы
    }

    // Подкласс окна (WinUI не даёт своих хуков на сообщения окна).
    [LibraryImport("comctl32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowSubclass(IntPtr h, delegate* unmanaged<IntPtr, int, IntPtr, IntPtr, UIntPtr, UIntPtr, IntPtr> proc, UIntPtr id, UIntPtr data);
    [LibraryImport("comctl32.dll")] public static partial IntPtr DefSubclassProc(IntPtr h, int m, IntPtr w, IntPtr l);

    // WinEvent: показ окна в процессе Explorer (панель задач снова стала видимой).
    [LibraryImport("user32.dll")]
    public static partial IntPtr SetWinEventHook(uint min, uint max, IntPtr module,
        delegate* unmanaged<IntPtr, uint, IntPtr, int, int, uint, uint, void> proc, uint pid, uint thread, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool UnhookWinEvent(IntPtr hook);
    public const uint EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_CLOAKED = 0x8017, EVENT_OBJECT_UNCLOAKED = 0x8018;

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr FindWindow(string? cls, string? title);

    // Раскладка клавиатуры переднего окна (индикатор языка)
    [LibraryImport("user32.dll")] public static partial IntPtr GetKeyboardLayout(uint thread);
    public const ushort VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_SPACE = 0x20, VK_APPS = 0x5D;

    // Миниатюры окон DWM (предпросмотр при наведении)
    [StructLayout(LayoutKind.Sequential)]
    public struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint Flags; public RECT Destination, Source; public byte Opacity;
        public int Visible, SourceClientAreaOnly; // BOOL
    }
    public const uint DWM_TNP_RECTDESTINATION = 1, DWM_TNP_OPACITY = 4, DWM_TNP_VISIBLE = 8, DWM_TNP_SOURCECLIENTAREAONLY = 0x10;
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
    [LibraryImport("dwmapi.dll")] public static partial int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [LibraryImport("dwmapi.dll")] public static partial int DwmUnregisterThumbnail(IntPtr thumb);
    [LibraryImport("dwmapi.dll")] public static partial int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES p);
    [LibraryImport("dwmapi.dll")] public static partial int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);

    // Снимок полосы экрана (шторка дока)
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }
    [LibraryImport("user32.dll")] private static partial IntPtr GetDC(IntPtr h);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(IntPtr h, IntPtr dc);
    [LibraryImport("gdi32.dll")] private static partial IntPtr CreateCompatibleDC(IntPtr dc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(IntPtr dc);
    [LibraryImport("gdi32.dll")] private static partial IntPtr CreateDIBSection(IntPtr dc, BITMAPINFOHEADER* info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);

    /// <summary>Снимок прямоугольника экрана (как его показывает DWM) — BGRA сверху вниз, альфа 255.</summary>
    public static byte[] CaptureScreen(int x, int y, int w, int h)
    {
        var screen = GetDC(IntPtr.Zero);
        var mem = CreateCompatibleDC(screen);
        var hdr = new BITMAPINFOHEADER { Size = sizeof(BITMAPINFOHEADER), Width = w, Height = -h, Planes = 1, BitCount = 32 };
        var bmp = CreateDIBSection(screen, &hdr, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(mem, bmp);
        try
        {
            BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020 /* SRCCOPY */);
            var px = new byte[w * h * 4];
            Marshal.Copy(bits, px, 0, px.Length);
            for (int i = 3; i < px.Length; i += 4) px[i] = 255;
            return px;
        }
        finally
        {
            SelectObject(mem, old);
            DeleteObject(bmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    // Уведомление об изменении ключа реестра (закрепления панели задач — Taskband), без опроса.
    [LibraryImport("advapi32.dll", EntryPoint = "RegOpenKeyExW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int RegOpenKeyEx(IntPtr root, string sub, int options, int access, out IntPtr key);
    [LibraryImport("advapi32.dll")]
    public static partial int RegNotifyChangeKeyValue(IntPtr key, [MarshalAs(UnmanagedType.Bool)] bool subtree, int filter, IntPtr ev, [MarshalAs(UnmanagedType.Bool)] bool async);
    [LibraryImport("advapi32.dll")] public static partial int RegCloseKey(IntPtr key);
    public static readonly IntPtr HKEY_CURRENT_USER = unchecked((IntPtr)(int)0x80000001);
    public const int KEY_NOTIFY = 0x10, REG_NOTIFY_CHANGE_LAST_SET = 4, REG_NOTIFY_THREAD_AGNOSTIC = 0x10000000;
}
