namespace Lavender.Tests;

/// <summary>Разбор iCal: часовые пояса, даты на весь день, повторения, исключения, перенесённые и отменённые экземпляры.</summary>
public class ICalTests
{
    static readonly TimeZoneInfo Msk = TimeZoneInfo.FindSystemTimeZoneById("Europe/Moscow");

    static string Cal(params string[] events) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nX-WR-CALNAME:user@example.invalid\r\n" +
        "BEGIN:VTIMEZONE\r\nTZID:Europe/Moscow\r\nBEGIN:STANDARD\r\nDTSTART:19700101T000000\r\nTZOFFSETFROM:+0300\r\nTZOFFSETTO:+0300\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n" +
        string.Concat(events.Select(e => "BEGIN:VEVENT\r\n" + e + "\r\nEND:VEVENT\r\n")) + "END:VCALENDAR\r\n";

    static DateTimeOffset MskAt(int y, int mo, int d, int h, int mi = 0) => new(new DateTime(y, mo, d, h, mi, 0), Msk.GetUtcOffset(new DateTime(y, mo, d, h, mi, 0)));

    static List<CalEvent> Parse(string text, DateTimeOffset from, int days = 7) => ICal.Parse(text, from, from.AddDays(days)).Events;

    [Fact]
    public void SingleEventWithTzid()
    {
        var ev = Parse(Cal("UID:1\r\nSUMMARY:Созвон по проекту\r\nDTSTART;TZID=Europe/Moscow:20261102T190000\r\nDTEND;TZID=Europe/Moscow:20261102T200000"),
            MskAt(2026, 11, 1, 12));
        var e = Assert.Single(ev);
        Assert.Equal("Созвон по проекту", e.Title);
        Assert.Equal(MskAt(2026, 11, 2, 19), e.Start);
        Assert.Equal(TimeSpan.FromHours(1), e.End - e.Start);
        Assert.False(e.AllDay);
    }

