namespace Lavender;

/// <summary>
/// Режим Full / Eco. Базовое правило: --mode (на весь запуск) или mode из конфига (full / eco — закреплён при любом питании),
/// иначе (auto) — по источнику питания: сеть → Full, батарея → Eco.
/// Ручной выбор кнопкой дока — поверх базового правила до следующей смены источника питания, потом снова правило.
/// Смена источника — только значение, отличное от последнего известного: уведомление, которое Windows шлёт сразу
/// при регистрации, и повторы того же значения ручной выбор не сбрасывают. Чистая логика, без системных вызовов.
/// </summary>
public sealed class Modes(string configMode, string? argMode, bool ac)
{
    string _rule = configMode;
    string? _manual;
    bool _ac = ac;

    /// <summary>Режим по базовому правилу, без ручного выбора.</summary>
    public string Base => argMode ?? (_rule is "full" or "eco" ? _rule : _ac ? "full" : "eco");
    public string Current => _manual ?? Base;
    public bool OnAc => _ac;
    /// <summary>Выбран кнопкой дока; сбросится при смене источника питания.</summary>
    public bool Manual => _manual != null;
    /// <summary>Закреплён аргументом запуска или конфигом — от питания не зависит.</summary>
    public bool Pinned => argMode != null || _rule is "full" or "eco";

    /// <summary>Кнопка дока. Возврат к режиму по правилу снимает пометку «вручную».</summary>
    public void Toggle()
    {
        var next = Current == "eco" ? "full" : "eco";
        _manual = next == Base ? null : next;
    }

    /// <summary>Уведомление об источнике питания. true — источник сменился (ручной выбор сброшен).</summary>
    public bool OnPowerSource(bool ac)
    {
        if (ac == _ac) return false;
        _ac = ac;
        _manual = null;
        return true;
    }

    /// <summary>Конфиг перечитан: новое базовое правило; ручной выбор остаётся, если он ещё отличается от правила.</summary>
    public void SetRule(string configMode)
    {
        _rule = configMode;
        if (_manual == Base) _manual = null;
    }

    /// <summary>Хвост подписи режима: « · вручную», « · закреплено» или пусто.</summary>
    public string Note => Manual ? " · вручную" : Pinned ? " · закреплено" : "";
}
