using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;

namespace RoomManagement.Application.Tests.Bookings;

public class ListBookingsHandlerTests : BookingTestBase
{
    private ListBookingsHandler Handler() => new(Bookings, new ListBookingsQueryValidator());

    [Fact]
    public async Task ListsTheBookingsOfAllRoomsAndUsers_ByStart()
    {
        var later = SeedBooking(SeedRoom(), SeedUser(), End, End.AddHours(1));
        var earlier = SeedBooking(SeedRoom("H2.302", reader: "reader-2"), SeedUser("anna@example.com"));

        var result = await Handler().HandleAsync(null, new ListBookingsQuery(), Ct);

        Assert.Equal([earlier.Id, later.Id], result.Value.Select(b => b.Id));
    }

    [Fact]
    public async Task CanBeNarrowedByRoomUserTimeAndStatus()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var wanted = SeedBooking(room, user);
        SeedBooking(room, user, End, End.AddHours(1)); // after the window
        SeedBooking(room, SeedUser("anna@example.com")); // another user
        SeedBooking(SeedRoom("H2.302", reader: "reader-2"), user); // another room
        SeedBooking(room, user).Cancel(); // not active

        var result = await Handler().HandleAsync(
            room.Id, new ListBookingsQuery(Start, End, user.Id, ActiveOnly: true), Ct);

        Assert.Equal(wanted.Id, Assert.Single(result.Value).Id);
    }

    [Fact]
    public async Task AnEmptyTimeWindow_IsAValidationError()
    {
        var result = await Handler().HandleAsync(null, new ListBookingsQuery(End, Start), Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }
}
