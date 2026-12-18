using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Infrastructure.Tests;

/// <summary>Check-out in the database: what is stored, what the queries find, and the slot that it frees.</summary>
[Collection(PostgresCollection.Name)]
public class BookingCheckOutRepositoryTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private readonly Room _room = NewRoom("H2.301", reader: "reader-1");
    private readonly Room _otherRoom = NewRoom("H2.302", reader: "reader-2");
    private readonly User _user = NewUser("jan@example.com");
    private readonly User _otherUser = NewUser("anna@example.com", "Anna");

    private Task SeedRoomsAndUsersAsync() => SeedAsync(_room, _otherRoom, _user, _otherUser);

    private Task<Booking?> GetAsync(Guid id) =>
        InScope(sp => sp.GetRequiredService<IBookingRepository>().GetByIdAsync(id, Ct));

    private Task AddAsync(Booking booking) => InScope(async sp =>
    {
        sp.GetRequiredService<IBookingRepository>().Add(booking);
        await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    });

    private Task<Booking?> FindCheckedIn(Guid roomId, Guid userId, DateTimeOffset now) =>
        InScope(sp => sp.GetRequiredService<IBookingRepository>().FindCheckedInAsync(roomId, userId, now, Ct));

    private Task<IReadOnlyList<Booking>> ListByRoom(Guid roomId, Guid? userId = null, bool activeOnly = false) =>
        InScope(sp => sp.GetRequiredService<IBookingRepository>().ListByRoomAsync(roomId, null, null, userId, activeOnly, Ct));

    /// <summary>Checks the booking out the way the handler does: load it, change it, save.</summary>
    private Task CheckOutAsync(Guid bookingId, DateTimeOffset now) => InScope(async sp =>
    {
        var booking = await sp.GetRequiredService<IBookingRepository>().GetByIdAsync(bookingId, Ct);
        booking!.CheckOut(now);
        await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    });

    private static Booking CheckedIn(Room room, User user, DateTimeOffset start, DateTimeOffset end, DateTimeOffset? at = null)
    {
        var booking = NewBooking(room, user, start, end);
        booking.CheckIn(at ?? start);
        return booking;
    }

    // ---- what is stored ----

    [Fact]
    public async Task CheckOut_IsStored_WithTheStatusTheCutEndAndTheTime()
    {
        await SeedRoomsAndUsersAsync();
        var booking = CheckedIn(_room, _user, Start, End);
        await AddAsync(booking);

        await CheckOutAsync(booking.Id, Start.AddMinutes(20));

        var loaded = await GetAsync(booking.Id);
        Assert.Equal(BookingStatus.CheckedOut, loaded!.Status);
        Assert.Equal(Start.AddMinutes(20), loaded.End);
        Assert.Equal(Start.AddMinutes(20), loaded.CheckedOutAt);
        Assert.Equal(Start, loaded.CheckedInAt);
        Assert.Equal(TimeSpan.Zero, loaded.CheckedOutAt!.Value.Offset);
    }

    [Fact]
    public async Task ABookingThatWasNeverCheckedOut_HasNoCheckOutTime()
    {
        await SeedRoomsAndUsersAsync();
        var booking = NewBooking(_room, _user);
        await AddAsync(booking);

        Assert.Null((await GetAsync(booking.Id))!.CheckedOutAt);
    }

    [Fact]
    public async Task AnEarlyCheckOut_CancelsTheBooking()
    {
        await SeedRoomsAndUsersAsync();
        var booking = CheckedIn(_room, _user, Start, End, at: Start.AddMinutes(-5));
        await AddAsync(booking);

        await CheckOutAsync(booking.Id, Start.AddMinutes(-3));

        var loaded = await GetAsync(booking.Id);
        Assert.Equal(BookingStatus.Cancelled, loaded!.Status);
        Assert.Equal(End, loaded.End);
        Assert.Equal(Start.AddMinutes(-3), loaded.CheckedOutAt);
    }

    // ---- the slot that check-out frees ----

    [Fact]
    public async Task CheckOut_FreesTheRestOfTheSlot_ForAnotherBooking()
    {
        await SeedRoomsAndUsersAsync();
        var running = CheckedIn(_room, _user, Start, End);
        await AddAsync(running);
        var rest = NewBooking(_room, _otherUser, Start.AddMinutes(20), End);

        var before = await Assert.ThrowsAsync<DataConflictException>(() => AddAsync(rest));
        await CheckOutAsync(running.Id, Start.AddMinutes(20));
        await AddAsync(NewBooking(_room, _otherUser, Start.AddMinutes(20), End));

        Assert.Equal("booking_overlap", before.Code);
        Assert.Equal(2, (await ListByRoom(_room.Id)).Count);
    }

    [Fact]
    public async Task TheTimeThatWasUsed_StaysOccupied()
    {
        await SeedRoomsAndUsersAsync();
        var running = CheckedIn(_room, _user, Start, End);
        await AddAsync(running);
        await CheckOutAsync(running.Id, Start.AddMinutes(20));

        var exception = await Assert.ThrowsAsync<DataConflictException>(
            () => AddAsync(NewBooking(_room, _otherUser, Start.AddMinutes(10), Start.AddMinutes(30))));

        Assert.Equal("booking_overlap", exception.Code);
    }

    [Fact]
    public async Task AnEarlyCheckOut_FreesTheWholeSlot()
    {
        await SeedRoomsAndUsersAsync();
        var booking = CheckedIn(_room, _user, Start, End, at: Start.AddMinutes(-5));
        await AddAsync(booking);
        await CheckOutAsync(booking.Id, Start.AddMinutes(-3));

        await AddAsync(NewBooking(_room, _otherUser, Start, End));

        Assert.Equal(2, (await ListByRoom(_room.Id)).Count);
    }

    // ---- finding the booking that is checked in ----

    [Fact]
    public async Task FindCheckedIn_FindsTheUsersBookingThatIsNotOver()
    {
        await SeedRoomsAndUsersAsync();
        var booking = CheckedIn(_room, _user, Start, End);
        await AddAsync(booking);

        var found = await FindCheckedIn(_room.Id, _user.Id, Start.AddMinutes(20));

        Assert.Equal(booking.Id, found!.Id);
    }

    [Fact]
    public async Task FindCheckedIn_IgnoresABookingThatIsOver_EvenIfItWasNeverCheckedOut()
    {
        await SeedRoomsAndUsersAsync();
        await AddAsync(CheckedIn(_room, _user, Start, End));

        Assert.Null(await FindCheckedIn(_room.Id, _user.Id, End)); // End > now is false at the moment it ends
        Assert.Null(await FindCheckedIn(_room.Id, _user.Id, End.AddHours(5)));
    }

    [Fact]
    public async Task FindCheckedIn_IgnoresOtherUsersOtherRoomsAndBookingsInOtherStates()
    {
        await SeedRoomsAndUsersAsync();
        await AddAsync(CheckedIn(_room, _otherUser, Start, End)); // another user
        await AddAsync(CheckedIn(_otherRoom, _user, Start, End)); // another room
        var checkedOut = CheckedIn(_room, _user, Start.AddHours(2), Start.AddHours(3));
        await AddAsync(checkedOut);
        await CheckOutAsync(checkedOut.Id, Start.AddHours(2).AddMinutes(10));
        await AddAsync(NewBooking(_room, _user, Start.AddHours(4), Start.AddHours(5))); // only booked

        Assert.Null(await FindCheckedIn(_room.Id, _user.Id, Start.AddMinutes(20)));
        Assert.Null(await FindCheckedIn(_room.Id, _user.Id, Start.AddHours(2).AddMinutes(5)));
        Assert.Null(await FindCheckedIn(_room.Id, _user.Id, Start.AddHours(4).AddMinutes(5)));
    }

    [Fact]
    public async Task FindCheckedIn_PicksTheEarliest_WhenBackToBackBookingsAreBothCheckedIn()
    {
        await SeedRoomsAndUsersAsync();
        var first = CheckedIn(_room, _user, Start, End);
        var second = CheckedIn(_room, _user, End, End.AddHours(1), at: End.AddMinutes(-5));
        await AddAsync(first);
        await AddAsync(second);

        var found = await FindCheckedIn(_room.Id, _user.Id, End.AddMinutes(-3));

        Assert.Equal(first.Id, found!.Id);
    }

    [Fact]
    public async Task FindCheckedIn_ReturnsATrackedBooking_SoChangesToItAreSaved()
    {
        await SeedRoomsAndUsersAsync();
        var booking = CheckedIn(_room, _user, Start, End);
        await AddAsync(booking);

        await InScope(async sp =>
        {
            var found = await sp.GetRequiredService<IBookingRepository>()
                .FindCheckedInAsync(_room.Id, _user.Id, Start.AddMinutes(20), Ct);
            found!.CheckOut(Start.AddMinutes(20));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        Assert.Equal(BookingStatus.CheckedOut, (await GetAsync(booking.Id))!.Status);
    }

    [Fact]
    public async Task ListWithOpenCheckInWindow_LeavesOutCheckedOutBookings()
    {
        await SeedRoomsAndUsersAsync();
        var booking = CheckedIn(_room, _user, Start, End);
        await AddAsync(booking);
        await CheckOutAsync(booking.Id, Start.AddMinutes(10)); // its end is now Start + 10 minutes

        var candidates = await InScope(sp => sp.GetRequiredService<IBookingRepository>()
            .ListWithOpenCheckInWindowAsync(_room.Id, _user.Id, Start.AddMinutes(5), Ct));

        Assert.Empty(candidates);
    }

    // ---- the filters of the lists ----

    [Fact]
    public async Task ListByRoom_CanBeLimitedToOneUser()
    {
        await SeedRoomsAndUsersAsync();
        var mine = NewBooking(_room, _user, Start, Start.AddHours(1));
        await AddAsync(mine);
        await AddAsync(NewBooking(_room, _otherUser, Start.AddHours(1), Start.AddHours(2)));

        var result = await ListByRoom(_room.Id, userId: _user.Id);

        Assert.Equal(mine.Id, Assert.Single(result).Id);
    }

    [Fact]
    public async Task ListByRoomAndByUser_ActiveOnly_LeaveOutCancelledAndCheckedOutBookings()
    {
        await SeedRoomsAndUsersAsync();
        var booked = NewBooking(_room, _user, Start, Start.AddHours(1));
        var checkedIn = CheckedIn(_room, _user, Start.AddHours(1), Start.AddHours(2));
        var cancelled = NewBooking(_room, _user, Start.AddHours(2), Start.AddHours(3));
        cancelled.Cancel();
        var checkedOut = CheckedIn(_room, _user, Start.AddHours(3), Start.AddHours(4));
        foreach (var booking in new[] { booked, checkedIn, cancelled, checkedOut })
            await AddAsync(booking);
        await CheckOutAsync(checkedOut.Id, Start.AddHours(3).AddMinutes(30));

        var all = await ListByRoom(_room.Id);
        var activeInRoom = await ListByRoom(_room.Id, activeOnly: true);
        var activeOfUser = await InScope(sp => sp.GetRequiredService<IBookingRepository>()
            .ListByUserAsync(_user.Id, null, null, true, Ct));

        Assert.Equal(4, all.Count);
        Assert.Equal([booked.Id, checkedIn.Id], activeInRoom.Select(b => b.Id));
        Assert.Equal([booked.Id, checkedIn.Id], activeOfUser.Select(b => b.Id));
    }
}
