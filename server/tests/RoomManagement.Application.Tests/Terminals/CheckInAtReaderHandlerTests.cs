using RoomManagement.Application.Common;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Terminals;

public class CheckInAtReaderHandlerTests : BookingTestBase
{
    private const string Reader = "reader-1";

    private CheckInAtReaderHandler Handler() =>
        new(Rooms, Users, Bookings, UnitOfWork, Clock, Tickets, new CheckInRequestValidator());

    /// <summary>The ticket that entering the PIN hands out, issued now.</summary>
    private string? TicketFor(User user, string? readerId) =>
        ReaderId.TryCreate(readerId, out var id, out _) ? Tickets.Issue(user.Id, id, Clock.UtcNow).Value : null;

    /// <summary>The user checks in; unless a ticket is given, they come with a good one.</summary>
    private Task<Result<CheckInResult>> CheckIn(
        User user, string? readerId = Reader, Guid? bookingId = null, string? ticket = null) =>
        Handler().HandleAsync(readerId, new CheckInRequest(user.Id, bookingId), ticket ?? TicketFor(user, readerId), Ct);

    private static void AssertDenied(Result<CheckInResult> result, CheckInDenialReason reason)
    {
        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Granted);
        Assert.Equal(reason, result.Value.Reason);
        Assert.Null(result.Value.BookingId);
        Assert.Null(result.Value.CheckedInAt);
    }

    private static void AssertRefusedTicket(Result<CheckInResult> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        Assert.Equal("invalid_ticket", result.Error.Code);
    }

    // ---- granted ----

    [Fact]
    public async Task BookingWithOpenWindow_IsCheckedInAndGranted()
    {
        var room = SeedRoom();
        var user = SeedUser(displayName: "Jan Walker");
        var booking = SeedBooking(room, user);
        Clock.UtcNow = Start.AddMinutes(-5);

        var result = await CheckIn(user);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Granted);
        Assert.Null(result.Value.Reason);
        Assert.Equal(room.Id, result.Value.RoomId);
        Assert.Equal(booking.Id, result.Value.BookingId);
        Assert.Equal("Jan Walker", result.Value.UserDisplayName);
        Assert.Equal(Clock.UtcNow, result.Value.CheckedInAt);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
        Assert.Equal(Clock.UtcNow, booking.CheckedInAt);
        Assert.Equal(1, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task CheckInDuringTheBooking_IsGranted()
    {
        var room = SeedRoom();
        var user = SeedUser();
        SeedBooking(room, user);
        Clock.UtcNow = Start.AddMinutes(45);

        var result = await CheckIn(user);

        Assert.True(result.Value.Granted);
    }

    [Fact]
    public async Task ReaderId_IsMatchedIgnoringCaseAndWhitespace()
    {
        var room = SeedRoom(reader: "reader-1");
        var user = SeedUser();
        SeedBooking(room, user);

        var result = await CheckIn(user, " READER-1 ");

        Assert.True(result.Value.Granted);
    }

    [Fact]
    public async Task BackToBackBookings_CheckInTheEarliestUnusedOne()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var first = SeedBooking(room, user);
        var second = SeedBooking(room, user, End, End.AddHours(1));
        Clock.UtcNow = End.AddMinutes(-5); // both windows are open

        var result = await CheckIn(user);

        Assert.Equal(first.Id, result.Value.BookingId);
        Assert.Equal(BookingStatus.CheckedIn, first.Status);
        Assert.Equal(BookingStatus.Booked, second.Status);
    }

    [Fact]
    public async Task BackToBackBookings_TheNextCheckInTakesTheNextOne_ThenItIsAlreadyCheckedIn()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var first = SeedBooking(room, user);
        var second = SeedBooking(room, user, End, End.AddHours(1));
        Clock.UtcNow = End.AddMinutes(-5);

        var firstCall = await CheckIn(user);
        var secondCall = await CheckIn(user);
        var thirdCall = await CheckIn(user);

        Assert.Equal(first.Id, firstCall.Value.BookingId);
        Assert.Equal(second.Id, secondCall.Value.BookingId);
        AssertDenied(thirdCall, CheckInDenialReason.AlreadyCheckedIn);
    }

    // ---- a booking named by the request ----

    [Fact]
    public async Task ANamedBooking_IsTheOneThatIsCheckedIn()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var first = SeedBooking(room, user);
        var second = SeedBooking(room, user, End, End.AddHours(1));
        Clock.UtcNow = End.AddMinutes(-5); // both windows are open

        var result = await CheckIn(user, bookingId: second.Id);

        Assert.Equal(second.Id, result.Value.BookingId);
        Assert.Equal(BookingStatus.CheckedIn, second.Status);
        Assert.Equal(BookingStatus.Booked, first.Status);
    }

    [Fact]
    public async Task ANamedBookingThatIsAlreadyCheckedIn_IsDeniedAsAlreadyCheckedIn()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);
        booking.CheckIn(Start);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckIn(user, bookingId: booking.Id);

        AssertDenied(result, CheckInDenialReason.AlreadyCheckedIn);
    }

    [Fact]
    public async Task ANamedBookingOfAnotherUser_IsDenied_AndStaysUntouched()
    {
        var room = SeedRoom();
        var owner = SeedUser("owner@example.com");
        var other = SeedUser("other@example.com");
        var booking = SeedBooking(room, owner);

        var result = await CheckIn(other, bookingId: booking.Id);

        AssertDenied(result, CheckInDenialReason.NoActiveBooking);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }

    [Fact]
    public async Task ANamedBookingWhoseWindowIsNotOpen_IsDenied()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);
        Clock.UtcNow = Start.AddMinutes(-11);

        var result = await CheckIn(user, bookingId: booking.Id);

        AssertDenied(result, CheckInDenialReason.NoActiveBooking);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }

    [Fact]
    public async Task ANamedBookingThatDoesNotExist_IsDeniedAsNoActiveBooking()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);

        var result = await CheckIn(user, bookingId: Guid.NewGuid());

        AssertDenied(result, CheckInDenialReason.NoActiveBooking);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }

    // ---- denied: booking ----

    [Fact]
    public async Task AlreadyCheckedInBooking_IsDeniedAsAlreadyCheckedIn()
    {
        var room = SeedRoom();
        var user = SeedUser(displayName: "Jan Walker");
        SeedBooking(room, user).CheckIn(Start);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckIn(user);

        AssertDenied(result, CheckInDenialReason.AlreadyCheckedIn);
        Assert.Equal("Jan Walker", result.Value.UserDisplayName);
        Assert.Equal(room.Id, result.Value.RoomId);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task UserWithoutAnyBooking_IsDenied_AndNothingIsCreated()
    {
        SeedRoom();
        var user = SeedUser(displayName: "Jan Walker");

        var result = await CheckIn(user);

        AssertDenied(result, CheckInDenialReason.NoActiveBooking);
        Assert.Equal("Jan Walker", result.Value.UserDisplayName);
        Assert.Empty(Bookings.Items);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Theory]
    [InlineData(-11)] // window not open yet
    [InlineData(60)] // booking is over
    public async Task CheckInOutsideTheWindow_IsDenied(int minutesFromStart)
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);
        Clock.UtcNow = Start.AddMinutes(minutesFromStart);

        var result = await CheckIn(user);

        AssertDenied(result, CheckInDenialReason.NoActiveBooking);
        Assert.Equal(BookingStatus.Booked, booking.Status);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task CancelledBooking_IsDenied()
    {
        var room = SeedRoom();
        var user = SeedUser();
        SeedBooking(room, user).Cancel();

        var result = await CheckIn(user);

        AssertDenied(result, CheckInDenialReason.NoActiveBooking);
    }

    [Fact]
    public async Task CheckedOutBooking_IsDenied()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);
        booking.CheckIn(Start);
        booking.CheckOut(Start.AddMinutes(10));
        Clock.UtcNow = Start.AddMinutes(15);

        var result = await CheckIn(user);

        AssertDenied(result, CheckInDenialReason.NoActiveBooking);
        Assert.Equal(BookingStatus.CheckedOut, booking.Status);
    }

    [Fact]
    public async Task BookingOfAnotherUser_IsDenied_AndStaysUntouched()
    {
        var room = SeedRoom();
        var owner = SeedUser("owner@example.com");
        var other = SeedUser("other@example.com");
        var booking = SeedBooking(room, owner);

        var result = await CheckIn(other);

        AssertDenied(result, CheckInDenialReason.NoActiveBooking);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }

    [Fact]
    public async Task BookingInAnotherRoom_IsDenied()
    {
        SeedRoom("H2.301", reader: Reader);
        var otherRoom = SeedRoom("H2.302", reader: "reader-2");
        var user = SeedUser();
        var booking = SeedBooking(otherRoom, user);

        var result = await CheckIn(user);

        AssertDenied(result, CheckInDenialReason.NoActiveBooking);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }

    // ---- denied: user and room ----

    [Fact]
    public async Task UnknownUser_IsDeniedAsUserUnknown()
    {
        var room = SeedRoom();
        var ghost = User.Create("ghost@example.com", "Ghost", UserRole.Member, Start); // never saved

        var result = await CheckIn(ghost);

        AssertDenied(result, CheckInDenialReason.UserUnknown);
        Assert.Equal(room.Id, result.Value.RoomId);
        Assert.Null(result.Value.UserDisplayName);
    }

    [Fact]
    public async Task InactiveUser_IsDenied_EvenWithABooking()
    {
        var room = SeedRoom();
        var user = SeedUser(displayName: "Jan Walker", active: false);
        var booking = SeedBooking(room, user);

        var result = await CheckIn(user);

        AssertDenied(result, CheckInDenialReason.UserInactive);
        Assert.Equal("Jan Walker", result.Value.UserDisplayName);
        Assert.Equal(BookingStatus.Booked, booking.Status);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task InactiveRoom_IsDenied_EvenWithABooking()
    {
        var room = SeedRoom(active: false);
        var user = SeedUser();
        var booking = SeedBooking(room, user);

        var result = await CheckIn(user);

        AssertDenied(result, CheckInDenialReason.RoomInactive);
        Assert.Equal(room.Id, result.Value.RoomId);
        Assert.Equal(BookingStatus.Booked, booking.Status);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    // ---- the ticket of the PIN entry ----

    [Fact]
    public async Task WithoutATicket_TheRequestIsRefused_AndNothingChanges()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);

        var result = await Handler().HandleAsync(Reader, new CheckInRequest(user.Id), null, Ct);

        AssertRefusedTicket(result);
        Assert.Equal(BookingStatus.Booked, booking.Status);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("123.abc")]
    public async Task ATicketThatIsNotOne_IsRefused_AndNothingChanges(string ticket)
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);

        var result = await CheckIn(user, ticket: ticket);

        AssertRefusedTicket(result);
        Assert.Equal(BookingStatus.Booked, booking.Status);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task AnExpiredTicket_IsRefused()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);
        var ticket = TicketFor(user, Reader);
        Clock.UtcNow = Clock.UtcNow + HmacTerminalTicketService.ValidFor;

        var result = await CheckIn(user, ticket: ticket);

        AssertRefusedTicket(result);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }

    [Fact]
    public async Task ATicketAtTheLastMomentBeforeItExpires_StillWorks()
    {
        var room = SeedRoom();
        var user = SeedUser();
        SeedBooking(room, user);
        var ticket = TicketFor(user, Reader);
        Clock.UtcNow = Clock.UtcNow + HmacTerminalTicketService.ValidFor - TimeSpan.FromSeconds(1);

        var result = await CheckIn(user, ticket: ticket);

        Assert.True(result.Value.Granted);
    }

    [Fact]
    public async Task ATicketOfAnotherUser_IsRefused_SoNobodyCanCheckInSomeoneElse()
    {
        var room = SeedRoom();
        var owner = SeedUser("owner@example.com");
        var intruder = SeedUser("intruder@example.com");
        var booking = SeedBooking(room, owner);

        var result = await CheckIn(owner, ticket: TicketFor(intruder, Reader));

        AssertRefusedTicket(result);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }

    [Fact]
    public async Task ATicketOfAnotherReader_IsRefused()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);

        var result = await CheckIn(user, ticket: TicketFor(user, "reader-2"));

        AssertRefusedTicket(result);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }

    [Fact]
    public async Task TheTicketIsCheckedBeforeTheReaderIsLookedUp()
    {
        var user = SeedUser();

        var result = await CheckIn(user, "reader-9", ticket: "garbage");

        AssertRefusedTicket(result); // not "reader not found": an unauthenticated caller learns nothing about readers
    }

    // ---- invalid requests ----

    [Fact]
    public async Task EmptyUserId_IsAValidationError()
    {
        SeedRoom();

        var result = await Handler().HandleAsync(Reader, new CheckInRequest(Guid.Empty), "ticket", Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(CheckInRequest.UserId), result.Error.ValidationErrors!.Keys);
    }

    [Fact]
    public async Task EmptyBookingId_IsAValidationError()
    {
        SeedRoom();
        var user = SeedUser();

        var result = await CheckIn(user, bookingId: Guid.Empty);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(CheckInRequest.BookingId), result.Error.ValidationErrors!.Keys);
    }

    // ---- unknown reader ----

    [Theory]
    [InlineData("reader-9")]
    [InlineData("not a valid id!")]
    [InlineData("")]
    [InlineData(null)]
    public async Task UnknownOrMalformedReader_ReturnsNotFound(string? readerId)
    {
        SeedRoom();
        var user = SeedUser();
        SeedBooking(Rooms.Items.Single(), user);

        var result = await Handler().HandleAsync(
            readerId, new CheckInRequest(user.Id), TicketFor(user, readerId) ?? "no-ticket", Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("reader_not_found", result.Error.Code);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }
}
