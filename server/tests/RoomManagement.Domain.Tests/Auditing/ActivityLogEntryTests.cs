using RoomManagement.Domain.Auditing;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Tests.Auditing;

public class ActivityLogEntryTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Create_KeepsWhatHappened_AndStoresTheTimeInUtc()
    {
        var actor = Guid.NewGuid();

        var entry = ActivityLogEntry.Create(Now, actor, "booking.cancelled", "Booking", "abc", "room 1");

        Assert.NotEqual(Guid.Empty, entry.Id);
        Assert.Equal(Now, entry.OccurredAt);
        Assert.Equal(TimeSpan.Zero, entry.OccurredAt.Offset);
        Assert.Equal(actor, entry.ActorUserId);
        Assert.Equal("booking.cancelled", entry.Action);
        Assert.Equal("Booking", entry.EntityType);
        Assert.Equal("abc", entry.EntityId);
        Assert.Equal("room 1", entry.Details);
    }

    [Fact]
    public void Create_WithoutAnActor_IsAllowed() =>
        Assert.Null(ActivityLogEntry.Create(Now, null, "booking.checked_in", "Booking", "abc").ActorUserId);

    [Fact]
    public void Create_EmptyDetails_AreNull() =>
        Assert.Null(ActivityLogEntry.Create(Now, null, "a", "Booking", "abc", "   ").Details);

    [Fact]
    public void Create_TooLongDetails_AreCutOff()
    {
        var entry = ActivityLogEntry.Create(Now, null, "a", "Booking", "abc", new string('x', 900));

        Assert.Equal(ActivityLogEntry.MaxDetailsLength, entry.Details!.Length);
    }

    [Theory]
    [InlineData("", "Booking", "abc")]
    [InlineData(" ", "Booking", "abc")]
    [InlineData("a", "", "abc")]
    [InlineData("a", "Booking", "")]
    public void Create_MissingParts_Throw(string action, string entityType, string entityId) =>
        Assert.Throws<DomainException>(() => ActivityLogEntry.Create(Now, null, action, entityType, entityId));

    [Fact]
    public void Create_TooLongAction_Throws() =>
        Assert.Throws<DomainException>(() =>
            ActivityLogEntry.Create(Now, null, new string('a', ActivityLogEntry.MaxActionLength + 1), "Booking", "abc"));
}
