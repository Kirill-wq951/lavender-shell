<#
.SYNOPSIS
    Проверка после обновления Windows: оболочка работает, моды загружены, панель задач согласована, бюджет соблюдён.
.DESCRIPTION
    Только чтение, без прав администратора, ≈ 30 с. Система не меняется; пишутся лог и файл последней успешной сборки в reports/raw/.
    На каждую проблему — строка: что не так и какой командой откатить.

    Сборка     — сравнение с последней успешной проверкой.
    Оболочка   — ядро и сторож запущены, есть окна, задача автозапуска, рантайм Windows App SDK, ошибки в логе и падения с момента загрузки.
    Моды       — Windhawk запущен, задача есть, моды включены, DLL мода загружена в работающие процессы-цели (по модулям процесса).
    Панель     — оболочка работает → панель задач скрыта; не работает → панель видна и не прозрачна.
    Бюджет     — частный рабочий набор, CPU и GPU за 30 с: ядро + сторож + windhawk.exe. Eco ≤ 150 МБ, CPU ≤ 0,1%; Full ≤ 300 МБ, CPU < 1%; GPU < 1%.
    Вид        — схема питания, курсор, акцент, обои, экран блокировки, значки ярлыков: обновления могут их сбросить. Только предупреждения.

    Чего проверка НЕ видит:
    - мод загружен, но после обновления Windows его стили не применились — это видно только глазами: открой «Пуск», Проводник, уведомления;
    - рост памяти внутри Проводника и хостов «Пуска» от модов: отделить его от самих процессов без отдельного замера нельзя (measure-mods.ps1).

    Код выхода: 0 — порядок, 1 — предупреждения, 2 — проблема.
.PARAMETER RamLimitMB
    Заменить предел памяти (МБ): проверка неудачного пути.
.PARAMETER CpuLimitPct
    Заменить предел CPU (%): проверка неудачного пути.
.EXAMPLE
    .\scripts\health-check.ps1
#>
[CmdletBinding()]
param(
    [int]$SampleSeconds = 30,
    [double]$RamLimitMB = 0,
    [double]$CpuLimitPct = 0,
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\shell.ps1"
. "$PSScriptRoot\lib\power.ps1"
. "$PSScriptRoot\lib\windhawk.ps1"
. "$PSScriptRoot\lib\native-settings.ps1"
Start-Log 'health-check'

Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class LavenderHealth {
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern long GetWindowLongPtr(IntPtr h, int i);
    public static IntPtr[] Bars() {
        var r = new List<IntPtr>();
        EnumWindows((h, l) => { var s = new StringBuilder(64); GetClassName(h, s, 64); var c = s.ToString();
            if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") r.Add(h); return true; }, IntPtr.Zero);
        return r.ToArray(); }
    public static bool Visible(IntPtr h) { return IsWindowVisible(h); }
    // Прозрачна — WS_EX_LAYERED с альфой 0: так оболочка прячет панель на время работы с ней
    public static bool Transparent(IntPtr h) {
        if ((GetWindowLongPtr(h, -20) & 0x80000) == 0) return false;
        uint key, flags; byte alpha; return GetLayeredWindowAttributes(h, out key, out alpha, out flags) && (flags & 2) != 0 && alpha == 0; }
    public static int VisibleWindows(int pid) {
        int n = 0;
        EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) n++; return true; }, IntPtr.Zero);
        return n; }
    [StructLayout(LayoutKind.Sequential)] struct PMC2 {
        public uint cb, PageFaultCount; public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize;
        public ulong SharedCommitUsage; }
    [DllImport("psapi.dll")] static extern bool GetProcessMemoryInfo(IntPtr h, ref PMC2 c, uint cb);
    public static double PrivateWorkingSetMB(IntPtr h) {
        var c = new PMC2(); c.cb = (uint)Marshal.SizeOf(typeof(PMC2));
        return GetProcessMemoryInfo(h, ref c, c.cb) ? c.PrivateWorkingSetSize.ToUInt64() / 1048576.0 : 0; }
}
'@

$script:Fails = 0
$script:Warns = 0
function Add-Check([ValidateSet('ok', 'warn', 'fail')][string]$Level, [string]$Text, [string]$Fix) {
    switch ($Level) {
        'ok' { Write-Host "  [OK] $Text" }
        'warn' { $script:Warns++; Write-Host "  [!]  $Text" -ForegroundColor Yellow }
        'fail' { $script:Fails++; Write-Host "  [X]  $Text" -ForegroundColor Red }
    }
    if ($Fix) { Write-Host "       → $Fix" -ForegroundColor $(if ($Level -eq 'fail') { 'Red' } else { 'Yellow' }) }
}
function Write-Section([string]$Name) { Write-Host ''; Write-Host $Name -ForegroundColor Cyan }