    [Fact]
    public void UtcAndFoldedLinesAndEscapes()
    {
        var ev = Parse(Cal("UID:2\r\nSUMMARY:Сдать\\, отчёт\r\n  до вечера\r\nDTSTART:20261102T070000Z\r\nDURATION:PT30M"), MskAt(2026, 11, 1, 12));
        var e = Assert.Single(ev);
        Assert.Equal("Сдать, отчёт до вечера", e.Title);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 7, 0, 0, TimeSpan.Zero), e.Start);
        Assert.Equal(TimeSpan.FromMinutes(30), e.End - e.Start);
    }

    [Fact]
    public void AllDayEvent()
    {
        var e = Assert.Single(Parse(Cal("UID:3\r\nSUMMARY:Отпуск\r\nDTSTART;VALUE=DATE:20261103\r\nDTEND;VALUE=DATE:20261105"), MskAt(2026, 11, 1, 12)));
        Assert.True(e.AllDay);
        Assert.Equal(new DateTime(2026, 11, 3), e.Start.DateTime);
        Assert.Equal(new DateTime(2026, 11, 5), e.End.DateTime);
    }

    [Fact]
    public void OngoingEventIsIncludedPastIsNot()
    {
        var text = Cal("UID:a\r\nSUMMARY:Идёт\r\nDTSTART;TZID=Europe/Moscow:20261101T110000\r\nDTEND;TZID=Europe/Moscow:20261101T130000",
                       "UID:b\r\nSUMMARY:Прошло\r\nDTSTART;TZID=Europe/Moscow:20261101T080000\r\nDTEND;TZID=Europe/Moscow:20261101T090000");
        Assert.Equal(["Идёт"], Parse(text, MskAt(2026, 11, 1, 12)).Select(e => e.Title));
    }

    [Fact]
    public void WeeklyWithByDayCountAndExdate()
    {
        // Пн и Ср в 10:00 с 5 октября 2026, 6 раз; 14 октября исключено.
        var text = Cal("UID:w\r\nSUMMARY:Планёрка\r\nDTSTART;TZID=Europe/Moscow:20261005T100000\r\nDTEND;TZID=Europe/Moscow:20261005T103000\r\n" +
                       "RRULE:FREQ=WEEKLY;BYDAY=MO,WE;COUNT=6\r\nEXDATE;TZID=Europe/Moscow:20261014T100000");
        var ev = Parse(text, MskAt(2026, 10, 1, 0), 60);
        Assert.Equal([5, 7, 12, 19, 21], ev.Select(e => e.Start.Day));
        Assert.All(ev, e => Assert.Equal(10, e.Start.Hour));
    }

    [Fact]
    public void WeeklyIntervalUntil()
    {
        var text = Cal("UID:w2\r\nSUMMARY:Раз в две недели\r\nDTSTART;TZID=Europe/Moscow:20261002T150000\r\nRRULE:FREQ=WEEKLY;INTERVAL=2;UNTIL=20261113T120000Z");
        var ev = Parse(text, MskAt(2026, 10, 1, 0), 90);
        Assert.Equal([new DateTime(2026, 10, 2), new DateTime(2026, 10, 16), new DateTime(2026, 10, 30), new DateTime(2026, 11, 13)],
            ev.Select(e => e.Start.Date));
    }

    [Fact]
    public void MonthlyNthWeekdayAndLastFriday()
    {
        var text = Cal("UID:m1\r\nSUMMARY:Второй вторник\r\nDTSTART;TZID=Europe/Moscow:20260113T090000\r\nRRULE:FREQ=MONTHLY;BYDAY=2TU",
                       "UID:m2\r\nSUMMARY:Последняя пятница\r\nDTSTART;TZID=Europe/Moscow:20260130T180000\r\nRRULE:FREQ=MONTHLY;BYDAY=-1FR");
        var ev = Parse(text, MskAt(2026, 11, 1, 0), 30);
        Assert.Contains(ev, e => e.Title == "Второй вторник" && e.Start.Date == new DateTime(2026, 11, 10));
        Assert.Contains(ev, e => e.Title == "Последняя пятница" && e.Start.Date == new DateTime(2026, 11, 27));
    }

    [Fact]
    public void MonthlyDay31SkipsShortMonths()
    {
        var text = Cal("UID:m3\r\nSUMMARY:31-е\r\nDTSTART;VALUE=DATE:20260131\r\nRRULE:FREQ=MONTHLY");
        var ev = Parse(text, new DateTimeOffset(new DateTime(2026, 1, 1)), 365);
        Assert.Equal([1, 3, 5, 7, 8, 10, 12], ev.Select(e => e.Start.Month));
    }

    [Fact]
    public void YearlyBirthday()
    {
        var text = Cal("UID:y\r\nSUMMARY:День рождения\r\nDTSTART;VALUE=DATE:19900305\r\nRRULE:FREQ=YEARLY");
        var e = Assert.Single(Parse(text, new DateTimeOffset(new DateTime(2027, 3, 1)), 10));
        Assert.Equal(new DateTime(2027, 3, 5), e.Start.DateTime);
    }

    [Fact]
    public void DailyKeepsWallClockAcrossDst()
    {
        // Берлин: 25.10.2026 переход на зимнее время — событие остаётся в 09:00 по местному.
        var text = Cal("UID:d\r\nSUMMARY:Утро\r\nDTSTART;TZID=Europe/Berlin:20261024T090000\r\nRRULE:FREQ=DAILY;COUNT=3");
        var ev = Parse(text, new DateTimeOffset(2026, 10, 23, 0, 0, 0, TimeSpan.Zero), 5);
        Assert.Equal([7, 8, 8], ev.Select(e => e.Start.UtcDateTime.Hour));
    }

    [Fact]
    public void OverriddenAndCancelledInstances()
    {
        var text = Cal(
            "UID:r\r\nSUMMARY:Стендап\r\nDTSTART;TZID=Europe/Moscow:20261102T100000\r\nRRULE:FREQ=DAILY;COUNT=3",
            // Второй день перенесён на 12:00.
            "UID:r\r\nSUMMARY:Стендап (перенос)\r\nRECURRENCE-ID;TZID=Europe/Moscow:20261103T100000\r\nDTSTART;TZID=Europe/Moscow:20261103T120000",
            // Третий отменён.
            "UID:r\r\nSUMMARY:Стендап\r\nRECURRENCE-ID;TZID=Europe/Moscow:20261104T100000\r\nDTSTART;TZID=Europe/Moscow:20261104T100000\r\nSTATUS:CANCELLED");
        var ev = Parse(text, MskAt(2026, 11, 1, 0));
        Assert.Equal(["Стендап", "Стендап (перенос)"], ev.Select(e => e.Title));
        Assert.Equal(12, ev[1].Start.Hour);
    }

    [Fact]
    public void DeclinedByOwnerIsHidden()
    {
        var text = Cal("UID:x\r\nSUMMARY:Чужая встреча\r\nDTSTART:20261102T070000Z\r\n" +
                       "ATTENDEE;CN=User;PARTSTAT=DECLINED:mailto:user@example.invalid",
                       "UID:y\r\nSUMMARY:Принятая\r\nDTSTART:20261102T080000Z\r\nATTENDEE;PARTSTAT=ACCEPTED:mailto:user@example.invalid");
        Assert.Equal(["Принятая"], Parse(text, MskAt(2026, 11, 1, 0)).Select(e => e.Title));
    }

    [Fact]
    public void UnsupportedRuleIsWarnedNotThrown()
    {
        var res = ICal.Parse(Cal("UID:u\r\nSUMMARY:Каждый час\r\nDTSTART:20261102T070000Z\r\nRRULE:FREQ=HOURLY"),
            MskAt(2026, 11, 1, 0), MskAt(2026, 11, 8, 0));
        Assert.Empty(res.Events);
        Assert.Contains(res.Warnings, w => w.Contains("HOURLY"));
    }

    [Fact]
    public void ValarmInsideEventIsIgnored()
    {
        var e = Assert.Single(Parse(Cal("UID:v\r\nSUMMARY:С напоминанием\r\nDTSTART:20261102T070000Z\r\n" +
            "BEGIN:VALARM\r\nACTION:DISPLAY\r\nDESCRIPTION:Напоминание\r\nTRIGGER:-PT10M\r\nEND:VALARM"), MskAt(2026, 11, 1, 0)));
        Assert.Equal("С напоминанием", e.Title);
    }
}

