using System.Globalization;
using System.Text.Json;

namespace Lavender;

/// <summary>
/// Набор токенов full или eco из tokens.json (копия design/tokens.json рядом с exe).
/// Значения по пути вида "color.surface". Все визуальные значения оболочки — только отсюда.
/// </summary>
public sealed class Tokens
{
    readonly JsonElement _set;
    public string Mode { get; }

    Tokens(JsonElement set, string mode) { _set = set; Mode = mode; }

    public static Tokens Load(string mode)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(FindFile()));
        // Clone — документ освобождается, набор живёт отдельно.
        return new Tokens(doc.RootElement.GetProperty(mode).Clone(), mode);
    }

    /// <summary>Рядом с exe; при запуске из папки сборки в репозитории — design/tokens.json выше по дереву.</summary>
    static string FindFile()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "tokens.json");
        if (File.Exists(local)) return local;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "design", "tokens.json");
            if (File.Exists(p)) return p;
        }
        throw new FileNotFoundException("tokens.json не найден рядом с " + AppContext.BaseDirectory);
    }

    public bool IsEco => Mode == "eco";

    JsonElement Get(string path)
    {
        var e = _set;
        foreach (var part in path.Split('.')) e = e.GetProperty(part);
        return e;
    }

    public double Num(string path) => Get(path).GetDouble();
    public string Str(string path) => Get(path).GetString()!;
    /// <summary>Массив чисел — например, motion.easing (cubic-bezier x1, y1, x2, y2).</summary>
    public double[] Nums(string path) => Get(path).EnumerateArray().Select(e => e.GetDouble()).ToArray();

    /// <summary>Цвет #RRGGBB или #RRGGBBAA (порядок CSS) → (A, R, G, B).</summary>
    public (byte A, byte R, byte G, byte B) Color(string path)
    {
        var s = Str(path).TrimStart('#');
        byte P(int i) => byte.Parse(s.AsSpan(i, 2), NumberStyles.HexNumber);
        return (s.Length == 8 ? P(6) : (byte)255, P(0), P(2), P(4));
    }
}
