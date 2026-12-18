using System.Net;
using System.Net.Http.Json;
using System.Text;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Scans;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Bookings;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>Holding a card to a reader only identifies the card; the terminal then asks for the PIN.</summary>
[Collection(ApiCollection.Name)]
public class CardScanEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private const string Reader = "reader-h2-301";
    private const string Card = "04a2245b";

    /// <summary>A user who holds <see cref="Card"/> (with a PIN, unless asked not to) and a room whose reader is <see cref="Reader"/>.</summary>
    private async Task<(UserDto User, RoomDto Room)> ArrangeAsync(bool withPin = true)
    {
        var user = await CreateUserAsync("jan@example.com", "Jan Walker");
        await AssignCardAsync(user.Id, Card);
        if (withPin)
            await SetPinAsync(user.Id, Card);

        var room = await CreateRoomAsync();
        await AssignReaderAsync(room.Id, Reader);
        return (user, room);
    }

    private Task<HttpResponseMessage> ScanAsync(string cardId = Card, string reader = Reader) =>
        Client.PostAsJsonAsync($"{ApiRoot}/readers/{reader}/scans", new { cardId }, Json);

    private Task<HttpResponseMessage> PostScanAsync(string body, string reader = Reader) =>
        Client.PostAsync($"{ApiRoot}/readers/{reader}/scans", new StringContent(body, Encoding.UTF8, "application/json"));

    private async Task<CardScanResult> ScanResultAsync(string cardId = Card, string reader = Reader)
    {
        var response = await ScanAsync(cardId, reader);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<CardScanResult>(response);
    }

    private async Task<BookingDto> GetBookingAsync(Guid id) =>
        await ReadAsync<BookingDto>(await Client.GetAsync($"{ApiRoot}/bookings/{id}"));

    // ---- granted ----

    [Fact]
    public async Task CardWithAPin_IsGranted_WithoutPersonalDataAndWithoutCheckingAnyoneIn()
    {
        var (user, room) = await ArrangeAsync();
        var now = DateTimeOffset.UtcNow;
        var booking = await CreateBookingAsync(room.Id, user.Id, now.AddMinutes(5), now.AddMinutes(65));

        var response = await ScanAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"granted\":true", json);
        Assert.Contains("\"reason\":null", json);
        Assert.Contains($"\"roomId\":\"{room.Id}\"", json);
        Assert.DoesNotContain("Jan Walker", json); // the name comes with the PIN entry
        Assert.DoesNotContain("bookingId", json);
        var stored = await GetBookingAsync(booking.Id);
        Assert.Equal(BookingStatus.Booked, stored.Status);
        Assert.Null(stored.CheckedInAt);
    }

    [Fact]
    public async Task ReaderIdInTheUrl_IsMatchedIgnoringCase()
    {
        await ArrangeAsync();

        var scan = await ScanResultAsync(reader: "READER-H2-301");

        Assert.True(scan.Granted);
    }

    [Fact]
    public async Task CardId_IsMatchedIgnoringCaseAndWhitespace()
    {
        await ArrangeAsync();

        var scan = await ScanResultAsync(" 04A2245B ");

        Assert.True(scan.Granted);
    }

    [Fact]
    public async Task AUserIdInTheBody_IsIgnored_OnlyTheCardIdentifiesTheUser()
    {
        await ArrangeAsync();
        var other = await CreateUserAsync("other@example.com", "Other");

        var response = await Client.PostAsJsonAsync($"{ApiRoot}/readers/{Reader}/scans", new { userId = other.Id, cardId = Card }, Json);

        Assert.True((await ReadAsync<CardScanResult>(response)).Granted);
    }

    // ---- denied ----

    [Fact]
    public async Task UnregisteredCard_IsDeniedAsUserUnknown()
    {
        var (_, room) = await ArrangeAsync();

        var scan = await ScanResultAsync("deadbeef");

        Assert.False(scan.Granted);
        Assert.Equal(ScanDenialReason.UserUnknown, scan.Reason);
        Assert.Equal(room.Id, scan.RoomId);
    }

    [Fact]
    public async Task CardRemovedFromTheUser_IsDeniedAsUserUnknown()
    {
        var (user, _) = await ArrangeAsync();
        await Client.DeleteAsync($"{ApiRoot}/users/{user.Id}/card");

        var scan = await ScanResultAsync();

        Assert.Equal(ScanDenialReason.UserUnknown, scan.Reason);
    }

    [Fact]
    public async Task UserWithoutAPin_IsDeniedAsPinNotSet()
    {
        await ArrangeAsync(withPin: false);

        var response = await ScanAsync();

        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"granted\":false", json);
        Assert.Contains("\"reason\":\"PinNotSet\"", json);
    }

    [Fact]
    public async Task ChangingTheCard_RemovesThePin_SoTheNewCardNeedsANewOne()
    {
        var (user, _) = await ArrangeAsync();

        await AssignCardAsync(user.Id, "77ff0011");

        Assert.Equal(ScanDenialReason.UserUnknown, (await ScanResultAsync(Card)).Reason);
        Assert.Equal(ScanDenialReason.PinNotSet, (await ScanResultAsync("77ff0011")).Reason);
        await SetPinAsync(user.Id, "77ff0011");
        Assert.True((await ScanResultAsync("77ff0011")).Granted);
    }

    [Fact]
    public async Task InactiveUser_IsDeniedAsUserInactive()
    {
        var (user, _) = await ArrangeAsync();
        await DeactivateAsync("users", user.Id);

        var scan = await ScanResultAsync();

        Assert.Equal(ScanDenialReason.UserInactive, scan.Reason);
    }

    [Fact]
    public async Task InactiveRoom_IsDeniedAsRoomInactive()
    {
        var (_, room) = await ArrangeAsync();
        await DeactivateAsync("rooms", room.Id);

        var scan = await ScanResultAsync();

        Assert.Equal(ScanDenialReason.RoomInactive, scan.Reason);
    }

    // ---- readers ----

    [Theory]
    [InlineData("reader-unknown")]
    [InlineData("not%20a%20valid%20id!")]
    public async Task UnknownOrMalformedReader_ReturnsNotFoundProblem(string reader)
    {
        await ArrangeAsync();

        var response = await ScanAsync(reader: reader);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "reader_not_found");
    }

    [Fact]
    public async Task AfterTheReaderWasRemoved_ScansAreNotFound()
    {
        var (_, room) = await ArrangeAsync();
        await Client.DeleteAsync($"{ApiRoot}/rooms/{room.Id}/reader");

        var response = await ScanAsync();

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "reader_not_found");
    }

    // ---- bodies ----

    [Theory]
    [InlineData("{}")] // no card id
    [InlineData("""{ "userId": "3f2c9a6e-1d4b-4c8a-9e0f-5b7a2d1c8e44" }""")] // scans take a card id, not a user id
    [InlineData("""{ "cardId": 123 }""")] // the card id is text
    [InlineData("not json")]
    public async Task UnreadableBody_ReturnsBadRequestProblem(string body)
    {
        await ArrangeAsync();

        var response = await PostScanAsync(body);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Theory]
    [InlineData("""{ "cardId": null }""")]
    [InlineData("""{ "cardId": "" }""")]
    [InlineData("""{ "cardId": "has space" }""")]
    [InlineData("""{ "cardId": "04:a2:24:5b" }""")] // a UID written with colons
    public async Task NullOrMalformedCardId_ReturnsValidationProblem(string body)
    {
        await ArrangeAsync();

        var response = await PostScanAsync(body);

        var problem = await AssertValidationProblemAsync(response);
        Assert.Equal(["cardId"], problem.Errors.Keys);
    }
}
