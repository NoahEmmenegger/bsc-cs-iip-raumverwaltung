using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

/// <summary>Deleting a booking, against the real database.</summary>
[Collection(PostgresCollection.Name)]
public class BookingDeleteTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private Task<Result> DeleteAsync(Guid bookingId) => DeleteAsAsync(bookingId, AsAdmin);

    private Task<Result> DeleteAsAsync(Guid bookingId, Actor? actor) =>
        Run<DeleteBookingHandler, Result>(h => h.HandleAsync(bookingId, actor, Ct));

    private Task<int> CountBookingsAsync() => InScope(sp => sp.GetRequiredService<AppDbContext>().Bookings.CountAsync(Ct));

    private async Task<(User User, Room Room, Booking Booking)> SeedBookingAsync()
    {
        var user = NewUser();
        var room = NewRoom();
        var booking = NewBooking(room, user);
        await SeedAsync(user, room, booking);
        return (user, room, booking);
    }

    [Fact]
    public async Task ADeletedBooking_IsGoneFromTheDatabase()
    {
        var (_, _, booking) = await SeedBookingAsync();

        var result = await DeleteAsync(booking.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, await CountBookingsAsync());
        Assert.Null(await InScope(sp => sp.GetRequiredService<IBookingRepository>().GetByIdAsync(booking.Id, Ct)));
    }

    [Fact]
    public async Task OnlyThatBookingIsDeleted()
    {
        var (user, room, booking) = await SeedBookingAsync();
        var other = NewBooking(room, user, End, End.AddHours(1));
        await SeedAsync(other);

        await DeleteAsync(booking.Id);

        var remaining = await InScope(sp => sp.GetRequiredService<AppDbContext>().Bookings.AsNoTracking().ToListAsync(Ct));
        Assert.Equal([other.Id], remaining.Select(b => b.Id));
    }

    [Fact]
    public async Task TheTimeOfADeletedBooking_CanBeBookedAgain()
    {
        var (user, room, booking) = await SeedBookingAsync();
        var overlapping = new CreateBookingRequest(user.Id, Start.AddMinutes(15), End.AddMinutes(15));
        var before = await Run<CreateBookingHandler, Result<BookingDto>>(h => h.HandleAsync(room.Id, overlapping, AsAdmin, Ct));

        await DeleteAsync(booking.Id);
        var after = await Run<CreateBookingHandler, Result<BookingDto>>(h => h.HandleAsync(room.Id, overlapping, AsAdmin, Ct));

        Assert.Equal("booking_overlap", before.Error!.Code);
        Assert.True(after.IsSuccess);
    }

    [Theory]
    [InlineData(BookingStatus.CheckedIn)]
    [InlineData(BookingStatus.CheckedOut)]
    [InlineData(BookingStatus.Cancelled)]
    public async Task ABookingThatWasUsedOrCancelled_CanBeDeletedToo(BookingStatus status)
    {
        var (_, _, booking) = await SeedBookingAsync();
        await InScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var stored = await db.Bookings.SingleAsync(Ct);
            if (status == BookingStatus.Cancelled) stored.Cancel();
            else
            {
                stored.CheckIn(Start);
                if (status == BookingStatus.CheckedOut) stored.CheckOut(Start.AddMinutes(30));
            }
            await db.SaveChangesAsync(Ct);
        });

        var result = await DeleteAsync(booking.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, await CountBookingsAsync());
    }

    [Fact]
    public async Task AnUnknownBooking_IsNotFound()
    {
        var result = await DeleteAsync(Guid.NewGuid());

        Assert.Equal("booking_not_found", result.Error!.Code);
    }

    [Fact]
    public async Task ABooking_IsDeletedByItsOwner_ButNotByAnotherMember()
    {
        var (user, _, booking) = await SeedBookingAsync();
        var stranger = NewUser("anna@example.com");
        await SeedAsync(stranger);

        var anonymous = await DeleteAsAsync(booking.Id, null);
        var asAStranger = await DeleteAsAsync(booking.Id, new Actor(stranger.Id, stranger.Role));
        Assert.Equal(1, await CountBookingsAsync());
        var asTheOwner = await DeleteAsAsync(booking.Id, new Actor(user.Id, user.Role));

        Assert.Equal("login_required", anonymous.Error!.Code);
        Assert.Equal("forbidden", asAStranger.Error!.Code);
        Assert.True(asTheOwner.IsSuccess);
        Assert.Equal(0, await CountBookingsAsync());
    }

    [Fact]
    public async Task ACheckInThatRacesWithTheDeletion_IsRefusedWithAConflict_NotWithAnError()
    {
        var (_, _, booking) = await SeedBookingAsync();

        // A check-in that loaded the booking before it was deleted.
        await using var checkIn = Provider.CreateAsyncScope();
        var loaded = await checkIn.ServiceProvider.GetRequiredService<IBookingRepository>().GetByIdAsync(booking.Id, Ct);
        loaded!.CheckIn(Start);
        await DeleteAsync(booking.Id);

        var conflict = await Assert.ThrowsAsync<DataConflictException>(
            () => checkIn.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));

        Assert.Equal("concurrent_update", conflict.Code);
        Assert.Equal(0, await CountBookingsAsync()); // the deletion stands
    }
}
