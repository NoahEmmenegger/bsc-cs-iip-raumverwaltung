using RoomManagement.Application.Common;

namespace RoomManagement.Application.Tests.Common;

public class ZonedLocalDayTests
{
    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public void InUtc_TheDayEndsAtUtcMidnight()
    {
        var day = new ZonedLocalDay(TimeZoneInfo.Utc);

        Assert.Equal(Utc(2030, 6, 4, 0), day.EndOfDay(Utc(2030, 6, 3, 12)));
        Assert.Equal(Utc(2030, 6, 4, 0), day.EndOfDay(Utc(2030, 6, 3, 0)));
        Assert.Equal(Utc(2030, 6, 4, 0), day.EndOfDay(Utc(2030, 6, 3, 23, 59)));
    }

    [Fact]
    public void InZurichInSummer_TheDayEndsAtTwoHoursBeforeUtcMidnight()
    {
        var day = ZonedLocalDay.FromId("Europe/Zurich");

        Assert.Equal(Utc(2030, 6, 3, 22), day.EndOfDay(Utc(2030, 6, 3, 12)));
        Assert.Equal(Utc(2030, 6, 4, 22), day.EndOfDay(Utc(2030, 6, 3, 22))); // already 00:00 on the 4th in Zurich
    }

    [Fact]
    public void InZurichInWinter_TheDayEndsAtOneHourBeforeUtcMidnight()
    {
        var day = ZonedLocalDay.FromId("Europe/Zurich");

        Assert.Equal(Utc(2030, 1, 15, 23), day.EndOfDay(Utc(2030, 1, 15, 12)));
    }

    [Fact]
    public void OnTheDayTheClocksChange_TheDayIsAsLongAsItReallyIs()
    {
        var day = ZonedLocalDay.FromId("Europe/Zurich");

        // 31 March 2030: 02:00 becomes 03:00, so the day lasts 23 hours (from 23:00 UTC on the 30th to 22:00 UTC on the 31st).
        Assert.Equal(Utc(2030, 3, 31, 22), day.EndOfDay(Utc(2030, 3, 31, 0)));
        // 27 October 2030: 03:00 becomes 02:00, so the day lasts 25 hours.
        Assert.Equal(Utc(2030, 10, 27, 23), day.EndOfDay(Utc(2030, 10, 27, 0)));
    }

    [Fact]
    public void WithoutAnId_TheDefaultZoneIsUsed()
    {
        Assert.Equal(
            ZonedLocalDay.FromId(ZonedLocalDay.DefaultTimeZoneId).EndOfDay(Utc(2030, 6, 3, 12)),
            ZonedLocalDay.FromId(null).EndOfDay(Utc(2030, 6, 3, 12)));
        Assert.Equal(Utc(2030, 6, 3, 22), ZonedLocalDay.FromId("  ").EndOfDay(Utc(2030, 6, 3, 12)));
    }

    [Fact]
    public void AnUnknownZone_IsRefusedWithAMessageThatNamesTheSetting()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => ZonedLocalDay.FromId("Mars/Olympus"));

        Assert.Contains("Rooms:TimeZone", exception.Message);
        Assert.Contains("Mars/Olympus", exception.Message);
    }
}
