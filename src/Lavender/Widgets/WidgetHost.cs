using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lavender;

/// <summary>
/// Хозяин виджетов: данные, расписание запросов, таймеры и правило «не рисовать, пока рабочий стол перекрыт».
/// Shown = островок не закрыт окнами приложений, сеанс не заблокирован, экран не погас.
/// Пока не Shown: стоят таймеры монитора и посекундный тик помодоро, в XAML ничего не пишется; запросы погоды и календаря,
/// чей срок наступил, откладываются до открытия стола. Не останавливается: конец фазы помодоро (звук и уведомление).
/// Все колбэки — через Guard; таймеры — разовые или только пока виден, опроса нет.
/// </summary>
public sealed class WidgetHost : IIslandActions
{
    readonly DispatcherQueue _q;
    readonly Action<string> _exit;
    readonly Island _island;
    Tokens _t = null!;
    ShellConfig _cfg = new();
    string _modeLabel = "";
    bool _started;

    bool _covered, _locked, _displayOff;
    bool Shown => _started && !_covered && !_locked && !_displayOff;

    Func<bool> _internet = () => true;
    Vpn? _vpn;
    WeatherData? _weather;
    CalendarData? _calendar;
    int _calendars;
    Pomodoro _pomo = new();
    readonly FetchPlan _wPlan = new(), _cPlan = new();
    bool _wBusy, _cBusy, _offline;

    readonly DispatcherQueueTimer _sysmon, _pomoTick, _pomoEnd, _weatherT, _calendarT, _online, _stats;
    static readonly string PomoFile = Path.Combine(Paths.Local, "pomodoro.json");

    public WidgetHost(Action<string> exit, bool stats, bool offline)
    {
        _q = DispatcherQueue.GetForCurrentThread();
        _exit = exit;
        _offline = offline;
        _island = new Island(this);
        _island.Moved = () => Guard.Run("островок", () => Recheck?.Invoke());
        _sysmon = Timer("монитор", OnSysmon, repeating: true);
        _pomoTick = Timer("помодоро", RenderPomodoro, repeating: true);
        _pomoEnd = Timer("помодоро: конец фазы", OnPomodoroEnd);
        _weatherT = Timer("погода", () => Due(_wPlan, FetchWeather));
        _calendarT = Timer("календарь", () => Due(_cPlan, FetchCalendar));
        _online = Timer("сеть", OnOnline);
        _stats = Timer("статистика", () => Log.Info("островок", $"обновлений XAML {_island.Renders}, виден {Shown}"), repeating: true);
        if (stats) { _stats.Interval = TimeSpan.FromMinutes(1); _stats.Start(); }
    }

    /// <summary>Ядро пересчитывает перекрытие (окна приложений) — островок сменил размер.</summary>
    public Action? Recheck;
    public IntPtr Hwnd => _island.Hwnd;

    DispatcherQueueTimer Timer(string name, Action a, bool repeating = false)
    {
        var t = _q.CreateTimer();
        t.IsRepeating = repeating;
        t.Tick += (_, _) => Guard.Run(name, a);
        return t;
    }

    static void Arm(DispatcherQueueTimer t, TimeSpan after)
    {
        t.Stop();
        t.Interval = after < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : after;
        t.Start();
    }

    static async void RunAsync(string where, Func<Task> f)
    {
        try { await f(); }
        catch (Exception e) { Guard.Report(where, e); }
    }

    // ---------- Старт, режим, конфиг

    public void Start(Tokens t, ShellConfig cfg, WriteableBitmap? wall, string modeLabel, Func<bool> internet, Vpn? vpn)
    {
        _internet = internet;
        _vpn = vpn;
        if (_vpn != null) _vpn.Changed = () => Guard.Run("vpn", OnVpnChanged);
        _weather = Cache.Load("weather.json", DataJson.Default.WeatherData);
        _calendar = Cache.Load("calendar.json", DataJson.Default.CalendarData);
        _wPlan.LastSuccess = _wPlan.LastAttempt = _weather?.Updated;
        _cPlan.LastSuccess = _cPlan.LastAttempt = _calendar?.Updated;
        LoadPomodoro(cfg.Pomodoro);
        _started = _wasShown = true;
        Apply(t, cfg, wall, modeLabel);
        if (_vpn?.On == true && _vpn.Country.Length == 0) RunAsync("vpn: страна", _vpn.LookupCountry);
    }

