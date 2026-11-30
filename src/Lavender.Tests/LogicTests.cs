using System.Text.RegularExpressions;
using Lavender;

namespace Lavender.Tests;

public class ConfigTests
{
    [Fact]
    public void ParsesCommentsTrailingCommasAndIgnoresOldPins()
    {
        var c = ShellConfig.Parse("""
            {
              // режим при старте
              "mode": "eco",
              "icons": { "Cursor": "terminal-2", },
              "pins": [ { "name": "Word", "launch": "x" } ],
            }
            """);
        Assert.Equal("eco", c.Mode);
        Assert.Equal("terminal-2", c.Icons["Cursor"]);
    }

    [Fact]
    public void UnknownModeBecomesAuto() => Assert.Equal("auto", ShellConfig.Parse("""{ "mode": "turbo" }""").Mode);

    [Fact]
    public void BrokenJsonThrows() => Assert.ThrowsAny<Exception>(() => ShellConfig.Parse("{ \"icons\": { "));

    [Fact]
    public void RoundTripKeepsCyrillic()
    {
        var c = new ShellConfig { Mode = "full", Icons = new() { ["Проводник"] = "folder" } };
        var back = ShellConfig.Parse(c.Serialize());
        Assert.Equal("folder", back.Icons["Проводник"]);
        Assert.Contains("Проводник", c.Serialize()); // кириллица без \u-экранирования
    }
}

