<#
.SYNOPSIS
    Откат apply-mod.ps1 для одного мода: мод выключен, настройки — как при установке.
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal.
    [Settings] — из backups/windhawk-mods/<id>.ini (исходный ini после установки мода; если копии нет — пустые настройки),
    [Mod] Disabled=1, SettingsChangeTime = сейчас. Движок выгружает мод из процессов — их вид возвращается без перезапуска.
    Остальные моды и сам Windhawk не трогаются (Windhawk целиком — revert-windhawk.ps1). Повторный запуск ничего не меняет.
.EXAMPLE
    .\scripts\revert-mod.ps1 -Name start -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][ValidateSet('start', 'explorer', 'notify')][string]$Name
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\windhawk.ps1"
Start-Log "revert-mod-$Name"
$exitCode = 0

try {
    $spec = Get-Content (Join-Path $RepoRoot "design\windhawk\$Name.json") -Raw -Encoding UTF8 | ConvertFrom-Json
    $ini = Get-ModIniPath $spec.mod
    if (-not (Test-Path $ini)) { Write-Skip "мод $($spec.mod) не установлен"; return }
    $doc = Read-ModIni $ini
    $bak = Join-Path $BackupDir "windhawk-mods\$($spec.mod).ini"
    $orig = if (Test-Path $bak) { (Read-ModIni $bak).Settings } else { [ordered]@{} }
    if ($doc.Mod['Disabled'] -eq '1' -and (Test-SettingsEqual $doc.Settings $orig)) { Write-Skip "$Name ($($spec.mod)) уже выключен" }
    elseif ($PSCmdlet.ShouldProcess($ini, 'Disabled=1, исходные настройки')) {
        $doc.Mod['Disabled'] = '1'
        $doc.Mod['SettingsChangeTime'] = [string][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        $doc.Settings = $orig
        Write-ModIni $ini $doc
        Write-Ok "$Name ($($spec.mod)) — выключен"
    }
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
}
exit $exitCode
