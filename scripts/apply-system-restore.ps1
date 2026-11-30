<#
.SYNOPSIS
    Проверяет восстановление системы на C:, при необходимости включает его, создаёт точку восстановления
    и проверяет, что она действительно создана.
.DESCRIPTION
    Требует прав администратора (запуск через UAC).
    - Исходное состояние сохраняется в backups/system-restore-state.json (только при первом запуске).
    - Если восстановление на C: выключено — без -Enable скрипт только сообщает об этом.
    - Если точка с таким описанием уже есть — новая не создаётся (идемпотентность).
    - Windows молча не создаёт точку, если предыдущая моложе 24 ч. Скрипт это обнаруживает.
      С -AllowFrequencyOverride он временно ставит SystemRestorePointCreationFrequency=0
      (с экспортом ключа в backups/) и возвращает исходное значение сразу после создания точки.
    Лог — reports/raw/system-restore-<время>.log.
.PARAMETER Enable
    Включить восстановление системы на C:, если оно выключено.
.PARAMETER AllowFrequencyOverride
    Разрешить временное снятие ограничения «одна точка в 24 ч».
.PARAMETER Description
    Описание точки восстановления.
.PARAMETER NoPause
    Не ждать Enter в конце (окно UAC иначе закроется сразу).
.EXAMPLE
    .\scripts\apply-system-restore.ps1 -NoPause
#>
#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$Enable,
    [switch]$AllowFrequencyOverride,
    [string]$Description = 'lavender-shell phase 0',
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$backupDir = Join-Path $repoRoot 'backups'
$rawDir = Join-Path $repoRoot 'reports\raw'
New-Item -ItemType Directory -Force $backupDir, $rawDir | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
Start-Transcript -Path (Join-Path $rawDir "system-restore-$stamp.log") | Out-Null

$srKey = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore'
$stateFile = Join-Path $backupDir 'system-restore-state.json'
$exitCode = 0

function Test-RestoreEnabledOnC {
    # Защищённые тома перечислены в SPP\Clients: строки вида "\\?\Volume{...}\:(C%3A)"
    $clients = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients' -ErrorAction SilentlyContinue
    if (-not $clients) { return $false }
    foreach ($p in $clients.PSObject.Properties) {
        if ($p.Name -like '{*}' -and (@($p.Value) -join ' ') -match '\(C%3A\)') { return $true }
    }
    return $false
}

# Запятая — чтобы пустой массив и одна точка не разворачивались в $null / скаляр
function Get-Points { , @(Get-ComputerRestorePoint -ErrorAction SilentlyContinue) }
# Индекс [-1] у объекта WMI — обращение к свойству по имени, поэтому последнюю точку берём через Select-Object
function Get-LastPoint($points) { $points | Sort-Object SequenceNumber | Select-Object -Last 1 }
function Format-Point($p) { "№$($p.SequenceNumber), '$($p.Description)', $($p.ConvertToDateTime($p.CreationTime))" }

try {
    $enabled = Test-RestoreEnabledOnC
    Write-Host "Восстановление системы на C: $(if ($enabled) { 'включено' } else { 'ВЫКЛЮЧЕНО' })"

    # Исходное состояние — только при первом запуске, чтобы revert знал, что было до нас
    if (-not (Test-Path $stateFile)) {
        $state = [ordered]@{
            capturedAt       = (Get-Date).ToString('s')
            enabledOnC       = $enabled
            enabledByScript  = $false
            creationFrequency = (Get-ItemProperty $srKey -ErrorAction SilentlyContinue).SystemRestorePointCreationFrequency
        }
        if ($PSCmdlet.ShouldProcess($stateFile, 'Сохранить исходное состояние')) {
            $state | ConvertTo-Json | Set-Content -Path $stateFile -Encoding UTF8
        }
    }

    if (-not $enabled) {
        if (-not $Enable) {
            Write-Warning 'Восстановление на C: выключено. Повторите запуск с -Enable, чтобы включить его.'
            $exitCode = 2
            return
        }
        if ($PSCmdlet.ShouldProcess('C:\', 'Enable-ComputerRestore')) {
            # Лимит теневого хранилища не трогаем: уменьшение ниже занятого удаляет существующие теневые копии
            vssadmin list shadowstorage /for=C: | Out-Host
            Enable-ComputerRestore -Drive 'C:\'
            $s = Get-Content $stateFile -Raw | ConvertFrom-Json
            $s.enabledByScript = $true
            $s | ConvertTo-Json | Set-Content -Path $stateFile -Encoding UTF8
            Write-Host 'Восстановление на C: включено.'
        }
    }

    $before = Get-Points
    Write-Host "Точек восстановления до: $($before.Count)"
    $existing = $before | Where-Object { $_.Description -eq $Description }
    if ($existing) {
        Write-Host "OK: точка уже существует — $(Format-Point (Get-LastPoint $existing)). Новую не создаю." -ForegroundColor Green
        return
    }

    $last = Get-LastPoint $before
    $recent = $last -and ((Get-Date) - $last.ConvertToDateTime($last.CreationTime)).TotalHours -lt 24
    $override = $false
    if ($recent) {
        Write-Warning "Последняя точка создана менее 24 ч назад: Windows может молча не создать новую."
        if ($AllowFrequencyOverride) {
            if ($PSCmdlet.ShouldProcess($srKey, 'Временно SystemRestorePointCreationFrequency=0')) {
                reg export 'HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore' (Join-Path $backupDir "SystemRestore-$stamp.reg") /y | Out-Null
                $origFreq = (Get-ItemProperty $srKey -ErrorAction SilentlyContinue).SystemRestorePointCreationFrequency
                Set-ItemProperty -Path $srKey -Name SystemRestorePointCreationFrequency -Value 0 -Type DWord
                $override = $true
            }
        }
    }

    try {
        if ($PSCmdlet.ShouldProcess('C:\', "Checkpoint-Computer '$Description'")) {
            Checkpoint-Computer -Description $Description -RestorePointType MODIFY_SETTINGS
        }
    } finally {
        if ($override) {
            if ($null -eq $origFreq) {
                Remove-ItemProperty -Path $srKey -Name SystemRestorePointCreationFrequency
            } else {
                Set-ItemProperty -Path $srKey -Name SystemRestorePointCreationFrequency -Value $origFreq -Type DWord
            }
            Write-Host 'Ограничение частоты возвращено к исходному значению.'
        }
    }

    if ($WhatIfPreference) { return }

    $after = Get-Points
    $created = $after | Where-Object { $_.Description -eq $Description }
    if ($created) {
        Write-Host "OK: точка создана — $(Format-Point (Get-LastPoint $created))" -ForegroundColor Green
    } else {
        Write-Warning 'Точка НЕ создана. Если предыдущая моложе 24 ч — повторите запуск с -AllowFrequencyOverride.'
        $exitCode = 3
    }
    $after | Format-Table SequenceNumber, Description, @{n='Created';e={$_.ConvertToDateTime($_.CreationTime)}} -AutoSize | Out-String | Write-Host
} catch {
    # Не Write-Error: при ErrorActionPreference=Stop он сам прерывает catch до установки кода выхода
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Transcript | Out-Null
    if (-not $NoPause) { Read-Host 'Готово. Enter — закрыть окно' | Out-Null }
    # exit здесь, а не после блока: return внутри try завершает скрипт, минуя код после finally
    exit $exitCode
}
