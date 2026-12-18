using RoomManagement.Application.Bookings;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Bookings;

/// <summary>The optional filters of the booking lists, and the check-out data in what they return.</summary>
public class BookingFilterHandlerTests : BookingTestBase
{
    private ListRoomBookingsHandler ListByRoom() => new(Rooms, Bookings, new ListBookingsQueryValidator());

    private ListUserBookingsHandler ListByUser() => new(Users, Bookings, new ListBookingsQueryValidator());

    /// <summary>One booking of the user in each state, one after the other, in the room.</summary>
    private (Booking Booked, Booking CheckedIn, Booking Cancelled, Booking CheckedOut) SeedOneInEachState(Room room, User user)
    {
        var booked = SeedBooking(room, user, Start, Start.AddHours(1));

        var checkedIn = SeedBooking(room, user, Start.AddHours(1), Start.AddHours(2));
        checkedIn.CheckIn(Start.AddHours(1));

        var cancelled = SeedBooking(room, user, Start.AddHours(2), Start.AddHours(3));
        cancelled.Cancel();

        var checkedOut = SeedBooking(room, user, Start.AddHours(3), Start.AddHours(4));
        checkedOut.CheckIn(Start.AddHours(3));
        checkedOut.CheckOut(Start.AddHours(3).AddMinutes(30));

        return (booked, checkedIn, cancelled, checkedOut);
    }

    [Fact]
    public async Task ARoomsList_ByDefault_HasEveryStatus()
    {
        var room = SeedRoom();
        SeedOneInEachState(room, SeedUser());

        var result = await ListByRoom().HandleAsync(room.Id, new ListBookingsQuery(), Ct);

        Assert.Equal(4, result.Value.Count);
    }

    [Fact]
    public async Task ARoomsList_ActiveOnly_LeavesOutCancelledAndCheckedOutBookings()
    {
        var room = SeedRoom();
        var (booked, checkedIn, _, _) = SeedOneInEachState(room, SeedUser());

        var result = await ListByRoom().HandleAsync(room.Id, new ListBookingsQuery(ActiveOnly: true), Ct);

        Assert.Equal([booked.Id, checkedIn.Id], result.Value.Select(b => b.Id));
    }

    [Fact]
    public async Task ARoomsList_CanBeLimitedToOneUser()
    {
        var room = SeedRoom();
        var jan = SeedUser("jan@example.com");
        var anna = SeedUser("anna@example.com");
        var janBooking = SeedBooking(room, jan, Start, Start.AddHours(1));
        SeedBooking(room, anna, Start.AddHours(1), Start.AddHours(2));

        var result = await ListByRoom().HandleAsync(room.Id, new ListBookingsQuery(UserId: jan.Id), Ct);

        Assert.Equal(janBooking.Id, Assert.Single(result.Value).Id);
    }

    [Fact]
    public async Task ARoomsList_ForAUserWithoutBookings_IsEmpty()
    {
        var room = SeedRoom();
        SeedBooking(room, SeedUser("jan@example.com"), Start, Start.AddHours(1));

        var result = await ListByRoom().HandleAsync(room.Id, new ListBookingsQuery(UserId: Guid.NewGuid()), Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
    }

    [Fact]
    public async Task TheFilters_CanBeCombinedWithTheTimeWindow_AsTheTerminalDoesToFindABookingForNow()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var (_, checkedIn, _, _) = SeedOneInEachState(room, user);
        var now = Start.AddHours(1).AddMinutes(20);

        var result = await ListByRoom().HandleAsync(
            room.Id, new ListBookingsQuery(now, now.AddMinutes(10), user.Id, ActiveOnly: true), Ct);

        Assert.Equal(checkedIn.Id, Assert.Single(result.Value).Id);
    }

    [Fact]
    public async Task AUsersList_ActiveOnly_LeavesOutCancelledAndCheckedOutBookings_InEveryRoom()
    {
        var room = SeedRoom("H2.301", reader: "reader-1");
        var otherRoom = SeedRoom("H2.302", reader: "reader-2");
        var user = SeedUser();
        var (booked, checkedIn, _, _) = SeedOneInEachState(room, user);
        var elsewhere = SeedBooking(otherRoom, user, Start.AddHours(5), Start.AddHours(6));

        var result = await ListByUser().HandleAsync(user.Id, new ListBookingsQuery(ActiveOnly: true), Ct);

        Assert.Equal([booked.Id, checkedIn.Id, elsewhere.Id], result.Value.Select(b => b.Id));
    }

    [Fact]
    public async Task TheBookings_SayWhenCheckInOpens_AndWhenTheUserCheckedOut()
    {
        var room = SeedRoom();
        var (booked, _, _, checkedOut) = SeedOneInEachState(room, SeedUser());

        var result = await ListByRoom().HandleAsync(room.Id, new ListBookingsQuery(), Ct);

        var openBooking = result.Value.Single(b => b.Id == booked.Id);
        Assert.Equal(Start - Booking.CheckInLeadTime, openBooking.CheckInOpensAt);
        Assert.Null(openBooking.CheckedOutAt);

        var left = result.Value.Single(b => b.Id == checkedOut.Id);
        Assert.Equal(BookingStatus.CheckedOut, left.Status);
        Assert.Equal(Start.AddHours(3).AddMinutes(30), left.CheckedOutAt);
        Assert.Equal(left.CheckedOutAt, left.End); // the booking ended when the user left
    }
}
