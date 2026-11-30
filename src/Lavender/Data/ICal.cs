using System.Globalization;
using System.Text;

namespace Lavender;

/// <summary>Событие календаря в окне показа. У событий на весь день Start/End — локальная полночь.</summary>
public sealed record CalEvent(string Title, DateTimeOffset Start, DateTimeOffset End, bool AllDay, string Calendar);

/// <summary>
/// Свой маленький разбор iCal (RFC 5545) — ровно то, что отдаёт секретный адрес Google Календаря:
/// развёртка строк, VEVENT, DTSTART/DTEND/DURATION с TZID (IANA или Windows), даты на весь день, STATUS:CANCELLED,
/// RRULE (DAILY/WEEKLY/MONTHLY/YEARLY, INTERVAL, COUNT, UNTIL, BYDAY с порядковым номером, BYMONTHDAY, BYMONTH, WKST),
/// EXDATE, изменённые экземпляры RECURRENCE-ID, отклонённые приглашения (PARTSTAT=DECLINED у владельца календаря).
/// Неподдержанное правило — предупреждение, событие пропускается. Повторения развёртываются в часах своего пояса:
/// «каждый понедельник в 10:00» остаётся 10:00 и после перехода на летнее время.
/// </summary>
public static class ICal
{
    /// <summary>Не больше стольких шагов развёртки на правило — защита от бесконечных правил.</summary>
    const int MaxSteps = 200_000;

    public sealed class Result
    {
        public string Name = "";
        public List<CalEvent> Events = [];
        public List<string> Warnings = [];
    }

    sealed class Prop
    {
        public required string Name;
        public required string Value;
        public Dictionary<string, string> Params = new(StringComparer.OrdinalIgnoreCase);
    }

    sealed class Raw
    {
        public string Uid = "", Summary = "", Status = "";
        public Prop? Start, End, Duration, RRule, RecurrenceId;
        public List<Prop> ExDates = [], Attendees = [];
    }

    /// <summary>Событие в часах своего пояса: Wall — «настенное» время, Zone — пояс (null у дат и «плавающего» времени).</summary>
    readonly record struct Zoned(DateTime Wall, TimeZoneInfo Zone, bool Date)
    {
        public DateTimeOffset Instant => Date ? new DateTimeOffset(Wall, TimeZoneInfo.Local.GetUtcOffset(Wall)) : At(Wall, Zone);
    }

    public static Result Parse(string text, DateTimeOffset from, DateTimeOffset to)
    {
        var res = new Result();
        var raws = new List<Raw>();
        Raw? cur = null;
        int depth = 0; // вложенность внутри VEVENT (VALARM)
        foreach (var line in Unfold(text))
        {
            var p = ParseLine(line);
            if (p == null) continue;
            if (p.Name == "BEGIN")
            {
                if (cur != null) depth++;
                else if (p.Value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase)) { cur = new Raw(); depth = 0; }
                continue;
            }
            if (p.Name == "END")
            {
                if (cur == null) continue;
                if (depth > 0) { depth--; continue; }
                raws.Add(cur);
                cur = null;
                continue;
            }
            if (cur == null)
            {
                if (p.Name == "X-WR-CALNAME") res.Name = Unescape(p.Value);
                continue;
            }
            if (depth > 0) continue;
            switch (p.Name)
            {
                case "UID": cur.Uid = p.Value; break;
                case "SUMMARY": cur.Summary = Unescape(p.Value); break;
                case "STATUS": cur.Status = p.Value.ToUpperInvariant(); break;
                case "DTSTART": cur.Start = p; break;
                case "DTEND": cur.End = p; break;
                case "DURATION": cur.Duration = p; break;
                case "RRULE": cur.RRule = p; break;
                case "RECURRENCE-ID": cur.RecurrenceId = p; break;
                case "EXDATE": cur.ExDates.Add(p); break;
                case "ATTENDEE": cur.Attendees.Add(p); break;
            }
        }

        // Изменённые экземпляры повторяющихся событий: UID → моменты, которые они заменяют.
        var overridden = new Dictionary<string, HashSet<DateTimeOffset>>();
        foreach (var r in raws.Where(r => r.RecurrenceId != null))
        {
            var id = Time(r.RecurrenceId!);
            if (id == null) continue;
            if (!overridden.TryGetValue(r.Uid, out var set)) overridden[r.Uid] = set = [];
            set.Add(id.Value.Instant.ToUniversalTime());
        }

