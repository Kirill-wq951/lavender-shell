using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Lavender;

/// <summary>Параметры запуска.</summary>
public sealed class Args
{
    /// <summary>full | eco — вместо режима из конфига.</summary>
    public string? Mode;
    /// <summary>Для отладки: не прятать панель задач.</summary>
    public bool NoHide;
    /// <summary>Тест аварийного сценария: guarded | unguarded — исключение в колбэке таймера через CrashAfter с.</summary>
    public string? CrashTest;
    public double CrashAfter = 5;
    /// <summary>Перезапуск: дождаться завершения прежнего процесса.</summary>
    public int WaitPid;
    /// <summary>Флаги WerSetFlags — проверка, сокращают ли они время смерти процесса после сбоя.</summary>
    public uint WerFlags;
    /// <summary>Замер: раз в минуту в лог — число записей в XAML островка и «виден ли».</summary>
    public bool Stats;
    /// <summary>Проверка работы без сети: островок не делает запросов, как будто сети нет.</summary>
    public bool Offline;

    public static Args Parse(string[] argv)
    {
        var a = new Args();
        for (int i = 0; i < argv.Length; i++)
        {
            string Next() => i + 1 < argv.Length ? argv[++i] : "";
            var name = argv[i].ToLowerInvariant();
            try
            {
                switch (name)
                {
                    case "--mode": a.Mode = Next() is "eco" ? "eco" : "full"; break;
                    case "--no-hide": a.NoHide = true; break;
                    case "--crash-test": a.CrashTest = Next(); break;
                    case "--crash-after": a.CrashAfter = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                    case "--wait-pid": a.WaitPid = int.Parse(Next()); break;
                    case "--wer-flags": a.WerFlags = Convert.ToUInt32(Next(), 16); break;
                    case "--stats": a.Stats = true; break;
                    case "--offline": a.Offline = true; break;
                }
            }
            // Неверный аргумент не должен ронять оболочку при входе: пропускается с записью в лог.
            catch (Exception e) { Log.Warn("ядро", $"аргумент {name} пропущен: {e.Message}"); }
        }
        return a;
    }
}

/// <summary>
/// Ядро: конфиг и токены, режимы (по питанию и вручную, Modes), дисплеи и масштаб, системные события, док, выход с возвратом панели.
/// Закреплённые приложения дока — закреплённые на системной панели задач (TaskbarSession читает их кнопки).
/// Все колбэки — через Guard; таймеры — разовые, в простое процесс не просыпается (кроме смены минуты).
/// </summary>
public sealed class Shell(Args args) : IDockActions, ILauncherHost
{
    static Shell? _instance;
    DispatcherQueue _q = null!;
    Tokens _t = null!;
    ShellConfig _cfg = new();
    string? _cfgText;
    Modes _modes = null!;
    MsgWindow _msg = null!;
    Dock _dock = null!;
    WidgetHost _widgets = null!;
    Vpn? _vpn;
    bool _widgetsStarted, _applying, _applyAgain;
    /// <summary>Причина и момент смены режима по питанию — для строки лога «применён за N мс».</summary>
    string? _modeReason;
    long _modeEventTick;
    readonly WindowTracker _windows = new();
    List<TaskbarButton> _buttons = [];
    List<string> _pinOrder = [];
    Audio? _audio;
    Network? _net;
    UpdateStatus? _update;
    FileSystemWatcher? _watcher, _pinWatcher;
    IntPtr _taskbandKey;
    AutoResetEvent? _taskbandEvent;
    DispatcherQueueTimer _minute = null!, _display = null!, _rehide = null!, _config = null!, _pins = null!, _lang = null!, _geometry = null!, _wallpaper = null!,
        _launcherCreate = null!;
    bool _exiting;
    Launcher? _launcher;
    /// <summary>Зарегистрированная горячая клавиша лаунчера (Text) — перерегистрация только при её смене в конфиге.</summary>
    string? _hotkey;
    const int HotkeyId = 1;

