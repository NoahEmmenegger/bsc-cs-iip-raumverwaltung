using RoomManagement.Application.Common;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Terminals;

public class CheckOutAtReaderHandlerTests : BookingTestBase
{
    private const string Reader = "reader-1";

    private CheckOutAtReaderHandler Handler() =>
        new(Rooms, Users, Bookings, UnitOfWork, Clock, Tickets, new CheckOutRequestValidator());

    /// <summary>The ticket that entering the PIN hands out, issued now.</summary>
    private string? TicketFor(User user, string? readerId) =>
        ReaderId.TryCreate(readerId, out var id, out _) ? Tickets.Issue(user.Id, id, Clock.UtcNow).Value : null;

    /// <summary>The user checks out; unless a ticket is given, they come with a good one.</summary>
    private Task<Result<CheckOutResult>> CheckOut(User user, string? readerId = Reader, string? ticket = null) =>
        Handler().HandleAsync(readerId, new CheckOutRequest(user.Id), ticket ?? TicketFor(user, readerId), Ct);

    /// <summary>A booking whose user checked in when it began.</summary>
    private Booking SeedCheckedIn(Room room, User user, DateTimeOffset? start = null, DateTimeOffset? end = null)
    {
        var booking = SeedBooking(room, user, start, end);
        booking.CheckIn(booking.Start);
        return booking;
    }

