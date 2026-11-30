using Lavender;

namespace Lavender.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("Alt+Space", Hotkey.MOD_ALT, 0x20u, "Alt+Space")]
    [InlineData(" alt + space ", Hotkey.MOD_ALT, 0x20u, "Alt+Space")]
    [InlineData("Shift+Alt+Space", Hotkey.MOD_ALT | Hotkey.MOD_SHIFT, 0x20u, "Alt+Shift+Space")]
    [InlineData("Win+Alt+Space", Hotkey.MOD_ALT | Hotkey.MOD_WIN, 0x20u, "Win+Alt+Space")]
    [InlineData("Ctrl+Alt+k", Hotkey.MOD_ALT | Hotkey.MOD_CONTROL, (uint)'K', "Ctrl+Alt+K")]
    [InlineData("Control+F12", Hotkey.MOD_CONTROL, 0x7Bu, "Ctrl+F12")]
    [InlineData("Alt+1", Hotkey.MOD_ALT, (uint)'1', "Alt+1")]
    public void Parses(string text, uint mods, uint vk, string normalized)
    {
        var h = Hotkey.Parse(text);
        Assert.NotNull(h);
        Assert.Equal((mods, vk, normalized), (h.Value.Mods, h.Value.Vk, h.Value.Text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Space")]          // без модификатора — обычный ввод
    [InlineData("Win+Space")]      // только Win — системные сочетания
    [InlineData("Shift+Space")]
    [InlineData("Alt+Alt+Space")]
    [InlineData("Alt+Space+K")]    // две основные клавиши
    [InlineData("Alt+Enter")]      // не поддерживается
    [InlineData("Alt")]
    [InlineData("Alt+F25")]
    public void Rejects(string? text) => Assert.Null(Hotkey.Parse(text));

    [Fact]
    public void Hint() => Assert.Equal("ALT SPACE", Hotkey.Parse("alt+space")!.Value.Hint);
}

public class CalcTests
{
    [Theory]
    [InlineData("2+2", 4)]
    [InlineData("2 + 2 * 3", 8)]
    [InlineData("(2+2)*3", 12)]
    [InlineData("1,5+2", 3.5)]
    [InlineData("1.5*2", 3)]
    [InlineData("2^10", 1024)]
    [InlineData("2^3^2", 512)]
    [InlineData("-3+5", 2)]
    [InlineData("10 − 4", 6)]
    [InlineData("6×7", 42)]
    [InlineData("9÷3", 3)]
    [InlineData("200*15%", 30)]
    [InlineData("= 7/2", 3.5)]
    [InlineData("sqrt(16)+1", 5)]
    [InlineData("√9", 3)]
    [InlineData("abs(-4)", 4)]
    [InlineData("log(1000)", 3)]
    [InlineData("-(2+3)", -5)]
    public void Evaluates(string expr, double expected) => Assert.Equal(expected, Calc.Evaluate(expr)!.Value, 9);

    [Theory]
    [InlineData("")]
    [InlineData("word")]
    [InlineData("2026")]          // одно число — не выражение
    [InlineData("-5")]            // тоже
    [InlineData("12:30")]         // время, не деление
    [InlineData("1/0")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("sqrt(-1)")]
    [InlineData("foo(2)")]
    [InlineData("курсовая 2")]
    [InlineData("2+2 word")]
    public void NotAnExpression(string text) => Assert.Null(Calc.Evaluate(text));

    [Theory]
    [InlineData(3.5, "3,5")]
    [InlineData(-2, "−2")]
    [InlineData(1.0 / 3, "0,3333333333")]
    [InlineData(1024, "1024")]
    [InlineData(0.1 + 0.2, "0,3")]
    public void Formats(double v, string text) => Assert.Equal(text, Calc.Format(v));
}

public class RankingTests
{
    [Fact]
    public void ExactBeatsPrefixBeatsWordBeatsAcronymBeatsSubstring()
    {
        int exact = Ranking.Score("word", "Word");
        int prefix = Ranking.Score("wor", "Word");
        int word = Ranking.Score("work", "MySQL Workbench");
        int acronym = Ranking.Score("mw", "MySQL Workbench");
        int substring = Ranking.Score("bench", "MySQL Workbench");
        Assert.True(exact > prefix && prefix > word && word > acronym && acronym > substring && substring > 0,
            $"{exact} {prefix} {word} {acronym} {substring}");
    }

    [Fact]
    public void ShorterNameWinsWithinLevel() => Assert.True(Ranking.Score("wo", "Word") > Ranking.Score("wo", "WordPad Classic Edition"));

    [Theory]
    [InlineData("цщкв", "Word")]          // набрано в русской раскладке
    [InlineData("еудуп", "Telegram")]
    [InlineData("gfhfv", "Параметры")]    // набрано в английской
    [InlineData("пар", "Параметры")]
    [InlineData("my work", "MySQL Workbench")]
    [InlineData("яндекс", "Яндекс Браузер")]
    [InlineData("брау", "Яндекс Браузер")]
    public void Finds(string q, string name) => Assert.True(Ranking.Score(q, name) > 0);

    [Theory]
    [InlineData("xyz", "Word")]
    [InlineData("work my", "MySQL Workbench")] // слова не по порядку
    [InlineData("", "Word")]
    public void Misses(string q, string name) => Assert.Equal(0, Ranking.Score(q, name));

    [Fact]
    public void OwnLayoutBeatsSwapped() => Assert.True(Ranking.Score("word", "Word") > Ranking.Score("цщкв", "Word"));

    [Theory]
    [InlineData("цщкв", "word")]
    [InlineData("Ghbdtn", "Привет")]
    [InlineData("1+2", "1+2")]
    public void SwapsLayout(string a, string b) => Assert.Equal(b, Ranking.SwapLayout(a));
}

public class CommandTests
{
    [Theory]
    [InlineData("сон", "sleep")]
    [InlineData("блок", "lock")]
    [InlineData("перез", "restart")]
    [InlineData("выкл", "shutdown")]
    [InlineData("shutdown", "shutdown")]
    [InlineData("reboot", "restart")]
    [InlineData("cjy", "sleep")] // «сон» в английской раскладке
    public void Matches(string q, string id) => Assert.Equal(id, Commands.Match(q).First().Cmd.Id);

    [Fact]
    public void RestartAndShutdownNeedConfirmation()
    {
        Assert.True(Commands.All.Single(c => c.Id == "restart").Confirm);
        Assert.True(Commands.All.Single(c => c.Id == "shutdown").Confirm);
        Assert.False(Commands.All.Single(c => c.Id == "sleep").Confirm);
        Assert.False(Commands.All.Single(c => c.Id == "lock").Confirm);
    }

    [Fact]
    public void NoMatch() => Assert.Empty(Commands.Match("telegram"));
}

public class WebSearchTests
{
    [Fact]
    public void EscapesQuery() =>
        Assert.Equal("https://www.google.com/search?q=%D0%BA%D0%BE%D1%82%20%26%20%D0%BF%D1%91%D1%81", WebSearch.Url(null, " кот & пёс "));

    [Theory]
    [InlineData("https://www.google.com/search?q={q}", true)]
    [InlineData("http://example.org/?q={q}", true)]
    [InlineData("https://www.google.com/", false)]         // нет {q}
    [InlineData("calc.exe {q}", false)]                     // не адрес
    [InlineData("file:///C:/Windows/System32/cmd.exe?{q}", false)]
    [InlineData("ms-settings:{q}", false)]
    public void ValidatesTemplate(string template, bool ok) => Assert.Equal(ok, WebSearch.Valid(template));

    [Fact]
    public void BadTemplateFallsBackToDefault() => Assert.StartsWith("https://www.google.com/search?q=", WebSearch.Url("cmd.exe /c {q}", "x"));

    [Fact]
    public void ConfigDefaults()
    {
        var c = ShellConfig.Parse("{}");
        Assert.Equal("Alt+Space", c.Launcher.Hotkey);
        Assert.Equal(WebSearch.Default, c.Launcher.WebSearch);
        var bad = ShellConfig.Parse("""{ "launcher": { "hotkey": "", "webSearch": "cmd.exe {q}" } }""");
        Assert.Equal("Alt+Space", bad.Launcher.Hotkey);
        Assert.Equal(WebSearch.Default, bad.Launcher.WebSearch);
    }
}
