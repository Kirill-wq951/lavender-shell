using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using System.Numerics;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;

namespace Lavender;

/// <summary>Что лаунчер берёт у ядра.</summary>
public interface ILauncherHost
{
    /// <summary>Закреплённые приложения — те же, что в доке (кнопки системной панели задач).</summary>
    List<AppGroup> Pinned();
    /// <summary>Открыть закреплённое: есть окно — активировать, нет — запустить.</summary>
    void OpenPinned(AppGroup g);
    LauncherConfig Config();
    /// <summary>Окно лаунчера показано поверх всех — док поднимается над ним (язык, часы, приложения видны).</summary>
    void RaiseDock();
}

/// <summary>
/// Лаунчер по моку (design/mocks/png/void-*-start.png) с правками владельца 02.11: окно на весь основной дисплей — затемнение
/// scrim и панель: «Главная · Файлы · Недавние» слева, поиск и результаты по центру, точечные часы и дата справа.
/// Это не «Пуск» (он — кнопка-атом дока). Открывается Alt+Space (конфиг) и капсулой «Поиск»; в Full панель поднимается
/// снизу (motion.screen, space.startRise), в Eco — сразу. Док остаётся над затемнением.
/// Окно создаётся один раз и дальше прячется: скрытое — ничего не рисует, таймеров и запросов нет (0 CPU).
/// Источники — только пока открыто: приложения (AppList), индекс Windows Search (FileSearch), калькулятор (Calc), команды
/// (Commands, перезагрузка и выключение — с подтверждением), системная история буфера (ClipHistory, Ctrl+B), веб-поиск.
/// Закрытие — Esc, потеря фокуса, запуск, та же клавиша; при закрытии результаты и содержимое буфера отпускаются.
/// В лог — ни запросов, ни путей, ни текста буфера.
/// </summary>
public sealed class Launcher
{
    readonly ILauncherHost _host;
    readonly Window _win;
    readonly AppWindow _app;
    readonly DispatcherQueue _q;
    public IntPtr Hwnd { get; }
    public bool Visible { get; private set; }

    Tokens _t = null!;
    double _s = 1;
    Native.RECT _mon;
    IntPtr _prevForeground;
    long _openStamp;
    bool _measureFrame;

    /// <summary>Apps — по ссылке «Все приложения →», Clipboard — по Ctrl+B; в навигации — только Главная, Файлы, Недавние.</summary>
    enum View { Home, Apps, Files, Recent, Clipboard }
    View _view;

    Grid _root = null!;
    Border _panel = null!;
    TextBox _box = null!;
    TextBlock _placeholder = null!;
    StackPanel _content = null!;
    ScrollViewer _scroll = null!;
    TextBlock _date = null!;
    DotText? _clock;
    readonly List<(View View, Border Bg)> _nav = [];

    /// <summary>Строка результатов: что показать и что сделать по Enter или клику.</summary>
    sealed class Row
    {
        public required string Group;
        public required string Title;
        public string Sub = "";
        public required Func<UIElement> Icon;
        public required Action Run;
        public LauncherCommand? Command;
        public FrameworkElement? El;
        public Border? Bg;
    }

    readonly List<Row> _rows = [];
    int _sel;
    List<AppEntry>? _apps;
    List<ClipEntry>? _clips;
    List<FileEntry>? _files;
    LauncherCommand? _confirm;
    /// <summary>Номер запроса: ответ индекса или истории для устаревшего запроса отбрасывается.</summary>
    int _seq;
    readonly DispatcherQueueTimer _fileTimer, _pasteTimer;

