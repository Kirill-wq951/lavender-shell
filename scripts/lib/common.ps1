# Общие функции скриптов apply-*/revert-*/measure-* фазы 1.
# Подключается dot-source из скрипта: . "$PSScriptRoot\lib\common.ps1"
# Функции видят $WhatIfPreference вызывающего скрипта (динамическая область видимости PowerShell).

$RepoRoot  = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$BackupDir = Join-Path $RepoRoot 'backups'
$RawDir    = Join-Path $RepoRoot 'reports\raw'
$Stamp     = Get-Date -Format 'yyyyMMdd-HHmmss'
# Автозагрузка CimCmdlets под -WhatIf печатает «Set Alias» на каждый псевдоним — загружаем заранее без WhatIf
& { $WhatIfPreference = $false; Import-Module CimCmdlets -Global }

function Start-Log([string]$Name) {
    # Логи и бэкапы — не изменение системы, поэтому пишутся и под -WhatIf
    New-Item -ItemType Directory -Force $BackupDir, $RawDir -WhatIf:$false | Out-Null
    $suffix = if ($WhatIfPreference) { '-whatif' } else { '' }
    Start-Transcript -Path (Join-Path $RawDir "$Name-$Stamp$suffix.log") -WhatIf:$false | Out-Null
    if ($WhatIfPreference) { Write-Host '=== РЕЖИМ -WhatIf: система не меняется ===' -ForegroundColor Cyan }
}

function Stop-Log {
    try { Stop-Transcript | Out-Null } catch { }
}

function Test-IsAdmin {
    $p = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# -WhatIf разрешён без прав администратора: показывает план, ничего не меняя
function Assert-Admin {
    if (-not (Test-IsAdmin) -and -not $WhatIfPreference) {
        throw 'Нужны права администратора. Запуск: Start-Process powershell -Verb RunAs ...'
    }
}

# reg export ключа в backups/<Name>-<время>.reg. Отсутствующий ключ — не ошибка.
function Export-RegKey([string]$Key, [string]$Name) {
    if ($WhatIfPreference) { Write-Host "Бэкап (пропущен в -WhatIf): reg export $Key"; return }
    $file = Join-Path $BackupDir "$Name-$Stamp.reg"
    # Не reg query 2>&1: в Windows PowerShell 5.1 при ErrorActionPreference=Stop stderr утилиты становится исключением
    $psPath = 'Registry::' + ($Key -replace '^HKLM\\', 'HKEY_LOCAL_MACHINE\' -replace '^HKCU\\', 'HKEY_CURRENT_USER\')
    if (-not (Test-Path -LiteralPath $psPath)) { Write-Host "Бэкап: ключа $Key нет — экспортировать нечего"; return }
    reg export $Key $file /y | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "reg export $Key завершился с кодом $LASTEXITCODE" }
    Write-Host "Бэкап: $file"
}

# Исходное состояние пишется только при первом запуске apply: revert всегда знает, что было до нас.
function Save-StateOnce([string]$Name, $State) {
    $file = Join-Path $BackupDir "$Name-state.json"
    if (Test-Path $file) { Write-Host "Исходное состояние уже сохранено ранее: $file"; return }
    if ($WhatIfPreference) { Write-Host "Исходное состояние (пропущено в -WhatIf): $file"; return }
    $State | ConvertTo-Json -Depth 6 | Set-Content -Path $file -Encoding UTF8 -WhatIf:$false
    Write-Host "Исходное состояние: $file"
}

function Read-State([string]$Name) {
    $file = Join-Path $BackupDir "$Name-state.json"
    if (-not (Test-Path $file)) { return $null }
    Get-Content $file -Raw | ConvertFrom-Json
}

function Write-Ok([string]$Text)   { Write-Host "OK: $Text" -ForegroundColor Green }
function Write-Skip([string]$Text) { Write-Host "Без изменений: $Text" -ForegroundColor DarkGray }
