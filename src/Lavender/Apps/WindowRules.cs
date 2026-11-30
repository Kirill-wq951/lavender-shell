namespace Lavender;

/// <summary>Свойства окна верхнего уровня, нужные, чтобы решить, показывать ли его в доке.</summary>
public readonly record struct WindowFacts(bool Visible, bool Cloaked, bool HasOwner, long ExStyle, string ClassName, bool OwnProcess);

/// <summary>Правила «как у панели задач» и сопоставление окон с закреплёнными приложениями. Без WinUI — покрыты тестами.</summary>
public static class WindowRules
{
    public const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;

    /// <summary>Окна оболочки Windows, которые видимы и без владельца, но на панели задач не бывают.</summary>
    static readonly HashSet<string> SystemClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow", "ControlCenterWindow",
    };

    /// <summary>
    /// Видимое, не скрытое DWM (другой рабочий стол, приостановленное приложение Store), не своё;
    /// WS_EX_APPWINDOW — всегда на панели; иначе — без владельца, не WS_EX_TOOLWINDOW и не WS_EX_NOACTIVATE.
    /// </summary>
    public static bool IsTaskbarWindow(in WindowFacts f)
    {
        if (!f.Visible || f.Cloaked || f.OwnProcess || SystemClasses.Contains(f.ClassName)) return false;
        if ((f.ExStyle & WS_EX_APPWINDOW) != 0) return true;
        if (f.HasOwner || (f.ExStyle & WS_EX_TOOLWINDOW) != 0 || (f.ExStyle & WS_EX_NOACTIVATE) != 0) return false;
        return true;
    }

    /// <summary>
    /// AppUserModelID совпадают, если равны или один — начало другого до точки:
    /// окна Chrome — «Chrome.UserData.Profile1», в списке приложений — «Chrome»; у Яндекс Браузера — наоборот.
    /// </summary>
    public static bool SameAumid(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        return Prefix(a, b) || Prefix(b, a);
        static bool Prefix(string longer, string shorter) =>
            longer.Length > shorter.Length && longer[shorter.Length] == '.' &&
            longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Идентификаторы приложения с панели задач и окна: AppUserModelID (с префиксом до точки) или путь.</summary>
    public static bool SameAppId(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && (string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || SameAumid(a, b));

    /// <summary>
    /// Идентификатор, под которым панель задач показывает программу без своего AppUserModelID: путь к exe,
    /// где известная папка заменена её GUID — «{6D809377-…}\FlyFrogLLC\Happ\Happ.exe» (так в UIA панели).
    /// folders — пары (GUID, путь папки), длинные пути раньше коротких.
    /// </summary>
    public static string AppIdFromExe(string exe, IEnumerable<(string Guid, string Path)> folders)
    {
        foreach (var (guid, path) in folders)
        {
            var dir = path.TrimEnd('\\') + "\\";
            if (exe.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return guid + "\\" + exe[dir.Length..];
        }
        return exe;
    }

    /// <summary>Обратное к AppIdFromExe: путь к exe или null, если это AppUserModelID.</summary>
    public static string? ExeFromAppId(string appId, IEnumerable<(string Guid, string Path)> folders)
    {
        foreach (var (guid, path) in folders)
            if (appId.StartsWith(guid + "\\", StringComparison.OrdinalIgnoreCase))
                return Path.Combine(path, appId[(guid.Length + 1)..]);
        return appId.Length > 2 && appId[1] == ':' ? appId : null;
    }

    /// <summary>
    /// Иконки VOID для приложений из набора владельца (design/icons/apps/*.svg).
    /// Признаки: начало AppUserModelID, имя exe, имя кнопки на панели задач. Все остальные приложения
    /// (MySQL Workbench, Firefox, Edge, MSYS2, игры, системные) — родная иконка без изменений.
    /// </summary>
    public static readonly (string Icon, string[] AppIds, string[] Exes, string[] Names)[] VoidIcons =
    [
        ("acrobat", ["Acrobat"], ["Acrobat.exe", "AcroRd32.exe"], ["Adobe Acrobat"]),
        ("photoshop", ["Adobe.Photoshop"], ["Photoshop.exe"], ["Adobe Photoshop"]),
        ("claude", ["Claude_"], [], ["Claude"]),
        ("cursor", ["Anysphere.Cursor"], ["Cursor.exe"], ["Cursor"]),
        ("discord", ["com.squirrel.Discord"], ["Discord.exe"], ["Discord"]),
        ("git", [], ["git-bash.exe", "git-cmd.exe", "git-gui.exe"], ["Git Bash", "Git CMD", "Git GUI"]),
        ("chrome", ["Chrome"], ["chrome.exe"], ["Google Chrome"]),
        ("happ", [], ["Happ.exe"], ["Happ"]),
        ("sota", [@"{6D809377-6AF0-444B-8957-A3773F02200E}\SotaConnect\SotaVPN.exe"], ["SotaVPN.exe"], ["Sota Connect"]),
        // «Microsoft Office» — и Word, Excel, PowerPoint (решение владельца 2026-10-30).
        ("office", ["Microsoft.MicrosoftOfficeHub", "Microsoft.Office.WINWORD", "Microsoft.Office.EXCEL", "Microsoft.Office.POWERPNT"],
            ["WINWORD.EXE", "EXCEL.EXE", "POWERPNT.EXE"], ["Microsoft 365", "Microsoft Office", "Word", "Excel", "PowerPoint"]),
        ("onedrive", ["Microsoft.SkyDrive"], ["OneDrive.exe"], ["OneDrive"]),
        ("teams", ["MSTeams", "Microsoft.Teams", "com.squirrel.Teams"], ["ms-teams.exe", "Teams.exe"], ["Microsoft Teams"]),
        ("todo", ["Microsoft.Todos"], [], ["Microsoft To Do"]),
        ("vscode", ["Microsoft.VisualStudioCode"], ["Code.exe"], ["Visual Studio Code"]),
        ("onenote", ["Microsoft.Office.ONENOTE", "Microsoft.Office.OneNote"], ["ONENOTE.EXE"], ["OneNote"]),
        ("virtualbox", ["Oracle.VirtualBox"], ["VirtualBox.exe"], ["Oracle VirtualBox", "VirtualBox"]),
        ("outlook", ["Microsoft.Office.OUTLOOK", "Microsoft.OutlookForWindows"], ["OUTLOOK.EXE", "olk.exe"], ["Outlook"]),
        ("pomofocus", [], [], ["Pomofocus"]),
        ("radmin", [], ["RvRvpnGui.exe"], ["Radmin VPN"]),
        ("skype", ["Microsoft.SkypeApp", "com.squirrel.skype"], ["Skype.exe"], ["Skype"]),
        ("steam", [], ["steam.exe"], ["Steam"]),
        ("visual-studio", ["VisualStudio."], ["devenv.exe"], ["Visual Studio"]),
        ("winrar", [], ["WinRAR.exe"], ["WinRAR"]),
        ("yandex", ["Yandex"], [], ["Yandex", "Яндекс Браузер"]),
        ("zoom", ["Zoom"], ["Zoom.exe"], ["Zoom Workplace", "Zoom"]),
        ("yandex-music", ["ru.yandex.desktop.music"], ["Яндекс Музыка.exe"], ["Яндекс Музыка"]),
        // Дополнение владельца 2026-10-30 (VOID_3_Icons_Telegram_PowerShell_Explorer).
        ("telegram", ["Telegram."], ["Telegram.exe"], ["Telegram", "Telegram Desktop"]),
        // Терминал — в нём открывается PowerShell (решение владельца 2026-10-30).
        ("powershell", ["Microsoft.WindowsTerminal"], ["powershell.exe", "pwsh.exe", "WindowsTerminal.exe"],
            ["Windows PowerShell", "PowerShell", "Терминал", "Terminal", "Windows Terminal"]),
        ("explorer", ["Microsoft.Windows.Explorer"], ["explorer.exe"], ["Проводник", "File Explorer"]),
        // Дополнение владельца 2026-10-30, позже (VOID_Icons_Collection: PowerShell — новая, Obsidian, обновление).
        ("obsidian", ["md.obsidian"], ["Obsidian.exe"], ["Obsidian"]),
        // Знак приложения перекрашивается в лавандовый и отображается на круге VOID.
        ("chatgpt", ["OpenAI.Codex", "OpenAI.ChatGPT"], ["ChatGPT.exe"], ["ChatGPT"]),
    ];

    /// <summary>
    /// Окно Терминала — в группу закреплённой PowerShell: закреплённая PowerShell открывается в Терминале, иначе в доке
    /// два одинаковых круга — закреплённый без окон и запущенный Терминал (решение владельца 2026-10-30).
    /// </summary>
    public static bool TerminalOfPinnedShell(string? pinnedExe, string? windowAppId) =>
        windowAppId != null && windowAppId.StartsWith("Microsoft.WindowsTerminal", StringComparison.OrdinalIgnoreCase)
        && Path.GetFileName(pinnedExe) is { } f
        && (f.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) || f.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Иконка VOID для приложения: сначала конфиг (любая часть идентификатора → имя иконки), потом таблица VoidIcons.
    /// Яндекс Браузер — по AppID «Yandex…» или exe в папке YandexBrowser (у Яндекс Музыки свой AppID).
    /// null — родная иконка приложения.
    /// </summary>
    public static string? IconFor(string? appId, string? exe, string? name, IReadOnlyDictionary<string, string> configIcons)
    {
        foreach (var (match, icon) in configIcons)
            if ((appId?.Contains(match, StringComparison.OrdinalIgnoreCase) ?? false) || (exe?.Contains(match, StringComparison.OrdinalIgnoreCase) ?? false))
                return icon;
        // Сначала точное имя на панели (Pomofocus — веб-приложение Chrome), потом признаки программы.
        if (name != null)
            foreach (var (icon, _, _, names) in VoidIcons)
                if (names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) return icon;
        // Веб-приложения браузеров («Chrome._crx_…», «Yandex._crx_…») — не сам браузер.
        bool webApp = appId != null && appId.Contains("._crx_", StringComparison.OrdinalIgnoreCase);
        var file = exe != null ? Path.GetFileName(exe) : null;
        foreach (var (icon, ids, exes, _) in VoidIcons)
        {
            if (appId != null && !webApp && ids.Any(p => appId.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return icon;
            if (webApp) continue;
            if (file != null && exes.Any(e => string.Equals(e, file, StringComparison.OrdinalIgnoreCase))) return icon;
            if (appId != null && exes.Any(e => appId.EndsWith("\\" + e, StringComparison.OrdinalIgnoreCase))) return icon;
        }
        if (!webApp && exe != null && exe.Contains(@"\YandexBrowser\", StringComparison.OrdinalIgnoreCase)) return "yandex";
        return null;
    }
}

/// <summary>Имя кнопки панели задач в UIA: «Приложение Telegram Desktop —1 запущенное окно закреплено».</summary>
public static class TaskbarNames
{
    public static (string Name, bool Pinned) Parse(string uiaName)
    {
        var s = uiaName.Trim();
        bool pinned = s.EndsWith("закреплено", StringComparison.OrdinalIgnoreCase) || s.EndsWith("pinned", StringComparison.OrdinalIgnoreCase);
        foreach (var prefix in new[] { "Приложение ", "App " })
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { s = s[prefix.Length..]; break; }
        // «—1 запущенное окно», «— запущенных окон: 2»; перед тире — неразрывный пробел (U+00A0).
        int dash = s.IndexOf('—');
        if (dash > 0) s = s[..dash].Trim();
        foreach (var tail in new[] { " закреплено", " pinned" })
            if (s.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) s = s[..^tail.Length];
        return (s.Trim(), pinned);
    }
}
