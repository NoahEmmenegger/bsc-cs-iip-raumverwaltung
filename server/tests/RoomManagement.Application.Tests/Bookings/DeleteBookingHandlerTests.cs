using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Bookings;

namespace RoomManagement.Application.Tests.Bookings;

public class DeleteBookingHandlerTests : BookingTestBase
{
    private DeleteBookingHandler Handler() => new(Bookings, UnitOfWork);

    [Fact]
    public async Task ABookedBooking_IsDeleted_AndSaved()
    {
        var booking = SeedBooking(SeedRoom(), SeedUser());

        var result = await Handler().HandleAsync(booking.Id, TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(Bookings.Items);
        Assert.Equal(1, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task ADeletedBooking_IsGone_NotCancelled()
    {
        var booking = SeedBooking(SeedRoom(), SeedUser());

        await Handler().HandleAsync(booking.Id, TestActors.Admin, Ct);

        var found = await new GetBookingHandler(Bookings).HandleAsync(booking.Id, Ct);
        Assert.Equal("booking_not_found", found.Error!.Code);
    }

    [Theory]
    [InlineData(BookingStatus.Booked)]
    [InlineData(BookingStatus.CheckedIn)]
    [InlineData(BookingStatus.CheckedOut)]
    [InlineData(BookingStatus.Cancelled)]
    public async Task ABookingOfAnyStatus_CanBeDeleted(BookingStatus status)
    {
        var booking = SeedBooking(SeedRoom(), SeedUser());
        switch (status)
        {
            case BookingStatus.CheckedIn:
                booking.CheckIn(Start);
                break;
            case BookingStatus.CheckedOut:
                booking.CheckIn(Start);
                booking.CheckOut(Start.AddMinutes(30));
                break;
            case BookingStatus.Cancelled:
                booking.Cancel();
                break;
        }
        Assert.Equal(status, booking.Status);

        var result = await Handler().HandleAsync(booking.Id, TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(Bookings.Items);
    }

    [Fact]
    public async Task OtherBookings_AreLeftAlone()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var deleted = SeedBooking(room, user, Start, End);
        var kept = SeedBooking(room, user, End, End.AddHours(1));
        var otherRoom = SeedBooking(SeedRoom("H2.302", reader: "reader-2"), user, Start, End);

        await Handler().HandleAsync(deleted.Id, TestActors.Admin, Ct);

        Assert.Equal(2, Bookings.Items.Count);
        Assert.Contains(kept, Bookings.Items);
        Assert.Contains(otherRoom, Bookings.Items);
        Assert.DoesNotContain(deleted, Bookings.Items);
    }

    [Fact]
    public async Task TheTimeOfADeletedBooking_IsFreeAgain()
    {
        var room = SeedRoom();
        var booking = SeedBooking(room, SeedUser());
        var availability = new GetRoomAvailabilityHandler(Rooms, Bookings, new AvailabilityQueryValidator());
        Assert.False((await availability.HandleAsync(room.Id, new(Start, End), Ct)).Value.IsAvailable);

        await Handler().HandleAsync(booking.Id, TestActors.Admin, Ct);

        Assert.True((await availability.HandleAsync(room.Id, new(Start, End), Ct)).Value.IsAvailable);
    }

    [Fact]
    public async Task AnUnknownBooking_IsNotFound_AndNothingIsSaved()
    {
        SeedBooking(SeedRoom(), SeedUser());

        var result = await Handler().HandleAsync(Guid.NewGuid(), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("booking_not_found", result.Error.Code);
        Assert.Single(Bookings.Items);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task DeletingTwice_IsNotFoundTheSecondTime()
    {
        var booking = SeedBooking(SeedRoom(), SeedUser());
        await Handler().HandleAsync(booking.Id, TestActors.Admin, Ct);

        var again = await Handler().HandleAsync(booking.Id, TestActors.Admin, Ct);

        Assert.Equal("booking_not_found", again.Error!.Code);
    }

    [Fact]
    public async Task WhenTheBookingChangedAtTheSameMoment_TheDatabaseRefusesTheDeletion()
    {
        var booking = SeedBooking(SeedRoom(), SeedUser());
        UnitOfWork.FailWith = new DataConflictException("concurrent_update", "The data was changed by another request.");

        // The API answers this with a 409; the client may try again.
        var exception = await Assert.ThrowsAsync<DataConflictException>(() => Handler().HandleAsync(booking.Id, TestActors.Admin, Ct));

        Assert.Equal("concurrent_update", exception.Code);
    }
}
