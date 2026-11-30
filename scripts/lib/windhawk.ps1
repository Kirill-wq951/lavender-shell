# Файлы модов переносного Windhawk (фаза 8): AppData\Engine\Mods\<id>.ini — UTF-16 LE с BOM,
# разделы [Mod] (LibraryFileName, Disabled, SettingsChangeTime …) и [Settings] (плоские ключи настроек).
# Подключается dot-source после common.ps1.

$WindhawkDir = Join-Path $env:LOCALAPPDATA 'lavender-system\windhawk'

function Get-ModIniPath([string]$Id) { Join-Path $WindhawkDir "AppData\Engine\Mods\$Id.ini" }

# Разделы в порядке файла; значения — строки как есть (после первого «=»)
function Read-ModIni([string]$Path) {
    $doc = [ordered]@{ Mod = [ordered]@{}; Settings = [ordered]@{}; Other = [ordered]@{} }
    $sec = $null
    foreach ($line in [IO.File]::ReadAllLines($Path, [Text.Encoding]::Unicode)) {
        if ($line -match '^\[(.+)\]\s*$') { $sec = $Matches[1]; if ($sec -notin 'Mod', 'Settings') { $doc.Other[$sec] = [ordered]@{} }; continue }
        $i = $line.IndexOf('=')
        if (-not $sec -or $i -lt 0) { continue }
        $k = $line.Substring(0, $i); $v = $line.Substring($i + 1)
        if ($sec -in 'Mod', 'Settings') { $doc[$sec][$k] = $v } else { $doc.Other[$sec][$k] = $v }
    }
    $doc
}

function Write-ModIni([string]$Path, $Doc) {
    $sb = [Text.StringBuilder]::new()
    foreach ($sec in @('Mod', 'Settings') + @($Doc.Other.Keys)) {
        $vals = if ($sec -in 'Mod', 'Settings') { $Doc[$sec] } else { $Doc.Other[$sec] }
        [void]$sb.Append("`r`n[$sec]`r`n")
        foreach ($k in $vals.Keys) { [void]$sb.Append("$k=$($vals[$k])`r`n") }
    }
    # Запись целиком во временный файл и замена — движок не прочитает половину файла
    $tmp = "$Path.tmp"
    [IO.File]::WriteAllText($tmp, $sb.ToString(), [Text.UnicodeEncoding]::new($false, $true))
    Move-Item $tmp $Path -Force
}

function Test-SettingsEqual($A, $B) {
    if ($A.Count -ne $B.Count) { return $false }
    foreach ($k in $A.Keys) { if (-not $B.Contains($k) -or $B[$k] -ne $A[$k]) { return $false } }
    $true
}
