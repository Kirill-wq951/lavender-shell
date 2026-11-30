<#
.SYNOPSIS
    Windhawk 1.7.3, переносная версия (фаза 8, модификация 4 — движок модов).
.DESCRIPTION
    Права администратора — установщик Windhawk требует повышения (manifest winget: elevationRequired). Запуск через UAC.
    1. Установщик: путь -Installer или backups/windhawk/windhawk_setup.exe. Проверка SHA-256 (из релиза GitHub v1.7.3)
       и подписи Authenticode (Michael Maltsev). Не совпало — стоп.
    2. Если %LOCALAPPDATA%\lavender-system\windhawk\windhawk.exe уже есть — установка пропускается.
       Иначе: windhawk_setup.exe /S /PORTABLE /D=<папка>.
    3. Проверка, что получилась именно переносная версия: нет службы «Windhawk», нет C:\Program Files\Windhawk.
       Иначе — стоп с сообщением (откат — revert-windhawk.ps1, он удаляет и стандартную установку её деинсталлятором).
    4. Движок — только в процессы-цели: AppData\Engine\settings.ini Exclude=* и Include=<цели> (по исходнику v1.7.3:
       процесс пропускается, если подходит под Exclude и не подходит под Include; шаблон без «\» — имя файла).
       Игры, критичные и несовместимые процессы и так исключены (InjectInto* = 0 — не меняются).
    5. Автозапуск — задача Планировщика «lavender-windhawk»: при входе текущего пользователя, обычные права,
       windhawk.exe -tray-only. Первый запуск — тоже через задачу: Windhawk не должен работать с правами администратора.
    Повторный запуск ничего не меняет. Откат — revert-windhawk.ps1.
.EXAMPLE
    .\scripts\apply-windhawk.ps1 -WhatIf -Installer C:\path\windhawk_setup.exe
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$Installer,
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
Start-Log 'apply-windhawk'
$exitCode = 0

$Sha256 = '5116CC1703384AAC88B8D7A3B57F172AEA5DA32B6DF7355FB2F8247D23813C8F'   # v1.7.3, GitHub release asset digest
$Signer = 'Michael Maltsev'
$TaskName = 'lavender-windhawk'
# Процессы, в которые нужны моды фазы 8: Проводник; «Пуск» и поиск; центр уведомлений и быстрые настройки
$Targets = 'explorer.exe', 'StartMenuExperienceHost.exe', 'SearchHost.exe', 'ShellExperienceHost.exe', 'ShellHost.exe'

try {
    Assert-Admin
    $dir = Join-Path $env:LOCALAPPDATA 'lavender-system\windhawk'
    $exe = Join-Path $dir 'windhawk.exe'
    if (Test-Path $exe) {
        Write-Skip "Windhawk уже есть: $exe ($((Get-Item $exe).VersionInfo.ProductVersion))"
    } else {
        if (-not $Installer) { $Installer = Join-Path $BackupDir 'windhawk\windhawk_setup.exe' }
        if (-not (Test-Path $Installer)) { throw "Нет установщика: $Installer" }
        $hash = (Get-FileHash $Installer -Algorithm SHA256).Hash
        if ($hash -ne $Sha256) { throw "SHA-256 установщика $hash не совпадает с релизом v1.7.3" }
        $sig = Get-AuthenticodeSignature $Installer
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch $Signer) { throw "Подпись установщика: $($sig.Status), $($sig.SignerCertificate.Subject)" }
        Write-Ok "установщик проверен: SHA-256 и подпись ($Signer)"
        # Копия установщика в backups/ — для повторной установки без сети
        $keep = Join-Path $BackupDir 'windhawk\windhawk_setup.exe'
        if ((Resolve-Path $Installer).Path -ne $keep -and -not $WhatIfPreference) { New-Item -ItemType Directory -Force (Split-Path $keep) | Out-Null; Copy-Item $Installer $keep -Force }
        if ($PSCmdlet.ShouldProcess($dir, 'Установить переносную версию Windhawk')) {
            # /D= — последним и без кавычек (правило NSIS)
            $p = Start-Process $Installer -ArgumentList "/S /PORTABLE /D=$dir" -Wait -PassThru
            Write-Host "Установщик: код выхода $($p.ExitCode)"
            if (-not (Test-Path $exe)) { throw "После установки нет $exe" }
            Write-Ok "Windhawk $((Get-Item $exe).VersionInfo.ProductVersion): $dir"
        }
    }
    if (-not $WhatIfPreference) {
        $svc = Get-Service -Name 'Windhawk*' -ErrorAction SilentlyContinue
        $std = Test-Path "$env:ProgramFiles\Windhawk"
        if ($svc -or $std) { throw "Получилась стандартная установка (служба: $($svc.Name); Program Files: $std). Откат — revert-windhawk.ps1" }
        Write-Ok 'переносная версия: службы и Program Files\Windhawk нет'
    }

    # 4. Список процессов движка
    $engineIni = Join-Path $dir 'AppData\Engine\settings.ini'
    $want = @{ Exclude = '*'; Include = ($Targets -join '|') }
    $changed = $false
    $lines = if (Test-Path $engineIni) { @(Get-Content $engineIni) } else { @('[Settings]') }
    foreach ($k in 'Exclude', 'Include') {
        $i = [array]::FindIndex([string[]]$lines, [Predicate[string]] { param($l) $l -match "^$k=" })
        $line = "$k=$($want[$k])"
        if ($i -ge 0 -and $lines[$i] -eq $line) { continue }
        if ($i -ge 0) { $lines[$i] = $line } else { $lines += $line }
        $changed = $true
    }
    if ($changed) {
        if ($PSCmdlet.ShouldProcess($engineIni, "Exclude=* Include=$($want.Include)")) {
            $lines | Set-Content $engineIni -Encoding Unicode   # Windhawk пишет ini в UTF-16 LE
            Write-Ok "движок — только в: $($want.Include)"
        }
    } else { Write-Skip 'список процессов движка' }

    # 5. Автозапуск
    $task = Get-ScheduledTask -TaskName $TaskName -TaskPath '\' -ErrorAction SilentlyContinue
    $user = "$env:USERDOMAIN\$env:USERNAME"
    if ($task -and $task.Actions[0].Execute -eq $exe) { Write-Skip "задача «$TaskName»" }
    elseif ($PSCmdlet.ShouldProcess($TaskName, 'Задача Планировщика: при входе, windhawk.exe -tray-only')) {
        $action = New-ScheduledTaskAction -Execute $exe -Argument '-tray-only' -WorkingDirectory $dir
        $trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
        $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Priority 4
        Register-ScheduledTask -TaskName $TaskName -TaskPath '\' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
        Write-Ok "задача «$TaskName»"
    }
    if (-not $WhatIfPreference) {
        if (Get-Process windhawk -ErrorAction SilentlyContinue) {
            if ($changed) { Write-Host 'Windhawk запущен — новый список процессов действует после перезапуска (revert/apply или windhawk.exe -restart -tray-only)' }
        } else {
            Start-ScheduledTask -TaskName $TaskName -TaskPath '\'
            Start-Sleep 3
            $p = Get-Process windhawk -ErrorAction SilentlyContinue
            Write-Ok "Windhawk запущен задачей (PID $($p.Id -join ', '))"
        }
    }
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
    if (-not $NoPause -and -not $WhatIfPreference -and [Environment]::UserInteractive) { Read-Host 'Enter — закрыть' | Out-Null }
}
exit $exitCode
