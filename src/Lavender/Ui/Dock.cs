using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;

namespace Lavender;

/// <summary>Что док просит у ядра.</summary>
public interface IDockActions
{
    void ToggleMode();
    void QuickSettings();
    void StartMenu();
    void ShellMenu(FrameworkElement anchor);
    void Search();
    void Tray();
    void AppClick(AppGroup group);
    void AppMenu(AppGroup group, FrameworkElement anchor);
    /// <summary>Закреплённые перетащены: новый порядок AppUserModelID.</summary>
    void PinsReordered(List<string> appIds);
    void ActivateWindow(IntPtr hwnd);
    void WindowsUpdate();
    void CloseWindow(IntPtr hwnd);
    void Volume(int wheelDelta);
    void Language();
    void Notifications();
    void Close(string reason);
}

/// <summary>
/// Док по ref-4 и моку: одно прозрачное окно на основном дисплее, три группы отдельных элементов без общей подложки.
/// Слева — Full/Eco; в центре — «Пуск», «Поиск», приложения; справа — скрытые значки трея и капсула
/// «сеть · звук · батарея % · язык · часы». Клики в зазорах уходят окнам под доком (регион окна).
/// Full — кусок размытых обоев за каждым элементом, Eco — сплошная заливка. Размеры — токены (DIP), окно — физические пиксели.
/// Шторка: на время работы с системной панелью задач (TaskbarSession) док закрывает полосу снимком экрана.
/// </summary>
public sealed class Dock
{
    readonly IDockActions _actions;
    readonly Window _win;
    readonly AppWindow _app;
    readonly DispatcherQueue _q;
    public IntPtr Hwnd { get; }
    public AppBar AppBar { get; }
    /// <summary>Размытые обои (Full) — тот же буфер берёт островок виджетов; в Eco — null.</summary>
    public WriteableBitmap? Wall => _wall;

    Tokens _t = null!;
    double _s = 1;
    Native.RECT _mon;
    int _top;
    WriteableBitmap? _wall;
    Grid _root = null!;
    Image _curtain = null!;
    StackPanel _apps = null!, _left = null!, _right = null!;
    readonly List<(FrameworkElement El, CompositeTransform? Tr)> _items = [];
    /// <summary>Не приложения, но со свечением вокруг («Пуск»): в регион окна — с запасом под кольцо.</summary>
    readonly HashSet<FrameworkElement> _glowItems = [];
    List<Native.RECT> _lastRects = [];
    TextBlock? _clock, _battery, _lang;
    Border? _volumeIcon, _batteryIcon, _netIcon;
    Grid? _update;
    bool _hiddenForFullScreen, _curtainOn;
    List<AppGroup> _groups = [];
    Action? _firstFrame;

    /// <summary>Кнопки приложений по ключу группы — обновляются на месте, пока состав не меняется.</summary>
    readonly List<AppView> _views = [];
    FrameworkElement? _more;

    Preview? _previewWin;
    readonly DispatcherQueueTimer _previewShow, _previewHide;
    AppView? _hovered;

    public Dock(IDockActions actions)
    {
        _actions = actions;
        _q = DispatcherQueue.GetForCurrentThread();
        (_win, _app, Hwnd) = Ui.NewWindow(topmost: true);
        AppBar = new AppBar(Hwnd);
        // Закрытие окна извне (WM_CLOSE, taskkill без /F) = выход всей оболочки с возвратом панели.
        _app.Closing += (_, e) => Guard.Run("закрытие дока", () => { e.Cancel = true; _actions.Close("окно дока закрыто извне"); });
        WindowHook.Attach(Hwnd, OnWindowMessage);

        _previewShow = Timer("предпросмотр", ShowPreview);
        _previewHide = Timer("предпросмотр", () => _previewWin?.Hide());
    }

    /// <summary>Окно предпросмотра — при первом наведении: сразу после входа в систему лишние окна создавать рано.</summary>
    Preview PreviewWin()
    {
        if (_previewWin != null) return _previewWin;
        var p = new Preview();
        p.Activate = h => { p.Hide(); _actions.ActivateWindow(h); };
        p.CloseWindow = h => _actions.CloseWindow(h);
        p.PointerInside = inside => { if (inside) _previewHide.Stop(); else Arm(_previewHide, 300); };
        return _previewWin = p;
    }

    DispatcherQueueTimer Timer(string name, Action a)
    {
        var t = _q.CreateTimer();
        t.IsRepeating = false;
        t.Tick += (_, _) => Guard.Run(name, a);
        return t;
    }

    static void Arm(DispatcherQueueTimer t, int ms) { t.Stop(); t.Interval = TimeSpan.FromMilliseconds(ms); t.Start(); }

    /// <summary>Вызвать после первого показанного кадра (метка для замера запуска).</summary>
    public void OnFirstFrame(Action a) => _firstFrame = a;

    void OnRendering(object? s, object e)
    {
        CompositionTarget.Rendering -= OnRendering;
        var once = _firstFrame;
        _firstFrame = null;
        Guard.Run("первый кадр", () => once?.Invoke());
    }

    double D(string p) => _t.Num(p);
    /// <summary>Запас над элементами под свечение (size.glow): окно дока выше рядов на эту величину.</summary>
    double Pad => D("size.glow");

