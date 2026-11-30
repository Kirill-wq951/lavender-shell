using Windows.Storage;
using Windows.Storage.Search;

namespace Lavender;

/// <summary>Файл или папка в результатах лаунчера. Time — только у недавних (время открытия).</summary>
public sealed record FileEntry(string Name, string Path, bool Folder, DateTime? Time = null);

/// <summary>
/// Файлы — только из индекса Windows Search (IndexerOption.OnlyUseIndexer): своего индексатора и обхода диска нет.
/// Область — профиль пользователя (Windows Search индексирует пользовательские папки). Совпадения по имени — выше
/// совпадений по содержимому (индекс ищет и в тексте документов).
/// Недавние — системная папка «Недавние» (shell:Recent, ярлыки, которые ведёт Windows); своего списка нет.
/// </summary>
public static class FileSearch
{
    static StorageFolder? _root;

    public static async Task<List<FileEntry>> Find(string query, int count)
    {
        _root ??= await StorageFolder.GetFolderFromPathAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var options = new QueryOptions
        {
            FolderDepth = FolderDepth.Deep,
            IndexerOption = IndexerOption.OnlyUseIndexer,
            UserSearchFilter = query,
        };
        var items = await _root.CreateItemQueryWithOptions(options).GetItemsAsync(0, (uint)(count * 3));
        return items
            .Select(i => new FileEntry(i.Name, i.Path, i.IsOfType(StorageItemTypes.Folder)))
            .OrderByDescending(f => Ranking.Score(query, System.IO.Path.GetFileNameWithoutExtension(f.Name)) > 0)
            .Take(count)
            .ToList();
    }

    /// <summary>Последние открытые файлы и папки: ярлыки shell:Recent по времени, новые сверху.</summary>
    public static List<FileEntry> Recent(int count)
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (!Directory.Exists(dir)) return [];
        return new DirectoryInfo(dir).EnumerateFiles("*.lnk")
            .OrderByDescending(f => f.LastWriteTime)
            .Take(count)
            .Select(f => new FileEntry(System.IO.Path.GetFileNameWithoutExtension(f.Name), f.FullName, !System.IO.Path.HasExtension(System.IO.Path.GetFileNameWithoutExtension(f.Name)), f.LastWriteTime))
            .ToList();
    }
}
