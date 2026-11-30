# Отрисовка SVG средствами WPF (фаза 8) — для курсоров (gen-cursors.ps1) и ICO ярлыков (gen-icons.ps1).
# Подключается dot-source. Нужен Windows PowerShell в STA.
#
# Подмножество SVG, которое встречается в файлах проекта: svg (viewBox), g, path, circle, ellipse, rect (rx);
# fill / stroke (цвет, none, url(#градиент)), stroke-width, stroke-linecap / -linejoin, opacity, fill-opacity,
# stroke-opacity — с наследованием от g и svg; transform translate / scale / rotate; linearGradient (единицы —
# доли рамки фигуры, как и по умолчанию в SVG) со stop-color / stop-opacity; defs.
# Анимации (курсоры): animateTransform rotate и animate opacity внутри g — по времени кадра $t.

Add-Type -AssemblyName PresentationCore, WindowsBase
$script:SvgInv = [Globalization.CultureInfo]::InvariantCulture

function SvgNum([string]$s) { [double]::Parse($s.Trim(), $script:SvgInv) }

function Get-SvgTransform([string]$t) {
    $list = foreach ($m in [regex]::Matches($t, '(\w+)\(([^)]*)\)')) {
        $a = @($m.Groups[2].Value -split '[\s,]+' | Where-Object { $_ } | ForEach-Object { SvgNum $_ })
        switch ($m.Groups[1].Value) {
            'translate' { [Windows.Media.TranslateTransform]::new($a[0], $(if ($a.Count -gt 1) { $a[1] } else { 0 })) }
            'scale' { [Windows.Media.ScaleTransform]::new($a[0], $(if ($a.Count -gt 1) { $a[1] } else { $a[0] })) }
            'rotate' { if ($a.Count -ge 3) { [Windows.Media.RotateTransform]::new($a[0], $a[1], $a[2]) } else { [Windows.Media.RotateTransform]::new($a[0]) } }
        }
    }
    # SVG применяет список к точке справа налево, TransformGroup — слева направо
    $g = [Windows.Media.TransformGroup]::new()
    for ($i = @($list).Count - 1; $i -ge 0; $i--) { $g.Children.Add(@($list)[$i]) }
    $g
}

function Get-SvgColor([string]$c, [double]$opacity) {
    $col = [Windows.Media.ColorConverter]::ConvertFromString($c)
    $col.A = [byte][Math]::Round($col.A * $opacity)
    $col
}

# Кисть по значению fill/stroke; $defs — градиенты по id
function Get-SvgBrush([string]$v, [double]$opacity, $defs) {
    if (-not $v -or $v -eq 'none') { return $null }
    if ($v -match '^url\(#(.+)\)$') {
        $g = $defs[$Matches[1]]
        if (-not $g) { return $null }
        $b = [Windows.Media.LinearGradientBrush]::new()
        $x1 = if ($g.HasAttribute('x1')) { SvgNum $g.GetAttribute('x1') } else { 0 }
        $y1 = if ($g.HasAttribute('y1')) { SvgNum $g.GetAttribute('y1') } else { 0 }
        $x2 = if ($g.HasAttribute('x2')) { SvgNum $g.GetAttribute('x2') } else { 1 }
        $y2 = if ($g.HasAttribute('y2')) { SvgNum $g.GetAttribute('y2') } else { 0 }
        $b.StartPoint = [Windows.Point]::new($x1, $y1); $b.EndPoint = [Windows.Point]::new($x2, $y2)
        foreach ($s in $g.ChildNodes) {
            if ($s.LocalName -ne 'stop') { continue }
            $off = if ($s.HasAttribute('offset')) { SvgNum ($s.GetAttribute('offset').TrimEnd('%')) } else { 0 }
            if ($s.GetAttribute('offset').EndsWith('%')) { $off /= 100 }
            $so = if ($s.HasAttribute('stop-opacity')) { SvgNum $s.GetAttribute('stop-opacity') } else { 1 }
            $sc = if ($s.HasAttribute('stop-color')) { $s.GetAttribute('stop-color') } else { '#000000' }
            $b.GradientStops.Add([Windows.Media.GradientStop]::new((Get-SvgColor $sc ($so * $opacity)), $off))
        }
        return $b
    }
    [Windows.Media.SolidColorBrush]::new((Get-SvgColor $v $opacity))
}

$script:SvgInherit = 'fill', 'stroke', 'stroke-width', 'stroke-linecap', 'stroke-linejoin', 'fill-opacity', 'stroke-opacity'

