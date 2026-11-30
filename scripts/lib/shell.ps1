# Общие функции скриптов оболочки (apply/revert-shell, apply/revert-autostart-shell, measure-*).
# Подключается после common.ps1: . "$PSScriptRoot\lib\shell.ps1"

$ShellApp    = Join-Path $env:LOCALAPPDATA 'lavender-shell\app'
$ShellLocal  = Join-Path $env:LOCALAPPDATA 'lavender-shell'
$ShellConfig = Join-Path $env:APPDATA 'lavender-shell\config.json'
$RunKey      = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$RunName     = 'lavender-shell'
$TaskName    = 'lavender-shell'

# Удалить задачу автозапуска (XML — в backups/ перед удалением).
function Remove-ShellTask {
    [CmdletBinding(SupportsShouldProcess)] param()
    $task = Get-ScheduledTask -TaskName $TaskName -TaskPath '\' -ErrorAction SilentlyContinue
    if (-not $task) { Write-Skip "задачи Планировщика $TaskName нет"; return }
    if (-not $PSCmdlet.ShouldProcess("Планировщик: \$TaskName", 'удалить задачу')) { return }
    $xml = Join-Path $BackupDir "task-$TaskName-$Stamp.xml"
    Export-ScheduledTask -TaskName $TaskName -TaskPath '\' | Set-Content -Path $xml -Encoding Unicode
    Write-Host "Бэкап: $xml"
    Unregister-ScheduledTask -TaskName $TaskName -TaskPath '\' -Confirm:$false
    Write-Ok "задача $TaskName удалена"
}

# Установленный рантайм Windows App SDK (x64) не ниже $Min — по репозиторию пакетов пользователя, без модуля Appx
# (модуль Appx под -WhatIf печатает «Set Alias» на каждый псевдоним).
function Get-AppRuntime([version]$Min) {
    $repo = 'HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages'
    Get-ChildItem $repo -ErrorAction SilentlyContinue |
        Where-Object PSChildName -match '^Microsoft\.WindowsAppRuntime\.2_([\d.]+)_x64__' |
        ForEach-Object { [version]$Matches[1] } | Where-Object { $_ -ge $Min } | Sort-Object -Descending | Select-Object -First 1
}

# SHA-256 файла через .NET: Get-FileHash под -WhatIf печатает строку на каждый путь.
function Get-Sha([string]$Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($Path))) } finally { $sha.Dispose() }
}

# Остановить оболочку: сначала штатно (WM_CLOSE — ядро выходит само и возвращает панель), потом принудительно.
function Stop-Shell {
    [CmdletBinding(SupportsShouldProcess)] param()
    if (-not (Get-Process lavender -ErrorAction SilentlyContinue)) { return }
    if (-not $PSCmdlet.ShouldProcess('lavender.exe', 'остановить оболочку')) { return }
    taskkill /IM lavender.exe | Out-Null
    Wait-Process -Name lavender -Timeout 5 -ErrorAction SilentlyContinue
    if (Get-Process lavender -ErrorAction SilentlyContinue) {
        Write-Host 'Ядро не вышло за 5 с — завершаю принудительно (панель вернёт сторож)'
        Stop-Process -Name lavender -Force
    }
    Wait-Process -Name lavender-helper -Timeout 5 -ErrorAction SilentlyContinue
    Write-Ok 'оболочка остановлена'
}
