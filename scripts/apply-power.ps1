<#
.SYNOPSIS
    P1, P3, P4: DC-значения схемы «Сбалансированная» — турбобуст, EPP, экран, сон, гибернация.
.DESCRIPTION
    Требует прав администратора (кроме -WhatIf). Меняются только DC-значения (от батареи); AC, яркость,
    макс. состояние процессора и оверлей режима питания не трогаются.
      Турбобуст 0 (отключён), EPP P/E-ядер 72, экран 300 с, сон 900 с, гибернация после 10800 с.
    Оверлей «Лучшая энергоэффективность» сам задаёт EPP 72 на батарее и перекрывает схему; EPP схемы = 72
    нужен на случай, если режим питания переключат на «Сбалансированный» (без оверлея).
    Бэкап: powercfg /export → backups/power-<время>.pow, исходные AC/DC — backups/power-state.json (при первом запуске).
    Совпадающие значения не перезаписываются. Откат — revert-power.ps1.
.EXAMPLE
    .\apply-power.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\power.ps1"
Start-Log 'power'
$exitCode = 0

try {
    Assert-Admin
    $scheme = Get-ActiveSchemeGuid
    # Если активна другая схема — реальность расходится с аудитом: остановиться и спросить
    if ($scheme -ne $SchemeBalanced) { throw "Активна схема $scheme, а не «Сбалансированная» $SchemeBalanced. Остановлено." }

    $rows = foreach ($s in $PowerSettings) {
        $v = Get-PowerValue $scheme $s.Sub $s.Guid
        $ov = Get-OverlayValue $s.Sub $s.Guid
        [pscustomobject]@{ Alias = $s.Alias; Label = $s.Label; Sub = $s.Sub; Guid = $s.Guid; AC = $v.AC; DC = $v.DC
            Overlay = if ($ov) { $ov.DC } else { $null }; Target = $s.Target }
    }
    $rows | Format-Table Label, AC, DC, @{n='Оверлей DC';e={$_.Overlay}}, @{n='DC станет';e={$_.Target}} -AutoSize | Out-String | Write-Host

    $hib = Get-HibernateInfo
    if (-not ($hib.S4 -and $hib.HiberFilePresent -and $hib.HiberFileType -eq 2)) {
        Write-Warning "Гибернация недоступна или файл гибернации сокращённый (S4=$($hib.S4), файл=$($hib.HiberFilePresent), тип=$($hib.HiberFileType)). P4 не будет работать: нужен powercfg /h /type full — отдельное согласование."
    } else { Write-Host 'Гибернация доступна, файл гибернации полный.' }

    $toChange = @($rows | Where-Object { $_.DC -ne $_.Target })
    if (-not $toChange) { Write-Skip 'все DC-значения уже такие, как нужно'; return }

    if (-not $WhatIfPreference) {
        $pow = Join-Path $BackupDir "power-$Stamp.pow"
        powercfg /export $pow $scheme | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "powercfg /export завершился с кодом $LASTEXITCODE" }
        Write-Host "Бэкап: $pow"
    }
    Save-StateOnce 'power' @{
        capturedAt = (Get-Date).ToString('s'); scheme = $scheme
        overlayDc = (Get-ItemProperty $OverlayKey).ActiveOverlayDcPowerScheme
        settings = @($rows | ForEach-Object { [ordered]@{ Alias = $_.Alias; Sub = $_.Sub; Guid = $_.Guid; AC = $_.AC; DC = $_.DC; OverlayDC = $_.Overlay } })
    }

    foreach ($r in $toChange) {
        if ($PSCmdlet.ShouldProcess("$($r.Label) ($($r.Alias))", "DC $($r.DC) → $($r.Target)")) {
            powercfg /setdcvalueindex $scheme $r.Sub $r.Guid $r.Target
            if ($LASTEXITCODE -ne 0) { throw "powercfg /setdcvalueindex $($r.Alias) завершился с кодом $LASTEXITCODE" }
        }
    }
    if ($PSCmdlet.ShouldProcess($scheme, 'powercfg /setactive (применить изменения)')) {
        powercfg /setactive $scheme
        if ($LASTEXITCODE -ne 0) { throw "powercfg /setactive завершился с кодом $LASTEXITCODE" }
    }

    if ($WhatIfPreference) { return }
    $bad = 0
    foreach ($s in $PowerSettings) {
        $v = Get-PowerValue $scheme $s.Sub $s.Guid
        if ($v.DC -eq $s.Target) { Write-Ok "$($s.Label): DC = $($v.DC)" } else { Write-Warning "$($s.Label): DC = $($v.DC), ожидалось $($s.Target)"; $bad++ }
    }
    if ($bad) { $exitCode = 3 }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Log
    if (-not $NoPause) { Read-Host 'Готово. Enter — закрыть окно' | Out-Null }
    exit $exitCode
}
