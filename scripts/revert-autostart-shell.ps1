<#
.SYNOPSIS
    Откат apply-autostart-shell.ps1: удалить задачу Планировщика «lavender-shell» и запись HKCU Run от прошлой версии.
.DESCRIPTION
    Без прав администратора. Перед удалением XML задачи сохраняется в backups/. Если до первой установки автозапуска
    в HKCU Run уже было значение «lavender-shell» (backups/autostart-shell-state.json), оно возвращается.
    Работающую оболочку не останавливает (это revert-shell.ps1). Повторный запуск ничего не меняет.
.EXAMPLE
    .\scripts\revert-autostart-shell.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\shell.ps1"
Start-Log 'revert-autostart-shell'
$exitCode = 0

try {
    Remove-ShellTask

    $cur = (Get-ItemProperty $RunKey -Name $RunName -ErrorAction SilentlyContinue).$RunName
    $state = Read-State 'autostart-shell'
    if ($state -and $state.existed) {
        if ($cur -eq $state.original) { Write-Skip "$RunName = $cur (как до apply)" }
        elseif ($PSCmdlet.ShouldProcess("$RunKey : $RunName", "= $($state.original) (как до apply)")) {
            Set-ItemProperty -Path $RunKey -Name $RunName -Value $state.original -Type String
            Write-Ok "HKCU Run возвращён: $($state.original)"
        }
    } elseif ($null -eq $cur) { Write-Skip "записи HKCU Run $RunName нет" }
    elseif ($PSCmdlet.ShouldProcess("$RunKey : $RunName", 'удалить')) {
        Export-RegKey 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' 'Run-HKCU'
        Remove-ItemProperty -Path $RunKey -Name $RunName
        Write-Ok "запись HKCU Run $RunName удалена"
    }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Log
    exit $exitCode
}
