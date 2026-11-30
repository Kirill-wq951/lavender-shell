<#
.SYNOPSIS
    Откат apply-cursor.ps1: прежняя схема курсоров.
.DESCRIPTION
    Без прав администратора. Запускай из обычного Windows Terminal.
    1. Значения HKCU\Control Panel\Cursors — из backups/cursor-state.json (пустая строка = системный указатель по умолчанию).
    2. Схема «VOID Spark» удаляется из списка Schemes.
    3. SystemParametersInfo(SPI_SETCURSORS).
    4. Папка %LOCALAPPDATA%\lavender-system\cursors удаляется (только наши собранные файлы; после шага 3 они не используются).
    Повторный запуск ничего не меняет.
.EXAMPLE
    .\scripts\revert-cursor.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\native-settings.ps1"
Start-Log 'revert-cursor'
$exitCode = 0

try {
    $key = 'HKCU:\Control Panel\Cursors'
    $s = Read-State 'cursor'
    $changed = 0
    if (-not $s) {
        Write-Host 'Нет backups/cursor-state.json — apply-cursor не запускался, значения не трогаю.'
    } else {
        $raw = Get-Item $key
        foreach ($p in $s.PSObject.Properties) {
            $n = $p.Name; $old = $p.Value
            $name = if ($n -eq '(default)') { '' } else { $n }
            $now = $raw.GetValue($name, $null, 'DoNotExpandEnvironmentNames')
            if ($null -eq $old) {
                if ($null -ne $now -and $PSCmdlet.ShouldProcess("$key\$n", 'Удалить (значения не было)')) { Remove-ItemProperty $key -Name $n; $changed++ }
                continue
            }
            if ("$now" -eq "$old") { continue }
            if ($PSCmdlet.ShouldProcess("$key\$n", "Вернуть «$old»")) {
                if ($n -eq 'Scheme Source') { Set-ItemProperty $key -Name $n -Value ([int]$old) -Type DWord }
                elseif ($n -eq '(default)') { Set-ItemProperty $key -Name $n -Value $old }
                else { Set-ItemProperty $key -Name $n -Value $old -Type ExpandString }
                $changed++
            }
        }
    }
    $schemes = "$key\Schemes"
    if ((Test-Path $schemes) -and $null -ne (Get-ItemProperty $schemes -Name 'VOID Spark' -ErrorAction SilentlyContinue)) {
        if ($PSCmdlet.ShouldProcess("$schemes\VOID Spark", 'Удалить схему')) { Remove-ItemProperty $schemes -Name 'VOID Spark'; $changed++ }
    }
    if ($changed -and -not $WhatIfPreference) { Invoke-Spi 0x57 -Flags 2; Write-Ok 'схема применена (SPI_SETCURSORS)' }
    Write-Host "Возвращено значений: $changed"

    $dir = Join-Path $env:LOCALAPPDATA 'lavender-system\cursors'
    if (Test-Path $dir) {
        if ($PSCmdlet.ShouldProcess($dir, 'Удалить собранные курсоры')) { Remove-Item $dir -Recurse -Force; Write-Ok "удалено: $dir" }
    } else { Write-Skip $dir }
} catch {
    Write-Error $_
    $exitCode = 1
} finally {
    Stop-Log
}
exit $exitCode