function Draw-SvgNode($dc, $node, [hashtable]$style, $defs, [double]$t) {
    foreach ($el in $node.ChildNodes) {
        if ($el.NodeType -ne 'Element' -or $el.LocalName -in 'defs', 'animate', 'animateTransform', 'title', 'desc') { continue }
        $st = $style.Clone()
        foreach ($a in $script:SvgInherit) { if ($el.HasAttribute($a)) { $st[$a] = $el.GetAttribute($a) } }
        $pushed = 0
        if ($el.HasAttribute('transform')) { $dc.PushTransform((Get-SvgTransform $el.GetAttribute('transform'))); $pushed++ }
        if ($el.HasAttribute('opacity')) { $dc.PushOpacity((SvgNum $el.GetAttribute('opacity'))); $pushed++ }
        if ($el.LocalName -eq 'g') {
            foreach ($an in $el.ChildNodes) {
                if ($an.LocalName -eq 'animateTransform') {
                    $from = @($an.GetAttribute('from') -split '\s+' | ForEach-Object { SvgNum $_ })
                    $to = SvgNum (($an.GetAttribute('to') -split '\s+')[0])
                    $dur = SvgNum ($an.GetAttribute('dur').TrimEnd('s'))
                    $angle = $from[0] + ($to - $from[0]) * (($t % $dur) / $dur)
                    $dc.PushTransform([Windows.Media.RotateTransform]::new($angle, $from[1], $from[2])); $pushed++
                } elseif ($an.LocalName -eq 'animate' -and $an.GetAttribute('attributeName') -eq 'opacity') {
                    $vals = @($an.GetAttribute('values') -split ';' | ForEach-Object { SvgNum $_ })
                    $dur = SvgNum ($an.GetAttribute('dur').TrimEnd('s'))
                    $p = (($t % $dur) / $dur) * ($vals.Count - 1); $i = [Math]::Min([int][Math]::Floor($p), $vals.Count - 2)
                    $dc.PushOpacity($vals[$i] + ($vals[$i + 1] - $vals[$i]) * ($p - $i)); $pushed++
                }
            }
            Draw-SvgNode $dc $el $st $defs $t
        } else {
            $geo = switch ($el.LocalName) {
                'path' { [Windows.Media.Geometry]::Parse($el.GetAttribute('d')) }
                'circle' { $r = SvgNum $el.GetAttribute('r'); [Windows.Media.EllipseGeometry]::new([Windows.Point]::new((SvgNum $el.GetAttribute('cx')), (SvgNum $el.GetAttribute('cy'))), $r, $r) }
                'ellipse' { [Windows.Media.EllipseGeometry]::new([Windows.Point]::new((SvgNum $el.GetAttribute('cx')), (SvgNum $el.GetAttribute('cy'))), (SvgNum $el.GetAttribute('rx')), (SvgNum $el.GetAttribute('ry'))) }
                'rect' {
                    $rx = if ($el.HasAttribute('rx')) { SvgNum $el.GetAttribute('rx') } else { 0 }
                    $ry = if ($el.HasAttribute('ry')) { SvgNum $el.GetAttribute('ry') } else { $rx }
                    $x = if ($el.HasAttribute('x')) { SvgNum $el.GetAttribute('x') } else { 0 }
                    $y = if ($el.HasAttribute('y')) { SvgNum $el.GetAttribute('y') } else { 0 }
                    [Windows.Media.RectangleGeometry]::new([Windows.Rect]::new($x, $y, (SvgNum $el.GetAttribute('width')), (SvgNum $el.GetAttribute('height'))), $rx, $ry)
                }
                default { $null }
            }
            if ($geo) {
                $fo = if ($st['fill-opacity']) { SvgNum $st['fill-opacity'] } else { 1 }
                $so = if ($st['stroke-opacity']) { SvgNum $st['stroke-opacity'] } else { 1 }
                $pen = $null
                $sb = Get-SvgBrush $st['stroke'] $so $defs
                if ($sb) {
                    $pen = [Windows.Media.Pen]::new($sb, $(if ($st['stroke-width']) { SvgNum $st['stroke-width'] } else { 1 }))
                    $cap = switch ($st['stroke-linecap']) { 'round' { 'Round' } 'square' { 'Square' } default { 'Flat' } }
                    $pen.StartLineCap = $pen.EndLineCap = $pen.DashCap = $cap
                    $pen.LineJoin = switch ($st['stroke-linejoin']) { 'round' { 'Round' } 'bevel' { 'Bevel' } default { 'Miter' } }
                }
                $dc.DrawGeometry((Get-SvgBrush $st['fill'] $fo $defs), $pen, $geo)
            }
        }
        for ($i = 0; $i -lt $pushed; $i++) { $dc.Pop() }
    }
}

