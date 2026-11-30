<#
.SYNOPSIS
    Вернуть обои, которые стояли до apply-wallpaper.ps1.
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal.
    Берёт backups/wallpaper-state.json: WallPaper, WallpaperStyle, TileWallpaper. Если прежнего файла обоев больше нет —
    однотонный фон. Файл %APPDATA%\lavender-shell\wallpaper\void-waves.png не удаляется (его удаляет revert-shell -RemoveConfig).
.EXAMPLE
    .\scripts\revert-wallpaper.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
Start-Log 'revert-wallpaper'
$exitCode = 0

try {
    $state = Read-State 'wallpaper'
    if (-not $state) { Write-Skip 'исходного состояния нет (apply-wallpaper не запускался) — откатывать нечего'; return }
    $desk = 'HKCU:\Control Panel\Desktop'
    $cur = Get-ItemProperty $desk
    if ($cur.WallPaper -eq $state.WallPaper -and $cur.WallpaperStyle -eq $state.WallpaperStyle -and $cur.TileWallpaper -eq $state.TileWallpaper) {
        Write-Skip "обои уже прежние: $($state.WallPaper)"
        return
    }
    Export-RegKey 'HKCU\Control Panel\Desktop' 'Desktop-HKCU'
    $path = if ($state.WallPaper -and (Test-Path $state.WallPaper)) { $state.WallPaper } else { '' }
    if ($PSCmdlet.ShouldProcess('рабочий стол', "вернуть обои «$($state.WallPaper)»")) {
        Set-ItemProperty $desk -Name WallpaperStyle -Value $state.WallpaperStyle
        Set-ItemProperty $desk -Name TileWallpaper -Value $state.TileWallpaper
        Add-Type -Namespace LavenderWall -Name Spi -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern bool SystemParametersInfo(uint action, uint param, string value, uint flags);
'@
        if (-not [LavenderWall.Spi]::SystemParametersInfo(0x14, 0, $path, 3)) { throw "SystemParametersInfo: ошибка $([Runtime.InteropServices.Marshal]::GetLastWin32Error())" }
        Write-Ok $(if ($path) { "обои возвращены: $path" } else { 'прежнего файла нет — однотонный фон' })
    }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Log
    exit $exitCode
}
