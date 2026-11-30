<#
.SYNOPSIS
    Иконки VOID у ярлыков «Пуска» (фаза 8, модификация 3).
.DESCRIPTION
    Права администратора (общие ярлыки в %ProgramData%) — запуск через UAC. Процесс через UAC работает вне контейнера
    MSIX Claude, поэтому и ярлыки пользователя (%APPDATA%) меняются по-настоящему.
    Список — design/icons/shortcuts.json. Меняется только «Значок» ярлыка (IconLocation): цель, аргументы, рабочая папка
    и AppUserModelID остаются (ярлык читается и пишется через IShellLink).
    1. ICO из design/icons/apps → C:\ProgramData\lavender-system\icons (видны всем ярлыкам; только изменившиеся файлы).
    2. Перед первой правкой ярлыка — его копия байт в байт в backups/icons/<scope>/<путь> и запись в
       backups/icons-state.json (прежний IconLocation).
    3. IconLocation = <папка>\<иконка>.ico,0. Ярлыка нет — пропуск с записью в лог (программа не установлена).
    4. ie4uinit -show — сброс кэша значков.
    Обновление программы может пересоздать ярлык с родной иконкой — повторный запуск скрипта вернёт VOID.
    Повторный запуск ничего не меняет. Откат — revert-icons.ps1.
.EXAMPLE
    .\scripts\apply-icons.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
Start-Log 'apply-icons'
$exitCode = 0

try {
    Assert-Admin
    $list = (Get-Content (Join-Path $RepoRoot 'design\icons\shortcuts.json') -Raw -Encoding UTF8 | ConvertFrom-Json).shortcuts
    $roots = @{ user = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'; common = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs' }
    $iconDir = Join-Path $env:ProgramData 'lavender-system\icons'
    $src = Join-Path $RepoRoot 'design\icons\apps'

    $copied = 0
    foreach ($name in ($list.icon | Sort-Object -Unique)) {
        $from = Join-Path $src "$name.ico"
        if (-not (Test-Path $from)) { throw "Нет $from — собрать: design\tools\gen-icons.ps1" }
        $to = Join-Path $iconDir "$name.ico"
        if ((Test-Path $to) -and (Get-FileHash $to).Hash -eq (Get-FileHash $from).Hash) { continue }
        if ($PSCmdlet.ShouldProcess($to, 'Скопировать ICO')) { New-Item -ItemType Directory -Force $iconDir | Out-Null; Copy-Item $from $to -Force; $copied++ }
    }
    if ($copied) { Write-Ok "ICO обновлено: $copied ($iconDir)" }

    $stateFile = Join-Path $BackupDir 'icons-state.json'
    $state = [ordered]@{}
    if (Test-Path $stateFile) { (Get-Content $stateFile -Raw -Encoding UTF8 | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $state[$_.Name] = $_.Value } }

    $ws = New-Object -ComObject WScript.Shell
    $changed = 0; $missing = 0
    foreach ($s in $list) {
        $file = Join-Path $roots[$s.scope] $s.path
        $id = "$($s.scope)\$($s.path)"
        if (-not (Test-Path -LiteralPath $file)) { Write-Host "Нет ярлыка (пропуск): $id"; $missing++; continue }
        $want = "$iconDir\$($s.icon).ico,0"
        $lnk = $ws.CreateShortcut($file)
        if ($lnk.IconLocation -eq $want) { continue }
        if (-not $PSCmdlet.ShouldProcess($id, "Значок → $($s.icon)")) { continue }
        if (-not $state.Contains($id)) {
            $bak = Join-Path $BackupDir "icons\$($s.scope)\$($s.path)"
            New-Item -ItemType Directory -Force (Split-Path $bak) | Out-Null
            Copy-Item -LiteralPath $file $bak -Force
            $state[$id] = [ordered]@{ icon = $lnk.IconLocation; target = $lnk.TargetPath; backup = $bak }
            $state | ConvertTo-Json -Depth 4 | Set-Content $stateFile -Encoding UTF8
        }
        $lnk.IconLocation = $want
        $lnk.Save()
        Write-Ok "$id → $($s.icon)"
        $changed++
    }
    if (($changed -or $copied) -and -not $WhatIfPreference) {
        & "$env:windir\System32\ie4uinit.exe" -show
        Write-Ok 'кэш значков сброшен (ie4uinit -show)'
    }
    Write-Host "Ярлыков изменено: $changed, нет на машине: $missing, всего в списке: $(@($list).Count)"
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
    if (-not $NoPause -and -not $WhatIfPreference -and [Environment]::UserInteractive) { Read-Host 'Enter — закрыть' | Out-Null }
}
exit $exitCode
