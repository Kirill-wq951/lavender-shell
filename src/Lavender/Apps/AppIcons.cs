using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lavender;

/// <summary>
/// Иконки приложений дока.
/// VOID — иконки приложений из набора владельца (design/icons/apps/*.svg → Assets\AppIcons, WindowRules.VoidIcons):
/// круг целиком, рисуется на весь круг дока. Остальные — родная иконка программы без изменений (решение владельца
/// 2026-10-30: никакой перекраски). Источник родной — IShellItemImageFactory: по AppUserModelID (shell:AppsFolder\…),
/// иначе по пути к exe. Кэш по ключу.
/// </summary>
public static unsafe partial class AppIcons
{
    const int Px = 48;
    static readonly Dictionary<string, ImageSource?> Cache = [];

    /// <summary>
    /// Иконка VOID по имени (claude, chrome, …): векторный SVG владельца, растеризуется ровно под размер круга в пикселях.
    /// (ICO через BitmapImage давал первый кадр 16 px, растянутый до 48, — мыло; ICO нужны только для ярлыков, фаза 8.)
    /// </summary>
    public static ImageSource Void(string id, int pixels)
    {
        var key = "void:" + id + ":" + pixels;
        if (Cache.TryGetValue(key, out var img) && img != null) return img;
        img = new SvgImageSource(new Uri($"ms-appx:///Assets/AppIcons/{id}.svg")) { RasterizePixelWidth = pixels, RasterizePixelHeight = pixels };
        Cache[key] = img;
        return img;
    }

    /// <summary>Родная иконка программы как есть; null — иконки нет.</summary>
    public static ImageSource? Native(string? aumid, string? exe)
    {
        var key = aumid ?? exe;
        if (key == null) return null;
        if (Cache.TryGetValue(key, out var bmp)) return bmp;
        byte[]? px = null;
        if (aumid != null) px = Load(@"shell:AppsFolder\" + aumid);
        if (px == null && exe != null) px = Load(exe);
        bmp = px == null ? null : Ui.Bitmap(px, Px, Px);
        Cache[key] = bmp;
        return bmp;
    }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, IntPtr bc, in Guid iid, out IntPtr item);
    [LibraryImport("gdi32.dll")] private static partial int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte* bits, BITMAPINFOHEADER* info, uint usage);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(IntPtr o);
    [LibraryImport("user32.dll")] private static partial IntPtr GetDC(IntPtr h);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(IntPtr h, IntPtr dc);
    static readonly Guid IID_IShellItemImageFactory = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");

    /// <summary>BGRA (предумноженная альфа), сверху вниз, Px × Px; null — иконки нет.</summary>
    static byte[]? Load(string parsingName)
    {
        if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, IID_IShellItemImageFactory, out var factory) != 0) return null;
        IntPtr hbmp = IntPtr.Zero;
        try
        {
            var getImage = (delegate* unmanaged[Stdcall]<IntPtr, SIZE, int, IntPtr*, int>)(*(*(void***)factory + 3));
            if (getImage(factory, new SIZE { W = Px, H = Px }, 0x4 /* SIIGBF_ICONONLY */, &hbmp) != 0 || hbmp == IntPtr.Zero) return null;
            var px = new byte[Px * Px * 4];
            var hdr = new BITMAPINFOHEADER { Size = sizeof(BITMAPINFOHEADER), Width = Px, Height = -Px, Planes = 1, BitCount = 32 };
            var dc = GetDC(IntPtr.Zero);
            int lines;
            fixed (byte* p = px) lines = GetDIBits(dc, hbmp, 0, Px, p, &hdr, 0);
            ReleaseDC(IntPtr.Zero, dc);
            return lines == Px ? px : null;
        }
        finally
        {
            if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
            Marshal.Release(factory);
        }
    }
}
