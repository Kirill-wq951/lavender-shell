using System.Text.Json;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;

namespace Lavender;

/// <summary>Что островок просит у хозяина виджетов.</summary>
public interface IIslandActions
{
    void PomodoroToggle();
    void PomodoroReset();
    void PomodoroSkip();
    void Close(string reason);
}

/// <summary>
/// Островок виджетов по моку (ref-1, ref-2): одно окно справа вверху основного дисплея, всегда под всеми окнами
/// (WM_WINDOWPOSCHANGING → HWND_BOTTOM). Карточки: часы + погода; ЦП · ОЗУ · VPN; батарея; календарь · помодоро.
/// Full — кусок размытых обоев за каждой карточкой (тот же буфер, что у дока), Eco — сплошная заливка.
/// Островок только рисует: что и когда показывать (в том числе «не рисовать под окнами»), решает WidgetHost.
/// Каждая запись в XAML — через Set*, счётчик Renders для замера.
/// </summary>
public sealed class Island
{
    readonly IIslandActions _actions;
    readonly Window _win;
    readonly AppWindow _app;
    public IntPtr Hwnd { get; }

    Tokens _t = null!;
    double _s = 1;
    Native.RECT _mon;
    WriteableBitmap? _wall;
    WidgetsConfig _w = new();
    StackPanel _root = null!;
    readonly List<(FrameworkElement Card, CompositeTransform Tr)> _walls = [];
    int _height;

    /// <summary>Записей в XAML с запуска — для --stats (под окнами должно быть 0).</summary>
    public long Renders { get; private set; }

    public Island(IIslandActions actions)
    {
        _actions = actions;
        (_win, _app, Hwnd) = Ui.NewWindow(topmost: false);
        _app.Closing += (_, e) => Guard.Run("закрытие островка", () => { e.Cancel = true; _actions.Close("окно островка закрыто извне"); });
        WindowHook.Attach(Hwnd, OnWindowMessage);
    }

    double D(string p) => _t.Num(p);

    unsafe bool OnWindowMessage(int msg, IntPtr w, IntPtr l)
    {
        if (msg == Native.WM_WINDOWPOSCHANGING)
        {
            // Всегда под всеми окнами: Windows не поднимет островок ни кликом, ни Alt+Tab.
            // Исключение — «Показать рабочий стол» (Win+D): тогда островок над поднятым рабочим столом (RaiseOverDesktop).
            var pos = (Native.WINDOWPOS*)l;
            pos->InsertAfter = _overDesktop ? Native.HWND_TOPMOST : Native.HWND_BOTTOM;
            pos->Flags &= ~Native.SWP_NOZORDER;
            return false;
        }
        if (msg == Native.WM_DPICHANGED) { Layout(); return true; }
        return false;
    }

    // ---------- Построение