public class RotatingLogTests
{
    [Fact]
    public void KeepsAtMostKeepPlusOneFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lavender-log-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var log = new RotatingLog(dir, "t", maxBytes: 100, keep: 3);
            for (int i = 0; i < 50; i++) log.Append($"строка {i:00} ........\r\n");
            var files = Directory.GetFiles(dir).Select(f => Path.GetFileName(f)!).Order().ToArray();
            Assert.Equal(["t.1.log", "t.2.log", "t.3.log", "t.log"], files);
            Assert.All(Directory.GetFiles(dir), f => Assert.True(new FileInfo(f).Length <= 100));
            Assert.Contains("строка 49", File.ReadAllText(Path.Combine(dir, "t.log")));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class WindowRulesTests
{
    static WindowFacts F(bool visible = true, bool cloaked = false, bool owner = false, long ex = 0, string cls = "Chrome_WidgetWin_1", bool own = false) =>
        new(visible, cloaked, owner, ex, cls, own);

    [Fact] public void NormalWindowIsShown() => Assert.True(WindowRules.IsTaskbarWindow(F()));
    [Fact] public void HiddenCloakedOwnAreNot()
    {
        Assert.False(WindowRules.IsTaskbarWindow(F(visible: false)));
        Assert.False(WindowRules.IsTaskbarWindow(F(cloaked: true)));
        Assert.False(WindowRules.IsTaskbarWindow(F(own: true)));
    }
    [Fact] public void ToolOwnedNoActivateAreNot()
    {
        Assert.False(WindowRules.IsTaskbarWindow(F(ex: WindowRules.WS_EX_TOOLWINDOW)));
        Assert.False(WindowRules.IsTaskbarWindow(F(owner: true)));
        Assert.False(WindowRules.IsTaskbarWindow(F(ex: WindowRules.WS_EX_NOACTIVATE)));
    }
    [Fact] public void AppWindowWinsOverOwner() => Assert.True(WindowRules.IsTaskbarWindow(F(owner: true, ex: WindowRules.WS_EX_APPWINDOW)));
    [Fact] public void ShellWindowsAreNot()
    {
        foreach (var cls in new[] { "Progman", "WorkerW", "Shell_TrayWnd", "Windows.UI.Core.CoreWindow" })
            Assert.False(WindowRules.IsTaskbarWindow(F(cls: cls)));
    }

    [Theory]
    [InlineData("Chrome", "Chrome.UserData.Profile1", true)]
    [InlineData("Yandex.NTJWRRUFCYQ7ZMTUFH62Q4KTBU", "Yandex", true)]
    [InlineData("Claude_pzs8sxrjxfjjc!Claude", "claude_pzs8sxrjxfjjc!claude", true)]
    [InlineData("Chrome", "ChromeBeta", false)]
    [InlineData("Chrome", null, false)]
    public void AumidMatching(string a, string? b, bool same) => Assert.Equal(same, WindowRules.SameAumid(a, b));

    static readonly (string, string)[] Folders =
    [
        ("{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", @"C:\Windows\System32"),
        ("{6D809377-6AF0-444B-8957-A3773F02200E}", @"C:\Program Files"),
        ("{F38BF404-1D43-42F2-9305-67DE0B28FC23}", @"C:\Windows"),
    ];

    [Fact]
    public void AppIdFromExeUsesKnownFolderGuid()
    {
        Assert.Equal(@"{6D809377-6AF0-444B-8957-A3773F02200E}\FlyFrogLLC\Happ\Happ.exe",
            WindowRules.AppIdFromExe(@"C:\Program Files\FlyFrogLLC\Happ\Happ.exe", Folders));
        Assert.Equal(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe",
            WindowRules.AppIdFromExe(@"c:\windows\system32\WindowsPowerShell\v1.0\powershell.exe", Folders));
        Assert.Equal(@"C:\Users\TestUser\AppData\Local\Programs\cursor\Cursor.exe",
            WindowRules.AppIdFromExe(@"C:\Users\TestUser\AppData\Local\Programs\cursor\Cursor.exe", Folders));
    }

    [Fact]
    public void ExeFromAppIdIsInverse()
    {
        Assert.Equal(@"C:\Program Files\FlyFrogLLC\Happ\Happ.exe",
            WindowRules.ExeFromAppId(@"{6D809377-6AF0-444B-8957-A3773F02200E}\FlyFrogLLC\Happ\Happ.exe", Folders));
        Assert.Null(WindowRules.ExeFromAppId("Claude_pzs8sxrjxfjjc!Claude", Folders));
    }

    [Theory]
    [InlineData("Yandex", "Yandex.NTJWRRUFCYQ7ZMTUFH62Q4KTBU", true)]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\FlyFrogLLC\Happ\Happ.exe", @"{6d809377-6af0-444b-8957-a3773f02200e}\flyfrogllc\happ\happ.exe", true)]
    [InlineData("md.obsidian", "Anysphere.Cursor", false)]
    public void SameAppId(string a, string b, bool same) => Assert.Equal(same, WindowRules.SameAppId(a, b));

    static readonly Dictionary<string, string> NoConfig = [];

    [Theory]
    [InlineData("Claude_pzs8sxrjxfjjc!Claude", null, "Claude", "claude")]
    [InlineData("Chrome.UserData.Profile1", @"C:\Program Files\Google\Chrome\Application\chrome.exe", "Work Profile - Chrome", "chrome")]
    [InlineData("Yandex", @"C:\Program Files\Yandex\YandexBrowser\Application\browser.exe", "Yandex", "yandex")]
    [InlineData("ru.yandex.desktop.music", null, "Яндекс Музыка", "yandex-music")]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\FlyFrogLLC\Happ\Happ.exe", null, "Happ", "happ")]
    [InlineData("Anysphere.Cursor", null, "Cursor", "cursor")]
    [InlineData("Chrome._crx_abcdef", null, "Pomofocus", "pomofocus")]
    [InlineData("Yandex._crx_bcadig", null, "Яндекс Почта", null)]
    [InlineData("Microsoft.Office.WINWORD.EXE.15", null, "Word", "office")]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Microsoft Office\root\Office16\EXCEL.EXE", null, "Excel", "office")]
    [InlineData("Microsoft.Office.POWERPNT.EXE.15", null, "PowerPoint", "office")]
    [InlineData("md.obsidian", null, "Obsidian", "obsidian")]
    [InlineData(null, @"C:\Users\TestUser\AppData\Local\Programs\Obsidian\Obsidian.exe", null, "obsidian")]
    [InlineData("com.oracle.mysqlworkbench", null, "MySQL Workbench", null)]
    [InlineData("Telegram.TelegramDesktop.6ff88c07", null, "Telegram Desktop", "telegram")]
    [InlineData(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe", null, "Windows PowerShell", "powershell")]
    [InlineData(@"C:\Windows\explorer.exe", @"C:\Windows\explorer.exe", "explorer", "explorer")]
    [InlineData("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", null, "Терминал", "powershell")]
    [InlineData(null, @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.24.12741.0_x64__8wekyb3d8bbwe\WindowsTerminal.exe", null, "powershell")]
    [InlineData("OpenAI.Codex_2p2nqsd0c76g0!App", null, "ChatGPT", "chatgpt")]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\SotaConnect\SotaVPN.exe", null, null, "sota")]
    [InlineData(null, @"C:\Program Files\SotaConnect\SotaVPN.exe", null, "sota")]
    [InlineData(null, @"C:\Program Files\WindowsApps\OpenAI.Codex_26.1111.2228.0_x64__2p2nqsd0c76g0\app\ChatGPT.exe", null, "chatgpt")]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", null, "Блокнот", null)]
    public void VoidIconOnlyForListedApps(string? appId, string? exe, string? name, string? icon) =>
        Assert.Equal(icon, WindowRules.IconFor(appId, exe, name, NoConfig));

    [Theory]
    [InlineData(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", true)]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", true)]
    [InlineData(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", "md.obsidian", false)]
    [InlineData(@"C:\Windows\explorer.exe", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", false)]
    [InlineData(null, "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", false)]
    public void TerminalJoinsPinnedPowerShell(string? pinnedExe, string windowAppId, bool joins) =>
        Assert.Equal(joins, WindowRules.TerminalOfPinnedShell(pinnedExe, windowAppId));

    [Fact]
    public void ConfigOverridesTable() =>
        Assert.Equal("discord", WindowRules.IconFor("Telegram.TelegramDesktop.6ff88c07", null, "Telegram", new Dictionary<string, string> { ["Telegram"] = "discord" }));
}

public class TaskbarNamesTests
{
    [Theory]
    [InlineData("Приложение Telegram Desktop —1 запущенное окно закреплено", "Telegram Desktop", true)]
    [InlineData("Приложение Obsidian закреплено", "Obsidian", true)]
    [InlineData("Приложение Work Profile - Chrome закреплено", "Work Profile - Chrome", true)]
    [InlineData("Приложение Yandex — запущенных окон: 2 закреплено", "Yandex", true)]
    [InlineData("Приложение Happ —1 запущенное окно", "Happ", false)]
    public void Parse(string uia, string name, bool pinned) => Assert.Equal((name, pinned), TaskbarNames.Parse(uia));
}

public class BatteryIconTests
{
    [Theory]
    [InlineData(5, false, "battery")]
    [InlineData(30, false, "battery-1")]
    [InlineData(50, false, "battery-2")]
    [InlineData(80, false, "battery-3")]
    [InlineData(100, false, "battery-4")]
    [InlineData(40, true, "battery-charging")]
    [InlineData(255, false, "battery")]
    public void IconByLevel(int percent, bool ac, string icon) => Assert.Equal(icon, BatteryIcon.For(percent, ac));
}

/// <summary>
/// В WinUI 3 исключение в колбэке DispatcherQueue валит процесс мимо обработчиков (фаза 3).
/// Каждая подписка на событие в ядре должна вызывать Guard или быть помечена «// guard: причина».
/// </summary>
public class GuardCoverageTests
{
    static readonly Regex Subscription = new(@"\+=\s*(\([^()]*\)\s*=>|async\b|[A-Z]\w*\s*;)");

    [Fact]
    public void EverySubscriptionGoesThroughGuard()
    {
        var src = Path.Combine(FindSrc(), "Lavender");
        var bad = new List<string>();
        foreach (var file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!Subscription.IsMatch(lines[i])) continue;
                if (lines[i].Contains("Guard.") || lines[i].Contains("// guard:")) continue;
                bad.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.True(bad.Count == 0, "Подписки мимо Guard:\n" + string.Join("\n", bad));
    }

    static string FindSrc()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "Lavender", "Core"))) return d.FullName;
        throw new DirectoryNotFoundException("src/Lavender не найден");
    }
}
