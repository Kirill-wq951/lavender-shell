using Lavender;

namespace Lavender.Tests;

/// <summary>Док и островок не сворачиваются (найдено в фазе 8: свёрнутые извне не возвращались).</summary>
public class NoMinimizeTests
{
    const int WM_SIZE = 0x0005, WM_SYSCOMMAND = 0x0112, WM_MOVE = 0x0003;

    [Fact]
    public void CommandMinimizeIsEaten()
    {
        Assert.Equal(NoMinimize.Action.Eat, NoMinimize.For(WM_SYSCOMMAND, 0xF020));
        // Младшие 4 бита wParam система использует сама — их надо отбрасывать
        Assert.Equal(NoMinimize.Action.Eat, NoMinimize.For(WM_SYSCOMMAND, 0xF022));
    }

    [Fact]
    public void MinimizedFromOutsideIsRestored() =>
        Assert.Equal(NoMinimize.Action.Restore, NoMinimize.For(WM_SIZE, 1));

    [Theory]
    [InlineData(WM_SYSCOMMAND, 0xF030)]   // развернуть
    [InlineData(WM_SYSCOMMAND, 0xF060)]   // закрыть — обрабатывает ядро (выход с возвратом панели)
    [InlineData(WM_SIZE, 0)]              // обычный размер
    [InlineData(WM_SIZE, 2)]              // развёрнуто
    [InlineData(WM_MOVE, 1)]
    public void OtherMessagesPass(int msg, int wParam) =>
        Assert.Equal(NoMinimize.Action.None, NoMinimize.For(msg, wParam));
}