    public void Apply(Tokens t, WriteableBitmap? wall, WidgetsConfig w)
    {
        _t = t;
        _wall = wall;
        _w = w;
        (_mon, _s) = Native.PrimaryMonitor();
        Build();
        Layout();
        // Как у дока: WinUI начинает рисовать окно после AppWindow.Show (ShowWindow в обход — окно пустое).
        _app.Show(false);
        Native.SetWindowPos(Hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    void Build()
    {
        _walls.Clear();
        _root = new StackPanel
        {
            Width = D("size.islandWidth"), Spacing = D("space.gap"),
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            RequestedTheme = ElementTheme.Dark,
        };
        _root.LayoutUpdated += (_, _) => Guard.Run("раскладка островка", OnLayoutUpdated);
        if (_w.Has("clock") || _w.Has("weather")) _root.Children.Add(ClockCard());
        if (_w.Has("sysmon"))
        {
            _root.Children.Add(Columns(3, Tile("cpu", "ЦП", out _cpuVal, out _cpuSub, out _cpuDots),
                Tile("stack-2", "ОЗУ", out _ramVal, out _ramSub, out _ramDots),
                Tile("world", "VPN", out _vpnVal, out _vpnSub, out _vpnDots)));
            _root.Children.Add(BatteryCard());
        }
        var bottom = new List<FrameworkElement>();
        if (_w.Has("calendar")) bottom.Add(CalendarCard());
        if (_w.Has("pomodoro")) bottom.Add(PomodoroCard());
        if (bottom.Count > 0) _root.Children.Add(Columns(bottom.Count, [.. bottom]));
        _win.Content = new Grid { Children = { _root } };
    }

    Grid Columns(int n, params FrameworkElement[] items)
    {
        var g = new Grid { ColumnSpacing = D("space.gap") };
        for (int i = 0; i < n; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < items.Length; i++) { Grid.SetColumn(items[i], i); g.Children.Add(items[i]); }
        return g;
    }

    /// <summary>Карточка (.panel): подложка — обои или заливка, рамка stroke, наведение — strokeHover.</summary>
    Grid Card(UIElement content, Thickness pad)
    {
        var radius = new CornerRadius(D("radius.card"));
        var stroke = Ui.Brush(_t, "color.stroke");
        var strokeHover = Ui.Brush(_t, "color.strokeHover");
        var surface = new Border { CornerRadius = radius, BorderThickness = new Thickness(1), BorderBrush = stroke, Background = Ui.Brush(_t, "color.surface") };
        var card = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        if (_wall != null)
        {
            var tr = new CompositeTransform { ScaleX = WallBlur.Scale / _s, ScaleY = WallBlur.Scale / _s };
            var brush = new ImageBrush { ImageSource = _wall, Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, Transform = tr };
            card.Children.Add(new Border { CornerRadius = radius, Background = brush });
            _walls.Add((card, tr));
        }
        card.Children.Add(surface);
        if (content is FrameworkElement fe) fe.Margin = pad;
        card.Children.Add(content);
        card.PointerEntered += (_, _) => Guard.Run("наведение", () => surface.BorderBrush = strokeHover);
        card.PointerExited += (_, _) => Guard.Run("наведение", () => surface.BorderBrush = stroke);
        return card;
    }

    Thickness Pad => new(D("space.cardPadX"), D("space.cardPadY"), D("space.cardPadX"), D("space.cardPadY"));

    /// <summary>Заголовок карточки: иконка, название, справа — подпись (.head .side).</summary>
    Grid Head(string icon, string title, out StackPanel side)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Ui.Icon(icon, D("icon.head"), Ui.Brush(_t, "color.accent")));
        var label = Ui.Label(title, Ui.Text, D("fontSize.head"), Ui.Brush(_t, "color.head"));
        label.FontWeight = new Windows.UI.Text.FontWeight((ushort)D("font.weightMedium"));
        left.Children.Add(label);
        side = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(side, 1);
        g.Children.Add(left);
        g.Children.Add(side);
        return g;
    }

    TextBlock Caption(string brush = "color.text3", double size = 0) =>
        new() { FontFamily = Ui.Text, FontSize = size > 0 ? size : D("fontSize.caption"), Foreground = Ui.Brush(_t, brush),
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };

    /// <summary>Число точками глифов часов; размер — токены clock.{kind}Pitch / clock.{kind}Dot (высота = 13 × шаг).</summary>
    DotText Number(string kind)
    {
        _glyphs ??= ClockGlyphs.Load();
        return new DotText(_glyphs, Ui.Brush(_t, "color.text"), D($"clock.{kind}Pitch"), D($"clock.{kind}Dot"), "—");
    }

    // ---------- Часы и погода

    Microsoft.UI.Xaml.Shapes.Path? _clockDots;
    TextBlock? _date, _wDesc, _wSub, _wUpdated;
    DotText? _wTemp;
    Border? _wIcon;
    string _clockText = "";