    /// <summary>Смена режима, обоев или конфига: перестроить островок по токенам и показать всё.</summary>
    public void Apply(Tokens t, ShellConfig cfg, WriteableBitmap? wall, string modeLabel)
    {
        bool cityChanged = _weather != null && _weather.City != cfg.Weather.City;
        _t = t;
        _cfg = cfg;
        _modeLabel = modeLabel;
        _wPlan.Interval = TimeSpan.FromSeconds(t.Num("refresh.weather"));
        _cPlan.Interval = TimeSpan.FromSeconds(t.Num("refresh.calendar"));
        _calendars = Guard.Run("календарь", () => CalendarSource.Count(cfg.Calendar.CredentialPrefix), 0);
        _island.Apply(t, wall, cfg.Widgets);
        Recheck?.Invoke();
        RenderAll();
        if (cityChanged) _wPlan.LastAttempt = null;
        Schedule(_wPlan, _weatherT);
        Schedule(_cPlan, _calendarT);
        ArmPomodoro();
    }

    public void SetMode(string label) { _modeLabel = label; if (Shown) RenderBattery(); }

    public void Layout() { _island.Layout(); Recheck?.Invoke(); }

    // ---------- Видимость

    /// <summary>
    /// Окна приложений изменились: рамки видимых окон — закрыт ли островок целиком.
    /// Рабочий стол поднят (Win+D) — островок над ним и виден, окна под столом не в счёт.
    /// </summary>
    public void OnWindows(List<Box> windows, IntPtr foreground)
    {
        if (!_started) return;
        bool overDesktop = _island.FollowDesktop(foreground);
        SetCovered(!overDesktop && Coverage.Covered(_island.Rect, windows));
    }

    public void OnLock(bool locked) { _locked = locked; Changed("сеанс " + (locked ? "заблокирован" : "разблокирован")); }
    public void OnDisplay(bool off) { if (_displayOff == off) return; _displayOff = off; Changed(off ? "экран погас" : "экран включился"); }

    void SetCovered(bool covered)
    {
        if (_covered == covered) return;
        _covered = covered;
        Changed(covered ? "перекрыт" : "открыт");
    }

    bool _wasShown;

    void Changed(string why)
    {
        bool shown = Shown;
        if (shown == _wasShown) return;
        _wasShown = shown;
        Log.Info("островок", $"{why} — {(shown ? "рисую" : "не рисую")}");
        if (!shown) { _sysmon.Stop(); _pomoTick.Stop(); return; }
        RenderAll();
        ArmPomodoro();
        // Срок запроса наступил, пока стол был закрыт, — один запрос сейчас.
        if (_wPlan.Pending) Due(_wPlan, FetchWeather);
        if (_cPlan.Pending) Due(_cPlan, FetchCalendar);
    }

    void RenderAll()
    {
        if (!Shown) return;
        var now = DateTime.Now;
        _island.SetClock(now);
        RenderWeather();
        OnSysmon();
        RenderCalendar();
        RenderPomodoro();
        _sysmon.Stop();
        if (_cfg.Widgets.Has("sysmon")) { _sysmon.Interval = TimeSpan.FromSeconds(_t.Num("refresh.sysmon")); _sysmon.Start(); }
    }

    // ---------- Время, питание, сеть, сон

    public void OnMinute()
    {
        if (!Shown) return;
        var now = DateTime.Now;
        _island.SetClock(now);
        RenderVpn();
        // Подписи «сегодня/завтра», «сейчас», прошедшие события — раз в минуту.
        RenderCalendar();
    }

    public void OnPower() { if (Shown) RenderBattery(); }

    public void OnResume()
    {
        Log.Info("островок", "пробуждение");
        CatchUpPomodoro();
        Schedule(_wPlan, _weatherT);
        Schedule(_cPlan, _calendarT);
        RenderAll();
    }

    /// <summary>Связность сети сменилась: появился интернет — один запрос догоняющих данных (склейка 5 с).</summary>
    public void OnNetwork()
    {
        if (_internet()) Arm(_online, TimeSpan.FromSeconds(5));
        _vpn?.Refresh();
    }

    void OnOnline()
    {
        var now = DateTimeOffset.Now;
        if (_wPlan.CatchUp(now)) Due(_wPlan, FetchWeather);
        if (_cPlan.CatchUp(now)) Due(_cPlan, FetchCalendar);
        if (_vpn?.On == true) RunAsync("vpn: страна", _vpn.LookupCountry);
    }

