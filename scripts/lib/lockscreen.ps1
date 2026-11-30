# Картинка экрана блокировки через WinRT Windows.System.UserProfile.LockScreen (фаза 8). Документированный API,
# админ не нужен. Windows копирует картинку к себе — исходный файл после установки не нужен.
# Подключается dot-source после common.ps1. Windows PowerShell 5.1.

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.System.UserProfile.LockScreen, Windows.System.UserProfile, ContentType = WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]

$script:AsTaskOp = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
$script:AsTaskAction = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' } | Select-Object -First 1

function Wait-WinRt($Op, [type]$ResultType) {
    $t = $script:AsTaskOp.MakeGenericMethod($ResultType).Invoke($null, @($Op))
    $t.Wait(-1) | Out-Null
    $t.Result
}

function Set-LockScreenImage([string]$Path) {
    $file = Wait-WinRt ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Path)) ([Windows.Storage.StorageFile])
    $t = $script:AsTaskAction.Invoke($null, @([Windows.System.UserProfile.LockScreen]::SetImageFileAsync($file)))
    $t.Wait(-1) | Out-Null
}

# Путь исходного файла текущей картинки (как его передали в SetImageFileAsync) или $null
function Get-LockScreenSource {
    $u = [Windows.System.UserProfile.LockScreen]::OriginalImageFile
    if ($u -and $u.IsFile) { $u.LocalPath } else { $null }
}

# Сохранить текущую картинку экрана блокировки в файл; расширение — по первым байтам. Возвращает путь.
function Save-LockScreenImage([string]$PathNoExt) {
    $ras = [Windows.System.UserProfile.LockScreen]::GetImageStream()
    $src = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($ras)
    $ms = [IO.MemoryStream]::new(); $src.CopyTo($ms); $src.Dispose()
    $b = $ms.ToArray()
    $ext = if ($b.Length -ge 4 -and $b[0] -eq 0x89 -and $b[1] -eq 0x50) { '.png' } elseif ($b[0] -eq 0xFF -and $b[1] -eq 0xD8) { '.jpg' } else { '.bmp' }
    $out = "$PathNoExt$ext"
    [IO.File]::WriteAllBytes($out, $b)
    $out
}