    Grid ClockCard()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (_w.Has("clock"))
        {
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _glyphs ??= ClockGlyphs.Load();
            var (cw, ch) = _glyphs.Size(D("clock.pitch"));
            _clockDots = new Microsoft.UI.Xaml.Shapes.Path { Fill = Ui.Brush(_t, "color.text"), HorizontalAlignment = HorizontalAlignment.Left, Width = cw, Height = ch };
            _clockText = "";
            left.Children.Add(_clockDots);
            _date = new TextBlock
            {
                FontFamily = Ui.Mono, FontSize = D("fontSize.caption"), Foreground = Ui.Brush(_t, "color.text2"), Margin = new Thickness(0, 16, 0, 0),
                CharacterSpacing = (int)Math.Round(D("tracking.date") / D("fontSize.caption") * 1000),
            };
            left.Children.Add(_date);
            g.Children.Add(left);
        }
        if (_w.Has("weather"))
        {
            var box = new StackPanel { Width = 158 - 28 };
            var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            _wIcon = new Border { VerticalAlignment = VerticalAlignment.Center };
            _wTemp = Number("weather");
            top.Children.Add(_wIcon);
            top.Children.Add(_wTemp.Root);
            box.Children.Add(top);
            _wDesc = Caption("color.text2", D("fontSize.head"));
            _wDesc.Margin = new Thickness(0, 8, 0, 0);
            _wSub = Caption();
            _wSub.Margin = new Thickness(0, 2, 0, 0);
            _wUpdated = Caption();
            _wUpdated.Visibility = Visibility.Collapsed;
            box.Children.Add(_wDesc);
            box.Children.Add(_wSub);
            box.Children.Add(_wUpdated);
            var inner = new Border
            {
                Child = box, Padding = new Thickness(14, 13, 14, 13), Background = Ui.Brush(_t, "color.surfaceInner"),
                BorderBrush = Ui.Brush(_t, "color.stroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(D("radius.inner")),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(inner, "Погода: Open-Meteo.com (CC BY 4.0)");
            Grid.SetColumn(inner, 1);
            g.Children.Add(inner);
        }
        var card = Card(g, new Thickness(26, 24, 22, 22));
        return card;
    }

    static ClockGlyphs? _glyphs;

    public void SetClock(DateTime now)
    {
        var text = now.ToString("HH:mm");
        if (_clockDots != null && text != _clockText)
        {
            _clockText = text;
            _glyphs ??= ClockGlyphs.Load();
            _clockDots.Data = _glyphs.Geometry(text, D("clock.pitch"), D("clock.dot"));
            Renders++;
        }
        if (_date != null) Set(_date, Ru.ClockDate(now));
    }

    public void SetWeather(WeatherData? w, string? updated)
    {
        if (_wTemp == null) return;
        if (w == null)
        {
            Set(_wTemp, "—");
            Set(_wDesc!, "нет данных");
            Set(_wSub!, "");
        }
        else
        {
            var (icon, text) = Weather.Describe(w.Code, w.IsDay);
            if (_wIcon!.Tag as string != icon)
            {
                _wIcon.Tag = icon;
                _wIcon.Child = Ui.Icon(icon, 26, Ui.Brush(_t, "color.accent"));
                Renders++;
            }
            Set(_wTemp, Weather.Degrees(w.Temp));
            Set(_wDesc!, text);
            Set(_wSub!, $"ощущается {Weather.Degrees(w.Feels)} · {w.Humidity}%");
        }
        Show(_wUpdated!, updated);
    }

    // ---------- Системный монитор

    TextBlock? _cpuSub, _ramSub, _vpnSub, _batMeta, _batSide;
    DotText? _cpuVal, _ramVal, _vpnVal, _batVal;
    DotRow? _cpuDots, _ramDots, _vpnDots, _batDots;
    Ellipse? _batLive;

    Grid Tile(string icon, string title, out DotText? val, out TextBlock? sub, out DotRow? dots)
    {
        var p = new StackPanel();
        p.Children.Add(Head(icon, title, out _));
        val = Number("metric");
        val.Root.Margin = new Thickness(0, 12, 0, 6);
        sub = Caption();
        sub.Margin = new Thickness(0, 0, 0, 12);
        dots = new DotRow(_t, (int)D("dots.metricCount"), 1, D("dots.gap"));
        p.Children.Add(val.Root);
        p.Children.Add(sub);
        p.Children.Add(dots.Root);
        return Card(p, new Thickness(16, 15, 16, 16));
    }

    Grid BatteryCard()
    {
        var p = new StackPanel();
        var head = Head("battery", "Батарея", out var side);
        _batLive = new Ellipse { Width = 6, Height = 6, Fill = Ui.Brush(_t, "color.ok"), VerticalAlignment = VerticalAlignment.Center };
        _batSide = Caption();
        side.Children.Add(_batLive);
        side.Children.Add(_batSide);
        p.Children.Add(head);
        var top = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        _batVal = Number("battery");
        _batVal.Root.VerticalAlignment = VerticalAlignment.Bottom;
        _batMeta = Caption("color.text2", D("fontSize.head"));
        _batMeta.HorizontalAlignment = HorizontalAlignment.Right;
        _batMeta.VerticalAlignment = VerticalAlignment.Bottom;
        top.Children.Add(_batVal.Root);
        top.Children.Add(_batMeta);
        p.Children.Add(top);
        int count = (int)D("dots.batteryCount"), cols = (int)D("dots.batteryColumns");
        _batDots = new DotRow(_t, cols, count / cols, D("dots.batteryGap"));
        _batDots.Root.Margin = new Thickness(0, 14, 0, 0);
        p.Children.Add(_batDots.Root);
        return Card(p, Pad);
    }

    public void SetCpu(double load, int threads)
    {
        if (_cpuVal == null) return;
        Set(_cpuVal, $"{Math.Round(load * 100)}%");
        Set(_cpuSub!, Ru.Plural(threads, "поток", "потока", "потоков"));
        Dots(_cpuDots!, (int)Math.Round(load * 10));
    }

    public void SetRam(double used, double total)
    {
        if (_ramVal == null) return;
        double k = total > 0 ? used / total : 0;
        Set(_ramVal, $"{Math.Round(k * 100)}%");
        Set(_ramSub!, $"{Ru.Num(used)} из {Math.Round(total)} ГБ");
        Dots(_ramDots!, (int)Math.Round(k * 10));
    }

    public void SetVpn(bool on, TimeSpan elapsed, string country)
    {
        if (_vpnVal == null) return;
        Set(_vpnVal, on ? $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}" : "—");
        Set(_vpnSub!, on ? (country.Length > 0 ? Vpn.CountryName(country) : "подключён") : "не подключён");
        Dots(_vpnDots!, on ? 10 : 0);
    }

    public void SetBattery(SysInfo.Battery b, string mode)
    {
        if (_batVal == null) return;
        Set(_batSide!, mode);
        if (!b.Present)
        {
            Set(_batVal, "—");
            Set(_batMeta!, "нет батареи");
            Dots(_batDots!, 0);
            return;
        }
        Set(_batVal, b.Percent + "%");
        string watts = b.Watts is double w ? $"{Ru.Num(w)} Вт" : "";
        // «от сети» уже в подписи справа сверху — здесь состояние заряда.
        string meta = b.Charging ? "заряжается" : b.Ac ? (b.Percent >= 95 ? "заряжено" : "не заряжается")
            : b.Left is TimeSpan left ? "осталось ≈ " + Ru.Duration(left) : "";
        Set(_batMeta!, string.Join(" · ", new[] { meta, watts }.Where(s => s.Length > 0)));
        Dots(_batDots!, b.Percent);
    }

    // ---------- Календарь

    StackPanel? _events, _calSide;
    TextBlock? _calSideText;

    Grid CalendarCard()
    {
        var p = new StackPanel();
        p.Children.Add(Head("calendar", "Календарь", out var side));
        _calSide = side;
        _calSideText = Caption();
        side.Children.Add(_calSideText);
        _events = new StackPanel();
        p.Children.Add(_events);
        return Card(p, Pad);
    }

    string _eventsKey = "";

    /// <summary>События (уже отобранные и отсортированные) или подпись вместо них (не подключён, нет событий).</summary>
    public void SetCalendar(IReadOnlyList<CalEventData> events, string side, string? empty, DateTime now)
    {
        if (_events == null) return;
        Set(_calSideText!, side);
        var key = empty ?? string.Join("|", events.Select(e => $"{e.Title}{e.Start:O}{e.AllDay}{e.Start <= DateTimeOffset.Now}")) + now.Date.ToString("d");
        if (key == _eventsKey) return;
        _eventsKey = key;
        Renders++;
        _events.Children.Clear();
        if (empty != null)
        {
            var t = Caption("color.text3", D("fontSize.body"));
            t.Text = empty;
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 16, 0, 0);
            _events.Children.Add(t);
            return;
        }
        foreach (var e in events)
        {
            var row = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 16, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var start = e.Start.ToLocalTime().DateTime;
            var time = new TextBlock
            {
                Text = e.AllDay ? "--:--" : start.ToString("HH:mm"), FontFamily = Ui.Mono, FontSize = D("fontSize.eventTime"),
                FontWeight = new Windows.UI.Text.FontWeight((ushort)D("font.weightMedium")), Foreground = Ui.Brush(_t, "color.accent"),
                Margin = new Thickness(0, 1, 0, 0),
            };
            var text = new StackPanel();
            var title = Caption("color.text", D("fontSize.body"));
            title.Text = e.Title;
            title.FontWeight = new Windows.UI.Text.FontWeight((ushort)D("font.weightMedium"));
            var sub = Caption();
            sub.Margin = new Thickness(0, 3, 0, 0);
            // Идёт сейчас — «сейчас», на весь день — «весь день».
            var day = e.Start <= DateTimeOffset.Now && !e.AllDay ? "сейчас, до " + e.End.ToLocalTime().ToString("HH:mm") : Ru.Day(start, now);
            sub.Text = e.AllDay ? $"{Ru.Day(start < now.Date ? now.Date : start, now)} · весь день" : day;
            text.Children.Add(title);
            text.Children.Add(sub);
            Grid.SetColumn(text, 1);
            row.Children.Add(time);
            row.Children.Add(text);
            _events.Children.Add(row);
        }
    }

