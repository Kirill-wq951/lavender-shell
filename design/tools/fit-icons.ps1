<#
.SYNOPSIS
    Выравнивает знаки иконок приложений VOID: одинаковый размер, по центру круга, одна толщина линии.
.DESCRIPTION
    Знак — всё, что в SVG после двух кругов подложки. Границы знака — по отрисовке (design/tools/lib/svg-wpf.ps1, с толщиной
    линий), потом знак оборачивается в <g transform="translate scale">: большая сторона = -Size единиц из 64, центр границ — в
    центр круга (32, 32). Толщина: все stroke-width знака умножаются так, чтобы базовая линия 1,7 на экране стала -Stroke.
    Повторный запуск на уже выровненном файле почти ничего не меняет (размер и центр уже те).
    Просьба владельца 2026-11-15: все знаки — как у ChatGPT и Claude (почти до края), чуть жирнее, Telegram — по центру.
.EXAMPLE
    powershell -STA -File design\tools\fit-icons.ps1 -Names telegram,chrome
#>
param(
    [string[]]$Names = @(),
    [double]$Size = 40,
    [double]$Stroke = 2.6,
    [string[]]$Skip = @('chatgpt', 'claude'),
    [string[]]$Optical = @('telegram', 'acrobat')
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\svg-wpf.ps1"
$dir = Join-Path (Split-Path $PSScriptRoot) 'icons\apps'
$ns = 'http://www.w3.org/2000/svg'
$inv = [Globalization.CultureInfo]::InvariantCulture

# Границы знака в единицах 64×64: отрисовка ×4 без подложки, пиксели с альфой > 8.
function Get-GlyphBounds([xml]$svg) {
    $copy = $svg.Clone()
    $circles = @($copy.DocumentElement.ChildNodes | Where-Object { $_.LocalName -eq 'circle' } | Select-Object -First 2)
    foreach ($c in $circles) { [void]$copy.DocumentElement.RemoveChild($c) }
    $z = 256
    $px = Render-Svg $copy $z
    $minX = $z; $minY = $z; $maxX = -1; $maxY = -1; $sum = 0.0; $sx = 0.0; $sy = 0.0
    for ($y = 0; $y -lt $z; $y++) {
        for ($x = 0; $x -lt $z; $x++) {
            $a = $px[($y * $z + $x) * 4 + 3]
            if ($a -gt 8) {
                if ($x -lt $minX) { $minX = $x }; if ($x -gt $maxX) { $maxX = $x }
                if ($y -lt $minY) { $minY = $y }; if ($y -gt $maxY) { $maxY = $y }
                $sum += $a; $sx += $a * ($x + 0.5); $sy += $a * ($y + 0.5)
            }
        }
    }
    $k = 64.0 / $z
    [pscustomobject]@{ X = $minX * $k; Y = $minY * $k; W = ($maxX + 1 - $minX) * $k; H = ($maxY + 1 - $minY) * $k
        MX = $sx / $sum * $k; MY = $sy / $sum * $k }
}

function Set-Wrapper([xml]$svg, [double]$k, [double]$cx, [double]$cy) {
    $root = $svg.DocumentElement
    $wrap = $root.ChildNodes | Where-Object { $_.LocalName -eq 'g' -and $_.GetAttribute('data-fit') -eq '1' } | Select-Object -First 1
    if (-not $wrap) {
        $seen = 0; $glyph = @()
        foreach ($n in @($root.ChildNodes)) {
            if ($seen -ge 2) { $glyph += $n } elseif ($n.LocalName -eq 'circle') { $seen++ }
        }
        $wrap = $svg.CreateElement('g', $ns)
        $wrap.SetAttribute('data-fit', '1')
        foreach ($n in $glyph) { [void]$root.RemoveChild($n); if ($n.NodeType -eq 'Element') { [void]$wrap.AppendChild($n) } }
        [void]$root.AppendChild($wrap)
        $wrap.SetAttribute('transform', 'translate(0 0) scale(1)')
    }
    # Новое преобразование поверх прежнего: p' = k·(p − c) + 32 в координатах, где уже действует старое.
    $old = $wrap.GetAttribute('transform')
    $m = [regex]::Match($old, 'translate\(([-\d.]+) ([-\d.]+)\) scale\(([-\d.]+)\)')
    $ot = [double]::Parse($m.Groups[1].Value, $inv); $oy = [double]::Parse($m.Groups[2].Value, $inv); $os = [double]::Parse($m.Groups[3].Value, $inv)
    $s = $os * $k; $tx = $k * ($ot - $cx) + 32; $ty = $k * ($oy - $cy) + 32
    $wrap.SetAttribute('transform', [string]::Format($inv, 'translate({0:0.###} {1:0.###}) scale({2:0.####})', $tx, $ty, $s))
    return $s
}

function Scale-Strokes($node, [double]$f) {
    foreach ($el in @($node.SelectNodes('descendant-or-self::*'))) {
        if ($el.HasAttribute('stroke-width')) {
            $el.SetAttribute('stroke-width', ([double]::Parse($el.GetAttribute('stroke-width'), $inv) * $f).ToString('0.###', $inv))
        }
    }
}

$files = Get-ChildItem $dir -Filter *.svg | Where-Object { $_.BaseName -notin $Skip -and (-not $Names -or $_.BaseName -in $Names) }
foreach ($f in $files) {
    [xml]$svg = Get-Content $f.FullName -Raw -Encoding UTF8
    $b = Get-GlyphBounds $svg
    $k = $Size / [math]::Max($b.W, $b.H)
    $scale = Set-Wrapper $svg $k ($b.X + $b.W / 2) ($b.Y + $b.H / 2)
    $wrap = $svg.DocumentElement.ChildNodes | Where-Object { $_.LocalName -eq 'g' -and $_.GetAttribute('data-fit') -eq '1' }
    # Толщина: базовая 1,7 в исходных единицах знака × итоговый масштаб должна стать $Stroke на экране 64.
    # Базовая — первая заданная толщина знака (стиль группы или контур); на экране она = толщина × все масштабы от элемента
    # до обёртки. Остальные толщины — в той же пропорции, детали остаются тоньше или толще, как нарисованы.
    $first = $wrap.SelectSingleNode('descendant-or-self::*[@stroke-width]')
    if ($first) {
        $visual = [double]::Parse($first.GetAttribute('stroke-width'), $inv)
        for ($el = $first; $el -ne $null -and $el -ne $svg.DocumentElement; $el = $el.ParentNode) {
            foreach ($m in [regex]::Matches($el.GetAttribute('transform'), 'scale\(([-\d.]+)')) { $visual *= [double]::Parse($m.Groups[1].Value, $inv) }
        }
        Scale-Strokes $wrap ($Stroke / $visual)
    }
    # Линии стали толще — границы чуть шире: второй проход только по размеру и центру.
    # Несимметричные знаки (-Optical) — в центр круга центр масс, а не центр границ: у самолёта Telegram масса справа
    # по верхней границе силуэт выглядел визуально смещённым.
    $b = Get-GlyphBounds $svg
    [void](Set-Wrapper $svg ($Size / [math]::Max($b.W, $b.H)) ($b.X + $b.W / 2) ($b.Y + $b.H / 2))
    if ($f.BaseName -in $Optical) { $b = Get-GlyphBounds $svg; [void](Set-Wrapper $svg 1 $b.MX $b.MY) }
    $settings = [Xml.XmlWriterSettings]@{ OmitXmlDeclaration = $true; Encoding = [Text.UTF8Encoding]::new($false) }
    $w = [Xml.XmlWriter]::Create($f.FullName, $settings); $svg.Save($w); $w.Close()
    Write-Host ("{0,-14} знак {1:0.0}×{2:0.0} → {3}" -f $f.BaseName, $b.W, $b.H, $Size)
}
