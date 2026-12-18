using RoomManagement.Application.Common;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Terminals;

public class AuthenticatePinHandlerTests : BookingTestBase
{
    private const string Reader = "reader-1";
    private const string Card = "04a2245b";
    private const string Pin = "1234";

    private AuthenticatePinHandler Handler(IUnitOfWork? unitOfWork = null) =>
        new(Rooms, Users, Pins, Bookings, unitOfWork ?? UnitOfWork, Clock, Tickets, new PinAuthRequestValidator());

    private Task<Result<PinAuthResult>> Authenticate(string cardId, string pinHash, string? readerId = Reader) =>
        Handler().HandleAsync(readerId, new PinAuthRequest(cardId, pinHash), Ct);

    /// <summary>The right PIN, as the terminal sends it for the card.</summary>
    private static string RightHash => TestPin.Hash(Card, Pin);

    private static string WrongHash => TestPin.Hash(Card, "0000");

    /// <summary>A room with the reader, and a user with the card and the PIN.</summary>
    private (User User, UserPin Pin) Arrange(bool active = true)
    {
        SeedRoom();
        var user = SeedUser(card: Card, displayName: "Jan Walker", active: active);
        return (user, SeedPin(user, Pin));
    }

    private static void AssertDenied(Result<PinAuthResult> result, PinDenialReason reason)
    {
        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Granted);
        Assert.Equal(reason, result.Value.Reason);
        Assert.Null(result.Value.UserId);
        Assert.Null(result.Value.UserDisplayName);
        Assert.Null(result.Value.Ticket);
    }

    // ---- granted ----

    [Fact]
    public async Task RightPin_IsGranted_WithTheUserAndATicketForThemAtThisReader()
    {
        var (user, _) = Arrange();

        var result = await Authenticate(Card, RightHash);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Granted);
        Assert.Null(result.Value.Reason);
        Assert.Equal(user.Id, result.Value.UserId);
        Assert.Equal("Jan Walker", result.Value.UserDisplayName);
        Assert.Null(result.Value.LockedUntil);
        Assert.True(Tickets.IsValid(result.Value.Ticket, user.Id, ReaderId.Create(Reader), Clock.UtcNow));
        Assert.Equal(Clock.UtcNow + HmacTerminalTicketService.ValidFor, result.Value.TicketExpiresAt);
    }

    [Fact]
    public async Task TheTicket_IsOnlyGoodForThisUserAtThisReader()
    {
        var (user, _) = Arrange();

        var result = await Authenticate(Card, RightHash);

        Assert.False(Tickets.IsValid(result.Value.Ticket, Guid.NewGuid(), ReaderId.Create(Reader), Clock.UtcNow));
        Assert.False(Tickets.IsValid(result.Value.Ticket, user.Id, ReaderId.Create("reader-2"), Clock.UtcNow));
    }

    [Fact]
    public async Task CardId_ReaderId_AndTheCaseOfTheHash_DoNotMatter()
    {
        Arrange();

        var result = await Authenticate(" 04A2245B ", RightHash.ToUpperInvariant(), " READER-1 ");

        Assert.True(result.Value.Granted);
    }

    [Fact]
    public async Task WithoutACheckedInBooking_NoneIsReported()
    {
        var (user, _) = Arrange();
        var room = Rooms.Items.Single();
        SeedBooking(room, user); // booked, not checked in

        var result = await Authenticate(Card, RightHash);

        Assert.Null(result.Value.CheckedInBookingId);
    }

    [Fact]
    public async Task ACheckedInBookingThatIsNotOver_IsReported_SoTheTerminalCanOfferCheckOut()
    {
        var (user, _) = Arrange();
        var booking = SeedBooking(Rooms.Items.Single(), user);
        booking.CheckIn(Start);
        Clock.UtcNow = Start.AddMinutes(20);

        var result = await Authenticate(Card, RightHash);

        Assert.Equal(booking.Id, result.Value.CheckedInBookingId);
    }

    [Fact]
    public async Task ACheckedInBookingThatIsOver_IsNotReported()
    {
        var (user, _) = Arrange();
        SeedBooking(Rooms.Items.Single(), user).CheckIn(Start);
        Clock.UtcNow = End.AddMinutes(1); // the user never checked out

        var result = await Authenticate(Card, RightHash);

        Assert.Null(result.Value.CheckedInBookingId);
    }

    [Fact]
    public async Task ACheckedInBookingInAnotherRoom_IsNotReported()
    {
        var (user, _) = Arrange();
        var otherRoom = SeedRoom("H2.302", reader: "reader-2");
        SeedBooking(otherRoom, user).CheckIn(Start);

        var result = await Authenticate(Card, RightHash);

        Assert.Null(result.Value.CheckedInBookingId);
    }

    [Fact]
    public async Task AnInactiveRoom_DoesNotStopThePinEntry()
    {
        SeedRoom(active: false);
        var user = SeedUser(card: Card);
        SeedPin(user, Pin);

        var result = await Authenticate(Card, RightHash);

        Assert.True(result.Value.Granted); // the person is identified here; what they may do in the room is decided later
    }

    // ---- wrong PIN and lockout ----

    [Fact]
    public async Task WrongPin_IsDeniedAsInvalidPin_AndCounted()
    {
        var (_, pin) = Arrange();

        var result = await Authenticate(Card, WrongHash);

        AssertDenied(result, PinDenialReason.InvalidPin);
        Assert.Equal(1, pin.FailedAttempts);
        Assert.Equal(1, UnitOfWork.SaveCount); // the attempt is recorded
    }

    [Fact]
    public async Task AfterAWrongPin_TheRightPinStillWorks_AndResetsTheCounter()
    {
        var (_, pin) = Arrange();
        await Authenticate(Card, WrongHash);

        var result = await Authenticate(Card, RightHash);

        Assert.True(result.Value.Granted);
        Assert.Equal(0, pin.FailedAttempts);
    }

    [Fact]
    public async Task TheWrongPinThatReachesTheLimit_LocksThePinForFifteenMinutes()
    {
        var (_, pin) = Arrange();
        for (var i = 1; i < UserPin.MaxFailedAttempts; i++)
            AssertDenied(await Authenticate(Card, WrongHash), PinDenialReason.InvalidPin);

        var result = await Authenticate(Card, WrongHash);

        AssertDenied(result, PinDenialReason.Locked);
        Assert.Equal(Clock.UtcNow.AddMinutes(15), result.Value.LockedUntil);
        Assert.True(pin.IsLocked(Clock.UtcNow));
    }

    [Fact]
    public async Task WhileLocked_EvenTheRightPinIsDenied_AndNothingIsCounted()
    {
        var (_, pin) = Arrange();
        for (var i = 0; i < UserPin.MaxFailedAttempts; i++)
            await Authenticate(Card, WrongHash);
        Clock.UtcNow = Start.AddMinutes(5);

        var result = await Authenticate(Card, RightHash);

        AssertDenied(result, PinDenialReason.Locked);
        Assert.Equal(Start.AddMinutes(15), result.Value.LockedUntil);
        Assert.Equal(UserPin.MaxFailedAttempts, pin.FailedAttempts);
    }

    [Fact]
    public async Task WhenTheLockHasEnded_TheRightPinWorksAgain()
    {
        Arrange();
        for (var i = 0; i < UserPin.MaxFailedAttempts; i++)
            await Authenticate(Card, WrongHash);
        Clock.UtcNow = Start.AddMinutes(15);

        var result = await Authenticate(Card, RightHash);

        Assert.True(result.Value.Granted);
    }

    [Fact]
    public async Task WhenTheLockHasEnded_OneWrongPinLocksItAgain()
    {
        Arrange();
        for (var i = 0; i < UserPin.MaxFailedAttempts; i++)
            await Authenticate(Card, WrongHash);
        Clock.UtcNow = Start.AddMinutes(15);

        var result = await Authenticate(Card, WrongHash);

        AssertDenied(result, PinDenialReason.Locked);
    }

    [Fact]
    public async Task WhenAConcurrentRequestChangedThePinFirst_TheRequestIsDenied_EvenWithTheRightPin()
    {
        Arrange();
        var unitOfWork = new ConflictingUnitOfWork();

        var result = await Handler(unitOfWork).HandleAsync(Reader, new PinAuthRequest(Card, RightHash), Ct);

        AssertDenied(result, PinDenialReason.InvalidPin);
        Assert.Equal(1, unitOfWork.SaveAttempts);
    }

    // ---- denied before the PIN is looked at ----

    [Fact]
    public async Task UnknownCard_IsDeniedLikeAWrongPin_AndNothingIsRecorded()
    {
        Arrange();

        var result = await Authenticate("deadbeef", RightHash);

        AssertDenied(result, PinDenialReason.InvalidPin);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task InactiveUser_IsDenied_AndTheAttemptIsNotCounted()
    {
        var (_, pin) = Arrange(active: false);

        var result = await Authenticate(Card, WrongHash);

        AssertDenied(result, PinDenialReason.UserInactive);
        Assert.Equal(0, pin.FailedAttempts);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task UserWithoutAPin_IsDeniedAsPinNotSet()
    {
        SeedRoom();
        SeedUser(card: Card);

        var result = await Authenticate(Card, RightHash);

        AssertDenied(result, PinDenialReason.PinNotSet);
    }

    // ---- invalid requests ----

    [Theory]
    [InlineData("")]
    [InlineData("1234")] // the PIN itself instead of its hash
    [InlineData("0123456789abcdef")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public async Task AMalformedHash_IsAValidationError_AndIsNotCountedAsAnAttempt(string pinHash)
    {
        var (_, pin) = Arrange();

        var result = await Authenticate(Card, pinHash);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(PinAuthRequest.PinHash), result.Error.ValidationErrors!.Keys);
        Assert.Equal(0, pin.FailedAttempts);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("04:a2:24:5b")]
    public async Task AMalformedCardId_IsAValidationError(string cardId)
    {
        Arrange();

        var result = await Authenticate(cardId, RightHash);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal([nameof(PinAuthRequest.CardId)], result.Error.ValidationErrors!.Keys);
    }

    // ---- unknown reader ----

    [Theory]
    [InlineData("reader-9")]
    [InlineData("not a valid id!")]
    [InlineData("")]
    [InlineData(null)]
    public async Task UnknownOrMalformedReader_ReturnsNotFound_AndNothingIsCounted(string? readerId)
    {
        var (_, pin) = Arrange();

        var result = await Authenticate(Card, WrongHash, readerId);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("reader_not_found", result.Error.Code);
        Assert.Equal(0, pin.FailedAttempts);
    }

    private sealed class ConflictingUnitOfWork : IUnitOfWork
    {
        public int SaveAttempts { get; private set; }

        public Task SaveChangesAsync(CancellationToken cancellationToken, Guid? verifiedActorUserId = null)
        {
            SaveAttempts++;
            return Task.FromException(new DataConflictException("concurrent_update", "Changed by another request."));
        }
    }
}
