<#
.SYNOPSIS
    Обои VOID «волны» в точном разрешении экрана — из векторного описания мока (design/mocks/void.html, .wallpaper).
.DESCRIPTION
    Систему не меняет, только пишет PNG. Цвета — токены full.color.bg / wallGlowA / wallGlowB / wallWave / wallWaveLine.
    Отличия от мока (просьба владельца 2026-11-01 «улучши немного»):
    - считается в точном разрешении, без сжатия — нет мыла и артефактов WebP;
    - мелкий треугольный дизеринг ±1 уровень: на тёмных градиентах нет полос;
    - у двух широких волн тонкий светлый край сверху (цвет волны + 12% акцента) — глубина без смены композиции;
    - насыщенность ×1,4 и яркость ×0,92 — как на картинке владельца (волна #191224, свечение #170d21, фон #07060d).
    Композиция — как в моке: вьюбокс 1440×810, заполнение экрана с обрезкой по центру (как object-fit: cover).
.EXAMPLE
    .\design\tools\gen-wallpaper.ps1 -Out $env:TEMP\void-waves.png
#>
param(
    [int]$Width = 1920,
    [int]$Height = 1080,
    [Parameter(Mandatory)][string]$Out,
    # Подгонка к картинке владельца (2026-11-01): насыщеннее в фиолет и чуть темнее, чем токены мока.
    [double]$Saturation = 1.4,
    [double]$Gain = 0.92
)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$tokens = Get-Content (Join-Path $root 'design\tokens.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$c = $tokens.full.color
function Hex([string]$h) { [Convert]::ToInt32($h.TrimStart('#').Substring(0, 6), 16) }

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class VoidWallpaper
{
    static double R(int c) { return (c >> 16) & 255; }
    static double G(int c) { return (c >> 8) & 255; }
    static double B(int c) { return c & 255; }

    public static void Render(int w, int h, string path, int bg, int glowA, int glowB, int wave, int line, int accent, double sat, double gain)
    {
        var r = new double[w * h]; var g = new double[w * h]; var b = new double[w * h];
        for (int i = 0; i < w * h; i++) { r[i] = R(bg); g[i] = G(bg); b[i] = B(bg); }

        // Радиальные градиенты как в CSS мока: нижний слой — второй в списке (у правого нижнего угла), верхний — первый.
        Glow(r, g, b, w, h, 0.89, 1.05, 0.39, 0.34, 0.90, glowB);
        Glow(r, g, b, w, h, 0.18, 0.19, 0.47, 0.57, 0.95, glowA);

        // Вьюбокс 1440×810 → экран, как object-fit: cover.
        double k = Math.Max(w / 1440.0, h / 810.0), ox = (w - 1440 * k) / 2, oy = (h - 810 * k) / 2;
        Func<double, double, PointF> P = (x, y) => new PointF((float)(ox + x * k), (float)(oy + y * k));

        // Пути мока; «S» развёрнуто в явные контрольные точки (отражение предыдущей).
        var p1 = new[] { P(-140, 692), P(240, 500), P(525, 796), P(925, 605), P(1325, 414), P(1245, 445), P(1610, 563) };
        var p2 = new[] { P(-150, 774), P(280, 604), P(575, 870), P(1000, 688), P(1425, 506), P(1300, 567), P(1610, 671) };
        var p3 = new[] { P(715, -90), P(910, 210), P(1070, 144), P(1535, 401) };
        var p4 = new[] { P(690, -100), P(890, 152), P(1090, 150), P(1510, 340) };

        int rim = Mix(wave, accent, 0.12);
        Stroke(r, g, b, w, h, p1, 89 * k, wave, 1.0);
        Rim(r, g, b, w, h, p1, 89 * k, k, rim);
        Stroke(r, g, b, w, h, p2, 24 * k, line, 1.0);
        Stroke(r, g, b, w, h, p3, 130 * k, wave, 1.0);
        Rim(r, g, b, w, h, p3, 130 * k, k, rim);
        Stroke(r, g, b, w, h, p4, 19 * k, line, 1.0);

        // Насыщенность вокруг яркости и общая яркость.
        for (int i = 0; i < w * h; i++)
        {
            double l = 0.2126 * r[i] + 0.7152 * g[i] + 0.0722 * b[i];
            r[i] = (l + (r[i] - l) * sat) * gain; g[i] = (l + (g[i] - l) * sat) * gain; b[i] = (l + (b[i] - l) * sat) * gain;
        }

        // Дизеринг: треугольный шум ±1 уровень, детерминированный (одинаковый файл при каждом запуске).
        var rnd = new Random(20261101);
        var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        var row = new byte[data.Stride];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                row[x * 3 + 0] = Q(b[i] + rnd.NextDouble() - rnd.NextDouble());
                row[x * 3 + 1] = Q(g[i] + rnd.NextDouble() - rnd.NextDouble());
                row[x * 3 + 2] = Q(r[i] + rnd.NextDouble() - rnd.NextDouble());
            }
            Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, data.Stride);
        }
        bmp.UnlockBits(data);
        bmp.Save(path, ImageFormat.Png);
        bmp.Dispose();
    }

    static byte Q(double v) { return (byte)Math.Max(0, Math.Min(255, Math.Round(v))); }

    static int Mix(int a, int c, double t)
    {
        return ((int)Math.Round(R(a) + (R(c) - R(a)) * t) << 16) | ((int)Math.Round(G(a) + (G(c) - G(a)) * t) << 8) | (int)Math.Round(B(a) + (B(c) - B(a)) * t);
    }

    /// radial-gradient(ellipse RX% RY% at CX% CY%, color 0%, transparent END%).
    static void Glow(double[] r, double[] g, double[] b, int w, int h, double cx, double cy, double rx, double ry, double end, int col)
    {
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double dx = (x + 0.5 - cx * w) / (rx * w), dy = (y + 0.5 - cy * h) / (ry * h);
                double a = 1 - Math.Sqrt(dx * dx + dy * dy) / end;
                if (a <= 0) continue;
                int i = y * w + x;
                r[i] += (R(col) - r[i]) * a; g[i] += (G(col) - g[i]) * a; b[i] += (B(col) - b[i]) * a;
            }
    }

    /// Покрытие обводки кривой Безье (сглаживание GDI+) → смешивание цвета с альфой alpha.
    static void Stroke(double[] r, double[] g, double[] b, int w, int h, PointF[] pts, double width, int col, double alpha)
    {
        using (var path = new GraphicsPath())
        {
            path.AddBeziers(pts);
            using (var pen = new Pen(Color.White, (float)width)) { pen.StartCap = LineCap.Flat; pen.EndCap = LineCap.Flat; Blend(r, g, b, w, h, gr => gr.DrawPath(pen, path), col, alpha); }
        }
    }

    /// Тонкий светлый край вдоль верхней кромки широкой волны: кривая, сдвинутая по нормали на полширины.
    static void Rim(double[] r, double[] g, double[] b, int w, int h, PointF[] pts, double width, double k, int col)
    {
        var edge = new System.Collections.Generic.List<PointF>();
        for (int s = 0; s + 3 < pts.Length; s += 3)
            for (int j = 0; j <= 200; j++)
            {
                double t = j / 200.0, u = 1 - t;
                double x = u * u * u * pts[s].X + 3 * u * u * t * pts[s + 1].X + 3 * u * t * t * pts[s + 2].X + t * t * t * pts[s + 3].X;
                double y = u * u * u * pts[s].Y + 3 * u * u * t * pts[s + 1].Y + 3 * u * t * t * pts[s + 2].Y + t * t * t * pts[s + 3].Y;
                double dx = 3 * u * u * (pts[s + 1].X - pts[s].X) + 6 * u * t * (pts[s + 2].X - pts[s + 1].X) + 3 * t * t * (pts[s + 3].X - pts[s + 2].X);
                double dy = 3 * u * u * (pts[s + 1].Y - pts[s].Y) + 6 * u * t * (pts[s + 2].Y - pts[s + 1].Y) + 3 * t * t * (pts[s + 3].Y - pts[s + 2].Y);
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-6) continue;
                double off = width / 2 - 1.0 * k; // внутри волны, у самой кромки
                edge.Add(new PointF((float)(x + dy / len * off), (float)(y - dx / len * off)));
            }
        using (var pen = new Pen(Color.White, (float)(1.4 * k))) { Blend(r, g, b, w, h, gr => gr.DrawLines(pen, edge.ToArray()), col, 0.55); }
    }

    static void Blend(double[] r, double[] g, double[] b, int w, int h, Action<Graphics> draw, int col, double alpha)
    {
        using (var mask = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var gr = Graphics.FromImage(mask))
            {
                gr.Clear(Color.Black);
                gr.SmoothingMode = SmoothingMode.AntiAlias;
                gr.PixelOffsetMode = PixelOffsetMode.HighQuality;
                draw(gr);
            }
            var data = mask.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var row = new byte[data.Stride];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                for (int x = 0; x < w; x++)
                {
                    double a = row[x * 4 + 2] / 255.0 * alpha; // красный канал маски = покрытие
                    if (a <= 0) continue;
                    int i = y * w + x;
                    r[i] += (R(col) - r[i]) * a; g[i] += (G(col) - g[i]) * a; b[i] += (B(col) - b[i]) * a;
                }
            }
            mask.UnlockBits(data);
        }
    }
}
'@

New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
[VoidWallpaper]::Render($Width, $Height, [IO.Path]::GetFullPath($Out), (Hex $c.bg), (Hex $c.wallGlowA), (Hex $c.wallGlowB),
    (Hex $c.wallWave), (Hex $c.wallWaveLine), (Hex $c.accent), $Saturation, $Gain)
Write-Host ("Обои: {0} ({1}×{2}, {3:N0} КБ)" -f $Out, $Width, $Height, ((Get-Item $Out).Length / 1KB))
