<#
.SYNOPSIS
    Откат apply-power.ps1: исходные DC-значения схемы из backups/power-state.json.
.DESCRIPTION
    Требует прав администратора (кроме -WhatIf). Возвращает только DC-значения, которые менял apply;
    совпадающие не трогает. Запасной вариант — backups/power-<время>.pow через powercfg /import
    (создаёт новую схему с другим GUID, поэтому не основной).
.EXAMPLE
    .\revert-power.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\power.ps1"
Start-Log 'revert-power'
$exitCode = 0

try {
    Assert-Admin
    $state = Read-State 'power'
    if (-not $state) { Write-Host 'Нет backups/power-state.json — apply не запускался, откатывать нечего.'; return }

    $changed = $false
    foreach ($s in $state.settings) {
        $cur = Get-PowerValue $state.scheme $s.Sub $s.Guid
        if ($cur.DC -eq $s.DC) { Write-Skip "$($s.Alias): DC = $($cur.DC)"; continue }
        if ($PSCmdlet.ShouldProcess($s.Alias, "DC $($cur.DC) → $($s.DC)")) {
            powercfg /setdcvalueindex $state.scheme $s.Sub $s.Guid $s.DC
            if ($LASTEXITCODE -ne 0) { throw "powercfg /setdcvalueindex $($s.Alias) завершился с кодом $LASTEXITCODE" }
            $changed = $true
            Write-Ok "$($s.Alias): DC → $($s.DC)"
        }
    }
    if ($changed -and $PSCmdlet.ShouldProcess($state.scheme, 'powercfg /setactive')) {
        powercfg /setactive $state.scheme
        if ($LASTEXITCODE -ne 0) { throw "powercfg /setactive завершился с кодом $LASTEXITCODE" }
    }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Log
    if (-not $NoPause) { Read-Host 'Готово. Enter — закрыть окно' | Out-Null }
    exit $exitCode
}
