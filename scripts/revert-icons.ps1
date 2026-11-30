<#
.SYNOPSIS
    Откат apply-icons.ps1: ярлыки «Пуска» — с родными значками.
.DESCRIPTION
    Права администратора (общие ярлыки) — запуск через UAC.
    Для каждого ярлыка из backups/icons-state.json: если он всё ещё указывает на иконку VOID — возвращается копия файла
    из backups/icons/ (байт в байт, как до фазы 8). Если ярлык с тех пор пересоздан программой (значок уже не наш) —
    не трогается. Затем удаляется C:\ProgramData\lavender-system\icons и сбрасывается кэш значков (ie4uinit -show).
    Повторный запуск ничего не меняет. Копии и файл состояния остаются в backups/.
.EXAMPLE
    .\scripts\revert-icons.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
Start-Log 'revert-icons'
$exitCode = 0

try {
    Assert-Admin
    $iconDir = Join-Path $env:ProgramData 'lavender-system\icons'
    $roots = @{ user = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'; common = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs' }
    $state = Read-State 'icons'
    $restored = 0
    if (-not $state) { Write-Host 'Нет backups/icons-state.json — apply-icons не запускался.' }
    else {
        $ws = New-Object -ComObject WScript.Shell
        foreach ($p in $state.PSObject.Properties) {
            $scope, $rel = $p.Name -split '\\', 2
            $file = Join-Path $roots[$scope] $rel
            if (-not (Test-Path -LiteralPath $file)) { Write-Host "Ярлыка уже нет: $($p.Name)"; continue }
            $now = $ws.CreateShortcut($file).IconLocation
            if (-not $now.StartsWith($iconDir, [StringComparison]::OrdinalIgnoreCase)) { Write-Skip "$($p.Name) (значок не наш)"; continue }
            if ($PSCmdlet.ShouldProcess($p.Name, 'Вернуть ярлык из копии')) {
                Copy-Item -LiteralPath $p.Value.backup $file -Force
                Write-Ok "$($p.Name) — значок «$($p.Value.icon)»"
                $restored++
            }
        }
    }
    if (Test-Path $iconDir) {
        if ($PSCmdlet.ShouldProcess($iconDir, 'Удалить ICO VOID')) {
            Remove-Item $iconDir -Recurse -Force
            $parent = Split-Path $iconDir
            if (-not (Get-ChildItem $parent -Force)) { Remove-Item $parent -Force }
            Write-Ok "удалено: $iconDir"
        }
    }
    if ($restored -and -not $WhatIfPreference) { & "$env:windir\System32\ie4uinit.exe" -show; Write-Ok 'кэш значков сброшен' }
    Write-Host "Ярлыков возвращено: $restored"
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
    if (-not $NoPause -and -not $WhatIfPreference -and [Environment]::UserInteractive) { Read-Host 'Enter — закрыть' | Out-Null }
}
exit $exitCode
