namespace Lavender;

/// <summary>
/// Окна оболочки (док, островок) не сворачиваются. Команда «Свернуть» съедается; свёрнутое извне в обход неё
/// (ShowWindow(SW_MINIMIZE) из другого процесса — так прятал их инструмент снимков в фазе 8) разворачивается обратно.
/// Чистая логика — тесты; применяет WindowHook.
/// </summary>
public static class NoMinimize
{
    const int WM_SIZE = 0x0005, WM_SYSCOMMAND = 0x0112, SIZE_MINIMIZED = 1, SC_MINIMIZE = 0xF020;

    public enum Action { None, Eat, Restore }

    public static Action For(int msg, nint wParam) => msg switch
    {
        WM_SYSCOMMAND when ((int)wParam & 0xFFF0) == SC_MINIMIZE => Action.Eat,
        WM_SIZE when (int)wParam == SIZE_MINIMIZED => Action.Restore,
        _ => Action.None,
    };
}