        foreach (var r in raws)
        {
            try { Expand(r, res, from, to, overridden); }
            catch (Exception e) { res.Warnings.Add($"событие пропущено: {e.GetType().Name}"); }
        }
        res.Events.Sort((a, b) => a.Start.CompareTo(b.Start));
        return res;
    }

    static void Expand(Raw r, Result res, DateTimeOffset from, DateTimeOffset to, Dictionary<string, HashSet<DateTimeOffset>> overridden)
    {
        if (r.Start == null || r.Status == "CANCELLED") return;
        if (Declined(r, res.Name)) return;
        var start = Time(r.Start);
        if (start == null) { res.Warnings.Add("DTSTART не разобран"); return; }
        var s = start.Value;
        TimeSpan length = r.End != null && Time(r.End) is { } end ? end.Instant - s.Instant
            : r.Duration != null && Duration(r.Duration.Value) is { } d ? d
            : s.Date ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        if (length < TimeSpan.Zero) length = TimeSpan.Zero;
        var title = r.Summary.Length > 0 ? r.Summary : "(без названия)";

        void Add(Zoned at)
        {
            var st = at.Instant;
            var en = at.Date ? new Zoned(at.Wall + length, at.Zone, true).Instant : st + length;
            if (en > from && st < to || st >= from && st < to) res.Events.Add(new CalEvent(title, st, en, at.Date, res.Name));
        }

        if (r.RRule == null || r.RecurrenceId != null) { Add(s); return; }

        var rule = Rule.Parse(r.RRule.Value, out var unsupported);
        if (unsupported != null) { res.Warnings.Add("RRULE не поддержано: " + unsupported); return; }
        var ex = new HashSet<DateTimeOffset>();
        foreach (var e in r.ExDates)
            foreach (var v in e.Value.Split(','))
                if (Time(new Prop { Name = "EXDATE", Value = v.Trim(), Params = e.Params }) is { } z) ex.Add(z.Instant.ToUniversalTime());
        overridden.TryGetValue(r.Uid, out var replaced);
        foreach (var wall in rule.Occurrences(s.Wall, s.Zone, s.Date, to.UtcDateTime))
        {
            var at = s with { Wall = wall };
            var key = at.Instant.ToUniversalTime();
            if (ex.Contains(key) || (replaced?.Contains(key) ?? false)) continue;
            Add(at);
        }
    }

    /// <summary>Участник календаря отклонил приглашение (у основного календаря Google имя = адрес почты владельца).</summary>
    static bool Declined(Raw r, string calendar) =>
        calendar.Contains('@') && r.Attendees.Any(a =>
            a.Params.TryGetValue("PARTSTAT", out var st) && st.Equals("DECLINED", StringComparison.OrdinalIgnoreCase)
            && a.Value.Replace("mailto:", "", StringComparison.OrdinalIgnoreCase).Equals(calendar, StringComparison.OrdinalIgnoreCase));

    // ---------- Строки

    /// <summary>Развёртка строк: строка, начинающаяся с пробела или табуляции, — продолжение предыдущей.</summary>
    static IEnumerable<string> Unfold(string text)
    {
        var sb = new StringBuilder();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t')) { sb.Append(line, 1, line.Length - 1); continue; }
            if (sb.Length > 0) yield return sb.ToString();
            sb.Clear().Append(line);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    /// <summary>ИМЯ;ПАРАМ=знач;ПАРАМ="знач:с:двоеточием":ЗНАЧЕНИЕ.</summary>
    static Prop? ParseLine(string line)
    {
        int colon = -1;
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) { colon = i; break; }
        }
        if (colon <= 0) return null;
        var head = line[..colon].Split(';');
        var p = new Prop { Name = head[0].ToUpperInvariant(), Value = line[(colon + 1)..] };
        for (int i = 1; i < head.Length; i++)
        {
            int eq = head[i].IndexOf('=');
            if (eq > 0) p.Params[head[i][..eq]] = head[i][(eq + 1)..].Trim('"');
        }
        return p;
    }

    static string Unescape(string s) => s.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    // ---------- Время

    static Zoned? Time(Prop p)
    {
        var v = p.Value.Trim();
        bool isDate = (p.Params.TryGetValue("VALUE", out var t) && t.Equals("DATE", StringComparison.OrdinalIgnoreCase)) || v.Length == 8;
        if (isDate)
            return DateTime.TryParseExact(v[..Math.Min(8, v.Length)], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? new Zoned(d, TimeZoneInfo.Local, true) : null;
        bool utc = v.EndsWith('Z');
        if (!DateTime.TryParseExact(v.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var w)) return null;
        if (utc) return new Zoned(w, TimeZoneInfo.Utc, false);
        return new Zoned(w, p.Params.TryGetValue("TZID", out var tz) ? Zone(tz) : TimeZoneInfo.Local, false);
    }

    static readonly Dictionary<string, TimeZoneInfo> Zones = [];

    /// <summary>Пояс по IANA («Europe/Moscow») или имени Windows; неизвестный — местный.</summary>
    static TimeZoneInfo Zone(string id)
    {
        lock (Zones)
        {
            if (Zones.TryGetValue(id, out var z)) return z;
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out z)
                && !(TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var win) && TimeZoneInfo.TryFindSystemTimeZoneById(win, out z)))
                z = TimeZoneInfo.Local;
            return Zones[id] = z;
        }
    }

    /// <summary>Настенное время в поясе → момент. Несуществующее (переход вперёд) сдвигается на час, как в календарях.</summary>
    static DateTimeOffset At(DateTime wall, TimeZoneInfo zone)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1);
        return new DateTimeOffset(wall, zone.GetUtcOffset(wall));
    }

    /// <summary>P1D, PT1H30M, P1W, -PT15M.</summary>
    static TimeSpan? Duration(string v)
    {
        v = v.Trim();
        int sign = 1;
        if (v.StartsWith('-')) { sign = -1; v = v[1..]; }
        else if (v.StartsWith('+')) v = v[1..];
        if (!v.StartsWith('P')) return null;
        var total = TimeSpan.Zero;
        int num = 0;
        foreach (var c in v[1..])
        {
            if (char.IsDigit(c)) { num = num * 10 + (c - '0'); continue; }
            total += c switch
            {
                'W' => TimeSpan.FromDays(7 * num), 'D' => TimeSpan.FromDays(num), 'H' => TimeSpan.FromHours(num),
                'M' => TimeSpan.FromMinutes(num), 'S' => TimeSpan.FromSeconds(num), _ => TimeSpan.Zero,
            };
            num = 0;
        }
        return sign * total;
    }

    // ---------- Повторения

    sealed class Rule
    {
        public string Freq = "";
        public int Interval = 1;
        public int? Count;
        public string? Until;
        public List<(int N, DayOfWeek Day)> ByDay = [];
        public List<int> ByMonthDay = [], ByMonth = [];
        public DayOfWeek WeekStart = DayOfWeek.Monday;

        static readonly string[] Supported = ["FREQ", "INTERVAL", "COUNT", "UNTIL", "BYDAY", "BYMONTHDAY", "BYMONTH", "WKST"];

        public static Rule Parse(string value, out string? unsupported)
        {
            var r = new Rule();
            unsupported = null;
            foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string k = part[..eq].ToUpperInvariant(), v = part[(eq + 1)..];
                if (!Supported.Contains(k)) { unsupported = k; return r; }
                switch (k)
                {
                    case "FREQ": r.Freq = v.ToUpperInvariant(); break;
                    case "INTERVAL": r.Interval = Math.Max(1, int.Parse(v, CultureInfo.InvariantCulture)); break;
                    case "COUNT": r.Count = int.Parse(v, CultureInfo.InvariantCulture); break;
                    case "UNTIL": r.Until = v; break;
                    case "WKST": r.WeekStart = Day(v); break;
                    case "BYMONTH": r.ByMonth = v.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToList(); break;
                    case "BYMONTHDAY": r.ByMonthDay = v.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToList(); break;
                    case "BYDAY":
                        foreach (var d in v.Split(','))
                        {
                            var day = d.Trim();
                            int n = day.Length > 2 ? int.Parse(day[..^2], CultureInfo.InvariantCulture) : 0;
                            r.ByDay.Add((n, Day(day[^2..])));
                        }
                        break;
                }
            }
            if (r.Freq is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) unsupported = "FREQ=" + r.Freq;
            return r;
        }

        static DayOfWeek Day(string s) => s.ToUpperInvariant() switch
        {
            "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday, "TH" => DayOfWeek.Thursday,
            "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, "SU" => DayOfWeek.Sunday,
            _ => throw new FormatException("день недели " + s),
        };

        /// <summary>
        /// Настенные времена повторений, по порядку, начиная с DTSTART (он всегда первое повторение) и до limitUtc.
        /// COUNT считает с самого начала, поэтому развёртка всегда идёт от DTSTART.
        /// </summary>
        public IEnumerable<DateTime> Occurrences(DateTime start, TimeZoneInfo zone, bool date, DateTime limitUtc)
        {
            DateTime? untilUtc = null;
            if (Until != null)
            {
                var u = Until.TrimEnd('Z');
                if (u.Length == 8 && DateTime.TryParseExact(u, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ud))
                    untilUtc = (date ? ud.AddDays(1).AddTicks(-1) : At(ud.AddDays(1).AddTicks(-1), zone).UtcDateTime);
                else if (DateTime.TryParseExact(u, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ut))
                    untilUtc = Until.EndsWith('Z') ? ut : At(ut, zone).UtcDateTime;
            }
            DateTime Utc(DateTime wall) => date ? wall : At(wall, zone).UtcDateTime;
            DateTime limit = date ? limitUtc.ToLocalTime() : limitUtc;

            int emitted = 0, steps = 0;
            var tod = start.TimeOfDay;
            for (int period = 0; steps < MaxSteps; period++)
            {
                var candidates = Period(start, period);
                if (candidates == null) yield break;
                bool past = false;
                foreach (var day in candidates)
                {
                    steps++;
                    var wall = day.Date + tod;
                    if (wall < start) continue;
                    var utc = Utc(wall);
                    if (untilUtc != null && utc > untilUtc) yield break;
                    if (Count != null && emitted >= Count) yield break;
                    if (utc >= limit) { past = true; break; }
                    emitted++;
                    yield return wall;
                }
                if (past) yield break;
                steps++;
            }
        }

        /// <summary>Дни одного периода правила (день, неделя, месяц, год) по порядку; null — дальше идти некуда.</summary>
        List<DateTime>? Period(DateTime start, int index)
        {
            var days = new List<DateTime>();
            switch (Freq)
            {
                case "DAILY":
                {
                    var d = start.Date.AddDays((long)index * Interval);
                    if (Matches(d, monthDays: true, weekDays: true)) days.Add(d);
                    break;
                }
                case "WEEKLY":
                {
                    int shift = ((int)start.DayOfWeek - (int)WeekStart + 7) % 7;
                    var weekStart = start.Date.AddDays(-shift).AddDays(7L * index * Interval);
                    for (int i = 0; i < 7; i++)
                    {
                        var d = weekStart.AddDays(i);
                        bool day = ByDay.Count == 0 ? d.DayOfWeek == start.DayOfWeek : ByDay.Any(b => b.Day == d.DayOfWeek);
                        if (day && (ByMonth.Count == 0 || ByMonth.Contains(d.Month))) days.Add(d);
                    }
                    break;
                }
                case "MONTHLY":
                {
                    var m = new DateTime(start.Year, start.Month, 1).AddMonths(index * Interval);
                    if (m.Year > 9000) return null;
                    if (ByMonth.Count == 0 || ByMonth.Contains(m.Month)) days.AddRange(InMonth(m, start));
                    break;
                }
                case "YEARLY":
                {
                    int year = start.Year + index * Interval;
                    if (year > 9000) return null;
                    var months = ByMonth.Count > 0 ? ByMonth : [start.Month];
                    foreach (var month in months.Order())
                        days.AddRange(InMonth(new DateTime(year, month, 1), start));
                    break;
                }
            }
            days.Sort();
            return days;
        }

        /// <summary>Дни месяца по BYMONTHDAY и BYDAY (с порядковым номером: 2TU, -1FR); без них — день DTSTART.</summary>
        List<DateTime> InMonth(DateTime first, DateTime start)
        {
            int len = DateTime.DaysInMonth(first.Year, first.Month);
            var all = Enumerable.Range(0, len).Select(i => first.AddDays(i)).ToList();
            if (ByMonthDay.Count == 0 && ByDay.Count == 0)
                return start.Day <= len ? [first.AddDays(start.Day - 1)] : []; // 31-е в коротком месяце пропускается (RFC 5545)
            IEnumerable<DateTime> res = all;
            if (ByMonthDay.Count > 0)
                res = res.Where(d => ByMonthDay.Any(n => n > 0 ? d.Day == n : d.Day == len + n + 1));
            if (ByDay.Count > 0)
                res = res.Where(d => ByDay.Any(b =>
                {
                    if (b.Day != d.DayOfWeek) return false;
                    if (b.N == 0) return true;
                    var same = all.Where(x => x.DayOfWeek == b.Day).ToList();
                    int idx = b.N > 0 ? b.N - 1 : same.Count + b.N;
                    return idx >= 0 && idx < same.Count && same[idx] == d;
                }));
            return res.ToList();
        }

        bool Matches(DateTime d, bool monthDays, bool weekDays)
        {
            if (ByMonth.Count > 0 && !ByMonth.Contains(d.Month)) return false;
            int len = DateTime.DaysInMonth(d.Year, d.Month);
            if (monthDays && ByMonthDay.Count > 0 && !ByMonthDay.Any(n => n > 0 ? d.Day == n : d.Day == len + n + 1)) return false;
            if (weekDays && ByDay.Count > 0 && !ByDay.Any(b => b.Day == d.DayOfWeek)) return false;
            return true;
        }
    }
}
