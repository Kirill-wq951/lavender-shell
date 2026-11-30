<#
.SYNOPSIS
    Откат apply-accent.ps1: акцент, палитра и тема — как до фазы 8.
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal.
    Значения — из backups/accent-state.json (пишет apply-accent при первом запуске). Значение, которого не было, удаляется.
    WM_SETTINGCHANGE «ImmersiveColorSet». Повторный запуск ничего не меняет. Файл состояния не удаляется.
.EXAMPLE
    .\scripts\revert-accent.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\native-settings.ps1"
Start-Log 'revert-accent'
$exitCode = 0

try {
    $s = Read-State 'accent'
    if (-not $s) { Write-Host 'Нет backups/accent-state.json — apply-accent не запускался, откатывать нечего.'; return }
    $accentKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent'
    $dwmKey = 'HKCU:\Software\Microsoft\Windows\DWM'
    $themeKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    $deskKey = 'HKCU:\Control Panel\Desktop'
    $palette = if ($s.AccentPalette) { [byte[]]($s.AccentPalette -split '-' | ForEach-Object { [Convert]::ToByte($_, 16) }) } else { $null }
    $want = [ordered]@{
        "$accentKey|AccentPalette|Binary" = $palette
        "$accentKey|AccentColorMenu|DWord" = $s.AccentColorMenu
        "$accentKey|StartColorMenu|DWord" = $s.StartColorMenu
        "$dwmKey|AccentColor|DWord" = $s.AccentColor
        "$dwmKey|ColorizationColor|DWord" = $s.ColorizationColor
        "$dwmKey|ColorizationAfterglow|DWord" = $s.ColorizationAfterglow
        "$themeKey|AppsUseLightTheme|DWord" = $s.AppsUseLightTheme
        "$themeKey|SystemUsesLightTheme|DWord" = $s.SystemUsesLightTheme
        "$deskKey|AutoColorization|DWord" = $s.AutoColorization
    }
    $changed = 0
    foreach ($k in $want.Keys) {
        $path, $name, $type = $k -split '\|'
        $cur = (Get-ItemProperty $path -Name $name -ErrorAction SilentlyContinue).$name
        $old = $want[$k]
        if ($null -eq $old) {
            if ($null -eq $cur) { Write-Skip $name; continue }
            if ($PSCmdlet.ShouldProcess("$path\$name", 'Удалить (значения не было)')) { Remove-ItemProperty $path -Name $name; Write-Ok "$name удалено"; $changed++ }
            continue
        }
        # JSON хранит DWORD как беззнаковое число; Set-ItemProperty DWord ждёт Int32
        if ($type -eq 'DWord') { $old = [BitConverter]::ToInt32([BitConverter]::GetBytes([uint32][int64]$old), 0) }
        $same = if ($type -eq 'Binary') { $cur -and ([BitConverter]::ToString($cur) -eq [BitConverter]::ToString($old)) } else { $null -ne $cur -and ('{0:X8}' -f $cur) -eq ('{0:X8}' -f $old) }
        if ($same) { Write-Skip $name; continue }
        if ($PSCmdlet.ShouldProcess("$path\$name", "Вернуть $type")) {
            Set-ItemProperty -Path $path -Name $name -Value $old -Type $type
            Write-Ok "$name возвращено"
            $changed++
        }
    }
    if ($changed -and -not $WhatIfPreference) { Send-SettingChange 'ImmersiveColorSet' }
    Write-Host "Возвращено значений: $changed"
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
}
exit $exitCode