    private static void AssertDenied(Result<CheckOutResult> result, CheckOutDenialReason reason)
    {
        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Granted);
        Assert.Equal(reason, result.Value.Reason);
        Assert.Null(result.Value.BookingId);
        Assert.Null(result.Value.CheckedOutAt);
    }

    private static void AssertRefusedTicket(Result<CheckOutResult> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        Assert.Equal("invalid_ticket", result.Error.Code);
    }

    // ---- granted ----

    [Fact]
    public async Task ARunningBooking_EndsNow_AndTheRestOfItsTimeIsFree()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedCheckedIn(room, user);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckOut(user);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Granted);
        Assert.Null(result.Value.Reason);
        Assert.Equal(room.Id, result.Value.RoomId);
        Assert.Equal(booking.Id, result.Value.BookingId);
        Assert.Equal(Clock.UtcNow, result.Value.CheckedOutAt);
        Assert.Equal(BookingStatus.CheckedOut, booking.Status);
        Assert.Equal(Clock.UtcNow, booking.End);
        Assert.Equal(1, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task ABookingCheckedInEarlyAndLeftBeforeItBegan_IsCancelled()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);
        booking.CheckIn(Start.AddMinutes(-5));
        Clock.UtcNow = Start.AddMinutes(-3);

        var result = await CheckOut(user);

        Assert.True(result.Value.Granted);
        Assert.Equal(booking.Id, result.Value.BookingId);
        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.Equal(End, booking.End);
    }

    [Fact]
    public async Task WithBackToBackBookings_TheRunningOneEnds_AndTheNextStaysCheckedIn()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var first = SeedCheckedIn(room, user);
        var second = SeedBooking(room, user, End, End.AddHours(1));
        second.CheckIn(End.AddMinutes(-5));
        Clock.UtcNow = End.AddMinutes(-3);

        var result = await CheckOut(user);

        Assert.Equal(first.Id, result.Value.BookingId);
        Assert.Equal(BookingStatus.CheckedOut, first.Status);
        Assert.Equal(Clock.UtcNow, first.End);
        Assert.Equal(BookingStatus.CheckedIn, second.Status);
    }

    [Fact]
    public async Task ACheckedInBookingOfAnEarlierDay_IsLeftAlone()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var stale = SeedCheckedIn(room, user, Start.AddDays(-1), Start.AddDays(-1).AddHours(1)); // never checked out
        var today = SeedCheckedIn(room, user);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckOut(user);

        Assert.Equal(today.Id, result.Value.BookingId);
        Assert.Equal(BookingStatus.CheckedIn, stale.Status);
        Assert.Null(stale.CheckedOutAt);
    }

    [Fact]
    public async Task ReaderId_IsMatchedIgnoringCaseAndWhitespace()
    {
        var room = SeedRoom(reader: "reader-1");
        var user = SeedUser();
        SeedCheckedIn(room, user);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckOut(user, " READER-1 ");

        Assert.True(result.Value.Granted);
    }

    [Fact]
    public async Task LeavingIsNotHeldUpByAnInactiveUserOrRoom()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedCheckedIn(room, user);
        user.Deactivate();
        room.Deactivate();
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckOut(user);

        Assert.True(result.Value.Granted);
        Assert.Equal(BookingStatus.CheckedOut, booking.Status);
    }

    // ---- denied ----

    [Fact]
    public async Task UserWithoutAnyBooking_IsDeniedAsNotCheckedIn()
    {
        var room = SeedRoom();
        var user = SeedUser();

        var result = await CheckOut(user);

        AssertDenied(result, CheckOutDenialReason.NotCheckedIn);
        Assert.Equal(room.Id, result.Value.RoomId);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task ABookingThatWasNeverCheckedIn_IsDeniedAsNotCheckedIn_AndStaysBooked()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedBooking(room, user);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckOut(user);

        AssertDenied(result, CheckOutDenialReason.NotCheckedIn);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }

    [Fact]
    public async Task AfterTheBookingEnded_TheUserIsNoLongerCheckedIn()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedCheckedIn(room, user);
        Clock.UtcNow = End.AddMinutes(5);

        var result = await CheckOut(user);

        AssertDenied(result, CheckOutDenialReason.NotCheckedIn);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task CheckingOutTwice_TheSecondTimeIsDeniedAsNotCheckedIn()
    {
        var room = SeedRoom();
        var user = SeedUser();
        SeedCheckedIn(room, user);
        Clock.UtcNow = Start.AddMinutes(20);
        await CheckOut(user);

        var second = await CheckOut(user);

        AssertDenied(second, CheckOutDenialReason.NotCheckedIn);
    }

    [Fact]
    public async Task ACheckedInBookingOfAnotherUser_IsNotTouched()
    {
        var room = SeedRoom();
        var owner = SeedUser("owner@example.com");
        var other = SeedUser("other@example.com");
        var booking = SeedCheckedIn(room, owner);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckOut(other);

        AssertDenied(result, CheckOutDenialReason.NotCheckedIn);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
    }

    [Fact]
    public async Task ACheckedInBookingInAnotherRoom_IsNotTouched()
    {
        SeedRoom("H2.301", reader: Reader);
        var otherRoom = SeedRoom("H2.302", reader: "reader-2");
        var user = SeedUser();
        var booking = SeedCheckedIn(otherRoom, user);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckOut(user);

        AssertDenied(result, CheckOutDenialReason.NotCheckedIn);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
    }

    [Fact]
    public async Task UnknownUser_IsDeniedAsUserUnknown()
    {
        var room = SeedRoom();
        var ghost = User.Create("ghost@example.com", "Ghost", UserRole.Member, Start); // never saved

        var result = await CheckOut(ghost);

        AssertDenied(result, CheckOutDenialReason.UserUnknown);
        Assert.Equal(room.Id, result.Value.RoomId);
    }

    // ---- the ticket of the PIN entry ----

    [Fact]
    public async Task WithoutATicket_TheRequestIsRefused_AndNothingChanges()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedCheckedIn(room, user);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await Handler().HandleAsync(Reader, new CheckOutRequest(user.Id), null, Ct);

        AssertRefusedTicket(result);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task AnExpiredTicket_IsRefused()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedCheckedIn(room, user);
        Clock.UtcNow = Start.AddMinutes(10);
        var ticket = TicketFor(user, Reader);
        Clock.UtcNow = Clock.UtcNow + HmacTerminalTicketService.ValidFor;

        var result = await CheckOut(user, ticket: ticket);

        AssertRefusedTicket(result);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
    }

    [Fact]
    public async Task ATicketOfAnotherUser_IsRefused_SoNobodyCanCheckOutSomeoneElse()
    {
        var room = SeedRoom();
        var owner = SeedUser("owner@example.com");
        var intruder = SeedUser("intruder@example.com");
        var booking = SeedCheckedIn(room, owner);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckOut(owner, ticket: TicketFor(intruder, Reader));

        AssertRefusedTicket(result);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
    }

    [Fact]
    public async Task ATicketOfAnotherReader_IsRefused()
    {
        var room = SeedRoom();
        var user = SeedUser();
        var booking = SeedCheckedIn(room, user);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await CheckOut(user, ticket: TicketFor(user, "reader-2"));

        AssertRefusedTicket(result);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
    }

    // ---- invalid requests and unknown reader ----

    [Fact]
    public async Task EmptyUserId_IsAValidationError()
    {
        SeedRoom();

        var result = await Handler().HandleAsync(Reader, new CheckOutRequest(Guid.Empty), "ticket", Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(CheckOutRequest.UserId), result.Error.ValidationErrors!.Keys);
    }

    [Theory]
    [InlineData("reader-9")]
    [InlineData("not a valid id!")]
    [InlineData("")]
    [InlineData(null)]
    public async Task UnknownOrMalformedReader_ReturnsNotFound(string? readerId)
    {
        SeedRoom();
        var user = SeedUser();

        var result = await Handler().HandleAsync(
            readerId, new CheckOutRequest(user.Id), TicketFor(user, readerId) ?? "no-ticket", Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("reader_not_found", result.Error.Code);
    }
}
