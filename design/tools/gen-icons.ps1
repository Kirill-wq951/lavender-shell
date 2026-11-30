<#
.SYNOPSIS
    ICO для ярлыков из SVG иконок приложений VOID (фаза 8).
.DESCRIPTION
    Рисует средствами Windows (WPF, design/tools/lib/svg-wpf.ps1). Размеры 16, 20, 24, 32, 40, 48, 64, 96, 128 — DIB,
    256 — PNG (так хранит Windows). По умолчанию — только иконки без ICO и те, что заданы в -Names.
    Пишет рядом с SVG: design/icons/apps/<имя>.ico. -Preview — лист всех размеров (PNG) для проверки глазом.
.EXAMPLE
    powershell -STA -File design\tools\gen-icons.ps1 -Names powershell -Preview $env:TEMP\icons.png
#>
param(
    [string[]]$Names = @(),
    [string]$Preview
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\svg-wpf.ps1"
$dir = Join-Path (Split-Path $PSScriptRoot) 'icons\apps'
$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256

$todo = Get-ChildItem $dir -Filter *.svg | Where-Object { $_.BaseName -ne 'update' -and ($_.BaseName -in $Names -or -not (Test-Path (Join-Path $dir "$($_.BaseName).ico"))) }
$done = @()
foreach ($f in $todo) {
    [xml]$svg = Get-Content $f.FullName -Raw -Encoding UTF8
    $images = foreach ($z in $sizes) {
        $px = Render-Svg $svg $z
        , @($z, $(if ($z -ge 256) { Get-PngBytes $px $z } else { Get-IconDib $px $z }))
    }
    $out = [IO.File]::Create((Join-Path $dir "$($f.BaseName).ico"))
    Write-IconFile $out 1 $images $null
    $out.Close()
    $done += , @($f.BaseName, $svg)
    Write-Host "$($f.BaseName).ico"
}

if ($Preview -and $done) {
    $w = ($sizes | Measure-Object -Sum).Sum + 8 * $sizes.Count
    $dv = [Windows.Media.DrawingVisual]::new(); $dc = $dv.RenderOpen()
    $dc.DrawRectangle((Get-SvgBrush '#09080e' 1 @{}), $null, [Windows.Rect]::new(0, 0, $w, 264 * $done.Count))
    for ($i = 0; $i -lt $done.Count; $i++) {
        $x = 0
        foreach ($z in $sizes) {
            $dc.PushTransform([Windows.Media.TranslateTransform]::new($x, $i * 264 + 4)); Draw-Svg $dc $done[$i][1] $z; $dc.Pop()
            $x += $z + 8
        }
    }
    $dc.Close()
    $rtb = [Windows.Media.Imaging.RenderTargetBitmap]::new($w, 264 * $done.Count, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($dv)
    $enc = [Windows.Media.Imaging.PngBitmapEncoder]::new(); $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($rtb))
    $fs = [IO.File]::Create($Preview); $enc.Save($fs); $fs.Close()
    Write-Host "Лист: $Preview"
}