public class PomodoroTests
{
    static readonly PomodoroConfig C = new();
    static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.FromHours(3));

    [Fact]
    public void FullCycleRunsByItself()
    {
        var p = new Pomodoro();
        p.Start(T0, C);
        var phases = new List<PomoPhase>();
        // 4 фокуса по 25, 3 коротких по 5, длинный 15 = 130 мин; затем снова фокус № 1.
        phases.AddRange(p.CatchUp(T0.AddMinutes(130), C));
        Assert.Equal([PomoPhase.Focus, PomoPhase.Short, PomoPhase.Focus, PomoPhase.Short, PomoPhase.Focus, PomoPhase.Short,
            PomoPhase.Focus, PomoPhase.Long], phases);
        Assert.Equal(PomoPhase.Focus, p.Phase);
        Assert.Equal(1, p.Cycle);
        Assert.True(p.Running);
        Assert.Equal(T0.AddMinutes(155), p.EndsAt);
    }

    [Fact]
    public void PauseKeepsRemainingAndSurvivesSerialization()
    {
        var p = new Pomodoro();
        p.Start(T0, C);
        p.Pause(T0.AddMinutes(10), C);
        var q = Pomodoro.Parse(p.Serialize());
        Assert.False(q.Running);
        Assert.Equal(TimeSpan.FromMinutes(15), q.Left(T0.AddHours(5), C));
        q.Start(T0.AddHours(5), C);
        Assert.Equal(T0.AddHours(5).AddMinutes(15), q.EndsAt);
    }

    [Fact]
    public void RestartMidFocusContinues()
    {
        var p = new Pomodoro();
        p.Start(T0, C);
        var q = Pomodoro.Parse(p.Serialize());
        Assert.Empty(q.CatchUp(T0.AddMinutes(20), C));
        Assert.Equal(TimeSpan.FromMinutes(5), q.Left(T0.AddMinutes(20), C));
    }

    [Fact]
    public void SkipAndReset()
    {
        var p = new Pomodoro();
        p.Start(T0, C);
        p.Skip(T0.AddMinutes(3), C);
        Assert.Equal(PomoPhase.Short, p.Phase);
        Assert.Equal(T0.AddMinutes(8), p.EndsAt);
        p.Reset();
        Assert.False(p.Running);
        Assert.Equal(TimeSpan.FromMinutes(25), p.Left(T0, C));
    }

    [Fact]
    public void Progress()
    {
        var p = new Pomodoro();
        p.Start(T0, C);
        Assert.Equal(0.4, p.Progress(T0.AddMinutes(10), C), 3);
    }
}

public class WidgetLogicTests
{
    [Theory]
    [InlineData(1, "1 событие")] [InlineData(2, "2 события")] [InlineData(5, "5 событий")]
    [InlineData(11, "11 событий")] [InlineData(21, "21 событие")] [InlineData(104, "104 события")]
    public void Plural(int n, string expected) => Assert.Equal(expected, Ru.Plural(n, "событие", "события", "событий"));