    public void Start()
    {
        _instance = this;
        _q = DispatcherQueue.GetForCurrentThread();
        Guard.Fatal = reason => Post(() => Exit(reason));
        LoadConfig();
        _modes = new Modes(_cfg.Mode, args.Mode, Native.OnAcPower());
        _t = Tokens.Load(_modes.Current);
        _buttons = PinsCache.Load();
        _pinOrder = PinOrderFile.Load();
        Log.Info("ядро", $"старт: режим {_modes.Current}{_modes.Note}, закреплено (из кэша) {_buttons.Count(b => b.Pinned)}, PID {Environment.ProcessId}");

        // Панель задач прячется после того, как прочитаны её кнопки (закреплённые приложения дока).
        bool taskbarVisible = SystemTaskbar.IsVisible(SystemTaskbar.Main);
        if (!args.NoHide) TaskbarControl.StartWatchdog();
        _dock = new Dock(this);
        _dock.AppBar.FullScreenChanged = on => Guard.Run("полный экран", () => { _dock.SetFullScreen(on); ArmLanguage(); });
        _dock.OnFirstFrame(() => Ready.Signal());
        TaskbarSession.CurtainOn = _dock.CurtainOn;
        TaskbarSession.CurtainOff = _dock.CurtainOff;
        TaskbarSession.ButtonsRead = b => Guard.Run("закреплённые", () => OnButtons(b));
        _widgets = new WidgetHost(Exit, args.Stats, args.Offline);
        // Переднее окно — у системы: активацию рабочего стола (Win+D) shell hook сообщает без окна.
        _widgets.Recheck = () => _widgets.OnWindows(_windows.VisibleRects(), Native.GetForegroundWindow());
        _windows.Changed = () => Guard.Run("окна", () =>
        {
            _dock.SetApps(_windows.Groups(Ordered()));
            _widgets.OnWindows(_windows.VisibleRects(), Native.GetForegroundWindow());
        });
        _windows.LanguageMayChange = () => Guard.Run("язык", UpdateLanguage);
        try
        {
            _audio = new Audio(Post);
            _audio.Changed = () => Guard.Run("звук", UpdateVolume);
        }
        catch (Exception e) { Log.Error("звук", "громкость недоступна: " + e.Message); }
        try
        {
            _net = new Network(Post);
            _net.Changed = () => Guard.Run("сеть", UpdateNetwork);
        }
        catch (Exception e) { Log.Error("сеть", "состояние сети недоступно: " + e.Message); }
        try
        {
            _update = new UpdateStatus(Post);
            _update.Changed = () => Guard.Run("обновление", () => _dock.SetUpdateNeeded(_update.RebootNeeded));
        }
        catch (Exception e) { Log.Error("обновление", "состояние обновлений недоступно: " + e.Message); }
        try { _vpn = new Vpn(Post); }
        catch (Exception e) { Log.Error("vpn", "состояние VPN недоступно: " + e.Message); }

        _minute = OneShot("часы", () => { UpdateTime(); ArmMinute(); });
        _display = OneShot("дисплеи", OnDisplaysChanged);
        _rehide = OneShot("панель", () => TaskbarControl.Hide());
        _config = OneShot("конфиг", ReloadConfig);
        _wallpaper = OneShot("обои", () => RunAsync("обои", RefreshWallpaper));
        _pins = OneShot("закреплённые", () => RunAsync("закреплённые", ReadPins));
        // Окна двигают, сворачивают, разворачивают — пересчёт свечения «видно на экране», склейка 150 мс.
        _geometry = OneShot("окна", () => _windows.Changed?.Invoke());
        _windows.GeometryChanged = () => Arm(_geometry, 150);
        _lang = _q.CreateTimer();
        _lang.IsRepeating = true;
        _lang.Tick += (_, _) => Guard.Run("язык", UpdateLanguage);
        _launcherCreate = OneShot("лаунчер", () => LauncherWin());

        // Окно сообщений — после дока: уведомления о питании приходят сразу при регистрации.
        _msg = new MsgWindow(OnMessage);
        RegisterHotkey();
        _windows.Rescan();
        RunAsync("старт", async () =>
        {
            await ApplyMode();
            // Окно лаунчера — заранее и скрытым (открытие < 150 мс), но не в первые секунды после входа.
            Arm(_launcherCreate, 5000);
            await TaskbarSession.Run(TaskbarSession.Kind.Pins, curtain: !taskbarVisible, hideAfter: !args.NoHide);
        });
        ArmMinute();
        WatchConfig();
        WatchPins();
        if (args.CrashTest != null) CrashTest();
    }

    // ---------- Таймеры и поток UI

    DispatcherQueueTimer OneShot(string name, Action action)
    {
        var t = _q.CreateTimer();
        t.IsRepeating = false;
        t.Tick += (_, _) => Guard.Run(name, action);
        return t;
    }

    static void Arm(DispatcherQueueTimer t, int ms)
    {
        t.Stop();
        t.Interval = TimeSpan.FromMilliseconds(ms);
        t.Start();
    }

