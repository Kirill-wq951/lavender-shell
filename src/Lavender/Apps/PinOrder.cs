namespace Lavender;

/// <summary>
/// Свой порядок закреплённых в доке — перетаскиванием (просьба владельца 2026-11-15: как на системной панели).
/// Состав закреплённых по-прежнему берётся с системной панели задач; порядок — из списка AppUserModelID, который
/// док сохранил после последнего перетаскивания. Закреплённые, которых в списке нет (новые), — в конец в порядке панели,
/// как Windows ставит новое закрепление; откреплённые из списка просто не находятся.
/// </summary>
public static class PinOrder
{
    public static List<T> Apply<T>(IEnumerable<T> pinned, Func<T, string> appId, IReadOnlyList<string> order)
    {
        int Rank(T item)
        {
            var id = appId(item);
            for (int i = 0; i < order.Count; i++)
                if (WindowRules.SameAppId(order[i], id)) return i;
            return int.MaxValue;
        }
        return pinned.OrderBy(Rank).ToList(); // OrderBy устойчив: новые — в порядке панели
    }
}