    public Launcher(ILauncherHost host, Tokens t)
    {
        _host = host;
        _q = DispatcherQueue.GetForCurrentThread();
        (_win, _app, Hwnd) = Ui.NewWindow(topmost: true);
        // Лаунчеру нужен ввод: в отличие от дока, окно активируется.
        Native.SetWindowLongPtr(Hwnd, Native.GWL_EXSTYLE, Native.GetWindowLongPtr(Hwnd, Native.GWL_EXSTYLE) & ~Native.WS_EX_NOACTIVATE);
        _app.Closing += (_, e) => Guard.Run("лаунчер", () => { e.Cancel = true; Hide(); });
        _win.Activated += (_, e) => Guard.Run("лаунчер: фокус", () =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) Hide();
            else if (Visible) _box.Focus(FocusState.Programmatic);
        });
        _fileTimer = _q.CreateTimer();
        _fileTimer.IsRepeating = false;
        _fileTimer.Tick += (_, _) => Guard.Run("лаунчер: файлы", FindFiles);
        _pasteTimer = _q.CreateTimer();
        _pasteTimer.IsRepeating = false;
        _pasteTimer.Tick += (_, _) => Guard.Run("лаунчер: вставка", () => Native.Keys(Native.VK_CONTROL, Native.VK_V));
        Apply(t);
    }

    double D(string p) => _t.Num(p);
    Brush B(string p) => Ui.Brush(_t, p);

    /// <summary>Построить панель по токенам режима (старт и смена режима). Открытый лаунчер закрывается.</summary>
    public void Apply(Tokens t)
    {
        if (Visible) Hide();
        _t = t;
        Build();
    }

    // ---------- Открытие и закрытие

    /// <summary>stamp — Stopwatch.GetTimestamp() в момент клавиши: время до первого кадра — в лог и событие замера.</summary>
    public void Toggle(long stamp)
    {
        if (Visible) { Hide(); return; }
        _openStamp = stamp;
        _prevForeground = Native.GetForegroundWindow();
        (_mon, _s) = Native.PrimaryMonitor();
        _app.MoveAndResize(new RectInt32(_mon.Left, _mon.Top, _mon.Width, _mon.Height));
        Layout();
        _view = View.Home;
        _confirm = null;
        _box.Text = "";
        SetTime(DateTime.Now);
        _placeholder.Text = "Поиск приложений, файлов и команд…";
        _placeholder.Visibility = Visibility.Visible;
        Render();
        Visible = true;
        _measureFrame = true;
        CompositionTarget.Rendering += OnRendering; // guard: обработчик в Guard, снимает себя после первого кадра
        Rise();
        _app.Show(true);
        Native.SetForegroundWindow(Hwnd);
        _host.RaiseDock();
        _box.Focus(FocusState.Programmatic);
        LoadApps();
    }

    /// <summary>
    /// Панель поднимается снизу и проявляется, как системный поиск: смещение space.startRise → 0 и прозрачность 0 → 1 за
    /// motion.screen с кривой motion.easing — анимации композитора, по времени, без таймеров. Затемнение — сразу, с первого кадра.
    /// В Eco длительность 0 — панель сразу на месте.
    /// </summary>
    void Rise()
    {
        var panel = ElementCompositionPreview.GetElementVisual(_panel);
        double ms = D("motion.screen");
        if (ms <= 0) { panel.Opacity = 1; return; }
        var c = panel.Compositor;
        var e = _t.Nums("motion.easing");
        var ease = c.CreateCubicBezierEasingFunction(new Vector2((float)e[0], (float)e[1]), new Vector2((float)e[2], (float)e[3]));
        var fade = c.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, ease);
        fade.Duration = TimeSpan.FromMilliseconds(ms);
        var rise = c.CreateVector3KeyFrameAnimation();
        rise.InsertKeyFrame(0, new Vector3(0, (float)D("space.startRise"), 0));
        rise.InsertKeyFrame(1, Vector3.Zero, ease);
        rise.Duration = TimeSpan.FromMilliseconds(ms);
        panel.StartAnimation("Opacity", fade);
        panel.StartAnimation("Translation", rise);
    }

    void OnRendering(object? s, object e)
    {
        CompositionTarget.Rendering -= OnRendering;
        Guard.Run("лаунчер: кадр", () =>
        {
            if (!_measureFrame) return;
            _measureFrame = false;
            double ms = Stopwatch.GetElapsedTime(_openStamp).TotalMilliseconds;
            Log.Info("лаунчер", $"открыт: первый кадр за {ms:0} мс от клавиши");
            if (EventWaitHandle.TryOpenExisting(@"Local\lavender-launcher-shown", out var ev)) { ev.Set(); ev.Dispose(); }
        });
    }

    public void Hide()
    {
        if (!Visible) return;
        Visible = false;
        _measureFrame = false;
        CompositionTarget.Rendering -= OnRendering;
        _seq++;
        _fileTimer.Stop();
        _app.Hide();
        // Содержимое буфера и результаты — только пока окно открыто.
        _clips = null;
        _files = null;
        _pendingIcons.Clear();
        _rows.Clear();
        _content.Children.Clear();
        _box.Text = "";
        _confirm = null;
    }

    /// <summary>Часы правой колонки — от минутного таймера ядра, только пока лаунчер открыт.</summary>
    public void SetTime(DateTime now)
    {
        if (_clock == null) return;
        _clock.Set(now.ToString("HH:mm"));
        _date.Text = $"{Ru.Culture.DateTimeFormat.GetAbbreviatedDayName(now.DayOfWeek)} / {now:dd.MM.yyyy}".ToUpper(Ru.Culture);
    }

    /// <summary>Список приложений — при каждом открытии, в потоке пула (установили или удалили программу — уже видно).</summary>
    void LoadApps()
    {
        _ = Task.Run(AppList.Read).ContinueWith(task => _q.TryEnqueue(() => Guard.Run("лаунчер: приложения", () =>
        {
            if (task.Exception != null) { Log.Error("лаунчер", "список приложений: " + task.Exception.InnerException?.Message); return; }
            _apps = task.Result;
            // До списка искались только закреплённые — пересчитать то, что на экране (подтверждение не сбрасывается).
            if (Visible && _confirm == null && (_box.Text.Length > 0 || _view == View.Apps)) Render();
        })), TaskScheduler.Default);
    }

    // ---------- Построение панели

    void Build()
    {
        _nav.Clear();
        _root = new Grid { Background = B("color.scrim"), RequestedTheme = ElementTheme.Dark };
        // Клик по затемнению вне панели — закрыть.
        _root.Tapped += (_, e) => Guard.Run("лаунчер", () => { if (ReferenceEquals(e.OriginalSource, _root)) Hide(); });

        var side = SideColumn();
        var center = CenterColumn();
        var right = RightColumn();
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(D("size.startSide")) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(D("size.startRight")) },
            },
        };
        Grid.SetColumn(center, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(side);
        grid.Children.Add(center);
        grid.Children.Add(right);
        _panel = new Border
        {
            CornerRadius = new CornerRadius(D("radius.card")), BorderThickness = new Thickness(1), BorderBrush = B("color.stroke"),
            Background = B("color.surfaceStart"), Child = grid,
        };
        ElementCompositionPreview.SetIsTranslationEnabled(_panel, true); // смещение для Rise
        _panel.Tapped += (_, e) => Guard.Run("лаунчер", () => e.Handled = true);
        _root.Children.Add(_panel);
        _win.Content = _root;
    }

    /// <summary>Отступы панели — доли экрана (space.startInset/Top/Bottom), как в моке.</summary>
    void Layout()
    {
        double w = _mon.Width / _s, h = _mon.Height / _s;
        _panel.Margin = new Thickness(w * D("space.startInset"), h * D("space.startTop"), w * D("space.startInset"), h * D("space.startBottom"));
    }

    TextBlock Kicker(string text, string color = "color.head") => new()
    {
        Text = text, FontFamily = Ui.Mono, FontSize = D("fontSize.kicker"), Foreground = B(color),
        CharacterSpacing = (int)(D("tracking.kicker") * 1000 / D("fontSize.kicker")),
    };

    FrameworkElement SideColumn()
    {
        double pad = D("space.cardPadX");
        var col = new Grid
        {
            Background = B("color.surfaceSide"), Padding = new Thickness(pad - 4, pad + 8, pad - 4, pad - 4),
            CornerRadius = new CornerRadius(D("radius.card"), 0, 0, D("radius.card")),
            BorderThickness = new Thickness(0, 0, 1, 0), BorderBrush = B("color.stroke"),
        };
        // Профиль с фото учётной записи — в будущем окне «Пуска», здесь не дублируется.
        var logo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(8, 0, 0, 0) };
        logo.Children.Add(Ui.Icon("diamond", D("icon.head") + 3, B("color.accent")));
        logo.Children.Add(Ui.Label("VOID", Ui.Mono, D("fontSize.body") + 3, B("color.text")));
        var top = new StackPanel { Spacing = 14, Children = { logo, new Rectangle { Height = 1, Fill = B("color.stroke"), Margin = new Thickness(0, 6, 0, 6) } } };
        top.Children.Add(new Border { Margin = new Thickness(8, 0, 0, 0), Child = Kicker("// НАВИГАЦИЯ") });
        top.Children.Add(NavItem(View.Home, "layout-grid", "Главная"));
        top.Children.Add(NavItem(View.Files, "folder", "Файлы"));
        top.Children.Add(NavItem(View.Recent, "clock", "Недавние"));
        col.Children.Add(top);
        return col;
    }

    Grid NavItem(View view, string icon, string text)
    {
        var bg = new Border { CornerRadius = new CornerRadius(D("radius.navItem")) };
        var row = new Grid
        {
            Height = D("size.startNav"), Padding = new Thickness(12, 0, 12, 0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
            ColumnSpacing = 12,
        };
        var label = Ui.Label(text, Ui.Text, D("fontSize.body"), B("color.text2"));
        Grid.SetColumn(label, 1);
        row.Children.Add(Ui.Icon(icon, D("icon.nav"), B("color.accent")));
        row.Children.Add(label);
        var host = new Grid { Children = { bg, row } };
        var hover = B("color.accentSoft");
        host.PointerEntered += (_, _) => Guard.Run("наведение", () => { if (bg.BorderThickness.Left == 0) bg.Background = hover; });
        host.PointerExited += (_, _) => Guard.Run("наведение", () => { if (bg.BorderThickness.Left == 0) bg.Background = null; });
        _nav.Add((view, bg));
        host.Tapped += (_, _) => Guard.Run("лаунчер: раздел", () => SetView(view));
        return host;
    }

    FrameworkElement CenterColumn()
    {
        double padX = D("space.cardPadX") + 14, padY = D("space.cardPadY") + 14;
        var col = new Grid
        {
            Padding = new Thickness(padX, padY, padX, padY - 6), RowSpacing = 16,
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto }, new RowDefinition() },
        };
        // Заголовок — просто «VOID»: это лаунчер, не «Пуск».
        var head = new Border
        {
            Padding = new Thickness(0, 0, 0, 14), BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = B("color.stroke"),
            Child = Ui.Label("VOID", Ui.Mono, D("fontSize.startTitle"), B("color.text")),
        };
        col.Children.Add(head);

        // Поле поиска: рамка, лупа, поле без своей рамки, подсказка клавиши.
        // Свой шаблон поля (Ui.PlainTextBox) — только текст и курсор: рамка, фон и подсказка — свои, по токенам.
        // Padding 0: иначе действует отступ стиля по умолчанию, и курсор стоит правее подсказки («П|оиск»).
        _box = new TextBox
        {
            Template = Ui.PlainTextBox, Padding = new Thickness(0), MinHeight = 0, MinWidth = 0,
            FontFamily = Ui.Text, FontSize = D("fontSize.searchInput"), Foreground = B("color.text"),
            VerticalAlignment = VerticalAlignment.Center, SelectionHighlightColor = (SolidColorBrush)B("color.accent"),
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false,
        };
        _placeholder = Ui.Label("", Ui.Text, D("fontSize.searchInput"), B("color.text3"));
        _placeholder.IsHitTestVisible = false;
        _box.TextChanged += (_, _) => Guard.Run("лаунчер: ввод", OnQuery);
        _box.PreviewKeyDown += (_, e) => Guard.Run("лаунчер: клавиши", () => OnKey(e));
        var hk = Hotkey.Parse(_host.Config().Hotkey);
        var chip = new Border
        {
            Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = B("color.stroke"),
            VerticalAlignment = VerticalAlignment.Center, Visibility = hk == null ? Visibility.Collapsed : Visibility.Visible,
            Child = Ui.Label(hk?.Hint ?? "", Ui.Mono, D("fontSize.kicker"), B("color.text3")),
        };
        var field = new Grid
        {
            Height = D("size.startSearch"), Padding = new Thickness(16, 0, 10, 0), ColumnSpacing = 12,
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            Children = { Ui.Icon("search", D("icon.nav"), B("color.accent")), _placeholder, _box, chip },
        };
        Grid.SetColumn(_placeholder, 1);
        Grid.SetColumn(_box, 1);
        Grid.SetColumn(chip, 2);
        var fieldBorder = new Border
        {
            CornerRadius = new CornerRadius(D("radius.button")), BorderThickness = new Thickness(1), BorderBrush = B("color.strokeHover"),
            Background = B("color.surfaceInner"), Child = field,
        };
        Grid.SetRow(fieldBorder, 1);
        col.Children.Add(fieldBorder);

        _content = new StackPanel { Spacing = 4 };
        // Свой шаблон без полос прокрутки (в моке их нет): колесо и выбор стрелками прокручивают.
        _scroll = new ScrollViewer
        {
            Template = Ui.PlainScrollViewer, Content = _content, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Enabled,
        };
        Grid.SetRow(_scroll, 2);
        col.Children.Add(_scroll);
        return col;
    }

    FrameworkElement RightColumn()
    {
        double pad = D("space.cardPadX");
        // Только часы и дата: подписи «сеанс / монитор» и «режим / переключение» убраны.
        _clock = new DotText(ClockGlyphs.Load(), B("color.text"), D("clock.startPitch"), D("clock.startDot"));
        _date = Kicker("", "color.text3");
        return new Border
        {
            Padding = new Thickness(pad, pad + 10, pad, pad + 6), BorderThickness = new Thickness(1, 0, 0, 0), BorderBrush = B("color.stroke"),
            Child = new StackPanel { Spacing = 14, Children = { _clock.Root, _date } },
        };
    }

    // ---------- Разделы, запрос, результаты

    void SetView(View v)
    {
        _view = v;
        _confirm = null;
        if (_box.Text.Length > 0) _box.Text = ""; // TextChanged → Render
        else Render();
        _placeholder.Text = v switch
        {
            View.Apps => "Поиск приложений…",
            View.Files or View.Recent => "Поиск файлов в индексе Windows…",
            View.Clipboard => "Поиск в истории буфера обмена…",
            _ => "Поиск приложений, файлов и команд…",
        };
        _box.Focus(FocusState.Programmatic);
        // Содержимое буфера — только пока открыт его раздел.
        if (v == View.Clipboard) LoadClipboard();
        else _clips = null;
    }

    void OnQuery()
    {
        _placeholder.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!Visible) return;
        _confirm = null;
        _files = null;
        _seq++;
        Render();
        _fileTimer.Stop();
        if (_box.Text.Trim().Length >= 2 && _view is View.Home or View.Files or View.Recent)
        {
            _fileTimer.Interval = TimeSpan.FromMilliseconds(120); // склейка ввода: индекс — не на каждую букву
            _fileTimer.Start();
        }
    }

    void FindFiles()
    {
        var query = _box.Text.Trim();
        int seq = _seq;
        if (query.Length < 2 || !Visible) return;
        _ = FileSearch.Find(query, _view == View.Home ? 5 : 12).ContinueWith(task => _q.TryEnqueue(() => Guard.Run("лаунчер: файлы", () =>
        {
            if (seq != _seq || !Visible) return; // запрос уже другой
            if (task.Exception != null) { Log.Warn("лаунчер", "индекс Windows Search: " + task.Exception.InnerException?.Message); return; }
            _files = task.Result;
            Render();
        })), TaskScheduler.Default);
    }

    void LoadClipboard()
    {
        _clips = null;
        _ = ClipHistory.Read().ContinueWith(task => _q.TryEnqueue(() => Guard.Run("лаунчер: буфер", () =>
        {
            // Окно закрыли, пока читалась история, — содержимое не держим.
            if (!Visible || _view != View.Clipboard) return;
            if (task.Exception != null) { Log.Warn("лаунчер", "история буфера: " + task.Exception.InnerException?.GetType().Name); return; }
            _clips = task.Result ?? [];
            Render();
        })), TaskScheduler.Default);
    }

    /// <summary>Перестроить центр по разделу и запросу. Выбор — первая строка (или прежняя, если результаты те же).</summary>
    void Render()
    {
        _pendingIcons.Clear();
        _renderId++;
        foreach (var (v, bg) in _nav)
        {
            bool on = v == _view;
            bg.Background = on ? B("color.accentSoft") : null;
            bg.BorderThickness = new Thickness(on ? 2 : 0, 0, 0, 0);
            bg.BorderBrush = B("color.accent");
        }
        _rows.Clear();
        _content.Children.Clear();
        var q = _box.Text.Trim();
        if (q.Length == 0 && _view == View.Home) RenderHome();
        else
        {
            Collect(q);
            string? group = null;
            foreach (var r in _rows)
            {
                if (r.Group != group)
                {
                    group = r.Group;
                    var k = Kicker(group);
                    k.Margin = new Thickness(4, _content.Children.Count == 0 ? 0 : 12, 0, 4);
                    _content.Children.Add(k);
                }
                _content.Children.Add(RowView(r));
            }
            if (_rows.Count == 0) _content.Children.Add(Empty(_view == View.Clipboard && _clips == null ? "Читаю историю буфера…" : "Ничего не найдено"));
        }
        _sel = 0;
        Select(0);
        _scroll.ChangeView(null, 0, null, true);
        if (_pendingIcons.Count > 0) FillIcons(_renderId);
    }

    readonly List<(Row Row, Grid Slot)> _pendingIcons = [];
    int _renderId;

    /// <summary>Иконки длинного списка — по 8 за проход очереди с низким приоритетом, пока список тот же и окно открыто.</summary>
    void FillIcons(int id) => _q.TryEnqueue(DispatcherQueuePriority.Low, () => Guard.Run("лаунчер: иконки", () =>
    {
        if (id != _renderId || !Visible) return;
        int n = Math.Min(8, _pendingIcons.Count);
        for (int i = 0; i < n; i++) _pendingIcons[i].Slot.Children.Add(Centered((FrameworkElement)_pendingIcons[i].Row.Icon()));
        _pendingIcons.RemoveRange(0, n);
        if (_pendingIcons.Count > 0) FillIcons(id);
    }));

    void Collect(string q)
    {
        switch (_view)
        {
            case View.Apps:
                foreach (var a in Apps(q, q.Length == 0 ? int.MaxValue : 50)) _rows.Add(AppRow(a));
                break;
            case View.Files:
            case View.Recent:
                if (q.Length == 0)
                    foreach (var f in FileSearch.Recent(20)) _rows.Add(FileRow(f, "НЕДАВНИЕ"));
                else if (_files != null)
                    foreach (var f in _files) _rows.Add(FileRow(f, "ФАЙЛЫ · ИНДЕКС WINDOWS"));
                break;
            case View.Clipboard:
                ClipRows(q);
                break;
            default:
                if (Calc.Evaluate(q) is { } v)
                {
                    var text = Calc.Format(v);
                    _rows.Add(new Row
                    {
                        Group = "КАЛЬКУЛЯТОР", Title = "= " + text, Sub = "Enter — скопировать результат", Icon = () => TablerIcon("calculator"),
                        Run = () => { CopyText(text.Replace('−', '-')); Hide(); },
                    });
                }
                // Приложения и команды — вместе, по оценке совпадения.
                var mixed = Apps(q, 6).Select(a => (Score: Ranking.Score(q, a.Name), Row: AppRow(a)))
                    .Concat(Commands.Match(q).Select(c => (c.Score, Row: CommandRow(c.Cmd))))
                    .OrderByDescending(x => x.Score).Select(x => x.Row).ToList();
                foreach (var r in mixed.Where(r => r.Command == null)) _rows.Add(r);
                foreach (var r in mixed.Where(r => r.Command != null)) _rows.Add(r);
                if (_files != null) foreach (var f in _files) _rows.Add(FileRow(f, "ФАЙЛЫ · ИНДЕКС WINDOWS"));
                var url = WebSearch.Url(_host.Config().WebSearch, q);
                _rows.Add(new Row
                {
                    Group = "ИНТЕРНЕТ", Title = $"Искать «{q}» в интернете", Sub = new Uri(url).Host + " · браузер по умолчанию",
                    Icon = () => TablerIcon("world"), Run = () => Launch(url),
                });
                break;
        }
    }

    IEnumerable<AppEntry> Apps(string q, int max)
    {
        var all = _apps ?? _host.Pinned().Select(g => new AppEntry(g.Name, g.AppId)).ToList();
        if (q.Length == 0) return all.Take(max);
        return all.Select(a => (a, s: Ranking.Score(q, a.Name))).Where(x => x.s > 0)
            .OrderByDescending(x => x.s).ThenBy(x => x.a.Name.Length).Take(max).Select(x => x.a);
    }

    Row AppRow(AppEntry a) => new()
    {
        Group = "ПРИЛОЖЕНИЯ", Title = a.Name, Sub = a.AppId.Contains('!') ? "Приложение Store" : "Приложение",
        Icon = () => AppIcon(a.AppId, a.Name, D("icon.app") + 4),
        Run = () => { Launch(@"shell:AppsFolder\" + a.AppId); },
    };

    Row FileRow(FileEntry f, string group) => new()
    {
        Group = group, Title = f.Name,
        Sub = f.Time is { } t ? When(t) : System.IO.Path.GetDirectoryName(f.Path) ?? "",
        Icon = () => TablerIcon(f.Folder ? "folder" : "file-text"),
        Run = () => Launch(f.Path),
    };

    Row CommandRow(LauncherCommand c) => new()
    {
        Group = "КОМАНДЫ", Title = c.Title, Sub = c.Hint, Icon = () => TablerIcon(c.Icon), Command = c,
        Run = () => RunCommand(c),
    };

    void ClipRows(string q)
    {
        if (!ClipHistory.Enabled)
        {
            _rows.Add(new Row
            {
                Group = "БУФЕР ОБМЕНА", Title = "История буфера обмена выключена",
                Sub = "Открыть «Параметры → Система → Буфер обмена» — оболочка не хранит историю буфера обмена",
                Icon = () => TablerIcon("settings"), Run = () => Launch("ms-settings:clipboard"),
            });
            return;
        }
        if (_clips == null) return;
        foreach (var c in _clips)
        {
            if (q.Length > 0 && (c.Text == null || !c.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase))) continue;
            var line = c.Text == null ? "Изображение или другой формат" : OneLine(c.Text);
            var entry = c;
            _rows.Add(new Row
            {
                Group = "БУФЕР ОБМЕНА · СИСТЕМНАЯ ИСТОРИЯ", Title = line,
                Sub = c.Text == null ? "Enter — вставить" : $"{c.Text.Length} симв. · Enter — вставить",
                Icon = () => TablerIcon("clipboard"), Run = () => Paste(entry),
            });
        }
    }

    static string OneLine(string s)
    {
        var line = string.Join(' ', s.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return line.Length > 140 ? line[..140] + "…" : line;
    }

    /// <summary>«сегодня, 16:40», «вчера, 09:12», «27 окт.».</summary>
    static string When(DateTime t)
    {
        var today = DateTime.Today;
        if (t.Date == today) return "сегодня, " + t.ToString("HH:mm");
        if (t.Date == today.AddDays(-1)) return "вчера, " + t.ToString("HH:mm");
        return t.ToString("d MMM", Ru.Culture);
    }

    FrameworkElement Empty(string text) => new TextBlock
    {
        Text = text, FontFamily = Ui.Text, FontSize = D("fontSize.body"), Foreground = B("color.text3"), Margin = new Thickness(4, 8, 0, 0),
    };

    FrameworkElement TablerIcon(string name) => Ui.Icon(name, D("icon.nav"), B("color.accent"));

    /// <summary>Иконка VOID (круг целиком), иначе родная, иначе контур окна.</summary>
    FrameworkElement AppIcon(string appId, string name, double size)
    {
        var voidIcon = Shell.IconFor(appId, null, name);
        if (voidIcon != null) return new Image { Source = AppIcons.Void(voidIcon, (int)Math.Ceiling(size * _s)), Width = size, Height = size };
        if (AppIcons.Native(appId, null) is { } bmp) return new Image { Source = bmp, Width = size - 6, Height = size - 6 };
        return TablerIcon("app-window");
    }

    FrameworkElement RowView(Row r)
    {
        var bg = new Border { CornerRadius = new CornerRadius(D("radius.inner")), BorderThickness = new Thickness(1) };
        bool confirm = r.Command != null && r.Command == _confirm;
        var title = Ui.Label(confirm ? Commands.ConfirmText(r.Command!) : r.Title, Ui.Text, D("fontSize.body"), B(confirm ? "color.accent" : "color.text"));
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var sub = Ui.Label(confirm ? "Enter — да, Esc — нет" : r.Sub, Ui.Text, D("fontSize.caption"), B("color.text3"));
        sub.TextTrimming = TextTrimming.CharacterEllipsis;
        var icon = new Grid { Width = D("icon.app") + 8 };
        int index = _rows.IndexOf(r);
        // Родная иконка — запрос к оболочке Windows (мс на штуку): первые строки сразу, остальные — порциями после показа.
        if (index < 12) icon.Children.Add(Centered((FrameworkElement)r.Icon()));
        else _pendingIcons.Add((r, icon));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title } };
        if (sub.Text.Length > 0) text.Children.Add(sub);
        var enter = Kicker("ENTER", "color.text3");
        enter.VerticalAlignment = VerticalAlignment.Center;
        enter.Visibility = Visibility.Collapsed;
        var grid = new Grid
        {
            MinHeight = D("size.startRow"), Padding = new Thickness(10, 4, 14, 4), ColumnSpacing = 12,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            Children = { icon, text, enter },
        };
        Grid.SetColumn(text, 1);
        Grid.SetColumn(enter, 2);
        var root = new Grid { Children = { bg, grid }, Tag = enter };
        r.El = root;
        r.Bg = bg;
        root.PointerEntered += (_, _) => Guard.Run("наведение", () => Select(index));
        root.Tapped += (_, _) => Guard.Run("лаунчер: строка", () => { Select(index); Activate(); });
        return root;
    }

    void Select(int i)
    {
        if (_rows.Count == 0) return;
        i = Math.Clamp(i, 0, _rows.Count - 1);
        for (int k = 0; k < _rows.Count; k++)
        {
            var r = _rows[k];
            if (r.Bg == null) continue;
            bool on = k == i;
            r.Bg.Background = on ? B("color.accentSoft") : null;
            r.Bg.BorderBrush = on ? B(r.Command != null && r.Command == _confirm ? "color.accent" : "color.strokeHover") : null;
            if (r.El?.Tag is UIElement enter) enter.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
        _sel = i;
        _rows[i].El?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    void OnKey(KeyRoutedEventArgs e)
    {
        bool ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        switch (e.Key)
        {
            case VirtualKey.Down: e.Handled = true; Move(+1); break;
            case VirtualKey.Up: e.Handled = true; Move(-1); break;
            case VirtualKey.Enter: e.Handled = true; Activate(); break;
            case VirtualKey.Escape:
                e.Handled = true;
                if (_confirm != null) { _confirm = null; Render(); }
                else Hide();
                break;
            case VirtualKey.B when ctrl: e.Handled = true; SetView(View.Clipboard); break;
        }
    }

    void Move(int d)
    {
        if (_rows.Count == 0) return;
        if (_confirm != null) { _confirm = null; Render(); }
        Select((_sel + d + _rows.Count) % _rows.Count);
    }

    void Activate()
    {
        if (_rows.Count == 0) return;
        _rows[Math.Clamp(_sel, 0, _rows.Count - 1)].Run();
    }

    /// <summary>Сон и блокировка — сразу; перезагрузка и выключение — первый Enter спрашивает, второй выполняет.</summary>
    void RunCommand(LauncherCommand c)
    {
        if (c.Confirm && _confirm != c)
        {
            // Перестроить, не трогая поле ввода: строка команды становится вопросом.
            _confirm = c;
            Render();
            Select(Math.Max(0, _rows.FindIndex(r => r.Command == c)));
            return;
        }
        _confirm = null;
        Hide();
        SystemCommands.Run(c.Id);
    }

    // ---------- Действия

    /// <summary>Запуск — до того как окно спрячется: пока лаунчер на переднем плане, запущенная программа получит фокус.</summary>
    void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { Log.Error("лаунчер", "запуск не удался: " + e.Message); }
        Hide();
    }

    void CopyText(string text)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        Clipboard.SetContent(dp);
    }

    /// <summary>Элемент истории → текущий буфер → окно, которое было перед лаунчером, → Ctrl+V.</summary>
    void Paste(ClipEntry e)
    {
        if (!ClipHistory.Use(e)) { Log.Warn("лаунчер", "элемент истории буфера не установлен"); return; }
        var target = _prevForeground;
        Hide();
        if (target != IntPtr.Zero && Native.IsWindow(target)) Native.SetForegroundWindow(target);
        _pasteTimer.Interval = TimeSpan.FromMilliseconds(80); // окно успевает стать передним
        _pasteTimer.Start();
    }

    // ---------- Главная: закреплённые и недавние

    void RenderHome()
    {
        var pinned = _host.Pinned();
        _content.Children.Add(SectionHead($"ЗАКРЕПЛЕНО / {pinned.Count}", "Все приложения →", () => SetView(View.Apps)));
        const int cols = 6;
        var grid = new Grid { RowSpacing = 6, Margin = new Thickness(0, 4, 0, 8) };
        for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < pinned.Count; i++)
        {
            if (i % cols == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var g = pinned[i];
            var row = new Row { Group = "", Title = g.Name, Icon = () => new Grid(), Run = () => { _host.OpenPinned(g); Hide(); } };
            var tile = Tile(g, row);
            Grid.SetRow(tile, i / cols);
            Grid.SetColumn(tile, i % cols);
            grid.Children.Add(tile);
        }
        _content.Children.Add(grid);
        _content.Children.Add(new Rectangle { Height = 1, Fill = B("color.stroke"), Margin = new Thickness(0, 4, 0, 10) });

        _content.Children.Add(SectionHead("НЕДАВНИЕ", "Все недавние →", () => SetView(View.Recent)));
        var recent = FileSearch.Recent(4);
        var cards = new Grid { ColumnSpacing = 10, RowSpacing = 10, Margin = new Thickness(0, 4, 0, 0),
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() } };
        for (int i = 0; i < recent.Count; i++)
        {
            if (i % 2 == 0) cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var f = recent[i];
            var row = FileRow(f, "");
            _rows.Add(row);
            var card = RowView(row);
            ((Border)((Grid)card).Children[0]).Background = B("color.surfaceInner");
            ((Border)((Grid)card).Children[0]).BorderBrush = B("color.stroke");
            Grid.SetRow(card, i / 2);
            Grid.SetColumn(card, i % 2);
            cards.Children.Add(card);
        }
        if (recent.Count == 0) _content.Children.Add(Empty("Недавних файлов нет"));
        else _content.Children.Add(cards);
    }

    FrameworkElement SectionHead(string left, string right, Action go)
    {
        var link = Ui.Label(right, Ui.Text, D("fontSize.caption"), B("color.text3"));
        link.HorizontalAlignment = HorizontalAlignment.Right;
        var hover = B("color.accent"); var normal = B("color.text3");
        link.PointerEntered += (_, _) => Guard.Run("наведение", () => link.Foreground = hover);
        link.PointerExited += (_, _) => Guard.Run("наведение", () => link.Foreground = normal);
        link.Tapped += (_, _) => Guard.Run("лаунчер: раздел", go);
        return new Grid { Margin = new Thickness(0, 0, 0, 6), Children = { Kicker(left), link } };
    }

    /// <summary>Плитка закреплённого приложения: круг с иконкой и подпись, как в моке. Участвует в выборе стрелками.</summary>
    FrameworkElement Tile(AppGroup g, Row row)
    {
        double size = D("size.appIcon");
        var circle = new Grid
        {
            Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new Ellipse { Fill = B("color.surfaceInner"), Stroke = B("color.stroke"), StrokeThickness = 1 },
                Centered(AppIcon(g.AppId, g.Name, size)),
            },
        };
        var label = Ui.Label(g.Name, Ui.Text, D("fontSize.caption") + 1, B("color.text2"));
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        var bg = new Border { CornerRadius = new CornerRadius(D("radius.inner")), BorderThickness = new Thickness(1) };
        var stack = new StackPanel { Spacing = 10, Padding = new Thickness(4, 10, 4, 10), Children = { circle, label } };
        var root = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { bg, stack } };
        row.El = root;
        row.Bg = bg;
        _rows.Add(row);
        int index = _rows.Count - 1;
        root.PointerEntered += (_, _) => Guard.Run("наведение", () => Select(index));
        root.Tapped += (_, _) => Guard.Run("лаунчер: приложение", () => { Select(index); Activate(); });
        return root;
    }

    static FrameworkElement Centered(FrameworkElement e)
    {
        e.HorizontalAlignment = HorizontalAlignment.Center;
        e.VerticalAlignment = VerticalAlignment.Center;
        return e;
    }
}
