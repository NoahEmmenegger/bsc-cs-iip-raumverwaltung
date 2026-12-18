using RoomManagement.Application.Common;
using RoomManagement.Application.Scans;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Scans;

/// <summary>Holding a card to a reader only identifies the card: nothing is checked in or changed.</summary>
public class ProcessCardScanHandlerTests : BookingTestBase
{
    private const string ReaderId = "reader-1";

    private ProcessCardScanHandler Handler() => new(Rooms, Users, Pins, new CardScanRequestValidator());

    /// <summary>Holds the user's card to the reader.</summary>
    private Task<Result<CardScanResult>> Scan(User user, string? readerId = ReaderId) =>
        ScanCard(user.CardId!.Value, readerId);

    private Task<Result<CardScanResult>> ScanCard(string cardId, string? readerId = ReaderId) =>
        Handler().HandleAsync(readerId, new CardScanRequest(cardId), Ct);

    private static void AssertDenied(Result<CardScanResult> result, ScanDenialReason reason)
    {
        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Granted);
        Assert.Equal(reason, result.Value.Reason);
    }

    // ---- granted ----

    [Fact]
    public async Task UserWithACardAndAPin_IsGranted_AndAskedForTheirPin()
    {
        var room = SeedRoom();
        var user = SeedUser();
        SeedPin(user);

        var result = await Scan(user);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Granted);
        Assert.Null(result.Value.Reason);
        Assert.Equal(room.Id, result.Value.RoomId);
    }

    [Fact]
    public async Task TheScan_CheckInNothing_EvenWithABookingWhoseWindowIsOpen()
    {
        var room = SeedRoom();
        var user = SeedUser();
        SeedPin(user);
        var booking = SeedBooking(room, user);
        Clock.UtcNow = Start.AddMinutes(-5);

        var result = await Scan(user);

        Assert.True(result.Value.Granted);
        Assert.Equal(BookingStatus.Booked, booking.Status);
        Assert.Null(booking.CheckedInAt);
    }

    [Fact]
    public async Task ReaderId_IsMatchedIgnoringCaseAndWhitespace()
    {
        SeedRoom(reader: "reader-1");
        var user = SeedUser();
        SeedPin(user);

        var result = await Scan(user, " READER-1 ");

        Assert.True(result.Value.Granted);
    }

    [Fact]
    public async Task CardId_IsMatchedIgnoringCaseAndWhitespace()
    {
        SeedRoom();
        var user = SeedUser(card: "04a2245b");
        SeedPin(user);

        var result = await ScanCard(" 04A2245B ");

        Assert.True(result.Value.Granted);
    }

    // ---- denied ----

    [Fact]
    public async Task UnregisteredCard_IsDeniedAsUserUnknown()
    {
        var room = SeedRoom();
        var user = SeedUser(card: "04a2245b");
        SeedPin(user);

        var result = await ScanCard("deadbeef");

        AssertDenied(result, ScanDenialReason.UserUnknown);
        Assert.Equal(room.Id, result.Value.RoomId);
    }

    [Fact]
    public async Task CardRemovedFromTheUser_IsDeniedAsUserUnknown()
    {
        SeedRoom();
        var user = SeedUser(card: "04a2245b");
        SeedPin(user);
        user.RemoveCard();

        var result = await ScanCard("04a2245b");

        AssertDenied(result, ScanDenialReason.UserUnknown);
    }

    [Fact]
    public async Task UserWithoutAPin_IsDeniedAsPinNotSet()
    {
        SeedRoom();
        var user = SeedUser();

        var result = await Scan(user);

        AssertDenied(result, ScanDenialReason.PinNotSet);
    }

    [Fact]
    public async Task ThePinDoesNotMoveWithTheCard_SoTheNewHolderHasNone()
    {
        SeedRoom();
        var previous = SeedUser("previous@example.com", card: "04a2245b");
        var holder = SeedUser("holder@example.com");
        SeedPin(previous);
        previous.RemoveCard();
        holder.AssignCard(CardId.Create("04a2245b"));

        var result = await ScanCard("04a2245b");

        AssertDenied(result, ScanDenialReason.PinNotSet);
    }

    [Fact]
    public async Task InactiveUser_IsDenied_AsUserInactive()
    {
        SeedRoom();
        var user = SeedUser(active: false);
        SeedPin(user);

        var result = await Scan(user);

        AssertDenied(result, ScanDenialReason.UserInactive);
    }

    [Fact]
    public async Task InactiveRoom_IsDenied_AsRoomInactive()
    {
        var room = SeedRoom(active: false);
        var user = SeedUser();
        SeedPin(user);

        var result = await Scan(user);

        AssertDenied(result, ScanDenialReason.RoomInactive);
        Assert.Equal(room.Id, result.Value.RoomId);
    }

    // ---- invalid card id ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("04:a2:24:5b")]
    public async Task MissingOrMalformedCardId_IsRejectedAsAValidationError(string? cardId)
    {
        SeedRoom();

        var result = await ScanCard(cardId!);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal([nameof(CardScanRequest.CardId)], result.Error.ValidationErrors!.Keys);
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
        SeedPin(user);

        var result = await Scan(user, readerId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("reader_not_found", result.Error.Code);
    }
}
