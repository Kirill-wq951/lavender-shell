namespace Lavender;

/// <summary>Группа дока: закреплённое на панели задач приложение или запущенная программа со всеми её окнами.</summary>
public sealed class AppGroup
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    /// <summary>Идентификатор, как у кнопки панели задач: AppUserModelID или «{GUID папки}\путь\к.exe».</summary>
    public required string AppId { get; init; }
    public bool Pinned { get; init; }
    public string? Exe { get; init; }
    /// <summary>Окна группы, последнее активное — первым.</summary>
    public List<WindowTracker.Win> Windows { get; } = [];
    public bool Active { get; set; }
    public bool Flashing { get; set; }
    /// <summary>Хотя бы одно окно группы видно на основном экране (не свёрнуто и не закрыто другими) — свечение в доке.</summary>
    public bool OnScreen { get; set; }
}

/// <summary>
/// Окна приложений «как на панели задач». Начальный список — EnumWindows, дальше — shell hook (создание, уничтожение,
/// активация, мигание, смена раскладки) и WinEvent маскировки окон (EVENT_OBJECT_CLOAKED/UNCLOAKED: другие рабочие столы,
/// окна, которые программа показывает замаскированными, — так Telegram показывает окно из трея). Без опроса.
/// </summary>
public sealed unsafe class WindowTracker
{
    public sealed class Win
    {
        public IntPtr Hwnd { get; init; }
        public string? Exe { get; init; }
        public required string AppId { get; init; }
        public string Title { get; set; } = "";
        public long Order { get; set; }
    }

    const int HSHELL_WINDOWCREATED = 1, HSHELL_WINDOWDESTROYED = 2, HSHELL_WINDOWACTIVATED = 4, HSHELL_REDRAW = 6,
        HSHELL_LANGUAGE = 8, HSHELL_WINDOWREPLACED = 13, HSHELL_FLASH = 0x8006;

