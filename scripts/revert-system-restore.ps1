<#
.SYNOPSIS
    Откат apply-system-restore.ps1.
.DESCRIPTION
    Выключает восстановление системы на C: только если его включил apply-system-restore.ps1
    (по backups/system-restore-state.json). Внимание: выключение удаляет все точки на C:.
    Созданные точки восстановления по отдельности не удаляются — они не меняют систему.
    Требует прав администратора.
#>
#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$stateFile = Join-Path $repoRoot 'backups\system-restore-state.json'
$exitCode = 0

try {
    if (-not (Test-Path $stateFile)) {
        Write-Host 'Нет backups/system-restore-state.json — apply не запускался, откатывать нечего.'
        return
    }
    $state = Get-Content $stateFile -Raw | ConvertFrom-Json
    if (-not $state.enabledByScript) {
        Write-Host 'Восстановление на C: было включено до apply — оставляю как есть.'
        return
    }
    if ($PSCmdlet.ShouldProcess('C:\', 'Disable-ComputerRestore (удалит точки на C:)')) {
        Disable-ComputerRestore -Drive 'C:\'
        $state.enabledByScript = $false
        $state | ConvertTo-Json | Set-Content -Path $stateFile -Encoding UTF8
        Write-Host 'Восстановление на C: выключено (возврат к исходному состоянию).'
    }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    if (-not $NoPause) { Read-Host 'Готово. Enter — закрыть окно' | Out-Null }
    exit $exitCode
}
