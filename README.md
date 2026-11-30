# lavender-shell

Кастомная оболочка поверх Windows 11 в визуальном стиле VOID. Проект добавляет док, островок виджетов и лаунчер, а также набор настроек внешнего вида Windows. `explorer.exe` остаётся системной оболочкой: при завершении lavender-shell панель задач возвращается.

## Возможности

- Док с приложениями и системными индикаторами; островок с часами, погодой, календарём, помодоро и VPN.
- Лаунчер по `Alt+Space`: приложения, файлы через Windows Search, калькулятор, системные команды и веб-поиск.
- Режимы Full и Eco с автоматическим переключением при смене питания.
- Настраиваемый цветовой акцент, схема курсора, обои, экран блокировки и значки ярлыков.
- Необязательные стили Windhawk для меню «Пуск», Проводника и уведомлений.

## Совместимость

Нужны Windows 11 x64 и установленный Windows App SDK Runtime. Разработка и проверка выполнялись на Windows 11 26H2, сборка 26300.9818. Другие версии Windows и конфигурации экранов отдельно не проверялись. Для Windhawk проверены перечисленные ниже версии модов; обновления Windows могут изменить их совместимость.

Числа автономности из персонального сценария владельца в проект не включены: результат зависит от компьютера, батареи, экрана и запущенных приложений.

## Установка

Все команды запускай в Windows PowerShell 5.1 из обычного Windows Terminal, если рядом не указано `[администратор]`. Скрипты, меняющие систему, сохраняют исходные настройки в локальную папку `backups/`. Перед изменениями рекомендуется создать точку восстановления. Не удаляй `backups/`, пока может понадобиться откат.

### 1. Требования

- [Git for Windows](https://git-scm.com/download/win).
- [.NET SDK 9](https://dotnet.microsoft.com/download/dotnet/9.0).
- Visual Studio 2022 с компонентом «Разработка классических приложений на C++» для NativeAOT.
- [Windows App SDK Runtime](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads), x64, версии 2.6.4 или новее.
- Windhawk 1.7.3 — необязательно, только если нужны моды Windows. Установщик берётся со [страницы релиза](https://github.com/ramensoftware/windhawk/releases/tag/v1.7.3); скрипт установки проверяет подпись и SHA-256.

### 2. Получить исходники

```powershell
git clone https://github.com/Kirill-wq951/lavender-shell.git
Set-Location lavender-shell
Set-ExecutionPolicy -Scope Process Bypass
```

### 3. Собрать приложение

Добавь установщик Visual Studio в `PATH`, затем собери ядро и сторож:

```powershell
$env:PATH += ';C:\Program Files (x86)\Microsoft Visual Studio\Installer'
dotnet publish src/Lavender -c Release -p:PublishAot=true -o src\bin\shell
dotnet publish src/Lavender.Helper -c Release -p:PublishAot=true -o src\bin\shell
```

Тесты логики и проверка дизайн-токенов запускаются отдельно:

```powershell
dotnet test src/Lavender.Tests -c Release
python -I design/tools/check-tokens.py
```

### 4. Установить оболочку

Перед первым запуском можно создать точку восстановления `[администратор]`:

```powershell
.\scripts\apply-system-restore.ps1 -Enable -Description 'lavender-shell install' -AllowFrequencyOverride
```

Из обычного Terminal установи и добавь оболочку в автозапуск:

```powershell
.\scripts\apply-shell.ps1
.\scripts\apply-autostart-shell.ps1
.\scripts\apply-wallpaper.ps1
.\scripts\apply-lockscreen.ps1
.\scripts\apply-accent.ps1
.\scripts\apply-cursor.ps1
```

Значки ярлыков требуют запуска от администратора. Сначала проверь и при необходимости настрой список `design/icons/shortcuts.json`, затем:

```powershell
.\scripts\apply-icons.ps1
```

### 5. Необязательно: стили Windows через Windhawk

Сначала скачай `windhawk_setup.exe` с официальной страницы релиза. Установка движка `[администратор]`:

```powershell
.\scripts\apply-windhawk.ps1 -Installer C:\путь\windhawk_setup.exe
```

Затем из обычного Terminal открой `%LOCALAPPDATA%\lavender-system\windhawk\windhawk.exe`, установи три мода и закрой окно Windhawk:

- Windows 11 Start Menu Styler 1.8;
- Windows 11 File Explorer Styler 1.7.2;
- Windows 11 Notification Center Styler 1.8.

Примени проектные настройки:

```powershell
.\scripts\apply-mod.ps1 -Name start
.\scripts\apply-mod.ps1 -Name explorer
.\scripts\apply-mod.ps1 -Name notify
```

### 6. Проверить

Перезагрузи Windows и запусти:

```powershell
.\scripts\health-check.ps1
```

## Настройка

Пользовательская конфигурация хранится в `%APPDATA%\lavender-shell\config.json`. Скрипт установки создаёт её при первом запуске; последующие установки существующий файл не перезаписывают. Цвета и размеры интерфейса задаются в `design/tokens.json`. Список ярлыков для значков — `design/icons/shortcuts.json`.

Календарь Google настраивается отдельно. Секретный адрес iCal хранится в Диспетчере учётных данных Windows:

```powershell
.\scripts\set-calendar.ps1
```

### Питание

Необязательная настройка `apply-power.ps1` меняет только значения схемы «Сбалансированная» при работе от батареи. Она ограничивает турбобуст и задаёт интервалы выключения экрана, сна и гибернации. Сначала посмотри план без изменений:

```powershell
.\scripts\apply-power.ps1 -WhatIf
```

Если значения подходят этому устройству, запусти скрипт от администратора. Исходные значения сохраняются в `backups/power-state.json`; возврат — `revert-power.ps1`.

## Откат

Полный откат настроек оболочки, Windhawk, оформления и схемы питания:

```powershell
.\scripts\revert-all.ps1 -WhatIf
.\scripts\revert-all.ps1
```

Первый шаг настоящего отката — точка восстановления через UAC. Если точка не создана или окно UAC отклонено, откат остановится до изменений. По умолчанию конфигурация и учётные данные календаря остаются на месте. Удалить их тоже:

```powershell
.\scripts\revert-all.ps1 -RemoveUserData
```

Отдельный откат Windhawk: `revert-windhawk.ps1`. Если оболочка завершилась аварийно и панель задач не вернулась, выполни `restore-taskbar.ps1` или перезапусти Проводник через Диспетчер задач.

## Лицензии

Условия сторонних шрифтов, значков и данных перечислены в [`design/LICENSES.md`](design/LICENSES.md). Для исходного кода проекта отдельная лицензия пока не назначена: публичная доступность репозитория сама по себе не предоставляет право распространять или изменять его.
