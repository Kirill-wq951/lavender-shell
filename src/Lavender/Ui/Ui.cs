using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.UI;

namespace Lavender;

public static partial class Ui
{
    public static SolidColorBrush Brush(Tokens t, string path)
    {
        var (a, r, g, b) = t.Color(path);
        return new SolidColorBrush(Color.FromArgb(a, r, g, b));
    }

    static FontFamily Font(string file, string family) => new("ms-appx:///Assets/Fonts/" + file + "#" + family);

    static FontFamily? _text, _mono;
    public static FontFamily Text => _text ??= Font("Onest.ttf", "Onest");
    public static FontFamily Mono => _mono ??= Font("JetBrainsMono.ttf", "JetBrains Mono");

    /// <summary>Иконка Tabler: контур 24×24, линия 2, масштаб под size.</summary>
    public static FrameworkElement Icon(string name, double size, Brush brush)
    {
        var ip = Icons.All[name];
        var path = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), ip.Data),
            Stroke = ip.Filled ? null : brush,
            Fill = ip.Filled ? brush : null,
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
    }

    /// <summary>
    /// Минимальные шаблоны TextBox и ScrollViewer — только области, без которых элемент не работает. Стандартные рисуют свои
    /// рамки, фон, кнопку очистки и полосы прокрутки по ресурсам темы (словарь XamlControlsResources в оболочке не подключён);
    /// вид поля и списка лаунчера — свой, по токенам.
    /// </summary>
    static ControlTemplate? _plainTextBox, _plainScroll;

    public static ControlTemplate PlainTextBox => _plainTextBox ??= Template(
        """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TextBox">
          <ScrollViewer x:Name="ContentElement" Padding="{TemplateBinding Padding}" IsTabStop="False" ZoomMode="Disabled"
                        HorizontalScrollMode="Auto" HorizontalScrollBarVisibility="Hidden"
                        VerticalScrollMode="Disabled" VerticalScrollBarVisibility="Disabled">
            <ScrollViewer.Template>
              <ControlTemplate TargetType="ScrollViewer">
                <ScrollContentPresenter x:Name="ScrollContentPresenter" Margin="{TemplateBinding Padding}" />
              </ControlTemplate>
            </ScrollViewer.Template>
          </ScrollViewer>
        </ControlTemplate>
        """);

    public static ControlTemplate PlainScrollViewer => _plainScroll ??= Template(
        """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollViewer">
          <ScrollContentPresenter x:Name="ScrollContentPresenter" Margin="{TemplateBinding Padding}" />
        </ControlTemplate>
        """);

    /// <summary>XamlReader.Load отдаёт объект WinRT: в NativeAOT обычное приведение типа не работает, нужен As&lt;T&gt;.</summary>
    static ControlTemplate Template(string xaml) => WinRT.CastExtensions.As<ControlTemplate>(XamlReader.Load(xaml));

    public static TextBlock Label(string text, FontFamily font, double size, Brush brush) =>
        new() { Text = text, FontFamily = font, FontSize = size, Foreground = brush, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Окно без рамки и заголовка, не в Alt+Tab, без активации по клику; прозрачный фон.</summary>
    public static (Window Win, AppWindow App, IntPtr Hwnd) NewWindow(bool topmost)
    {
        var w = new Window { SystemBackdrop = new TransparentBackdrop() };
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(w);
        var app = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        // Презентер не трогаем: SetBorderAndTitleBar(false, false) оставляет белую полосу рамки.
        w.ExtendsContentIntoTitleBar = true;
        // Сразу после входа в систему переключатель окон ещё не готов, и вызов бросает «SetShownInSwitchers failed»
        // (так оболочка упала при автозапуске 2026-10-30). Из Alt+Tab окно и так убирает WS_EX_TOOLWINDOW ниже.
        try { app.IsShownInSwitchers = false; }
        catch (Exception e) { Log.Warn("окна", "IsShownInSwitchers: " + e.Message); }
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE,
            Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        var style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE);
        Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE,
            (style & ~(Native.WS_CAPTION | Native.WS_THICKFRAME | Native.WS_SYSMENU | Native.WS_MINMAX)) | Native.WS_POPUP);
        Native.SetWindowPos(hwnd, topmost ? Native.HWND_TOPMOST : IntPtr.Zero, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_FRAMECHANGED | (topmost ? 0 : Native.SWP_NOZORDER));
        int none = Native.DWMWCP_DONOTROUND, noBorder = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref none, 4);
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_BORDER_COLOR, ref noBorder, 4);
        // Без рамки DWM под клиентской областью — чёрный фон; растянутая «рамка» берёт прозрачный фон окна.
        var m = new Native.MARGINS { L = -1, R = -1, T = -1, B = -1 };
        Native.DwmExtendFrameIntoClientArea(hwnd, ref m);
        return (w, app, hwnd);
    }

    /// <summary>Размытые обои в масштабе 1/WallBlur.Scale экрана (способ B, docs/architecture.md п. 3).</summary>
    public static async Task<WriteableBitmap?> BlurredWallpaper(Tokens t, int screenW, int screenH)
    {
        var path = WallBlur.WallpaperPath();
        if (path == null) return null;
        int w = Math.Max(1, screenW / WallBlur.Scale), h = Math.Max(1, screenH / WallBlur.Scale);
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenReadAsync();
        var dec = await BitmapDecoder.CreateAsync(stream);
        double k = Math.Max((double)w / dec.PixelWidth, (double)h / dec.PixelHeight);
        uint sw = (uint)Math.Ceiling(dec.PixelWidth * k), sh = (uint)Math.Ceiling(dec.PixelHeight * k);
        var tr = new BitmapTransform
        {
            ScaledWidth = sw, ScaledHeight = sh, InterpolationMode = BitmapInterpolationMode.Fant,
            Bounds = new BitmapBounds { X = (sw - (uint)w) / 2, Y = (sh - (uint)h) / 2, Width = (uint)w, Height = (uint)h },
        };
        var data = await dec.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, tr,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        var px = data.DetachPixelData();
        WallBlur.Blur(px, w, h, (int)Math.Round(t.Num("backdrop.blur") / WallBlur.Scale));
        return Bitmap(px, w, h);
    }

    public static WriteableBitmap Bitmap(byte[] bgraPremultiplied, int w, int h)
    {
        var bmp = new WriteableBitmap(w, h);
        using (var s = bmp.PixelBuffer.AsStream()) s.Write(bgraPremultiplied, 0, bgraPremultiplied.Length);
        bmp.Invalidate();
        return bmp;
    }
}

/// <summary>Полностью прозрачный фон окна WinUI (кисть системного компоновщика с нулевой альфой).</summary>
public sealed partial class TransparentBackdrop : SystemBackdrop
{
    static Windows.UI.Composition.Compositor? _compositor;
    static object? _queue;

    [StructLayout(LayoutKind.Sequential)] struct DispatcherQueueOptions { public int dwSize, threadType, apartmentType; }
    [LibraryImport("CoreMessaging.dll")] private static partial int CreateDispatcherQueueController(DispatcherQueueOptions o, out IntPtr controller);

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        if (_compositor == null)
        {
            // Системному компоновщику нужна очередь Windows.System на этом потоке.
            if (Windows.System.DispatcherQueue.GetForCurrentThread() == null)
            {
                CreateDispatcherQueueController(new DispatcherQueueOptions { dwSize = 12, threadType = 2, apartmentType = 0 }, out var ctrl);
                _queue = ctrl;
            }
            _compositor = new Windows.UI.Composition.Compositor();
        }
        target.SystemBackdrop = _compositor.CreateColorBrush(Color.FromArgb(0, 0, 0, 0));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        target.SystemBackdrop = null;
        base.OnTargetDisconnected(target);
    }
}