    bool OnWindowMessage(int msg, IntPtr w, IntPtr l)
    {
        if (AppBar.OnMessage(msg, w, l)) return true;
        if (msg == Native.WM_DPICHANGED) { Layout(); return true; }
        return false;
    }

    /// <summary>Построить док по набору токенов (старт и смена режима).</summary>
    public async Task Apply(Tokens t)
    {
        _t = t;
        (_mon, _s) = Native.PrimaryMonitor();
        _wall = t.Str("backdrop.type") == "solid" ? null : await Ui.BlurredWallpaper(t, _mon.Width, _mon.Height);
        Build();
        Layout();
        if (_firstFrame != null) CompositionTarget.Rendering += OnRendering; // guard: обработчик в Guard, снимает себя после первого кадра
        _app.Show(false);
    }

    /// <summary>Пересчитать размытие обоев (смена обоев) — только в Full.</summary>
    public async Task RefreshWallpaper()
    {
        if (_t.Str("backdrop.type") == "solid") return;
        await Apply(_t);
    }

    void Build()
    {
        double size = D("size.dock"), gap = D("space.dockGap"), side = D("space.dockSide");
        _items.Clear();
        _glowItems.Clear();
        _views.Clear();
        _more = null;
        _root = new Grid
        {
            Margin = new Thickness(side, Pad, side, 0), VerticalAlignment = VerticalAlignment.Top, Height = size,
            RequestedTheme = ElementTheme.Dark,
        };
        _root.LayoutUpdated += (_, _) => Guard.Run("раскладка дока", UpdateRegionAndWall);

        _left = Panel(HorizontalAlignment.Left, gap);
        var mode = (Grid)Track(Item(ItemShape.Square, Ui.Icon(_t.IsEco ? "leaf" : "bolt", D("icon.dock"), Ui.Brush(_t, "color.accent"))));
        // Точка в углу — режим выбран вручную (до смены питания) или закреплён; иконка — сам режим.
        double mark = D("size.modeMark");
        _modeMarkEl = new Ellipse
        {
            Width = mark, Height = mark, Fill = Ui.Brush(_t, "color.accent"), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, mark, mark, 0),
            Visibility = _modeMark ? Visibility.Visible : Visibility.Collapsed,
        };
        mode.Children.Add(_modeMarkEl);
        mode.Tapped += (_, _) => Guard.Run("режим", _actions.ToggleMode);
        _left.Children.Add(mode);

        var center = Panel(HorizontalAlignment.Center, gap);
        var start = Track(StartButton());
        start.Tapped += (_, _) => Guard.Run("Пуск", _actions.StartMenu);
        start.RightTapped += (_, e) => Guard.Run("меню оболочки", () => { e.Handled = true; _actions.ShellMenu(start); });
        center.Children.Add(start);
        var searchRow = Row(12, Ui.Icon("search", D("icon.dock"), Ui.Brush(_t, "color.accent")),
            Ui.Label("Поиск", Ui.Text, D("fontSize.body"), Ui.Brush(_t, "color.text3")));
        var search = Track(Item(ItemShape.Capsule, searchRow, width: D("size.dockSearch")));
        search.Tapped += (_, _) => Guard.Run("поиск", _actions.Search);
        center.Children.Add(search);
        _apps = Panel(HorizontalAlignment.Center, gap);
        center.Children.Add(_apps);

        _right = Panel(HorizontalAlignment.Right, gap);
        _right.Children.Add(Track(UpdateButton()));
        var chevron = Track(Item(ItemShape.Circle, Ui.Icon("chevron-up", D("icon.dock"), Ui.Brush(_t, "color.accent"))));
        chevron.Tapped += (_, _) => Guard.Run("трей", _actions.Tray);
        _right.Children.Add(chevron);
        _right.Children.Add(Track(Capsule()));

