using System.IO;
namespace Lavender;

/// <summary>
/// Размытие статичных обоев (способ B). Обои уменьшаются в Scale раз, размываются трижды прямоугольным
/// фильтром (≈ гауссово) и хранятся маленьким буфером; растягивает их уже кисть стека при рисовании.
/// Считается один раз при старте и при смене обоев или дисплея — в простое не стоит ничего.
/// </summary>
public static class WallBlur
{
    public const int Scale = 4;

    /// <summary>Путь к текущим обоям (как их хранит Windows).</summary>
    public static string? WallpaperPath()
    {
        var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
        return File.Exists(p) ? p : null;
    }

    /// <summary>Размывает BGRA-буфер на месте. radius — в пикселях уменьшенного изображения.</summary>
    public static void Blur(byte[] px, int w, int h, int radius)
    {
        if (radius < 1) return;
        var tmp = new byte[px.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxH(px, tmp, w, h, radius);
            BoxV(tmp, px, w, h, radius);
        }
    }

    static void BoxH(byte[] src, byte[] dst, int w, int h, int r)
    {
        int win = 2 * r + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w * 4;
            for (int c = 0; c < 4; c++)
            {
                int sum = 0;
                for (int k = -r; k <= r; k++) sum += src[row + Math.Clamp(k, 0, w - 1) * 4 + c];
                for (int x = 0; x < w; x++)
                {
                    dst[row + x * 4 + c] = (byte)(sum / win);
                    sum += src[row + Math.Min(x + r + 1, w - 1) * 4 + c] - src[row + Math.Max(x - r, 0) * 4 + c];
                }
            }
        }
    }

    static void BoxV(byte[] src, byte[] dst, int w, int h, int r)
    {
        int win = 2 * r + 1, stride = w * 4;
        for (int x = 0; x < w; x++)
            for (int c = 0; c < 4; c++)
            {
                int col = x * 4 + c, sum = 0;
                for (int k = -r; k <= r; k++) sum += src[Math.Clamp(k, 0, h - 1) * stride + col];
                for (int y = 0; y < h; y++)
                {
                    dst[y * stride + col] = (byte)(sum / win);
                    sum += src[Math.Min(y + r + 1, h - 1) * stride + col] - src[Math.Max(y - r, 0) * stride + col];
                }
            }
    }
}
