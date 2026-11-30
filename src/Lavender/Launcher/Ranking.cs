namespace Lavender;

/// <summary>
/// Насколько имя подходит под запрос — чистая логика (тесты). 0 — не подходит.
/// Точное совпадение > начало имени > начала слов (каждое слово запроса — начало слова имени, по порядку) >
/// аббревиатура («mw» → MySQL Workbench) > подстрока. Среди равных — короче имя.
/// Запрос, набранный не в той раскладке («цщкв»), ищется и как «word» — чуть ниже, чем в своей.
/// </summary>
public static class Ranking
{
    public static int Score(string query, string name)
    {
        query = query.Trim();
        if (query.Length == 0 || string.IsNullOrEmpty(name)) return 0;
        int direct = Direct(query, name);
        var swapped = SwapLayout(query);
        int other = swapped == query ? 0 : Direct(swapped, name);
        return Math.Max(direct, other > 0 ? other - 5 : 0);
    }

    static int Direct(string query, string name)
    {
        var q = query.ToLowerInvariant();
        var n = name.ToLowerInvariant();
        // Длина имени — поправка внутри уровня: «Word» выше «WordPad» при запросе «wo».
        int tie = Math.Max(0, 40 - n.Length / 2);
        if (n == q) return 1000;
        if (n.StartsWith(q, StringComparison.Ordinal)) return 800 + tie;
        var words = Words(n);
        var qWords = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (WordStarts(qWords, words)) return 600 + tie;
        if (q.Length >= 2 && !q.Contains(' ') && Acronym(q, words)) return 500 + tie;
        if (n.Contains(q, StringComparison.Ordinal)) return 300 + tie;
        return 0;
    }

    /// <summary>Слова имени: разделители — пробел, дефис, подчёркивание, точка, скобки.</summary>
    static List<string> Words(string n) =>
        n.Split([' ', '-', '_', '.', '(', ')', '[', ']', '·', '—'], StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>Каждое слово запроса — начало какого-то слова имени, слова имени идут по порядку.</summary>
    static bool WordStarts(string[] qWords, List<string> words)
    {
        int from = 0;
        foreach (var qw in qWords)
        {
            int k = words.FindIndex(from, w => w.StartsWith(qw, StringComparison.Ordinal));
            if (k < 0) return false;
            from = k + 1;
        }
        return qWords.Length > 0;
    }

    /// <summary>Буквы запроса — первые буквы слов имени по порядку (можно пропускать слова).</summary>
    static bool Acronym(string q, List<string> words)
    {
        int i = 0;
        foreach (var w in words)
        {
            if (i < q.Length && w.Length > 0 && w[0] == q[i]) i++;
        }
        return i == q.Length;
    }

    const string En = "`qwertyuiop[]asdfghjkl;'zxcvbnm,.";
    const string Ru = "ёйцукенгшщзхъфывапролджэячсмитьбю";

    /// <summary>Та же строка в другой раскладке (ЙЦУКЕН ↔ QWERTY), по клавишам. Символы вне таблицы — как есть.</summary>
    public static string SwapLayout(string s)
    {
        var chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i], lower = char.ToLowerInvariant(c);
            int k = Ru.IndexOf(lower);
            char mapped = k >= 0 ? En[k] : (k = En.IndexOf(lower)) >= 0 ? Ru[k] : c;
            chars[i] = char.IsUpper(c) ? char.ToUpperInvariant(mapped) : mapped;
        }
        return new string(chars);
    }
}