# Нарисовать документ SVG в DrawingContext: масштаб viewBox → $size пикселей
function Draw-Svg($dc, [xml]$svg, [double]$size, [double]$t = 0) {
    $root = $svg.DocumentElement
    $vb = if ($root.HasAttribute('viewBox')) { @($root.GetAttribute('viewBox') -split '[\s,]+' | ForEach-Object { SvgNum $_ }) } else { 0, 0, (SvgNum $root.GetAttribute('width')), (SvgNum $root.GetAttribute('height')) }
    $defs = @{}
    foreach ($g in $root.SelectNodes("//*[local-name()='linearGradient']")) { $defs[$g.GetAttribute('id')] = $g }
    $style = @{ fill = '#000000' }
    foreach ($a in $script:SvgInherit) { if ($root.HasAttribute($a)) { $style[$a] = $root.GetAttribute($a) } }
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / $vb[2], $size / $vb[3]))
    $dc.PushTransform([Windows.Media.TranslateTransform]::new(-$vb[0], -$vb[1]))
    Draw-SvgNode $dc $root $style $defs $t
    $dc.Pop(); $dc.Pop()
}

# Квадратный кадр $size×$size: BGRA без предумножения альфы, строки сверху вниз
function Render-Svg([xml]$svg, [int]$size, [double]$t = 0) {
    $dv = [Windows.Media.DrawingVisual]::new()
    $dc = $dv.RenderOpen()
    Draw-Svg $dc $svg $size $t
    $dc.Close()
    $rtb = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($dv)
    $conv = [Windows.Media.Imaging.FormatConvertedBitmap]::new($rtb, [Windows.Media.PixelFormats]::Bgra32, $null, 0)
    $px = [byte[]]::new($size * $size * 4)
    $conv.CopyPixels($px, $size * 4, 0)
    , $px
}

# 32-битный DIB записи ICO/CUR (BITMAPINFOHEADER высотой ×2, строки снизу вверх, пустая маска AND)
function Get-IconDib([byte[]]$px, [int]$z) {
    $mask = [int][Math]::Ceiling($z / 32.0) * 4 * $z
    $ms = [IO.MemoryStream]::new(); $w = [IO.BinaryWriter]::new($ms)
    $w.Write([int]40); $w.Write([int]$z); $w.Write([int]($z * 2)); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]0); $w.Write([int]($z * $z * 4 + $mask)); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    for ($y = $z - 1; $y -ge 0; $y--) { $w.Write($px, $y * $z * 4, $z * 4) }
    $w.Write([byte[]]::new($mask)); $w.Flush()
    , $ms.ToArray()
}

# PNG из пикселей BGRA (запись 256 px в ICO хранится PNG)
function Get-PngBytes([byte[]]$px, [int]$z) {
    $bmp = [Windows.Media.Imaging.BitmapSource]::Create($z, $z, 96, 96, [Windows.Media.PixelFormats]::Bgra32, $null, $px, $z * 4)
    $enc = [Windows.Media.Imaging.PngBitmapEncoder]::new(); $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = [IO.MemoryStream]::new(); $enc.Save($ms)
    , $ms.ToArray()
}

# Файл ICO (тип 1) или CUR (тип 2): $images — список @(размер, байты записи); $hot — горячая точка в сетке 32 (только CUR)
function Write-IconFile([IO.Stream]$s, [int]$type, $images, [int[]]$hot) {
    $bw = [IO.BinaryWriter]::new($s, [Text.Encoding]::ASCII, $true)
    $bw.Write([int16]0); $bw.Write([int16]$type); $bw.Write([int16]@($images).Count)
    $offset = 6 + 16 * @($images).Count
    foreach ($im in $images) {
        $z = $im[0]
        $bw.Write([byte]($z % 256)); $bw.Write([byte]($z % 256)); $bw.Write([byte]0); $bw.Write([byte]0)
        if ($type -eq 2) { $bw.Write([int16][Math]::Round($hot[0] * $z / 32.0)); $bw.Write([int16][Math]::Round($hot[1] * $z / 32.0)) }
        else { $bw.Write([int16]1); $bw.Write([int16]32) }
        $bw.Write([int]$im[1].Length); $bw.Write([int]$offset); $offset += $im[1].Length
    }
    foreach ($im in $images) { $bw.Write($im[1]) }
    $bw.Flush()
}
