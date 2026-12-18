using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;

namespace RoomManagement.Application.Tests.Bookings;

/// <summary>Free slots: 30 minutes each, from the slot of the current time until the end of the day (UTC in these tests).</summary>
public class GetRoomFreeSlotsHandlerTests : BookingTestBase
{
    // The clock of the base class is at 09:00 UTC on 2 November 2026, so the day ends at midnight, 15 hours later.
    private static readonly DateTimeOffset EndOfDay = new(Start.Date.AddDays(1), TimeSpan.Zero);

    private GetRoomFreeSlotsHandler Handler(ILocalDay? localDay = null) =>
        new(Rooms, Bookings, Clock, localDay ?? new ZonedLocalDay(TimeZoneInfo.Utc));

    private async Task<DateTimeOffset[]> FreeStartsAsync(Guid roomId, ILocalDay? localDay = null)
    {
        var result = await Handler(localDay).HandleAsync(roomId, Ct);
        Assert.True(result.IsSuccess);
        return result.Value.Slots.Select(s => s.Start).ToArray();
    }

    private static DateTimeOffset At(int hour, int minute = 0) =>
        new(Start.Date.AddHours(hour).AddMinutes(minute), TimeSpan.Zero);

    [Fact]
    public async Task AnEmptyRoom_IsFreeInEverySlotUntilTheEndOfTheDay()
    {
        var room = SeedRoom();

        var result = await Handler().HandleAsync(room.Id, Ct);

        Assert.Equal(30, result.Value.Slots.Count); // 09:00 to midnight
        Assert.Equal(At(9), result.Value.Slots[0].Start);
        Assert.Equal(EndOfDay, result.Value.Slots[^1].End);
        Assert.All(result.Value.Slots, slot => Assert.Equal(TimeSpan.FromMinutes(30), slot.End - slot.Start));
        Assert.Equal(room.Id, result.Value.RoomId);
        Assert.Equal(Clock.UtcNow, result.Value.From);
        Assert.Equal(EndOfDay, result.Value.To);
    }

    [Fact]
    public async Task TheSlotThatContainsTheCurrentTime_IsTheFirstOne()
    {
        var room = SeedRoom();
        Clock.UtcNow = At(9, 10);

        var starts = await FreeStartsAsync(room.Id);

        Assert.Equal(At(9), starts[0]);
        Assert.Equal(At(9, 30), starts[1]);
    }

    [Fact]
    public async Task OnTheHalfHour_TheSlotStartsRightThen()
    {
        var room = SeedRoom();
        Clock.UtcNow = At(9, 30);

        var starts = await FreeStartsAsync(room.Id);

        Assert.Equal(At(9, 30), starts[0]);
    }

    [Fact]
    public async Task TheLastSlot_EndsAtTheEndOfTheDay_AndNoSlotIsOffered_WhenLessThanOneIsLeft()
    {
        var room = SeedRoom();
        Clock.UtcNow = At(23, 50);
        var lastOne = await FreeStartsAsync(room.Id);

        Assert.Equal([At(23, 30)], lastOne);
    }

    [Fact]
    public async Task ABooking_BlocksEverySlotThatItOverlaps_AndOnlyThose()
    {
        var room = SeedRoom();
        SeedBooking(room, SeedUser(), At(10), At(11, 15)); // 10:00, 10:30 and 11:00 overlap it

        var starts = await FreeStartsAsync(room.Id);

        Assert.DoesNotContain(At(10), starts);
        Assert.DoesNotContain(At(10, 30), starts);
        Assert.DoesNotContain(At(11), starts);
        Assert.Contains(At(9, 30), starts);
        Assert.Contains(At(11, 30), starts);
        Assert.Equal(30 - 3, starts.Length);
    }

    [Fact]
    public async Task ABookingThatDoesNotStartOnTheGrid_BlocksTheSlotItTouches()
    {
        var room = SeedRoom();
        SeedBooking(room, SeedUser(), At(10, 10), At(10, 20));

        var starts = await FreeStartsAsync(room.Id);

        Assert.DoesNotContain(At(10), starts);
        Assert.Contains(At(10, 30), starts);
    }

