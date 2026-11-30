<#
.SYNOPSIS
    Обои VOID на экран блокировки — статичная картинка (фаза 8, просьба владельца 2026-11-02).
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal.
    1. Один раз: текущая картинка экрана блокировки — в backups/lockscreen/original.<ext>, путь её исходника —
       в backups/lockscreen-state.json.
    2. Картинка — та же, что на рабочем столе: %APPDATA%\lavender-shell\wallpaper\void-waves.png (ставит apply-wallpaper.ps1).
       Нет файла — стоп с сообщением.
    3. LockScreen.SetImageFileAsync (WinRT): Windows копирует картинку к себе. Экран ввода PIN показывает тот же фон,
       если в «Параметрах» не выключено «Показывать фон экрана блокировки на экране входа» (скрипт это не меняет).
    Spotlight на машине выключен (RotatingLockScreenEnabled = 0) — не трогается. Сам экран PIN не меняется.
    Повторный запуск ничего не меняет. Откат — revert-lockscreen.ps1.
.EXAMPLE
    .\scripts\apply-lockscreen.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\lockscreen.ps1"
Start-Log 'apply-lockscreen'
$exitCode = 0

try {
    $img = Join-Path $env:APPDATA 'lavender-shell\wallpaper\void-waves.png'
    if (-not (Test-Path $img)) { throw "Нет $img — сначала apply-wallpaper.ps1" }

    $stateFile = Join-Path $BackupDir 'lockscreen-state.json'
    if (-not (Test-Path $stateFile)) {
        if ($WhatIfPreference) { Write-Host 'Исходная картинка (пропущено в -WhatIf): backups/lockscreen/' }
        else {
            New-Item -ItemType Directory -Force (Join-Path $BackupDir 'lockscreen') | Out-Null
            $saved = Save-LockScreenImage (Join-Path $BackupDir 'lockscreen\original')
            [ordered]@{ source = Get-LockScreenSource; backup = $saved } | ConvertTo-Json | Set-Content $stateFile -Encoding UTF8
            Write-Host "Исходная картинка: $saved (исходник: $(Get-LockScreenSource))"
        }
    }

    $now = Get-LockScreenSource
    if ($now -and ((Resolve-Path $now -ErrorAction SilentlyContinue).Path -eq (Resolve-Path $img).Path)) { Write-Skip "экран блокировки уже: $img" }
    elseif ($PSCmdlet.ShouldProcess('экран блокировки', "Картинка $img")) {
        Set-LockScreenImage $img
        Write-Ok "экран блокировки: $img (исходник теперь: $(Get-LockScreenSource))"
    }
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
}
exit $exitCode
