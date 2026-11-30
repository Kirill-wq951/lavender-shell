<#
.SYNOPSIS
    Удаление оболочки одним скриптом (docs/architecture.md, п. 11).
.DESCRIPTION
    Без прав администратора.
    1. Останавливает ядро штатно (оно возвращает панель задач), сторож завершается сам; затем панель показывается ещё раз
       (restore-taskbar.ps1) — на случай, если ядро было убито вместе со сторожем.
    2. Снимает автозапуск: задачу Планировщика «lavender-shell» и запись HKCU Run (как revert-autostart-shell.ps1).
    3. Удаляет %LOCALAPPDATA%\lavender-shell (программа, логи, кэш виджетов, состояние помодоро и VPN).
       Конфиг %APPDATA%\lavender-shell — только с -RemoveConfig.
    4. Удаляет отправителя уведомлений HKCU\Software\Classes\AppUserModelId\Lavender.Shell (экспорт — backups/).
       Учётные данные lavender-shell/calendar/* (секретные адреса календаря) — только с -RemoveCredentials.
    5. Проверяет: панель видна, процессов нет, значения автозапуска нет.
    Заставка VOID LOCK в фазе 4 не регистрируется — шаг появится в фазе блокировки.
.EXAMPLE
    .\scripts\revert-shell.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$RemoveConfig,
    [switch]$RemoveCredentials
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\shell.ps1"
Start-Log 'revert-shell'
$exitCode = 0

try {
    Stop-Shell
    if (-not $WhatIfPreference) { & "$PSScriptRoot\restore-taskbar.ps1" | Out-Null }

    Remove-ShellTask
    $cur = (Get-ItemProperty $RunKey -Name $RunName -ErrorAction SilentlyContinue).$RunName
    if ($null -eq $cur) { Write-Skip "записи HKCU Run $RunName нет" }
    else {
        Export-RegKey 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' 'Run-HKCU'
        if ($PSCmdlet.ShouldProcess("$RunKey : $RunName", 'удалить')) { Remove-ItemProperty -Path $RunKey -Name $RunName; Write-Ok 'автозапуск снят' }
    }

    if (-not (Test-Path $ShellLocal)) { Write-Skip "нет $ShellLocal" }
    elseif ($PSCmdlet.ShouldProcess($ShellLocal, 'удалить папку (программа, логи)')) { Remove-Item $ShellLocal -Recurse -Force; Write-Ok "удалено: $ShellLocal" }

    $cfgDir = Split-Path $ShellConfig
    if (-not (Test-Path $cfgDir)) { Write-Skip "нет $cfgDir" }
    elseif (-not $RemoveConfig) { Write-Skip "конфиг оставлен: $cfgDir (удалить — с -RemoveConfig)" }
    elseif ($PSCmdlet.ShouldProcess($cfgDir, 'удалить конфиг')) { Remove-Item $cfgDir -Recurse -Force; Write-Ok "удалено: $cfgDir" }

    $aumidKey = 'HKCU:\Software\Classes\AppUserModelId\Lavender.Shell'
    if (-not (Test-Path $aumidKey)) { Write-Skip "нет $aumidKey" }
    else {
        Export-RegKey 'HKCU\Software\Classes\AppUserModelId\Lavender.Shell' 'AppUserModelId-Lavender.Shell'
        if ($PSCmdlet.ShouldProcess($aumidKey, 'удалить отправителя уведомлений')) { Remove-Item $aumidKey -Recurse -Force; Write-Ok "удалено: $aumidKey" }
    }

    if (-not $RemoveCredentials) { Write-Skip 'адреса календаря в диспетчере учётных данных оставлены (удалить — с -RemoveCredentials)' }
    else { & "$PSScriptRoot\set-calendar.ps1" -RemoveAll -WhatIf:$WhatIfPreference }

    if (-not $WhatIfPreference) {
        Add-Type -Namespace LavenderRevert -Name W -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
'@
        $visible = [LavenderRevert.W]::IsWindowVisible([LavenderRevert.W]::FindWindow('Shell_TrayWnd', $null))
        $procs = @(Get-Process lavender, lavender-helper -ErrorAction SilentlyContinue)
        $run = (Get-ItemProperty $RunKey -Name $RunName -ErrorAction SilentlyContinue).$RunName
        $task = Get-ScheduledTask -TaskName $TaskName -TaskPath '\' -ErrorAction SilentlyContinue
        Write-Host "Проверка: панель задач видна — $visible; процессов оболочки — $($procs.Count); автозапуск — $(if ($run -or $task) { 'есть' } else { 'нет' })"
        if (-not $visible -or $procs.Count -gt 0 -or $run -or $task) { throw 'проверка не прошла' }
        Write-Ok 'оболочка удалена'
    }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Log
    exit $exitCode
}
