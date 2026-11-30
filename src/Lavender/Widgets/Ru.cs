using System.Globalization;

namespace Lavender;

/// <summary>Русские подписи островка: дата, формы числа, «сегодня/завтра», остаток времени.</summary>
public static class Ru
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>1 событие, 2 события, 5 событий, 11 событий, 21 событие.</summary>
    public static string Plural(int n, string one, string few, string many)
    {
        int m100 = Math.Abs(n) % 100, m10 = m100 % 10;
        var w = m100 is >= 11 and <= 14 ? many : m10 == 1 ? one : m10 is >= 2 and <= 4 ? few : many;
        return $"{n} {w}";
    }

    /// <summary>«ЧЕТВЕРГ / 29 ОКТЯБРЯ» — месяц в родительном падеже.</summary>
    public static string ClockDate(DateTime d) =>
        $"{Culture.DateTimeFormat.GetDayName(d.DayOfWeek)} / {d.Day} {Culture.DateTimeFormat.MonthGenitiveNames[d.Month - 1]}"
            .ToUpper(Culture);

    /// <summary>День события относительно today: сегодня, завтра, иначе «пн, 3 ноября».</summary>
    public static string Day(DateTime day, DateTime today)
    {
        int diff = (day.Date - today.Date).Days;
        return diff switch
        {
            0 => "сегодня",
            1 => "завтра",
            _ => $"{Culture.DateTimeFormat.GetAbbreviatedDayName(day.DayOfWeek)}, {day.Day} {Culture.DateTimeFormat.MonthGenitiveNames[day.Month - 1]}",
        };
    }

    /// <summary>«обновлено 14:05» сегодня, «обновлено 31.10 14:05» раньше.</summary>
    public static string Updated(DateTimeOffset at, DateTime now)
    {
        var l = at.ToLocalTime().DateTime;
        return "обновлено " + (l.Date == now.Date ? l.ToString("HH:mm", Culture) : l.ToString("dd.MM HH:mm", Culture));
    }

    /// <summary>Остаток времени: «6 ч 10 мин», «45 мин».</summary>
    public static string Duration(TimeSpan t)
    {
        int h = (int)t.TotalHours, m = t.Minutes;
        return h > 0 ? $"{h} ч {m} мин" : $"{Math.Max(0, m)} мин";
    }

    /// <summary>Число с запятой: 7,6.</summary>
    public static string Num(double v, string format = "0.0") => v.ToString(format, Culture);
}