$RevertAll = '.\scripts\revert-all.ps1 — вернуть всё'
$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime

# --- Сборка ------------------------------------------------------------------------
Write-Section 'Сборка Windows'
$cv = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
$build = "$($cv.CurrentBuild).$($cv.UBR)"
$lastFile = Join-Path $RawDir 'health-last.json'
$last = if (Test-Path $lastFile) { (Get-Content $lastFile -Raw -Encoding UTF8 | ConvertFrom-Json).build } else { $null }
if (-not $last) { Add-Check ok "$build (первая проверка)" }
elseif ($last -eq $build) { Add-Check ok "$build, та же, что при последней успешной проверке" }
else { Add-Check warn "Сборка сменилась: $last → $build. Открой «Пуск», Проводник, уведомления и проверь вид глазами." '.\scripts\revert-mod.ps1 -Name start|explorer|notify — откатить мод, который сломался' }

# --- Оболочка ----------------------------------------------------------------------
Write-Section 'Оболочка'
$core = @(Get-Process lavender -ErrorAction SilentlyContinue)
$helper = @(Get-Process lavender-helper -ErrorAction SilentlyContinue)
$coreRunning = $core.Count -gt 0
if ($coreRunning) { Add-Check ok "ядро запущено, PID $($core[0].Id), с $($core[0].StartTime.ToString('dd.MM HH:mm'))" }
else { Add-Check fail 'Ядро не запущено.' "Запустить: Start-ScheduledTask -TaskName lavender-shell. Снова падает — .\scripts\revert-shell.ps1" }
if ($coreRunning) {
    if ($helper.Count) { Add-Check ok 'сторож запущен' }
    else { Add-Check fail 'Ядро работает без сторожа: при падении панель задач не вернётся сама.' '.\scripts\apply-shell.ps1 -Restart' }
    if ([LavenderHealth]::VisibleWindows($core[0].Id) -gt 0) { Add-Check ok 'окна оболочки на экране' }
    else { Add-Check warn 'У ядра нет видимых окон. Под полноэкранным приложением это нормально; иначе — перезапуск.' '.\scripts\apply-shell.ps1 -Restart' }
}
if (Get-ScheduledTask -TaskName $TaskName -TaskPath '\' -ErrorAction SilentlyContinue) { Add-Check ok 'задача автозапуска есть' }
else { Add-Check fail 'Нет задачи автозапуска оболочки.' '.\scripts\apply-autostart-shell.ps1' }
$rt = Get-AppRuntime '2.6.4.0'
if ($rt) { Add-Check ok "рантайм Windows App SDK $rt" }
else { Add-Check fail 'Нет рантайма Windows App SDK 2.6.4: ядро не запустится.' 'Поставить рантайм (README), снова запустить проверку' }

$log = Join-Path $ShellLocal 'logs\lavender.log'
if ($coreRunning -and (Test-Path $log)) {
    $since = $core[0].StartTime
    $lines = @(Get-Content $log -Encoding UTF8 -Tail 4000 | Where-Object {
        $_.Length -gt 23 -and $(try { [datetime]::ParseExact($_.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss.fff', $null) -ge $since } catch { $false })
    })
    $errs = @($lines | Where-Object { $_ -match '^\S+ \S+ ERR ' })
    # ABM_NEW при входе: Explorer ещё не готов, следующая раскладка регистрирует док снова. Ошибка — только если резерва так и не было.
    if ($lines | Where-Object { $_ -match 'appbar: резерв' }) { $errs = @($errs | Where-Object { $_ -notmatch 'ABM_NEW' }) }
    if ($errs.Count) { Add-Check warn "Ошибок в логе с запуска ядра: $($errs.Count). Последняя: $($errs[-1].Substring(24))" "Лог: $log" }
    else { Add-Check ok 'ошибок в логе с запуска ядра нет' }
}

$names = 'lavender.exe', 'lavender-helper.exe', 'windhawk.exe', 'explorer.exe', 'StartMenuExperienceHost.exe', 'SearchHost.exe', 'ShellExperienceHost.exe', 'ShellHost.exe'
$crashes = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Id = 1000; StartTime = $boot } -ErrorAction SilentlyContinue | Where-Object { $_.Properties[0].Value -in $names })
if (-not $crashes.Count) { Add-Check ok 'падений оболочки и процессов-целей с момента загрузки нет' }
foreach ($c in ($crashes | Group-Object { "$($_.Properties[0].Value) в $($_.Properties[3].Value)" })) {
    if ($c.Name -match 'windhawk|windows-11-') { Add-Check fail "Падение из-за мода: $($c.Name), раз: $($c.Count)." '.\scripts\revert-mod.ps1 -Name <мод из строки выше>; всё сразу — .\scripts\revert-windhawk.ps1' }
    elseif ($c.Name -match '^lavender') { Add-Check fail "Падение оболочки: $($c.Name), раз: $($c.Count)." '.\scripts\revert-shell.ps1, панель задач вернётся' }
    else { Add-Check warn "Падение: $($c.Name), раз: $($c.Count). Модуль не наш, но после обновления проверь." }
}

# --- Моды --------------------------------------------------------------------------
Write-Section 'Моды Windhawk'
$wh = @(Get-Process windhawk -ErrorAction SilentlyContinue)
if ($wh.Count) { Add-Check ok "Windhawk запущен, PID $($wh[0].Id)" }
else { Add-Check fail 'Windhawk не запущен: моды не работают.' 'Запустить: Start-ScheduledTask -TaskName lavender-windhawk. Снова падает — .\scripts\revert-windhawk.ps1' }
if (Get-ScheduledTask -TaskName 'lavender-windhawk' -TaskPath '\' -ErrorAction SilentlyContinue) { Add-Check ok 'задача автозапуска Windhawk есть' }
else { Add-Check fail 'Нет задачи автозапуска Windhawk.' '.\scripts\apply-windhawk.ps1 (UAC)' }

$modTargets = [ordered]@{ start = 'StartMenuExperienceHost', 'SearchHost'; explorer = @('explorer'); notify = 'ShellExperienceHost', 'ShellHost' }
foreach ($mod in $modTargets.Keys) {
    $spec = Get-Content (Join-Path $RepoRoot "design\windhawk\$mod.json") -Raw -Encoding UTF8 | ConvertFrom-Json
    $ini = Get-ModIniPath $spec.mod
    if (-not (Test-Path $ini)) { Add-Check fail "Мод $mod не установлен ($($spec.mod))." 'Установить в окне Windhawk (README), затем .\scripts\apply-mod.ps1 -Name ' + $mod; continue }
    if ((Read-ModIni $ini).Mod['Disabled'] -ne '0') { Add-Check fail "Мод $mod выключен." ".\scripts\apply-mod.ps1 -Name $mod"; continue }
    if (-not $wh.Count) { continue }
    $missing = New-Object System.Collections.Generic.List[string]
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($name in $modTargets[$mod]) {
        foreach ($proc in @(Get-Process $name -ErrorAction SilentlyContinue | Select-Object -First 1)) {
            try {
                if (@($proc.Modules | Where-Object { $_.ModuleName -like "$($spec.mod)*" }).Count) { $found.Add($name) } else { $missing.Add($name) }
            } catch { $missing.Add("$name (нет доступа)") }
        }
    }
    if ($missing.Count) { Add-Check fail "Мод $mod не загружен в: $($missing -join ', '). Несовместимость со сборкой или мод ещё не применился (перепроверь через минуту)." ".\scripts\revert-mod.ps1 -Name $mod — откатить этот мод" }
    elseif ($found.Count) { Add-Check ok "мод $mod загружен в: $($found -join ', ')" }
    else { Add-Check ok "мод $mod включён, процессы-цели сейчас не запущены" }
}

# --- Панель задач ------------------------------------------------------------------
Write-Section 'Панель задач'
$bars = @([LavenderHealth]::Bars())
if (-not $bars.Count) { Add-Check fail 'Окно панели задач не найдено: Explorer не работает.' 'Ctrl+Shift+Esc → «Запустить новую задачу» → explorer.exe' }
else {
    $shown = @($bars | Where-Object { [LavenderHealth]::Visible($_) -and -not [LavenderHealth]::Transparent($_) })
    if ($coreRunning) {
        if ($shown.Count) { Add-Check fail 'Оболочка работает, но системная панель тоже видна: состояния расходятся.' '.\scripts\apply-shell.ps1 -Restart; не помогло — .\scripts\revert-shell.ps1' }
        else { Add-Check ok 'оболочка работает, панель скрыта — согласовано' }
    } else {
        if ($shown.Count -eq $bars.Count) { Add-Check ok 'оболочка не работает, панель видна — согласовано' }
        else { Add-Check fail 'Оболочки нет, а панель скрыта: нечем запускать программы.' '.\scripts\restore-taskbar.ps1' }
    }
}

# --- Бюджет ------------------------------------------------------------------------
Write-Section "Бюджет (замер $SampleSeconds с)"
$procs = @(Get-Process lavender, lavender-helper, windhawk -ErrorAction SilentlyContinue)
if (-not $procs.Count) { Add-Check warn 'Процессов нет, мерить нечего.' }
else {
    $mode = 'full'
    if (Test-Path $log) {
        $m = Select-String -Path $log -Encoding UTF8 -Pattern 'ядро: (?:старт: )?режим (full|eco)' | Select-Object -Last 1
        if ($m) { $mode = $m.Matches[0].Groups[1].Value }
    }
    $ramLimit = if ($RamLimitMB) { $RamLimitMB } elseif ($mode -eq 'eco') { 150 } else { 300 }
    $cpuLimit = if ($CpuLimitPct) { $CpuLimitPct } elseif ($mode -eq 'eco') { 0.1 } else { 1 }
    $gpuLimit = 1

    $coreAge = if ($coreRunning) { ((Get-Date) - $core[0].StartTime).TotalMinutes } else { 999 }
    if ($coreAge -lt 2) { Add-Check warn ("Ядро запущено {0:N1} мин назад: CPU может быть завышен прогревом." -f $coreAge) 'Повтори проверку через пару минут' }

    $cpu0 = ($procs | ForEach-Object { $_.Refresh(); $_.TotalProcessorTime.TotalMilliseconds } | Measure-Object -Sum).Sum
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $paths = @($procs | ForEach-Object { "\GPU Engine(pid_$($_.Id)_*engtype_3D)\Utilization Percentage" })
    $step = [math]::Max(1, [int]($SampleSeconds / 6))
    $sets = @(Get-Counter -Counter $paths -SampleInterval $step -MaxSamples ([int]($SampleSeconds / $step)) -ErrorAction SilentlyContinue)
    $left = $SampleSeconds * 1000 - $sw.ElapsedMilliseconds
    if ($left -gt 0) { Start-Sleep -Milliseconds ([int]$left) }
    $sw.Stop()
    $alive = @($procs | Where-Object { $_.Refresh(); -not $_.HasExited })
    $cpu1 = ($alive | ForEach-Object { $_.TotalProcessorTime.TotalMilliseconds } | Measure-Object -Sum).Sum
    $cpu = ($cpu1 - $cpu0) / ($sw.Elapsed.TotalMilliseconds * [Environment]::ProcessorCount) * 100
    $ram = ($alive | ForEach-Object { [LavenderHealth]::PrivateWorkingSetMB($_.Handle) } | Measure-Object -Sum).Sum
    $gpu = if ($sets.Count) { (($sets | ForEach-Object { ($_.CounterSamples | Measure-Object CookedValue -Sum).Sum }) | Measure-Object -Average).Average } else { 0 }

    $who = ($procs.ProcessName | Sort-Object -Unique) -join ' + '
    Write-Host "  Режим $mode, процессы: $who"
    if ($ram -le $ramLimit) { Add-Check ok ("память {0:N1} МБ из {1:N0}" -f $ram, $ramLimit) }
    else { Add-Check fail ("Память {0:N1} МБ больше предела {1:N0}: это блокер." -f $ram, $ramLimit) '.\scripts\revert-windhawk.ps1 — если растёт Windhawk; .\scripts\revert-shell.ps1 — если ядро' }
    if ($cpu -le $cpuLimit) { Add-Check ok ("CPU {0:N3}%, предел {1}%" -f $cpu, $cpuLimit) }
    else { Add-Check fail ("CPU {0:N3}% больше предела {1}%. Повтори в простое; если держится — это блокер." -f $cpu, $cpuLimit) '.\scripts\revert-shell.ps1' }
    if ($gpu -le $gpuLimit) { Add-Check ok ("GPU {0:N3}%, предел {1}%" -f $gpu, $gpuLimit) }
    else { Add-Check fail ("GPU {0:N3}% больше предела {1}%: постоянной нагрузки быть не должно." -f $gpu, $gpuLimit) '.\scripts\revert-shell.ps1' }
    Write-Host '  Рост памяти внутри Проводника и хостов «Пуска» от модов сюда не входит (measure-mods.ps1).'
}

# --- Вид и питание -----------------------------------------------------------------
Write-Section 'Вид и питание (обновления могут сбросить)'
try {
    $scheme = Get-ActiveSchemeGuid
    # EPP не проверяется: Windows может самостоятельно менять это значение при загрузке.
    $bad = @($PowerSettings | Where-Object { $_.Alias -notlike 'PERFEPP*' } | Where-Object { (Get-PowerValue $scheme $_.Sub $_.Guid).DC -ne $_.Target } | ForEach-Object { $_.Label })
    if ($bad.Count) { Add-Check warn "Питание от батареи сброшено: $($bad -join ', ')." '.\scripts\apply-power.ps1 (UAC)' }
    else { Add-Check ok 'схема питания: DC-значения на месте' }
} catch { Add-Check warn "Схему питания прочитать не удалось: $($_.Exception.Message)" }

if ((Get-ItemProperty 'HKCU:\Control Panel\Cursors').'(default)' -eq 'VOID Spark') { Add-Check ok 'курсор VOID Spark' }
else { Add-Check warn 'Схема курсора не VOID Spark.' '.\scripts\apply-cursor.ps1' }

try {
    $token = (Get-Tokens).full.color.accent.Substring(1, 6)
    $pal = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent').AccentPalette
    if (('{0:X2}{1:X2}{2:X2}' -f $pal[4], $pal[5], $pal[6]) -eq $token.ToUpper()) { Add-Check ok "акцент #$token" }
    else { Add-Check warn 'Акцент сброшен.' '.\scripts\apply-accent.ps1' }
} catch { Add-Check warn "Акцент прочитать не удалось: $($_.Exception.Message)" }

if ((Get-ItemProperty 'HKCU:\Control Panel\Desktop').WallPaper -like '*void-waves*') { Add-Check ok 'обои VOID' }
else { Add-Check warn 'Обои не VOID.' '.\scripts\apply-wallpaper.ps1' }

try {
    . "$PSScriptRoot\lib\lockscreen.ps1"
    if ((Get-LockScreenSource) -like '*void-waves*') { Add-Check ok 'экран блокировки VOID' }
    else { Add-Check warn 'Картинка экрана блокировки не VOID.' '.\scripts\apply-lockscreen.ps1' }
} catch { Add-Check warn "Экран блокировки прочитать не удалось: $($_.Exception.Message)" }

$icons = Read-State 'icons'
if ($icons) {
    $iconDir = Join-Path $env:ProgramData 'lavender-system\icons'
    $roots = @{ user = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'; common = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs' }
    $ws = New-Object -ComObject WScript.Shell
    $native = New-Object System.Collections.Generic.List[string]
    $total = 0
    foreach ($p in $icons.PSObject.Properties) {
        $scope, $rel = $p.Name -split '\\', 2
        $file = Join-Path $roots[$scope] $rel
        if (-not (Test-Path -LiteralPath $file)) { continue }
        $total++
        if (-not $ws.CreateShortcut($file).IconLocation.StartsWith($iconDir, [StringComparison]::OrdinalIgnoreCase)) { $native.Add([IO.Path]::GetFileNameWithoutExtension($rel)) }
    }
    if ($native.Count) { Add-Check warn "Ярлыки с родным значком ($($native.Count) из $total): $(($native | Select-Object -First 5) -join ', ')$(if ($native.Count -gt 5) { '…' })." '.\scripts\apply-icons.ps1 (UAC)' }
    else { Add-Check ok "значки VOID на всех ярлыках ($total)" }
}

# --- Итог --------------------------------------------------------------------------
Write-Host ''
if (-not $script:Fails) {
    @{ build = $build; at = (Get-Date).ToString('s') } | ConvertTo-Json | Set-Content -Path $lastFile -Encoding UTF8
}
$exitCode = 0
if ($script:Fails) {
    $exitCode = 2
    Write-Host "ПРОБЛЕМ: $script:Fails, предупреждений: $script:Warns. Что откатить — в строках со стрелкой. Откат всего: $RevertAll." -ForegroundColor Red
} elseif ($script:Warns) {
    $exitCode = 1
    Write-Host "Проблем нет, предупреждений: $script:Warns." -ForegroundColor Yellow
} else { Write-Host 'Всё в порядке.' -ForegroundColor Green }
Write-Host 'Вид «Пуска», Проводника и уведомлений скрипт не видит: посмотри на них глазами.'
Stop-Log
if (-not $NoPause -and [Environment]::UserInteractive) { Read-Host 'Enter — закрыть окно' | Out-Null }
exit $exitCode