    [Fact]
    public void ClockDateIsGenitiveUpper() => Assert.Equal("ЧЕТВЕРГ / 29 ОКТЯБРЯ", Ru.ClockDate(new DateTime(2026, 10, 29)));

    [Fact]
    public void RelativeDay()
    {
        var today = new DateTime(2026, 11, 1);
        Assert.Equal("сегодня", Ru.Day(today.AddHours(19), today));
        Assert.Equal("завтра", Ru.Day(today.AddDays(1), today));
        Assert.Equal("ср, 4 ноября", Ru.Day(today.AddDays(3), today));
    }

    [Theory]
    [InlineData(4.4, "+4°")] [InlineData(-3.5, "−4°")] [InlineData(0.2, "0°")]
    public void Degrees(double t, string s) => Assert.Equal(s, Weather.Degrees(t));

    [Fact]
    public void WmoCodes()
    {
        Assert.Equal(("cloud", "Облачно"), Weather.Describe(3, true));
        Assert.Equal("moon", Weather.Describe(0, false).Icon);
        Assert.Equal("cloud-snow", Weather.Describe(73, true).Icon);
        Assert.Equal("cloud-storm", Weather.Describe(95, true).Icon);
    }

    [Fact]
    public void OpenMeteoResponses()
    {
        Assert.Equal((55.75204, 37.61781), Weather.ParseGeocode("""{"results":[{"name":"Москва","latitude":55.75204,"longitude":37.61781}]}"""));
        Assert.Null(Weather.ParseGeocode("""{"generationtime_ms":0.1}"""));
        var w = new WeatherData();
        Weather.ParseForecast("""{"current":{"temperature_2m":4.2,"apparent_temperature":1.1,"relative_humidity_2m":82,"weather_code":3,"is_day":0}}""", w);
        Assert.Equal((4.2, 1.1, 82, 3, false), (w.Temp, w.Feels, w.Humidity, w.Code, w.IsDay));
    }

    [Fact]
    public void ForecastUrlUsesDotDecimals() => Assert.Contains("latitude=55.752&longitude=37.6178", Weather.ForecastUrl(55.752, 37.6178));

    [Fact]
    public void CoverageSubtractsRectangles()
    {
        var island = new Box(1368, 32, 1888, 760);
        Assert.True(Coverage.Covered(island, [new Box(0, 0, 1920, 1032)]));                       // развёрнутое окно
        Assert.False(Coverage.Covered(island, [new Box(0, 0, 1500, 1032)]));                      // закрыт частично
        Assert.True(Coverage.Covered(island, [new Box(0, 0, 1600, 1032), new Box(1590, 0, 1920, 1032)])); // двумя окнами
        Assert.False(Coverage.Covered(island, [new Box(0, 0, 1920, 500), new Box(0, 501, 1920, 1032)]));  // щель в 1 px
        Assert.False(Coverage.Covered(island, []));
    }

    [Fact]
    public void FetchPlanNoFrequentRetries()
    {
        var now = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var p = new FetchPlan { Interval = TimeSpan.FromMinutes(30) };
        Assert.True(p.CatchUp(now));                 // данных нет — запросить
        p.LastAttempt = now;                         // попытка не удалась
        Assert.True(p.LastFailed);
        Assert.False(p.CatchUp(now.AddSeconds(30))); // сеть мигнула через 30 с — не повторять
        Assert.True(p.CatchUp(now.AddSeconds(61)));  // через минуту — можно
        Assert.Equal(TimeSpan.FromMinutes(29), p.Wait(now.AddMinutes(1)));
        p.LastSuccess = now.AddMinutes(1);
        p.LastAttempt = now.AddMinutes(1);
        Assert.False(p.CatchUp(now.AddMinutes(5)));  // свежие данные — по событию сети не запрашивать
    }

    [Fact]
    public void WidgetsConfigDefaultsAndClamp()
    {
        var c = ShellConfig.Parse("""{ "weather": { "city": "" }, "pomodoro": { "focus": 0 }, "widgets": { "enabled": ["clock"] } }""");
        Assert.Equal("Москва", c.Weather.City);
        Assert.Equal(1, c.Pomodoro.Focus);
        Assert.True(c.Widgets.Has("clock"));
        Assert.False(c.Widgets.Has("weather"));
        Assert.Equal(CalendarConfig.DefaultPrefix, c.Calendar.CredentialPrefix);
    }
}