    /// <summary>Известные папки в идентификаторах панели задач — длинные пути раньше коротких.</summary>
    public static readonly (string Guid, string Path)[] KnownFolders =
    [
        ("{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", Environment.GetFolderPath(Environment.SpecialFolder.System)),
        ("{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)),
        ("{6D809377-6AF0-444B-8957-A3773F02200E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
        ("{F38BF404-1D43-42F2-9305-67DE0B28FC23}", Environment.GetFolderPath(Environment.SpecialFolder.Windows)),
    ];

    readonly Dictionary<IntPtr, Win> _wins = [];
    readonly HashSet<IntPtr> _flashing = [];
    readonly HashSet<string> _loggedGroups = [];
    readonly uint _ownPid = (uint)Environment.ProcessId;
    long _order;
    static WindowTracker? _instance;
    IntPtr _cloakHook;

    public IntPtr Foreground { get; private set; }
    /// <summary>Состав или состояние окон изменились — док перестраивает приложения.</summary>
    public Action? Changed;
    /// <summary>Сменилась раскладка клавиатуры или переднее окно — обновить индикатор языка.</summary>
    public Action? LanguageMayChange;

    /// <summary>Окно сдвинули, свернули или развернули — пересчитать, что видно на экране (ядро склеивает за 150 мс).</summary>
    public Action? GeometryChanged;
    IntPtr _moveHook, _minHook, _locHook;

    public void Rescan()
    {
        _instance = this;
        if (_cloakHook == IntPtr.Zero)
        {
            _cloakHook = Native.SetWinEventHook(Native.EVENT_OBJECT_CLOAKED, Native.EVENT_OBJECT_UNCLOAKED, IntPtr.Zero, &OnCloak, 0, 0, 2 /* SKIPOWNPROCESS */);
            _moveHook = Native.SetWinEventHook(0x000B, 0x000B /* MOVESIZEEND */, IntPtr.Zero, &OnGeometry, 0, 0, 2);
            _minHook = Native.SetWinEventHook(0x0016, 0x0017 /* MINIMIZESTART…END */, IntPtr.Zero, &OnGeometry, 0, 0, 2);
            _locHook = Native.SetWinEventHook(0x800B, 0x800B /* LOCATIONCHANGE: развернуть, Win+стрелки */, IntPtr.Zero, &OnGeometry, 0, 0, 2);
        }
        _wins.Clear();
        var list = Native.TopLevelWindows();
        // EnumWindows — сверху вниз; нижние получают меньший порядок, верхнее — самое «свежее».
        for (int i = list.Count - 1; i >= 0; i--) Consider(list[i]);
        Foreground = Native.GetForegroundWindow();
        Touch(Foreground);
        Changed?.Invoke();
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static void OnCloak(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0) return;
        try
        {
            var me = _instance;
            if (me != null && me.Consider(hwnd)) me.Changed?.Invoke();
        }
        catch (Exception e) { Guard.Report("маскировка окна", e); }
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static void OnGeometry(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // LOCATIONCHANGE приходит и для курсора ввода, полос прокрутки и т.п. — нужны только окна приложений.
        if (idObject != 0 || idChild != 0) return;
        try
        {
            var me = _instance;
            if (me != null && me._wins.ContainsKey(hwnd)) me.GeometryChanged?.Invoke();
        }
        catch (Exception e) { Guard.Report("положение окна", e); }
    }

    /// <summary>
    /// Окна приложений, видимые на основном экране: в порядке Z сверху вниз; окно видно, если хотя бы одна точка сетки 5×5
    /// внутри него (в пределах экрана) не закрыта окнами приложений выше. Свёрнутые, скрытые, замаскированные — не видны.
    /// </summary>
    HashSet<IntPtr> OnScreenWindows()
    {
        var visible = new HashSet<IntPtr>();
        var (mon, _) = Native.PrimaryMonitor();
        var above = new List<Native.RECT>();
        foreach (var h in Native.TopLevelWindows())
        {
            if (!_wins.ContainsKey(h) || Native.IsIconic(h) || !Native.IsWindowVisible(h) || Native.IsCloaked(h)) continue;
            var r = Native.FrameBounds(h);
            int l = Math.Max(r.Left, mon.Left), t = Math.Max(r.Top, mon.Top), rr = Math.Min(r.Right, mon.Right), b = Math.Min(r.Bottom, mon.Bottom);
            if (rr - l < 40 || b - t < 40) continue;
            bool seen = false;
            for (int i = 0; i < 5 && !seen; i++)
                for (int j = 0; j < 5 && !seen; j++)
                {
                    int x = l + (rr - l) * (2 * i + 1) / 10, y = t + (b - t) * (2 * j + 1) / 10;
                    seen = !above.Any(a => x >= a.Left && x < a.Right && y >= a.Top && y < a.Bottom);
                }
            if (seen) visible.Add(h);
            above.Add(r);
        }
        return visible;
    }

    /// <summary>Рамки видимых окон приложений (не свёрнутых, не замаскированных) — для «рабочий стол перекрыт».</summary>
    public List<Box> VisibleRects()
    {
        var res = new List<Box>(_wins.Count);
        foreach (var h in _wins.Keys)
        {
            if (Native.IsIconic(h) || !Native.IsWindowVisible(h) || Native.IsCloaked(h)) continue;
            var r = Native.FrameBounds(h);
            res.Add(new Box(r.Left, r.Top, r.Right, r.Bottom));
        }
        return res;
    }

    public void OnShellHook(IntPtr wParam, IntPtr hwnd)
    {
        int code = (int)wParam;
        if (code != HSHELL_FLASH) code &= 0x7FFF;
        bool changed = true;
        switch (code)
        {
            case HSHELL_WINDOWCREATED: changed = Consider(hwnd); break;
            case HSHELL_WINDOWDESTROYED: changed = _wins.Remove(hwnd) | _flashing.Remove(hwnd); break;
            case HSHELL_WINDOWREPLACED: _wins.Remove(hwnd); break;
            case HSHELL_WINDOWACTIVATED:
                Foreground = hwnd;
                Consider(hwnd);
                Touch(hwnd);
                _flashing.Remove(hwnd);
                LanguageMayChange?.Invoke();
                break;
            case HSHELL_FLASH: changed = _wins.ContainsKey(hwnd) && _flashing.Add(hwnd); break;
            case HSHELL_REDRAW:
                if (_wins.TryGetValue(hwnd, out var w)) w.Title = Native.WindowText(hwnd);
                changed = false;
                break;
            case HSHELL_LANGUAGE: LanguageMayChange?.Invoke(); changed = false; break;
            default: changed = false; break;
        }
        if (changed) Changed?.Invoke();
    }

    void Touch(IntPtr hwnd) { if (_wins.TryGetValue(hwnd, out var w)) w.Order = ++_order; }

    /// <summary>Добавить окно, если оно «как на панели задач», иначе убрать. true — список изменился.</summary>
    bool Consider(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd)) return _wins.Remove(hwnd);
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        var facts = new WindowFacts(
            Native.IsWindowVisible(hwnd), Native.IsCloaked(hwnd), Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero,
            Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE), Native.ClassName(hwnd), pid == _ownPid);
        if (!WindowRules.IsTaskbarWindow(facts)) return _wins.Remove(hwnd);
        if (_wins.TryGetValue(hwnd, out var known))
        {
            known.Title = Native.WindowText(hwnd);
            return false;
        }
        var (exe, processAumid) = Native.ProcessInfo(pid);
        var appId = Native.WindowAumid(hwnd) ?? processAumid
            ?? (exe != null ? WindowRules.AppIdFromExe(exe, KnownFolders) : "hwnd:" + hwnd);
        _wins[hwnd] = new Win { Hwnd = hwnd, Exe = exe, AppId = appId, Title = Native.WindowText(hwnd), Order = ++_order };
        return true;
    }

