using System.Diagnostics;

namespace Lavender;

/// <summary>Кнопка системной панели задач: AppUserModelID, имя, закреплена ли.</summary>
public sealed record TaskbarButton(string AppId, string Name, bool Pinned);

/// <summary>
/// Действия, которые умеет только системная панель задач: список скрытых значков трея, список переходов приложения
/// («Новое окно», последние файлы, «Закрепить/Открепить», «Закрыть окно»), запуск закреплённого приложения,
/// список закреплённых. При скрытой панели её дерево UI Automation пустое (проверено в фазе 4), поэтому сеанс:
/// 1) панель делается полностью прозрачной (WS_EX_LAYERED, альфа 0) и показывается — для Windows и UIA она видима,
///    на экране её нет; 2) действие через UI Automation в потоке MTA; 3) панель прячется, прозрачность снимается.
/// Окна, которые открывает панель (список значков, список переходов), — отдельные окна, они видны как обычно.
/// Шторка дока (снимок полосы экрана) — запасной путь, если прозрачность не удалась: открывая список переходов,
/// Explorer поднимает панель поверх всех окон, и шторка мелькание не закрывала (жалобы владельца 2026-10-30).
/// Заодно читается список кнопок — закреплённые приложения дока = закреплённые на системной панели (решение владельца).
/// </summary>
public static class TaskbarSession
{
    public enum Kind { Pins, Tray, JumpList, Launch }

    static bool _busy;
    /// <summary>Открытый список переходов — новый ПКМ закрывает его и открывает свой (как на системной панели).</summary>
    static IntPtr _openMenu;

    /// <summary>Шторка дока (запасной путь): включить (с ожиданием кадра) и снять. Ставит ядро.</summary>
    public static Func<Task>? CurtainOn;
    public static Action? CurtainOff;
    /// <summary>Прочитан список кнопок панели — обновить закреплённые дока.</summary>
    public static Action<List<TaskbarButton>>? ButtonsRead;

    /// <summary>"ok" — действие выполнено; иначе — причина (нет кнопки, нет UIA и т.п.).</summary>
    public static async Task<string> Run(Kind kind, string? appId = null, bool curtain = true, bool hideAfter = true)
    {
        if (_busy && _openMenu != IntPtr.Zero)
        {
            // Меню открыто, а пользователь нажал ПКМ (или что-то ещё) в доке: закрыть меню (Esc) и дождаться конца сеанса.
            if (Native.GetForegroundWindow() == _openMenu) Native.Keys(Native.VK_ESCAPE);
            var wait = Stopwatch.StartNew();
            while (_busy && wait.ElapsedMilliseconds < 1500) await Task.Delay(20);
        }
        if (_busy) return "занято";
        var tray = SystemTaskbar.Main;
        if (tray == IntPtr.Zero) return "нет панели задач";
        _busy = true;
        var sw = Stopwatch.StartNew();
        bool curtained = false, transparent = false;
        try
        {
            bool visible = SystemTaskbar.IsVisible(tray);
            if (!visible)
            {
                transparent = SystemTaskbar.MakeTransparent(tray);
                if (!transparent && curtain && CurtainOn != null) { await CurtainOn(); curtained = true; }
            }
            TaskbarControl.AllowShown = true;
            if (!visible) SystemTaskbar.Show(tray);
            var (status, buttons) = await OnMta(() => Work(kind, appId, tray));
            if (buttons.Count > 0) ButtonsRead?.Invoke(buttons);
            Log.Info("панель", $"{kind}{(appId != null ? " " + appId : "")}: {status}, кнопок {buttons.Count}, {sw.ElapsedMilliseconds} мс" +
                (transparent ? ", панель прозрачная" : curtained ? " под шторкой" : ""));
            // Пока список переходов открыт, Explorer держит под ним свою панель видимой: спрятать её раньше — она
            // покажется снова. Панель стоит (прозрачной) до закрытия меню.
            if (kind == Kind.JumpList && status.StartsWith("ok"))
            {
                var menu = _openMenu = Native.GetForegroundWindow();
                var open = Stopwatch.StartNew();
                while (open.Elapsed.TotalSeconds < 120 && Native.IsWindow(menu) && Native.IsWindowVisible(menu)
                       && Native.GetForegroundWindow() == menu)
                    await Task.Delay(50); // только пока меню на экране
            }
            return status;
        }
        finally
        {
            _openMenu = IntPtr.Zero;
            TaskbarControl.AllowShown = false;
            if (hideAfter) TaskbarControl.Hide();
            // Прозрачность и шторка снимаются чуть позже: если Explorer покажет панель ещё раз, её спрячет слежение
            // TaskbarControl, пока она ещё прозрачна.
            if (transparent || curtained) await Task.Delay(300);
            if (transparent) SystemTaskbar.ClearTransparent(tray);
            if (curtained) CurtainOff?.Invoke();
            _busy = false;
        }
    }

