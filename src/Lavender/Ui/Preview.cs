using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Lavender;

/// <summary>
/// Предпросмотр окон приложения при наведении на его круг в доке — как у системной панели задач: живые миниатюры DWM
/// (DwmRegisterThumbnail рисует окно поверх нашей карточки), заголовок, «×» закрывает окно, клик — переключает на окно.
/// Окно без активации, поверх всех; миниатюры регистрируются только пока предпросмотр на экране (в простое — ноль).
/// У свёрнутого окна DWM показывает последний кадр — как на системной панели.
/// </summary>
public sealed class Preview
{
    readonly Window _win;
    readonly AppWindow _app;
    readonly IntPtr _hwnd;
    readonly List<IntPtr> _thumbs = [];
    public string? GroupKey { get; private set; }
    public bool Visible { get; private set; }

    /// <summary>Наведение на сам предпросмотр — док не прячет его, пока указатель здесь.</summary>
    public Action<bool>? PointerInside;
    public Action<IntPtr>? Activate;
    public Action<IntPtr>? CloseWindow;

    public Preview()
    {
        (_win, _app, _hwnd) = Ui.NewWindow(topmost: true);
        _app.Closing += (_, e) => Guard.Run("предпросмотр", () => e.Cancel = true);
    }

    /// <summary>anchor — круг приложения в физических пикселях экрана; dockTop — верх окна дока.</summary>
    public void Show(Tokens t, AppGroup g, Native.RECT anchor, Native.RECT mon, double s, int dockTop)
    {
        ClearThumbs();
        GroupKey = g.Key;
        double pad = t.Num("space.gap"), gap = t.Num("space.gap"), w = t.Num("size.previewWidth"), h = t.Num("size.previewHeight");
        const double title = 28, between = 6, closeSize = 28;
        var windows = g.Windows.Take(6).ToList();
        int n = Math.Max(1, windows.Count);
        double W = 2 * pad + n * w + (n - 1) * gap, H = 2 * pad + title + between + h;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = gap };
        var text = Ui.Brush(t, "color.text"); var text3 = Ui.Brush(t, "color.text3");
        foreach (var win in windows)
        {
            var hwnd = win.Hwnd;
            var caption = Ui.Label(string.IsNullOrWhiteSpace(win.Title) ? g.Name : win.Title, Ui.Text, t.Num("fontSize.caption"), text);
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            caption.MaxWidth = w - closeSize - 8;
            caption.Margin = new Thickness(6, 0, 0, 0);
            // Крестик как у системного предпросмотра: крупная зона нажатия, подсветка при наведении.
            var closeBg = new Border { CornerRadius = new CornerRadius(t.Num("radius.button")), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            var close = new Grid
            {
                Width = closeSize, Height = closeSize, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Children = { closeBg, Ui.Icon("x", 16, text) },
            };
            var closeHover = Ui.Brush(t, "color.strokeHover");
            close.PointerEntered += (_, _) => Guard.Run("крестик", () => closeBg.Background = closeHover);
            close.PointerExited += (_, _) => Guard.Run("крестик", () => closeBg.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent));
            close.Tapped += (_, e) => Guard.Run("закрыть окно", () => { e.Handled = true; CloseWindow?.Invoke(hwnd); });
            var head = new Grid { Height = title, Children = { caption, close } };
            // Миниатюру рисует DWM поверх слота — и у свёрнутых окон (последний кадр), как на системной панели.
            var slot = new Border
            {
                Height = h, CornerRadius = new CornerRadius(t.Num("radius.inner")), BorderThickness = new Thickness(1),
                BorderBrush = Ui.Brush(t, "color.stroke"), Background = Ui.Brush(t, "color.surfaceInner"),
            };
            var itemBg = new Border { CornerRadius = new CornerRadius(t.Num("radius.inner")), Margin = new Thickness(-4) };
            var item = new Grid { Width = w, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Children = { itemBg, new StackPanel { Spacing = between, Children = { head, slot } } } };
            var itemHover = Ui.Brush(t, "color.accentSoft");
            item.PointerEntered += (_, _) => Guard.Run("предпросмотр", () => itemBg.Background = itemHover);
            item.PointerExited += (_, _) => Guard.Run("предпросмотр", () => itemBg.Background = null);
            item.Tapped += (_, _) => Guard.Run("предпросмотр: окно", () => Activate?.Invoke(hwnd));
            row.Children.Add(item);
        }
        var card = new Border
        {
            Padding = new Thickness(pad), CornerRadius = new CornerRadius(t.Num("radius.card")), BorderThickness = new Thickness(1),
            BorderBrush = Ui.Brush(t, "color.stroke"), Background = Ui.Brush(t, "color.surfaceStart"), Child = row,
            RequestedTheme = ElementTheme.Dark,
        };
        card.PointerEntered += (_, _) => Guard.Run("предпросмотр", () => PointerInside?.Invoke(true));
        card.PointerExited += (_, _) => Guard.Run("предпросмотр", () => PointerInside?.Invoke(false));
        _win.Content = card;

        int pw = (int)Math.Ceiling(W * s), ph = (int)Math.Ceiling(H * s);
        int x = Math.Clamp((anchor.Left + anchor.Right) / 2 - pw / 2, mon.Left + 8, mon.Right - 8 - pw);
        int y = dockTop - ph - (int)(8 * s);
        _app.MoveAndResize(new RectInt32(x, y, pw, ph));

        for (int i = 0; i < windows.Count; i++)
        {
            if (Native.DwmRegisterThumbnail(_hwnd, windows[i].Hwnd, out var thumb) != 0) continue;
            _thumbs.Add(thumb);
            Native.DwmQueryThumbnailSourceSize(thumb, out var src);
            double sw = w * s - 2, sh = h * s - 2;
            double k = src.W > 0 && src.H > 0 ? Math.Min(sw / src.W, sh / src.H) : 1;
            int tw = (int)(src.W * k), th = (int)(src.H * k);
            int left = (int)((pad + i * (w + gap)) * s + 1 + (sw - tw) / 2), top = (int)((pad + title + between) * s + 1 + (sh - th) / 2);
            var props = new Native.DWM_THUMBNAIL_PROPERTIES
            {
                Flags = Native.DWM_TNP_RECTDESTINATION | Native.DWM_TNP_VISIBLE | Native.DWM_TNP_OPACITY | Native.DWM_TNP_SOURCECLIENTAREAONLY,
                Destination = new Native.RECT { Left = left, Top = top, Right = left + tw, Bottom = top + th },
                Opacity = 255, Visible = 1, SourceClientAreaOnly = 0,
            };
            Native.DwmUpdateThumbnailProperties(thumb, ref props);
        }
        _app.Show(false);
        Visible = true;
    }

    public void Hide()
    {
        if (!Visible) return;
        ClearThumbs();
        _app.Hide();
        Visible = false;
        GroupKey = null;
    }

    void ClearThumbs()
    {
        foreach (var t in _thumbs) Native.DwmUnregisterThumbnail(t);
        _thumbs.Clear();
    }
}
