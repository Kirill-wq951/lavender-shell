<#
.SYNOPSIS
    Откат apply-windhawk.ps1: Windhawk и все его моды удаляются с машины.
.DESCRIPTION
    Без прав администратора для переносной версии; с правами — если найдена
    стандартная установка (служба, Program Files), её убирает её же деинсталлятор.
    1. windhawk.exe -exit -wait: движок выгружает моды из процессов (стили «Пуска», Проводника, уведомлений возвращаются).
       Не вышел за 15 с — процесс завершается.
    2. Задача «lavender-windhawk» снимается.
    3. Папка %LOCALAPPDATA%\lavender-system\windhawk удаляется (движок, моды, их настройки, UI, компилятор).
    4. Проверка: процессов windhawk нет, задачи нет, папки нет.
    Копия установщика остаётся в backups/windhawk/ — для повторной установки. Повторный запуск ничего не меняет.
    Отдельный мод выключается revert-mod.ps1, Windhawk при этом остаётся.
.EXAMPLE
    .\scripts\revert-windhawk.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
Start-Log 'revert-windhawk'
$exitCode = 0

try {
    $dir = Join-Path $env:LOCALAPPDATA 'lavender-system\windhawk'
    $exe = Join-Path $dir 'windhawk.exe'
    $taskName = 'lavender-windhawk'

    $procs = Get-Process windhawk -ErrorAction SilentlyContinue
    if ($procs) {
        if ($PSCmdlet.ShouldProcess('windhawk.exe', 'Выход с выгрузкой модов')) {
            $first = ($procs | Select-Object -First 1).Path
            $runner = if (Test-Path $exe) { $exe } else { $first }
            Start-Process $runner -ArgumentList '-exit', '-wait' -Wait
            $sw = [Diagnostics.Stopwatch]::StartNew()
            while ((Get-Process windhawk -ErrorAction SilentlyContinue) -and $sw.Elapsed.TotalSeconds -lt 15) { Start-Sleep -Milliseconds 300 }
            $left = Get-Process windhawk -ErrorAction SilentlyContinue
            if ($left) { $left | Stop-Process -Force; Write-Host "Windhawk не вышел за 15 с — завершён ($($left.Id -join ', '))" }
            else { Write-Ok ("Windhawk вышел за {0:N1} с" -f $sw.Elapsed.TotalSeconds) }
        }
    } else { Write-Skip 'Windhawk не запущен' }

    if (Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue) {
        if ($PSCmdlet.ShouldProcess($taskName, 'Снять задачу')) { Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false; Write-Ok "задача «$taskName» снята" }
    } else { Write-Skip "задачи «$taskName» нет" }

    if (Test-Path $dir) {
        if ($PSCmdlet.ShouldProcess($dir, 'Удалить Windhawk')) {
            Remove-Item $dir -Recurse -Force
            $parent = Split-Path $dir
            if ((Test-Path $parent) -and -not (Get-ChildItem $parent -Force)) { Remove-Item $parent -Force }
            Write-Ok "удалено: $dir"
        }
    } else { Write-Skip "папки нет: $dir" }

    $std = Join-Path $env:ProgramFiles 'Windhawk\uninstall.exe'
    if (Test-Path $std) {
        Assert-Admin
        if ($PSCmdlet.ShouldProcess($std, 'Удалить стандартную установку Windhawk')) { Start-Process $std -ArgumentList '/S' -Wait; Write-Ok 'стандартная установка удалена' }
    }

    if (-not $WhatIfPreference) {
        $bad = @()
        if (Get-Process windhawk -ErrorAction SilentlyContinue) { $bad += 'процесс' }
        if (Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue) { $bad += 'задача' }
        if (Test-Path $dir) { $bad += 'папка' }
        if (Get-Service -Name 'Windhawk*' -ErrorAction SilentlyContinue) { $bad += 'служба' }
        if ($bad) { throw "Осталось: $($bad -join ', ')" }
        Write-Ok 'Windhawk удалён: процессов, задачи, папки и службы нет'
    }
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
    if (-not $NoPause -and -not $WhatIfPreference -and [Environment]::UserInteractive) { Read-Host 'Enter — закрыть' | Out-Null }
}
exit $exitCode
