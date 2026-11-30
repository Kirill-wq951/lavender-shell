<#
.SYNOPSIS
    Включить мод Windhawk с настройками из токенов (фаза 8, модификации 5–7).
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal под текущим пользователем.
    -Name: start | explorer | notify — файл design/windhawk/<имя>.json (пишет design/tools/gen-windhawk-styles.py).
    Мод должен быть установлен (первая установка — в окне Windhawk, см. docs/phases/phase-8-plan.md).
    1. Исходный ini мода — один раз в backups/windhawk-mods/<id>.ini.
    2. [Settings] ini заменяется настройками из json, [Mod] Disabled=0, SettingsChangeTime = сейчас.
       Движок Windhawk следит за папкой модов (FindFirstChangeNotification) и применяет настройки без перезапуска.
    Повторный запуск с теми же настройками ничего не меняет. Откат — revert-mod.ps1 -Name <имя>.
.EXAMPLE
    .\scripts\apply-mod.ps1 -Name start -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][ValidateSet('start', 'explorer', 'notify')][string]$Name
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\windhawk.ps1"
Start-Log "apply-mod-$Name"
$exitCode = 0

try {
    $spec = Get-Content (Join-Path $RepoRoot "design\windhawk\$Name.json") -Raw -Encoding UTF8 | ConvertFrom-Json
    $ini = Get-ModIniPath $spec.mod
    if (-not (Test-Path $ini)) { throw "Мод $($spec.mod) не установлен: нет $ini" }
    $bak = Join-Path $BackupDir "windhawk-mods\$($spec.mod).ini"
    if (-not (Test-Path $bak) -and -not $WhatIfPreference) { New-Item -ItemType Directory -Force (Split-Path $bak) | Out-Null; Copy-Item $ini $bak; Write-Host "Исходный ini: $bak" }

    $doc = Read-ModIni $ini
    $want = [ordered]@{}
    foreach ($p in $spec.settings.PSObject.Properties) { $want[$p.Name] = [string]$p.Value }
    $same = ($doc.Mod['Disabled'] -eq '0') -and (Test-SettingsEqual $doc.Settings $want)
    if ($same) { Write-Skip "$Name ($($spec.mod)) — включён, настройки те же" }
    elseif ($PSCmdlet.ShouldProcess($ini, "Disabled=0, настроек: $($want.Count)")) {
        $doc.Mod['Disabled'] = '0'
        $doc.Mod['SettingsChangeTime'] = [string][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        $doc.Settings = $want
        Write-ModIni $ini $doc
        Write-Ok "$Name ($($spec.mod)) — включён, настроек: $($want.Count)"
    }
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
}
exit $exitCode
