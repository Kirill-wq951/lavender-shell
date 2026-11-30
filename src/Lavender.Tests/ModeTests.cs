using Lavender;

namespace Lavender.Tests;

public class ModeTests
{
    [Theory]
    [InlineData(true, "full")]
    [InlineData(false, "eco")]
    public void AutoFollowsPowerSourceAtStart(bool ac, string mode) => Assert.Equal(mode, new Modes("auto", null, ac).Current);

    [Fact]
    public void UnplugAndPlugSwitchWithoutManual()
    {
        var m = new Modes("auto", null, ac: true);
        Assert.True(m.OnPowerSource(false));
        Assert.Equal("eco", m.Current);
        Assert.True(m.OnPowerSource(true));
        Assert.Equal("full", m.Current);
        Assert.False(m.Manual);
    }

    [Fact]
    public void RegistrationNotificationWithSameSourceKeepsManual()
    {
        var m = new Modes("auto", null, ac: true);
        m.Toggle();
        Assert.False(m.OnPowerSource(true)); // Windows шлёт текущее значение сразу при регистрации
        Assert.False(m.OnPowerSource(true)); // и повторы
        Assert.Equal("eco", m.Current);
        Assert.True(m.Manual);
    }

    [Fact]
    public void ManualResetsOnPowerSourceChange()
    {
        var m = new Modes("auto", null, ac: false);
        m.Toggle();
        Assert.Equal("full", m.Current);
        Assert.True(m.Manual);
        m.OnPowerSource(true);
        Assert.Equal("full", m.Current);
        Assert.False(m.Manual); // тот же режим, но уже по правилу
        m.OnPowerSource(false);
        Assert.Equal("eco", m.Current);
    }

    [Fact]
    public void ManualEcoOnAcResetsToEcoOnUnplugAndClearsMark()
    {
        var m = new Modes("auto", null, ac: true);
        m.Toggle();
        m.OnPowerSource(false);
        Assert.Equal("eco", m.Current);
        Assert.False(m.Manual);
    }

    [Fact]
    public void ToggleBackToBaseClearsManual()
    {
        var m = new Modes("auto", null, ac: true);
        m.Toggle();
        m.Toggle();
        Assert.Equal("full", m.Current);
        Assert.False(m.Manual);
        Assert.Equal("", m.Note);
    }

    [Theory]
    [InlineData("eco", null)]
    [InlineData("auto", "eco")]
    public void PinnedIgnoresPowerSource(string config, string? arg)
    {
        var m = new Modes(config, arg, ac: true);
        Assert.Equal("eco", m.Current);
        m.OnPowerSource(false);
        m.OnPowerSource(true);
        Assert.Equal("eco", m.Current);
        Assert.True(m.Pinned);
        Assert.Equal(" · закреплено", m.Note);
    }

    [Fact]
    public void ManualOverPinnedResetsToPinnedOnPowerChange()
    {
        var m = new Modes("eco", null, ac: false);
        m.Toggle();
        Assert.Equal("full", m.Current);
        Assert.Equal(" · вручную", m.Note);
        m.OnPowerSource(true);
        Assert.Equal("eco", m.Current);
    }

    [Fact]
    public void ArgumentWinsOverConfig() => Assert.Equal("full", new Modes("eco", "full", ac: false).Current);

    [Fact]
    public void ConfigReloadChangesRuleAndKeepsDifferentManual()
    {
        var m = new Modes("auto", null, ac: true);
        m.Toggle(); // eco вручную
        m.SetRule("full");
        Assert.Equal("eco", m.Current);
        Assert.True(m.Manual);
        m.SetRule("eco"); // правило совпало с ручным выбором — пометка снята
        Assert.Equal("eco", m.Current);
        Assert.False(m.Manual);
    }
}