    /// <summary>Выполнить в UI-потоке через Guard (колбэки из потоков пула: звук, сеть, файлы, реестр).</summary>
    void Post(Action a) => _q.TryEnqueue(() => Guard.Run("очередь UI", a));

    static async void RunAsync(string where, Func<Task> f)
    {
        try { await f(); }
        catch (Exception e) { Guard.Report(where, e); }
    }

    void ArmMinute()
    {
        var now = DateTime.Now;
        Arm(_minute, 60_000 - (now.Second * 1000 + now.Millisecond) + 20);
    }

    // ---------- Режим, время, батарея, звук, сеть, язык

    /// <summary>
    /// Перестроить док и островок по токенам текущего режима. Пока идёт перестройка (размытие обоев — асинхронно),
    /// новая смена (выдернули и сразу вставили зарядку) не запускает вторую параллельно, а повторяет её после.
    /// </summary>
    async Task ApplyMode()
    {
        if (_applying) { _applyAgain = true; return; }
        _applying = true;
        try
        {
            do { _applyAgain = false; await ApplyModeOnce(); }
            while (_applyAgain);
        }
        finally { _applying = false; }
    }

    async Task ApplyModeOnce()
    {
        _t = Tokens.Load(_modes.Current);
        _dock.SetModeMark(_modes.Manual || _modes.Pinned);
        await _dock.Apply(_t);
        if (!_widgetsStarted)
        {
            _widgetsStarted = true;
            _widgets.Start(_t, _cfg, _dock.Wall, ModeLabel(), () => _net?.Internet ?? true, _vpn);
        }
        else _widgets.Apply(_t, _cfg, _dock.Wall, ModeLabel());
        _launcher?.Apply(_t);
        UpdateTime();
        UpdateBattery();
        UpdateVolume();
        UpdateNetwork();
        UpdateLanguage();
        ArmLanguage();
        _dock.SetUpdateNeeded(_update?.RebootNeeded ?? false);
        if (_modeReason != null)
        {
            Log.Info("ядро", $"режим {_modes.Current}{_modes.Note} ← {_modeReason}, применён за {Environment.TickCount64 - _modeEventTick} мс от события");
            _modeReason = null;
        }
        else Log.Info("ядро", $"режим {_modes.Current}{_modes.Note}");
    }

    /// <summary>
    /// Источник питания по уведомлению (или сверка после сна). Сменился — ручной выбор сброшен; режим другой — перестройка
    /// сразу, без склейки; тот же режим — только пометка «вручную» на кнопке и подпись.
    /// </summary>
    void PowerSource(bool ac, string why)
    {
        string before = _modes.Current;
        bool wasManual = _modes.Manual;
        if (!_modes.OnPowerSource(ac)) return;
        string reason = $"{(ac ? "сеть" : "батарея")} ({why}{(wasManual ? ", ручной выбор снят" : "")})";
        if (_modes.Current != before)
        {
            _modeReason = reason;
            _modeEventTick = Environment.TickCount64;
            // Через очередь UI, а не внутри обработчика: WM_POWERBROADCAST приходит через SendMessage, а размытие обоев (Full)
            // — асинхронный COM, который внутри такой рассылки падает (0x8001010D, как WM_SETTINGCHANGE в фазе 5).
            Post(() => RunAsync("режим", ApplyMode));
        }
        else
        {
            _dock.SetModeMark(_modes.Manual || _modes.Pinned);
            Log.Info("ядро", $"режим {_modes.Current}{_modes.Note} остаётся ← {reason}");
        }
    }

    void UpdateTime()
    {
        _dock.SetTime(DateTime.Now);
        _widgets.OnMinute();
        if (_launcher?.Visible == true) _launcher.SetTime(DateTime.Now);
    }

    void UpdateBattery()
    {
        Native.GetSystemPowerStatus(out var p);
        int percent = (p.BatteryFlag & 128) != 0 ? 255 : p.BatteryLifePercent;
        _dock.SetBattery(percent, p.ACLineStatus == 1);
        _widgets.SetMode(ModeLabel());
        _widgets.OnPower();
    }

    /// <summary>Подпись режима в карточке батареи: «Full · от сети», «Eco · от батареи · вручную».</summary>
    string ModeLabel() =>
        $"{(_modes.Current == "eco" ? "Eco" : "Full")} · {(Native.OnAcPower() ? "от сети" : "от батареи")}{_modes.Note}";

