<#
.SYNOPSIS
    Курсоры VOID Spark (фаза 8, модификация 2).
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal под текущим пользователем.
    1. Исходная схема (все значения HKCU\Control Panel\Cursors) — один раз в backups/cursor-state.json; ключ — reg export.
    2. Собирает курсоры из design/cursors/spark (design/tools/gen-cursors.ps1) и кладёт в
       %LOCALAPPDATA%\lavender-system\cursors\spark — только изменившиеся файлы. Папка отдельно от оболочки:
       revert-shell.ps1 её не удаляет.
    3. Схема «VOID Spark»: 17 указателей (полные пути), «Scheme Source» = 1 (схема пользователя),
       та же схема в списке HKCU\Control Panel\Cursors\Schemes — видна в «Свойствах мыши».
       Размер указателя (CursorBaseSize) не меняется.
    4. SystemParametersInfo(SPI_SETCURSORS) — применяется сразу, без выхода из системы.
    Повторный запуск ничего не меняет. Откат — revert-cursor.ps1.
.EXAMPLE
    .\scripts\apply-cursor.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\native-settings.ps1"
Start-Log 'apply-cursor'
$exitCode = 0

try {
    $key = 'HKCU:\Control Panel\Cursors'
    $scheme = 'VOID Spark'
    # Порядок — как в строке схемы Windows (Schemes) и в файле владельца
    $order = 'Arrow', 'Help', 'AppStarting', 'Wait', 'Crosshair', 'IBeam', 'NWPen', 'No', 'SizeNS', 'SizeWE',
             'SizeNWSE', 'SizeNESW', 'SizeAll', 'UpArrow', 'Hand', 'Pin', 'Person'
    $animated = 'AppStarting', 'Wait'

    $cur = Get-ItemProperty $key
    $state = [ordered]@{}
    foreach ($n in @('(default)', 'Scheme Source') + $order) { $state[$n] = $cur.$n }
    Save-StateOnce 'cursor' $state
    Export-RegKey 'HKCU\Control Panel\Cursors' 'Cursors-HKCU'

    # Сборка во временную папку и копирование изменившихся файлов
    $dest = Join-Path $env:LOCALAPPDATA 'lavender-system\cursors\spark'
    $tmp = Join-Path $env:TEMP "lavender-spark-$Stamp"
    & powershell -NoProfile -STA -ExecutionPolicy Bypass -File (Join-Path $RepoRoot 'design\tools\gen-cursors.ps1') -OutDir $tmp | Out-Null
    if ($LASTEXITCODE) { throw "gen-cursors.ps1 завершился с кодом $LASTEXITCODE" }
    $copied = 0
    foreach ($f in Get-ChildItem $tmp) {
        $target = Join-Path $dest $f.Name
        if ((Test-Path $target) -and (Get-FileHash $target).Hash -eq (Get-FileHash $f.FullName).Hash) { continue }
        if ($PSCmdlet.ShouldProcess($target, 'Скопировать курсор')) {
            New-Item -ItemType Directory -Force $dest | Out-Null
            Copy-Item $f.FullName $target -Force; $copied++
        }
    }
    Remove-Item $tmp -Recurse -Force -WhatIf:$false
    if ($copied) { Write-Ok "файлов курсоров обновлено: $copied ($dest)" } elseif (-not $WhatIfPreference) { Write-Skip 'файлы курсоров' }

    # Полный путь, не %LOCALAPPDATA%: при входе Windows грузит курсоры раньше, чем определены переменные пользователя, —
    # с %LOCALAPPDATA% после перезагрузки возвращалась системная схема (найдено владельцем 02.11). %SystemRoot% у системных схем — системная.
    $rel = $dest
    $paths = [ordered]@{}
    foreach ($n in $order) { $paths[$n] = "$rel\$($n.ToLower())$(if ($n -in $animated) { '.ani' } else { '.cur' })" }

    $changed = 0
    $raw = Get-Item $key
    foreach ($n in $order) {
        $now = $raw.GetValue($n, $null, 'DoNotExpandEnvironmentNames')
        if ($now -eq $paths[$n] -and $raw.GetValueKind($n) -eq 'ExpandString') { continue }
        if ($PSCmdlet.ShouldProcess("$key\$n", $paths[$n])) { Set-ItemProperty $key -Name $n -Value $paths[$n] -Type ExpandString; $changed++ }
    }
    if ($raw.GetValue('') -ne $scheme -and $PSCmdlet.ShouldProcess("$key\(default)", $scheme)) { Set-ItemProperty $key -Name '(default)' -Value $scheme; $changed++ }
    if ($cur.'Scheme Source' -ne 1 -and $PSCmdlet.ShouldProcess("$key\Scheme Source", '1')) { Set-ItemProperty $key -Name 'Scheme Source' -Value 1 -Type DWord; $changed++ }

    $schemes = "$key\Schemes"
    $line = ($paths.Values) -join ','
    $nowLine = if (Test-Path $schemes) { (Get-Item $schemes).GetValue($scheme, $null, 'DoNotExpandEnvironmentNames') } else { $null }
    if ($nowLine -ne $line -and $PSCmdlet.ShouldProcess("$schemes\$scheme", 'Записать схему')) {
        if (-not (Test-Path $schemes)) { New-Item $schemes -Force | Out-Null }
        New-ItemProperty $schemes -Name $scheme -Value $line -PropertyType ExpandString -Force | Out-Null; $changed++
    }

    if (($changed -or $copied) -and -not $WhatIfPreference) {
        Invoke-Spi 0x57 -Flags 2   # SPI_SETCURSORS, SPIF_SENDCHANGE
        Write-Ok 'схема применена (SPI_SETCURSORS)'
    }
    Write-Host "Изменено значений реестра: $changed"
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
}
exit $exitCode
