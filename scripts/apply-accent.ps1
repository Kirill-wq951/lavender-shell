<#
.SYNOPSIS
    Системный акцентный цвет из токенов VOID и тёмная тема (фаза 8, модификация 1).
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal, чтобы запись в HKCU попала в профиль пользователя.
    1. Исходное состояние — один раз в backups/accent-state.json; ключи — reg export в backups/.
    2. Палитра акцента (AccentPalette, 8 оттенков) строится из color.accent токенов так, что Light2 = токен:
       в тёмной теме WinUI заливает акцентом именно Light2 (переключатели, выделение, кнопки).
       Оттенки — тот же тон и насыщенность, светлота шагом 0,11.
    3. Пишет AccentPalette, AccentColorMenu (основной), StartColorMenu (Dark1), DWM AccentColor / ColorizationColor /
       ColorizationAfterglow; AutoColorization = 0 (не подбирать акцент по обоям).
       «Цвет акцента в заголовках и рамках» (ColorPrevalence) не трогается — решение владельца: рамки системные.
    4. Тёмная тема: AppsUseLightTheme = 0, SystemUsesLightTheme = 0 (на машине уже так — обычно без изменений).
    5. WM_SETTINGCHANGE «ImmersiveColorSet».
    Повторный запуск ничего не меняет. Откат — revert-accent.ps1.
.EXAMPLE
    .\scripts\apply-accent.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\native-settings.ps1"
Start-Log 'apply-accent'
$exitCode = 0

# HSL → «#RRGGBB»
function ConvertFrom-Hsl([double]$H, [double]$S, [double]$L) {
    $c = (1 - [Math]::Abs(2 * $L - 1)) * $S
    $x = $c * (1 - [Math]::Abs((($H / 60) % 2) - 1))
    $m = $L - $c / 2
    $rgb = switch ([int][Math]::Floor($H / 60) % 6) {
        0 { $c, $x, 0 } 1 { $x, $c, 0 } 2 { 0, $c, $x } 3 { 0, $x, $c } 4 { $x, 0, $c } default { $c, 0, $x }
    }
    '#' + (($rgb | ForEach-Object { '{0:X2}' -f [int][Math]::Round(($_ + $m) * 255) }) -join '')
}

function ConvertTo-Hsl([string]$Hex) {
    $h = $Hex.TrimStart('#')
    $r, $g, $b = 0, 2, 4 | ForEach-Object { [Convert]::ToByte($h.Substring($_, 2), 16) / 255 }
    $max = [Math]::Max($r, [Math]::Max($g, $b)); $min = [Math]::Min($r, [Math]::Min($g, $b)); $d = $max - $min
    $l = ($max + $min) / 2
    $s = if ($d -eq 0) { 0 } else { $d / (1 - [Math]::Abs(2 * $l - 1)) }
    $hue = if ($d -eq 0) { 0 } elseif ($max -eq $r) { 60 * ((($g - $b) / $d) % 6) } elseif ($max -eq $g) { 60 * (($b - $r) / $d + 2) } else { 60 * (($r - $g) / $d + 4) }
    if ($hue -lt 0) { $hue += 360 }
    $hue, $s, $l
}

try {
    $accentKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent'
    $dwmKey = 'HKCU:\Software\Microsoft\Windows\DWM'
    $themeKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    $deskKey = 'HKCU:\Control Panel\Desktop'
    $a = Get-ItemProperty $accentKey -ErrorAction SilentlyContinue
    $d = Get-ItemProperty $dwmKey
    $t = Get-ItemProperty $themeKey
    Save-StateOnce 'accent' ([ordered]@{
        AccentPalette = if ($a.AccentPalette) { [BitConverter]::ToString($a.AccentPalette) } else { $null }
        AccentColorMenu = $a.AccentColorMenu; StartColorMenu = $a.StartColorMenu
        AccentColor = $d.AccentColor; ColorizationColor = $d.ColorizationColor; ColorizationAfterglow = $d.ColorizationAfterglow
        AppsUseLightTheme = $t.AppsUseLightTheme; SystemUsesLightTheme = $t.SystemUsesLightTheme
        AutoColorization = (Get-ItemProperty $deskKey).AutoColorization
    })
    Export-RegKey 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent' 'Accent-HKCU'
    Export-RegKey 'HKCU\Software\Microsoft\Windows\DWM' 'DWM-HKCU'
    Export-RegKey 'HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' 'Personalize-HKCU'

    $token = (Get-Tokens).full.color.accent.Substring(0, 7)
    $hue, $sat, $light = ConvertTo-Hsl $token
    # Light3 … Dark3 шагом светлоты 0,11 от токена (Light2 — сам токен) и восьмой — у Windows запасной, кладём основной
    $shades = @(1, 0, -1, -2, -3, -4, -5 | ForEach-Object { ConvertFrom-Hsl $hue $sat ([Math]::Min(0.95, [Math]::Max(0.08, $light + 0.11 * $_))) })
    $shades[1] = $token
    $shades += $shades[3]
    $names = 'Light3', 'Light2', 'Light1', 'Base', 'Dark1', 'Dark2', 'Dark3', 'Spare'
    for ($i = 0; $i -lt 8; $i++) { Write-Host ("  {0,-6} {1}" -f $names[$i], $shades[$i]) }

    $palette = [byte[]]::new(32)
    for ($i = 0; $i -lt 8; $i++) {
        $h = $shades[$i].TrimStart('#')
        0..2 | ForEach-Object { $palette[$i * 4 + $_] = [Convert]::ToByte($h.Substring($_ * 2, 2), 16) }
    }
    $want = [ordered]@{
        "$accentKey|AccentPalette|Binary" = $palette
        "$accentKey|AccentColorMenu|DWord" = ConvertTo-Abgr $shades[3]
        "$accentKey|StartColorMenu|DWord" = ConvertTo-Abgr $shades[4]
        "$dwmKey|AccentColor|DWord" = ConvertTo-Abgr $shades[3]
        "$dwmKey|ColorizationColor|DWord" = ConvertTo-Argb $shades[3] 0xC4
        "$dwmKey|ColorizationAfterglow|DWord" = ConvertTo-Argb $shades[3] 0xC4
        "$themeKey|AppsUseLightTheme|DWord" = 0
        "$themeKey|SystemUsesLightTheme|DWord" = 0
        "$deskKey|AutoColorization|DWord" = 0
    }
    $changed = 0
    foreach ($k in $want.Keys) {
        $path, $name, $type = $k -split '\|'
        $cur = (Get-ItemProperty $path -Name $name -ErrorAction SilentlyContinue).$name
        $new = $want[$k]
        $same = if ($type -eq 'Binary') { $cur -and ([BitConverter]::ToString($cur) -eq [BitConverter]::ToString($new)) } else { $null -ne $cur -and ('{0:X8}' -f $cur) -eq ('{0:X8}' -f $new) }  # DWORD читается то Int32, то Int64
        if ($same) { Write-Skip "$name"; continue }
        if ($PSCmdlet.ShouldProcess("$path\$name", "Установить $type")) {
            if (-not (Test-Path $path)) { New-Item $path -Force | Out-Null }
            Set-ItemProperty -Path $path -Name $name -Value $new -Type $type
            Write-Ok "$name"
            $changed++
        }
    }
    if ($changed -and -not $WhatIfPreference) { Send-SettingChange 'ImmersiveColorSet' }
    Write-Host "Изменено значений: $changed"
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
}
exit $exitCode
