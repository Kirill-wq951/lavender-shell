<#
.SYNOPSIS
    Автозапуск оболочки при входе: задача Планировщика «lavender-shell» от имени текущего пользователя.
.DESCRIPTION
    Без прав администратора. Решение владельца 2026-10-29 (docs/decisions.md, «Фаза 4: автозапуск через Планировщик»):
    запись HKCU Run на этой сборке Explorer молча пропустил при входе (журнал Shell-Core: 9705 без 9707 для оболочки).
    Задача: триггер «при входе» этого пользователя, интерактивный вход, обычные права (не повышенные), обычный приоритет
    (у задач по умолчанию — пониженный), без ограничения времени работы, работает от батареи, второй экземпляр не запускается;
    если ядро не стартовало (код выхода 3), задача перезапускает его ещё 3 раза раз в минуту.
    Перед изменением: XML прежней задачи (если была) — в backups/. Запись HKCU Run «lavender-shell» от прошлой версии
    скрипта снимается (с экспортом ключа), чтобы не было двух механизмов. Повторный запуск ничего не меняет.
    Требует установленной оболочки (apply-shell.ps1). Откат — revert-autostart-shell.ps1.
.EXAMPLE
    .\scripts\apply-autostart-shell.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\shell.ps1"
Start-Log 'apply-autostart-shell'
$exitCode = 0

try {
    $exe = Join-Path $ShellApp 'lavender.exe'
    if (-not (Test-Path $exe)) { throw "Оболочка не установлена ($exe). Сначала apply-shell.ps1." }
    $user = "$env:USERDOMAIN\$env:USERNAME"

    # Прежний механизм — запись HKCU Run (не сработала при входе)
    $run = (Get-ItemProperty $RunKey -Name $RunName -ErrorAction SilentlyContinue).$RunName
    if ($null -eq $run) { Write-Skip "записи HKCU Run $RunName нет" }
    else {
        Export-RegKey 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' 'Run-HKCU'
        if ($PSCmdlet.ShouldProcess("$RunKey : $RunName", 'удалить (заменяется задачей Планировщика)')) {
            Remove-ItemProperty -Path $RunKey -Name $RunName
            Write-Ok "запись HKCU Run $RunName удалена"
        }
    }

    $task = Get-ScheduledTask -TaskName $TaskName -TaskPath '\' -ErrorAction SilentlyContinue
    $same = $task -and $task.Actions.Count -eq 1 -and $task.Actions[0].Execute -eq $exe -and
        $task.Triggers.Count -eq 1 -and $task.Triggers[0].CimClass.CimClassName -eq 'MSFT_TaskLogonTrigger' -and
        $task.Triggers[0].UserId -eq $user -and $task.Settings.Priority -eq 4 -and $task.Principal.RunLevel -eq 'Limited' -and
        $task.Settings.RestartCount -eq 3
    if ($same) { Write-Skip "задача $TaskName уже настроена: $exe при входе $user" }
    else {
        if ($task -and -not $WhatIfPreference) {
            $xml = Join-Path $BackupDir "task-$TaskName-$Stamp.xml"
            Export-ScheduledTask -TaskName $TaskName -TaskPath '\' | Set-Content -Path $xml -Encoding Unicode
            Write-Host "Бэкап: $xml"
        }
        if ($PSCmdlet.ShouldProcess("Планировщик: \$TaskName", "при входе $user запускать $exe")) {
            $action    = New-ScheduledTaskAction -Execute $exe
            $trigger   = New-ScheduledTaskTrigger -AtLogOn -User $user
            $settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
                -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Priority 4 -Compatibility Win8 `
                -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)  # ядро не стартовало (код 3) — ещё 3 попытки раз в минуту
            $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
            Register-ScheduledTask -TaskName $TaskName -TaskPath '\' -Action $action -Trigger $trigger -Settings $settings `
                -Principal $principal -Description 'Оболочка lavender-shell: запуск при входе (scripts/apply-autostart-shell.ps1).' -Force | Out-Null
            Write-Ok "задача ${TaskName}: при входе $user — $exe"
        }
    }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Log
    exit $exitCode
}
