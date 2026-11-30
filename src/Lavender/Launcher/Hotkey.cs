namespace Lavender;

/// <summary>
/// Горячая клавиша лаунчера из конфига: «Alt+Space», «Ctrl+Alt+K», «Win+Alt+Space». Чистая логика (тесты).
/// Обязателен Alt или Ctrl: одиночные клавиши и Win+клавиша — системные сочетания или обычный ввод, их не забираем.
/// </summary>
public readonly record struct Hotkey(uint Mods, uint Vk, string Text)
{
    public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
    public const string Default = "Alt+Space";

    /// <summary>null — строка не разобрана или сочетание не допускается.</summary>
    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        uint mods = 0, vk = 0;
        var names = new List<string>();
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.ToLowerInvariant();
            uint mod = part switch
            {
                "alt" => MOD_ALT,
                "ctrl" or "control" => MOD_CONTROL,
                "shift" => MOD_SHIFT,
                "win" or "windows" => MOD_WIN,
                _ => 0,
            };
            if (mod != 0)
            {
                if ((mods & mod) != 0) return null;
                mods |= mod;
                continue;
            }
            if (vk != 0) return null; // две основные клавиши
            vk = Key(part);
            if (vk == 0) return null;
            names.Add(part.Length == 1 ? part.ToUpperInvariant() : char.ToUpperInvariant(part[0]) + part[1..]);
        }
        if (vk == 0 || (mods & (MOD_ALT | MOD_CONTROL)) == 0) return null;
        var order = new List<string>();
        if ((mods & MOD_WIN) != 0) order.Add("Win");
        if ((mods & MOD_CONTROL) != 0) order.Add("Ctrl");
        if ((mods & MOD_ALT) != 0) order.Add("Alt");
        if ((mods & MOD_SHIFT) != 0) order.Add("Shift");
        order.AddRange(names);
        return new Hotkey(mods, vk, string.Join("+", order));
    }

    /// <summary>Код виртуальной клавиши: буква, цифра, F1–F24, Space; 0 — не поддерживается.</summary>
    static uint Key(string k)
    {
        if (k.Length == 1 && k[0] is >= 'a' and <= 'z') return (uint)char.ToUpperInvariant(k[0]);
        if (k.Length == 1 && k[0] is >= '0' and <= '9') return k[0];
        if (k is "space" or "пробел") return 0x20;
        if (k.Length >= 2 && k[0] == 'f' && int.TryParse(k[1..], out int n) && n is >= 1 and <= 24) return (uint)(0x70 + n - 1);
        return 0;
    }

    /// <summary>Подсказка в поле поиска: «ALT SPACE».</summary>
    public string Hint => Text.Replace("+", " ").ToUpperInvariant();
}
