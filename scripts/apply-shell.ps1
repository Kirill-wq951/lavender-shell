<#
.SYNOPSIS
    Установка оболочки: копия сборки в %LOCALAPPDATA%\lavender-shell\app, конфиг по умолчанию, запуск.
.DESCRIPTION
    Без прав администратора. Из реестра — только ключ отправителя уведомлений (п. 5); автозапуск — apply-autostart-shell.ps1.
    1. Проверяет рантайм Windows App SDK 2.6.4 (Microsoft.WindowsAppRuntime.2 >= 2.6.4.0): без него ядро не запустится.
    2. Останавливает работающую оболочку штатно (WM_CLOSE: ядро само возвращает панель задач), при зависании — принудительно
       (панель вернёт сторож).
    3. Копирует только нужное ядру (≈ 8 МБ): lavender.exe, lavender-helper.exe, Microsoft.WindowsAppRuntime.Bootstrap.dll,
       tokens.json, Assets\Fonts. Совпадающие файлы не копируются.
    4. Если конфига %APPDATA%\lavender-shell\config.json нет — создаёт его: закреплённые приложения по составу мока
       (Проводник, Claude, Telegram, Chrome, Яндекс Браузер, Obsidian, Word, MySQL Workbench, Терминал), найденные в списке
       приложений Windows. Не найденное пропускается. Существующий конфиг не трогается.
    5. Регистрирует отправителя уведомлений помодоро: HKCU\Software\Classes\AppUserModelId\Lavender.Shell (экспорт до — backups/).
    6. Запускает оболочку (если не -NoStart). -Restart — перезапуск, даже если файлы не менялись.
    Откат — revert-shell.ps1.
.PARAMETER Source
    Папка публикации (dotnet publish ядра и помощника). По умолчанию src\bin\shell.
.EXAMPLE
    .\scripts\apply-shell.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$Source,
    [switch]$NoStart,
    # Перезапустить и при совпадающих файлах — например, после замера с --mode (measure-launcher.ps1 -Mode).
    [switch]$Restart
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib\common.ps1"
. "$PSScriptRoot\lib\shell.ps1"
Start-Log 'apply-shell'
$exitCode = 0

try {
    if (-not $Source) { $Source = Join-Path $RepoRoot 'src\bin\shell' }

    $rt = Get-AppRuntime '2.6.4.0'
    if (-not $rt) { throw 'Нет рантайма Windows App SDK 2.6.4 (Microsoft.WindowsAppRuntime.2). Установка рантайма — отдельный шаг с согласия владельца.' }
    Write-Ok "рантайм Windows App SDK $rt"

    $files = @('lavender.exe', 'lavender-helper.exe', 'Microsoft.WindowsAppRuntime.Bootstrap.dll', 'tokens.json')
    foreach ($f in $files) { if (-not (Test-Path (Join-Path $Source $f))) { throw "В сборке нет $f ($Source). Сначала dotnet publish." } }
    # Шрифты и иконки приложений VOID
    $files += @(Get-ChildItem (Join-Path $Source 'Assets') -Recurse -File | ForEach-Object { $_.FullName.Substring($Source.TrimEnd('\').Length + 1) })

    $changed = @($files | Where-Object {
        $dst = Join-Path $ShellApp $_
        -not (Test-Path $dst) -or (Get-Sha (Join-Path $Source $_)) -ne (Get-Sha $dst)
    })
    if ($changed.Count -eq 0) {
        Write-Skip "файлы в $ShellApp совпадают со сборкой"
        if ($Restart) { Stop-Shell }
    }
    else {
        Stop-Shell
        foreach ($f in $changed) {
            $dst = Join-Path $ShellApp $f
            if ($PSCmdlet.ShouldProcess($dst, 'копировать из сборки')) {
                New-Item -ItemType Directory -Force (Split-Path $dst) | Out-Null
                Copy-Item (Join-Path $Source $f) $dst -Force
            }
        }
        if (-not $WhatIfPreference) { Write-Ok "скопировано файлов: $($changed.Count) → $ShellApp" }
    }

    if (Test-Path $ShellConfig) { Write-Skip "конфиг уже есть: $ShellConfig" }
    elseif ($PSCmdlet.ShouldProcess($ShellConfig, 'создать конфиг по умолчанию')) {
        New-Item -ItemType Directory -Force (Split-Path $ShellConfig) | Out-Null
        $text = "// Конфиг оболочки lavender-shell.`r`n" +
                "// mode: auto (по источнику питания) | full | eco.`r`n" +
                "// icons: свои иконки Tabler для приложений дока — часть AppUserModelID или пути -> имя иконки,`r`n" +
                "//   например `"Cursor`": `"terminal-2`". Закреплённые приложения — с системной панели задач.`r`n" +
                "{`r`n  `"mode`": `"auto`",`r`n  `"icons`": {}`r`n}`r`n"
        [IO.File]::WriteAllText($ShellConfig, $text, (New-Object Text.UTF8Encoding $false))
        Write-Ok "конфиг создан: $ShellConfig"
    }

    # Отправитель уведомлений помодоро (фаза 5): без этого ключа Windows не покажет уведомление программы без пакета.
    # Только ветка текущего пользователя; откат — revert-shell.ps1.
    $aumidKey = 'HKCU:\Software\Classes\AppUserModelId\Lavender.Shell'
    $aumid = Get-ItemProperty $aumidKey -ErrorAction SilentlyContinue
    if ($aumid -and $aumid.DisplayName -eq 'VOID') { Write-Skip "отправитель уведомлений уже зарегистрирован: $aumidKey" }
    else {
        Export-RegKey 'HKCU\Software\Classes\AppUserModelId\Lavender.Shell' 'AppUserModelId-Lavender.Shell'
        if ($PSCmdlet.ShouldProcess($aumidKey, 'зарегистрировать отправителя уведомлений (DisplayName = VOID)')) {
            New-Item -Path $aumidKey -Force | Out-Null
            New-ItemProperty -Path $aumidKey -Name DisplayName -Value 'VOID' -PropertyType String -Force | Out-Null
            Write-Ok "отправитель уведомлений: $aumidKey"
        }
    }

    if ($NoStart) { Write-Skip 'запуск пропущен (-NoStart)' }
    elseif (Get-Process lavender -ErrorAction SilentlyContinue) { Write-Skip 'оболочка уже запущена' }
    elseif ($PSCmdlet.ShouldProcess((Join-Path $ShellApp 'lavender.exe'), 'запустить')) {
        Start-Process (Join-Path $ShellApp 'lavender.exe')
        Write-Ok 'оболочка запущена'
    }
} catch {
    $exitCode = 1
    Write-Host "ОШИБКА: $($_.Exception.Message) (строка $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red
} finally {
    Stop-Log
    exit $exitCode
}
