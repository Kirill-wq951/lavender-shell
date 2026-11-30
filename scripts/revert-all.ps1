<#
.SYNOPSIS
    Полный возврат к исходному виду Windows: оболочка, моды, вид системы, схема питания.
.DESCRIPTION
    Запускать из обычного Windows Terminal. Упакованная среда приложения может виртуализировать HKCU. Одно окно UAC.
    Вызывает существующие revert-*.ps1 дочерними процессами и в конце печатает таблицу: шаг, код выхода.

    1. Через UAC: точка восстановления «lavender-shell revert-all <дата>» с проверкой, что она есть.
       Отказ в UAC или точка не создана — останов, ничего не изменено.
    2. Там же: revert-icons (ярлыки «Пуска» из копий), revert-power (исходные DC-значения схемы).
    3. Обычные права: revert-cursor, revert-accent, revert-wallpaper, revert-lockscreen.
       Обои и экран блокировки возвращаются раньше оболочки: при -RemoveUserData картинка VOID удаляется вместе с её папкой.
    4. revert-windhawk: моды выгружаются, задача и папка Windhawk удаляются.
    5. revert-shell: ядро останавливается, панель задач возвращается, задача автозапуска и программа удаляются.
    6. Проверка: панель видна, процессов и задач нет, папки программ нет, DC-значения исходные, схема курсора не наша.

    Шаг упал — остальные всё равно выполняются: частичный возврат лучше, чем никакого. Код выхода 1, в таблице видно, что не вышло.
    Повторный запуск ничего не ломает: каждый revert-* идемпотентен.

    .NET SDK, Visual Studio и Windows App SDK Runtime не удаляются.
    После установки заново моды Windhawk нужно снова поставить в окне Windhawk (README).
.PARAMETER RemoveUserData
    Также удалить конфиг, картинку обоев и секретные адреса календаря. По умолчанию они остаются.
.EXAMPLE
    .\scripts\revert-all.ps1 -WhatIf
.EXAMPLE
    .\scripts\revert-all.ps1
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$RemoveUserData,
    [switch]$NoPause,
    # Внутреннее: часть с правами администратора, её запускает сам скрипт через UAC.
    [switch]$AdminPart,
    [string]$ResultFile
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\shell.ps1"
. "$PSScriptRoot\lib\power.ps1"

$Results = New-Object System.Collections.Generic.List[object]

function Invoke-Step([string]$Name, [string]$Script, [string[]]$ArgList = @()) {
    Write-Host ''
    Write-Host "=== $Name ($Script) ===" -ForegroundColor Cyan
    $params = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot $Script)) + $ArgList
    if ($WhatIfPreference) { $params += '-WhatIf' }
    try {
        & powershell @params | ForEach-Object { Write-Host $_ }
        $code = $LASTEXITCODE
    } catch {
        Write-Host "ОШИБКА: $($_.Exception.Message)" -ForegroundColor Red
        $code = -1
    }
    $Results.Add([pscustomobject]@{ Step = $Name; Code = $code })
    $code
}

# Шаги, которым нужны права администратора. Без точки восстановления: в -WhatIf её создать нельзя.
function Invoke-AdminSteps {
    [void](Invoke-Step 'Значки ярлыков' 'revert-icons.ps1' @('-NoPause'))
    [void](Invoke-Step 'Схема питания' 'revert-power.ps1' @('-NoPause'))
}

# --- Часть с правами администратора ------------------------------------------------
if ($AdminPart) {
    Start-Log 'revert-all-admin'
    $code = 0
    try {
        Assert-Admin
        $point = Invoke-Step 'Точка восстановления' 'apply-system-restore.ps1' @('-Description', "lavender-shell revert-all $(Get-Date -Format 'yyyy-MM-dd')", '-AllowFrequencyOverride', '-NoPause')
        if ($point -ne 0) { $code = 3 }
        else { Invoke-AdminSteps }
    } catch {
        Write-Host "ОШИБКА: $($_.Exception.Message)" -ForegroundColor Red
        $code = 3
    }
    $Results | ConvertTo-Json | Set-Content -Path $ResultFile -Encoding UTF8
    Stop-Log
    exit $code
}

# --- Основная часть ----------------------------------------------------------------
# Упакованная среда может виртуализировать реестр и папки профиля; проверяем цепочку родительских процессов.
function Test-InPackagedHost {
    $id = $PID
    for ($i = 0; $i -lt 12 -and $id; $i++) {
        $p = Get-CimInstance Win32_Process -Filter "ProcessId = $id"
        if (-not $p) { break }
        if ($p.ExecutablePath -match '\\WindowsApps\\') { return $true }
        $id = $p.ParentProcessId
    }
    $false
}

if (-not $WhatIfPreference -and (Test-InPackagedHost)) {
    Write-Host 'Запуск из упакованного приложения отменён: оно может виртуализировать реестр и папки профиля.' -ForegroundColor Red
    Write-Host 'Запусти скрипт из обычного Windows Terminal. Ничего не изменено; план можно просмотреть с -WhatIf.' -ForegroundColor Red
    exit 2
}

