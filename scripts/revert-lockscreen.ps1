<#
.SYNOPSIS
    Откат apply-lockscreen.ps1: прежняя картинка экрана блокировки.
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal.
    Картинка — из backups/lockscreen/original.<ext> (сохранила apply-lockscreen при первом запуске), через
    LockScreen.SetImageFileAsync. Если сейчас стоит не картинка VOID — ничего не делает. Повторный запуск ничего не меняет.
.EXAMPLE
    .\scripts\revert-lockscreen.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\lockscreen.ps1"
Start-Log 'revert-lockscreen'
$exitCode = 0

try {
    $s = Read-State 'lockscreen'
    if (-not $s) { Write-Host 'Нет backups/lockscreen-state.json — apply-lockscreen не запускался.'; return }
    $now = Get-LockScreenSource
    if (-not $now -or $now -notlike '*\lavender-shell\wallpaper\void-waves.png') { Write-Skip "на экране блокировки не картинка VOID ($now)"; return }
    if (-not (Test-Path $s.backup)) { throw "Нет копии прежней картинки: $($s.backup)" }
    if ($PSCmdlet.ShouldProcess('экран блокировки', "Картинка $($s.backup)")) {
        Set-LockScreenImage $s.backup
        Write-Ok "экран блокировки: прежняя картинка ($($s.backup))"
    }
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
}
exit $exitCode