    static Task<T> OnMta<T>(Func<T> f)
    {
        var tcs = new TaskCompletionSource<T>();
        var t = new Thread(() =>
        {
            try { tcs.SetResult(f()); }
            catch (Exception e) { tcs.SetException(e); }
        }) { IsBackground = true, Name = "uia" };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        return tcs.Task;
    }

    static (string, List<TaskbarButton>) Work(Kind kind, string? appId, IntPtr tray)
    {
        var buttons = new List<TaskbarButton>();
        var uia = Uia.Create();
        if (uia == 0) return ("нет UI Automation", buttons);
        var root = Uia.ElementFromHandle(uia, tray);
        var cond = Uia.ClassCondition(uia, "Taskbar.TaskListButtonAutomationPeer");
        var elements = new List<IntPtr>();
        try
        {
            if (root == 0) return ("нет элемента панели", buttons);
            // Элементы XAML появляются в дереве не сразу после показа окна.
            var wait = Stopwatch.StartNew();
            while ((elements = Uia.FindAll(root, cond)).Count == 0 && wait.ElapsedMilliseconds < 1500) Thread.Sleep(30);
            foreach (var el in elements)
            {
                var id = Uia.AutomationId(el);
                var (name, pinned) = TaskbarNames.Parse(Uia.Name(el));
                buttons.Add(new TaskbarButton(id.StartsWith("Appid: ") ? id[7..] : id, name, pinned));
            }
            switch (kind)
            {
                case Kind.Tray: return (OpenTray(uia, root), buttons);
                case Kind.JumpList:
                case Kind.Launch:
                    int i = buttons.FindIndex(b => WindowRules.SameAppId(b.AppId, appId));
                    if (i < 0) return ("нет кнопки на панели", buttons);
                    if (kind == Kind.JumpList)
                    {
                        // Без фокуса на панели — меню кнопки через UIA.
                        int hr = Uia.ShowContextMenu(elements[i]);
                        if (hr == 0 && WaitForeground(tray, 700)) return ("ok", buttons);
                        Log.Info("панель", $"ShowContextMenu 0x{hr:X8} — открываю через фокус и клавишу меню");
                    }
                    if (!FocusButton(elements[i])) return ($"фокус не на кнопке, а на {Uia.Focused(uia)}", buttons);
                    if (kind == Kind.Launch) { Native.Keys(Native.VK_RETURN); Thread.Sleep(150); return ("ok", buttons); }
                    Native.Keys(Native.VK_APPS);
                    return (WaitForeground(tray, 1000) ? "ok (через фокус)" : "список переходов не открылся", buttons);
                default: return ("ok", buttons);
            }
        }
        finally
        {
            Uia.Release(elements);
            Uia.Release(cond);
            Uia.Release(root);
            Uia.Release(uia);
        }
    }

    /// <summary>
    /// Фокус на кнопку панели и проверка, что он на ней устоял. Первый раз после старта оболочки панель, получив фокус,
    /// сама переводит его на свой элемент — и Enter открывал системный поиск вместо приложения (
    /// первое нажатие после старта — поиск, второе — приложение). Клавиша — только когда фокус на кнопке два замера подряд;
    /// не устоял за 0,8 с — false, ядро запускает приложение напрямую.
    /// </summary>
    static bool FocusButton(IntPtr button)
    {
        var sw = Stopwatch.StartNew();
        int held = 0;
        while (sw.ElapsedMilliseconds < 800)
        {
            if (Uia.HasFocus(button)) { if (++held >= 2) return true; }
            else { held = 0; Uia.SetFocus(button); }
            Thread.Sleep(50);
        }
        return false;
    }

    /// <summary>Кнопка «Показать скрытые значки» — SystemTray.NormalButton со «скрыт»/«hidden» в имени.</summary>
    static string OpenTray(IntPtr uia, IntPtr root)
    {
        var cond = Uia.ClassCondition(uia, "SystemTray.NormalButton");
        var list = Uia.FindAll(root, cond);
        try
        {
            foreach (var el in list)
            {
                var name = Uia.Name(el);
                if (!name.Contains("скрыт", StringComparison.OrdinalIgnoreCase) && !name.Contains("hidden", StringComparison.OrdinalIgnoreCase)) continue;
                int hr = Uia.Invoke(el);
                if (hr != 0) return $"Invoke 0x{hr:X8}";
                // Список должен появиться, пока панель ещё видна.
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 800)
                {
                    var ov = Native.FindWindow("TopLevelWindowForOverflowXamlIsland", null);
                    if (ov != IntPtr.Zero && Native.IsWindowVisible(ov)) return "ok";
                    Thread.Sleep(15);
                }
                return "ok (список не подтвердился за 0,8 с)";
            }
            return "нет кнопки скрытых значков";
        }
        finally { Uia.Release(list); Uia.Release(cond); }
    }

    /// <summary>Список переходов открыт, когда передним стало окно, не являющееся панелью задач.</summary>
    static bool WaitForeground(IntPtr tray, int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            var fg = Native.GetForegroundWindow();
            if (fg != tray && Native.ClassName(fg) == "Windows.UI.Core.CoreWindow") return true;
            Thread.Sleep(15);
        }
        return false;
    }
}
