namespace RoomManagement.Application.Common;

/// <summary>Where a day ends. A day is a day of the place where the rooms are, not of UTC.</summary>
public interface ILocalDay
{
    /// <summary>The next midnight at the rooms' place after <paramref name="now"/>.</summary>
    DateTimeOffset EndOfDay(DateTimeOffset now);
}

/// <summary>The days of one time zone, with its daylight saving time.</summary>
public sealed class ZonedLocalDay(TimeZoneInfo zone) : ILocalDay
{
    public const string DefaultTimeZoneId = "Europe/Zurich";

    /// <param name="timeZoneId">
    /// An IANA time zone id such as <c>Europe/Zurich</c> (<c>Rooms:TimeZone</c> in the configuration); the default if
    /// null or blank. An unknown id is refused with a message that names the setting.
    /// </param>
    public static ZonedLocalDay FromId(string? timeZoneId)
    {
        var id = string.IsNullOrWhiteSpace(timeZoneId) ? DefaultTimeZoneId : timeZoneId.Trim();

        try
        {
            return new ZonedLocalDay(TimeZoneInfo.FindSystemTimeZoneById(id));
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new InvalidOperationException($"The time zone '{id}' (Rooms:TimeZone) is not known on this system.", exception);
        }
    }

    public DateTimeOffset EndOfDay(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var midnight = local.Date.AddDays(1);

        // A few zones skip the hour around midnight when the clocks change; the day then ends when it is over.
        while (zone.IsInvalidTime(midnight))
            midnight = midnight.AddHours(1);

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, zone), TimeSpan.Zero);
    }
}
