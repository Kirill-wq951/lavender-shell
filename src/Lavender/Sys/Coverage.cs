namespace Lavender;

/// <summary>Прямоугольник в пикселях экрана: [L, R) × [T, B).</summary>
public readonly record struct Box(int L, int T, int R, int B)
{
    public bool Empty => R <= L || B <= T;
}

/// <summary>
/// «Рабочий стол перекрыт»: из прямоугольника островка вычитаются прямоугольники окон над ним; остаток пуст — перекрыт.
/// Вычитание даёт до 4 кусков на окно; окон десятки — дёшево, считается только по событиям окон.
/// </summary>
public static class Coverage
{
    public static bool Covered(Box target, IEnumerable<Box> covers)
    {
        var left = new List<Box> { target };
        foreach (var c in covers)
        {
            if (c.Empty) continue;
            var next = new List<Box>(left.Count + 4);
            foreach (var r in left) Subtract(r, c, next);
            left = next;
            if (left.Count == 0) return true;
        }
        return left.Count == 0;
    }

    /// <summary>r минус c: полосы сверху, снизу, слева, справа от пересечения.</summary>
    static void Subtract(Box r, Box c, List<Box> into)
    {
        int l = Math.Max(r.L, c.L), t = Math.Max(r.T, c.T), rr = Math.Min(r.R, c.R), b = Math.Min(r.B, c.B);
        if (rr <= l || b <= t) { into.Add(r); return; }
        Add(into, new Box(r.L, r.T, r.R, t));
        Add(into, new Box(r.L, b, r.R, r.B));
        Add(into, new Box(r.L, t, l, b));
        Add(into, new Box(rr, t, r.R, b));
    }

    static void Add(List<Box> into, Box b) { if (!b.Empty) into.Add(b); }
}
