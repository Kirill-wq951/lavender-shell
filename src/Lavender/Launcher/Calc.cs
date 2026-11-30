using System.Globalization;

namespace Lavender;

/// <summary>
/// Калькулятор лаунчера: + − * / ^, × ÷, скобки, унарный минус, «%» после числа — сотая часть («200*15%» = 30),
/// дробная часть через запятую или точку, sqrt / √, abs, ln, log, pi / π. Чистая логика (тесты).
/// Результат — только если строка похожа на выражение (есть оператор или функция) и разобрана целиком.
/// </summary>
public static class Calc
{
    static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>Значение выражения; null — не выражение, ошибка разбора, деление на ноль.</summary>
    public static double? Evaluate(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var s = input.Trim().TrimStart('=').Trim();
        if (!s.Any(char.IsDigit) && !s.Contains("pi", StringComparison.OrdinalIgnoreCase) && !s.Contains('π')) return null;
        if (!LooksLikeExpression(s)) return null;
        var p = new Parser(s);
        try
        {
            double v = p.Expr();
            p.SkipSpaces();
            if (!p.End || double.IsNaN(v) || double.IsInfinity(v)) return null;
            return v;
        }
        catch (FormatException) { return null; }
    }

    /// <summary>Число одно, без операторов, — не выражение («2026» в поиске — не повод показывать калькулятор).</summary>
    static bool LooksLikeExpression(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '*' or '/' or '^' or '×' or '÷' or '%' or '(' or '√' or '+') return true;
            if ((c is '-' or '−') && i > 0) return true;
        }
        var lower = s.ToLowerInvariant();
        return lower.Contains("sqrt") || lower.Contains("abs") || lower.Contains("ln") || lower.Contains("log");
    }

    /// <summary>По-русски: запятая, до 12 значащих цифр, без экспоненты для обычных чисел.</summary>
    public static string Format(double v)
    {
        double r = Math.Round(v, 10);
        if (r == 0) r = 0; // −0 → 0
        var text = Math.Abs(r) >= 1e15 || (r != 0 && Math.Abs(r) < 1e-9) ? r.ToString("G12", Ru) : r.ToString("0.##########", Ru);
        return text.Replace('-', '−');
    }

    sealed class Parser(string s)
    {
        int _i;
        public bool End => _i >= s.Length;

        public void SkipSpaces() { while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++; }

        bool Eat(params char[] cs)
        {
            SkipSpaces();
            if (_i < s.Length && cs.Contains(s[_i])) { _i++; return true; }
            return false;
        }

        char Peek() { SkipSpaces(); return _i < s.Length ? s[_i] : '\0'; }

        public double Expr()
        {
            double v = Term();
            while (true)
            {
                if (Eat('+')) v += Term();
                else if (Eat('-', '−')) v -= Term();
                else return v;
            }
        }

        double Term()
        {
            double v = Power();
            while (true)
            {
                if (Eat('*', '×', '·')) v *= Power();
                else if (Eat('/', '÷')) // не «:» — «12:30» это время, а не деление
                {
                    double d = Power();
                    if (d == 0) throw new FormatException("деление на ноль");
                    v /= d;
                }
                else return v;
            }
        }

        double Power()
        {
            double b = Unary();
            return Eat('^') ? Math.Pow(b, Power()) : b; // справа налево: 2^3^2 = 2^9
        }

        double Unary()
        {
            if (Eat('-', '−')) return -Unary();
            if (Eat('+')) return Unary();
            double v = Primary();
            while (Eat('%')) v /= 100;
            return v;
        }

        double Primary()
        {
            if (Eat('('))
            {
                double v = Expr();
                if (!Eat(')')) throw new FormatException("нет )");
                return v;
            }
            if (Eat('√')) return Sqrt(Unary());
            char c = Peek();
            if (char.IsDigit(c) || c is ',' or '.') return Number();
            if (char.IsLetter(c))
            {
                int start = _i;
                while (_i < s.Length && char.IsLetter(s[_i])) _i++;
                var name = s[start.._i].ToLowerInvariant();
                switch (name)
                {
                    case "pi" or "π" or "пи": return Math.PI;
                    case "e": return Math.E;
                }
                if (!Eat('(')) throw new FormatException("нет (");
                double a = Expr();
                if (!Eat(')')) throw new FormatException("нет )");
                return name switch
                {
                    "sqrt" or "корень" => Sqrt(a),
                    "abs" => Math.Abs(a),
                    "ln" => a > 0 ? Math.Log(a) : throw new FormatException("ln"),
                    "log" or "lg" => a > 0 ? Math.Log10(a) : throw new FormatException("log"),
                    _ => throw new FormatException("функция " + name),
                };
            }
            throw new FormatException("ожидалось число");
        }

        static double Sqrt(double a) => a >= 0 ? Math.Sqrt(a) : throw new FormatException("корень из отрицательного");

        double Number()
        {
            SkipSpaces();
            int start = _i;
            bool dot = false;
            while (_i < s.Length && (char.IsDigit(s[_i]) || (!dot && s[_i] is ',' or '.')))
            {
                if (s[_i] is ',' or '.') dot = true;
                _i++;
            }
            var text = s[start.._i].Replace(',', '.');
            if (text == ".") throw new FormatException("число");
            return double.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        }
    }
}