    // ---------- Запросы

    void Schedule(FetchPlan plan, DispatcherQueueTimer timer) => Arm(timer, plan.Wait(DateTimeOffset.Now));

    /// <summary>Срок запроса: под окнами или без сети — отложить (Pending), иначе запросить.</summary>
    void Due(FetchPlan plan, Action fetch)
    {
        if (!Shown || _offline || !_internet()) { plan.Pending = true; return; }
        plan.Pending = false;
        fetch();
    }

    void FetchWeather()
    {
        if (_wBusy || !_cfg.Widgets.Has("weather")) return;
        _wBusy = true;
        _wPlan.LastAttempt = DateTimeOffset.Now;
        RunAsync("погода", async () =>
        {
            try
            {
                var w = await WeatherSource.Load(_cfg.Weather.City, _weather);
                _weather = w;
                _wPlan.LastSuccess = w.Updated;
                Cache.Save("weather.json", w, DataJson.Default.WeatherData);
                Log.Info("погода", $"{w.City}: {Weather.Degrees(w.Temp)}, код {w.Code}");
            }
            catch (Exception e) { Log.Warn("погода", "не обновлена: " + e.GetType().Name); }
            finally
            {
                _wBusy = false;
                Schedule(_wPlan, _weatherT);
                if (Shown) RenderWeather();
            }
        });
    }

    void FetchCalendar()
    {
        if (_cBusy || !_cfg.Widgets.Has("calendar")) return;
        _calendars = Guard.Run("календарь", () => CalendarSource.Count(_cfg.Calendar.CredentialPrefix), 0);
        if (_calendars == 0) { Schedule(_cPlan, _calendarT); return; }
        _cBusy = true;
        _cPlan.LastAttempt = DateTimeOffset.Now;
        RunAsync("календарь", async () =>
        {
            try
            {
                var c = await CalendarSource.Load(_cfg.Calendar.CredentialPrefix, _cfg.Calendar.Days);
                _calendar = c;
                _cPlan.LastSuccess = c.Updated;
                Cache.Save("calendar.json", c, DataJson.Default.CalendarData);
            }
            catch (Exception e) { Log.Warn("календарь", "не обновлён: " + e.GetType().Name); }
            finally
            {
                _cBusy = false;
                Schedule(_cPlan, _calendarT);
                if (Shown) RenderCalendar();
            }
        });
    }

    /// <summary>
    /// Подпись «обновлено …», если данные не свежие: последняя попытка не удалась, запрос отложен из-за сети или данным больше
    /// двух интервалов. Запрос, отложенный только потому, что стол был закрыт, идёт сразу при открытии — без подписи.
    /// </summary>
    string? Stale(FetchPlan plan, DateTimeOffset? updated)
    {
        if (updated is not { } u) return null;
        bool old = DateTimeOffset.Now - u > plan.Interval * 2;
        bool noNet = plan.Pending && (_offline || !_internet());
        return plan.LastFailed || noNet || old ? Ru.Updated(u, DateTime.Now) : null;
    }

    // ---------- Отрисовка

    void RenderWeather() => _island.SetWeather(_weather, Stale(_wPlan, _weather?.Updated));

    void OnSysmon()
    {
        if (!Shown || !_cfg.Widgets.Has("sysmon")) return;
        _island.SetCpu(SysInfo.Cpu(), Environment.ProcessorCount);
        var (used, total) = SysInfo.Memory();
        _island.SetRam(used, total);
        RenderVpn();
        RenderBattery();
    }

    void RenderVpn()
    {
        if (_vpn == null) return;
        _island.SetVpn(_vpn.On, DateTimeOffset.Now - _vpn.Since, _vpn.Country);
    }

    void RenderBattery() => _island.SetBattery(SysInfo.Power(), _modeLabel);

    void OnVpnChanged()
    {
        if (_vpn?.On == true && _vpn.Country.Length == 0 && _internet() && !_offline) RunAsync("vpn: страна", _vpn.LookupCountry);
        if (Shown) RenderVpn();
    }

