# Рассылка изменений системных настроек (фаза 8): WM_SETTINGCHANGE и SystemParametersInfo.
# Подключается dot-source после common.ps1.

if (-not ('Lavender.SettingsNative' -as [type])) {
    Add-Type -Namespace Lavender -Name SettingsNative -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
[DllImport("user32.dll", SetLastError = true)]
public static extern bool SystemParametersInfo(uint action, uint uParam, IntPtr pvParam, uint fWinIni);
'@
}

# WM_SETTINGCHANGE всем окнам верхнего уровня; $Area — строка lParam («ImmersiveColorSet», «Environment» …)
function Send-SettingChange([string]$Area) {
    $r = [UIntPtr]::Zero
    # HWND_BROADCAST = 0xFFFF, WM_SETTINGCHANGE = 0x1A, SMTO_ABORTIFHUNG = 2
    [Lavender.SettingsNative]::SendMessageTimeout([IntPtr]0xFFFF, 0x1A, [UIntPtr]::Zero, $Area, 2, 5000, [ref]$r) | Out-Null
    Write-Host "Разослано WM_SETTINGCHANGE «$Area»"
}

# SystemParametersInfo без указателя; по умолчанию SPIF_UPDATEINIFILE | SPIF_SENDCHANGE = 3.
# SPI_SETCURSORS только перечитывает реестр: с SPIF_UPDATEINIFILE возвращает FALSE (проверено на 26300) — ему $Flags = 2.
function Invoke-Spi([uint32]$Action, [uint32]$UParam = 0, [uint32]$Flags = 3) {
    if (-not [Lavender.SettingsNative]::SystemParametersInfo($Action, $UParam, [IntPtr]::Zero, $Flags)) {
        throw ("SystemParametersInfo(0x{0:X}) — ошибка {1}" -f $Action, [Runtime.InteropServices.Marshal]::GetLastWin32Error())
    }
}

# Цвет «#RRGGBB» токена → DWORD ABGR, как его хранит реестр (альфа FF)
function ConvertTo-Abgr([string]$Hex, [byte]$Alpha = 0xFF) {
    $h = $Hex.TrimStart('#')
    $r = [Convert]::ToByte($h.Substring(0, 2), 16); $g = [Convert]::ToByte($h.Substring(2, 2), 16); $b = [Convert]::ToByte($h.Substring(4, 2), 16)
    [BitConverter]::ToInt32([byte[]]($r, $g, $b, $Alpha), 0)
}

# Цвет «#RRGGBB» → DWORD ARGB (так хранится DWM ColorizationColor; альфа C4 — как ставит Windows)
function ConvertTo-Argb([string]$Hex, [byte]$Alpha = 0xFF) {
    $h = $Hex.TrimStart('#')
    $r = [Convert]::ToByte($h.Substring(0, 2), 16); $g = [Convert]::ToByte($h.Substring(2, 2), 16); $b = [Convert]::ToByte($h.Substring(4, 2), 16)
    [BitConverter]::ToInt32([byte[]]($b, $g, $r, $Alpha), 0)
}

# Токены дизайна (набор Full — системные цвета от режима не зависят)
function Get-Tokens {
    Get-Content (Join-Path $RepoRoot 'design\tokens.json') -Raw -Encoding UTF8 | ConvertFrom-Json
}
