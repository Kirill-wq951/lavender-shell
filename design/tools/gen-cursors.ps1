<#
.SYNOPSIS
    Курсоры Spark: SVG из design/cursors/spark → .cur и .ani (фаза 8).
.DESCRIPTION
    Рисует средствами Windows (WPF, design/tools/lib/svg-wpf.ps1).
    Статичные курсоры — .cur с размерами 32, 48, 64, 96, 128 (Windows берёт нужный по размеру указателя и масштабу).
    «Занят» и «Фоновая работа» — .ani, 12 кадров по 0,1 с: за 1,2 с звезда поворачивается на 180° (у четырёхлучевой
    звезды это полный оборот по виду) и проходит один цикл прозрачности 1 → 0,45 → 1, как dur 2,4 с / 1,2 с у владельца.
    -Preview дополнительно пишет лист всех курсоров на тёмном и светлом фоне (PNG) для проверки глазом.
    Запуск — Windows PowerShell (STA). Нужен для apply-cursor.ps1; в git собранные файлы не кладутся.
.EXAMPLE
    powershell -STA -File design\tools\gen-cursors.ps1 -OutDir $env:TEMP\spark -Preview $env:TEMP\spark.png
#>
param(
    [Parameter(Mandatory)][string]$OutDir,
    [string]$Preview
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\svg-wpf.ps1"
$src = Join-Path (Split-Path $PSScriptRoot) 'cursors\spark'
$meta = Get-Content (Join-Path $src 'cursors.json') -Raw -Encoding UTF8 | ConvertFrom-Json
New-Item -ItemType Directory -Force $OutDir | Out-Null

function Get-CurBytes([xml]$svg, [int[]]$sizes, [double]$t, [int[]]$hot) {
    $images = foreach ($z in $sizes) { , @($z, (Get-IconDib (Render-Svg $svg $z $t) $z)) }
    $ms = [IO.MemoryStream]::new()
    Write-IconFile $ms 2 $images $hot
    , $ms.ToArray()
}

function Write-Chunk([IO.BinaryWriter]$w, [string]$id, [byte[]]$data) {
    $w.Write([Text.Encoding]::ASCII.GetBytes($id)); $w.Write([int]$data.Length); $w.Write($data)
    if ($data.Length % 2) { $w.Write([byte]0) }
}

$frames = 12; $jiffies = 6   # 12 × 0,1 с
$staticSizes = 32, 48, 64, 96, 128
$aniSizes = 32, 48, 64
$sheet = @()
foreach ($p in $meta.PSObject.Properties) {
    $name = $p.Name; $m = $p.Value
    [xml]$svg = Get-Content (Join-Path $src $m.file) -Raw -Encoding UTF8
    $hot = [int[]]$m.hotspot
    if ($m.animated) {
        $fram = [IO.MemoryStream]::new(); $fw = [IO.BinaryWriter]::new($fram)
        $fw.Write([Text.Encoding]::ASCII.GetBytes('fram'))
        foreach ($f in 0..($frames - 1)) { Write-Chunk $fw 'icon' (Get-CurBytes $svg $aniSizes ($f * 0.1) $hot) }
        $fw.Flush()
        $anih = [IO.MemoryStream]::new(); $aw = [IO.BinaryWriter]::new($anih)
        # cbSize, nFrames, nSteps, iWidth, iHeight, iBitCount, nPlanes, iDispRate, bfAttributes (1 = кадры — .ico/.cur)
        foreach ($v in 36, $frames, $frames, 0, 0, 0, 0, $jiffies, 1) { $aw.Write([int]$v) }
        $aw.Flush()
        $body = [IO.MemoryStream]::new(); $bw = [IO.BinaryWriter]::new($body)
        $bw.Write([Text.Encoding]::ASCII.GetBytes('ACON'))
        Write-Chunk $bw 'anih' $anih.ToArray()
        $bw.Write([Text.Encoding]::ASCII.GetBytes('LIST')); $bw.Write([int]$fram.Length); $bw.Write($fram.ToArray())
        $bw.Flush()
        $ow = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $OutDir "$($name.ToLower()).ani")))
        $ow.Write([Text.Encoding]::ASCII.GetBytes('RIFF')); $ow.Write([int]$body.Length); $ow.Write($body.ToArray()); $ow.Close()
    } else {
        [IO.File]::WriteAllBytes((Join-Path $OutDir "$($name.ToLower()).cur"), (Get-CurBytes $svg $staticSizes 0 $hot))
    }
    $sheet += , @($name, $svg, $hot)
}
Write-Host "$($sheet.Count) курсоров -> $OutDir"

if ($Preview) {
    # Лист: каждый курсор в 64 px на тёмном (color.bg) и светлом фоне, горячая точка — красная
    $cell = 80; $cols = $sheet.Count
    $dv = [Windows.Media.DrawingVisual]::new(); $dc = $dv.RenderOpen()
    $dc.DrawRectangle((Get-SvgBrush '#09080e' 1 @{}), $null, [Windows.Rect]::new(0, 0, $cols * $cell, $cell))
    $dc.DrawRectangle((Get-SvgBrush '#f2f2f2' 1 @{}), $null, [Windows.Rect]::new(0, $cell, $cols * $cell, $cell))
    for ($i = 0; $i -lt $cols; $i++) {
        foreach ($row in 0, 1) {
            $dc.PushTransform([Windows.Media.TranslateTransform]::new($i * $cell + 8, $row * $cell + 8))
            Draw-Svg $dc $sheet[$i][1] 64
            $dc.DrawEllipse((Get-SvgBrush '#ff3040' 1 @{}), $null, [Windows.Point]::new($sheet[$i][2][0] * 2, $sheet[$i][2][1] * 2), 1.2, 1.2)
            $dc.Pop()
        }
    }
    $dc.Close()
    $rtb = [Windows.Media.Imaging.RenderTargetBitmap]::new($cols * $cell, 2 * $cell, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($dv)
    $enc = [Windows.Media.Imaging.PngBitmapEncoder]::new(); $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($rtb))
    $fs = [IO.File]::Create($Preview); $enc.Save($fs); $fs.Close()
    Write-Host "Лист: $Preview"
}
