using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Scans;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Users;

namespace RoomManagement.Infrastructure.Tests;

/// <summary>
/// The lanes of the terminal flow with the application handlers wired to the real repositories and database, one handler
/// call per "request": scan the card, enter the PIN, then check in or out.
/// </summary>
[Collection(PostgresCollection.Name)]
public class CardScanFlowTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private const string Reader = "reader-h2-301";
    private const string Card = "04a2245b";
    private const string Pin = "1234";

    private static string PinHash(string card = Card, string pin = Pin) => TestPin.Hash(card, pin);

    /// <summary>
    /// A user holding <paramref name="card"/> (none if null) with a PIN for it (unless <paramref name="withPin"/> is
    /// false), and a room whose reader is <see cref="Reader"/>.
    /// </summary>
    private async Task<(UserDto User, RoomDto Room)> CreateUserAndRoomWithReaderAsync(string? card = Card, bool withPin = true)
    {
        var user = await CreateUserAsync("jan@example.com", "Jan Walker", card, withPin);
        var room = (await Run<CreateRoomHandler, Result<RoomDto>>(
            h => h.HandleAsync(new("H2.301", "Campus Rotkreuz", 3, 24), Ct))).Value;
        var assigned = await Run<AssignReaderHandler, Result>(h => h.HandleAsync(room.Id, new(Reader), Ct));
        Assert.True(assigned.IsSuccess);

        return (user, room);
    }

    private async Task<UserDto> CreateUserAsync(string email, string displayName, string? card, bool withPin = true)
    {
        var user = (await Run<CreateUserHandler, Result<UserDto>>(
            h => h.HandleAsync(new(email, displayName, UserRole.Member, card), Ct))).Value;

        if (card is not null && withPin)
        {
            var defined = await Run<SetPinHandler, Result>(h => h.HandleAsync(user.Id, new(PinHash(card)), AsAdmin, Ct));
            Assert.True(defined.IsSuccess);
        }

        return user;
    }

    private Task<Result<BookingDto>> BookAsync(RoomDto room, UserDto user, DateTimeOffset start, DateTimeOffset end) =>
        Run<CreateBookingHandler, Result<BookingDto>>(h => h.HandleAsync(room.Id, new(user.Id, start, end), AsAdmin, Ct));

    private Task<Result<BookingDto>> GetBookingAsync(Guid id) =>
        Run<GetBookingHandler, Result<BookingDto>>(h => h.HandleAsync(id, Ct));

    // ---- the calls of the terminal ----

    private Task<Result<CardScanResult>> ScanAsync(string cardId = Card, string reader = Reader) =>
        Run<ProcessCardScanHandler, Result<CardScanResult>>(h => h.HandleAsync(reader, new(cardId), Ct));

    private Task<Result<PinAuthResult>> AuthenticateAsync(string? pinHash = null, string cardId = Card, string reader = Reader) =>
        Run<AuthenticatePinHandler, Result<PinAuthResult>>(
            h => h.HandleAsync(reader, new(cardId, pinHash ?? PinHash(cardId)), Ct));

    /// <summary>The user enters the right PIN; the answer must be a grant.</summary>
    private async Task<PinAuthResult> EnterPinAsync(string cardId = Card)
    {
        var result = await AuthenticateAsync(cardId: cardId);
        Assert.True(result.Value.Granted);
        return result.Value;
    }

    private Task<Result<CheckInResult>> CheckInAsync(Guid userId, string? ticket, Guid? bookingId = null) =>
        Run<CheckInAtReaderHandler, Result<CheckInResult>>(
            h => h.HandleAsync(Reader, new CheckInRequest(userId, bookingId), ticket, Ct));

    private Task<Result<CheckOutResult>> CheckOutAsync(Guid userId, string? ticket) =>
        Run<CheckOutAtReaderHandler, Result<CheckOutResult>>(
            h => h.HandleAsync(Reader, new CheckOutRequest(userId), ticket, Ct));

    private Task<Result<IReadOnlyList<BookingDto>>> BookingsOfAsync(
        RoomDto room, Guid userId, DateTimeOffset from, DateTimeOffset to) =>
        Run<ListRoomBookingsHandler, Result<IReadOnlyList<BookingDto>>>(
            h => h.HandleAsync(room.Id, new ListBookingsQuery(from, to, userId, ActiveOnly: true), Ct));

    /// <summary>The free 30-minute slots from now until the end of the day. How many there are depends on the time of day.</summary>
    private Task<Result<RoomFreeSlotsDto>> FreeSlotsAsync(RoomDto room) =>
        Run<GetRoomFreeSlotsHandler, Result<RoomFreeSlotsDto>>(h => h.HandleAsync(room.Id, Ct));

    private static bool Overlaps(FreeSlotDto slot, DateTimeOffset start, DateTimeOffset end) =>
        slot.Start < end && start < slot.End;

    // ---- lane: registration ----

    [Fact]
    public async Task Registration_ACardIsKnownOnceItIsAssigned_AndNeedsAPinBeforeItIsAccepted()
    {
        var (user, _) = await CreateUserAndRoomWithReaderAsync(card: null);

        var unknown = await ScanAsync();
        var assigned = await Run<AssignCardHandler, Result>(h => h.HandleAsync(user.Id, new(Card), AsAdmin, Ct));
        var withoutPin = await ScanAsync();
        var defined = await Run<SetPinHandler, Result>(h => h.HandleAsync(user.Id, new(PinHash()), AsAdmin, Ct));
        var accepted = await ScanAsync();

        Assert.Equal(ScanDenialReason.UserUnknown, unknown.Value.Reason);
        Assert.True(assigned.IsSuccess);
        Assert.Equal(ScanDenialReason.PinNotSet, withoutPin.Value.Reason);
        Assert.True(defined.IsSuccess);
        Assert.True(accepted.Value.Granted);
    }

    [Fact]
    public async Task ChangingTheCard_RemovesThePin_SoTheTerminalAsksForANewOne()
    {
        var (user, _) = await CreateUserAndRoomWithReaderAsync();
        Assert.True((await ScanAsync()).Value.Granted);

        await Run<AssignCardHandler, Result>(h => h.HandleAsync(user.Id, new("77ff0011"), AsAdmin, Ct));

        Assert.Equal(ScanDenialReason.UserUnknown, (await ScanAsync(Card)).Value.Reason);
        Assert.Equal(ScanDenialReason.PinNotSet, (await ScanAsync("77ff0011")).Value.Reason);
        await Run<SetPinHandler, Result>(h => h.HandleAsync(user.Id, new(PinHash("77ff0011")), AsAdmin, Ct));
        Assert.True((await ScanAsync("77ff0011")).Value.Granted);
    }

    // ---- lane: terminal booking ----

    [Fact]
    public async Task TerminalBooking_WithABooking_ScanPinCheckIn()
    {
        var (user, room) = await CreateUserAndRoomWithReaderAsync();
        var now = DateTimeOffset.UtcNow;
        var booking = (await BookAsync(room, user, now.AddMinutes(5), now.AddMinutes(65))).Value;

        var scan = await ScanAsync();
        var pin = await EnterPinAsync();
        var found = await BookingsOfAsync(room, user.Id, now, now.AddMinutes(10));
        var checkIn = await CheckInAsync(user.Id, pin.Ticket);
        var again = await CheckInAsync(user.Id, pin.Ticket);
        var stored = await GetBookingAsync(booking.Id);

        Assert.True(scan.Value.Granted);
        Assert.Equal(user.Id, pin.UserId);
        Assert.Equal(booking.Id, Assert.Single(found.Value).Id);
        Assert.True(checkIn.Value.Granted);
        Assert.Equal(booking.Id, checkIn.Value.BookingId);
        Assert.Equal("Jan Walker", checkIn.Value.UserDisplayName);
        Assert.Equal(CheckInDenialReason.AlreadyCheckedIn, again.Value.Reason);
        Assert.Equal(BookingStatus.CheckedIn, stored.Value.Status);
        Assert.NotNull(stored.Value.CheckedInAt);
    }

    [Fact]
    public async Task TerminalBooking_WithoutABooking_ShowsFreeTimes_BooksOne_AndChecksIn()
    {
        var (user, room) = await CreateUserAndRoomWithReaderAsync();
        var now = DateTimeOffset.UtcNow;

        await ScanAsync();
        var pin = await EnterPinAsync();
        var existing = await BookingsOfAsync(room, user.Id, now, now.AddMinutes(10));
        var before = await FreeSlotsAsync(room);
        var booked = await BookAsync(room, user, now, now.AddMinutes(30));
        var checkIn = await CheckInAsync(user.Id, pin.Ticket, booked.Value.Id);
        var after = await FreeSlotsAsync(room);

        Assert.Empty(existing.Value);
        Assert.All(before.Value.Slots, slot => Assert.Equal(TimeSpan.FromMinutes(30), slot.End - slot.Start));
        Assert.True(booked.IsSuccess);
        Assert.True(checkIn.Value.Granted);
        Assert.Equal(booked.Value.Id, checkIn.Value.BookingId);
        // The booked half hour is gone from the slots; all other slots are still there (so this holds at any time of day).
        var bookedStart = booked.Value.Start;
        var bookedEnd = booked.Value.End;
        Assert.DoesNotContain(after.Value.Slots, slot => Overlaps(slot, bookedStart, bookedEnd));
        Assert.Equal(
            before.Value.Slots.Where(slot => !Overlaps(slot, bookedStart, bookedEnd)).Select(slot => slot.Start),
            after.Value.Slots.Select(slot => slot.Start));
    }

    [Fact]
    public async Task TheTicketOfAnotherUser_CannotCheckAnyoneIn()
    {
        var (jan, room) = await CreateUserAndRoomWithReaderAsync();
        await CreateUserAsync("anna@example.com", "Anna", "77ff0011");
        var now = DateTimeOffset.UtcNow;
        var booking = (await BookAsync(room, jan, now.AddMinutes(5), now.AddMinutes(65))).Value;
        var annasTicket = (await EnterPinAsync("77ff0011")).Ticket;

        var result = await CheckInAsync(jan.Id, annasTicket);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        Assert.Equal("invalid_ticket", result.Error.Code);
        Assert.Equal(BookingStatus.Booked, (await GetBookingAsync(booking.Id)).Value.Status);
    }

    // ---- lane: check-out ----

    [Fact]
    public async Task CheckOut_EndsTheBooking_AndTheRoomIsFreeForSomeoneElse()
    {
        var (user, room) = await CreateUserAndRoomWithReaderAsync();
        var anna = await CreateUserAsync("anna@example.com", "Anna", "77ff0011");
        var now = DateTimeOffset.UtcNow;
        var booking = (await BookAsync(room, user, now.AddMinutes(-5), now.AddMinutes(55))).Value;
        var arrival = await EnterPinAsync();
        await CheckInAsync(user.Id, arrival.Ticket);

        await ScanAsync();
        var leaving = await EnterPinAsync();
        var freeBefore = await FreeSlotsAsync(room);
        var checkOut = await CheckOutAsync(user.Id, leaving.Ticket);
        var freeAfter = await FreeSlotsAsync(room);
        var stored = (await GetBookingAsync(booking.Id)).Value;
        var restBooked = await BookAsync(room, anna, checkOut.Value.CheckedOutAt!.Value, now.AddMinutes(55));

        Assert.Null(arrival.CheckedInBookingId); // arriving: nothing to check out yet
        Assert.Equal(booking.Id, leaving.CheckedInBookingId); // leaving: the terminal can offer check-out
        Assert.True(checkOut.Value.Granted);
        Assert.Equal(booking.Id, checkOut.Value.BookingId);
        Assert.Equal(BookingStatus.CheckedOut, stored.Status);
        Assert.Equal(checkOut.Value.CheckedOutAt!.Value, stored.End, TimeSpan.FromMilliseconds(1));
        Assert.Equal(stored.End, stored.CheckedOutAt!.Value);
        // Before leaving, the whole booking blocks its slots; afterwards only the time that was used does (at any time of day).
        Assert.DoesNotContain(freeBefore.Value.Slots, slot => Overlaps(slot, booking.Start, booking.End));
        Assert.DoesNotContain(freeAfter.Value.Slots, slot => Overlaps(slot, stored.Start, stored.End));
        Assert.True(freeAfter.Value.Slots.Count >= freeBefore.Value.Slots.Count);        Assert.True(restBooked.IsSuccess);
    }

    [Fact]
    public async Task CheckOut_ThenCheckingOutAgain_IsDeniedAsNotCheckedIn()
    {
        var (user, room) = await CreateUserAndRoomWithReaderAsync();
        var now = DateTimeOffset.UtcNow;
        await BookAsync(room, user, now.AddMinutes(-5), now.AddMinutes(55));
        var pin = await EnterPinAsync();
        await CheckInAsync(user.Id, pin.Ticket);
        await CheckOutAsync(user.Id, pin.Ticket);

        var again = await CheckOutAsync(user.Id, pin.Ticket);

        Assert.Equal(CheckOutDenialReason.NotCheckedIn, again.Value.Reason);
    }

    // ---- readers and the rest of the domain ----

    [Fact]
    public async Task ScanAtAnUnknownReader_IsNotFound()
    {
        await CreateUserAndRoomWithReaderAsync();

        var scan = await ScanAsync(reader: "reader-unknown");

        Assert.Equal(ErrorType.NotFound, scan.Error!.Type);
    }

    [Fact]
    public async Task ReaderLookup_FindsTheRoom_AndStopsFindingItOnceTheReaderIsRemoved()
    {
        var (_, room) = await CreateUserAndRoomWithReaderAsync();

        var found = await Run<GetRoomByReaderHandler, Result<RoomDto>>(h => h.HandleAsync(" READER-H2-301", Ct));
        await Run<RemoveReaderHandler, Result>(h => h.HandleAsync(room.Id, Ct));
        var afterRemoval = await Run<GetRoomByReaderHandler, Result<RoomDto>>(h => h.HandleAsync(Reader, Ct));

        Assert.Equal(room.Id, found.Value.Id);
        Assert.Equal(ErrorType.NotFound, afterRemoval.Error!.Type);
    }

    [Fact]
    public async Task OverlappingBooking_IsRejectedByTheHandler()
    {
        var (user, room) = await CreateUserAndRoomWithReaderAsync();
        var now = DateTimeOffset.UtcNow;
        await BookAsync(room, user, now.AddHours(1), now.AddHours(2));

        var overlapping = await BookAsync(room, user, now.AddMinutes(90), now.AddMinutes(150));
        var backToBack = await BookAsync(room, user, now.AddHours(2), now.AddHours(3));

        Assert.Equal("booking_overlap", overlapping.Error!.Code);
        Assert.True(backToBack.IsSuccess);
    }

    [Fact]
    public async Task Availability_ReflectsExistingBookings()
    {
        var (user, room) = await CreateUserAndRoomWithReaderAsync();
        var now = DateTimeOffset.UtcNow;
        await BookAsync(room, user, now.AddHours(1), now.AddHours(2));

        var busy = await Run<GetRoomAvailabilityHandler, Result<RoomAvailabilityDto>>(
            h => h.HandleAsync(room.Id, new(now.AddMinutes(90), now.AddMinutes(150)), Ct));
        var free = await Run<GetRoomAvailabilityHandler, Result<RoomAvailabilityDto>>(
            h => h.HandleAsync(room.Id, new(now.AddHours(2), now.AddHours(3)), Ct));

        Assert.False(busy.Value.IsAvailable);
        Assert.True(free.Value.IsAvailable);
    }

    [Fact]
    public async Task EveryHandler_CanBeResolvedFromTheRealContainer()
    {
        var handlerTypes = typeof(Application.DependencyInjection).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.Name.EndsWith("Handler", StringComparison.Ordinal))
            .ToList();

        await InScope(sp =>
        {
            Assert.NotEmpty(handlerTypes);
            Assert.All(handlerTypes, type => Assert.NotNull(sp.GetRequiredService(type)));
            return Task.CompletedTask;
        });
    }
}