    void UpdateVolume() => _dock.SetVolume(_audio?.Available == true, _audio?.Level ?? 0, _audio?.Muted ?? false);

    void UpdateNetwork()
    {
        if (_net != null) _dock.SetNetwork(_net.Icon);
        _widgets.OnNetwork();
    }

    /// <summary>
    /// Раскладка переднего окна. Уведомления о смене раскладки в чужом окне у Windows нет (HSHELL_LANGUAGE на этой сборке
    /// не приходит, проверено в фазе 4), поэтому — проверка по таймеру refresh.language (Full 0,5 с, Eco 1 с) и сразу при
    /// смене переднего окна; пока док скрыт под полноэкранным приложением — таймер стоит. Перерисовка — только при изменении.
    /// </summary>
    void ArmLanguage()
    {
        _lang.Stop();
        if (_dock.HiddenForFullScreen) return;
        _lang.Interval = TimeSpan.FromSeconds(_t.Num("refresh.language"));
        _lang.Start();
    }

    int _langId;

    void UpdateLanguage()
    {
        var fg = Native.GetForegroundWindow();
        uint thread = Native.GetWindowThreadProcessId(fg, out _);
        int lang = (int)((long)Native.GetKeyboardLayout(thread) & 0xFFFF);
        if (lang == 0 || lang == _langId) return;
        _langId = lang;
        _dock.SetLanguage(LanguageLabel(lang));
    }

    /// <summary>Подпись, как у системной панели: РУС, ENG; остальные — код языка ISO.</summary>
    static string LanguageLabel(int langId) => (langId & 0x3FF) switch
    {
        0x19 => "РУС",
        0x09 => "ENG",
        0x22 => "УКР",
        _ => Guard.Run("язык", () => new System.Globalization.CultureInfo(langId).TwoLetterISOLanguageName.ToUpperInvariant(), "??"),
    };

    // ---------- Закреплённые приложения = кнопки системной панели задач

    async Task ReadPins()
    {
        if (TaskbarControl.AllowShown) return; // идёт другой сеанс — он прочитает кнопки сам
        await TaskbarSession.Run(TaskbarSession.Kind.Pins, hideAfter: !args.NoHide);
    }

    /// <summary>Кнопки панели для дока: закреплённые — в пользовательском порядке перетаскивания.</summary>
    List<TaskbarButton> Ordered() =>
        [.. PinOrder.Apply(_buttons.Where(b => b.Pinned), b => b.AppId, _pinOrder), .. _buttons.Where(b => !b.Pinned)];

    public void PinsReordered(List<string> appIds)
    {
        _pinOrder = appIds;
        PinOrderFile.Save(appIds);
        Log.Info("закреплённые", "порядок дока: " + string.Join(", ", Ordered().Where(b => b.Pinned).Select(b => b.Name)));
        _windows.Changed?.Invoke();
    }

    void OnButtons(List<TaskbarButton> buttons)
    {
        if (buttons.SequenceEqual(_buttons)) return;
        _buttons = buttons;
        PinsCache.Save(buttons);
        Log.Info("закреплённые", string.Join(", ", buttons.Where(b => b.Pinned).Select(b => b.Name)));
        _windows.Changed?.Invoke();
    }

