<#
.SYNOPSIS
    Обои рабочего стола VOID «волны» (просьба владельца 2026-11-01).
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal, чтобы изменения применились к профилю пользователя.
    1. Исходное состояние (HKCU\Control Panel\Desktop: WallPaper, WallpaperStyle, TileWallpaper) — один раз в
       backups/wallpaper-state.json, ключ — reg export в backups/.
    2. Рисует обои design/tools/gen-wallpaper.ps1 в разрешении основного дисплея → %APPDATA%\lavender-shell\wallpaper\void-waves.png
       (если файла нет или он другой).
    3. Ставит их: WallpaperStyle = 10 («Заполнение»), TileWallpaper = 0, SystemParametersInfo(SPI_SETDESKWALLPAPER).
       Оболочка сама пересчитает размытие за доком и островком (WM_SETTINGCHANGE).
    Повторный запуск ничего не меняет. Откат — revert-wallpaper.ps1.
.EXAMPLE
    .\scripts\apply-wallpaper.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
Start-Log 'apply-wallpaper'
$exitCode = 0

try {
    $desk = 'HKCU:\Control Panel\Desktop'
    $cur = Get-ItemProperty $desk
    Save-StateOnce 'wallpaper' ([ordered]@{ WallPaper = $cur.WallPaper; WallpaperStyle = $cur.WallpaperStyle; TileWallpaper = $cur.TileWallpaper })
    Export-RegKey 'HKCU\Control Panel\Desktop' 'Desktop-HKCU'

    Add-Type -AssemblyName System.Windows.Forms
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $dir = Join-Path $env:APPDATA 'lavender-shell\wallpaper'
    $file = Join-Path $dir 'void-waves.png'
    $tmp = Join-Path $RawDir "void-waves-$Stamp.png"
    & (Join-Path $RepoRoot 'design\tools\gen-wallpaper.ps1') -Width $screen.Width -Height $screen.Height -Out $tmp
    $same = (Test-Path $file) -and (Get-FileHash $file).Hash -eq (Get-FileHash $tmp).Hash
    if ($same) { Write-Skip "файл обоев не изменился: $file" }
    elseif ($PSCmdlet.ShouldProcess($file, "записать обои $($screen.Width)×$($screen.Height)")) {
        New-Item -ItemType Directory -Force $dir | Out-Null
        Copy-Item $tmp $file -Force
        Write-Ok "обои: $file"
    }
    Remove-Item $tmp -Force -WhatIf:$false

    if ($cur.WallPaper -eq $file -and $cur.WallpaperStyle -eq '10' -and $cur.TileWallpaper -eq '0' -and $same) {
        Write-Skip 'обои уже стоят'
    } elseif ($PSCmdlet.ShouldProcess('рабочий стол', "поставить обои $file («Заполнение»)")) {
        Set-ItemProperty $desk -Name WallpaperStyle -Value '10'
        Set-ItemProperty $desk -Name TileWallpaper -Value '0'
        Add-Type -Namespace LavenderWall -Name Spi -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern bool SystemParametersInfo(uint action, uint param, string value, uint flags);
'@
        # SPIF_UPDATEINIFILE | SPIF_SENDCHANGE
        if (-not [LavenderWall.Spi]::SystemParametersInfo(0x14, 0, $file, 3)) { throw "SystemParametersInfo: ошибка $([Runtime.InteropServices.Marshal]::GetLastWin32Error())" }
        Write-Ok 'обои поставлены'
    }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Log
    exit $exitCode
}