    /// <summary>
    /// Группы дока: закреплённые на панели задач — в её порядке, потом остальные запущенные в порядке появления.
    /// </summary>
    public List<AppGroup> Groups(IReadOnlyList<TaskbarButton> buttons)
    {
        var groups = new List<AppGroup>();
        foreach (var b in buttons.Where(b => b.Pinned))
            groups.Add(new AppGroup { Key = "pin:" + b.AppId, Name = b.Name, AppId = b.AppId, Pinned = true,
                Exe = WindowRules.ExeFromAppId(b.AppId, KnownFolders) ?? Native.AppTargetExe(b.AppId)
                    // У Проводника в списке приложений нет пути exe, а окна его без своего AppUserModelID.
                    ?? (b.AppId.Equals("Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase)
                        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") : null) });
        var byKey = new Dictionary<string, AppGroup>(StringComparer.OrdinalIgnoreCase);
        var onScreen = OnScreenWindows();
        foreach (var w in _wins.Values.OrderBy(w => w.Order))
        {
            // Как панель задач: по AppUserModelID, а если у окна своего нет — по exe ярлыка закреплённого.
            var g = groups.FirstOrDefault(p => p.Pinned && (WindowRules.SameAppId(p.AppId, w.AppId)
                || (p.Exe != null && string.Equals(p.Exe, w.Exe, StringComparison.OrdinalIgnoreCase))));
            g ??= groups.FirstOrDefault(p => p.Pinned && WindowRules.TerminalOfPinnedShell(p.Exe, w.AppId));
            // Одна программа, у части окон свой AppUserModelID, у части — вычисленный из пути (Проводник): одна группа,
            // как на панели задач. Разные AUMID при общем exe (веб-приложения Chrome) — разные группы.
            g ??= groups.FirstOrDefault(p => !p.Pinned && p.Exe != null && string.Equals(p.Exe, w.Exe, StringComparison.OrdinalIgnoreCase)
                && (p.AppId.Contains('\\') || w.AppId.Contains('\\')));
            if (g == null && !byKey.TryGetValue(w.AppId, out g))
            {
                var name = buttons.FirstOrDefault(b => WindowRules.SameAppId(b.AppId, w.AppId))?.Name
                    ?? (w.Exe != null ? Path.GetFileNameWithoutExtension(w.Exe) : w.Title);
                g = byKey[w.AppId] = new AppGroup { Key = "run:" + w.AppId, Name = name, AppId = w.AppId, Exe = w.Exe };
                groups.Add(g);
                if (_loggedGroups.Add(w.AppId))
                    Log.Info("окна", $"незакреплённая группа: {w.AppId} | {w.Exe} | класс {Native.ClassName(w.Hwnd)}");
            }
            g.Windows.Add(w);
            if (w.Hwnd == Foreground) g.Active = true;
            if (_flashing.Contains(w.Hwnd)) g.Flashing = true;
            if (onScreen.Contains(w.Hwnd)) g.OnScreen = true;
        }
        foreach (var g in groups) g.Windows.Sort((a, b) => b.Order.CompareTo(a.Order));
        return groups;
    }
}