    /// <summary>
    /// Закрепления панели меняются через её список переходов или «Пуск». Источники события: папка ярлыков
    /// «User Pinned\TaskBar» и ключ Taskband (там закрепления приложений Store) — без опроса; склейка 1,5 с.
    /// </summary>
    void WatchPins()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
        if (Directory.Exists(dir))
        {
            _pinWatcher = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
            _pinWatcher.Changed += (_, _) => Post(() => Arm(_pins, 1500)); // guard: Post выполняет в Guard
            _pinWatcher.Created += (_, _) => Post(() => Arm(_pins, 1500)); // guard: Post выполняет в Guard
            _pinWatcher.Deleted += (_, _) => Post(() => Arm(_pins, 1500)); // guard: Post выполняет в Guard
            _pinWatcher.Renamed += (_, _) => Post(() => Arm(_pins, 1500)); // guard: Post выполняет в Guard
            _pinWatcher.EnableRaisingEvents = true;
        }
        if (Native.RegOpenKeyEx(Native.HKEY_CURRENT_USER, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband", 0, Native.KEY_NOTIFY, out _taskbandKey) == 0)
        {
            _taskbandEvent = new AutoResetEvent(false);
            ArmTaskband();
        }
    }

    void ArmTaskband()
    {
        if (_taskbandEvent == null || _exiting) return;
        Native.RegNotifyChangeKeyValue(_taskbandKey, false, Native.REG_NOTIFY_CHANGE_LAST_SET | Native.REG_NOTIFY_THREAD_AGNOSTIC,
            _taskbandEvent.SafeWaitHandle.DangerousGetHandle(), true);
        ThreadPool.RegisterWaitForSingleObject(_taskbandEvent, (_, _) => Post(() => { Arm(_pins, 1500); ArmTaskband(); }), null, -1, true);
    }

    // ---------- Системные сообщения

    void OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == MsgWindow.ShellHook) { _windows.OnShellHook(wParam, lParam); return; }
        if (msg == Native.WM_HOTKEY)
        {
            if ((int)wParam == HotkeyId) ToggleLauncher(Stopwatch.GetTimestamp());
            return;
        }
        if (msg == MsgWindow.TaskbarCreated)
        {
            Log.Info("панель", "Explorer перезапущен — читаю кнопки, прячу панель, регистрирую appbar");
            _dock.AppBar.Reset();
            _dock.Layout();
            _windows.Rescan();
            RunAsync("закреплённые", () => TaskbarSession.Run(TaskbarSession.Kind.Pins, curtain: false, hideAfter: !args.NoHide));
            return;
        }
        switch (msg)
        {
            case Native.WM_POWERBROADCAST:
                if (Native.PowerSettingGuid(wParam, lParam) == Native.GUID_ACDC_POWER_SOURCE)
                {
                    // 0 — сеть, 1 — батарея, 2 — кратковременный источник (ИБП): как батарея.
                    PowerSource(Native.PowerSettingValue(lParam) == 0, "уведомление");
                    UpdateBattery();
                }
                else if (Native.PowerSettingGuid(wParam, lParam) == Native.GUID_BATTERY_PERCENTAGE_REMAINING)
                    UpdateBattery();
                else if (Native.PowerSettingGuid(wParam, lParam) == Native.GUID_CONSOLE_DISPLAY_STATE)
                    _widgets.OnDisplay(Native.PowerSettingValue(lParam) == 0); // 0 — погас, 1 — включён, 2 — притушен
                else if ((int)wParam == Native.PBT_APMRESUMEAUTOMATIC)
                {
                    Log.Info("ядро", "пробуждение");
                    // Зарядку могли выдернуть или вставить во сне — одно чтение на событие, не опрос.
                    PowerSource(Native.OnAcPower(), "пробуждение");
                    UpdateTime(); ArmMinute(); UpdateBattery(); UpdateNetwork();
                    _windows.Rescan();
                    _widgets.OnResume();
                }
                break;
            case Native.WM_WTSSESSION_CHANGE:
                if ((int)wParam is Native.WTS_SESSION_LOCK or Native.WTS_SESSION_UNLOCK) _widgets.OnLock((int)wParam == Native.WTS_SESSION_LOCK);
                break;
            case Native.WM_DISPLAYCHANGE:
                Arm(_display, 500); // при подключении монитора сообщений несколько — склейка
                break;
            case Native.WM_SETTINGCHANGE:
                // Не прямо в обработчике: WM_SETTINGCHANGE приходит рассылкой (SendMessage), и асинхронный COM внутри неё
                // падает с RPC_E_CANTCALLOUT_ININPUTSYNCCALL (0x8001010D, найдено в фазе 5). Склейка 300 мс — после возврата.
                if ((int)wParam == Native.SPI_SETDESKWALLPAPER) Arm(_wallpaper, 300);
                break;
            case Native.WM_CLOSE:
                Exit("окно сообщений закрыто извне");
                break;
            case Native.WM_ENDSESSION:
                if (wParam != IntPtr.Zero) { Log.Info("ядро", "завершение сеанса"); Log.Flush(); }
                break;
        }
    }

    void OnDisplaysChanged()
    {
        var (mon, scale) = Native.PrimaryMonitor();
        Log.Info("дисплеи", $"основной {mon.Width}×{mon.Height} в ({mon.Left},{mon.Top}), масштаб {scale:0.##}");
        _dock.Layout();
        _widgets.Layout();
        if (!args.NoHide)
        {
            TaskbarControl.Hide();
            Arm(_rehide, 2000); // панель нового монитора Explorer создаёт не сразу
        }
        RunAsync("обои", RefreshWallpaper);
    }

    /// <summary>Обои сменились (или дисплей) — размытие дока и островка из нового буфера.</summary>
    async Task RefreshWallpaper()
    {
        if (_t.Str("backdrop.type") == "solid") return;
        await _dock.RefreshWallpaper();
        _widgets.Apply(_t, _cfg, _dock.Wall, ModeLabel());
    }

    // ---------- Конфиг

    /// <summary>Иконка VOID для приложения: из конфига, иначе по таблице владельца, иначе null (родная иконка).</summary>
    public static string? IconFor(string appId, string? exe, string? name) => WindowRules.IconFor(appId, exe, name, _instance?._cfg.Icons ?? []);

    void LoadConfig()
    {
        try
        {
            if (!File.Exists(Paths.Config)) { Log.Warn("конфиг", "нет " + Paths.Config + " — значения по умолчанию"); return; }
            _cfgText = File.ReadAllText(Paths.Config);
            _cfg = ShellConfig.Parse(_cfgText);
        }
        catch (Exception e) { Log.Error("конфиг", "ошибка разбора, конфиг по умолчанию: " + e.Message); }
    }

    void WatchConfig()
    {
        Directory.CreateDirectory(Paths.Roaming);
        _watcher = new FileSystemWatcher(Paths.Roaming, "config.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        // Редакторы пишут файл в несколько приёмов — склейка 300 мс.
        _watcher.Changed += (_, _) => Post(() => Arm(_config, 300)); // guard: Post выполняет в Guard
        _watcher.Created += (_, _) => Post(() => Arm(_config, 300)); // guard: Post выполняет в Guard
        _watcher.Renamed += (_, _) => Post(() => Arm(_config, 300)); // guard: Post выполняет в Guard
        _watcher.EnableRaisingEvents = true;
    }

    void ReloadConfig()
    {
        string text;
        try { text = File.ReadAllText(Paths.Config); }
        catch (Exception e) { Log.Warn("конфиг", "не прочитан: " + e.Message); return; }
        if (text == _cfgText) return;
        try
        {
            _cfg = ShellConfig.Parse(text);
            _cfgText = text;
            Log.Info("конфиг", $"перечитан: своих иконок {_cfg.Icons.Count}, режим {_cfg.Mode}");
            _modes.SetRule(_cfg.Mode);
            RegisterHotkey();
            RunAsync("режим", ApplyMode); // иконки и прочее — перестроить док
        }
        catch (Exception e) { Log.Error("конфиг", "ошибка разбора, остаётся прежний: " + e.Message); }
    }

    // ---------- Действия дока

    public void ToggleMode()
    {
        _modes.Toggle();
        RunAsync("режим", ApplyMode);
    }

    public void QuickSettings() => Native.Keys(Native.VK_LWIN, Native.VK_A);
    public void StartMenu() => Native.Keys(Native.VK_LWIN);
    public void Search() => ToggleLauncher(Stopwatch.GetTimestamp());
    public void Notifications() => Native.Keys(Native.VK_LWIN, Native.VK_N);
    public void Language() => Native.Keys(Native.VK_LWIN, Native.VK_SPACE);
    public void WindowsUpdate() => Open("ms-settings:windowsupdate");
    public void Tray() => RunAsync("трей", () => TaskbarSession.Run(TaskbarSession.Kind.Tray, hideAfter: !args.NoHide));
    public void Volume(int wheelDelta) => _audio?.Step(wheelDelta > 0 ? 0.02f : -0.02f);
    public void Close(string reason) => Exit(reason);
    public void ActivateWindow(IntPtr hwnd) => Activate(hwnd);
    public void CloseWindow(IntPtr hwnd) => Native.PostMessage(hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    public void ShellMenu(FrameworkElement anchor) => Menus.Show(anchor,
    [
        ("Перезапустить оболочку", Restart),
        ("Открыть конфиг", () => Open(Paths.Config)),
        ("Открыть папку логов", () => Open(Paths.Logs)),
        ("-", null),
        ("Выйти из оболочки", () => Exit("выход из меню")),
    ]);

    /// <summary>
    /// Не запущено — запуск, как это делает панель задач (её кнопка под шторкой); активно — свернуть;
    /// иначе — активировать последнее окно группы.
    /// </summary>
    public void AppClick(AppGroup g)
    {
        if (g.Windows.Count == 0)
        {
            RunAsync("запуск", async () =>
            {
                var status = await TaskbarSession.Run(TaskbarSession.Kind.Launch, g.AppId, hideAfter: !args.NoHide);
                if (status != "ok") LaunchDirect(g);
            });
            return;
        }
        var fg = Native.GetForegroundWindow();
        var active = g.Windows.FirstOrDefault(w => w.Hwnd == fg);
        if (active != null) Native.ShowWindowAsync(active.Hwnd, Native.SW_MINIMIZE);
        else Activate(g.Windows[0].Hwnd);
    }

    /// <summary>Правая кнопка — только системный список переходов приложения (своё меню убрано по решению владельца).</summary>
    public void AppMenu(AppGroup g, FrameworkElement anchor) => RunAsync("список переходов", async () =>
    {
        var status = await TaskbarSession.Run(TaskbarSession.Kind.JumpList, g.AppId, hideAfter: !args.NoHide);
        if (!status.StartsWith("ok")) Log.Warn("панель", $"список переходов {g.AppId} не открыт: {status}");
    });

    // ---------- Лаунчер

    /// <summary>Окно лаунчера: создаётся один раз (через 5 с после старта или по первой клавише) и дальше прячется.</summary>
    Launcher LauncherWin()
    {
        if (_launcher != null) return _launcher;
        _launcherCreate.Stop();
        long t0 = Stopwatch.GetTimestamp();
        _launcher = new Launcher(this, _t);
        Log.Info("лаунчер", $"окно создано за {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} мс (скрыто)");
        return _launcher;
    }

    void ToggleLauncher(long stamp) => LauncherWin().Toggle(stamp);

    /// <summary>
    /// Горячая клавиша из конфига (по умолчанию Alt+Space). Занята другой программой или не разобрана — лог и уведомление;
    /// лаунчер остаётся на капсуле «Поиск» в доке. Win не трогаем — системный «Пуск».
    /// </summary>
    void RegisterHotkey()
    {
        var hk = Hotkey.Parse(_cfg.Launcher.Hotkey);
        if (hk?.Text == _hotkey) return;
        if (_hotkey != null) Native.UnregisterHotKey(_msg.Handle, HotkeyId);
        _hotkey = null;
        if (hk == null)
        {
            Log.Warn("лаунчер", $"горячая клавиша «{_cfg.Launcher.Hotkey}» не разобрана — только кнопка «Поиск»");
            return;
        }
        if (Native.RegisterHotKey(_msg.Handle, HotkeyId, hk.Value.Mods | Hotkey.MOD_NOREPEAT, hk.Value.Vk))
        {
            _hotkey = hk.Value.Text;
            Log.Info("лаунчер", "горячая клавиша " + hk.Value.Text);
            return;
        }
        int err = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
        Log.Warn("лаунчер", $"горячая клавиша {hk.Value.Text} не зарегистрирована: ошибка {err}");
        if (err == Native.ERROR_HOTKEY_ALREADY_REGISTERED)
            Notify.Toast("Лаунчер", $"{hk.Value.Text} занята другой программой — лаунчер открывается кнопкой «Поиск» в доке");
    }

    public List<AppGroup> Pinned() => _windows.Groups(Ordered()).Where(g => g.Pinned).ToList();

    public void OpenPinned(AppGroup g)
    {
        if (g.Windows.Count > 0) Activate(g.Windows[0].Hwnd);
        else LaunchDirect(g);
    }

    public LauncherConfig Config() => _cfg.Launcher;

    public void RaiseDock() { if (!_dock.HiddenForFullScreen) _dock.Raise(); }

    static void Activate(IntPtr hwnd)
    {
        if (Native.IsIconic(hwnd)) Native.ShowWindowAsync(hwnd, Native.SW_RESTORE);
        if (!Native.SetForegroundWindow(hwnd)) Log.Warn("окна", "SetForegroundWindow не удался");
    }

    /// <summary>Запасной запуск без панели задач: shell:AppsFolder\AppID или exe.</summary>
    static void LaunchDirect(AppGroup g) =>
        Open(g.Exe != null && !g.Exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ? g.Exe : @"shell:AppsFolder\" + g.AppId);

    static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { Log.Error("запуск", $"{target}: {e.Message}"); }
    }

    void Restart()
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return;
        Process.Start(new ProcessStartInfo(exe, $"--wait-pid {Environment.ProcessId}") { UseShellExecute = false });
        Exit("перезапуск");
    }

    // ---------- Выход и тесты

    public void Exit(string reason)
    {
        if (_exiting) return;
        _exiting = true;
        Log.Info("ядро", "выход: " + reason);
        try { _watcher?.Dispose(); _pinWatcher?.Dispose(); _vpn?.Close(); } catch { }
        try { _dock?.AppBar.Remove(); } catch (Exception e) { Log.Error("ядро", "appbar: " + e.Message); }
        TaskbarControl.Restore();
        Log.Flush();
        // Application.Exit закрывает окна, но процесс может остаться жить (замер 09.11: 3 мин без окон, панель видна). Тогда мьютекс
        // занят и новый запуск отвечает «уже запущена». К этому моменту панель возвращена и лог записан — завершаемся с кодом 0.
        // TerminateProcess, а не Environment.Exit: тот ждёт те же завершения. Код 0 — задача Планировщика не перезапускает.
        new Thread(() =>
        {
            Thread.Sleep(ExitGraceMs);
            Log.Info("ядро", "выход: процесс не завершился сам — завершаю");
            Log.Flush();
            Native.TerminateProcess(Native.GetCurrentProcess(), 0);
        }) { IsBackground = true }.Start();
        Application.Current.Exit();
    }

    const int ExitGraceMs = 1500;

    void CrashTest()
    {
        Log.Info("тест", $"исключение в колбэке таймера ({args.CrashTest}) через {args.CrashAfter} с");
        var t = _q.CreateTimer();
        t.IsRepeating = false;
        t.Interval = TimeSpan.FromSeconds(args.CrashAfter);
        if (args.CrashTest == "unguarded")
            t.Tick += (_, _) => // guard: намеренно, тест аварийного сценария
            {
                // Метка для measure-crash.ps1: отсчёт времени до панели — от этого момента.
                if (EventWaitHandle.TryOpenExisting(@"Local\lavender-shell-crash", out var ev)) { ev.Set(); ev.Dispose(); }
                throw new InvalidOperationException("тест: исключение мимо Guard");
            };
        else
            t.Tick += (_, _) => Guard.Run("тест", () => throw new InvalidOperationException("тест: исключение в Guard"));
        t.Start();
    }
}

