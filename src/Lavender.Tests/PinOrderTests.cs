using Lavender;

namespace Lavender.Tests;

public class PinOrderTests
{
    static List<string> Apply(string[] panel, string[] order) => PinOrder.Apply(panel, s => s, order);

    [Fact]
    public void NoSavedOrderKeepsPanelOrder() =>
        Assert.Equal(["a", "b", "c"], Apply(["a", "b", "c"], []));

    [Fact]
    public void SavedOrderWins() =>
        Assert.Equal(["c", "a", "b"], Apply(["a", "b", "c"], ["c", "a", "b"]));

    [Fact]
    public void NewPinsGoToTheEndInPanelOrder() =>
        Assert.Equal(["b", "a", "x", "y"], Apply(["x", "a", "y", "b"], ["b", "a"]));

    [Fact]
    public void UnpinnedAreDropped() =>
        Assert.Equal(["c", "a"], Apply(["a", "c"], ["c", "b", "a"]));

    [Fact]
    public void MatchesAppIdsLikeThePanel() =>
        Assert.Equal(["Claude_pzs8sxrjxfjjc!Claude", "md.obsidian"],
            Apply(["md.obsidian", "Claude_pzs8sxrjxfjjc!Claude"], ["claude_pzs8sxrjxfjjc!claude", "md.obsidian"]));
}