    [Fact]
    public async Task ABookingThatEndsExactlyWhereASlotStarts_DoesNotBlockIt()
    {
        var room = SeedRoom();
        SeedBooking(room, SeedUser(), At(10), At(10, 30));

        var starts = await FreeStartsAsync(room.Id);

        Assert.DoesNotContain(At(10), starts);
        Assert.Contains(At(10, 30), starts);
    }

    [Fact]
    public async Task ABookingThatIsRunningNow_BlocksTheCurrentSlot()
    {
        var room = SeedRoom();
        SeedBooking(room, SeedUser(), At(8, 40), At(9, 20));

        var starts = await FreeStartsAsync(room.Id);

        Assert.Equal(At(9, 30), starts[0]);
    }

    [Fact]
    public async Task ABookingThatIsOver_DoesNotMatter()
    {
        var room = SeedRoom();
        SeedBooking(room, SeedUser(), At(7), At(8));

        var starts = await FreeStartsAsync(room.Id);

        Assert.Equal(30, starts.Length);
    }

    [Fact]
    public async Task ACancelledBooking_DoesNotBlock()
    {
        var room = SeedRoom();
        SeedBooking(room, SeedUser(), At(10), At(11)).Cancel();

        var starts = await FreeStartsAsync(room.Id);

        Assert.Equal(30, starts.Length);
    }

    [Fact]
    public async Task ACheckedOutBooking_BlocksOnlyTheTimeThatWasUsed()
    {
        var room = SeedRoom();
        var booking = SeedBooking(room, SeedUser(), At(10), At(12));
        booking.CheckIn(At(10));
        booking.CheckOut(At(10, 40));

        var starts = await FreeStartsAsync(room.Id);

        Assert.DoesNotContain(At(10), starts);
        Assert.DoesNotContain(At(10, 30), starts); // the user was there until 10:40
        Assert.Contains(At(11), starts);
    }

    [Fact]
    public async Task OnlyTheBookingsOfThisRoomCount()
    {
        var room = SeedRoom("H2.301", reader: "reader-1");
        var otherRoom = SeedRoom("H2.302", reader: "reader-2");
        SeedBooking(otherRoom, SeedUser(), At(10), At(11));

        var starts = await FreeStartsAsync(room.Id);

        Assert.Equal(30, starts.Length);
    }

    [Fact]
    public async Task ARoomThatIsBookedOutForTheRestOfTheDay_HasNoFreeSlots()
    {
        var room = SeedRoom();
        SeedBooking(room, SeedUser(), At(8), EndOfDay.AddHours(1));

        var result = await Handler().HandleAsync(room.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Slots);
    }

    [Fact]
    public async Task TheDayEndsAtMidnightOfTheRoomsTimeZone_NotOfUtc()
    {
        var room = SeedRoom();
        Clock.UtcNow = new DateTimeOffset(2030, 6, 3, 12, 0, 0, TimeSpan.Zero); // 14:00 in Zurich; the day ends at 22:00 UTC

        var result = await Handler(ZonedLocalDay.FromId("Europe/Zurich")).HandleAsync(room.Id, Ct);

        Assert.Equal(20, result.Value.Slots.Count);
        Assert.Equal(new DateTimeOffset(2030, 6, 3, 22, 0, 0, TimeSpan.Zero), result.Value.To);
        Assert.Equal(result.Value.To, result.Value.Slots[^1].End);
    }

    [Fact]
    public async Task TheTimesAreReportedInUtc()
    {
        var room = SeedRoom();
        Clock.UtcNow = new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.FromHours(1)); // 09:00 UTC

        var result = await Handler().HandleAsync(room.Id, Ct);

        Assert.Equal(TimeSpan.Zero, result.Value.From.Offset);
        Assert.Equal(TimeSpan.Zero, result.Value.Slots[0].Start.Offset);
        Assert.Equal(At(9), result.Value.Slots[0].Start);
    }

    [Fact]
    public async Task AnInactiveRoom_HasNoFreeSlots()
    {
        var room = SeedRoom(active: false);

        var result = await Handler().HandleAsync(room.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Slots);
    }

    [Fact]
    public async Task UnknownRoom_ReturnsNotFound()
    {
        var result = await Handler().HandleAsync(Guid.NewGuid(), Ct);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("room_not_found", result.Error.Code);
    }
}