    void RenderCalendar()
    {
        if (!_cfg.Widgets.Has("calendar")) return;
        var now = DateTime.Now;
        if (_calendars == 0 && _calendar == null)
        {
            _island.SetCalendar([], "", "Не подключён. Адрес iCal — scripts\\set-calendar.ps1", now);
            return;
        }
        var nowOff = DateTimeOffset.Now;
        var upcoming = (_calendar?.Events ?? []).Where(e => e.End > nowOff).Take(3).ToList();
        int today = (_calendar?.Events ?? []).Count(e => e.End > nowOff && e.Start.ToLocalTime().Date <= now.Date);
        var side = Stale(_cPlan, _calendar?.Updated) ?? (today > 0 ? Ru.Plural(today, "событие", "события", "событий") : "сегодня свободно");
        _island.SetCalendar(upcoming, side, upcoming.Count == 0 ? (_calendar == null ? "Загрузка…" : "Ближайших событий нет") : null, now);
    }

    // ---------- Помодоро

    void LoadPomodoro(PomodoroConfig? c = null)
    {
        try { if (File.Exists(PomoFile)) _pomo = Pomodoro.Parse(File.ReadAllText(PomoFile)); }
        catch (Exception e) { Log.Warn("помодоро", "состояние не прочитано: " + e.GetType().Name); _pomo = new Pomodoro(); }
        var done = _pomo.CatchUp(DateTimeOffset.Now, c ?? _cfg.Pomodoro);
        if (done.Count > 0) { Log.Info("помодоро", $"пока оболочка не работала, закончилось фаз: {done.Count}"); SavePomodoro(); }
    }

    void SavePomodoro()
    {
        try
        {
            Directory.CreateDirectory(Paths.Local);
            File.WriteAllText(PomoFile, _pomo.Serialize());
        }
        catch (Exception e) { Log.Warn("помодоро", "состояние не записано: " + e.GetType().Name); }
    }

    void CatchUpPomodoro()
    {
        var done = _pomo.CatchUp(DateTimeOffset.Now, _cfg.Pomodoro);
        if (done.Count == 0) return;
        SavePomodoro();
        // Звук и уведомление — только за последнюю фазу (после сна их могло кончиться несколько).
        Announce(done[^1]);
        ArmPomodoro();
    }

    /// <summary>Разовый таймер на конец фазы (идёт всегда) и тик отображения (только пока виден).</summary>
    void ArmPomodoro()
    {
        _pomoEnd.Stop();
        _pomoTick.Stop();
        if (!_cfg.Widgets.Has("pomodoro")) return;
        if (_pomo.Running && _pomo.EndsAt is { } end) Arm(_pomoEnd, end - DateTimeOffset.Now + TimeSpan.FromMilliseconds(30));
        if (Shown && _pomo.Running)
        {
            _pomoTick.Interval = TimeSpan.FromSeconds(_t.Num("refresh.pomodoroTick"));
            _pomoTick.Start();
        }
        RenderPomodoro();
    }

    void OnPomodoroEnd() => CatchUpPomodoro();

    void Announce(PomoPhase ended)
    {
        var c = _cfg.Pomodoro;
        var (title, text) = ended switch
        {
            PomoPhase.Focus => ("Фокус окончен", _pomo.Phase == PomoPhase.Long ? $"Длинный перерыв {c.Long} мин" : $"Перерыв {c.Short} мин"),
            _ => ("Перерыв окончен", $"Фокус {c.Focus} мин · {_pomo.Cycle} из {c.Cycles}"),
        };
        Log.Info("помодоро", $"{title}: {text}");
        Notify.Sound(ended == PomoPhase.Focus ? "pomodoro-two-tone" : "pomodoro-bell");
        Notify.Toast(title, text);
    }

    void RenderPomodoro()
    {
        if (!Shown) return;
        _island.SetPomodoro(_pomo, _cfg.Pomodoro, DateTimeOffset.Now, _t.Num("refresh.pomodoroTick") >= 60);
    }

    public void PomodoroToggle()
    {
        var now = DateTimeOffset.Now;
        if (_pomo.Running) _pomo.Pause(now, _cfg.Pomodoro);
        else
        {
            if (_pomo.Phase == PomoPhase.Focus && _pomo.Remaining < 0) Notify.Sound("pomodoro-bell");
            _pomo.Start(now, _cfg.Pomodoro);
        }
        SavePomodoro();
        ArmPomodoro();
    }

    public void PomodoroReset() { _pomo.Reset(); SavePomodoro(); ArmPomodoro(); }

    public void PomodoroSkip() { _pomo.Skip(DateTimeOffset.Now, _cfg.Pomodoro); SavePomodoro(); ArmPomodoro(); }

    public void Close(string reason) => _exit(reason);
}