    // ---------- Помодоро

    DotText? _pomoTime;
    TextBlock? _pomoUnit, _pomoState, _pomoSide, _pomoMainText;
    DotRow? _pomoDots;
    Border? _pomoMainIcon;

    Grid PomodoroCard()
    {
        var p = new StackPanel();
        p.Children.Add(Head("hourglass-high", "Помодоро", out var side));
        _pomoSide = Caption();
        side.Children.Add(_pomoSide);
        // Время — точечными цифрами часов (clock-glyphs): «5» у Pixelify Sans читается как «S» (замечание владельца 01.11).
        _glyphs ??= ClockGlyphs.Load();
        _pomoTime = Number("pomodoro");
        _pomoTime.Root.VerticalAlignment = VerticalAlignment.Bottom;
        _pomoUnit = Caption("color.text2", D("fontSize.head"));
        _pomoUnit.Text = "мин";
        _pomoUnit.VerticalAlignment = VerticalAlignment.Bottom;
        _pomoUnit.Visibility = Visibility.Collapsed;
        p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 14, 0, 0), Children = { _pomoTime.Root, _pomoUnit } });
        _pomoDots = new DotRow(_t, (int)D("dots.pomodoroCount"), 1, D("dots.pomodoroGap"));
        _pomoDots.Root.Margin = new Thickness(0, 12, 0, 0);
        p.Children.Add(_pomoDots.Root);
        _pomoState = Caption();
        _pomoState.Margin = new Thickness(0, 8, 0, 0);
        p.Children.Add(_pomoState);
        var ctl = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 12, 0, 0) };
        _pomoMainIcon = new Border();
        _pomoMainText = Ui.Label("", Ui.Text, D("fontSize.button"), Ui.Brush(_t, "color.accentInk"));
        var main = Button(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _pomoMainIcon, _pomoMainText } }, primary: true);
        main.Tapped += (_, _) => Guard.Run("помодоро", _actions.PomodoroToggle);
        var reset = Button(Ui.Icon("refresh", D("icon.button"), Ui.Brush(_t, "color.accent")));
        reset.Tapped += (_, _) => Guard.Run("помодоро: сброс", _actions.PomodoroReset);
        ToolTipService.SetToolTip(reset, "Сбросить");
        var skip = Button(Ui.Icon("player-skip-forward", D("icon.button"), Ui.Brush(_t, "color.accent")));
        skip.Tapped += (_, _) => Guard.Run("помодоро: пропустить", _actions.PomodoroSkip);
        ToolTipService.SetToolTip(skip, "Пропустить фазу");
        ctl.Children.Add(main);
        ctl.Children.Add(reset);
        ctl.Children.Add(skip);
        p.Children.Add(ctl);
        return Card(p, Pad);
    }

    /// <summary>Кнопка (.btn): 32 DIP, поля 11, скругление radius.button; основная — акцентная заливка.</summary>
    Grid Button(UIElement content, bool primary = false)
    {
        double h = D("size.button");
        var stroke = Ui.Brush(_t, "color.stroke");
        var hover = Ui.Brush(_t, "color.strokeHover");
        var b = new Border
        {
            CornerRadius = new CornerRadius(D("radius.button")), BorderThickness = new Thickness(1),
            BorderBrush = primary ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : stroke,
            Background = Ui.Brush(_t, primary ? "color.accent" : "color.surfaceInner"),
        };
        if (content is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; fe.HorizontalAlignment = HorizontalAlignment.Center; fe.Margin = new Thickness(11, 0, 11, 0); }
        var g = new Grid { Height = h, MinWidth = h, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { b, content } };
        if (!primary)
        {
            g.PointerEntered += (_, _) => Guard.Run("наведение", () => b.BorderBrush = hover);
            g.PointerExited += (_, _) => Guard.Run("наведение", () => b.BorderBrush = stroke);
        }
        return g;
    }

    /// <summary>Помодоро: время (Eco — минуты), прогресс, состояние, кнопка старт/пауза.</summary>
    public void SetPomodoro(Pomodoro p, PomodoroConfig c, DateTimeOffset now, bool minutesOnly)
    {
        if (_pomoTime == null) return;
        var left = p.Left(now, c);
        int secs = (int)Math.Ceiling(left.TotalSeconds);
        // Eco — раз в минуту и без секунд: «24 мин» (точками только «24»).
        bool minutes = minutesOnly && p.Running;
        var text = minutes ? $"{(secs + 59) / 60}" : $"{secs / 60:00}:{secs % 60:00}";
        Set(_pomoTime, text);
        Show(_pomoUnit!, minutes ? "мин" : null);
        Dots(_pomoDots!, (int)Math.Floor(p.Progress(now, c) * D("dots.pomodoroCount")));
        Set(_pomoSide!, $"{p.Cycle} из {c.Cycles}");
        string phase = p.Phase switch { PomoPhase.Focus => "фокус", PomoPhase.Short => "перерыв", _ => "длинный перерыв" };
        string next = p.Phase == PomoPhase.Focus ? (p.Cycle >= c.Cycles ? "до длинного перерыва" : "до перерыва") : "до фокуса";
        Set(_pomoState!, p.Running ? $"{phase} · {next}" : $"{phase} · пауза");
        string icon = p.Running ? "player-pause-filled" : "player-play-filled";
        if (_pomoMainIcon!.Tag as string != icon)
        {
            _pomoMainIcon.Tag = icon;
            _pomoMainIcon.Child = Ui.Icon(icon, D("icon.button"), Ui.Brush(_t, "color.accentInk"));
            Renders++;
        }
        Set(_pomoMainText!, p.Running ? "Пауза" : "Старт");
    }

    // ---------- Запись в XAML только при изменении

    void Set(TextBlock t, string text)
    {
        if (t.Text == text) return;
        t.Text = text;
        Renders++;
    }

    void Set(DotText d, string text) { if (d.Set(text)) Renders++; }

    void Show(TextBlock t, string? text)
    {
        var v = text != null ? Visibility.Visible : Visibility.Collapsed;
        if (t.Visibility != v) { t.Visibility = v; Renders++; }
        if (text != null) Set(t, text);
    }

    void Dots(DotRow d, int on) { if (d.Set(on)) Renders++; }

    // ---------- Окно

    /// <summary>Прямоугольник островка на экране (физические пиксели) — для расчёта перекрытия.</summary>
    public Box Rect { get; private set; }

    /// <summary>Справа вверху основного дисплея, отступ space.screenEdge.</summary>
    public void Layout()
    {
        if (_t == null) return;
        (_mon, _s) = Native.PrimaryMonitor();
        _root.Measure(new Windows.Foundation.Size(D("size.islandWidth"), double.PositiveInfinity));
        Place(_root.DesiredSize.Height);
    }

    void Place(double heightDip)
    {
        double edge = D("space.screenEdge");
        int w = (int)Math.Ceiling(D("size.islandWidth") * _s), h = (int)Math.Ceiling(heightDip * _s);
        int x = _mon.Right - (int)Math.Round(edge * _s) - w, y = _mon.Top + (int)Math.Round(edge * _s);
        _height = h;
        _app.MoveAndResize(new RectInt32(x, y, w, Math.Max(1, h)));
        Rect = new Box(x, y, x + w, y + h);
        UpdateWalls();
    }

    void OnLayoutUpdated()
    {
        int h = (int)Math.Ceiling(_root.ActualHeight * _s);
        if (h > 0 && h != _height) { Place(_root.ActualHeight); Moved?.Invoke(); }
        else UpdateWalls();
    }

    /// <summary>Островок сменил размер — пересчитать перекрытие.</summary>
    public Action? Moved;

    /// <summary>Сдвиг кусков обоев: картинка в DIP экрана, карточка — в DIP окна.</summary>
    void UpdateWalls()
    {
        double ox = (Rect.L - _mon.Left) / _s, oy = (Rect.T - _mon.Top) / _s;
        foreach (var (card, tr) in _walls)
        {
            if (card.XamlRoot == null) continue;
            var p = card.TransformToVisual(_root).TransformPoint(default);
            tr.TranslateX = -(ox + p.X);
            tr.TranslateY = -(oy + p.Y);
        }
    }

    bool _overDesktop;

    /// <summary>
    /// Win+D поднимает окно рабочего стола (Progman) над всеми обычными окнами — островок оказывается под ним, а поднять
    /// обычное окно над ним в этом режиме Windows не даёт (HWND_TOP молча не действует; проверено 2026-11-01 на 26300).
    /// Поэтому по активации поднятого рабочего стола островок на это время — поверх всех (как делают виджеты Rainmeter);
    /// активировано любое другое окно — снова в самый низ (HWND_BOTTOM снимает и «поверх всех»).
    /// true — островок над рабочим столом.
    /// </summary>
    public bool FollowDesktop(IntPtr foreground)
    {
        var cls = Native.ClassName(foreground);
        bool desktop = cls is "Progman" or "WorkerW";
        if (desktop && !_overDesktop && Native.IsAbove(foreground, Hwnd))
        {
            _overDesktop = true;
            Native.SetWindowPos(Hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            Log.Info("островок", "рабочий стол поднят (Win+D) — островок над ним");
        }
        else if (!desktop && _overDesktop && foreground != IntPtr.Zero)
        {
            _overDesktop = false;
            Native.SetWindowPos(Hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        return _overDesktop;
    }
}

/// <summary>
/// Ряд точек (.dots): горящие — accent, остальные — dotOff. Две фигуры Path на весь ряд, не элемент на точку.
/// Диаметр — по ширине (как aspect-ratio: 1 в моке): (ширина − зазоры) / колонки.
/// </summary>
public sealed class DotRow
{
    public Grid Root { get; }
    readonly Microsoft.UI.Xaml.Shapes.Path _on, _off;
    readonly int _cols, _rows;
    readonly double _gap;
    int _count = -1;
    double _width;

    public DotRow(Tokens t, int cols, int rows, double gap)
    {
        _cols = cols; _rows = rows; _gap = gap;
        _on = new Microsoft.UI.Xaml.Shapes.Path { Fill = Ui.Brush(t, "color.accent") };
        _off = new Microsoft.UI.Xaml.Shapes.Path { Fill = Ui.Brush(t, "color.dotOff") };
        Root = new Grid { Children = { _off, _on } };
        Root.SizeChanged += (_, e) => Guard.Run("точки", () =>
        {
            if (Math.Abs(e.NewSize.Width - _width) < 0.5) return;
            _width = e.NewSize.Width;
            Root.Height = _rows * Dot + (_rows - 1) * _gap;
            Draw();
        });
    }

    double Dot => Math.Max(1, (_width - _gap * (_cols - 1)) / _cols);

    /// <summary>Сколько точек горит (по строкам слева направо). true — перерисовано.</summary>
    public bool Set(int on)
    {
        on = Math.Clamp(on, 0, _cols * _rows);
        if (on == _count) return false;
        _count = on;
        if (_width > 0) Draw();
        return true;
    }

    void Draw()
    {
        double d = Dot;
        var on = new GeometryGroup();
        var off = new GeometryGroup();
        for (int i = 0; i < _cols * _rows; i++)
        {
            double x = i % _cols * (d + _gap) + d / 2, y = i / _cols * (d + _gap) + d / 2;
            (i < _count ? on : off).Children.Add(new EllipseGeometry { Center = new Windows.Foundation.Point(x, y), RadiusX = d / 2, RadiusY = d / 2 });
        }
        _on.Data = on;
        _off.Data = off;
    }
}

/// <summary>Точечные цифры часов: design/clock-glyphs.json (снято с DotGothic16, OFL), как dotClock() в моке.</summary>
public sealed class ClockGlyphs
{
    readonly Dictionary<char, string[]> _g = [];
    int _rows = 13;

    public static ClockGlyphs Load()
    {
        var c = new ClockGlyphs();
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "clock-glyphs.json");
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        c._rows = doc.RootElement.GetProperty("meta").GetProperty("rows").GetInt32();
        foreach (var g in doc.RootElement.GetProperty("glyphs").EnumerateObject())
            c._g[g.Name[0]] = g.Value.EnumerateArray().Select(r => r.GetString() ?? "").ToArray();
        // Знаки % ° + − (фаза 5): числа островка целиком точками — у Pixelify Sans «5» похожа на «S», «3» на «8».
        if (doc.RootElement.TryGetProperty("symbols", out var symbols))
            foreach (var g in symbols.EnumerateObject())
                c._g[g.Name[0]] = g.Value.EnumerateArray().Select(r => r.GetString() ?? "").ToArray();
        return c;
    }

    /// <summary>Дефис и тире — как минус.</summary>
    static char Map(char ch) => ch is '-' or '—' or '–' ? '−' : ch;

    /// <summary>Шаг знака в колонках: цифра — 9 (8 + 1 пустая, моноширинно), двоеточие — 4, остальные — ширина + 1.</summary>
    int Advance(char ch) => char.IsDigit(ch) ? 9 : ch == ':' ? 4 : _g.TryGetValue(ch, out var rows) ? rows[0].Length + 1 : 4;

    /// <summary>Цифра — 8 колонок + 1 пустая, двоеточие — 2 + 2; точка — круг диаметра dot с шагом pitch.</summary>
    public GeometryGroup Geometry(string text, double pitch, double dot)
    {
        var g = new GeometryGroup();
        int x = 0;
        foreach (var c in text)
        {
            var ch = Map(c);
            if (_g.TryGetValue(ch, out var rows))
                for (int r = 0; r < rows.Length; r++)
                    for (int k = 0; k < rows[r].Length; k++)
                        if (rows[r][k] == '1')
                            g.Children.Add(new EllipseGeometry
                            {
                                Center = new Windows.Foundation.Point((x + k) * pitch + pitch / 2, r * pitch + pitch / 2),
                                RadiusX = dot / 2, RadiusY = dot / 2,
                            });
            x += Advance(ch);
        }
        return g;
    }

    /// <summary>Размер «ЧЧ:ММ»: 4 цифры по 9 колонок, двоеточие 4, без последней пустой колонки. Не зависит от цифр («1» уже «8»).</summary>
    public (double W, double H) Size(double pitch) => Size("00:00", pitch);

    /// <summary>Размер строки по шагам знаков, без последней пустой колонки.</summary>
    public (double W, double H) Size(string text, double pitch) => (Math.Max(0, text.Sum(c => Advance(Map(c))) - 1) * pitch, _rows * pitch);
}

/// <summary>Число точками (глифы часов): одна фигура Path, перестраивается только при смене текста.</summary>
public sealed class DotText
{
    readonly ClockGlyphs _glyphs;
    readonly double _pitch, _dot;
    public Microsoft.UI.Xaml.Shapes.Path Root { get; }
    public string Text { get; private set; } = "";

    public DotText(ClockGlyphs glyphs, Brush fill, double pitch, double dot, string text = "")
    {
        _glyphs = glyphs; _pitch = pitch; _dot = dot;
        Root = new Microsoft.UI.Xaml.Shapes.Path { Fill = fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        Set(text);
    }

    /// <summary>true — текст сменился и фигура перестроена.</summary>
    public bool Set(string text)
    {
        if (text == Text && Root.Data != null) return false;
        Text = text;
        Root.Data = _glyphs.Geometry(text, _pitch, _dot);
        (Root.Width, Root.Height) = _glyphs.Size(text, _pitch);
        return true;
    }
}