        _root.Children.Add(_left);
        _root.Children.Add(center);
        _root.Children.Add(_right);
        _curtain = new Image { Stretch = Stretch.Fill, Visibility = Visibility.Collapsed };
        _win.Content = new Grid { Children = { _root, _curtain } };
        SetApps(_groups);
    }

    static StackPanel Panel(HorizontalAlignment a, double gap) =>
        new() { Orientation = Orientation.Horizontal, HorizontalAlignment = a, Spacing = gap };

    static StackPanel Row(double spacing, params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = spacing };
        foreach (var c in children) row.Children.Add(c);
        return row;
    }

    FrameworkElement Track(FrameworkElement el) { _items.Add((el, WallTransform(el))); return el; }

    enum ItemShape { Square, Circle, Capsule }

    /// <summary>Элемент дока: подложка (обои или заливка), рамка, содержимое; hover — яркая рамка.</summary>
    Grid Item(ItemShape shape, UIElement content, bool accent = false, double width = 0, bool hover = true)
    {
        double size = D("size.dock");
        var radius = new CornerRadius(shape == ItemShape.Square ? D("radius.square") : size / 2);
        var stroke = Ui.Brush(_t, "color.stroke");
        var strokeHover = Ui.Brush(_t, "color.strokeHover");
        var surface = new Border
        {
            CornerRadius = radius,
            BorderThickness = new Thickness(1),
            BorderBrush = accent ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : stroke,
            Background = accent ? Ui.Brush(_t, "color.accent") : Ui.Brush(_t, "color.surface"),
        };
        var grid = new Grid { Height = size, Children = { surface }, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        if (shape != ItemShape.Capsule) grid.Width = size;
        else if (width > 0) grid.Width = width;
        if (!accent && hover)
        {
            grid.PointerEntered += (_, _) => Guard.Run("hover", () => surface.BorderBrush = strokeHover);
            grid.PointerExited += (_, _) => Guard.Run("hover", () => surface.BorderBrush = grid.Tag as Brush ?? stroke);
        }
        if (content is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
            fe.HorizontalAlignment = shape == ItemShape.Capsule ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            if (shape == ItemShape.Capsule) fe.Margin = new Thickness(18, 0, 18, 0);
        }
        grid.Children.Add(content);
        return grid;
    }

    /// <summary>Кусок размытых обоев под элементом: картинка 1/Scale растягивается и сдвигается преобразованием.</summary>
    CompositeTransform? WallTransform(FrameworkElement el)
    {
        if (_wall == null || el is not Grid g || g.Children[0] is not Border surface || surface.Background is SolidColorBrush { Color.A: 255 }) return null;
        var tr = new CompositeTransform { ScaleX = WallBlur.Scale / _s, ScaleY = WallBlur.Scale / _s };
        var brush = new ImageBrush { ImageSource = _wall, Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, Transform = tr };
        g.Children.Insert(0, new Border { CornerRadius = surface.CornerRadius, Background = brush });
        return tr;
    }

    /// <summary>
    /// «Пуск» с откликом (просьба владельца: кнопка слишком статична). Наведение — свечение, как у видимых приложений,
    /// круг чуть больше, атом поворачивается; нажатие — круг «вдавливается», отпускание — пружинит обратно.
    /// Переходы — motion.fast на композиторе (ScaleTransition, RotationTransition, OpacityTransition), без таймеров;
    /// в Eco длительность 0 — состояния меняются мгновенно, без анимации.
    /// </summary>
    Grid StartButton()
    {
        double size = D("size.dock"), ms = D("motion.fast");
        var icon = Ui.Icon("atom", D("icon.dock"), Ui.Brush(_t, "color.accentInk"));
        var start = Item(ItemShape.Circle, icon, accent: true);
        var glowColor = _t.Color("color.glow");
        var glow = new Ellipse
        {
            Width = size + 2 * Pad, Height = size + 2 * Pad, Margin = new Thickness(-Pad), IsHitTestVisible = false,
            Opacity = 0, OpacityTransition = Fade(),
            Fill = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(glowColor.A, glowColor.R, glowColor.G, glowColor.B), Offset = 0.55 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0, glowColor.R, glowColor.G, glowColor.B), Offset = 1 },
                },
            },
        };
        start.Children.Insert(0, glow);
        Canvas.SetZIndex(glow, -1);
        _glowItems.Add(start);

        float half = (float)size / 2, iconHalf = (float)D("icon.dock") / 2;
        start.CenterPoint = new System.Numerics.Vector3(half, half, 0);
        icon.CenterPoint = new System.Numerics.Vector3(iconHalf, iconHalf, 0);
        if (ms > 0)
        {
            start.ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(ms) };
            icon.RotationTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(ms * 2) };
        }

        bool over = false, down = false;
        void State()
        {
            float k = down ? 0.9f : over ? 1.06f : 1f;
            start.Scale = new System.Numerics.Vector3(k, k, 1);
            glow.Opacity = over || down ? 1 : 0;
            icon.Rotation = over ? 60 : 0;
        }
        start.PointerEntered += (_, _) => Guard.Run("Пуск: наведение", () => { over = true; State(); });
        start.PointerExited += (_, _) => Guard.Run("Пуск: наведение", () => { over = down = false; State(); });
        start.PointerPressed += (_, _) => Guard.Run("Пуск: нажатие", () => { down = true; State(); });
        start.PointerReleased += (_, _) => Guard.Run("Пуск: нажатие", () => { down = false; State(); });
        start.PointerCaptureLost += (_, _) => Guard.Run("Пуск: нажатие", () => { down = false; State(); });
        start.PointerCanceled += (_, _) => Guard.Run("Пуск: нажатие", () => { over = down = false; State(); });
        return start;
    }

    /// <summary>Переход прозрачности длиной motion.fast; в Eco (0 мс) — null, смена мгновенная.</summary>
    ScalarTransition? Fade() => D("motion.fast") > 0 ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(D("motion.fast")) } : null;

    /// <summary>
    /// Секция капсулы: нажатие — на всю её полосу, от середины зазора до середины следующего, на всю высоту капсулы
    /// (раньше — только по самому значку). Наведение — подсвечена вся эта полоса заливкой accentSoft, как активное приложение:
    /// внутри рамки капсулы, у крайних секций — её скругление снаружи. Капсула целиком не подсвечивается.
    /// («Таблетка» внутри секции у узкой секции сети выглядела овалом — замечание владельца 01.11.)
    /// </summary>
    Grid Section(UIElement child, double left, double right, bool first = false, bool last = false)
    {
        double r = D("size.dock") / 2 - 1;
        var glow = new Border
        {
            Margin = new Thickness(first ? 1 : 0, 1, last ? 1 : 0, 1),
            CornerRadius = new CornerRadius(first ? r : 0, last ? r : 0, last ? r : 0, first ? r : 0),
            Background = Ui.Brush(_t, "color.accentSoft"),
            Opacity = 0, OpacityTransition = Fade(), IsHitTestVisible = false,
        };
        // Отступы — у содержимого, а не Padding секции: подсветка должна занять всю полосу.
        if (child is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
            fe.HorizontalAlignment = HorizontalAlignment.Center;
            fe.Margin = new Thickness(left, 0, right, 0);
        }
        var section = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { glow, child } };
        section.PointerEntered += (_, _) => Guard.Run("наведение", () => glow.Opacity = 1);
        section.PointerExited += (_, _) => Guard.Run("наведение", () => glow.Opacity = 0);
        section.PointerCaptureLost += (_, _) => Guard.Run("наведение", () => glow.Opacity = 0);
        return section;
    }

    /// <summary>
    /// Обновление Windows ждёт перезагрузки — значок системного трея, на скрытой панели его не видно.
    /// Круг VOID владельца (design/icons/apps/update.svg) перед кнопкой трея, только пока перезагрузка нужна.
    /// </summary>
    Grid UpdateButton()
    {
        double size = D("size.dock");
        _update = Item(ItemShape.Circle, new Image { Source = AppIcons.Void("update", (int)Math.Ceiling(size * _s)), Width = size, Height = size });
        var surface = (Border)_update.Children[0];
        surface.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Canvas.SetZIndex(surface, 1);
        _update.Visibility = _updateNeeded ? Visibility.Visible : Visibility.Collapsed;
        _update.Tapped += (_, e) => Guard.Run("обновление", () => { e.Handled = true; _actions.WindowsUpdate(); });
        return _update;
    }

    /// <summary>Капсула справа по моку: сеть · звук · батарея · % · язык · часы.</summary>
    Grid Capsule()
    {
        var text2 = Ui.Brush(_t, "color.text2");
        _netIcon = new Border();
        _volumeIcon = new Border();
        _batteryIcon = new Border();
        _battery = Ui.Label("", Ui.Text, 13, text2);
        _lang = Ui.Label("", Ui.Text, 13, text2);
        _clock = Ui.Label("00:00", Ui.Mono, D("fontSize.trayClock"), Ui.Brush(_t, "color.text"));

        // Края — прежние 18 px от рамки, между значками — прежние 12 px, поровну соседним секциям.
        const double edge = 18, half = 6;
        var net = Section(_netIcon, edge, half, first: true);
        net.Tapped += (_, e) => Guard.Run("сеть", () => { e.Handled = true; _actions.QuickSettings(); });
        var volume = Section(_volumeIcon, half, half);
        volume.Tapped += (_, e) => Guard.Run("звук", () => { e.Handled = true; _actions.QuickSettings(); });
        volume.PointerWheelChanged += (_, e) => Guard.Run("громкость", () =>
        {
            e.Handled = true;
            _actions.Volume(e.GetCurrentPoint(volume).Properties.MouseWheelDelta);
        });
        var battery = Section(Row(4, _batteryIcon, _battery), half, half);
        battery.Tapped += (_, e) => Guard.Run("батарея", () => { e.Handled = true; _actions.QuickSettings(); });
        var lang = Section(_lang, half, half);
        lang.Tapped += (_, e) => Guard.Run("язык", () => { e.Handled = true; _actions.Language(); });
        var clock = Section(_clock, half, edge, last: true);
        clock.Tapped += (_, e) => Guard.Run("часы", () => { e.Handled = true; _actions.Notifications(); });

        var row = Row(0, net, volume, battery, lang, clock);
        var el = Item(ItemShape.Capsule, row, hover: false);
        // Секции — на всю капсулу: без внутренних полей Item и на всю высоту.
        row.Margin = new Thickness(0);
        row.VerticalAlignment = VerticalAlignment.Stretch;
        SetIcon(_netIcon, _netName);
        SetIcon(_volumeIcon, _volumeName);
        SetIcon(_batteryIcon, _batteryName);
        _battery.Text = _batteryText;
        _lang.Text = _langText;
        return el;
    }

    // Последние значения капсулы — переживают перестройку дока (смена режима, обои).
    string _netName = "wifi-off", _volumeName = "volume-mid", _batteryName = "battery", _batteryText = "", _langText = "";

    void SetIcon(Border? b, string name) { if (b != null) b.Child = Ui.Icon(name, 19, Ui.Brush(_t, "color.accent")); }

    public void SetTime(DateTime now) { if (_clock != null) _clock.Text = now.ToString("HH:mm"); }

    public void SetBattery(int percent, bool ac)
    {
        _batteryName = BatteryIcon.For(percent, ac);
        _batteryText = percent <= 100 ? percent + "%" : "";
        SetIcon(_batteryIcon, _batteryName);
        if (_battery != null) _battery.Text = _batteryText;
    }

    /// <summary>Значок громкости по уровню, как в системе: без звука, 1, 2 или 3 волны.</summary>
    public void SetVolume(bool available, float level, bool muted)
    {
        _volumeName = !available || muted || level <= 0.001f ? "volume-3" : level < 0.34f ? "volume-low" : level < 0.67f ? "volume-mid" : "volume-high";
        SetIcon(_volumeIcon, _volumeName);
    }

    public void SetNetwork(string icon) { _netName = icon; SetIcon(_netIcon, icon); }

    bool _updateNeeded, _modeMark;
    Ellipse? _modeMarkEl;

    /// <summary>Пометка «вручную / закреплено» на кнопке режима — без перестройки дока.</summary>
    public void SetModeMark(bool on)
    {
        _modeMark = on;
        if (_modeMarkEl != null) _modeMarkEl.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }


    public void SetUpdateNeeded(bool on)
    {
        if (_updateNeeded == on) return;
        _updateNeeded = on;
        if (_update == null) return;
        _update.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        // Правая группа стала шире или уже — пересчитать, сколько кругов приложений помещается.
        SetApps(_groups);
    }

    public void SetLanguage(string text) { _langText = text; if (_lang != null) _lang.Text = text; }

    // ---------- Приложения

    /// <summary>Круг приложения: подложка, иконка, подсветка активного и полоска-индикатор.</summary>
    sealed class AppView
    {
        public required AppGroup Group;
        public required Grid Root;
        public required Border Surface;
        public required Border Highlight;
        public required Rectangle Mark;
        public required Ellipse Glow;
        public CompositeTransform? Wall;
    }

    /// <summary>Приложения: закреплённые на панели задач и запущенные. Не помещаются — круг «ещё» со списком.</summary>
    public void SetApps(List<AppGroup> groups)
    {
        _groups = groups;
        if (_apps == null) return;
        var visible = groups.Where(g => g.Pinned || g.Windows.Count > 0).ToList();
        int capacity = Capacity();
        var shown = visible.Count <= capacity ? visible : visible.Take(Math.Max(0, capacity - 1)).ToList();
        var rest = visible.Skip(shown.Count).ToList();

        // Состав тот же — обновить состояние на месте (активация окон приходит часто, наведение не сбивается).
        if (shown.Select(g => g.Key).SequenceEqual(_views.Select(v => v.Group.Key)) && (rest.Count > 0) == (_more != null))
        {
            for (int i = 0; i < shown.Count; i++) { _views[i].Group = shown[i]; UpdateView(_views[i]); }
            if (_more != null) _more.Tag = rest;
            RefreshPreview();
            return;
        }

        // Состав сменился посреди перетаскивания (окно открылось или закрылось) — перетаскивание отменяется.
        _drag = null;
        _dragging = false;
        foreach (var v in _views) _items.RemoveAll(x => x.El == v.Root);
        if (_more != null) _items.RemoveAll(x => x.El == _more);
        _views.Clear();
        _apps.Children.Clear();
        _more = null;
        foreach (var g in shown)
        {
            var v = AppButton(g);
            v.Wall = WallTransform(v.Root);
            _items.Add((v.Root, v.Wall));
            _views.Add(v);
            _apps.Children.Add(v.Root);
            UpdateView(v);
        }
        if (rest.Count > 0)
        {
            var more = Item(ItemShape.Circle, Ui.Icon("dots", D("icon.dock"), Ui.Brush(_t, "color.accent")));
            more.Tag = rest;
            more.Tapped += (_, _) => Guard.Run("ещё", () => Menus.Groups(more, (List<AppGroup>)more.Tag, _actions));
            _items.Add((more, WallTransform(more)));
            _apps.Children.Add(more);
            _more = more;
        }
        _lastRects = [];
        RefreshPreview();
    }

    /// <summary>Сколько кругов приложений помещается: центр не должен заходить на левую и правую группы.</summary>
    int Capacity()
    {
        double size = D("size.dock"), gap = D("space.dockGap"), side = D("space.dockSide");
        double width = _mon.Width / _s - 2 * side;
        _left.Measure(new Windows.Foundation.Size(double.PositiveInfinity, size));
        _right.Measure(new Windows.Foundation.Size(double.PositiveInfinity, size));
        double sideGroup = Math.Max(_left.DesiredSize.Width, _right.DesiredSize.Width) + gap;
        double centerFree = width - 2 * sideGroup - size - D("size.dockSearch") - 2 * gap;
        return Math.Max(1, (int)Math.Floor((centerFree + gap) / (size + gap)));
    }

    AppView AppButton(AppGroup g)
    {
        double size = D("size.dock"), icon = D("icon.app");
        var exe = g.Exe ?? g.Windows.FirstOrDefault()?.Exe;
        var voidIcon = Shell.IconFor(g.AppId, exe, g.Name);
        UIElement content = voidIcon != null
            // Иконка VOID — круг целиком: на весь круг дока, рамка и подсветка — поверх.
            ? new Image { Source = AppIcons.Void(voidIcon, (int)Math.Ceiling(size * _s)), Width = size, Height = size }
            : AppIcons.Native(g.AppId, exe) is { } bmp
                ? new Image { Source = bmp, Width = icon, Height = icon }
                : Ui.Icon("app-window", D("icon.dock"), Ui.Brush(_t, "color.accent"));
        var root = Item(ItemShape.Circle, content);
        var surface = (Border)root.Children[0];
        if (voidIcon != null)
        {
            surface.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            Canvas.SetZIndex(surface, 2);
        }
        // Подсветка активного приложения — «небольшая область», как у системной панели.
        var highlight = new Border { CornerRadius = surface.CornerRadius, Background = Ui.Brush(_t, "color.accentSoft"), Visibility = Visibility.Collapsed };
        root.Children.Insert(1, highlight);
        Canvas.SetZIndex(highlight, 1);
        var mark = new Rectangle { Height = 3, RadiusX = 1.5, RadiusY = 1.5, VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, -7) };
        root.Children.Add(mark);
        // Свечение — окно приложения видно на основном экране (несколько окон рядом — светятся все).
        var glowColor = _t.Color("color.glow");
        var glow = new Ellipse
        {
            Width = size + 2 * Pad, Height = size + 2 * Pad, Margin = new Thickness(-Pad), Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Fill = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(glowColor.A, glowColor.R, glowColor.G, glowColor.B), Offset = 0.55 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0, glowColor.R, glowColor.G, glowColor.B), Offset = 1 },
                },
            },
        };
        root.Children.Insert(0, glow);
        Canvas.SetZIndex(glow, -1);
        var v = new AppView { Group = g, Root = root, Surface = surface, Highlight = highlight, Mark = mark, Glow = glow };
        root.Tapped += (_, _) => Guard.Run("приложение", () =>
        {
            if (_dragEnded) { _dragEnded = false; return; } // отпускание после перетаскивания — не клик
            _previewWin?.Hide(); _previewShow.Stop(); _actions.AppClick(v.Group);
        });
        root.PointerPressed += (_, e) => Guard.Run("перетаскивание", () => DragPress(v, e));
        root.PointerMoved += (_, e) => Guard.Run("перетаскивание", () => DragMove(v, e));
        root.PointerReleased += (_, e) => Guard.Run("перетаскивание", () => DragEnd(v, e, commit: true));
        root.PointerCanceled += (_, e) => Guard.Run("перетаскивание", () => DragEnd(v, e, commit: false));
        // Захват снимается и при обычном отпускании (порядок событий не гарантирован): кнопка отпущена — это конец
        // перетаскивания, ещё нажата — захват отняли (окно, меню), отмена.
        root.PointerCaptureLost += (_, e) => Guard.Run("перетаскивание", () =>
            DragEnd(v, e, commit: !e.GetCurrentPoint(v.Root).Properties.IsLeftButtonPressed));
        root.RightTapped += (_, e) => Guard.Run("меню приложения", () =>
        {
            e.Handled = true;
            _previewWin?.Hide(); _previewShow.Stop();
            _actions.AppMenu(v.Group, root);
        });
        root.PointerEntered += (_, _) => Guard.Run("наведение", () =>
        {
            _hovered = v;
            _previewHide.Stop();
            if (v.Group.Windows.Count == 0) { _previewWin?.Hide(); return; }
            Arm(_previewShow, (_previewWin?.Visible ?? false) ? 0 : 400);
        });
        root.PointerExited += (_, _) => Guard.Run("наведение", () =>
        {
            if (_hovered == v) _hovered = null;
            _previewShow.Stop();
            Arm(_previewHide, 300);
        });
        return v;
    }

    // ---------- Перетаскивание закреплённых

    /// <summary>
    /// Порядок закреплённых — перетаскиванием, как на системной панели (просьба владельца 2026-11-15). Нажатие на закреплённый
    /// круг и сдвиг больше DragStart DIP — круг едет за указателем, соседи раздвигаются на место; отпускание — новый порядок
    /// ядру (PinOrder, свой файл). Запущенные незакреплённые и круг «ещё» не двигаются. Нажатие без сдвига — клик, как раньше.
    /// </summary>
    const double DragStart = 6; // DIP: дрожание руки при клике не начинает перетаскивание
    AppView? _drag;
    bool _dragging, _dragEnded;
    double _dragDownX, _dragGrab;
    int _dragFrom, _dragTo;

    void DragPress(AppView v, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _dragEnded = false;
        if (!v.Group.Pinned || !e.GetCurrentPoint(v.Root).Properties.IsLeftButtonPressed) return;
        _drag = v;
        _dragging = false;
        _dragDownX = e.GetCurrentPoint(_apps).Position.X;
        _dragGrab = e.GetCurrentPoint(v.Root).Position.X;
    }

    void DragMove(AppView v, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_drag != v) return;
        double x = e.GetCurrentPoint(_apps).Position.X;
        if (!_dragging)
        {
            if (Math.Abs(x - _dragDownX) < DragStart) return;
            if (!v.Root.CapturePointer(e.Pointer)) { _drag = null; return; }
            _dragging = true;
            _dragFrom = _dragTo = _views.IndexOf(v);
            _previewWin?.Hide(); _previewShow.Stop();
            Canvas.SetZIndex(v.Root, 10);
        }
        e.Handled = true;
        double step = v.Root.ActualWidth + _apps.Spacing;
        int pinned = _views.TakeWhile(p => p.Group.Pinned).Count();
        double left = x - _dragGrab;
        _dragTo = Math.Clamp((int)Math.Round(left / step), 0, pinned - 1);
        for (int i = 0; i < pinned; i++)
        {
            double shift = i == _dragFrom ? left - _dragFrom * step
                : _dragFrom < _dragTo && i > _dragFrom && i <= _dragTo ? -step
                : _dragTo < _dragFrom && i >= _dragTo && i < _dragFrom ? step : 0;
            Shift(_views[i].Root, shift);
        }
        UpdateRegionAndWall(); // смещение — RenderTransform, раскладка не меняется: регион и обои за кругами — вручную
    }

    void DragEnd(AppView v, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e, bool commit)
    {
        if (_drag != v) return;
        bool dragged = _dragging;
        _drag = null;
        _dragging = false;
        if (!dragged) return;
        e.Handled = true;
        _dragEnded = commit; // Tapped после отпускания пропустить
        v.Root.ReleasePointerCapture(e.Pointer);
        Canvas.SetZIndex(v.Root, 0);
        var order = _views.TakeWhile(p => p.Group.Pinned).Select(p => p.Group.AppId).ToList();
        foreach (var p in _views) Shift(p.Root, 0);
        if (commit && _dragTo != _dragFrom)
        {
            var id = order[_dragFrom];
            order.RemoveAt(_dragFrom);
            order.Insert(_dragTo, id);
            _actions.PinsReordered(order); // ядро пересоберёт док в новом порядке
        }
        _lastRects = [];
        UpdateRegionAndWall();
    }

    static void Shift(FrameworkElement el, double x)
    {
        if (el.RenderTransform is not TranslateTransform t) el.RenderTransform = t = new TranslateTransform();
        t.X = x;
    }

    /// <summary>
    /// Индикатор, как у системной панели: активное — длинная полоска и подсветка круга; запущенное — короткая полоска;
    /// окно просит внимания — короткая акцентная.
    /// </summary>
    void UpdateView(AppView v)
    {
        var g = v.Group;
        bool running = g.Windows.Count > 0;
        v.Mark.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        v.Mark.Width = g.Active ? 16 : 6;
        v.Mark.Fill = Ui.Brush(_t, g.Active || g.Flashing ? "color.accent" : "color.text3");
        v.Highlight.Visibility = g.Active ? Visibility.Visible : Visibility.Collapsed;
        v.Glow.Visibility = g.OnScreen ? Visibility.Visible : Visibility.Collapsed;
        var border = Ui.Brush(_t, g.Active ? "color.strokeHover" : "color.stroke");
        v.Root.Tag = border;
        v.Surface.BorderBrush = border;
    }

    void ShowPreview()
    {
        var v = _hovered;
        if (v == null || v.Group.Windows.Count == 0) return;
        PreviewWin().Show(_t, v.Group, ScreenRect(v.Root), _mon, _s, _top);
    }

    /// <summary>Состав окон изменился, пока предпросмотр на экране, — перерисовать или спрятать.</summary>
    void RefreshPreview()
    {
        if (!(_previewWin?.Visible ?? false)) return;
        var v = _views.FirstOrDefault(x => x.Group.Key == _previewWin?.GroupKey);
        if (v == null || v.Group.Windows.Count == 0) { _previewWin?.Hide(); return; }
        _previewWin!.Show(_t, v.Group, ScreenRect(v.Root), _mon, _s, _top);
    }

    /// <summary>Прямоугольник элемента в физических пикселях экрана.</summary>
    Native.RECT ScreenRect(FrameworkElement el)
    {
        var p = el.TransformToVisual(_root).TransformPoint(default);
        double side = D("space.dockSide");
        int x = _mon.Left + (int)((side + p.X) * _s), y = _top + (int)((Pad + p.Y) * _s);
        return new Native.RECT { Left = x, Top = y, Right = x + (int)(el.ActualWidth * _s), Bottom = y + (int)(el.ActualHeight * _s) };
    }

    // ---------- Окно, шторка, полный экран

    /// <summary>Положение окна, резерв рабочей области (appbar), регион кликов.</summary>
    public void Layout()
    {
        if (_t == null) return; // док ещё не построен
        (_mon, _s) = Native.PrimaryMonitor();
        double size = D("size.dock"), bottom = D("space.dockBottom");
        int h = (int)Math.Ceiling((Pad + size + bottom) * _s);
        _top = _mon.Bottom - h;
        _app.MoveAndResize(new RectInt32(_mon.Left, _top, _mon.Width, h));
        // Резерв рабочей области — от верха элементов, запас под свечение окна не резервирует.
        AppBar.Set(_mon, _top + (int)Math.Round(Pad * _s));
        _lastRects = [];
        SetApps(_groups);
    }

    /// <summary>
    /// Шторка: снимок полосы экрана под доком закрывает её целиком (регион окна — весь прямоугольник), док — выше панели
    /// задач. Панель, показанная под шторкой, не видна; окна, которые она откроет (список значков, список переходов), —
    /// новые окна поверх всех, они видны.
    /// </summary>
    public async Task CurtainOn()
    {
        if (_hiddenForFullScreen) return;
        int w = _mon.Width, h = _mon.Bottom - _top;
        var px = Native.CaptureScreen(_mon.Left, _top, w, h);
        _curtain.Source = Ui.Bitmap(px, w, h);
        _curtain.Visibility = Visibility.Visible;
        _curtainOn = true;
        Native.SetHitRegion(Hwnd, [new Native.RECT { Right = w, Bottom = h }]);
        Native.SetWindowPos(Hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        await Frames(2);
    }

    public void CurtainOff()
    {
        if (!_curtainOn) return;
        _curtainOn = false;
        _curtain.Visibility = Visibility.Collapsed;
        _curtain.Source = null;
        _lastRects = [];
        UpdateRegionAndWall();
    }

    /// <summary>Дождаться n кадров композиции (шторка должна быть на экране до показа панели); не дольше 150 мс.</summary>
    static Task Frames(int n)
    {
        var tcs = new TaskCompletionSource();
        int left = n;
        EventHandler<object>? h = null;
        h = (_, _) => Guard.Run("кадр", () =>
        {
            if (--left > 0) return;
            CompositionTarget.Rendering -= h;
            tcs.TrySetResult();
        });
        CompositionTarget.Rendering += h; // guard: обработчик в Guard
        return Task.WhenAny(tcs.Task, Task.Delay(150));
    }

    /// <summary>Поднять док над окном, которое только что стало поверх всех (лаунчер): язык, часы и приложения видны.</summary>
    public void Raise() =>
        Native.SetWindowPos(Hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    /// <summary>Полноэкранное приложение на основном дисплее — док прячется (ABN_FULLSCREENAPP).</summary>
    public bool HiddenForFullScreen => _hiddenForFullScreen;

    public void SetFullScreen(bool on)
    {
        if (on)
        {
            // Explorer шлёт ABN_FULLSCREENAPP и для своих окон («Пуск», представление задач): прячемся, только если переднее
            // окно — не окно оболочки Windows и закрывает весь основной дисплей.
            var fg = Native.GetForegroundWindow();
            // Лаунчер — окно оболочки на весь экран: док под ним не прячется (иначе пропадали язык и часы, фаза 7).
            Native.GetWindowThreadProcessId(fg, out uint pid);
            if (pid == Environment.ProcessId) return;
            var cls = Native.ClassName(fg);
            Native.GetWindowRect(fg, out var r);
            bool covers = r.Left <= _mon.Left && r.Top <= _mon.Top && r.Right >= _mon.Right && r.Bottom >= _mon.Bottom;
            if (!covers || cls is "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame"
                or "Progman" or "WorkerW" or "Shell_TrayWnd" or "ControlCenterWindow")
            {
                Log.Info("док", $"ABN_FULLSCREENAPP без полноэкранного окна ({cls}, {r.Width}×{r.Height}) — док не прячу");
                return;
            }
            Log.Info("док", $"полноэкранное окно {cls}");
        }
        if (on == _hiddenForFullScreen) return;
        _hiddenForFullScreen = on;
        if (on) _previewWin?.Hide();
        Native.ShowWindow(Hwnd, on ? Native.SW_HIDE : Native.SW_SHOWNA);
        Log.Info("док", on ? "полноэкранное приложение — док скрыт" : "док снова виден");
    }

    void UpdateRegionAndWall()
    {
        if (_curtainOn) return;
        double side = D("space.dockSide"), pad = Pad;
        double top = (_top - _mon.Top) / _s;
        var rects = new List<Native.RECT>(_items.Count);
        var apps = _views.Select(v => v.Root).ToHashSet();
        foreach (var (el, tr) in _items)
        {
            if (el.XamlRoot == null || el.Visibility != Visibility.Visible) continue;
            var p = el.TransformToVisual(_root).TransformPoint(default);
            double x = p.X + side, y = p.Y + pad;
            // Элемент плюс 8 DIP снизу под индикатор запуска; у приложений — ещё кольцо свечения.
            double g = apps.Contains(el) || _glowItems.Contains(el) ? pad : 0;
            rects.Add(new Native.RECT
            {
                Left = (int)Math.Floor((x - g) * _s) - 1, Top = (int)Math.Floor((y - g) * _s) - 1,
                Right = (int)Math.Ceiling((x + el.ActualWidth + g) * _s) + 1, Bottom = (int)Math.Ceiling((y + el.ActualHeight + Math.Max(8, g)) * _s),
            });
            if (tr != null) { tr.TranslateX = -x; tr.TranslateY = -(top + y); }
        }
        if (rects.SequenceEqual(_lastRects)) return;
        _lastRects = rects;
        Native.SetHitRegion(Hwnd, rects);
    }
}

/// <summary>Свои меню (правая кнопка на «Пуске», «ещё»): MenuFlyout в отдельном окне-попапе.</summary>
public static class Menus
{
    public static void Show(FrameworkElement anchor, IEnumerable<(string Text, Action? Do)> items)
    {
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false, Placement = FlyoutPlacementMode.Top };
        foreach (var (text, act) in items)
        {
            if (act == null && text == "-") { menu.Items.Add(new MenuFlyoutSeparator()); continue; }
            var item = new MenuFlyoutItem { Text = text, IsEnabled = act != null };
            if (act != null) item.Click += (_, _) => Guard.Run("меню: " + text, act);
            menu.Items.Add(item);
        }
        menu.ShowAt(anchor);
    }

    /// <summary>Приложения, которые не поместились в док.</summary>
    public static void Groups(FrameworkElement anchor, List<AppGroup> groups, IDockActions actions) =>
        Show(anchor, groups.Select(g => (g.Name + (g.Windows.Count > 0 ? $" ({g.Windows.Count})" : ""), (Action?)(() => actions.AppClick(g)))).ToList()!);
}
