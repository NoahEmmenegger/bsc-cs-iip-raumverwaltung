namespace RoomManagement.Domain.Billing;

/// <summary>How the cost of using a room is calculated: the time that was used, charged by the hourly rate of the room.</summary>
public static class UsageCost
{
    public const string Currency = "CHF";

    /// <summary>The minutes that are charged: every minute that was begun counts. Zero for no time at all.</summary>
    public static int BilledMinutes(TimeSpan duration) =>
        duration <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(duration.TotalMinutes);

    /// <summary>
    /// <paramref name="hourlyRate"/> for the <see cref="BilledMinutes"/> of <paramref name="duration"/>, rounded to whole
    /// rappen (half a rappen up). A room without a rate costs nothing.
    /// </summary>
    public static decimal Calculate(decimal hourlyRate, TimeSpan duration) =>
        hourlyRate <= 0
            ? 0m
            : decimal.Round(hourlyRate * BilledMinutes(duration) / 60m, 2, MidpointRounding.AwayFromZero);
}
