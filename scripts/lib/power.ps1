# Параметры схемы питания фазы 1 (P1, P3, P4) и чтение их значений через powercfg.
# Используется apply-power.ps1, revert-power.ps1 и measure-phase1-check.ps1.

$SchemeBalanced = '381b4222-f694-41f0-9685-ff5bb260df2e'
$OverlayKey     = 'HKLM:\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes'

# Target — новое DC-значение (утверждено владельцем 2026-10-28). AC не меняется.
$PowerSettings = @(
    @{ Alias = 'PERFBOOSTMODE'; Label = 'Турбобуст';           Sub = '54533251-82be-4824-96c1-47b60b740d00'; Guid = 'be337238-0d82-4146-a960-4f3749d470c7'; Target = 0 }
    @{ Alias = 'PERFEPP';       Label = 'EPP P-ядер (схема)';  Sub = '54533251-82be-4824-96c1-47b60b740d00'; Guid = '36687f9e-e3a5-4dbf-b1dc-15eb381c6863'; Target = 72 }
    @{ Alias = 'PERFEPP1';      Label = 'EPP E-ядер (схема)';  Sub = '54533251-82be-4824-96c1-47b60b740d00'; Guid = '36687f9e-e3a5-4dbf-b1dc-15eb381c6864'; Target = 72 }
    @{ Alias = 'VIDEOIDLE';     Label = 'Отключение экрана, с'; Sub = '7516b95f-f776-4464-8c53-06167f40cc99'; Guid = '3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e'; Target = 300 }
    @{ Alias = 'STANDBYIDLE';   Label = 'Сон, с';               Sub = '238c9fa8-0aad-41ed-83f4-97be242c8f20'; Guid = '29f6c1db-86da-48c5-9fdb-f2b67b1f44da'; Target = 900 }
    @{ Alias = 'HIBERNATEIDLE'; Label = 'Гибернация после, с';  Sub = '238c9fa8-0aad-41ed-83f4-97be242c8f20'; Guid = '9d7815a6-7ee4-497e-8888-515a05f02364'; Target = 10800 }
)

function Get-ActiveSchemeGuid {
    $line = powercfg /getactivescheme
    if ($line -match '([0-9a-fA-F]{8}-[0-9a-fA-F-]{27})') { return $Matches[1].ToLower() }
    throw "Не удалось определить активную схему: $line"
}

# Вывод powercfg локализован, поэтому берём не подписи, а две последние строки вида «...: 0x...» — это AC и DC.
function Get-PowerValue([string]$Scheme, [string]$Sub, [string]$Guid) {
    $out = powercfg /qh $Scheme $Sub $Guid
    if ($LASTEXITCODE -ne 0) { throw "powercfg /qh $Sub $Guid завершился с кодом $LASTEXITCODE" }
    $hex = @($out | Select-String ':\s*0x([0-9a-fA-F]+)\s*$' | ForEach-Object { $_.Matches[0].Groups[1].Value })
    if ($hex.Count -lt 2) { throw "Не разобран вывод powercfg для $Guid" }
    [pscustomobject]@{ AC = [Convert]::ToInt64($hex[-2], 16); DC = [Convert]::ToInt64($hex[-1], 16) }
}

# Значения оверлея режима питания (если он задаёт этот параметр) — они перекрывают схему
function Get-OverlayValue([string]$Sub, [string]$Guid) {
    $p = Get-ItemProperty $OverlayKey -ErrorAction SilentlyContinue
    $ov = $p.ActiveOverlayDcPowerScheme
    if (-not $ov -or $ov -eq '00000000-0000-0000-0000-000000000000') { return $null }
    $v = Get-ItemProperty "$OverlayKey\$ov\$Sub\$Guid" -ErrorAction SilentlyContinue
    if ($v -and $null -ne $v.DCSettingIndex) { return [pscustomobject]@{ Overlay = $ov; DC = $v.DCSettingIndex } }
    return $null
}

# Гибернация: GetPwrCapabilities → SYSTEM_POWER_CAPABILITIES. Не зависит от языка вывода powercfg /a.
# Смещения BOOLEAN-полей: 6 — SystemS4, 8 — HiberFilePresent, 22 — HiberFileType (1 — сокращённый, 2 — полный).
function Get-HibernateInfo {
    if (-not ('LavenderShell.PowrProf' -as [type])) {
        Add-Type -Namespace LavenderShell -Name PowrProf -MemberDefinition '[DllImport("powrprof.dll")] public static extern bool GetPwrCapabilities(byte[] caps);'
    }
    $buf = New-Object byte[] 256
    if (-not [LavenderShell.PowrProf]::GetPwrCapabilities($buf)) { throw 'GetPwrCapabilities не сработал' }
    [pscustomobject]@{ S4 = [bool]$buf[6]; HiberFilePresent = [bool]$buf[8]; HiberFileType = $buf[22] }
}
