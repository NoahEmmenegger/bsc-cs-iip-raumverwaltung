using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Application.Tests.Fakes;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Application.Tests.Terminals;

public class ReaderApiKeyHandlerTests : BookingTestBase
{
    private FakeReaderApiKeyRepository ApiKeys { get; } = new();

    private CreateReaderApiKeyHandler Create() => new(ApiKeys, UnitOfWork, Clock);
    private RemoveReaderApiKeyHandler Remove() => new(ApiKeys, UnitOfWork);
    private AuthenticateReaderHandler Authenticate() => new(ApiKeys);
    private CreateBookingHandler Book() => new(Rooms, Users, Bookings, UnitOfWork, new CreateBookingRequestValidator(), Clock, Tickets);

    [Fact]
    public async Task ACreatedKey_BelongsToItsReader()
    {
        var created = await Create().HandleAsync("Reader-1", Ct);

        var reader = await Authenticate().HandleAsync(created.Value.ApiKey, Ct);

        Assert.Equal("reader-1", created.Value.ReaderId);
        Assert.Equal("reader-1", reader.Value.Value);
        Assert.DoesNotContain(created.Value.ApiKey, created.Value.ToString());
    }

    [Fact]
    public async Task ASecondKey_ReplacesTheFirst()
    {
        var first = await Create().HandleAsync("reader-1", Ct);

        var second = await Create().HandleAsync("reader-1", Ct);

        Assert.Equal("invalid_api_key", (await Authenticate().HandleAsync(first.Value.ApiKey, Ct)).Error!.Code);
        Assert.True((await Authenticate().HandleAsync(second.Value.ApiKey, Ct)).IsSuccess);
        Assert.Single(ApiKeys.Items);
    }

    [Fact]
    public async Task ARemovedKey_NoLongerWorks()
    {
        var created = await Create().HandleAsync("reader-1", Ct);

        var removed = await Remove().HandleAsync("reader-1", Ct);

        Assert.True(removed.IsSuccess);
        Assert.Equal("invalid_api_key", (await Authenticate().HandleAsync(created.Value.ApiKey, Ct)).Error!.Code);
    }

    [Theory]
    [InlineData("reader-without-key")]
    [InlineData("not a reader id!")]
    public async Task RemovingAKeyThatIsNotThere_IsNotFound(string readerId)
    {
        var result = await Remove().HandleAsync(readerId, Ct);

        Assert.Equal("api_key_not_found", result.Error!.Code);
    }

    [Fact]
    public async Task AnInvalidReaderId_GetsNoKey()
    {
        var result = await Create().HandleAsync("not a reader id!", Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Empty(ApiKeys.Items);
    }

    [Fact]
    public async Task AScanner_BooksItsOwnRoom_ForTheAuthenticatedUser()
    {
        var room = SeedRoom(reader: "reader-1");
        var user = SeedUser();

        var result = await Book().HandleForScannerAsync(
            room.Id, new(user.Id, Start, End), ReaderId.Create("reader-1"), Tickets.Issue(user.Id, ReaderId.Create("reader-1"), Clock.UtcNow).Value, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(user.Id, Assert.Single(Bookings.Items).UserId);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("other-user")]
    [InlineData("other-reader")]
    [InlineData("expired")]
    public async Task AScanner_CannotBookWithoutAMatchingTicket(string scenario)
    {
        var room = SeedRoom();
        var user = SeedUser();
        var reader = ReaderId.Create("reader-1");
        var ticket = scenario switch
        {
            "missing" => null,
            "malformed" => "invalid",
            "other-user" => Tickets.Issue(Guid.NewGuid(), reader, Clock.UtcNow).Value,
            "other-reader" => Tickets.Issue(user.Id, ReaderId.Create("reader-2"), Clock.UtcNow).Value,
            "expired" => Tickets.Issue(user.Id, reader, Clock.UtcNow - HmacTerminalTicketService.ValidFor).Value,
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        var result = await Book().HandleForScannerAsync(room.Id, new(user.Id, Start, End), reader, ticket, Ct);

        Assert.Equal("invalid_ticket", result.Error!.Code);
        Assert.Empty(Bookings.Items);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Theory]
    [InlineData("reader-2")]
    [InlineData(null)]
    public async Task AScanner_CannotBookAnotherRoom(string? readerOfTheRoom)
    {
        var room = SeedRoom(reader: readerOfTheRoom);
        var user = SeedUser();

        var result = await Book().HandleForScannerAsync(
            room.Id, new(user.Id, Start, End), ReaderId.Create("reader-1"), Tickets.Issue(user.Id, ReaderId.Create("reader-1"), Clock.UtcNow).Value, Ct);

        Assert.Equal("forbidden", result.Error!.Code);
        Assert.Empty(Bookings.Items);
    }

    [Fact]
    public async Task AScanner_IsBoundByTheRulesOfBooking()
    {
        var room = SeedRoom(reader: "reader-1", active: false);
        var user = SeedUser();

        var result = await Book().HandleForScannerAsync(
            room.Id, new(user.Id, Start, End), ReaderId.Create("reader-1"), Tickets.Issue(user.Id, ReaderId.Create("reader-1"), Clock.UtcNow).Value, Ct);

        Assert.Equal("room_inactive", result.Error!.Code);
    }
}
