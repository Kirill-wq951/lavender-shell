using Windows.ApplicationModel.DataTransfer;

namespace Lavender;

/// <summary>Элемент истории буфера: текст (или null у изображения и прочего) и сам элемент системы — для вставки.</summary>
public sealed record ClipEntry(string? Text, ClipboardHistoryItem Item);

/// <summary>
/// История буфера обмена — только системная (Win+V), через WinRT Clipboard; своего хранилища и перехвата буфера нет.
/// Читается, только когда открыт раздел «Буфер обмена» в лаунчере (окно на переднем плане — иначе система отказывает).
/// Содержимое живёт в памяти окна до его закрытия; в лог — только число элементов и статус, никогда текст.
/// Элементы, которые менеджеры паролей помечают «не в историю» (CanIncludeInClipboardHistory = 0), система в историю
/// не кладёт — лаунчер их не видит.
/// </summary>
public static class ClipHistory
{
    public static bool Enabled => Clipboard.IsHistoryEnabled();

    /// <summary>null — история выключена или недоступна (статус — в лог).</summary>
    public static async Task<List<ClipEntry>?> Read()
    {
        if (!Clipboard.IsHistoryEnabled()) return null;
        var result = await Clipboard.GetHistoryItemsAsync();
        if (result.Status != ClipboardHistoryItemsResultStatus.Success)
        {
            Log.Warn("лаунчер", "история буфера: " + result.Status);
            return null;
        }
        var list = new List<ClipEntry>(result.Items.Count);
        foreach (var item in result.Items)
        {
            string? text = null;
            if (item.Content.Contains(StandardDataFormats.Text)) text = await item.Content.GetTextAsync();
            list.Add(new ClipEntry(text, item));
        }
        Log.Info("лаунчер", $"история буфера: {list.Count} элементов");
        return list;
    }

    /// <summary>Сделать элемент текущим содержимым буфера (вставка — Ctrl+V в прежнее окно).</summary>
    public static bool Use(ClipEntry e) => Clipboard.SetHistoryItemAsContent(e.Item) == SetHistoryItemAsContentStatus.Success;
}