Start-Log 'revert-all'
$exitCode = 0
try {
    if ($WhatIfPreference) {
        Write-Host ''
        Write-Host 'Через UAC будет создана точка восстановления — в -WhatIf пропущено.' -ForegroundColor Cyan
        Invoke-AdminSteps
    } else {
        $result = Join-Path $RawDir "revert-all-admin-$Stamp.json"
        $argLine = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -AdminPart -ResultFile `"$result`""
        try {
            $p = Start-Process powershell -Verb RunAs -ArgumentList $argLine -Wait -PassThru
        } catch {
            Write-Host 'Окно UAC отклонено. Ничего не изменено.' -ForegroundColor Yellow
            $exitCode = 2
            return
        }
        if (Test-Path $result) { @(Get-Content $result -Raw -Encoding UTF8 | ConvertFrom-Json) | ForEach-Object { $Results.Add($_) } }
        if ($p.ExitCode -eq 3 -or -not (Test-Path $result)) {
            Write-Host 'Точка восстановления не создана. Остановка: ничего не изменено. Лог — reports\raw\revert-all-admin-*.log' -ForegroundColor Red
            $exitCode = 2
            return
        }
    }

    [void](Invoke-Step 'Курсор' 'revert-cursor.ps1')
    [void](Invoke-Step 'Акцент и тема' 'revert-accent.ps1')
    [void](Invoke-Step 'Обои' 'revert-wallpaper.ps1')
    [void](Invoke-Step 'Экран блокировки' 'revert-lockscreen.ps1')
    [void](Invoke-Step 'Windhawk и моды' 'revert-windhawk.ps1' @('-NoPause'))
    $shellArgs = if ($RemoveUserData) { @('-RemoveConfig', '-RemoveCredentials') } else { @() }
    [void](Invoke-Step 'Оболочка' 'revert-shell.ps1' $shellArgs)

    Write-Host ''
    Write-Host 'Итог:' -ForegroundColor Green
    foreach ($r in $Results) {
        $mark = if ($r.Code -eq 0) { 'OK    ' } else { "код $($r.Code) " }
        Write-Host ("  {0} {1}" -f $mark, $r.Step) -ForegroundColor $(if ($r.Code -eq 0) { 'Gray' } else { 'Red' })
    }
    if (@($Results | Where-Object { $_.Code -ne 0 }).Count) { $exitCode = 1 }

    if ($WhatIfPreference) {
        Write-Host ''
        Write-Host '-WhatIf: система не менялась.' -ForegroundColor Cyan
        return
    }

    # Проверка результата
    $left = New-Object System.Collections.Generic.List[string]
    if (@(Get-Process lavender, lavender-helper, windhawk -ErrorAction SilentlyContinue).Count) { $left.Add('запущены процессы оболочки или Windhawk') }
    foreach ($t in 'lavender-shell', 'lavender-windhawk') { if (Get-ScheduledTask -TaskName $t -TaskPath '\' -ErrorAction SilentlyContinue) { $left.Add("задача Планировщика $t") } }
    foreach ($d in $ShellLocal, (Join-Path $env:LOCALAPPDATA 'lavender-system\windhawk'), (Join-Path $env:LOCALAPPDATA 'lavender-system\cursors')) { if (Test-Path $d) { $left.Add("папка $d") } }
    Add-Type -Namespace LavenderAll -Name W -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
'@
    if (-not [LavenderAll.W]::IsWindowVisible([LavenderAll.W]::FindWindow('Shell_TrayWnd', $null))) { $left.Add('панель задач скрыта: запусти restore-taskbar.ps1') }
    if ((Get-ItemProperty 'HKCU:\Control Panel\Cursors').'(default)' -eq 'VOID Spark') { $left.Add('схема курсора VOID Spark') }
    $power = Read-State 'power'
    if ($power) {
        foreach ($s in $power.settings) {
            if ((Get-PowerValue $power.scheme $s.Sub $s.Guid).DC -ne $s.DC) { $left.Add("питание: $($s.Alias) не исходное") }
        }
    }
    Write-Host ''
    if ($left.Count) {
        $exitCode = 1
        Write-Host 'Проверка: осталось' -ForegroundColor Red
        $left | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    } else { Write-Ok 'проверка: процессов, задач и папок нет, панель видна, курсор и питание исходные' }
    Write-Host 'Перезагрузи компьютер: так Проводник и хосты «Пуска» точно запустятся без остатков модов.'
    if (-not $RemoveUserData) { Write-Host "Конфиг и адреса календаря оставлены: $(Split-Path $ShellConfig). Удалить — с -RemoveUserData." }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Log
    if (-not $NoPause -and -not $WhatIfPreference -and [Environment]::UserInteractive) { Read-Host 'Enter — закрыть окно' | Out-Null }
    exit $exitCode
}