/// <summary>
/// Последний прочитанный список кнопок панели задач — %LOCALAPPDATA%\lavender-shell\pins.txt:
/// док сразу показывает закреплённые при старте, до чтения панели.
/// </summary>
public static class PinsCache
{
    static readonly string FilePath = Path.Combine(Paths.Local, "pins.txt");

    public static List<TaskbarButton> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            return File.ReadAllLines(FilePath).Select(l => l.Split('\t')).Where(p => p.Length == 3)
                .Select(p => new TaskbarButton(p[0], p[1], p[2] == "1")).ToList();
        }
        catch (Exception e) { Log.Warn("закреплённые", "кэш не прочитан: " + e.Message); return []; }
    }

    public static void Save(List<TaskbarButton> buttons)
    {
        try
        {
            Directory.CreateDirectory(Paths.Local);
            File.WriteAllLines(FilePath, buttons.Select(b => $"{b.AppId}\t{b.Name}\t{(b.Pinned ? 1 : 0)}"));
        }
        catch (Exception e) { Log.Warn("закреплённые", "кэш не записан: " + e.Message); }
    }
}

/// <summary>Порядок закреплённых в доке (AppUserModelID по строке) — %LOCALAPPDATA%\lavender-shell\pin-order.txt.</summary>
public static class PinOrderFile
{
    static readonly string FilePath = Path.Combine(Paths.Local, "pin-order.txt");

    public static List<string> Load()
    {
        try { return File.Exists(FilePath) ? File.ReadAllLines(FilePath).Where(l => l.Length > 0).ToList() : []; }
        catch (Exception e) { Log.Warn("закреплённые", "порядок не прочитан: " + e.Message); return []; }
    }

    public static void Save(List<string> appIds)
    {
        try
        {
            Directory.CreateDirectory(Paths.Local);
            File.WriteAllLines(FilePath, appIds);
        }
        catch (Exception e) { Log.Warn("закреплённые", "порядок не записан: " + e.Message); }
    }
}

/// <summary>Сигнал скрипту замера: первый кадр показан (Local\lavender-shell-ready).</summary>
public static class Ready
{
    public static void Signal()
    {
        Log.Info("ядро", $"первый кадр: {Environment.TickCount64 - Startup.ProcessStartTick} мс от старта процесса");
        if (EventWaitHandle.TryOpenExisting(@"Local\lavender-shell-ready", out var ev)) { ev.Set(); ev.Dispose(); }
    }
}

public static class Startup
{
    /// <summary>Время старта процесса в шкале Environment.TickCount64.</summary>
    public static readonly long ProcessStartTick =
        Environment.TickCount64 - (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
}
